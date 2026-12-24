using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Cubes made from panoramas and colours, and what is refused of them. Needs no GPU.</summary>
public sealed class CubeImageTests
{
	/// <summary>An image of four half floats per pixel.</summary>
	internal static Image Floats(int width, int height, Func<int, int, Vector4> color)
	{
		var data = new byte[width * height * 8];
		var halves = MemoryMarshal.Cast<byte, Half>(data.AsSpan());
		for (var i = 0; i < width * height; i++)
		{
			for (var channel = 0; channel < 4; channel++)
				halves[i * 4 + channel] = (Half)color(i % width, i / width)[channel];
		}
		return Image.FromPixels(width, height, data, ImageFormat.Rgba16Float);
	}

	/// <summary>A pixel of an image with four half floats for each; the faces of a cube lie one under the other.</summary>
	internal static Vector4 At(Image image, int x, int y, int face = 0)
	{
		Assert.Equal(ImageFormat.Rgba16Float, image.Format);
		var pixel = MemoryMarshal.Cast<byte, Half>(image.Data).Slice(((face * image.Height + y) * image.Width + x) * 4, 4);
		return new((float)pixel[0], (float)pixel[1], (float)pixel[2], (float)pixel[3]);
	}

	// By the direction in the world: -Z in the middle, +X to the right of it, +Y at the top.
	private static Image Panorama(int width, int height, Func<Vector3, Vector3> color) => Floats(width, height, (x, y) =>
	{
		var (sin, cos) = MathF.SinCos(((x + 0.5f) / width - 0.5f) * MathF.Tau);
		var (level, up) = MathF.SinCos((y + 0.5f) / height * MathF.PI);
		return new(color(new(level * sin, up, -level * cos)), 1);
	});

	/// <summary>What a pixel of a cube looks at, in the world.</summary>
	private static Vector3 InTheWorld(int face, int x, int y, int size)
		=> Vector3.Normalize(Image.CubeDirection(face, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1) * new Vector3(1, 1, -1));

	private static void IsAbout(Vector4 expected, Vector4 actual, float tolerance)
		=> Assert.True(Vector4.LessThanOrEqualAll(Vector4.Abs(expected - actual), new(tolerance)), $"expected {expected}, got {actual}");

	[Fact]
	public void DirectionsOfTheFaces()
	{
		Vector3[] expected = [new(1, -0.25f, -0.5f), new(-1, -0.25f, 0.5f), new(0.5f, 1, 0.25f), new(0.5f, -1, -0.25f), new(0.5f, -0.25f, 1), new(-0.5f, -0.25f, -1)];
		Assert.Equal(expected, Enumerable.Range(0, 6).Select(face => Image.CubeDirection(face, 0.5f, 0.25f)));
	}

	[Fact]
	public void PanoramaFaces()
	{
		// Each axis has a colour, which all has that looks more along it than along the others.
		static Vector3 Side(Vector3 direction)
		{
			var size = Vector3.Abs(direction);
			return size.X > size.Y && size.X > size.Z ? new(direction.X > 0 ? 1 : 2, 0, 0)
				: size.Y > size.Z ? new(0, direction.Y > 0 ? 1 : 2, 0)
				: new(0, 0, direction.Z > 0 ? 1 : 2);
		}
		var panorama = Panorama(64, 32, Side);
		Assert.Equal((new Vector4(0, 0, 2, 1), new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, 1)), (At(panorama, 32, 16), At(panorama, 48, 16), At(panorama, 32, 0)));

