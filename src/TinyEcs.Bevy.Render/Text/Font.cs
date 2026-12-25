using System.Buffers.Binary;
using static StbTrueTypeSharp.StbTrueType;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// A TrueType or OpenType face, for <see cref="Text2d"/> and the UI. A size is always the height in pixels
/// from the face's ascender to its descender (what Raylib and stb_truetype call the pixel height, not the em).
/// </summary>
public sealed unsafe class Font
{
	private readonly stbtt_fontinfo _info;
	private readonly int _ascent, _descent, _capHeight, _inkBottom;
	private readonly bool _isHeavy;
	private readonly (short Top, short Thickness) _underline, _strikethrough;

	private Font(stbtt_fontinfo info, float lineGap, bool isHeavy)
	{
		(_info, LineGap, _isHeavy) = (info, lineGap, isHeavy);
		int ascent, descent, gap, bottom, top;
		stbtt_GetFontVMetrics(info, &ascent, &descent, &gap);
		(_ascent, _descent) = (ascent, descent);
		_capHeight = stbtt_GetGlyphBox(info, Glyph('H'), null, null, null, &top) != 0 ? top : ascent;
		_inkBottom = stbtt_GetGlyphBox(info, Glyph('g'), null, &bottom, null, null) != 0 ? bottom : descent;
		// Some fonts lack the tables, or leave them empty.
		var height = ascent - descent;
		_underline = Line("post"u8, 8, 10, new(-height / 12, height / 20));
		_strikethrough = Line("OS/2"u8, 28, 26, new(_capHeight / 2, height / 20));
	}

	// Where the top of a line is above the baseline, and how thick it is.
	private (short Top, short Thickness) Line(ReadOnlySpan<byte> table, int top, int thickness, (int Top, int Thickness) otherwise)
	{
		var data = new ReadOnlySpan<byte>(_info.data, 12);
		var count = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
		for (var i = 0; i < count; i++)
		{
			var entry = new ReadOnlySpan<byte>(_info.data + 12 + i * 16, 16);
			if (!entry[..4].SequenceEqual(table) || BinaryPrimitives.ReadUInt32BigEndian(entry[12..]) < 30)
				continue;
			var own = new ReadOnlySpan<byte>(_info.data + BinaryPrimitives.ReadUInt32BigEndian(entry[8..]), 30);
			if (BinaryPrimitives.ReadInt16BigEndian(own[thickness..]) is > 0 and var thick)
				return (BinaryPrimitives.ReadInt16BigEndian(own[top..]), thick);
		}
		return ((short)otherwise.Top, (short)otherwise.Thickness);
	}

	/// <summary>Loads a TTF or OTF file, as <see cref="FromBytes"/> does.</summary>
	public static Font FromFile(string path, float lineGap = 0) => FromBytes(File.ReadAllBytes(path), lineGap);

	/// <summary>
	/// Makes a font of the bytes of a TTF or OTF file, which are copied. Take them from a source you trust: the glyphs
	/// inside are read without a check, so a damaged or malicious file can end the process.
	/// </summary>
	/// <param name="lineGap">Pixels added under every line, at any size. The gap the file asks for is not used.</param>
	/// <exception cref="InvalidDataException">The bytes are no font, are cut short, have no table for Unicode, as some symbol fonts, or its lines have no height.</exception>
	public static Font FromBytes(byte[] data, float lineGap = 0)
	{
		Font font;
		try
		{
			if (!TablesFit(data) || CreateFont(data, 0) is not { } info)
				throw new InvalidDataException("Not a TrueType or OpenType font.");
			font = new Font(info, lineGap, false);
		}
		catch (Exception e) when (e is not InvalidDataException)
		{
			throw new InvalidDataException($"The font cannot be used: {e.Message}", e);
		}
		// A size is divided by their distance.
		if (font._ascent <= font._descent)
			throw new InvalidDataException("The font's ascender is not above its descender.");
		return font;
	}

	/// <summary>The same face with thicker strokes, for a family that has no bold one. Text stays as wide.</summary>
	public Font Heavier() => new(_info, LineGap, true);

	// stb_truetype reads through pointers and checks no length.
	private static bool TablesFit(ReadOnlySpan<byte> data)
	{
		if (data.Length < 12)
			return false;
		var tables = data[12..];
		var count = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
		if (count == 0 || tables.Length < count * 16)
			return false;
		for (var i = 0; i < count; i++)
		{
			var entry = tables.Slice(i * 16, 16);
			if ((ulong)BinaryPrimitives.ReadUInt32BigEndian(entry[8..]) + BinaryPrimitives.ReadUInt32BigEndian(entry[12..]) > (ulong)data.Length)
				return false;
		}
		return true;
	}

	/// <summary>Distance between the baselines of two lines at this size.</summary>
	public float LineHeight(float px) => px + LineGap;

	/// <summary>What is added under every line.</summary>
	public float LineGap { get; }

