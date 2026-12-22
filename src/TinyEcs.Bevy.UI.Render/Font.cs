using System.Buffers.Binary;
using static StbTrueTypeSharp.StbTrueType;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// A TrueType or OpenType face. Register it in <see cref="UiFontRegistry"/>. A size is always the height in pixels
/// from the face's ascender to its descender (what Raylib and stb_truetype call the pixel height, not the em).
/// </summary>
public sealed unsafe class Font
{
	private readonly stbtt_fontinfo _info;
	private readonly int _ascent, _descent, _capHeight, _inkBottom;

	private Font(stbtt_fontinfo info)
	{
		_info = info;
		int ascent, descent, lineGap, bottom, top;
		stbtt_GetFontVMetrics(info, &ascent, &descent, &lineGap);
		(_ascent, _descent) = (ascent, descent);
		_capHeight = stbtt_GetGlyphBox(info, Glyph('H'), null, null, null, &top) != 0 ? top : ascent;
		_inkBottom = stbtt_GetGlyphBox(info, Glyph('g'), null, &bottom, null, null) != 0 ? bottom : descent;
	}

	/// <summary>Loads a TTF or OTF file, as <see cref="FromBytes"/> does.</summary>
	public static Font FromFile(string path) => FromBytes(File.ReadAllBytes(path));

	/// <summary>
	/// Makes a font of the bytes of a TTF or OTF file, which are copied. Take them from a source you trust: the glyphs
	/// inside are read without a check, so a damaged or malicious file can end the process.
	/// </summary>
	/// <exception cref="InvalidDataException">The bytes are no font, are cut short, have no table for Unicode, as some symbol fonts, or its lines have no height.</exception>
	public static Font FromBytes(byte[] data)
	{
		Font font;
		try
		{
			if (!TablesFit(data) || CreateFont(data, 0) is not { } info)
				throw new InvalidDataException("Not a TrueType or OpenType font.");
			font = new Font(info);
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
	public float LineHeight(float px) => px;

	/// <summary>Distance from a line's top to its baseline.</summary>
	public float Ascent(float px) => _ascent * Scale(px);

	/// <summary>Height of a capital letter above the baseline.</summary>
	internal float CapHeight(float px) => _capHeight * Scale(px);

	/// <summary>How far the ink of a letter with a descender goes below the baseline.</summary>
	internal float InkDescent(float px) => -_inkBottom * Scale(px);

	private float Scale(float px) => px / (_ascent - _descent);

	/// <summary>The glyph of a character; 0, the missing glyph, when the font lacks it.</summary>
	internal int Glyph(int codepoint) => stbtt_FindGlyphIndex(_info, codepoint);

	internal float Advance(int glyph, float px)
	{
		int advance, bearing;
		stbtt_GetGlyphHMetrics(_info, glyph, &advance, &bearing);
		return advance * Scale(px);
	}

	internal float Kerning(int left, int right, float px) => stbtt_GetGlyphKernAdvance(_info, left, right) * Scale(px);

	/// <summary>
	/// Coverage of a glyph; false when it has no ink. The missing glyph always has some. The coverage is null when a side
	/// is over <paramref name="largest"/>: the size of a malformed glyph can be more than there is memory for, and its
	/// area more than an int counts.
	/// </summary>
	internal bool Rasterize(int glyph, float px, out GlyphBitmap bitmap, int largest = 4096)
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
		if (Math.Max(bitmap.Width, bitmap.Height) > largest)
			return true;
		bitmap.Coverage = new byte[bitmap.Width * bitmap.Height];
		fixed (byte* coverage = bitmap.Coverage)
			stbtt_MakeGlyphBitmap(_info, coverage, bitmap.Width, bitmap.Height, bitmap.Width, scale, scale, glyph);
		return true;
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
internal struct GlyphBitmap
{
	public byte[] Coverage;
	public int Width, Height, Left, Top;
}
