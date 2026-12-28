namespace TaffySharp;

/// <summary>A slot for non-BFC-establishing (in-flow) content within a block formatting context that contains floats.</summary>
public struct ContentSlot
{
    /// <summary>The id of the float segment the slot is in (if any).</summary>
    public int? SegmentId;
    /// <summary>The x position of the start of the slot.</summary>
    public float X;
    /// <summary>The y position of the start of the slot.</summary>
    public float Y;
    /// <summary>The width of the slot.</summary>
    public float Width;
    /// <summary>
    /// How far down from the slot's top its width stays valid: content taller than this may be beside further floats.
    /// </summary>
    public float Height;
}

/// <summary>A slot for a box that establishes a new block formatting context (and thus must avoid floats).</summary>
public struct BfcSlot
{
    /// <summary>The id of the float segment the slot is in (if any).</summary>
    public int? SegmentId;
    /// <summary>The x position of the box's border box.</summary>
    public float X;
    /// <summary>The y position of the box's border box.</summary>
    public float Y;
    /// <summary>The width available to the box's border box (which must not overlap any float).</summary>
    public float BorderWidth;
    /// <summary>The width an auto-width box stretches to (its margins may overlap floats).</summary>
    public float StretchWidth;
    /// <summary>
    /// How far down from the slot's top its widths stay valid: a box taller than this may be beside further floats.
    /// </summary>
    public float Height;
}

/// <summary>A floated box that has been placed within a <see cref="FloatContext"/>.</summary>
public struct PlacedFloatedBox
{
    /// <summary>The width of the box.</summary>
    public float Width;
    /// <summary>The height of the box.</summary>
    public float Height;
    /// <summary>
    /// Horizontal distance from the edge of the container that the box is floated towards (distance from the left
    /// for left floats, from the right for right floats).
    /// </summary>
    public float XInset;
    /// <summary>Vertical distance from the top edge of the container.</summary>
    public float Y;
    /// <summary>
    /// The caller-defined id that the box was placed with (0 when it was placed without one).
    /// </summary>
    public ulong Id;
}

internal static class FloatConstants
{
    /// <summary>
    /// Tolerance used when checking whether a box fits in a horizontal space, to absorb <c>f32</c>
    /// rounding errors (e.g. percentage widths and margins that sum to exactly 100% may otherwise
    /// exceed the container width and spuriously wrap).
    /// </summary>
    public const float FitTolerance = 0.001f;
}

/// <summary>
/// The distances that a horizontal band of space is inset from the left and right edges of a
/// container. Used for the space taken up by floats, and for the position of a containing block
/// within a block formatting context.
/// </summary>
public struct FloatInsets : IEquatable<FloatInsets>
{
    /// <summary>The inset from the left edge.</summary>
    public float Left;
    /// <summary>The inset from the right edge.</summary>
    public float Right;

    /// <summary>Zero insets on both sides.</summary>
    public static readonly FloatInsets Zero = new(0f, 0f);

    /// <summary>
    /// A containing block can extend beyond the BFC, so a real float edge can have a zero or
    /// negative inset. An empty side must leave any such inset unchanged when combining segments with <c>max</c>.
    /// </summary>
    internal static readonly FloatInsets NoFloats = new(float.NegativeInfinity, float.NegativeInfinity);

    public FloatInsets(float left, float right)
    {
        Left = left;
        Right = right;
    }

    /// <summary>Convert the <c>[left, right]</c> array form of the 0.1.0 API.</summary>
    internal static FloatInsets FromArray(float[] insets) => new(insets[0], insets[1]);

    /// <summary>The inset on the side that a box floated in <paramref name="direction"/> is floated towards.</summary>
    public float this[FloatDirection direction]
    {
        readonly get => direction == FloatDirection.Left ? Left : Right;
        set
        {
            if (direction == FloatDirection.Left)
            {
                Left = value;
            }
            else
            {
                Right = value;
            }
        }
    }

    /// <summary>The sum of the left and right insets.</summary>
    public readonly float Sum() => Left + Right;

    /// <summary>The larger of the two insets on each side.</summary>
    public readonly FloatInsets Max(FloatInsets other) => new(MathHelpers.Max(Left, other.Left), MathHelpers.Max(Right, other.Right));

    /// <summary>Whether a float occupies horizontal space on this side.</summary>
    internal readonly bool HasFloat(FloatDirection side) => this[side] != float.NegativeInfinity;

