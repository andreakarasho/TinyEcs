using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: what the pointer does with an entity that it is over. Without it, and as <c>default</c>, the entity gets events and hides what is behind it. It is asked of the entity
/// that is hit alone, not of its parents. Backends may be told to look only at entities that have it: see <see cref="SpritePickingSettings.RequireMarkers"/>.
/// </summary>
public struct Pickable
{
	// Turned around, so that the default is what an entity without the component does.
	private bool _letsThrough, _isDeaf;

	/// <summary>Whether what is behind it is not under the pointer. True unless set.</summary>
	public bool ShouldBlockLower { readonly get => !_letsThrough; set => _letsThrough = !value; }

	/// <summary>Whether the pointer can be over it, so that it gets events. True unless set.</summary>
	public bool IsHoverable { readonly get => !_isDeaf; set => _isDeaf = !value; }

	/// <summary>Neither: as if it were not there.</summary>
	public static Pickable Ignore => new() { _letsThrough = true, _isDeaf = true };
}

/// <summary>Where the pointer is on an entity.</summary>
public struct HitData
{
	/// <summary>The camera that shows it there; 0 for the UI.</summary>
	public ulong Camera;
	/// <summary>
	/// How far it is from the near plane of the camera, along the ray, in units of the world. For the UI, how many nodes are in front of it there.
	/// </summary>
	public float Depth;
	/// <summary>The point in the world; null for the UI.</summary>
	public Vector3? Position;
	/// <summary>In the world, of length 1: that of the surface there. It points to the front, also when the back is hit. Null for the UI.</summary>
	public Vector3? Normal;
	// The camera without which it could not be there: that of the surface of a node of the UI, 0 for that of all others, or what a ViewportNode shows it with.
	internal ulong Surface;
}

/// <summary>
/// Resource: where the mouse and the fingers are, for a backend of your own in <see cref="PickingSystems.Backend"/>. Without the mouse while it is outside of the windows, and empty while
/// <see cref="PickingSettings.IsEnabled"/> is false.
/// </summary>
public sealed class PointerLocations
{
	/// <summary>One of them.</summary>
	public struct Location
	{
		/// <summary>Which one.</summary>
		public PointerId Pointer;
		/// <summary>Where, in the window, in logical pixels from its top left, Y down.</summary>
		public Vector2 Position;
		/// <summary>The entity of the window; 0 for the primary one.</summary>
		public ulong Window;
	}

	private readonly List<Location> _locations = [];

	/// <summary>The mouse first, then the fingers in the order in which they were put down, those that were lifted in this frame last.</summary>
	public ReadOnlySpan<Location> Iter() => CollectionsMarshal.AsSpan(_locations);

	internal void Update(MouseInput mouse, Touches touches, bool isEnabled)
	{
		_locations.Clear();
		if (!isEnabled)
			return;
		if (mouse.IsInside)
			_locations.Add(new() { Position = mouse.Position, Window = mouse.Window });
		foreach (ref readonly var touch in touches.Iter())
			Add(touch);
		foreach (ref readonly var touch in touches.IterJustReleased())
			Add(touch);
		foreach (ref readonly var touch in touches.IterJustCanceled())
			Add(touch);
	}

	private void Add(in Touch touch)
	{
		var pointer = PointerId.Touch(touch.Id);
		foreach (var known in _locations)
		{
			// Lifted, and put down again in the same frame.
			if (known.Pointer == pointer)
				return;
		}
		_locations.Add(new() { Pointer = pointer, Position = touch.Position, Window = touch.Window });
	}
}

/// <summary>
/// Resource: what is under the pointers, by those that know, in <see cref="PickingSystems.Backend"/>. A backend of your own adds to it there. It is empty again after
/// <see cref="PickingSystems.Hover"/>.
/// </summary>
public sealed class PointerHits
{
	internal struct Entry
	{
		public PointerId Pointer;
		public ulong Entity;
		public HitData Hit;
		public float Order;
		/// <summary>The <see cref="PointerRays.Entry.Turn"/> of the camera.</summary>
		public int Turn;
		/// <summary>The <see cref="HitData.Depth"/>, or what it was before it was rounded.</summary>
		public double Depth;
		public int Number;
		/// <summary>The <see cref="PointerRays.Entry.Node"/> that it is seen through.</summary>
		public ulong Node;
	}

