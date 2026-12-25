using System.Reflection;

namespace TaffySharp.Tests.HandWritten;

public class StyleCopyTests
{
    /// <summary>One that is added to Style and forgotten in CopyFrom fails here.</summary>
    [Fact]
    public void CopyFromTakesEveryProperty()
    {
        Style from = new()
        {
            Display = Display.Grid, ItemIsTable = true, ItemIsReplaced = true, ItemIsCompressibleReplaced = true, BoxSizing = BoxSizing.ContentBox,
            Direction = Direction.Rtl, Overflow = new(Overflow.Clip, Overflow.Scroll), ScrollbarWidth = 1, Contain = Contain.Layout, Float = Float.Left,
            Clear = Clear.Both, Position = Position.Fixed, Inset = new(Auto(1), Auto(2), Auto(3), Auto(4)), Size = new(Dimension.Length(5), Dimension.Length(6)),
            MinSize = new(Auto(7), Auto(8)), MaxSize = new(Auto(9), Auto(10)), AspectRatio = 11, Margin = new(Auto(12), Auto(13), Auto(14), Auto(15)),
            Padding = new(Px(16), Px(17), Px(18), Px(19)), Border = new(Px(20), Px(21), Px(22), Px(23)), AlignItems = AlignItems.Center, AlignSelf = AlignItems.End,
            JustifyItems = AlignItems.Start, JustifySelf = AlignItems.Center, AlignContent = AlignContent.Center, JustifyContent = AlignContent.End,
            Gap = new(Px(24), Px(25)), TextAlign = TextAlign.LegacyCenter, FlexDirection = FlexDirection.Column, FlexWrap = FlexWrap.Wrap, FlexLineCount = 26,
            FlexBasis = Dimension.Length(27), FlexGrow = 28, FlexShrink = 29, GridTemplateRows = [], GridTemplateColumns = [], GridAutoRows = [], GridAutoColumns = [],
            GridAutoFlow = GridAutoFlow.Column, GridTemplateAreas = new(), GridTemplateColumnNames = [], GridTemplateRowNames = [],
            GridRow = new(GridPlacement.Line(1), GridPlacement.Line(2)), GridColumn = new(GridPlacement.Line(3), GridPlacement.Line(4)),
        };
        Style plain = new(), to = new();
        to.CopyFrom(from);
        foreach (PropertyInfo property in typeof(Style).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
        {
            Assert.False(Same(property.GetValue(plain), property.GetValue(from)), $"{property.Name} has its default here: give it another value.");
            Assert.True(Same(property.GetValue(from), property.GetValue(to)), property.Name);
        }

        // An empty list is another one than that of the default.
        static bool Same(object? a, object? b) => a is System.Collections.IList ? ReferenceEquals(a, b) : Equals(a, b);
    }

    private static LengthPercentageAuto Auto(float v) => LengthPercentageAuto.Length(v);

    private static LengthPercentage Px(float v) => LengthPercentage.Length(v);
}
