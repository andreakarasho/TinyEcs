using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Text;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>A rectangle to paint, in physical pixels.</summary>
internal struct UiPiece
{
	public Rect Rect;
	/// <summary>What of the texture it shows, in texels: a glyph page may still grow after the quad is made. Empty: a
	/// flat colour.</summary>
	public Rect Texels;
	public UiColor Color;
	/// <summary>A glyph: its page in <see cref="GlyphAtlas.Pages"/>.</summary>
	public int Page;
}

/// <summary>What a line of text has behind its letters, under or through them.</summary>
internal enum TextBand { Background, Underline, Strikethrough }

/// <summary>Turns the UI's text into quads. Texts are laid out in layout units, as they were measured; only the glyphs
/// are made at, and moved to whole, physical pixels.</summary>
internal sealed class UiText(FontTextMeasurer measurer, GlyphAtlas atlas)
{
	// shortcut: line breaks are found again each frame, for all of a text (8.4 ms for 100,000 characters), keep them by
	// text, font, size and width when a UI shows such texts.
	private readonly List<TextLine> _lines = new();
	private readonly BidiText _bidi = new();

	/// <summary>Gives every <see cref="MultilineText"/> a render command of its own: the layout makes none for it.</summary>
	public static void RequireMultilineCommand(App app) => app.RequireComponent<MultilineText, UiCustom>();

	/// <summary>Adds the glyphs of a text command, over the selection and under the caret of a field whose text it is.</summary>
	/// <param name="isField">Its text is edited: letters stay in the order they are stored in, as the caret takes them to be.</param>
	/// <param name="clip">Lines and glyphs outside it may be left out.</param>
	// shortcut: glyphs take the vertical scale, so an output stretched one way spaces them wrong, stretch the quads if one ever is.
	public void Text(in RenderCommand command, ReadOnlySpan<TextSpan> spans, in TextDecoration decoration, SelfEditOverlay overlay, bool isField, in UiSpace space, in UiScissor clip, List<UiPiece> to)
	{
		var color = command.Text.TextColor;
		Selection(overlay, command.Id, space, to);
		if (decoration.IsUnderlined)
			Band(command, TextBand.Underline, default, decoration.Underline ?? color, space, clip, to);
		Glyphs(command, default, color, spans, isField, space, clip, to);
		if (decoration.IsStruckThrough)
			Band(command, TextBand.Strikethrough, default, decoration.Strikethrough ?? color, space, clip, to);
		Caret(overlay, command.Id, space, to);
	}

	/// <summary>Adds the glyphs of a text command once more with their lines, moved and in one colour.</summary>
	public void Shadow(in RenderCommand command, Vector2 offset, UiColor color, in TextDecoration decoration, bool isField, in UiSpace space, in UiScissor clip, List<UiPiece> to)
	{
		if (decoration.IsUnderlined)
			Band(command, TextBand.Underline, offset, color, space, clip, to);
		Glyphs(command, offset, color, default, isField, space, clip, to);
		if (decoration.IsStruckThrough)
			Band(command, TextBand.Strikethrough, offset, color, space, clip, to);
	}

	/// <summary>Adds a rectangle for each line of a text command, as wide as that.</summary>
	public void Band(in RenderCommand command, TextBand band, Vector2 offset, UiColor color, in UiSpace space, in UiScissor clip, List<UiPiece> to)
	{
		if (!color.IsVisible || !TryBreak(command, offset.Y, out var font, out var lineHeight, out var baseline))
			return;
		var size = command.Text.FontSize;
		var (top, thickness) = band == TextBand.Underline ? font.Underline(size) : font.Strikethrough(size);
		foreach (var line in _lines)
		{
			var left = offset.X + MathF.Truncate(command.BoundingBox.X) + Room(command, line);
			// On whole pixels from the baseline, as the letters are.
			var min = UiPaintList.Whole(space.ToPixels(new Vector2(left, baseline)));
			var max = UiPaintList.Whole(space.ToPixels(new Vector2(left + line.Width, baseline)));
			if (band == TextBand.Background)
			{
				var above = baseline - (lineHeight - font.LineHeight(size)) / 2 - font.Ascent(size);
				min.Y = UiPaintList.Whole(space.ToPixels(new Vector2(0, above))).Y;
				max.Y = UiPaintList.Whole(space.ToPixels(new Vector2(0, above + lineHeight))).Y;
			}
			else
			{
				min.Y += MathF.Round(top * space.PixelsPerUnit.Y);
				max.Y = min.Y + MathF.Max(1, MathF.Round(thickness * space.PixelsPerUnit.Y));
			}
			baseline += lineHeight;
			if (max.X > min.X && max.Y >= clip.Y && min.Y <= clip.Y + clip.Height)
				to.Add(new UiPiece { Rect = new Rect { Min = min, Max = max }, Color = color });
		}
	}

