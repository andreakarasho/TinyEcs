using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="ColorGrading"/>, <see cref="DebandDither"/> and the later curves needs no GPU, and that nothing of the effects is there without them.</summary>
public sealed class FinalEffectsTests
{
	[Fact]
	public void OtherWhite()
	{
		static Vector3 White(float temperature, float tint)
		{
			var (x, y, z) = ColorBalance.Of(temperature, tint);
			return x + y + z;
		}
		Assert.Equal(Vector3.One, White(0, 0));
		var warm = White(0.02f, 0);
		Assert.True(warm.X > 1.02f && warm.Z < 0.95f, $"{warm}");
		var cold = White(-0.02f, 0);
		Assert.True(cold.X < 0.98f && cold.Z > 1.05f, $"{cold}");
		var magenta = White(0, 0.02f);
		Assert.True(magenta.X > magenta.Y && magenta.Z > magenta.Y, $"{magenta}");
		// So little that it must be the same way.
		Assert.True(Vector3.Distance(White(1e-5f, 0), Vector3.One) < 1e-3f);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void BringsHdr(bool isGrading)
	{
		using var h = new RenderHarness(camera: false, device: new BlankDevice());
		ulong camera = 0;
		h.App.AddSystem((Commands commands) =>
		{
			var entity = commands.Spawn().Insert(new Camera2d());
			camera = (isGrading ? entity.Insert(new ColorGrading()) : entity.Insert(DebandDither.Enabled)).Id;
		}).InStage(Stage.Startup).Build();
		h.Frame();
		Assert.True(h.App.GetWorld().Has<Hdr>(camera));
	}

	/// <summary>What the last pass of a camera did.</summary>
	private static string[] DefinesOf(Action<EntityView> set, bool hasHdr = true)
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var camera = h.App.GetWorld().Entity(h.Camera);
		set(camera);
		if (!hasHdr)
		{
			h.Frame();
			camera.Unset<Hdr>();
			device.Defines.Clear();
		}
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
		string[] defines = ["GRADED", "DEBAND_DITHER", "LATER_CURVE", "AGX", "EFFECTS"];
		return [.. device.Defines.Intersect(defines).Order()];
	}

	[Fact]
	public void OnlyWhatDoesSomething()
	{
		ColorGrading brighter = new() { Global = new() { Exposure = 1 } };
		Assert.Empty(DefinesOf(camera => camera.Set<Hdr>().Set(new ColorGrading()).Set(DebandDither.Disabled)));
		Assert.Empty(DefinesOf(camera => camera.Set<Hdr>().Set(new ColorGrading { Global = new() { Hue = float.NaN } })));
		Assert.Empty(DefinesOf(camera => camera.Set<Hdr>().Set(new ColorGrading { Shadows = new() { Gamma = 0 } })));
		Assert.Empty(DefinesOf(camera => camera.Set<Hdr>().Set(default(ColorGrading))));
		Assert.Equal(["EFFECTS", "GRADED"], DefinesOf(camera => camera.Set<Hdr>().Set(brighter)));
		Assert.Equal(["EFFECTS", "GRADED"], DefinesOf(camera => camera.Set<Hdr>().Set(brighter).Set(Tonemapping.Linear)));
		Assert.Equal(["DEBAND_DITHER", "EFFECTS"], DefinesOf(camera => camera.Set<Hdr>().Set(DebandDither.Enabled)));
		// As in Bevy 0.20: given on purpose it lets everything through.
		Assert.Empty(DefinesOf(camera => camera.Set<Hdr>().Set(brighter).Set(DebandDither.Enabled).Set(Tonemapping.None)));
		// Without Hdr, which was taken away.
		Assert.Empty(DefinesOf(camera => { camera.Set(brighter); camera.Set(DebandDither.Enabled); }, hasHdr: false));
		// No material knows these.
		Assert.Equal(["AGX", "EFFECTS", "LATER_CURVE"], DefinesOf(camera => camera.Set(Tonemapping.AgX)));
		Assert.Empty(DefinesOf(camera => camera.Set(Tonemapping.Linear)));
	}