		var cube = panorama.PanoramaToCube();
		Assert.Equal((16, 16, true, ImageFormat.Rgba16Float), (cube.Width, cube.Height, cube.IsCube, cube.Format));
		Assert.Equal(6 * 16 * 16 * 8, cube.Data!.Length);
		// The last two change places: the space of a cube is left-handed.
		Vector3[] expected = [new(1, 0, 0), new(2, 0, 0), new(0, 1, 0), new(0, 2, 0), new(0, 0, 2), new(0, 0, 1)];
		for (var face = 0; face < 6; face++)
			Assert.Equal(new(expected[face], 1), At(cube, 8, 8, face));
	}

	[Fact]
	public void PanoramaSeam()
	{
		static Vector3 Smooth(Vector3 direction) => direction * 0.5f + new Vector3(0.5f);
		var cube = Panorama(256, 128, Smooth).PanoramaToCube();
		Assert.Equal(64, cube.Width);
		for (var i = 0; i < 6 * 64 * 64; i++)
		{
			var (face, x, y) = (i / (64 * 64), i % 64, i / 64 % 64);
			IsAbout(new(Smooth(InTheWorld(face, x, y, 64)), 1), At(cube, x, y, face), 0.01f);
		}

		// So coarse that half a pixel at the edges is more than that.
		cube = Panorama(64, 32, Smooth).PanoramaToCube(64);
		for (var x = 0; x < 64; x++)
			IsAbout(new(Smooth(InTheWorld(5, x, 32, 64)), 1), At(cube, x, 32, 5), 0.01f);
	}

	// A pixel of the cube shows 2.5 to 5 stripes: also the true mean of black and white ones is up to 0.08 off there, so these are paler.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void PanoramaIsAveraged(bool upright)
	{
		var cube = Floats(256, 128, (x, y) => new(new Vector3((upright ? x : y) % 2 == 0 ? 0.25f : 0.5f), 1)).PanoramaToCube(16);
		Assert.Equal(16, cube.Width);
		for (var i = 0; i < 6 * 16 * 16; i++)
			IsAbout(new(0.375f, 0.375f, 0.375f, 1), At(cube, i % 16, i / 16 % 16, i / 256), 0.05f);
	}

	[Fact]
	public void SizeByItself()
	{
		foreach (var (width, height, size) in new[] { (2048, 1024, 512), (100, 50, 16), (2, 1, 1) })
			Assert.Equal(size, Image.FromPixels(width, height, new byte[width * height * 4]).PanoramaToCube().Width);
		// The images would take half a gigabyte.
		Assert.Equal((1024, 1024), (Image.CubeSizeFor(4096), Image.CubeSizeFor(16384)));
	}

	[Theory]
	[InlineData(ImageFormat.Rgba8UnormSrgb, 0.5029f)]
	[InlineData(ImageFormat.Rgba8Unorm, 188 / 255f)]
	public void EightBitPanorama(ImageFormat format, float light)
	{
		var pixels = Enumerable.Repeat<byte[]>([188, 0, 255, 51], 32).SelectMany(pixel => pixel).ToArray();
		var cube = Image.FromPixels(8, 4, pixels, format).PanoramaToCube();
		for (var i = 0; i < 6 * 2 * 2; i++)
			IsAbout(new(light, 0, 1, 0.2f), At(cube, i % 2, i / 2 % 2, i / 4), 0.001f);
	}

	[Fact]
	public void NoPanorama()
	{
		Image[] none =
		[
			Image.FromPixels(6, 2, new byte[48]),
			Image.FromPixels(4, 2, new byte[8], ImageFormat.R8Unorm),
			new() { Width = 4, Height = 2, Data = new byte[4 * 2 * 4 * 6], IsCube = true },
			Image.NewRenderTarget(4, 2),
			new() { Width = 4, Height = 2, Data = new byte[31] },
		];
		foreach (var image in none)
			Assert.Throws<InvalidOperationException>(() => image.PanoramaToCube());
		var panorama = Image.FromPixels(4, 2, new byte[32]);
		foreach (var size in new[] { 0, -1, 6689, int.MaxValue })
			Assert.Throws<ArgumentOutOfRangeException>(() => panorama.PanoramaToCube(size));
	}

	[Fact]
	public void Gradient()
	{
		Color top = Color.Srgb(0.2f, 0.4f, 0.9f), middle = Color.Srgb(0.8f, 0.7f, 0.6f, 0.5f), bottom = Color.Srgb(0.1f, 0, 0);
		var cube = Image.HemisphericalGradient(top, middle, bottom);
		Assert.Equal((64, 64, true), (cube.Width, cube.Height, cube.IsCube));
		IsAbout(top.ToLinear(), At(cube, 32, 32, 2), 0.001f);
		IsAbout(bottom.ToLinear(), At(cube, 32, 32, 3), 0.001f);
		for (var i = 0; i < 6 * 64 * 64; i++)
		{
			var (face, x, y) = (i / (64 * 64), i % 64, i / 64 % 64);
			var up = InTheWorld(face, x, y, 64).Y;
			IsAbout(Vector4.Lerp(middle.ToLinear(), (up > 0 ? top : bottom).ToLinear(), MathF.Abs(up)), At(cube, x, y, face), 0.001f);
		}
		// Level is between two pixels.
		IsAbout(middle.ToLinear(), (At(cube, 32, 31, 0) + At(cube, 32, 32, 0)) / 2, 0.01f);
	}

	private static void HasOnlyLight(Image cube)
	{
		foreach (var half in MemoryMarshal.Cast<byte, Half>(cube.Data))
			Assert.InRange((float)half, 0, 65504); // no NaN either
	}

	[Theory]
	[InlineData(128)]
	[InlineData(256)]
	public void InfiniteLightInAPanorama(int size)
	{
		// Of these rows a half float makes infinity.
		var cube = Floats(256, 128, (_, y) => new(new Vector3(y is < 2 or > 125 ? 100_000 : 1), 1)).PanoramaToCube(size);
		HasOnlyLight(cube);
		foreach (var face in new[] { 2, 3 })
			Assert.Equal(new(65504, 65504, 65504, 1), At(cube, size / 2, size / 2, face));
		Assert.Equal(Vector4.One, At(cube, size / 2, size / 2, 0));
	}

	[Theory]
	[InlineData(float.NaN)]
	[InlineData(float.NegativeInfinity)]
	[InlineData(-5)]
	public void NoLightIsBlack(float value)
	{
		var cube = Floats(256, 128, (x, y) => (x, y) == (128, 64) ? new(value) : Vector4.One).PanoramaToCube(256);
		HasOnlyLight(cube);
		Assert.Contains(Enumerable.Range(0, 256 * 256), i => At(cube, i % 256, i / 256, 4).X < 0.5f);

		var sky = Image.HemisphericalGradient(Color.White, new() { R = value, G = 1, B = 1 }, Color.White);
		HasOnlyLight(sky);
		Assert.Equal(0, At(sky, 32, 32, 0).X);
		Assert.Equal(1, At(sky, 32, 32, 0).Y, 0.01f);
	}

	private static Image Of(int width, int height, int bytes, ImageFormat format = ImageFormat.Rgba16Float, bool isCube = false, bool isTarget = false)
		=> new() { Width = width, Height = height, Data = isTarget ? null : new byte[bytes], Format = format, IsCube = isCube, IsRenderTarget = isTarget };

	public static TheoryData<string, Image> WrongImages => new()
	{
		{ "a cube has square faces, not 2x1", Of(2, 1, 6 * 2 * 8, isCube: true) },
		{ "a cube of 2x2 Rgba16Float faces takes 192 bytes, not 160", Of(2, 2, 5 * 4 * 8, isCube: true) },
		{ "a cube of 2x2 Rgba8UnormSrgb faces takes 96 bytes, not 192", Of(2, 2, 6 * 4 * 8, ImageFormat.Rgba8UnormSrgb, isCube: true) },
		{ "a 2x2 Rgba16Float image takes 32 bytes, not 16", Of(2, 2, 4 * 4) },
		{ "a render target has the format Rgba8UnormSrgb, not Rgba16Float", Of(2, 2, 0, isTarget: true) },
		{ "a render target is no cube", Of(2, 2, 0, ImageFormat.Rgba8UnormSrgb, isCube: true, isTarget: true) },
	};

	[Theory]
	[MemberData(nameof(WrongImages))]
	public void WrongData(string expected, Image wrong)
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		var image = h.Images.Add(wrong);
		for (var i = 0; i < 3; i++)
			h.Frame();
		var (source, error) = Assert.Single(h.Errors);
		Assert.Equal((GpuImages.NameOf(image), expected), (source, error.Message));
		Assert.False(h.GpuImages.TryGet(image, out _));
		Assert.False(h.GpuImages.TryGetCube(image, out _));
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void ReadImageRefuses()
	{
		using var h = new RenderHarness(device: new BlankDevice());
		var target = h.Images.Add(Image.NewRenderTarget(1, 1));
		Handle<Image>[] images = [h.Images.Add(Floats(1, 1, (_, _) => Vector4.One)), h.Images.Add(Of(1, 1, 24, ImageFormat.Rgba8Unorm, isCube: true))];
		h.Frame();
		foreach (var image in images)
			Assert.Contains("RGBA8", Assert.Throws<ArgumentException>(() => h.Render.ReadImage(image)).Message);
		Assert.Equal(4, h.Render.ReadImage(target).Length);
		h.Frame();
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void AskedForAsTheOtherKind()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device);
		Handle<Image> picture = h.Images.Add(Of(4, 4, 16 * 8)), cube = h.Images.Add(Of(4, 4, 6 * 16 * 8, isCube: true));
		h.Images.GetMut(picture).Mipmaps = true;
		h.Frame();
		Assert.True(h.GpuImages.TryGet(picture, out var asPicture) && !asPicture.IsCube);
		Assert.True(h.GpuImages.TryGetCube(cube, out var asCube) && asCube is { IsCube: true, Width: 4, Height: 4, MipLevels: 3 }); // although its Mipmaps are false
		Assert.False(h.GpuImages.TryGetCube(default, out _));
		Assert.Equal(0, device.Errors.Count);

		for (var i = 0; i < 3; i++)
		{
			Assert.False(h.GpuImages.TryGetCube(picture, out var none));
			Assert.Equal(default, none);
			Assert.False(h.GpuImages.TryGet(cube, out none));
			Assert.Equal(default, none);
			h.Frame();
		}
		Assert.Equal([GpuImages.NameOf(picture), GpuImages.NameOf(cube)], h.Errors.Select(e => e.Source));
		Assert.Contains("a cube belongs", h.Errors[0].Error.Message);
		Assert.Contains("a picture belongs", h.Errors[1].Error.Message);
		Assert.Equal(2, device.Errors.Count);

		// The other way round, each with the size, format and levels that it had.
		(h.Images.GetMut(picture), h.Images.GetMut(cube)) = (Of(4, 4, 6 * 16 * 8, isCube: true), Of(4, 4, 16 * 8));
		h.Images.GetMut(cube).Mipmaps = true;
		h.Frame();
		Assert.True(h.GpuImages.TryGetCube(picture, out _));
		Assert.True(h.GpuImages.TryGet(cube, out _));
		Assert.False(h.GpuImages.TryGet(picture, out _));
		h.Frame();
		Assert.Equal(3, h.Errors.Count);
		Assert.Empty(device.Mistakes);
	}
}

