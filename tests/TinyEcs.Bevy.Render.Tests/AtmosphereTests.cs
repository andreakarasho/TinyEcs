using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The <see cref="Atmosphere"/>: its sky, what is far away in it, and the light of suns after it.</summary>
public sealed class AtmosphereTests : LitScene
{
	private const float Ground = 6_360_000, End = 6_460_000;

	private Assets<ScatteringMedium> Media => _h.App.GetResource<Assets<ScatteringMedium>>();

	private AtmosphereRender Air => _h.Render.App.GetResource<AtmosphereRender>();

	// Everything is measured in the units of an 8 bit picture: how bright a day is has to be made to fit.
	private EntityView Look(Vector3 towards, float ev = 14.5f, float height = 100)
		=> World.Entity(_camera).Set(new AtmosphereSettings()).Set(new Exposure { Ev100 = ev })
			.Set(new Transform { Translation = new(0, height, 0) }.LookingAt(new Vector3(0, height, 0) + towards, MathF.Abs(towards.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY));

	private EntityView Sun(float elevation, float illuminance = 130_000)
	{
		var angle = elevation * MathF.PI / 180;
		return World.Entity().Set(new Transform().LookingAt(new Vector3(0, -MathF.Sin(angle), MathF.Cos(angle)), Vector3.UnitX)).Set(new DirectionalLight { Illuminance = illuminance });
	}

	private static Vector3 Along(float elevation) => new(0, MathF.Sin(elevation * MathF.PI / 180), -MathF.Cos(elevation * MathF.PI / 180));

	private static float ExposureOf(float ev) => MathF.Pow(2, -ev) / 1.2f;

	/// <summary>What the air of the earth leaves of light, by adding up what each part of the way takes.</summary>
	private static Vector3 Through(double height, double mu, double metres = double.PositiveInfinity)
	{
		var r = Ground + height;
		var way = Math.Min(metres, -r * mu + Math.Sqrt(r * r * (mu * mu - 1) + (double)End * End));
		Vector3 depth = default;
		const int Steps = 4000;
		for (var i = 0; i < Steps; i++)
		{
			var t = way * (i + 0.5) / Steps;
			var at = Math.Sqrt(r * r + t * t + 2 * r * mu * t) - Ground;
			double Of(double km) => (Math.Exp(-at / (km * 1000 / 0.6)) - Math.Exp(-60 / km)) / (1 - Math.Exp(-60 / km));
			depth += (float)(way / Steps) * (new Vector3(5.802e-6f, 13.558e-6f, 33.1e-6f) * (float)Of(8) + new Vector3(4.44e-6f) * (float)Of(1.2)
				+ new Vector3(0.65e-6f, 1.881e-6f, 0.085e-6f) * (float)Math.Max(0, 1 - Math.Abs(1 - at / 100_000 - 0.75) / 0.15));
		}
		return new(MathF.Exp(-depth.X), MathF.Exp(-depth.Y), MathF.Exp(-depth.Z));
	}

	[Fact]
	public void Defaults()
	{
		var air = new Atmosphere();
		Assert.Equal((Ground, End, new Vector3(0.3f), default), (air.InnerRadius, air.OuterRadius, air.GroundAlbedo, air.Medium));
		Assert.Equal((16, 10, 32_000f), (new AtmosphereSettings().SkyViewLutSamples, new AtmosphereSettings().AerialViewLutSamples, new AtmosphereSettings().AerialViewLutMaxDistance));
		Assert.Equal(1, new AtmosphereEnvironmentMapLight().Intensity);
		Assert.Equal((0.00930842f, 1f, 0f), (new SunDisk().AngularSize, SunDisk.Mars.Intensity, SunDisk.Off.Intensity));
		var twice = ScatteringMedium.Earth.WithDensityMultiplier(2);
		Assert.Equal((3, new Vector3(5.802e-6f, 13.558e-6f, 33.1e-6f) * 2), (twice.Terms.Length, twice.Terms[0].Scattering));
	}

	[GpuFact]
	public void TheSkyIsBlueByDayAndRedWhereTheSunSets()
	{
		World.Entity().Set(new Atmosphere());
		var sun = Sun(60);
		Look(Along(150)); // away from the sun
		Frame();
		var day = Pixel();
		Assert.True(day.B > day.G + 20 && day.G > day.R + 20 && day.B is > 60 and < 250, $"{day}");
		Look(Along(-30)); // the ground
		Frame();
		var ground = Pixel();
		Assert.True(ground.R > 40 && Math.Abs(ground.R - ground.B) < 40, $"{ground}");

		sun.Delete();
		Sun(1);
		Look(Along(3), ev: 11);
		Frame();
		var sunset = Pixel(10);
		Assert.True(sunset.R > sunset.B + 40 && sunset.R > 60, $"{sunset}");
	}

	[GpuFact]
	public void AtNightThereIsOnlyWhatIsBehindTheAir()
	{
		World.Entity().Set(new Atmosphere());
		var sun = Sun(-30);
		Look(Along(60)).Set(new Skybox { Image = _h.Images.Add(SkyboxTests.CubeOf(4, (_, _, _) => (153, 153, 153, 255))), Brightness = 1 / ExposureOf(14.5f) });
		Frame();
		var expected = Color.Srgb(0.6f, 0.6f, 0.6f).ToLinear().X * Through(100, MathF.Sin(MathF.PI / 3));
		ShowsAbout(new((expected.X + expected.Y + expected.Z) / 3));
		World.Entity(_camera).Unset<Skybox>();
		Frame();
		Assert.Equal(Black, Pixel());
		sun.Set(new Transform().LookingAt(-Vector3.UnitY, Vector3.UnitX));
		Frame();
		Assert.True(Pixel().B > 60, $"{Pixel()}");
	}

	// Of so little air light is sent on once, and nothing is lost: what it adds up to can be told without a march.
	[GpuTheory]
	[InlineData(90)]
	[InlineData(40)]
	public void ThinAirSendsAsMuchAsItsTermsSay(float elevation)
	{
		Vector3 scattering = new(2e-8f, 5e-8f, 9e-8f);
		World.Entity().Set(new Atmosphere { GroundAlbedo = default, Medium = Media.Add(new(new ScatteringTerm { Scattering = scattering, Falloff = Falloff.Exponential(0.1f), Phase = PhaseFunction.Rayleigh })) });
		Sun(50);
		Look(Along(elevation), ev: 7);
		Frame();
		var along = MathF.Cos((elevation - 50) * MathF.PI / 180);
		// How much air there is up there: thickness is e^-x less what is left of it at the end.
		var least = MathF.Exp(-10);
		var column = 100_000 * (0.1f * (1 - least) - least) / (1 - least) / MathF.Sin(elevation * MathF.PI / 180);
		ShowsLight(scattering * column * 3 / (16 * MathF.PI) * (1 + along * along) * 130_000 * ExposureOf(7));
	}

	[GpuFact]
	public void FewStepsAreAsGoodAsMany()
	{
		World.Entity().Set(new Atmosphere());
		Sun(25);
		foreach (var elevation in new[] { 5f, 60, 140 })
		{
			Look(Along(elevation)).Set(new AtmosphereSettings());
			Frame();
			var few = Pixel();
			World.Entity(_camera).Set(new AtmosphereSettings { SkyViewLutSamples = 256 });
			Frame();
			var many = Pixel();
			Assert.True(Math.Abs(few.R - many.R) <= 6 && Math.Abs(few.G - many.G) <= 6 && Math.Abs(few.B - many.B) <= 6, $"{elevation}: {few}, {many}");
		}
	}

	[GpuTheory]
	[InlineData(90)]
	[InlineData(20)]
	[InlineData(3)]
	public void TheSunIsWeakerAndRedderTheLowerItIs(float elevation)
	{
		World.Entity().Set(new Atmosphere());
		var sun = Sun(elevation, 60_000);
		StandardMaterial white = new() { BaseColor = Color.White, PerceptualRoughness = 1, Reflectance = 0 };
		// It faces the sun, close to a camera that looks at it straight on.
		var to = -World.Get<Transform>(sun.ID).Forward;
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Standard.Add(white), new Transform { Translation = new(0, 100, 0) }.LookingAt(new Vector3(0, 100, 0) - to, Vector3.UnitX));
		Look(Vector3.UnitX).Set(new Transform { Translation = new Vector3(0, 100, 0) + 4 * to }.LookingAt(new(0, 100, 0), Vector3.UnitX));
		Frame();
		var lit = Color.White.ToLinear().AsVector3() * 60_000 * ExposureOf(14.5f) / MathF.PI;
		ShowsLight(lit * Through(100, MathF.Sin(elevation * MathF.PI / 180)));
	}

