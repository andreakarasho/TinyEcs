namespace TaffySharp.Tests.Unit;

/// <summary>Port of the unit tests in upstream <c>src/compute/flexbox.rs</c> (<c>mod balance</c>).</summary>
public class FlexboxBalanceTests
{
    private const double Infeasible = double.PositiveInfinity;

    // Upstream's private `to_size` and `LineSizes`, duplicated so the oracle stays independent of the port
    private static double ToSize(float value)
    {
        double v = value;
        return v < 0.0 ? 0.0 : v > float.MaxValue ? float.MaxValue : v;
    }

    private sealed class LineSizes
    {
        public readonly List<(double Sum, bool IsZero)> Sums = new();
        public double GapBetweenItems;
        public double Limit;

        public int ItemCount => Sums.Count;

        public bool IsZeroItem(int index) => Sums[index].IsZero;

        public double LineSize(int start, int end)
        {
            double startSum = start == 0 ? 0.0 : Sums[start - 1].Sum;
            return Sums[end].Sum - startSum - GapBetweenItems;
        }

        public double LineCost(int start, int end)
        {
            double size = LineSize(start, end);
            if (end > start && size > Limit)
            {
                return Infeasible;
            }

            return size * size;
        }
    }

    /// <summary>
    /// The number of lines that greedy line breaking produces: each line collects consecutive items
    /// until the next item no longer fits, and if even the first item of a line doesn't fit, that line
    /// takes just the one (overflowing) item.
    /// </summary>
    private static int GreedyLineCount(LineSizes sizes)
    {
        int itemCount = sizes.ItemCount;
        int lineCount = 1;
        int index = 0;
        while (index < itemCount)
        {
            int next = index;
            while (next < itemCount && sizes.LineSize(index, next) <= sizes.Limit)
            {
                next++;
            }

            if (next == index)
            {
                next = index + 1;
            }

            index = next;
            if (index < itemCount)
            {
                lineCount++;
            }
        }

        return lineCount;
    }