	// Written before there was any of them. What it names is what each brings.
	[Fact]
	public void WithoutTheEffectsNothingOfThem()
	{
		var device = new BlankDevice();
		using var h = WholeScene.Create(device, hasEffects: false);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Contains("OPAQUE", device.Defines);
		string[] defines = ["EFFECTS", "LATER_CURVE", "GRADED", "DEBAND_DITHER", "AUTO_EXPOSURE", "SCREEN_SPACE_REFLECTIONS", "SCENE_DEPTH", "FORWARD_DECAL", "CLUSTERED_DECALS", "ORDER_INDEPENDENT_TRANSPARENCY", "CHROMATIC_ABERRATION", "VIGNETTE", "LENS_DISTORTION", "OTHER_PLACES", "COLOR_LUT", "EDGES", "WEIGHTS", "HIGH", "DENOISE"];
		Assert.Empty(device.Defines.Intersect(defines));
		string[] parts = ["final effects", "final pass with effects", "auto exposure", "last picture", "reflections view", "scene depth view", "decal images view", "decals", "transparent fragments", "transparency", "smaa", "smaa edges", "sharpening", "camera smoothed"];
		Assert.Empty(device.Live.Intersect(parts));
		Assert.All(device.Shaders, code =>
		{
			Assert.DoesNotContain("struct Effects", code);
			Assert.DoesNotContain("later_curve", code);
			// Of the first group, which has the last pass.
			for (var binding = 5; binding < 32; binding++)
				Assert.DoesNotContain($"@group(0) @binding({binding}) var<uniform> effects", code);
		});
	}
}

/// <summary>What <see cref="ColorGrading"/>, <see cref="DebandDither"/> and the later curves show.</summary>
public sealed class ColorGradingTests : LitScene
{
	private static readonly Vector3[] s_lights = [new(4), new(4, 1, 0.25f), new(0.1f, 0.2f, 0.3f), new(0.02f, 0.01f, 0.03f), new(0.4f, 0.75f, 0.1f), Vector3.Zero];

	private Handle<StandardMaterial> _wall;

