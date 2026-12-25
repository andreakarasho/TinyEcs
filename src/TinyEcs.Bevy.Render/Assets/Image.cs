using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using StbImageSharp;

namespace TinyEcs.Bevy.Render;

/// <summary>Pixel format of an <see cref="Image"/>.</summary>
public enum ImageFormat
{
	/// <summary>Four bytes per pixel, colour in sRGB.</summary>
	Rgba8UnormSrgb,
	/// <summary>Four bytes per pixel, linear.</summary>
	Rgba8Unorm,
	/// <summary>One byte per pixel.</summary>
	R8Unorm,
	/// <summary>Four half floats per pixel, 8 bytes, linear: for light above white. Not for a render target.</summary>
	Rgba16Float,
}

/// <summary>How an image is sampled between pixels.</summary>
public enum ImageFilter
{
	/// <summary>Smooth.</summary>
	Linear,
	/// <summary>Blocky.</summary>
	Nearest,
}

/// <summary>What sampling outside an image reads.</summary>
public enum ImageAddressMode
{
	/// <summary>The edge pixel.</summary>
	ClampToEdge,
	/// <summary>The image again.</summary>
	Repeat,
	/// <summary>The image again, every other time mirrored.</summary>
	MirrorRepeat,
}

/// <summary>An image asset: pixels, and how to sample them.</summary>
public sealed partial class Image
{
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>Pixels, rows from the top; null for a render target. Of a cube the pixels of its six faces, one after the other.</summary>
	public byte[]? Data;
	/// <summary>Pixel format.</summary>
	public ImageFormat Format;
	/// <summary>Sampling filter.</summary>
	public ImageFilter Filter;
	/// <summary>Sampling outside the image, along both axes unless <see cref="AddressModeV"/> is set.</summary>
	public ImageAddressMode AddressMode;
	/// <summary>Sampling above and below the image; null for the same as <see cref="AddressMode"/>.</summary>
	public ImageAddressMode? AddressModeV;
	/// <summary>
	/// Whether smaller copies are made of it on the GPU, so that it does not shimmer on a mesh that shows it much smaller
	/// than it is, and a smooth one stays sharp on a floor seen at a flat angle. They take a third more memory. Sprites and the UI do not use them. Render targets have none: that is reported. A cube has them always.
	/// </summary>
	public bool Mipmaps;
	/// <summary>Whether cameras can draw into it.</summary>
	public bool IsRenderTarget;
	/// <summary>
	/// Whether it is a cube, what is seen in every direction from one place: six square faces of <see cref="Width"/> by <see cref="Height"/> pixels, +X, -X, +Y, -Y, +Z and -Z,
	/// that lie as <see cref="ViewKind.CubeArray"/> says. Its z is that of the world negated. Infinite light in <see cref="ImageFormat.Rgba16Float"/> counts as
	/// 65504, and what is no number as none. It is no picture: what shows pictures reports it, and is not drawn.
	/// </summary>
	public bool IsCube;
	/// <summary>
	/// How many pictures of <see cref="Width"/> by <see cref="Height"/> it has, one after the other in <see cref="Data"/>: a tileset, as <see cref="GridToArray"/> makes it. Null for a picture, which is
	/// no array of one. What shows pictures reports an array, and is not drawn.
	/// </summary>
	public int? ArrayLayers;

	/// <summary>Decodes a PNG, JPEG, BMP, TGA or Radiance HDR file, as <see cref="FromEncoded"/>.</summary>
	/// <exception cref="InvalidDataException">The file is not an image that can be decoded.</exception>
	public static Image FromFile(string path)
	{
		var bytes = File.ReadAllBytes(path);
		try
		{
			return FromEncoded(bytes);
		}
		catch (InvalidDataException e)
		{
			throw new InvalidDataException($"{path}: {e.Message}", e);
		}
	}

	/// <summary>
	/// Decodes the bytes of a PNG, JPEG, BMP or TGA file, or those of a Radiance HDR file (.hdr) into <see cref="ImageFormat.Rgba16Float"/>. In that, values are cut off at 65504, the largest
	/// that fits. It has to be at least 8 pixels wide, and to have less than 134,217,728 of them.
	/// </summary>
	/// <exception cref="InvalidDataException">The bytes are not an image that can be decoded.</exception>
	public static Image FromEncoded(byte[] bytes)
	{
		var (width, height) = SizeOf(bytes);
		if (IsHdr(bytes))
			return FromHdr(bytes, width, height);
		ImageResult? result;
		try
		{
			result = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			throw new InvalidDataException($"Could not decode the image: {e.Message}", e);
		}

		// The decoder accepts a BMP of no width or height.
		if (result is null || result.Width <= 0 || result.Height <= 0)
			throw new InvalidDataException("Could not decode the image: unknown format or no pixels.");
		return FromPixels(result.Width, result.Height, result.Data);
	}

