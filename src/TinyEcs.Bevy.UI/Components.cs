using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI;

/// <summary>A UI element: its box and how it lays out its children. The zeroed node (every length Auto)
/// and <see cref="Default"/> lay out the same.</summary>
public record struct Node
{
	public Display Display;
	public PositionType PositionType;
	public Overflow Overflow;
	public FlexDirection FlexDirection;
	public JustifyContent JustifyContent;
	public AlignItems AlignItems;
	public Val Width, Height;
	public Val MinWidth, MinHeight;
	public Val MaxWidth, MaxHeight;
	public Val Left, Top, Right, Bottom;
	public UiRect Padding;
	public UiRect Border;
	public Val Gap;
	public float AspectRatio;

	/// <summary>Auto is 0; <see cref="Val.Grow"/> is CSS <c>auto</c> (takes the free space, e.g. centers).</summary>
	public UiRect Margin;
	/// <summary>Null: from <c>Width</c> / <c>Height</c> (<see cref="Val.Grow"/> grows, anything else doesn't).</summary>
	public float? FlexGrow;
	/// <summary>Null: 0, an element never shrinks below its size.</summary>
	public float? FlexShrink;
	public Val FlexBasis;
	public FlexWrap FlexWrap;
	public AlignSelf AlignSelf;
	public BoxSizing BoxSizing;
	/// <summary>Null: <c>Gap</c>.</summary>
	public Val? RowGap, ColumnGap;
	/// <summary>Null: the display mode's default (CSS <c>normal</c>).</summary>
	public AlignContent? AlignContent;
	/// <summary>Grid only. Null: stretch.</summary>
	public AlignItems? JustifyItems;
	/// <summary>A grid item's inline alignment; Auto follows the parent's <c>JustifyItems</c>.</summary>
	public AlignSelf JustifySelf;
	/// <summary>Null: from <c>Overflow</c>. See <see cref="OverflowAxes"/>.</summary>
	public Overflow? OverflowX, OverflowY;
	/// <summary>&gt; 0: the layout reserves this much on the side of each scrolling axis (a bar in the layout,
	/// not over it, and a <see cref="UiScrollbar"/> takes this width without touching the padding). 0: overlay.</summary>
	public float ScrollbarWidth;
	/// <summary><c>Left</c> / <c>Top</c> / <c>Right</c> / <c>Bottom</c> offset a Relative node from its place in the
	/// flow. Off: they do nothing on it.</summary>
	public bool RelativeInsets;
	/// <summary>CSS `position: sticky`: scrolled past its <c>Left</c> / <c>Top</c> (px), it stays that far inside the
	/// scroll container, as long as its parent reaches. Drawn over its siblings.</summary>
	public bool Sticky;
	/// <summary><c>Border</c> takes space: the content sits inside it, and <c>BoxSizing</c> counts it as in CSS.
	/// Off: paint only, drawn over the box's edge.</summary>
	public bool BorderInLayout;
	/// <summary>What <c>Border</c> takes from each side of the box, as the layout rounds it: 0 when it is paint only.
	/// Of a border in px: the layout knows what others are.
	/// An absolute child's offsets start inside it, a <see cref="ComputedNode"/> is the box around it.</summary>
	public readonly (float Left, float Top, float Right, float Bottom) BorderInsets(float scale = 1f)
	{
		if (!BorderInLayout) return default;
		float Px(in Val v) => v.Type == ValType.Px ? MathF.Floor(MathF.Max(0, v.Value * scale)) / scale : 0f;
		return (Px(Border.Left), Px(Border.Top), Px(Border.Right), Px(Border.Bottom));
	}
	/// <summary>Only under a <see cref="Display.Block"/> parent.</summary>
	public Float Float;
	public Clear Clear;
	public UiDirection Direction;

