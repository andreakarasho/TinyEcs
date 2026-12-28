namespace TaffySharp;

/// <summary>The intermediate results of a flexbox calculation for a single item.</summary>
internal sealed class FlexItem
{
    /// <summary>The identifier for the associated node.</summary>
    public NodeId Node;

    /// <summary>The order of the node relative to its siblings.</summary>
    public uint Order;

    /// <summary>The base size of this item.</summary>
    public Size<float?> Size;

    /// <summary>The size style of this item (used for sizing keywords).</summary>
    public Size<Dimension> SizeStyle;

    /// <summary>The minimum allowable size of this item.</summary>
    public Size<float?> MinSize;

    /// <summary>The maximum allowable size of this item.</summary>
    public Size<float?> MaxSize;

    /// <summary>The preferred aspect ratio.</summary>
    public float? AspectRatio;

    /// <summary>The cross-alignment of this item.</summary>
    public AlignItems AlignSelf;

    /// <summary>The overflow style of the item.</summary>
    public Point<Overflow> Overflow;

    /// <summary>The containment of the item.</summary>
    public Contain Contain;

    /// <summary>The width of the scrollbars (if it has any).</summary>
    public float ScrollbarWidth;

    /// <summary>The flex shrink style of the item.</summary>
    public float FlexShrink;

    /// <summary>The flex grow style of the item.</summary>
    public float FlexGrow;

    /// <summary>Whether the flex base size is definite.</summary>
    public bool FlexBasisIsDefinite;

    /// <summary>The minimum size of the item. This differs from MinSize above because it also takes into account content based automatic minimum sizes.</summary>
    public float ResolvedMinimumMainSize;

    /// <summary>The final offset of this item (relative position).</summary>
    public Size<float> RelativeInset;

    /// <summary>The margin of this item.</summary>
    public Rect<float> Margin;

    /// <summary>Whether each margin is an auto margin or not.</summary>
    public Rect<bool> MarginIsAuto;

    /// <summary>The padding of this item.</summary>
    public Rect<float> Padding;

    /// <summary>The border of this item.</summary>
    public Rect<float> Border;

    /// <summary>The default size of this item.</summary>
    public float FlexBasis;

    /// <summary>The default size of this item, minus padding and border.</summary>
    public float InnerFlexBasis;

    /// <summary>The amount by which this item has deviated from its target size.</summary>
    public float Violation;

    /// <summary>Is the size of this item locked.</summary>
    public bool Frozen;

    /// <summary>Either the max- or min- content flex fraction.</summary>
    public float ContentFlexFraction;

    /// <summary>The proposed inner size of this item.</summary>
    public Size<float> HypotheticalInnerSize;

    /// <summary>The proposed outer size of this item.</summary>
    public Size<float> HypotheticalOuterSize;

    /// <summary>The size that this item wants to be.</summary>
    public Size<float> TargetSize;

    /// <summary>The size that this item wants to be, plus any padding and border.</summary>
    public Size<float> OuterTargetSize;

    /// <summary>The position of the bottom edge of this item.</summary>
    public float Baseline;

    /// <summary>A temporary value for the main offset.</summary>
    public float OffsetMain;

    /// <summary>A temporary value for the cross offset.</summary>
    public float OffsetCross;

    /// <summary>Out-of-flow candidates bubbled up from the item's subtree.</summary>
    public OofCandidates OofCandidates;

    /// <summary>Back to a fresh item (the pool reuses them).</summary>
    public void Reset()
    {
        Node = default;
        Order = default;
        Size = default;
        SizeStyle = default;
        MinSize = default;
        MaxSize = default;
        AspectRatio = default;
        AlignSelf = default;
        Overflow = default;
        Contain = default;
        ScrollbarWidth = default;
        FlexShrink = default;
        FlexGrow = default;
        FlexBasisIsDefinite = default;
        ResolvedMinimumMainSize = default;
        RelativeInset = default;
        Margin = default;
        MarginIsAuto = default;
        Padding = default;
        Border = default;
        FlexBasis = default;
        InnerFlexBasis = default;
        Violation = default;
        Frozen = default;
        ContentFlexFraction = default;
        HypotheticalInnerSize = default;
        HypotheticalOuterSize = default;
        TargetSize = default;
        OuterTargetSize = default;
        Baseline = default;
        OffsetMain = default;
        OffsetCross = default;
        OofCandidates = default;
    }

    /// <summary>Returns the box sizing adjustment (padding + border for content-box sizing).</summary>
    public Size<float> BoxSizingAdjustment(ICoreStyle style) =>
        style.BoxSizing == BoxSizing.ContentBox ? Padding.Add(Border).SumAxes() : TaffySharp.Size.Zero;

    /// <summary>Returns true if the item is a scroll container.</summary>
    public bool IsScrollContainer() => Overflow.X.IsScrollContainer() | Overflow.Y.IsScrollContainer();

    /// <summary>Whether the item stretches to fill its flex line in the cross axis.</summary>
    public bool IsStretched(FlexDirection dir)
    {
        Dimension crossSize = SizeStyle.Cross(dir);
        return !MarginIsAuto.CrossStart(dir)
            && !MarginIsAuto.CrossEnd(dir)
            && (crossSize.IsStretch() || (AlignSelf == AlignItems.Stretch && crossSize.IsAuto()));
    }

