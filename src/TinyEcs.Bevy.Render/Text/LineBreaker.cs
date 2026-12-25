using System.Buffers;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TinyEcs.Bevy.Render;

/// <summary>A line of a text: its characters, without the line break or the spaces it was wrapped at.</summary>
internal struct TextLine
{
	public int Start, Length;
	public float Width;
	/// <summary>Whether it ends as the next word did not fit, not with the text or at a line break.</summary>
	public bool IsWrapped;
	/// <summary>From the top of the line down to where its letters stand, and to the next line: that of its largest letters. Set by <see cref="LineBreaker.Measure"/> alone.</summary>
	public float Ascent, Height;
	/// <summary>Whether its paragraph begins at the right. Set where lines are placed, not by the breaker.</summary>
	public bool IsRightToLeft;
}

/// <summary>Letters of a text that are written alike.</summary>
internal struct TextRun
{
	/// <summary>The character after its last one; it begins where the run before it ends.</summary>
	public int End;
	public Font Font;
	public float FontSize;
	/// <summary>That of <see cref="Font"/>, and its colour, null for that of the <see cref="Text2d"/>: the breaker needs neither.</summary>
	public Handle<Font> Handle;
	public Color? Color;
}

/// <summary>Breaks text into lines, for measuring and painting alike.</summary>
internal static class LineBreaker
{
	/// <summary>Replaces <paramref name="lines"/> with the lines of <paramref name="text"/>, at least one. They wrap
	/// at spaces, and between Chinese and Japanese letters, to stay within <paramref name="maxWidth"/>; 0 or less is no limit. A word wider than it breaks between letters. A high surrogate that ends the text is left out.</summary>
	public static void Break(Font font, ReadOnlySpan<char> text, float px, float letterSpacing, float maxWidth, List<TextLine> lines)
		=> Break([new() { End = int.MaxValue, Font = font, FontSize = px }], text, letterSpacing, maxWidth, lines);

	/// <summary>The same for a text of several runs, one at least: the last one ends no earlier than the text.</summary>
	public static void Break(ReadOnlySpan<TextRun> runs, ReadOnlySpan<char> text, float letterSpacing, float maxWidth, List<TextLine> lines)
	{
		lines.Clear();
		// The first half of a character that is not whole yet: the editor measures every prefix.
		if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
			text = text[..^1];
		if (maxWidth <= 0)
			maxWidth = float.PositiveInfinity;

		int start = 0, i = 0, previous = -1, run = 0;
		var (font, px) = (runs[0].Font, runs[0].FontSize);
		// Where the line ends when it wraps at its last spaces, or between two letters that allow it, and its width there; -1 = nowhere yet.
		var wordEnd = -1;
		var before = 0;
		float width = 0, wordWidth = 0;
		while (i < text.Length)
		{
			if (NewlineAt(text, i) is > 0 and var newline)
			{
				lines.Add(new TextLine { Start = start, Length = i - start, Width = width });
				start = i += newline;
				(width, previous, wordEnd) = (0, -1, -1);
				continue;
			}

			var space = text[i] == ' ';
			if (space && (i == start || text[i - 1] != ' '))
				(wordEnd, wordWidth) = (i, width);

			if (i >= runs[run].End)
				Next(runs, i, ref run, ref font, ref px, ref previous);
			Rune.DecodeFromUtf16(text[i..], out var rune, out var count);
			if (i > start && !space && CanBreak(before, rune.Value))
				(wordEnd, wordWidth) = (i, width);
			before = rune.Value;
			if (IsInvisible(rune.Value))
			{
				i += count;
				continue;
			}
			var glyph = font.Glyph(rune.Value);
			var next = width + font.Advance(glyph, px);
			if (previous >= 0)
				next += letterSpacing + font.Kerning(previous, glyph, px);

			if (next <= maxWidth || (i == start && !space))
			{
				(width, previous) = (next, glyph);
				i += count;
				continue;
			}

			if (wordEnd < 0)
				(wordEnd, wordWidth) = (i, width);
			lines.Add(new TextLine { Start = start, Length = wordEnd - start, Width = wordWidth });
			for (i = wordEnd; i < text.Length && text[i] == ' '; i++) { }
			// The spaces ended the text, or its line: no line of their own.
			if (i == text.Length)
				return;
			var ends = NewlineAt(text, i);
			CollectionsMarshal.AsSpan(lines)[^1].IsWrapped = ends == 0;
			start = i += ends;
			(width, previous, wordEnd) = (0, -1, -1);
			// It may have gone back to the end of the last word.
			while (run > 0 && i < runs[run - 1].End)
				(font, px) = (runs[--run].Font, runs[run].FontSize);
		}
		lines.Add(new TextLine { Start = start, Length = i - start, Width = width });
	}

