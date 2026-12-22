using System.Numerics;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class Camera3dTests
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);
	private static readonly Transform AtFive = Transform.FromXYZ(0, 0, 5).LookingAt(Vector3.Zero, Vector3.UnitY);

	private static void AssertNear(Vector3 expected, Vector3 actual, float within = 1e-4f)
		=> Assert.True(Vector3.Distance(expected, actual) < within, $"expected {expected}, got {actual}");

	private static App NewApp(out ulong window)
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new CameraPlugin());
		window = app.GetWorld().Entity().Set(new Window { LogicalSize = new(200, 100) }).Set(new PrimaryWindow()).ID;
		return app;
	}

	private static Camera Updated(Transform transform, out GlobalTransform global, Projection? projection = null, Viewport? viewport = null)
	{
		var app = NewApp(out _);
		var world = app.GetWorld();
		var camera = world.Entity().Set(new Camera { Viewport = viewport }).Set(projection ?? Projection.Perspective()).Set(new Camera3d()).Set(transform).ID;
		app.Update();
		global = world.Get<GlobalTransform>(camera);
		return world.Get<Camera>(camera);
	}

	[Fact]
	public void Requires()
	{
		var app = NewApp(out _);
		var world = app.GetWorld();
		var camera = world.Entity().Set(new Camera3d()).ID;
		app.Update();
		var projection = world.Get<Projection>(camera);
		Assert.Equal((ProjectionKind.Perspective, MathF.PI / 4, 0.1f, 1000f), (projection.Kind, projection.Fov, projection.Near, projection.Far));
		Assert.True(world.Get<Camera>(camera).IsActive);
		Assert.Equal(9.7f, world.Get<Exposure>(camera).Ev100);
		Assert.Equal(Tonemapping.TonyMcMapface, world.Get<Tonemapping>(camera));
		Assert.Equal(Msaa.Sample4, world.Get<Msaa>(camera));
		Assert.Equal(Vector3.One, world.Get<Transform>(camera).Scale);
	}

	[Fact]
	public void DefaultOfCamera3d()
	{
		var app = NewApp(out _);
		var world = app.GetWorld();
		var (in3d, in2d) = (world.Entity().Set(new Camera3d()).ID, world.Entity().Set(new Camera2d()).ID);
		app.Update();
		Assert.Equal(Tonemapping.TonyMcMapface, world.Get<Tonemapping>(in3d));
		Assert.False(world.Has<Tonemapping>(in2d));
	}

	[Fact]
	public void ExposureFactor() => Assert.Equal(Math.Pow(2, -9.7) / 1.2, new Exposure().Factor, 1e-7);

	[Fact]
	public void RayThroughTheCentre()
	{
		var camera = Updated(AtFive, out var global);
		var ray = camera.ViewportToWorld(global, new(100, 50))!.Value;
		AssertNear(new(0, 0, 4.9f), ray.Origin);
		AssertNear(new(0, 0, -1), ray.Direction);
		AssertNear(new(0, 0, 2.9f), ray.At(2));
	}

	[Theory]
	[InlineData(ProjectionKind.Perspective)]
	[InlineData(ProjectionKind.Orthographic)]
	public void RayAndWorldToViewportAgree(ProjectionKind kind)
	{
		var projection = kind == ProjectionKind.Perspective
			? Projection.Perspective(1.2f)
			: new Projection { ScalingMode = ScalingMode.FixedVertical(10), Near = 0.1f, Far = 100 };
		var transform = new Transform { Translation = new(3, -2, 7), Rotation = Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 0.2f), Scale = new(2) };
		var camera = Updated(transform, out var global, projection, new Viewport { X = 40, Y = 20, Width = 120, Height = 60 });
		for (var i = 0; i < 20; i++)
		{
			var point = new Vector2(40 + i * 6, 20 + i * 7 % 60);
			var ray = camera.ViewportToWorld(global, point)!.Value;
			Assert.Equal(1, ray.Direction.Length(), 1e-5f);
			var back = camera.WorldToViewport(global, ray.At(7))!.Value;
			Assert.True(Vector2.Distance(point, back) < 1e-2f, $"expected {point}, got {back}");
		}
	}

	[Fact]
	public void BehindTheCameraIsNull()
	{
		var camera = Updated(AtFive, out var global);
		Assert.Null(camera.WorldToViewport(global, new(0, 0, 6)));
		Assert.Null(camera.WorldToViewport(global, new(1, 2, 5)));
		Assert.Null(camera.WorldToViewport(global, new(0, 0, 4.95f)));
		Assert.NotNull(camera.WorldToViewport(global, Vector3.Zero));
	}

	[Fact]
	public void NoRayWhenItCannotBeComputed()
	{
		Assert.Null(new Camera().ViewportToWorld(new GlobalTransform(), Vector2.Zero));
		Assert.Null(Updated(AtFive, out _).ViewportToWorld(default, Vector2.Zero));
	}

	// Straight down along `up`: any rotation about that axis will do, but no NaN.
	[Fact]
	public void LooksStraightAlongUp()
	{
		var camera = Updated(Transform.FromXYZ(0, 5, 0).LookingAt(Vector3.Zero, Vector3.UnitY), out var global);
		var point = camera.WorldToViewport(global, Vector3.Zero)!.Value;
		Assert.True(Vector2.Distance(new(100, 50), point) < 1e-2f, $"{point}");
	}

	// What is reported in three frames.
	private static List<string> Reported(Action<EntityView> camera, out bool draws)
	{
		var app = NewApp(out _);
		var messages = new List<string>();
		app.SetErrorHandler((_, error) => messages.Add(error.Message));
		var entity = app.GetWorld().Entity();
		camera(entity);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.All(messages, message => Assert.Contains($"{entity.ID}", message));
		draws = app.GetWorld().Get<Camera>(entity.ID).Draws;
		return messages;
	}

	[Theory]
	[InlineData(0f, 0.1f, "radians")]
	[InlineData(-1f, 0.1f, "radians")]
	[InlineData(MathF.PI, 0.1f, "radians")]
	[InlineData(4f, 0.1f, "radians")]
	[InlineData(60f, 0.1f, "radians")]
	[InlineData(float.NaN, 0.1f, "radians")]
	[InlineData(float.PositiveInfinity, 0.1f, "radians")]
	[InlineData(1f, 0f, "Near")]
	[InlineData(1f, -1f, "Near")]
	[InlineData(1f, float.NaN, "Near")]
	[InlineData(60f, 0f, "radians")]
	public void PerspectiveThatIsNoneSeesNothing(float fov, float near, string expected)
	{
		Assert.Contains(expected, Assert.Single(Reported(e => e.Set(Projection.Perspective(fov, near)).Set(new Camera3d()), out var draws)));
		Assert.False(draws);
		Assert.Contains(expected, Assert.Single(Reported(e => e.Set(Projection.Perspective(fov, near)).Set(new Camera2d()), out draws)));
		Assert.False(draws);
	}

	[Fact]
	public void BadPerspectiveAndBothMarkersAreBothReported()
	{
		var messages = Reported(e => e.Set(Projection.Perspective(60)).Set(new Camera2d()).Set(new Camera3d()), out _);
		Assert.Equal(2, messages.Count);
		Assert.Single(messages, m => m.Contains("radians"));
		Assert.Single(messages, m => m.Contains(nameof(Camera2d)));
	}

	// A 2D camera shows nothing, or its depth the other way round, without a report: as before there were 3D ones.
	[Fact]
	public void ProjectionWithoutASizeIsReportedForA3dCameraOnly()
	{
		foreach (var (projection, expected) in new[]
		{
			(new Projection { Near = 10, Far = 10 }, "Far"),
			(new Projection { Near = 10, Far = 1 }, "Far"),
			(new Projection { Far = float.PositiveInfinity }, "infinite"),
			(new Projection { Near = float.NegativeInfinity }, "infinite"),
			(new Projection { Scale = 0 }, "size"),
			(new Projection { ScalingMode = ScalingMode.Fixed(0, 0) }, "size"),
		})
		{
			Assert.Contains(expected, Assert.Single(Reported(e => e.Set(projection).Set(new Camera3d()), out var draws)));
			Assert.False(draws);
			Assert.Empty(Reported(e => e.Set(projection).Set(new Camera2d()), out _));
		}
		Assert.Contains("Far", Assert.Single(Reported(e => e.Set(Projection.Perspective(1, 10, 10)).Set(new Camera3d()), out _)));
		Assert.Empty(Reported(e => e.Set(Projection.Perspective(far: float.PositiveInfinity)).Set(new Camera3d()), out var sees));
		Assert.True(sees);
	}

	private static ulong Spawn3d(RenderHarness h, ClearColorConfig clear, int order = 0, Viewport? viewport = null, Transform? at = null)
	{
		var camera = h.Spawn(new Camera3d(), new Camera { Order = order, ClearColor = clear, Viewport = viewport, Target = new() { Image = h.Target } });
		h.App.GetWorld().Set(camera, at ?? AtFive);
		return camera;
	}

	[GpuFact]
	public void Camera3dClearsAndComposites()
	{
		using var h = new RenderHarness(camera: false);
		Spawn3d(h, ClearColorConfig.Custom(Color.Green));
		h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));

		h.SpawnCamera(1, ClearColorConfig.None);
		h.Spawn(Sprite.FromColor(Color.Red, new(16, 16)));
		h.Frame();
		Assert.Equal((Red, Green), (h.Pixel(32, 32), h.Pixel(4, 4)));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void SpritesAreNotDrawnBy3dCameras()
	{
		using var h = new RenderHarness(camera: false);
		Spawn3d(h, ClearColorConfig.Custom(Color.Black));
		h.SpawnCamera(-1, ClearColorConfig.Default); // what no camera sees is not even extracted
		h.Spawn(Sprite.FromColor(Color.Red, new(100, 100)));
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Circle(50));
		var material = h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = Color.Red });
		h.Spawn(new Mesh2d { Mesh = mesh }, new MeshMaterial2d<ColorMaterial> { Material = material });
		h.Frame();
		h.Frame();
		Assert.Equal(Black, h.Pixel(32, 32));
		var phases = h.Render.App.GetResource<RenderPhases>();
		Assert.Equal((1, 1), (phases[0].Transparent.Count, phases[0].Opaque.Count));
		Assert.Equal((0, 0), (phases[1].Transparent.Count, phases[1].Opaque.Count));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void BothMarkersIs3dAndReportedOnce()
	{
		using var h = new RenderHarness(camera: false);
		h.App.GetWorld().Set(Spawn3d(h, ClearColorConfig.Custom(Color.Green)), new Camera2d());
		h.Spawn(Sprite.FromColor(Color.Red, new(100, 100)));
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(Green, h.Pixel(32, 32));
		Assert.True(Assert.Single(h.Render.App.GetResource<ExtractedViews>().Views).Is3d);
		Assert.Contains(nameof(Camera2d), Assert.Single(h.Errors).Error.Message);

		h.App.GetWorld().Set(Spawn3d(h, ClearColorConfig.None), new Camera2d());
		h.Frame();
		h.Frame();
		Assert.Equal(2, h.Errors.Count);
	}

	[GpuFact]
	public void Core3dRunsItsSetsInOrder()
	{
		using var h = new RenderHarness(camera: false);
		var steps = new List<string>();
		foreach (var (name, set) in new[] { ("post", Core3dSets.PostProcess), ("main", Core3dSets.MainPass), ("shadows", Core3dSets.Shadows) })
			h.Render.App.AddSystem((Res<CurrentView> current) => { steps.Add($"{name} {current.Value.Index}"); }).InStage(RenderSteps.Core3d).InSet(set).Build();
		h.Render.App.AddSystem((Res<CurrentView> current) => { steps.Add($"2d {current.Value.Index}"); }).InStage(RenderSteps.Core2d).InSet(Core2dSets.MainPass).Build();
		Spawn3d(h, ClearColorConfig.None);
		h.SpawnCamera(1, ClearColorConfig.None);
		Spawn3d(h, ClearColorConfig.None, 2);
		h.Frame();
		Assert.Equal(["shadows 0", "main 0", "post 0", "2d 1", "shadows 2", "main 2", "post 2"], steps);
	}

	[GpuFact]
	public void TwoCameras3dWithViewports()
	{
		using var h = new RenderHarness(camera: false);
		Spawn3d(h, ClearColorConfig.Custom(Color.Red), viewport: new() { Width = 32, Height = 64 });
		// From behind, so the quad is there for it too, but smaller.
		Spawn3d(h, ClearColorConfig.Custom(Color.Green), 1, new() { X = 32, Width = 32, Height = 64 }, Transform.FromXYZ(0, 0, -20).LookingAt(Vector3.Zero, Vector3.UnitY));
		h.Spawn(new Quad { Size = new(1), Color = new(0, 0, 1, 1), Phase = QuadPhase.Opaque });
		h.Frame();
		Assert.Equal((Blue, Blue), (h.Pixel(16, 32), h.Pixel(48, 32)));
		// 64 pixels are 4.14 units at 5 and 16.6 at 20: the quad is 15 and 4 pixels high.
		Assert.Equal((Blue, Red), (h.Pixel(16, 38), h.Pixel(16, 42)));
		Assert.Equal((Green, Green), (h.Pixel(48, 38), h.Pixel(48, 4)));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void NearerIsInFrontInPerspective()
	{
		foreach (var nearFirst in new[] { false, true })
		{
			using var h = new RenderHarness(camera: false);
			Spawn3d(h, ClearColorConfig.Custom(Color.Black));
			var far = new Quad { Z = -500.05f, Size = new(500), Color = new(1, 0, 0, 1), Phase = QuadPhase.Opaque };
			var near = far with { Z = -500, Color = new(0, 1, 0, 1) };
			h.Spawn(nearFirst ? near : far);
			h.Spawn(nearFirst ? far : near);
			h.Frame();
			Assert.Equal(Green, h.Pixel(32, 32));
		}
	}

	[GpuFact]
	public void ShadersGetTheView()
	{
		using var h = new RenderHarness(camera: false);
		var camera = Spawn3d(h, ClearColorConfig.Custom(Color.Black));
		h.App.GetWorld().Set(camera, new Exposure { Ev100 = 0 });
		h.App.GetWorld().Set(camera, Tonemapping.AcesFitted);
		// A channel is full when its values are right.
		var shader = h.Shaders.Add(new Shader
		{
			Source = QuadPlugin.Vertex + """
				@fragment fn fragment(in: Varyings) -> @location(0) vec4f {
					let depth = -(view.view_from_world * vec4f(0, 0, 0, 1)).z;
					return vec4f(
						f32(distance(view.world_position, vec3f(0, 0, 5)) < 0.001 && abs(depth - 5) < 0.001),
						f32(abs(view.exposure - 1 / 1.2) < 0.001),
						f32(view.tonemapping == 3u), 1);
				}
				""",
		});
		h.Spawn(new Quad { Size = new(100), Shader = shader });
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((255, 255, 255, 255), h.Pixel(32, 32));
	}

	// As shadow maps will: views that are no cameras, another number each frame, drawn by a pass of their own.
	[GpuFact]
	public void ExtraViewsFollowTheCameras()
	{
		using var h = new RenderHarness();
		h.App.GetWorld().Set(h.Camera, Msaa.Off);
		h.SpawnCamera(1, ClearColorConfig.None);
		h.Spawn(new Quad { Size = new(8), Color = new(1, 0, 0, 1) });
		var render = h.Render.App;
		int count = 0, drawn = 0;
		int Last() => 2 + count - 1;
		render.AddSystem((Res<ExtraViews> extra, Res<ExtractedViews> views) =>
		{
			Assert.Empty(extra.Value.Views);
			Assert.Equal(2, views.Value.Views.Count);
			var camera = views.Value.Views[0].ClipFromWorld;
			for (var i = 1; i < count; i++)
				extra.Value.Views.Add(new() { ClipFromWorld = Matrix4x4.CreateTranslation(1000, 0, 0) * camera });
			// The last one: twice as large, and 16 pixels to the right.
			if (count > 0)
				extra.Value.Views.Add(new() { ClipFromWorld = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(16, 0, 0) * camera });
		}).InStage(RenderSteps.PrepareViews).InSet(ViewSets.Extra).Build();
		render.AddSystem((Res<RenderPhases> phases) =>
		{
			if (count == 0)
				return;
			Assert.Empty(phases.Value[Last()].Transparent);
			phases.Value[Last()].Transparent.AddRange(phases.Value[0].Transparent);
		}).InStage(RenderSteps.PhaseSort).Build();
		render.AddSystem((Res<CurrentView> current, Res<ExtractedViews> views, Res<CameraTextures> textures, Res<PassState> state, Res<ViewUniforms> uniforms, Res<RenderPhases> phases) =>
		{
			if (current.Value.Index != 0 || count == 0)
				return;
			var texture = textures.Value.Get(views.Value.Views[0]);
			var pass = h.Render.Device.BeginPass("extra", new(texture.View, LoadOp.Load, Depth: texture.Depth));
			state.Value.Begin(pass);
			uniforms.Value.Bind(state.Value, Last());
			var renderPass = new RenderPass(state.Value, texture.Format, 1);
			phases.Value.Draw(ref renderPass, Last(), h.Render.Device.Errors);
			pass.End();
			drawn++;
		}).InStage(RenderSteps.Core2d).InSet(Core2dSets.PostProcess).Build();

		foreach (var number in new[] { 1, 40, 0, 2 })
		{
			count = number;
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.Equal(count, render.GetResource<ExtraViews>().Views.Count);
			Assert.Equal((Red, count > 0 ? Red : Black, Black), (h.Pixel(32, 32), h.Pixel(48 + 6, 32), h.Pixel(48 + 10, 32)));
		}
		Assert.Equal(3, drawn);
	}

	[GpuFact]
	public void UiIsPaintedOverACamera3dOfItsImage()
	{
		using var h = new RenderHarness(camera: false);
		h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = h.Target } });
		h.App.GetWorld().Entity().Set(UI.Node.Default with { Width = UI.Val.Px(16), Height = UI.Val.Px(16) }).Set(new UI.BackgroundColor(UI.Paint.Color.Green));
		Spawn3d(h, ClearColorConfig.Custom(Color.Red));
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((Green, Red), (h.Pixel(4, 4), h.Pixel(32, 32)));
	}
}