    /// <summary>Whether either edge would narrow the space left by <paramref name="other"/>.</summary>
    internal readonly bool Narrows(FloatInsets other) => Left > other.Left || Right > other.Right;

    public static FloatInsets operator +(FloatInsets a, FloatInsets b) => new(a.Left + b.Left, a.Right + b.Right);

    public readonly bool Equals(FloatInsets other) => Left.Equals(other.Left) && Right.Equals(other.Right);

    public override readonly bool Equals(object? obj) => obj is FloatInsets other && Equals(other);

    public override readonly int GetHashCode() => (Left, Right).GetHashCode();

    public static bool operator ==(FloatInsets a, FloatInsets b) => a.Equals(b);

    public static bool operator !=(FloatInsets a, FloatInsets b) => !a.Equals(b);
}

/// <summary>A non-overlapping horizontal segment of the Block Formatting Context container.</summary>
internal sealed class Segment
{
    /// <summary>The vertical start of the segment.</summary>
    public float YStart;
    /// <summary>The vertical end of the segment.</summary>
    public float YEnd;
    /// <summary>Only the edges of floats occupying this segment, relative to the BFC.</summary>
    public FloatInsets Insets = FloatInsets.NoFloats;

    public bool YContains(float y) => YStart <= y && y < YEnd;

    /// <summary>Whether the segment can fit the passed floated box (in the horizontal axis).</summary>
    public bool FitsFloatWidth(Size<float> floatedBox, FloatDirection direction, float bfcWidth, FloatInsets cbInsets) =>
        FloatContext.FloatFitsHorizontally(floatedBox.Width, direction, bfcWidth, Insets, cbInsets);
}

/// <summary>
/// Helper type for placing a single floated box: given a pinned starting y position, determines if there is
/// any x position such that there is sufficient horizontal space for the box across its entire height.
/// </summary>
internal struct FloatFitter
{
    private readonly float _bfcWidth;
    private double _slotHeight;
    private FloatInsets _floatInsets;
    private readonly FloatInsets _cbInsets;

    public FloatFitter(float bfcWidth, float slotHeight, FloatInsets cbInsets)
    {
        _bfcWidth = bfcWidth;
        _slotHeight = slotHeight;
        _floatInsets = FloatInsets.NoFloats;
        _cbInsets = cbInsets;
    }

    // Horizontal fitting

    /// <summary>Union the insets of another segment. This is a "max" of the insets on each side.</summary>
    public void UnionInsets(FloatInsets insets) => _floatInsets = _floatInsets.Max(insets);

    /// <summary>The inset (on the side the box is floated towards) that the box would be placed at.</summary>
    public readonly float PlacedInset(FloatDirection direction) => MathHelpers.Max(_floatInsets[direction], _cbInsets[direction]);

    public readonly bool FitsHorizontally(float width, FloatDirection direction) =>
        FloatContext.FloatFitsHorizontally(width, direction, _bfcWidth, _floatInsets, _cbInsets);

    // Vertical fitting
    public void AddHeight(float height) => _slotHeight += height;

    public readonly bool FitsVertically(float height) => _slotHeight >= height;
}

/// <summary>The float state of a block formatting context: placed floats and the segments they divide the context into.</summary>
public sealed class FloatContext
{
    private float _availableWidth;
    private bool _hasFloats;
    private readonly List<PlacedFloatedBox> _leftFloats = new();
    private readonly List<PlacedFloatedBox> _rightFloats = new();
    private readonly List<Segment> _segments = new();
    // Rust `last_placed_floats: [Range<usize>; 2]`
    private readonly int[] _lastPlacedStart = new int[2];
    private readonly int[] _lastPlacedEnd = new int[2];
    private readonly float?[] _clearBottoms = new float?[2];
    private float? _floatCeiling;

    public FloatContext()
    {
    }

    /// <summary>A copy that shares no state with this context, e.g. to place floats and then back out.</summary>
    public FloatContext Clone()
    {
        FloatContext clone = new() { _availableWidth = _availableWidth, _hasFloats = _hasFloats, _floatCeiling = _floatCeiling };
        clone._leftFloats.AddRange(_leftFloats);
        clone._rightFloats.AddRange(_rightFloats);
        foreach (Segment segment in _segments)
        {
            clone._segments.Add(new Segment { YStart = segment.YStart, YEnd = segment.YEnd, Insets = segment.Insets });
        }
        _lastPlacedStart.CopyTo(clone._lastPlacedStart, 0);
        _lastPlacedEnd.CopyTo(clone._lastPlacedEnd, 0);
        _clearBottoms.CopyTo(clone._clearBottoms, 0);
        return clone;
    }

