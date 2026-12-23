using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary><see cref="DistanceFog"/>: most often an unlit black wall that fills the picture, 25 m away in its middle.</summary>
public sealed class FogTests : LitScene
{
	private static readonly StandardMaterial s_black = Unlit(Color.Black);

	private DistanceFog Fog
	{
		set => World.Entity(_camera).Set(value);
	}

	private static DistanceFog Of(FogFalloff falloff) => new() { Falloff = falloff };

	private ulong FarWall(StandardMaterial material) => Spawn(Meshes.Add(Mesh.Rectangle(40, 40)), material, At(0, 0, -20));

	/// <summary>From the camera to what a pixel of that wall shows.</summary>
	private static Vector3 WayTo(int x = 32, int y = 32) => RayOf(x, y) * (25 / -RayOf(x, y).Z);

	private (int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];

	private static float Density(float visibility, float contrast = 0.05f) => -MathF.Log(contrast) / visibility;

	private static void IsAbout(Vector3 expected, Vector3 actual)
		=> Assert.True(Vector3.Distance(expected, actual) <= 1e-5f * expected.Length(), $"expected {expected}, got {actual}");

	[Fact]
	public void Defaults()
	{
		var fog = new DistanceFog();
		Assert.Equal((Color.White, Color.Transparent, 8f), (fog.Color, fog.DirectionalLightColor, fog.DirectionalLightExponent));
		Assert.Equal(FogFalloff.Linear(0, 100), fog.Falloff);
		Assert.True(new StandardMaterial().FogEnabled);
	}

	[Fact]
	public void FromVisibility()
	{
		Assert.Equal(0.0374467f, FogFalloff.FromVisibility(80).A.X, 1e-6f);
		Assert.Equal(0.0216352f, FogFalloff.FromVisibilitySquared(80).A.X, 1e-6f);
		foreach (var falloff in new[] { FogFalloff.FromVisibility(80), FogFalloff.FromVisibilitySquared(80) })
			Assert.Equal(0.95f, LightMath.Fog(Of(falloff), Vector3.Zero, new(0, 0, -80)).X, 1e-4f);
		foreach (var falloff in new[] { FogFalloff.FromVisibility(80, 0.2f), FogFalloff.FromVisibilitySquared(80, 0.2f) })
			Assert.Equal(0.8f, LightMath.Fog(Of(falloff), Vector3.Zero, new(0, 0, -80)).X, 1e-4f);
	}

	[Fact]
	public void FromVisibilityOfColours()
	{
		static Vector3 Power(Vector3 v) => new(MathF.Pow(v.X, MathF.E), MathF.Pow(v.Y, MathF.E), MathF.Pow(v.Z, MathF.E));
		var (taken, given) = (Color.Srgb(0.8f, 0.5f, 0.2f, 0.9f), Color.Srgb(0.3f, 0.6f, 0.9f, 0.7f));
		var falloff = FogFalloff.FromVisibilityColors(50, taken, given, 0.1f);
		IsAbout(Power(Vector3.One - taken.ToLinear().AsVector3()) * Density(50, 0.1f) * MathF.Pow(0.9f, MathF.E), falloff.A);
		IsAbout(Power(given.ToLinear().AsVector3()) * Density(50, 0.1f) * MathF.Pow(0.7f, MathF.E), falloff.B);
		Assert.Equal(FogFalloff.FromVisibilityColors(50, taken, taken), FogFalloff.FromVisibilityColor(50, taken));
		Assert.Equal(FogFalloff.FromVisibilityColors(50, taken, taken, 0.2f), FogFalloff.FromVisibilityColor(50, taken, 0.2f));
	}

	private static readonly FogFalloff s_air = FogFalloff.Atmospheric(new(0.01f, 0.03f, 0.08f), new(0.05f, 0.02f, 0.01f));

	[GpuFact]
	public void Falloffs()
	{
		FarWall(s_black);
		foreach (var (falloff, shown) in new[] { (FogFalloff.Linear(0, 100), 0.25f), (FogFalloff.Exponential(0.02f), 0.39347f), (FogFalloff.ExponentialSquared(0.02f), 0.2212f) })
		{
			Fog = Of(falloff);
			Frame();
			ShowsLinear(shown, shown, shown);
			Assert.Equal(shown, LightMath.Fog(Of(falloff), Vector3.Zero, new(0, 0, -25)).X, 1e-4f);
		}
		Fog = Of(s_air);
		Frame();
		ShowsLight(LightMath.Fog(Of(s_air), Vector3.Zero, WayTo()));
	}

