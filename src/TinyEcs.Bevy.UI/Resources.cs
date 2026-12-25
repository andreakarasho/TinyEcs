using System.Numerics;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI;

public sealed class UiScale { public float Value = 1f; }

/// <summary>The ITextMeasurer the layout pass was initialized with — exposed
/// so widgets (e.g. the text editor's caret math) measure with the same metrics the layout
/// measured the glyphs with.</summary>
public sealed class UiTextMeasure { public ITextMeasurer Measurer = null!; }

public sealed class UiSurface
{
	public Vector2 LogicalSize = new(1280, 720);
	public Vector2 PhysicalSize = new(1280, 720);

	/// <summary>The surfaces of the cameras that a <see cref="UiTargetCamera"/> may name, each once, the topmost last. Host-fed before the layout;
	/// <c>UiRenderPlugin</c> does it.</summary>
	public readonly List<UiCameraSurface> Cameras = [];

	/// <summary>The surface of a camera; that of the others for 0, and for a camera that has none.</summary>
	public UiCameraSurface Of(ulong camera)
	{
		foreach (var surface in Cameras)
			if (surface.Camera == camera)
				return surface;
		return new(0, LogicalSize, PhysicalSize);
	}
}

/// <summary>What the UI of one camera is laid out in.</summary>
/// <param name="Camera">Its entity.</param>
/// <param name="LogicalSize">As <see cref="UiSurface.LogicalSize"/>.</param>
/// <param name="PhysicalSize">As <see cref="UiSurface.PhysicalSize"/>.</param>
/// <param name="Window">The window it is in; 0 for none, where no pointer is.</param>
/// <param name="Position">Its top left in that window, in the pixels of <see cref="TinyEcs.Bevy.Input.MouseInput.Position"/>.</param>
/// <param name="MouseSize">Its size in those.</param>
public readonly record struct UiCameraSurface(ulong Camera, Vector2 LogicalSize, Vector2 PhysicalSize = default, ulong Window = 0, Vector2 Position = default, Vector2 MouseSize = default);

public sealed class UiPointer
{
	public Vector2 Position;
	public bool Down;
	public bool WasDown;
	// Right button, mirrored from the left: the host's own right-click gestures
	// (window close, worldmap menu) run over the RAW mouse in WindowDragPlugin /
	// UiPick, so the pointer resource stays left-only for layout interaction — but
	// the interaction system needs the right edge to synthesize UiRightClick for the
	// mod context-menu bridge (see InteractionSystem.PostLayout).
	public bool RightDown;
	public bool RightWasDown;
	// Previous-frame cursor position, latched by InteractionSystem. Powers UiMove
	// delta. Not host-fed.
	public Vector2 LastPosition;
}

public sealed class UiRenderCommands
{
	public RenderCommand[] Buffer = Array.Empty<RenderCommand>();
	public int Count;

	public ReadOnlySpan<RenderCommand> Span => Buffer.AsSpan(0, Count);
}

public sealed class UiLayoutContext
{
	internal TaffyLayout Engine = null!;
	// Reusable buffer for the most recent frame's render commands. LayoutSystem
	// copies the engine's span into this and bumps Count; consumers read via the
	// LastCommands span getter. No per-frame allocation.
	internal RenderCommand[] LastCommandsBuffer = Array.Empty<RenderCommand>();
	internal int LastCommandsCount;
	public ReadOnlySpan<RenderCommand> LastCommands => LastCommandsBuffer.AsSpan(0, LastCommandsCount);
	internal readonly Dictionary<uint, ulong> ElementToEntity = new();
	// Element id of an element's text run -> the element's entity. The engine gives the
	// text its own child id, so without this a text-only node's Text command maps
	// to nothing and the node never gets a ComputedNode (invisible to hit tests).
	// Kept apart from ElementToEntity so pointer routing is unchanged.
	internal readonly Dictionary<uint, ulong> TextElementToEntity = new();
	// Element id -> entity for elements declared with Overflow.Scroll.
	// Renderers consult this each frame to draw scrollbar overlays.
	public readonly Dictionary<uint, ulong> ScrollElementToEntity = new();
	// entity -> last ScrollPosition value we wrote to its component last frame.
	// Used to detect user mutations and push them back to the engine.
	internal readonly Dictionary<ulong, Vector2> LastSyncedScroll = new();
	// Topmost interactive entity under the pointer this frame (0 = none). Public
	// so host event routers can derive DOM-style enter/leave at subtree
	// boundaries instead of per-frame hovered-target flips.
	public ulong HoveredEntity;
	// Entity the pointer-down began on this gesture. Reset on release. Used to gate
	// UiClick so a click only fires when press and release land on the same entity.
	internal ulong PressedEntity;
	// Right-button twin of PressedEntity: gates UiRightClick the same way (press and
	// release on the same entity), for the mod right-click bridge.
	internal ulong RightPressedEntity;
	// The cursor position at the right-PRESS edge, latched with RightPressedEntity.
	// UiRightClick carries THIS (not the release position): a human right-click holds
	// the button while the cursor drifts, and the mod context menu must open where the
	// button came down. The dto a mod reads instead is IsPressed-based (down in BOTH
	// old and new states) and the host's window-close held-consume starves it on the
	// very frames that matter, so the press point has no other route to the mod.
	internal Vector2 RightPressedPosition;
	// Last UiClick target + the Time.Total second it landed on. Powers
	// UiDoubleClick synthesis: a second UiClick on the same entity within
	// DoubleClickWindow seconds emits UiDoubleClick and clears the latch.
	internal ulong LastClickEntity;
	internal float LastClickTime;
	// Window for UiDoubleClick synthesis (seconds). 0.35s matches the
	// platform double-click default used by most legacy clients.
	public float DoubleClickWindow = 0.35f;
	// Optional pixel-perfect hit-test hook, used by the one pick (UiPick) for
	// both the Interaction pipeline and host gestures. Called per paint
	// candidate (entity, UiCustom.Data, cursor, ComputedNode); it owns the whole
	// test including the bounds reject, and returning false lets the pick fall
	// through to the element behind — e.g. a transparent sprite pixel. Keeps
	// Bevy.UI asset-agnostic. UiContainsByBounds elements bypass it.
	public UiPixelHitTest? PixelHitTest;
	public Vector2 ScrollDelta;
	public bool EnableDragScrolling;

