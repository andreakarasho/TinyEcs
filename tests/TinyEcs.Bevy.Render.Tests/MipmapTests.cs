using System.Numerics;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Images shown smaller than they are, and outside their edges. The target is 64x64 with its centre at the origin; 1 unit is 1 pixel.</summary>
public sealed class MipmapTests : IDisposable
{
	private static readonly (int, int, int, int) White = (255, 255, 255, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	private readonly BadDrawer _bad = new();
	private readonly RenderHarness _h;

	public MipmapTests() => _h = new(plugins: app =>
	{
		var render = app.GetResource<RenderApp>();
		var drawer = render.App.GetResource<RenderPhases>().AddDrawer(_bad);
		render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			if (_bad.Draws)
				phases.Value[0].Transparent.Add(new() { Drawer = drawer });
		}).InStage(RenderSteps.Queue).Build();
	});

	public void Dispose() => _h.Dispose();

	/// <summary>Draws what the GPU refuses: the frame is dropped.</summary>
	private sealed class BadDrawer : IDrawer
	{
		public bool Draws;
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.DrawIndexed(3);
	}

	private Handle<Image> Add(int width, int height, Func<int, int, (int R, int G, int B)> color, ImageFormat format = ImageFormat.Rgba8UnormSrgb, bool mipmaps = true, ImageFilter filter = ImageFilter.Linear)
	{
		var size = format == ImageFormat.R8Unorm ? 1 : 4;
		var data = new byte[width * height * size];
		for (var i = 0; i < width * height; i++)
		{
			var (r, g, b) = color(i % width, i / width);
			data[i * size] = (byte)r;
			if (size == 4)
				(data[i * 4 + 1], data[i * 4 + 2], data[i * 4 + 3]) = ((byte)g, (byte)b, 255);
		}
		var image = Image.FromPixels(width, height, data, format);
		(image.Mipmaps, image.Filter) = (mipmaps, filter);
		return _h.Images.Add(image);
	}

	private static (int, int, int) Checker(int x, int y) => (x + y) % 2 == 0 ? (255, 255, 255) : (0, 0, 0);

	// At the origin, so its pixels are 24 to 39.
	private void Show16(Handle<Image> image, float shift = 0) => _h.Spawn(new Quad { Image = image, Size = new(16), Center = new(shift), Phase = QuadPhase.Opaque });

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private void AllAre(int value, int tolerance)
	{
		for (var y = 24; y < 40; y++)
		for (var x = 24; x < 40; x++)
		{
			var (r, g, b, _) = _h.Pixel(x, y);
			Assert.All([r, g, b], c => Assert.InRange(c, value - tolerance, value + tolerance));
		}
	}

	private int LevelsOf(Handle<Image> image)
	{
		Assert.True(_h.GpuImages.TryGet(image, out var gpu));
		return (int)wgpuTextureGetMipLevelCount(WgpuDevice.Native(gpu.Texture));
	}

	[GpuFact]
	public void CheckerFarAwayIsGrey()
	{
		Show16(Add(256, 256, Checker));
		Frame();
		AllAre(188, 3);
	}

	[GpuTheory]
	[InlineData(ImageFilter.Linear)]
	[InlineData(ImageFilter.Nearest)]
	public void WithoutMipmapsUnchanged(ImageFilter filter)
	{
		var image = Add(256, 256, Checker, mipmaps: false, filter: filter);
		// Half a texel: the middle of each pixel is the middle of a texel, which a smooth image shows alone too.
		Show16(image, 0.5f / 16);
		Frame();
		for (var y = 24; y < 40; y++)
		for (var x = 24; x < 40; x++)
			Assert.True(_h.Pixel(x, y).R is < 40 or > 215, $"{x}, {y}: {_h.Pixel(x, y)}");
		Assert.Equal(1, LevelsOf(image));
	}

	// As a floor seen at a flat angle: a pixel shows one column of the image, but 16 rows.
	[GpuTheory]
	[InlineData(ImageFilter.Linear, true)]
	[InlineData(ImageFilter.Nearest, false)] // the GPU refuses to do both
	public void ImageSqueezedOneWayStaysSharpTheOtherWay(ImageFilter filter, bool sharp)
	{
		_h.Spawn(new Quad { Image = Add(64, 256, (x, _) => x / 4 % 2 == 0 ? (0, 0, 0) : (255, 255, 255), filter: filter), Size = new(64, 16), Phase = QuadPhase.Opaque });
		Frame();
		var (dark, bright) = (_h.Pixel(33, 32).R, _h.Pixel(37, 32).R);
		Assert.True(sharp ? dark < 40 && bright > 215 : dark == bright, $"{dark}, {bright}");
	}

	[GpuTheory]
	[InlineData(256, 64, 9)]
	[InlineData(1, 1, 1)]
	[InlineData(5, 3, 3)]
	public void LevelCount(int width, int height, int levels)
	{
		var image = Add(width, height, Checker);
		Frame();
		Assert.Equal(levels, LevelsOf(image));
	}

	// Drawn as linear light, so it is the value of the image again once decoded.
	[GpuFact]
	public void UnormImageAveragesValues()
	{
		Show16(Add(256, 256, Checker, ImageFormat.Rgba8Unorm));
		Frame();
		var (r, g, b, _) = _h.Pixel(32, 32);
		Assert.InRange(Color.Srgb(r / 255f, g / 255f, b / 255f).ToLinear().X * 255, 126, 130);
		AllAre(r, 1);
	}

	[GpuFact]
	public void ChangedImageRemakesItsLevels()
	{
		var image = Add(256, 256, Checker);
		Show16(image);
		Frame();
		AllAre(188, 3);
		Array.Fill(_h.Images.GetMut(image).Data!, (byte)255);
		Frame();
		AllAre(255, 0);
	}

	[GpuFact]
	public void ChangingAnImageAllocatesNothing()
	{
		var image = Add(256, 256, Checker);
		Show16(image);
		void Change()
		{
			_h.Images.GetMut(image).Data![0] ^= 255;
			_h.App.Update();
		}
		for (var i = 0; i < 60; i++)
			Change();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			Change();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void MipmapsCanBeSwitched()
	{
		var image = Add(256, 256, Checker, mipmaps: false);
		Show16(image, 0.5f / 16);
		Frame();
		_h.Images.GetMut(image).Mipmaps = true;
		Frame();
		AllAre(188, 3);
		_h.Images.GetMut(image).Mipmaps = false;
		Frame();
		Assert.Equal(1, LevelsOf(image));
		Assert.True(_h.Pixel(32, 32).R is < 40 or > 215);
	}

	[GpuTheory]
	[InlineData(256, 256)]
	[InlineData(256, 32)]
	[InlineData(250, 254)]
	public void SmallLevelsKeepThePlaces(int width, int height)
	{
		var image = Add(width, height, (x, y) => (x < width / 2, y < height / 2) switch
		{
			(true, true) => (255, 0, 0),
			(false, true) => (0, 255, 0),
			(true, false) => (0, 0, 255),
			_ => (255, 255, 255),
		});
		Show16(image);
		Frame();
		Assert.Equal((Red, Green, Blue, White), (_h.Pixel(26, 26), _h.Pixel(37, 26), _h.Pixel(26, 37), _h.Pixel(37, 37)));
	}

	[GpuTheory]
	[InlineData(256, 256, ImageFormat.R8Unorm)]
	[InlineData(5, 3, ImageFormat.R8Unorm)]
	[InlineData(5, 3, ImageFormat.Rgba8UnormSrgb)]
	public void R8AndOddSizes(int width, int height, ImageFormat format)
	{
		_h.Spawn(new Quad { Image = Add(width, height, (_, _) => (255, 0, 0), format), Size = new(2), Phase = QuadPhase.Opaque });
		Frame();
		Assert.Equal(Red, _h.Pixel(31, 31));
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void DroppedFrameDoesNotLoseTheLevels()
	{
		var image = Add(256, 256, Checker);
		Show16(image);
		_bad.Draws = true;
		_h.Frame();
		_h.Frame();
		Assert.Equal("camera pass", Assert.Single(_h.Errors).Source);
		_bad.Draws = false;
		_h.Frame();
		AllAre(188, 3);
	}

	// Of a size between two levels: neither the black or white of the first, nor the grey 188 of the second.
	[GpuFact]
	public void LevelsAreMixed()
	{
		_h.Spawn(new Quad { Image = Add(32, 32, Checker, filter: ImageFilter.Nearest), Size = new(32 / MathF.Sqrt(2)), Phase = QuadPhase.Opaque });
		Frame();
		var (dark, light) = (0, 0);
		for (var y = 24; y < 40; y++)
		for (var x = 24; x < 40; x++)
		{
			var red = _h.Pixel(x, y).R;
			Assert.True(red is > 80 and < 170 or > 205 and < 245, $"{x}, {y}: {red}");
			_ = red < 188 ? dark++ : light++;
		}
		Assert.True(dark > 50 && light > 50);
	}

	// Asks for a bind group for each level.
	private int CountTries(Func<int, bool> refuses, int frames)
	{
		var tries = 0;
		RenderHarness.Device.Refuses = label => label == "mipmap" && refuses(++tries);
		try
		{
			for (var i = 0; i < frames; i++)
				_h.Frame();
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
		return tries;
	}

	private void OnlyIsReported(params string[] sources) => Assert.Equal(sources, _h.Errors.Select(e => e.Source));

	[GpuFact]
	public void LevelTheGpuRefusesIsMadeLater()
	{
		var refused = Add(256, 256, Checker);
		Add(256, 256, Checker);
		Show16(refused);
		// The first level of the first image, then all 8 of the other; in the next frame only those of the first.
		Assert.Equal(1 + 8, CountTries(n => n == 1, frames: 1));
		OnlyIsReported("mipmap", GpuImages.NameOf(refused));
		Assert.Equal(8, CountTries(_ => false, frames: 5));
		AllAre(188, 3);
		Assert.Equal(2, _h.Errors.Count);
	}

	[GpuFact]
	public void ImageWhoseLevelsAreAlwaysRefusedIsDrawnWithoutThem()
	{
		var image = Add(256, 256, (x, y) => Checker(x + 1, y)); // white where it is sampled
		Show16(image, 0.5f / 16);
		Assert.Equal(3, CountTries(_ => true, frames: 20));
		OnlyIsReported("mipmap", GpuImages.NameOf(image));
		AllAre(255, 40);

		// A change tries again.
		_h.Images.GetMut(image);
		_h.Frame();
		AllAre(188, 3);
	}

	// The pipeline cache reports a shader that failed only once, and one that is not there never.
	[GpuFact]
	public void MissingMipmapShaderIsNotTriedForever()
	{
		var app = _h.Render.App;
		var real = app.GetResource<Mipmaps>();
		using var broken = new Mipmaps(RenderHarness.Device, app.GetResource<PipelineCache>(), default);
		app.AddResource(broken);
		var image = Add(256, 256, (x, y) => Checker(x + 1, y)); // white where it is sampled
		Show16(image, 0.5f / 16);
		for (var i = 0; i < 5; i++)
			_h.Frame();
		OnlyIsReported(GpuImages.NameOf(image));
		AllAre(255, 40);

		app.AddResource(real);
		Assert.Equal(0, CountTries(_ => false, frames: 2));
	}

	[GpuFact]
	public void ImageRemovedBeforeItsLevelsWereMade()
	{
		var image = Add(256, 256, Checker);
		_bad.Draws = true;
		_h.Frame();
		_h.Images.Remove(image);
		_bad.Draws = false;
		_h.Frame();
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void FloatImageAveragesLight()
	{
		var image = CubeImageTests.Floats(256, 256, (x, y) => new(new Vector3((x + y) % 2 == 0 ? 0.25f : 0.5f), 1));
		image.Mipmaps = true;
		Show16(_h.Images.Add(image));
		Frame();
		AllAre(165, 1); // 0.375
	}

	/// <summary>Shows what a cube has straight ahead on each side, at one of its levels, by drawing it.</summary>
	private Vector4[] SidesOf(TextureViewId cube, float level)
	{
		RenderDevice device = RenderHarness.Device;
		var target = device.CreateTexture("sides", new(6, 1, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
		var view = device.CreateView("sides", target, new(TextureFormat.Rgba8Unorm));
		var layout = device.CreateLayout("sides", [new(0, BindingKind.CubeTexture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		var sampler = device.CreateSampler("sides", new(ImageFilter.Linear, ImageAddressMode.ClampToEdge, ImageAddressMode.ClampToEdge, Mipmaps: true));
		var group = device.CreateBindGroup("sides", layout, [new(0, cube), new(1, sampler)]);
		var shader = new ShaderStage("sides", null, $$"""
			@group(0) @binding(0) var cube: texture_cube<f32>;
			@group(0) @binding(1) var smooth_sampler: sampler;
			@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
				return vec4f(f32((i << 1u) & 2u) * 2 - 1, 1 - f32(i & 2u) * 2, 0, 1);
			}
			@fragment fn fragment(@builtin(position) at: vec4f) -> @location(0) vec4f {
				var sides = array(vec3f(1, 0, 0), vec3f(-1, 0, 0), vec3f(0, 1, 0), vec3f(0, -1, 0), vec3f(0, 0, 1), vec3f(0, 0, -1));
				return textureSampleLevel(cube, smooth_sampler, sides[u32(at.x)], {{level}});
			}
			""", []);
		var pipeline = device.CreatePipeline("sides", new(shader, shader, [layout], [], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		device.BeginFrame();
		var pass = device.BeginPass("sides", new(view, LoadOp.Clear));
		pass.SetPipeline(pipeline);
		pass.SetBindGroup(0, group);
		pass.Draw(3);
		pass.End();
		Assert.True(device.SubmitFrame());
		var pixels = device.ReadTexture(target, 6, 1)!;
		device.Release(pipeline);
		device.Release(group);
		device.Release(sampler);
		device.Release(layout);
		device.Release(view);
		device.Release(target);
		return [.. Enumerable.Range(0, 6).Select(i => new Vector4(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) / 255)];
	}

	private static readonly Vector4[] s_sides = [new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1), new(1, 1, 0, 1), new(0, 1, 1, 1), new(1, 0, 1, 1)];

	// Of each face a half has the colour of the side, and a half is black: on the last level it has half of the colour, and nothing of another.
	private static Image SixColors(ImageFormat format)
	{
		var floats = CubeImageTests.Floats(8, 6 * 8, (x, y) => (x + y) % 2 == 0 ? s_sides[y / 8] : Vector4.UnitW);
		var data = format == ImageFormat.Rgba16Float ? floats.Data!
			: [.. Enumerable.Range(0, 8 * 48).SelectMany(i => (byte[])[.. Enumerable.Range(0, 4).Select(c => (byte)(CubeImageTests.At(floats, i % 8, i / 8)[c] * 255))])];
		return new() { Width = 8, Height = 8, Format = format, Data = data, IsCube = true };
	}

	[GpuTheory]
	[InlineData(ImageFormat.Rgba16Float)]
	[InlineData(ImageFormat.Rgba8UnormSrgb)]
	public void CubeMipmaps(ImageFormat format)
	{
		var image = _h.Images.Add(SixColors(format));
		Frame();
		Assert.True(_h.GpuImages.TryGetCube(image, out var cube));
		Assert.Equal((4, 4), (cube.MipLevels, (int)wgpuTextureGetMipLevelCount(WgpuDevice.Native(cube.Texture))));
		var shown = SidesOf(cube.View, 3);
		for (var side = 0; side < 6; side++)
			Assert.True(Vector4.Distance(s_sides[side] * new Vector4(0.5f, 0.5f, 0.5f, 1), shown[side]) < 0.01f, $"{side}: {shown[side]}");

		// Uploaded again into the same texture.
		var data = _h.Images.GetMut(image).Data!;
		data.AsSpan(data.Length / 6 * 2).Clear();
		Frame();
		Assert.True(_h.GpuImages.TryGetCube(image, out var after) && after.Texture == cube.Texture);
		shown = SidesOf(after.View, 3);
		Assert.True(Vector4.Distance(s_sides[1] * new Vector4(0.5f, 0.5f, 0.5f, 1), shown[1]) < 0.01f, $"{shown[1]}");
		Assert.Equal(Vector4.Zero, shown[2]);
	}

	[GpuFact]
	public void CubeWhoseLevelsAreRefusedStaysACube()
	{
		var image = _h.Images.Add(SixColors(ImageFormat.Rgba16Float));
		Assert.Equal(3, CountTries(_ => true, frames: 5));
		OnlyIsReported("mipmap", GpuImages.NameOf(image));
		Assert.True(_h.GpuImages.TryGetCube(image, out var cube) && cube.MipLevels == 1);
		// The middle of a side is between four pixels, two of them black.
		Assert.True(Vector4.Distance(new(0.5f, 0, 0, 1), SidesOf(cube.View, 0)[0]) < 0.01f);
		Assert.Equal(2, _h.Errors.Count);
	}

	[GpuFact]
	public void MirrorRepeat()
	{
		// Red, green / blue, white.
		var image = Add(2, 2, (x, y) => (x, y) switch { (0, 0) => (255, 0, 0), (1, 0) => (0, 255, 0), (0, 1) => (0, 0, 255), _ => (255, 255, 255) }, mipmaps: false, filter: ImageFilter.Nearest);
		var material = _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Texture = image });
		var meshes = _h.App.GetResource<Assets<Mesh>>();
		var card = Mesh.Rectangle(16, 16);
		var mesh = meshes.Add(card);
		_h.Spawn(new Mesh2d { Mesh = mesh }, new MeshMaterial2d<ColorMaterial> { Material = material });

		(int, int, int, int) At(float u, float v)
		{
			Array.Fill(meshes.GetMut(mesh).Uvs!, new(u, v));
			Frame();
			return _h.Pixel(32, 32);
		}

		_h.Images.GetMut(image).AddressMode = ImageAddressMode.MirrorRepeat;
		Assert.Equal((Green, Green), (At(0.75f, 0.25f), At(1.25f, 0.25f)));
		Assert.Equal((Red, Blue), (At(1.75f, 0.25f), At(0.25f, 1.25f)));

		_h.Images.GetMut(image).AddressMode = ImageAddressMode.Repeat;
		Assert.Equal((Red, Red), (At(1.25f, 0.25f), At(0.25f, 1.25f)));

		_h.Images.GetMut(image).AddressModeV = ImageAddressMode.ClampToEdge;
		Assert.Equal((Red, Blue), (At(1.25f, 0.25f), At(0.25f, 1.25f)));
	}

	[GpuFact]
	public void MipmapsOnATargetAreReportedOnce()
	{
		var picture = Image.NewRenderTarget(16, 16);
		picture.Mipmaps = true;
		var target = _h.Images.Add(picture);
		_h.SpawnCamera(-1, ClearColorConfig.Custom(Color.Red), target: target);
		_h.Frame();
		_h.Images.GetMut(target).Filter = ImageFilter.Nearest;
		_h.Frame();
		Assert.Contains("Mipmaps", Assert.Single(_h.Errors).Error.Message);
		Assert.Equal(1, LevelsOf(target));
		Assert.Equal(new byte[] { 255, 0, 0, 255 }, _h.Render.ReadImage(target)[..4]);
	}
}