    /// <summary>Whether any float has been placed in this context.</summary>
    public bool HasFloats() => _hasFloats;

    /// <summary>Whether any float extends below <paramref name="minY"/>.</summary>
    public bool HasActiveFloats(float minY) => _hasFloats && _segments.Count > 0 && _segments[_segments.Count - 1].YEnd > minY;

    /// <summary>
    /// Set the width of the block formatting context, which positions relative to its right edge (right floats)
    /// are resolved against. It is 0 until set.
    /// </summary>
    public void SetWidth(float availableWidth) => _availableWidth = availableWidth;

    /// <summary>The left floats in the order they were placed. Positions are relative to the context.</summary>
    public IReadOnlyList<PlacedFloatedBox> LeftFloats() => _leftFloats;

    /// <summary>The right floats in the order they were placed. Positions are relative to the context.</summary>
    public IReadOnlyList<PlacedFloatedBox> RightFloats() => _rightFloats;

    /// <summary>
    /// Whether a floated box of the given width fits horizontally given the float insets and containing block
    /// insets that apply to it. From its position (the further-in of the float edge and the containing block
    /// edge on its lead side) it must not overlap any float on the trail side (CSS2 9.5.1 rule 3), and must not
    /// extend past the containing block's trail edge if there is a float on its lead side (rule 7).
    /// </summary>
    internal static bool FloatFitsHorizontally(float width, FloatDirection direction, float bfcWidth, FloatInsets floatInsets, FloatInsets cbInsets)
    {
        FloatDirection lead = direction;
        FloatDirection trail = direction.Opposite();
        float xInset = MathHelpers.Max(floatInsets[lead], cbInsets[lead]);
        bool fitsOppositeFloats =
            !floatInsets.HasFloat(trail) || xInset + width <= bfcWidth - floatInsets[trail] + FloatConstants.FitTolerance;
        bool fitsContainingBlock =
            !floatInsets.HasFloat(lead) || xInset + width <= bfcWidth - cbInsets[trail] + FloatConstants.FitTolerance;
        return fitsOppositeFloats && fitsContainingBlock;
    }

    private void SubdivideSegment(int idx, float divideAtY)
    {
        Segment oldSegment = _segments[idx];
        Segment newSegment = new() { Insets = oldSegment.Insets, YStart = divideAtY, YEnd = oldSegment.YEnd };
        if (!oldSegment.YContains(divideAtY) || oldSegment.YStart == divideAtY)
        {
            throw new InvalidOperationException("assertion failed: old_segment.y.contains(&divide_at_y) && old_segment.y.start != divide_at_y");
        }

        oldSegment.YEnd = divideAtY;
        _segments.Insert(idx + 1, newSegment);
    }

    /// <summary>The (x, y) coordinates of a box previously placed in the context on the <paramref name="direction"/> side.</summary>
    internal Point<float> PlacedPosition(PlacedFloatedBox placed, FloatDirection direction) => direction == FloatDirection.Left
        ? new Point<float>(placed.XInset, placed.Y)
        : new Point<float>(_availableWidth - placed.XInset - placed.Width, placed.Y);

    private void UpdateLastPlacedFloat(FloatDirection direction, int placementStart, int placementEnd)
    {
        int slot = (int)direction;
        _lastPlacedStart[slot] = Math.Max(_lastPlacedStart[slot], placementStart);
        _lastPlacedEnd[slot] = Math.Max(_lastPlacedEnd[slot], placementEnd);
    }

    /// <summary>
    /// Place a floated box (margin box size) at or below <paramref name="minY"/>, returning its position.
    /// The box gets the id 0.
    /// </summary>
    public Point<float> PlaceFloatedBox(Size<float> floatedBox, float minY, float[] containingBlockInsets, FloatDirection direction, Clear clear) =>
        PlaceFloatedBox(0, floatedBox, minY, FloatInsets.FromArray(containingBlockInsets), direction, clear);

