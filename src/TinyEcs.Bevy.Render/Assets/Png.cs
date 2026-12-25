using System.Buffers.Binary;
using System.IO.Compression;

namespace TinyEcs.Bevy.Render;

public sealed partial class Image
{
	/// <summary>Writes a picture as a PNG file, with its alpha and its bytes as they are: <see cref="FromFile"/> gives the same ones. A file of that name is replaced.</summary>
	/// <exception cref="InvalidOperationException">It is no picture of four bytes for each pixel, or has no <see cref="Data"/>, as a render target: <see cref="Screenshot"/> gives an image that has.</exception>
	public void SavePng(string path)
	{
		if (IsCube || ArrayLayers is not null || Width <= 0 || Height <= 0 || Data?.Length != (long)Width * Height * 4 || Format is not (ImageFormat.Rgba8UnormSrgb or ImageFormat.Rgba8Unorm))
			throw new InvalidOperationException("Only a picture with four bytes for each pixel, and with all of them in its Data, can be written as PNG.");
		Png.Write(path, Data, Width);
	}
}

/// <summary>Writes RGBA8 pixels as a PNG file.</summary>
internal static class Png
{
	// Of each byte, for the CRC.
	private static readonly uint[] s_sums = Sums();

	public static void Write(string path, byte[] rgba, int width)
	{
		var row = width * 4;
		using var file = File.Create(path);
		file.Write([0x89, .. "PNG\r\n\x1a\n"u8]);

		Span<byte> header = stackalloc byte[13];
		BinaryPrimitives.WriteInt32BigEndian(header, width);
		BinaryPrimitives.WriteInt32BigEndian(header[4..], rgba.Length / row);
		(header[8], header[9]) = (8, 6); // bits per channel, RGBA
		Chunk(file, "IHDR"u8, header);

		using var packed = new MemoryStream();
		using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
		{
			for (var i = 0; i < rgba.Length; i += row)
			{
				zlib.WriteByte(0); // the row is not filtered
				zlib.Write(rgba, i, row);
			}
		}
		Chunk(file, "IDAT"u8, packed.ToArray());
		Chunk(file, "IEND"u8, []);
	}

	private static void Chunk(Stream file, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
	{
		Span<byte> number = stackalloc byte[4];
		BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
		file.Write(number);
		file.Write(type);
		file.Write(data);
		BinaryPrimitives.WriteUInt32BigEndian(number, ~Crc(Crc(uint.MaxValue, type), data));
		file.Write(number);
	}

	internal static uint Crc(uint crc, ReadOnlySpan<byte> data)
	{
		foreach (var b in data)
			crc = crc >> 8 ^ s_sums[(byte)(crc ^ b)];
		return crc;
	}

	private static uint[] Sums()
	{
		var sums = new uint[256];
		for (var i = 0u; i < 256; i++)
		{
			var sum = i;
			for (var bit = 0; bit < 8; bit++)
				sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
			sums[i] = sum;
		}
		return sums;
	}
}
