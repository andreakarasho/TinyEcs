using System.Reflection;

namespace TaffySharp.Tests.Unit;

/// <summary>Port of upstream src/compute/grid/util/test_helpers.rs (shared by the grid unit tests).</summary>
internal static class GridTestHelpers
{
    /// <summary>Create a GridItem (with start alignment) for each (index, style) pair, as compute_grid_layout does.</summary>
    public static List<GridItem> GridItems(IEnumerable<(int Index, Style Style)> children) =>
        children
            .Select(c => GridItem.NewWithStyleAndOrder(new NodeId((ulong)c.Index), c.Style, AlignItems.Start, AlignItems.Start, (uint)c.Index))
            .ToList();

    /// <summary>Resolve the named lines of the child styles and convert them to origin-zero coordinates.</summary>
    public static List<InBothAbsAxis<Line<GenericGridPlacement<OriginZeroLine>>>> ResolveNamedLines(
        IEnumerable<Style> childStyles, NamedLineResolver nameResolver, ushort explicitColCount, ushort explicitRowCount) =>
        childStyles
            .Select(style => new InBothAbsAxis<Line<GenericGridPlacement<OriginZeroLine>>>(
                nameResolver.ResolveColumnNames(style.GridColumn).IntoOriginZero(explicitColCount),
                nameResolver.ResolveRowNames(style.GridRow).IntoOriginZero(explicitRowCount)))
            .ToList();

    public static NamedLineResolver Resolver(ushort explicitColCount, ushort explicitRowCount)
    {
        NamedLineResolver nameResolver = NamedLineResolver.New(Style.Default, 0, 0);
        nameResolver.SetExplicitColumnCount(explicitColCount);
        nameResolver.SetExplicitRowCount(explicitRowCount);
        return nameResolver;
    }

    /// <summary>Rust <c>(col_start, col_end, row_start, row_end).into_grid_child()</c>.</summary>
    public static Style GridChild(GridPlacement colStart, GridPlacement colEnd, GridPlacement rowStart, GridPlacement rowEnd) => new()
    {
        Display = Display.Grid,
        GridColumn = new Line<GridPlacement>(colStart, colEnd),
        GridRow = new Line<GridPlacement>(rowStart, rowEnd),
    };

    public static GridPlacement L(short index) => GridPlacement.Line(index);

    public static GridPlacement S(ushort span) => GridPlacement.Span(span);

    public static GridPlacement A => GridPlacement.Auto;

    /// <summary>Invoke a private static method of a src type (for upstream tests of private helpers).</summary>
    public static T InvokePrivate<T>(Type type, string name, params object[] args)
    {
        MethodInfo method = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"{type.Name}.{name} not found");
        return (T)method.Invoke(null, args)!;
    }
}

// Port of the unit tests in upstream src/compute/grid/placement.rs.
public class GridPlacementTests
{
    private static GridPlacement L(short index) => GridTestHelpers.L(index);

    private static GridPlacement S(ushort span) => GridTestHelpers.S(span);

    private static GridPlacement A => GridTestHelpers.A;

    private static Style Child(GridPlacement colStart, GridPlacement colEnd, GridPlacement rowStart, GridPlacement rowEnd) =>
        GridTestHelpers.GridChild(colStart, colEnd, rowStart, rowEnd);

    private static void PlacementTestRunner(
        ushort explicitColCount,
        ushort explicitRowCount,
        (int Id, Style Style, (short, short, short, short) Expected)[] children,
        TrackCounts expectedColCounts,
        TrackCounts expectedRowCounts,
        GridAutoFlow flow)
    {
        // Setup test
        NamedLineResolver nameResolver = GridTestHelpers.Resolver(explicitColCount, explicitRowCount);
        List<GridItem> items = GridTestHelpers.GridItems(children.Select(c => (c.Id, c.Style)));
        var placements = GridTestHelpers.ResolveNamedLines(children.Select(c => c.Style), nameResolver, explicitColCount, explicitRowCount);
        (TrackCounts estCols, TrackCounts estRows) = ImplicitGrid.ComputeGridSizeEstimate(explicitColCount, explicitRowCount, placements);
        CellOccupancyMatrix cellOccupancyMatrix = CellOccupancyMatrix.WithTrackCounts(estCols, estRows);

        // Run placement algorithm
        Placement.PlaceGridItems(cellOccupancyMatrix, items, placements, flow);

        // Assert that each item has been placed in the right location (items are in the same order as children)
        Assert.Equal(children.Length, items.Count);
        for (int idx = 0; idx < children.Length; idx++)
        {
            GridItem item = items[idx];
            Assert.Equal(new NodeId((ulong)children[idx].Id), item.Node);
            (short, short, short, short) actual = (item.Column.Start.Value, item.Column.End.Value, item.Row.Start.Value, item.Row.End.Value);
            Assert.True(children[idx].Expected == actual, $"Item {idx} (0-indexed): expected {children[idx].Expected}, got {actual}");
        }

        // Assert that the correct number of implicit rows have been generated
        Assert.Equal(expectedRowCounts, cellOccupancyMatrix.TrackCountsFor(AbsoluteAxis.Vertical));
        Assert.Equal(expectedColCounts, cellOccupancyMatrix.TrackCountsFor(AbsoluteAxis.Horizontal));
    }

