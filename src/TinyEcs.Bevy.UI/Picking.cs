using TinyEcs.Bevy.UI.Paint;
using System.Numerics;

namespace TinyEcs.Bevy.UI;

// The one hit-test. Everything that asks "what is under the cursor?" — the
// library's own Interaction / UiClick pipeline, host gestures (window drag,
// right-click close, pickup), widget lookups, tooltips — goes through UiPick,
// so every consumer agrees on the answer: the topmost PAINTED element, ranked by
// ComputedNode.PaintOrder (render-command index = z-then-tree order), passing the
// optional pixel-perfect hook, not hidden by a Display.None ancestor and not
// clipped away by an Overflow.Scroll/Clip ancestor.

public readonly struct UiHit
{
	public readonly ulong Entity;
	public readonly int PaintOrder;

	public UiHit(ulong entity, int paintOrder)
	{
		Entity = entity;
		PaintOrder = paintOrder;
	}

	public static readonly UiHit None = new(0, int.MinValue);
	public bool Found => Entity != 0;
	/// <summary>A point outside every open <see cref="UiModal"/>: <see cref="Entity"/> is a modal's root, as
	/// a blocker only (no raise, drag or right-click close).</summary>
	public bool ModalBlock => PaintOrder == int.MaxValue;
}

/// <summary>
/// Host hook for pixel-perfect picking (see <see cref="UiLayoutContext.PixelHitTest"/>).
/// Called for every paint candidate that is NOT tagged <see cref="UiContainsByBounds"/>,
/// with the element's <see cref="UiCustom.Data"/> (null when it has none) and its
/// box. The hook owns the WHOLE test, bounds reject included — the library does
/// not pre-reject by the box, so a host may widen it (e.g. a sprite that draws
/// past its node). Return false to let the pick fall through to what is behind.
/// Under a <see cref="UiTransform"/> the position is in the space of the box, without the transform.
/// </summary>
public delegate bool UiPixelHitTest(ulong entity, object? customData, Vector2 pos, in ComputedNode box);

public static class UiPick
{
	/// <summary>The <see cref="ComputedNode.PaintOrder"/> of a node that <see cref="Visibility"/> hides.</summary>
	internal const int NotPainted = int.MinValue;

	/// <summary>That of a node that is in the layout, but of which nothing can be seen: off the surface, outside a clip, or without anything to paint.</summary>
	internal const int OutOfSight = NotPainted + 1;

	/// <summary>Topmost painted element at <paramref name="pos"/>, without overflow-clip /
	/// hidden-ancestor pruning. Prefer the full overload (or <see cref="UiGesturePick"/>).</summary>
	public static UiHit Topmost(
		Vector2 pos,
		Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>> rendered,
		UiPixelHitTest? pixelHit = null)
		=> Topmost(pos, rendered, null, null, null, pixelHit);

