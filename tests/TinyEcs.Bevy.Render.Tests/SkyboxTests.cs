using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a 3D camera with a <see cref="Skybox"/> shows behind its scene.</summary>
public sealed class SkyboxTests : Scene3d
{
	/// <summary>The <see cref="Skybox.Brightness"/> that shows the picture exactly as it is.</summary>
	private static readonly float s_asItIs = 1 / LightMath.Exposure;

	// Of the faces of SixColors: +X, -X, +Y, -Y, +Z, -Z. World -Z is seen on +Z.
	internal static readonly (int R, int G, int B, int A)[] s_sides = [Red, Green, Blue, (255, 255, 0, 255), (0, 255, 255, 255), (255, 0, 255, 255)];

	// Where the camera looks to see each face, and what is up then.
	internal static readonly (Vector3 To, Vector3 Up)[] s_looks =
	[
		(Vector3.UnitX, Vector3.UnitY), (-Vector3.UnitX, Vector3.UnitY), (Vector3.UnitY, Vector3.UnitZ), (-Vector3.UnitY, -Vector3.UnitZ), (-Vector3.UnitZ, Vector3.UnitY), (Vector3.UnitZ, Vector3.UnitY),
	];

	internal static Image CubeOf(int size, Func<int, int, int, (int R, int G, int B, int A)> color)
	{
		var data = new byte[6 * size * size * 4];
		for (var i = 0; i < data.Length / 4; i++)
		{
			var (r, g, b, a) = color(i / (size * size), i % size, i / size % size);
			(data[i * 4], data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = ((byte)r, (byte)g, (byte)b, (byte)a);
		}
		return new() { Width = size, Height = size, Data = data, IsCube = true, Filter = ImageFilter.Nearest };
	}

	internal static Image SixColors() => CubeOf(4, (face, _, _) => s_sides[face]);

	/// <summary>Every pixel says where it is: <see cref="PlaceOn"/>.</summary>
	private static Image Places() => CubeOf(64, PlaceOn);

	private static (int R, int G, int B, int A) PlaceOn(int face, int x, int y) => (x * 4, y * 4, 40 + face * 40, 255);

	/// <summary>The same light from everywhere.</summary>
	internal static Image Even(float r, float g, float b)
	{
		var pixels = new Half[6 * 4];
		for (var face = 0; face < 6; face++)
			(pixels[face * 4], pixels[face * 4 + 1], pixels[face * 4 + 2], pixels[face * 4 + 3]) = ((Half)r, (Half)g, (Half)b, Half.One);
		return new() { Width = 1, Height = 1, Format = ImageFormat.Rgba16Float, IsCube = true, Data = MemoryMarshal.AsBytes<Half>(pixels).ToArray() };
	}

	private ref Skybox SetSky(Image image, ulong? camera = null)
	{
		var entity = camera ?? _camera;
		World.Entity(entity).Set(new Skybox { Image = _h.Images.Add(image), Brightness = s_asItIs });
		return ref World.Get<Skybox>(entity);
	}

	private void Look(Vector3 to, Vector3 up) => World.Get<Transform>(_camera) = new Transform().LookingAt(to, up);

	private (int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];

	private static void IsAbout((int R, int G, int B, int A) expected, (int R, int G, int B, int A) actual, string where)
		=> Assert.True(Math.Abs(expected.R - actual.R) <= 1 && Math.Abs(expected.G - actual.G) <= 1 && Math.Abs(expected.B - actual.B) <= 1 && expected.A == actual.A,
			$"{where}: expected {expected}, got {actual}");

	[GpuFact]
	public void SixDirections()
	{
		SetSky(SixColors());
		for (var face = 0; face < 6; face++)
		{
			Look(s_looks[face].To, s_looks[face].Up);
			Frame();
			Assert.Equal(s_sides[face], Pixel());
		}
	}

	// With 90 degrees the face has as many pixels as the picture is high: each is in its place, none mirrored or moved.
	[GpuTheory]
	[InlineData(false, 64, 64, 0, 0)]
	[InlineData(false, 128, 64, 0, 0)] // wider than high
	[InlineData(true, 128, 96, 40, 20)] // a part of the target
	[InlineData(false, 64, 64, 0, 0, -1, 1, 1)] // a camera that mirrors
	[InlineData(false, 64, 64, 0, 0, 2, 1, 4)] // one with an uneven scale: it sees a half of the face, and a quarter
	public void EdgesAreWhereTheyBelong(bool isPart, int width, int height, int left, int top, float scaleX = 1, float scaleY = 1, float scaleZ = 1)
	{
		using var h = new RenderHarness(width, height, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var camera = h.App.GetWorld().Entity().Set(Tonemapping.None).Set(Msaa.Off).Set(Projection.Perspective(MathF.PI / 2)).Set(new Camera3d())
			.Set(new Camera { Target = new() { Image = h.Target }, Viewport = isPart ? new() { X = left, Y = top, Width = 64, Height = 64 } : null })
			.Set(new Skybox { Image = h.Images.Add(Places()), Brightness = s_asItIs });
		if (!isPart)
			left = (width - 64) / 2;
		// The pixel of the face that a ray through a pixel of the picture goes to.
		int Seen(int at, float scale) => (int)MathF.Floor(32 + (at + 0.5f - 32) * scale / scaleZ);
		for (var face = 0; face < 6; face++)
		{
			camera.Set(new Transform().LookingAt(s_looks[face].To, s_looks[face].Up) with { Scale = new(scaleX, scaleY, scaleZ) });
			h.Frame();
			Assert.Empty(h.Errors);
			for (var i = 0; i < 64 * 64; i++)
				IsAbout(PlaceOn(face, Seen(i % 64, scaleX), Seen(i / 64, scaleY)), h.Pixel(left + i % 64, top + i / 64), $"face {face}, ({i % 64}, {i / 64})");
			if (width == 128 && !isPart && face == 4)
				Assert.Equal((PlaceOn(1, 0, 0).B, PlaceOn(0, 0, 0).B), (h.Pixel(16, 32).B, h.Pixel(111, 32).B));
		}
	}

	[GpuFact]
	public void Brightness()
	{
		var plain = new Skybox();
		Assert.Equal((1000, Quaternion.Identity), (plain.Brightness, plain.Rotation));
		SetSky(Even(0.5f, 0.25f, 0.1f)).Brightness = plain.Brightness;
		Frame();
		ShowsLinear(0.5f * 1.0019f, 0.25f * 1.0019f, 0.1f * 1.0019f);
		World.Get<Skybox>(_camera).Brightness = 500;
		Frame();
		ShowsLinear(0.25f * 1.0019f, 0.125f * 1.0019f, 0.05f * 1.0019f);
		World.Get<Skybox>(_camera).Brightness = 1000;
		World.Get<Exposure>(_camera).Ev100 += 1;
		Frame();
		ShowsLinear(0.25f * 1.0019f, 0.125f * 1.0019f, 0.05f * 1.0019f);
	}

	[GpuFact]
	public void Rotation()
	{
		SetSky(SixColors()).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
		Look(-Vector3.UnitZ, Vector3.UnitY);
		Frame();
		Assert.Equal(s_sides[0], Pixel());

		SetSky(Places());
		foreach (var turn in new[] { Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), Quaternion.CreateFromYawPitchRoll(0.4f, -0.3f, 0.2f) })
		{
			World.Get<Skybox>(_camera).Rotation = turn * 3; // its length does not count
			World.Get<Transform>(_camera).Rotation = Quaternion.Identity;
			Frame();
			var turned = All();
			World.Get<Skybox>(_camera).Rotation = Quaternion.Identity;
			World.Get<Transform>(_camera).Rotation = Quaternion.Inverse(turn);
			Frame();
			// Where a pixel is just between two of the sky, either may show.
			Assert.InRange(All().Zip(turned).Count(p => p.First != p.Second), 0, 40);
		}
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void BehindEverything(Msaa msaa)
	{
		World.Entity(_camera).Set(msaa);
		SetSky(Even(0, 1, 0));
		Cube(Unlit(Color.Red), Transform.FromXYZ(-1, 0, 0));
		// Its left half is a hole.
		var holes = Picture(2, 1, 255, 0, 0, 0, 255, 0, 0, 255);
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), new StandardMaterial { BaseColorTexture = holes, Unlit = true, AlphaMode = AlphaMode.Mask(0.5f) }, Transform.FromXYZ(1, 0, 0));
		Spawn(Meshes.Add(Mesh.Rectangle(4, 0.5f)), Unlit(Color.Srgb(0, 0, 1, 0.25f)) with { AlphaMode = AlphaMode.Blend }, Transform.FromXYZ(0, 1.2f, 0));
		// As far away as anything is seen.
		Spawn(Meshes.Add(Mesh.Rectangle(100, 60)), Unlit(Color.White) with { AlphaMode = AlphaMode.Blend }, Transform.FromXYZ(0, -334, -900));
		Frame();
		Assert.Equal(Red, Pixel(16, 32));
		Assert.Equal(Green, Pixel(32, 32));
		Assert.Equal(Green, Pixel(42, 32));
		Assert.Equal(Red, Pixel(51, 32));
		ShowsLinear(0, 0.75f, 0.25f, 32, 13);
		Assert.Equal(White, Pixel(32, 60));
		Assert.Equal(Green, Pixel(2, 2));
	}

