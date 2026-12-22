using System.Buffers.Binary;
using System.IO.Compression;

namespace TinyEcsRender;

/// <summary>Writes RGBA8 pixels as a PNG file.</summary>
static class Png
{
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

	/// <summary>False when <paramref name="write"/> cannot write the screenshot, which is printed.</summary>
	public static bool TryWrite(string path, Action write)
	{
		try
		{
			write();
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Console.Error.WriteLine($"Cannot write the screenshot '{path}': {e.Message}");
			return false;
		}
	}

	/// <summary>Throws when the file could not be written. What it holds stays, and a new one is not left behind.</summary>
	public static void CheckWritable(string path)
	{
		var exists = File.Exists(path);
		File.OpenHandle(path, exists ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.None,
			exists ? FileOptions.None : FileOptions.DeleteOnClose).Dispose();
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

	private static uint Crc(uint crc, ReadOnlySpan<byte> data)
	{
		foreach (var b in data)
		{
			crc ^= b;
			for (var bit = 0; bit < 8; bit++)
				crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1;
		}
		return crc;
	}
}