	[GpuFact]
	public void WhatIsFarAwayIsPalerAndBluer()
	{
		// A unit is a kilometre.
		World.Entity().Set(new Atmosphere()).Set(new Transform { Translation = new(0, -Ground / 1000, 0), Scale = new(0.001f) });
		Sun(60);
		var wall = Standard.Add(Unlit(Color.Black));
		var entity = Spawn(Meshes.Add(Mesh.Rectangle(100, 100)), wall, new Transform { Translation = new(0, 2, -20) });
		Look(-Vector3.UnitZ, height: 2);
		Frame();
		var black = Pixel();
		Assert.True(black.B > black.R + 15 && black.B > 50, $"{black}");
		Assert.InRange(_h.Pixel(33, 32).B, black.B - 1, black.B + 1);
		_h.App.GetResource<Assets<StandardMaterial>>().GetMut(wall).BaseColor = Color.Srgb(0.7f, 0.7f, 0.7f);
		Frame();
		// What comes of the wall itself.
		var left = LinearOf(Pixel()) - LinearOf(black);
		var expected = Color.Srgb(0.7f, 0.7f, 0.7f).ToLinear().X * Through(2000, 0, 20_000);
		Assert.True((left - expected).Length() < 0.03f, $"{left}, not {expected}");

		// Close to the camera there is none of it.
		World.Entity(entity).Set(new Transform { Translation = new(0, 2, -0.2f) });
		Frame();
		ShowsAbout(Color.Srgb(0.7f, 0.7f, 0.7f).ToLinear().AsVector3());
	}

