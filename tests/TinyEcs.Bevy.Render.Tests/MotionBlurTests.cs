using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="MotionBlur"/> needs no GPU: its passes and textures.</summary>
public sealed class MotionBlurPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly EntityView _camera;

	public MotionBlurPassTests()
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

	private static readonly string[] s_with = ["prepass", "camera pass", "motion blur", "clear pass", "blit pass"];

	[Fact]
	public void Off()
	{
		var without = Passes();
		foreach (var blur in new MotionBlur[] { default, new() { ShutterAngle = 0 }, new() { ShutterAngle = -1 }, new() { ShutterAngle = float.NaN }, new() { ShutterAngle = float.PositiveInfinity }, new() { Samples = 0 }, new() { Samples = -1 } })
		{
			_camera.Set(blur);
			Assert.Equal(without, Passes());
			Assert.Equal(0, Live("camera other"));
		}
		_camera.Set(new MotionBlur());
		Assert.Equal(s_with, Passes());
		Assert.Empty(_h.Errors);
	}

	// Before the bloom, whose light it moves too.
	[Fact]
	public void Order()
	{
		_camera.Set<Hdr>().Set(new Bloom()).Set(new Fxaa()).Set(new MotionBlur());
		for (var seed = 0; seed < 10; seed++)
		{
			_h.Render.App.ShuffleSeed = seed;
			Assert.Equal(["prepass", "camera pass", "motion blur", "bloom pass", "clear pass", "blit pass"], Passes().Distinct());
		}
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void Freed()
	{
		// The two have changed places an even number of times, and an odd one.
		foreach (var frames in new[] { 1, 2, 3 })
		foreach (var msaa in new[] { Msaa.Off, Msaa.Sample4 })
		{
			_camera.Set(msaa).Set(new MotionBlur());
			for (var i = 0; i < frames; i++)
				Assert.Equal(s_with, Passes());
			Assert.Equal((1, 1), (Live("camera"), Live("camera other")));
			// Another effect that keeps the texture of the camera.
			_camera.Unset<MotionBlur>().Set(Msaa.Off).Set(new ScreenSpaceAmbientOcclusion());
			Passes();
			Assert.Equal(1, Live("camera") + Live("camera other"));
			Assert.Equal(1, Live("camera view") + Live("camera other view"));
			_camera.Unset<ScreenSpaceAmbientOcclusion>();
			Passes();
			Assert.Equal((1, 0), (Live("camera"), Live("camera other")));
		}
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void OtherPicturesOfACamera()
	{
		foreach (var isSwapped in new[] { false, true })
		{
			using var texture = new CameraTexture(_device, 8, 8, 1, TextureFormat.Rgba16Float, hasPrepass: true);
			var (first, view) = (texture.Texture, texture.View);
			var live = _device.Live.Count();
			Assert.True(texture.TryGetOther(out var other) & texture.TryGetThird(out var third));
			Assert.True(texture.TryGetOther(out var again) && again == other && other != view && third != view && third != other);
			if (isSwapped)
			{
				texture.Swap();
				Assert.True(texture.View == other && texture.Texture != first);
				Assert.True(texture.TryGetOther(out again) && again == view);
			}
			texture.EndFrame();
			Assert.Equal(live + 4, _device.Live.Count());
			texture.TryGetThird(out _);
			texture.EndFrame();
			// The one that is not the picture is gone. One "camera" is of the app.
			Assert.Equal(isSwapped ? (1, 1, live + 2) : (2, 0, live + 2), (Live("camera"), Live("camera other"), _device.Live.Count()));
			texture.EndFrame();
			Assert.Equal((live, isSwapped ? other : view), (_device.Live.Count(), texture.View));
		}
	}

	[Fact]
	public void TexturesFollowTheSize()
	{
		_camera.Set(new MotionBlur());
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			Passes();
			Assert.Contains("motion blur", Passes());
			Assert.Equal((1, 1), (Live("camera"), Live("camera other")));
		}
		Assert.Empty(_h.Errors);
	}

	[Theory]
	[InlineData("camera other")]
	[InlineData("camera other view")]
	[InlineData("motion blur")]
	[InlineData("motion blur uniforms")]
	public void Refused(string label)
	{
		_device.Refuses = made => made == label;
		_camera.Set(new MotionBlur());
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_with.Where(pass => pass != "motion blur"), Passes());
		Assert.Equal(label, Assert.Single(_h.Errors).Source);
		// It is tried again once it was not wanted for a frame.
		_device.Refuses = null;
		_camera.Unset<MotionBlur>();
		Passes();
		_camera.Set(new MotionBlur());
		Assert.Equal(s_with, Passes());
	}
}

