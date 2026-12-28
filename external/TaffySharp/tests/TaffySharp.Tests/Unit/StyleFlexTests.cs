namespace TaffySharp.Tests.Unit;

// Port of `mod test_flex_direction` in upstream src/style/flex.rs
public class StyleFlexTests
{
    [Fact]
    public void flex_direction_is_row()
    {
        Assert.True(FlexDirection.Row.IsRow());
        Assert.True(FlexDirection.RowReverse.IsRow());
        Assert.False(FlexDirection.Column.IsRow());
        Assert.False(FlexDirection.ColumnReverse.IsRow());
    }

    [Fact]
    public void flex_direction_is_column()
    {
        Assert.False(FlexDirection.Row.IsColumn());
        Assert.False(FlexDirection.RowReverse.IsColumn());
        Assert.True(FlexDirection.Column.IsColumn());
        Assert.True(FlexDirection.ColumnReverse.IsColumn());
    }

    [Fact]
    public void flex_direction_is_reverse()
    {
        Assert.False(FlexDirection.Row.IsReverse());
        Assert.True(FlexDirection.RowReverse.IsReverse());
        Assert.False(FlexDirection.Column.IsReverse());
        Assert.True(FlexDirection.ColumnReverse.IsReverse());
    }
}
