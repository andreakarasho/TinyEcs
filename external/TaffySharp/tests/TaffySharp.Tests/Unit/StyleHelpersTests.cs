namespace TaffySharp.Tests.Unit;

// Port of `mod repeat_fn_tests` in upstream src/style_helpers.rs.
// test_repeat_auto_fit_str / test_repeat_auto_fill_str use `repeat("auto-fit", ..)` (RepetitionCount: TryFrom<&str>),
// a string conversion the C# port does not have; they are ported with the RepetitionCount values instead.
// GridTemplateRepetition is a reference type in C#, so the repetition is compared field by field.
public class StyleHelpersTests
{
    private static readonly TrackSizingFunction[] TestVec = Array.Empty<TrackSizingFunction>();

    private static void AssertRepeat(GridTemplateComponent actual, RepetitionCount expectedCount)
    {
        Assert.False(actual.IsSingle);
        GridTemplateRepetition repetition = Assert.IsType<GridTemplateRepetition>(actual.Repetition);
        Assert.Equal(expectedCount, repetition.Count);
        Assert.Equal(TestVec, repetition.Tracks);
        Assert.Empty(repetition.LineNames);
    }

    [Fact]
    public void test_repeat_u16()
    {
        AssertRepeat(GridTemplateComponent.Repeat((ushort)123, TestVec), RepetitionCount.Count(123));
    }

    [Fact]
    public void test_repeat_auto_fit_str()
    {
        AssertRepeat(GridTemplateComponent.Repeat(RepetitionCount.AutoFit, TestVec), RepetitionCount.AutoFit);
    }

    [Fact]
    public void test_repeat_auto_fill_str()
    {
        AssertRepeat(GridTemplateComponent.Repeat(RepetitionCount.AutoFill, TestVec), RepetitionCount.AutoFill);
    }

    // Boundary probe (not upstream): upstream GridTemplateComponent derives PartialEq, so two repeat()s with the same
    // count, tracks and line names compare equal.
    [Fact]
    public void equal_repeats_compare_equal()
    {
        Assert.Equal(
            GridTemplateComponent.Repeat(new GridTemplateRepetition(RepetitionCount.Count(123), new List<TrackSizingFunction>())),
            GridTemplateComponent.Repeat((ushort)123, TestVec));
    }
}
