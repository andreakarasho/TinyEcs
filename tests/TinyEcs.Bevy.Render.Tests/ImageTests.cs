using System.Diagnostics;
using System.Numerics;
using System.Text;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class ImageTests
{
	[Fact]
	public void SavePngWritesWhatFromFileReads()
	{
		var path = Path.GetTempFileName();
		try
		{
			byte[] pixels = [1, 2, 3, 0, 255, 254, 253, 252, 9, 8, 7, 255, 0, 0, 0, 1, 50, 60, 70, 80, 255, 255, 255, 255];
			foreach (var format in new[] { ImageFormat.Rgba8UnormSrgb, ImageFormat.Rgba8Unorm })
			{
				Image.FromPixels(3, 2, [.. pixels], format).SavePng(path);
				var read = Image.FromFile(path);
				Assert.Equal((3, 2), (read.Width, read.Height));
				Assert.Equal(pixels, read.Data);
			}
			var before = File.ReadAllBytes(path);
			foreach (var wrong in new[] { Image.NewRenderTarget(3, 2), Image.FromPixels(4, 6, pixels, ImageFormat.R8Unorm), Image.FromPixels(3, 2, pixels).GridToArray(1, 1), new Image { Width = 3, Height = 3, Data = pixels } })
				Assert.Throws<InvalidOperationException>(() => wrong.SavePng(path));
			Assert.Equal(before, File.ReadAllBytes(path));
		}
		finally
		{
			File.Delete(path);
		}
	}

	// The check value of this CRC, of the PNG specification.
	[Fact]
	public void ThePartsOfAPngHaveTheirSum() => Assert.Equal(0xCBF43926, ~Png.Crc(uint.MaxValue, "123456789"u8));

	[Fact]
	public void DecodesPng()
	{
		var path = Path.Combine(AppContext.BaseDirectory, "Content", "pepe.png");
		foreach (var image in new[] { Image.FromFile(path), Image.FromEncoded(File.ReadAllBytes(path)) })
		{
			Assert.True(image.Width > 0 && image.Height > 0);
			Assert.Equal(image.Width * image.Height * 4, image.Data!.Length);
			Assert.Equal(ImageFormat.Rgba8UnormSrgb, image.Format);
			Assert.False(image.IsRenderTarget);
		}
	}

	[Fact]
	public void FromPixelsChecksLength()
	{
		Assert.Throws<ArgumentException>(() => Image.FromPixels(2, 2, new byte[15]));
		Assert.Throws<ArgumentException>(() => Image.FromPixels(2, 2, new byte[16], ImageFormat.R8Unorm));
		Assert.Equal(2, Image.FromPixels(2, 2, new byte[16]).Width);
		Assert.Equal(4, Image.FromPixels(2, 2, new byte[4], ImageFormat.R8Unorm).Data!.Length);
		Assert.Throws<ArgumentException>(() => Image.FromPixels(2, 2, new byte[16], ImageFormat.Rgba16Float));
		Assert.Equal(32, Image.FromPixels(2, 2, new byte[32], ImageFormat.Rgba16Float).Data!.Length);
		Assert.Throws<ArgumentOutOfRangeException>(() => Image.FromPixels(0, 2, []));
	}

	[Fact]
	public void WriteChecksItsRegionAndPixels()
	{
		var image = new Image { Width = 4, Height = 4, Format = ImageFormat.R8Unorm };
		Assert.Throws<ArgumentException>(() => image.Write(RectInt.FromSize(3, 0, 2, 1), new byte[2]));
		Assert.Throws<ArgumentException>(() => image.Write(RectInt.FromSize(-1, 0, 2, 1), new byte[2]));
		Assert.Throws<ArgumentException>(() => image.Write(RectInt.FromSize(0, 0, 2, 2), new byte[3]));
		Assert.Throws<InvalidOperationException>(() => Image.NewRenderTarget(4, 4).Write(RectInt.FromSize(0, 0, 1, 1), new byte[4]));
		image.Write(default, []);
		Assert.Empty(image.Writes);
		image.Write(RectInt.FromSize(1, 1, 2, 2), new byte[4]);
		image.Write(RectInt.FromSize(0, 0, 4, 4), new byte[16]);
		Assert.Single(image.Writes); // the first is covered
	}

	// They would pile up for as long as somebody writes to it.
	[Theory]
	[InlineData(100_000, false)]
	[InlineData(64, true)]
	public void NothingWaitsForAnImageThatTheGpuDoesNotTake(int width, bool isLost)
	{
		var device = new BlankDevice();
		var app = new App(new World(), ThreadingMode.Single).SetErrorHandler((_, _) => { });
		app.AddPlugin(new RenderPlugin { Device = device });
		var images = app.GetResource<Assets<Image>>();
		var atlas = images.Add(new Image { Width = width, Height = 64, Data = null });
		app.Update();
		if (isLost)
			device.Errors.Lost = "gone";
		for (var i = 0; i < 10; i++)
		{
			images.GetMut(atlas).Write(RectInt.FromSize(0, 0, 8, 8), new byte[256]);
			app.Update();
		}
		Assert.True(images.TryGet(atlas, out var image));
		Assert.InRange(image.Writes.Count, 0, 1);
		app.GetResource<RenderApp>().Dispose();
	}

	[Fact]
	public void WriteGoesIntoTheDataWhenThereIsSome()
	{
		var image = Image.FromPixels(3, 2, new byte[6], ImageFormat.R8Unorm);
		image.Write(RectInt.FromSize(1, 0, 2, 2), [1, 2, 3, 4]);
		Assert.Equal([0, 1, 2, 0, 3, 4], image.Data!);
		Assert.Empty(image.Writes);
	}

	[Fact]
	public void RectIntMeetsAndJoins()
	{
		var a = RectInt.FromSize(0, 0, 10, 10);
		Assert.Equal(RectInt.FromSize(5, 6, 5, 4), a.Intersect(RectInt.FromSize(5, 6, 20, 20)));
		Assert.True(a.Intersect(RectInt.FromSize(30, 30, 5, 5)).IsEmpty);
		Assert.Equal(new(new(0, 0), new(12, 10)), a.Union(RectInt.FromSize(11, 2, 1, 1)));
		Assert.Equal(a, a.Union(default));
		Assert.Equal(a, default(RectInt).Union(a));
		Assert.True(a.Contains(new(9, 0)) && !a.Contains(new(10, 0)));
	}

	[Fact]
	public void EncodedGarbageThrows()
	{
		var e = Assert.Throws<InvalidDataException>(() => Image.FromEncoded([1, 2, 3, 4, 5]));
		Assert.Contains("decode", e.Message);
		Assert.Throws<InvalidDataException>(() => Image.FromEncoded([]));
	}

	[Fact]
	public void BadFileNamesThePath()
	{
		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, [1, 2, 3]);
			var e = Assert.Throws<InvalidDataException>(() => Image.FromFile(path));
			Assert.Contains(path, e.Message);
		}
		finally
		{
			File.Delete(path);
		}
	}

	/// <summary>A Radiance file. A pixel is red, green, blue and the exponent: 128 is 1 with the exponent 129.</summary>
	internal static byte[] Hdr(int width, int height, bool isCompressed, Func<int, int, byte[]> pixel, string size = "", string kind = "#?RADIANCE")
	{
		var file = new MemoryStream();
		file.Write(Encoding.ASCII.GetBytes($"{kind}\nEXPOSURE=1.0\nFORMAT=32-bit_rle_rgbe\n\n{(size.Length > 0 ? size : $"-Y {height} +X {width}")}\n"));
		for (var y = 0; y < height; y++)
		{
			if (!isCompressed)
			{
				for (var x = 0; x < width; x++)
					file.Write(pixel(x, y));
				continue;
			}
			// Channel by channel: runs of what is the same, and what is alone.
			file.Write([2, 2, (byte)(width >> 8), (byte)width]);
			for (var channel = 0; channel < 4; channel++)
			{
				for (int x = 0, count; x < width; x += count)
				{
					var value = pixel(x, y)[channel];
					for (count = 1; count < 127 && x + count < width && pixel(x + count, y)[channel] == value;)
						count++;
					file.Write([(byte)(count > 1 ? 128 + count : 1), value]);
				}
			}
		}
		return file.ToArray();
	}

	private static byte[] TwoRows(int x, int y) => [128, 64, 32, (byte)(129 + y)];

	[Theory]
	[InlineData(false, "#?RADIANCE")]
	[InlineData(true, "#?RADIANCE")]
	[InlineData(true, "#?RGBE")]
	public void HdrIsRead(bool isCompressed, string kind)
	{
		var bytes = Hdr(16, 2, isCompressed, (x, y) => x == 3 ? [0, 255, 0, 128] : TwoRows(x, y), kind: kind);
		var image = Image.FromEncoded(bytes);
		Assert.Equal((16, 2, ImageFormat.Rgba16Float, 16 * 2 * 8), (image.Width, image.Height, image.Format, image.Data!.Length));
		for (var x = 0; x < 16; x++)
		{
			Assert.Equal(x == 3 ? new(0, 255 / 256f, 0, 1) : new Vector4(1, 0.5f, 0.25f, 1), CubeImageTests.At(image, x, 0));
			Assert.Equal(x == 3 ? new(0, 255 / 256f, 0, 1) : new Vector4(2, 1, 0.5f, 1), CubeImageTests.At(image, x, 1));
		}

		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, bytes);
			Assert.Equal(image.Data, Image.FromFile(path).Data);
		}
		finally
		{
			File.Delete(path);
		}
	}

	// The decoder reads it wrongly.
	[Fact]
	public void TooNarrow()
	{
		Assert.Contains("8", Assert.Throws<InvalidDataException>(() => Image.FromEncoded(Hdr(7, 2, false, TwoRows))).Message);
		Assert.Equal(new(2, 1, 0.5f, 1), CubeImageTests.At(Image.FromEncoded(Hdr(8, 2, false, TwoRows)), 7, 1));
	}

	[Fact]
	public void TooBright()
	{
		// 128 * 2^23 is a little more than 1e9; the last exponent is the largest there is.
		var image = Image.FromEncoded(Hdr(8, 2, true, (x, y) => [128, 255, 1, (byte)(y == 0 ? 159 : 255)]));
		Assert.Equal(new(65504, 65504, 65504, 1), CubeImageTests.At(image, 0, 0));
		Assert.Equal(new(65504, 65504, 65504, 1), CubeImageTests.At(image, 7, 1));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CutHdrThrows(bool isCompressed) => DamagedPictures.InTime(() =>
	{
		var whole = Hdr(16, 6, isCompressed, (x, y) => [(byte)(x / 3 * 40), (byte)(x * y), 7, 130]);
		Assert.Equal(6, Image.FromEncoded(whole).Height);
		Assert.Equal(6, Image.FromEncoded([.. whole, 1, 2, 3]).Height);
		for (var length = 0; length < whole.Length; length++)
			Assert.Throws<InvalidDataException>(() => Image.FromEncoded(whole[..length]));

		if (!isCompressed)
			return;
		// The header of a row, without which the decoder takes the rest for uncompressed.
		var row = whole.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[2, 2, 0, 16]);
		whole[row] = 9;
		Assert.Throws<InvalidDataException>(() => Image.FromEncoded(whole));
	});

	[Fact]
	public void DamagedHdr() => DamagedPictures.InTime(() =>
	{
		foreach (var size in new[] { "-Y 60000 +X 60000", "-Y 8191 +X 16384", "-Y 2 +X 60000000", "-Y 0 +X 16", "-Y 2 +X 0", "+Y 2 +X 16" })
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			Assert.Throws<InvalidDataException>(() => Image.FromEncoded(Hdr(16, 2, false, TwoRows, size)));
			Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);
		}

		var random = new Random(1);
		var (loaded, refused, longest) = (0, 0, TimeSpan.Zero);
		byte[][] files = [Hdr(16, 4, false, (x, y) => [(byte)(x * 9), (byte)y, 7, 130]), Hdr(16, 4, true, (x, y) => [(byte)(x / 5), (byte)x, 7, 130])];
		for (var i = 0; i < 10_000; i++)
		{
			var bytes = files[i % 2].ToArray();
			for (var damage = random.Next(4); damage >= 0; damage--)
				bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
			if (random.Next(4) == 0)
				bytes = bytes[..random.Next(bytes.Length)];
			var began = Stopwatch.GetTimestamp();
			try
			{
				var image = Image.FromEncoded(bytes);
				Assert.Equal(image.Width * image.Height * (image.Format == ImageFormat.Rgba16Float ? 8 : 4), image.Data!.Length);
				loaded++;
			}
			catch (InvalidDataException)
			{
				refused++;
			}
			var took = Stopwatch.GetElapsedTime(began);
			longest = took > longest ? took : longest;
		}
		Assert.True(longest < TimeSpan.FromSeconds(1), $"{longest}");
		Assert.True(loaded > 1000 && refused > 1000, $"{loaded} loaded, {refused} refused");
	});

	[Fact]
	public void CutJpegEnds() => DamagedPictures.InTime(() =>
	{
		var jpeg = DamagedPictures.Jpeg;
		Assert.Equal((8, 8), (Image.FromEncoded(jpeg).Width, Image.FromEncoded(jpeg).Height));
		var frame = jpeg.AsSpan().IndexOf((ReadOnlySpan<byte>)[0xFF, 0xC0]);
		for (var length = 0; length < frame + 12; length++)
			Assert.Throws<InvalidDataException>(() => Image.FromEncoded(jpeg[..length]));
		// What is cut later shows what there is.
		Assert.Equal(8, Image.FromEncoded(jpeg[..^3]).Width);
	});

	[Fact]
	public void JpegWithAWrongSegmentLengthEnds() => DamagedPictures.InTime(() =>
	{
		for (var high = 1; high < 256; high++)
		{
			var jpeg = DamagedPictures.Jpeg;
			jpeg[4] = (byte)high;
			Assert.Throws<InvalidDataException>(() => Image.FromEncoded(jpeg));
		}
	});

	[Theory]
	[InlineData("IDAT", 500_000_000)]
	[InlineData("IDAT", 200)]
	[InlineData("tEXt", uint.MaxValue - 11)] // back to its own start, for a decoder that takes it as -12
	public void PngChunkLongerThanTheFileThrows(string chunk, uint length) => DamagedPictures.InTime(() =>
	{
		// Red, 1x1.
		var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");
		png = [.. png[..33], 0, 0, 0, 0, .. "tEXt"u8, 0, 0, 0, 0, .. png[33..]];
		byte[] red = [255, 0, 0, 255];
		Assert.Equal(red, Image.FromEncoded(png).Data);
		Assert.Equal(red, Image.FromEncoded([.. png, .. "what follows is not read"u8]).Data);

		var before = GC.GetAllocatedBytesForCurrentThread();
		Assert.Throws<InvalidDataException>(() => Image.FromEncoded(DamagedPictures.WithLength(png, chunk, length)));
		Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_000_000);
	});

	[Theory]
	[InlineData(0, 0)]
	[InlineData(0, 1)]
	[InlineData(1, 0)]
	public void ImageOfNoSizeThrows(int width, int height)
	{
		// Which the decoder accepts.
		var bmp = Bmp(width, height);

		Assert.Throws<InvalidDataException>(() => Image.FromEncoded(bmp));
		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, bmp);
			Assert.Contains(path, Assert.Throws<InvalidDataException>(() => Image.FromFile(path)).Message);
		}
		finally
		{
			File.Delete(path);
		}
	}

	// Reading past the end throws, also where a decoder only tries: these files have the least to try on.
	[Theory]
	[InlineData("tga")]
	[InlineData("bmp")]
	public void SmallestFilesAreRead(string kind)
	{
		byte[] pixel = [30, 20, 10]; // blue first
		byte[] file = kind == "tga" ? [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 24, 0, .. pixel] : [.. Bmp(1, 1)[..54], .. pixel, 0];
		Assert.Equal((1, 1), Image.SizeOf(file));
		Assert.Equal([10, 20, 30, 255], Image.FromEncoded(file).Data);
	}

	[Fact]
	public void BmpWithRowsFromTheTopHasASize()
	{
		Assert.Equal((2, 3), Image.SizeOf(Bmp(2, -3)));
		Assert.Equal(3, Image.FromEncoded(Bmp(2, -3)).Height);
	}

	/// <summary>A 24-bit BMP with next to no pixels.</summary>
	private static byte[] Bmp(int width, int height)
	{
		var bmp = new MemoryStream();
		var w = new BinaryWriter(bmp);
		w.Write("BM"u8);
		foreach (var field in new[] { 58, 0, 54, 40, width, height })
			w.Write(field);
		w.Write((short)1);
		w.Write((short)24);
		w.Write(new byte[28]);
		return bmp.ToArray();
	}

	[Fact]
	public void RenderTargetHasNoPixels()
	{
		var image = Image.NewRenderTarget(8, 4);
		Assert.Equal((8, 4), (image.Width, image.Height));
		Assert.Null(image.Data);
		Assert.True(image.IsRenderTarget);
		Assert.Throws<ArgumentOutOfRangeException>(() => Image.NewRenderTarget(8, 0));
	}

	[Fact]
	public void SamplingDefaults()
	{
		foreach (var image in new[] { Image.FromPixels(1, 1, new byte[4]), Image.NewRenderTarget(1, 1) })
			Assert.Equal((false, ImageAddressMode.ClampToEdge, (ImageAddressMode?)null), (image.Mipmaps, image.AddressMode, image.AddressModeV));
		// Existing numbers stay.
		Assert.Equal([ImageAddressMode.ClampToEdge, ImageAddressMode.Repeat, ImageAddressMode.MirrorRepeat], Enum.GetValues<ImageAddressMode>());
	}

	[Fact]
	public void GridCountsPadding()
	{
		var layout = TextureAtlasLayout.FromGrid(new(16, 16), 3, 2, padding: new(2, 2));
		Assert.Equal(6, layout.Textures.Count);
		Assert.Equal(new Vector2(18, 18), layout.Textures[4].Min);
		Assert.Equal(new Vector2(16, 16), layout.Textures[4].Size);

		var shifted = TextureAtlasLayout.FromGrid(new(16, 16), 1, 1, offset: new(3, 5));
		Assert.Equal(new Vector2(3, 5), shifted.Textures[0].Min);
		Assert.Equal(new Vector2(19, 21), shifted.Textures[0].Max);
	}
}