	// An element is a pick SURFACE when it paints: a UiCustom (even with null
	// Data — an intentional invisible hit surface), a BackgroundColor or Text. A
	// bare layout node also gets a ComputedNode (from a ScissorStart) but paints
	// nothing, so it must not capture the pointer over its transparent area.
	// Image-only / border-only elements are hit only with UiContainsByBounds.
	//
	// `parents` enables overflow clip + hidden pruning (see HiddenOrClippedOut);
	// `nodes` extends the hidden walk to bare layout ancestors (they never appear
	// in `rendered`); `clipToParent` makes the clip walk honour floats: an
	// Absolute element WITHOUT ClipToParent escapes its ancestors' clip, exactly
	// like the renderer draws it. Without that query every ancestor clips.
	// `bounds`: UiContainsByBounds elements hit anywhere in their box (no hook).
	// `below`: only elements painted before this PaintOrder.
	// `camera`: only elements on its surface (UiTargetCamera), 0 for that of all others.
	public static UiHit Topmost(
		Vector2 pos,
		Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>> rendered,
		Query<Data<TinyEcs.Parent>>? parents,
		Query<Data<UiContainsByBounds>>? bounds = null,
		Query<Data<Node>>? nodes = null,
		UiPixelHitTest? pixelHit = null,
		Query<Data<ClipToParent>>? clipToParent = null,
		Query<Data<UiPointerEventsNone>>? passThrough = null,
		int below = int.MaxValue,
		ulong camera = 0)
	{
		var hit = UiHit.None;
		foreach (var (ent, computed, node, custom, bg, text) in rendered)
		{
			if (node.Ref.Display == Display.None) continue;
			ref readonly var bb = ref computed.Ref;
			if (bb.PaintOrder <= OutOfSight || bb.PaintOrder < hit.PaintOrder || bb.PaintOrder >= below || bb.Camera != camera) continue;
			bool boundsOnly = bounds != null && bounds.Contains(ent.Ref);
			if (!boundsOnly && !custom.IsValid() && !bg.IsValid() && !text.IsValid()) continue;
			if (boundsOnly || pixelHit == null)
			{
				if (!bb.Contains(pos)) continue;
			}
			else if (!pixelHit(ent.Ref, custom.IsValid() ? custom.Ref.Data : null, bb.ToLocal(pos), in bb))
				continue;
			if (passThrough != null && passThrough.Contains(ent.Ref)) continue;
			if (parents != null && HiddenOrClippedOut(ent.Ref, pos, rendered, parents, nodes, clipToParent)) continue;
			// Two that paint nothing rank by what is in both: the inner one is on top.
			if (parents != null && bb.PaintOrder == hit.PaintOrder && Widgets.WidgetTree.IsDescendantOrSelf(hit.Entity, ent.Ref, parents)) continue;
			hit = new UiHit(ent.Ref, bb.PaintOrder);
		}
		return hit;
	}

	/// <summary>
	/// True when <paramref name="entity"/> is hidden by a Display.None ancestor (its
	/// frozen ComputedNode must not answer picks: nothing removes a hidden
	/// subtree's ComputedNode), or when <paramref name="pos"/> falls outside the box
	/// of an Overflow.Scroll/Clip ancestor that clips it.
	/// </summary>
	public static bool HiddenOrClippedOut(
		ulong entity,
		Vector2 pos,
		Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>> rendered,
		Query<Data<TinyEcs.Parent>> parents,
		Query<Data<Node>>? nodes,
		Query<Data<ClipToParent>>? clipToParent = null)
	{
		ulong cur = entity;
		bool clipped = true;
		for (int i = 0; i < 32; i++)
		{
			// A float that does not opt into ClipToParent is drawn unclipped by
			// every ancestor scissor — so it is hittable outside them too.
			if (clipped && clipToParent != null && !clipToParent.Contains(cur)
			    && TryNode(cur, rendered, nodes, out var curNode)
			    && curNode.PositionType == PositionType.Absolute)
				clipped = false;

			if (!parents.TryGet(cur, out var parentRow)) break;
			var (_, p) = parentRow;
			cur = (ulong)p.Ref.Id;
			if (cur == 0) continue;
			if (nodes != null && nodes.TryGet(cur, out var ancestorNodeRow))
			{
				var (_, an) = ancestorNodeRow;
				if (an.Ref.Display == Display.None) return true;
			}
			if (!clipped || !rendered.TryGet(cur, out var renderedRow)) continue;
			var (_, comp, node, _, _, _) = renderedRow;
			if (!node.Ref.Clips) continue;
			if (!comp.Ref.ClipContains(pos))
				return true;
		}
		return false;
	}

	private static bool TryNode(
		ulong entity,
		Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>> rendered,
		Query<Data<Node>>? nodes,
		out Node node)
	{
		if (nodes != null && nodes.TryGet(entity, out var nodeRow))
		{
			var (_, n) = nodeRow;
			node = n.Ref;
			return true;
		}
		if (rendered.TryGet(entity, out var renderedRow))
		{
			var (_, _, n, _, _, _) = renderedRow;
			node = n.Ref;
			return true;
		}
		node = default;
		return false;
	}

