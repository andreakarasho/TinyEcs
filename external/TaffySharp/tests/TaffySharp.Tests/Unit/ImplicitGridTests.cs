namespace TaffySharp.Tests.Unit;

// Port of the unit tests in upstream src/compute/grid/implicit_grid.rs.
public class ImplicitGridTests
{
    private static GridPlacement L(short index) => GridTestHelpers.L(index);

    private static GridPlacement S(ushort span) => GridTestHelpers.S(span);

    private static GridPlacement A => GridTestHelpers.A;

    // child_min_line_max_line_span is private in the port, so it is reached via reflection.
    private static (OriginZeroLine Min, OriginZeroLine Max, ushort Span) ChildMinLineMaxLineSpan(Line<GridPlacement> line, ushort explicitTrackCount) =>
        GridTestHelpers.InvokePrivate<(OriginZeroLine, OriginZeroLine, ushort)>(
            typeof(ImplicitGrid), "ChildMinLineMaxLineSpan", line.IntoOriginZeroIgnoringNamed(explicitTrackCount));

    [Fact]
    public void child_min_max_line_auto()
    {
        (OriginZeroLine minCol, OriginZeroLine maxCol, ushort span) = ChildMinLineMaxLineSpan(new Line<GridPlacement>(L(5), S(6)), 6);
        Assert.Equal(new OriginZeroLine(4), minCol);
        Assert.Equal(new OriginZeroLine(10), maxCol);
        Assert.Equal(1, span);
    }

    [Fact]
    public void child_min_max_line_negative_track()
    {
        (OriginZeroLine minCol, OriginZeroLine maxCol, ushort span) = ChildMinLineMaxLineSpan(new Line<GridPlacement>(L(-5), S(3)), 6);
        Assert.Equal(new OriginZeroLine(2), minCol);
        Assert.Equal(new OriginZeroLine(5), maxCol);
        Assert.Equal(1, span);
    }

    private static (TrackCounts Inline, TrackCounts Block) Estimate(ushort explicitColCount, ushort explicitRowCount, Style[] childStyles)
    {
        NamedLineResolver nameResolver = GridTestHelpers.Resolver(explicitColCount, explicitRowCount);
        var placements = GridTestHelpers.ResolveNamedLines(childStyles, nameResolver, explicitColCount, explicitRowCount);
        return ImplicitGrid.ComputeGridSizeEstimate(explicitColCount, explicitRowCount, placements);
    }

    [Fact]
    public void explicit_grid_sizing_with_children()
    {
        const ushort explicitColCount = 6;
        const ushort explicitRowCount = 8;
        Style[] childStyles =
        {
            GridTestHelpers.GridChild(L(1), S(2), L(2), A),
            GridTestHelpers.GridChild(L(-4), A, L(-2), A),
        };
        (TrackCounts inline, TrackCounts block) = Estimate(explicitColCount, explicitRowCount, childStyles);
        Assert.Equal(0, inline.NegativeImplicit);
        Assert.Equal(explicitColCount, inline.Explicit);
        Assert.Equal(0, inline.PositiveImplicit);
        Assert.Equal(0, block.NegativeImplicit);
        Assert.Equal(explicitRowCount, block.Explicit);
        Assert.Equal(0, block.PositiveImplicit);
    }

    [Fact]
    public void negative_implicit_grid_sizing()
    {
        const ushort explicitColCount = 4;
        const ushort explicitRowCount = 4;
        Style[] childStyles =
        {
            GridTestHelpers.GridChild(L(-6), S(2), L(-8), A),
            GridTestHelpers.GridChild(L(4), A, L(3), A),
        };
        (TrackCounts inline, TrackCounts block) = Estimate(explicitColCount, explicitRowCount, childStyles);
        Assert.Equal(1, inline.NegativeImplicit);
        Assert.Equal(explicitColCount, inline.Explicit);
        Assert.Equal(0, inline.PositiveImplicit);
        Assert.Equal(3, block.NegativeImplicit);
        Assert.Equal(explicitRowCount, block.Explicit);
        Assert.Equal(0, block.PositiveImplicit);
    }
}
