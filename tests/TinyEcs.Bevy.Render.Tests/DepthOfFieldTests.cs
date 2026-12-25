using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="DepthOfField"/> needs no GPU: its formula, its passes and its textures.</summary>
public sealed class DepthOfFieldPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly EntityView _camera;

	public DepthOfFieldPassTests()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_camera = _h.App.GetWorld().Entity().Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = _h.Target } });
		_h.Frame(); // the first frame clears a new target sooner
	}

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	private string[] Passes()
	{
		_h.Frame();
		return [.. _device.Passes];
	}

	private int Live(string label) => _device.Live.Count(live => live == label);

	private static readonly string[] s_with = ["prepass", "camera pass", "depth of field", "depth of field", "clear pass", "blit pass"];

	/// <summary>Of a camera with a field of view of 45 degrees.</summary>
	private static readonly float s_focalLength = 0.5f * new DepthOfField().SensorHeight / MathF.Tan(MathF.PI / 8);

	[Fact]
	public void Diameter()
	{
		DepthOfField lens = new();
		float At(float inverseDistance) => DepthOfFieldMath.Diameter(lens, s_focalLength, inverseDistance, 1080);
		Assert.Equal(2.9f, At(0), 0.05f);
		Assert.Equal(0, At(1 / 10f));
		Assert.True(At(1 / 2f) > At(1 / 5f) && At(1 / 5f) > 0);
		Assert.Equal(64, At(1000));
		var twenty = At(1 / 20f);
		lens.MaxDepth = 20;
		Assert.Equal((twenty, twenty, 0), (At(0), At(1 / 1000f), At(1 / 10f)));
		// The lens itself is no shorter than what it would focus on.
		foreach (var focus in new[] { s_focalLength, s_focalLength / 2, float.Epsilon })
			Assert.Equal(0, DepthOfFieldMath.Diameter(new() { FocalDistance = focus }, s_focalLength, 0, 1080));
		// More than anyone sees would stop the driver.
		Assert.Equal(256, DepthOfFieldMath.Diameter(new() { ApertureFStops = 1e-20f, MaxCircleOfConfusionDiameter = 1e9f }, s_focalLength, 0, 1080));
	}

	[Fact]
	public void DiameterIsThatOfBevy()
	{
		var random = new Random(3);
		double Between(double low, double high) => low * Math.Pow(high / low, random.NextDouble());
		for (var i = 0; i < 1000; i++)
		{
			DepthOfField lens = new()
			{
				FocalDistance = (float)Between(0.3, 100), SensorHeight = (float)Between(0.005, 0.05), ApertureFStops = (float)Between(0.05, 20), MaxDepth = (float)Between(1, 1000),
			};
			var (distance, fov, height) = (Between(0.1, 1000), Between(0.2, 2), random.Next(1, 3000));
			var focalLength = 0.5 * lens.SensorHeight / Math.Tan(fov / 2);
			var scale = focalLength * focalLength / (lens.SensorHeight * (double)lens.ApertureFStops);
			var depth = Math.Min(distance, lens.MaxDepth);
			var expected = Math.Min(scale * Math.Abs(depth - lens.FocalDistance) / (depth * (lens.FocalDistance - focalLength)) * height, lens.MaxCircleOfConfusionDiameter);
			// Beside the focus two numbers that are nearly the same are subtracted.
			Assert.Equal(expected, DepthOfFieldMath.Diameter(lens, (float)focalLength, (float)(1 / distance), height), expected * 0.001 + 0.001);
		}
	}

	[Fact]
	public void Off()
	{
		_camera.Set(new ScreenSpaceAmbientOcclusion());
		var without = Passes();
		foreach (var lens in new DepthOfField[] { default, new() { FocalDistance = 0.02f }, new() { ApertureFStops = float.NaN }, new() { ApertureFStops = float.Epsilon }, new() { MaxCircleOfConfusionDiameter = 0 }, new() { MaxDepth = -1 } })
		{
			_camera.Set(lens);
			Assert.Equal(without, Passes());
			Assert.Equal((0, 0), (Live("camera other"), Live("camera third")));
		}
		_camera.Set(new DepthOfField());
		Assert.Equal([.. without[..^2], "depth of field", "depth of field", .. without[^2..]], Passes());
		Assert.Empty(_h.Errors);
	}

	// Its rays are parallel: there is no lens.
	[Fact]
	public void Orthographic()
	{
		var without = Passes();
		_camera.Set(new Projection()).Set(new DepthOfField());
		Assert.Equal(without, Passes());
		_camera.Set(Projection.Perspective());
		Assert.Equal(s_with, Passes());
		Assert.Empty(_h.Errors);
	}

	// Before the bloom: a lens blurs the light before it glares.
	[Theory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void Order(DepthOfFieldMode mode)
	{
		_camera.Set<Hdr>().Set(new Bloom()).Set(new Fxaa()).Set(new MotionBlur()).Set(new DepthOfField { Mode = mode });
		for (var seed = 0; seed < 10; seed++)
		{
			_h.Render.App.ShuffleSeed = seed;
			Assert.Equal(["prepass", "camera pass", "motion blur", "depth of field", "bloom pass", "clear pass", "blit pass"], Passes().Distinct());
		}
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void Freed()
	{
		foreach (var msaa in new[] { Msaa.Off, Msaa.Sample4 })
		{
			_camera.Set(msaa).Set(new DepthOfField { Mode = DepthOfFieldMode.Bokeh });
			Assert.Equal(s_with, Passes());
			Assert.Equal((1, 1, 1), (Live("camera"), Live("camera other"), Live("camera third")));
			_camera.Set(new DepthOfField());
			Assert.Equal(s_with, Passes());
			Passes();
			Assert.Equal((1, 1, 0), (Live("camera"), Live("camera other"), Live("camera third")));
			_camera.Unset<DepthOfField>();
			Passes();
			Assert.Equal((1, 0, 0), (Live("camera"), Live("camera other"), Live("camera third")));
		}
		Assert.Empty(_h.Errors);
	}

	[Theory]
	[InlineData("camera other", DepthOfFieldMode.Gaussian)]
	[InlineData("camera other view", DepthOfFieldMode.Bokeh)]
	[InlineData("camera third", DepthOfFieldMode.Bokeh)]
	[InlineData("camera third view", DepthOfFieldMode.Bokeh)]
	[InlineData("depth of field", DepthOfFieldMode.Gaussian)]
	[InlineData("depth of field", DepthOfFieldMode.Bokeh)]
	[InlineData("depth of field uniforms", DepthOfFieldMode.Gaussian)]
	public void Refused(string label, DepthOfFieldMode mode)
	{
		_device.Refuses = made => made == label;
		_camera.Set(new DepthOfField { Mode = mode });
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_with.Where(pass => pass != "depth of field"), Passes());
		Assert.Equal(label, Assert.Single(_h.Errors).Source);
		// It is tried again once it was not wanted for a frame.
		_device.Refuses = null;
		_camera.Unset<DepthOfField>();
		Passes();
		_camera.Set(new DepthOfField { Mode = mode });
		Assert.Equal(s_with, Passes());
	}
}

