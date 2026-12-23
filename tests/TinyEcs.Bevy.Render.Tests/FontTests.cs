using System.Buffers.Binary;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class FontTests
{
	private static readonly string RobotoPath = Path.Combine(AppContext.BaseDirectory, "Content", "fonts", "Roboto-Regular.ttf");
	internal static readonly Font Roboto = Font.FromFile(RobotoPath);

	private static UiFontRegistry Registry()
	{
		var fonts = new UiFontRegistry();
		fonts.Register(0, Roboto);
		return fonts;
	}

	[Fact]
	public void SizeIsTheLineFromAscenderToDescender()
	{
		Assert.Equal(20f, Roboto.LineHeight(20));
		// Roboto: 1900 up, 500 down.
		Assert.Equal(20f * 1900 / 2400, Roboto.Ascent(20), 0.001f);
	}

	[Fact]
	public void LineGapIsAddedToEachLine()
	{
		var fonts = new UiFontRegistry();
		fonts.Register(0, Font.FromFile(RobotoPath, lineGap: 2));
		var measurer = new FontTextMeasurer(fonts);
		Assert.Equal(15f, measurer.LineHeight(0, 13));
		Assert.Equal(30f, measurer.MeasureText("a\nb", 0, 13, 0, 0).Height);
		Assert.Equal(13f, Roboto.LineHeight(13));
	}

	[Fact]
	public void HeavierFontIsAsWideWithThickerStrokes()
	{
		var heavy = Roboto.Heavier();
		foreach (var px in new[] { 13f, 60f })
		{
			var glyph = Roboto.Glyph('l');
			Assert.Equal(Roboto.Advance(glyph, px), heavy.Advance(heavy.Glyph('l'), px));
			Assert.True(Roboto.Rasterize(glyph, px, out var plain));
			Assert.True(heavy.Rasterize(glyph, px, out var thick));
			Assert.Equal((plain.Left, plain.Top, plain.Height), (thick.Left, thick.Top, thick.Height));
			Assert.Equal(plain.Width + (int)MathF.Max(1, MathF.Round(px / 24)), thick.Width);
			Assert.True(Ink(thick) > Ink(plain));
		}

		static int Ink(in GlyphBitmap glyph)
		{
			var sum = 0;
			for (var i = 0; i < glyph.Width * glyph.Height; i++)
				sum += glyph.Coverage[i];
			return sum;
		}
	}

	[Fact]
	public void BytesThatAreNoFontThrow()
	{
		var cut = File.ReadAllBytes(RobotoPath)[..50_000];
		Assert.Throws<InvalidDataException>(() => Font.FromBytes(cut));
		Assert.Throws<InvalidDataException>(() => Font.FromBytes([]));
		Assert.Throws<InvalidDataException>(() => Font.FromBytes(new byte[64]));
	}

	private static Span<byte> Table(byte[] font, ReadOnlySpan<byte> name)
	{
		var entry = 12;
		while (!font.AsSpan(entry, 4).SequenceEqual(name))
			entry += 16;
		return font.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(entry + 8)));
	}

	// As the symbol fonts of Windows: no table maps from Unicode.
	[Fact]
	public void FontWithoutAUnicodeTableThrows()
	{
		var bytes = File.ReadAllBytes(RobotoPath);
		var cmap = Table(bytes, "cmap"u8);
		for (var i = 0; i < BinaryPrimitives.ReadUInt16BigEndian(cmap[2..]); i++)
			BinaryPrimitives.WriteUInt32BigEndian(cmap[(4 + i * 8)..], 3 << 16); // Windows, symbol
		Assert.NotNull(Assert.Throws<InvalidDataException>(() => Font.FromBytes(bytes)).InnerException);
	}

	// Roboto with another ascender and descender: a size is divided by their distance.
	private static byte[] WithLine(short ascender, short descender)
	{
		var bytes = File.ReadAllBytes(RobotoPath);
		var table = Table(bytes, "hhea"u8);
		BinaryPrimitives.WriteInt16BigEndian(table[4..], ascender);
		BinaryPrimitives.WriteInt16BigEndian(table[6..], descender);
		return bytes;
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(500, 500)]
	[InlineData(-100, 100)]
	public void FontWithoutAHeightThrows(short ascender, short descender)
		=> Assert.Throws<InvalidDataException>(() => Font.FromBytes(WithLine(ascender, descender)));

	// A pixel of its size is a unit of the outlines, and a letter has thousands of these. It has to be made smaller
	// before there is memory for it: in an int the area can come out small, and then the letter is written past its end.
	[Theory]
	[InlineData('W')]
	[InlineData('\u4e00')] // missing
	public void GlyphLargerThanAPageIsMadeSmallerFirst(char c)
	{
		var font = Font.FromBytes(WithLine(1, 0));
		var atlas = new GlyphAtlas(1024);
		foreach (var px in new[] { 45f, 48f, 2000f })
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			Assert.True(atlas.TryGet(font, font.Glyph(c), px, out var slot));
			Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 5_000_000);
			Assert.InRange(Math.Max(slot.Width, slot.Height), 300, 1022);
			Assert.InRange(slot.QuadWidth, 100 * px, 3000 * px);
		}
	}

	[Fact]
	public void FontKeepsItsOwnBytes()
	{
		var bytes = File.ReadAllBytes(RobotoPath);
		var font = Font.FromBytes(bytes);
		Array.Clear(bytes);
		Assert.Equal(Roboto.Glyph('A'), font.Glyph('A'));
		Assert.Equal(Roboto.Advance(Roboto.Glyph('A'), 20), font.Advance(font.Glyph('A'), 20));
	}

	[Fact]
	public void RasterizeGivesCoverageAroundThePen()
	{
		Assert.True(Roboto.Rasterize(Roboto.Glyph('H'), 40, out var h));
		Assert.Equal(h.Width * h.Height, h.Coverage.Length);
		Assert.Contains((byte)255, h.Coverage);
		// It stands on the baseline: from its top, above the pen, down to the pen.
		Assert.Equal(0, h.Top + h.Height);
		Assert.InRange(h.Height, 24, 25); // 1456 / 2400 * 40
		Assert.InRange(h.Left, 1, 4);

		Assert.True(Roboto.Rasterize(Roboto.Glyph('g'), 40, out var g));
		Assert.True(g.Top + g.Height > 0);

		Assert.False(Roboto.Rasterize(Roboto.Glyph(' '), 40, out _));
	}

	// Roboto's own glyph 0 is empty.
	[Theory]
	[InlineData(1f)]
	[InlineData(8f)]
	[InlineData(40f)]
	public void MissingGlyphIsABox(float px)
	{
		Assert.True(Roboto.Rasterize(Roboto.Glyph(0x1F600), px, out var box));
		Assert.Equal(box.Width * box.Height, box.Coverage.Length);
		Assert.Equal(0, box.Top + box.Height);
		Assert.Equal(255, box.Coverage[0]);
		Assert.Equal(255, box.Coverage[^1]);
		if (px == 40f)
			Assert.Equal(0, box.Coverage[box.Height / 2 * box.Width + box.Width / 2]);
	}

	[Fact]
	public void SurrogatePairIsOneGlyph()
	{
		var measurer = new FontTextMeasurer(Registry());
		Assert.Equal(0, Roboto.Glyph(0x1F600));
		Assert.Equal(Roboto.Advance(0, 20), measurer.MeasureText("😀", 0, 20, 5).Width);
		Assert.Equal(Roboto.Advance(0, 20), measurer.MeasureWidth("😀", 0, 20));
	}

	[Fact]
	public void MeasureMatchesBreak()
	{
		var measurer = new FontTextMeasurer(Registry());
		var random = new Random(1);
		var lines = new List<TextLine>();
		for (var n = 0; n < 20; n++)
		{
			var text = string.Join(' ', Enumerable.Range(0, random.Next(1, 30)).Select(_ =>
				new string(Enumerable.Range(0, random.Next(1, 14)).Select(_ => (char)random.Next('A', 'z')).ToArray())));
			float maxWidth = random.Next(20, 300), spacing = random.Next(0, 3);
			LineBreaker.Break(Roboto, text, 17, spacing, maxWidth, TextWrapMode.Words, lines);

			var size = measurer.MeasureText(text, 0, 17, spacing, maxWidth);

			Assert.Equal(lines.Max(l => l.Width), size.Width);
			Assert.Equal(lines.Count * Roboto.LineHeight(17), size.Height);
			Assert.True(lines.Count > 1 || size.Width <= maxWidth);

			// Painted in the box it was measured to, it breaks at the same places.
			var starts = lines.Select(l => l.Start).ToArray();
			LineBreaker.Break(Roboto, text, 17, spacing, MathF.Min(size.Width, maxWidth), TextWrapMode.Words, lines);
			Assert.Equal(starts, lines.Select(l => l.Start));
		}
	}

	[Fact]
	public void MeasurerWidthMatchesPrefix()
	{
		var measurer = new FontTextMeasurer(Registry());
		foreach (var (a, b) in new[] { ('a', 'b'), ('A', 'V'), ('T', 'o') })
		{
			int left = Roboto.Glyph(a), right = Roboto.Glyph(b);
			Assert.Equal(Roboto.Advance(right, 20) + Roboto.Kerning(left, right, 20),
				measurer.MeasureWidth($"{a}{b}", 0, 20) - measurer.MeasureWidth($"{a}", 0, 20), 0.001f);
		}
		Assert.True(Roboto.Kerning(Roboto.Glyph('A'), Roboto.Glyph('V'), 20) < 0);
		Assert.Equal(measurer.MeasureText("AV To", 0, 20, 0).Width, measurer.MeasureWidth("AV To", 0, 20));
	}

	// The editor measures every prefix, also those that end inside a pair or a "\r\n".
	[Fact]
	public void PrefixThatSplitsACharacterMeasuresWithoutIt()
	{
		var measurer = new FontTextMeasurer(Registry());
		var a = measurer.MeasureWidth("a", 0, 40);
		Assert.Equal(a, measurer.MeasureWidth("a\uD83D", 0, 40));
		Assert.Equal(a, measurer.MeasureWidth("a\r", 0, 40));
		Assert.Equal(0f, measurer.MeasureWidth("\uD83D", 0, 40));
		// The layout measures what the editor does.
		Assert.Equal(a, measurer.MeasureText("a\uD83D", 0, 40, 3).Width);
		Assert.Equal((0f, 40f), (measurer.MeasureText("\uD83D", 0, 40, 0).Width, measurer.MeasureText("\uD83D", 0, 40, 0).Height));
		var rows = new List<TextRow>();
		measurer.WrapRows("a\n\uD83D", 0, 40, 100, null, rows);
		Assert.Equal(new[] { (0, 2, a), (2, 1, 0f) }, rows.Select(r => (r.Start, r.Count, r.Width)));

		const string text = "a😀b";
		var last = 0f;
		for (var count = 1; count <= text.Length; count++)
		{
			var width = measurer.MeasureWidth(text[..count], 0, 40);
			Assert.True(width >= last, $"{count}: {width} < {last}");
			last = width;
		}
	}

	[Fact]
	public void MissingFontIsReportedToAHandlerSetLater()
	{
		var missing = new List<ushort>();
		var measurer = new FontTextMeasurer(Registry());
		measurer.MeasureWidth("hello", 7, 20);
		measurer.MissingFont = missing.Add;
		measurer.MeasureWidth("hello", 7, 20);
		measurer.MeasureWidth("hello", 7, 20);
		Assert.Equal(new ushort[] { 7 }, missing);
	}

	[Fact]
	public void WrapRowsMatchesBreak()
	{
		var measurer = new FontTextMeasurer(Registry());
		const string text = "hello world  again\r\n\nabcdefghijklmnopqrstuvwxyz\n";
		var lines = new List<TextLine>();
		var rows = new List<TextRow>();
		LineBreaker.Break(Roboto, text, 20, 0, 60, TextWrapMode.Words, lines);

		measurer.WrapRows(text, 0, 20, 60, null, rows);

		// The editor adds the row after a last '\n' itself.
		Assert.Equal(0, lines[^1].Length);
		Assert.Equal(lines.Count - 1, rows.Count);
		var at = 0;
		for (var i = 0; i < rows.Count; i++)
		{
			Assert.Equal((at, lines[i].Start, lines[i].Width, 20f), (rows[i].Start, rows[i].Start, rows[i].Width, rows[i].Height));
			at += rows[i].Count;
		}
		// Every character is in a row.
		Assert.Equal(text.Length, at);

		rows.Clear();
		measurer.WrapRows("", 0, 20, 60, null, rows);
		Assert.Empty(rows);
	}

	[Fact]
	public void CaretSpansTheInk()
	{
		var (top, height, cell) = new FontTextMeasurer(Registry()).CaretMetrics(0, 24);
		Assert.Equal(24f, cell);
		Assert.Equal((1900 - 1456) / 100f, top, 0.001f);
		Assert.Equal((1456 + 437) / 100f, height, 0.001f);
	}

	[Fact]
	public void UnknownFontMeasuresZeroAndReportsOnce()
	{
		var fonts = Registry();
		var missing = new List<ushort>();
		var measurer = new FontTextMeasurer(fonts) { MissingFont = missing.Add };
		var rows = new List<TextRow>();

		for (var i = 0; i < 3; i++)
		{
			var size = measurer.MeasureText("hello", 7, 20, 0, 100);
			Assert.Equal((0f, 0f), (size.Width, size.Height));
			Assert.Equal(0f, measurer.MeasureWidth("hello", 7, 20));
			Assert.Equal(0f, measurer.LineHeight(7, 20));
			Assert.Equal((0f, 0f, 0f), measurer.CaretMetrics(7, 20));
			measurer.WrapRows("hello", 7, 20, 100, null, rows);
		}
		Assert.Empty(rows);
		Assert.Equal(new ushort[] { 7 }, missing);

		// Registered later, the layout measures again.
		var version = ((ITextMeasurer)measurer).Version;
		fonts.Register(7, Roboto);
		Assert.NotEqual(version, ((ITextMeasurer)measurer).Version);
		Assert.True(measurer.MeasureWidth("hello", 7, 20) > 0);
	}

	[Fact]
	public void MeasuringAllocatesNothingOnceWarm()
	{
		var measurer = new FontTextMeasurer(Registry());
		const string text = "AV hello world, several words that wrap 😀\r\nand a second line";
		measurer.MeasureText(text, 0, 20, 1, 60);
		measurer.MeasureText(text, 9, 20, 1, 60);

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
		{
			measurer.MeasureText(text, 0, 20, 1, 60);
			measurer.MeasureText(text, 9, 20, 1, 60);
			measurer.MeasureWidth(text, 0, 20);
			measurer.CaretMetrics(0, 20);
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
