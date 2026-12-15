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
	public readonly Query<Data<ComputedNode>> Computed;
	public readonly Query<Data<UiCustom>> Customs;
	public readonly Query<Empty, Filter<With<ClipToParent>>> ClipToParents;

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
		Computed        = Add(new Query<Data<ComputedNode>>());
		Customs         = Add(new Query<Data<UiCustom>>());
		ClipToParents   = Add(new Query<Empty, Filter<With<ClipToParent>>>());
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
/// <see cref="UiClayContext.DirtyEntities"/> so only its root is re-walked.
public sealed class UiLayoutChanged : CompositeSystemParam
{
	// Bit index in SystemProfiler.LayoutDirtyMask of the surface-size/UiScale
	// compare and of the ForceRelayout escape hatch. Bits 0..13 are the probes
	// below, in construction order.
	public const int SurfaceBit = 14;
	public const int ForceBit = 15;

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

// Clay element id derived from a TinyEcs entity.
//
// Keyed on the entity INDEX only (the low 32 bits of the EcsID). The index is
// unique among LIVE entities, so no two live elements ever collide on a Clay id
// in a single frame — which is exactly what Clay's duplicate-id check enforces.
//
// Generation (high 32 bits) is deliberately NOT mixed in: the Clay id is only
// 32 bits, the entity index can exceed 2^20 (the world index space is shared
// with mobiles/items), so no injective pack fits and any hash that folds in the
// generation can map two DISTINCT live entities to the same id → Clay throws
// "Duplicate element ID". Index-only is collision-free over the index values in
// use, matching the long-standing behaviour.
//
// Caveat: a recycled index (despawn → respawn) reuses its Clay id, so the new
// element inherits the dead one's retained per-id Clay state (scroll/hover).
// That is a cosmetic state-bleed, not a disappearance, and is the lesser evil
// versus duplicate-id crashes. Callers that must not bleed state should despawn
// only when no live element needs the freed index that same frame.
//
// Every Clay-id site MUST go through this so the forward id and the reverse
// ClayToEntity map agree.
internal static class UiClayId
{
	[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
	public static ElementId Of(ulong entityId)
		=> ElementId.HashNumber((uint)entityId);
}

/// Per-root record of the declarations the last walk handed Clay. A relayout
/// re-walks (ECS lookups + BuildDecl) only the roots holding a changed entity
/// and replays the rest: Clay is immediate-mode, so every root is re-declared
/// every relayout, but a clean root's declarations are identical to last time.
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
	// is still recorded in, or Clay would see its id twice.
	internal readonly Dictionary<ulong, ulong> RootOf = new();
	internal readonly HashSet<ulong> Dirty = new();
	internal readonly HashSet<ulong> DirtyRoots = new();
	internal readonly List<ulong> Prune = new();
	internal uint Pass;

	// Entity -> the style its last walk built, reused while its Node, its parent's axis and
	// sizing, and the scale are unchanged: a re-walked root hands the engine the same instances.
	internal readonly Dictionary<ulong, StyleEntry> Styles = new();

	internal struct StyleEntry
	{
		public Node Node;
		public FlexDirection ParentDir;
		public ValType ParentW, ParentH;
		public float Scale;
		public TaffySharp.Style Style;
	}
}

internal static class LayoutSystem
{