	internal readonly List<Entry> Entries = [];

	/// <summary>Adds an entity under the mouse.</summary>
	/// <inheritdoc cref="Add(PointerId, ulong, in HitData, float)"/>
	public void Add(ulong entity, in HitData hit, float order) => Add(PointerId.Mouse, entity, hit, order);

	/// <summary>Adds an entity.</summary>
	/// <param name="pointer">What it is under: one of <see cref="PointerLocations"/>.</param>
	/// <param name="entity">One that is hit more than once counts where it is in front. 0 for something that is none, and only hides what is behind it.</param>
	/// <param name="hit">Where. Of one order what has the least <see cref="HitData.Depth"/> is in front.</param>
	/// <param name="order">What has a higher one is in front of all with a lower one. That of the world is the <see cref="Camera.Order"/>, that of the UI is above all.</param>
	public void Add(PointerId pointer, ulong entity, in HitData hit, float order) => Add(pointer, entity, hit, order, 0, hit.Depth);

	internal void Add(PointerId pointer, ulong entity, in HitData hit, float order, int turn, double depth, ulong node = 0)
		=> Entries.Add(new() { Node = node, Pointer = pointer, Entity = entity, Hit = hit, Order = order, Turn = turn, Depth = depth, Number = Entries.Count });

	// Of equal ones the first added is in front.
	internal void Sort() => Entries.Sort(static (a, b) => a.Order != b.Order ? b.Order.CompareTo(a.Order)
		: a.Turn != b.Turn ? b.Turn.CompareTo(a.Turn)
		: a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : a.Number.CompareTo(b.Number));
}

/// <summary>Resource: the entities that the mouse and the fingers are over, settled in <see cref="PickingSystems.Hover"/>. Before that it is what was in the last frame.</summary>
public sealed class HoverMap
{
	// Those of one pointer lie together.
	internal readonly List<(ulong Entity, HitData Hit)> Entries = [];
	internal readonly List<(PointerId Pointer, int First, int Count)> Pointers = [];

	/// <summary>What the mouse is over, the one in front first. More than one only when a <see cref="Pickable"/> lets the pointer through.</summary>
	public ReadOnlySpan<(ulong Entity, HitData Hit)> Hovered => Of(PointerId.Mouse);

	/// <summary>The same for any pointer. A finger is over something from when it is put down to the frame in which it is lifted, that one included.</summary>
	public ReadOnlySpan<(ulong Entity, HitData Hit)> Of(PointerId pointer)
	{
		foreach (var (of, first, count) in Pointers)
		{
			if (of == pointer)
				return CollectionsMarshal.AsSpan(Entries).Slice(first, count);
		}
		return [];
	}

	/// <summary>Whether the mouse is over an entity itself, and where. A parent of what is hit is not asked.</summary>
	public bool TryGet(ulong entity, out HitData hit) => TryGet(PointerId.Mouse, entity, out hit);

	/// <summary>The same for any pointer.</summary>
	public bool TryGet(PointerId pointer, ulong entity, out HitData hit)
	{
		foreach (ref readonly var entry in Of(pointer))
		{
			if (entry.Entity == entity)
			{
				hit = entry.Hit;
				return true;
			}
		}
		hit = default;
		return false;
	}
}

/// <summary>Resource: how picking works.</summary>
public sealed class PickingSettings
{
	/// <summary>When false, no pointer is over anything, and what one held down or dragged is cut off with a <see cref="PointerCancel"/>.</summary>
	public bool IsEnabled { get; set; } = true;
	/// <summary>How long after a press or a click the next press of an entity still counts on: 500 ms. By <see cref="Time.Real"/>, also while the game is paused. <c>SdlWindowPlugin</c> moves it; a
	/// host of your own has to.</summary>
	public TimeSpan MultiClickInterval { get; set; } = TimeSpan.FromMilliseconds(500);
	/// <summary>How far the pointer has to be from where a button went down, along X or along Y, for a drag to start, in logical pixels: 0, so that any movement starts one.</summary>
	public float DragThreshold { get; set; }
}

