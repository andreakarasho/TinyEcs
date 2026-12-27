namespace TaffySharp.Tests.Unit;

// Port of the unit tests in upstream src/compute/grid/explicit_grid.rs.
// Skipped: explicit_grid_sizing_auto_fit_calc_min_track (needs the `calc` feature / CalcHandle, not ported).
public class ExplicitGridTests
{
    private static readonly Func<object, float, float> Calc = (_, _) => 42.42f;

    private static (ushort Reps, ushort Count) ComputeSize(
        Style style, float? containerSize, AutoRepeatStrategy strategy, AbsoluteAxis axis) =>
        ExplicitGrid.ComputeExplicitGridSizeInAxis(style, containerSize, strategy, Calc, axis);

    private static Style GridStyle(float width, float height, int cols, int rows) => new()
    {
        Display = Display.Grid,
        Size = Size.FromLengths(width, height),
        GridTemplateColumns = GridTemplateComponent.EvenlySizedTracks((ushort)cols),
        GridTemplateRows = GridTemplateComponent.EvenlySizedTracks((ushort)rows),
    };

    private static GridTemplateComponent Repeat(RepetitionCount count, params TrackSizingFunction[] tracks) =>
        GridTemplateComponent.Repeat(count, tracks);

    private static TrackSizingFunction Len(float value) => TrackSizingFunction.Length(value);

    private static Size<LengthPercentage> GapOf(float value) => new(LengthPercentage.Length(value), LengthPercentage.Length(value));

    private static void AssertSizes(
        Style style, float? width, float? height, AutoRepeatStrategy strategy,
        ushort colCount, ushort rowCount, ushort autoColReps, ushort autoRowReps)
    {
        (ushort colReps, ushort cols) = ComputeSize(style, width, strategy, AbsoluteAxis.Horizontal);
        (ushort rowReps, ushort rows) = ComputeSize(style, height, strategy, AbsoluteAxis.Vertical);
        Assert.Equal(colCount, cols);
        Assert.Equal(rowCount, rows);
        Assert.Equal(autoColReps, colReps);
        Assert.Equal(autoRowReps, rowReps);
    }

