using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using Tf = TaffySharp;

namespace TinyEcs.Bevy.UI;

/// Composite parameter bundling every per-component lookup query the layout
/// walk needs. Keeps LayoutSystem.Run's signature small while keeping access
/// scheduler-aware (each inner query advertises read-access on its type).
public sealed class UiLayoutQueries : CompositeSystemParam
{
	public readonly Query<Data<Node>> Nodes;
	public readonly Query<Data<TinyEcs.Children>> Children;
	public readonly Query<Data<BackgroundColor>> Backgrounds;
	public readonly Query<Data<BorderColor>> BorderColors;
	public readonly Query<Data<BorderRadius>> BorderRadii;
	public readonly Query<Data<UiImage>> Images;
	public readonly Query<Data<Text>> Texts;
	public readonly Query<Data<TextFont>> TextFonts;
	public readonly Query<Data<TextColor>> TextColors;
	public readonly Query<Data<TextWrap>> TextWraps;
	public readonly Query<Data<ZIndex>> ZIndexes;
	public readonly Query<Data<GlobalZIndex>> GlobalZIndexes;
	public readonly Query<Data<BoxShadow>> Shadows;
	public readonly Query<Data<BackdropBlur>> Backdrops;
	public readonly Query<Data<ComputedNode>> Computed;
	public readonly Query<Data<UiCustom>> Customs;
	public readonly Query<Empty, Filter<With<ClipToParent>>> ClipToParents;
	public readonly Query<Data<ScrollPosition>> ScrollPositions;
	public readonly Query<Data<GridTemplate>> GridTemplates;
	public readonly Query<Data<GridPlacement>> GridPlacements;
	public readonly Query<Data<GridPlacementNames>> GridNames;
	public readonly Query<Data<UiGradient>> Gradients;
	public readonly Query<Data<Outline>> Outlines;
	public readonly Query<Data<UiTransform>> Transforms;
	public readonly Query<Data<TextJustify>> TextJustifies;
	public readonly Query<Data<TextSpacing>> TextSpacings;
	public readonly Query<Empty, Filter<With<UiSizedByContent>>> SizedByContent;
	public readonly Query<Data<UiTargetCamera>> Cameras;
	public readonly Query<Data<BorderGradient>> BorderGradients;
	public readonly Query<Data<Read<Visibility>>, Filter<With<Node>>> Visibilities;
	public readonly Query<Data<Read<Visibility>>, Filter<With<GhostNode>>> GhostVisibilities;
	public readonly Query<Empty, Filter<With<GhostNode>>> Ghosts;
	public readonly Query<View<GhostNode>, Filter<Without<Node>, Without<TinyEcs.Parent>>> GhostRoots;

	/// The camera whose surface a root is on, 0 for that of all.
	internal ulong CameraOf(ulong root)
	{
		if (!Cameras.TryGet(root, out var row))
			return 0;
		var (_, camera) = row;
		return camera.Ref.Entity;
	}

	public UiLayoutQueries()
	{
		Nodes           = Add(new Query<Data<Node>>());
		Children        = Add(new Query<Data<TinyEcs.Children>>());
		Backgrounds     = Add(new Query<Data<BackgroundColor>>());
		BorderColors    = Add(new Query<Data<BorderColor>>());
		BorderRadii     = Add(new Query<Data<BorderRadius>>());
		Images          = Add(new Query<Data<UiImage>>());
		Texts           = Add(new Query<Data<Text>>());
		TextFonts       = Add(new Query<Data<TextFont>>());
		TextColors      = Add(new Query<Data<TextColor>>());
		TextWraps       = Add(new Query<Data<TextWrap>>());
		ZIndexes        = Add(new Query<Data<ZIndex>>());
		GlobalZIndexes  = Add(new Query<Data<GlobalZIndex>>());
		Shadows         = Add(new Query<Data<BoxShadow>>());
		Backdrops       = Add(new Query<Data<BackdropBlur>>());
		Computed        = Add(new Query<Data<ComputedNode>>());
		Customs         = Add(new Query<Data<UiCustom>>());
		ClipToParents   = Add(new Query<Empty, Filter<With<ClipToParent>>>());
		ScrollPositions = Add(new Query<Data<ScrollPosition>>());
		GridTemplates   = Add(new Query<Data<GridTemplate>>());
		GridPlacements  = Add(new Query<Data<GridPlacement>>());
		GridNames       = Add(new Query<Data<GridPlacementNames>>());
		Gradients       = Add(new Query<Data<UiGradient>>());
		Outlines        = Add(new Query<Data<Outline>>());
		Transforms      = Add(new Query<Data<UiTransform>>());
		TextJustifies   = Add(new Query<Data<TextJustify>>());
		TextSpacings    = Add(new Query<Data<TextSpacing>>());
		SizedByContent  = Add(new Query<Empty, Filter<With<UiSizedByContent>>>());
		Cameras         = Add(new Query<Data<UiTargetCamera>>());
		BorderGradients = Add(new Query<Data<BorderGradient>>());
		Visibilities    = Add(new Query<Data<Read<Visibility>>, Filter<With<Node>>>());
		GhostVisibilities = Add(new Query<Data<Read<Visibility>>, Filter<With<GhostNode>>>());
		Ghosts          = Add(new Query<Empty, Filter<With<GhostNode>>>());
		GhostRoots      = Add(new Query<View<GhostNode>, Filter<Without<Node>, Without<TinyEcs.Parent>>>());
	}
}

/// Relayout gate: one <c>Changed&lt;T&gt;</c> query per layout-input component.
/// The gate opens when ANY of them yields a row — "some layout input changed
/// since this system's previous run", over the window
/// <c>(previous run, this run]</c>. A gated-out frame does not advance the
/// window (the param's Fetch is what advances it), so nothing is missed.
///
/// A producer earlier in the SAME frame is visible here the same frame: its
/// write (or its <c>SetChanged</c>, which is deferred) is stamped by the stage's
/// command flush, which takes a tick of its own AFTER every system of that
/// stage and BEFORE this one runs. And because the window's lower bound is
/// exclusive, each change opens the gate exactly once — one relayout per
/// change, not two.
///
/// In-place `.Ref` writes do NOT bump change ticks — a producer that mutates a
/// layout component through a query ref must call
/// <c>query.SetChanged&lt;T&gt;(entityId)</c> after a real change. Structural
/// edits ticks cannot see (component/entity removal, (re)parenting) go through
/// the observers UiPlugin registers, which mark the entity in
/// <see cref="UiLayoutContext.DirtyEntities"/> so only its root is re-walked.
public sealed class UiLayoutChanged : CompositeSystemParam
{
	// Bit index in SystemProfiler.LayoutDirtyMask of the surface-size/UiScale
	// compare and of the ForceRelayout escape hatch. Bits 0..14 are the probes
	// below, in construction order.
	public const int SurfaceBit = 15;
	public const int ForceBit = 16;