/// <summary>What <see cref="DepthOfField"/> shows, of things that are 5 m away unless said. Its light is as <see cref="EffectMath"/> says.</summary>
public sealed class DepthOfFieldTests : LitScene
{
	/// <summary>Of a pixel, in metres, 5 m away.</summary>
	private static readonly float s_pixel = 10 * MathF.Tan(MathF.PI / 8) / 64;

	private const float Near = 0.1f;

	private EntityView Seen => World.Entity(_camera);

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private static float Linear(int value) => Color.Srgb(value / 255f, 0, 0).ToLinear().X;

	/// <summary>By the form of Bevy, of a lens in a picture that is 64 pixels high.</summary>
	private static float Diameter(DepthOfField lens, float distance)
	{
		var focalLength = 0.5f * lens.SensorHeight / MathF.Tan(MathF.PI / 8);
		var scale = focalLength * focalLength / (lens.SensorHeight * lens.ApertureFStops);
		distance = MathF.Min(MathF.Min(distance, lens.MaxDepth), 1e6f);
		return MathF.Min(scale * MathF.Abs(distance - lens.FocalDistance) / (distance * (lens.FocalDistance - focalLength)) * 64, lens.MaxCircleOfConfusionDiameter);
	}

	/// <summary>One that is as open as it must be for a point at a distance to become so many pixels wide. A number of which no rounding decides how many pixels are read.</summary>
	private static DepthOfField Lens(DepthOfFieldMode mode, float focus = 1, float distance = 5, float diameter = 15.9f)
	{
		DepthOfField lens = new() { Mode = mode, FocalDistance = focus };
		lens.ApertureFStops = Diameter(lens, distance) / diameter;
		return lens;
	}