	/// <summary>What <see cref="TinyEcs.Bevy.Input.MouseInput.Position"/> is multiplied by to be in the layout's space,
	/// the one of <see cref="UiPointer.Position"/> and the render commands. (1, 1), the default, when the host feeds
	/// the mouse in that space already. The gestures on the raw mouse (scrollbars, wheel routing, window drag, resize
	/// and close, text selection) go by it. Host-fed, with the pointer.</summary>
	public Vector2 MouseToLayout = Vector2.One;

	/// <summary>The camera whose surface the pointer is on, 0 for that of all without a <see cref="UiTargetCamera"/>. Host-fed, with the pointer.</summary>
	public ulong PointerCamera;

	/// <summary>Where that surface begins in the window, in the layout's space. Host-fed, with the pointer.</summary>
	public Vector2 MouseOrigin;

	/// <summary>A <see cref="TinyEcs.Bevy.Input.MouseInput.Position"/> in the layout's space.</summary>
	public Vector2 ToLayout(Vector2 mouse) => mouse * MouseToLayout - MouseOrigin;

	/// <summary>The camera on whose surface an element is, 0 for that of all others.</summary>
	public ulong CameraOf(ulong entityId) => Engine.CameraOf(UiElementId.Of(entityId));

	/// <summary>Whether an element is on the surface that the pointer is on.</summary>
	internal bool IsAtPointer(ulong entityId) => CameraOf(entityId) == PointerCamera && !IsHidden(entityId);

	/// <summary>Those with a <see cref="UiModal"/> that nobody saw in the last layout. A new one is open from its first frame on.</summary>
	internal readonly List<ulong> ClosedModals = [];

	/// <summary>Whether a <see cref="Visibility"/>, its own or one above, hid an element in the last layout.</summary>
	internal bool IsHidden(ulong entityId) => Engine.Hidden.Count > 0 && Engine.Hidden.Contains(UiElementId.Of(entityId).Id);

	/// <summary>The node that an element was laid out in, past every <see cref="GhostNode"/>; 0 for none.</summary>
	internal ulong ParentOf(ulong entityId, Query<Data<TinyEcs.Parent>> parents)
	{
		var at = entityId;
		do
		{
			if (!parents.TryGet(at, out var row))
				return 0;
			var (_, parent) = row;
			at = parent.Ref.Id;
		}
		while (!TryGetElementBoundingBox(at, out _));
		return at;
	}

	/// <summary>Whether the mouse is not over the UI's window: then nothing is under it, wherever it was last.
	/// Host-fed, with the pointer.</summary>
	public bool IsMouseOutside;

	// The scale the mouse and the pointer of this frame were fed at, and the factor then (LatchPointerScale).
	// 0: never fed through UiPlugin's stages.
	internal float PointerScale;
	internal Vector2 PointerFactor;