	private readonly Func<bool>[] _probes;
	private readonly Action<HashSet<ulong>>[] _collectors;

	public UiLayoutChanged()
	{
		var collectors = new List<Action<HashSet<ulong>>>();
		_probes =
		[
			Probe<Node>(),
			Probe<BackgroundColor>(),
			Probe<BorderColor>(),
			Probe<BorderRadius>(),
			Probe<UiImage>(),
			Probe<Text>(),
			Probe<TextFont>(),
			Probe<TextColor>(),
			Probe<TextWrap>(),
			Probe<ZIndex>(),
			Probe<GlobalZIndex>(),
			Probe<BoxShadow>(),
			Probe<UiCustom>(),
			Probe<ScrollPosition>(),
			// Animated in place, every frame: an Insert would allocate.
			Probe<UiTransform>(),
		];
		_collectors = collectors.ToArray();

		// Query.Count() ignores the filter AND counts every archetype row, so it
		// can't answer "any changed row" — this stops at the first match.
		Func<bool> Probe<T>() where T : struct
		{
			var q = Add(new Query<Data<T>, Filter<Changed<T>>>());
			collectors.Add(into =>
			{
				foreach (var (e, _) in q)
					into.Add(e.Ref);
			});
			return () =>
			{
				foreach (var _ in q)
					return true;
				return false;
			};
		}
	}

	/// True as soon as one layout input has a changed row.
	public bool Any()
	{
		for (var i = 0; i < _probes.Length; i++)
			if (_probes[i]())
				return true;
		return false;
	}

	/// Every entity with a changed layout input.
	public void Collect(HashSet<ulong> into)
	{
		for (var i = 0; i < _collectors.Length; i++)
			_collectors[i](into);
	}

	/// Bit i = i-th probe non-empty. Diagnostics only — evaluates every probe.
	public int Mask()
	{
		var mask = 0;
		for (var i = 0; i < _probes.Length; i++)
			if (_probes[i]())
				mask |= 1 << i;
		return mask;
	}
}

// Layout element id derived from a TinyEcs entity.
//
// Keyed on the entity INDEX only (the low 32 bits of the EcsID). The index is
// unique among LIVE entities, so no two live elements ever collide on an id
// in a single frame.
//
// Generation (high 32 bits) is deliberately NOT mixed in: the id is only
// 32 bits, the entity index can exceed 2^20 (the world index space is shared
// with mobiles/items), so no injective pack fits and any hash that folds in the
// generation can map two DISTINCT live entities to the same id. Index-only is
// collision-free over the index values in use.
//
// Caveat: a recycled index (despawn → respawn) reuses its id, so the new
// element inherits the dead one's retained per-id state (scroll/hover).
// That is a cosmetic state-bleed, not a disappearance, and is the lesser evil
// versus duplicate-id crashes. Callers that must not bleed state should despawn
// only when no live element needs the freed index that same frame.
//
// Every element-id site MUST go through this so the forward id and the reverse
// ElementToEntity map agree.
internal static class UiElementId
{
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
	public static ElementId Of(ulong entityId)
		=> ElementId.HashNumber((uint)entityId);
}

/// Per-root record of the declarations the last walk handed the layout engine. A relayout
/// re-walks (ECS lookups + BuildDecl) only the roots holding a changed entity
/// and replays the rest: every root is re-declared every relayout (the engine
/// diffs them against its retained tree), but a clean root's declarations are identical to last time.
public sealed class LayoutCache
{
	internal enum OpKind : byte { Open, Text, Close }

	internal struct Op
	{
		public OpKind Kind;
		public ulong Entity;
		public bool Scroll;
		public ElementDeclaration Decl;
		public Tf.Style Style;
		public string? Text;
		public TextConfig TextConfig;
	}

	internal sealed class Root
	{
		public readonly List<Op> Ops = new();
		public uint Seen;
	}

	internal readonly Dictionary<ulong, Root> Roots = new();
	// Entity -> the root its last walk emitted it under. A dirty entity also
	// dirties that root: a despawned or re-parented node must leave the stream it
	// is still recorded in, or the engine would see its id twice.
	internal readonly Dictionary<ulong, ulong> RootOf = new();
	internal readonly HashSet<ulong> Dirty = new();
	internal readonly HashSet<ulong> DirtyRoots = new();
	internal readonly List<ulong> Prune = new();
	internal uint Pass;
	internal readonly List<ulong> RootIds = new();
	// What each Visibility was at the last look: it is written in place, without a mark.
	internal readonly Dictionary<ulong, Visibility> Visibilities = new();

	// Entity -> the style its last walk built, reused while its Node, its grid, its parent's display,
	// axis and sizing, and the scale are unchanged: a re-walked root hands the engine the same instances.
	internal readonly Dictionary<ulong, StyleEntry> Styles = new();

	internal struct StyleEntry
	{
		public Node Node;
		public GridSpec Grid;
		public Display ParentDisplay;
		public FlexDirection ParentDir;
		public ValType ParentW, ParentH;
		public bool ParentScrollsX, ParentScrollsY;
		public float Scale;
		public TaffySharp.Style Style;
		/// The one before, written anew for the next change: the engine still compares with <see cref="Style"/>.
		public TaffySharp.Style? Spare;
	}
}

/// A node's grid components: its tracks, and its place in a parent's.
internal record struct GridSpec(GridTemplate Template, GridPlacement? Place, GridPlacementNames? Names);

internal static class LayoutSystem
{
	/// UiSpace.Usable in the renderer is the same: what is painted must be what was laid out.
	public static float Usable(UiScale scale) => scale.Value is > 0.01f and < float.PositiveInfinity ? scale.Value : 0.01f;

