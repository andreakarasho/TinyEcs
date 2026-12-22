using System.Numerics;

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
		app.RequireComponent<Visibility, InheritedVisibility>();
		app.RequireComponent<Visibility, ViewVisibility>();

		app.ConfigureSets(VisibilitySystems.UpdateCameras, VisibilitySystems.CalculateBounds, VisibilitySystems.Propagate, VisibilitySystems.Check).Chain();
		// Before Propagate too: a chain does not reach across a set without systems, as CalculateBounds may be.
		app.ConfigureSets(VisibilitySystems.UpdateCameras).After(TransformSystems.Propagate).Before(VisibilitySystems.Propagate);

		app.AddSystem((
			Query<Data<Camera>> cameras,
			Query<View<Projection, GlobalTransform>> lenses,
			Query<View<Window>, With<PrimaryWindow>> windows,
			Res<Assets<Image>> images) => UpdateCameras(cameras, lenses, windows, images.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.UpdateCameras).Build();

		app.AddSystem((
			QueryWriting<InheritedVisibility, Data<Visibility, InheritedVisibility, Parent, Children>, Filter<Optional<Parent>, Optional<Children>>> visibilities,
			Query<View<Visibility, InheritedVisibility>> placed,
			Local<Stack<(Children, bool)>> pending) => PropagateVisibility(visibilities.Query, placed, pending.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Propagate).Build();

		app.AddSystem((
			Query<View<Camera, RenderLayers>, Optional<RenderLayers>> cameras,
			QueryWriting<ViewVisibility, Data<ViewVisibility, InheritedVisibility, RenderLayers, GlobalTransform, Bounds2d>,
				Filter<Without<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>>> culled,
			QueryWriting<ViewVisibility, Data<ViewVisibility, InheritedVisibility, RenderLayers>, Filter<With<NoFrustumCulling>, Optional<RenderLayers>>> unculled,
			Local<List<(Rect, RenderLayers)>> views) => CheckVisibility(cameras, culled.Query, unculled.Query, views.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Check).Build();
	}

	private static void UpdateCameras(
		Query<Data<Camera>> cameras,
		Query<View<Projection, GlobalTransform>> lenses,
		Query<View<Window>, With<PrimaryWindow>> windows,
		Assets<Image> images)
	{
		foreach (var (entity, cameraPtr) in cameras)
		{
			ref var camera = ref cameraPtr.Ref;
			camera.LogicalViewportSize = Vector2.Zero;
			camera.PhysicalViewport = default;

			if (!lenses.TryGet(entity.Ref, out var lens))
				continue;
			var (projection, global) = lens;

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
			// A scale of 0, of the camera or its projection: 0, infinite or not a number.
			if (!float.IsNormal((viewFromWorld * clipFromView).GetDeterminant()))
				continue;

			var area = projection.Ref.Area(size);
			camera.ViewFromWorld = viewFromWorld;
			camera.ClipFromView = clipFromView;
			camera.LogicalViewportSize = size;
			camera.LogicalViewportOffset = new Vector2(shown.X, shown.Y) / scale;
			camera.PhysicalViewport = shown;
			camera.WorldArea = VisibilitySystems.WorldRect(area.Min, area.Max, global.Ref.Value);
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
		Query<Data<ViewVisibility, InheritedVisibility, RenderLayers, GlobalTransform, Bounds2d>,
			Filter<Without<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>>> culled,
		Query<Data<ViewVisibility, InheritedVisibility, RenderLayers>, Filter<With<NoFrustumCulling>, Optional<RenderLayers>>> unculled,
		List<(Rect Area, RenderLayers Layers)> views)
	{
		views.Clear();
		foreach (var (camera, layers) in cameras)
		{
			if (camera.Ref.Draws)
				views.Add((camera.Ref.WorldArea, layers.IsValid() ? layers.Ref : new RenderLayers()));
		}

		foreach (var (seen, inherited, layers, global, bounds) in culled)
		{
			var placed = global.IsValid() && bounds.IsValid();
			seen.Ref.Value = inherited.Ref.Value && AnySees(views, LayersOf(layers),
				placed ? bounds.Ref : null, placed ? global.Ref.Value : default);
		}

		foreach (var (seen, inherited, layers) in unculled)
			seen.Ref.Value = inherited.Ref.Value && AnySees(views, LayersOf(layers), null, default);
	}

	private static RenderLayers LayersOf(Ptr<RenderLayers> layers) => layers.IsValid() ? layers.Ref : new RenderLayers();

	private static bool AnySees(List<(Rect Area, RenderLayers Layers)> views, RenderLayers layers, Bounds2d? bounds, in Matrix4x4 world)
	{
		foreach (var view in views)
		{
			if (VisibilitySystems.Sees(view.Area, view.Layers, layers, bounds, world))
				return true;
		}
		return false;
	}
}