    [Fact]
    public void explicit_grid_sizing_no_repeats()
    {
        Style gridStyle = GridStyle(600f, 600f, 2, 4);
        AssertSizes(gridStyle, 600f, 600f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 2, 4, 0, 0);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_exact_fit()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(120f, 80f),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
        };
        AssertSizes(gridStyle, 120f, 80f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 3, 4, 3, 4);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_non_exact_fit()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(140f, 90f),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
        };
        AssertSizes(gridStyle, 140f, 90f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 3, 4, 3, 4);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_min_size_exact_fit()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            MinSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Length(120f), LengthPercentageAuto.Length(80f)),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
        };
        AssertSizes(gridStyle, 120f, 80f, AutoRepeatStrategy.MinRepetitionsThatDoOverflow, 3, 4, 3, 4);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_min_size_non_exact_fit()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            MinSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Length(140f), LengthPercentageAuto.Length(90f)),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
        };
        AssertSizes(gridStyle, 140f, 90f, AutoRepeatStrategy.MinRepetitionsThatDoOverflow, 4, 5, 4, 5);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_multiple_repeated_tracks()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(140f, 100f),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f), Len(20f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f), Len(10f)) },
        };
        // 2 repetitions * 2 repeated tracks = 4 columns, 3 repetitions * 2 repeated tracks = 6 rows
        AssertSizes(gridStyle, 140f, 100f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 4, 6, 2, 3);
    }

    [Fact]
    public void explicit_grid_sizing_auto_fill_gap()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(140f, 100f),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
            Gap = GapOf(20f),
        };
        AssertSizes(gridStyle, 140f, 100f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 2, 3, 2, 3);
    }

    [Fact]
    public void explicit_grid_sizing_no_defined_size()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(40f), TrackSizingFunction.Percent(0.5f), Len(20f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
            Gap = GapOf(20f),
        };
        AssertSizes(gridStyle, null, null, AutoRepeatStrategy.MinRepetitionsThatDoOverflow, 3, 1, 1, 1);
    }

    [Fact]
    public void explicit_grid_sizing_mix_repeated_and_non_repeated()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(140f, 100f),
            GridTemplateColumns = { Len(20f), Repeat(RepetitionCount.AutoFill, Len(40f)) },
            GridTemplateRows = { Len(40f), Repeat(RepetitionCount.AutoFill, Len(20f)) },
            Gap = GapOf(20f),
        };
        AssertSizes(gridStyle, 140f, 100f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 3, 2, 2, 1);
    }

    [Fact]
    public void explicit_grid_sizing_mix_with_padding()
    {
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Size = Size.FromLengths(120f, 120f),
            Padding = new Rect<LengthPercentage>(
                LengthPercentage.Length(10f), LengthPercentage.Length(10f), LengthPercentage.Length(20f), LengthPercentage.Length(20f)),
            GridTemplateColumns = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
            GridTemplateRows = { Repeat(RepetitionCount.AutoFill, Len(20f)) },
        };
        // The inner container size excludes the 40px horizontal and vertical padding
        AssertSizes(gridStyle, 100f, 80f, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, 5, 4, 5, 4);
    }

    [Fact]
    public void auto_repeat_clamping_preserves_template_source_order()
    {
        Style autoRepeatFirst = new()
        {
            Display = Display.Grid,
            GridTemplateColumns =
            {
                Repeat(RepetitionCount.AutoFill, Len(2f)),
                Repeat(RepetitionCount.Count(10_000), Len(37f)),
            },
        };
        (ushort repetitions, ushort trackCount) =
            ComputeSize(autoRepeatFirst, null, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, AbsoluteAxis.Horizontal);
        Assert.Equal((1, 10_000), (repetitions, trackCount));

        List<GridTrack> tracks = new();
        ExplicitGrid.InitializeGridTracks(
            tracks, TrackCounts.FromRaw(0, trackCount, 0), autoRepeatFirst, AbsoluteAxis.Horizontal, repetitions, _ => false);
        Assert.Equal(MinTrackSizingFunction.Length(2f), tracks[1].MinTrackSizingFunction);
        Assert.Equal(MinTrackSizingFunction.Length(37f), tracks[3].MinTrackSizingFunction);

        Style autoRepeatLast = new()
        {
            Display = Display.Grid,
            GridTemplateColumns =
            {
                Repeat(RepetitionCount.Count(10_000), Len(37f)),
                Repeat(RepetitionCount.AutoFill, Len(2f)),
            },
        };
        (repetitions, trackCount) =
            ComputeSize(autoRepeatLast, null, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, AbsoluteAxis.Horizontal);
        Assert.Equal((0, 10_000), (repetitions, trackCount));
    }

    [Fact]
    public void explicit_track_count_accumulation_saturates()
    {
        TrackSizingFunction[] repeatedTracks = Enumerable.Repeat(Len(1f), 32_769).ToArray();
        Style gridStyle = new()
        {
            Display = Display.Grid,
            GridTemplateColumns =
            {
                Repeat(RepetitionCount.Count(ushort.MaxValue), repeatedTracks),
                Repeat(RepetitionCount.Count(ushort.MaxValue), repeatedTracks),
                Repeat(RepetitionCount.AutoFill, Len(1f)),
            },
        };
        (ushort, ushort) result = ComputeSize(gridStyle, null, AutoRepeatStrategy.MaxRepetitionsThatDoNotOverflow, AbsoluteAxis.Horizontal);
        Assert.Equal((0, 10_000), result);
    }

    [Fact]
    public void test_initialize_grid_tracks()
    {
        MinTrackSizingFunction minpx0 = MinTrackSizingFunction.Length(0f);
        MinTrackSizingFunction minpx20 = MinTrackSizingFunction.Length(20f);
        MinTrackSizingFunction minpx100 = MinTrackSizingFunction.Length(100f);

        MaxTrackSizingFunction maxpx0 = MaxTrackSizingFunction.Length(0f);
        MaxTrackSizingFunction maxpx20 = MaxTrackSizingFunction.Length(20f);
        MaxTrackSizingFunction maxpx100 = MaxTrackSizingFunction.Length(100f);

        MinTrackSizingFunction minAuto = MinTrackSizingFunction.Auto;
        MaxTrackSizingFunction maxAuto = MaxTrackSizingFunction.Auto;

        // Setup test
        Style gridStyle = new()
        {
            Display = Display.Grid,
            Gap = GapOf(20f),
            GridTemplateColumns =
            {
                Len(100f),
                TrackSizingFunction.MinMax(MinTrackSizingFunction.Length(100f), MaxTrackSizingFunction.Fr(2f)),
                TrackSizingFunction.Fr(1f),
            },
            GridAutoColumns = { TrackSizingFunction.Auto, Len(100f) },
        };
        TrackCounts trackCounts = TrackCounts.FromRaw(3, (ushort)gridStyle.GridTemplateColumns.Count, 3);

        // Call function
        List<GridTrack> tracks = new();
        ExplicitGrid.InitializeGridTracks(tracks, trackCounts, gridStyle, AbsoluteAxis.Horizontal, 0, _ => false);

        // Assertions
        (GridTrackKind Kind, MinTrackSizingFunction Min, MaxTrackSizingFunction Max)[] expected =
        {
            // Gutter
            (GridTrackKind.Gutter, minpx0, maxpx0),
            // Negative implicit tracks
            (GridTrackKind.Track, minpx100, maxpx100),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minAuto, maxAuto),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minpx100, maxpx100),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            // Explicit tracks
            (GridTrackKind.Track, minpx100, maxpx100),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minpx100, MaxTrackSizingFunction.Fr(2f)), // Note: separate min-max functions
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minAuto, MaxTrackSizingFunction.Fr(1f)), // Note: min sizing function of flex sizing functions is AUTO
            (GridTrackKind.Gutter, minpx20, maxpx20),
            // Positive implicit tracks
            (GridTrackKind.Track, minAuto, maxAuto),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minpx100, maxpx100),
            (GridTrackKind.Gutter, minpx20, maxpx20),
            (GridTrackKind.Track, minAuto, maxAuto),
            (GridTrackKind.Gutter, minpx0, maxpx0),
        };

        Assert.Equal(expected.Length, tracks.Count);
        for (int idx = 0; idx < expected.Length; idx++)
        {
            Assert.True(expected[idx].Kind == tracks[idx].Kind, $"Track {idx} (0-based index) kind");
            Assert.True(expected[idx].Min == tracks[idx].MinTrackSizingFunction, $"Track {idx} (0-based index) min");
            Assert.True(expected[idx].Max == tracks[idx].MaxTrackSizingFunction, $"Track {idx} (0-based index) max");
        }
    }
}