    /// <summary>
    /// Position a floated box with the context, returning the (x, y) coordinates.
    /// <paramref name="id"/> is stored with the placed box and is not otherwise interpreted.
    /// </summary>
    public Point<float> PlaceFloatedBox(ulong id, Size<float> floatedBox, float minY, FloatInsets containingBlockInsets, FloatDirection direction, Clear clear)
    {
        _hasFloats = true;
        PlacedFloatedBox placedFloatedBox = PlaceFloatedBoxInner(id, floatedBox, minY, containingBlockInsets, direction, clear);

        int slot = (int)direction;
        float bottom = placedFloatedBox.Y + placedFloatedBox.Height;
        _clearBottoms[slot] = _clearBottoms[slot] is float b ? MathHelpers.Max(b, bottom) : bottom;
        float y = placedFloatedBox.Y;
        _floatCeiling = _floatCeiling is float ceiling ? MathHelpers.Max(ceiling, y) : y;

        Point<float> pos = PlacedPosition(placedFloatedBox, direction);
        if (direction == FloatDirection.Left)
        {
            _leftFloats.Add(placedFloatedBox);
        }
        else
        {
            _rightFloats.Add(placedFloatedBox);
        }

        return pos;
    }

    /// <summary>The index of the first segment in <c>_segments[hwm..]</c> that ends below <paramref name="minY"/>, or the segment count.</summary>
    private int FindStartIndex(int hwm, float minY)
    {
        for (int i = hwm; i < _segments.Count; i++)
        {
            if (_segments[i].YEnd > minY)
            {
                return i;
            }
        }

        return _segments.Count;
    }