	/// <summary>Walk the Parent chain from <paramref name="entity"/> (inclusive) to the
	/// nearest ancestor matching <paramref name="markerQ"/>; 0 if none. Depth-capped
	/// against a malformed parent link.</summary>
	public static ulong AncestorWith<T>(
		ulong entity,
		Query<Data<T>> markerQ,
		Query<Data<TinyEcs.Parent>> parents,
		int maxDepth = 64) where T : struct
	{
		ulong cur = entity;
		for (int i = 0; i < maxDepth && cur != 0; i++)
		{
			if (markerQ.Contains(cur)) return cur;
			if (!parents.TryGet(cur, out var parentRow)) return 0;
			var (_, p) = parentRow;
			cur = (ulong)p.Ref.Id;
		}
		return 0;
	}

	/// <summary>The <see cref="UiMovable"/> window root owning <paramref name="entity"/>
	/// (inclusive), 0 if none. The hit is usually a child of the window a gesture targets.</summary>
	public static ulong MovableRoot(
		ulong entity,
		Query<Data<Node, GlobalZIndex>, Filter<With<UiMovable>>> movables,
		Query<Data<TinyEcs.Parent>> parents)
	{
		ulong cur = entity;
		for (int i = 0; i < 32 && cur != 0 && !movables.Contains(cur); i++)
		{
			if (!parents.TryGet(cur, out var parentRow)) return 0;
			var (_, parent) = parentRow;
			cur = (ulong)parent.Ref.Id;
		}
		return cur != 0 && movables.Contains(cur) ? cur : 0;
	}
}

/// <summary>
/// System param bundling every query the pick needs, plus the per-layout
/// <see cref="UiPickCache"/>. Gestures ask it instead of re-declaring the queries;
/// answers for the cached cursor position cost nothing.
/// </summary>
public sealed class UiGesturePick : CompositeSystemParam
{
	public readonly Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>> Rendered;
	public readonly Query<Data<Node, GlobalZIndex>, Filter<With<UiMovable>>> Movables;
	public readonly Query<Data<TinyEcs.Parent>> Parents;
	public readonly Query<Data<UiContainsByBounds>> Bounds;
	public readonly Query<Data<Node>> Nodes;
	public readonly Query<Data<ClipToParent>> ClipToParents;
	public readonly Query<Data<UiModal>> Modals;
	public readonly Query<Data<UiPointerEventsNone>> PassThrough;
	public readonly Res<UiPickCache> Cache;
	internal readonly UiNodeScale Scale;

	public UiGesturePick()
	{
		Rendered = Add(new Query<Data<ComputedNode, Node, UiCustom, BackgroundColor, Text>, Filter<Optional<UiCustom>, Optional<BackgroundColor>, Optional<Text>>>());
		Movables = Add(new Query<Data<Node, GlobalZIndex>, Filter<With<UiMovable>>>());
		Parents = Add(new Query<Data<TinyEcs.Parent>>());
		Bounds = Add(new Query<Data<UiContainsByBounds>>());
		Nodes = Add(new Query<Data<Node>>());
		ClipToParents = Add(new Query<Data<ClipToParent>>());
		Modals = Add(new Query<Data<UiModal>>());
		PassThrough = Add(new Query<Data<UiPointerEventsNone>>());
		Cache = Add(new Res<UiPickCache>());
		Scale = Add(new UiNodeScale());
	}

	// Bare test apps compose gesture systems without UiPlugin: an empty cache
	// just means every call computes live.
	public override void Initialize(App app)
	{
		if (!app.HasResource<UiPickCache>()) app.AddResource(new UiPickCache());
		base.Initialize(app);
	}

	/// <summary><see cref="UiLayoutContext.MouseToLayout"/>; (1, 1) in an app without a layout, where gestures run too.</summary>
	internal Vector2 MouseToLayout { get; private set; } = Vector2.One;

