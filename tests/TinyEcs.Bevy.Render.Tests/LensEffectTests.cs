using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary><see cref="ChromaticAberration"/>, <see cref="LensDistortion"/> and <see cref="Vignette"/>.</summary>
public sealed class LensEffectTests : LitScene
{
	private const float Light = 0.8f;

	[Fact]
	public void OnlyWithValuesThatMakeSense()
	{
		Assert.True(new ChromaticAberration().IsOn && new Vignette().IsOn && new LensDistortion().IsOn && new LensDistortion { Intensity = -0.5f }.IsOn);
		Assert.False(default(ChromaticAberration).IsOn || default(Vignette).IsOn || default(LensDistortion).IsOn);
		foreach (var intensity in new[] { 0, 1e-4f, -1, float.NaN, float.PositiveInfinity })
			Assert.False(new ChromaticAberration { Intensity = intensity }.IsOn);
		foreach (var wrong in new[] { 0, -1, float.NaN, float.PositiveInfinity })
			Assert.False(new Vignette { Intensity = wrong }.IsOn || new Vignette { Radius = wrong }.IsOn || new Vignette { Smoothness = wrong }.IsOn || new Vignette { Roundness = wrong }.IsOn);
		Assert.False(new Vignette { Center = new(float.NaN, 0) }.IsOn);
		foreach (var intensity in new[] { 0, 1e-4f, -1e-4f, float.NaN, float.NegativeInfinity })
			Assert.False(new LensDistortion { Intensity = intensity }.IsOn);
		Assert.False(new LensDistortion { Scale = 0 }.IsOn || new LensDistortion { Scale = float.NaN }.IsOn || new LensDistortion { Center = new(float.NaN, 0) }.IsOn || new LensDistortion { EdgeCurvature = float.PositiveInfinity }.IsOn);
	}

