using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Computes, each frame, what every <see cref="Camera"/> shows and which entities with a
/// <see cref="Visibility"/> are seen (<see cref="VisibilitySystems"/>). Adds <see cref="TransformPlugin"/>.
/// Install it before the first camera or visible entity is spawned.
/// </summary>
public struct CameraPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new TransformPlugin());
		if (!app.HasResource<ClearColor>())
			app.AddResource(new ClearColor());
		if (!app.HasResource<Assets<Image>>())
			app.AddResource(new Assets<Image>());

		app.RequireComponent<Camera2d, Camera>(() => new Camera());
		app.RequireComponent<Camera2d, Projection>(() => new Projection());
		app.RequireComponent<Camera2d, Msaa>(() => Msaa.Sample4);
		app.RequireComponent<Camera2d, Transform>(() => new Transform());
		app.RequireComponent<Camera3d, Camera>(() => new Camera());
		app.RequireComponent<Camera3d, Projection>(() => Projection.Perspective());
		app.RequireComponent<Camera3d, Msaa>(() => Msaa.Sample4);
		app.RequireComponent<Camera3d, Transform>(() => new Transform());
		app.RequireComponent<Camera3d, Exposure>(() => new Exposure());
		app.RequireComponent<Camera3d, Tonemapping>(() => Tonemapping.TonyMcMapface);
		app.RequireComponent<Bloom, Hdr>();
		app.RequireComponent<Visibility, InheritedVisibility>();
		app.RequireComponent<Visibility, ViewVisibility>();

		app.ConfigureSets(VisibilitySystems.UpdateCameras, VisibilitySystems.CalculateBounds, VisibilitySystems.Propagate, VisibilitySystems.Check).Chain();
		// Before Propagate too: a chain does not reach across a set without systems, as CalculateBounds may be.
		app.ConfigureSets(VisibilitySystems.UpdateCameras).After(TransformSystems.Propagate).Before(VisibilitySystems.Propagate);

		app.AddSystem((
			Query<Data<Camera>> cameras,
			Query<Empty, With<Camera2d>> with2d,
			Query<Empty, With<Camera3d>> with3d,
			Query<View<Projection, GlobalTransform>> lenses,
			Query<View<Window>, With<PrimaryWindow>> windows,
			Res<Assets<Image>> images,
			Local<HashSet<(ulong, string)>> reported) => UpdateCameras(app, cameras, with2d, with3d, lenses, windows, images.Value, reported.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.UpdateCameras).Build();

		app.AddSystem((
			QueryWriting<InheritedVisibility, Data<Visibility, InheritedVisibility, Parent, Children>, Filter<Optional<Parent>, Optional<Children>>> visibilities,
			Query<View<Visibility, InheritedVisibility>> placed,
			Local<Stack<(Children, bool)>> pending) => PropagateVisibility(visibilities.Query, placed, pending.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Propagate).Build();

		app.AddSystem((
			Query<View<Camera, RenderLayers>, Optional<RenderLayers>> cameras,
			QueryWriting<ViewVisibility, Data<ViewVisibility, InheritedVisibility, RenderLayers, GlobalTransform, Bounds2d, Aabb>,
				Filter<Without<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>, Optional<Aabb>>> culled,
			QueryWriting<ViewVisibility, Data<ViewVisibility, InheritedVisibility, RenderLayers, Bounds2d, Aabb>,
				Filter<With<NoFrustumCulling>, Optional<RenderLayers>, Optional<Bounds2d>, Optional<Aabb>>> unculled,
			Local<List<(Camera, RenderLayers)>> views) => CheckVisibility(cameras, culled.Query, unculled.Query, views.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Check).Build();
	}

	private static void UpdateCameras(
		App app,
		Query<Data<Camera>> cameras,
		Query<Empty, With<Camera2d>> with2d,
		Query<Empty, With<Camera3d>> with3d,
		Query<View<Projection, GlobalTransform>> lenses,
		Query<View<Window>, With<PrimaryWindow>> windows,
		Assets<Image> images,
		HashSet<(ulong Entity, string Problem)> reported)
	{
		foreach (var (entity, cameraPtr) in cameras)
		{
			ref var camera = ref cameraPtr.Ref;
			camera.LogicalViewportSize = Vector2.Zero;
			camera.PhysicalViewport = default;

			bool is2d = with2d.Contains(entity.Ref), is3d = with3d.Contains(entity.Ref);
			camera.Kind = is3d ? Camera.Marker.Camera3d : is2d ? Camera.Marker.Camera2d : Camera.Marker.None;
			if (is2d && is3d)
				Report(entity.Ref, "it has both Camera2d and Camera3d, and is drawn as a Camera3d: remove one of them");

			if (!lenses.TryGet(entity.Ref, out var lens))
				continue;
			var (projection, global) = lens;
			if (projection.Ref.ProblemOf(is3d) is { } problem)
			{
				Report(entity.Ref, problem);
				continue;
			}

			var (shown, size, scale) = Target(camera.Target, windows, images);
			if (camera.Viewport is { } viewport)
			{
				shown = Intersect(viewport, shown.Width, shown.Height);
				size = new Vector2(shown.Width, shown.Height) / scale;
			}
			if (shown.Width <= 0 || shown.Height <= 0)
				continue;

			Matrix4x4.Invert(global.Ref.Value, out var viewFromWorld);
			var clipFromView = projection.Ref.Matrix(size);
			var clipFromWorld = viewFromWorld * clipFromView;
			// A scale of 0, of the camera or its projection: 0, infinite or not a number.
			if (!float.IsNormal(clipFromWorld.GetDeterminant()))
			{
				if (is3d)
					Report(entity.Ref, "it sees nothing, as the scale of its Transform or the size of its Projection is 0 or not finite");
				continue;
			}

			camera.ViewFromWorld = viewFromWorld;
			camera.ClipFromView = clipFromView;
			camera.LogicalViewportSize = size;
			camera.LogicalViewportOffset = new Vector2(shown.X, shown.Y) / scale;
			camera.PhysicalViewport = shown;
			camera.Frustum = Frustum.From(clipFromWorld, global.Ref.Value, projection.Ref.Far);
			if (projection.Ref.Kind == ProjectionKind.Perspective)
			{
				camera.WorldArea = new() { Min = new(float.NegativeInfinity), Max = new(float.PositiveInfinity) };
				continue;
			}
			var area = projection.Ref.Area(size);
			camera.WorldArea = VisibilitySystems.WorldRect(area.Min, area.Max, global.Ref.Value);
		}

		// Each problem once per camera. The problem is a constant: its text must cost nothing in the frames after.
		void Report(ulong entity, string problem)
		{
			if (reported.Add((entity, problem)))
				app.ReportError(nameof(Camera), new InvalidOperationException($"Camera entity {entity}: {problem}."));
		}
	}

	// All of the target, its size in logical pixels, and the physical pixels in one; empty when there is nothing to draw to.
	private static (Viewport Whole, Vector2 LogicalSize, float Scale) Target(RenderTarget target, Query<View<Window>, With<PrimaryWindow>> windows, Assets<Image> images)
	{
		if (target.Image != default)
		{
			return images.TryGet(target.Image, out var image)
				? (new() { Width = image.Width, Height = image.Height }, new(image.Width, image.Height), 1)
				: default;
		}

		foreach (var (_, window) in windows)
		{
			var (width, height) = window.Ref.PhysicalSize;
			return (new() { Width = width, Height = height }, window.Ref.LogicalSize, window.Ref.ScaleFactor);
		}
		return default;
	}

	// Empty when they do not meet. In long: X + Width may not fit an int.
	private static Viewport Intersect(Viewport viewport, int width, int height)
	{
		var left = Math.Max(viewport.X, 0);
		var top = Math.Max(viewport.Y, 0);
		return new()
		{
			X = left,
			Y = top,
			Width = (int)Math.Max(Math.Min((long)viewport.X + viewport.Width, width) - left, 0),
			Height = (int)Math.Max(Math.Min((long)viewport.Y + viewport.Height, height) - top, 0),
		};
	}

	// Every entity every frame: a write through .Ref leaves no tick to skip the others by.
	private static void PropagateVisibility(
		Query<Data<Visibility, InheritedVisibility, Parent, Children>, Filter<Optional<Parent>, Optional<Children>>> visibilities,
		Query<View<Visibility, InheritedVisibility>> placed,
		Stack<(Children Children, bool Shown)> pending)
	{
		foreach (var (own, inherited, parent, children) in visibilities)
		{
			if (parent.IsValid() && placed.Contains(parent.Ref.Id))
				continue; // reached from its root

			var shown = inherited.Ref.Value = own.Ref != Visibility.Hidden;
			if (children.IsValid())
				pending.Push((children.Ref, shown));

			while (pending.TryPop(out var node))
			{
				foreach (var child in node.Children)
				{
					// Not TryGet, as in TransformPlugin: its row and filter took most of the time. Columns are numbered as in Data.
					var row = visibilities.Inner.Iter(child);
					if (!row.Next())
						continue;
					var visibility = row.GetColumn<Visibility>(0).Value.Ref;
					var childShown = row.GetColumn<InheritedVisibility>(1).Value.Ref.Value = visibility == Visibility.Visible
						|| (visibility == Visibility.Inherited && node.Shown);
					var grandchildren = row.GetColumn<Children>(3).Value;
					if (grandchildren.IsValid())
						pending.Push((grandchildren.Ref, childShown));
				}
			}
		}
	}

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	private static void CheckVisibility(
		Query<View<Camera, RenderLayers>, Optional<RenderLayers>> cameras,
		Query<Data<ViewVisibility, InheritedVisibility, RenderLayers, GlobalTransform, Bounds2d, Aabb>,
			Filter<Without<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>, Optional<Aabb>>> culled,
		Query<Data<ViewVisibility, InheritedVisibility, RenderLayers, Bounds2d, Aabb>,
			Filter<With<NoFrustumCulling>, Optional<RenderLayers>, Optional<Bounds2d>, Optional<Aabb>>> unculled,
		List<(Camera Camera, RenderLayers Layers)> views)
	{
		views.Clear();
		foreach (var (camera, layers) in cameras)
		{
			if (camera.Ref.Draws)
				views.Add((camera.Ref, layers.IsValid() ? layers.Ref : new RenderLayers()));
		}

		var all = CollectionsMarshal.AsSpan(views);
		foreach (var (seen, inherited, layers, global, bounds, box) in culled)
			seen.Ref.Value = inherited.Ref.Value && AnySees(all, LayersOf(layers), global, bounds, box);

		foreach (var (seen, inherited, layers, bounds, box) in unculled)
			seen.Ref.Value = inherited.Ref.Value && AnySees(all, LayersOf(layers), default, bounds, box);
	}

	private static RenderLayers LayersOf(Ptr<RenderLayers> layers) => layers.IsValid() ? layers.Ref : new RenderLayers();

	// Without a global transform it is not culled.
	private static bool AnySees(ReadOnlySpan<(Camera Camera, RenderLayers Layers)> views, RenderLayers layers, Ptr<GlobalTransform> global, Ptr<Bounds2d> bounds, Ptr<Aabb> box)
	{
		foreach (ref readonly var view in views)
		{
			if (!view.Layers.Intersects(layers))
				continue;
			var is3d = view.Camera.Is3d;
			if (is3d ? box.IsValid() : bounds.IsValid())
			{
				if (!global.IsValid() || (is3d
					? view.Camera.Frustum.Intersects(box.Ref, global.Ref.Value)
					: VisibilitySystems.Sees(view.Camera.WorldArea, view.Layers, layers, bounds.Ref, global.Ref.Value)))
					return true;
			}
			// With bounds for the other kind of camera only, it is not drawn by this one.
			else if (!(is3d ? bounds.IsValid() : box.IsValid()))
				return true;
		}
		return false;
	}
}