/// <summary>What <see cref="MotionBlur"/> shows: mostly of a white square, 20 pixels wide and high, that came 40 pixels from the left. Its light is as <see cref="EffectMath"/> says.</summary>
public sealed class MotionBlurTests : LitScene
{
	/// <summary>Of a pixel, in metres, 5 m away.</summary>
	private static readonly float s_pixel = 10 * MathF.Tan(MathF.PI / 8) / 64;

	private const float Depth = 0.1f / 5;

	private EntityView Seen => World.Entity(_camera);

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	/// <summary>Of 20 pixels.</summary>
	private ulong Square(StandardMaterial material) => Spawn(Meshes.Add(Mesh.Rectangle(20 * s_pixel, 20 * s_pixel)), material);

	/// <summary>Two frames: in the second one the square is at pixel <paramref name="to"/>, and was <paramref name="way"/> pixels to the left of that.</summary>
	private void Moves(ulong square, float way = 40, float to = 22)
	{
		ref var at = ref World.Get<Transform>(square);
		at.Translation.X = (to + 10 - 32 - way) * s_pixel;
		Frame();
		World.Get<Transform>(square).Translation.X += way * s_pixel;
		Frame();
	}

	/// <summary>The scene of <see cref="Moves"/>.</summary>
	private static Func<int, int, EffectMath.Seen> Scene(Vector4 color, float way = 40, int to = 22, int width = 64)
		=> (x, y) => x >= to && x < to + 20 && y is >= 22 and < 42 ? new(color, new(way / width, 0), Depth) : new(new(0, 0, 0, 1), default, 0);

