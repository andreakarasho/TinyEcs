using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="Fxaa"/> needs no GPU: its passes and textures.</summary>
public sealed class FxaaPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;

	public FxaaPassTests() => _h = new(device: _device);

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	private EntityView Camera => _h.App.GetWorld().Entity(_h.Camera);

	private string[] Passes()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
		return [.. _device.Passes];
	}

	private int Finished => _device.Live.Count(label => label == "camera finished");

	[Fact]
	public void Defaults()
	{
		Assert.Equal((true, Sensitivity.High, Sensitivity.High), (new Fxaa().Enabled, new Fxaa().EdgeThreshold, new Fxaa().EdgeThresholdMin));
		Assert.False(default(Fxaa).Enabled);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void DisabledMakesNoPass(bool isHdr)
	{
		if (isHdr)
			Camera.Set<Hdr>();
		Passes(); // the first frame clears a new target sooner
		var without = Passes();
		Camera.Set(new Fxaa { Enabled = false });
		Assert.Equal(without, Passes());
		Assert.Equal(0, Finished);
		// Without Hdr the pass over the output smooths; with it there is one more.
		Camera.Set(new Fxaa());
		Assert.Equal(isHdr ? [.. without, "blit pass"] : without, Passes());
		Assert.Equal(isHdr ? 1 : 0, Finished);
	}

	[Fact]
	public void TextureIsThereOnlyWhileWanted()
	{
		var other = _h.App.GetWorld().Entity(_h.SpawnCamera(1, ClearColorConfig.None)).Set<Hdr>();
		Camera.Set<Hdr>();
		foreach (var isWanted in new[] { true, false, true })
		{
			Camera.Set(new Fxaa { Enabled = isWanted });
			Passes();
			Assert.Equal(isWanted ? 1 : 0, Finished);
			Assert.Single(_device.Live, label => label == "camera");
		}
		other.Set(new Fxaa()); // both use one
		Passes();
		Assert.Equal(1, Finished);
	}

	internal static Handle<Shader> ShaderOf(RenderHarness h)
		=> Enumerable.Range(0, h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).Single(shader => h.Shaders.GetMut(shader).ImportName == "tinyecs::fxaa");

	[Fact]
	public void RefusedPipelineMakesNoTexture()
	{
		Camera.Set<Hdr>();
		Passes(); // the first frame clears a new target sooner
		var without = Passes();
		_h.Shaders.GetMut(ShaderOf(_h)).Source = "#import test::nowhere";
		Camera.Set(new Fxaa());
		_h.Frame();
		Assert.Equal(without, _device.Passes);
		Assert.Equal(0, Finished);
		Assert.Contains("tinyecs::fxaa", Assert.Single(_h.Errors).Source);
	}

	[Fact]
	public void TexturesFollowTheSize()
	{
		Camera.Set(new Bloom()).Set(new Fxaa());
		string[]? first = null;
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (300, 2000), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			Passes();
			Passes();
			var live = _device.Live.Order().ToArray();
			Assert.Equal(first ??= live, live);
			Assert.Equal(1, Finished);
		}
	}
}

/// <summary>What <see cref="Fxaa"/> shows, without <see cref="Msaa"/>.</summary>
public sealed class FxaaTests : LitScene
{
	private const float Angle = MathF.PI / 18;

	private static Color Grey(int value) => Color.Srgb(value / 255f, value / 255f, value / 255f);

	// The grey that the eye sees as bright as this, from 0 to 1.
	private static int GreyOf(float luma) => Srgb(luma * luma);