	[GpuFact]
	public void DimsWhatIsBehind()
	{
		var color = Color.Srgb(0.9f, 0.6f, 0.3f);
		FarWall(Unlit(color));
		foreach (var falloff in new[] { FogFalloff.Linear(10, 50), FogFalloff.Exponential(0.02f), FogFalloff.ExponentialSquared(0.03f), s_air })
		{
			Fog = Of(falloff) with { Color = Color.Srgb(0.2f, 0.4f, 0.7f, 0.8f) };
			Frame();
			ShowsLight(LightMath.Fog(World.Get<DistanceFog>(_camera), color.ToLinear().AsVector3(), WayTo()));
		}
	}

	[GpuFact]
	public void ByDistanceNotDepth()
	{
		FarWall(s_black);
		Fog = Of(FogFalloff.Linear(20, 30));
		Frame();
		Assert.Equal(0.5f, LightMath.Fog(Of(FogFalloff.Linear(20, 30)), Vector3.Zero, WayTo()).X, 0.01f);
		foreach (var (x, y) in new[] { (32, 32), (0, 0), (63, 63), (0, 32) })
			ShowsLight(LightMath.Fog(Of(FogFalloff.Linear(20, 30)), Vector3.Zero, WayTo(x, y)), x, y);
		Assert.True(LinearOf(Pixel(0, 0)).X > 0.85f);
	}

	[GpuFact]
	public void ColorAlpha()
	{
		FarWall(s_black);
		Fog = new() { Color = Color.White with { A = 0.5f } };
		Frame();
		ShowsLinear(0.125f, 0.125f, 0.125f);
		Fog = Of(FogFalloff.Linear(0, 1)) with { Color = Color.White with { A = 0.5f } };
		Frame();
		ShowsLinear(0.5f, 0.5f, 0.5f);
	}

	private static readonly DirectionalLight s_sun = new() { Color = Color.Srgb(1, 0.8f, 0.6f), Illuminance = 2500 };
	// Before the camera, above the horizon.
	private static readonly Transform s_sunAt = Towards(0, 1, -2), s_otherAt = Towards(2, 1, -2);

	/// <summary>Dark fog that suns shine in.</summary>
	private static DistanceFog Sunny(FogFalloff falloff, float exponent = 8)
		=> new() { Color = Color.Srgb(0.1f, 0.15f, 0.2f), DirectionalLightColor = Color.Srgb(0.9f, 0.7f, 1, 0.5f), DirectionalLightExponent = exponent, Falloff = falloff };

	[GpuTheory]
	[InlineData(8)]
	[InlineData(2)]
	[InlineData(0)]
	public void TowardsTheSun(float exponent)
	{
		FarWall(s_black);
		Light(s_sun, s_sunAt);
		foreach (var falloff in new[] { FogFalloff.Linear(0, 50), FogFalloff.Exponential(0.02f), FogFalloff.ExponentialSquared(0.03f), s_air })
		{
			var fog = Sunny(falloff, exponent);
			Fog = fog;
			Frame();
			foreach (var (x, y) in new[] { (32, 2), (32, 32), (5, 60) })
				ShowsLight(LightMath.Fog(fog, Vector3.Zero, WayTo(x, y), LightMath.SunInFog(fog, WayTo(x, y), s_sun, s_sunAt)), x, y);
		}
	}

	[GpuFact]
	public void AwayFromTheSunThereIsNone()
	{
		FarWall(s_black);
		Light(s_sun, Towards(0, 1, 2));
		foreach (var exponent in new[] { 0, 2 })
		{
			var fog = Sunny(FogFalloff.Linear(0, 50), exponent);
			Fog = fog;
			Frame();
			ShowsLight(LightMath.Fog(fog, Vector3.Zero, WayTo()));
		}
	}