    private PlacedFloatedBox PlaceFloatedBoxInner(ulong id, Size<float> floatedBox, float minY, FloatInsets containingBlockInsets, FloatDirection direction, Clear clear)
    {
        // Floats (including zero-sized floats) that occupy no segment still constrain the
        // position of later boxes: rule 5 (a float may not be higher than the top of any
        // earlier float) and `clear` (which clears past the bottom of floats on the
        // relevant side, regardless of their width)
        minY = MathHelpers.Max(
            MathHelpers.Max(minY, _floatCeiling ?? float.NegativeInfinity),
            ClearedThreshold(clear) ?? float.NegativeInfinity);

        // Ensure that float:
        //    - Starts at or after the last placed float in either direction (CSS2 float rule 5)
        //    - Respects "clear"
        int floatStart = Math.Max(_lastPlacedStart[0], _lastPlacedStart[1]);
        int hwm = clear switch
        {
            Clear.Left => Math.Max(floatStart, _lastPlacedEnd[0]),
            Clear.Right => Math.Max(floatStart, _lastPlacedEnd[1]),
            Clear.Both => Math.Max(_lastPlacedEnd[0], _lastPlacedEnd[1]),
            _ => floatStart,
        };

        // Ensure that float is placed in a segment at or below "min_y"
        // (ensuring that it is placed at or below min_y within it's segment happens below)
        int startIdx = FindStartIndex(hwm, minY);
        float startY = minY;
        int endIdx = startIdx;

        // Loop over remaining segments, trying to place the float in a position
        // that has space to accomodate it.
        int? start;
        int? end;
        float placedInset;
        while (true)
        {
            // Start segment does not exist: no existing segment can accomodate the float so we must
            // create a new segment below all existing segments (which always has space for it).
            if (startIdx >= _segments.Count)
            {
                start = null;
                end = null;
                placedInset = containingBlockInsets[direction];
                break;
            }

            Segment startSegment = _segments[startIdx];

            // Candidate start segment doesn't have (horizontal) space for the float:
            // => retry with the next segment
            if (!startSegment.FitsFloatWidth(floatedBox, direction, _availableWidth, containingBlockInsets))
            {
                startIdx += 1;
                endIdx = Math.Max(endIdx, startIdx);
                continue;
            }

            startY = MathHelpers.Max(startY, startSegment.YStart);
            float availableHeight = startSegment.YEnd - startY;
            FloatFitter fitter = new(_availableWidth, availableHeight, containingBlockInsets);
            fitter.UnionInsets(startSegment.Insets);

            // Pinning the start segment, loop over segments starting with the start segment
            // to find the end segment:
            //   - The selected segment range must have enough height to contain the float
            //   - All of the segments in the range must have enough horizontal width to contain the float
            bool placed = false;
            start = null;
            end = null;
            placedInset = 0f;
            while (true)
            {
                // End segment does not exist: we must create a new segment below all existing segments
                if (endIdx >= _segments.Count)
                {
                    placedInset = fitter.PlacedInset(direction);
                    start = startIdx;
                    end = null;
                    placed = true;
                    break;
                }

                Segment endSegment = _segments[endIdx];

                // Check horizontal fit. If it does not fit horizontally then it will never fit in this
                // position, so continue the outer loop to find and check a new position
                fitter.UnionInsets(endSegment.Insets);
                if (!fitter.FitsHorizontally(floatedBox.Width, direction))
                {
                    startIdx += 1;
                    endIdx = Math.Max(endIdx, startIdx);
                    break;
                }

                // Check vertical fit. If it does not (yet) fit vertically then continue the inner loop
                // to add another segment to the range of segments we are placing the float in
                if (endIdx != startIdx)
                {
                    fitter.AddHeight(endSegment.YEnd - endSegment.YStart);
                }

                if (!fitter.FitsVertically(floatedBox.Height))
                {
                    endIdx += 1;
                    continue;
                }

                placedInset = fitter.PlacedInset(direction);
                start = startIdx;
                end = endIdx;
                placed = true;
                break;
            }

            if (placed)
            {
                break;
            }
        }

        // Handle case where floated box is placed after all existing segments
        if (start is not int startIndex)
        {
            // Before the first float, the context is float-free all the way up: the first float
            // gets an empty segment above it like any other float placed below all segments, so
            // that content positioned above it (e.g. by a negative margin) is not moved down to
            // it. The first float itself may be above the top of the block formatting context
            // (`y < 0`): its containing block may be pulled up by a negative margin.
            float lastYEnd = _segments.Count > 0 ? _segments[_segments.Count - 1].YEnd : float.NegativeInfinity;
            if (startY > lastYEnd)
            {
                _segments.Add(new Segment { YStart = lastYEnd, YEnd = startY, Insets = FloatInsets.NoFloats });
            }

            float newStartY = MathHelpers.Max(lastYEnd, startY);

            // A float whose margin box has no width takes up no horizontal space, so nothing has to avoid it.
            // It still gets a segment so that it affects `clear` and the placement of later floats.
            FloatInsets newInsets = FloatInsets.NoFloats;
            if (floatedBox.Width > 0f)
            {
                newInsets[direction] = placedInset + floatedBox.Width;
            }

            _segments.Add(new Segment { YStart = newStartY, YEnd = newStartY + floatedBox.Height, Insets = newInsets });

            // Update last_placed_float
            int newStartIdx = _segments.Count - 1;
            UpdateLastPlacedFloat(direction, newStartIdx, newStartIdx + 1);

            return new PlacedFloatedBox
            {
                Id = id,
                Width = floatedBox.Width,
                Height = floatedBox.Height,
                Y = newStartY,
                XInset = placedInset,
            };
        }

        // If the floated box doesn't start at the exact same y-offset as the segment it starts in, then
        // subdivide that segment into two segments at the y-offset that the floated box starts at, and increment
        // the start index so that the floating box is placed in the second of the two segments.
        if (startY != _segments[startIndex].YStart)
        {
            SubdivideSegment(startIndex, startY);
            startIndex += 1;
            if (end is int e)
            {
                end = e + 1;
            }
        }

        // A zero-height float takes up no vertical space, but still narrows content and floats
        // whose vertical extent crosses its position, so it gets its own zero-height segment
        if (floatedBox.Height == 0f)
        {
            _segments.Insert(startIndex, new Segment { YStart = startY, YEnd = startY, Insets = _segments[startIndex].Insets });
            end = startIndex;
        }

        int finalEndIdx;
        if (end is not int endIndex)
        {
            // The float extends below all existing segments: add a segment for the part of it
            // below the last segment (its insets are set along with the other segments below)
            float lastYEnd = _segments[_segments.Count - 1].YEnd;
            float endY = startY + floatedBox.Height;
            if (endY > lastYEnd)
            {
                _segments.Add(new Segment { YStart = lastYEnd, YEnd = endY, Insets = FloatInsets.NoFloats });
            }

            finalEndIdx = _segments.Count - 1;
        }
        else
        {
            float endY = startY + floatedBox.Height;

            // Due to floating point imprecision, `end_y` may coincide with (or fall before)
            // the start of the end segment even though the sum of the candidate segment
            // heights was computed as sufficient. In that case the float effectively ends at
            // the boundary of the previous segment, so walk back to the segment that actually
            // contains `end_y`.
            while (endIndex > startIndex && endY <= _segments[endIndex].YStart)
            {
                endIndex -= 1;
            }

            // Only subdivide if `end_y` falls strictly within the segment. If it lands on
            // (or, due to floating point imprecision, beyond) a segment boundary then no
            // subdivision is needed.
            if (_segments[endIndex].YStart < endY && endY < _segments[endIndex].YEnd)
            {
                SubdivideSegment(endIndex, endY);
            }

            finalEndIdx = endIndex;
        }

        // Update inset for the range of segments that the float is placed in
        // (a float whose margin box has no width takes up no horizontal space, so it leaves the insets alone)
        if (floatedBox.Width > 0f)
        {
            float placedInsetPlusWidth = placedInset + floatedBox.Width;
            for (int i = startIndex; i <= finalEndIdx; i++)
            {
                FloatInsets insets = _segments[i].Insets;
                insets[direction] = placedInsetPlusWidth;
                _segments[i].Insets = insets;
            }
        }

        // Update last_placed_float
        UpdateLastPlacedFloat(direction, startIndex, finalEndIdx + 1);

        return new PlacedFloatedBox { Id = id, Width = floatedBox.Width, Height = floatedBox.Height, Y = startY, XInset = placedInset };
    }