	public static void Run(
		Res<UiSurface> surface,
		Res<UiScale> scale,
		ResMut<UiLayoutContext> ctx,
		Res<Time.Real> time,
		Res<UiPointer> pointer,
		Query<Data<Node>, Without<TinyEcs.Parent>> roots,
		UiLayoutQueries q,
		UiLayoutChanged changed,
		Query<Data<ScrollPosition>> scrollPositions,
		Local<HashSet<ulong>> liveScrollIds,
		Local<List<ulong>> scrollPruneBuffer,
		Query<Data<TinyEcs.Parent>> parents,
		Local<LayoutCache> cacheLocal,
		SystemProfiler profiler)
	{
		var cache = cacheLocal.Value;
		ref var c = ref ctx.Value;
		var s = Usable(scale.Value);

		// Relayout gate: the tree only needs
		// re-solving when a layout INPUT changed. `changed` carries one
		// Changed<T> query per input component; surface size / UiScale are host
		// resources (not components) so they get a stored-last compare.
		// Wheel/drag-scroll frames force a run so the engine consumes the delta;
		// scroll momentum keeps ScrollPosition changed (the writeback at the end
		// of this method marks it) until it settles, holding the gate open by
		// itself.
		// Skipping leaves the retained layout tree + LastCommands untouched —
		// InteractionSystem.PostLayout (hover/click) and RenderSystem.Publish
		// read those every frame regardless, so pointer picking stays live.
		var textVersion = c.Engine.Measurer.Version;
		FindShownAndHidden(q, cache.Visibilities, c.DirtyEntities);
		var cameras = surface.Value.Cameras;
		var surfaceDirty = c.LastSurfaceSize != surface.Value.LogicalSize || !System.Runtime.InteropServices.CollectionsMarshal.AsSpan(cameras).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(c.LastCameras)) || c.LastScale != s || c.LastTextVersion != textVersion;
		// Scroll frames only need the engine to run (every root can replay); ForceRelayout
		// (host escape hatch) and surface / scale re-walk every root.
		var rewalkAll = c.ForceRelayout || surfaceDirty;
		var force = c.ForceRelayout
			|| c.DirtyEntities.Count > 0
			|| c.ScrollDelta != Vector2.Zero
			|| (c.EnableDragScrolling && (pointer.Value.Down || pointer.Value.WasDown));

		var dirtyMask = 0;
		bool dirty;
		if (profiler.Enabled)
		{
			dirtyMask = changed.Mask()
				| (surfaceDirty ? 1 << UiLayoutChanged.SurfaceBit : 0)
				| (force ? 1 << UiLayoutChanged.ForceBit : 0);
			dirty = dirtyMask != 0;
		}
		else
		{
			dirty = force || surfaceDirty || changed.Any();
		}

		if (!dirty)
		{
			if (profiler.Enabled)
				profiler.LayoutSkipped++;
			return;
		}
		c.ForceRelayout = false;
		if (rewalkAll)
		{
			cache.Roots.Clear();
			cache.RootOf.Clear();
		}
		else
		{
			MarkDirtyRoots(cache, c.DirtyEntities, changed, parents);
		}
		c.DirtyEntities.Clear();
		c.LastSurfaceSize = surface.Value.LogicalSize;
		c.LastCameras.Clear();
		c.LastCameras.AddRange(cameras);
		c.LastScale = s;
		c.LastTextVersion = textVersion;
		if (profiler.Enabled)
			profiler.LayoutDirtyMask = dirtyMask;

		var engine = c.Engine;
		engine.LayoutDimensions = new Dimensions(surface.Value.LogicalSize.X * s, surface.Value.LogicalSize.Y * s);
		engine.UpdateScrollContainers(c.ScrollDelta * s);

		foreach (var (eid, sp) in scrollPositions)
		{
			var current = new Vector2(sp.Ref.OffsetX, sp.Ref.OffsetY);
			if (c.LastSyncedScroll.TryGetValue(eid.Ref, out var last) && last == current)
				continue;
			var elementId = UiElementId.Of(eid.Ref);
			engine.SetScrollPosition(elementId, current);
		}

		engine.BeginLayout();

		c.ElementToEntity.Clear();
		c.ScrollElementToEntity.Clear();
		c.TextElementToEntity.Clear();

		if (profiler.Enabled)
		{
			profiler.LayoutRoots = 0;
			profiler.LayoutNodes = 0;
			profiler.LayoutCulled = 0;
			profiler.LayoutBuildTicks = 0;
			profiler.LayoutConfigTicks = 0;
			profiler.LayoutReplayed = 0;
		}

		var walkStart = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

		var pass = ++cache.Pass;
		cache.RootIds.Clear();
		foreach (var (entityId, _) in roots)
			cache.RootIds.Add(entityId.Ref);
		foreach (var (entityId, _) in q.GhostRoots)
			cache.RootIds.Add(entityId.Ref);
		// The surface of all, then that of each camera.
		for (var at = -1; at < cameras.Count; at++)
		{
		var (camera, size) = at < 0 ? (0, surface.Value.LogicalSize) : (cameras[at].Camera, cameras[at].LogicalSize);
		if (at >= 0)
			engine.OpenSurface(camera, new Dimensions(size.X * s, size.Y * s));
		foreach (var rootId in cache.RootIds)
		{
			if (q.CameraOf(rootId) != camera)
				continue;
			if (profiler.Enabled)
				profiler.LayoutRoots++;
			if (cache.Roots.TryGetValue(rootId, out var rec) && !cache.DirtyRoots.Contains(rootId))
			{
				Replay(rec.Ops, c);
				rec.Seen = pass;
				if (profiler.Enabled)
					profiler.LayoutReplayed++;
				continue;
			}
			if (rec == null)
				cache.Roots[rootId] = rec = new LayoutCache.Root();
			else
				Forget(cache, rec, rootId);
			rec.Ops.Clear();
			rec.Seen = pass;
			EmitTree(rootId, in s_viewport, c, q, size, s, new Layer(), false, rec.Ops, cache, profiler);
			foreach (var op in rec.Ops)
				if (op.Kind == LayoutCache.OpKind.Open)
					cache.RootOf[op.Entity] = rootId;
		}
		if (at >= 0)
			engine.CloseElement();
		}
		cache.DirtyRoots.Clear();
		if (cache.Styles.Count > cache.RootOf.Count)
		{
			cache.Prune.Clear();
			foreach (var key in cache.Styles.Keys)
				if (!cache.RootOf.ContainsKey(key))
					cache.Prune.Add(key);
			foreach (var dead in cache.Prune)
				cache.Styles.Remove(dead);
		}