	// Finds the lines of a command, and where the first stands.
	private bool TryBreak(in RenderCommand command, float offset, [NotNullWhen(true)] out Font? font, out float lineHeight, out float baseline)
	{
		ref readonly var data = ref command.Text;
		(font, lineHeight, baseline) = (measurer.Find(data.FontId), 0, 0);
		if (font is null || string.IsNullOrEmpty(data.Text))
			return false;
		var box = command.BoundingBox;
		LineBreaker.Break(font, data.Text, data.FontSize, data.LetterSpacing, data.WrapMode == TextWrapMode.Words && box.Width > 0 ? box.Width + SelfEditGeometry.WidthMargin : 0, _lines);
		var natural = font.LineHeight(data.FontSize);
		lineHeight = data.LineHeight > 0 ? data.LineHeight : natural;
		// The room a line height adds goes half above the line.
		baseline = offset + MathF.Truncate(box.Y) + (lineHeight - natural) / 2 + font.Ascent(data.FontSize);
		return true;
	}

	private static float Room(in RenderCommand command, in TextLine line) => command.Text.Alignment switch
	{
		TextAlignment.Center => (command.BoundingBox.Width - line.Width) / 2,
		TextAlignment.Right => command.BoundingBox.Width - line.Width,
		_ => 0,
	};

	private void Glyphs(in RenderCommand command, Vector2 offset, UiColor color, ReadOnlySpan<TextSpan> spans, bool isField, in UiSpace space, in UiScissor clip, List<UiPiece> to)
	{
		ref readonly var data = ref command.Text;
		if (TryBreak(command, offset.Y, out var font, out var lineHeight, out var baseline))
		{
			var bidi = !isField && _bidi.Resolve(data.Text) ? _bidi : null;
			TextRun run = new() { End = int.MaxValue, Font = font, FontSize = data.FontSize };
			var colors = new TextSpanCursor();
			foreach (var line in _lines)
			{
				bidi?.Place([run], data.Text, line, data.LetterSpacing, 0);
				Run(font, data.Text, bidi, line.Start, line.Start + line.Length, data.FontSize, data.LetterSpacing,
					new Vector2(offset.X + MathF.Truncate(command.BoundingBox.X) + Room(command, line), baseline), space, clip, color, spans, ref colors, to);
				baseline += lineHeight;
			}
		}
	}

	/// <summary>Adds the selection of the focused self-editable field, when it goes on this command: the field's
	/// rectangle, else its text.</summary>
	public static void Selection(SelfEditOverlay overlay, uint commandId, in UiSpace space, List<UiPiece> to)
	{
		if (!overlay.Active || !overlay.SelOn || overlay.SelPaintId != commandId)
			return;
		foreach (ref readonly var r in overlay.SelRects.AsSpan(0, overlay.SelRectCount))
			Fill(r.X, r.Y, r.W, r.H, SelfEditGeometry.SelectionColor, space, to);
	}

	/// <summary>Adds the caret of the focused self-editable field, when it goes on this command: the field's text, else
	/// its rectangle.</summary>
	public static void Caret(SelfEditOverlay overlay, uint commandId, in UiSpace space, List<UiPiece> to)
	{
		if (overlay.Active && overlay.CaretOn && overlay.CaretPaintId == commandId)
			Fill(overlay.CaretX, overlay.CaretY, overlay.CaretW, overlay.CaretH, overlay.CaretColor, space, to);
	}