	private static bool IsHdr(ReadOnlySpan<byte> bytes) => bytes.StartsWith("#?RADIANCE"u8) || bytes.StartsWith("#?RGBE"u8);

	private static Image FromHdr(byte[] bytes, int width, int height)
	{
		if (width < 8)
			throw new InvalidDataException($"Could not decode the image: an HDR file has to be at least 8 pixels wide, not {width}.");
		if (height <= 0)
			throw new InvalidDataException("Could not decode the image: it has no pixels.");
		// The decoder allocates what the header states. A row takes 4 bytes, and 2 for each 127 pixels of a channel; one that is too wide for that is not compressed.
		if (bytes.Length < height * (width < 32768 ? 4 + (width + 126L) / 127 * 8 : width * 4L))
			throw new InvalidDataException($"Could not decode the image: the file is too short for {width}x{height} pixels.");
		float[] light;
		try
		{
			light = ImageResultFloat.FromStream(new EndingStream(bytes), ColorComponents.RedGreenBlueAlpha).Data;
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			throw new InvalidDataException($"Could not decode the image: {e.Message}", e);
		}

		var data = new byte[light.Length * 2];
		var halves = MemoryMarshal.Cast<byte, Half>(data.AsSpan());
		for (var i = 0; i < light.Length; i++)
			halves[i] = (Half)MathF.Min(light[i], MostLight);
		return FromPixels(width, height, data, ImageFormat.Rgba16Float);
	}

	/// <summary>
	/// The size that the header of an encoded file states, before anything is decoded. What throws here would keep the decoder busy
	/// without end, or have it take memory that the file does not need.
	/// </summary>
	/// <exception cref="InvalidDataException">The bytes are not an image that can be decoded.</exception>
	internal static (int Width, int Height) SizeOf(ArraySegment<byte> bytes)
	{
		CheckPngLengths(bytes);
		try
		{
			if (ImageInfo.FromStream(new EndingStream(bytes)) is { } info)
				return (info.Width, Math.Abs(info.Height)); // negative in a BMP whose rows go from the top
		}
		catch (Exception e) when (e is not OutOfMemoryException)
		{
			throw new InvalidDataException($"Could not decode the image: {e.Message}", e);
		}
		throw new InvalidDataException("Could not decode the image: unknown format or no pixels.");
	}

	/// <summary>The decoder allocates what a chunk states before it reads it, and takes a length above 2 GB as a step back.</summary>
	private static void CheckPngLengths(ReadOnlySpan<byte> bytes)
	{
		if (!bytes.StartsWith((ReadOnlySpan<byte>)[0x89, .. "PNG\r\n\x1a\n"u8]))
			return;
		bytes = bytes[8..];
		// Each chunk: its length, its type, its data, a checksum. After the last one anything may follow.
		while (bytes.Length >= 8 && !bytes[4..].StartsWith("IEND"u8))
		{
			var length = BinaryPrimitives.ReadUInt32BigEndian(bytes);
			if (length > bytes.Length - 8)
				throw new InvalidDataException("Could not decode the image: a PNG chunk is longer than the file.");
			bytes = bytes[Math.Min(8 + (int)length + 4, bytes.Length)..];
		}
	}

	/// <summary>Throws at its end, where the decoder reads zeros, or what it read before: it looks for the header of a cut JPEG without end, and fills up a cut HDR file.</summary>
	private sealed class EndingStream(ArraySegment<byte> bytes) : MemoryStream(bytes.Array!, bytes.Offset, bytes.Count)
	{
		public override int ReadByte() => base.ReadByte() is >= 0 and var value ? value : throw new EndOfStreamException("it ends too early.");

