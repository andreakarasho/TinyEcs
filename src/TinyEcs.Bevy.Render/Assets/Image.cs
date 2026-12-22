using System.Buffers.Binary;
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
public sealed class Image
{
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>Pixels, rows from the top; null for a render target.</summary>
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
	/// than it is, and a smooth one stays sharp on a floor seen at a flat angle. They take a third more memory. Sprites and the UI do not use them. Render targets have none: that is reported.
	/// </summary>
	public bool Mipmaps;
	/// <summary>Whether cameras can draw into it.</summary>
	public bool IsRenderTarget;

	/// <summary>Decodes a PNG, JPEG, BMP or TGA file.</summary>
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

	/// <summary>Decodes the bytes of a PNG, JPEG, BMP or TGA file.</summary>
	/// <exception cref="InvalidDataException">The bytes are not an image that can be decoded.</exception>
	public static Image FromEncoded(byte[] bytes)
	{
		SizeOf(bytes);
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

	/// <summary>Throws at its end, where the decoder reads zeros: it looks for the header of a cut JPEG without end.</summary>
	private sealed class EndingStream(ArraySegment<byte> bytes) : MemoryStream(bytes.Array!, bytes.Offset, bytes.Count)
	{
		public override int ReadByte() => base.ReadByte() is >= 0 and var value ? value : throw new EndOfStreamException("it ends within its header.");
	}

	/// <summary>An image over <paramref name="data"/>, which is not copied.</summary>
	/// <exception cref="ArgumentException">The length of the data does not fit the size and format.</exception>
	public static Image FromPixels(int width, int height, byte[] data, ImageFormat format = ImageFormat.Rgba8UnormSrgb)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
		var expected = (long)width * height * (format == ImageFormat.R8Unorm ? 1 : 4);
		if (data.Length != expected)
			throw new ArgumentException($"A {width}x{height} {format} image takes {expected} bytes, not {data.Length}.", nameof(data));
		return new() { Width = width, Height = height, Data = data, Format = format };
	}

	/// <summary>An empty image for a camera to draw into.</summary>
	public static Image NewRenderTarget(int width, int height)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
		return new() { Width = width, Height = height, IsRenderTarget = true };
	}
}
