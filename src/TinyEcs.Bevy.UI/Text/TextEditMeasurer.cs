using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI;

/// <summary>One laid-out row of a wrapped run: <c>[Start, Start+Count)</c> in buffer
/// indices (Count includes a trailing space / '\n'), its width and its height (the
/// row PITCH the renderer stacks by, which may vary per row).</summary>
public struct TextRow
{
	public int Start, Count;
	public float Width, Height;

	public TextRow(int start, int count, float width, float height)
	{
		Start = start; Count = count; Width = width; Height = height;
	}
}

/// <summary>
/// Caret metrics + line wrapping on top of the layout measurer. The text editor
/// measures caret x, selection spans, click hit-tests and row walks through it, so
/// it must agree glyph-for-glyph with what the host renderer draws. A host whose
/// <see cref="UiPlugin.TextMeasurer"/> implements this gets exact carets; otherwise
/// <see cref="TextEditMeasurer"/> derives them from <see cref="ITextMeasurer"/>.
/// </summary>
public interface ITextEditMeasurer : ITextMeasurer
{
	/// <summary>Advance width of an unwrapped run.</summary>
	float MeasureWidth(string text, ushort fontId, ushort fontSize);

	/// <summary>Line pitch of the font (fallback row height).</summary>
	float LineHeight(ushort fontId, ushort fontSize);

	/// <summary>Glyph-ink band within a line: Top = where cap ink begins, Height =
	/// cap top to descender bottom, Cell = the full line cell. Carets and selection
	/// bands are sized to the ink, not the cell.</summary>
	(float Top, float Height, float Cell) CaretMetrics(ushort fontId, ushort fontSize);

	/// <summary>Rows <paramref name="text"/> breaks into at <paramref name="wrapWidth"/>
	/// (hard '\n' always breaks), exactly as the renderer stacks them. <paramref name="style"/>
	/// is the host's opaque layout style (<see cref="MultilineText.Style"/>), null = plain.
	/// May emit no row for an empty text or a trailing empty line.</summary>
	void WrapRows(string text, ushort fontId, ushort fontSize, int wrapWidth, object? style, List<TextRow> rows);

	/// <summary>The same for letters set <paramref name="letterSpacing"/> apart, at a width that need not be whole.
	/// Unless implemented, the rows break as if the letters were not and the width was cut to a whole number.</summary>
	void WrapRows(string text, ushort fontId, ushort fontSize, float letterSpacing, float wrapWidth, object? style, List<TextRow> rows)
		=> WrapRows(text, fontId, fontSize, wrapWidth > 0 ? (int)Math.Clamp(wrapWidth, 1f, int.MaxValue) : 0, style, rows);
}

/// <summary>Resolves the editor metrics for a layout measurer.</summary>
public static class TextEditMeasurer
{
	public static ITextEditMeasurer For(ITextMeasurer measurer)
		=> measurer as ITextEditMeasurer ?? new Fallback(measurer);

	/// <summary>Metrics derived from a plain <see cref="ITextMeasurer"/>: widths from
	/// MeasureText, line pitch / ink from "Wg", greedy word wrap.</summary>
	private sealed class Fallback : ITextEditMeasurer
	{
		private readonly ITextMeasurer _m;
		public Fallback(ITextMeasurer m) => _m = m;

		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
			=> _m.MeasureText(text, fontId, fontSize, letterSpacing, maxWidth);

		public float MeasureWidth(string text, ushort fontId, ushort fontSize)
			=> MeasureWidth(text.AsSpan(), fontId, fontSize, 0);

		private float MeasureWidth(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing)
			=> text.Length == 0 ? 0 : _m.MeasureText(text, fontId, fontSize, letterSpacing).Width;

		public float LineHeight(ushort fontId, ushort fontSize)
		{
			var h = _m.MeasureText("Wg", fontId, fontSize, 0).Height;
			return h > 0 ? h : fontSize;
		}

		public (float Top, float Height, float Cell) CaretMetrics(ushort fontId, ushort fontSize)
		{
			var h = LineHeight(fontId, fontSize);
			return (0, h, h);
		}

		public void WrapRows(string text, ushort fontId, ushort fontSize, int wrapWidth, object? style, List<TextRow> rows)
			=> WrapRows(text, fontId, fontSize, 0, wrapWidth, style, rows);

		public void WrapRows(string text, ushort fontId, ushort fontSize, float letterSpacing, float wrapWidth, object? style, List<TextRow> rows)
		{
			var lh = LineHeight(fontId, fontSize);
			var lineStart = 0;
			while (lineStart < text.Length)
			{
				var nl = text.IndexOf('\n', lineStart);
				var lineEnd = nl < 0 ? text.Length : nl;
				var rowStart = lineStart;
				while (true)
				{
					var fit = lineEnd;
					if (wrapWidth > 0 && MeasureWidth(text.AsSpan(rowStart, lineEnd - rowStart), fontId, fontSize, letterSpacing) > wrapWidth)
					{
						// Break after the last space that keeps the row inside the width;
						// a single over-long word breaks at the last fitting char.
						fit = rowStart;
						for (var i = rowStart; i < lineEnd; i = fit)
						{
							var next = i + CharLength(text, i);
							if (MeasureWidth(text.AsSpan(rowStart, next - rowStart), fontId, fontSize, letterSpacing) > wrapWidth) break;
							fit = next;
						}
						var space = text.LastIndexOf(' ', Math.Max(rowStart, fit - 1), Math.Max(0, fit - rowStart));
						if (space >= rowStart && space + 1 < lineEnd) fit = space + 1;
						if (fit == rowStart) fit = rowStart + CharLength(text, rowStart);
					}
					var last = fit >= lineEnd;
					var count = (last && nl >= 0 ? lineEnd + 1 : fit) - rowStart;
					rows.Add(new TextRow(rowStart, count,
						MeasureWidth(text.AsSpan(rowStart, fit - rowStart).TrimEnd(' '), fontId, fontSize, letterSpacing), lh));
					rowStart += count;
					if (last) break;
				}
				lineStart = nl < 0 ? text.Length : nl + 1;
			}
		}

		private static int CharLength(string text, int i)
			=> i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]) ? 2 : 1;
	}
}
