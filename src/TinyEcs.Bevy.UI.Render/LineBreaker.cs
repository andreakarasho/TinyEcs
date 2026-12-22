using System.Text;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>A line of a text: its characters, without the line break or the spaces it was wrapped at.</summary>
internal struct TextLine
{
	public int Start, Length;
	public float Width;
}

/// <summary>Breaks text into lines, for measuring and painting alike.</summary>
internal static class LineBreaker
{
	/// <summary>Replaces <paramref name="lines"/> with the lines of <paramref name="text"/>, at least one. Only
	/// <see cref="TextWrapMode.Words"/> looks at <paramref name="maxWidth"/>, and 0 or less is no limit. A word wider
	/// than it breaks between letters. A high surrogate that ends the text is left out.</summary>
	public static void Break(Font font, ReadOnlySpan<char> text, float px, float letterSpacing, float maxWidth, TextWrapMode wrap, List<TextLine> lines)
	{
		lines.Clear();
		// The first half of a character that is not whole yet: the editor measures every prefix.
		if (text.Length > 0 && char.IsHighSurrogate(text[^1]))
			text = text[..^1];
		if (wrap != TextWrapMode.Words || maxWidth <= 0)
			maxWidth = float.PositiveInfinity;

		int start = 0, i = 0, previous = -1;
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
			start = i += NewlineAt(text, i);
			(width, previous, wordEnd) = (0, -1, -1);
		}
		lines.Add(new TextLine { Start = start, Length = i - start, Width = width });
	}

	private static int NewlineAt(ReadOnlySpan<char> text, int i)
		=> text[i] == '\n' ? 1 : text[i..].StartsWith("\r\n") ? 2 : 0;
}
