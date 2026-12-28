namespace TaffySharp.Tests.Unit;

// Port of the `#[cfg(test)] mod tests` in upstream src/style/alignment.rs.
// Skipped: align_types_within_size_budget (Rust struct size), parse_* (CSS parser, `parse` feature not ported),
// serde_* (serde not ported). Rust's JustifyContent / AlignSelf aliases are AlignContent / AlignItems in C#.
public class AlignmentTests
{
    [Fact]
    public void align_items_is_safe()
    {
        Assert.True(AlignItems.SafeStart.IsSafe());
        Assert.True(AlignItems.SafeEnd.IsSafe());
        Assert.True(AlignItems.SafeFlexStart.IsSafe());
        Assert.True(AlignItems.SafeFlexEnd.IsSafe());
        Assert.True(AlignItems.SafeCenter.IsSafe());
        Assert.False(AlignItems.Start.IsSafe());
        Assert.False(AlignItems.End.IsSafe());
        Assert.False(AlignItems.FlexStart.IsSafe());
        Assert.False(AlignItems.FlexEnd.IsSafe());
        Assert.False(AlignItems.Center.IsSafe());
        Assert.False(AlignItems.Baseline.IsSafe());
        Assert.False(AlignItems.Stretch.IsSafe());
        Assert.True(AlignItems.SafeSelfStart.IsSafe());
        Assert.True(AlignItems.SafeSelfEnd.IsSafe());
        Assert.False(AlignItems.SelfStart.IsSafe());
        Assert.False(AlignItems.SelfEnd.IsSafe());
        Assert.False(AlignItems.Normal.IsSafe());
    }

    [Fact]
    public void align_items_keyword_strips_safe()
    {
        Assert.Equal(AlignItemsKeyword.Start, AlignItems.SafeStart.Keyword);
        Assert.Equal(AlignItemsKeyword.End, AlignItems.SafeEnd.Keyword);
        Assert.Equal(AlignItemsKeyword.FlexStart, AlignItems.SafeFlexStart.Keyword);
        Assert.Equal(AlignItemsKeyword.FlexEnd, AlignItems.SafeFlexEnd.Keyword);
        Assert.Equal(AlignItemsKeyword.Center, AlignItems.SafeCenter.Keyword);
        Assert.Equal(AlignItemsKeyword.SelfStart, AlignItems.SafeSelfStart.Keyword);
        Assert.Equal(AlignItemsKeyword.SelfEnd, AlignItems.SafeSelfEnd.Keyword);
    }

    [Fact]
    public void align_items_keyword_passthrough()
    {
        Assert.Equal(AlignItemsKeyword.Start, AlignItems.Start.Keyword);
        Assert.Equal(AlignItemsKeyword.Stretch, AlignItems.Stretch.Keyword);
        Assert.Equal(AlignItemsKeyword.Baseline, AlignItems.Baseline.Keyword);
        Assert.Equal(AlignItemsKeyword.FlexStart, AlignItems.FlexStart.Keyword);
        Assert.Equal(AlignItemsKeyword.Normal, AlignItems.Normal.Keyword);
    }

    [Fact]
    public void align_items_default_is_normal()
    {
        Assert.Equal(AlignItems.Normal, default(AlignItems));
        Assert.Equal(AlignItemsKeyword.Normal, default(AlignItemsKeyword));
        Assert.Equal(AlignmentSafety.Default, default(AlignmentSafety));
    }