		cache.Prune.Clear();
		foreach (var (rootId, rec) in cache.Roots)
			if (rec.Seen != pass)
				cache.Prune.Add(rootId);
		foreach (var dead in cache.Prune)
		{
			Forget(cache, cache.Roots[dead], dead);
			cache.Roots.Remove(dead);
		}

		var solveStart = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

		var cmds = engine.EndLayout();

		if (profiler.Enabled)
		{
			var solveEnd = System.Diagnostics.Stopwatch.GetTimestamp();
			profiler.LayoutWalkTicks = solveStart - walkStart;
			profiler.LayoutSolveTicks = solveEnd - solveStart;
		}
		if (c.LastCommandsBuffer.Length < cmds.Length)
			c.LastCommandsBuffer = new RenderCommand[Math.Max(cmds.Length, c.LastCommandsBuffer.Length * 2)];
		cmds.CopyTo(c.LastCommandsBuffer);
		c.LastCommandsCount = cmds.Length;
		// Bumped only on a REAL relayout: PostLayout's ComputedNode writeback and
		// RenderSystem.Publish each remember the generation they last processed
		// and no-op on skipped frames.
		c.LayoutGeneration++;

		var live = liveScrollIds.Value;
		var prune = scrollPruneBuffer.Value;
		live.Clear();
		foreach (var (eid, sp) in scrollPositions)
		{
			live.Add(eid.Ref);
			var elementId = UiElementId.Of(eid.Ref).Id;
			var data = c.GetScrollContainerData(elementId);
			if (!data.Found)
				continue;
			if (sp.Ref.OffsetX != data.ScrollPosition.X || sp.Ref.OffsetY != data.ScrollPosition.Y)
			{
				sp.Ref.OffsetX = data.ScrollPosition.X;
				sp.Ref.OffsetY = data.ScrollPosition.Y;
				// In-place writes don't bump ticks — mark it so the gate stays
				// open while scroll momentum is still moving, and closes on the
				// frame the offset settles.
				scrollPositions.SetChanged<ScrollPosition>(eid.Ref);
			}
			c.LastSyncedScroll[eid.Ref] = new Vector2(data.ScrollPosition.X, data.ScrollPosition.Y);
		}

