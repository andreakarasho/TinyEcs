namespace TaffySharp.Tests.Unit;

// Port of `mod expand_tests` in upstream src/style/dimension.rs.
// The C# port has no `Expanded*` enums; the round trip goes through the raw CompactLength
// (`Raw` / `FromRaw`), which is the representation `expand()` decodes upstream.
public class DimensionTests
{
    [Fact]
    public void length_percentage_round_trips()
    {
        LengthPercentage[] cases = { LengthPercentage.Length(12f), LengthPercentage.Percent(0.5f), LengthPercentage.Zero };
        foreach (LengthPercentage value in cases)
        {
            Assert.Equal(value, LengthPercentage.FromRaw(value.Raw));
        }

        Assert.Equal(CompactLength.LengthTag, LengthPercentage.Length(3f).Raw.Tag);
        Assert.Equal(3f, LengthPercentage.Length(3f).Raw.Value);
        Assert.Equal(CompactLength.PercentTag, LengthPercentage.Percent(0.25f).Raw.Tag);
        Assert.Equal(0.25f, LengthPercentage.Percent(0.25f).Raw.Value);
    }

    [Fact]
    public void length_percentage_auto_round_trips()
    {
        LengthPercentageAuto[] cases = { LengthPercentageAuto.Length(12f), LengthPercentageAuto.Percent(0.5f), LengthPercentageAuto.Auto };
        foreach (LengthPercentageAuto value in cases)
        {
            Assert.Equal(value, LengthPercentageAuto.FromRaw(value.Raw));
        }

        Assert.True(LengthPercentageAuto.Auto.IsAuto());
        Assert.Equal(CompactLength.AutoTag, LengthPercentageAuto.Auto.Raw.Tag);
    }

    [Fact]
    public void dimension_round_trips_all_keywords()
    {
        Dimension[] cases =
        {
            Dimension.Length(12f),
            Dimension.Percent(0.5f),
            Dimension.Auto,
            Dimension.MinContent,
            Dimension.MaxContent,
            Dimension.FitContentPx(30f),
            Dimension.FitContentPercent(0.75f),
            Dimension.FitContent,
            Dimension.Stretch,
            Dimension.Content,
        };
        foreach (Dimension value in cases)
        {
            Assert.Equal(value, Dimension.FromRaw(value.Raw));
        }

        // All ten values are distinct
        Assert.Equal(cases.Length, cases.Distinct().Count());
        Assert.Equal(CompactLength.FitContentPxTag, Dimension.FitContentPx(30f).Tag);
        Assert.Equal(30f, Dimension.FitContentPx(30f).Value);
        Assert.True(Dimension.Content.IsContent());
    }

    [Fact]
    public void calc_round_trips()
    {
        object handle = new();
        Assert.Same(handle, LengthPercentage.Calc(handle).Raw.CalcValue);
        Assert.True(LengthPercentage.Calc(handle).Raw.IsPlainCalc());
        Assert.Equal(LengthPercentage.Calc(handle), LengthPercentage.FromRaw(CompactLength.Calc(handle)));
        Assert.Same(handle, Dimension.Calc(handle).CalcValue);
        Assert.True(Dimension.Calc(handle).Raw.IsPlainCalc());
        Assert.Same(handle, Dimension.FitContentCalc(handle).CalcValue);
        Assert.True(Dimension.FitContentCalc(handle).IsFitContentCalc());
        Assert.Equal(Dimension.FitContentCalc(handle), Dimension.FromRaw(CompactLength.FitContentCalc(handle)));
        Assert.Same(handle, LengthPercentageAuto.Calc(handle).Raw.CalcValue);
        Assert.True(LengthPercentageAuto.Calc(handle).Raw.IsPlainCalc());
    }

    // Boundary probe (not upstream): the widening conversions keep the raw value.
    [Fact]
    public void widening_conversions_preserve_value()
    {
        object handle = new();
        Dimension fromLp = LengthPercentage.Percent(0.5f);
        Dimension fromLpa = LengthPercentageAuto.Auto;
        LengthPercentageAuto lpaFromLp = LengthPercentage.Calc(handle);
        Assert.Equal(Dimension.Percent(0.5f), fromLp);
        Assert.Equal(Dimension.Auto, fromLpa);
        Assert.Equal(LengthPercentageAuto.Calc(handle), lpaFromLp);
    }
}