	[GpuTheory]
	[InlineData(Tonemapping.None)]
	[InlineData(Tonemapping.Reinhard)]
	[InlineData(Tonemapping.ReinhardLuminance)]
	[InlineData(Tonemapping.AcesFitted)]
	[InlineData(Tonemapping.TonyMcMapface)]
	public void CurveWithAndWithoutHdr(Tonemapping curve)
	{
		SetSky(Even(2, 0.5f, 0.125f));
		Frame(); // the table comes when the sky was drawn without it already
		World.Get<Tonemapping>(_camera) = curve;
		var tone = LightMath.Tone(curve, new(2, 0.5f, 0.125f));
		Frame();
		ShowsLinear(tone.X, tone.Y, tone.Z);
		World.Entity(_camera).Set<Hdr>();
		Frame();
		ShowsLinear(tone.X, tone.Y, tone.Z);
	}

	// More than an Hdr camera can keep, and more than a number can be.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void TooBright(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		SetSky(Even(60_000, 60_000, 0));
		foreach (var curve in new[] { Tonemapping.None, Tonemapping.Reinhard, Tonemapping.ReinhardLuminance, Tonemapping.AcesFitted, Tonemapping.TonyMcMapface })
		{
			World.Get<Tonemapping>(_camera) = curve;
			foreach (var brightness in new[] { 1e6f, 1e37f })
			{
				World.Get<Skybox>(_camera).Brightness = brightness;
				Frame();
				Assert.True(Pixel() is { R: > 150, G: > 150, A: 255 }, $"{curve}, {brightness}: {Pixel()}");
			}
		}
	}

	[GpuFact]
	public void Orthographic()
	{
		SetSky(Places());
		World.Entity(_camera).Set(new Projection { Near = 0.1f, ScalingMode = ScalingMode.FixedVertical(4) });
		World.Get<Transform>(_camera) = Transform.FromXYZ(3, 2, 5);
		Frame();
		var middle = Pixel();
		Assert.True(middle.R is >= 31 * 4 - 1 and <= 32 * 4 + 1 && middle.G is >= 31 * 4 - 1 and <= 32 * 4 + 1 && middle.B == PlaceOn(4, 0, 0).B, $"{middle}");
		Assert.All(All(), pixel => Assert.Equal(middle, pixel));
	}

	[GpuFact]
	public void MovesNotWithTheCamera()
	{
		SetSky(Places());
		Look(new(1, 0.4f, -2), Vector3.UnitY);
		Frame();
		var here = All();
		World.Get<Transform>(_camera).Translation = new(1000, -1000, 1000);
		Frame();
		Assert.Equal(here, All());
	}

	[GpuFact]
	public void ImageMissing()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Blue);
		World.Entity(_camera).Set(new Skybox());
		Frame();
		Assert.Equal(Blue, Pixel());

		// The next one that is added gets this handle.
		var next = _h.Images.Add(Even(1, 0, 0));
		_h.Images.Remove(next);
		World.Get<Skybox>(_camera).Image = new(next.Index, next.Generation + 1);
		Frame();
		Assert.Equal(Blue, Pixel());
		var image = _h.Images.Add(Even(1, 0, 0));
		Assert.Equal(World.Get<Skybox>(_camera).Image, image);
		Frame();
		Assert.Equal(Red, Pixel());

		_h.Images.Remove(image);
		Frame();
		Assert.Equal(Blue, Pixel());

		var picture = _h.Images.Add(Image.FromPixels(1, 1, [0, 255, 0, 255]));
		World.Get<Skybox>(_camera).Image = picture;
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Equal(Blue, Pixel());
		}
		Assert.Contains($"image {picture.Index} ", Assert.Single(_h.Errors).Source);
	}

	[GpuFact]
	public void ChangedWhilePlaying()
	{
		var image = SetSky(Even(1, 0, 0)).Image;
		Frame();
		Assert.Equal(Red, Pixel());
		foreach (var other in new[] { Even(0, 1, 0), CubeOf(8, (_, _, _) => Blue) }) // of the same size, and of another
		{
			var changed = _h.Images.GetMut(image);
			(changed.Width, changed.Height, changed.Format, changed.Data) = (other.Width, other.Height, other.Format, other.Data);
			Frame();
			Assert.Equal(other.Width == 1 ? Green : Blue, Pixel());
		}
		World.Get<Skybox>(_camera).Image = _h.Images.Add(Even(1, 1, 1));
		Frame();
		Assert.Equal(White, Pixel());
		World.Entity(_camera).Unset<Skybox>();
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void OnlyItsCamera()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 20, Height = 64 };
		SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 20, Width = 20, Height = 64 });
		var third = SpawnCamera(LookingFrom(0, 0, 5), 2, new() { X = 40, Width = 24, Height = 64 });
		SetSky(Even(1, 0, 0));
		SetSky(Even(0, 1, 0), third).Brightness *= 0.5f;
		Frame();
		Assert.Equal((Red, Black), (Pixel(10), Pixel(30)));
		ShowsLinear(0, 0.5f, 0, 50);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void NonsenseValues(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Blue);
		World.Entity(_camera).Set(default(Skybox));
		Frame();
		Assert.Equal(Blue, Pixel());

		var image = SetSky(SixColors()).Image;
		Look(Vector3.UnitX, Vector3.UnitY); // what is no number may be looked up as the side at -Z
		foreach (var brightness in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1 })
		{
			World.Get<Skybox>(_camera).Brightness = brightness;
			Frame();
			Assert.Equal(Blue, Pixel());
		}
		World.Entity(_camera).Set(new Exposure { Ev100 = float.NaN });
		World.Get<Skybox>(_camera).Brightness = 1000;
		Frame();
		Assert.Equal(Blue, Pixel());
		World.Entity(_camera).Set(new Exposure());

		// No rotation that can be told is none.
		foreach (var rotation in new Quaternion[] { default, new(0, float.NaN, 0, 1), new(0, 0, float.PositiveInfinity, 1) })
		{
			World.Entity(_camera).Set(new Skybox { Image = image, Brightness = s_asItIs, Rotation = rotation });
			Frame();
			Assert.Equal(s_sides[0], Pixel());
		}

		World.Entity(_camera).Set(default(Skybox) with { Image = image });
		Frame();
		Assert.Equal(Black, Pixel());
	}
}

