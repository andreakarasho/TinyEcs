// Visible, draggable scrollbars for ANY Overflow.Scroll container.
//
// Why an overlay instead of track/thumb entities: a scroll container is often
// owned by someone else's tree (a reconciler, a window's rebuild cohort), so
// injecting two child entities into it invites clobbering and despawn races,
// and an Absolute thumb is a z root of its own (it captures the
// pointer for its whole box and escapes the owner's clip). The bar has no
// layout of its own — it is pure geometry derived from the layout's own scroll data,
// stamped into ScrollbarOverlays post-layout, painted by the host renderer when
// the container's ScissorEnd command comes up (so it sorts with its window
// instead of over every later one), and driven by a raw-mouse gesture that
// claims the shared UiGestureGate like the window gestures.
//
// The container reserves the bar's width as right padding (ReserveBarWidth), so
// flow children never run under the bar and the strip the bar paints on is
// empty — no element underneath to steal the press.
//
// Painting is the host's job (the library has no renderer): read
// ScrollbarOverlays.ByElementId on each ScissorEnd command. The Skinned style's art
// metrics (arrow heights, fixed thumb height) come from UiScrollbarSkin.

using System.Numerics;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.UI;

public enum UiScrollbarStyle : byte
{
	/// <summary>Art skin: arrow buttons + fixed-height thumb, metrics from <see cref="UiScrollbarSkin"/>.
	/// Falls back to the flat geometry when the skin supplies none.</summary>
	Skinned = 0,
	/// <summary>Flat track + scaled thumb.</summary>
	Flat = 1,
}

/// <summary>Put this on an Overflow.Scroll + ScrollPosition container to give it a
/// vertical bar on its right edge. Width 0 = <see cref="ScrollbarGeometry"/> default.</summary>
public struct UiScrollbar
{
	public float Width;
	public UiScrollbarStyle Style;
}

/// <summary>The colours of a bar's thumb and track, beside its <see cref="UiScrollbar"/> (absent: the renderer's own).</summary>
public record struct UiScrollbarColors { public Paint.Color Thumb, Track; }

/// <summary>
/// Lane placement for a <see cref="UiScrollbar"/>. With it the lane sits OUTSIDE
/// the container — starting Gap px right of its right edge, no padding reserved —
/// and spans the box grown by ExtendTop / ExtendBottom. ThumbArt != 0 makes a
/// thumb-only bar: just that skin art rides the lane (a scroll flag), no track,
/// no arrows; its height comes from <see cref="UiScrollbarSkin.ThumbArtHeight"/>.
/// </summary>
public struct UiScrollbarLane
{
	public float Gap;
	public float ExtendTop, ExtendBottom;
	public ushort ThumbArt;
}

/// <summary>Skinned-style art metrics. Zeros = no arrows, scaled thumb.</summary>
public struct UiScrollbarArt
{
	public float ArrowUp, ArrowDown, Thumb;
}

/// <summary>
/// The host skin's metrics, in px of a <see cref="Node"/>, read post-layout for every bar. Unset hooks mean the
/// flat geometry. Keeps the library asset-agnostic: the host knows how tall its
/// arrow / thumb art is, the bar only needs the numbers.
/// </summary>
public sealed class UiScrollbarSkin
{
	public Func<UiScrollbarArt>? Skinned;
	public Func<ushort, float>? ThumbArtHeight;
}

/// <summary>Per-frame bar geometry, in UI-layout space (same space as the render
/// commands and the pointer).</summary>
public struct ScrollbarBar
{
	public ulong Entity;
	public int WindowZ;
	public float TrackX, TrackY, TrackWidth, TrackHeight;
	public float ThumbTop, ThumbHeight;
	public float MaxScroll;
	public float PageHeight;
	public UiScrollbarStyle Style;
	public UiScrollbarColors? Colors;
	/// <summary>The container's paint order: the bar draws right after its content.</summary>
	public int PaintOrder;
	/// <summary>The one on whose surface it is, as <see cref="ComputedNode.Camera"/>.</summary>
	public ulong Camera;
	public ushort ThumbArt;
	/// <summary>Arrows sit just outside the track: [TrackY - ArrowUp, TrackY) and
	/// [TrackY + TrackHeight, + ArrowDown). 0 = no arrows.</summary>
	public float ArrowUp, ArrowDown;
	/// <summary>-1 / +1 while that arrow is held (pressed art), else 0.</summary>
	public sbyte ArrowPressed;
	/// <summary>Resolved post-layout (the renderer has no mouse).</summary>
	public bool ThumbHovered;
	/// <summary>Runs along the bottom edge and scrolls OffsetX: ThumbTop / ThumbHeight are then along x.</summary>
	public bool Horizontal;