	/// <summary>Goes on to the run of a character. Letters that differ only in their colour keep the distance that the font gives a pair.</summary>
	/// <param name="runs">Of the text.</param>
	/// <param name="at">The character.</param>
	/// <param name="run">The run so far.</param>
	/// <param name="font">Of the run.</param>
	/// <param name="px">Of the run.</param>
	/// <param name="previous">The glyph before it; gets -1 when it is of another font or size.</param>
	public static void Next(ReadOnlySpan<TextRun> runs, int at, ref int run, ref Font font, ref float px, ref int previous)
	{
		while (at >= runs[run].End)
			run++;
		if (runs[run].Font != font || runs[run].FontSize != px)
			previous = -1;
		(font, px) = (runs[run].Font, runs[run].FontSize);
	}

	/// <summary>Gives lines their height: what the largest letters of each need over and under where they stand.</summary>
	public static void Measure(ReadOnlySpan<TextRun> runs, Span<TextLine> lines)
	{
		var run = 0;
		foreach (ref var line in lines)
		{
			while (run < runs.Length - 1 && line.Start >= runs[run].End)
				run++;
			var below = float.NegativeInfinity;
			line.Ascent = float.NegativeInfinity;
			// An empty line is as high as its line break.
			for (var i = run; i < runs.Length && (i == run || runs[i - 1].End < line.Start + line.Length); i++)
			{
				var ascent = runs[i].Font.Ascent(runs[i].FontSize);
				line.Ascent = MathF.Max(line.Ascent, ascent);
				below = MathF.Max(below, runs[i].Font.LineHeight(runs[i].FontSize) - ascent);
			}
			line.Height = line.Ascent + below;
		}
	}

	/// <summary>Whether a character has neither a picture nor a width: it only says how others are written, or where a line may break.</summary>
	public static bool IsInvisible(int c)
		=> c is 0x034F or 0x061C or 0x180E || c >= ZeroWidthSpace && c is <= 0x200F or >= 0x202A and <= 0x202E or >= 0x2060 and <= 0x2064 or >= 0x2066 and <= 0x206F or >= 0xFE00 and <= 0xFE0F or 0xFEFF or >= 0xE0000 and <= 0xE0FFF;

	private const int ZeroWidthSpace = 0x200B;

	/// <summary>
	/// Whether a line may end between two characters, neither of them a space: after a zero width space, and at Chinese and Japanese letters but for the signs that
	/// must not begin or end a line. It is the part of UAX 14 for these; Latin words stay whole also at a hyphen, and Korean ones too.
	/// </summary>
	internal static bool CanBreak(int before, int after)
	{
		if (before == ZeroWidthSpace)
			return true;
		if (!IsIdeographic(before) && !IsIdeographic(after) || before == ' ' || IsInvisible(before) || IsInvisible(after))
			return false;
		return !(before <= char.MaxValue && NeverLast.Contains((char)before)) && !(after <= char.MaxValue && NeverFirst.Contains((char)after))
			&& Rune.GetUnicodeCategory(new(before)) is not (UnicodeCategory.OpenPunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.CurrencySymbol)
			&& Rune.GetUnicodeCategory(new(after)) is not (UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation
				or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark);
	}

	private static bool IsIdeographic(int c)
		=> c >= 0x2E80 && c is <= 0x312F or >= 0x3190 and <= 0xA4CF or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF01 and <= 0xFF9F or >= 0x20000 and <= 0x3FFFD;

	// Beside brackets and quotes, which are known by their category: stops, marks, signs after a number, hyphens, and small, long and repeated letters.
	private static readonly SearchValues<char> NeverFirst = SearchValues.Create(
		"!%,./:;?|-\"'\u00A0\u00A2\u00B0\u2010\u2011\u2012\u2013\u2024\u2025\u2026\u2030\u2032\u2033\u203C\u203D\u2047\u2048\u2049\u2103" +
		"\u3000\u3001\u3002\u3005\u301C\u303B\u303C\u3041\u3043\u3045\u3047\u3049\u3063\u3083\u3085\u3087\u308E\u3095\u3096\u309B\u309C\u309D\u309E\u30A0" +
		"\u30A1\u30A3\u30A5\u30A7\u30A9\u30C3\u30E3\u30E5\u30E7\u30EE\u30F5\u30F6\u30FB\u30FC\u30FD\u30FE" +
		"\u31F0\u31F1\u31F2\u31F3\u31F4\u31F5\u31F6\u31F7\u31F8\u31F9\u31FA\u31FB\u31FC\u31FD\u31FE\u31FF" +
		"\uFF01\uFF05\uFF0C\uFF0E\uFF1A\uFF1B\uFF1F\uFF61\uFF64\uFF65\uFF67\uFF68\uFF69\uFF6A\uFF6B\uFF6C\uFF6D\uFF6E\uFF6F\uFF70\uFF9E\uFF9F\uFFE0");
	private static readonly SearchValues<char> NeverLast = SearchValues.Create("+\\\"'\u00A0\u00A1\u00B1\u00BF\u2011\u2116");

	private static int NewlineAt(ReadOnlySpan<char> text, int i)
		=> text[i] == '\n' ? 1 : text[i..].StartsWith("\r\n") ? 2 : 0;
}
