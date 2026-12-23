using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Point and spot lights in clusters, as they are drawn. What is in which list is in <see cref="ClusterTests"/>.</summary>
public class ManyLightsTests : LitScene
{
	private static readonly StandardMaterial s_paint = new() { PerceptualRoughness = 0.9f };
	private static readonly Transform s_above = At(0, 4, 8).LookingAt(Vector3.Zero, Vector3.UnitY);

	private byte[] Picture(ClusterConfig config, Handle<Image>? target = null, int frames = 1)
	{
		World.Entity(_camera).Set(config);
		for (var i = 0; i < frames; i++)
			Frame();
		return _h.Render.ReadImage(target ?? _h.Target);
	}

	private static void AreAlike(byte[] expected, byte[] actual, string what)
	{
		Assert.Equal(expected.Length, actual.Length);
		var most = Enumerable.Range(0, expected.Length).MaxBy(i => Math.Abs(expected[i] - actual[i]));
		Assert.True(Math.Abs(expected[most] - actual[most]) <= 1, $"{what}: {actual[most]} instead of {expected[most]} at byte {most}");
	}

	/// <summary>Clusters change nothing, and the lamps light at least a fiftieth of the picture: of a very wide one it is no more.</summary>
	private void IsAsSingle(Handle<Image>? target = null, int frames = 1, Action? before = null)
	{
		byte[] Of(ClusterConfig config)
		{
			before?.Invoke();
			return Picture(config, target, frames);
		}
		var single = Of(ClusterConfig.Single);
		foreach (var (name, config) in new[] { ("default", new ClusterConfig()), ("slices", ClusterConfig.XYZ(1, 1, 24)), ("one slice", ClusterConfig.XYZ(16, 9, 1)) })
			AreAlike(single, Of(config), name);
		var none = Of(ClusterConfig.None);
		Assert.True(Enumerable.Range(0, none.Length / 4).Count(i => single[i * 4 + 1] > none[i * 4 + 1] + 5) > none.Length / 200);
	}

	/// <summary>A floor with cubes on it, 16 lamps over it, half of them spot lights of 5 to 80 degrees, and two of each kind with shadows.</summary>
	private void Room()
	{
		World.Get<Transform>(_camera) = s_above;
		Spawn(Meshes.Add(Mesh.Plane3d(60, 60)), Standard.Add(s_paint));
		foreach (var x in new[] { -2, 0, 2 })
			Cube(s_paint, At(x, 0.5f, x));
		var random = new Random(3);
		for (var i = 0; i < 16; i++)
		{
			var at = At(random.NextSingle() * 10 - 5, 1.5f + random.NextSingle() * 2, random.NextSingle() * 14 - 9);
			var color = Color.Srgb(1, 0.5f + i % 3 * 0.25f, 0.5f + i % 2 * 0.5f);
			if (i % 2 == 0)
				Light(new PointLight { Color = color, Intensity = 25_000, Range = 3 + i / 2, ShadowMapsEnabled = i < 4 }, at);
			else
				Light(new SpotLight { Color = color, Intensity = 60_000, Range = 4 + i / 2, OuterAngle = (5 + 75 * (i / 2) / 7f) * MathF.PI / 180, InnerAngle = 0, ShadowMapsEnabled = i > 12 },
					at.LookingAt(at.Translation + new Vector3(random.NextSingle() - 0.5f, -1, random.NextSingle() - 0.5f), Vector3.UnitZ));
		}
	}

	/// <summary>The picture is a plane through the origin, and every pixel shows the light of all lamps. Their light is also given back, linear.</summary>
	private Vector3[] ShowsPlane(Transform camera, Vector3 normal, (PointLight Light, Transform At)[] lamps)
	{
		var all = new Vector3[64 * 64];
		for (var i = 0; i < all.Length; i++)
		{
			var (ray, p) = See(camera, normal, i);
			foreach (var (light, at) in lamps)
			{
				if (Vector3.DistanceSquared(at.Translation, p) < light.Range * light.Range)
					all[i] += LightMath.Radiance(s_paint, normal, -ray, p, light, at);
			}
			ShowsAbout(all[i], i % 64, i / 64);
		}
		return all;
	}

