namespace TaffySharp.Tests.HandWritten;

// Not upstream: a tree that is kept and changed lays out as a new tree with the same styles does.
public class KeptTreeTests
{
    private static readonly Size<AvailableSpace> Space = new(AvailableSpace.Definite(300f), AvailableSpace.Definite(200f));

    private static Style Block() => new() { Display = Display.Block };

    [Fact]
    public void box_beside_a_changed_float_moves()
    {
        static Style Floated(float width) => new() { Display = Display.Block, Float = Float.Left, Size = Size.FromLengths(width, 45f) };

        TaffyTree tree = new();
        NodeId floated = tree.NewLeaf(Floated(50f));
        NodeId flowRoot = tree.NewLeaf(new Style { Display = Display.FlowRoot, Size = new Size<Dimension>(Dimension.Auto, Dimension.Length(10f)) });
        NodeId wrapper = tree.NewWithChildren(Block(), flowRoot);
        NodeId root = tree.NewWithChildren(Block(), floated, wrapper);
        tree.ComputeLayout(root, Space);
        Assert.Equal((50f, 250f), (tree.Layout(flowRoot).Location.X, tree.Layout(flowRoot).Size.Width));

        tree.SetStyle(floated, Floated(100f));
        tree.ComputeLayout(root, Space);
        Assert.Equal((100f, 200f), (tree.Layout(flowRoot).Location.X, tree.Layout(flowRoot).Size.Width));
    }

    [Fact]
    public void float_in_an_unchanged_block_still_counts_for_the_next()
    {
        static Style Cleared(float height) => new() { Display = Display.Block, Clear = Clear.Left, Size = new Size<Dimension>(Dimension.Auto, Dimension.Length(height)) };

        TaffyTree tree = new();
        NodeId floated = tree.NewLeaf(new Style { Display = Display.Block, Float = Float.Left, Size = Size.FromLengths(20f, 20f) });
        NodeId wrapper = tree.NewWithChildren(Block(), floated);
        NodeId below = tree.NewLeaf(Cleared(10f));
        NodeId root = tree.NewWithChildren(Block(), wrapper, below);
        tree.ComputeLayout(root, Space);
        Assert.Equal(20f, tree.Layout(below).Location.Y);

        tree.SetStyle(below, Cleared(12f));
        tree.ComputeLayout(root, Space);
        Assert.Equal(20f, tree.Layout(below).Location.Y);
    }

    [Fact]
    public void leaves_beside_a_float_keep_their_cache()
    {
        int measured = 0;
        LayoutOutput Measure(LayoutInput inputs, NodeId node, object? context, Style style)
        {
            measured++;
            return LayoutOutput.FromOuterSize(new Size<float>(inputs.KnownDimensions.Width ?? 50f, 10f));
        }

        TaffyTree tree = new();
        NodeId floated = tree.NewLeaf(new Style { Display = Display.Block, Float = Float.Left, Size = Size.FromLengths(20f, 20f) });
        NodeId changed = tree.NewLeaf(Block());
        NodeId root = tree.NewWithChildren(Block(), floated, tree.NewLeaf(Block()), changed, tree.NewLeaf(Block()));
        tree.ComputeLayoutWithMeasure(root, Space, Measure);

        measured = 0;
        tree.MarkDirty(changed);
        tree.ComputeLayoutWithMeasure(root, Space, Measure);
        Assert.Equal(1, measured);
    }

    [Fact]
    public void former_grid_places_absolute_boxes_as_a_flex_container()
    {
        static Style Container(Display display) => new()
        {
            Display = display,
            Position = Position.Relative,
            Size = Size.FromLengths(100f, 100f),
            GridTemplateColumns = new List<GridTemplateComponent> { TrackSizingFunction.Length(30f), TrackSizingFunction.Length(70f) },
        };

        static Style Absolute() => new()
        {
            Position = Position.Absolute,
            GridColumn = new Line<GridPlacement>(GridPlacement.Line(2), GridPlacement.Line(3)),
            Inset = new Rect<LengthPercentageAuto>(LengthPercentageAuto.Length(0f), LengthPercentageAuto.Auto, LengthPercentageAuto.Length(0f), LengthPercentageAuto.Auto),
            Size = Size.FromLengths(10f, 10f),
        };

        TaffyTree tree = new();
        NodeId box = tree.NewLeaf(Absolute());
        NodeId root = tree.NewWithChildren(Container(Display.Grid), box);
        tree.ComputeLayout(root, Space);
        Assert.Equal(30f, tree.Layout(box).Location.X);

        tree.SetStyle(root, Container(Display.Flex));
        tree.ComputeLayout(root, Space);
        Assert.Equal(0f, tree.Layout(box).Location.X);
    }

