using System.Reflection;

namespace TaffySharp.Tests.Unit;

// Port of the unit tests in upstream src/compute/grid/types/cell_occupancy.rs.
// Not ported: the `intervals.spilled()` assertion (Rust SmallVec inline-storage detail, no C# counterpart).
public class CellOccupancyTests
{
    private const CellOccupancyState AutoPlaced = CellOccupancyState.AutoPlaced;
    private const CellOccupancyState DefinitelyPlaced = CellOccupancyState.DefinitelyPlaced;
    private const AbsoluteAxis Horizontal = AbsoluteAxis.Horizontal;
    private const AbsoluteAxis Vertical = AbsoluteAxis.Vertical;

    private static OccupiedInterval Interval(short start, short end, CellOccupancyState state) => new(start, end, state);

    private static void AssertIntervals(TrackIntervals track, params OccupiedInterval[] expected) =>
        Assert.Equal(expected, track.Intervals.ToArray());

    private static Line<OriginZeroLine> Line(short start, short end) => new(new OriginZeroLine(start), new OriginZeroLine(end));

    private static OriginZeroLine Oz(short value) => new(value);

    private static bool LineAreaIsUnoccupied(CellOccupancyMatrix matrix, AbsoluteAxis axis, Line<OriginZeroLine> primary, Line<OriginZeroLine> secondary) =>
        matrix.LineAreaCollisionJump(axis, primary, secondary) is null;

    // track_intervals

    [Fact]
    public void paint_merges_touching_same_state_intervals()
    {
        TrackIntervals track = new();
        track.Paint(0, 2, AutoPlaced);
        track.Paint(4, 6, AutoPlaced);
        track.Paint(2, 4, AutoPlaced);
        AssertIntervals(track, Interval(0, 6, AutoPlaced));
    }

    [Fact]
    public void paint_does_not_merge_different_states()
    {
        TrackIntervals track = new();
        track.Paint(0, 2, AutoPlaced);
        track.Paint(2, 4, DefinitelyPlaced);
        AssertIntervals(track, Interval(0, 2, AutoPlaced), Interval(2, 4, DefinitelyPlaced));
    }

    [Fact]
    public void paint_overwrites_overlapped_cells()
    {
        TrackIntervals track = new();
        track.Paint(0, 6, AutoPlaced);
        track.Paint(2, 4, DefinitelyPlaced);
        AssertIntervals(track, Interval(0, 2, AutoPlaced), Interval(2, 4, DefinitelyPlaced), Interval(4, 6, AutoPlaced));

        // Painting over everything replaces all intervals
        track.Paint(-1, 7, AutoPlaced);
        AssertIntervals(track, Interval(-1, 7, AutoPlaced));
    }

    [Fact]
    public void paint_overwrites_multiple_intervals()
    {
        TrackIntervals track = new();
        track.Paint(0, 2, AutoPlaced);
        track.Paint(3, 5, DefinitelyPlaced);
        track.Paint(6, 8, AutoPlaced);
        track.Paint(1, 7, DefinitelyPlaced);
        AssertIntervals(track, Interval(0, 1, AutoPlaced), Interval(1, 7, DefinitelyPlaced), Interval(7, 8, AutoPlaced));
    }

    [Fact]
    public void collision_extent_finds_extremal_occupied_cell()
    {
        TrackIntervals track = new();
        track.Paint(2, 4, AutoPlaced);
        track.Paint(6, 8, DefinitelyPlaced);
        // The last cell of the last overlapping interval
        Assert.Equal((short?)7, track.CollisionExtent(0, 10));
        Assert.Equal((short?)7, track.CollisionExtent(0, 7));
        Assert.Equal((short?)3, track.CollisionExtent(0, 6));
        Assert.Null(track.CollisionExtent(4, 6));
    }

    [Fact]
    public void state_at_distinguishes_occupied_intervals_and_gaps()
    {
        TrackIntervals track = new();
        track.Paint(0, 2, DefinitelyPlaced);
        track.Paint(2, 4, AutoPlaced);
        track.Paint(6, 8, AutoPlaced);
        track.Paint(8, 9, DefinitelyPlaced);
        Assert.Equal(DefinitelyPlaced, track.StateAt(0));
        Assert.Equal(AutoPlaced, track.StateAt(3));
        Assert.Equal(CellOccupancyState.Unoccupied, track.StateAt(5));
        Assert.Equal(AutoPlaced, track.StateAt(7));
        Assert.Equal(DefinitelyPlaced, track.StateAt(8));
    }

    [Fact]
    public void definitely_placed_overwrite_hides_auto_placed_cells()
    {
        TrackIntervals track = new();
        track.Paint(0, 4, AutoPlaced);
        track.Paint(2, 4, DefinitelyPlaced);
        Assert.Equal(AutoPlaced, track.StateAt(1));
        Assert.Equal(DefinitelyPlaced, track.StateAt(2));
        Assert.Equal(DefinitelyPlaced, track.StateAt(3));
    }

    // cell_occupancy_matrix