    [Fact]
    public void test_only_fixed_placement()
    {
        PlacementTestRunner(2, 2, new[]
        {
            // node, style (grid coords), expected_placement (oz coords)
            (1, Child(L(1), A, L(1), A), ((short)0, (short)1, (short)0, (short)1)),
            (2, Child(L(-4), A, L(-3), A), ((short)-1, (short)0, (short)0, (short)1)),
            (3, Child(L(-3), A, L(-4), A), ((short)0, (short)1, (short)-1, (short)0)),
            (4, Child(L(3), S(2), L(5), A), ((short)2, (short)4, (short)4, (short)5)),
        }, TrackCounts.FromRaw(1, 2, 2), TrackCounts.FromRaw(1, 2, 3), GridAutoFlow.Row);
    }

    [Fact]
    public void test_placement_spanning_origin()
    {
        PlacementTestRunner(2, 2, new[]
        {
            (1, Child(L(-1), L(-1), L(-1), L(-1)), ((short)2, (short)3, (short)2, (short)3)),
            (2, Child(L(-1), S(2), L(-1), S(2)), ((short)2, (short)4, (short)2, (short)4)),
            (3, Child(L(-4), L(-4), L(-4), L(-4)), ((short)-1, (short)0, (short)-1, (short)0)),
            (4, Child(L(-4), S(2), L(-4), S(2)), ((short)-1, (short)1, (short)-1, (short)1)),
        }, TrackCounts.FromRaw(1, 2, 2), TrackCounts.FromRaw(1, 2, 2), GridAutoFlow.Row);
    }

    [Fact]
    public void test_only_auto_placement_row_flow()
    {
        Style autoChild = Child(A, A, A, A);
        PlacementTestRunner(2, 2, new[]
        {
            (1, autoChild.Clone(), ((short)0, (short)1, (short)0, (short)1)),
            (2, autoChild.Clone(), ((short)1, (short)2, (short)0, (short)1)),
            (3, autoChild.Clone(), ((short)0, (short)1, (short)1, (short)2)),
            (4, autoChild.Clone(), ((short)1, (short)2, (short)1, (short)2)),
            (5, autoChild.Clone(), ((short)0, (short)1, (short)2, (short)3)),
            (6, autoChild.Clone(), ((short)1, (short)2, (short)2, (short)3)),
            (7, autoChild.Clone(), ((short)0, (short)1, (short)3, (short)4)),
            (8, autoChild.Clone(), ((short)1, (short)2, (short)3, (short)4)),
        }, TrackCounts.FromRaw(0, 2, 0), TrackCounts.FromRaw(0, 2, 2), GridAutoFlow.Row);
    }

    [Fact]
    public void test_only_auto_placement_column_flow()
    {
        Style autoChild = Child(A, A, A, A);
        PlacementTestRunner(2, 2, new[]
        {
            (1, autoChild.Clone(), ((short)0, (short)1, (short)0, (short)1)),
            (2, autoChild.Clone(), ((short)0, (short)1, (short)1, (short)2)),
            (3, autoChild.Clone(), ((short)1, (short)2, (short)0, (short)1)),
            (4, autoChild.Clone(), ((short)1, (short)2, (short)1, (short)2)),
            (5, autoChild.Clone(), ((short)2, (short)3, (short)0, (short)1)),
            (6, autoChild.Clone(), ((short)2, (short)3, (short)1, (short)2)),
            (7, autoChild.Clone(), ((short)3, (short)4, (short)0, (short)1)),
            (8, autoChild.Clone(), ((short)3, (short)4, (short)1, (short)2)),
        }, TrackCounts.FromRaw(0, 2, 2), TrackCounts.FromRaw(0, 2, 0), GridAutoFlow.Column);
    }

    [Fact]
    public void test_oversized_item()
    {
        PlacementTestRunner(2, 2, new[]
        {
            (1, Child(S(5), A, A, A), ((short)0, (short)5, (short)0, (short)1)),
        }, TrackCounts.FromRaw(0, 2, 3), TrackCounts.FromRaw(0, 2, 0), GridAutoFlow.Row);
    }

    [Fact]
    public void test_fixed_in_secondary_axis()
    {
        PlacementTestRunner(2, 2, new[]
        {
            (1, Child(S(2), A, L(1), A), ((short)0, (short)2, (short)0, (short)1)),
            (2, Child(A, A, L(2), A), ((short)0, (short)1, (short)1, (short)2)),
            (3, Child(A, A, L(1), A), ((short)2, (short)3, (short)0, (short)1)),
            (4, Child(A, A, L(4), A), ((short)0, (short)1, (short)3, (short)4)),
        }, TrackCounts.FromRaw(0, 2, 1), TrackCounts.FromRaw(0, 2, 2), GridAutoFlow.Row);
    }

