namespace TaffySharp.Tests.Unit;

// Port of the `#[cfg(test)] mod tests` in upstream src/style/compact_length.rs.
// The C# port supports calc() (as an object handle), so the `#[cfg(feature = "calc")]` parts are included.
// Upstream builds values from a raw tag (`from_raw_tag`); the C# constructor is private, so each tag maps to
// its public factory instead.
public class CompactLengthTests
{
    private static readonly int[] NonPercentageTags =
    {
        CompactLength.LengthTag,
        CompactLength.AutoTag,
        CompactLength.FrTag,
        CompactLength.MinContentTag,
        CompactLength.MaxContentTag,
        CompactLength.FitContentPxTag,
        CompactLength.FitContentKeywordTag,
        CompactLength.StretchTag,
        CompactLength.ContentTag,
    };

    private static readonly int[] PercentageTags = { CompactLength.PercentTag, CompactLength.FitContentPercentTag };

    private static CompactLength FromTag(int tag) => tag switch
    {
        CompactLength.LengthTag => CompactLength.Length(0f),
        CompactLength.PercentTag => CompactLength.Percent(0f),
        CompactLength.AutoTag => CompactLength.Auto,
        CompactLength.FrTag => CompactLength.Fr(0f),
        CompactLength.MinContentTag => CompactLength.MinContent,
        CompactLength.MaxContentTag => CompactLength.MaxContent,
        CompactLength.FitContentPxTag => CompactLength.FitContentPx(0f),
        CompactLength.FitContentPercentTag => CompactLength.FitContentPercent(0f),
        CompactLength.FitContentKeywordTag => CompactLength.FitContentKeyword,
        CompactLength.StretchTag => CompactLength.Stretch,
        CompactLength.ContentTag => CompactLength.Content,
        _ => throw new ArgumentOutOfRangeException(nameof(tag)),
    };

    [Fact]
    public void tags_are_unique_and_fit_in_a_byte()
    {
        List<int> all = NonPercentageTags.Concat(PercentageTags).ToList();
        all.Add(CompactLength.CalcTag);
        all.Add(CompactLength.FitContentCalcTag);
        Assert.All(all, tag => Assert.True(tag <= 0xFF));
        Assert.Equal(NonPercentageTags.Length + PercentageTags.Length + 2, all.Distinct().Count());
    }

    [Fact]
    public void non_pointer_tags_have_non_pointer_bit_set()
    {
        foreach (int tag in NonPercentageTags.Concat(PercentageTags))
        {
            Assert.NotEqual(0, tag & CompactLength.NonPointerBit);
        }

        Assert.Equal(0, CompactLength.CalcTag & CompactLength.NonPointerBit);
    }

    [Fact]
    public void keyword_bits_match_predicates()
    {
        foreach (CompactLength value in NonPercentageTags.Concat(PercentageTags).Select(FromTag))
        {
            int tag = value.Tag;
            bool isPlain = tag is CompactLength.LengthTag or CompactLength.PercentTag;
            Assert.Equal(isPlain, (tag & CompactLength.KeywordBit) == 0);
            Assert.Equal(isPlain, value.IsLengthOrPercentage());
            bool isSizingKeyword = tag is CompactLength.MinContentTag
                or CompactLength.MaxContentTag
                or CompactLength.FitContentKeywordTag
                or CompactLength.FitContentPxTag
                or CompactLength.FitContentPercentTag
                or CompactLength.StretchTag;
            Assert.Equal(isSizingKeyword, value.IsSizingKeyword());
        }

        Assert.Equal(0, CompactLength.CalcTag & CompactLength.KeywordBit);
        Assert.NotEqual(0, CompactLength.FitContentCalcTag & CompactLength.KeywordBit);
        Assert.Equal(0, CompactLength.FitContentCalcTag & CompactLength.NonPointerBit);
        Assert.NotEqual(0, CompactLength.FitContentCalcTag & CompactLength.PercentageBit);
    }