	/// <summary><see cref="UiLayoutContext.IsMouseOutside"/>.</summary>
	internal bool IsMouseOutside { get; private set; }

	/// <summary><see cref="UiLayoutContext.PointerCamera"/>: every pick that is not told one is on its surface.</summary>
	internal ulong Camera { get; private set; }

	private Vector2 _origin;
	private UiLayoutContext? _layout;

	/// <summary><see cref="UiLayoutContext.ToLayout"/>.</summary>
	internal Vector2 ToLayout(Vector2 mouse) => mouse * MouseToLayout - _origin;

	public override void Fetch(App app)
	{
		base.Fetch(app);
		var context = app.HasResource<UiLayoutContext>() ? app.GetResource<UiLayoutContext>() : null;
		_layout = context;
		MouseToLayout = context?.MouseToLayout ?? Vector2.One;
		IsMouseOutside = context?.IsMouseOutside ?? false;
		(Camera, _origin) = (context?.PointerCamera ?? 0, context?.MouseOrigin ?? default);
	}

	public override SystemParamAccess GetAccess()
	{
		var access = base.GetAccess();
		access.ReadResources.Add(typeof(UiLayoutContext));
		return access;
	}

	/// <summary>A point of the surface in the space of an element's box, without its <see cref="UiTransform"/>.</summary>
	internal Vector2 ToElement(ulong entity, Vector2 pos)
	{
		if (!Rendered.TryGet(entity, out var row))
			return pos;
		var (_, computed, _, _, _, _) = row;
		return computed.Ref.ToLocal(pos);
	}

	/// <inheritdoc cref="UiPick.HiddenOrClippedOut"/>
	internal bool IsClippedOut(ulong entity, Vector2 pos) => UiPick.HiddenOrClippedOut(entity, pos, Rendered, Parents, Nodes, ClipToParents);

	/// <inheritdoc cref="UiNodeScale.BoxOf"/>
	internal BoundingBox BoxOf(ulong entity, in Node node) => Scale.BoxOf(entity, node, Parents);

	/// <summary>A way on the surface along the axes of an element.</summary>
	internal Vector2 WayInElement(ulong entity, Vector2 way) => ToElement(entity, way) - ToElement(entity, Vector2.Zero);

	/// <summary>The pixel hook the cache last mirrored from <see cref="UiLayoutContext.PixelHitTest"/>.</summary>
	public UiPixelHitTest? PixelHitTest => Cache.Value.PixelHitTest;

	/// <summary>Live pick (no cache) with every filter applied.</summary>
	public UiHit Compute(Vector2 pos) => Below(pos, int.MaxValue);

	/// <summary>The same for what is behind an element: only what was painted before <paramref name="paintOrder"/>.</summary>
	public UiHit Below(Vector2 pos, int paintOrder) => Below(pos, paintOrder, Camera);

	/// <summary>The same on the surface of a camera, 0 for that of all without a <see cref="UiTargetCamera"/>.</summary>
	public UiHit Below(Vector2 pos, int paintOrder, ulong camera)
		=> UnderModal(UiPick.Topmost(pos, Rendered, Parents, Bounds, Nodes, Cache.Value.PixelHitTest, ClipToParents, PassThrough, paintOrder, camera));

	/// <summary>
	/// The surface that a pointer in a window is on: of those of the cameras there the topmost with something at that place, or else that of all without a <see cref="UiTargetCamera"/>. Null
	/// when there is none.
	/// </summary>
	/// <param name="surface">All of them.</param>
	/// <param name="window">The entity of the window.</param>
	/// <param name="mouse">The place in it, as <see cref="TinyEcs.Bevy.Input.MouseInput.Position"/>.</param>
	/// <param name="isOfAll">Whether that of all is in this window. It is the one with a <see cref="UiCameraSurface.Camera"/> of 0.</param>
	public UiCameraSurface? SurfaceAt(UiSurface surface, ulong window, Vector2 mouse, bool isOfAll)
	{
		UiCameraSurface? top = null;
		for (var i = surface.Cameras.Count - 1; i >= 0; i--)
		{
			var one = surface.Cameras[i];
			var at = mouse - one.Position;
			if (one.Window != window || window == 0 || !(at.X >= 0 && at.Y >= 0 && at.X < one.MouseSize.X && at.Y < one.MouseSize.Y))
				continue;
			top ??= one;
			if (TopmostAt(at * MouseToLayout, one.Camera) is { Found: true, ModalBlock: false })
				return one;
		}
		return isOfAll ? new(0, surface.LogicalSize, surface.PhysicalSize) : top;
	}