	private void Has(Tonemapping curve, Vector3 light)
	{
		World.Get<Tonemapping>(_camera) = curve;
		if (_wall == default)
			Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), _wall = Standard.Add(new() { BaseColor = Color.Black }));
		Standard.GetMut(_wall).Emissive = light;
		Frame();
	}

	[GpuTheory]
	[InlineData(Tonemapping.Linear)]
	[InlineData(Tonemapping.AgX)]
	[InlineData(Tonemapping.SomewhatBoringDisplayTransform)]
	[InlineData(Tonemapping.KhronosPbrNeutral)]
	public void LaterCurves(Tonemapping curve)
	{
		foreach (var light in s_lights)
		{
			Has(curve, light);
			ShowsAbout(LightMath.Tone(curve, light));
		}
	}

	public static TheoryData<string> Kinds => new() { "exposure", "temperature", "tint", "hue", "post saturation", "saturation", "contrast", "gamma", "gain", "lift", "range", "all" };

	private static ColorGrading Of(string kind)
	{
		ColorGrading grading = new();
		var all = kind == "all";
		if (all || kind is "exposure")
			grading.Global.Exposure = -0.7f;
		if (all || kind is "temperature")
			grading.Global.Temperature = 0.03f;
		if (all || kind is "tint")
			grading.Global.Tint = -0.02f;
		if (all || kind is "hue")
			grading.Global.Hue = -2;
		if (all || kind is "post saturation")
			grading.Global.PostSaturation = 0.4f;
		if (all || kind is "saturation")
			(grading.Shadows.Saturation, grading.Midtones.Saturation, grading.Highlights.Saturation) = (0, 0.5f, 1.4f);
		if (all || kind is "contrast")
			(grading.Shadows.Contrast, grading.Midtones.Contrast, grading.Highlights.Contrast) = (1.1f, 1.5f, 0.6f);
		if (all || kind is "gamma")
			(grading.Shadows.Gamma, grading.Midtones.Gamma, grading.Highlights.Gamma) = (1.5f, 0.7f, 1.2f);
		if (all || kind is "gain")
			(grading.Shadows.Gain, grading.Midtones.Gain, grading.Highlights.Gain) = (3, 0.5f, 0.1f);
		if (all || kind is "lift")
			(grading.Shadows.Lift, grading.Midtones.Lift, grading.Highlights.Lift) = (0.1f, -0.1f, 0.2f);
		if (all || kind is "range")
			(grading.Global.MidtonesRange, grading.Midtones.Gain) = (new(0.05f, 0.5f), 0.5f);
		return grading;
	}

	[GpuTheory]
	[MemberData(nameof(Kinds))]
	public void Grades(string kind)
	{
		var grading = Of(kind);
		World.Entity(_camera).Set(grading);
		foreach (var curve in new[] { Tonemapping.Linear, Tonemapping.Reinhard })
		foreach (var light in s_lights)
		{
			Has(curve, light);
			ShowsAbout(LightMath.Graded(grading, curve, light));
		}
		// Taken away, it leaves the picture as it was.
		World.Entity(_camera).Unset<ColorGrading>();
		Has(Tonemapping.Reinhard, s_lights[1]);
		ShowsAbout(LightMath.Tone(Tonemapping.Reinhard, s_lights[1]));
	}

	[GpuFact]
	public void GradesTwoCamerasEachItsWay()
	{
		World.Entity(_camera).Set(new ColorGrading { Global = new() { Exposure = -1 } });
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), order: 1, viewport: new() { X = 32, Width = 32, Height = 64 });
		World.Entity(other).Set(Tonemapping.Linear).Set(new ColorGrading { Global = new() { Exposure = 1 } }).Set(new Bloom { Intensity = 0.001f });
		Has(Tonemapping.Linear, new(0.2f));
		ShowsLinear(0.1f, 0.1f, 0.1f, x: 16);
		ShowsLinear(0.4f, 0.4f, 0.4f, x: 48);
	}

	[GpuFact]
	public void NothingBelowStaysNothing()
	{
		// A transparent camera with a lift does not cover what is below it.
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Red);
		var above = SpawnCamera(LookingFrom(0, 0, 5), order: 1);
		World.Get<Camera>(above).ClearColor = ClearColorConfig.Custom(default);
		World.Entity(above).Set(Tonemapping.Linear).Set(ColorGrading.WithIdenticalSections(new(), new() { Lift = 0.5f })).Set(DebandDither.Enabled);
		Frame();
		Assert.Equal(Red, Pixel());
	}

	[GpuFact]
	public void DitherShowsWhatIsBetweenTwoSteps()
	{
		// A quarter of the way from one step of 8 bits to the next, about where the encoding is near a power of 2.2.
		var light = MathF.Pow(100.25f / 255, 2.2f);
		Has(Tonemapping.Linear, new(light));
		var plain = Pixel();
		Assert.Equal((plain, plain), (Pixel(10, 10), Pixel(50, 7)));
		World.Entity(_camera).Set(DebandDither.Enabled);
		Has(Tonemapping.Linear, new(light));
		var pixels = Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64)).ToArray();
		Assert.All(pixels, pixel => Assert.InRange(pixel.G, plain.G - 1, plain.G + 1));
		var share = LightMathSrgb(light) - plain.G;
		Assert.Equal(share, pixels.Average(pixel => pixel.R) - plain.R, 0.1);
		Assert.Equal(share, pixels.Average(pixel => pixel.G) - plain.G, 0.1);
		Assert.True(pixels.Count(pixel => pixel.R != pixel.G) > 100); // each of the three has a pattern of its own
	}

	// Without rounding.
	private static float LightMathSrgb(float linear) => 255 * (1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f);
}
