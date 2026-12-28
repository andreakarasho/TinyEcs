namespace TaffySharp.Tests.Unit;

/// <summary>Port of the unit tests in upstream <c>src/compute/oof.rs</c>.</summary>
public class OofTests
{
    private static AxisStaticPosition Sp(Line<float> area, AxisStaticEdge keyword, AlignmentSafety safety, AxisStaticEdge fallback) =>
        new(area, new AxisStaticAlign(keyword, safety, fallback));

    private static float ResolveX(AxisStaticPosition spX, float width, Rect<float> margin)
    {
        Point<AxisStaticPosition> position = new(spX, AxisStaticPosition.FromEdge(0f, AxisStaticEdge.Start));
        return Compute.ResolveStaticOffset(position, new Size<float>(width, 10f), margin).X;
    }

    private static readonly Line<float> Area = new(10f, 110f);
    private static readonly Rect<float> NoMargin = new(0f, 0f, 0f, 0f);
    private static readonly Rect<float> Margin = new(5f, 15f, 0f, 0f);

    [Fact]
    public void start_alignment()
    {
        AxisStaticPosition spX = Sp(Area, AxisStaticEdge.Start, AlignmentSafety.Unsafe, AxisStaticEdge.Start);
        Assert.Equal(10f, ResolveX(spX, 20f, NoMargin));
        Assert.Equal(15f, ResolveX(spX, 20f, Margin));
    }

    [Fact]
    public void end_alignment()
    {
        AxisStaticPosition spX = Sp(Area, AxisStaticEdge.End, AlignmentSafety.Unsafe, AxisStaticEdge.End);
        Assert.Equal(90f, ResolveX(spX, 20f, NoMargin));
        Assert.Equal(75f, ResolveX(spX, 20f, Margin));
    }

    [Fact]
    public void center_alignment()
    {
        AxisStaticPosition spX = Sp(Area, AxisStaticEdge.Center, AlignmentSafety.Unsafe, AxisStaticEdge.Center);
        Assert.Equal(50f, ResolveX(spX, 20f, NoMargin));
        // Center offsets by half the margin difference
        Assert.Equal(45f, ResolveX(spX, 20f, Margin));
    }

    [Fact]
    public void safe_alignment_falls_back_only_on_overflow()
    {
        AxisStaticPosition spX = Sp(Area, AxisStaticEdge.End, AlignmentSafety.Safe, AxisStaticEdge.Start);
        // Fits: aligned to the end
        Assert.Equal(90f, ResolveX(spX, 20f, NoMargin));
        // Margin box exactly fills the area: no fallback
        Assert.Equal(10f, ResolveX(spX, 100f, NoMargin));
        // Margin box overflows the area: falls back to start
        Assert.Equal(10f, ResolveX(spX, 120f, NoMargin));
        Assert.Equal(15f, ResolveX(spX, 90f, Margin));
    }

    [Fact]
    public void unsafe_alignment_never_falls_back()
    {
        AxisStaticPosition spX = Sp(Area, AxisStaticEdge.End, AlignmentSafety.Unsafe, AxisStaticEdge.Start);
        Assert.Equal(-10f, ResolveX(spX, 120f, NoMargin));
    }

    [Fact]
    public void degenerate_area()
    {
        // A zero-extent area (static positions emitted by block layout) behaves as an anchor point
        AxisStaticPosition anchor = AxisStaticPosition.FromEdge(40f, AxisStaticEdge.Start);
        Assert.Equal(40f, ResolveX(anchor, 20f, NoMargin));
        AxisStaticPosition anchorEnd = AxisStaticPosition.FromEdge(40f, AxisStaticEdge.End);
        Assert.Equal(20f, ResolveX(anchorEnd, 20f, NoMargin));
    }
}
