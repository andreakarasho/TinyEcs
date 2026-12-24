using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>Measures text with the <see cref="Font"/>s of <see cref="UiFontRegistry"/>, on the lines the painter
/// draws. A font id with no <see cref="Font"/> measures zero. Not for two threads at once: every call reuses one
/// list of lines.</summary>
public sealed class FontTextMeasurer(UiFontRegistry fonts) : ITextEditMeasurer
{
	private readonly List<TextLine> _lines = new();
	private readonly HashSet<ushort> _missing = new();

	/// <summary>Called once for each font id that text uses and that has no <see cref="Font"/>.</summary>
	public Action<ushort>? MissingFont;

	/// <summary>For the ids that have a <see cref="Handle{T}"/> of a <see cref="Font"/>.</summary>
	internal Assets<Font>? Assets;

	/// <inheritdoc/>
	public int Version => fonts.Version + (Assets?.Changes ?? 0);

	/// <summary>The font of an id; null when there is none, which is reported, or while its handle has none.</summary>
	internal Font? Find(ushort fontId)
	{
		if (fonts.TryGet(fontId, out var found))
		{
			if (found is Font font)
				return font;
			if (found is Handle<Font> handle && Assets is not null)
				return Assets.TryGet(handle, out font!) ? font : null;
		}
		if (MissingFont is { } report && _missing.Add(fontId))
			report(fontId);
		return null;
	}

	/// <inheritdoc/>
	public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
	{
		if (Find(fontId) is not { } font)
			return default;
		LineBreaker.Break(font, text, fontSize, letterSpacing, maxWidth, TextWrapMode.Words, _lines);
		var width = 0f;
		foreach (var line in _lines)
			width = MathF.Max(width, line.Width);
		return new Dimensions(width, _lines.Count * font.LineHeight(fontSize));
	}

	/// <inheritdoc/>
	public float MeasureWidth(string text, ushort fontId, ushort fontSize) => MeasureWidth(text.AsSpan(), fontId, fontSize);

	internal float MeasureWidth(ReadOnlySpan<char> run, ushort fontId, ushort fontSize)
	{
		// The editor measures every prefix: one may end inside a "\r\n".
		if (run.Length > 0 && run[^1] == '\r')
			run = run[..^1];
		return MeasureText(run, fontId, fontSize, 0).Width;
	}

	/// <inheritdoc/>
	public float LineHeight(ushort fontId, ushort fontSize) => Find(fontId)?.LineHeight(fontSize) ?? 0;

	/// <inheritdoc/>
	public (float Top, float Height, float Cell) CaretMetrics(ushort fontId, ushort fontSize)
	{
		if (Find(fontId) is not { } font)
			return default;
		var cap = font.CapHeight(fontSize);
		return (font.Ascent(fontSize) - cap, cap + font.InkDescent(fontSize), font.LineHeight(fontSize));
	}

	/// <inheritdoc/>
	public void WrapRows(string text, ushort fontId, ushort fontSize, int wrapWidth, object? style, List<TextRow> rows)
		=> WrapRows(text, fontId, fontSize, 0, wrapWidth, style, rows);

	/// <inheritdoc/>
	public void WrapRows(string text, ushort fontId, ushort fontSize, float letterSpacing, float wrapWidth, object? style, List<TextRow> rows)
	{
		if (Find(fontId) is not { } font)
			return;
		LineBreaker.Break(font, text, fontSize, letterSpacing, wrapWidth, TextWrapMode.Words, _lines);
		for (var i = 0; i < _lines.Count; i++)
		{
			var line = _lines[i];
			// The empty line of an empty text, or after a last '\n': the editor adds it.
			if (line.Start == text.Length)
				break;
			var end = i + 1 < _lines.Count ? _lines[i + 1].Start : text.Length;
			rows.Add(new TextRow(line.Start, end - line.Start, line.Width, font.LineHeight(fontSize)));
		}
	}
}
