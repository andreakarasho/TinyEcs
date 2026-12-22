using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class LightTests : LitScene
{
	private static readonly StandardMaterial Rough = new() { BaseColor = Color.Srgb(0.9f, 0.7f, 0.5f), PerceptualRoughness = 0.8f };

	[Fact]
	public void MathFallsOff()
	{
		Assert.Equal(0, LightMath.Falloff(20, 20));
		Assert.Equal(0, LightMath.Falloff(25, 20));
		Assert.Equal(4, LightMath.Falloff(0.5f, 20), 0.001f);
		Assert.InRange(LightMath.Falloff(15, 20) * 15 * 15, 0.1f, 0.9f);
	}

	[Fact]
	public void MathOfAWhiteWall()
	{
		var light = LightMath.Radiance(new StandardMaterial { PerceptualRoughness = 1 }, Vector3.UnitZ, Vector3.UnitZ, Vector3.Zero, new DirectionalLight(), new Transform());
		// A little more, as it reflects too.
		Assert.InRange(light.X / (10_000 / MathF.PI * LightMath.Exposure), 1, 1.02f);
	}

	[GpuFact]
	public void Defaults()
	{
		var (point, spot, sun) = (new PointLight(), new SpotLight(), new DirectionalLight());
		Assert.Equal((Color.White, 1_000_000f, 20f, 0f), (point.Color, point.Intensity, point.Range, point.Radius));
		Assert.Equal((false, 0.08f, 0.6f, 0.1f), (point.ShadowMapsEnabled, point.ShadowDepthBias, point.ShadowNormalBias, point.ShadowMapNearZ));
		Assert.Equal((Color.White, 1_000_000f, 20f, 0f, MathF.PI / 4, 0f), (spot.Color, spot.Intensity, spot.Range, spot.Radius, spot.OuterAngle, spot.InnerAngle));
		Assert.Equal((false, 0.02f, 1.8f, 0.1f), (spot.ShadowMapsEnabled, spot.ShadowDepthBias, spot.ShadowNormalBias, spot.ShadowMapNearZ));
		Assert.Equal((Color.White, 10_000f, false, 0.02f, 1.8f), (sun.Color, sun.Illuminance, sun.ShadowMapsEnabled, sun.ShadowDepthBias, sun.ShadowNormalBias));
		Assert.Equal((Color.White, 80f), (new GlobalAmbientLight().Color, new GlobalAmbientLight().Brightness));
		Assert.Equal((Color.White, 80f), (new AmbientLight().Color, new AmbientLight().Brightness));

		using var h = new RenderHarness(plugins: app => app.AddResource(new GlobalAmbientLight { Brightness = 7 }).AddPlugin(new PbrPlugin()));
		Assert.Equal(7, h.App.GetResource<GlobalAmbientLight>().Brightness);
	}

	[GpuFact]
	public void Requires()
	{
		ulong[] lights = [World.Entity().Set(new PointLight()).ID, World.Entity().Set(new SpotLight()).ID, World.Entity().Set(new DirectionalLight()).ID];
		Frame();
		foreach (var light in lights)
			Assert.True(World.Has<GlobalTransform>(light) && World.Has<Visibility>(light) && World.Get<Transform>(light).Scale == Vector3.One);
	}

	[GpuFact]
	public void DirectionalOnAPlane()
	{
		var (sun, at) = (new DirectionalLight { Color = Color.Srgb(1, 0.8f, 0.6f), Illuminance = 4000 }, Towards(3, 2, 4));
		Wall(Rough);
		Light(sun, at);
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at)));
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at), 2, 60), 2, 60);
	}

	[GpuTheory]
	[InlineData(1, 20_000)]
	[InlineData(5, 700_000)]
	[InlineData(19, 250_000_000)]
	public void PointAtADistance(float distance, float intensity)
	{
		var (light, at) = (new PointLight { Intensity = intensity }, At(0, 0, distance));
		Wall(Rough);
		Light(light, at);
		Frame();
		for (var x = 0; x < 64; x += 7)
			ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, light, at), x), x);
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, light, at)));
	}

	[GpuFact]
	public void PointBeyondItsRangeIsDark()
	{
		Wall(Rough);
		var light = Light(new PointLight { Intensity = 1e9f, Range = 4 }, At(0, 0, 4.01f));
		Frame();
		Assert.Equal(Black, Pixel());
		World.Get<PointLight>(light).Range = 5;
		Frame();
		Assert.NotEqual(Black, Pixel());
	}

	[GpuFact]
	public void SpotInsideOutsideAndAtTheEdgeOfItsCone()
	{
		var (spot, at) = (new SpotLight { Intensity = 600_000, OuterAngle = 0.3f, InnerAngle = 0.15f }, At(0, 0, 5));
		Wall(Rough);
		Light(spot, at);
		Frame();
		var seen = new HashSet<string>();
		for (var x = 0; x < 64; x++)
		{
			var angle = MathF.Acos(-RayOf(x, 32).Z);
			seen.Add(angle > 0.3f ? "outside" : angle < 0.15f ? "inside" : "edge");
			ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, spot, at), x), x);
		}
		Assert.Equal(3, seen.Count);
		Assert.Equal((Black, Black), (Pixel(2, 32), Pixel(61, 32)));
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, new PointLight { Intensity = 600_000 }, at)));

		// Without an inner cone it fades from the middle on.
		foreach (var (_, light) in World.Query<Data<SpotLight>>())
			light.Ref.InnerAngle = 0;
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, spot with { InnerAngle = 0 }, at), 40), 40);
	}

	[GpuTheory]
	[InlineData(1, 1, 1)]
	[InlineData(2, 3, 0.5f)]
	[InlineData(-1, 1, 1)]
	public void LightPointsAlongMinusZ(float x, float y, float z)
	{
		Wall(Rough);
		var (sun, spot) = (new DirectionalLight { Illuminance = 3000 }, new SpotLight { Intensity = 300_000, OuterAngle = 0.4f });
		// However it is stretched.
		var at = Towards(2, 1, 2);
		var directional = Light(sun, at with { Scale = new(x, y, z) });
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at)));

		Show(directional, false);
		// Through a parent that is turned.
		var parent = World.Entity().Set(at with { Translation = Vector3.Zero }).ID;
		World.AddChild(parent, Light(spot, new Transform { Translation = new(0, 0, 3), Scale = new(x, y, z) }));
		Frame();
		for (var px = 0; px < 64; px += 9)
			ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, spot, at), px), px);
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, spot, at)));
	}

	[GpuFact]
	public void RadiusWidensTheHighlight()
	{
		var smooth = new StandardMaterial { BaseColor = Color.Black, PerceptualRoughness = 0.3f };
		var (light, at) = (new PointLight { Intensity = 200_000 }, At(0, 0, 3));
		Wall(smooth);
		var entity = Light(light, at);
		var bright = new int[2];
		for (var radius = 0; radius < 2; radius++)
		{
			World.Get<PointLight>(entity).Radius = light.Radius = radius;
			Frame();
			for (var x = 0; x < 64; x++)
			{
				ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(smooth, n, v, p, light, at), x), x);
				bright[radius] += Pixel(x, 32).R > 30 ? 1 : 0;
			}
		}
		Assert.True(bright[1] > bright[0] + 5, $"{bright[0]}, then {bright[1]}");
	}

	[GpuFact]
	public void SpotHasARadius()
	{
		var smooth = new StandardMaterial { BaseColor = Color.Black, PerceptualRoughness = 0.3f };
		var (light, at) = (new SpotLight { Intensity = 200_000, Radius = 1 }, At(0, 0, 3));
		Wall(smooth);
		Light(light, at);
		Frame();
		for (var x = 0; x < 64; x++)
			ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(smooth, n, v, p, light, at), x), x);
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(smooth, n, v, p, light, at), 40), 40);
	}

	// A large ball next to the wall, half of it behind.
	[GpuFact]
	public void WideHighlightEndsAtTheHorizon()
	{
		var smooth = new StandardMaterial { BaseColor = Color.Black, PerceptualRoughness = 0.5f };
		var (light, at) = (new PointLight { Intensity = 1_500_000, Radius = 0.5f }, At(0, 1, 0.15f));
		Wall(smooth);
		Light(light, at);
		Frame();
		var brightest = 0f;
		for (var y = 0; y < 64; y++)
		{
			var expected = OfWall((n, v, p) => LightMath.Radiance(smooth, n, v, p, light, at), 32, y);
			ShowsAbout(expected, 32, y);
			brightest = MathF.Max(brightest, expected.X);
		}
		Assert.True(brightest is > 0.1f and < 1, $"{brightest}");
	}

	[GpuFact]
	public void LightsAddUp()
	{
		Wall(Rough);
		ulong[] lights =
		[
			Light(new PointLight { Intensity = 60_000, Color = Color.Srgb(1, 0.5f, 0.2f) }, At(1, 0, 2)),
			Light(new DirectionalLight { Illuminance = 1500 }, Towards(-3, 1, 4)),
			Light(new SpotLight { Intensity = 60_000, Color = Color.Blue }, Towards(0, 2, 2)),
		];
		var sum = Vector3.Zero;
		foreach (var alone in lights)
		{
			foreach (var light in lights)
				Show(light, light == alone);
			Frame();
			Assert.NotEqual(Black, Pixel());
			sum += LinearOf(Pixel());
		}
		foreach (var light in lights)
			Show(light, true);
		Frame();
		ShowsLight(sum);
	}

	[GpuTheory]
	[InlineData(0.8f, 0)]
	[InlineData(0.3f, 1)]
	public void AmbientOnly(float roughness, float metallic)
	{
		var material = Rough with { PerceptualRoughness = roughness, Metallic = metallic };
		(Ambient.Color, Ambient.Brightness) = (Color.Srgb(1, 0.9f, 0.8f), 700);
		var wall = Wall(material);
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(material, n, v, Ambient.Color, 700)));
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(material, n, v, Ambient.Color, 700), 63, 0), 63, 0);

		// Without a reflection at all.
		(material.Reflectance, material.BaseColor, material.PerceptualRoughness) = (0, Color.Srgb(0.2f, 0.2f, 0.2f), 0.1f);
		Standard.GetMut(wall) = material;
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(material, n, v, Ambient.Color, 700), 63, 0), 63, 0);
	}

	[GpuFact]
	public void AmbientLightOnACameraReplacesTheGlobalOne()
	{
		Ambient.Brightness = 300;
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		World.Entity(other).Set(Msaa.Off).Set(new AmbientLight { Color = Color.Red, Brightness = 700 });
		Wall(Rough);
		Frame();
		ShowsLight(LightMath.Ambient(Rough, Vector3.UnitZ, Vector3.UnitZ, Color.White, 300), 16);
		ShowsLight(LightMath.Ambient(Rough, Vector3.UnitZ, Vector3.UnitZ, Color.Red, 700), 48);
	}

	[GpuTheory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void AmbientThatIsNoNumberIsNone(float brightness)
	{
		var (sun, at) = (new DirectionalLight { Illuminance = 3000 }, Towards(1, 1, 4));
		Wall(Rough);
		Light(sun, at);
		Ambient.Brightness = brightness;
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at)));

		// Its own is none then, and not the global one.
		Ambient.Brightness = 700;
		World.Entity(_camera).Set(new AmbientLight { Brightness = brightness });
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at)));
	}

	[GpuFact]
	public void EachCameraHasItsOwnExposure()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		World.Entity(other).Set(new Exposure { Ev100 = 10.7f });
		Wall(Rough);
		Light(new DirectionalLight { Illuminance = 3000 });
		Frame();
		var full = LightMath.Radiance(Rough, Vector3.UnitZ, Vector3.UnitZ, Vector3.Zero, new DirectionalLight { Illuminance = 3000 }, new Transform());
		ShowsLight(full, 16);
		ShowsLight(full / 2, 48);
	}

	// The direction to such a camera is the same everywhere, and for one that looks against the light it is the light's, turned around.
	[GpuFact]
	public void OrthographicCamera()
	{
		World.Entity(_camera).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(4) });
		var smooth = Rough with { PerceptualRoughness = 0.4f };
		var (sun, at) = (new DirectionalLight { Illuminance = 1500 }, Towards(1, 0, 4));
		Wall(smooth with { CullMode = CullMode.None });
		var light = Light(sun, at);
		Frame();
		var expected = LightMath.Radiance(smooth, Vector3.UnitZ, Vector3.UnitZ, Vector3.Zero, sun, at);
		ShowsLight(expected);
		ShowsLight(expected, 0, 63);

		World.Get<Transform>(light) = Towards(0, 0, -4);
		(Ambient.Brightness, var ambient) = (300, LightMath.Ambient(smooth, Vector3.UnitZ, Vector3.UnitZ, Color.White, 300));
		Frame();
		ShowsLight(ambient);
	}

	[GpuFact]
	public void UnlitIgnoresLights()
	{
		Wall(Unlit(Color.Srgb(0.2f, 0.4f, 0.6f)) with { Emissive = Vector3.One });
		Ambient.Brightness = 1000;
		Light(new DirectionalLight());
		Light(new PointLight(), At(0, 0, 2));
		Frame();
		var color = Color.Srgb(0.2f, 0.4f, 0.6f).ToLinear();
		ShowsLinear(color.X, color.Y, color.Z);
	}

	private ulong[] OneOfEach() =>
	[
		Light(new PointLight { Intensity = 100_000 }, At(0, 0, 3)),
		Light(new SpotLight { Intensity = 100_000 }, At(0, 0, 3)),
		Light(new DirectionalLight { Illuminance = 2000 }),
	];

	[GpuFact]
	public void HiddenLightIsDark()
	{
		Wall(Rough);
		foreach (var light in OneOfEach())
		{
			var parent = World.Entity().Set(new Transform()).Set(Visibility.Inherited).ID;
			World.AddChild(parent, light);
			Show(light, false);
		}
		Frame();
		Assert.Equal(Black, Pixel());
		foreach (var (_, visibility) in World.Query<Data<Visibility>, Without<Mesh3d>>())
			visibility.Ref = Visibility.Inherited;
		Frame();
		Assert.NotEqual(Black, Pixel());
		// By its parent.
		foreach (var (_, visibility) in World.Query<Data<Visibility>, Filter<Without<Mesh3d>, Without<Parent>>>())
			visibility.Ref = Visibility.Hidden;
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void LightOnAnotherLayerIsDark()
	{
		Wall(Rough);
		var lights = OneOfEach();
		foreach (var light in lights)
			World.Entity(light).Set(RenderLayers.Layer(1));
		Frame();
		Assert.Equal(Black, Pixel());
		foreach (var light in lights)
		{
			World.Entity(light).Set(new RenderLayers { Mask = 0b11 });
			Frame();
			Assert.NotEqual(Black, Pixel());
			World.Entity(light).Set(RenderLayers.Layer(1));
		}
	}

	[GpuFact]
	public void DespawnedLightIsDarkNextFrame()
	{
		Wall(Rough);
		var lights = OneOfEach();
		foreach (var light in lights)
			Show(light, false);
		foreach (var light in lights)
		{
			Show(light, true);
			Frame();
			Assert.NotEqual(Black, Pixel());
			World.Delete(light);
		}
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void LightsNoOneCanUseDoNotSpoilTheOthers()
	{
		Wall(Rough);
		var (sun, at) = (new DirectionalLight { Illuminance = 3000 }, Towards(1, 1, 4));
		Light(sun, at);
		foreach (var value in new[] { float.NaN, float.PositiveInfinity, 0 })
		{
			Light(new PointLight { Intensity = value }, At(0, 0, 2));
			Light(new PointLight(), At(0, 0, value == 0 ? float.NegativeInfinity : value));
			Light(new PointLight { Range = value == float.PositiveInfinity ? 1 : value }, At(0, 0, 3));
			Light(new PointLight { Radius = value == 0 ? -1 : value }, At(0, 0, 2));
			Light(new SpotLight { Radius = value == 0 ? -1 : value }, At(0, 0, 2));
			Light(new SpotLight(), At(0, 0, 3) with { Scale = new(value) });
			Light(new DirectionalLight { Illuminance = value });
			if (value != 0)
				Light(new DirectionalLight(), new Transform { Scale = new(value) });
		}
		Frame();
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(Rough, n, v, p, sun, at), 20, 20), 20, 20);
	}

	[GpuTheory]
	[InlineData(Tonemapping.None)]
	[InlineData(Tonemapping.Reinhard)]
	[InlineData(Tonemapping.ReinhardLuminance)]
	[InlineData(Tonemapping.AcesFitted)]
	[InlineData(Tonemapping.TonyMcMapface)]
	public void ToneCurves(Tonemapping curve)
	{
		World.Get<Tonemapping>(_camera) = curve;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.6f, 0.7f));
		var material = Standard.Add(new() { BaseColor = Color.Black });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material);
		foreach (var light in new[] { new Vector3(4), new(4, 1, 0.25f), new(0.1f, 0.2f, 0.3f), Vector3.Zero })
		{
			Standard.GetMut(material).Emissive = light;
			Frame();
			ShowsAbout(LightMath.Tone(curve, light + new Vector3(1e-9f)));
			var background = Color.Srgb(0.5f, 0.6f, 0.7f).ToLinear();
			ShowsLinear(background.X, background.Y, background.Z, 2, 2);
		}
	}

	// Far brighter than a camera with Hdr could keep: one without it does not, so the curve sees all of it.
	[GpuFact]
	public void BrightGoldKeepsItsColour()
	{
		World.Get<Tonemapping>(_camera) = Tonemapping.ReinhardLuminance;
		Wall(new() { BaseColor = Color.Srgb(1, 0.8f, 0.3f), Metallic = 1, PerceptualRoughness = 0 });
		// A metre from what the middle pixel shows, where that mirrors it.
		Light(new PointLight(), new() { Translation = OnWall(32, 32) + Vector3.Reflect(RayOf(32, 32), Vector3.UnitZ) });
		Frame();
		Assert.Equal((255, 247, 94, 255), Pixel()); // as before there was Hdr
	}

	// Light can be taken away, and what is less than none is none: the curve would turn it around.
	[GpuFact]
	public void LessThanNoLightIsBlack()
	{
		World.Get<Tonemapping>(_camera) = Tonemapping.Reinhard;
		Wall(new() { BaseColor = Color.Black, Emissive = new(-3) });
		Frame();
		Assert.Equal(Black, Pixel());
	}

	internal struct LitMaterial : IMaterial<LitMaterial>
	{
		public const string Shader = """
			#import tinyecs::pbr
			// A name that many shaders have.
			const PI = 3.0;
			@group(2) @binding(0) var<uniform> color: vec4f;
			@group(2) @binding(1) var<uniform> roughness_and_metallic: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				var pbr_input = pbr_input_new();
				pbr_input.material.base_color = color;
				pbr_input.material.perceptual_roughness = roughness_and_metallic.x;
				pbr_input.material.metallic = roughness_and_metallic.y;
				pbr_input.world_position = in.world_position;
				pbr_input.world_normal = in.world_normal;
				pbr_input.N = normalize(in.world_normal);
				pbr_input.V = calculate_view(in.world_position);
				return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
			}
			""";

		public Vector4 Color;
		public Vector4 RoughnessAndMetallic;

		public readonly AlphaMode AlphaMode => AlphaMode.Blend;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.Uniform(0, Color);
			builder.Uniform(1, RoughnessAndMetallic);
		}
	}

	[GpuFact]
	public void UserMaterialIsLit()
	{
		_h.App.AddPlugin(new MaterialPlugin<LitMaterial>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = "test::lit", Source = LitMaterial.Shader }),
		});
		World.Get<Tonemapping>(_camera) = Tonemapping.AcesFitted;
		Ambient.Brightness = 300;
		OneOfEach();
		var color = Color.Srgb(0.7f, 0.3f, 0.2f, 0.6f);
		var ball = Meshes.Add(Mesh.Sphere(1.5f));
		var standard = Spawn(ball, (StandardMaterial)color with { PerceptualRoughness = 0.4f, Metallic = 0.7f });
		var own = Spawn(ball, new LitMaterial { Color = color.ToLinear(), RoughnessAndMetallic = new(0.4f, 0.7f, 0, 0) });
		Show(own, false);
		Frame();
		var expected = Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64)).ToArray();
		Assert.True(expected.Distinct().Count() > 50);
		Show(own, true);
		Show(standard, false);
		Frame();
		Assert.Equal(expected, Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64)));
	}

	// As at the tip of a cone: lit as if they faced the camera.
	[GpuFact]
	public void MeshWithoutNormalsIsLit()
	{
		var mesh = Mesh.Rectangle(6, 6);
		mesh.Normals = new Vector3[mesh.Positions.Length];
		var smooth = new StandardMaterial { BaseColor = Color.Srgb(0.4f, 0.4f, 0.4f), Metallic = 1, PerceptualRoughness = 0.2f };
		Spawn(Meshes.Add(mesh), smooth);
		Ambient.Brightness = 700;
		Frame();
		ShowsLight(LightMath.Ambient(smooth, Vector3.UnitZ, Vector3.UnitZ, Color.White, 700));
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void LitConeHasNoSpecks(Msaa msaa)
	{
		World.Entity(_camera).Set(msaa);
		var white = Standard.Add(Unlit(Color.White));
		var lit = Standard.Add(new() { PerceptualRoughness = 1 });
		var cone = Spawn(Meshes.Add(Mesh.Cone(1, 2)), white);
		// Side on, from a little above, and onto the tip; the last one in the middle of a pixel.
		var (pixel, half) = (2 * 5 * MathF.Tan(MathF.PI / 8) / 64, 0.5f);
		foreach (var (pitch, x) in new[] { (0, 0), (0, half * pixel), (0.4f, 0), (0.9f, 0.3f * pixel), (MathF.PI / 2, 0), (MathF.PI / 2, half * pixel) })
		{
			var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
			World.Get<Transform>(cone) = new() { Rotation = rotation, Translation = new Vector3(x, x, 0) - (pitch > 1 ? Vector3.Zero : Vector3.Transform(Vector3.UnitY, rotation) * 0.5f) };
			World.Get<MeshMaterial3d<StandardMaterial>>(cone).Material = white;
			Frame();
			var covered = Enumerable.Range(0, 64 * 64).Select(i => LinearOf(Pixel(i % 64, i / 64)).X).ToArray();

			// The light comes from the camera: what shows its side is lit, more or less.
			var sun = Light(new DirectionalLight { Illuminance = 2500 });
			World.Get<MeshMaterial3d<StandardMaterial>>(cone).Material = lit;
			Frame();
			World.Delete(sun);
			for (var i = 0; i < covered.Length; i++)
			{
				if (covered[i] < 0.2f)
					continue;
				var light = LinearOf(Pixel(i % 64, i / 64)) / covered[i];
				Assert.True(light.X is > 0.03f and < 0.95f, $"{msaa}, pitch {pitch}, x {x}: ({i % 64}, {i / 64}) is {light.X}, {covered[i]} of it covered");
			}
		}
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		Ambient.Brightness = 80;
		SpawnCamera(LookingFrom(5, 1, 0), 1, new() { Width = 20, Height = 20 });
		var ball = Meshes.Add(Mesh.Sphere(0.3f, 3));
		var material = Standard.Add(new() { NormalMapTexture = Picture(1, 1, 128, 128, 255, 255) }); // has no tangents to go with it
		for (var i = 0; i < 20; i++)
			Spawn(ball, material, At(i % 5 - 2, i / 5 - 2, 0));
		// More than there is room for, so that all of the choice runs.
		var points = Enumerable.Range(0, 80).Select(i => Light(new PointLight { Intensity = 1000 }, At(i % 9 - 4, i / 9 - 4, 1))).ToArray();
		World.Entity(points[70]).Set(new RenderLayers());
		World.Entity(Light(new SpotLight { Intensity = 1000 }, At(0, 0, 2))).Set(new RenderLayers());
		var suns = Enumerable.Range(0, 6).Select(i => Light(new DirectionalLight { Illuminance = 100, ShadowMapsEnabled = i < 2 })).ToArray();
		var spots = Enumerable.Range(0, 4).Select(i => Light(new SpotLight { Intensity = 1000, ShadowMapsEnabled = true }, At(i - 2, 0, 4.8f))).ToArray();
		// Some of the maps see them, no camera does.
		var casters = new[] { AlphaMode.Opaque, AlphaMode.Mask(0.5f), AlphaMode.Blend }.Select(mode => Spawn(ball, new StandardMaterial { AlphaMode = mode }, At(0, 30, 0))).ToArray();
		World.Entity(casters[0]).Set<NotShadowReceiver>();
		World.Entity(Spawn(ball, material)).Set<NotShadowCaster>();
		ulong[] movers = [.. spots, .. casters];
		var frame = 0;

		void Update()
		{
			frame++;
			for (var i = 0; i < points.Length; i++)
				World.Get<Transform>(points[i]).Translation.X += frame % 2 == 0 ? 0.1f : -0.1f;
			// They come and go: hidden, out of reach, on no layer. (To spawn one is garbage in itself, as for any entity.)
			for (var i = 0; i < 30; i++)
			{
				World.Get<Visibility>(points[i]) = frame % 3 == 0 ? Visibility.Hidden : Visibility.Inherited;
				World.Get<PointLight>(points[30 + i]).Range = frame % 4 == 0 ? 0 : 20;
			}
			// More of them than there are cubes, and then fewer.
			for (var i = 0; i < 10; i++)
				World.Get<PointLight>(points[40 + i]).ShadowMapsEnabled = frame % 6 != 0 || i < 3;
			foreach (var mover in movers)
				World.Get<Transform>(mover).Translation.X += frame % 2 == 0 ? 0.1f : -0.1f;
			World.Get<SpotLight>(spots[0]).ShadowMapsEnabled = frame % 3 != 0;
			World.Get<DirectionalLight>(suns[1]).ShadowMapsEnabled = frame % 7 != 0;
			World.Get<RenderLayers>(points[70]).Mask = frame % 2 == 0 ? 0u : 1;
			World.Get<Visibility>(suns[0]) = frame % 5 == 0 ? Visibility.Hidden : Visibility.Inherited;
			_h.App.Update();
		}

		_h.App.Update();
		for (var i = 0; i < 60; i++)
			Update();
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 50; i++)
				Update();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
		Assert.True(_h.Render.App.GetResource<ShadowMaps>().Views.Count > 50);
		Assert.Equal(6, _h.Errors.Count); // too many of both for each camera, the mesh without tangents, and too many cubes
	}

	[GpuFact]
	public void LightsAreInOrder()
		=> Assert.DoesNotContain(_h.App.FindAmbiguities(), a => a.ToString()!.Contains("Light"));

	private void Show(ulong entity, bool shown) => World.Entity(entity).Set(shown ? Visibility.Inherited : Visibility.Hidden);
}
