using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="TemporalAntiAliasing"/> needs no GPU: its passes, its textures and where each frame looks.</summary>
public sealed class TemporalPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly EntityView _camera;

	public TemporalPassTests()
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

	private (int Textures, int Views) Histories => (_device.Live.Count(live => live == "taa history"), _device.Live.Count(live => live == "taa history view"));

	private ref ExtractedView View => ref CollectionsMarshal.AsSpan(_h.Render.App.GetResource<ExtractedViews>().Views)[0];

	private static readonly string[] s_with = ["prepass", "camera pass", "taa", "clear pass", "blit pass"], s_without = [.. s_with.Where(pass => pass != "taa")];

	[Fact]
	public void JitterOfEachFrame()
	{
		_camera.Get<Camera>().Viewport = new() { Width = 40, Height = 25 };
		_h.Frame();
		Assert.Equal(Vector2.Zero, View.Jitter);
		_camera.Set(new TemporalAntiAliasing());
		for (var frame = 0; frame < 20; frame++)
		{
			_h.Frame();
			var expected = EffectMath.Jitter[frame % 8] * new Vector2(2, -2) / new Vector2(40, 25);
			Assert.True((expected - View.Jitter).Length() < 1e-5f, $"{frame}: expected {expected}, got {View.Jitter}");
		}
		_camera.Unset<TemporalAntiAliasing>();
		_h.Frame();
		Assert.Equal(Vector2.Zero, View.Jitter);
		Assert.Empty(_h.Errors);
	}

	// By as much everywhere, and the depth is as it was.
	[Fact]
	public void JitterMovesThePicture()
	{
		foreach (var projection in new[] { Projection.Perspective(), new Projection { Near = 0.1f, Far = 100, Scale = 0.05f } })
		{
			_camera.Set(projection).Set(Transform.FromXYZ(1, 2, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
			_h.Frame();
			var view = View with { Jitter = new(0.02f, -0.03f) };
			foreach (var point in new Vector3[] { new(0, 0, 0), new(1, -2, -3), new(-4, 1, -30) })
			{
				Vector3 On(Matrix4x4 clip)
				{
					var at = Vector4.Transform(point, clip);
					return at.AsVector3() / at.W;
				}
				Assert.True((On(view.ClipFromWorld) + new Vector3(0.02f, -0.03f, 0) - On(view.Jittered(view.ClipFromWorld))).Length() < 1e-5f);
				Assert.True((On(view.ViewFromWorld * view.Jittered(view.ClipFromView)) - On(view.Jittered(view.ClipFromWorld))).Length() < 1e-5f);
			}
		}
	}

	[Fact]
	public void ResetIsFalseOnceItWasSeen()
	{
		bool IsReset() => _camera.Get<TemporalAntiAliasing>().Reset;
		void Passed(bool isReset)
		{
			_h.Frame();
			Assert.Equal(isReset, IsReset());
		}
		// Not while it does nothing.
		_camera.Set(new TemporalAntiAliasing()).Set(Msaa.Sample4);
		Passed(true);
		_camera.Set(Msaa.Off).Get<Camera>().IsActive = false;
		Passed(true);
		_camera.Get<Camera>().IsActive = true;
		var changes = 0;
		_h.App.AddObserver<OnInsert<TemporalAntiAliasing>>(_ => changes++);
		for (var i = 0; i < 3; i++)
			Passed(false);
		Assert.Equal(1, changes);
		_camera.Get<TemporalAntiAliasing>().Reset = true;
		Passed(false);
		Assert.Equal(new Vector2(0), View.Jitter);
		Assert.Single(_h.Errors); // of Msaa
	}

	// The first of all effects.
	[Fact]
	public void Order()
	{
		_camera.Set<Hdr>().Set(new Bloom()).Set(new Fxaa()).Set(new MotionBlur()).Set(new DepthOfField()).Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing());
		for (var seed = 0; seed < 10; seed++)
		{
			(_h.App.ShuffleSeed, _h.Render.App.ShuffleSeed) = (seed, seed);
			Assert.Equal(["prepass", "ssao depth", "ssao", "ssao denoise", "camera pass", "taa", "motion blur", "depth of field", "bloom pass", "clear pass", "blit pass"], Passes().Distinct());
		}
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void Freed()
	{
		foreach (var frames in new[] { 1, 2, 3 })
		{
			_camera.Set(new TemporalAntiAliasing());
			for (var i = 0; i < frames; i++)
				Assert.Equal(s_with, Passes());
			Assert.Equal((2, 2), Histories);
			// Another effect keeps the record of the camera.
			_camera.Set(new MotionBlur()).Unset<TemporalAntiAliasing>();
			Passes();
			Assert.Equal((0, 0), Histories);
			_camera.Unset<MotionBlur>().Set(new TemporalAntiAliasing());
			Passes();
			// The camera is not drawn any more: known in the frame after.
			_camera.Get<Camera>().IsActive = false;
			Passes();
			Passes();
			Assert.Equal((0, 0), Histories);
			_camera.Unset<TemporalAntiAliasing>().Get<Camera>().IsActive = true;
			Passes();
		}
		// And with the app, by Dispose.
		_camera.Set(new TemporalAntiAliasing());
		Passes();
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void TexturesFollowTheSize()
	{
		_camera.Set(new TemporalAntiAliasing());
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			for (var i = 0; i < 2; i++)
				Assert.Contains("taa", Passes());
			Assert.Equal((2, 2), Histories);
		}
		// They hold the same light, whatever the picture is of.
		_camera.Set<Hdr>();
		Assert.Contains("taa", Passes());
		Assert.Equal((2, 2), Histories);
		Assert.Empty(_h.Errors);
	}

	[Theory]
	[InlineData("taa history")]
	[InlineData("taa history view")]
	[InlineData("camera other")]
	[InlineData("camera other view")]
	[InlineData("taa")]
	public void Refused(string label)
	{
		var asked = 0;
		_device.Refuses = made => made == label && ++asked > 0;
		_camera.Set(new TemporalAntiAliasing());
		for (var i = 0; i < 4; i++)
		{
			Assert.Equal(s_without, Passes());
			Assert.Equal(Vector2.Zero, View.Jitter);
		}
		Assert.Equal((1, label), (asked, Assert.Single(_h.Errors).Source));
		// It is tried again once it was not wanted for a frame.
		_device.Refuses = null;
		_camera.Unset<TemporalAntiAliasing>();
		Passes();
		_camera.Set(new TemporalAntiAliasing());
		Assert.Equal(s_with, Passes());
		Assert.Equal((2, 2), Histories);
	}

	// Refused for the second of the two alone, or while it was in use.
	[Fact]
	public void RefusedLater()
	{
		var asked = 0;
		_device.Refuses = made => made == "taa history" && ++asked == 2;
		_camera.Set(new TemporalAntiAliasing());
		Passes();
		Assert.Equal((0, 0), Histories);
		_camera.Unset<TemporalAntiAliasing>();
		Passes();
		_camera.Set(new TemporalAntiAliasing());
		Passes();
		Assert.Equal(s_with, Passes());
		_device.Refuses = made => made == "taa";
		// In this frame the picture is moved already.
		Assert.Equal(s_without, Passes());
		_device.Refuses = null;
		for (var i = 0; i < 3; i++)
		{
			Assert.Equal(s_without, Passes());
			Assert.Equal(((0, 0), Vector2.Zero), (Histories, View.Jitter));
		}
		Assert.Equal(["taa history", "taa"], _h.Errors.Select(error => error.Source));
	}
}

/// <summary>What <see cref="TemporalAntiAliasing"/> shows.</summary>
public sealed class TemporalTests : LitScene
{
	/// <summary>Of a pixel, in metres, 5 m away.</summary>
	private static readonly float s_pixel = 10 * MathF.Tan(MathF.PI / 8) / 64;

	private EntityView Seen => World.Entity(_camera);

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private static float Linear(int value) => Color.Srgb(value / 255f, 0, 0).ToLinear().X;

	private static Color Grey(float value) => Color.Srgb(value, value, value);

	/// <summary>So many pixels wide and high.</summary>
	private ulong Square(float size, StandardMaterial material, Transform? at = null) => Spawn(Meshes.Add(Mesh.Rectangle(size * s_pixel, size * s_pixel)), material, at);

	private void UseUnlimited() => _h.App.AddPlugin(new MaterialPlugin<HdrTests.Unlimited> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::unlimited", Source = HdrTests.Unlimited.Shader }) });

	private static void AreAlike(byte[] expected, byte[] got, int within)
	{
		for (var i = 0; i < expected.Length; i++)
			Assert.True(Math.Abs(expected[i] - got[i]) <= within, $"({i / 4 % 64}, {i / 256}): expected {string.Join(' ', expected.Skip(i / 4 * 4).Take(4))}, got {string.Join(' ', got.Skip(i / 4 * 4).Take(4))}");
	}

	/// <summary>The next frame shows what is there now, to the last bit as without the effect.</summary>
	private void ShowsNothingOld()
	{
		var got = Picture();
		var taa = Seen.Get<TemporalAntiAliasing>();
		Assert.False(taa.Reset);
		Seen.Unset<TemporalAntiAliasing>();
		Assert.Equal(Picture(), got);
		Seen.Set(taa);
	}

	/// <summary>A turned cube where the camera is, and another one 100 m to the right.</summary>
	private void TwoPlaces()
	{
		var turned = new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3) };
		Cube(Unlit(Color.White), turned);
		Cube(Unlit(Color.Srgb(0.8f, 0.1f, 0.3f)), turned with { Translation = new(100, 0.4f, 0) });
		Square(30, Unlit(Color.Srgb(0.1f, 0.2f, 0.5f)), At(100.5f, 0, -1));
	}

	private void Look(float x) => Seen.Get<Transform>().Translation.X = x;

	private void Frames(int count)
	{
		for (var i = 0; i < count; i++)
			Frame();
	}

	// White, over black, on the right of a slanted line through the middle.
	[GpuTheory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void SlantedEdge(bool isOrthographic, bool isHdr)
	{
		const float Angle = 0.3f;
		var (sin, cos) = MathF.SinCos(Angle);
		if (isOrthographic)
			Seen.Set(new Projection { Near = 0.1f, Far = 100, Scale = 0.05f });
		if (isHdr)
			Seen.Set<Hdr>();
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), Unlit(Color.White), At(10 * cos, 10 * sin, 0) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Angle) });
		// The 11 pixels across the edge in each of 48 rows.
		(float Light, float Expected)[] Across() => [.. from y in Enumerable.Range(8, 48) from i in Enumerable.Range(-5, 11)
			let x = (int)(32 - (32 - y - 0.5f) * sin / cos) + i
			let covered = EffectMath.Covered(at => (at.X - 32) * cos + (32 - at.Y) * sin > 0, x, y)
			// With Hdr it is the mean of c / (1 + c).
			select (Linear(Pixel(x, y).R), isHdr ? covered / 2 / (1 - covered / 2) : covered)];
		static float Roughness((float Light, float Expected)[] pixels) => MathF.Sqrt(pixels.Average(pixel => (pixel.Light - pixel.Expected) * (pixel.Light - pixel.Expected)));
		Frame();
		var without = Roughness(Across());
		Seen.Set(new TemporalAntiAliasing());
		Frames(300);
		var pixels = Across();
		var (mean, expected) = (pixels.Average(pixel => pixel.Light), pixels.Average(pixel => pixel.Expected));
		Assert.Equal(expected, mean, expected * 0.03f);
		Assert.True(Math.Abs(mean - expected) * 11 < 0.1f, $"the edge is {(mean - expected) * 11} pixels beside its place");
		Assert.True(Roughness(pixels) * 3 < without, $"{without} => {Roughness(pixels)}");
	}

	// While the camera moves too, and so all of the history between two pixels.
	[GpuFact]
	public void EvenPictureStays()
	{
		var wall = Wall(Unlit(Color.White));
		Seen.Set(new TemporalAntiAliasing());
		foreach (var color in new[] { Color.White, Color.Black, Grey(0.02f), Grey(0.5f), Color.Srgb(0.9f, 0.3f, 0.02f), Color.Srgb(0.1f, 0.7f, 1) })
		{
			Standard.GetMut(wall).BaseColor = color;
			for (var i = 0; i < 20; i++)
			{
				Look(i < 10 ? 0 : (i - 10) * 1.4f * s_pixel);
				Frame();
				Assert.All(Enumerable.Range(0, 64 * 64), at =>
				{
					var (r, g, b, a) = Pixel(at % 64, at / 64);
					Assert.True(Math.Abs(r - color.R * 255) <= 1.01f && Math.Abs(g - color.G * 255) <= 1.01f && Math.Abs(b - color.B * 255) <= 1.01f && a == 255, $"{color} in frame {i} at {at % 64}, {at / 64}: {(r, g, b, a)}");
				});
			}
		}
	}

	[GpuTheory]
	[InlineData(0.001f)]
	[InlineData(1)]
	[InlineData(1000)]
	public void EvenLightStays(float light)
	{
		var probe = new ProbedPoints(_h);
		Seen.Set<Hdr>().Set(new TemporalAntiAliasing());
		Wall(new() { BaseColor = Color.Black, Emissive = new(light) });
		for (var i = 0; i < 40; i++)
		{
			Look(i < 20 ? 0 : (i - 20) * 0.7f * s_pixel);
			Frame();
			Assert.All(probe.Read(), pixel => Assert.InRange(pixel.Red, light * 0.99f, light * 1.01f));
		}
	}

	// All of it in greys, as the probe sees only red.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void AsTheFormulasSay(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>();
		ProbedPoints before = new(_h, light: ProbedLight.BeforeEffects), kept = new(_h, light: ProbedLight.History), after = new(_h);
		var prepass = new PrepassProbe(_h, set: Core3dSets.PostProcess);
		StandardMaterial Shining(float light) => new() { BaseColor = Color.Black, Emissive = new(light) };
		for (var i = 0; i < 40; i++)
			Spawn(Meshes.Add(Mesh.Rectangle(0.7f, 0.5f)), Shining(isHdr && i % 7 == 0 ? 20 : i % 5 * 0.25f), At(i % 8 * 0.6f - 2.1f, i / 8 * 0.8f - 1.6f, i % 3 * -0.8f - 1) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f) });
		var moving = Square(14, Shining(0.7f), At(-1.5f, 0.2f, 0.5f));
		Seen.Set(new TemporalAntiAliasing());
		Vector4[] history = [];
		for (var frame = 0; frame < 12; frame++)
		{
			World.Get<Transform>(moving).Translation += new Vector3(4.4f, -1.3f, 0) * s_pixel;
			// It rests in between: then it gets surer.
			if (frame is < 3 or > 7)
				Seen.Get<Transform>().Translation += new Vector3(1.3f, 2.1f, 0) * s_pixel;
			Frame();
			var light = before.Read();
			EffectMath.Seen At(int x, int y) => new(new(new(light[y * 64 + x].Red), 1), prepass.Motion(x, y), prepass.Depth(x, y));
			// A filter of the GPU knows 256 places between two pixels, and is one or two beside the right one, which counts next to a bright pixel.
			Vector4[][] expected = frame == 0 ? [[.. light.Select(pixel => new Vector4(new Vector3(pixel.Red), 1))]]
				: [.. from x in new[] { -1, 0, 1 } from y in new[] { -1, 0, 1 } select EffectMath.Mixed(At, history, 64, 64, isHdr, new Vector2(x, y) / 128)];
			var got = kept.Read();
			for (var i = 0; i < got.Length; i++)
			{
				static float Seen(float light) => light / (1 + light);
				var all = expected.Select(way => Seen(way[i].X));
				Assert.True(Seen(got[i].Red) >= all.Min() - 0.001f && Seen(got[i].Red) <= all.Max() + 0.001f && Math.Abs(got[i].Alpha - Math.Min(expected[0][i].W, 1 / EffectMath.LeastShare)) < 0.1f,
					$"{frame}: ({i % 64}, {i / 64}): expected {string.Join(", ", expected.Select(way => way[i]))}, got {got[i]}, new is {light[i]}");
			}
			if (isHdr)
				Assert.Equal(got.Select(pixel => pixel.Red), after.Read().Select(pixel => pixel.Red));
			history = [.. got.Select(pixel => new Vector4(new Vector3(pixel.Red), pixel.Alpha))];
		}
	}

	/// <summary>
	/// No more is left of what was there than the shares of the frames since then allow, of the most that light can differ here: 1, and with <see cref="Hdr"/> 1/2, as it is mixed as c / (1 + c) there.
	/// Bytes are a step beside it.
	/// </summary>
	/// <param name="but">How many pixels may have more. For where the clipping leaves a pixel two colours to rest at: which of them it has depends on what was there before, and stays so for ever.</param>
	private static void HasFaded(byte[] without, byte[] with, bool isHdr, int frames, float sure, int but = 0)
	{
		var left = EffectMath.Left(frames, sure) * (isHdr ? 0.5f : 1);
		Vector3 Mixed(byte[] picture, int i)
		{
			Vector3 light = new(Linear(picture[i]), Linear(picture[i + 1]), Linear(picture[i + 2]));
			return isHdr ? light / (1 + Math.Max(light.X, Math.Max(light.Y, light.Z))) : light;
		}
		var differences = Enumerable.Range(0, with.Length / 4).Select(i => Vector3.Abs(Mixed(with, i * 4) - Mixed(without, i * 4))).Select(d => Math.Max(d.X, Math.Max(d.Y, d.Z))).ToArray();
		var most = left + (Linear(255) - Linear(254)) * (isHdr ? 0.5f : 1);
		Assert.True(differences.Count(d => d > most) <= but, $"after {frames} frames up to {differences.Max()} is left, and may be {most}; {differences.Count(d => d > most)} pixels have more; in bytes up to "
			+ $"{Enumerable.Range(0, with.Length).Max(i => Math.Abs(with[i] - without[i]))}");
	}

	/// <summary>60 tiles of many colours, turned a little, over a grey wall.</summary>
	private Handle<StandardMaterial>[] Tiles(bool isLit)
	{
		Wall(new() { BaseColor = Grey(0.5f), Unlit = !isLit, PerceptualRoughness = 1, Reflectance = 0 });
		var random = new Random(1);
		return [.. Enumerable.Range(0, 60).Select(i =>
		{
			var material = Standard.Add(new() { BaseColor = Color.Srgb(random.NextSingle(), random.NextSingle(), random.NextSingle()), Unlit = !isLit, PerceptualRoughness = 1, Reflectance = 0 });
			Spawn(Meshes.Add(Mesh.Rectangle(7 * s_pixel, 7 * s_pixel)), material, new Transform
			{
				Translation = new((i % 8 * 8 - 28) * s_pixel, (28 - i / 8 * 8) * s_pixel, 0.05f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, random.NextSingle()),
			});
			return material;
		})];
	}

	// Nothing moves there, so the history is trusted most. Of 4096 pixels 4 to 6 have two colours to rest at; without the clipping there is none, and all are within the limit.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void ChangedMaterialFades(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>().Set(Tonemapping.None);
		var tiles = Tiles(isLit: false);
		byte[] Play(bool isDarkened)
		{
			void Scale(float by)
			{
				foreach (var tile in isDarkened ? tiles : [])
				{
					ref var color = ref Standard.GetMut(tile).BaseColor;
					color = Color.Srgb(color.R * by, color.G * by, color.B * by);
				}
			}
			Seen.Set(new TemporalAntiAliasing());
			Frames(40);
			Scale(0.3f);
			Frames(40);
			Scale(1 / 0.3f);
			Frames(63);
			return Picture();
		}
		HasFaded(Play(false), Play(true), isHdr, 64, 1 / EffectMath.LeastShare, but: 8);
	}

	// Of a thing beside the picture that goes by: it falls on what rests.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void ShadowFades(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>().Set(Tonemapping.None);
		Tiles(isLit: true);
		// A white tile gives nearly 1.
		Light(new DirectionalLight { Illuminance = 4500, ShadowMapsEnabled = true }, Towards(0, 1.25f, 1));
		var caster = Spawn(Meshes.Add(Mesh.Cuboid(1.5f, 1, 1)), Unlit(Color.White), At(-50, 2.5f, 2));
		byte[] Play(bool isSeen)
		{
			Seen.Set(new TemporalAntiAliasing());
			Frames(40);
			for (var i = 0; i < 40; i++)
			{
				World.Get<Transform>(caster).Translation.X = isSeen ? i * 0.05f - 1 : -50;
				Frame();
			}
			var there = Picture();
			World.Get<Transform>(caster).Translation.X = -50;
			Frames(63);
			var after = Picture();
			if (isSeen)
				Assert.True(there.Zip(after).Count(both => both.Second - both.First > 60) > 500, "there was no shadow");
			return after;
		}
		HasFaded(Play(false), Play(true), isHdr, 64, 1 / EffectMath.LeastShare, but: 8);
	}

	/// <summary>A picture after a square of 12 pixels went across it in 8 frames, or not, and it rested for some more.</summary>
	private byte[] AfterSquare(ulong square, bool isSeen, int rest = 16, bool isBlue = false)
	{
		ref var at = ref World.Get<Transform>(square);
		at.Translation = new(0, isSeen ? 0 : 50, 0.5f);
		Seen.Set(new TemporalAntiAliasing());
		at.Translation.X = -50;
		Frames(20);
		for (var i = 0; i < 8; i++)
		{
			World.Get<Transform>(square).Translation.X = (i * 8 - 28) * s_pixel;
			Frame();
			if (isSeen)
				Assert.True(Pixel(4 + i * 8) is var (r, g, b, _) && (isBlue ? b : r) > 200 && g < 100, $"{i}: {Pixel(4 + i * 8)}");
		}
		World.Get<Transform>(square).Translation.X = 50;
		Frames(rest - 1);
		return Picture();
	}

	// Where the picture has edges the history may be of many colours, so only time takes the old ones away.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void LittleIsLeftAtEdges(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>().Set(Tonemapping.None);
		Wall(Unlit(Grey(0.5f)));
		Square(30, Unlit(Color.Srgb(1, 0.1f, 0.05f)), new Transform { Translation = new(0, 0, 0.1f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) });
		var square = Square(12, Unlit(Color.Srgb(0.05f, 0.1f, 1)));
		HasFaded(AfterSquare(square, isSeen: false, rest: 48, isBlue: true), AfterSquare(square, isSeen: true, rest: 48, isBlue: true), isHdr, 48, 1);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void NothingIsLeft(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>();
		Wall(Unlit(Grey(0.5f)));
		var square = Square(12, Unlit(Color.Srgb(1, 0.1f, 0.05f)));
		AreAlike(AfterSquare(square, isSeen: false), AfterSquare(square, isSeen: true), 2);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void Reset(bool isHdr)
	{
		if (isHdr)
			Seen.Set<Hdr>();
		TwoPlaces();
		Seen.Set(new TemporalAntiAliasing());
		Frames(5);
		Look(100);
		Seen.Get<TemporalAntiAliasing>().Reset = true;
		ShowsNothingOld();
	}

	[GpuFact]
	public void CutWithoutReset()
	{
		TwoPlaces();
		Look(100);
		var there = Picture();
		Look(0);
		Seen.Set(new TemporalAntiAliasing());
		Frames(12);
		Look(100);
		Frames(15);
		var got = Picture();
		// Edges need longer until they are smooth, but have nothing of another place: only what is around them.
		for (var i = 0; i < got.Length; i++)
		{
			var around = from y in Enumerable.Range(i / 256 - 2, 5) from x in Enumerable.Range(i / 4 % 64 - 2, 5) where x is >= 0 and < 64 && y is >= 0 and < 64 select there[(y * 64 + x) * 4 + i % 4];
			Assert.InRange(got[i], around.Min() - 2, around.Max() + 2);
		}
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SwitchedOffAndOn(bool isCamera)
	{
		TwoPlaces();
		// It keeps the record of the camera.
		Seen.Set(new MotionBlur()).Set(new TemporalAntiAliasing());
		Frames(5);
		if (isCamera)
			Seen.Get<Camera>().IsActive = false;
		else
			Seen.Unset<TemporalAntiAliasing>();
		Frame();
		Look(100);
		Frame();
		Seen.Get<Camera>().IsActive = true;
		Seen.Set(new TemporalAntiAliasing { Reset = false });
		ShowsNothingOld();
	}

	[GpuFact]
	public void HdrSwitched()
	{
		TwoPlaces();
		Seen.Set(Tonemapping.Reinhard).Set(new TemporalAntiAliasing());
		Frames(5);
		Seen.Set<Hdr>();
		ShowsNothingOld();
		Frames(5);
		Seen.Unset<Hdr>();
		ShowsNothingOld();
	}

	[GpuFact]
	public void Resized()
	{
		TwoPlaces();
		Seen.Set(new TemporalAntiAliasing());
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (64, 64) })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (width, height);
			ShowsNothingOld();
			Frames(3);
		}
	}

	[GpuFact]
	public void DroppedFrame()
	{
		var isWrong = false;
		_h.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (isWrong)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Queue).Build();
		TwoPlaces();
		Seen.Set(new TemporalAntiAliasing());
		Frames(5);
		isWrong = true;
		_h.Frame();
		Assert.Equal("test", Assert.Single(_h.Errors).Source);
		_h.Errors.Clear();
		isWrong = false;
		Look(100);
		ShowsNothingOld();
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void KeepsAlpha(bool isHdr)
	{
		const int grey = 119;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Grey(grey / 255f));
		Seen.Set(RenderLayers.Layer(1)); // sees no square
		var upper = World.Entity(SpawnCamera(At(0, 0, 5), 1)).Set(Msaa.Off).Set(new TemporalAntiAliasing());
		upper.Get<Camera>().ClearColor = ClearColorConfig.None;
		if (isHdr)
			upper.Set<Hdr>();
		var square = Square(20, Unlit(Color.White));
		for (var i = 0; i < 30; i++)
		{
			World.Get<Transform>(square).Translation.X = Math.Min(i - 20, 0) * s_pixel;
			Frame();
			// From 22 to 42 in the end, and it was up to 20 pixels to the left.
			Assert.All(Enumerable.Range(0, 64 * 64).Where(at => at / 64 is < 21 or > 42 || at % 64 is > 42), at => Assert.Equal((grey, grey, grey, 255), Pixel(at % 64, at / 64)));
		}
		Assert.All(Enumerable.Range(0, 64), y => Assert.Equal((grey, grey, grey, 255), Pixel(20, y)));
		Assert.Equal(White, Pixel());
	}

	// Of a material of the user. What is no number would stay in the history for ever, and spread.
	[GpuTheory]
	[InlineData(1e6f)]
	[InlineData(60000)]
	[InlineData(float.PositiveInfinity)]
	[InlineData(float.NegativeInfinity)]
	[InlineData(float.NaN)]
	public void VeryBright(float light)
	{
		UseUnlimited();
		Seen.Set<Hdr>();
		Wall(Unlit(Grey(0.5f)));
		var probe = new ProbedPoints(_h);
		var spot = Spawn(Meshes.Add(Mesh.Rectangle(5 * s_pixel, 5 * s_pixel)), new HdrTests.Unlimited { Light = new(new Vector3(light), 1) });
		byte[] After(float y)
		{
			Seen.Set(new TemporalAntiAliasing());
			World.Get<Transform>(spot).Translation = new(0, y, 0.01f);
			for (var i = 0; i < 10; i++)
			{
				World.Get<Transform>(spot).Translation.X = (i < 5 ? i : 5) * s_pixel * 0.7f;
				Frame();
				Assert.All(probe.Read(), pixel => Assert.True(pixel is { Red: >= 0 and <= 65504, Alpha: 1 }, $"{pixel}"));
			}
			if (y == 0)
				Assert.Equal(light > 0 ? White : Black, Pixel(35));
			World.Get<Transform>(spot).Translation.Y = 50;
			Frames(31);
			return Picture();
		}
		AreAlike(After(50), After(0), 2);
	}

	/// <summary>A material whose prepass gives a motion that is no number.</summary>
	[GpuFact]
	public void MotionThatIsNoNumber()
	{
		Wall(Unlit(Grey(0.5f)));
		var prepass = Enumerable.Range(0, _h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(handle => _h.Shaders.TryGet(handle, out var shader) && shader.ImportName == "tinyecs::motion");
		Seen.Set(new TemporalAntiAliasing());
		Frames(3);
		_h.Shaders.GetMut(prepass).Source = _h.Shaders.GetMut(prepass).Source.Replace("return clamp(", "return bitcast<f32>(0x7fc00000u + bitcast<u32>(abs(way.x) * 1e-30)) + clamp(");
		for (var i = 0; i < 3; i++)
			Assert.All(Picture().Chunk(4), pixel => Assert.InRange(pixel[0], 127, 129));
	}

	[GpuFact]
	public void NoJitterOutside()
	{
		// It counts what is queued.
		_h.CullsOnGpu(false);
		var probe = new PrepassProbe(_h);
		Wall(Unlit(Color.White));
		// A tenth of a pixel beyond the right edge.
		Square(4, Unlit(Color.Red), At((32.1f + 2) * s_pixel, 0, 0));
		var square = Square(10, Unlit(Color.Blue), At(0, 0, 0.001f));
		Frame();
		Assert.Equal(2, Phases[0].Opaque.Count);
		(Ray3d?, Matrix4x4, Matrix4x4, Vector2?) Picked()
		{
			var camera = Seen.Get<Camera>();
			var view = _h.Render.App.GetResource<ExtractedViews>().Views[0];
			return (camera.ViewportToWorld(Seen.Get<GlobalTransform>(), new(12.3f, 45.6f)), view.ClipFromWorld, view.ClipFromView, camera.WorldToViewport(Seen.Get<GlobalTransform>(), new(0.3f, 0.2f, 0.1f)));
		}
		var expected = Picked();
		Seen.Set(new TemporalAntiAliasing());
		for (var frame = 0; frame < 9; frame++)
		{
			Frame();
			Assert.Equal((expected, 2), (Picked(), Phases[0].Opaque.Count));
			Assert.All(Enumerable.Range(0, 64 * 64), at => Assert.Equal(Vector2.Zero, probe.Motion(at % 64, at / 64)));
		}
		World.Get<Transform>(square).Translation.X = 3 * s_pixel;
		Frame();
		Assert.True((probe.Motion(35) - new Vector2(3 / 64f, 0)).Length() < 1e-4f);
	}

	// A picture of 256 on 64 pixels: its third level, which is of one colour, or with a bias of -1 the second. Of that each pixel is in the middle of a light stripe, or in that of a dark one.
	[GpuTheory]
	[InlineData(-1)]
	[InlineData(1)]
	public void SharperTextures(int side)
	{
		var stripes = _h.Images.Add(new Image { Width = 256, Height = 256, Mipmaps = true, Data = [.. Enumerable.Range(0, 256 * 256).SelectMany(i => (i / 2 % 2 == 0 ? new byte[] { 0, 0, 0, 0 } : [255, 255, 255, 255]))] });
		StandardMaterial material = new() { BaseColorTexture = stripes, Unlit = true, UvTransform = Matrix3x2.CreateTranslation(side / 256f, 0) };
		var square = Square(64, material);
		ShowsAfter(new MotionBlur(), Srgb(0.5f));
		// A GPU knows the level give or take a hundredth.
		ShowsAfter(new TemporalAntiAliasing(), side > 0 ? 245 : 10, 15);
		World.Delete(square);

		// The same as a mask, over a green wall. Did the two passes not agree on its holes, black would show.
		Square(64, material with { AlphaMode = AlphaMode.Mask(0.3f), BaseColor = Color.Red });
		Square(70, Unlit(Color.Green), At(0, 0, -0.5f));
		Seen.Unset<TemporalAntiAliasing>().Set(new MotionBlur());
		Frame();
		Assert.Equal(Srgb(0.5f), Pixel().R, 1.0);
		Seen.Unset<MotionBlur>().Set(new TemporalAntiAliasing());
		Frame();
		Assert.True(Pixel() is { B: 0 } shown && (side > 0 ? shown is { R: > 240, G: 0 } : shown is { R: 0, G: > 120 }), $"{Pixel()}");

		void ShowsAfter<T>(T effect, int expected, double within = 1) where T : struct
		{
			Seen.Unset<MotionBlur>().Set(effect);
			Frame();
			Assert.All(Enumerable.Range(2, 60), i => Assert.Equal(expected, Pixel(i, i).R, within));
		}
	}

	// Beside each other and of one size: they draw into the same textures.
	[GpuFact]
	public void TwoCameras()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var right = World.Entity(SpawnCamera(At(100, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		TwoPlaces();
		var square = Square(8, Unlit(Color.Green), At(0, 0, 1));
		byte[] Play(bool isLeft, bool isRight)
		{
			(Seen.Get<Camera>().IsActive, right.Get<Camera>().IsActive) = (isLeft, isRight);
			Seen.Set(new TemporalAntiAliasing());
			right.Set(new TemporalAntiAliasing());
			for (var i = 0; i < 12; i++)
			{
				World.Get<Transform>(square).Translation.X = i * 0.1f + (i % 2 == 0 ? 0 : 100);
				Frame();
			}
			return Picture();
		}
		byte[] both = Play(true, true), left = Play(true, false), alone = Play(false, true);
		for (var i = 0; i < both.Length; i++)
			Assert.Equal((i / 4 % 64 < 32 ? left : alone)[i], both[i]);
		Assert.True(both.Distinct().Count() > 50);
	}

	// Nothing of it alone would do: a picture that is moved in each frame, but not put together.
	[GpuTheory]
	[InlineData("taa history")]
	[InlineData("camera other")]
	[InlineData("taa")]
	public void Refused(string label)
	{
		TwoPlaces();
		var expected = Picture();
		RenderHarness.Device.Refuses = asked => asked == label;
		try
		{
			Seen.Set(new TemporalAntiAliasing());
			for (var i = 0; i < 5; i++)
			{
				_h.Frame();
				Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
			}
			Assert.Equal(label, Assert.Single(_h.Errors).Source);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}

	[GpuFact]
	public void BrokenShader()
	{
		TwoPlaces();
		var expected = Picture();
		var shader = Enumerable.Range(0, _h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(handle => _h.Shaders.TryGet(handle, out var shader) && shader.ImportName == "tinyecs::taa");
		_h.Shaders.GetMut(shader).Source += "oops";
		Seen.Set(new TemporalAntiAliasing());
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
		}
		Assert.All(_h.Errors, error => Assert.Contains("tinyecs::taa", error.Source));
	}
}