	private static readonly Transform s_turned = new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Angle) };

	/// <summary>31 pixels wide and high.</summary>
	private Handle<StandardMaterial> Quad(StandardMaterial material, Transform? at = null, float size = 2)
	{
		var handle = Standard.Add(material);
		Spawn(Meshes.Add(Mesh.Rectangle(size, size)), handle, at ?? s_turned);
		return handle;
	}

	private void Clear(ulong camera, ClearColorConfig color) => World.Get<Camera>(camera).ClearColor = color;

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private byte[] With(Fxaa? fxaa)
	{
		if (fxaa is { } wanted)
			World.Entity(_camera).Set(wanted);
		else
			World.Entity(_camera).Unset<Fxaa>();
		return Picture();
	}

	private static double MeanLight(byte[] picture) => picture.Where((_, i) => i % 4 < 3).Average(value => (double)Color.Srgb(value / 255f, 0, 0).ToLinear().X);

	private static int Between(byte[] picture, int low, int high) => picture.Where((value, i) => i % 4 == 0 && value > low && value < high).Count();

	/// <summary>Asserts that a pixel whose neighbours all have its colour stays as it is, to the byte. Returns how many others changed.</summary>
	private static int OnlyEdgesChange(byte[] without, byte[] with, int width = 64)
	{
		var height = without.Length / 4 / width;
		int At(byte[] picture, int x, int y) => BitConverter.ToInt32(picture, (Math.Clamp(y, 0, height - 1) * width + Math.Clamp(x, 0, width - 1)) * 4);
		var changed = 0;
		for (var y = 0; y < height; y++)
		for (var x = 0; x < width; x++)
		{
			if (At(without, x, y) == At(with, x, y))
				continue;
			var isFlat = true;
			for (var i = 0; i < 9; i++)
				isFlat &= At(without, x + i % 3 - 1, y + i / 3 - 1) == At(without, x, y);
			Assert.False(isFlat, $"({x}, {y}) changed from {At(without, x, y):x8} to {At(with, x, y):x8}");
			changed++;
		}
		return changed;
	}

	[GpuFact]
	public void SlantedEdge()
	{
		Quad(Unlit(Color.White));
		var without = With(null);
		Assert.Equal(0, Between(without, 30, 225));
		var with = With(new());
		Assert.True(Between(with, 30, 225) > 40, $"{Between(with, 30, 225)}");
		Assert.InRange(MeanLight(with), MeanLight(without) * 0.99, MeanLight(without) * 1.01);
	}

	// The true picture is that of 16 times as many pixels each way, made smaller.
	[GpuFact]
	public void NearerToTheTruth()
	{
		const int fine = 16;
		Quad(Unlit(Color.White));
		var large = _h.Images.Add(Image.NewRenderTarget(64 * fine, 64 * fine));
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1);
		World.Entity(other).Set(Msaa.Off);
		World.Get<Camera>(other).Target = new() { Image = large };
		var without = With(null);
		var with = With(new());
		var truth = new double[64 * 64];
		var picture = _h.Render.ReadImage(large);
		for (var i = 0; i < picture.Length; i += 4)
			truth[i / 4 / (64 * fine) / fine * 64 + i / 4 % (64 * fine) / fine] += picture[i] / 255.0 / (fine * fine);
		double Error(byte[] of) => truth.Select((light, i) => Math.Abs(light - LinearOf((of[i * 4], 0, 0, 0)).X)).Sum();
		Assert.True(Error(with) < Error(without) * 0.5, $"{Error(with)}, {Error(without)} without");
	}

	[GpuFact]
	public void FlatAreaUntouched()
	{
		Clear(_camera, ClearColorConfig.Custom(Color.Srgb(0.1f, 0.3f, 0.2f)));
		Quad(Unlit(Color.Srgb(0.9f, 0.5f, 0.1f)));
		Quad(Unlit(Color.Srgb(0.2f, 0.4f, 1)), s_turned with { Translation = new(1.6f, 1.4f, 0.1f) }); // beyond the corner of the picture
		Assert.True(OnlyEdgesChange(With(null), With(new())) > 100);
	}

	// The square looks the same upside down, so its edges are followed as far in both directions.
	[GpuFact]
	public void SameUpsideDown()
	{
		Quad(Unlit(Color.White));
		var picture = With(new());
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			var (here, there) = (Pixel(x, y).R, Pixel(63 - x, 63 - y).R);
			Assert.True(Math.Abs(here - there) <= 2, $"({x}, {y}): {here}, but {there} on the other side");
		}
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void Disabled(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		Quad(Unlit(Color.White));
		Assert.Equal(With(null), With(new() { Enabled = false }));
	}

	private int Smoothed(Fxaa fxaa) => OnlyEdgesChange(With(null), With(fxaa));

	[GpuFact]
	public void LowSeesLess()
	{
		Clear(_camera, ClearColorConfig.Custom(Grey(GreyOf(0.8f * 0.85f))));
		Quad(Unlit(Grey(GreyOf(0.8f))));
		Assert.True(Smoothed(new()) > 40);
		Assert.Equal(0, Smoothed(new() { EdgeThreshold = Sensitivity.Low }));
	}

	[GpuTheory]
	[InlineData(Sensitivity.Low, 0.25f)]
	[InlineData(Sensitivity.Medium, 0.166f)]
	[InlineData(Sensitivity.High, 0.125f)]
	[InlineData(Sensitivity.Ultra, 0.063f)]
	[InlineData(Sensitivity.Extreme, 0.031f)]
	[InlineData((Sensitivity)99, 0.031f)] // the highest there is
	public void Threshold(Sensitivity sensitivity, float threshold)
	{
		Quad(Unlit(Grey(GreyOf(0.9f))));
		Clear(_camera, ClearColorConfig.Custom(Grey(GreyOf(0.9f * (1 - threshold * 1.25f)))));
		Assert.True(Smoothed(new() { EdgeThreshold = sensitivity }) > 40);
		Clear(_camera, ClearColorConfig.Custom(Grey(GreyOf(0.9f * (1 - threshold * 0.75f)))));
		Assert.Equal(0, Smoothed(new() { EdgeThreshold = sensitivity }));
	}

	// On black. For Ultra and Extreme that is less than a step of 8 bits.
	[GpuTheory]
	[InlineData(Sensitivity.Low, 0.0833f)]
	[InlineData(Sensitivity.Medium, 0.0625f)]
	[InlineData(Sensitivity.High, 0.0312f)]
	public void ThresholdInTheDark(Sensitivity sensitivity, float threshold)
	{
		var quad = Quad(Unlit(Grey(GreyOf(threshold * 1.25f))));
		Assert.True(Smoothed(new() { EdgeThresholdMin = sensitivity }) > 40);
		Standard.GetMut(quad).BaseColor = Grey(GreyOf(threshold * 0.75f));
		Assert.Equal(0, Smoothed(new() { EdgeThresholdMin = sensitivity }));
	}

	[GpuTheory]
	[InlineData(Sensitivity.Ultra, 6, 4)] // brighter by 0.018 and 0.010
	[InlineData(Sensitivity.Extreme, 4, 3)] // by 0.010 and 0.006
	public void ThresholdNearBlack(Sensitivity sensitivity, int seen, int unseen)
	{
		Clear(_camera, ClearColorConfig.Custom(Grey(2)));
		var quad = Quad(Unlit(Grey(seen)));
		Assert.True(Smoothed(new() { EdgeThresholdMin = sensitivity }) > 20);
		Standard.GetMut(quad).BaseColor = Grey(unseen);
		Assert.Equal(0, Smoothed(new() { EdgeThresholdMin = sensitivity }));
	}

	// As without Hdr, where the curve is part of the material. Smoothed before the curve, the middle of the edge would be nearly as bright as the light.
	[GpuTheory]
	[InlineData(Tonemapping.Reinhard)]
	[InlineData(Tonemapping.TonyMcMapface)]
	public void WithHdr(Tonemapping curve)
	{
		World.Get<Tonemapping>(_camera) = curve;
		Quad(new() { BaseColor = Color.Black, Emissive = new(5) });
		var expected = With(new());
		Assert.True(Between(expected, 30, 200) > 40);
		World.Entity(_camera).Set<Hdr>();
		var picture = Picture();
		for (var i = 0; i < picture.Length; i++)
			Assert.True(Math.Abs(picture[i] - expected[i]) <= 1, $"({i / 4 % 64}, {i / 256}): expected {expected[i]}, got {picture[i]}");
	}

	[GpuFact]
	public void WithBloomAndHdr()
	{
		World.Entity(_camera).Set(new Bloom()).Set(Tonemapping.TonyMcMapface);
		Quad(new() { BaseColor = Color.Black, Emissive = new(5) });
		var without = With(null);
		var with = With(new());
		var smoothed = 0;
		for (var i = 0; i < with.Length; i += 4)
			smoothed += Math.Abs(with[i] - without[i]) > 20 ? 1 : 0;
		Assert.True(smoothed > 40, $"{smoothed}");
		// The glow is even enough to be no edge.
		foreach (var (x, y) in new[] { (32, 32), (4, 32), (32, 4), (60, 60) })
		{
			var at = (y * 64 + x) * 4;
			Assert.True(with[at] > 0);
			Assert.Equal(without[at], with[at]);
		}
	}

	// Each pixel is what is below, the square, or a mix of the two: no darker or brighter fringe.
	// What is dark is told from the transparent background by its alpha alone.
	[GpuTheory]
	[InlineData(false, 255, 0)]
	[InlineData(true, 255, 0)]
	[InlineData(false, 0, 0)]
	[InlineData(true, 0, 0)]
	[InlineData(false, 3, 3)]
	[InlineData(true, 3, 3)]
	public void OverAnotherCamera(bool isHdr, int red, int other)
	{
		Clear(_camera, ClearColorConfig.Custom(Grey(188)));
		World.Entity(_camera).Set(RenderLayers.Layer(1)); // sees no square
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		Clear(upper, ClearColorConfig.None);
		World.Entity(upper).Set(Msaa.Off).Set(new Fxaa());
		if (isHdr)
			World.Entity(upper).Set<Hdr>();
		var color = (red, other, other, 255);
		Quad(Unlit(Color.Srgb(red / 255f, other / 255f, other / 255f)));
		Frame();
		var (below, square) = (LinearOf((188, 188, 188, 255)).X, LinearOf(color));
		var mixed = 0;
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			var pixel = Pixel(x, y);
			var share = (below - LinearOf(pixel).Y) / (below - square.Y);
			Assert.True(pixel.G == pixel.B && pixel.A == 255 && Math.Abs(pixel.R - Srgb(below + (square.X - below) * share)) <= 2, $"({x}, {y}): {pixel}");
			mixed += share is > 0.1f and < 0.9f ? 1 : 0;
		}
		Assert.True(mixed > 40, $"{mixed}");
		Assert.Equal((color, (188, 188, 188, 255)), (Pixel(), Pixel(2, 2)));
	}

	// The alpha changes by 0.11, too little to be an edge, and the brightness by 0.10, which in the dark is one.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SmallChangeOfAlphaHidesNoEdge(bool isHdr)
	{
		Clear(_camera, ClearColorConfig.Custom(Color.White));
		World.Entity(_camera).Set(RenderLayers.Layer(1));
		var upper = SpawnCamera(LookingFrom(0, 0, 5), 1);
		Clear(upper, ClearColorConfig.None);
		World.Entity(upper).Set(Msaa.Off);
		if (isHdr)
			World.Entity(upper).Set<Hdr>();
		Quad(Unlit(Color.Black with { A = 0.88f }) with { AlphaMode = AlphaMode.Blend }, new Transform(), size: 6); // all of the picture
		Quad(Unlit(Grey(26) with { A = 0.917f }) with { AlphaMode = AlphaMode.Blend }, s_turned with { Translation = new(0, 0, 0.1f) });
		var without = Picture();
		World.Entity(upper).Set(new Fxaa());
		var changed = OnlyEdgesChange(without, Picture());
		Assert.True(changed > 100, $"{changed}");
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void PartOfTheTarget(bool isHdr)
	{
		Clear(_camera, ClearColorConfig.Custom(Color.Blue));
		World.Entity(_camera).Set(RenderLayers.Layer(1));
		// Across the left border of the picture, and not the right one: a read beyond it must find neither the other side nor the camera below.
		Quad(Unlit(Color.White), s_turned with { Translation = new(-1.5f, 0, 0) }, size: 3);
		var alone = _h.Images.Add(Image.NewRenderTarget(32, 32));
		var part = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 16, Y = 8, Width = 32, Height = 32 });
		var whole = SpawnCamera(LookingFrom(0, 0, 5), 2);
		World.Get<Camera>(whole).Target = new() { Image = alone };
		foreach (var camera in new[] { part, whole })
		{
			World.Entity(camera).Set(Msaa.Off);
			if (isHdr)
				World.Entity(camera).Set<Hdr>();
		}
		Frame();
		var without = _h.Render.ReadImage(alone);
		World.Entity(part).Set(new Fxaa());
		World.Entity(whole).Set(new Fxaa());
		Frame();
		var with = _h.Render.ReadImage(alone);
		Assert.True(OnlyEdgesChange(without, with, 32) > 20);
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			var at = ((y - 8) * 32 + x - 16) * 4;
			var expected = x is >= 16 and < 48 && y is >= 8 and < 40 ? (with[at], with[at + 1], with[at + 2], with[at + 3]) : Blue;
			Assert.Equal((x, y, expected), (x, y, Pixel(x, y)));
		}
	}

	[GpuFact]
	public void ResizedWithEverythingOn()
	{
		Quad(new() { BaseColor = Color.Black, Emissive = new(5) });
		// In a picture of one pixel all four samples miss the square, and show the sky.
		var sky = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black));
		World.Entity(_camera).Set(Msaa.Sample4).Set(Tonemapping.TonyMcMapface).Set(new Bloom()).Set(new Fxaa())
			.Set(new Skybox { Image = sky }).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky }).Set(new DistanceFog());
		var first = Picture();
		foreach (var (width, height) in new[] { (1, 1), (1920, 30), (300, 2000), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			var with = With(new());
			var without = With(null);
			var middle = (height / 2 * width + width / 2) * 4;
			Assert.True(without[middle] > 50, $"{width}x{height}: {without[middle]}");
			Assert.Equal(without[middle], with[middle]);
		}
		Assert.Equal(first, With(new()));
	}

	[GpuTheory]
	[InlineData("camera finished")]
	[InlineData("camera finished view")]
	[InlineData("fxaa")]
	public void Refused(string label)
	{
		World.Entity(_camera).Set<Hdr>();
		Quad(Unlit(Color.White));
		var without = With(null);
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			World.Entity(_camera).Set(new Fxaa());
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

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void RefusedPipeline(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		Quad(Unlit(Color.White));
		var without = With(null);
		_h.Shaders.GetMut(FxaaPassTests.ShaderOf(_h)).Source += "oops";
		World.Entity(_camera).Set(new Fxaa());
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Equal(without, _h.Render.ReadImage(_h.Target));
		}
		Assert.Contains("tinyecs::fxaa", Assert.Single(_h.Errors).Source);
	}
}

/// <summary>2D cameras with <see cref="Fxaa"/>.</summary>
public sealed class Fxaa2dTests : IDisposable
{
	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void In2D(bool isHdr)
	{
		var camera = _h.App.GetWorld().Entity(_h.Camera).Set(Msaa.Off);
		if (isHdr)
			camera.Set<Hdr>();
		_h.App.GetWorld().Entity().Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 18) }).Set(Sprite.FromColor(Color.White, new(31, 31)));
		int Between()
		{
			_h.Frame();
			Assert.Empty(_h.Errors);
			return Enumerable.Range(0, 64 * 64).Count(i => _h.Pixel(i % 64, i / 64).R is > 30 and < 225);
		}
		Assert.Equal(0, Between());
		camera.Set(new Fxaa());
		Assert.True(Between() > 40);
		Assert.Equal(((255, 255, 255, 255), (0, 0, 0, 255)), (_h.Pixel(32, 32), _h.Pixel(4, 4)));
	}
}