	/// <summary>What a <see cref="UiTransform"/> moves the container by, and the bar with it.</summary>
	public Matrix3x2? Transform;

	/// <summary>Of a point of the surface, in the space of the bar.</summary>
	internal readonly (float Along, float Across) Axes(Vector2 p) => AxesOf(new ComputedNode { Transform = Transform }.ToLocal(p));
	private readonly (float Along, float Across) AxesOf(Vector2 p) => Horizontal ? (p.X, p.Y) : (p.Y, p.X);
	/// <summary>Start and length along the bar, then across it.</summary>
	internal readonly (float Start, float Length, float Cross, float CrossLength) Spans()
		=> Horizontal ? (TrackX, TrackWidth, TrackY, TrackHeight) : (TrackY, TrackHeight, TrackX, TrackWidth);
	internal readonly bool OverThumb(Vector2 p)
	{
		var (along, across) = Axes(p);
		var (_, _, cross, crossLength) = Spans();
		return across >= cross && across < cross + crossLength && along >= ThumbTop && along < ThumbTop + ThumbHeight;
	}
}

/// <summary>Post-layout snapshot of every visible bar. Keyed by element id for
/// the renderer (which only has the render command's Id), plus a flat list for the
/// gesture scan.</summary>
public sealed class ScrollbarOverlays
{
	public readonly Dictionary<uint, ScrollbarBar> ByElementId = new();
	/// <summary>The bars along the bottom edge, by the same id.</summary>
	public readonly Dictionary<uint, ScrollbarBar> HorizontalByElementId = new();
	public readonly List<ScrollbarBar> Bars = new();
	/// <summary>A bar owns the current left-button gesture (thumb drag, track page,
	/// arrow). While set the plugin holds <see cref="UiPointer.Down"/> low, so the
	/// Interaction pipeline never presses (and never clicks) whatever element lies
	/// under the bar's lane — a flow row wider than the reserved padding still
	/// reaches under it, and its UiClick would otherwise fire on release.</summary>
	public bool PressOwned;
	public ulong PressedArrowEntity;
	public sbyte PressedArrowDir;

	public void Clear()
	{
		ByElementId.Clear();
		HorizontalByElementId.Clear();
		Bars.Clear();
	}
}

public static class ScrollbarGeometry
{
	public const float DefaultWidth = 14f;
	public const float FlatWidth = 8f;
	public const float MinThumbHeight = 12f;
	public const float FlatMinThumbHeight = 28f;
	/// <summary>One arrow click scrolls this far.</summary>
	public const float ArrowStep = 40f;

	public static float ResolveWidth(float requested, UiScrollbarStyle style)
		=> requested > 0f ? requested : (style == UiScrollbarStyle.Flat ? FlatWidth : DefaultWidth);

	public static float MinThumb(UiScrollbarStyle style)
		=> style == UiScrollbarStyle.Flat ? FlatMinThumbHeight : MinThumbHeight;

	/// <summary>Thumb size/offset for a viewport of <paramref name="viewportHeight"/>
	/// showing <paramref name="contentHeight"/> of content, scrolled to
	/// <paramref name="offset"/>. False when the content fits (no bar).</summary>
	public static bool Compute(
		float trackHeight,
		float viewportHeight,
		float contentHeight,
		float offset,
		out float thumbTop,
		out float thumbHeight,
		float minThumbHeight = MinThumbHeight,
		float fixedThumbHeight = 0f)
	{
		thumbTop = 0f;
		thumbHeight = 0f;
		if (trackHeight <= 0f || viewportHeight <= 0f || contentHeight <= viewportHeight)
			return false;

		// Min first, then cap: a track shorter than the minimum would make
		// Math.Clamp's min exceed its max and throw. A fixed (art) thumb keeps its
		// height instead of scaling.
		thumbHeight = fixedThumbHeight > 0f
			? MathF.Min(trackHeight, fixedThumbHeight)
			: MathF.Min(trackHeight, MathF.Max(minThumbHeight, trackHeight * viewportHeight / contentHeight));
		var travel = trackHeight - thumbHeight;
		var maxScroll = contentHeight - viewportHeight;
		var ratio = maxScroll > 0f ? Math.Clamp(Math.Abs(offset) / maxScroll, 0f, 1f) : 0f;
		thumbTop = travel * ratio;
		return true;
	}
}