		public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, count) is var read && read == count ? read : throw new EndOfStreamException("it ends too early.");
	}

	/// <summary>An image over <paramref name="data"/>, which is not copied.</summary>
	/// <exception cref="ArgumentException">The length of the data does not fit the size and format.</exception>
	public static Image FromPixels(int width, int height, byte[] data, ImageFormat format = ImageFormat.Rgba8UnormSrgb)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
		var expected = (long)width * height * BytesPerPixel(format);
		if (data.Length != expected)
			throw new ArgumentException($"A {width}x{height} {format} image takes {expected} bytes, not {data.Length}.", nameof(data));
		return new() { Width = width, Height = height, Data = data, Format = format };
	}

	/// <summary>
	/// The tiles of a picture as an array with one of them in each layer, for a <see cref="TilemapChunk"/>: numbered from the top left, row by row. In a picture, a tile that is scaled
	/// would show a little of its neighbours. It has the format, the filter and the <see cref="Mipmaps"/> of the picture.
	/// </summary>
	/// <param name="tileWidth">In pixels. What is left at the right edge when they do not fill the picture belongs to no tile.</param>
	/// <param name="tileHeight">The same, for the lower edge.</param>
	/// <exception cref="InvalidOperationException">It is a cube, an array or a render target, or its <see cref="Data"/> does not fit its size.</exception>
	/// <exception cref="ArgumentOutOfRangeException">A side of a tile is below 1, or larger than the picture.</exception>
	public Image GridToArray(int tileWidth, int tileHeight)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileWidth);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tileHeight);
		if (IsCube || IsRenderTarget || ArrayLayers is not null || Data?.Length != (long)Width * Height * BytesPerPixel(Format))
			throw new InvalidOperationException("Only a picture with all of its pixels has tiles, not a cube, an array or a render target.");
		ArgumentOutOfRangeException.ThrowIfGreaterThan(tileWidth, Width);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(tileHeight, Height);
		var (columns, rows) = (Width / tileWidth, Height / tileHeight);
		var (row, stride) = (tileWidth * BytesPerPixel(Format), Width * BytesPerPixel(Format));
		var data = new byte[(long)columns * rows * tileHeight * row];
		for (var i = 0; i < columns * rows * tileHeight; i++)
		{
			var (tile, y) = (i / tileHeight, i % tileHeight);
			Data.AsSpan((tile / columns * tileHeight + y) * stride + tile % columns * row, row).CopyTo(data.AsSpan(i * row));
		}
		return new() { Width = tileWidth, Height = tileHeight, Data = data, Format = Format, Filter = Filter, Mipmaps = Mipmaps, ArrayLayers = columns * rows };
	}

	// Written to the texture, in order, at the next upload. The arrays are from the pool, and may be longer.
	internal readonly List<(RectInt Region, byte[] Pixels)> Writes = [];

	/// <summary>
	/// Writes pixels over a part of the image. When its <see cref="Data"/> is null, only that part goes to the GPU, which alone keeps it: for an atlas that is filled
	/// bit by bit. Such an image starts out as zeros, and loses what was written when its size, <see cref="Format"/> or <see cref="Mipmaps"/> change. Else it goes into
	/// <see cref="Data"/>, and all of that is uploaded again. Call it on what <see cref="Assets{T}.GetMut"/> gives.
	/// </summary>
	/// <param name="region">A part of the image. Nothing is written when it is empty.</param>
	/// <param name="pixels">Its rows from the top, without gaps. They are copied.</param>
	/// <exception cref="ArgumentException">The region sticks out of the image, or the pixels do not fit its size and the format.</exception>
	/// <exception cref="InvalidOperationException">It is a render target, a cube or an array.</exception>
	public void Write(RectInt region, ReadOnlySpan<byte> pixels)
	{
		if (IsRenderTarget || IsCube || ArrayLayers is not null)
			throw new InvalidOperationException("Only a picture can be written to, not a render target, a cube or an array.");
		if (region.IsEmpty)
			return;
		if (!Holds(region))
			throw new ArgumentException($"{region} sticks out of a {Width}x{Height} image.", nameof(region));
		var row = region.Width * BytesPerPixel(Format);
		if (pixels.Length != (long)row * region.Height)
			throw new ArgumentException($"{region.Width}x{region.Height} pixels of {Format} take {(long)row * region.Height} bytes, not {pixels.Length}.", nameof(pixels));

		if (Data is { } data)
		{
			var stride = Width * BytesPerPixel(Format);
			for (var y = 0; y < region.Height; y++)
				pixels.Slice(y * row, row).CopyTo(data.AsSpan((region.Min.Y + y) * stride + region.Min.X * BytesPerPixel(Format)));
			return;
		}

		// Nothing is left of the earlier ones: they would pile up while no frame is drawn.
		if (region.Width == Width && region.Height == Height)
			DropWrites();
		var copy = ArrayPool<byte>.Shared.Rent(pixels.Length);
		pixels.CopyTo(copy);
		Writes.Add((region, copy));
	}

	internal bool Holds(RectInt region) => region.Min.X >= 0 && region.Min.Y >= 0 && region.Max.X <= Width && region.Max.Y <= Height;

	internal void DropWrites()
	{
		foreach (var (_, pixels) in Writes)
			ArrayPool<byte>.Shared.Return(pixels);
		Writes.Clear();
	}

	internal static int BytesPerPixel(ImageFormat format) => format switch
	{
		ImageFormat.R8Unorm => 1,
		ImageFormat.Rgba16Float => 8,
		_ => 4,
	};

	/// <summary>An empty image for a camera to draw into.</summary>
	public static Image NewRenderTarget(int width, int height)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
		return new() { Width = width, Height = height, IsRenderTarget = true };
	}
}