	/// <summary>All is as the formula says.</summary>
	/// <param name="within">In sRGB, where a rounding error of the filter is many steps if it is dark, and a place on the border of two pixels may be in either.</param>
	private void Shows(Func<int, int, EffectMath.Seen> scene, MotionBlur blur, int frame = 1, int left = 0, int width = 64, int within = 3)
	{
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < width; x++)
		{
			var expected = EffectMath.Blurred(scene, width, 64, x, y, blur.ShutterAngle, blur.Samples, frame);
			var (r, g, b, a) = Pixel(left + x, y);
			Assert.True(Math.Abs(r - Srgb(expected.X)) <= within && Math.Abs(g - Srgb(expected.Y)) <= within && Math.Abs(b - Srgb(expected.Z)) <= within && a == 255,
				$"({left + x}, {y}): expected {(Srgb(expected.X), Srgb(expected.Y), Srgb(expected.Z))}, got {(r, g, b, a)}");
		}
	}

	private static float Linear(int value) => Color.Srgb(value / 255f, 0, 0).ToLinear().X;

	[GpuTheory]
	[InlineData(Msaa.Off, false)]
	[InlineData(Msaa.Sample4, false)]
	[InlineData(Msaa.Off, true)]
	public void AtRest(Msaa msaa, bool isHdr)
	{
		Seen.Set(msaa).Set(Towards(3, 2, 4)).Set(new Skybox { Image = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Red)), Brightness = 1000 });
		if (isHdr)
			Seen.Set<Hdr>();
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		Cube(new() { BaseColor = Color.Srgb(0.8f, 0.4f, 0.2f) });
		var expected = Picture();
		Assert.True(expected.Distinct().Count() > 50);
		Seen.Set(new MotionBlur { ShutterAngle = 1, Samples = 8 });
		for (var i = 0; i < 3; i++)
			Assert.Equal(expected, Picture());
	}

	[GpuFact]
	public void MovingSquare()
	{
		MotionBlur blur = new() { ShutterAngle = 0.5f, Samples = 8 };
		Seen.Set(blur);
		Moves(Square(Unlit(Color.White)));
		Shows(Scene(Vector4.One), blur);
		// And that says: half the light at the edges, all of it 10 pixels further in, and nothing outside.
		for (var y = 22; y < 42; y++)
		{
			foreach (var (inside, x) in Enumerable.Range(0, 10).SelectMany(i => new[] { (i, 22 + i), (i, 41 - i) }))
				Assert.Equal(0.5f + (inside + 0.5f) / 20, Linear(Pixel(x, y).R), 0.07f);
			Assert.Equal((Black, Black), (Pixel(21, y), Pixel(42, y)));
		}
		Assert.All(Enumerable.Range(0, 64), x => Assert.Equal((Black, Black), (Pixel(x, 21), Pixel(x, 42))));
	}

	// Few samples show the noise, of each pixel and frame. What is beyond the picture is not read.
	[GpuTheory]
	[InlineData(0.5f, 1, 22)]
	[InlineData(1, 2, 22)]
	[InlineData(0.5f, 3, 50)]
	[InlineData(3, 2, 0)]
	public void AsTheFormulaSays(float angle, int samples, int to)
	{
		MotionBlur blur = new() { ShutterAngle = angle, Samples = samples };
		Seen.Set(blur);
		var square = Square(Unlit(Color.White));
		Moves(square, to: to);
		Shows(Scene(Vector4.One, to: to), blur, within: 12);
		Moves(square, way: 20, to: to);
		Shows(Scene(Vector4.One, way: 20, to: to), blur, frame: 3, within: 12);
	}

	[GpuFact]
	public void Upwards()
	{
		var square = Square(Unlit(Color.White));
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(blur);
		World.Get<Transform>(square).Translation.Y = -30 * s_pixel;
		Frame();
		World.Get<Transform>(square).Translation.Y = 0;
		Frame();
		Shows((x, y) => x is >= 22 and < 42 && y is >= 22 and < 42 ? new(Vector4.One, new(0, -30 / 64f), Depth) : new(Vector4.UnitW, default, 0), blur);
	}

	[GpuFact]
	public void RestingInFront()
	{
		// Four pixels wide, 4 m away.
		Spawn(Meshes.Add(Mesh.Rectangle(4 * s_pixel * 0.8f, 6)), Unlit(Color.Blue), At(0, 0, 1));
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(blur);
		Moves(Square(Unlit(Color.White)));
		var square = Scene(Vector4.One);
		Shows((x, y) => x is >= 30 and < 34 ? new(new(0, 0, 1, 1), default, 0.1f / 4) : square(x, y), blur, within: 12);
		for (var y = 0; y < 64; y++)
			Assert.All(Enumerable.Range(30, 4), x => Assert.Equal(Blue, Pixel(x, y)));
	}

	// How far it came along the way of the square is what counts, not how fast it is.
	[GpuTheory]
	[InlineData(0)]
	[InlineData(5)]
	public void MovingAcrossInFront(int along)
	{
		// As the bar at rest, but it moves up, and a little to the right.
		var bar = Spawn(Meshes.Add(Mesh.Rectangle(4 * s_pixel * 0.8f, 6)), Unlit(Color.Blue), At(-along * s_pixel * 0.8f, -30 * s_pixel * 0.8f, 1));
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(blur);
		var square = Square(Unlit(Color.White));
		World.Get<Transform>(square).Translation.X = -40 * s_pixel;
		Frame();
		World.Get<Transform>(square).Translation.X = 0;
		World.Get<Transform>(bar).Translation = new(0, 0, 1);
		Frame();
		var moving = Scene(Vector4.One);
		Shows((x, y) => x is >= 30 and < 34 ? new(new(0, 0, 1, 1), new(along / 64f, -30 / 64f), 0.1f / 4) : moving(x, y), blur, within: 12);
	}

	// A thing that moves over a wall takes the light of the wall in.
	[GpuFact]
	public void RestingBehind()
	{
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), Unlit(Color.Red), At(0, 0, -1));
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(blur);
		Moves(Square(Unlit(Color.White)));
		var square = Scene(Vector4.One);
		Shows((x, y) => square(x, y) is { Depth: > 0 } seen ? seen : new(new(1, 0, 0, 1), default, 0.1f / 6), blur);
		Assert.Equal((Red, Red), (Pixel(21), Pixel(42)));
	}

	[GpuFact]
	public void MovingCamera()
	{
		Square(Unlit(Color.White));
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(blur);
		World.Get<Transform>(_camera).Translation.X = -30 * s_pixel;
		Frame();
		World.Get<Transform>(_camera).Translation.X = 0;
		Frame();
		// To the left. The sky is too far away to move.
		Shows(Scene(Vector4.One, way: -30), blur);
	}

	/// <summary>How many pixels of the middle row are not white, of the 20 of the square.</summary>
	private int Faded() => Enumerable.Range(22, 20).Count(x => Pixel(x).R < 250);

	[GpuFact]
	public void MoreAngle()
	{
		var square = Square(Unlit(Color.White));
		List<int> faded = [];
		foreach (var angle in new[] { 0.1f, 0.25f, 0.5f })
		{
			Seen.Set(new MotionBlur { ShutterAngle = angle, Samples = 16 });
			Moves(square);
			faded.Add(Faded());
		}
		// 2, 5 and 10 at each edge, and the last of them is nearly white.
		Assert.InRange(faded[0], 2, 4);
		Assert.InRange(faded[1], 7, 10);
		Assert.InRange(faded[2], 15, 20);
	}

	[GpuFact]
	public void MoreSamples()
	{
		var square = Square(Unlit(Color.White));
		// How far the edges are from fading evenly.
		float Unevenness(int samples)
		{
			Seen.Set(new MotionBlur { Samples = samples });
			Moves(square);
			return (from y in Enumerable.Range(22, 20) from i in Enumerable.Range(0, 10) select Math.Abs(Linear(Pixel(22 + i, y).R) - (0.5f + (i + 0.5f) / 20))).Max();
		}
		var (few, some, many) = (Unevenness(1), Unevenness(4), Unevenness(32));
		Assert.True(few > 2 * some && some > 2 * many && many < 0.03f, $"{few}, {some}, {many}");
		// More than there can be of use are no danger to the driver.
		Assert.InRange(Unevenness(int.MaxValue), 0, 0.03f);
	}

	[GpuFact]
	public void WithFourSamples()
	{
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set(Msaa.Sample4).Set(blur);
		Moves(Square(Unlit(Color.White)));
		Shows(Scene(Vector4.One), blur);
	}

	[GpuFact]
	public void Hdr()
	{
		MotionBlur blur = new() { Samples = 8 };
		Seen.Set<Hdr>().Set(blur);
		var material = Standard.Add(new() { BaseColor = Color.Black, Emissive = new(1.5f) });
		var square = Spawn(Meshes.Add(Mesh.Rectangle(20 * s_pixel, 20 * s_pixel)), material);
		Moves(square);
		Shows(Scene(new(1.5f, 1.5f, 1.5f, 1)), blur);
		Assert.InRange(Faded(), 2, 9);
		// Half of this is above white still.
		Standard.GetMut(material).Emissive = new(10);
		Moves(square);
		Assert.Equal(0, Faded());
	}

	// Of a material of the user. A filter makes no number of all that it touches.
	[GpuTheory]
	[InlineData(float.PositiveInfinity)]
	[InlineData(float.NaN)]
	public void LightThatIsNoNumberDoesNotSpread(float light)
	{
		_h.App.AddPlugin(new MaterialPlugin<HdrTests.Unlimited> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::unlimited", Source = HdrTests.Unlimited.Shader }) });
		Seen.Set<Hdr>().Set(new MotionBlur { Samples = 8 });
		var probe = new ProbedPoints(_h);
		var square = Square(Unlit(Color.White));
		Moves(square);
		var without = probe.Read();
		// Two pixels wide and high, in the middle of the square.
		var spot = Spawn(Meshes.Add(Mesh.Rectangle(2 * s_pixel, 2 * s_pixel)), new HdrTests.Unlimited { Light = new(new Vector3(light), 1) }, At(-40 * s_pixel, 0, 0.001f));
		World.Get<Transform>(square).Translation.X = -40 * s_pixel;
		Frame();
		World.Get<Transform>(square).Translation.X = World.Get<Transform>(spot).Translation.X = 0;
		Frame();
		// Infinity counts as the most that a picture holds, and what is no number as black: that is two or three of the sixteen samples.
		foreach (var (expected, got) in without.Zip(probe.Read()))
			Assert.True(got.Red >= expected.Red * 0.75f && got.Red <= 65504 && got.Alpha == 1, $"{expected} => {got}");
		Assert.InRange(probe.Read().Count(pixel => pixel.Red > 2), float.IsNaN(light) ? 0 : 20, float.IsNaN(light) ? 0 : 50);
	}

	/// <summary>A material whose prepass says what its motion is.</summary>
	private struct Gone : IMaterial<Gone>
	{
		public const string Fragment = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return vec4f(in.uv, 0.5, 1);
			}
			""";

		public const string Prepass = """
			#import tinyecs::mesh3d
			@group(2) @binding(0) var<uniform> motion: vec4f;
			@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
				var output = tinyecs_prepass_output(in, in.world_normal);
			#ifdef PREPASS
				output.motion = motion.xy;
			#endif
				return output;
			}
			""";

		public Vector2 Motion;

		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, new Vector4(Motion, 0, 0));
	}

	[GpuFact]
	public void MotionThatIsNoNumber()
	{
		_h.App.AddPlugin(new MaterialPlugin<Gone>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = "test::gone", Source = Gone.Fragment }), PrepassFragmentShader = _h.Shaders.Add(new() { ImportName = "test::gone_prepass", Source = Gone.Prepass }),
		});
		var material = Materials<Gone>().Add(new());
		Spawn(Meshes.Add(Mesh.Rectangle(3, 3)), material);
		var expected = Picture();
		Seen.Set(new MotionBlur { Samples = 8 });
		Materials<Gone>().GetMut(material).Motion = new(0.5f, 0);
		Assert.NotEqual(expected, Picture());
		foreach (var motion in new Vector2[] { new(float.NaN), new(float.NaN, 0), new(0, float.NaN), new(float.PositiveInfinity, 0), new(float.NegativeInfinity) })
		{
			Materials<Gone>().GetMut(material).Motion = motion;
			Assert.Equal(expected, Picture());
		}
	}

	[GpuFact]
	public void BloomSeesIt()
	{
		Seen.Set(new Bloom());
		var square = Square(new() { BaseColor = Color.Black, Emissive = new(10) });
		Moves(square);
		var (side, above) = (Pixel(20).R, Pixel(32, 20).R);
		Seen.Set(new MotionBlur { Samples = 8 });
		Moves(square);
		// There is less light at the edge, so less of it glows; above the middle there is nearly as much as before.
		var (blurredSide, blurredAbove) = (Pixel(20).R, Pixel(32, 20).R);
		Assert.True(blurredSide > 0 && side - blurredSide > 5 && side - blurredSide > above - blurredAbove, $"{side} => {blurredSide} beside it, {above} => {blurredAbove} above");
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void KeepsAlpha(bool isHdr)
	{
		const int grey = 128;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(grey / 255f, grey / 255f, grey / 255f));
		Seen.Set(RenderLayers.Layer(1)); // sees no square
		MotionBlur blur = new() { Samples = 8 };
		var upper = World.Entity(SpawnCamera(At(0, 0, 5), 1)).Set(Msaa.Off).Set(blur);
		upper.Get<Camera>().ClearColor = ClearColorConfig.None;
		if (isHdr)
			upper.Set<Hdr>();
		Moves(Square(Unlit(Color.White)));
		var (square, below) = (Scene(Vector4.One), Linear(grey));
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			var over = EffectMath.Blurred((x, y) => square(x, y) is { Depth: > 0 } seen ? seen : default, 64, 64, x, y, blur.ShutterAngle, blur.Samples, 1);
			var expected = Srgb(over.X + (1 - over.W) * below);
			var (r, g, b, a) = Pixel(x, y);
			Assert.True(Math.Abs(r - expected) <= 3 && r >= grey && (r, r, 255) == (g, b, a), $"({x}, {y}): expected {expected}, got {(r, g, b, a)}");
		}
		Assert.InRange(Pixel(22).R, grey + 20, 230);
	}

	/// <param name="isFirst">Whether the first camera is the one that blurs.</param>
	/// <param name="other">What the other one has: nothing, a prepass, with which it draws into the same texture, or a blur of its own.</param>
	[GpuTheory]
	[InlineData(true, 0)]
	[InlineData(false, 0)]
	[InlineData(true, 1)]
	[InlineData(false, 1)]
	[InlineData(true, 2)]
	public void TwoCamerasOfOneSize(bool isFirst, int other)
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var second = World.Entity(SpawnCamera(At(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		var (blurred, sharp) = isFirst ? (Seen, second) : (second, Seen);
		MotionBlur blur = new() { Samples = 8 }, stronger = new() { ShutterAngle = 1, Samples = 4 };
		blurred.Set(blur);
		if (other == 1)
			sharp.Set(new ScreenSpaceAmbientOcclusion());
		if (other == 2)
			sharp.Set(stronger);
		// Of 32 pixels it has the 20 in the middle.
		Moves(Square(Unlit(Color.White)), way: 20);
		var scene = Scene(Vector4.One, way: 20, to: 6, width: 32);
		Shows(scene, blur, left: isFirst ? 0 : 32, width: 32);
		Shows(scene, other == 2 ? stronger : new() { ShutterAngle = 0 }, left: isFirst ? 32 : 0, width: 32, within: other == 2 ? 3 : 0);
	}

	// All that comes after it reads the picture of this frame, whichever of the two that is.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SwitchedWhileAllElseIsOn(bool isHdr)
	{
		Seen.Set(new Fxaa());
		if (isHdr)
			Seen.Set(new Bloom());
		var cube = Standard.Add(Unlit(Color.White));
		Spawn(Meshes.Add(Mesh.Cuboid()), cube, At(0, 0, 0) with { Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3) });
		bool[] isOn = [true, true, false, true, false, false, true, true, true, false];
		byte[][] Pictures(bool isBlurring) => [.. isOn.Select((on, i) =>
		{
			Standard.GetMut(cube).BaseColor = Color.Srgb(i * 0.1f, 1 - i * 0.1f, 0.5f);
			if (on && isBlurring)
				Seen.Set(new MotionBlur());
			else
				Seen.Unset<MotionBlur>();
			return Picture();
		})];
		foreach (var (expected, got) in Pictures(false).Zip(Pictures(true)))
			Assert.Equal(expected, got);
	}

	[GpuTheory]
	[InlineData("camera other")]
	[InlineData("motion blur")]
	public void Refused(string label)
	{
		var square = Square(Unlit(Color.White));
		Frame();
		var expected = Picture();
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			Seen.Set(new MotionBlur { Samples = 8 });
			foreach (var x in new[] { -20, 20, 0 })
			{
				World.Get<Transform>(square).Translation.X = x * s_pixel;
				_h.Frame();
			}
			Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
			Assert.Equal(label, Assert.Single(_h.Errors).Source);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}
}
