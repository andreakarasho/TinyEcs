namespace TaffySharp;

public static partial class Compute
{
    /// <summary>
    /// Compute the size of a leaf node (node with no children).
    /// <paramref name="measureFunction"/> receives the known dimensions and the available space and returns the content size.
    /// </summary>
    public static LayoutOutput ComputeLeafLayout(
        LayoutInput inputs,
        ICoreStyle style,
        Func<object, float, float> resolveCalcValue,
        Func<Size<float?>, Size<AvailableSpace>, Size<float>> measureFunction)
    {
        Size<float?> knownDimensions = inputs.KnownDimensions;
        Size<float?> parentSize = inputs.ParentSize;
        Size<AvailableSpace> availableSpace = inputs.AvailableSpace;
        SizingMode sizingMode = inputs.SizingMode;
        RunMode runMode = inputs.RunMode;

        // Note: both horizontal and vertical percentage padding/borders are resolved against the container's inline size (i.e. width).
        // This is not a bug, but is how CSS is specified (see: https://developer.mozilla.org/en-US/docs/Web/CSS/padding#values)
        Rect<float> padding = style.Padding.ResolveOrZero(parentSize.Width, resolveCalcValue);
        Rect<float> border = style.Border.ResolveOrZero(parentSize.Width, resolveCalcValue);
        Rect<float> paddingBorder = padding.Add(border);
        Size<float> pbSum = paddingBorder.SumAxes();
        Size<float> boxSizingAdjustment = style.BoxSizing == BoxSizing.ContentBox ? pbSum : Size.Zero;

        // Resolve node's preferred/min/max sizes (width/heights) against the available space (percentages resolve to pixel values)
        // For ContentSize mode, we pretend that the node has no size styles as these should be ignored.
        Size<float?> styleSize;
        Size<float?> nodeMinSize;
        Size<float?> nodeMaxSize;
        float? aspectRatio;
        if (sizingMode == SizingMode.ContentSize)
        {
            styleSize = Size.None;
            nodeMinSize = Size.None;
            nodeMaxSize = Size.None;
            aspectRatio = null;
        }
        else
        {
            aspectRatio = style.AspectRatio;
            styleSize = style.Size.MaybeResolve(parentSize, resolveCalcValue).MaybeAdd(boxSizingAdjustment);
            Size<float?> styleMinSize = style.MinSize
                .MaybeResolve(parentSize, resolveCalcValue)
                .MaybeApplyAspectRatio(aspectRatio)
                .MaybeAdd(boxSizingAdjustment);
            Size<float?> styleMaxSize = style.MaxSize.MaybeResolve(parentSize, resolveCalcValue).MaybeAdd(boxSizingAdjustment);

            nodeMinSize = styleMinSize;
            nodeMaxSize = styleMaxSize;
        }

        LeafSizing sizing = new(nodeMinSize, nodeMaxSize, pbSum, boxSizingAdjustment, aspectRatio);
        Size<float?> nodeSize = sizing.PreferredSize(knownDimensions, styleSize);

        // Scrollbar gutters are reserved when the overflow property is set to Overflow.Scroll.
        // However, the axis are switched (transposed) because a node that scrolls vertically needs
        // *horizontal* space to be reserved for a scrollbar
        Point<Overflow> overflow = style.Overflow;
        float scrollbarWidth = style.ScrollbarWidth;
        Point<float> scrollbarGutter = new(overflow.Y == Overflow.Scroll ? scrollbarWidth : 0f, overflow.X == Overflow.Scroll ? scrollbarWidth : 0f);
        // TODO: make side configurable based on the direction property
        Rect<float> contentBoxInset = paddingBorder;
        contentBoxInset.Right += scrollbarGutter.X;
        contentBoxInset.Bottom += scrollbarGutter.Y;

        bool hasStylesPreventingBeingCollapsedThrough = !style.IsBlock
            || overflow.X.IsScrollContainer()
            || overflow.Y.IsScrollContainer()
            || style.Position.IsOutOfFlow()
            || style.Contain.EstablishesIndependentFormattingContext()
            || padding.Top > 0f
            || padding.Bottom > 0f
            || border.Top > 0f
            || border.Bottom > 0f
            || nodeSize.Height is > 0f
            || nodeMinSize.Height is > 0f;

        // Return early if both width and height are known
        if (runMode == RunMode.ComputeSize
            && hasStylesPreventingBeingCollapsedThrough
            && nodeSize.Width.HasValue
            && nodeSize.Height.HasValue)
        {
            return new LayoutOutput { Size = sizing.UsedSize(nodeSize, Size.Zero) };
        }

        // Compute available space
        Size<AvailableSpace> measureAvailableSpace = new(
            availableSpace.Width
                .MaybeSet(nodeSize.Width)
                .MapDefiniteValue((nodeMinSize.Width, nodeMaxSize.Width, contentBoxInset.HorizontalAxisSum()), static (size, s) => size.MaybeClamp(s.Item1, s.Item2) - s.Item3),
            availableSpace.Height
                .MaybeSet(nodeSize.Height)
                .MapDefiniteValue((nodeMinSize.Height, nodeMaxSize.Height, contentBoxInset.VerticalAxisSum()), static (size, s) => size.MaybeClamp(s.Item1, s.Item2) - s.Item3));

        // Measure node
        Size<float> measuredSize = measureFunction(
            runMode switch
            {
                RunMode.ComputeSize => knownDimensions,
                RunMode.PerformLayout => Size.None,
                _ => throw new InvalidOperationException("unreachable"),
            },
            measureAvailableSpace);
        Size<float> size = sizing.UsedSize(nodeSize, measuredSize.Add(contentBoxInset.SumAxes()));

        // A scroll container's own padding at the end of the content is part of its scrollable
        // overflow region, so it is included in the overflow rect. Boxes that are not scroll
        // containers do not extend their overflow region by their own padding.
        bool isScrollContainer = overflow.X.IsScrollContainer() || overflow.Y.IsScrollContainer();
        bool isRtl = style.Direction.IsRtl();
        float startPadding = isRtl ? padding.Right : padding.Left;
        float endPadding = isRtl ? padding.Left : padding.Right;
        Rect<float> scrollableOverflowRect = new(
            0f,
            startPadding + measuredSize.Width + (isScrollContainer ? endPadding : 0f),
            0f,
            padding.Top + measuredSize.Height + (isScrollContainer ? padding.Bottom : 0f));

        return new LayoutOutput
        {
            Size = size,
            ScrollableOverflowRect = scrollableOverflowRect,
            MarginsCanCollapseThrough = !hasStylesPreventingBeingCollapsedThrough && size.Height == 0f && measuredSize.Height == 0f,
        };
    }