    /// <summary>Whether the item participates in baseline alignment.</summary>
    public bool ParticipatesInBaselineAlignment(FlexDirection dir) =>
        AlignSelf == AlignItems.Baseline && !MarginIsAuto.CrossStart(dir) && !MarginIsAuto.CrossEnd(dir);
}

/// <summary>A line of flex items (a contiguous run of the container's items in document order).</summary>
internal sealed class FlexLine
{
    public FlexLine(List<FlexItem> items) => Items = items;

    public FlexLine() => Items = null!;

    /// <summary>The items in this line.</summary>
    public List<FlexItem> Items;

    /// <summary>The dimensions of the cross-axis.</summary>
    public float CrossSize;

    /// <summary>The relative offset of the cross-axis.</summary>
    public float OffsetCross;
}

/// <summary>Values that are constant for the duration of the flex algorithm (some are filled in as it runs).</summary>
internal sealed class AlgoConstants
{
    public FlexDirection Dir;
    public Direction LayoutDirection;
    public bool IsRow;
    public bool IsColumn;
    public bool IsWrap;
    public bool IsWrapReverse;
    public bool IsBalance;
    public ushort? LineCount;
    public Size<float?> MinSize;
    public Size<float?> MaxSize;
    public Rect<float> Border;
    public Rect<float> ContentBoxInset;
    public Point<float> ScrollbarGutter;
    public bool IsScrollContainer;
    public Size<float> Gap;
    public AlignItems AlignItems;
    public AlignContent AlignContent;
    public AlignContent JustifyContent;
    public Size<float?> NodeOuterSize;
    public Size<float?> NodeInnerSize;
    public bool KnownMainSizeIsDefinite;

    /// <summary>
    /// Whether the known cross size of the node (if any) is definite. This is false when a parent
    /// imposes a cross size on this node that is derived from the node's own content, in which case
    /// it is indefinite for the purposes of resolving percentage sizes of items.
    /// </summary>
    public bool KnownCrossSizeIsDefinite;
    public bool HasDefiniteMainSize;
    public bool HasDefiniteCrossSize;
    public Size<float> ContainerSize;
    public Size<float> InnerContainerSize;

    /// <summary>
    /// The cross space available to one line: with <c>flex-line-count</c> above one, the space is
    /// divided between that many lines (minus the gaps between them).
    /// </summary>
    public float DividedCrossSpace(float crossAvailableSpace)
    {
        if (LineCount is ushort lineCount && lineCount > 1)
        {
            float count = lineCount;
            return (crossAvailableSpace - ((count - 1f) * Gap.Cross(Dir))) / count;
        }

        return crossAvailableSpace;
    }
}

/// <summary>
/// The flex algorithm's working objects (items, lines, constants and their lists), reused across
/// layouts. A container takes them as a stack frame: <see cref="Enter"/> before, <see cref="Leave"/>
/// after, so the nested layouts of its children (which run in between) take the ones above its own.
/// </summary>
internal sealed class FlexScratch
{
    [ThreadStatic] private static FlexScratch? s_current;

    public static FlexScratch Current => s_current ??= new FlexScratch();

    private readonly List<FlexItem> _items = new();
    private readonly List<FlexLine> _lines = new();
    private readonly List<AlgoConstants> _constants = new();
    private readonly List<List<FlexItem>> _itemLists = new();
    private readonly List<List<FlexLine>> _lineLists = new();
    private int _item, _line, _constant, _itemList, _lineList;

    public readonly record struct Mark(int Item, int Line, int Constant, int ItemList, int LineList);

    public Mark Enter() => new(_item, _line, _constant, _itemList, _lineList);

    public void Leave(Mark m) => (_item, _line, _constant, _itemList, _lineList) = (m.Item, m.Line, m.Constant, m.ItemList, m.LineList);

    public FlexItem Item()
    {
        if (_item == _items.Count)
            _items.Add(new FlexItem());
        FlexItem item = _items[_item++];
        item.Reset();
        return item;
    }

    public FlexLine Line(List<FlexItem> items)
    {
        if (_line == _lines.Count)
            _lines.Add(new FlexLine());
        FlexLine line = _lines[_line++];
        line.Items = items;
        line.CrossSize = 0f;
        line.OffsetCross = 0f;
        return line;
    }

    /// <summary>Every field is set by the caller.</summary>
    public AlgoConstants Constants()
    {
        if (_constant == _constants.Count)
            _constants.Add(new AlgoConstants());
        return _constants[_constant++];
    }

    public List<FlexItem> ItemList()
    {
        if (_itemList == _itemLists.Count)
            _itemLists.Add(new List<FlexItem>());
        List<FlexItem> list = _itemLists[_itemList++];
        list.Clear();
        return list;
    }

    public List<FlexLine> LineList()
    {
        if (_lineList == _lineLists.Count)
            _lineLists.Add(new List<FlexLine>());
        List<FlexLine> list = _lineLists[_lineList++];
        list.Clear();
        return list;
    }
}