    [Fact]
    public void percentage_bit_matches_uses_percentage()
    {
        foreach (int tag in NonPercentageTags)
        {
            Assert.Equal(0, tag & CompactLength.PercentageBit);
        }

        foreach (int tag in PercentageTags)
        {
            Assert.NotEqual(0, tag & CompactLength.PercentageBit);
        }

        Assert.NotEqual(0, CompactLength.CalcTag & CompactLength.PercentageBit);

        Assert.False(CompactLength.Length(10f).UsesPercentage());
        Assert.False(CompactLength.Auto.UsesPercentage());
        Assert.False(CompactLength.Fr(1f).UsesPercentage());
        Assert.False(CompactLength.MinContent.UsesPercentage());
        Assert.False(CompactLength.MaxContent.UsesPercentage());
        Assert.False(CompactLength.FitContentPx(10f).UsesPercentage());
        Assert.False(CompactLength.FitContentKeyword.UsesPercentage());
        Assert.False(CompactLength.Stretch.UsesPercentage());
        Assert.False(CompactLength.Content.UsesPercentage());
        Assert.True(CompactLength.Percent(0.5f).UsesPercentage());
        Assert.True(CompactLength.FitContentPercent(0.5f).UsesPercentage());
    }

    [Fact]
    public void fit_content_calc_round_trips_pointer()
    {
        object handle = new();
        CompactLength value = CompactLength.FitContentCalc(handle);
        Assert.True(value.IsFitContentCalc());
        Assert.True(value.HasCalc());
        Assert.False(value.IsPlainCalc());
        Assert.True(value.IsFitContent());
        Assert.True(value.IsSizingKeyword());
        Assert.True(value.IsIntrinsic());
        Assert.True(value.IsMaxOrFitContent());
        Assert.True(value.IsMaxContentAlike());
        Assert.True(value.UsesPercentage());
        Assert.False(value.IsLengthOrPercentage());
        Assert.Same(handle, value.CalcValue);

        CompactLength calc = CompactLength.Calc(handle);
        Assert.True(calc.IsPlainCalc());
        Assert.True(calc.HasCalc());
        Assert.False(calc.IsFitContentCalc());
        Assert.False(calc.IsFitContent());
        Assert.False(calc.IsSizingKeyword());
    }

    [Fact]
    public void calc_round_trips_pointer()
    {
        object handle = 42UL;
        CompactLength value = CompactLength.Calc(handle);
        Assert.True(value.IsPlainCalc());
        Assert.True(value.UsesPercentage());
        Assert.False(value.IsLengthOrPercentage());
        Assert.False(value.IsAuto());
        Assert.False(value.IsIntrinsic());
        Assert.Same(handle, value.CalcValue);
    }

    // Boundary probes (not upstream)

    [Fact]
    public void default_is_zero_length()
    {
        Assert.Equal(CompactLength.Zero, default(CompactLength));
        Assert.True(default(CompactLength).IsZero());
        Assert.Equal(CompactLength.LengthTag, default(CompactLength).Tag);
        Assert.Equal(Dimension.Zero, default(Dimension));
        Assert.Equal(LengthPercentageAuto.Zero, default(LengthPercentageAuto));
    }

    [Fact]
    public void values_round_trip_through_tag_and_value()
    {
        float[] samples = { 0f, -0f, 1.5f, -12.25f, float.MaxValue, float.Epsilon, float.PositiveInfinity };
        foreach (float sample in samples)
        {
            Assert.Equal(sample, CompactLength.Length(sample).Value);
            Assert.Equal(sample, CompactLength.Percent(sample).Value);
            Assert.Equal(sample, CompactLength.Fr(sample).Value);
            Assert.Equal(sample, CompactLength.FitContentPx(sample).Value);
            Assert.Equal(sample, CompactLength.FitContentPercent(sample).Value);
        }

        Assert.True(float.IsNaN(CompactLength.Length(float.NaN).Value));
        Assert.Equal(CompactLength.Length(float.NaN), CompactLength.Length(float.NaN));
    }

    [Fact]
    public void calc_requires_a_handle_and_compares_by_reference()
    {
        Assert.Throws<ArgumentNullException>(() => CompactLength.Calc(null!));
        Assert.Throws<ArgumentNullException>(() => CompactLength.FitContentCalc(null!));
        object a = new();
        Assert.Equal(CompactLength.Calc(a), CompactLength.Calc(a));
        Assert.NotEqual(CompactLength.Calc(a), CompactLength.Calc(new object()));
        Assert.NotEqual(CompactLength.Calc(a), CompactLength.FitContentCalc(a));
    }

    [Fact]
    public void fit_content_wraps_length_percentage_and_calc()
    {
        object handle = new();
        Assert.Equal(CompactLength.FitContentPx(10f), CompactLength.FitContent(LengthPercentage.Length(10f)));
        Assert.Equal(CompactLength.FitContentPercent(0.5f), CompactLength.FitContent(LengthPercentage.Percent(0.5f)));
        Assert.Equal(CompactLength.FitContentCalc(handle), CompactLength.FitContent(LengthPercentage.Calc(handle)));
    }
}
