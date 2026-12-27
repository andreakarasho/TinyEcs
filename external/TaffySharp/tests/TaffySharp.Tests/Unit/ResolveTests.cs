namespace TaffySharp.Tests.Unit;

// Port of the `#[cfg(test)] mod tests` in upstream src/util/resolve.rs
public class ResolveTests
{
    private static readonly Func<object, float, float> Calc = (_, _) => 42.42f;

    // maybe_resolve_dimension

    /// <summary><c>Dimension.Auto</c> should always return <c>null</c>; the context does not affect the outcome.</summary>
    [Fact]
    public void maybe_resolve_dimension_resolve_auto()
    {
        Assert.Null(Dimension.Auto.MaybeResolve(null, Calc));
        Assert.Null(Dimension.Auto.MaybeResolve(5f, Calc));
        Assert.Null(Dimension.Auto.MaybeResolve(-5f, Calc));
        Assert.Null(Dimension.Auto.MaybeResolve(0f, Calc));
    }

    /// <summary><c>Dimension.Length</c> should always return the inner absolute length.</summary>
    [Fact]
    public void maybe_resolve_dimension_resolve_length()
    {
        Assert.Equal(1f, Dimension.Length(1f).MaybeResolve(null, Calc));
        Assert.Equal(1f, Dimension.Length(1f).MaybeResolve(5f, Calc));
        Assert.Equal(1f, Dimension.Length(1f).MaybeResolve(-5f, Calc));
        Assert.Equal(1f, Dimension.Length(1f).MaybeResolve(0f, Calc));
    }

    /// <summary><c>Dimension.Percent</c> returns <c>null</c> without a context, otherwise percent * context.</summary>
    [Fact]
    public void maybe_resolve_dimension_resolve_percent()
    {
        Assert.Null(Dimension.Percent(1f).MaybeResolve(null, Calc));
        Assert.Equal(5f, Dimension.Percent(1f).MaybeResolve(5f, Calc));
        Assert.Equal(-5f, Dimension.Percent(1f).MaybeResolve(-5f, Calc));
        Assert.Equal(50f, Dimension.Percent(1f).MaybeResolve(50f, Calc));
    }

    // maybe_resolve_size_dimension

    private static Size<Dimension> AutoSize => new(Dimension.Auto, Dimension.Auto);

    [Fact]
    public void maybe_resolve_size_dimension_maybe_resolve_auto()
    {
        Assert.Equal(Size.None, AutoSize.MaybeResolve(Size.None, Calc));
        Assert.Equal(Size.None, AutoSize.MaybeResolve(Size.New(5f, 5f), Calc));
        Assert.Equal(Size.None, AutoSize.MaybeResolve(Size.New(-5f, -5f), Calc));
        Assert.Equal(Size.None, AutoSize.MaybeResolve(Size.New(0f, 0f), Calc));
    }

    [Fact]
    public void maybe_resolve_size_dimension_maybe_resolve_length()
    {
        Assert.Equal(Size.New(5f, 5f), Size.FromLengths(5f, 5f).MaybeResolve(Size.None, Calc));
        Assert.Equal(Size.New(5f, 5f), Size.FromLengths(5f, 5f).MaybeResolve(Size.New(5f, 5f), Calc));
        Assert.Equal(Size.New(5f, 5f), Size.FromLengths(5f, 5f).MaybeResolve(Size.New(-5f, -5f), Calc));
        Assert.Equal(Size.New(5f, 5f), Size.FromLengths(5f, 5f).MaybeResolve(Size.New(0f, 0f), Calc));
    }

    [Fact]
    public void maybe_resolve_size_dimension_maybe_resolve_percent()
    {
        Assert.Equal(Size.None, Size.FromPercent(5f, 5f).MaybeResolve(Size.None, Calc));
        Assert.Equal(Size.New(25f, 25f), Size.FromPercent(5f, 5f).MaybeResolve(Size.New(5f, 5f), Calc));
        Assert.Equal(Size.New(-25f, -25f), Size.FromPercent(5f, 5f).MaybeResolve(Size.New(-5f, -5f), Calc));
        Assert.Equal(Size.New(0f, 0f), Size.FromPercent(5f, 5f).MaybeResolve(Size.New(0f, 0f), Calc));
    }

    // resolve_or_zero_dimension_to_option_f32

    [Fact]
    public void resolve_or_zero_dimension_to_option_f32_resolve_or_zero_auto()
    {
        Assert.Equal(0f, Dimension.Auto.ResolveOrZero(null, Calc));
        Assert.Equal(0f, Dimension.Auto.ResolveOrZero(5f, Calc));
        Assert.Equal(0f, Dimension.Auto.ResolveOrZero(-5f, Calc));
        Assert.Equal(0f, Dimension.Auto.ResolveOrZero(0f, Calc));
    }

    [Fact]
    public void resolve_or_zero_dimension_to_option_f32_resolve_or_zero_length()
    {
        Assert.Equal(5f, Dimension.Length(5f).ResolveOrZero(null, Calc));
        Assert.Equal(5f, Dimension.Length(5f).ResolveOrZero(5f, Calc));
        Assert.Equal(5f, Dimension.Length(5f).ResolveOrZero(-5f, Calc));
        Assert.Equal(5f, Dimension.Length(5f).ResolveOrZero(0f, Calc));
    }

    [Fact]
    public void resolve_or_zero_dimension_to_option_f32_resolve_or_zero_percent()
    {
        Assert.Equal(0f, Dimension.Percent(5f).ResolveOrZero(null, Calc));
        Assert.Equal(25f, Dimension.Percent(5f).ResolveOrZero(5f, Calc));
        Assert.Equal(-25f, Dimension.Percent(5f).ResolveOrZero(-5f, Calc));
        Assert.Equal(0f, Dimension.Percent(5f).ResolveOrZero(0f, Calc));
    }

