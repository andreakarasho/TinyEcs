using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class ImageTests
{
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
		Assert.Throws<ArgumentOutOfRangeException>(() => Image.FromPixels(0, 2, []));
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

	[Theory]
	[InlineData(0, 0)]
	[InlineData(0, 1)]
	[InlineData(1, 0)]
	public void ImageOfNoSizeThrows(int width, int height)
	{
		// A 24-bit BMP header with no pixels, which the decoder accepts.
		var bmp = new MemoryStream();
		var w = new BinaryWriter(bmp);
		w.Write("BM"u8);
		foreach (var field in new[] { 58, 0, 54, 40, width, height })
			w.Write(field);
		w.Write((short)1);
		w.Write((short)24);
		w.Write(new byte[28]);

		Assert.Throws<InvalidDataException>(() => Image.FromEncoded(bmp.ToArray()));
		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, bmp.ToArray());
			Assert.Contains(path, Assert.Throws<InvalidDataException>(() => Image.FromFile(path)).Message);
		}
		finally
		{
			File.Delete(path);
		}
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