    /// <summary>Random trees with floats, grids, absolute boxes, percentages and baselines, changed a few nodes at a time.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void changed_tree_lays_out_as_a_new_one(int seed)
    {
        for (int run = 0; run < 150; run++)
        {
            int runSeed = (seed * 1000) + run;
            Random random = new(runSeed);
            int count = random.Next(3, 9);
            int[] parents = new int[count];
            Style[] styles = new Style[count];
            for (int i = 0; i < count; i++)
            {
                parents[i] = i == 0 ? -1 : random.Next(i);
                styles[i] = RandomStyle(random, i == 0);
            }

            (TaffyTree kept, NodeId[] ids) = Build(parents, styles);
            for (int step = 0; step < 6; step++)
            {
                Size<AvailableSpace> space = new(AvailableSpace.Definite(random.Next(1, 5) * 100f), AvailableSpace.Definite(random.Next(1, 4) * 100f));
                kept.ComputeLayout(ids[0], space);
                (TaffyTree fresh, NodeId[] freshIds) = Build(parents, styles);
                fresh.ComputeLayout(freshIds[0], space);
                for (int i = 0; i < count; i++)
                {
                    Layout a = kept.Layout(ids[i]);
                    Layout b = fresh.Layout(freshIds[i]);
                    Assert.True(
                        a.Location.Equals(b.Location) && a.Size.Equals(b.Size),
                        $"run {runSeed} step {step} node {i}: kept {a.Location} {a.Size}, new {b.Location} {b.Size}");
                }

                int changed = random.Next(count);
                styles[changed] = RandomStyle(random, changed == 0);
                kept.SetStyle(ids[changed], styles[changed]);
            }
        }
    }

    private static (TaffyTree Tree, NodeId[] Ids) Build(int[] parents, Style[] styles)
    {
        TaffyTree tree = new();
        NodeId[] ids = new NodeId[parents.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = tree.NewLeaf(styles[i]);
            if (parents[i] >= 0)
            {
                tree.AddChild(ids[parents[i]], ids[i]);
            }
        }

        return (tree, ids);
    }

    private static Style RandomStyle(Random random, bool isRoot)
    {
        Dimension Length() => random.Next(4) switch
        {
            0 => Dimension.Length(random.Next(1, 8) * 10f),
            1 => Dimension.Percent(random.Next(1, 5) * 0.25f),
            _ => Dimension.Auto,
        };

        Display[] displays = { Display.Block, Display.Flex, Display.Grid, Display.FlowRoot };
        Style style = new()
        {
            Display = displays[random.Next(displays.Length)],
            Size = new Size<Dimension>(Length(), Length()),
            FlexDirection = random.Next(2) == 0 ? FlexDirection.Row : FlexDirection.Column,
            AlignItems = random.Next(3) == 0 ? AlignItems.Baseline : AlignItems.Normal,
            Padding = new Rect<LengthPercentage>(LengthPercentage.Length(random.Next(3)), LengthPercentage.Zero, LengthPercentage.Length(random.Next(3)), LengthPercentage.Zero),
        };
        if (random.Next(4) == 0)
        {
            style.GridTemplateColumns = new List<GridTemplateComponent> { TrackSizingFunction.Length(30f), TrackSizingFunction.Length(50f) };
        }

        if (!isRoot && random.Next(4) == 0)
        {
            style.Float = random.Next(2) == 0 ? Float.Left : Float.Right;
        }

        if (!isRoot && random.Next(5) == 0)
        {
            style.Position = Position.Absolute;
            style.GridColumn = new Line<GridPlacement>(GridPlacement.Line(2), GridPlacement.Line(3));
        }

        if (random.Next(5) == 0)
        {
            style.Clear = Clear.Both;
        }

        return style;
    }
}