	public static void Run(
		Res<UiSurface> surface,
		Res<UiScale> scale,
		ResMut<UiClayContext> ctx,
		Res<Time> time,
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
		var s = MathF.Max(0.01f, scale.Value.Value);

		// Relayout gate: Clay is immediate-mode, but the tree only needs
		// re-solving when a layout INPUT changed. `changed` carries one
		// Changed<T> query per input component; surface size / UiScale are host
		// resources (not components) so they get a stored-last compare.
		// Wheel/drag-scroll frames force a run so Clay consumes the delta;
		// scroll momentum keeps ScrollPosition changed (the writeback at the end
		// of this method marks it) until it settles, holding the gate open by
		// itself.
		// Skipping leaves the retained Clay tree + LastCommands untouched —
		// InteractionSystem.PostLayout (hover/click) and RenderSystem.Publish
		// read those every frame regardless, so pointer picking stays live.
		var surfaceDirty = c.LastSurfaceSize != surface.Value.LogicalSize || c.LastScale != s;
		// Scroll frames only need Clay to run (every root can replay); ForceRelayout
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
		c.LastScale = s;
		if (profiler.Enabled)
			profiler.LayoutDirtyMask = dirtyMask;

		var engine = c.Engine;
		engine.LayoutDimensions = new Dimensions(surface.Value.LogicalSize.X * s, surface.Value.LogicalSize.Y * s);
		engine.UpdateScrollContainers(c.ScrollDelta);

		foreach (var (eid, sp) in scrollPositions)
		{
			var current = new Vector2(sp.Ref.OffsetX, sp.Ref.OffsetY);
			if (c.LastSyncedScroll.TryGetValue(eid.Ref, out var last) && last == current)
				continue;
			var clayId = UiClayId.Of(eid.Ref);
			engine.SetScrollPosition(clayId, current);
		}

		engine.BeginLayout();

		c.ClayToEntity.Clear();
		c.ScrollClayToEntity.Clear();
		c.TextClayToEntity.Clear();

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
		foreach (var (entityId, node) in roots)
		{
			var rootId = entityId.Ref;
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
			EmitNode(rootId, in node.Ref, in s_viewport, c, q, s, inheritedZ: 0, rec.Ops, cache, profiler);
			foreach (var op in rec.Ops)
				if (op.Kind == LayoutCache.OpKind.Open)
					cache.RootOf[op.Entity] = rootId;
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
			var clayId = UiClayId.Of(eid.Ref).Id;
			var data = c.GetScrollContainerData(clayId);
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

	// Clay ids a text run by its index among the element's children; the text is
	// added before any child element, so it is always child 0.
	private static uint TextId(uint elementId) => ElementId.HashNumber(0, elementId).Id;

	private static void Replay(List<LayoutCache.Op> ops, UiClayContext c)
	{
		var ctx = c.Engine;
		LayoutCache.Op open = default;
		foreach (var op in ops)
		{
			switch (op.Kind)
			{
				case LayoutCache.OpKind.Open:
					ctx.OpenElement(op.Decl, op.Style);
					c.ClayToEntity[op.Decl.Id.Id] = op.Entity;
					if (op.Scroll)
						c.ScrollClayToEntity[op.Decl.Id.Id] = op.Entity;
					open = op;
					break;
				case LayoutCache.OpKind.Text:
					// A Text op always directly follows its element's Open.
					ctx.AddText(op.Text!, op.TextConfig);
					c.TextClayToEntity[TextId(open.Decl.Id.Id)] = open.Entity;
					break;
				default:
					ctx.CloseElement();
					break;
			}
		}
	}

	private static void EmitNode(ulong entityId, in Node node, in Node parent, UiClayContext c, UiLayoutQueries q, float scale, int inheritedZ, List<LayoutCache.Op> rec, LayoutCache cache, SystemProfiler profiler)
	{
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
		// root and the whole subtree rides that layer (Clay sorts every
		// absolute element as an independent float root by z, equal z keeping
		// DFS order). Backward-compatible: an element that sets its own z is
		// unchanged.
		var tBuild = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
		int resolvedZ = ResolveZ(entityId, q, inheritedZ);

		var decl = BuildDecl(entityId, in node, q, scale, resolvedZ);
		var style = CachedStyle(cache, entityId, in node, in parent, scale);
		if (profiler.Enabled)
			profiler.LayoutBuildTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tBuild;

		var ctx = c.Engine;
		var tConfig = profiler.Enabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
		ctx.OpenElement(decl, style);
		if (profiler.Enabled)
			profiler.LayoutConfigTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tConfig;
		c.ClayToEntity[decl.Id.Id] = entityId;
		if (node.Overflow == Overflow.Scroll)
			c.ScrollClayToEntity[decl.Id.Id] = entityId;
		rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Open, Entity = entityId, Scroll = node.Overflow == Overflow.Scroll, Decl = decl, Style = style });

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
			}
			// Pass the string directly (not .AsSpan()): Clay's string overload
			// stores the reference instead of copying the span into a fresh
			// string every frame (immediate-mode runs this per text node/frame).
			var text = textPtr.Ref.Value ?? string.Empty;
			ctx.AddText(text, tcfg);
			c.TextClayToEntity[TextId(decl.Id.Id)] = entityId;
			rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Text, Text = text, TextConfig = tcfg });
		}

		if (q.Children.TryGet(entityId, out var childrenData))
		{
			var (_, childrenPtr) = childrenData;
			ref var children = ref childrenPtr.Ref;
			foreach (var childId in children)
			{
				if (!q.Nodes.TryGet(childId, out var childNodeData))
					continue;
				var (_, childNodePtr) = childNodeData;
				EmitNode(childId, in childNodePtr.Ref, in node, c, q, scale, resolvedZ, rec, cache, profiler);
			}
		}

		ctx.CloseElement();
		rec.Add(new LayoutCache.Op { Kind = LayoutCache.OpKind.Close });
	}

	// Own z wins; absent z inherits the ancestor's (threaded down the walk).
	private static int ResolveZ(ulong entityId, UiLayoutQueries q, int inheritedZ)
	{
		if (q.GlobalZIndexes.TryGet(entityId, out var gz))
		{
			var (_, p) = gz;
			return p.Ref.Value;
		}
		if (q.ZIndexes.TryGet(entityId, out var z))
		{
			var (_, p) = z;
			return p.Ref.Value;
		}
		return inheritedZ;
	}

	private static TaffySharp.Style CachedStyle(LayoutCache cache, ulong entityId, in Node node, in Node parent, float scale)
	{
		ref var e = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(cache.Styles, entityId, out var exists);
		if (exists && e.Scale == scale && e.ParentDir == parent.FlexDirection && e.ParentW == parent.Width.Type
			&& e.ParentH == parent.Height.Type && SameNode(in e.Node, in node))
			return e.Style;
		e = new LayoutCache.StyleEntry
		{
			Node = node,
			ParentDir = parent.FlexDirection,
			ParentW = parent.Width.Type,
			ParentH = parent.Height.Type,
			Scale = scale,
			Style = NodeStyle(in node, in parent, scale),
		};
		return e.Style;
	}

	private static bool SameNode(in Node a, in Node b)
		=> a.Display == b.Display && a.PositionType == b.PositionType && a.Overflow == b.Overflow
			&& a.FlexDirection == b.FlexDirection && a.JustifyContent == b.JustifyContent && a.AlignItems == b.AlignItems
			&& a.Width == b.Width && a.Height == b.Height && a.MinWidth == b.MinWidth && a.MinHeight == b.MinHeight
			&& a.MaxWidth == b.MaxWidth && a.MaxHeight == b.MaxHeight
			&& a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom
			&& SameRect(a.Padding, b.Padding) && a.Gap == b.Gap;

	private static bool SameRect(in UiRect a, in UiRect b)
		=> a.Left == b.Left && a.Right == b.Right && a.Top == b.Top && a.Bottom == b.Bottom;

	// A root's parent: the viewport, a row sized by the surface (its children don't fill it).
	private static readonly Node s_viewport = Node.Default;

	/// The element's box as a Taffy style, scaled to layout pixels. The rules are the ones the UI
	/// was built on (Clay's): a Px size is exact, a Grow along its parent's row or column takes an
	/// equal share of what is left (flex-grow from its min), across it fills the parent (stretch),
	/// min/max are Px only and apply to Auto and Grow sizes, nothing shrinks, padding and gap are
	/// whole pixels, and the border paints over the box instead of taking room in it. A percent
	/// is TaffyLayout's (of what the gaps and the fixed siblings leave, along the parent's axis).
	internal static Tf.Style NodeStyle(in Node node, in Node parent, float scale)
	{
		var abs = node.PositionType == PositionType.Absolute;
		var parentRow = parent.FlexDirection == FlexDirection.Row;
		var s = new Tf.Style
		{
			Display = Tf.Display.Flex,
			Position = abs ? Tf.Position.Absolute : Tf.Position.Relative,
			FlexDirection = node.FlexDirection == FlexDirection.Column ? Tf.FlexDirection.Column : Tf.FlexDirection.Row,
			JustifyContent = node.JustifyContent switch
			{
				JustifyContent.Center => Tf.AlignContent.Center,
				JustifyContent.End => Tf.AlignContent.FlexEnd,
				_ => Tf.AlignContent.FlexStart,
			},
			AlignItems = node.AlignItems switch
			{
				AlignItems.Center => Tf.AlignItems.Center,
				AlignItems.End => Tf.AlignItems.FlexEnd,
				_ => Tf.AlignItems.FlexStart,
			},
			Padding = new(Whole(node.Padding.Left, scale), Whole(node.Padding.Right, scale), Whole(node.Padding.Top, scale), Whole(node.Padding.Bottom, scale)),
			Gap = node.Gap.Type == ValType.Px
				? new(Whole(node.Gap, scale), Whole(node.Gap, scale))
				: new(Tf.LengthPercentage.Zero, Tf.LengthPercentage.Zero),
			FlexShrink = 0,
		};
		if (abs)
		{
			// Left wins over Right, Top over Bottom; neither: the parent's top-left edge.
			var zero = Tf.LengthPercentageAuto.Length(0);
			var auto = Tf.LengthPercentageAuto.Auto;
			var left = node.Left.Type == ValType.Px;
			var top = node.Top.Type == ValType.Px;
			var right = !left && node.Right.Type == ValType.Px;
			var bottom = !top && node.Bottom.Type == ValType.Px;
			s.Inset = new(
				left ? Tf.LengthPercentageAuto.Length(node.Left.Value * scale) : right ? auto : zero,
				right ? Tf.LengthPercentageAuto.Length(node.Right.Value * scale) : auto,
				top ? Tf.LengthPercentageAuto.Length(node.Top.Value * scale) : bottom ? auto : zero,
				bottom ? Tf.LengthPercentageAuto.Length(node.Bottom.Value * scale) : auto);
		}

		Axis(s, true, node.Width, node.MinWidth, node.MaxWidth, parent.Width, abs, parentRow, scale);
		Axis(s, false, node.Height, node.MinHeight, node.MaxHeight, parent.Height, abs, parentRow, scale);
		return s;

		static void Axis(Tf.Style s, bool x, in Val val, in Val min, in Val max, in Val parentSize, bool abs, bool parentRow, float scale)
		{
			var minD = min.Type == ValType.Px ? Tf.LengthPercentageAuto.Length(min.Value * scale) : Tf.LengthPercentageAuto.Length(0);
			// A max of 0 or less is none.
			var maxD = max.Type == ValType.Px && max.Value > 0 ? Tf.LengthPercentageAuto.Length(max.Value * scale) : Tf.LengthPercentageAuto.Auto;
			Tf.Dimension size;
			switch (val.Type)
			{
				case ValType.Px:
					// Exactly its size.
					size = Tf.Dimension.Length(val.Value * scale);
					minD = maxD = Tf.LengthPercentageAuto.Length(val.Value * scale);
					break;
				case ValType.Percent:
					size = Tf.Dimension.Percent(val.Value * 0.01f);
					minD = Tf.LengthPercentageAuto.Length(0);
					maxD = Tf.LengthPercentageAuto.Auto;
					break;
				case ValType.Grow when abs:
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

	// Whole layout pixels, as the UI has always had padding and gaps.
	private static Tf.LengthPercentage Whole(in Val v, float scale)
		=> Tf.LengthPercentage.Length(MathF.Floor(MathF.Max(0, v.Value * scale)));

	private static ElementDeclaration BuildDecl(ulong entityId, in Node node, UiLayoutQueries q, float scale, int resolvedZ)
	{
		var decl = new ElementDeclaration
		{
			Id = UiClayId.Of(entityId),
			// The box is the style's (NodeStyle); the declaration only paints.
			Layout = new LayoutConfig { ClipContent = node.Overflow == Overflow.Clip || node.Overflow == Overflow.Scroll },
		};

		if (node.Overflow == Overflow.Scroll)
			decl.Scroll = ScrollConfig.VerticalScroll;

		if (q.Backgrounds.TryGet(entityId, out var bg))
		{
			var (_, p) = bg;
			decl.BackgroundColor = p.Ref.Value;
		}

		if (q.BorderRadii.TryGet(entityId, out var br))
		{
			var (_, p) = br;
			decl.CornerRadius = ClayMap.ToCornerRadius(p.Ref, scale);
		}

		if (q.BorderColors.TryGet(entityId, out var bc))
		{
			var (_, p) = bc;
			decl.Border = new BorderConfig
			{
				Color = p.Ref.Value,
				Width = ClayMap.ToBorderWidth(node.Border, scale),
			};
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
				ZIndex = (short)Math.Clamp(resolvedZ, short.MinValue, short.MaxValue),
				ClipTo = q.ClipToParents.Contains(entityId) ? FloatingClipTo.AttachedParent : FloatingClipTo.None,
			};
		}

		return decl;
	}
}