	/// <summary>The modal a point outside every open <see cref="UiModal"/> lands on (0: none open and in sight, or
	/// <paramref name="entity"/> is inside one).</summary>
	public ulong InertUnder(ulong entity)
	{
		ulong any = 0;
		foreach (var (m, _) in Modals)
		{
			if (_layout is not null && _layout.ClosedModals.Contains(m.Ref))
				continue;
			if (Within(entity, m.Ref)) return 0;
			any = m.Ref;
		}
		return any;
	}

	/// <summary>Whether a pointer could get to it: it has a box, which <see cref="Display.None"/> takes away, and is not behind an open <see cref="UiModal"/>.</summary>
	internal bool IsInReach(ulong entity, UiLayoutContext layout) => layout.TryGetElementBoundingBox(entity, out _) && !layout.IsHidden(entity) && InertUnder(entity) == 0;

	// A hit outside every modal becomes the modal's root (above all): it blocks, and no gesture finds what is behind.
	private UiHit UnderModal(UiHit hit)
	{
		var modal = InertUnder(hit.Entity);
		return modal == 0 ? hit : new UiHit(modal, int.MaxValue);
	}

	private bool Within(ulong entity, ulong ancestor)
	{
		for (int i = 0; i < 64 && entity != 0; i++)
		{
			if (entity == ancestor) return true;
			if (!Parents.TryGet(entity, out var row)) return false;
			var (_, p) = row;
			entity = (ulong)p.Ref.Id;
		}
		return false;
	}

	/// <summary>Topmost painted, visible element under <paramref name="pos"/>. Served
	/// from the cache when it was computed at this position for the current layout. None while
	/// the mouse is not over the window (<see cref="UiLayoutContext.IsMouseOutside"/>): <see cref="Compute"/> does not ask that.</summary>
	public UiHit Topmost(Vector2 pos) => IsMouseOutside ? UiHit.None : TopmostAt(pos);

	/// <summary>The same for any pointer that is over the window, wherever the mouse is.</summary>
	public UiHit TopmostAt(Vector2 pos) => TopmostAt(pos, Camera);

	/// <summary>The same on the surface of a camera, 0 for that of all without a <see cref="UiTargetCamera"/>.</summary>
	public UiHit TopmostAt(Vector2 pos, ulong camera)
	{
		var c = Cache.Value;
		return c.IsAt(pos, camera) ? c.Hit : Below(pos, int.MaxValue, camera);
	}

	public ulong MovableRoot(ulong entity)
		=> UiPick.MovableRoot(entity, Movables, Parents);

	/// <summary>The movable window root under the cursor (0 if none).</summary>
	public ulong TopmostMovable(Vector2 pos)
	{
		if (IsMouseOutside)
			return 0;
		var c = Cache.Value;
		return c.IsAt(pos, Camera) ? c.Window : MovableRoot(Topmost(pos).Entity);
	}

	/// <summary>Does a press at <paramref name="pos"/> land on the window owning
	/// <paramref name="entity"/>, not one stacked over it? For gesture areas found by
	/// a bounds test that are not themselves pickable.</summary>
	public bool IsTopmostWindow(Vector2 pos, ulong entity)
		=> !IsMouseOutside && MovableRoot(entity) == TopmostMovable(pos);