    /// <summary>
    /// The end segment of the last float on the side(s) specified by <paramref name="clear"/>,
    /// or <c>null</c> if no float has been placed on the relevant side(s).
    /// </summary>
    private int? ClearedSegment(Clear clear)
    {
        int leftEnd = _lastPlacedEnd[0];
        int rightEnd = _lastPlacedEnd[1];
        return clear switch
        {
            Clear.Left when leftEnd > 0 => leftEnd,
            Clear.Right when rightEnd > 0 => rightEnd,
            Clear.Both when leftEnd > 0 || rightEnd > 0 => Math.Max(leftEnd, rightEnd),
            _ => null,
        };
    }

    /// <summary>The y position below which content with the given <c>clear</c> value must be placed (if any).</summary>
    public float? ClearedThreshold(Clear clear)
    {
        switch (clear)
        {
            case Clear.Left:
                return _clearBottoms[0];
            case Clear.Right:
                return _clearBottoms[1];
            case Clear.Both:
                if (_clearBottoms[0] is float l && _clearBottoms[1] is float r)
                {
                    return MathHelpers.Max(l, r);
                }

                return _clearBottoms[0] ?? _clearBottoms[1];
            default:
                return null;
        }
    }

    /// <summary>The index of the first segment (at or below <paramref name="minY"/>) that content may start in, or the segment count.</summary>
    private int SlotStartIndex(float minY, Clear clear, int? after)
    {
        // The min starting segment index
        int atLeast = after is int a ? a + 1 : 0;
        int hwm = Math.Max(atLeast, ClearedSegment(clear) ?? 0);
        return FindStartIndex(hwm, minY);
    }

    /// <summary>
    /// Find the highest slot (at or below <paramref name="minY"/>) for in-flow content of height 0: the slot avoids
    /// the floats beside its top edge only.
    /// </summary>
    public ContentSlot FindContentSlot(float minY, float[] containingBlockInsets, Clear clear, int? after) =>
        FindContentSlot(minY, 0f, FloatInsets.FromArray(containingBlockInsets), clear, after);

