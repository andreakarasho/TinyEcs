// Sizing of replaced (ItemIsReplaced = true) children of block containers.
//
// Block layout stretch-sizes in-flow children to the container width, but block-level
// replaced elements are exempt: with `width: auto` they use their intrinsic size
// (https://www.w3.org/TR/CSS22/visudet.html#block-replaced-width).
namespace TaffySharp.Tests.HandWritten;

public class BlockReplacedTests
{
    // A 142x20 badge-like image (height = width * 20/142)
    private static TestNodeContext Badge() => TestNodeContext.AspectRatio(142f, 20f / 142f);

    private static Style BlockContainer(float width) => new()
    {
        Display = Display.Block,
        Size = new Size<Dimension>(Dimension.Length(width), Dimension.Auto),
    };

    private static void ComputeLayout(TaffyTree<TestNodeContext> taffy, NodeId root) =>
        taffy.ComputeLayoutWithMeasure(root, Size.MaxContent, TestHelpers.MeasureFunction);

    [Fact]
    public void auto_width_uses_intrinsic_size()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style { Display = Display.Block, ItemIsReplaced = true }, Badge());
        NodeId root = taffy.NewWithChildren(BlockContainer(600f), child);
        ComputeLayout(taffy, root);

        Layout childLayout = taffy.Layout(child);
        Assert.Equal(142f, childLayout.Size.Width);
        Assert.Equal(20f, childLayout.Size.Height);
    }

    [Fact]
    public void non_replaced_child_is_stretch_sized()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style { Display = Display.Block }, Badge());
        NodeId root = taffy.NewWithChildren(BlockContainer(600f), child);
        ComputeLayout(taffy, root);

        Assert.Equal(600f, taffy.Layout(child).Size.Width);
    }

    [Fact]
    public void explicit_width_is_used()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                Size = Size.FromLengths(300f, 50f),
            },
            Badge());
        NodeId root = taffy.NewWithChildren(BlockContainer(600f), child);
        ComputeLayout(taffy, root);

        Layout childLayout = taffy.Layout(child);
        Assert.Equal(300f, childLayout.Size.Width);
        Assert.Equal(50f, childLayout.Size.Height);
    }

    [Fact]
    public void max_width_clamps_intrinsic_size()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                MaxSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Percent(1f), LengthPercentageAuto.Auto),
            },
            Badge());
        NodeId root = taffy.NewWithChildren(BlockContainer(100f), child);
        ComputeLayout(taffy, root);

        Layout childLayout = taffy.Layout(child);
        Assert.Equal(100f, childLayout.Size.Width);
    }

    [Fact]
    public void auto_margins_center_replaced_child()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                Margin = new Rect<LengthPercentageAuto>(
                    LengthPercentageAuto.Auto,
                    LengthPercentageAuto.Auto,
                    LengthPercentageAuto.Zero,
                    LengthPercentageAuto.Zero),
            },
            Badge());
        NodeId root = taffy.NewWithChildren(BlockContainer(600f), child);
        ComputeLayout(taffy, root);

        Layout childLayout = taffy.Layout(child);
        Assert.Equal(142f, childLayout.Size.Width);
        Assert.Equal((600f - 142f) / 2f, childLayout.Location.X);
    }

    // An 8x8 image whose percentage width (or max-width) makes its min-content contribution zero
    // https://drafts.csswg.org/css-sizing-3/#replaced-percentage-min-contribution
    private static TestNodeContext Square() => TestNodeContext.AspectRatio(8f, 1f);

    // A `float: left` shrink-to-fit wrapper around an image, inside a block container of `containerWidth`.
    // Returns the widths of the wrapper and of the image.
    private static (float Wrapper, float Image) ShrinkToFitWrapperAroundImage(float containerWidth, Style imageStyle)
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId image = taffy.NewLeafWithContext(imageStyle, Square());
        NodeId wrapper = taffy.NewWithChildren(new Style { Display = Display.Block, Float = Float.Left }, image);
        NodeId root = taffy.NewWithChildren(BlockContainer(containerWidth), wrapper);
        ComputeLayout(taffy, root);
        return (taffy.Layout(wrapper).Size.Width, taffy.Layout(image).Size.Width);
    }

    [Fact]
    public void percentage_width_has_zero_min_content_contribution()
    {
        (float wrapper, float image) = ShrinkToFitWrapperAroundImage(
            4f,
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                Size = new Size<Dimension>(Dimension.Percent(1f), Dimension.Auto),
            });
        Assert.Equal(4f, wrapper);
        Assert.Equal(4f, image);
    }

    [Fact]
    public void percentage_max_width_has_zero_min_content_contribution()
    {
        (float wrapper, float image) = ShrinkToFitWrapperAroundImage(
            4f,
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                MaxSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Percent(1f), LengthPercentageAuto.Auto),
            });
        Assert.Equal(4f, wrapper);
        Assert.Equal(4f, image);
    }

    [Fact]
    public void percentage_width_max_content_contribution_is_intrinsic_size()
    {
        (float wrapper, float image) = ShrinkToFitWrapperAroundImage(
            100f,
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                Size = new Size<Dimension>(Dimension.Percent(1f), Dimension.Auto),
            });
        Assert.Equal(8f, wrapper);
        Assert.Equal(8f, image);
    }

    [Fact]
    public void percentage_width_min_content_size_of_container_is_zero()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId image = taffy.NewLeafWithContext(
            new Style
            {
                Display = Display.Block,
                ItemIsReplaced = true,
                Size = new Size<Dimension>(Dimension.Percent(1f), Dimension.Auto),
                Padding = new Rect<LengthPercentage>(
                    LengthPercentage.Length(1f),
                    LengthPercentage.Length(1f),
                    LengthPercentage.Length(0f),
                    LengthPercentage.Length(0f)),
            },
            Square());
        NodeId root = taffy.NewWithChildren(new Style { Display = Display.Block }, image);
        taffy.ComputeLayoutWithMeasure(root, Size.MinContent, TestHelpers.MeasureFunction);
        Assert.Equal(2f, taffy.Layout(root).Size.Width);
    }
}