	/// <summary>The overflow per axis. <c>Overflow</c> sets both, except that <see cref="Overflow.Scroll"/> keeps
	/// its meaning of a vertical list: y scrolls, x clips (scrolling x takes <c>OverflowX</c>).</summary>
	public readonly (Overflow X, Overflow Y) OverflowAxes
		=> (OverflowX ?? (Overflow == Overflow.Scroll ? Overflow.Clip : Overflow), OverflowY ?? Overflow);

	/// <summary>Where what is in the node is cut, when it is. See <see cref="Clips"/>.</summary>
	public OverflowClipMargin OverflowClipMargin;

	public readonly bool ScrollsX => OverflowX == Overflow.Scroll;
	public readonly bool ScrollsY => (OverflowY ?? Overflow) == Overflow.Scroll;

	/// <summary>One scissor clips both axes, so either axis asks for it.</summary>
	public readonly bool Clips => OverflowAxes != (Overflow.Visible, Overflow.Visible);

	public static readonly Node Default = new()
	{
		Display = Display.Flex,
		PositionType = PositionType.Relative,
		Overflow = Overflow.Visible,
		FlexDirection = FlexDirection.Row,
		JustifyContent = JustifyContent.Start,
		AlignItems = AlignItems.Start,
		Width = Val.Auto, Height = Val.Auto,
		MinWidth = Val.Auto, MinHeight = Val.Auto,
		MaxWidth = Val.Auto, MaxHeight = Val.Auto,
		Left = Val.Auto, Top = Val.Auto, Right = Val.Auto, Bottom = Val.Auto,
		Padding = UiRect.Zero,
		Border = UiRect.Zero,
		Gap = Val.Px(0),
		AspectRatio = 0,
		Margin = UiRect.Zero,
	};
}

/// <summary>Which edge of a node a clip goes by.</summary>
public enum VisualBox : byte
{
	/// <summary>The inside of its border. A border that is paint only takes no room: then it is the edge of the node.</summary>
	PaddingBox,
	/// <summary>The inside of its padding, and of a scrollbar in the layout.</summary>
	ContentBox,
	/// <summary>The edge of the node.</summary>
	BorderBox,
}

/// <summary>How far a node shows what sticks out of it before it cuts it: see <see cref="Node.OverflowClipMargin"/>.</summary>
public record struct OverflowClipMargin
{
	/// <summary>The edge that it is counted from.</summary>
	public VisualBox VisualBox;
	/// <summary>How many px further out, on each side. Less than 0 is 0.</summary>
	public float Margin;

	/// <summary>At the inside of the border: what a node does without any.</summary>
	public static OverflowClipMargin PaddingBox => default;
	/// <summary>At the inside of the padding.</summary>
	public static OverflowClipMargin ContentBox => new() { VisualBox = VisualBox.ContentBox };
	/// <summary>At the edge of the node.</summary>
	public static OverflowClipMargin BorderBox => new() { VisualBox = VisualBox.BorderBox };

	/// <summary>The same with another <see cref="Margin"/>.</summary>
	public readonly OverflowClipMargin WithMargin(float margin) => this with { Margin = margin };
}

/// <summary>
/// Component of an entity without a <see cref="Node"/> that is in the tree of the UI, but not in its layout: the nodes below it are laid out as if they were children of the node above it, or roots.
/// A <see cref="Visibility"/>, and on a root a <see cref="UiTargetCamera"/>, count for them all.
/// </summary>
public struct GhostNode;

public struct BackgroundColor { public UiColor Value; public BackgroundColor(UiColor c) => Value = c; }
public struct BorderColor     { public UiColor Value; public BorderColor(UiColor c)     => Value = c; }

/// <summary>Per-side border colours, beside a <see cref="BorderColor"/> (the one the layout reads): only set when
/// the sides differ.</summary>
public record struct BorderSideColors { public UiColor Top, Right, Bottom, Left; }

/// <summary><c>background-image</c> gradients, the first on top, over the <see cref="BackgroundColor"/>.
/// Replace it with an Insert: an in-place write doesn't relayout.</summary>
public struct UiGradient { public Gradient[] Value; public UiGradient(Gradient[] v) => Value = v; }