		// Purge LastSyncedScroll entries whose entity has been despawned (or had its
		// ScrollPosition removed). Without this the dict grows unbounded over a
		// session, and entity-id recycling could resurrect stale offsets.
		if (c.LastSyncedScroll.Count > live.Count)
		{
			prune.Clear();
			foreach (var key in c.LastSyncedScroll.Keys)
				if (!live.Contains(key))
					prune.Add(key);
			foreach (var dead in prune)
				c.LastSyncedScroll.Remove(dead);
		}
	}

	private static void FindShownAndHidden(UiLayoutQueries q, Dictionary<ulong, Visibility> known, HashSet<ulong> dirty)
	{
		var count = 0;
		foreach (var (entity, visibility) in q.Visibilities)
			Look(entity.Ref, visibility.Ref.Value);
		foreach (var (entity, visibility) in q.GhostVisibilities)
			Look(entity.Ref, visibility.Ref.Value);
		if (known.Count <= count)
			return;
		// Some are gone: those of a component that is removed are marked by its observer.
		known.Clear();
		foreach (var (entity, visibility) in q.Visibilities)
			known[entity.Ref] = visibility.Ref.Value;
		foreach (var (entity, visibility) in q.GhostVisibilities)
			known[entity.Ref] = visibility.Ref.Value;

		void Look(ulong entity, Visibility now)
		{
			count++;
			ref var was = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(known, entity, out _);
			if (was != now)
				dirty.Add(entity);
			was = now;
		}
	}

	private static void MarkDirtyRoots(LayoutCache cache, HashSet<ulong> structural, UiLayoutChanged changed, Query<Data<TinyEcs.Parent>> parents)
	{
		var dirty = cache.Dirty;
		dirty.Clear();
		foreach (var e in structural)
			dirty.Add(e);
		changed.Collect(dirty);
		foreach (var e in dirty)
		{
			var root = e;
			for (var i = 0; i < 256 && parents.TryGet(root, out var pd); i++)
			{
				var (_, p) = pd;
				root = p.Ref.Id;
			}
			cache.DirtyRoots.Add(root);
			if (cache.RootOf.TryGetValue(e, out var was))
				cache.DirtyRoots.Add(was);
		}
	}

	private static void Forget(LayoutCache cache, LayoutCache.Root rec, ulong rootId)
	{
		foreach (var op in rec.Ops)
			if (op.Kind == LayoutCache.OpKind.Open && cache.RootOf.TryGetValue(op.Entity, out var r) && r == rootId)
				cache.RootOf.Remove(op.Entity);
	}

	// The engine ids a text run by its index among the element's children; the text is
	// added before any child element, so it is always child 0.
	private static uint TextId(uint elementId) => ElementId.HashNumber(0, elementId).Id;

	private static void Replay(List<LayoutCache.Op> ops, UiLayoutContext c)
	{
		var ctx = c.Engine;
		LayoutCache.Op open = default;
		foreach (var op in ops)
		{
			switch (op.Kind)
			{
				case LayoutCache.OpKind.Open:
					ctx.OpenElement(op.Decl, op.Style);
					c.ElementToEntity[op.Decl.Id.Id] = op.Entity;
					if (op.Scroll)
						c.ScrollElementToEntity[op.Decl.Id.Id] = op.Entity;
					open = op;
					break;
				case LayoutCache.OpKind.Text:
					// A Text op always directly follows its element's Open.
					ctx.AddText(op.Text!, op.TextConfig);
					c.TextElementToEntity[TextId(open.Decl.Id.Id)] = open.Entity;
					break;
				default:
					ctx.CloseElement();
					break;
			}
		}
	}

	// A node with all below it, or what is below a ghost, as if it were in `parent`.
	private static void EmitTree(ulong entityId, in Node parent, UiLayoutContext c, UiLayoutQueries q, Vector2 surface, float scale, in Layer inheritedZ, bool isHidden, List<LayoutCache.Op> rec, LayoutCache cache, SystemProfiler profiler)
	{
		var isNode = q.Nodes.TryGet(entityId, out var nodeData);
		if (!isNode && !q.Ghosts.Contains(entityId))
			return;
		if (cache.Visibilities.Count > 0 && cache.Visibilities.TryGetValue(entityId, out var visibility) && visibility != Visibility.Inherited)
			isHidden = visibility == Visibility.Hidden;
		if (isNode)
		{
			var (_, nodePtr) = nodeData;
			EmitNode(entityId, in nodePtr.Ref, in parent, c, q, surface, scale, inheritedZ, isHidden, rec, cache, profiler);
		}
		else if (q.Children.TryGet(entityId, out var childrenData))
		{
			var (_, children) = childrenData;
			foreach (var childId in children.Ref)
				EmitTree(childId, in parent, c, q, surface, scale, inheritedZ, isHidden, rec, cache, profiler);
		}
	}

	private static void EmitNode(ulong entityId, in Node own, in Node parent, UiLayoutContext c, UiLayoutQueries q, Vector2 surface, float scale, in Layer inheritedZ, bool isHidden, List<LayoutCache.Op> rec, LayoutCache cache, SystemProfiler profiler)
	{
		var node = q.SizedByContent.Contains(entityId) ? own with { Width = Val.Auto, Height = Val.Auto } : own;
		InPx(ref node, surface);
		if (node.Display == Display.None)
		{
			if (profiler.Enabled)
				profiler.LayoutCulled++;
			return;
		}

		if (profiler.Enabled)
			profiler.LayoutNodes++;

		// Resolve the z once here so it can be both applied to this element and
		// threaded down to children. An element with no z of its own inherits
		// its ancestor's — so a window only needs to carry a single z on its
		// root and the whole subtree rides that layer (the engine sorts every
		// absolute element as an independent root by z, equal z keeping
		// DFS order). Backward-compatible: an element that sets its own z is
		// unchanged.
		var tBuild = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
		var resolvedZ = ResolveZ(entityId, q, inheritedZ);

		var decl = BuildDecl(entityId, in node, q, surface, scale, resolvedZ);
		decl.IsHidden = isHidden;
		var style = CachedStyle(cache, entityId, in node, GridOf(entityId, in node, in parent, q), in parent, scale);
		if (profiler.Enabled)
			profiler.LayoutBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tBuild;

		var ctx = c.Engine;
		var tConfig = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
		ctx.OpenElement(decl, style);
		if (profiler.Enabled)
			profiler.LayoutConfigTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tConfig;
		c.ElementToEntity[decl.Id.Id] = entityId;
		var scrolls = node.ScrollsX || node.ScrollsY;
		if (scrolls)
			c.ScrollElementToEntity[decl.Id.Id] = entityId;
		rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Open, Entity = entityId, Scroll = scrolls, Decl = decl, Style = style });

		if (q.Texts.TryGet(entityId, out var textData))
		{
			var (_, textPtr) = textData;
			var tcfg = TextConfig.Default;
			if (q.TextFonts.TryGet(entityId, out var fontData))
			{
				var (_, fontPtr) = fontData;
				tcfg.FontId = fontPtr.Ref.FontId;
				if (fontPtr.Ref.Size > 0)
					tcfg.FontSize = (ushort)MathF.Max(1, fontPtr.Ref.Size * scale);
			}
			if (q.TextColors.TryGet(entityId, out var colorData))
			{
				var (_, colorPtr) = colorData;
				tcfg.TextColor = colorPtr.Ref.Value;
			}
			if (q.TextWraps.TryGet(entityId, out var wrapData))
			{
				var (_, wrapPtr) = wrapData;
				tcfg.WrapMode = (TextWrapMode)wrapPtr.Ref.Kind;
				tcfg.Ellipsis = wrapPtr.Ref.Ellipsis;
			}
			if (q.TextSpacings.TryGet(entityId, out var spacingData))
			{
				var (_, spacingPtr) = spacingData;
				(tcfg.LineHeight, tcfg.LetterSpacing) = (spacingPtr.Ref.LineHeight * scale, spacingPtr.Ref.Letters * scale);
			}
			if (q.TextJustifies.TryGet(entityId, out var justifyData))
			{
				var (_, justifyPtr) = justifyData;
				tcfg.Alignment = justifyPtr.Ref.Value;
			}
			var text = textPtr.Ref.Value ?? string.Empty;
			ctx.AddText(text, tcfg);
			c.TextElementToEntity[TextId(decl.Id.Id)] = entityId;
			rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Text, Text = text, TextConfig = tcfg });
		}

		if (q.Children.TryGet(entityId, out var childrenData))
		{
			var (_, childrenPtr) = childrenData;
			ref var children = ref childrenPtr.Ref;
			foreach (var childId in children)
				EmitTree(childId, in node, c, q, surface, scale, resolvedZ, isHidden, rec, cache, profiler);
		}

		ctx.CloseElement();
		rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Close });
	}

	// The parts of the surface in Vw, Vh, VMin and VMax: every root is walked again when it changes.
	private static void InPx(ref Node n, Vector2 surface)
	{
		(n.Width, n.Height, n.MinWidth, n.MinHeight, n.MaxWidth, n.MaxHeight) = (n.Width.InPx(surface), n.Height.InPx(surface), n.MinWidth.InPx(surface), n.MinHeight.InPx(surface), n.MaxWidth.InPx(surface), n.MaxHeight.InPx(surface));
		(n.Left, n.Top, n.Right, n.Bottom) = (n.Left.InPx(surface), n.Top.InPx(surface), n.Right.InPx(surface), n.Bottom.InPx(surface));
		(n.Padding, n.Border, n.Margin) = (n.Padding.InPx(surface), n.Border.InPx(surface), n.Margin.InPx(surface));
		(n.Gap, n.RowGap, n.ColumnGap, n.FlexBasis) = (n.Gap.InPx(surface), n.RowGap?.InPx(surface), n.ColumnGap?.InPx(surface), n.FlexBasis.InPx(surface));
	}

	/// A place in the paint order: the window's global z, then the local z-orders from the outermost element down to
	/// the own one, 16 bits each, so a local z only orders what is inside the same ancestor with one.
	// shortcut: three levels of local z inside a window, a fourth follows its third, more bits when one needs it.
	private readonly record struct Layer(int Z, long Local = 0, int Level = 0);

	// Own z wins; absent z inherits the ancestor's (threaded down the walk).
	private static Layer ResolveZ(ulong entityId, UiLayoutQueries q, in Layer inherited)
	{
		if (q.GlobalZIndexes.TryGet(entityId, out var gz))
		{
			var (_, p) = gz;
			return new(p.Ref.Value);
		}
		if (inherited.Level < 3 && q.ZIndexes.TryGet(entityId, out var z))
		{
			var (_, p) = z;
			var own = (long)Math.Clamp(p.Ref.Value, short.MinValue, short.MaxValue) << (32 - 16 * inherited.Level);
			return new(inherited.Z, inherited.Local + own, inherited.Level + 1);
		}
		return inherited;
	}

	private static GridSpec GridOf(ulong entityId, in Node node, in Node parent, UiLayoutQueries q)
	{
		var g = default(GridSpec);
		if (node.Display == Display.Grid && q.GridTemplates.TryGet(entityId, out var template))
		{
			var (_, p) = template;
			g.Template = p.Ref;
		}
		if (parent.Display != Display.Grid)
			return g;
		if (q.GridPlacements.TryGet(entityId, out var place))
		{
			var (_, p) = place;
			g.Place = p.Ref;
		}
		if (q.GridNames.TryGet(entityId, out var names))
		{
			var (_, p) = names;
			g.Names = p.Ref;
		}
		return g;
	}

	private static TaffySharp.Style CachedStyle(LayoutCache cache, ulong entityId, in Node node, in GridSpec grid, in Node parent, float scale)
	{
		ref var e = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(cache.Styles, entityId, out var exists);
		if (exists && e.Scale == scale && e.ParentDisplay == parent.Display && e.ParentDir == parent.FlexDirection
			&& e.ParentW == parent.Width.Type && e.ParentH == parent.Height.Type && e.ParentScrollsX == parent.ScrollsX && e.ParentScrollsY == parent.ScrollsY && e.Node == node && e.Grid == grid)
			return e.Style;
		e = new LayoutCache.StyleEntry
		{
			Node = node,
			Grid = grid,
			ParentDisplay = parent.Display,
			ParentDir = parent.FlexDirection,
			ParentW = parent.Width.Type,
			ParentH = parent.Height.Type,
			ParentScrollsX = parent.ScrollsX,
			ParentScrollsY = parent.ScrollsY,
			Scale = scale,
			Style = NodeStyle(in node, in grid, in parent, scale, e.Spare),
			Spare = e.Style,
		};
		return e.Style;
	}

	private static readonly Tf.Style s_defaultStyle = new();

	// A root's parent: the viewport, a row sized by the surface (its children don't fill it).
	private static readonly Node s_viewport = Node.Default;

	/// The element's box as a Taffy style, scaled to layout pixels. The defaults are the ones the UI
	/// was built on: a Px size is exact unless the node flexes, a Grow along its parent's row or
	/// column takes an equal share of what is left (flex-grow from its min), across it fills the parent
	/// (stretch), nothing shrinks unless FlexShrink says so but a percent along its parent's row or column,
	/// padding and gap are whole pixels, and the border paints over the box instead of taking room in it
	/// unless BorderInLayout.
	/// Taffy's overflow is only set for a scrollbar in the layout: it also changes margin collapsing and
	/// automatic minimums, which the UI's lists were built without.
	/// <param name="reuse">Written anew instead of allocating one: nothing may read it any more.</param>
	internal static Tf.Style NodeStyle(in Node node, in GridSpec grid, in Node parent, float scale, Tf.Style? reuse = null)
	{
		var abs = node.PositionType == PositionType.Absolute;
		var flexParent = parent.Display == Display.Flex;
		var parentRow = parent.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse;
		var s = reuse ?? new();
		s.CopyFrom(s_defaultStyle);
		s.Display = node.Display switch { Display.Block => Tf.Display.Block, Display.Grid => Tf.Display.Grid, _ => Tf.Display.Flex };
		s.Position = abs ? Tf.Position.Absolute : Tf.Position.Relative;
		s.BoxSizing = node.BoxSizing == BoxSizing.ContentBox ? Tf.BoxSizing.ContentBox : Tf.BoxSizing.BorderBox;
		s.FlexDirection = node.FlexDirection switch
		{
			FlexDirection.Column => Tf.FlexDirection.Column,
			FlexDirection.RowReverse => Tf.FlexDirection.RowReverse,
			FlexDirection.ColumnReverse => Tf.FlexDirection.ColumnReverse,
			_ => Tf.FlexDirection.Row,
		};
		s.FlexWrap = node.FlexWrap switch { FlexWrap.Wrap => Tf.FlexWrap.Wrap, FlexWrap.WrapReverse => Tf.FlexWrap.WrapReverse, _ => Tf.FlexWrap.NoWrap };
		s.JustifyContent = node.JustifyContent switch
		{
			JustifyContent.Center => Tf.AlignContent.Center,
			JustifyContent.End => Tf.AlignContent.FlexEnd,
			JustifyContent.SpaceBetween => Tf.AlignContent.SpaceBetween,
			JustifyContent.SpaceAround => Tf.AlignContent.SpaceAround,
			JustifyContent.SpaceEvenly => Tf.AlignContent.SpaceEvenly,
			JustifyContent.LogicalStart => Tf.AlignContent.Start,
			JustifyContent.LogicalEnd => Tf.AlignContent.End,
			JustifyContent.Stretch => Tf.AlignContent.Stretch,
			_ => Tf.AlignContent.FlexStart,
		};
		s.AlignItems = Align(node.AlignItems);
		s.JustifySelf = AlignOwn(node.JustifySelf);
		s.Direction = node.Direction == UiDirection.Rtl ? Tf.Direction.Rtl : Tf.Direction.Ltr;
		s.Float = node.Float switch { Float.Left => Tf.Float.Left, Float.Right => Tf.Float.Right, _ => Tf.Float.None };
		s.Clear = node.Clear switch { Clear.Left => Tf.Clear.Left, Clear.Right => Tf.Clear.Right, Clear.Both => Tf.Clear.Both, _ => Tf.Clear.None };
		s.Padding = Whole(node.Padding, scale);
		s.Margin = new(Margin(node.Margin.Left, scale), Margin(node.Margin.Right, scale), Margin(node.Margin.Top, scale), Margin(node.Margin.Bottom, scale));
		s.Gap = new(Whole(node.ColumnGap ?? node.Gap, scale), Whole(node.RowGap ?? node.Gap, scale));
		s.FlexShrink = node.FlexShrink ?? (!abs && flexParent && (parentRow ? node.Width : node.Height).Type == ValType.Percent ? 1 : 0);
		if (node.AlignContent is { } content)
			s.AlignContent = content switch
			{
				AlignContent.Center => Tf.AlignContent.Center,
				AlignContent.End => Tf.AlignContent.FlexEnd,
				AlignContent.Stretch => Tf.AlignContent.Stretch,
				AlignContent.SpaceBetween => Tf.AlignContent.SpaceBetween,
				AlignContent.SpaceAround => Tf.AlignContent.SpaceAround,
				AlignContent.SpaceEvenly => Tf.AlignContent.SpaceEvenly,
				AlignContent.LogicalStart => Tf.AlignContent.Start,
				AlignContent.LogicalEnd => Tf.AlignContent.End,
				_ => Tf.AlignContent.FlexStart,
			};
		if (node.JustifyItems is { } items)
			s.JustifyItems = Align(items);
		if (node.AspectRatio > 0)
			s.AspectRatio = node.AspectRatio;
		if (abs)
		{
			// Neither side set: the parent's top-left edge, not the flow position.
			var (l, r, t, b) = (Edge(node.Left, scale), Edge(node.Right, scale), Edge(node.Top, scale), Edge(node.Bottom, scale));
			var zero = Tf.LengthPercentageAuto.Length(0);
			s.Inset = new(l.IsAuto() && r.IsAuto() ? zero : l, r, t.IsAuto() && b.IsAuto() ? zero : t, b);
		}
		else if (node.RelativeInsets)
		{
			s.Inset = new(Edge(node.Left, scale), Edge(node.Right, scale), Edge(node.Top, scale), Edge(node.Bottom, scale));
		}
		if (node.BorderInLayout)
			s.Border = Whole(node.Border, scale);
		if (node.ScrollbarWidth > 0)
		{
			s.Overflow = new(node.ScrollsX ? Tf.Overflow.Scroll : Tf.Overflow.Visible, node.ScrollsY ? Tf.Overflow.Scroll : Tf.Overflow.Visible);
			s.ScrollbarWidth = node.ScrollbarWidth * scale;
		}

		var exact = node.FlexGrow == null && node.FlexShrink == null;
		Axis(s, true, node.Width, node.MinWidth, node.MaxWidth, parent.Width, abs || !flexParent, parentRow, exact, scale);
		Axis(s, false, node.Height, node.MinHeight, node.MaxHeight, parent.Height, abs || !flexParent, parentRow, exact, scale);
		// CSS's automatic minimum, in a scroll box only: what doesn't fit scrolls, it isn't squeezed over its neighbour.
		if (!abs && flexParent && node.FlexShrink > 0 && node.FlexBasis.Type is not (ValType.Px or ValType.Percent))
		{
			if (parentRow && parent.ScrollsX && !node.ScrollsX && node.MinWidth.Type == ValType.Auto && node.Width.Type == ValType.Auto)
				s.MinSize = new(Tf.LengthPercentageAuto.Auto, s.MinSize.Height);
			else if (!parentRow && parent.ScrollsY && !node.ScrollsY && node.MinHeight.Type == ValType.Auto && node.Height.Type == ValType.Auto)
				s.MinSize = new(s.MinSize.Width, Tf.LengthPercentageAuto.Auto);
		}
		if (node.FlexGrow is { } grow)
			s.FlexGrow = grow;
		if (node.FlexBasis.Type is ValType.Px or ValType.Percent)
			s.FlexBasis = Edge(node.FlexBasis, scale);
		if (AlignOwn(node.AlignSelf) is { } own)
			s.AlignSelf = own;
		GridStyle.Apply(s, in grid, scale);
		return s;

		static void Axis(Tf.Style s, bool x, in Val val, in Val min, in Val max, in Val parentSize, bool free, bool parentRow, bool exact, float scale)
		{
			var minD = min.Type is ValType.Px or ValType.Percent ? Edge(min, scale) : Tf.LengthPercentageAuto.Length(0);
			// A max of 0 or less is none.
			var maxD = max.Value > 0 ? Edge(max, scale) : Tf.LengthPercentageAuto.Auto;
			Tf.Dimension size;
			switch (val.Type)
			{
				case ValType.Px when exact:
					size = Tf.Dimension.Length(val.Value * scale);
					minD = maxD = Tf.LengthPercentageAuto.Length(val.Value * scale);
					break;
				case ValType.Px or ValType.Percent:
					size = Edge(val, scale);
					break;
				case ValType.Grow when free:
					size = Tf.Dimension.Auto;
					break;
				case ValType.Grow when parentRow == x:
					s.FlexBasis = minD;
					s.FlexGrow = 1;
					size = Tf.Dimension.Auto;
					break;
				case ValType.Grow:
					// A capped stretch sits at the start: 100% (capped) of a parent that has a size.
					if (!maxD.IsAuto() && parentSize.Type != ValType.Auto)
					{
						size = Tf.Dimension.Percent(1);
					}
					else
					{
						s.AlignSelf = Tf.AlignItems.Stretch;
						size = Tf.Dimension.Auto;
					}
					break;
				default:
					size = Tf.Dimension.Auto;
					break;
			}
			if (x)
			{
				s.Size = new(size, s.Size.Height);
				s.MinSize = new(minD, s.MinSize.Height);
				s.MaxSize = new(maxD, s.MaxSize.Height);
			}
			else
			{
				s.Size = new(s.Size.Width, size);
				s.MinSize = new(s.MinSize.Width, minD);
				s.MaxSize = new(s.MaxSize.Width, maxD);
			}
		}
	}

	private static Tf.AlignItems Align(AlignItems a) => a switch
	{
		AlignItems.Center => Tf.AlignItems.Center,
		AlignItems.End => Tf.AlignItems.FlexEnd,
		AlignItems.Stretch => Tf.AlignItems.Stretch,
		AlignItems.Baseline => Tf.AlignItems.Baseline,
		AlignItems.LogicalStart => Tf.AlignItems.Start,
		AlignItems.LogicalEnd => Tf.AlignItems.End,
		_ => Tf.AlignItems.FlexStart,
	};

	private static Tf.AlignItems? AlignOwn(AlignSelf a) => a == AlignSelf.Auto ? null : Align((AlignItems)(a - 1));

	private static Tf.LengthPercentageAuto Edge(in Val v, float scale) => v.Type switch
	{
		ValType.Px => Tf.LengthPercentageAuto.Length(v.Value * scale),
		ValType.Percent => Tf.LengthPercentageAuto.Percent(v.Value * 0.01f),
		_ => Tf.LengthPercentageAuto.Auto,
	};

	// The zeroed Node has Auto margins: they are 0, Grow is CSS's auto.
	private static Tf.LengthPercentageAuto Margin(in Val v, float scale)
		=> v.Type == ValType.Auto ? Tf.LengthPercentageAuto.Length(0) : Edge(v, scale);

	// Whole layout pixels, as the UI has always had padding and gaps. Auto and Grow are 0.
	// shortcut: px padding / gap truncate, drop the truncation once no layout relies on it.
	private static Tf.LengthPercentage Whole(in Val v, float scale)
		=> v.Type == ValType.Percent ? Tf.LengthPercentage.Percent(v.Value * 0.01f) : Tf.LengthPercentage.Length(MathF.Floor(MathF.Max(0, v.Value * scale)));

	private static Tf.Rect<Tf.LengthPercentage> Whole(in UiRect r, float scale)
		=> new(Whole(r.Left, scale), Whole(r.Right, scale), Whole(r.Top, scale), Whole(r.Bottom, scale));

	private static ElementDeclaration BuildDecl(ulong entityId, in Node node, UiLayoutQueries q, Vector2 surface, float scale, in Layer resolvedZ)
	{
		var decl = new ElementDeclaration
		{
			Id = UiElementId.Of(entityId),
			// The box is the style's (NodeStyle); the declaration only paints.
			Layout = new LayoutConfig { ClipContent = node.Clips },
			ClipMargin = node.OverflowClipMargin.WithMargin(node.OverflowClipMargin.Margin * scale),
		};

		if (node.ScrollsX || node.ScrollsY)
		{
			var scroll = new ScrollConfig(node.ScrollsX, node.ScrollsY);
			if (q.ScrollPositions.TryGet(entityId, out var start))
			{
				var (_, at) = start;
				scroll.Start = new Vector2(at.Ref.OffsetX, at.Ref.OffsetY);
			}
			decl.Scroll = scroll;
		}

		if (q.Backgrounds.TryGet(entityId, out var bg))
		{
			var (_, p) = bg;
			decl.BackgroundColor = p.Ref.Value;
		}

		if (q.Gradients.TryGet(entityId, out var gradient))
		{
			var (_, p) = gradient;
			decl.Gradients = p.Ref.Value;
		}

		if (q.BorderRadii.TryGet(entityId, out var br))
		{
			var (_, p) = br;
			decl.CornerRadius = LayoutMap.ToCornerRadius(p.Ref, scale);
		}

		if (q.BorderColors.TryGet(entityId, out var bc))
		{
			var (_, p) = bc;
			decl.Border = new BorderConfig
			{
				Color = p.Ref.Value,
				Width = LayoutMap.ToBorderWidth(node.Border, scale),
			};
		}

		if (q.BorderGradients.TryGet(entityId, out var bdg))
		{
			var (_, p) = bdg;
			decl.BorderGradients = p.Ref.Value;
			decl.Border ??= new BorderConfig { Width = LayoutMap.ToBorderWidth(node.Border, scale) };
		}

		if (q.Outlines.TryGet(entityId, out var ol))
		{
			var (_, p) = ol;
			decl.Outline = new OutlineConfig { Color = p.Ref.Color, Width = p.Ref.Width * scale, Offset = p.Ref.Offset * scale };
		}

		if (q.Transforms.TryGet(entityId, out var tr))
		{
			var (_, p) = tr;
			decl.Transform = p.Ref.InUnits(surface, scale);
		}

		if (q.Shadows.TryGet(entityId, out var sh))
		{
			var (_, p) = sh;
			decl.Shadow = new ShadowConfig
			{
				Color = p.Ref.Color,
				OffsetX = p.Ref.OffsetX * scale,
				OffsetY = p.Ref.OffsetY * scale,
				BlurRadius = p.Ref.BlurRadius * scale,
				SpreadRadius = p.Ref.SpreadRadius * scale,
			};
			(decl.MoreShadows, decl.ShadowScale) = (p.Ref.More, scale);
		}

		if (q.Backdrops.TryGet(entityId, out var bd))
		{
			var (_, p) = bd;
			decl.BackdropBlur = p.Ref.Radius * scale;
		}

		if (q.Images.TryGet(entityId, out var img))
		{
			var (_, p) = img;
			decl.Image = new ImageConfig
			{
				ImageData = p.Ref.ImageData,
				// SourceDimensions is the texture's native pixel size — unaffected by scale.
				SourceDimensions = new Dimensions(p.Ref.SourceSize.X, p.Ref.SourceSize.Y),
				Tint = p.Ref.Tint,
			};
		}

		if (q.Customs.TryGet(entityId, out var cu))
		{
			var (_, p) = cu;
			decl.Custom = CustomConfig.Create(p.Ref.Data);
		}

		if (node.PositionType == PositionType.Absolute)
		{
			// Placed by the style's insets; the declaration carries its paint layer and clip.
			// resolvedZ is the element's own z, or its ancestor's when it carries none, so
			// children ride their window's root layer. Non-absolute elements ignore z.
			decl.Floating = new FloatingConfig
			{
				AttachTo = FloatingAttachTo.Parent,
				ZIndex = (short)Math.Clamp(resolvedZ.Z, short.MinValue, short.MaxValue),
				Local = resolvedZ.Local,
				ClipTo = q.ClipToParents.Contains(entityId) ? FloatingClipTo.AttachedParent : FloatingClipTo.None,
			};
		}
		else if (node.Sticky)
			decl.Sticky = new(node.Left.Type == ValType.Px ? node.Left.Value * scale : float.NaN, node.Top.Type == ValType.Px ? node.Top.Value * scale : float.NaN);

		return decl;
	}
}
