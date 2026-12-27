namespace TaffySharp.Tests.Unit;

// Port of the `#[cfg(test)] mod tests` in upstream src/util/math.rs
public class MathTests
{
    private static float? Some(float value) => value;

    private static readonly float? None = null;

    // lhs_option_f32_rhs_option_f32

    [Fact]
    public void lhs_option_f32_rhs_option_f32_test_maybe_min()
    {
        Assert.Equal(Some(3f), Some(3f).MaybeMin(Some(5f)));
        Assert.Equal(Some(3f), Some(5f).MaybeMin(Some(3f)));
        Assert.Equal(Some(3f), Some(3f).MaybeMin(None));
        Assert.Equal(None, None.MaybeMin(Some(3f)));
        Assert.Equal(None, None.MaybeMin(None));
    }

    [Fact]
    public void lhs_option_f32_rhs_option_f32_test_maybe_max()
    {
        Assert.Equal(Some(5f), Some(3f).MaybeMax(Some(5f)));
        Assert.Equal(Some(5f), Some(5f).MaybeMax(Some(3f)));
        Assert.Equal(Some(3f), Some(3f).MaybeMax(None));
        Assert.Equal(None, None.MaybeMax(Some(3f)));
        Assert.Equal(None, None.MaybeMax(None));
    }

    [Fact]
    public void lhs_option_f32_rhs_option_f32_test_maybe_add()
    {
        Assert.Equal(Some(8f), Some(3f).MaybeAdd(Some(5f)));
        Assert.Equal(Some(8f), Some(5f).MaybeAdd(Some(3f)));
        Assert.Equal(Some(3f), Some(3f).MaybeAdd(None));
        Assert.Equal(None, None.MaybeAdd(Some(3f)));
        Assert.Equal(None, None.MaybeAdd(None));
    }

    [Fact]
    public void lhs_option_f32_rhs_option_f32_test_maybe_sub()
    {
        Assert.Equal(Some(-2f), Some(3f).MaybeSub(Some(5f)));
        Assert.Equal(Some(2f), Some(5f).MaybeSub(Some(3f)));
        Assert.Equal(Some(3f), Some(3f).MaybeSub(None));
        Assert.Equal(None, None.MaybeSub(Some(3f)));
        Assert.Equal(None, None.MaybeSub(None));
    }

    // lhs_option_f32_rhs_f32

    [Fact]
    public void lhs_option_f32_rhs_f32_test_maybe_min()
    {
        Assert.Equal(Some(3f), Some(3f).MaybeMin(5f));
        Assert.Equal(Some(3f), Some(5f).MaybeMin(3f));
        Assert.Equal(None, None.MaybeMin(3f));
    }

    [Fact]
    public void lhs_option_f32_rhs_f32_test_maybe_max()
    {
        Assert.Equal(Some(5f), Some(3f).MaybeMax(5f));
        Assert.Equal(Some(5f), Some(5f).MaybeMax(3f));
        Assert.Equal(None, None.MaybeMax(3f));
    }

    [Fact]
    public void lhs_option_f32_rhs_f32_test_maybe_add()
    {
        Assert.Equal(Some(8f), Some(3f).MaybeAdd(5f));
        Assert.Equal(Some(8f), Some(5f).MaybeAdd(3f));
        Assert.Equal(None, None.MaybeAdd(3f));
    }

    [Fact]
    public void lhs_option_f32_rhs_f32_test_maybe_sub()
    {
        Assert.Equal(Some(-2f), Some(3f).MaybeSub(5f));
        Assert.Equal(Some(2f), Some(5f).MaybeSub(3f));
        Assert.Equal(None, None.MaybeSub(3f));
    }

    // lhs_f32_rhs_option_f32

    [Fact]
    public void lhs_f32_rhs_option_f32_test_maybe_min()
    {
        Assert.Equal(3f, 3f.MaybeMin(Some(5f)));
        Assert.Equal(3f, 5f.MaybeMin(Some(3f)));
        Assert.Equal(3f, 3f.MaybeMin(None));
    }

    [Fact]
    public void lhs_f32_rhs_option_f32_test_maybe_max()
    {
        Assert.Equal(5f, 3f.MaybeMax(Some(5f)));
        Assert.Equal(5f, 5f.MaybeMax(Some(3f)));
        Assert.Equal(3f, 3f.MaybeMax(None));
    }

