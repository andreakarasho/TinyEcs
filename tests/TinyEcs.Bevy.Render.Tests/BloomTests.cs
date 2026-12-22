using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The numbers of <see cref="Bloom"/>, and what of it needs no GPU.</summary>
public sealed class BloomMathTests
{
	private static void AreShares(Bloom bloom, params float[] expected)
	{
		for (var level = 0; level < expected.Length; level++)
			Assert.Equal(expected[level], BloomMath.Share(bloom, level, expected.Length), 0.0001f);
	}

	[Fact]
	public void Shares()
	{
		AreShares(new(), 0.15f, 0.7177f, 0.7443f, 0.745f, 0.745f, 0.745f, 0.745f, 0.745f);
		AreShares(Bloom.Natural, 0.15f, 0.7177f, 0.7443f, 0.745f, 0.745f, 0.745f, 0.745f, 0.745f);
		AreShares(Bloom.OldSchool, 0.05f, 0.7179f, 0.7492f, 0.75f, 0.75f, 0.75f, 0.75f, 0.75f);
		AreShares(Bloom.ScreenBlur, 1, 1, 1, 0.7143f, 0.2857f, 0, 0, 0);
	}

	[Theory]
	[InlineData(1920, 1080, 512, 8192, 910, 512, 8)]
	[InlineData(64, 64, 512, 8192, 512, 512, 8)]
	[InlineData(1920, 30, 512, 8192, 8192, 128, 8)] // 32768 wide without the limit
	[InlineData(1920, 1080, 1, 8192, 14, 8, 2)] // as with 8
	[InlineData(1920, 1080, -5, 8192, 14, 8, 2)]
	[InlineData(1920, 1080, int.MaxValue, 8192, 8192, 4608, 12)]
	[InlineData(1, 1, 512, 8192, 512, 512, 8)]
	[InlineData(1, 2000, 512, 8192, 1, 512, 8)]
	[InlineData(16384, 1, 512, 8192, 8192, 1, 8)]
	public void Sizes(int width, int height, int dimension, int most, int expectedWidth, int expectedHeight, int levels)
	{
		var size = BloomMath.SizeOf(new() { MaxMipDimension = dimension }, width, height, most);
		Assert.Equal((expectedWidth, expectedHeight, levels), size);
		Assert.True(1 << (levels - 1) <= Math.Max(size.Width, size.Height)); // no GPU makes more
	}