    [Fact]
    public void resolve_self_relative_inline_axis()
    {
        const Direction Ltr = Direction.Ltr;
        const Direction Rtl = Direction.Rtl;
        // Same direction: self-start == start, self-end == end
        Assert.Equal(AlignItems.Start, AlignItems.SelfStart.ResolveSelfRelative(Ltr, Ltr, true));
        Assert.Equal(AlignItems.End, AlignItems.SelfEnd.ResolveSelfRelative(Ltr, Ltr, true));
        Assert.Equal(AlignItems.Start, AlignItems.SelfStart.ResolveSelfRelative(Rtl, Rtl, true));
        Assert.Equal(AlignItems.End, AlignItems.SelfEnd.ResolveSelfRelative(Rtl, Rtl, true));
        // Opposite direction: self-start == end, self-end == start
        Assert.Equal(AlignItems.End, AlignItems.SelfStart.ResolveSelfRelative(Ltr, Rtl, true));
        Assert.Equal(AlignItems.Start, AlignItems.SelfEnd.ResolveSelfRelative(Ltr, Rtl, true));
        Assert.Equal(AlignItems.End, AlignItems.SelfStart.ResolveSelfRelative(Rtl, Ltr, true));
        Assert.Equal(AlignItems.Start, AlignItems.SelfEnd.ResolveSelfRelative(Rtl, Ltr, true));
        // Safety modifier is preserved
        Assert.Equal(AlignItems.SafeEnd, AlignItems.SafeSelfStart.ResolveSelfRelative(Ltr, Rtl, true));
        // Other keywords are unchanged
        Assert.Equal(AlignItems.Start, AlignItems.Start.ResolveSelfRelative(Ltr, Rtl, true));
        Assert.Equal(AlignItems.FlexEnd, AlignItems.FlexEnd.ResolveSelfRelative(Ltr, Rtl, true));
        Assert.Equal(AlignItems.Normal, AlignItems.Normal.ResolveSelfRelative(Ltr, Rtl, true));
    }

    [Fact]
    public void resolve_self_relative_block_axis()
    {
        // In the block axis (horizontal-tb only) direction never flips self-start/self-end
        Assert.Equal(AlignItems.Start, AlignItems.SelfStart.ResolveSelfRelative(Direction.Ltr, Direction.Rtl, false));
        Assert.Equal(AlignItems.End, AlignItems.SelfEnd.ResolveSelfRelative(Direction.Rtl, Direction.Ltr, false));
    }

    [Fact]
    public void align_content_is_safe()
    {
        Assert.True(AlignContent.SafeStart.IsSafe());
        Assert.True(AlignContent.SafeCenter.IsSafe());
        Assert.False(AlignContent.SpaceBetween.IsSafe());
        Assert.False(AlignContent.Stretch.IsSafe());
        Assert.False(AlignContent.Normal.IsSafe());
    }

    [Fact]
    public void align_content_keyword_strips_safe()
    {
        Assert.Equal(AlignContentKeyword.Start, AlignContent.SafeStart.Keyword);
        Assert.Equal(AlignContentKeyword.FlexEnd, AlignContent.SafeFlexEnd.Keyword);
        Assert.Equal(AlignContentKeyword.Center, AlignContent.SafeCenter.Keyword);
        Assert.Equal(AlignContentKeyword.SpaceBetween, AlignContent.SpaceBetween.Keyword);
        Assert.Equal(AlignContentKeyword.Normal, AlignContent.Normal.Keyword);
    }

    [Fact]
    public void align_content_keyword_reversed_swaps_start_end()
    {
        Assert.Equal(AlignContentKeyword.End, AlignContentKeyword.Start.Reversed());
        Assert.Equal(AlignContentKeyword.Start, AlignContentKeyword.End.Reversed());
        Assert.Equal(AlignContentKeyword.FlexEnd, AlignContentKeyword.FlexStart.Reversed());
        Assert.Equal(AlignContentKeyword.FlexStart, AlignContentKeyword.FlexEnd.Reversed());
        // Stretch reverses to End - preserves pre-refactor behaviour.
        Assert.Equal(AlignContentKeyword.End, AlignContentKeyword.Stretch.Reversed());
        Assert.Equal(AlignContentKeyword.Normal, AlignContentKeyword.Normal.Reversed());
        Assert.Equal(AlignContentKeyword.Center, AlignContentKeyword.Center.Reversed());
        Assert.Equal(AlignContentKeyword.SpaceBetween, AlignContentKeyword.SpaceBetween.Reversed());
        Assert.Equal(AlignContentKeyword.SpaceEvenly, AlignContentKeyword.SpaceEvenly.Reversed());
        Assert.Equal(AlignContentKeyword.SpaceAround, AlignContentKeyword.SpaceAround.Reversed());
    }

    [Fact]
    public void align_content_default_is_normal()
    {
        Assert.Equal(AlignContent.Normal, default(AlignContent));
        Assert.Equal(AlignContent.Normal, new Style().JustifyContent);
    }
}