	// In front of the same black wall, four kilometres away: what is there of a thing gets the air before it, and what is seen through it has it already.
	[GpuTheory]
	[InlineData("opaque", false)]
	[InlineData("mask", false)]
	[InlineData("half", false)]
	[InlineData("premultiplied", false)]
	[InlineData("add", false)]
	[InlineData("glass", false)]
	[InlineData("clearcoat", false)]
	[InlineData("leaf", false)]
	[InlineData("opaque", true)]
	[InlineData("glass", true)]
	public void EveryBlackMaterialIsAsPaleAsTheOthers(string kind, bool hasEffects)
	{
		World.Entity().Set(new Atmosphere()).Set(new Transform { Translation = new(0, -Ground / 1000, 0), Scale = new(0.001f) });
		Sun(-0.4f); // it lights the air, and nothing here
		var camera = Look(-Vector3.UnitZ, ev: 8, height: 2);
		if (hasEffects)
			camera.Set(Msaa.Sample4).Set(new Hdr()).Set(new DistanceFog { Color = Color.Black, Falloff = FogFalloff.Linear(1000, 2000) });
		Spawn(Meshes.Add(Mesh.Rectangle(100, 100)), Unlit(Color.Black), new Transform { Translation = new(0, 2, -4.001f) });
		Frame();
		var expected = Pixel();
		Assert.True(expected.B > 20, $"{expected}");
		StandardMaterial black = new() { BaseColor = Color.Black, Reflectance = 0, PerceptualRoughness = 1 };
		Spawn(Meshes.Add(Mesh.Rectangle(100, 100)), kind switch
		{
			"mask" => black with { AlphaMode = AlphaMode.Mask(0.5f) },
			"half" => black with { AlphaMode = AlphaMode.Blend, BaseColor = Color.Srgb(0, 0, 0, 0.5f) },
			"premultiplied" => black with { AlphaMode = AlphaMode.Premultiplied, BaseColor = Color.Srgb(0, 0, 0, 0.5f) },
			"add" => black with { AlphaMode = AlphaMode.Add },
			"glass" => black with { SpecularTransmission = 1 },
			"clearcoat" => black with { Clearcoat = 1 },
			"leaf" => black with { DiffuseTransmission = 1 },
			_ => black,
		}, new Transform { Translation = new(0, 2, -4) });
		Frame();
		var pixel = Pixel();
		Assert.True(Math.Abs(pixel.R - expected.R) <= 2 && Math.Abs(pixel.G - expected.G) <= 2 && Math.Abs(pixel.B - expected.B) <= 2 && pixel.A == 255, $"{pixel}, not {expected}");
	}