/// <summary>Images with light above white, and cubes where a picture belongs, as they are drawn.</summary>
public sealed class CubeImageDrawTests : Scene3d
{
	private static Image Grey(params float[] values) => CubeImageTests.Floats(values.Length, 1, (x, _) => new(new Vector3(values[x]), 1));

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void FloatPictureOnAMesh(bool mipmaps)
	{
		var picture = Grey(0.25f, 0.5f);
		(picture.Filter, picture.Mipmaps) = (ImageFilter.Nearest, mipmaps);
		var image = _h.Images.Add(picture);
		var material = Standard.Add(Unlit(Color.White) with { BaseColorTexture = image });
		Spawn(Meshes.Add(Mesh.Rectangle(4, 4)), material);
		Frame();
		ShowsLinear(0.25f, 0.25f, 0.25f, 16);
		ShowsLinear(0.5f, 0.5f, 0.5f, 48);

		// Light above white is still there.
		_h.Images.GetMut(image).Data = Grey(2, 16).Data;
		Standard.GetMut(material).BaseColor = Color.Srgb(0.25f, 0.25f, 0.25f);
		var dark = Color.Srgb(0.25f, 0.25f, 0.25f).ToLinear().X;
		Frame();
		ShowsLinear(2 * dark, 2 * dark, 2 * dark, 16);
		ShowsLinear(16 * dark, 16 * dark, 16 * dark, 48);
	}