	/// <summary>Distance from a line's top to its baseline.</summary>
	public float Ascent(float px) => _ascent * Scale(px);

	/// <summary>Height of a capital letter above the baseline.</summary>
	internal float CapHeight(float px) => _capHeight * Scale(px);

	/// <summary>How far the ink of a letter with a descender goes below the baseline.</summary>
	internal float InkDescent(float px) => -_inkBottom * Scale(px);

	/// <summary>A line under the letters: where its top is below the baseline, and how thick it is.</summary>
	internal (float Top, float Thickness) Underline(float px) => (-_underline.Top * Scale(px), _underline.Thickness * Scale(px));

	/// <summary>A line through the letters, whose top is above the baseline: less than 0.</summary>
	internal (float Top, float Thickness) Strikethrough(float px) => (-_strikethrough.Top * Scale(px), _strikethrough.Thickness * Scale(px));

	private float Scale(float px) => px / (_ascent - _descent);

	/// <summary>The glyph of a character; 0, the missing glyph, when the font lacks it.</summary>
	public int Glyph(int codepoint) => stbtt_FindGlyphIndex(_info, codepoint);

	/// <summary>How far the pen goes from a glyph to the next.</summary>
	public float Advance(int glyph, float px)
	{
		int advance, bearing;
		stbtt_GetGlyphHMetrics(_info, glyph, &advance, &bearing);
		return advance * Scale(px);
	}

	/// <summary>What is added to the advance of a glyph before another.</summary>
	public float Kerning(int left, int right, float px) => stbtt_GetGlyphKernAdvance(_info, left, right) * Scale(px);

	/// <summary>
	/// Coverage of a glyph; false when it has no ink. The missing glyph always has some. The coverage is null when a side
	/// is over <paramref name="largest"/>: the size of a malformed glyph can be more than there is memory for, and its
	/// area more than an int counts.
	/// </summary>
	public bool Rasterize(int glyph, float px, out GlyphBitmap bitmap, int largest = 4096)
	{
		var scale = Scale(px);
		int x0, y0, x1, y1;
		stbtt_GetGlyphBitmapBox(_info, glyph, scale, scale, &x0, &y0, &x1, &y1);
		bitmap = new GlyphBitmap { Width = x1 - x0, Height = y1 - y0, Left = x0, Top = y0 };
		if (bitmap.Width <= 0 || bitmap.Height <= 0)
		{
			if (glyph != 0)
				return false;
			bitmap = MissingBox(px, largest);
			return true;
		}
		var thicker = _isHeavy ? Math.Max(1, (int)MathF.Round(px / 24)) : 0;
		if (Math.Max(bitmap.Width + thicker, bitmap.Height) > largest)
			return true;
		bitmap.Coverage = new byte[bitmap.Width * bitmap.Height];
		fixed (byte* coverage = bitmap.Coverage)
			stbtt_MakeGlyphBitmap(_info, coverage, bitmap.Width, bitmap.Height, bitmap.Width, scale, scale, glyph);
		if (thicker > 0)
			bitmap = Thicken(bitmap, thicker);
		return true;
	}

	// As if it were drawn again at each pixel further right.
	private static GlyphBitmap Thicken(in GlyphBitmap thin, int by)
	{
		var bitmap = thin with { Width = thin.Width + by, Coverage = new byte[(thin.Width + by) * thin.Height] };
		for (var y = 0; y < bitmap.Height; y++)
			for (var x = 0; x < bitmap.Width; x++)
			{
				var clear = 1f;
				for (var from = Math.Max(0, x - by); from <= Math.Min(x, thin.Width - 1); from++)
					clear *= 1 - thin.Coverage[y * thin.Width + from] / 255f;
				bitmap.Coverage[y * bitmap.Width + x] = (byte)MathF.Round((1 - clear) * 255);
			}
		return bitmap;
	}

	private GlyphBitmap MissingBox(float px, int largest)
	{
		var line = Math.Max(1, (int)(px / 20));
		var box = new GlyphBitmap
		{
			Width = Math.Max(1, (int)Advance(0, px)),
			Height = Math.Max(1, (int)CapHeight(px)),
		};
		box.Top = -box.Height;
		if (Math.Max(box.Width, box.Height) > largest)
			return box;
		box.Coverage = new byte[box.Width * box.Height];
		for (var y = 0; y < box.Height; y++)
			for (var x = 0; x < box.Width; x++)
				if (x < line || y < line || x >= box.Width - line || y >= box.Height - line)
					box.Coverage[y * box.Width + x] = 255;
		return box;
	}
}

/// <summary>8-bit coverage of a glyph, row by row from the top. <see cref="Left"/> and <see cref="Top"/> go from the
/// pen, on the baseline, to the first pixel; Y down, so <see cref="Top"/> is negative above the baseline.</summary>
public struct GlyphBitmap
{
	/// <summary>0 is outside the glyph, 255 inside.</summary>
	public byte[] Coverage;
	/// <summary>In pixels.</summary>
	public int Width, Height, Left, Top;
}