/// <summary>The sets of <see cref="PickingPlugin.PickingStage"/>, in this order.</summary>
public static class PickingSystems
{
	/// <summary>Finds the cameras that the pointer is over.</summary>
	internal static readonly SystemSet Rays = new("picking:rays");
	/// <summary>The UI, which adds rays for the cameras that its nodes show.</summary>
	internal static readonly SystemSet Ui = new("picking:ui");
	/// <summary>Fills <see cref="PointerHits"/>.</summary>
	public static readonly SystemSet Backend = new("picking:backend");
	/// <summary>Settles the <see cref="HoverMap"/>, and sends the events.</summary>
	public static readonly SystemSet Hover = new("picking:hover");
}

/// <summary>
/// Sends events to the entities under the mouse and under each finger of <see cref="Touches"/>: <see cref="PointerOver"/>, <see cref="PointerClick"/>, <see cref="PointerDrag"/> and others. What is under it say backends:
/// <see cref="SpritePickingPlugin"/>, <c>MeshPickingPlugin</c> of <c>TinyEcs.Bevy.Pbr</c>, both of which add this, and <c>UiRenderPlugin</c> by itself.
/// </summary>
public struct PickingPlugin : IPlugin
{
	/// <summary>After <see cref="Stage.PostUpdate"/> and the layout of the UI, before <see cref="Stage.Last"/>: a hit is where the entity is drawn in this frame.</summary>
	public static readonly Stage PickingStage = Stage.Custom("Picking");

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddPlugin(new CameraPlugin());
		app.AddPlugin(new InputPlugin());
		app.AddPlugin(new TimePlugin());
		app.AddResource(new PointerHits());
		app.AddResource(new HoverMap());
		app.AddResource(new PointerRays());
		app.AddResource(new PointerLocations());
		if (!app.HasResource<PickingSettings>())
			app.AddResource(new PickingSettings());

		app.AddStage(PickingStage).After(Stage.PostUpdate).Before(Stage.Last);
		app.ConfigureSets(PickingSystems.Rays, PickingSystems.Ui, PickingSystems.Backend, PickingSystems.Hover).Chain();
		// A chain does not reach across a set without systems.
		app.ConfigureSets(PickingSystems.Rays).Before(PickingSystems.Backend).Before(PickingSystems.Hover);
		app.ConfigureSets(PickingSystems.Ui).Before(PickingSystems.Hover);

		app.AddSystem((
			Query<View<Camera, GlobalTransform, RenderLayers, CameraSpawned>, Filter<Optional<RenderLayers>, Optional<CameraSpawned>>> cameras,
			Res<MouseInput> mouse, Res<Touches> touches, Res<ClearColor> clear, Res<PickingSettings> settings, Query<View<Window>, With<PrimaryWindow>> primary,
			ResMut<PointerLocations> pointers, ResMut<PointerRays> rays) =>
		{
			pointers.Value.Update(mouse.Value, touches.Value, settings.Value.IsEnabled);
			rays.Value.Entries.Clear();
			foreach (ref readonly var pointer in pointers.Value.Iter())
				rays.Value.Find(cameras, pointer.Pointer, new() { Window = pointer.Window }, pointer.Position, PrimaryOf(primary), clear.Value.Value);
		})
			.InStage(PickingStage).InSet(PickingSystems.Rays).Build();

		var world = app.GetWorld();
		app.AddSystem((Commands commands, ResMut<PointerHits> hits, ResMut<HoverMap> map, Res<PickingSettings> settings, Res<MouseInput> mouse, Res<Touches> touches, Res<Time.Real> time,
			Query<View<Pickable>> pickables, Query<View<Parent>> parents, Local<PointerStates> states) =>
			states.Value.Update(world, commands, hits.Value, map.Value, settings.Value, mouse.Value, touches.Value, time.Value.Total, pickables, parents))
			.InStage(PickingStage).InSet(PickingSystems.Hover).Build();
	}

	/// <summary>The entity of the primary window; 0 without one.</summary>
	internal static ulong PrimaryOf(Query<View<Window>, With<PrimaryWindow>> windows)
	{
		foreach (var (entity, _) in windows)
			return entity.Ref;
		return 0;
	}
}