	public enum Use { Material, Sprite, Material2d, Ui }

	[GpuTheory]
	[InlineData(Use.Material)]
	[InlineData(Use.Sprite)]
	[InlineData(Use.Material2d)]
	[InlineData(Use.Ui)]
	public void CubeAsPicture(Use use)
	{
		var image = _h.Images.Add(Image.HemisphericalGradient(Color.White, Color.White, Color.White));
		if (use is Use.Sprite or Use.Material2d)
			_h.SpawnCamera(1, ClearColorConfig.None);
		switch (use)
		{
			case Use.Material:
				Spawn(Meshes.Add(Mesh.Rectangle(4, 4)), Unlit(Color.White) with { BaseColorTexture = image });
				break;
			case Use.Sprite:
				_h.Spawn(new Sprite { Image = image, CustomSize = new(40) }, new Transform());
				break;
			case Use.Material2d:
				_h.Spawn(new Mesh2d { Mesh = Meshes.Add(Mesh.Rectangle(40, 40)) }, new MeshMaterial2d<ColorMaterial> { Material = Materials<ColorMaterial>().Add(new() { Texture = image }) });
				break;
			case Use.Ui:
				_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target }, DefaultFont = FontTests.Roboto });
				World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(64), Height = Val.Px(64) })
					.Set(new UiImage { ImageData = new UiImageDraw { Image = image, Fit = ImageFit.Stretch }, Tint = UiColor.White });
				break;
		}
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(GpuImages.NameOf(image), source);
		Assert.Contains("a cube", error.Message);
		Assert.Equal(Black, Pixel());

		var count = RenderHarness.Device.Errors.Count;
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			_h.App.Update();
		Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100); // a message is more than that
		Assert.Equal(count, RenderHarness.Device.Errors.Count);

		_h.Errors.Clear();
		_h.Images.GetMut(image) = Image.FromPixels(1, 1, [255, 0, 0, 255]);
		Frame();
		Frame();
		Assert.Equal(Red, Pixel());
	}
}