    /// <summary>
    /// Search for a space suitable for laying out non-floated content into. The returned slot avoids the floats
    /// beside any part of <paramref name="height"/> below its top edge (a line box is shortened by every float its
    /// vertical extent intersects). The slot's height is how far down from its top edge its width stays valid.
    /// </summary>
    /// <remarks>
    /// The slot's width can be smaller than the content, or negative: the content does not fit there. Search again
    /// below it by passing the slot's <see cref="ContentSlot.SegmentId"/> as <paramref name="after"/>
    /// (<see langword="null"/> searches from <paramref name="minY"/>). A segment id is valid until the next float
    /// is placed.
    /// </remarks>
    public ContentSlot FindContentSlot(float minY, float height, FloatInsets containingBlockInsets, Clear clear, int? after)
    {
        // Subtract each inset separately (here and below): `- insets.Sum()` rounds differently for large values
        if (!HasActiveFloats(minY))
        {
            return new ContentSlot
            {
                SegmentId = null,
                X = containingBlockInsets.Left,
                Y = minY,
                Width = _availableWidth - containingBlockInsets.Left - containingBlockInsets.Right,
                Height = float.PositiveInfinity,
            };
        }

        // Clearance clears past the bottom of floats on the relevant side, including
        // zero-sized floats which occupy no segment
        minY = MathHelpers.Max(minY, ClearedThreshold(clear) ?? float.NegativeInfinity);

        int startIdx = SlotStartIndex(minY, clear, after);
        if (startIdx < _segments.Count)
        {
            Segment segment = _segments[startIdx];
            float y = MathHelpers.Max(segment.YStart, minY);
            float endY = y + height;

            // Combine the insets of every segment beside the content's height, then extend
            // the slot down over any further segments that don't narrow it
            FloatInsets insets = containingBlockInsets.Max(segment.Insets);
            float slotHeight = float.PositiveInfinity;
            for (int i = startIdx + 1; i < _segments.Count; i++)
            {
                Segment lower = _segments[i];
                if (lower.YStart < endY)
                {
                    insets = insets.Max(lower.Insets);
                }
                else if (lower.Insets.Narrows(insets))
                {
                    slotHeight = lower.YStart - y;
                    break;
                }
            }

            return new ContentSlot
            {
                SegmentId = startIdx,
                X = insets.Left,
                Y = y,
                Width = _availableWidth - insets.Left - insets.Right,
                Height = slotHeight,
            };
        }

        // Below all floats
        return new ContentSlot
        {
            SegmentId = null,
            X = containingBlockInsets.Left,
            Y = MathHelpers.Max(_segments.Count > 0 ? _segments[_segments.Count - 1].YEnd : minY, minY),
            Width = _availableWidth - containingBlockInsets.Left - containingBlockInsets.Right,
            Height = float.PositiveInfinity,
        };
    }

    /// <summary>
    /// Find the highest slot (at or below <paramref name="minY"/>) for a box that establishes a new block formatting
    /// context, with a minimum height of 0: the box avoids the floats beside its top edge only.
    /// </summary>
    public BfcSlot FindBfcSlot(float minY, float[] containingBlockInsets, float[] margins, Direction direction, Clear clear, int? after) =>
        FindBfcSlot(minY, 0f, FloatInsets.FromArray(containingBlockInsets), FloatInsets.FromArray(margins), direction, clear, after);