    /// <summary>
    /// The zero-sized-item rule, brute force: a line <c>start..=end</c> may only end before a
    /// zero-sized item if no division that extends the line through the item exists.
    /// </summary>
    private static bool ZeroBoundaryValid(LineSizes sizes, List<double> minErrors, int lines, int start, int end)
    {
        int itemCount = sizes.ItemCount;
        if (!sizes.IsZeroItem(end + 1))
        {
            return true;
        }

        for (int gluedEnd = end + 1; gluedEnd <= itemCount - lines; gluedEnd++)
        {
            if (sizes.LineSize(start, gluedEnd) > sizes.Limit)
            {
                break;
            }

            double value = minErrors[((lines - 2) * itemCount) + gluedEnd + 1];
            if (!double.IsInfinity(value) && !double.IsNaN(value))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The naive O(line_count * item_count^2) dynamic program from the spec, used as a test oracle.</summary>
    private static List<int> NaiveLineItemCounts(float[] itemSizes, float lineLimit, float gapBetweenItems, int minLineCount)
    {
        int itemCount = itemSizes.Length;
        LineSizes sizes = new() { GapBetweenItems = ToSize(gapBetweenItems), Limit = lineLimit };
        double sum = 0.0;
        foreach (float itemSize in itemSizes)
        {
            double size = ToSize(itemSize);
            sum += size + sizes.GapBetweenItems;
            sizes.Sums.Add((sum, size == 0.0));
        }

        int lineCount = Math.Max(GreedyLineCount(sizes), Math.Min(Math.Max(minLineCount, 1), itemCount));

        // `minErrors[(lines - 1) * itemCount + start]` is the minimum total score of any valid
        // division of items `start..` into exactly `lines` lines
        List<double> minErrors = new(lineCount * itemCount);
        for (int start = 0; start < itemCount; start++)
        {
            minErrors.Add(sizes.LineCost(start, itemCount - 1));
        }

        for (int lines = 2; lines <= lineCount; lines++)
        {
            int row = (lines - 1) * itemCount;
            for (int start = 0; start < itemCount; start++)
            {
                double minError = Infeasible;
                int end = start;
                while (end + lines <= itemCount)
                {
                    double lineCost = sizes.LineCost(start, end);
                    if (lineCost == Infeasible)
                    {
                        break;
                    }

                    if (ZeroBoundaryValid(sizes, minErrors, lines, start, end))
                    {
                        double error = lineCost + minErrors[row - itemCount + end + 1];
                        if (error < minError)
                        {
                            minError = error;
                        }
                    }

                    end++;
                }

                minErrors.Add(minError);
            }
        }

        // For each line, the *largest* end whose error plus the minimum remaining error adds up to
        // the (feasible) minimum is chosen
        Assert.False(double.IsInfinity(minErrors[(lineCount - 1) * itemCount]));
        List<int> itemCounts = new(lineCount);
        int lineStart = 0;
        for (int linesAfter = lineCount - 1; linesAfter >= 0; linesAfter--)
        {
            double target = minErrors[(linesAfter * itemCount) + lineStart];
            int end = itemCount - 1 - linesAfter;
            while (true)
            {
                if (sizes.LineCost(lineStart, end) != Infeasible
                    && (linesAfter == 0 || ZeroBoundaryValid(sizes, minErrors, linesAfter + 1, lineStart, end)))
                {
                    double remainingError = linesAfter == 0 ? 0.0 : minErrors[((linesAfter - 1) * itemCount) + end + 1];
                    if (sizes.LineCost(lineStart, end) + remainingError == target)
                    {
                        break;
                    }
                }

                Assert.True(end > lineStart);
                end--;
            }

            itemCounts.Add(end - lineStart + 1);
            lineStart = end + 1;
        }

        Assert.Equal(itemCount, lineStart);
        return itemCounts;
    }

    [Fact]
    public void zero_sized_item_rule()
    {
        // The zero item joins the first line even though the gap it brings makes the score
        // worse: [70, 0] / [20] has line sizes 80 / 20 (score 6800), while [70] / [0, 20]
        // would have line sizes 70 / 30 (score 5800)
        Assert.Equal(new[] { 2, 1 }, FlexboxBalance.BalancedLineItemCounts(new[] { 70f, 0f, 20f }, 100f, 10f, 1));
        // The zero item is not glued to a single overflowing item's line
        Assert.Equal(new[] { 1, 2 }, FlexboxBalance.BalancedLineItemCounts(new[] { 150f, 0f, 30f }, 100f, 0f, 1));
        // Zero items are glued as far as the requested line count allows
        Assert.Equal(new[] { 2, 1 }, FlexboxBalance.BalancedLineItemCounts(new[] { 70f, 0f, 0f }, 100f, 0f, 2));
    }

    [Fact]
    public void matches_naive_dp()
    {
        // A simple xorshift PRNG so the test is deterministic and dependency-free
        ulong state = 0x243F6A8885A308D3;
        uint Rand(uint bound)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return (uint)(state >> 32) % bound;
        }

        for (int testCase = 0; testCase < 5000; testCase++)
        {
            // Mostly small item counts (quantized sizes maximize ties, exercising the
            // tie-break rules), with some larger ones exercising the recursion
            int itemCount = testCase % 20 == 0 ? (int)(Rand(60) + 1) : (int)(Rand(15) + 1);
            float[] itemSizes = new float[itemCount];
            for (int i = 0; i < itemCount; i++)
            {
                itemSizes[i] = Rand(8) switch
                {
                    // Frequent zero items exercise the zero-sized-item rule
                    0 or 1 => 0f,
                    2 => -10f,
                    _ => Rand(8) * 25f,
                };
            }

            float lineLimit = Rand(5) switch
            {
                0 => float.PositiveInfinity,
                _ => Rand(10) * 30f,
            };
            float gapBetweenItems = Rand(4) * 5f;
            int minLineCount = (int)Rand((uint)itemCount + 2);

            List<int> expected = NaiveLineItemCounts(itemSizes, lineLimit, gapBetweenItems, minLineCount);
            List<int> actual = FlexboxBalance.BalancedLineItemCounts(itemSizes, lineLimit, gapBetweenItems, minLineCount);
            Assert.True(
                expected.SequenceEqual(actual),
                $"case {testCase}: item_sizes=[{string.Join(", ", itemSizes)}] line_limit={lineLimit} "
                + $"gap_between_items={gapBetweenItems} min_line_count={minLineCount}: expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}]");
        }
    }
}