	[Fact]
	public void NonsenseIsNoNaN()
	{
		static void AreSane(Bloom bloom, float most = 1)
		{
			for (var level = 0; level < 8; level++)
				Assert.InRange(BloomMath.Share(bloom, level, 8), 0, most);
		}
		foreach (var mode in new[] { BloomCompositeMode.EnergyConserving, BloomCompositeMode.Additive })
		foreach (var odd in new[] { 0, 1, -1, 2, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
		{
			var most = mode == BloomCompositeMode.Additive ? 3f : 1;
			AreSane(new() { CompositeMode = mode, HighPassFrequency = odd }, most);
			AreSane(new() { CompositeMode = mode, LowFrequencyBoostCurvature = odd }, most);
			AreSane(new() { CompositeMode = mode, LowFrequencyBoost = odd }, most);
			AreSane(new() { CompositeMode = mode, Intensity = odd }, most);
			AreSane(new() { CompositeMode = mode, Intensity = odd, HighPassFrequency = odd, LowFrequencyBoostCurvature = odd, LowFrequencyBoost = odd }, 5);
		}
		AreShares(new() { HighPassFrequency = 0 }, 0, 0, 0, 0);
		AreShares(new() { LowFrequencyBoostCurvature = 1 }, 0.15f, 0.745f, 0.745f, 0.745f);
	}

	[Fact]
	public void BringsHdr()
	{
		using var h = new RenderHarness(camera: false, device: new BlankDevice());
		ulong camera = 0;
		h.App.AddSystem((Commands commands) => { camera = commands.Spawn().Insert(new Camera2d()).Insert(new Bloom()).Id; }).InStage(Stage.Startup).Build();
		h.Frame();
		Assert.True(h.App.GetWorld().Has<Hdr>(camera));
	}

	/// <summary>A camera with <see cref="Bloom"/> on a <see cref="BlankDevice"/>.</summary>
	private static (BlankDevice Device, RenderHarness H) Blank()
	{
		var device = new BlankDevice();
		var h = new RenderHarness(device: device);
		h.App.GetWorld().Entity(h.Camera).Set(new Bloom());
		return (device, h);
	}

	private static int BloomPasses(BlankDevice device) => device.Passes.Count(pass => pass == "bloom pass");

	[Fact]
	public void TexturesFollowTheSize()
	{
		var (device, h) = Blank();
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (300, 2000), (64, 64) })
		{
			var target = h.Images.GetMut(h.Target);
			(target.Width, target.Height) = (width, height);
			for (var i = 0; i < 2; i++)
				h.Frame();
			Assert.Single(device.Live, label => label == "bloom");
			Assert.Equal(8, device.Live.Count(label => label == "bloom view"));
			Assert.Equal(15, BloomPasses(device)); // 8 down and 7 up; the last one up is that over the target
		}
		h.App.GetWorld().Entity(h.Camera).Unset<Bloom>();
		h.Frame();
		Assert.DoesNotContain("bloom", device.Live);
		Assert.Empty(h.Errors);
		h.Dispose();
		Assert.Empty(device.Live);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void WarmFrameMakesTwoBindGroups()
	{
		var (device, h) = Blank();
		h.Frame();
		device.Calls.Clear();
		for (var i = 0; i < 10; i++)
			h.Frame();
		// That of the camera's picture, and that of the last pass.
		Assert.Equal(20, device.Calls.Count(call => call.StartsWith("Make")));
		h.Dispose();
	}

	public static TheoryData<Bloom> WithoutEffect => new()
	{
		default(Bloom), new() { Intensity = 0 }, new() { Intensity = -1 }, new() { HighPassFrequency = 0 }, new() { Intensity = float.NaN },
		new() { LowFrequencyBoostCurvature = float.NaN }, new() { Scale = new(float.PositiveInfinity, 1) },
		new() { Prefilter = new() { Threshold = float.NaN } }, new() { Prefilter = new() { ThresholdSoftness = float.NaN } },
	};

	[Fact]
	public void NothingToAddMakesNoPass()
	{
		var (device, h) = Blank();
		foreach (var bloom in WithoutEffect.Select(row => (Bloom)row[0]))
		{
			h.Get<Bloom>(h.Camera) = bloom;
			h.Frame();
			Assert.Equal(0, BloomPasses(device));
		}
		// Bevy too leaves it out where the light is cut off at white already.
		h.Get<Bloom>(h.Camera) = new();
		h.App.GetWorld().Entity(h.Camera).Unset<Hdr>();
		h.Frame();
		Assert.Equal(0, BloomPasses(device));
		Assert.Empty(h.Errors);
		h.Dispose();
	}
}

/// <summary>What <see cref="Bloom"/> shows: a square of 20 pixels in the middle, on black, without a tone curve.</summary>
public sealed class BloomTests : LitScene
{
	// Pixels from the square: the last to the left of it is 21, the first to the right 42.
	private const int Before = 21, After = 42;

	private const float PixelSize = 5 * 0.41421356f / 32;

	private void Glow(Bloom bloom) => World.Entity(_camera).Set(bloom);

	private Handle<StandardMaterial> Square(float light, int size = 20, float alpha = 1)
	{
		var material = Standard.Add(new() { BaseColor = Color.Black with { A = alpha }, Emissive = new(light) });
		Spawn(Meshes.Add(Mesh.Rectangle(size * PixelSize, size * PixelSize)), material);
		return material;
	}

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private byte[] WithoutBloom()
	{
		World.Entity(_camera).Set<Hdr>().Unset<Bloom>();
		return Picture();
	}