	[GpuFact]
	public void TwoSunsAddUp()
	{
		FarWall(s_black);
		Light(s_sun, s_sunAt);
		var other = s_sun with { Color = Color.Green, Illuminance = 1500 };
		Light(other, s_otherAt);
		var fog = Sunny(FogFalloff.Linear(0, 50), 3);
		Fog = fog;
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (60, 10) })
		{
			var suns = LightMath.SunInFog(fog, WayTo(x, y), s_sun, s_sunAt) + LightMath.SunInFog(fog, WayTo(x, y), other, s_otherAt);
			ShowsLight(LightMath.Fog(fog, Vector3.Zero, WayTo(x, y), suns), x, y);
		}
	}

	public enum Surface { Unlit, Lit, NotShadowReceiver, OwnLighting }

	// Black ground with two suns ahead, and something between one point of it and one of the suns. A sun that casts no shadow shines in the fog everywhere.
	[GpuTheory]
	[InlineData(Surface.Unlit)]
	[InlineData(Surface.Lit)]
	[InlineData(Surface.NotShadowReceiver)]
	[InlineData(Surface.OwnLighting)]
	public void InTheShadowThatSunAddsNothing(Surface surface)
	{
		UseLitMaterial(LightTests.LitMaterial.Shader.Replace("apply_pbr_lighting(pbr_input)", "color"));
		var plane = Meshes.Add(Mesh.Plane3d(60, 60));
		var ground = surface == Surface.OwnLighting
			? Spawn(plane, new LightTests.LitMaterial { Color = Vector4.UnitW }, At(0, -1, 0))
			: Spawn(plane, new StandardMaterial { BaseColor = Color.Black, Reflectance = 0, Unlit = surface == Surface.Unlit }, At(0, -1, 0));
		if (surface == Surface.NotShadowReceiver)
			World.Entity(ground).Set<NotShadowReceiver>();
		var fog = Sunny(FogFalloff.Exponential(0.2f), 2);
		Fog = fog;
		static Vector3 WayToGround(int x, int y) => RayOf(x, y) * (-1 / RayOf(x, y).Y);
		var suns = new[] { s_sun, s_sun with { Color = Color.Srgb(0.4f, 1, 0.7f), Illuminance = 1500 } };
		Transform[] ats = [s_sunAt, s_otherAt];
		ulong[] lights = [Light(suns[0], ats[0]), Light(suns[1], ats[1])];

		void Shows((int X, int Y) at, params int[] shining)
		{
			var way = WayToGround(at.X, at.Y);
			var sum = shining.Aggregate(Vector3.Zero, (sum, i) => sum + LightMath.SunInFog(fog, way, suns[i], ats[i]));
			ShowsLight(LightMath.Fog(fog, Vector3.Zero, way, sum), at.X, at.Y);
		}
		var (shadow, beside) = ((X: 16, Y: 56), (X: 62, Y: 56));
		var hidden = Cube(s_black);
		for (var dark = 0; dark < 2; dark++)
		{
			World.Get<Transform>(hidden) = new() { Translation = Eye + WayToGround(shadow.X, shadow.Y) - ats[dark].Forward * 2, Scale = new(0.5f) };
			foreach (var light in lights)
				World.Get<DirectionalLight>(light).ShadowMapsEnabled = true;
			Frame();
			Shows(shadow, 1 - dark);
			Shows(beside, 0, 1);

			World.Get<DirectionalLight>(lights[dark]).ShadowMapsEnabled = false;
			Frame();
			Shows(shadow, 0, 1);
		}

		// In the second cascade, and past the last one.
		World.Get<DirectionalLight>(lights[1]).ShadowMapsEnabled = true;
		World.Get<CascadeShadowConfig>(lights[1]) = new CascadeShadowConfigBuilder { NumCascades = 2, FirstCascadeFarBound = 0.5f, MaximumDistance = 50 }.Build();
		Frame();
		Shows(shadow, 0);
		World.Get<CascadeShadowConfig>(lights[1]) = new CascadeShadowConfigBuilder { FirstCascadeFarBound = 0.5f, MaximumDistance = 2.5f }.Build();
		Frame();
		Shows(shadow, 0, 1);
	}

	// The suns are looked up for the place and the surface that the fog is asked for: one asked for before is another's, and light without fog says nothing about it.
	[GpuTheory]
	[InlineData("main_pass_post_lighting_processing(pbr_input, color)", """
		var elsewhere = pbr_input;
			elsewhere.world_position = vec4f(ELSEWHERE, 1);
			let other = main_pass_post_lighting_processing(elsewhere, color);
			return main_pass_post_lighting_processing(pbr_input, color + other * 0.0)
		""", false)]
	[InlineData("main_pass_post_lighting_processing(pbr_input, color)", """
		var elsewhere = pbr_input;
			elsewhere.world_position = vec4f(ELSEWHERE, 1);
			let other = main_pass_post_lighting_processing(elsewhere, apply_pbr_lighting(elsewhere));
			return main_pass_post_lighting_processing(pbr_input, color + other * 0.0)
		""", false)]
	[InlineData("main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input))", """
		var lit = pbr_input;
			lit.fog = false;
			let light = apply_pbr_lighting(lit);
			return main_pass_post_lighting_processing(pbr_input, light)
		""", true)]
	public void SunsAreLookedUpForTheFogItself(string whole, string inParts, bool isNotShadowReceiver)
	{
		string ShaderOf(string end) => LightTests.LitMaterial.Shader.Replace("return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input))", end);
		var shader = UseLitMaterial(ShaderOf("return " + whole));
		var ground = Spawn(Meshes.Add(Mesh.Plane3d(60, 60)), new LightTests.LitMaterial { Color = Vector4.UnitW }, At(0, -1, 0));
		if (isNotShadowReceiver)
			World.Entity(ground).Set<NotShadowReceiver>();
		Fog = Sunny(FogFalloff.Exponential(0.2f), 2);
		Light(s_sun with { ShadowMapsEnabled = true }, s_sunAt);
		var hidden = Eye + RayOf(16, 56) * (-1 / RayOf(16, 56).Y);
		Cube(s_black, new Transform { Translation = hidden - s_sunAt.Forward * 2, Scale = new(0.5f) });
		Frame();
		var expected = All();
		Assert.True(Pixel(16, 56).R + 20 < Pixel(62, 56).R, $"{Pixel(16, 56)} in the shadow, {Pixel(62, 56)} beside it");

		_h.Shaders.GetMut(shader).Source = ShaderOf(inParts.Replace("ELSEWHERE", FormattableString.Invariant($"{hidden.X}, {hidden.Y}, {hidden.Z}")));
		Frame();
		Assert.Equal(expected, All());
	}

	// The shadow is on the fog before it, and not on itself.
	[GpuFact]
	public void NotShadowReceiverKeepsItsLight()
	{
		var rough = new StandardMaterial { BaseColor = Color.Srgb(0.5f, 0.6f, 0.4f), PerceptualRoughness = 1 };
		World.Entity(Spawn(Meshes.Add(Mesh.Plane3d(60, 60)), rough, At(0, -1, 0))).Set<NotShadowReceiver>();
		var fog = Sunny(FogFalloff.Exponential(0.2f), 2);
		Fog = fog;
		var sun = s_sun with { ShadowMapsEnabled = true };
		Light(sun, s_sunAt);
		var way = RayOf(16, 56) * (-1 / RayOf(16, 56).Y);
		Cube(s_black, new Transform { Translation = Eye + way - s_sunAt.Forward * 2, Scale = new(0.5f) });
		Frame();
		var light = LightMath.Radiance(rough, Vector3.UnitY, -RayOf(16, 56), Eye + way, sun, s_sunAt);
		Assert.True(light.X > 0.1f);
		ShowsLight(LightMath.Fog(fog, light, way), 16, 56);
	}

	// It gets no glow, so the suns are looked up for its light alone.
	[GpuFact]
	public void AddKeepsItsShadow()
	{
		Spawn(Meshes.Add(Mesh.Plane3d(60, 60)), new StandardMaterial { PerceptualRoughness = 1, AlphaMode = AlphaMode.Add }, At(0, -1, 0));
		Fog = Sunny(FogFalloff.Exponential(0.2f), 2);
		Light(s_sun with { ShadowMapsEnabled = true }, s_sunAt);
		Cube(s_black, new Transform { Translation = Eye + RayOf(16, 56) * (-1 / RayOf(16, 56).Y) - s_sunAt.Forward * 2, Scale = new(0.5f) });
		Frame();
		Assert.Equal(Black, Pixel(16, 56));
		Assert.True(Pixel(62, 56).R > 50, $"{Pixel(62, 56)}");
	}

	/// <summary>A picture of flat black ground from 1.7 m above it, through all cascades, with a sun ahead at so many degrees.</summary>
	private static int[] SunnyGround(float degrees, Surface surface, bool castsShadows, bool hasPillars = false)
	{
		const int Size = 640;
		using var h = new RenderHarness(Size, Size, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var (world, meshes) = (h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>());
		h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		world.Entity().Set(At(0, 1.7f, 0).LookingAt(new(0, 0.7f, -10), Vector3.UnitY)).Set(Tonemapping.None).Set(new Camera3d())
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } })
			.Set(Sunny(FogFalloff.FromVisibility(80), 4) with { DirectionalLightColor = Color.White with { A = 0.5f } });
		var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
		world.Entity().Set(Towards(0.3f * cos, sin, -cos)).Set(new DirectionalLight { Illuminance = 4000, ShadowMapsEnabled = castsShadows });
		var material = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColor = Color.Black, Reflectance = 0, Unlit = surface == Surface.Unlit });
		void Add(Mesh mesh, Transform at)
		{
			var entity = world.Entity().Set(at).Set(new Mesh3d { Mesh = meshes.Add(mesh) }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
			if (surface == Surface.NotShadowReceiver)
				entity.Set<NotShadowReceiver>();
		}
		Add(Mesh.Plane3d(400, 400), new Transform());
		for (var i = 0; i < 14 && hasPillars; i++)
			Add(Mesh.Cuboid(0.4f, 2, 0.4f), At(i % 2 * 5 - 2.5f, 1, -4 - i * 3));
		h.Frame();
		Assert.Empty(h.Errors);
		var pixels = h.Render.ReadImage(h.Target);
		return [.. Enumerable.Range(0, Size * Size).Select(i => (int)pixels[i * 4])];
	}

	// Nothing shadows it, itself neither. Where one cascade ends and the next begins, 10 m away and more, no line is to be seen.
	[GpuTheory]
	[InlineData(8, Surface.Unlit)]
	[InlineData(20, Surface.Unlit)]
	[InlineData(20, Surface.NotShadowReceiver)]
	[InlineData(45, Surface.Unlit)]
	public void GlowOnOpenGroundIsEven(float degrees, Surface surface)
	{
		var (shadowed, open) = (SunnyGround(degrees, surface, true), SunnyGround(degrees, surface, false));
		var (step, loss) = (0, 0);
		for (var y = 330; y < 640; y++)
		for (var x = 0; x < 640; x++)
		{
			step = Math.Max(step, y > 330 ? Math.Abs(shadowed[y * 640 + x] - shadowed[(y - 1) * 640 + x]) : 0);
			loss = Math.Max(loss, open[y * 640 + x] - shadowed[y * 640 + x]);
		}
		Assert.True(step <= 3 && loss <= 3 && open[400 * 640 + 320] > 60, $"up to {step} from one row to the next, up to {loss} less than without shadows; {open[400 * 640 + 320]} in the middle");
	}

	// Through the edges of shadows that lie across the bounds of cascades too.
	[GpuTheory]
	[InlineData(Surface.Unlit)]
	[InlineData(Surface.NotShadowReceiver)]
	public void GlowIsThatOfALitSurface(Surface surface)
	{
		var (expected, actual) = (SunnyGround(20, Surface.Lit, true, hasPillars: true), SunnyGround(20, surface, true, hasPillars: true));
		var most = expected.Zip(actual, (e, a) => Math.Abs(e - a)).Max();
		Assert.True(most <= 1, $"up to {most} apart");
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void FogDisabled(bool isUnlit)
	{
		var wall = FarWall(new() { BaseColor = Color.Black, Reflectance = 0, Unlit = isUnlit, FogEnabled = false });
		Fog = new();
		Frame();
		Assert.Equal(Black, Pixel());
		Standard.GetMut(World.Get<MeshMaterial3d<StandardMaterial>>(wall).Material).FogEnabled = true;
		Frame();
		ShowsLinear(0.25f, 0.25f, 0.25f);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void BlendKinds(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		var background = Color.Srgb(0.3f, 0.4f, 0.5f);
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(background);
		var behind = background.ToLinear().AsVector3();
		var color = Color.Srgb(0.7f, 0.5f, 0.2f, 0.5f);
		var material = Standard.Add(Unlit(color));
		Spawn(Meshes.Add(Mesh.Rectangle(40, 40)), material, At(0, 0, -20));
		var light = color.ToLinear().AsVector3();
		foreach (var end in new[] { 100, 25f / 0.6f, 1 })
		{
			Fog = Of(FogFalloff.Linear(0, end));
			var share = MathF.Min(25 / end, 1);
			void Shows(AlphaMode mode, Vector3 expected)
			{
				Standard.GetMut(material).AlphaMode = mode;
				Frame();
				ShowsAbout(expected);
			}
			var fogged = Vector3.Lerp(light, Vector3.One, share);
			Shows(AlphaMode.Opaque, fogged);
			Shows(AlphaMode.Mask(0.4f), fogged);
			Shows(AlphaMode.Mask(0.6f), behind);
			Shows(AlphaMode.Blend, (fogged + behind) / 2);
			Shows(AlphaMode.Premultiplied, Vector3.Lerp(light, new(0.5f), share) + behind / 2);
			Shows(AlphaMode.Add, light * (1 - share) / 2 + behind);
		}
	}

	// Nothing that is not there gets light, however thick the fog.
	[GpuFact]
	public void TransparentHdrCameraStaysTransparent()
	{
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		World.Entity(upper).Set<Hdr>().Set(RenderLayers.Layer(1)).Set(Of(FogFalloff.Linear(0, 1)));
		World.Get<Camera>(upper).ClearColor = ClearColorConfig.None;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f));
		var material = Standard.Add(Unlit(Color.Transparent));
		World.Entity(Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material)).Set(RenderLayers.Layer(1));
		foreach (var mode in new[] { AlphaMode.Blend, AlphaMode.Premultiplied, AlphaMode.Add })
		{
			Standard.GetMut(material).AlphaMode = mode;
			Frame();
			Assert.Equal(((128, 128, 128, 255), (128, 128, 128, 255)), (Pixel(), Pixel(2, 2)));
		}
		(Standard.GetMut(material).AlphaMode, Standard.GetMut(material).BaseColor) = (AlphaMode.Premultiplied, Color.Black with { A = 0.5f });
		Frame();
		var expected = 0.5f + Color.Srgb(0.5f, 0.5f, 0.5f).ToLinear().X / 2;
		ShowsLinear(expected, expected, expected);
	}

	[GpuFact]
	public void SkyHasNone()
	{
		World.Entity(_camera).Set(new Skybox { Image = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.Srgb(0.5f, 0.4f, 0.3f), Color.Green)) });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), s_black);
		Frame();
		var without = All();
		Fog = Of(FogFalloff.Linear(0, 1));
		Frame();
		Assert.Equal((Black, White), (without[32 * 64 + 32], Pixel()));
		foreach (var (x, y) in new[] { (2, 2), (32, 5), (60, 60) })
			Assert.Equal(without[y * 64 + x], Pixel(x, y));
	}

	[GpuFact]
	public void OtherCameraHasNone()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		FarWall(s_black);
		Fog = new();
		Frame();
		ShowsLinear(0.25f, 0.25f, 0.25f, 16);
		Assert.Equal(Black, Pixel(48));
		World.Entity(other).Set(new DistanceFog { Color = Color.Red });
		World.Entity(_camera).Unset<DistanceFog>();
		Frame();
		Assert.Equal(Black, Pixel(16));
		ShowsLinear(0.25f, 0, 0, 48);
	}

	private Handle<Shader> UseLitMaterial(string shader)
	{
		var handle = _h.Shaders.Add(new() { ImportName = "test::lit", Source = shader });
		_h.App.AddPlugin(new MaterialPlugin<LightTests.LitMaterial> { FragmentShader = handle });
		return handle;
	}

	// The second one has names of its own that Bevy's fog has.
	[GpuTheory]
	[InlineData("")]
	[InlineData("""

		const fog = 3.0;
		const FOG_MODE_LINEAR = 1u;
		struct Fog { be: vec3f, bi: vec3f }
		fn apply_fog(fog: Fog) -> vec3f { return fog.be; }
		fn scattering_adjusted_fog_color() -> f32 { return fog; }
		fn atmospheric_fog() -> f32 { return scattering_adjusted_fog_color(); }
		fn exponential_fog() -> f32 { return atmospheric_fog(); }
		fn linear_fog(color: vec4f) -> vec4f { return color * exponential_fog() / 3.0; }
		""")]
	public void UserMaterialGetsIt(string names)
	{
		var shader = LightTests.LitMaterial.Shader + names;
		UseLitMaterial(names == "" ? shader : shader.Replace("apply_pbr_lighting(pbr_input))", "linear_fog(apply_pbr_lighting(pbr_input)))"));
		Ambient.Brightness = 300;
		Light(new PointLight { Intensity = 300_000 }, At(1, 1, 3));
		Light(s_sun with { ShadowMapsEnabled = true }, s_sunAt);
		Fog = Sunny(FogFalloff.Exponential(0.2f));
		var color = Color.Srgb(0.7f, 0.3f, 0.2f, 0.6f);
		var ball = Meshes.Add(Mesh.Sphere(1.5f));
		var standard = Spawn(ball, (StandardMaterial)color with { PerceptualRoughness = 0.4f, Metallic = 0.7f });
		Frame();
		var expected = All();
		Assert.True(expected.Distinct().Count() > 50);
		World.Delete(standard);
		Spawn(ball, new LightTests.LitMaterial { Color = color.ToLinear(), RoughnessAndMetallic = new(0.4f, 0.7f, 0, 0) });
		Frame();
		Assert.Equal(expected, All());
		World.Entity(_camera).Unset<DistanceFog>();
		Frame();
		Assert.NotEqual(expected, All());
	}

	// Such a one is lit at the origin. Its shadow there is that of the second cascade: at the camera itself, where a position without a w would be, there is none.
	[GpuFact]
	public void UserMaterialWithoutAPositionHasNone()
	{
		const string Position = "pbr_input.world_position = in.world_position;";
		Assert.Contains(Position, LightTests.LitMaterial.Shader);
		UseLitMaterial(LightTests.LitMaterial.Shader.Replace(Position, ""));
		var values = new StandardMaterial { BaseColor = Color.Srgb(0.8f, 0.6f, 0.4f), PerceptualRoughness = 0.9f };
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), new LightTests.LitMaterial { Color = values.BaseColor.ToLinear(), RoughnessAndMetallic = new(0.9f, 0, 0, 0) });
		var at = Towards(-1, 0, 1);
		var sun = s_sun with { ShadowMapsEnabled = true };
		World.Entity(Light(sun, at)).Set(new CascadeShadowConfigBuilder { NumCascades = 2, FirstCascadeFarBound = 2, MaximumDistance = 50 }.Build());
		Fog = Of(FogFalloff.Linear(0, 1));
		Frame();
		var lit = OfWall((n, v, p) => LightMath.Radiance(values, n, v, p, sun, at), 55, 55);
		ShowsLight(lit, 55, 55);

		Cube(s_black, new Transform { Translation = -at.Forward * 1.4f, Scale = new(0.6f) });
		Frame();
		Assert.Equal(Black, Pixel(55, 55));
	}

	// Light, fog, curve: as the last pass does it with Hdr.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void WithHdrAndWithout(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		FarWall(new() { BaseColor = Color.Black, Reflectance = 0, Emissive = new(4, 1, 0.25f) });
		var fog = Of(FogFalloff.Linear(0, 50)) with { Color = Color.Srgb(0.3f, 0.5f, 0.9f) };
		Fog = fog;
		foreach (var curve in new[] { Tonemapping.Reinhard, Tonemapping.ReinhardLuminance, Tonemapping.AcesFitted, Tonemapping.TonyMcMapface })
		{
			World.Get<Tonemapping>(_camera) = curve;
			Frame();
			ShowsAbout(LightMath.Tone(curve, LightMath.Fog(fog, new(4, 1, 0.25f), WayTo())));
		}
	}

	// As infinity it would be no number where the fog has no share, or takes all.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void InfiniteLight(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		World.Get<Tonemapping>(_camera) = Tonemapping.Reinhard;
		var wall = FarWall(new() { BaseColor = Color.Black, Emissive = new(float.PositiveInfinity) });
		Fog = new();
		Frame();
		Assert.Equal(White, Pixel());
		Fog = Of(FogFalloff.Linear(0, 1));
		Frame();
		ShowsLinear(0.5f, 0.5f, 0.5f);

		// A sun in the fog. Its colour has none of the green and the blue.
		World.Get<MeshMaterial3d<StandardMaterial>>(wall).Material = Standard.Add(s_black);
		World.Entity(_camera).Set(new Exposure { Ev100 = -10 });
		Light(new DirectionalLight { Illuminance = 1e38f }, new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(MathF.PI, 0, 0) });
		var fog = new DistanceFog { Color = Color.Black, DirectionalLightColor = Color.Red };
		Fog = fog;
		Frame();
		Assert.Equal(Red, Pixel());
		Fog = fog with { Falloff = FogFalloff.Linear(50, 100) };
		Frame();
		Assert.Equal(Black, Pixel());
	}

	// Each as bright as a camera with Hdr can keep. Hardly any of it shows, as more than that would be cut off in the picture too.
	[GpuFact]
	public void LightAndFogTogetherStayWithinTheLimit()
	{
		const float Alpha = 5e-6f;
		World.Entity(_camera).Set<Hdr>().Set(new Exposure { Ev100 = -10 });
		Light(new DirectionalLight { Illuminance = 1e38f }, new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(MathF.PI, 0, 0) });
		FarWall(new() { BaseColor = Color.Black with { A = Alpha }, AlphaMode = AlphaMode.Blend, Emissive = new(float.PositiveInfinity) });
		foreach (var thickness in new[] { 0, 1 })
		{
			Fog = new() { DirectionalLightColor = Color.White, Falloff = FogFalloff.Atmospheric(Vector3.Zero, new(thickness)) };
			Frame();
			ShowsLight(new(65504 * Alpha));
		}
	}

	// Infinity times 0, at the wall itself, would be no number.
	[Fact]
	public void LinearWithoutALengthIsANumber()
		=> Assert.Equal((new Vector3(30, 1e30f, 0), 1u), (FogUniform.Of(Of(FogFalloff.Linear(30, 30))).Extinction, FogUniform.Of(new()).Mode));

	[GpuFact]
	public void NonsenseValues()
	{
		FarWall(s_black);
		Light(s_sun, s_sunAt);
		void Shows(DistanceFog fog, float expected)
		{
			Fog = fog;
			Frame();
			ShowsLinear(expected, expected, expected);
		}
		Shows(default, 0);
		Shows(Of(default), 1);
		Shows(Of(FogFalloff.Linear(30, 30)), 0);
		Shows(Of(FogFalloff.Linear(20, 20)), 1);
		foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.02f })
		{
			Shows(Of(FogFalloff.Exponential(bad)), 0);
			Shows(Of(FogFalloff.ExponentialSquared(bad)), 0);
			Shows(Of(FogFalloff.Atmospheric(new(0.02f, bad, 0.02f), new(0.02f))), 0);
			Shows(Of(FogFalloff.Atmospheric(new(0.02f), new(0.02f, 0.02f, bad))), 0);
			// Only the light of the suns is left out.
			Shows(new() { DirectionalLightColor = Color.White, DirectionalLightExponent = bad }, 0.25f);
			if (float.IsFinite(bad))
				continue;
			Shows(Of(FogFalloff.Linear(bad, 100)), 0);
			Shows(Of(FogFalloff.Linear(0, bad)), 0);
			Shows(new() { Color = Color.Srgb(1, bad, 1) }, 0);
			Shows(new() { DirectionalLightColor = Color.Srgb(1, 1, bad) }, 0.25f);
		}
		// Alpha is 0 to 1. More of the glow is more of it, but it takes no light away.
		Shows(new() { Color = Color.White with { A = 2 } }, 0.25f);
		Shows(new() { Color = Color.White with { A = -1 } }, 0);
		Shows(new() { DirectionalLightColor = Color.White with { A = -0.05f }, DirectionalLightExponent = 0 }, 0.25f);
		Shows(Of(FogFalloff.FromVisibility(0)), 0);
		Shows(Of(FogFalloff.FromVisibility(-5)), 0);
		Shows(new(), 0.25f);
	}
}