	private static (Vector3 Ray, Vector3 Point) See(Transform camera, Vector3 normal, int pixel)
	{
		var ray = Vector3.Transform(RayOf(pixel % 64, pixel / 64), camera.Rotation);
		return (ray, camera.Translation - ray * (Vector3.Dot(camera.Translation, normal) / Vector3.Dot(ray, normal)));
	}

	[GpuFact]
	public void TwoHundredLampsOnAFloor()
	{
		World.Get<Transform>(_camera) = s_above;
		Spawn(Meshes.Add(Mesh.Plane3d(200, 200)), Standard.Add(s_paint));
		var random = new Random(7);
		var lamps = Enumerable.Range(0, 200).Select(i => (Light: new PointLight { Intensity = 8_000 + 60 * i, Range = 5, Color = i % 3 == 0 ? Color.Srgb(1, 0.6f, 0.3f) : Color.White },
			At: At(random.NextSingle() * 40 - 20, 1 + random.NextSingle(), random.NextSingle() * 50 - 42))).ToArray();
		foreach (var (light, at) in lamps)
			Light(light, at);
		Frame();
		var shown = ShowsPlane(s_above, Vector3.UnitY, lamps);
		Assert.True(shown.Count(light => light.X is > 0.02f and < 1) > 3000);
	}

	[GpuFact]
	public void ThousandLampsShine()
	{
		Wall(s_paint);
		var lamps = Enumerable.Range(0, 1000).Select(i => (Light: new PointLight { Intensity = 60, Range = 0.3f }, At: At((i % 40 - 19.5f) * 0.1f, (i / 40 - 12) * 0.16f, 0.1f))).ToArray();
		foreach (var (light, at) in lamps)
			Light(light, at);
		Frame();
		var shown = ShowsPlane(LookingFrom(0, 0, 5), Vector3.UnitZ, lamps);
		// Without any one of them a pixel would be too dark to pass.
		foreach (var (light, at) in lamps)
		{
			var half = 5 * MathF.Tan(MathF.PI / 8);
			var pixel = (int)((1 - at.Translation.Y / half) * 32) * 64 + (int)((at.Translation.X / half + 1) * 32);
			var (ray, p) = See(LookingFrom(0, 0, 5), Vector3.UnitZ, pixel);
			Assert.True(shown[pixel].X < 1 && Srgb(shown[pixel].X) - Srgb(shown[pixel].X - LightMath.Radiance(s_paint, Vector3.UnitZ, -ray, p, light, at).X) > 7);
		}
	}

	[GpuFact]
	public void EveryConfigGivesTheSamePicture()
	{
		Room();
		IsAsSingle();
	}