/// <summary>Resource: a ray for each camera that a pointer is over.</summary>
internal sealed class PointerRays
{
	public struct Entry
	{
		public PointerId Pointer;
		public ulong Camera;
		/// <summary>The <c>ViewportNode</c> through which the pointer gets there; 0 when it is over what is drawn to the window.</summary>
		public ulong Node;
		public int Order, Spawned;
		/// <summary>How many cameras of the same order draw before it.</summary>
		public int Turn;
		public Ray3d Ray;
		/// <summary>To where the camera sees; infinite for a perspective, which <see cref="Frustum"/> ends.</summary>
		public float Length;
		public RenderLayers Layers;
		public Frustum Frustum;
		/// <summary>Where the camera is, for the <see cref="VisibilityRange"/> of what it shows.</summary>
		public Vector3 Eye;
		public bool Is3d;
		/// <summary>Whether it covers what cameras before it drew.</summary>
		public bool Covers;
	}

	/// <summary>One pointer after the other, and for each in the order in which the cameras draw. Those that nothing is seen of are left out.</summary>
	public readonly List<Entry> Entries = [];

	/// <param name="cameras">All.</param>
	/// <param name="pointer">One of them.</param>
	/// <param name="target">What it is over: a window, or an image that a node shows.</param>
	/// <param name="at">Where in that, in logical pixels.</param>
	/// <param name="primary">The primary window, or 0.</param>
	/// <param name="clear">Of cameras that do not choose their own.</param>
	/// <param name="node">That node.</param>
	public void Find(Query<View<Camera, GlobalTransform, RenderLayers, CameraSpawned>, Filter<Optional<RenderLayers>, Optional<CameraSpawned>>> cameras, PointerId pointer, in RenderTarget target, Vector2 at,
		ulong primary, Color clear, ulong node = 0)
	{
		var first = Entries.Count;
		foreach (var (entity, cameraPtr, global, layers, spawned) in cameras)
		{
			ref readonly var camera = ref cameraPtr.Ref;
			var within = at - camera.LogicalViewportOffset;
			if (!camera.Draws || camera.Kind == Camera.Marker.None || camera.Target.Image != target.Image || target.Image == default && !RenderTarget.IsSameWindow(camera.Target.Window, target.Window, primary)
				|| !(within.X >= 0 && within.Y >= 0 && within.X < camera.LogicalViewportSize.X && within.Y < camera.LogicalViewportSize.Y)
				|| camera.ViewportToWorld(global.Ref, at, out var length) is not { } ray)
				continue;
			Entries.Add(new()
			{
				Pointer = pointer, Node = node, Camera = entity.Ref, Order = camera.Order, Spawned = spawned.IsValid() ? spawned.Ref.Number : 0,
				Ray = ray, Length = length, Layers = layers.IsValid() ? layers.Ref : new(), Frustum = camera.Frustum, Eye = global.Ref.Translation, Is3d = camera.Is3d,
				Covers = camera.ClearColor.Kind switch { ClearColorConfig.Mode.None => false, ClearColorConfig.Mode.Custom => camera.ClearColor.Color.A >= 1, _ => clear.A >= 1 },
			});
		}
		// As ExtractedViews.
		var found = CollectionsMarshal.AsSpan(Entries)[first..];
		found.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Spawned.CompareTo(b.Spawned));
		var last = 0;
		for (var i = 0; i < found.Length; i++)
		{
			if (i > 0 && found[i].Order == found[i - 1].Order)
				found[i].Turn = found[i - 1].Turn + 1;
			if (found[i].Covers)
				last = i;
		}
		Entries.RemoveRange(first, last);
	}
}
