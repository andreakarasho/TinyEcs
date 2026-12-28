namespace TaffySharp.Tests.HandWritten;

// Not upstream: the parts of the public float API that have no counterpart in the Rust tests.
public class FloatApiTests
{
    [Fact]
    public void floats_placed_since_is_a_snapshot()
    {
        BlockContext floats = new BlockFormattingContext().RootBlockContext();
        floats.SetWidth(200f);
        FloatMark mark = floats.FloatMark();
        Assert.Equal(mark, floats.FloatMark());
        Assert.True(mark == default);

        floats.PlaceFloatedBox(1, new Size<float>(40f, 20f), 0f, FloatDirection.Left, Clear.None, false);
        Assert.True(mark != floats.FloatMark());
        IEnumerable<(ulong Id, Point<float> Position)> placed = floats.FloatsPlacedSince(mark);
        floats.PlaceFloatedBox(2, new Size<float>(40f, 20f), 0f, FloatDirection.Right, Clear.None, false);
        Assert.Equal(new[] { 1UL }, placed.Select(item => item.Id));
        Assert.Equal(new[] { 1UL, 2UL }, floats.FloatsPlacedSince(mark).Select(item => item.Id));
    }

    [Fact]
    public void float_context_clone_is_independent()
    {
        FloatContext context = new();
        context.SetWidth(200f);
        context.PlaceFloatedBox(1, new Size<float>(40f, 20f), 0f, FloatInsets.Zero, FloatDirection.Left, Clear.None);

        FloatContext clone = context.Clone();
        clone.PlaceFloatedBox(2, new Size<float>(60f, 30f), 0f, FloatInsets.Zero, FloatDirection.Left, Clear.None);
        Assert.Single(context.LeftFloats());
        Assert.Equal(2, clone.LeftFloats().Count);
        Assert.Equal(20f, context.ClearedThreshold(Clear.Left));
        Assert.Equal(30f, clone.ClearedThreshold(Clear.Left));

        // the original places the same box where the clone did
        Point<float> again = context.PlaceFloatedBox(2, new Size<float>(60f, 30f), 0f, FloatInsets.Zero, FloatDirection.Left, Clear.None);
        Assert.Equal(new Point<float>(40f, 0f), again);
        ContentSlot slot = context.FindContentSlot(0f, 10f, FloatInsets.Zero, Clear.None, null);
        ContentSlot cloneSlot = clone.FindContentSlot(0f, 10f, FloatInsets.Zero, Clear.None, null);
        Assert.Equal((cloneSlot.X, cloneSlot.Y, cloneSlot.Width, cloneSlot.Height), (slot.X, slot.Y, slot.Width, slot.Height));
    }

    [Fact]
    public void float_insets_and_direction()
    {
        FloatInsets insets = new(1f, 2f);
        Assert.Equal((1f, 2f), (insets[FloatDirection.Left], insets[FloatDirection.Right]));
        insets[FloatDirection.Right] = 5f;
        Assert.Equal(new FloatInsets(1f, 5f), insets);
        Assert.True(insets + FloatInsets.Zero == insets);
        Assert.Equal(6f, insets.Sum());
        Assert.Equal(new FloatInsets(3f, 5f), insets.Max(new FloatInsets(3f, 0f)));
        Assert.Equal(FloatDirection.Right, FloatDirection.Left.Opposite());
        Assert.Equal(FloatDirection.Left, FloatDirection.Right.Opposite());
    }
}
