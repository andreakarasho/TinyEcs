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
	/// at spaces to stay within <paramref name="maxWidth"/>; 0 or less is no limit. A word wider than it breaks between letters. A high surrogate that ends the text is left out.</summary>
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
		// Where the line ends when it wraps at its last spaces, and its width there; -1 = no space yet.
		var wordEnd = -1;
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

	private static int NewlineAt(ReadOnlySpan<char> text, int i)
		=> text[i] == '\n' ? 1 : text[i..].StartsWith("\r\n") ? 2 : 0;
}