	/// <summary>A rectangle of so many pixels in the middle of the picture, or beside it, at a distance.</summary>
	private ulong Block(float width, float height, StandardMaterial material, float distance = 5, float x = 0, float y = 0)
		=> Spawn(Meshes.Add(Mesh.Rectangle(width * s_pixel * distance / 5, height * s_pixel * distance / 5)), material, At(x * s_pixel * distance / 5, y * s_pixel * distance / 5, 5 - distance));

	private static bool IsIn(int x, int y, int left, int top, int right, int bottom) => x >= left && x < right && y >= top && y < bottom;

	/// <summary>All is as the formula says.</summary>
	/// <param name="within">In sRGB.</param>
	private void Shows(Func<int, int, EffectMath.Seen> scene, DepthOfField lens, int left = 0, int width = 64, int within = 3)
	{
		var expected = EffectMath.OutOfFocus(scene, width, 64, depth => Diameter(lens, Near / depth), lens.Mode == DepthOfFieldMode.Bokeh);
		for (var i = 0; i < expected.Length; i++)
		{
			var (r, g, b, a) = Pixel(left + i % width, i / width);
			var (red, green, blue) = (Srgb(expected[i].X), Srgb(expected[i].Y), Srgb(expected[i].Z));
			Assert.True(Math.Abs(r - red) <= within && Math.Abs(g - green) <= within && Math.Abs(b - blue) <= within && a == 255, $"({left + i % width}, {i / width}): expected {(red, green, blue)}, got {(r, g, b, a)}");
		}
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian, Msaa.Off, false)]
	[InlineData(DepthOfFieldMode.Bokeh, Msaa.Off, false)]
	[InlineData(DepthOfFieldMode.Gaussian, Msaa.Sample4, true)]
	[InlineData(DepthOfFieldMode.Bokeh, Msaa.Sample4, true)]
	public void InFocusStaysTheSame(DepthOfFieldMode mode, Msaa msaa, bool isHdr)
	{
		Seen.Set(msaa);
		if (isHdr)
			Seen.Set<Hdr>();
		var pixels = new byte[32 * 32 * 4];
		new Random(1).NextBytes(pixels);
		Wall(new() { BaseColorTexture = Picture(32, 32, pixels), Unlit = true });
		var expected = Picture();
		Seen.Set(Lens(mode, focus: 5, distance: 1000, diameter: 60));
		Assert.Equal(expected, Picture());
		// And it is not so because nothing is ever blurred.
		World.Get<DepthOfField>(_camera).FocalDistance = 3;
		Assert.NotEqual(expected, Picture());
	}

	private Func<int, int, EffectMath.Seen> Dot(float light = 1)
	{
		Wall(Unlit(Color.Black));
		Spawn(Meshes.Add(Mesh.Rectangle(2 * s_pixel, 2 * s_pixel)), light == 1 ? Unlit(Color.White) : new() { BaseColor = Color.Black, Emissive = new(light) }, At(0, 0, 0.0001f));
		return (x, y) => new(IsIn(x, y, 31, 31, 33, 33) ? new(light, light, light, 1) : Vector4.UnitW, default, Near / 5);
	}

	private float[] Light() => [.. Enumerable.Range(0, 64 * 64).Select(i => Linear(Pixel(i % 64, i / 64).R))];

	/// <summary>How many columns, and rows, have light: at least a tenth of the brightest pixel.</summary>
	private (int Width, int Height) Extent()
	{
		var light = Light();
		var lit = Enumerable.Range(0, light.Length).Where(i => light[i] > light.Max() / 10).ToArray();
		return (lit.Select(i => i % 64).Distinct().Count(), lit.Select(i => i / 64).Distinct().Count());
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void DotFarAwayBecomesAHexagon(Msaa msaa)
	{
		var scene = Dot();
		var lens = Lens(DepthOfFieldMode.Bokeh);
		Seen.Set(msaa).Set(lens);
		Frame();
		Assert.Equal(4, Light().Sum(), 4 * 0.03f);
		var (width, height) = Extent();
		Assert.True(width is > 14 and <= 17 && height is > 14 and <= 18, $"{width} x {height}");
		// One corner is above the middle and one below. Those of the square around it are dark, and what is between them is not.
		foreach (var (x, y) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
			Assert.Equal((Black, true), (Pixel(32 + 7 * x, 32 + 7 * y), Pixel(32 + 6 * x, 32 + 3 * y).R > 20));
		Shows(scene, lens);
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void DotFarAwayBecomesASoftSpot(Msaa msaa)
	{
		var scene = Dot();
		var lens = Lens(DepthOfFieldMode.Gaussian);
		Seen.Set(msaa).Set(lens);
		Frame();
		Assert.Equal(4, Light().Sum(), 4 * 0.03f);
		var (width, height) = Extent();
		Assert.True(width is >= 10 and <= 14 && height == width, $"{width} x {height}");
		// Brightest in the middle, and ever darker from there.
		var row = Enumerable.Range(32, 12).Select(x => Pixel(x).R).ToArray();
		Assert.True(row[0] > row[3] + 5 && row.SequenceEqual(row.OrderDescending()), string.Join(' ', row));
		Shows(scene, lens);
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void AsTheFormulaSays(DepthOfFieldMode mode)
	{
		Seen.Set(Msaa.Sample4);
		Block(80, 80, Unlit(Color.Green), distance: 50);
		Block(6, 10, Unlit(Color.White), distance: 50, x: 15, y: 15);
		Block(20, 20, Unlit(Color.Red));
		Block(8, 70, Unlit(Color.Blue), distance: 2.5f, x: -8);
		Func<int, int, EffectMath.Seen> scene = (x, y) => IsIn(x, y, 20, 0, 28, 64) ? new(new(0, 0, 1, 1), default, Near / 2.5f)
			: IsIn(x, y, 22, 22, 42, 42) ? new(new(1, 0, 0, 1), default, Near / 5) : new(IsIn(x, y, 44, 12, 50, 22) ? Vector4.One : new(0, 1, 0, 1), default, Near / 50);
		foreach (var diameter in new[] { 0.9f, 1.2f, 3.3f, 7.4f, 12, 21.8f, 39.5f })
		{
			var lens = Lens(mode, focus: 5, distance: 50, diameter: diameter);
			Seen.Set(lens);
			Frame();
			Shows(scene, lens);
			// What is in focus is as it was, whatever is beside it.
			for (var y = 22; y < 42; y++)
				Assert.All(Enumerable.Range(28, 14), x => Assert.Equal(Red, Pixel(x, y)));
		}
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void Sky(DepthOfFieldMode mode)
	{
		Seen.Set(new Skybox { Image = _h.Images.Add(SkyboxTests.CubeOf(32, (_, x, _) => x % 2 == 0 ? White : Black)), Brightness = 1000 });
		var sharp = Picture();
		Assert.True(sharp.Contains((byte)0) && sharp.Count(value => value == 255) > 64 * 64 * 2);
		var lens = Lens(mode, focus: 5, distance: float.PositiveInfinity, diameter: 40);
		Seen.Set(lens);
		// Half of it is white. At the sides less, or more: beyond the picture its edge goes on.
		var blurred = Picture().Chunk(4).ToArray();
		Assert.All(blurred, pixel => Assert.InRange(pixel[0], 100, 250));
		Assert.All(blurred.Where((_, i) => i % 64 is >= 20 and < 44), pixel => Assert.InRange(pixel[0], Srgb(0.4f), Srgb(0.6f)));
		Seen.Set(lens with { MaxDepth = 5 });
		Assert.Equal(sharp, Picture());
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void Hdr(DepthOfFieldMode mode)
	{
		Dot(50);
		Seen.Set<Hdr>().Set(Lens(mode));
		var probe = new ProbedPoints(_h);
		Frame();
		var light = probe.Read();
		Assert.Equal(4 * 50, light.Sum(pixel => pixel.Red), 4 * 50 * 0.01f);
		Assert.True(light.Max(pixel => pixel.Red) is > 1 and < 10);
		Assert.All(light, pixel => Assert.Equal(1, pixel.Alpha, 0.001f));
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian, float.PositiveInfinity)]
	[InlineData(DepthOfFieldMode.Bokeh, float.PositiveInfinity)]
	[InlineData(DepthOfFieldMode.Gaussian, float.NaN)]
	[InlineData(DepthOfFieldMode.Bokeh, float.NaN)]
	public void LightThatIsNoNumberDoesNotSpread(DepthOfFieldMode mode, float light)
	{
		_h.App.AddPlugin(new MaterialPlugin<HdrTests.Unlimited> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::unlimited", Source = HdrTests.Unlimited.Shader }) });
		Wall(Unlit(Color.White));
		Spawn(Meshes.Add(Mesh.Rectangle(2 * s_pixel, 2 * s_pixel)), new HdrTests.Unlimited { Light = new(new Vector3(light), 1) }, At(0, 0, 0.001f));
		Seen.Set<Hdr>().Set(Lens(mode));
		var probe = new ProbedPoints(_h);
		Frame();
		foreach (var (red, alpha) in probe.Read())
			Assert.True(red is > 0.5f and <= 65504 && alpha is > 0.5f and <= 1, $"{(red, alpha)}");
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian, false)]
	[InlineData(DepthOfFieldMode.Bokeh, false)]
	[InlineData(DepthOfFieldMode.Bokeh, true)]
	public void KeepsAlpha(DepthOfFieldMode mode, bool isHdr)
	{
		const int grey = 128;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(grey / 255f, grey / 255f, grey / 255f));
		Seen.Set(RenderLayers.Layer(1)); // sees no block
		var lens = Lens(mode);
		var upper = World.Entity(SpawnCamera(At(0, 0, 5), 1)).Set(Msaa.Off).Set(lens);
		upper.Get<Camera>().ClearColor = ClearColorConfig.None;
		if (isHdr)
			upper.Set<Hdr>();
		Block(20, 20, Unlit(Color.White));
		Frame();
		var over = EffectMath.OutOfFocus((x, y) => IsIn(x, y, 22, 22, 42, 42) ? new(Vector4.One, default, Near / 5) : default, 64, 64, depth => Diameter(lens, Near / depth), mode == DepthOfFieldMode.Bokeh);
		for (var i = 0; i < over.Length; i++)
		{
			var expected = Srgb(over[i].X + (1 - over[i].W) * Linear(grey));
			var (r, g, b, a) = Pixel(i % 64, i / 64);
			Assert.True(Math.Abs(r - expected) <= 3 && r >= grey && (r, r, 255) == (g, b, a), $"({i % 64}, {i / 64}): expected {expected}, got {(r, g, b, a)}");
		}
		Assert.InRange(Pixel(22).R, grey + 20, 230);
	}

	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void AnySize(DepthOfFieldMode mode)
	{
		Seen.Set(new MotionBlur());
		Block(5000, 100, Unlit(Color.Srgb(0.5f, 0.25f, 0.75f)));
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (2, 300), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			// The diameter goes by the height.
			Seen.Set(Lens(mode, diameter: 40 * 64f / height));
			var picture = Picture();
			Assert.Equal(width * height * 4, picture.Length);
			Assert.All(picture.Chunk(4), pixel => Assert.True(Math.Abs(pixel[0] - 128) <= 2 && Math.Abs(pixel[1] - 64) <= 2 && Math.Abs(pixel[2] - 191) <= 2 && pixel[3] == 255, string.Join(' ', pixel)));
		}
	}

	// No lens is so wide that it stops the driver.
	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void WiderThanThereCanBe(DepthOfFieldMode mode)
	{
		Block(20, 20, Unlit(Color.White));
		Seen.Set(new DepthOfField { Mode = mode, FocalDistance = 1, ApertureFStops = 1e-6f, MaxCircleOfConfusionDiameter = 256 });
		var expected = Picture();
		Seen.Set(new DepthOfField { Mode = mode, FocalDistance = 1, ApertureFStops = 1e-20f, MaxCircleOfConfusionDiameter = float.MaxValue });
		Assert.Equal(expected, Picture());
	}

	[GpuFact]
	public void TwoCamerasOfOneSize()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var second = World.Entity(SpawnCamera(At(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		var (soft, hexagon) = (Lens(DepthOfFieldMode.Gaussian, diameter: 10), Lens(DepthOfFieldMode.Bokeh, diameter: 20));
		Seen.Set(soft);
		second.Set(hexagon);
		Wall(Unlit(Color.Black));
		Block(8, 20, Unlit(Color.White), distance: 4.999f);
		Frame();
		Func<int, int, EffectMath.Seen> scene = (x, y) => new(IsIn(x, y, 12, 22, 20, 42) ? Vector4.One : Vector4.UnitW, default, Near / 5);
		Shows(scene, soft, width: 32);
		Shows(scene, hexagon, left: 32, width: 32);
	}

	// The picture that it reads is another one then.
	[GpuTheory]
	[InlineData(DepthOfFieldMode.Gaussian)]
	[InlineData(DepthOfFieldMode.Bokeh)]
	public void AfterMotionBlur(DepthOfFieldMode mode)
	{
		Seen.Set(Lens(mode)).Set(new Fxaa()).Set(new Bloom());
		Cube(Unlit(Color.Srgb(0.8f, 0.4f, 0.2f)), At(0, 0, 0) with { Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3) });
		var expected = Picture();
		Assert.True(expected.Distinct().Count() > 50);
		// At rest it changes nothing.
		Seen.Set(new MotionBlur());
		for (var i = 0; i < 3; i++)
			Assert.Equal(expected, Picture());
	}

	[GpuTheory]
	[InlineData("camera other", DepthOfFieldMode.Gaussian)]
	[InlineData("camera third", DepthOfFieldMode.Bokeh)]
	[InlineData("depth of field", DepthOfFieldMode.Bokeh)]
	public void Refused(string label, DepthOfFieldMode mode)
	{
		Dot();
		var expected = Picture();
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			Seen.Set(Lens(mode));
			for (var i = 0; i < 3; i++)
				_h.Frame();
			Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
			Assert.Equal(label, Assert.Single(_h.Errors).Source);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}
}