	/// <summary>The entity matching <paramref name="widgets"/> at or above the topmost
	/// hit (0 if none): how a widget gesture finds its widget. The widget must be a
	/// pick surface (paints, or UiContainsByBounds).</summary>
	public ulong TopmostWith<TData, TFilter>(Vector2 pos, Query<TData, TFilter> widgets)
		where TData : struct, IData<TData>, IQueryComponentAccess, allows ref struct
		where TFilter : struct, IFilter<TFilter>, IQueryFilterAccess, allows ref struct
	{
		ulong cur = Topmost(pos).Entity;
		for (int i = 0; i < 64 && cur != 0; i++)
		{
			if (widgets.Contains(cur)) return cur;
			if (!Parents.TryGet(cur, out var row)) return 0;
			var (_, p) = row;
			cur = (ulong)p.Ref.Id;
		}
		return 0;
	}

	/// <summary>Is the topmost hit <paramref name="entity"/> itself or inside it?</summary>
	public bool Hits(Vector2 pos, ulong entity)
	{
		if (entity == 0) return false;
		ulong cur = Topmost(pos).Entity;
		for (int i = 0; i < 64 && cur != 0; i++)
		{
			if (cur == entity) return true;
			if (!Parents.TryGet(cur, out var row)) return false;
			var (_, p) = row;
			cur = (ulong)p.Ref.Id;
		}
		return false;
	}
}

/// <summary>
/// System param: layout units per px of a <see cref="Node"/>, what <see cref="UiScale"/> makes of them. Boxes, the
/// pick, the pointer and scroll offsets are in the layout's units; what is written to a Node, and every size a
/// component declares, is not. 1 in an app without a <see cref="UiScale"/>, where gestures run too.
/// </summary>
internal sealed class UiNodeScale : ISystemParam
{
	/// <summary>The one the frame's mouse and pointer were fed at.</summary>
	public float Mouse { get; private set; } = 1f;

	/// <summary>The last layout's, for its boxes: before the layout runs, a new scale has not reached them.</summary>
	public float Boxes { get; private set; } = 1f;

	private UiLayoutContext? _context;

	/// <summary>What the border of an element takes in the last layout, in the px of a <see cref="Node"/>. An absolute child's offsets start inside it.</summary>
	public (float Left, float Top, float Right, float Bottom) BorderOf(ulong entity) => InsetsOf(entity, false);

	/// <summary>The same with the padding.</summary>
	public (float Left, float Top, float Right, float Bottom) ContentInsetsOf(ulong entity) => InsetsOf(entity, true);

	private (float Left, float Top, float Right, float Bottom) InsetsOf(ulong entity, bool withPadding)
	{
		if (_context?.Engine is not { } engine)
			return default;
		var (left, top, right, bottom) = engine.InsetsOf(UiElementId.Of(entity), withPadding);
		return (left / Boxes, top / Boxes, right / Boxes, bottom / Boxes);
	}

	/// <summary>Place and size of an absolute element in its parent, in the px of a <see cref="Node"/>: what the node says in px, for what it says else as the last layout has it.</summary>
	public BoundingBox BoxOf(ulong entity, in Node node, Query<Data<TinyEcs.Parent>> parents)
	{
		var box = default(BoundingBox);
		if (_context is { Engine: not null } context && context.TryGetElementBoundingBox(entity, out var laidOut))
		{
			box = new(laidOut.X / Boxes, laidOut.Y / Boxes, laidOut.Width / Boxes, laidOut.Height / Boxes);
			if (context.ParentOf(entity, parents) is not 0 and var parent)
			{
				if (context.TryGetElementBoundingBox(parent, out var around))
				{
					var (left, top, _, _) = BorderOf(parent);
					box = box with { X = box.X - around.X / Boxes - left, Y = box.Y - around.Y / Boxes - top };
				}
			}
		}
		return new(Px(node.Left, box.X), Px(node.Top, box.Y), Px(node.Width, box.Width), Px(node.Height, box.Height));

		static float Px(in Val v, float laidOut) => v.Type == ValType.Px ? v.Value : laidOut;
	}