/// <summary>Gradients in the <see cref="Node.Border"/>, the first on top, over the <see cref="BorderColor"/>. They reach over the
/// whole box, of which the border shows its part.
/// Replace it with an Insert: an in-place write doesn't relayout.</summary>
public struct BorderGradient { public Gradient[] Value; public BorderGradient(Gradient[] v) => Value = v; }

public record struct BorderRadius
{
	public float TopLeft, TopRight, BottomLeft, BottomRight;
	public static BorderRadius All(float r) => new() { TopLeft = r, TopRight = r, BottomLeft = r, BottomRight = r };
}

/// <summary>A line around the node, outside of its border, that takes no room and is not cut by the node's own
/// <see cref="Overflow"/>. It follows the <see cref="BorderRadius"/>.
/// Replace it with an Insert: an in-place write doesn't relayout.</summary>
public struct Outline
{
	public UiColor Color;
	/// <summary>How thick it is, in px; 0 shows nothing.</summary>
	public float Width;
	/// <summary>The px between the node's edge and the line.</summary>
	public float Offset;
}

/// <summary>A shadow of the node's <see cref="Text"/>, under it, in one colour and with hard edges. Painted by
/// <c>UiRenderPlugin</c>, for a <see cref="Text"/> only: not for text fields that wrap.</summary>
public struct TextShadow
{
	/// <summary>Where it lies from the text, in px.</summary>
	public Vector2 Offset;
	public UiColor Color;

	/// <summary>Bevy's: 4 px right and down, black at 75%.</summary>
	public static readonly TextShadow Default = new() { Offset = new(4), Color = new(0, 0, 0, 191.25f) };
}

/// <summary>A line under the letters of the node's <see cref="Text"/>, as its font has it. Painted by <c>UiRenderPlugin</c>, as are <see cref="Strikethrough"/> and
/// <see cref="TextBackgroundColor"/>: all of them for a <see cref="Text"/> only, not for text fields that wrap.</summary>
public struct Underline;

/// <summary>The colour of an <see cref="Underline"/>. Without it that is the <see cref="TextColor"/>.</summary>
public struct UnderlineColor { public UiColor Value; public UnderlineColor(UiColor v) => Value = v; }

/// <summary>A line through the letters of the node's <see cref="Text"/>, as its font has it.</summary>
public struct Strikethrough;

/// <summary>The colour of a <see cref="Strikethrough"/>. Without it that is the <see cref="TextColor"/>.</summary>
public struct StrikethroughColor { public UiColor Value; public StrikethroughColor(UiColor v) => Value = v; }

/// <summary>What is painted behind each line of the node's <see cref="Text"/>, as wide as that line. For the whole node there is <see cref="BackgroundColor"/>.</summary>
public struct TextBackgroundColor { public UiColor Value; public TextBackgroundColor(UiColor v) => Value = v; }

public record struct BoxShadow
{
	public UiColor Color;
	public float OffsetX, OffsetY;
	public float BlurRadius, SpreadRadius;
	/// <summary>Further ones, each behind those before it. Null for none; what is in <see cref="More"/> of these does not count.</summary>
	public BoxShadow[]? More;
}

/// <summary>Blurs what is painted behind the node, inside its box (<c>backdrop-filter: blur()</c>): the radius is the
/// blur's standard deviation. Shows through a translucent <see cref="BackgroundColor"/>.
/// Replace it with an Insert: an in-place write doesn't relayout.</summary>
public record struct BackdropBlur { public float Radius; }

public struct UiImage
{
	public object? ImageData;
	public Vector2 SourceSize;
	public UiColor Tint;
}

/// Local layering order. Higher values render on top of siblings, inside the nearest ancestor with a z of either kind.
/// Currently only respected on `PositionType.Absolute` elements (the engine z-sorts
/// absolute elements only). Non-absolute siblings stack in tree order.
public struct ZIndex       { public int Value; public ZIndex(int v)       => Value = v; }