	[GpuFact]
	public void TheSunShinesThroughTheAirIntoFogToo()
	{
		Sun(8);
		Look(-Vector3.UnitZ, ev: 9.5f).Set(new VolumetricFog { AmbientIntensity = 0 });
		foreach (var (id, _) in World.Query<Data<DirectionalLight>>())
			World.Entity(id.Ref).Set<VolumetricLight>();
		World.Entity().Set(new Transform { Translation = new(0, 100, -3), Scale = new(9, 9, 0.5f) }).Set(new FogVolume { ScatteringAsymmetry = 0 });
		Frame();
		var bare = LinearOf(Pixel());
		// Behind the fog, in the way of the sky.
		Spawn(Meshes.Add(Mesh.Rectangle(100, 100)), Unlit(Color.Black), new Transform { Translation = new(0, 100, -4) });
		World.Entity().Set(new Atmosphere());
		Frame();
		var expected = bare * Through(100, MathF.Sin(8 * MathF.PI / 180));
		Assert.True((LinearOf(Pixel()) - expected).Length() < 0.02f && expected.X > 0.05f, $"{LinearOf(Pixel())}, not {expected}");
	}

	[GpuFact]
	public void TheSunIsADisk()
	{
		World.Entity().Set(new Atmosphere());
		var sun = Sun(40);
		Look(Along(40), ev: 17).Set(Projection.Perspective(0.02f));
		Frame();
		Assert.Equal((255, 255, 255, 255), Pixel());
		var beside = Pixel(2);
		Assert.True(beside.R < 200, $"{beside}");
		sun.Set(SunDisk.Off);
		Frame();
		Assert.True(Pixel().R < 200, $"{Pixel()}");
		sun.Set(new SunDisk { AngularSize = 0.05f, Intensity = 1 });
		Frame();
		Assert.True(Pixel(2).R > beside.R, $"{Pixel(2)}");
	}