	[GpuFact]
	public void Orthographic()
	{
		Room();
		World.Entity(_camera).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(12), Near = -5, Far = 60 });
		IsAsSingle();
	}

	[GpuFact]
	public void ScaledCamera()
	{
		Room();
		World.Get<Transform>(_camera).Scale = new(-2, 2, 2);
		IsAsSingle();
	}

	[GpuFact]
	public void WithTaaAtRest()
	{
		Room();
		// Each picture begins anew, with the same steps beside the middle of a pixel.
		IsAsSingle(frames: 16, before: () => World.Entity(_camera).Set(new TemporalAntiAliasing()));
	}

	[GpuTheory]
	[InlineData(1, 1)]
	[InlineData(1920, 30)]
	public void OnePixelWindow(int width, int height)
	{
		Room();
		var target = _h.Images.Add(Image.NewRenderTarget(width, height));
		World.Get<Camera>(_camera).Target = new() { Image = target };
		IsAsSingle(target);
	}

	[GpuFact]
	public void NoneIsDark()
	{
		Ambient.Brightness = 200;
		Wall(s_paint);
		Light(new DirectionalLight { Illuminance = 500 });
		var dark = Picture(new());
		Light(new PointLight { Intensity = 20_000 }, At(0, 0, 1));
		Light(new SpotLight { Intensity = 20_000, ShadowMapsEnabled = true }, At(1, 0, 2));
		Assert.NotEqual(dark, Picture(new()));
		Assert.Equal(dark, Picture(ClusterConfig.None));
		Assert.Empty(_h.Render.App.GetResource<ShadowMaps>().Views);
	}

	[GpuFact]
	public void TwoCamerasAndAViewport()
	{
		Room();
		var other = SpawnCamera(At(5, 3, -9).LookingAt(new(0, 0, -3), Vector3.UnitY), 1, new() { X = 40, Y = 5, Width = 24, Height = 50 });
		World.Entity(other).Set(Msaa.Off).Set(ClusterConfig.XYZ(5, 7, 9));
		World.Get<Camera>(_camera).Viewport = new() { Width = 40, Height = 64 };
		var both = Picture(new());
		byte[] Part(byte[] picture, bool isLeft) => [.. picture.Where((_, i) => i / 4 % 64 < 40 == isLeft)];
		foreach (var isLeft in new[] { true, false })
		{
			World.Get<Camera>(_camera).IsActive = isLeft;
			World.Get<Camera>(other).IsActive = !isLeft;
			var alone = Part(Picture(new()), isLeft);
			Assert.True(alone.Count(value => value is > 30 and < 255) > alone.Length / 4);
			AreAlike(alone, Part(both, isLeft), isLeft ? "left" : "right");
		}
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void CastersAndOthersInOneCluster(bool receives)
	{
		var paint = Standard.Add(s_paint);
		var wall = Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), paint);
		if (!receives)
			World.Entity(wall).Set<NotShadowReceiver>();
		// Between a place on the wall and the two lamps that cast shadows, and beside it in the picture.
		var (place, toLight) = (new Vector3(0.4f, 0, 0), Vector3.Normalize(new(-1, 0, 1)));
		Spawn(Meshes.Add(Mesh.Cuboid()), paint, new() { Translation = place + toLight * 1.4f, Scale = new(0.6f) });
		var (bulb, spot) = (new PointLight { Intensity = 40_000, ShadowMapsEnabled = true }, new SpotLight { Intensity = 40_000, InnerAngle = 0.5f, OuterAngle = 0.7f, ShadowMapsEnabled = true });
		var (bulbAt, spotAt) = (new Transform { Translation = place + toLight * 5.6f }, new Transform { Translation = place + toLight * 4.5f }.LookingAt(place, Vector3.UnitY));
		var dim = new PointLight { Intensity = 9_000 };
		Transform[] dimAt = [new() { Translation = place + toLight * 5 }, At(1, 1, 3), At(-1, 2, 4)];
		Light(bulb, bulbAt);
		foreach (var at in dimAt)
			Light(dim, at);
		Light(spot, spotAt);
		Frame();

		Vector3 Others(Vector3 n, Vector3 v, Vector3 p) => dimAt.Aggregate(Vector3.Zero, (sum, at) => sum + LightMath.Radiance(s_paint, n, v, p, dim, at));
		Vector3 All(Vector3 n, Vector3 v, Vector3 p) => Others(n, v, p) + LightMath.Radiance(s_paint, n, v, p, bulb, bulbAt) + LightMath.Radiance(s_paint, n, v, p, spot, spotAt);
		// In the shadow, and above it.
		ShowsLight(OfWall(receives ? Others : All, 38, 32), 38, 32);
		ShowsLight(OfWall(All, 38, 9), 38, 9);
	}

	private struct Placeless : IMaterial<Placeless>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);
	}

	// It is lit as if it were at the origin, wherever that is for the camera.
	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void MaterialWithoutAPosition(bool seesTheOrigin)
	{
		_h.App.AddPlugin(new MaterialPlugin<Placeless>
		{
			FragmentShader = _h.Shaders.Add(new()
			{
				Source = """
					#import tinyecs::pbr
					@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
						var pbr_input = pbr_input_new();
						pbr_input.material.perceptual_roughness = 0.9;
						pbr_input.V = vec3f(0, 0, 1);
						return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
					}
					""",
			}),
		});
		// Beside the view, the lamps are not in the cluster of its edge that is nearest, although the balls around their cones reach into the view.
		var x = seesTheOrigin ? 0 : 6;
		World.Get<Transform>(_camera) = At(x, 0, 12);
		Spawn(Meshes.Add(Mesh.Cuboid()), new Placeless(), At(x, 0, 1));
		var lamps = Enumerable.Range(0, 4).Select(i => (Light: new SpotLight { Intensity = 15_000 + 5_000 * i, Range = 7, InnerAngle = 0.05f, OuterAngle = 0.1f }, At: Towards(i * 0.5f, 4, 3))).ToArray();
		foreach (var (light, at) in lamps)
			Light(light, at);
		var single = Picture(ClusterConfig.Single);
		ShowsLight(lamps.Aggregate(Vector3.Zero, (sum, lamp) => sum + LightMath.Radiance(s_paint, Vector3.UnitZ, Vector3.UnitZ, Vector3.Zero, lamp.Light, lamp.At)));
		AreAlike(single, Picture(new()), "default");
	}

	[GpuFact]
	public void FullListIsReported()
	{
		Wall(s_paint);
		// The farthest first.
		(PointLight Light, Transform At)[] lamps = [.. Enumerable.Range(0, 4).Select(i => (new PointLight { Intensity = 2_000 + 1_000 * i }, At(0.3f * i, 0, 1 + 0.5f * i)))];
		foreach (var (light, at) in lamps)
			Light(light, at);
		// Each lamp is in the one cluster, and in the list of all.
		World.Entity(_camera).Set(ClusterConfig.Single);
		_h.Render.App.GetResource<LightUniforms>().MaxIndices = 5;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(s_paint, n, v, p, lamps[3].Light, lamps[3].At) + LightMath.Radiance(s_paint, n, v, p, lamps[2].Light, lamps[2].At)));
		string Reported(ulong camera) => $"Camera entity {camera} has lamps in more places than there is room for: those farther away do not shine.";
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(("lights", Reported(_camera)), (source, error.Message));

		var other = SpawnCamera(LookingFrom(0, 0, 4), 1);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(2, _h.Errors.Count);
		Assert.Equal(Reported(other), _h.Errors[1].Error.Message);
	}

	[GpuFact]
	public void NoLampsAndLampsBehind()
	{
		Wall(s_paint);
		var sun = new DirectionalLight { Illuminance = 1000 };
		Light(sun);
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(s_paint, n, v, p, sun, new Transform())));
		var alone = Picture(new());
		Light(new PointLight { Range = 3 }, At(0, 0, 9));
		Light(new SpotLight { Range = 3, ShadowMapsEnabled = true }, At(0, 0, 9));
		Assert.Equal(alone, Picture(new()));
	}
}