	// Surface size + UiScale of the last laid-out frame. These are host
	// RESOURCES, not components, so the Changed<T> relayout gate can't see
	// them — they get a stored-last compare instead.
	internal Vector2 LastSurfaceSize;
	internal readonly List<UiCameraSurface> LastCameras = [];
	internal float LastScale;
	internal int LastTextVersion;
	internal bool ForceRelayout = true;

	// Incremented by LayoutSystem on every REAL relayout (never on a gated-out
	// frame). Consumers that only have work to do when the tree was re-solved
	// (ComputedNode writeback, render-command publish) remember the generation
	// they last processed and no-op otherwise.
	internal uint LayoutGeneration;
	internal uint ComputedGeneration;
	internal uint PublishedGeneration;

	/// Force a full relayout on the next frame even if no layout-input component
	/// changed. Escape hatch for inputs the change ticks cannot see — e.g. a font
	/// or text-measurer registered AFTER text nodes were spawned, a removed
	/// component, or a (re)parented node.
	public void MarkLayoutDirty() => ForceRelayout = true;

	// Entities whose layout input changed in a way the Changed<T> gate can't see
	// (a removed component, a (re)parent, a despawn, the ComputedNode feedback).
	// Only the roots they belong to are re-walked; the rest replay their cache.
	internal readonly HashSet<ulong> DirtyEntities = new();

	public ScrollContainerData GetScrollContainerData(uint elementId)
		=> Engine.ScrollContainerData(new ElementId { Id = elementId });

	/// The scroll state of a scroll box, by entity id: false when it isn't one, or wasn't laid out last frame.
	public bool TryGetScrollData(ulong entityId, out ScrollContainerData data)
	{
		data = Engine.ScrollContainerData(UiElementId.Of(entityId));
		return data.Found;
	}

	/// Last-frame layout bounding box for an entity, by entity id. Returns false
	/// when the entity emitted no element last frame. Works for layout-only nodes
	/// (e.g. an empty scroll/clip container) that paint nothing and therefore have
	/// no render command / ComputedNode — the host can still hit-test them.
	public bool TryGetElementBoundingBox(ulong entityId, out BoundingBox box)
	{
		var data = Engine.ElementData(UiElementId.Of(entityId));
		box = data.BoundingBox;
		return data.Found;
	}

	/// <summary>What lies between an element's box and its content in the last layout, in its units: the border in the layout and the padding, whatever unit they are given in.</summary>
	internal (float Left, float Top, float Right, float Bottom) ContentInsets(ulong entityId) => Engine.InsetsOf(UiElementId.Of(entityId), true);

	/// <summary>The upright box around an element where a <see cref="UiTransform"/> shows it; without one, its layout box.</summary>
	public bool TryGetElementBounds(ulong entityId, out BoundingBox bounds)
	{
		if (!TryGetElementBoundingBox(entityId, out bounds))
			return false;
		if (Engine.TransformOf(UiElementId.Of(entityId)) is { } to)
			bounds = bounds.Transformed(to);
		return true;
	}

	/// <summary>A point of the surface, such as <see cref="UiPointer.Position"/>, in the space of an element's layout box: they differ
	/// under a <see cref="UiTransform"/>.</summary>
	public Vector2 ToElement(ulong entityId, Vector2 point) => Engine.ToElement(UiElementId.Of(entityId), point);

	/// Programmatically scroll a container by entity id. `offset` follows Bevy's
	/// convention: positive Y = scrolled down (content shifts up).
	public void SetScrollPosition(ulong entityId, Vector2 offset)
	{
		var elementId = UiElementId.Of(entityId);
		Engine.SetScrollPosition(elementId, offset);
		// Retained engine state, not a component: the relayout gate cannot see it,
		// and without a relayout the offset never reaches the tree (nor the
		// ScrollPosition writeback).
		DirtyEntities.Add(entityId);
	}
}

public sealed class UiTextureRegistry
{
	private readonly Dictionary<uint, object> _byId = new();
	private uint _next = 1;

	public uint Register(object texture)
	{
		var id = _next++;
		_byId[id] = texture;
		return id;
	}

	public bool TryGet(uint id, out object texture)
	{
		if (_byId.TryGetValue(id, out var t)) { texture = t; return true; }
		texture = null!;
		return false;
	}
}

public sealed class UiFontRegistry
{
	private readonly Dictionary<ushort, object> _byId = new();

	/// <summary>Moves with every <see cref="Register"/>, for <see cref="Paint.ITextMeasurer.Version"/>.</summary>
	public int Version { get; private set; }

	public void Register(ushort id, object font)
	{
		_byId[id] = font;
		Version++;
	}

	public bool TryGet(ushort id, out object font)
	{
		if (_byId.TryGetValue(id, out var f)) { font = f; return true; }
		font = null!;
		return false;
	}
}