    [Fact]
    public void test_definite_in_secondary_axis_with_fully_definite_negative()
    {
        PlacementTestRunner(2, 2, new[]
        {
            (2, Child(A, A, L(2), A), ((short)0, (short)1, (short)1, (short)2)),
            (1, Child(L(-4), A, L(2), A), ((short)-1, (short)0, (short)1, (short)2)),
            (3, Child(A, A, L(1), A), ((short)-1, (short)0, (short)0, (short)1)),
        }, TrackCounts.FromRaw(1, 2, 0), TrackCounts.FromRaw(0, 2, 0), GridAutoFlow.Row);
    }

    [Fact]
    public void test_dense_packing_algorithm()
    {
        PlacementTestRunner(4, 4, new[]
        {
            (1, Child(L(2), A, L(1), A), ((short)1, (short)2, (short)0, (short)1)), // Definitely positioned in column 2
            (2, Child(S(2), A, A, A), ((short)2, (short)4, (short)0, (short)1)), // Spans 2 columns, so positioned after item 1
            (3, Child(A, A, A, A), ((short)0, (short)1, (short)0, (short)1)), // Spans 1 column, so should be positioned before item 1
        }, TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0), GridAutoFlow.RowDense);
    }

    [Fact]
    public void test_sparse_packing_algorithm()
    {
        PlacementTestRunner(4, 4, new[]
        {
            (1, Child(A, S(3), A, A), ((short)0, (short)3, (short)0, (short)1)), // Width 3
            (2, Child(A, S(3), A, A), ((short)0, (short)3, (short)1, (short)2)), // Width 3 (wraps to next row)
            (3, Child(A, S(1), A, A), ((short)3, (short)4, (short)1, (short)2)), // Width 1 (uses second row as we're already on it)
        }, TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0), GridAutoFlow.Row);
    }

    [Fact]
    public void test_auto_placement_in_negative_tracks()
    {
        PlacementTestRunner(2, 2, new[]
        {
            (1, Child(L(-5), A, L(1), A), ((short)-2, (short)-1, (short)0, (short)1)), // Row 1. Definitely positioned in column -2
            (2, Child(A, A, L(2), A), ((short)-2, (short)-1, (short)1, (short)2)), // Row 2. Auto positioned in column -2
            (3, Child(A, A, A, A), ((short)-1, (short)0, (short)0, (short)1)), // Row 1. Auto positioned in column -1
        }, TrackCounts.FromRaw(2, 2, 0), TrackCounts.FromRaw(0, 2, 0), GridAutoFlow.RowDense);
    }

    [Fact]
    public void test_overlarge_placement_is_clamped()
    {
        const ushort explicitColCount = 9_000;
        const ushort explicitRowCount = 0;
        Style style = Child(L(-19_005), A, A, A);
        NamedLineResolver nameResolver = GridTestHelpers.Resolver(explicitColCount, explicitRowCount);
        List<GridItem> items = GridTestHelpers.GridItems(new[] { (0, style) });
        var placements = GridTestHelpers.ResolveNamedLines(new[] { style }, nameResolver, explicitColCount, explicitRowCount);
        (TrackCounts estCols, TrackCounts estRows) = ImplicitGrid.ComputeGridSizeEstimate(explicitColCount, explicitRowCount, placements);
        CellOccupancyMatrix cellOccupancyMatrix = CellOccupancyMatrix.WithTrackCounts(estCols, estRows);
        Placement.PlaceGridItems(cellOccupancyMatrix, items, placements, GridAutoFlow.Row);
        Assert.Equal(new Line<OriginZeroLine>(new OriginZeroLine(-10_000), new OriginZeroLine(-9_999)), items[0].Column);
    }

    [Fact]
    public void auto_placement_cursor_saturates_at_integer_bounds()
    {
        OriginZeroLine result = GridTestHelpers.InvokePrivate<OriginZeroLine>(
            typeof(Placement), "AdvancePosition", new OriginZeroLine(short.MaxValue));
        Assert.Equal(new OriginZeroLine(short.MaxValue), result);
    }

    [Fact]
    public void indefinite_spans_saturate_at_integer_bounds()
    {
        Line<OriginZeroLine> result = GridTestHelpers.InvokePrivate<Line<OriginZeroLine>>(
            typeof(Placement), "ResolveIndefiniteGridSpan", new OriginZeroLine(short.MaxValue), (ushort)1);
        Assert.Equal(new Line<OriginZeroLine>(new OriginZeroLine(short.MaxValue), new OriginZeroLine(short.MaxValue)), result);
    }
}