public sealed class UiScrollbarPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddResource(new ScrollbarOverlays());
		if (!app.HasResource<UiScrollbarSkin>()) app.AddResource(new UiScrollbarSkin());
		app.AddPlugin(new InputPlugin());

		var reserveFn = ReserveBarWidth;
		app.AddSystem(reserveFn).InStage(Stage.PreUpdate).Build();

		// PreUpdate (before UiWindowPlugin's drag in Update) so a press on the bar
		// claims the UiGestureGate first and the window doesn't move instead.
		// Reads the previous frame's geometry — one frame of lag, invisible.
		var dragFn = DragBar;
		app.AddSystem(dragFn).InStage(Stage.PreUpdate).Build();

		// After the layout is solved, before the render stage reads it.
		var buildFn = BuildOverlays;
		app.AddSystem(buildFn).InStage(UiPlugin.UiStage).InSet(UiPlugin.PostLayoutSet).Build();
	}

	// Keep the bar's strip clear of flow children. Idempotent: only widens, and
	// only when the current padding is narrower, so the relayout gate settles
	// after one frame instead of thrashing.
	private static void ReserveBarWidth(Query<Data<Node, UiScrollbar>, Filter<Without<UiScrollbarLane>>> q)
	{
		foreach (var (ent, node, bar) in q)
		{
			// A bar in the layout has its own room.
			if (Reserve(ref node.Ref, bar.Ref))
				q.SetChanged<Node>(ent.Ref);
		}
	}

	/// <summary>Widens the padding a bar drawn over the box needs; true when it did.</summary>
	internal static bool Reserve(ref Node node, in UiScrollbar bar)
	{
		if (node.ScrollbarWidth > 0)
			return false;
		var w = ScrollbarGeometry.ResolveWidth(bar.Width, bar.Style);
		return (node.ScrollsY && Widen(ref node.Padding.Right, w)) | (node.ScrollsX && Widen(ref node.Padding.Bottom, w));

		static bool Widen(ref Val pad, float w)
		{
			if (pad.Type == ValType.Px && pad.Value >= w)
				return false;
			pad = Val.Px(w);
			return true;
		}
	}

	private static void BuildOverlays(
		Res<UiLayoutContext> ctx,
		Res<UiPointer> pointer,
		ResMut<ScrollbarOverlays> overlays,
		Res<UiScrollbarSkin> skin,
		UiGesturePick pick,
		Query<Data<ScrollPosition, UiScrollbar, UiScrollbarLane>, Filter<Optional<UiScrollbarLane>>> barsQ,
		Query<Data<GlobalZIndex>> zQ,
		Query<Data<UiScrollbarColors>> colorsQ)
	{
		var scale = pick.Scale.Boxes;
		var store = overlays.Value;
		store.Clear();

		foreach (var (ent, scroll, bar, lane) in barsQ)
		{
			var elementId = UiElementId.Of(ent.Ref).Id;
			var data = ctx.Value.GetScrollContainerData(elementId);
			if (!data.Found) continue;
			if (ctx.Value.IsHidden(ent.Ref) || !ctx.Value.TryGetElementBoundingBox(ent.Ref, out var box)) continue;
			var transform = ctx.Value.Engine.TransformOf(UiElementId.Of(ent.Ref));
			var camera = ctx.Value.CameraOf(ent.Ref);
			var paintOrder = int.MaxValue;
			var node = default(Node);
			if (pick.Rendered.TryGet(ent.Ref, out var cnRow))
			{
				var (_, cn, n, _, _, _) = cnRow;
				paintOrder = cn.Ref.PaintOrder;
				node = n.Ref;
			}
			// Inside a border in the layout; a reserved gutter is on the side the layout chose.
			var border = ctx.Value.Engine.InsetsOf(UiElementId.Of(ent.Ref), false);

			var outside = lane.IsValid();
			var gap = outside ? lane.Ref.Gap * scale : 0f;
			var extendTop = outside ? lane.Ref.ExtendTop * scale : 0f;
			var extendBottom = outside ? lane.Ref.ExtendBottom * scale : 0f;
			var art = outside ? lane.Ref.ThumbArt : (ushort)0;

			var width = (node.ScrollbarWidth > 0 ? node.ScrollbarWidth : ScrollbarGeometry.ResolveWidth(bar.Ref.Width, bar.Ref.Style)) * scale;
			var windowZ = UiHierarchy.ResolveWindowZ(ent.Ref, pick.Parents, zQ);
			UiScrollbarColors? barColors = null;
			if (colorsQ.TryGet(ent.Ref, out var colorRow))
			{
				var (_, colors) = colorRow;
				barColors = colors.Ref;
			}
			var (xBar, yBar) = (data.Config.Horizontal && data.OverflowsX, data.Config.Vertical && data.OverflowsY);
			// shortcut: the horizontal bar is always flat (the skins' art is vertical), give it art when a skin has some.
			if (xBar)
			{
				var trackLeft = box.X + border.Left;
				var trackLength = box.Width - border.Left - border.Right - (yBar ? width : 0f);
				if (ScrollbarGeometry.Compute(trackLength, data.ScrollContainerDimensions.Width, data.ContentDimensions.Width, scroll.Ref.OffsetX,
						out var thumbLeft, out var thumbLength, ScrollbarGeometry.FlatMinThumbHeight * scale))
				{
					var flat = new ScrollbarBar
					{
						Entity = ent.Ref, WindowZ = windowZ, PaintOrder = paintOrder, Horizontal = true, Transform = transform, Camera = camera,
						TrackX = trackLeft, TrackY = box.Y + box.Height - width - border.Bottom, TrackWidth = trackLength, TrackHeight = width,
						ThumbTop = trackLeft + thumbLeft, ThumbHeight = thumbLength,
						MaxScroll = data.MaxScrollX, PageHeight = data.ScrollContainerDimensions.Width,
						Style = UiScrollbarStyle.Flat, Colors = barColors,
					};
					flat.ThumbHovered = flat.OverThumb(pointer.Value.Position) && camera == pick.Camera && OwnsPress(pick, pointer.Value.Position, ent.Ref, paintOrder);
					store.HorizontalByElementId[elementId] = flat;
					store.Bars.Add(flat);
				}
			}
			if (!data.Config.Vertical) continue;
			UiScrollbarArt metrics = default;
			if (art != 0)
				metrics.Thumb = skin.Value.ThumbArtHeight?.Invoke(art) ?? 0f;
			else if (bar.Ref.Style == UiScrollbarStyle.Skinned && skin.Value.Skinned != null)
				metrics = skin.Value.Skinned();
			(metrics.ArrowUp, metrics.ArrowDown, metrics.Thumb) = (metrics.ArrowUp * scale, metrics.ArrowDown * scale, metrics.Thumb * scale);
			// The track (thumb travel, track clicks, drag) is the span BETWEEN the
			// arrows; the renderer draws the arrows just outside it.
			var laneY = box.Y + border.Top - extendTop;
			var laneHeight = box.Height - border.Top - border.Bottom + extendTop + extendBottom - (xBar ? width : 0f);
			var trackY = laneY + metrics.ArrowUp;
			var trackHeight = laneHeight - metrics.ArrowUp - metrics.ArrowDown;
			if (!ScrollbarGeometry.Compute(
					trackHeight,
					data.ScrollContainerDimensions.Height,
					data.ContentDimensions.Height,
					scroll.Ref.OffsetY,
					out var thumbTop,
					out var thumbHeight,
					ScrollbarGeometry.MinThumb(bar.Ref.Style) * scale,
					metrics.Thumb))
			{
				// Content fits. A track bar hides; a thumb-only flag stays parked at
				// the top (nothing to drag: MaxScroll is 0).
				if (art == 0) continue;
				thumbTop = 0f;
				thumbHeight = MathF.Min(trackHeight, metrics.Thumb);
			}

			var trackX = outside ? box.X + box.Width + gap
				: node.ScrollbarWidth > 0 && node.Direction == UiDirection.Rtl ? box.X + border.Left
				: box.X + box.Width - width - border.Right;
			var pos = pointer.Value.Position;
			var entry = new ScrollbarBar
			{
				Entity = ent.Ref,
				WindowZ = windowZ,
				PaintOrder = paintOrder,
				Camera = camera,
				Transform = transform,
				TrackX = trackX,
				TrackY = trackY,
				TrackWidth = width,
				TrackHeight = trackHeight,
				ThumbTop = trackY + thumbTop,
				ThumbHeight = thumbHeight,
				MaxScroll = data.MaxScrollY,
				PageHeight = data.ScrollContainerDimensions.Height,
				Style = bar.Ref.Style,
				ThumbArt = art,
				ArrowUp = metrics.ArrowUp,
				ArrowDown = metrics.ArrowDown,
				ArrowPressed = store.PressedArrowEntity == ent.Ref ? store.PressedArrowDir : (sbyte)0,
				Colors = barColors,
			};
			entry.ThumbHovered = entry.OverThumb(pos) && camera == pick.Camera && OwnsPress(pick, pos, ent.Ref, paintOrder);
			store.ByElementId[elementId] = entry;
			store.Bars.Add(entry);
		}
	}

	private struct BarDragAnchor
	{
		public bool Active;
		public bool ClaimedGate;
		public ulong ScrollEntity;
		public bool Horizontal;
		/// The pointer at the press, along the bar, in px of a Node.
		public float Mouse0;
		/// The bar at the press, in units of the layout at Scale.
		public float Scale;
		public float Offset0;
		public float Travel;
		public float MaxScroll;
	}

	private static void DragBar(
		UiMouse mouse,
		ResMut<UiGestureGate> gate,
		ResMut<ScrollbarOverlays> overlays,
		ResMut<UiPointer> pointer,
		Local<BarDragAnchor> anchor,
		UiGesturePick pick,
		Query<Data<ScrollPosition>> scrollQ)
	{
		var held = mouse.Value.IsPressed(MouseButton.Left)
				|| mouse.Value.IsPressedOnce(MouseButton.Left);
		if (!held)
		{
			if (anchor.Value.ClaimedGate)
				gate.Value.Release(UiGestureMode.Window);
			anchor.Value.Active = false;
			anchor.Value.ClaimedGate = false;
			overlays.Value.PressOwned = false;
			overlays.Value.PressedArrowEntity = 0;
			overlays.Value.PressedArrowDir = 0;
			return;
		}

		var pos = pick.ToLayout(mouse.Value.Position);
		if (mouse.Value.IsPressedOnce(MouseButton.Left))
			Latch(pos, gate.Value, overlays.Value, ref anchor.Value, pick, scrollQ);

		// The host fed the raw button into the pointer earlier this frame; hold it
		// low for the whole bar gesture (see ScrollbarOverlays.PressOwned).
		if (overlays.Value.PressOwned)
			pointer.Value.Down = false;

		if (anchor.Value.Active && anchor.Value.Travel > 0f)
		{
			var a = anchor.Value;
			var node = pick.ToElement(a.ScrollEntity, pos) / pick.Scale.Mouse;
			var moved = ((a.Horizontal ? node.X : node.Y) - a.Mouse0) * a.Scale;
			var want = Math.Clamp(a.Offset0 + moved * (a.MaxScroll / a.Travel), 0f, a.MaxScroll);
			// A new scale: as far along the range there is now, in units of the layout to come.
			var (now, boxes) = (pick.Scale.Mouse, pick.Scale.Boxes);
			if ((now != a.Scale || boxes != a.Scale) && a.MaxScroll > 0f
				&& (a.Horizontal ? overlays.Value.HorizontalByElementId : overlays.Value.ByElementId).TryGetValue(UiElementId.Of(a.ScrollEntity).Id, out var bar))
				want = want / a.MaxScroll * bar.MaxScroll * (now / boxes);
			SetOffset(scrollQ, a.ScrollEntity, a.Horizontal, want);
		}
	}

	private static void SetOffset(Query<Data<ScrollPosition>> scrollQ, ulong entity, bool horizontal, float want)
	{
		if (!scrollQ.TryGet(entity, out var row)) return;
		var (_, sp) = row;
		ref var offset = ref horizontal ? ref sp.Ref.OffsetX : ref sp.Ref.OffsetY;
		if (offset == want) return;
		offset = want;
		scrollQ.SetChanged<ScrollPosition>(entity);
	}

	private static void Latch(
		Vector2 pos,
		UiGestureGate gate,
		ScrollbarOverlays overlays,
		ref BarDragAnchor anchor,
		UiGesturePick pick,
		Query<Data<ScrollPosition>> scrollQ)
	{
		if (!gate.IsFree) return; // another gesture owns the press

		// Only a bar of the window actually on top at the press (a window with no
		// bar there still covers the ones behind); among those, the last bar at
		// the highest z is the one declared latest (drawn on top).
		var hit = -1;
		var hitZ = int.MinValue;
		var bars = overlays.Bars;
		for (var i = 0; i < bars.Count; i++)
		{
			var b = bars[i];
			var (at, across) = b.Axes(pos);
			var (from, span, cross, crossLength) = b.Spans();
			if (!(across >= cross && across < cross + crossLength)) continue;
			if (!(at >= from - b.ArrowUp && at < from + span + b.ArrowDown)) continue;
			if (b.WindowZ < hitZ || b.Camera != pick.Camera) continue;
			if (!OwnsPress(pick, pos, b.Entity, b.PaintOrder)) continue;
			hit = i;
			hitZ = b.WindowZ;
		}
		if (hit < 0) return;

		var bar = bars[hit];
		if (!scrollQ.TryGet(bar.Entity, out var scrollRow)) return;
		var (_, sp) = scrollRow;
		var offset = bar.Horizontal ? sp.Ref.OffsetX : sp.Ref.OffsetY;
		var (along, _) = bar.Axes(pos);
		var (start, length, _, _) = bar.Spans();
		gate.TryClaim(UiGestureMode.Window);
		overlays.PressOwned = true;

		if (along < start || along >= start + length)
		{
			// Arrow: one step per press.
			sbyte dir = along < start ? (sbyte)-1 : (sbyte)1;
			SetOffset(scrollQ, bar.Entity, bar.Horizontal, Math.Clamp(offset + dir * ScrollbarGeometry.ArrowStep * pick.Scale.Boxes, 0f, bar.MaxScroll));
			overlays.PressedArrowEntity = bar.Entity;
			overlays.PressedArrowDir = dir;
			anchor = new BarDragAnchor { ClaimedGate = true };
			return;
		}

		if (along < bar.ThumbTop || along >= bar.ThumbTop + bar.ThumbHeight)
		{
			// Track click above/below the thumb pages by one viewport. No drag
			// latch — a page is a one-shot; the gate is released on button-up.
			var step = along < bar.ThumbTop ? -bar.PageHeight : bar.PageHeight;
			SetOffset(scrollQ, bar.Entity, bar.Horizontal, Math.Clamp(offset + step, 0f, bar.MaxScroll));
			anchor = new BarDragAnchor { ClaimedGate = true };
			return;
		}

		anchor = new BarDragAnchor
		{
			Active = true,
			ClaimedGate = true,
			ScrollEntity = bar.Entity,
			Horizontal = bar.Horizontal,
			Mouse0 = along / pick.Scale.Mouse,
			Scale = pick.Scale.Boxes,
			Offset0 = offset,
			Travel = Math.Max(0f, length - bar.ThumbHeight),
			MaxScroll = bar.MaxScroll,
		};
	}

	// The bar has no entity, so the pick can't return it. It paints right after
	// its container's content, so it ranks at the container's paint order: the
	// press is the bar's when the topmost hit is drawn below that (the window's
	// own bg, a window behind, a backdrop — the lane may sit over transparent art
	// or overhang the edge) or belongs to the bar's own window. A window drawn
	// over the lane takes it.
	private static bool OwnsPress(UiGesturePick pick, Vector2 pos, ulong container, int paintOrder)
	{
		if (pick.IsMouseOutside || pick.IsClippedOut(container, pos))
			return false; // or !hit.Found would make it the bar's
		var hit = pick.Topmost(pos);
		return !hit.Found || hit.PaintOrder < paintOrder || pick.IsTopmostWindow(pos, container);
	}
}