	[GpuFact]
	public void TheSkyLightsWhatTheSunDoesNot()
	{
		World.Entity().Set(new Atmosphere());
		Sun(60, 130_000);
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Standard.Add(new() { BaseColor = Color.White, PerceptualRoughness = 1 }), new Transform { Translation = new(0, 100, -4) });
		Look(-Vector3.UnitZ, ev: 13);
		Frame();
		var without = Pixel();
		World.Entity(_camera).Set(new AtmosphereEnvironmentMapLight());
		Frame();
		var with = Pixel();
		Assert.True(with.B > with.R && with.R > without.R + 40, $"{without}, {with}"); // the sun is behind the wall
		Assert.Equal(1, Air.Arounds);
		Frame();
		Assert.Equal(1, Air.Arounds);
		foreach (var (id, light) in World.Query<Data<DirectionalLight>>())
			light.Ref.Illuminance = 60_000;
		Frame();
		Assert.Equal(2, Air.Arounds);
		Assert.True(Pixel().B < with.B - 20, $"{Pixel()}");
	}

	// Nobody asks for the sky all around while the air gets another one.
	[Fact]
	public void TheLightOfTheSkyIsThatOfTheAirThereIsNow()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new RenderPlugin { Device = new BlankDevice() });
		app.AddPlugin(new PbrPlugin());
		var world = app.GetWorld();
		var air = app.GetResource<RenderApp>().App.GetResource<AtmosphereRender>();
		var planet = world.Entity().Set(new Atmosphere());
		var camera = world.Entity().Set(new Camera { Target = new() { Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(64, 64)) } }).Set(new Camera3d())
			.Set(new Transform { Translation = new(0, 100, 0) }).Set(new AtmosphereSettings()).Set(new AtmosphereEnvironmentMapLight());
		app.Update();
		app.Update();
		Assert.Equal(1, air.Arounds);
		camera.Unset<AtmosphereEnvironmentMapLight>();
		app.Update();
		planet.Set(new Atmosphere { Medium = app.GetResource<Assets<ScatteringMedium>>().Add(ScatteringMedium.Earth.WithDensityMultiplier(20)) });
		app.Update();
		Assert.Equal(1, air.Arounds);
		camera.Set(new AtmosphereEnvironmentMapLight());
		app.Update();
		app.Update();
		Assert.Equal(2, air.Arounds);
		app.GetResource<RenderApp>().Dispose();
	}

	// While the sun sets, a white floor that the sky alone lights gets darker and jumps nowhere, with an exposure that shows it well each time.
	[GpuTheory]
	[InlineData(20, 15)]
	[InlineData(8, 13)]
	[InlineData(3, 11)]
	[InlineData(0, 10)]
	[InlineData(-3, 8)]
	[InlineData(-6, 5)]
	[InlineData(-9, 1)]
	[InlineData(-12, -2)]
	[InlineData(-16, -6)]
	public void TheLightOfTheSkyGoesWithoutSteps(float elevation, float ev)
	{
		World.Entity().Set(new Atmosphere());
		var sun = Sun(elevation);
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Standard.Add(new() { BaseColor = Color.White, PerceptualRoughness = 1, Reflectance = 0 }), new Transform { Translation = new(0, 100, 0) }.LookingAt(new(0, 99, 0), Vector3.UnitZ));
		Look(-Vector3.UnitY, ev).Set(new Transform { Translation = new(0, 104, 0) }.LookingAt(new(0, 100, 0), Vector3.UnitZ)).Set(new AtmosphereEnvironmentMapLight());
		Frame();
		var (before, most) = (Pixel(), 0);
		Assert.True(before.R is > 100 and < 230, $"{before}");
		for (var i = 1; i <= 60; i++)
		{
			var angle = (elevation - i * 0.01f) * MathF.PI / 180;
			sun.Set(new Transform().LookingAt(new Vector3(0, -MathF.Sin(angle), MathF.Cos(angle)), Vector3.UnitX));
			_h.Frame();
			var pixel = Pixel();
			most = Math.Max(most, Math.Max(Math.Abs(pixel.R - before.R), Math.Max(Math.Abs(pixel.G - before.G), Math.Abs(pixel.B - before.B))));
			before = pixel;
		}
		Assert.InRange(most, 0, 4);
		// High up it would be waste.
		Assert.True(elevation < 10 || Air.Arounds <= 4, $"{Air.Arounds}");
	}

	// Its box may stand as the room does: what is up there stays up.
	[GpuFact]
	public void ATurnedProbeMirrorsTheSameSky()
	{
		World.Entity().Set(new Atmosphere());
		Sun(60, 130_000);
		// It mirrors what is overhead.
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Standard.Add(new() { BaseColor = Color.White, Metallic = 1, PerceptualRoughness = 0 }),
			new Transform { Translation = new(0, 100, -4), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 4) });
		Look(-Vector3.UnitZ);
		Transform box = new() { Translation = new(0, 100, 0), Scale = new(50) };
		var probe = World.Entity().Set(box).Set(new LightProbe()).Set(new AtmosphereEnvironmentMapLight());
		Frame();
		var expected = Pixel();
		Assert.True(expected.B > expected.R + 40, $"{expected}");
		foreach (var angle in new[] { MathF.PI, 1 })
		{
			probe.Set(box with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle) });
			Frame();
			var pixel = Pixel();
			Assert.True(Math.Abs(pixel.R - expected.R) <= 1 && Math.Abs(pixel.G - expected.G) <= 1 && Math.Abs(pixel.B - expected.B) <= 1, $"{angle}: {pixel}, not {expected}");
		}
	}

	[GpuFact]
	public void OnlyCamerasThatAskForItSeeIt()
	{
		Wall(new StandardMaterial { BaseColor = Color.White });
		Sun(30, 8000);
		Frame();
		var before = Pixel();
		World.Entity().Set(new Atmosphere { InnerRadius = 6_360_000 });
		var other = World.Entity().Set(new Camera { Order = 1, Target = new() { Image = _h.Images.Add(Image.NewRenderTarget(16, 16)) } }).Set(new Camera3d()).Set(new AtmosphereSettings()).Set(new Transform { Translation = new(0, 1, 5) });
		Frame();
		Assert.True(Air.IsSeen);
		Assert.Equal(before, Pixel());
		other.Delete();
		Frame();
		Assert.False(Air.IsSeen);
	}

	[GpuFact]
	public void WhatIsUpIsAwayFromThePlanet()
	{
		World.Entity().Set(new Atmosphere()).Set(new Transform { Translation = new(0, Ground, 0) }); // above the camera, who stands on its head
		var sun = World.Entity().Set(new Transform().LookingAt(new Vector3(0, 0.8f, 0.6f), Vector3.UnitX)).Set(new DirectionalLight { Illuminance = 130_000 });
		Look(new(0, -0.8f, 0.6f), height: -100);
		Frame();
		var up = Pixel();
		Assert.True(up.B > up.R + 40, $"{up}");
		Look(new(0, 0.8f, 0.6f), height: -100);
		Frame();
		var ground = Pixel();
		Assert.True(ground.R > 40 && Math.Abs(ground.R - ground.B) < 40, $"{ground}");
	}

	[GpuFact]
	public void NonsenseInAMediumIsLeftOutAndTheLastSenseIsSeen()
	{
		var air = World.Entity().Set(new Atmosphere());
		Sun(60);
		Look(Along(120), ev: 10);
		ScatteringTerm dust = new() { Scattering = new(1e-5f), Absorption = new(1e-6f) };
		foreach (var good in new[]
		{
			dust with { Falloff = Falloff.Exponential(1e-4f) }, dust with { Falloff = Falloff.Exponential(1000) }, dust with { Falloff = Falloff.Tent(0.9f, 1e-4f) }, dust with { Falloff = Falloff.Tent(1, 1e30f) },
			dust with { Phase = PhaseFunction.Mie(0.999f) }, dust with { Phase = PhaseFunction.Mie(-0.999f) },
			dust with { Scattering = new(10) }, dust with { Absorption = new(5), Scattering = new(5) },
		})
		{
			// No light comes through that to the ground: from the end of the air it is a white floor.
			if (good.Scattering.X > 1)
				Look(Along(-60), ev: 10, height: 99_990);
			air.Set(new Atmosphere { Medium = Media.Add(new(dust, good)) });
			Frame();
			Assert.True(Air.IsSeen);
			Assert.True(Pixel().R > 5, $"{good.Falloff}, {good.Phase}, {good.Scattering}: {Pixel()}");
		}
		foreach (var wrong in new[]
		{
			dust with { Falloff = Falloff.Exponential(0) }, dust with { Falloff = Falloff.Exponential(float.NaN) }, dust with { Falloff = Falloff.Exponential(-1) }, dust with { Falloff = Falloff.Exponential(1e9f) },
			dust with { Falloff = Falloff.Tent(1, 0) }, dust with { Falloff = Falloff.Tent(1, -1) }, dust with { Falloff = Falloff.Tent(float.NaN, 1) }, dust with { Falloff = Falloff.Tent(0, float.PositiveInfinity) },
			dust with { Phase = PhaseFunction.Mie(float.NaN) }, dust with { Phase = PhaseFunction.Mie(1) }, dust with { Phase = PhaseFunction.Mie(-2) },
			dust with { Scattering = new(-1e-5f) }, dust with { Scattering = new(1e10f) }, dust with { Absorption = new(-1e-5f, 0, 0) }, dust with { Absorption = new(1e10f) },
		})
		{
			air.Set(new Atmosphere { Medium = Media.Add(new(dust, wrong)) });
			_h.Frame();
			Assert.False(Air.IsSeen, $"{wrong.Falloff}, {wrong.Phase}, {wrong.Scattering}, {wrong.Absorption}");
			Assert.Equal(Black, Pixel());
		}
		Assert.Contains("makes no sense", Assert.Single(_h.Errors).Error.Message);
		_h.Errors.Clear();
	}

	[GpuFact]
	public void WaitsForItsMediumAndIsLeftOutWhenItMakesNoSense()
	{
		var media = Media;
		var medium = media.Reserve();
		var air = World.Entity().Set(Atmosphere.Earth(medium));
		Sun(60);
		Look(Along(120));
		Frame();
		Assert.False(Air.IsSeen);
		media.Insert(medium, ScatteringMedium.Earth);
		Frame();
		Assert.True(Pixel().B > 60, $"{Pixel()}");

		foreach (var wrong in new Atmosphere[] { new() { InnerRadius = 0 }, new() { OuterRadius = 1 }, new() { GroundAlbedo = new(float.NaN) }, new() { Medium = media.Add(new(new ScatteringTerm[9])) } })
		{
			air.Set(wrong);
			_h.Frame();
			Assert.Equal(Black, Pixel());
			Assert.False(Air.IsSeen);
		}
		Assert.Contains("makes no sense", Assert.Single(_h.Errors).Error.Message);
		_h.Errors.Clear();
		air.Set(new Atmosphere());
		World.Entity(_camera).Set(new AtmosphereSettings { SkyViewLutSamples = 0 });
		Frame();
		Assert.Equal(Black, Pixel());
	}
}
