using System.Numerics;
using System.Text;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>A rectangle to paint, in physical pixels.</summary>
internal struct UiQuad
{
	public Rect Rect;
	/// <summary>What of the texture it shows, in texels: a glyph page may still grow after the quad is made. Empty: a
	/// flat colour.</summary>
	public Rect Texels;
	public UiColor Color;
	/// <summary>A glyph: its page in <see cref="GlyphAtlas.Pages"/>.</summary>
	public int Page;
}

/// <summary>Turns the UI's text into quads. Texts are laid out in layout units, as they were measured; only the glyphs
/// are made at, and moved to whole, physical pixels.</summary>
internal sealed class UiText(FontTextMeasurer measurer, GlyphAtlas atlas)
{
	// Layout arithmetic can leave a box this much smaller than the width its text was measured to.
	private const float WidthMargin = 0.01f;

	private readonly List<TextLine> _lines = new();

	/// <summary>Gives every <see cref="MultilineText"/> a render command of its own: the layout makes none for it.</summary>
	public static void RequireMultilineCommand(App app) => app.RequireComponent<MultilineText, UiCustom>();

	/// <summary>Adds the glyphs of a text command, over the selection and under the caret of a field whose text it is.</summary>
	/// <param name="scale">Physical pixels per layout unit.</param>
	// shortcut: glyphs take the vertical scale, so an output stretched one way spaces them wrong, stretch the quads if one ever is.
	public void Text(in RenderCommand command, ReadOnlySpan<TextSpan> spans, SelfEditOverlay overlay, Vector2 scale, List<UiQuad> to)
	{
		Selection(overlay, command.Id, scale, to);
		ref readonly var data = ref command.Text;
		if (measurer.Find(data.FontId) is { } font && !string.IsNullOrEmpty(data.Text))
		{
			var box = command.BoundingBox;
			LineBreaker.Break(font, data.Text, data.FontSize, data.LetterSpacing, box.Width > 0 ? box.Width + WidthMargin : 0, data.WrapMode, _lines);

			var natural = font.LineHeight(data.FontSize);
			var lineHeight = data.LineHeight > 0 ? data.LineHeight : natural;
			// The room a line height adds goes half above the line.
			var baseline = MathF.Truncate(box.Y) + (lineHeight - natural) / 2 + font.Ascent(data.FontSize);
			var colors = new TextSpanCursor();
			foreach (var line in _lines)
			{
				var room = data.Alignment switch
				{
					TextAlignment.Center => (box.Width - line.Width) / 2,
					TextAlignment.Right => box.Width - line.Width,
					_ => 0,
				};
				Run(font, data.Text, line.Start, line.Start + line.Length, data.FontSize, data.LetterSpacing,
					new Vector2(MathF.Truncate(box.X) + room, baseline), scale, data.TextColor, spans, ref colors, to);
				baseline += lineHeight;
			}
		}
		Caret(overlay, command.Id, scale, to);
	}

	/// <summary>Adds the selection of the focused self-editable field, when it goes on this command: the field's
	/// rectangle, else its text.</summary>
	public static void Selection(SelfEditOverlay overlay, uint commandId, Vector2 scale, List<UiQuad> to)
	{
		if (!overlay.Active || !overlay.SelOn || overlay.SelPaintId != commandId)
			return;
		foreach (ref readonly var r in overlay.SelRects.AsSpan(0, overlay.SelRectCount))
			Fill(r.X, r.Y, r.W, r.H, SelfEditGeometry.SelectionColor, scale, to);
	}

	/// <summary>Adds the caret of the focused self-editable field, when it goes on this command: the field's text, else
	/// its rectangle.</summary>
	public static void Caret(SelfEditOverlay overlay, uint commandId, Vector2 scale, List<UiQuad> to)
	{
		if (overlay.Active && overlay.CaretOn && overlay.CaretPaintId == commandId)
			Fill(overlay.CaretX, overlay.CaretY, overlay.CaretW, overlay.CaretH, overlay.CaretColor, scale, to);
	}