    [Fact]
    public void negative_expansion_preserves_occupancy()
    {
        CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 2, 0), TrackCounts.FromRaw(0, 2, 0));
        matrix.MarkAreaAs(Horizontal, Line(0, 1), Line(0, 1), AutoPlaced);
        // Expand by marking an area in negative tracks
        matrix.MarkAreaAs(Horizontal, Line(-2, -1), Line(-1, 0), AutoPlaced);

        Assert.Equal(TrackCounts.FromRaw(2, 2, 0), matrix.TrackCountsFor(Horizontal));
        Assert.Equal(TrackCounts.FromRaw(1, 2, 0), matrix.TrackCountsFor(Vertical));

        // Original cell still occupied at the same OriginZero coordinates
        Assert.False(LineAreaIsUnoccupied(matrix, Horizontal, Line(0, 1), Line(0, 1)));
        Assert.False(LineAreaIsUnoccupied(matrix, Horizontal, Line(-2, -1), Line(-1, 0)));
        Assert.True(LineAreaIsUnoccupied(matrix, Horizontal, Line(-1, 0), Line(0, 1)));

        // Matrix-index based queries account for the shifted origin
        Assert.True(matrix.ColumnIsOccupied(0)); // OriginZero column -2
        Assert.False(matrix.ColumnIsOccupied(1)); // OriginZero column -1
        Assert.True(matrix.ColumnIsOccupied(2)); // OriginZero column 0
        Assert.True(matrix.RowIsOccupied(0)); // OriginZero row -1
        Assert.True(matrix.RowIsOccupied(1)); // OriginZero row 0
        Assert.False(matrix.RowIsOccupied(2)); // OriginZero row 1
    }

    [Fact]
    public void auto_placed_item_only_advances_cursor_in_first_secondary_track()
    {
        foreach (AbsoluteAxis axis in new[] { Horizontal, Vertical })
        {
            CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0));
            matrix.MarkAreaAs(axis, Line(1, 3), Line(1, 4), AutoPlaced);

            Assert.Equal(Oz(3), matrix.AutoPlacementCursor(axis, Oz(1)));
            Assert.Null(matrix.AutoPlacementCursor(axis, Oz(2)));
            Assert.Null(matrix.AutoPlacementCursor(axis, Oz(3)));

            Assert.False(LineAreaIsUnoccupied(matrix, axis, Line(1, 3), Line(2, 4)));
        }
    }

    [Fact]
    public void cursors_survive_interval_merging_and_grid_expansion()
    {
        foreach (AbsoluteAxis axis in new[] { Horizontal, Vertical })
        {
            CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0));
            matrix.MarkAreaAs(axis, Line(2, 4), Line(1, 2), AutoPlaced);
            matrix.MarkAreaAs(axis, Line(4, 8), Line(0, 2), AutoPlaced);
            matrix.MarkAreaAs(axis, Line(8, 10), Line(1, 2), DefinitelyPlaced);
            matrix.MarkAreaAs(axis, Line(-3, -1), Line(-2, -1), AutoPlaced);
            matrix.MarkAreaAs(axis, Line(12, 14), Line(7, 8), AutoPlaced);
            matrix.MarkAreaAs(axis, Line(0, 1), Line(1, 2), AutoPlaced);

            Assert.Equal(Oz(4), matrix.AutoPlacementCursor(axis, Oz(1)));
            Assert.Equal(Oz(8), matrix.AutoPlacementCursor(axis, Oz(0)));
            Assert.Equal(Oz(-1), matrix.AutoPlacementCursor(axis, Oz(-2)));
            Assert.Equal(Oz(14), matrix.AutoPlacementCursor(axis, Oz(7)));
            foreach (short track in new short[] { -3, -1, 2, 8 })
            {
                Assert.Null(matrix.AutoPlacementCursor(axis, Oz(track)));
            }
        }
    }

    [Fact]
    public void alternating_spans_merge_occupancy_and_skip_the_occupied_prefix()
    {
        // track_lists is private in the port, so it is reached via reflection.
        MethodInfo trackLists = typeof(CellOccupancyMatrix).GetMethod("TrackLists", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (AbsoluteAxis axis in new[] { Horizontal, Vertical })
        {
            CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 0, 0), TrackCounts.FromRaw(0, 0, 0));
            for (short i = 0; i < 128; i++)
            {
                matrix.MarkAreaAs(axis, Line(i, (short)(i + 1)), Line((short)(i % 2), 2), AutoPlaced);
            }

            var lists = (List<TrackIntervals>)trackLists.Invoke(matrix, new object[] { axis.OtherAxis() })!;
            AssertIntervals(lists[1], Interval(0, 128, AutoPlaced));
            Assert.Equal(Oz(128), matrix.LineAreaCollisionJump(axis, Line(0, 1), Line(1, 2)));
        }
    }

    [Fact]
    public void collision_jump_returns_next_search_position()
    {
        CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0));
        matrix.MarkAreaAs(Horizontal, Line(1, 3), Line(0, 1), AutoPlaced);

        // Jump past the end of the last colliding interval
        Assert.Equal(Oz(3), matrix.LineAreaCollisionJump(Horizontal, Line(0, 2), Line(0, 1)));
        Assert.Equal(Oz(3), matrix.LineAreaCollisionJump(Horizontal, Line(0, 4), Line(0, 1)));
        // No collision in a different row
        Assert.Null(matrix.LineAreaCollisionJump(Horizontal, Line(0, 4), Line(1, 2)));
    }

    [Fact]
    public void occupied_track_jump_skips_non_empty_tracks()
    {
        CellOccupancyMatrix matrix = CellOccupancyMatrix.WithTrackCounts(TrackCounts.FromRaw(0, 4, 0), TrackCounts.FromRaw(0, 4, 0));
        matrix.MarkAreaAs(Horizontal, Line(0, 1), Line(1, 2), AutoPlaced);

        // Vertical (row) tracks: row 1 is occupied
        Assert.Equal(Oz(2), matrix.OccupiedTrackJump(Vertical, Line(0, 4)));
        Assert.Null(matrix.OccupiedTrackJump(Vertical, Line(2, 4)));
    }
}