	[Theory]
	[InlineData("CHROMATIC_ABERRATION")]
	[InlineData("VIGNETTE")]
	[InlineData("LENS_DISTORTION")]
	public void TheyBringHdrAndCostNoPass(string define)
	{
		var device = new BlankDevice();
		using (var h = new RenderHarness(camera: false, device: device))
		{
			ulong camera = 0;
			h.App.AddSystem((Commands commands) => camera = commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Target = new() { Image = h.Target } }).Insert<Hdr>().Id).InStage(Stage.Startup).Build();
			h.Frame();
			h.Frame();
			var without = device.Passes.ToArray();
			Assert.DoesNotContain(define, device.Defines);
			var entity = h.App.GetWorld().Entity(camera).Unset<Hdr>();
			if (define == "VIGNETTE")
				entity.Set(new Vignette());
			else if (define == "LENS_DISTORTION")
				entity.Set(new LensDistortion());
			else
				entity.Set(new ChromaticAberration());
			h.Frame();
			h.Frame();
			Assert.True(entity.Has<Hdr>());
			Assert.Equal(without, device.Passes);
			Assert.Contains(define, device.Defines);
			Assert.Empty(h.Errors);
		}
		Assert.Empty(device.Mistakes);
	}

	private void Has<T>(T effect) where T : struct
	{
		World.Entity(_camera).Set<Hdr>().Set(Tonemapping.None).Set(effect);
		Frame();
	}

	private void Lit() => Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), Standard.Add(new() { BaseColor = Color.Black, Emissive = new(Light) }));

	// The left part of the picture shines, up to the middle of a pixel row.
	private void Edge(int to)
	{
		Wall(new() { BaseColor = Color.Black, Unlit = true });
		var half = 5 * MathF.Tan(MathF.PI / 8);
		Spawn(Meshes.Add(Mesh.Rectangle(4, 6)), Standard.Add(new() { BaseColor = Color.Black, Emissive = new(Light) }), At(half * (to / 32f - 1) * (4.99f / 5) - 2, 0, 0.01f));
	}

	private static float Edge(float at, int to) => Light * Math.Clamp(to - at + 0.5f, 0, 1);

	private static Vector3 Rainbow(float t) => Vector3.Clamp(new(1 - 2 * t, 1 - MathF.Abs(2 * t - 1), 2 * t - 1), Vector3.Zero, Vector3.One);

	private void ShowsEdge(int to, float intensity, int most, Func<float, Vector3> color, LensDistortion lens = default)
	{
		for (var x = 1; x < 63; x++)
		{
			var at = Distorted(lens, new Vector2(x + 0.5f, 32.5f) / 64) * 64;
			var (way, wayDown) = ((32 - at.X) * intensity, (32 - at.Y) * intensity);
			var count = MathF.Min(MathF.Ceiling(MathF.Sqrt(way * way + wayDown * wayDown)), most);
			var (sum, weight) = (Vector3.Zero, Vector3.Zero);
			for (var i = 0.5f; i < count; i++)
			{
				sum += Edge(at.X + way * i / count, to) * color(i / count);
				weight += color(i / count);
			}
			ShowsAbout(count <= 1 ? new(Edge(at.X, to)) : sum / weight, x);
		}
	}

	[GpuTheory]
	[InlineData(0.4f, 8)]
	[InlineData(0.4f, 3)]
	[InlineData(0.02f, 8)]
	public void ColoursArePulledApart(float intensity, int most)
	{
		Edge(16);
		Has(new ChromaticAberration { Intensity = intensity, MaxSamples = most });
		ShowsEdge(16, intensity, most, Rainbow);
	}

	[GpuFact]
	public void ByColoursOfYourOwn()
	{
		Edge(16);
		Has(new ChromaticAberration { Intensity = 0.4f, ColorLut = _h.Images.Add(Image.FromPixels(2, 1, [255, 255, 0, 255, 0, 0, 255, 255])) });
		ShowsEdge(16, 0.4f, 8, t => new(1 - t, 1 - t, t));
	}

	[GpuFact]
	public void WithBloom()
	{
		Lit();
		World.Entity(_camera).Set(new Bloom());
		Has(new Vignette());
		var without = Pixel(32, 32);
		// The same light everywhere, so nothing is to be seen of it but at the edge of the glow.
		Has(new ChromaticAberration { Intensity = 0.1f });
		var (r, g, b, a) = Pixel(32, 32);
		Assert.True(Math.Abs(r - without.R) <= 1 && Math.Abs(g - without.G) <= 1 && Math.Abs(b - without.B) <= 1 && a == 255 && r > 100, $"{without} {(r, g, b, a)}");
	}

	private static Vector2 Distorted(LensDistortion lens, Vector2 uv)
	{
		if (!lens.IsOn)
			return uv;
		var (offset, r) = (uv - lens.Center, Vector2.Distance(uv, lens.Center));
		var k1 = lens.Intensity * (MathF.Abs(offset.X) * lens.Multiplier.X + MathF.Abs(offset.Y) * lens.Multiplier.Y) / r;
		var k2 = k1 * lens.Intensity * lens.EdgeCurvature;
		return Vector2.Clamp(offset / r * (r + k1 * r * r * r + k2 * r * r * r * r * r) / lens.Scale + lens.Center, Vector2.Zero, Vector2.One);
	}

	public static TheoryData<LensDistortion> Lenses => new() { new LensDistortion(), new() { Intensity = -0.8f }, new() { Intensity = 1, EdgeCurvature = 2, Center = new(0.8f, 0.4f) }, new() { Scale = 1.3f, Multiplier = new(2, 1) } };

	[GpuTheory]
	[MemberData(nameof(Lenses))]
	public void ThePictureIsBent(LensDistortion lens)
	{
		Edge(16);
		Has(lens);
		ShowsEdge(16, 0, 1, _ => Vector3.One, lens);
		// The colours go apart from where they are seen then.
		Has(new ChromaticAberration { Intensity = 0.4f });
		ShowsEdge(16, 0.4f, 8, Rainbow, lens);
	}

	[GpuFact]
	public void WhatIsTransparentIsBentWithIt()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Transparent);
		World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Image = _h.Target }, Order = -1, ClearColor = ClearColorConfig.Custom(Color.Srgb(0, 1, 0)) });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Standard.Add(new() { BaseColor = Color.Red, Unlit = true }));
		LensDistortion lens = new() { Intensity = -1.5f };
		Has(new LensDistortion { Intensity = 0 });
		var straight = Enumerable.Range(0, 64).Count(x => Pixel(x, 32) == (255, 0, 0, 255));
		Has(lens);
		var bent = Enumerable.Range(0, 64).Count(x => Pixel(x, 32) == (255, 0, 0, 255));
		Assert.True(bent > straight + 1 && Pixel(1, 32) == (0, 255, 0, 255), $"{straight} {bent}");
		// The border has as much of the one as it lacks of the other.
		Assert.All(Enumerable.Range(0, 64), x => Assert.InRange(Linear(Pixel(x, 32).R) + Linear(Pixel(x, 32).G), 0.97f, 1.03f));
	}

	private static float Linear(int value) => Color.Srgb(value / 255f, 0, 0).ToLinear().X;

	private static float Kept(Vignette v, float x, float y, float width, float height)
	{
		var offset = (v.Center - new Vector2(0.5f)) * new Vector2(1, height / width);
		var scale = new Vector2(width, height) / MathF.Min(width, height) / new Vector2(1, v.Roundness);
		if (width >= height)
			scale.X *= float.Lerp(1, height / width, v.EdgeCompensation);
		else
			scale.Y *= float.Lerp(1, width / height, v.EdgeCompensation);
		var distance = ((new Vector2((x + 0.5f) / width, (y + 0.5f) / height) - new Vector2(0.5f) - offset) * scale).Length() / v.Radius;
		return MathF.Pow(Math.Clamp(1 - distance * distance, 0, 1), v.Smoothness);
	}

	public static TheoryData<float, float, float, int, int> Shapes => new()
	{
		{ 0.75f, 1, 1, 64, 64 }, { 1.2f, 1, 1, 64, 32 }, { 1.2f, 1, 0, 64, 32 }, { 1.2f, 1, 0.5f, 24, 64 }, { 0.75f, 2, 1, 64, 64 },
	};

	[GpuTheory]
	[MemberData(nameof(Shapes))]
	public void TheCornersGetDark(float radius, float roundness, float compensation, int width, int height)
	{
		Lit();
		World.Get<Camera>(_camera).Viewport = new() { Width = width, Height = height };
		Vignette vignette = new() { Radius = radius, Roundness = roundness, EdgeCompensation = compensation, Smoothness = 2, Intensity = 0.9f, Center = new(0.4f, 0.6f), Color = Color.Srgb(0, 0, 1) };
		Has(vignette);
		foreach (var (x, y) in new[] { (width / 2, height / 2), (1, 1), (width - 2, 1), (width / 4, height - 3) })
		{
			var gone = (1 - Kept(vignette, x, y, width, height)) * 0.9f;
			ShowsAbout(new Vector3(Light) * (1 - gone) + new Vector3(0, 0, gone), x, y);
		}
	}

	[GpuFact]
	public void WhatIsTransparentStaysSo()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Transparent);
		var below = World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Image = _h.Target }, Order = -1, ClearColor = ClearColorConfig.Custom(Color.Srgb(0, 1, 0)) });
		Frame();
		Assert.Equal((0, 255, 0, 255), Pixel(1, 1));
		Has(new Vignette { Color = Color.Red });
		Assert.Equal((0, 255, 0, 255), Pixel(1, 1));
		Assert.True(below.Exists());
	}
}