/// <summary>What a <see cref="Skybox"/> makes on the GPU, as far as it needs none.</summary>
public sealed class SkyboxResourceTests
{
	[Fact]
	public void RotationOfASky()
	{
		var turn = Quaternion.CreateFromYawPitchRoll(0.4f, -0.3f, 0.2f);
		foreach (var length in new[] { 0.001f, 1, 1000 })
			Assert.InRange(Vector4.Distance(Skybox.RotationOf(turn * length), new(-turn.X, -turn.Y, -turn.Z, turn.W)), 0, 1e-6f);
		foreach (var nonsense in new Quaternion[] { default, new(0, float.NaN, 0, 1), new(0, 0, float.PositiveInfinity, 1), turn * 1e30f, turn * 1e-30f })
			Assert.Equal(Vector4.UnitW, Skybox.RotationOf(nonsense));
	}

	[Fact]
	public void NothingIsLeftOfASkyThatIsGone()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		var image = h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black));
		ulong Camera(int order) => world.Entity().Set(new Camera3d()).Set(new Camera { Order = order, Target = new() { Image = h.Target } }).Set(new Skybox { Image = image }).ID;
		ulong first = Camera(0), second = Camera(1);
		world.Entity(h.SpawnCamera(2, ClearColorConfig.None)).Set(new Skybox { Image = image }); // of a 2D one it does not count
		void Draws(int skies)
		{
			for (var i = 0; i < 2; i++)
				h.Frame();
			Assert.Empty(h.Errors);
			Assert.Empty(device.Mistakes);
			Assert.Equal(1 + skies, device.Live.Count(label => label == "skybox")); // the layout, and what each binds
			Assert.Equal(skies + h.Render.App.GetResource<ExtractedViews>().Views.Count, device.Draws); // and the picture of each camera over its output
		}
		Draws(2);
		world.Entity(first).Unset<Skybox>();
		Draws(1);
		world.Get<Camera>(second).IsActive = false;
		world.Entity(first).Set(new Skybox { Image = image });
		h.Frame();
		Assert.Equal(1 + 1, device.Live.Count(label => label == "skybox"));
		world.Get<Camera>(second).IsActive = true;
		Draws(2);
		h.Images.Remove(image);
		Draws(0);
	}

	[Fact]
	public void RefusedSkyLeavesTheScene()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.App.GetWorld().Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } })
			.Set(new Skybox { Image = h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black)) });
		device.Refuses = label => label == "skybox";
		for (var i = 0; i < 3; i++)
		{
			h.Frame();
			Assert.Contains("camera pass", device.Passes);
		}
		Assert.Equal(1, device.Draws); // the camera's picture over its output
		Assert.Equal("skybox", Assert.Single(h.Errors).Source);
	}
}