	/// <summary>Adds the selection, value and caret of a wrapped field, whose command has this box.</summary>
	/// <param name="scale">Physical pixels per layout unit.</param>
	public void Multiline(in MultilineText field, in TextFont font, UiColor color, in BoundingBox box, Vector2 scale, List<UiQuad> to)
	{
		if (measurer.Find(font.FontId) is not { } face)
			return;
		var text = field.Value ?? "";
		LineBreaker.Break(face, text, font.Size, 0, field.WrapWidth, TextWrapMode.Words, _lines);

		var (inkTop, inkHeight, _) = measurer.CaretMetrics(font.FontId, font.Size);
		var lineHeight = face.LineHeight(font.Size);
		var (x, y) = (MathF.Truncate(box.X), MathF.Truncate(box.Y));
		var right = field.WrapWidth > 0 ? x + field.WrapWidth : float.PositiveInfinity;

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
				var from = measurer.MeasureWidth(row[..Math.Clamp(field.SelStart - start, 0, row.Length)], font.FontId, font.Size);
				var end = measurer.MeasureWidth(row[..Math.Clamp(field.SelEnd - start, 0, row.Length)], font.FontId, font.Size);
				if (field.SelEnd >= next)
					end += SelfEditGeometry.NewlineStubWidth;
				if (SelfEditGeometry.SelectionSpan(x, from, end, x, right, out var left, out var width))
					Fill(left, y + i * lineHeight + inkTop, width, inkHeight, SelfEditGeometry.SelectionColor, scale, to);
			}

		var colors = new TextSpanCursor();
		for (var i = 0; i < _lines.Count; i++)
			Run(face, text, _lines[i].Start, _lines[i].Start + _lines[i].Length, font.Size, 0,
				new Vector2(x, y + i * lineHeight + face.Ascent(font.Size)), scale, color, default, ref colors, to);

		if (field.CaretOn && SelfEditGeometry.CaretX(x, field.CaretX, x, right, out var caret))
			Fill(caret, y + field.CaretY, SelfEditGeometry.CaretWidth, field.CaretH, color, scale, to);
	}

	/// <summary>The glyphs of a line, from the pen <paramref name="at"/> on its baseline: advances as in
	/// <see cref="LineBreaker"/>.</summary>
	private void Run(Font font, ReadOnlySpan<char> text, int start, int end, float size, float letterSpacing, Vector2 at, Vector2 scale,
		UiColor color, ReadOnlySpan<TextSpan> spans, ref TextSpanCursor colors, List<UiQuad> to)
	{
		var baseline = MathF.Round(at.Y * scale.Y);
		var (width, previous) = (0f, -1);
		for (var i = start; i < end;)
		{
			Rune.DecodeFromUtf16(text[i..], out var rune, out var count);
			var glyph = font.Glyph(rune.Value);
			if (previous >= 0)
				width += letterSpacing + font.Kerning(previous, glyph, size);
			var ink = colors.TryColor(spans, i, out var own) ? own : color;
			if (ink.IsVisible && atlas.TryGet(font, glyph, size * scale.Y, out var slot))
			{
				var min = new Vector2(MathF.Round((at.X + width) * scale.X) + slot.Left, baseline + slot.Top);
				to.Add(new UiQuad
				{
					Rect = new Rect { Min = min, Max = min + new Vector2(slot.QuadWidth, slot.QuadHeight) },
					Texels = new Rect { Min = new Vector2(slot.X, slot.Y), Max = new Vector2(slot.X + slot.Width, slot.Y + slot.Height) },
					Color = ink,
					Page = slot.Page,
				});
			}
			width += font.Advance(glyph, size);
			previous = glyph;
			i += count;
		}
	}

	/// <summary>A flat rectangle on whole pixels, one at least.</summary>
	private static void Fill(float x, float y, float width, float height, UiColor color, Vector2 scale, List<UiQuad> to)
	{
		var min = new Vector2(MathF.Round(x * scale.X), MathF.Round(y * scale.Y));
		var size = new Vector2(MathF.Max(1, MathF.Round(width * scale.X)), MathF.Max(1, MathF.Round(height * scale.Y)));
		to.Add(new UiQuad { Rect = new Rect { Min = min, Max = min + size }, Color = color });
	}
}