    /// <summary>Resolved constraints for the preferred and used sizes of a leaf.</summary>
    private readonly struct LeafSizing
    {
        /// <summary>Minimum border-box size.</summary>
        private readonly Size<float?> _minSize;
        /// <summary>Maximum border-box size.</summary>
        private readonly Size<float?> _maxSize;
        /// <summary>Padding and border floor, even if it exceeds the maximum.</summary>
        private readonly Size<float> _paddingBorder;
        /// <summary>Inset to the box that the aspect ratio applies to.</summary>
        private readonly Size<float> _boxSizingAdjustment;
        /// <summary>Preferred width-to-height ratio.</summary>
        private readonly float? _aspectRatio;

        public LeafSizing(Size<float?> minSize, Size<float?> maxSize, Size<float> paddingBorder, Size<float> boxSizingAdjustment, float? aspectRatio)
        {
            _minSize = minSize;
            _maxSize = maxSize;
            _paddingBorder = paddingBorder;
            _boxSizingAdjustment = boxSizingAdjustment;
            _aspectRatio = aspectRatio;
        }

        /// <summary>Merge caller and style dimensions, then transfer a styled size to an unresolved axis.</summary>
        public Size<float?> PreferredSize(Size<float?> knownDimensions, Size<float?> styleSize)
        {
            Size<float?> size = knownDimensions.Or(styleSize);
            if (_aspectRatio is not float ratio)
            {
                return size;
            }

            if (size.Width is float width && !size.Height.HasValue && styleSize.Width.HasValue)
            {
                return new Size<float?>(width, HeightFromWidth(ClampWidth(width), ratio));
            }

            if (!size.Width.HasValue && size.Height is float height && styleSize.Height.HasValue)
            {
                float contentHeight = ClampHeight(height) - _boxSizingAdjustment.Height;
                return new Size<float?>(contentHeight * ratio + _boxSizingAdjustment.Width, height);
            }

            return size;
        }

        /// <summary>Resolve the final border-box size, including a ratio floor for measured height.</summary>
        public Size<float> UsedSize(Size<float?> preferred, Size<float> measured)
        {
            float width = ClampWidth(preferred.Width ?? measured.Width);
            float height = preferred.Height is float preferredHeight
                ? preferredHeight
                : _aspectRatio is float ratio
                    ? MathHelpers.Max(measured.Height, HeightFromWidth(width, ratio))
                    : measured.Height;
            return new Size<float>(width, ClampHeight(height));
        }

        /// <summary>Apply the width bounds and padding/border floor.</summary>
        private float ClampWidth(float width) =>
            MathHelpers.Max(width.MaybeClamp(_minSize.Width, _maxSize.Width), _paddingBorder.Width);

        /// <summary>Apply the height bounds and padding/border floor.</summary>
        private float ClampHeight(float height) =>
            MathHelpers.Max(height.MaybeClamp(_minSize.Height, _maxSize.Height), _paddingBorder.Height);

        /// <summary>Transfer width to height in the box-sizing basis.</summary>
        private float HeightFromWidth(float width, float ratio) =>
            (width - _boxSizingAdjustment.Width) / ratio + _boxSizingAdjustment.Height;
    }
}
