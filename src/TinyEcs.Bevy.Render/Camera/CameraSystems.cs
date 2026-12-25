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
		app.RequireComponent<ColorGrading, Hdr>();
		app.RequireComponent<DebandDither, Hdr>();
		app.RequireComponent<AutoExposure, Hdr>();
		app.RequireComponent<ChromaticAberration, Hdr>();
		app.RequireComponent<Vignette, Hdr>();
		app.RequireComponent<LensDistortion, Hdr>();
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
			Query<View<Window>> windows,
			Query<View<Window>, With<PrimaryWindow>> primary,
			Res<Assets<Image>> images,
			Local<HashSet<(ulong, string)>> reported) => UpdateCameras(app, cameras, with2d, with3d, lenses, windows, primary, images.Value, reported.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.UpdateCameras).Build();

		app.AddSystem((
			Query<Data<Read<Visibility>, InheritedVisibility, Read<Parent>, Read<Children>>, Filter<Optional<Parent>, Optional<Children>>> visibilities,
			Local<VisibilityWalk> walk) => walk.Value.Run(app, visibilities.Inner))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Propagate).Build();

		app.AddSystem((
			Query<View<Camera, RenderLayers>, Optional<RenderLayers>> cameras,
			Query<Data<ViewVisibility, Read<InheritedVisibility>, Read<RenderLayers>, Read<GlobalTransform>, Read<Bounds2d>, Read<Aabb>, Read<VisibilityRange>>,
				Filter<Without<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>, Optional<Aabb>, Optional<VisibilityRange>>> culled,
			Query<Data<ViewVisibility, Read<InheritedVisibility>, Read<RenderLayers>, Read<GlobalTransform>, Read<Bounds2d>, Read<Aabb>, Read<VisibilityRange>>,
				Filter<With<NoFrustumCulling>, Optional<RenderLayers>, Optional<GlobalTransform>, Optional<Bounds2d>, Optional<Aabb>, Optional<VisibilityRange>>> unculled,
			Local<ViewCheck> check) => check.Value.Run(app, cameras, culled.Inner, unculled.Inner))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.Check).Build();
	}

	private static void UpdateCameras(
		App app,
		Query<Data<Camera>> cameras,
		Query<Empty, With<Camera2d>> with2d,
		Query<Empty, With<Camera3d>> with3d,
		Query<View<Projection, GlobalTransform>> lenses,
		Query<View<Window>> windows,
		Query<View<Window>, With<PrimaryWindow>> primary,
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

			var (shown, size, scale) = Target(camera.Target, windows, primary, images);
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
	private static (Viewport Whole, Vector2 LogicalSize, float Scale) Target(RenderTarget target, Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary, Assets<Image> images)
	{
		if (target.Image != default)
		{
			return images.TryGet(target.Image, out var image)
				? (new() { Width = image.Width, Height = image.Height }, new(image.Width, image.Height), 1)
				: default;
		}

		if (!target.TryGetWindow(windows, primary, out var window))
			return default;
		var (width, height) = window.PhysicalSize;
		return (new() { Width = width, Height = height }, window.LogicalSize, window.ScaleFactor);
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
	private sealed class VisibilityWalk : HierarchyWalk<Visibility, InheritedVisibility>
	{
		protected override InheritedVisibility Of(in Visibility own) => new() { Value = own != Visibility.Hidden };
		protected override InheritedVisibility Of(in Visibility own, in InheritedVisibility parent)
			=> new() { Value = own == Visibility.Visible || (own == Visibility.Inherited && parent.Value) };
	}

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	private sealed class ViewCheck
	{
		private readonly QueryRows _culled = new(), _unculled = new();
		private readonly List<(Camera Camera, RenderLayers Layers)> _views = [];
		// Where each of them stands.
		private readonly List<Vector3> _eyes = [];
		private readonly Action<int, int> _check;

		public ViewCheck() => _check = (part, parts) =>
		{
			Check(_culled.Of(part, parts), true);
			Check(_unculled.Of(part, parts), false);
		};

		public void Run(App app, Query<View<Camera, RenderLayers>, Optional<RenderLayers>> cameras, TinyEcs.Query culled, TinyEcs.Query unculled)
		{
			_views.Clear();
			_eyes.Clear();
			foreach (var (camera, layers) in cameras)
			{
				if (!camera.Ref.Draws)
					continue;
				_views.Add((camera.Ref, layers.IsValid() ? layers.Ref : new RenderLayers()));
				Matrix4x4.Invert(camera.Ref.ViewFromWorld, out var worldFromView);
				_eyes.Add(worldFromView.Translation);
			}
			app.RunParts(_check, app.PartsFor(_culled.Match(culled) + _unculled.Match(unculled)));
		}

		private void Check(QueryRows.Enumerator rows, bool cull)
		{
			var views = CollectionsMarshal.AsSpan(_views);
			foreach (var (archetype, first, count) in rows)
			{
				var seen = QueryRows.Column<ViewVisibility>(archetype).Slice(first, count);
				var inherited = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
				OptionalColumn<RenderLayers> layers = new(archetype, first);
				var global = cull ? new OptionalColumn<GlobalTransform>(archetype, first) : default;
				OptionalColumn<Bounds2d> bounds = new(archetype, first);
				OptionalColumn<Aabb> box = new(archetype, first);
				for (var i = 0; i < seen.Length; i++)
					seen[i].Value = inherited[i].Value && AnySees(views, LayersOf(layers[i]), global[i], bounds[i], box[i]);
				CheckRanges(views, archetype, first, seen, cull);
			}
		}

		// Of what a camera sees, once more: whether one sees it that it is near and far enough for. Apart, as it made the loop above a tenth slower for all.
		private void CheckRanges(ReadOnlySpan<(Camera Camera, RenderLayers Layers)> views, Archetype archetype, int first, Span<ViewVisibility> seen, bool cull)
		{
			var ranges = QueryRows.Column<VisibilityRange>(archetype);
			var places = QueryRows.Column<GlobalTransform>(archetype);
			if (ranges.IsEmpty || places.IsEmpty)
				return;
			OptionalColumn<RenderLayers> layers = new(archetype, first);
			OptionalColumn<Bounds2d> bounds = new(archetype, first);
			OptionalColumn<Aabb> box = new(archetype, first);
			for (var i = 0; i < seen.Length; i++)
			{
				if (!seen[i].Value)
					continue;
				seen[i].Value = false;
				ref var place = ref places[first + i];
				for (var v = 0; v < views.Length && !seen[i].Value; v++)
				{
					seen[i].Value = (!views[v].Camera.Is3d || ranges[first + i].IsVisibleFrom(_eyes[v], place.Value, box[i].IsValid() ? box[i].Ref : default))
						&& AnySees(views.Slice(v, 1), LayersOf(layers[i]), cull ? new() { Ref = ref place } : default, bounds[i], box[i]);
				}
			}
		}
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