	// To the left, right, up and down.
	private int[] Around(int distance) => [Pixel(Before - distance).R, Pixel(After + distance).R, Pixel(32, Before - distance).R, Pixel(32, After + distance).R];

	private void GlowsOutwards()
	{
		var last = 255;
		foreach (var distance in new[] { 0, 3, 7, 12, 20 })
		{
			var around = Around(distance);
			Assert.True(around.Max() - around.Min() <= 2, $"{distance} away: {string.Join(", ", around)}");
			Assert.InRange(around[0], 1, last - 1);
			last = around[0];
		}
	}

	[GpuFact]
	public void AroundASquare()
	{
		Square(2);
		Glow(new());
		Frame();
		GlowsOutwards();
		Assert.Equal(White, Pixel());
	}

	[GpuFact]
	public void EvenPictureStays()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f));
		var without = WithoutBloom();
		Glow(new());
		var with = Picture();
		for (var i = 0; i < with.Length; i++)
			Assert.InRange(with[i], without[i] - 3, without[i] + 3);
	}

	[GpuFact]
	public void IntensityZero()
	{
		Square(5);
		var without = WithoutBloom();
		foreach (var bloom in BloomMathTests.WithoutEffect.Select(row => (Bloom)row[0]))
		{
			Glow(bloom);
			Assert.Equal(without, Picture());
		}
	}

	[GpuFact]
	public void Threshold()
	{
		var square = Square(0.3f);
		var without = WithoutBloom();
		Glow(Bloom.OldSchool);
		Assert.Equal(without, Picture());
		Standard.GetMut(square).Emissive = new(5);
		Frame();
		GlowsOutwards();
	}

	[GpuFact]
	public void SoftThreshold()
	{
		Square(0.55f);
		var without = WithoutBloom();
		Bloom Below(float softness) => Bloom.OldSchool with { Intensity = 0.15f, Prefilter = new() { Threshold = 0.6f, ThresholdSoftness = softness } };
		Glow(Below(0));
		Assert.Equal(without, Picture());
		Glow(Below(1));
		Frame();
		GlowsOutwards();
	}

	// Only the blurred picture is shown, and blurring changes nothing of an even one but by the weight against flickering.
	[GpuTheory]
	[InlineData(1)]
	[InlineData(5)]
	[InlineData(40)]
	public void BrightLightCountsLess(float light)
	{
		Wall(new() { BaseColor = Color.Black, Emissive = new(light) });
		World.Get<Tonemapping>(_camera) = Tonemapping.Reinhard;
		Glow(new() { Intensity = 1, LowFrequencyBoost = 0 });
		Frame();
		var (corner, middle) = (light / 8, light / 2);
		var calm = 4 * corner / (1 + corner / 4) + middle / (1 + middle / 4);
		var shown = calm / (1 + calm);
		ShowsLinear(shown, shown, shown);
		ShowsLinear(shown, shown, shown, 5, 50);
	}

	[GpuFact]
	public void Additive()
	{
		Square(0.4f);
		WithoutBloom();
		var without = Pixel().R;
		Glow(new() { CompositeMode = BloomCompositeMode.Additive });
		Frame();
		Assert.True(Pixel().R > without + 5, $"{Pixel()}, {without} without");
		GlowsOutwards();
	}

	[GpuFact]
	public void EnergyConserving()
	{
		Square(0.4f);
		WithoutBloom();
		var without = Pixel().R;
		Glow(new());
		Frame();
		Assert.True(Pixel().R <= without, $"{Pixel()}, {without} without");
		GlowsOutwards();
	}

	[GpuFact]
	public void Scale()
	{
		Square(20, size: 4);
		// How far to the right and down it is brighter than that.
		(int, int) Reach()
		{
			Frame();
			return (Enumerable.Range(34, 30).TakeWhile(x => Pixel(x).R > 60).Count(), Enumerable.Range(34, 30).TakeWhile(y => Pixel(32, y).R > 60).Count());
		}
		Glow(new());
		var (right, down) = Reach();
		Assert.Equal(right, down);
		Glow(Bloom.Anamorphic);
		(right, down) = Reach();
		Assert.True(down > 0 && right > 2 * down, $"{right} to the right, {down} down");
	}

	[GpuTheory]
	[InlineData(Tonemapping.None)]
	[InlineData(Tonemapping.TonyMcMapface)]
	public void OverAnotherCamera(Tonemapping curve)
	{
		const int grey = 100;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(grey / 255f, grey / 255f, grey / 255f));
		World.Entity(_camera).Set(RenderLayers.Layer(1)); // sees no square
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		World.Get<Camera>(upper).ClearColor = ClearColorConfig.None;
		World.Entity(upper).Set(curve);
		Square(5, size: 8);
		// Without the widest levels, or the glow would reach all of so small a picture.
		World.Entity(upper).Set(new Bloom { HighPassFrequency = 0.3f });
		Frame();
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			var (r, g, b, a) = Pixel(x, y);
			Assert.True(r >= grey && g >= grey && b >= grey && a == 255, $"({x}, {y}): {(r, g, b, a)}");
		}
		Assert.InRange(Pixel(2, 2).R, grey, grey + 1);
		Assert.True(Pixel(38).R > grey + 5, $"{Pixel(38)}");
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(26)]
	[InlineData(128)]
	public void EmptyCameraLeavesWhatIsBelow(int grey)
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(grey / 255f, grey / 255f, grey / 255f));
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		World.Get<Camera>(upper).ClearColor = ClearColorConfig.None;
		World.Entity(upper).Set(Tonemapping.TonyMcMapface).Set(new Bloom());
		Frame();
		Assert.Equal((grey, grey, grey, 255), Pixel());
	}

	// Each has its own, whatever the one before it left. One whose post process does not run has none.
	[GpuFact]
	public void SeveralCameras()
	{
		Square(2);
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 32 };
		foreach (var (x, y, bloom) in new (int, int, Bloom?)[] { (32, 0, null), (0, 32, Bloom.ScreenBlur), (32, 32, new()) })
		{
			var camera = World.Entity(SpawnCamera(LookingFrom(0, 0, 5), 1 + x + y, new() { X = x, Y = y, Width = 32, Height = 32 })).Set<Hdr>().Set(Msaa.Off);
			if (bloom is { } wanted)
				camera.Set(wanted);
		}
		Glow(new());
		_h.Render.App.ConfigureSets(Core3dSets.PostProcess).RunIf((Res<CurrentView> current) => current.Value.Index != 3);
		Frame();
		// Two pixels to the left of the square, in each.
		var (natural, none, blurred, off) = (Pixel(8, 16).R, Pixel(32 + 8, 16).R, Pixel(8, 32 + 16).R, Pixel(32 + 8, 32 + 16).R);
		Assert.True(natural > 0 && blurred > natural, $"{natural}, {blurred}");
		Assert.Equal((0, 0), (none, off));
	}

	private struct Bright : IMaterial<Bright>
	{
		// The number is no constant, or the compiler would find out.
		public const string Shader = """
			#import tinyecs::mesh3d
			@group(2) @binding(0) var<uniform> light: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return vec4f(light.rgb * light.rgb, 1);
			}
			""";

		public float Root;

		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, new Vector4(Root));
	}

	private Handle<Bright> SquareOf(float root, int size)
	{
		_h.App.AddPlugin(new MaterialPlugin<Bright> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::bright", Source = Bright.Shader }) });
		var material = Materials<Bright>().Add(new() { Root = root });
		Spawn(Meshes.Add(Mesh.Rectangle(size * PixelSize, size * PixelSize)), material);
		return material;
	}

	// The square of the number is infinite. It glows as the brightest light that there is, but for its edge: a filter blurs only what is a number.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void VeryBright(bool isAdditive)
	{
		var square = SquareOf(MathF.Sqrt(65504), 20);
		Glow(new() { CompositeMode = isAdditive ? BloomCompositeMode.Additive : BloomCompositeMode.EnergyConserving });
		int[] distances = [4, 10, 20];
		Frame();
		var bright = distances.SelectMany(Around).ToArray();
		Materials<Bright>().GetMut(square).Root = 1e30f;
		var picture = Picture();
		Assert.Equal(White, Pixel());
		Assert.All(picture, value => Assert.True(value > 25, $"{value}")); // nowhere black
		foreach (var (light, expected) in distances.SelectMany(Around).Zip(bright))
			Assert.InRange(light, expected * 0.8f, expected + 3);
	}

	// More than the levels can hold is the most that they can, not black.
	[GpuFact]
	public void MoreThanTheLevelsHold()
	{
		SquareOf(255.9f, 60);
		World.Get<Tonemapping>(_camera) = Tonemapping.AcesFitted;
		Glow(new() { CompositeMode = BloomCompositeMode.Additive, Intensity = 1e30f });
		var picture = Picture();
		for (var i = 0; i < picture.Length; i++)
			Assert.True(picture[i] > 250, $"({i / 4 % 64}, {i / 256}): {picture[i]}");
	}

	[GpuFact]
	public void WhatIsNoNumberDoesNotSpread()
	{
		SquareOf(float.NaN, 4);
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f));
		Glow(new());
		Frame();
		foreach (var (x, y) in new[] { (2, 2), (20, 32), (26, 32), (32, 40), (61, 61) })
			Assert.InRange(Pixel(x, y).R, 118, 130);
	}

	[GpuFact]
	public void Resized()
	{
		Square(5);
		Glow(new());
		var first = Picture();
		foreach (var (width, height) in new[] { (1, 1), (1920, 30), (300, 2000), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			var picture = Picture();
			int At(int x, int y) => picture[(y * width + x) * 4];
			Assert.Equal(255, At(width / 2, height / 2));
			if (width == 1)
				continue;
			// The square is as large a part of the height, whatever the width.
			var (edge, step) = (width / 2 - height * 10 / 64, Math.Max(height / 32, 1));
			var (near, farther) = edge > step * 4 ? (At(edge - step * 2, height / 2), At(edge - step * 4, height / 2))
				: (At(width / 2, height / 2 - height * 10 / 64 - step * 2), At(width / 2, height / 2 - height * 10 / 64 - step * 4));
			Assert.True(near > farther && farther > 0, $"{width}x{height}: {near}, {farther}");
		}
		Assert.Equal(first, _h.Render.ReadImage(_h.Target));
	}

	[GpuTheory]
	[InlineData("bloom")]
	[InlineData("bloom view")]
	[InlineData("bloom source")]
	[InlineData("bloom settings")]
	[InlineData("final pass with bloom")]
	public void Refused(string label)
	{
		Square(5);
		var without = WithoutBloom();
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			Glow(new());
			for (var i = 0; i < 3; i++)
			{
				_h.Frame();
				Assert.Equal(without, _h.Render.ReadImage(_h.Target));
			}
			Assert.Equal(label, Assert.Single(_h.Errors).Source);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}
}

/// <summary>2D cameras with <see cref="Bloom"/>.</summary>
public sealed class Bloom2dTests : IDisposable
{
	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	[GpuFact]
	public void In2D()
	{
		_h.App.GetWorld().Entity(_h.Camera).Set(new Bloom());
		_h.App.GetWorld().Entity().Set(new Transform()).Set(Sprite.FromColor(Color.Srgb(5, 0, 0), new(20, 20)));
		_h.Frame();
		Assert.Empty(_h.Errors);
		var last = 255;
		foreach (var distance in new[] { 0, 3, 7, 12 })
		{
			var (r, g, b, _) = _h.Pixel(21 - distance, 32);
			Assert.InRange(r, 1, last);
			Assert.Equal((0, 0), (g, b));
			Assert.InRange(_h.Pixel(42 + distance, 32).R, r - 2, r + 2);
			last = r;
		}
		Assert.True(last < 255);
	}
}