	/// <summary>A way on the surface along the axes of the box that an element is placed in.</summary>
	public Vector2 WayInParent(ulong entity, Vector2 way, Query<Data<TinyEcs.Parent>> parents)
	{
		if (_context is not { Engine: not null } context || context.ParentOf(entity, parents) is not (not 0 and var parent))
			return way;
		var turned = context.ToElement(parent, way) - context.ToElement(parent, Vector2.Zero);
		// Of a parent of which nothing is left.
		return float.IsFinite(turned.X + turned.Y) ? turned : Vector2.Zero;
	}

	public void Initialize(App app) { }

	public void Fetch(App app)
	{
		var context = _context = app.HasResource<UiLayoutContext>() ? app.GetResource<UiLayoutContext>() : null;
		Mouse = context is { PointerScale: > 0 and var fed } ? fed
			: app.HasResource<UiScale>() ? LayoutSystem.Usable(app.GetResource<UiScale>()) : 1f;
		Boxes = context is { LastScale: > 0 and var last } ? last : Mouse;
	}

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.ReadResources.Add(typeof(UiScale));
		access.ReadResources.Add(typeof(UiLayoutContext));
		return access;
	}
}

/// <summary>
/// Once-per-layout answer to "what is topmost under the pointer?". UiPlugin
/// refreshes it at <see cref="UiPointer.Position"/> before PreUpdate (for the
/// frame's gestures) and right after layout (for InteractionSystem and late
/// gestures). Readers use it only for the exact position it was computed at.
/// </summary>
public sealed class UiPickCache
{
	public bool Valid;
	public Vector2 Pos;
	public UiHit Hit;
	public ulong Window;
	internal ulong Camera;
	internal bool IsAt(Vector2 pos, ulong camera) => Valid && Pos == pos && Camera == camera;
	// Mirrored from UiLayoutContext.PixelHitTest on every refresh so a pick param
	// needs no access to the layout context.
	public UiPixelHitTest? PixelHitTest;

	// The cache is a class: the pick param's Res<UiPickCache> hands out the
	// instance, so the refresh writes through it.
	internal static void Refresh(
		Res<UiPointer> pointer,
		Res<UiLayoutContext> ctx,
		UiGesturePick pick)
	{
		var c = pick.Cache.Value;
		c.PixelHitTest = ctx.Value.PixelHitTest;
		var pos = pointer.Value.Position;
		c.Hit = pick.Compute(pos);
		c.Window = pick.MovableRoot(c.Hit.Entity);
		(c.Pos, c.Camera) = (pos, pick.Camera);
		c.Valid = true;
	}
}

/// <summary>
/// Owns <see cref="UiPickCache"/> and its two refresh points. Added by
/// <see cref="UiPlugin"/>; usable alone (with <see cref="UiPointer"/> and
/// <see cref="UiLayoutContext"/> resources) by headless apps that hand-build
/// ComputedNodes.
/// </summary>
public sealed class UiPickCachePlugin : IPlugin
{
	public void Build(App app)
	{
		if (!app.HasResource<UiPickCache>()) app.AddResource(new UiPickCache());
		app.AddStage(UiPlugin.UiPickPreGestureStage).After(Stage.First).Before(Stage.PreUpdate);
		app.AddStage(UiPlugin.UiStage).After(Stage.PostUpdate).Before(Stage.Last);
		app.AddSystem((Res<UiPointer> p, Res<UiLayoutContext> c, UiGesturePick pick) =>
			UiPickCache.Refresh(p, c, pick))
			.InStage(UiPlugin.UiPickPreGestureStage).SingleThreaded().Build();
		app.AddSystem((Res<UiPointer> p, Res<UiLayoutContext> c, UiGesturePick pick) =>
			UiPickCache.Refresh(p, c, pick))
			.InStage(UiPlugin.UiStage).InSet(UiPlugin.PickPostLayoutSet).SingleThreaded().Build();
	}
}
