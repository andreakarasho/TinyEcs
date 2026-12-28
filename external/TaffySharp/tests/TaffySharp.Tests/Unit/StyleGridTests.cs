namespace TaffySharp.Tests.Unit;

// Port of the unit tests in upstream src/style/grid.rs.
// Skipped: grid_placement_parser_saturates_numeric_values, repetition_parser_saturates_numeric_values (CSS parser, `parse` feature not ported);
// max/min_track_sizing_function_round_trips (Expanded*TrackSizingFunction has no C# counterpart);
// track_sizing_function_calc_round_trips (`calc` feature / CalcHandle not ported).
public class StyleGridTests
{
    [Fact]
    public void repetition_track_count_saturates()
    {
        GridTemplateRepetition repetition = new(
            RepetitionCount.Count(1),
            Enumerable.Repeat(TrackSizingFunction.Auto, ushort.MaxValue + 1).ToList());
        Assert.Equal(ushort.MaxValue, repetition.TrackCount);
    }
}
