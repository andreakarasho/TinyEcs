namespace TaffySharp.Tests.Unit;

// Port of the `#[cfg(test)] mod tests` in upstream src/style/mod.rs.
// Skipped: parse_contain (CSS parser, `parse` feature not ported), style_sizes (Rust struct sizes).
// C# Style is a class without value equality, so defaults_match checks every property against the upstream defaults.
public class StyleTests
{
    [Fact]
    public void defaults_match()
    {
        Style style = new();
        Assert.Equal(Display.Flex, style.Display);
        Assert.False(style.ItemIsTable);
        Assert.False(style.ItemIsReplaced);
        Assert.False(style.ItemIsCompressibleReplaced);
        Assert.Equal(BoxSizing.BorderBox, style.BoxSizing);
        Assert.Equal(Float.None, style.Float);
        Assert.Equal(Clear.None, style.Clear);
        Assert.Equal(Direction.Ltr, style.Direction);
        Assert.Equal(new Point<Overflow>(Overflow.Visible, Overflow.Visible), style.Overflow);
        Assert.Equal(0f, style.ScrollbarWidth);
        Assert.Equal(Contain.None, style.Contain);
        Assert.Equal(Position.Static, style.Position);
        Assert.Equal(FlexDirection.Row, style.FlexDirection);
        Assert.Equal(FlexWrap.NoWrap, style.FlexWrap);
        Assert.Equal((ushort)1, style.FlexLineCount);
        Assert.Equal(AlignItems.Normal, style.AlignItems);
        Assert.Null(style.AlignSelf);
        Assert.Equal(AlignItems.Normal, style.JustifyItems);
        Assert.Null(style.JustifySelf);
        Assert.Equal(AlignContent.Normal, style.AlignContent);
        Assert.Equal(AlignContent.Normal, style.JustifyContent);
        LengthPercentageAuto auto = LengthPercentageAuto.Auto;
        Assert.Equal(new Rect<LengthPercentageAuto>(auto, auto, auto, auto), style.Inset);
        LengthPercentageAuto zeroLpa = LengthPercentageAuto.Zero;
        Assert.Equal(new Rect<LengthPercentageAuto>(zeroLpa, zeroLpa, zeroLpa, zeroLpa), style.Margin);
        LengthPercentage zero = LengthPercentage.Zero;
        Assert.Equal(new Rect<LengthPercentage>(zero, zero, zero, zero), style.Padding);
        Assert.Equal(new Rect<LengthPercentage>(zero, zero, zero, zero), style.Border);
        Assert.Equal(new Size<LengthPercentage>(zero, zero), style.Gap);
        Assert.Equal(TextAlign.Auto, style.TextAlign);
        Assert.Equal(0f, style.FlexGrow);
        Assert.Equal(1f, style.FlexShrink);
        Assert.Equal(Dimension.Auto, style.FlexBasis);
        Assert.Equal(new Size<Dimension>(Dimension.Auto, Dimension.Auto), style.Size);
        Assert.Equal(new Size<LengthPercentageAuto>(auto, auto), style.MinSize);
        Assert.Equal(new Size<LengthPercentageAuto>(auto, auto), style.MaxSize);
        Assert.Null(style.AspectRatio);
        Assert.Empty(style.GridTemplateRows);
        Assert.Empty(style.GridTemplateColumns);
        Assert.Empty(style.GridTemplateRowNames);
        Assert.Empty(style.GridTemplateColumnNames);
        Assert.Null(style.GridTemplateAreas);
        Assert.Empty(style.GridAutoRows);
        Assert.Empty(style.GridAutoColumns);
        Assert.Equal(GridAutoFlow.Row, style.GridAutoFlow);
        Assert.Equal(new Line<GridPlacement>(GridPlacement.Auto, GridPlacement.Auto), style.GridRow);
        Assert.Equal(new Line<GridPlacement>(GridPlacement.Auto, GridPlacement.Auto), style.GridColumn);
    }

    // Upstream asserts Style::DEFAULT == Style::default(): each access to Style.Default must be a fresh, unshared instance.
    [Fact]
    public void default_is_a_fresh_instance()
    {
        Style a = Style.Default;
        a.GridAutoRows.Add(TrackSizingFunction.Fr(1f));
        a.FlexGrow = 3f;
        Style b = Style.Default;
        Assert.NotSame(a, b);
        Assert.Empty(b.GridAutoRows);
        Assert.Equal(0f, b.FlexGrow);
    }

    // Boundary probe (not upstream): Clone copies the grid lists, so mutating the clone leaves the original untouched.
    [Fact]
    public void clone_does_not_share_grid_lists()
    {
        Style original = new() { GridTemplateColumnNames = new List<List<string>> { new() { "a" } } };
        Style clone = original.Clone();
        clone.GridTemplateRows.Add(TrackSizingFunction.Fr(1f));
        clone.GridAutoColumns.Add(TrackSizingFunction.Fr(1f));
        clone.GridTemplateColumnNames[0].Add("b");
        Assert.Empty(original.GridTemplateRows);
        Assert.Empty(original.GridAutoColumns);
        Assert.Equal(new[] { "a" }, original.GridTemplateColumnNames[0]);
    }
}