/// <summary>What of it needs no GPU.</summary>
public sealed class ManyLightsRuleTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly EntityView _camera;

	public ManyLightsRuleTests()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_camera = _h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target } });
	}

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	[Fact]
	public void BuffersGrowWhileRunning()
	{
		_h.Frame();
		var there = 0;
		int Groups()
		{
			_device.Calls.Clear();
			_h.Frame();
			Assert.Empty(_h.Errors);
			foreach (var label in new[] { "point lights", "light clusters", "light indices" })
				Assert.Single(_device.Live, label);
			// The buffer of the suns, the layout, and the bind group.
			Assert.Equal(3, _device.Live.Count(label => label == "lights"));
			return _device.Calls.Count(call => call == "MakeBindGroup");
		}
		// Those of others, which are made for each frame.
		var always = Groups();
		foreach (var count in new[] { 1, 100, 3000 })
		{
			for (; there < count; there++)
				_h.App.GetWorld().Entity().Set(Transform.FromXYZ(there % 7 - 3, there % 5 - 2, -there % 11)).Set(new PointLight { Range = 2 });
			Assert.Equal(always + 1, Groups());
			Assert.Equal(always, Groups());
		}
	}

	[Fact]
	public void WrongConfigIsReportedOnce()
	{
		_h.App.GetWorld().Entity().Set(new Transform()).Set(new PointLight { Range = 2 });
		_h.Frame();
		Assert.True(_camera.Has<ClusterConfig>());
		var lists = _h.Render.App.GetResource<LightUniforms>()._lists;
		Cluster[] ofDefault = [.. lists.Clusters];
		Assert.True(ofDefault.Distinct().Count() > 1);
		_camera.Set(ClusterConfig.XYZ(100, 100, 100));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(ofDefault, lists.Clusters);
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(("lights", $"Camera entity {_camera.ID} has a ClusterConfig that makes no sense, or more than 4096 clusters: the default is used."), (source, error.Message));
		_camera.Set(default(ClusterConfig));
		_h.Frame();
		Assert.Equal(ofDefault, lists.Clusters);
		Assert.Single(_h.Errors);
	}
}