/// Global layering override. When present, wins over `ZIndex` and is treated as
/// a global z order. Same Absolute-only caveat as `ZIndex`.
/// <para>A NEGATIVE Value is a topmost request: the host's drag plugin resolves it
/// to the current top of the z counter at insert time, so a (re)spawned requester
/// (the mod context menu, completion popups) lands above every window that
/// interaction has already bumped. Layout only ever sees the resolved positive
/// value.</para>
public struct GlobalZIndex { public int Value; public GlobalZIndex(int v) => Value = v; }

public struct Text         { public string Value; public Text(string v) => Value = v; }
public struct TextFont     { public ushort FontId; public ushort Size; }
public struct TextColor    { public UiColor Value; public TextColor(UiColor c) => Value = c; }

/// <summary>How a Text node's content wraps at the container width. Mirrors
/// Paint.TextWrapMode; absent = Words.</summary>
public enum TextWrapKind : byte { Words = 0, Newlines = 1, None = 2 }
/// <summary><see cref="Ellipsis"/>: a line wider than the clip it draws in ends in dots.</summary>
public struct TextWrap     { public TextWrapKind Kind; public bool Ellipsis; public TextWrap(TextWrapKind k) => Kind = k; }

/// <summary>The height of a Text's lines (0: the font's) and the px added between its letters. Replace it with an
/// Insert: an in-place write doesn't relayout.</summary>
public struct TextSpacing { public float LineHeight, Letters; }

/// <summary>Where each wrapped line of a Text sits in its box (absent = left); the renderer aligns the lines.
/// Replace it with an Insert: an in-place write doesn't relayout.</summary>
public struct TextJustify  { public TextAlignment Value; public TextJustify(TextAlignment v) => Value = v; }

public enum Interaction : byte
{
	None = 0,
	Hovered = 1,
	Pressed = 2,
}

public struct FocusPolicy { public bool Block; public static readonly FocusPolicy BlockAll = new() { Block = true }; }

/// <summary>Hit-test opt-out: this element's whole bounding box is the hit
/// target â€” the pick (UiPick) skips the host's PixelHitTest hook for it, and it
/// is a pick surface even when it paints nothing of its own. For
/// elements whose transparent regions must still capture the pointer (a
/// see-through frame, a bar with cutouts).</summary>
public struct UiContainsByBounds;

/// <summary>CSS <c>pointer-events: none</c>: the element paints but is never a pick surface, so the pointer goes
/// to what is under it (a dimming overlay over buttons).</summary>
public struct UiPointerEventsNone;

/// <summary>The element lays out at its content's size whatever its <see cref="Node.Width"/> / <see cref="Node.Height"/>
/// say: the host writes the laid-out size there for its own readers.</summary>
public struct UiSizedByContent;

/// Generic, stable string identity for a UI node. Host/gump code can tag notable
/// containers/widgets with a UiName (e.g. "options.viewport", "topbar.full") so a
/// modding layer can locate them by name instead of the host exposing a bespoke
/// marker component per gump. The naming convention is the contract â€” keep stable.
public struct UiName
{
    public string Value;
    public UiName(string value) => Value = value;
}

/// <summary>A push button (Widgets.ButtonPlugin): a click release over it â€” or Enter /
/// Space while it holds InputFocus â€” emits a bubbling Widgets.Activate, unless it
/// is InteractionDisabled.</summary>
public struct Button { }

/// An Absolute (floating) node is NOT clipped by an Overflow.Clip/Scroll ancestor
/// by default â€” it draws over everything. With this marker it
/// is clipped like an in-flow child: by the nearest clipping ancestor (intersected
/// with that one's clipping ancestors), for both painting and pointer hits.
public struct ClipToParent { }

public struct RelativeCursorPosition
{
	public Vector2 Normalized;
	public bool InBounds;
}

