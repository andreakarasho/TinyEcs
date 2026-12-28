namespace TaffySharp.Tests.HandWritten;

public class MeasureTests
{
    private static TestNodeContext HundredHundred() => TestNodeContext.Fixed(100f, 100f);

    private static TestNodeContext HundredFifty() => TestNodeContext.Fixed(100f, 50f);

    private static TestNodeContext FiftyFifty() => TestNodeContext.Fixed(50f, 50f);

    [Fact]
    public void measure_root()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId node = taffy.NewLeafWithContext(new Style(), HundredHundred());
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(node).Size.Width);
        Assert.Equal(100f, taffy.Layout(node).Size.Height);
    }

    [Fact]
    public void measure_child()
    {
        TaffyTree<TestNodeContext> taffy = new();

        NodeId child = taffy.NewLeafWithContext(new Style(), HundredHundred());

        NodeId node = taffy.NewWithChildren(new Style(), child);
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(node).Size.Width);
        Assert.Equal(100f, taffy.Layout(node).Size.Height);

        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void measure_child_constraint()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style(), HundredHundred());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = new Size<Dimension>(Dimension.Length(50f), Dimension.Auto) },
            child);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        // Parent
        Assert.Equal(50f, taffy.Layout(node).Size.Width);
        Assert.Equal(100f, taffy.Layout(node).Size.Height);
        // Child
        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void measure_child_constraint_padding_parent()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style(), HundredHundred());

        NodeId node = taffy.NewWithChildren(
            new Style
            {
                Size = new Size<Dimension>(Dimension.Length(50f), Dimension.Auto),
                Padding = new Rect<LengthPercentage>(
                    LengthPercentage.Length(10f),
                    LengthPercentage.Length(10f),
                    LengthPercentage.Length(10f),
                    LengthPercentage.Length(10f)),
            },
            child);
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(0f, taffy.Layout(node).Location.X);
        Assert.Equal(0f, taffy.Layout(node).Location.Y);
        Assert.Equal(50f, taffy.Layout(node).Size.Width);
        Assert.Equal(120f, taffy.Layout(node).Size.Height);

        Assert.Equal(10f, taffy.Layout(child).Location.X);
        Assert.Equal(10f, taffy.Layout(child).Location.Y);
        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void measure_child_with_flex_grow()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style { Size = Size.FromLengths(50f, 50f) });

        NodeId child1 = taffy.NewLeafWithContext(new Style { FlexGrow = 1f }, FiftyFifty());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Auto) },
            child0,
            child1);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(50f, taffy.Layout(child1).Size.Width);
        Assert.Equal(50f, taffy.Layout(child1).Size.Height);
    }

    [Fact]
    public void measure_child_with_flex_shrink()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style
        {
            Size = Size.FromLengths(50f, 50f),
            FlexShrink = 0f,
        });

        NodeId child1 = taffy.NewLeafWithContext(new Style(), HundredFifty());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Auto) },
            child0,
            child1);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(child1).Size.Width);
        Assert.Equal(50f, taffy.Layout(child1).Size.Height);
    }

    [Fact]
    public void remeasure_child_after_growing()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style { Size = Size.FromLengths(50f, 50f) });

        NodeId child1 = taffy.NewLeafWithContext(new Style { FlexGrow = 1f }, TestNodeContext.AspectRatio(10f, 2f));

        NodeId node = taffy.NewWithChildren(
            new Style
            {
                Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Auto),
                AlignItems = AlignItems.Start,
            },
            child0,
            child1);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(50f, taffy.Layout(child1).Size.Width);
        Assert.Equal(100f, taffy.Layout(child1).Size.Height);
    }

    [Fact]
    public void remeasure_child_after_shrinking()
    {
        TaffyTree<TestNodeContext> taffy = new();

        NodeId child0 = taffy.NewLeaf(new Style
        {
            Size = Size.FromLengths(50f, 50f),
            FlexShrink = 0f,
        });

        NodeId child1 = taffy.NewLeafWithContext(new Style(), TestNodeContext.AspectRatio(100f, 2f));

        NodeId node = taffy.NewWithChildren(
            new Style
            {
                Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Auto),
                AlignItems = AlignItems.Start,
            },
            child0,
            child1);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(child1).Size.Width);
        Assert.Equal(200f, taffy.Layout(child1).Size.Height);
    }

    [Fact]
    public void remeasure_child_after_stretching()
    {
        TaffyTree taffy = new();

        static LayoutOutput CustomMeasureFunction(LayoutInput inputs, NodeId nodeId, object? nodeContext, Style style) =>
            Compute.ComputeLeafLayout(
                inputs,
                style,
                (_, _) => 0f,
                (knownDimensions, availableSpace) =>
                {
                    float height = knownDimensions.Height ?? 50f;
                    float width = knownDimensions.Width ?? height;
                    return new Size<float>(width, height);
                });

        NodeId child = taffy.NewLeafWithContext(new Style(), new object());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = Size.FromLengths(100f, 100f) },
            child);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, CustomMeasureFunction);

        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void width_overrides_measure()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style { Size = new Size<Dimension>(Dimension.Length(50f), Dimension.Auto) },
            HundredHundred());

        NodeId node = taffy.NewWithChildren(new Style(), child);
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(50f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void height_overrides_measure()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style { Size = new Size<Dimension>(Dimension.Auto, Dimension.Length(50f)) },
            HundredHundred());

        NodeId node = taffy.NewWithChildren(new Style(), child);
        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(50f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void flex_basis_overrides_measure()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child0 = taffy.NewLeaf(new Style { FlexBasis = Dimension.Length(50f), FlexGrow = 1f });

        NodeId child1 = taffy.NewLeafWithContext(
            new Style { FlexBasis = Dimension.Length(50f), FlexGrow = 1f },
            HundredHundred());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = Size.FromLengths(200f, 100f) },
            child0,
            child1);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(child0).Size.Width);
        Assert.Equal(100f, taffy.Layout(child0).Size.Height);
        Assert.Equal(100f, taffy.Layout(child1).Size.Width);
        Assert.Equal(100f, taffy.Layout(child1).Size.Height);
    }

    [Fact]
    public void stretch_overrides_measure()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style(), FiftyFifty());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = Size.FromLengths(100f, 100f) },
            child);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(50f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void explicit_min_main_size_skips_min_content_measurement()
    {
        static LayoutOutput AssertNotMinContent(LayoutInput inputs, NodeId nodeId, object? context, Style style)
        {
            Assert.NotEqual(AvailableSpace.MinContent, inputs.AvailableSpace.Width);
            return LayoutOutput.FromOuterSize(new Size<float>(10f, 10f));
        }

        TaffyTree taffy = new();
        NodeId child = taffy.NewLeafWithContext(
            new Style { MinSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Length(10f), LengthPercentageAuto.Auto) },
            new object());
        NodeId root = taffy.NewWithChildren(new Style(), child);

        taffy.ComputeLayoutWithMeasure(root, Size.MaxContent, AssertNotMinContent);
    }

    [Fact]
    public void measure_absolute_child()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeafWithContext(new Style { Position = Position.Absolute }, FiftyFifty());

        NodeId node = taffy.NewWithChildren(
            new Style { Size = Size.FromLengths(100f, 100f) },
            child);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(50f, taffy.Layout(child).Size.Width);
        Assert.Equal(50f, taffy.Layout(child).Size.Height);
    }

    [Fact]
    public void ignore_invalid_measure()
    {
        TaffyTree<TestNodeContext> taffy = new();
        NodeId child = taffy.NewLeaf(new Style { FlexGrow = 1f });

        NodeId node = taffy.NewWithChildren(
            new Style { Size = Size.FromLengths(100f, 100f) },
            child);

        taffy.ComputeLayoutWithMeasure(node, Size.MaxContent, TestHelpers.MeasureFunction);

        Assert.Equal(100f, taffy.Layout(child).Size.Width);
        Assert.Equal(100f, taffy.Layout(child).Size.Height);
    }

    // Flex measurement (Rust `mod flex_measurement`): a flex container must return the same size
    // from a size-only layout as from a full layout.

    private static readonly NodeId FlexContainer = new(0);
    private static readonly NodeId FlexChild = new(1);

    private sealed class FlexMeasurementTree : ILayoutFlexboxContainer
    {
        private readonly Style _style;
        private readonly Style _childStyle = new();
        private readonly NodeId[] _children;

        public FlexMeasurementTree(Style style, NodeId[] children)
        {
            _style = style;
            _children = children;
        }

        public IEnumerable<NodeId> ChildIds(NodeId parentNodeId) => parentNodeId == FlexContainer ? _children : Array.Empty<NodeId>();

        public int ChildCount(NodeId parentNodeId) => ChildIds(parentNodeId).Count();

        public NodeId GetChildId(NodeId parentNodeId, int childIndex) => ChildIds(parentNodeId).ElementAt(childIndex);

        public ICoreStyle GetCoreContainerStyle(NodeId nodeId) => nodeId == FlexContainer ? _style : _childStyle;

        public float ResolveCalcValue(object val, float basis) => 0f;

        public void SetUnroundedLayout(NodeId nodeId, in Layout layout)
        {
        }

        public LayoutOutput ComputeChildLayout(NodeId nodeId, LayoutInput inputs) =>
            Compute.ComputeLeafLayout(inputs, GetCoreContainerStyle(nodeId), (_, _) => 0f, (_, _) => Size.Zero);

        public IFlexboxContainerStyle GetFlexboxContainerStyle(NodeId nodeId) => (Style)GetCoreContainerStyle(nodeId);

        public IFlexboxItemStyle GetFlexboxChildStyle(NodeId childNodeId) => (Style)GetCoreContainerStyle(childNodeId);
    }

    private static void AssertFlexSize(Style style, Size<float?> knownDimensions, RequestedAxis axis, Size<float> expected)
    {
        foreach (bool empty in new[] { false, true })
        {
            FlexMeasurementTree tree = new(style, empty ? Array.Empty<NodeId>() : new[] { FlexChild });

            LayoutInput inputs = LayoutInput.Hidden;
            inputs.RunMode = RunMode.PerformLayout;
            inputs.KnownDimensions = knownDimensions;
            Size<float> layout = Compute.ComputeFlexboxLayout(tree, FlexContainer, inputs).Size;

            LayoutInput measureInputs = inputs;
            measureInputs.RunMode = RunMode.ComputeSize;
            measureInputs.Axis = axis;
            Size<float> measure = Compute.ComputeFlexboxLayout(tree, FlexContainer, measureInputs).Size;

            Size<float> RequestedSize(Size<float> size) => axis switch
            {
                RequestedAxis.Horizontal => new Size<float>(size.Width, 0f),
                RequestedAxis.Vertical => new Size<float>(0f, size.Height),
                _ => size,
            };
            Assert.True(expected.Equals(RequestedSize(layout)), $"full layout (empty={empty}): {RequestedSize(layout)}");
            Assert.True(expected.Equals(RequestedSize(measure)), $"size-only layout (empty={empty}): {RequestedSize(measure)}");
        }
    }

    [Fact]
    public void known_cross_size_obeys_min_max_and_padding_border_floor()
    {
        static Size<float?> KnownSize(float height) => new(100f, height);
        static Size<float> ExpectedSize(float height) => new(100f, height);

        float top = 2.1f;
        float bottom = 10.2f;
        float scrollbar = 6f;
        float fractionalExpected = top + (bottom + scrollbar) - scrollbar;

        (Style Style, float KnownHeight, float ExpectedHeight)[] cases =
        {
            (new Style { MinSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Auto, LengthPercentageAuto.Length(30f)) }, 20f, 30f),
            (new Style { MaxSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Auto, LengthPercentageAuto.Length(30f)) }, 40f, 30f),
            (
                new Style
                {
                    Padding = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(15f), LengthPercentage.Zero),
                    Border = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(10f)),
                    Overflow = new Point<Overflow>(Overflow.Scroll, Overflow.Visible),
                    ScrollbarWidth = 6f,
                },
                20f,
                25f),
            (
                new Style
                {
                    Padding = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(top), LengthPercentage.Zero),
                    Border = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(bottom)),
                    Overflow = new Point<Overflow>(Overflow.Scroll, Overflow.Visible),
                    ScrollbarWidth = scrollbar,
                },
                10f,
                fractionalExpected),
        };

        foreach ((Style style, float knownHeight, float expectedHeight) in cases)
        {
            AssertFlexSize(style, KnownSize(knownHeight), RequestedAxis.Both, ExpectedSize(expectedHeight));
        }
    }

    [Fact]
    public void horizontal_only_cross_size_obeys_constraints()
    {
        AssertFlexSize(
            new Style
            {
                FlexDirection = FlexDirection.Column,
                MinSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Length(30f), LengthPercentageAuto.Auto),
            },
            new Size<float?>(20f, null),
            RequestedAxis.Horizontal,
            new Size<float>(30f, 0f));
    }

    [Fact]
    public void known_fractional_main_size_is_not_reconstructed_from_inner_size()
    {
        (FlexDirection Direction, Size<float> Expected)[] cases =
        {
            (FlexDirection.Row, new Size<float>(12.3f, 100f)),
            (FlexDirection.Column, new Size<float>(100f, 12.3f)),
        };

        foreach ((FlexDirection flexDirection, Size<float> expected) in cases)
        {
            AssertFlexSize(
                new Style
                {
                    FlexDirection = flexDirection,
                    Size = Size.FromLengths(expected.Width, expected.Height),
                    Padding = new Rect<LengthPercentage>(LengthPercentage.Length(2.1f), LengthPercentage.Zero, LengthPercentage.Length(2.1f), LengthPercentage.Zero),
                },
                Size.None,
                RequestedAxis.Both,
                expected);
        }
    }

    // Leaf layout aspect-ratio sizing (upstream src/compute/leaf.rs unit tests)

    private static void AssertLeafSize(Style style, Size<float?> knownDimensions, Size<float> measuredSize, Size<float> expectedSize, bool measureForSize)
    {
        foreach (RunMode runMode in new[] { RunMode.ComputeSize, RunMode.PerformLayout })
        {
            LayoutInput inputs = LayoutInput.Hidden;
            inputs.RunMode = runMode;
            inputs.KnownDimensions = knownDimensions;
            bool measured = false;
            LayoutOutput output = Compute.ComputeLeafLayout(inputs, style, (_, _) => 0f, (_, _) =>
            {
                measured = true;
                return measuredSize;
            });
            Assert.Equal(expectedSize, output.Size);
            Assert.Equal(runMode == RunMode.PerformLayout || measureForSize, measured);
        }
    }

    [Fact]
    public void aspect_ratio_preserves_independently_definite_axes()
    {
        Style style = new() { Size = Size.FromLengths(100f, 20f), AspectRatio = 2f };
        AssertLeafSize(style, Size.None, Size.Zero, new Size<float>(100f, 20f), false);
        AssertLeafSize(style, new Size<float?>(120f, null), Size.Zero, new Size<float>(120f, 20f), false);
        AssertLeafSize(new Style { AspectRatio = 2f }, new Size<float?>(100f, 20f), Size.Zero, new Size<float>(100f, 20f), false);
    }

    [Fact]
    public void aspect_ratio_uses_clamped_source_and_content_box_for_auto_height()
    {
        Style NewStyle() => new()
        {
            BoxSizing = BoxSizing.ContentBox,
            Size = new Size<Dimension>(Dimension.Length(80f), Dimension.Auto),
            Padding = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Length(20f), LengthPercentage.Zero, LengthPercentage.Zero),
            Border = new Rect<LengthPercentage>(LengthPercentage.Zero, LengthPercentage.Zero, LengthPercentage.Length(4f), LengthPercentage.Zero),
            AspectRatio = 2f,
        };

        AssertLeafSize(NewStyle(), Size.None, Size.Zero, new Size<float>(100f, 44f), false);
        Style maxWidthStyle = NewStyle();
        maxWidthStyle.MaxSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Length(60f), LengthPercentageAuto.Auto);
        AssertLeafSize(maxWidthStyle, Size.None, Size.Zero, new Size<float>(80f, 34f), false);
        AssertLeafSize(NewStyle(), new Size<float?>(140f, null), Size.Zero, new Size<float>(140f, 64f), false);
    }

    [Fact]
    public void aspect_ratio_respects_max_height_on_either_side_of_transfer()
    {
        Size<LengthPercentageAuto> maxSize = new(LengthPercentageAuto.Auto, LengthPercentageAuto.Length(25f));
        AssertLeafSize(
            new Style { Size = new Size<Dimension>(Dimension.Auto, Dimension.Length(100f)), MaxSize = maxSize, AspectRatio = 2f },
            Size.None,
            Size.Zero,
            new Size<float>(50f, 25f),
            false);
        AssertLeafSize(
            new Style { Size = new Size<Dimension>(Dimension.Length(100f), Dimension.Auto), MaxSize = maxSize, AspectRatio = 2f },
            Size.None,
            Size.Zero,
            new Size<float>(100f, 25f),
            false);
    }

    [Fact]
    public void aspect_ratio_accounts_for_content_when_both_style_axes_are_auto()
    {
        AssertLeafSize(new Style { AspectRatio = 2f }, Size.None, new Size<float>(100f, 10f), new Size<float>(100f, 50f), true);
        AssertLeafSize(new Style { AspectRatio = 2f }, new Size<float?>(100f, null), new Size<float>(120f, 80f), new Size<float>(100f, 80f), true);
        AssertLeafSize(
            new Style { MaxSize = new Size<LengthPercentageAuto>(LengthPercentageAuto.Auto, LengthPercentageAuto.Length(25f)), AspectRatio = 2f },
            new Size<float?>(100f, null),
            Size.Zero,
            new Size<float>(100f, 25f),
            true);
    }
}