	/// <summary>Adds the selection, value and caret of a wrapped field, whose command has this box.</summary>
	/// <param name="scale"><see cref="UiScale"/>: the field and its font are in the pixels of the styles, the box is not.</param>
	/// <param name="clip">Lines and glyphs outside it may be left out.</param>
	public void Multiline(in MultilineText field, in TextFont font, UiColor color, in BoundingBox box, float scale, in UiSpace space, in UiScissor clip, List<UiPiece> to)
	{
		if (measurer.Find(font.FontId) is not { } face)
			return;
		var text = field.Value ?? "";
		// As the layout sizes other texts.
		var size = font.Size > 0 ? (ushort)MathF.Max(1, font.Size * scale) : TextConfig.Default.FontSize;
		LineBreaker.Break(face, text, size, 0, field.WrapWidth * scale, _lines);

		var (inkTop, inkHeight, _) = measurer.CaretMetrics(font.FontId, size);
		var lineHeight = face.LineHeight(size);
		var (x, y) = (MathF.Truncate(box.X), MathF.Truncate(box.Y));
		var right = field.WrapWidth > 0 ? x + field.WrapWidth * scale : float.PositiveInfinity;

		// The same bands as those of a self-editable field (SelfEditOverlaySystem).
		if (field.SelStart >= 0 && field.SelEnd > field.SelStart)
			for (var i = 0; i < _lines.Count; i++)
			{
				var start = _lines[i].Start;
				var next = i + 1 < _lines.Count ? _lines[i + 1].Start : text.Length + 1;
				if (field.SelStart >= next || field.SelEnd < start)
					continue;
				var row = text.AsSpan(start, Math.Min(next, text.Length) - start);
				if (row.EndsWith("\n"))
					row = row[..^(row.EndsWith("\r\n") ? 2 : 1)];
				var from = measurer.MeasureWidth(row[..Math.Clamp(field.SelStart - start, 0, row.Length)], font.FontId, size);
				var end = measurer.MeasureWidth(row[..Math.Clamp(field.SelEnd - start, 0, row.Length)], font.FontId, size);
				if (field.SelEnd >= next)
					end += SelfEditGeometry.NewlineStubWidth * scale;
				if (SelfEditGeometry.SelectionSpan(x, from, end, x, right, out var left, out var width))
					Fill(left, y + i * lineHeight + inkTop, width, inkHeight, SelfEditGeometry.SelectionColor, space, to);
			}

		var colors = new TextSpanCursor();
		for (var i = 0; i < _lines.Count; i++)
			Run(face, text, null, _lines[i].Start, _lines[i].Start + _lines[i].Length, size, 0,
				new Vector2(x, y + i * lineHeight + face.Ascent(size)), space, clip, color, default, ref colors, to);

		var caretWidth = SelfEditGeometry.CaretWidth * scale;
		if (field.CaretOn && SelfEditGeometry.CaretX(x, field.CaretX * scale, x, right + SelfEditGeometry.CaretWidth - caretWidth, out var caret))
			Fill(caret, y + field.CaretY * scale, caretWidth, field.CaretH * scale, color, space, to);
	}

	/// <summary>The glyphs of a line, from the pen <paramref name="at"/> on its baseline: advances as in
	/// <see cref="LineBreaker"/>, or the places that <paramref name="bidi"/> has.</summary>
	private void Run(Font font, ReadOnlySpan<char> text, BidiText? bidi, int start, int end, float size, float letterSpacing, Vector2 at, in UiSpace space,
		in UiScissor clip, UiColor color, ReadOnlySpan<TextSpan> spans, ref TextSpanCursor colors, List<UiPiece> to)
	{
		// Ink is taken to stay within two heights of the pen: a letter with accents reaches over the ascender.
		var reach = 2 * size * space.PixelsPerUnit;
		var baseline = UiPaintList.Whole(space.ToPixels(at)).Y;
		if (baseline + reach.Y < clip.Y || baseline - reach.Y > clip.Y + clip.Height)
			return;
		var (width, previous) = (0f, -1);
		for (var i = start; i < end;)
		{
			Rune.DecodeFromUtf16(text[i..], out var rune, out var count);
			if (LineBreaker.IsInvisible(rune.Value))
			{
				i += count;
				continue;
			}
			var glyph = font.Glyph((bidi?.Shown(rune, i) ?? rune).Value);
			if (previous >= 0)
				width += letterSpacing + font.Kerning(previous, glyph, size);
			var ink = colors.TryColor(spans, i, out var own) ? own : color;
			var pen = UiPaintList.Whole(space.ToPixels(new Vector2(at.X + (bidi?.X(i) ?? width), 0))).X;
			// Letters set closer than they are wide may run back into the clip.
			if (bidi is null && letterSpacing >= 0 && pen - reach.X > clip.X + clip.Width)
				return;
			var advance = font.Advance(glyph, size);
			var shows = pen + advance * space.PixelsPerUnit.X + reach.X >= clip.X && pen - reach.X <= clip.X + clip.Width;
			if (shows && ink.IsVisible && atlas.TryGet(font, glyph, size * space.PixelsPerUnit.Y, out var slot))
			{
				var min = new Vector2(pen + slot.Left, baseline + slot.Top);
				to.Add(new UiPiece
				{
					Rect = new Rect { Min = min, Max = min + new Vector2(slot.QuadWidth, slot.QuadHeight) },
					Texels = new Rect { Min = new Vector2(slot.X, slot.Y), Max = new Vector2(slot.X + slot.Width, slot.Y + slot.Height) },
					Color = ink,
					Page = slot.Page,
				});
			}
			width += advance;
			previous = glyph;
			i += count;
		}
	}

	/// <summary>A flat rectangle on whole pixels, one at least.</summary>
	private static void Fill(float x, float y, float width, float height, UiColor color, in UiSpace space, List<UiPiece> to)
	{
		var min = UiPaintList.Whole(space.ToPixels(new Vector2(x, y)));
		var size = Vector2.Max(Vector2.One, UiPaintList.Whole(new Vector2(width, height) * space.PixelsPerUnit));
		to.Add(new UiPiece { Rect = new Rect { Min = min, Max = min + size }, Color = color });
	}
}