    // resolve_or_zero_rect_dimension_to_rect

    private static Rect<Dimension> AutoRect => new(Dimension.Auto, Dimension.Auto, Dimension.Auto, Dimension.Auto);

    private static Rect<float> RectOf(float v) => new(v, v, v, v);

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_resolve_or_zero_auto()
    {
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(Size.None, Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(Size.New(5f, 5f), Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(Size.New(-5f, -5f), Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(Size.New(0f, 0f), Calc));
    }

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_resolve_or_zero_length()
    {
        Rect<Dimension> rect = Rect.FromLength(5f, 5f, 5f, 5f);
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(Size.None, Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(Size.New(5f, 5f), Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(Size.New(-5f, -5f), Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(Size.New(0f, 0f), Calc));
    }

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_resolve_or_zero_percent()
    {
        Rect<Dimension> rect = Rect.FromPercent(5f, 5f, 5f, 5f);
        Assert.Equal(Rect.Zero, rect.ResolveOrZero(Size.None, Calc));
        Assert.Equal(RectOf(25f), rect.ResolveOrZero(Size.New(5f, 5f), Calc));
        Assert.Equal(RectOf(-25f), rect.ResolveOrZero(Size.New(-5f, -5f), Calc));
        Assert.Equal(Rect.Zero, rect.ResolveOrZero(Size.New(0f, 0f), Calc));
    }

    // resolve_or_zero_rect_dimension_to_rect_f32_via_option

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_f32_via_option_resolve_or_zero_auto()
    {
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(null, Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(5f, Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(-5f, Calc));
        Assert.Equal(Rect.Zero, AutoRect.ResolveOrZero(0f, Calc));
    }

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_f32_via_option_resolve_or_zero_length()
    {
        Rect<Dimension> rect = Rect.FromLength(5f, 5f, 5f, 5f);
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(null, Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(5f, Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(-5f, Calc));
        Assert.Equal(RectOf(5f), rect.ResolveOrZero(0f, Calc));
    }

    [Fact]
    public void resolve_or_zero_rect_dimension_to_rect_f32_via_option_resolve_or_zero_percent()
    {
        Rect<Dimension> rect = Rect.FromPercent(5f, 5f, 5f, 5f);
        Assert.Equal(Rect.Zero, rect.ResolveOrZero(null, Calc));
        Assert.Equal(RectOf(25f), rect.ResolveOrZero(5f, Calc));
        Assert.Equal(RectOf(-25f), rect.ResolveOrZero(-5f, Calc));
        Assert.Equal(Rect.Zero, rect.ResolveOrZero(0f, Calc));
    }

    // v0.17.0: an indefinite basis keeps the absolute part of calc() in resolve_or_zero
    [Fact]
    public void calc_indefinite_basis()
    {
        object handle = new();
        Func<object, float, float> calc = (_, basis) => 100f + (0.1f * basis);
        LengthPercentage lp = LengthPercentage.Calc(handle);
        LengthPercentageAuto lpa = LengthPercentageAuto.Calc(handle);
        Assert.Null(lp.MaybeResolve(null, calc));
        Assert.Null(lpa.MaybeResolve(null, calc));
        Assert.Equal(100f, lp.ResolveOrZero(null, calc));
        Assert.Equal(100f, lpa.ResolveOrZero(null, calc));
        Assert.Equal(0f, LengthPercentage.Percent(0.1f).ResolveOrZero(null, calc));
        Assert.Equal(0f, LengthPercentageAuto.Percent(0.1f).ResolveOrZero(null, calc));
    }

    // Boundary probes (not upstream)

    [Fact]
    public void calc_with_definite_basis_passes_handle_and_basis()
    {
        object handle = new();
        object? seenHandle = null;
        float seenBasis = float.NaN;
        float? resolved = Dimension.Calc(handle).MaybeResolve(40f, (h, basis) =>
        {
            seenHandle = h;
            seenBasis = basis;
            return basis / 2f;
        });
        Assert.Equal(20f, resolved);
        Assert.Same(handle, seenHandle);
        Assert.Equal(40f, seenBasis);
    }

    [Fact]
    public void sizing_keywords_and_content_resolve_to_none_or_zero()
    {
        Dimension[] keywords =
        {
            Dimension.MinContent, Dimension.MaxContent, Dimension.FitContent, Dimension.FitContentPx(10f),
            Dimension.FitContentPercent(0.5f), Dimension.Stretch, Dimension.Content,
        };
        foreach (Dimension keyword in keywords)
        {
            Assert.Null(keyword.MaybeResolve(100f, Calc));
            Assert.Equal(0f, keyword.ResolveOrZero(100f, Calc));
        }
    }

    [Fact]
    public void percent_of_non_finite_context_propagates_like_f32()
    {
        // Rust: Some(ctx) * pct with plain f32 arithmetic, so NaN / infinity propagate.
        Assert.True(float.IsNaN(Dimension.Percent(0.5f).MaybeResolve(float.NaN, Calc)!.Value));
        Assert.Equal(float.PositiveInfinity, Dimension.Percent(0.5f).MaybeResolve(float.PositiveInfinity, Calc));
        Assert.True(float.IsNaN(Dimension.Percent(0f).MaybeResolve(float.PositiveInfinity, Calc)!.Value));
        Assert.Equal(-50f, LengthPercentage.Percent(-0.5f).ResolveOrZero(100f, Calc));
    }
}