/// Current scroll offset of an `Overflow.Scroll` container. Written by the layout
/// pass after EndLayout so user code can read scroll position. Use
/// `UiLayoutContext.SetScrollPosition` to scroll programmatically.
public struct ScrollPosition
{
	public float OffsetX;
	public float OffsetY;
}

public struct ComputedNode
{
	public Vector2 Size;
	public Vector2 Position;
	public uint ElementId;
	// Index of this element's render command in the frame's command list =
	// paint order. Higher means painted later (drawn on top). Hit-tests that
	// need topmost-first selection among overlapping elements should tiebreak
	// on this rather than ElementId (which is an entity-id hash, unrelated to
	// draw order and unstable across entity recycling).
	public int PaintOrder;

	/// <summary>Where a <see cref="UiTransform"/>, its own or one above it, puts this box; null without one.</summary>
	public Matrix3x2? Transform;

	/// <summary>The camera on whose surface <see cref="Position"/> is, as a <see cref="UiTargetCamera"/> says; 0 for the surface of all others.</summary>
	public ulong Camera;
	// How much further than the box its own clip goes on each side: left, top, right, bottom.
	internal Vector4 ClipReach;
	// Of its corners: top left, top right, bottom right, bottom left.
	internal Vector4 Radii;

	/// <summary>A point of the surface in the space of this box, that is without its <see cref="Transform"/>. Not a number when nothing
	/// is left of the box.</summary>
	public readonly Vector2 ToLocal(Vector2 pos) => Transform is { } to ? Matrix3x2.Invert(to, out var back) ? Vector2.Transform(pos, back) : new(float.NaN) : pos;

	/// <summary>Whether a point of the surface is in this box, where it is shown, and not beyond a rounded corner.</summary>
	public readonly bool Contains(Vector2 pos) => ContainsLocal(ToLocal(pos));

	// Whether it is where the clip of this box shows something.
	internal readonly bool ClipContains(Vector2 pos)
		=> (this with { Position = Position - new Vector2(ClipReach.X, ClipReach.Y), Size = Size + new Vector2(ClipReach.X + ClipReach.Z, ClipReach.Y + ClipReach.W), Radii = default }).Contains(pos);

	private readonly bool ContainsLocal(Vector2 pos)
		=> pos.X >= Position.X && pos.Y >= Position.Y
		&& pos.X < Position.X + Size.X && pos.Y < Position.Y + Size.Y
		&& (Radii == default || IsInsideCorners(pos - Position));

	private readonly bool IsInsideCorners(Vector2 at)
	{
		// As the painter has them: all shrink alike until those of each side fit it.
		var fit = MathF.Min(1, MathF.Min(
			Size.X / MathF.Max(Radii.X + Radii.Y, Radii.W + Radii.Z),
			Size.Y / MathF.Max(Radii.X + Radii.W, Radii.Y + Radii.Z)));
		var (x, y) = (Size.X - at.X, Size.Y - at.Y);
		return Is(at, Radii.X) && Is(new(x, at.Y), Radii.Y) && Is(new(x, y), Radii.Z) && Is(new(at.X, y), Radii.W);

		// From its distances to the two sides.
		bool Is(Vector2 inward, float radius)
		{
			radius *= fit;
			return inward.X >= radius || inward.Y >= radius || Vector2.DistanceSquared(inward, new(radius)) <= radius * radius;
		}
	}
}

/// <summary>
/// Component of a root node: it and all in it are laid out in the size of what a camera shows, and painted there. Without one the root is on the surface of the app, that of
/// <c>UiRenderPlugin.Target</c>. On a node with a parent it does nothing. While the camera does not draw the node is not there.
/// </summary>
/// <param name="Entity">The camera. 0 is none.</param>
public record struct UiTargetCamera(ulong Entity);

/// Marker that makes the layout pass emit a Custom render command for this
/// entity. `Data` is passed through to `TinyEcs.Bevy.UI.Paint.RenderCommand.Custom.CustomData`.
public struct UiCustom
{
	public object? Data;
}
