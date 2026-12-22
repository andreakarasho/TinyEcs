using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A cube in front of a white wall, lit from its left: its shadow is to the right of the middle, clear of the cube itself.</summary>
public class ShadowTests : LitScene
{
	private static readonly StandardMaterial s_white = new() { PerceptualRoughness = 1 };
	// Where the light goes through the middle of the cube to.
	private static readonly Vector3 s_shadow = new(0.4f, 0, 0), s_beside = new(0.4f, 1.2f, 0);
	private static readonly Vector3 s_toLight = Vector3.Normalize(new(-1, 0, 1));
	private static readonly Transform s_light = LightAt(s_shadow);
	private static readonly DirectionalLight s_sun = new() { Illuminance = 2500, ShadowMapsEnabled = true };
	private static readonly SpotLight s_spot = new() { Intensity = 300_000, ShadowMapsEnabled = true };

	private readonly ulong _wall;

	public ShadowTests() => _wall = Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), s_white);

	private ShadowMaps Maps => _h.Render.App.GetResource<ShadowMaps>();

	private static Transform LightAt(Vector3 target) => new Transform { Translation = target + s_toLight * 5.6f }.LookingAt(target, Vector3.UnitY);

	/// <summary>Between the light and a point of the wall.</summary>
	private static Transform Between(Vector3 target, float distance = 1.4f) => new Transform { Translation = target + s_toLight * distance };

	private static Transform Small(Transform transform) => transform with { Scale = new(0.6f) };

	private ulong Caster(StandardMaterial? material = null) => Cube(material ?? s_white, Small(Between(s_shadow)));

	/// <summary>A square of 0.8 that faces the light.</summary>
	private static Transform Facing(Vector3 target) => (Between(target) with { Scale = new(0.8f) }).LookingAt(target, Vector3.UnitY);

	private static (int X, int Y) PixelOf(Vector3 onWall)
	{
		var half = 5 * MathF.Tan(MathF.PI / 8);
		return ((int)((onWall.X / half + 1) * 32), (int)((1 - onWall.Y / half) * 32));
	}

	private void IsDark(Vector3 onWall)
	{
		var (x, y) = PixelOf(onWall);
		Assert.Equal((onWall, Black), (onWall, Pixel(x, y)));
	}

	private void IsLit(Vector3 onWall, bool bySpot = false)
	{
		var (x, y) = PixelOf(onWall);
		ShowsLight(OfWall((n, v, p) => bySpot ? LightMath.Radiance(s_white, n, v, p, s_spot, s_light) : LightMath.Radiance(s_white, n, v, p, s_sun, s_light), x, y), x, y);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void CubeCastsAShadow(bool isSpot)
	{
		var cube = Caster();
		if (isSpot)
			Light(s_spot, s_light);
		else
			Light(s_sun, s_light);
		Frame();
		IsDark(s_shadow);
		IsDark(s_shadow + new Vector3(0.3f, 0.15f, 0));
		IsLit(s_beside, isSpot);
		IsLit(-s_beside, isSpot);
		World.Delete(cube);
		Frame();
		IsLit(s_shadow, isSpot);
	}

	[GpuFact]
	public void NoShadowWithoutShadowMapsEnabled()
	{
		Caster();
		Light(s_sun with { ShadowMapsEnabled = false }, s_light);
		Frame();
		IsLit(s_shadow);
		Assert.Equal((1, 0), (Maps.Flat.Size, Maps.Views.Count));
	}

	[GpuFact]
	public void NotShadowCasterCastsNone()
	{
		World.Entity(Caster()).Set<NotShadowCaster>();
		Light(s_sun, s_light);
		Frame();
		IsLit(s_shadow);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void NotShadowReceiverStaysLit(bool isSpot)
	{
		Caster();
		if (isSpot)
			Light(s_spot, s_light);
		else
			Light(s_sun, s_light);
		World.Entity(_wall).Set<NotShadowReceiver>();
		Frame();
		IsLit(s_shadow, isSpot);
		World.Entity(_wall).Unset<NotShadowReceiver>();
		Frame();
		IsDark(s_shadow);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void CasterOutsideTheViewStillCasts(bool isSpot)
	{
		var cube = Cube(s_white, Small(Between(s_shadow, 3.2f)));
		if (isSpot)
			Light(s_spot, s_light);
		else
			Light(s_sun, s_light);
		Frame();
		Assert.False(World.Get<ViewVisibility>(cube).Value);
		IsDark(s_shadow);
		IsLit(s_beside, isSpot);

		World.Entity(cube).Set(Visibility.Hidden);
		Frame();
		IsLit(s_shadow, isSpot);
	}

	// Its bounds are 30 m below what its shader draws: out of the spot light and of the first cascade.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void NoFrustumCullingCastsOutsideItsBounds(bool isSpot)
	{
		UseTestMaterial();
		var at = Small(Between(s_shadow));
		at.Translation.Y -= 30;
		var cube = Spawn(Meshes.Add(Mesh.Cuboid()), new TestMaterial { Up = 50 }, at);
		if (isSpot)
			Light(s_spot, s_light);
		else
			Light(s_sun, s_light);
		Frame();
		IsLit(s_shadow, isSpot);
		World.Entity(cube).Set<NoFrustumCulling>();
		Frame();
		IsDark(s_shadow);
	}

	// A cube before the wall in four colours of light, each from another side: every shadow lies on the side away from its light.
	[GpuFact]
	public void EachLightHasItsOwnMaps()
	{
		Cube(s_white, At(0, 0, 1) with { Scale = new(0.3f) });
		var suns = new[] { (Color.Red, At(-3, 0, 3)), (Color.Green, At(3, 0, 3)) }
			.Select(sun => (Light: s_sun with { Color = sun.Item1 }, At: sun.Item2.LookingAt(Vector3.Zero, Vector3.UnitY))).ToArray();
		var spots = new[] { (Color.Blue, At(0, 3, 3)), (Color.White, At(0, -3, 3)) }
			.Select(spot => (Light: s_spot with { Color = spot.Item1, Intensity = 100_000 }, At: spot.Item2.LookingAt(Vector3.Zero, Vector3.UnitX))).ToArray();
		foreach (var (light, at) in suns)
			Light(light, at);
		foreach (var (light, at) in spots)
			Light(light, at);
		Frame();
		Assert.Equal(10, Maps.Views.Count);
		var places = new Vector3[] { new(1, 0, 0), new(-1, 0, 0), new(0, -1.5f, 0), new(0, 1.5f, 0), new(1.3f, 1.3f, 0) };
		for (var dark = 0; dark < places.Length; dark++)
		{
			var (x, y) = PixelOf(places[dark]);
			ShowsLight(OfWall((n, v, p) =>
			{
				var sum = Vector3.Zero;
				for (var i = 0; i < 4; i++)
				{
					if (i != dark)
						sum += i < 2 ? LightMath.Radiance(s_white, n, v, p, suns[i].Light, suns[i].At) : LightMath.Radiance(s_white, n, v, p, spots[i - 2].Light, spots[i - 2].At);
				}
				return sum;
			}, x, y), x, y);
		}
	}

	// All of the wall is 5 m away. Off the surface by some pixels of the map: in the first cascade that is a few centimetres, in the second, with its far larger
	// pixels, past the cube. So the first says dark and the second lit.
	[GpuTheory]
	[InlineData(6.5f, 0)] // before the overlap
	[InlineData(5.2f, 0.8077f)] // from 4.16 to 5.2: at 5 the second counts so much
	[InlineData(6, 0.1667f)]
	[InlineData(4.9f, 1)]
	public void CascadesGoOverIntoEachOther(float bound, float second)
	{
		Caster();
		var light = Light(s_sun with { ShadowNormalBias = 10 }, s_light);
		World.Entity(light).Set(new CascadeShadowConfig { Bounds = [bound, 500], OverlapProportion = 0.2f, MinimumDistance = 0.1f });
		Frame();
		var (x, y) = PixelOf(s_shadow);
		ShowsAbout(OfWall((n, v, p) => LightMath.Radiance(s_white, n, v, p, s_sun, s_light), x, y) * second, x, y);
	}

	[GpuFact]
	public void PastTheLastCascadeIsNoShadow()
	{
		Caster();
		var light = Light(s_sun, s_light);
		foreach (var bounds in new[] { [5.1f], new[] { 3, 5.1f } })
		{
			World.Entity(light).Set(new CascadeShadowConfig { Bounds = bounds, OverlapProportion = 0.2f, MinimumDistance = 0.1f });
			Frame();
			IsDark(s_shadow); // not gone over into nothing
			bounds[^1] = 4.9f;
			Frame();
			IsLit(s_shadow);
			IsLit(s_beside);
		}
	}

	// It is moved off the side that is seen. Off the other one it would be behind itself.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void BackOfADoubleSidedWallHasNoAcne(bool isSpot)
	{
		World.Delete(_wall);
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), s_white with { DoubleSided = true, CullMode = CullMode.None },
			new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) });
		if (isSpot)
			Light(s_spot with { ShadowNormalBias = 30 }, s_light);
		else
			Light(s_sun with { ShadowNormalBias = 30 }, s_light);
		Frame();
		foreach (var at in new[] { s_shadow, s_beside, -s_beside })
			IsLit(at, isSpot);
	}

	[GpuFact]
	public void CasterBehindTheLightsNearPlaneStillCasts()
	{
		// As far as the near plane is moved for a GPU that cannot do without.
		Cube(s_white, Small(Between(s_shadow, RenderHarness.Device.CanClampDepth ? 2000 : 900)));
		Light(s_sun, s_light);
		Frame();
		IsDark(s_shadow);
		IsLit(s_beside);
	}

	[GpuFact]
	public void MovedCasterAndMovedLightNextFrame()
	{
		var up = new Vector3(0, 1.2f, 0);
		var cube = Caster();
		var light = Light(s_spot, s_light);
		Frame();
		IsDark(s_shadow);

		World.Get<Transform>(cube).Translation += up;
		Frame();
		IsDark(s_shadow + up);
		IsLit(s_shadow, bySpot: true);

		World.Get<Transform>(light).Translation += up * 2;
		World.Get<Transform>(light) = World.Get<Transform>(light).LookingAt(s_shadow, Vector3.UnitY);
		Frame();
		// The cube is a quarter of the way from the wall to the light: 1.2 * 4 / 3 - 2.4 / 3.
		IsDark(s_shadow + up * 2 / 3);
		Assert.NotEqual(Black, Pixel(PixelOf(s_shadow + up * 1.6f).X, PixelOf(s_shadow + up * 1.6f).Y));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void LightSwitchedOffHiddenOrDespawnedLeavesNoShadow(bool isSpot)
	{
		Caster();
		var light = isSpot ? Light(s_spot, s_light) : Light(s_sun, s_light);
		void Frames(bool isDark)
		{
			Frame();
			if (isDark)
				IsDark(s_shadow);
			else
				IsLit(s_shadow, isSpot);
		}
		void Switch(bool on)
		{
			if (isSpot)
				World.Get<SpotLight>(light).ShadowMapsEnabled = on;
			else
				World.Get<DirectionalLight>(light).ShadowMapsEnabled = on;
		}
		Frames(true);
		Switch(false);
		Frames(false);
		Switch(true);
		Frames(true);

		// Another one that casts none shows whether something is left of the first.
		if (isSpot)
			Light(s_spot with { ShadowMapsEnabled = false }, s_light);
		else
			Light(s_sun with { ShadowMapsEnabled = false }, s_light);
		World.Entity(light).Set(Visibility.Hidden);
		Frames(false);
		World.Entity(light).Set(Visibility.Inherited);
		Frames(false); // of the two, in the shadow of one
		World.Delete(light);
		Frames(false);
		Assert.Empty(Maps.Views);
	}

	// A mistake in a shadow pass drops the whole frame.
	private sealed class Bungler : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.SetPipeline(default);
	}

	[GpuFact]
	public void DroppedFrameLeavesNoStaleMap()
	{
		var isWrong = false;
		var number = Phases.AddDrawer(new Bungler());
		_h.Render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			if (isWrong)
				phases.Value[1].Opaque.Add(new() { Drawer = number });
		}).InStage(RenderSteps.Queue).Build();
		var up = new Vector3(0, 1.2f, 0);
		var cube = Caster();
		Light(s_sun, s_light);
		Frame();
		IsDark(s_shadow);

		World.Get<Transform>(cube).Translation += up;
		isWrong = true;
		_h.Frame();
		Assert.Equal("shadow pass", Assert.Single(_h.Errors).Source);
		IsDark(s_shadow); // still the last picture

		isWrong = false;
		_h.Frame();
		Assert.Single(_h.Errors);
		IsLit(s_shadow);
		IsDark(s_shadow + up);
	}

	[GpuFact]
	public void MapsAreGivenBackWhenNothingCasts()
	{
		var light = Light(s_sun, s_light);
		Frame();
		Assert.Equal((2048, 4), (Maps.Flat.Size, Maps.Views.Count));
		World.Get<DirectionalLight>(light).ShadowMapsEnabled = false;
		var spot = Light(s_spot, s_light);
		Caster();
		World.Entity(light).Set(Visibility.Hidden);
		for (var i = 0; i < 61; i++)
		{
			Frame();
			IsDark(s_shadow); // also with a smaller texture
			IsLit(s_beside, bySpot: true);
		}
		World.Delete(spot);
		for (var i = 0; i < 61; i++)
			Frame();
		Assert.Equal((1, 0), (Maps.Flat.Size, Maps.Views.Count));
	}

	[GpuFact]
	public void RemovedMeshAndMaterialLeaveNoShadow()
	{
		Light(s_sun, s_light);
		var cube = Caster();
		Frame();
		IsDark(s_shadow);
		Meshes.Remove(World.Get<Mesh3d>(cube).Mesh);
		Frame();
		IsLit(s_shadow);

		var image = Picture(1, 1, 255, 255, 255, 255);
		cube = Caster(s_white with { AlphaMode = AlphaMode.Mask(0.5f), BaseColorTexture = image });
		Frame();
		IsDark(s_shadow);
		_h.Images.Remove(image);
		Frame();
		IsLit(s_shadow);

		cube = Caster();
		Frame();
		IsDark(s_shadow);
		Standard.Remove(World.Get<MeshMaterial3d<StandardMaterial>>(cube).Material);
		Frame();
		IsLit(s_shadow);
	}

	[GpuTheory]
	[InlineData(false, 0)]
	[InlineData(false, 45)]
	[InlineData(false, 80)]
	[InlineData(true, 0)]
	[InlineData(true, 45)]
	[InlineData(true, 80)]
	public void FlatPlaneHasNoAcne(bool isSpot, float degrees)
	{
		var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
		var at = new Transform { Translation = new Vector3(sin, 0, cos) * 6 }.LookingAt(Vector3.Zero, Vector3.UnitY);
		var sun = s_sun with { Illuminance = MathF.Min(2500 / cos, 5000) };
		if (isSpot)
			Light(s_spot, at);
		else
			Light(sun, at);
		Frame();
		for (var i = 0; i < 64 * 64; i++)
		{
			var (x, y) = (i % 64, i / 64);
			ShowsAbout(OfWall((n, v, p) => isSpot ? LightMath.Radiance(s_white, n, v, p, s_spot, at) : LightMath.Radiance(s_white, n, v, p, sun, at), x, y), x, y);
		}
	}

	// Moved past the cube towards the light, the wall is no longer in its shadow.
	[GpuFact]
	public void DepthBiasIsInMetres()
	{
		Caster();
		var (sun, spot) = (Light(s_sun, s_light), Light(s_spot, s_light));
		foreach (var (hidden, shown) in new[] { (spot, sun), (sun, spot) })
		{
			World.Entity(hidden).Set(Visibility.Hidden);
			World.Entity(shown).Set(Visibility.Inherited);
			World.Get<SpotLight>(spot).ShadowDepthBias = World.Get<DirectionalLight>(sun).ShadowDepthBias = 0.8f;
			Frame();
			IsDark(s_shadow);
			World.Get<SpotLight>(spot).ShadowDepthBias = World.Get<DirectionalLight>(sun).ShadowDepthBias = 2;
			Frame();
			IsLit(s_shadow, bySpot: shown == spot);
		}
	}

	// Along a floor of 160 m: through all four cascades, and out of the last.
	[GpuFact]
	public void FloorHasNoAcneAndNoSeams()
	{
		World.Delete(_wall);
		Spawn(Meshes.Add(Mesh.Plane3d(1000, 1000)), s_white);
		World.Get<Transform>(_camera) = At(0, 1.8f, 0).LookingAt(new(0, 0, -12), Vector3.UnitY);
		foreach (var light in new[] { new Vector3(0, 1, 0), new(0.3f, 1, 0.5f), new(2, 1, 1), new(0, 1, -4) })
		{
			var at = Towards(light.X, light.Y, light.Z);
			var sun = Light(s_sun, at);
			Frame();
			var shadowed = Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64)).ToArray();
			World.Get<DirectionalLight>(sun).ShadowMapsEnabled = false;
			Frame();
			var lit = Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64)).ToArray();
			World.Delete(sun);
			Assert.True(lit.Count(p => p.R > 20) > 32 * 64);
			for (var i = 0; i < lit.Length; i++)
				Assert.True(Math.Abs(lit[i].R - shadowed[i].R) <= 3, $"light {light}, ({i % 64}, {i / 64}): {lit[i]} without shadows, {shadowed[i]} with them");
		}
	}

	// A cube of 1 m on the ground, lit from behind: its dark side goes over into its shadow.
	[GpuTheory]
	[InlineData(1, false)]
	[InlineData(0.3f, false)]
	[InlineData(3, false)]
	[InlineData(1, true)]
	public void ShadowTouchesItsCube(float height, bool isSpot)
	{
		World.Delete(_wall);
		using var h = new RenderHarness(512, 512, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var world = h.App.GetWorld();
		var (meshes, materials) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		var white = new MeshMaterial3d<StandardMaterial> { Material = materials.Add(s_white) };
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = meshes.Add(Mesh.Plane3d(20, 20)) }).Set(white);
		world.Entity().Set(At(0, 0.5f, 0)).Set(new Mesh3d { Mesh = meshes.Add(Mesh.Cuboid()) }).Set(white);
		world.Entity().Set(At(0, 1.2f, 3.2f).LookingAt(new(0, 0, 0.5f), Vector3.UnitY)).Set(Tonemapping.None).Set(Msaa.Off).Set(new Camera3d())
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		var light = world.Entity().Set(Towards(0, 4, -4 / height));
		if (isSpot)
			light.Set(s_spot);
		else
			light.Set(s_sun);
		h.Frame();
		Assert.Empty(h.Errors);
		for (var x = 200; x <= 312; x += 16)
		{
			// From the dark side of the cube down to well into the shadow, the foot in the middle.
			var bright = Enumerable.Range(220, 50).Count(y => h.Pixel(x, y).R > 10);
			Assert.True(bright <= 2, $"{bright} bright pixels at the foot of the cube, at {x}");
			Assert.True(h.Pixel(20, 256).R > 10);
		}
	}

	[GpuFact]
	public void MaskCastsAShadowWithHoles()
	{
		// Its left half has no alpha.
		var image = Picture(2, 1, 255, 255, 255, 0, 255, 255, 255, 255);
		var caster = Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), s_white with { AlphaMode = AlphaMode.Mask(0.5f), BaseColorTexture = image }, Facing(s_shadow));
		Light(s_sun, s_light);
		Frame();
		IsDark(s_shadow + new Vector3(0.25f, 0, 0));
		IsLit(s_shadow - new Vector3(0.25f, 0, 0));

		// The halves changed over.
		Standard.GetMut(World.Get<MeshMaterial3d<StandardMaterial>>(caster).Material).UvTransform = new(-1, 0, 0, 1, 1, 0);
		Frame();
		IsLit(s_shadow + new Vector3(0.25f, 0, 0));
		IsDark(s_shadow - new Vector3(0.25f, 0, 0));
	}

	[GpuFact]
	public void BlendCastsWhereAlphaIsAtLeast005()
	{
		var material = Standard.Add(s_white);
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), material, Facing(s_shadow));
		Light(s_sun, s_light);
		foreach (var mode in new[] { AlphaMode.Blend, AlphaMode.Add, AlphaMode.Premultiplied })
		{
			foreach (var (alpha, casts) in new[] { (0.04f, false), (0.06f, true) })
			{
				Standard.GetMut(material) = s_white with { AlphaMode = mode, BaseColor = Color.Srgb(1, 1, 1, alpha) };
				Frame();
				if (casts)
					IsDark(s_shadow);
				else
					IsLit(s_shadow);
			}
		}
	}

	private struct TestMaterial : IMaterial<TestMaterial>
	{
		public float Up;
		public AlphaMode AlphaMode { readonly get; set; }
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Up);
	}

	private void UseTestMaterial(string? prepass = null)
	{
		_h.App.AddPlugin(new MaterialPlugin<TestMaterial>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = "test::fragment", Source = """
				#import tinyecs::mesh3d
				@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return apply_alpha_mode(vec4f(1)); }
				""" }),
			VertexShader = _h.Shaders.Add(new() { ImportName = "test::vertex", Source = """
				#import tinyecs::mesh3d
				@group(2) @binding(0) var<uniform> up: f32;
				@vertex fn vertex(in: VertexInput) -> VertexOutput {
					var moved = in;
					moved.position.y += up;
					return mesh3d_vertex(moved);
				}
				""" }),
			PrepassFragmentShader = prepass is null ? default : _h.Shaders.Add(new() { ImportName = "test::prepass", Source = prepass }),
		});
	}

	[GpuFact]
	public void VertexShaderMovesTheShadowToo()
	{
		UseTestMaterial();
		Spawn(Meshes.Add(Mesh.Cuboid()), new TestMaterial { Up = 2 }, Small(Between(s_shadow)));
		Light(s_sun, s_light);
		Frame();
		IsLit(s_shadow);
		IsDark(s_shadow + new Vector3(0, 1.2f, 0));
	}

	[GpuFact]
	public void PrepassFragmentShaderDiscards()
	{
		UseTestMaterial("""
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) {
				if (in.uv.x < 0.5) {
					discard;
				}
			}
			""");
		var material = Materials<TestMaterial>().Add(new() { AlphaMode = AlphaMode.Blend });
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), material, Facing(s_shadow));
		Light(s_sun, s_light);
		var left = s_shadow - new Vector3(0.25f, 0, 0);
		Frame();
		IsDark(s_shadow + new Vector3(0.25f, 0, 0));
		IsLit(left);

		// Nothing of an opaque one is left out, as in Bevy.
		Materials<TestMaterial>().GetMut(material).AlphaMode = AlphaMode.Opaque;
		Frame();
		IsDark(left);
	}

	// Without the shader all of it casts.
	[GpuFact]
	public void MaterialWithoutPrepassShaderCastsWhole()
	{
		UseTestMaterial();
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), new TestMaterial { AlphaMode = AlphaMode.Mask(0.5f) }, Facing(s_shadow));
		Light(s_sun, s_light);
		Frame();
		IsDark(s_shadow);
	}

	[GpuFact]
	public void MirroredCasterCasts()
	{
		var quad = Meshes.Add(Mesh.Rectangle(1, 1));
		var caster = Spawn(quad, s_white, Facing(s_shadow));
		Light(s_sun, s_light);
		Light(s_spot, s_light);
		foreach (var scale in new[] { new Vector3(0.8f), new(-0.8f, 0.8f, 0.8f), new(0.8f, -0.8f, 0.8f), new(-0.8f, 1.6f, 0.3f) })
		{
			World.Get<Transform>(caster).Scale = scale;
			Frame();
			Assert.Equal((scale, Black), (scale, Pixel(PixelOf(s_shadow).X, PixelOf(s_shadow).Y)));
		}
		// Its back is not drawn: nothing.
		World.Get<Transform>(caster).Scale = new(0.8f);
		World.Get<Transform>(caster).Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
		Frame();
		Assert.NotEqual(Black, Pixel(PixelOf(s_shadow).X, PixelOf(s_shadow).Y));
	}

	[GpuFact]
	public void TwoCamerasEachWithTheirCascades()
	{
		// The same scene once more, 500 m away, for the right half of the picture. Its cube is higher.
		var away = new Vector3(500, 0, 0);
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		World.Entity(SpawnCamera(new() { Translation = Eye + away }, 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), s_white, new() { Translation = away });
		Caster();
		var up = new Vector3(0, 1.2f, 0);
		Cube(s_white, Small(Between(s_shadow + up + away)));
		Light(s_sun, s_light);
		Frame();
		var (x, y) = PixelOf(s_shadow);
		var (_, high) = PixelOf(s_shadow + up);
		x -= 16;
		Assert.Equal((Black, Black), (Pixel(x, y), Pixel(x + 32, high)));
		Assert.True(Pixel(x, high).R > 100 && Pixel(x + 32, y).R > 100);
	}

	[GpuFact]
	public void LayersSelectTheCasters()
	{
		RenderLayers both = new() { Mask = 3 };
		World.Entity(_camera).Set(both);
		World.Entity(_wall).Set(both);
		var cube = Caster();
		var light = Light(s_sun, s_light);
		World.Entity(cube).Set(RenderLayers.Layer(1));
		Frame();
		IsLit(s_shadow);
		World.Entity(light).Set(both);
		Frame();
		IsDark(s_shadow);
		// Also where the camera does not see the cube.
		World.Entity(_camera).Set(RenderLayers.Layer(0));
		Frame();
		IsDark(s_shadow);
	}

	[GpuFact]
	public void HardwareAndGaussian()
	{
		Frame();
		Assert.Equal(ShadowFilteringMethod.Gaussian, World.Get<ShadowFilteringMethod>(_camera));
		// A map as coarse that its pixels can be told.
		_h.App.GetResource<DirectionalLightShadowMap>().Size = 256;
		Cube(s_white, Between(s_shadow) with { Scale = new(0.6f, 2, 0.6f) });
		Light(s_sun, s_light);
		int WidthOfEdge(ShadowFilteringMethod method)
		{
			World.Entity(_camera).Set(method);
			Frame();
			var row = Enumerable.Range(0, 64).Select(x => Pixel(x, PixelOf(s_shadow).Y).R).ToArray();
			var full = row[62];
			Assert.True(full > 100);
			Assert.Equal(0, row[PixelOf(s_shadow).X]);
			return row[PixelOf(s_shadow).X..].Count(r => r > 3 && r < full - 3);
		}
		var (hardware, gaussian) = (WidthOfEdge(ShadowFilteringMethod.Hardware2x2), WidthOfEdge(ShadowFilteringMethod.Gaussian));
		Assert.True(hardware > 0 && gaussian > hardware, $"{hardware} pixels, and {gaussian} with Gaussian");

		// Each camera has its own: this one draws over the first.
		var second = SpawnCamera(World.Get<Transform>(_camera), 1);
		World.Entity(second).Set(Msaa.Off).Set(ShadowFilteringMethod.Gaussian);
		Assert.Equal(gaussian, WidthOfEdge(ShadowFilteringMethod.Hardware2x2));
		World.Entity(second).Set(ShadowFilteringMethod.Hardware2x2);
		Assert.Equal(hardware, WidthOfEdge(ShadowFilteringMethod.Gaussian));
	}

	// The edge of something large behind the camera, in a map whose pixels are 14 pixels of the picture wide.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void GaussianHasNoStepsWithinAnEdge(bool isAcross)
	{
		_h.App.GetResource<DirectionalLightShadowMap>().Size = 16;
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), s_white, isAcross ? At(-10, 0, 8) : At(0, -10, 8));
		var at = Towards(0, 0, 1);
		var sun = s_sun with { ShadowNormalBias = 0, ShadowDepthBias = 0.5f, Illuminance = 1500 };
		Light(sun, at);
		Frame();
		var light = Enumerable.Range(0, 64).Select(i =>
		{
			var (x, y) = isAcross ? (i, 32) : (32, 63 - i);
			return LinearOf(Pixel(x, y)).X / OfWall((n, v, p) => LightMath.Radiance(s_white, n, v, p, sun, at), x, y).X;
		}).ToArray();
		Assert.True(light[0] < 0.2f && light[^1] > 0.8f, string.Join(' ', light));
		// The bell gives a pixel of the map a third of the light at most.
		for (var i = 1; i < 64; i++)
			Assert.True(light[i] - light[i - 1] is > -0.02f and < 0.05f, $"at {i}: {string.Join(' ', light)}");
	}

	[GpuFact]
	public void NinthSpotLightShinesWithoutShadow()
	{
		// Each a little farther from the camera than the last, all along the same line.
		var line = Vector3.Normalize(s_light.Translation - s_shadow);
		var lights = new List<ulong>();
		var spot = s_spot with { Range = 100 };
		for (var i = 8; i >= 0; i--)
			lights.Add(Light(spot, s_light with { Translation = s_light.Translation + line * i }));
		Caster();
		_h.Frame();
		var error = Assert.Single(_h.Errors);
		Assert.Equal(("lights", "More than 8 spot lights in view have shadow maps: only the 8 nearest to a camera cast shadows."), (error.Source, error.Error.Message));
		Assert.Equal(8, Maps.Views.Count);
		var (x, y) = PixelOf(s_shadow);
		// The shadows of the eight nearest: what is left is the light of the farthest.
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(s_white, n, v, p, spot, s_light with { Translation = s_light.Translation + line * 8 }), x, y), x, y);
		_h.Frame();
		Assert.Single(_h.Errors);

		// It was the farthest.
		World.Delete(lights[0]);
		_h.Frame();
		Assert.Equal(Black, Pixel(x, y));
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void MapSizeChangesWhilePlaying()
	{
		var map = _h.App.GetResource<DirectionalLightShadowMap>();
		Assert.Equal(2048, map.Size);
		Caster();
		Light(s_sun, s_light);
		Light(s_spot, s_light);
		foreach (var size in new[] { 512, 2048 })
		{
			map.Size = size;
			Frame();
			IsDark(s_shadow);
			Assert.Equal(size, Maps.Flat.Size);
		}
		var reported = 0;
		foreach (var size in new[] { 0, 100_000, -1 })
		{
			map.Size = size;
			_h.Frame();
			_h.Frame();
			Assert.Equal(++reported, _h.Errors.Count);
			Assert.Contains($"{size}", _h.Errors[^1].Error.Message);
			Assert.True(Pixel(PixelOf(s_shadow).X, PixelOf(s_shadow).Y).R > 100);
		}
		map.Size = 1024;
		_h.Frame();
		IsDark(s_shadow);
		Assert.Equal(reported, _h.Errors.Count);
	}

	[GpuFact]
	public void LightsAndConfigsNoOneCanUseCastNothing()
	{
		Caster();
		var good = Light(s_sun, s_light);
		foreach (var config in new CascadeShadowConfig[] { default, new() { Bounds = [] }, new() { Bounds = [float.NaN] }, new() { Bounds = [-5] }, new() { Bounds = [float.PositiveInfinity] } })
		{
			World.Entity(good).Set(config);
			Frame();
			IsLit(s_shadow);
		}
		World.Entity(good).Set(new CascadeShadowConfig { Bounds = [10, 20, 30, 40, 50, 60], OverlapProportion = 0.2f, MinimumDistance = 0.1f });
		foreach (var value in new[] { float.NaN, float.PositiveInfinity, 0, -1 })
		{
			Light(s_spot with { Intensity = 0, OuterAngle = value }, s_light);
			Light(s_spot with { Intensity = 0, ShadowMapNearZ = value }, s_light);
			Light(s_spot with { Intensity = 0 }, s_light with { Scale = new(value) });
		}
		Light(s_spot with { Intensity = 0, OuterAngle = 3 }, s_light);
		_h.Frame();
		IsDark(s_shadow);
		IsLit(s_beside);
	}

	[GpuFact]
	public void WideSpotLightCasts()
	{
		var wide = s_spot with { OuterAngle = MathF.PI / 3 };
		Caster();
		var light = Light(wide, s_light);
		Frame();
		IsDark(s_shadow);
		var (x, y) = PixelOf(s_beside);
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(s_white, n, v, p, wide, s_light), x, y), x, y);

		// Of all directions ahead no map can be made: it is too coarse for any shadow.
		World.Get<SpotLight>(light).OuterAngle = MathF.PI / 2;
		Frame();
		Assert.True(Pixel(x, y).R > 100);
	}
}