    [Fact]
    public void lhs_f32_rhs_option_f32_test_maybe_add()
    {
        Assert.Equal(8f, 3f.MaybeAdd(Some(5f)));
        Assert.Equal(8f, 5f.MaybeAdd(Some(3f)));
        Assert.Equal(3f, 3f.MaybeAdd(None));
    }

    [Fact]
    public void lhs_f32_rhs_option_f32_test_maybe_sub()
    {
        Assert.Equal(-2f, 3f.MaybeSub(Some(5f)));
        Assert.Equal(2f, 5f.MaybeSub(Some(3f)));
        Assert.Equal(3f, 3f.MaybeSub(None));
    }

    // Boundary probes (not upstream): Rust f32::min/max ignore a NaN operand; clamp applies max then min.

    [Fact]
    public void min_max_ignore_nan_operand_like_rust_f32()
    {
        Assert.Equal(Some(3f), Some(float.NaN).MaybeMin(Some(3f)));
        Assert.Equal(Some(3f), Some(3f).MaybeMin(Some(float.NaN)));
        Assert.Equal(Some(3f), Some(float.NaN).MaybeMax(3f));
        Assert.Equal(3f, 3f.MaybeMax(Some(float.NaN)));
        Assert.Equal(3f, float.NaN.MaybeMin(Some(3f)));
        Assert.Equal(AvailableSpace.Definite(3f), AvailableSpace.Definite(float.NaN).MaybeMin(3f));
    }

    [Fact]
    public void clamp_with_min_greater_than_max_resolves_to_min_like_rust()
    {
        // Rust: base.min(max).max(min), so min wins when min > max
        Assert.Equal(Some(10f), Some(5f).MaybeClamp(Some(10f), Some(2f)));
        Assert.Equal(Some(10f), Some(5f).MaybeClamp(10f, 2f));
        Assert.Equal(10f, 5f.MaybeClamp(Some(10f), Some(2f)));
        Assert.Equal(AvailableSpace.Definite(10f), AvailableSpace.Definite(5f).MaybeClamp(10f, 2f));
        Assert.Equal(AvailableSpace.Definite(10f), AvailableSpace.Definite(5f).MaybeClamp(Some(10f), Some(2f)));
        Assert.Equal(None, None.MaybeClamp(Some(1f), Some(2f)));
        Assert.Equal(Some(2f), Some(5f).MaybeClamp(None, Some(2f)));
        Assert.Equal(Some(7f), Some(5f).MaybeClamp(Some(7f), None));
    }

    [Fact]
    public void available_space_ops_match_upstream()
    {
        Assert.Equal(AvailableSpace.Definite(3f), AvailableSpace.MinContent.MaybeMin(3f));
        Assert.Equal(AvailableSpace.Definite(3f), AvailableSpace.MaxContent.MaybeMin(3f));
        Assert.Equal(AvailableSpace.MaxContent, AvailableSpace.MaxContent.MaybeMax(3f));
        Assert.Equal(AvailableSpace.MinContent, AvailableSpace.MinContent.MaybeAdd(3f));
        Assert.Equal(AvailableSpace.MaxContent, AvailableSpace.MaxContent.MaybeSub(3f));
        Assert.Equal(AvailableSpace.Definite(3f), AvailableSpace.MinContent.MaybeMin(Some(3f)));
        Assert.Equal(AvailableSpace.MinContent, AvailableSpace.MinContent.MaybeMin(None));
        Assert.Equal(AvailableSpace.MinContent, AvailableSpace.MinContent.MaybeMax(Some(3f)));
        Assert.Equal(AvailableSpace.Definite(5f), AvailableSpace.Definite(5f).MaybeMin(None));
        Assert.Equal(AvailableSpace.Definite(8f), AvailableSpace.Definite(5f).MaybeAdd(Some(3f)));
        Assert.Equal(AvailableSpace.MaxContent, AvailableSpace.MaxContent.MaybeClamp(Some(1f), Some(2f)));
    }

    [Fact]
    public void infinite_operands_follow_ieee()
    {
        Assert.Equal(Some(float.PositiveInfinity), Some(float.PositiveInfinity).MaybeAdd(Some(1f)));
        Assert.True(float.IsNaN(Some(float.PositiveInfinity).MaybeSub(float.PositiveInfinity)!.Value));
        Assert.Equal(Some(1f), Some(float.PositiveInfinity).MaybeMin(1f));
    }
}