    /// <summary>
    /// Search for a space suitable for laying out a box that establishes an independent formatting context
    /// (whose border box must not overlap floats). The box's margins are resolved against the containing
    /// block's content edges and may overlap floats. The box must not overlap floats beside any part of
    /// <paramref name="minHeight"/> (a lower bound on the height of its border box) below its top edge.
    /// </summary>
    /// <remarks>
    /// When the box turns out not to fit the slot, search again below it by passing the slot's
    /// <see cref="BfcSlot.SegmentId"/> as <paramref name="after"/> (<see langword="null"/> searches from
    /// <paramref name="minY"/>). A segment id is valid until the next float is placed.
    /// </remarks>
    public BfcSlot FindBfcSlot(float minY, float minHeight, FloatInsets containingBlockInsets, FloatInsets margins, Direction direction, Clear clear, int? after)
    {
        FloatInsets marginInsets = containingBlockInsets + margins;
        float noFloatWidth = _availableWidth - marginInsets.Left - marginInsets.Right;
        BfcSlot noFloatSlot = new()
        {
            SegmentId = null,
            X = marginInsets.Left,
            Y = minY,
            BorderWidth = noFloatWidth,
            StretchWidth = noFloatWidth,
            Height = float.PositiveInfinity,
        };

        if (!HasActiveFloats(minY))
        {
            return noFloatSlot;
        }

        // Clearance clears past the bottom of floats on the relevant side, including
        // zero-sized floats which occupy no segment
        minY = MathHelpers.Max(minY, ClearedThreshold(clear) ?? float.NegativeInfinity);

        int startIdx = SlotStartIndex(minY, clear, after);
        if (startIdx < _segments.Count)
        {
            Segment segment = _segments[startIdx];
            float y = MathHelpers.Max(segment.YStart, minY);

            // Combine the float insets of every segment beside the box's minimum height, then
            // extend the slot down over any further segments that don't narrow it
            FloatInsets insets = segment.Insets;
            int i = startIdx + 1;
            for (; i < _segments.Count && _segments[i].YStart < y + minHeight; i++)
            {
                insets = insets.Max(_segments[i].Insets);
            }

            float slotHeight = float.PositiveInfinity;
            for (; i < _segments.Count; i++)
            {
                if (_segments[i].Insets.Narrows(insets))
                {
                    slotHeight = _segments[i].YStart - y;
                    break;
                }
            }

            FloatDirection lead = direction == Direction.Rtl ? FloatDirection.Right : FloatDirection.Left;
            FloatDirection trail = lead.Opposite();
            bool hasLeadFloat = insets.HasFloat(lead);
            bool hasTrailFloat = insets.HasFloat(trail);
            FloatInsets fitInsets = FloatInsets.Zero;
            FloatInsets stretchInsets = FloatInsets.Zero;
            // A negative margin on the side without a float does not widen the space beside a float
            // on the other side: the box stays within the containing block edge there, and moves
            // below the float if its border box no longer fits
            fitInsets[lead] = hasLeadFloat
                ? MathHelpers.Max(insets[lead], marginInsets[lead])
                : hasTrailFloat
                    ? MathHelpers.Max(marginInsets[lead], containingBlockInsets[lead])
                    : marginInsets[lead];
            stretchInsets[lead] = fitInsets[lead];
            fitInsets[trail] = hasTrailFloat
                ? MathHelpers.Max(insets[trail], containingBlockInsets[trail])
                : hasLeadFloat
                    ? containingBlockInsets[trail]
                    // A positive trailing margin may overflow the containing block edge (it does
                    // not affect fit), but a negative one widens the space for the border box
                    : MathHelpers.Min(marginInsets[trail], containingBlockInsets[trail]);
            stretchInsets[trail] = hasTrailFloat
                ? MathHelpers.Max(insets[trail], marginInsets[trail])
                : hasLeadFloat
                    ? MathHelpers.Max(marginInsets[trail], containingBlockInsets[trail])
                    : marginInsets[trail];

            return new BfcSlot
            {
                SegmentId = startIdx,
                X = fitInsets.Left,
                Y = y,
                BorderWidth = _availableWidth - fitInsets.Left - fitInsets.Right,
                StretchWidth = _availableWidth - stretchInsets.Left - stretchInsets.Right,
                Height = slotHeight,
            };
        }

        // Below all floats
        BfcSlot below = noFloatSlot;
        below.Y = MathHelpers.Max(_segments.Count > 0 ? _segments[_segments.Count - 1].YEnd : minY, minY);
        return below;
    }
}

/// <summary>Computes the contribution of floats to the intrinsic width of their block container.</summary>
public sealed class FloatIntrinsicWidthCalculator
{
    private readonly AvailableSpace _availableWidth;
    private readonly float[] _sideSums = new float[2];
    private float _contribution;
    private float _widest;

    public FloatIntrinsicWidthCalculator(AvailableSpace availableWidth) => _availableWidth = availableWidth;

    public void AddFloat(float width, FloatDirection direction, Clear clear)
    {
        if (_availableWidth.IsMinContent)
        {
            _contribution = MathHelpers.Max(_contribution, width);
        }
        else
        {
            // Definite available width means the container is being fit-content sized
            // (e.g. it is itself a float being shrink-to-fit sized). The floats' max-content
            // contribution (widths summed) is clamped by the available width in `Result`.
            //
            // A float that clears a side is placed below the floats on that side, so its
            // width does not accumulate with theirs.
            if (clear is Clear.Left or Clear.Both)
            {
                _sideSums[0] = 0f;
            }

            if (clear is Clear.Right or Clear.Both)
            {
                _sideSums[1] = 0f;
            }

            _sideSums[(int)direction] += width;
            _contribution = MathHelpers.Max(_contribution, _sideSums[0] + _sideSums[1]);
        }

        _widest = MathHelpers.Max(_widest, width);
    }

    public float Result() =>
        // Fit-content sizing: clamp the max-content contribution between the available
        // width and the min-content contribution (floats narrow by wrapping onto new
        // bands, but never below the widest single float).
        _availableWidth.IsDefinite
            ? MathHelpers.Max(MathHelpers.Min(_contribution, _availableWidth.Value), _widest)
            : _contribution;
}
