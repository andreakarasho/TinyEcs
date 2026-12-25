using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Text, selections and carets, from entities to pixels.</summary>
public sealed class UiTextPaintTests : UiScene
{
	private static readonly Font Roboto = FontTests.Roboto;

	// The text lies in the width of the node.
	private static EntityView Label(EntityView node, string text, ushort size = 20, UiColor? color = null)
		=> node.Set(new Text(text)).Set(new TextFont { Size = size }).Set(new TextColor(color ?? White));

	private float Width(string text, ushort size = 20) => new FontTextMeasurer(_h.App.GetResource<UiFontRegistry>()).MeasureWidth(text, 0, size);

	// The pixels that are not black: left, top, right and bottom, these two exclusive.
	private (int Left, int Top, int Right, int Bottom) Ink(int top = 0, int bottom = 100, Func<Vector4, bool>? isInk = null)
	{
		isInk ??= p => p.X + p.Y + p.Z > 0;
		var ink = (Left: int.MaxValue, Top: int.MaxValue, Right: 0, Bottom: 0);
		for (var y = top; y < bottom; y++)
			for (var x = 0; x < 100; x++)
				if (isInk(At(x, y)))
					ink = (Math.Min(ink.Left, x), Math.Min(ink.Top, y), Math.Max(ink.Right, x + 1), Math.Max(ink.Bottom, y + 1));
		return ink;
	}

	// How many lines have ink, of lines this high.
	private int Lines(int top, int height) => Enumerable.Range(0, (100 - top) / height).Count(i => Ink(top + i * height, top + (i + 1) * height).Right > 0);

	private RenderCommand Command(RenderCommandType type) => Assert.Single(_h.App.GetResource<UiRenderCommands>().Span.ToArray(), c => c.CommandType == type);

	// The white glyph as it was rasterised, with its pen there, over a colour from a row on.
	private void IsGlyph(char c, float px, int penX, int baseline, UiColor? under = null, int from = 0)
	{
		Roboto.Rasterize(Roboto.Glyph(c), px, out var bitmap);
		for (var y = Math.Max(0, from - baseline - bitmap.Top); y < bitmap.Height; y++)
			for (var x = 0; x < bitmap.Width; x++)
				Near(Vector4.Lerp(Of(under ?? Black), Of(White), bitmap.Coverage[y * bitmap.Width + x] / 255f), At(penX + bitmap.Left + x, baseline + bitmap.Top + y));
	}

	private Vector4[] Picture() => [.. Enumerable.Range(0, 100 * 100).Select(i => At(i % 100, i / 100))];

	[GpuFact]
	public void LinesUnderAndThroughTheLettersAndAColourBehindThem()
	{
		Start(size: 100);
		// A space has no ink: only what is added shows.
		var label = Label(Node(10, 10, 80, 60), " \n   \n\nH", 20, White).Set(new Underline());
		label.Get<UiNode>().Width = Val.Px(80);
		Frames();
		var (first, second) = ((int)MathF.Round(Width(" ")), (int)MathF.Round(Width("   ")));
		var (top, thick) = Roboto.Underline(20);
		Assert.InRange(top, 0.5f, 4);
		Assert.InRange(thick, 0.5f, 2);
		var baseline = (int)MathF.Floor(10 + Roboto.Ascent(20) + 0.5f);
		var (from, to) = (baseline + (int)MathF.Round(top), baseline + (int)MathF.Round(top) + Math.Max(1, (int)MathF.Round(thick)));
		Assert.Equal((10, from, 10 + first, to), Ink(10, 30));
		Assert.Equal((10, from + 20, 10 + second, to + 20), Ink(30, 50));
		Assert.Equal(0, Ink(50, 70).Right);
		Is(White, (10, from), (10 + first - 1, from));

		label.Unset<Underline>().Set(new Strikethrough());
		Frames();
		var struck = (int)MathF.Round(Roboto.Strikethrough(20).Top);
		Assert.InRange(struck, -(int)Roboto.CapHeight(20), -3);
		Assert.Equal((10, baseline + struck, 10 + first), Ink(10, 30) is var (l, t, r, _) ? (l, t, r) : default);

		// Colours of their own; the background fills each line, without a gap between them.
		label.Set(new Underline()).Set(new UnderlineColor(Green)).Set(new StrikethroughColor(Red)).Set(new TextBackgroundColor(Blue));
		Frames();
		Is(Green, (10, from), (10 + second - 1, from + 20));
		Is(Red, (10, baseline + struck));
		Is(Blue, (10, 10), (10, 29), (10, 30), (10 + second - 1, 49));
		Is(Black, (10 + first, 29), (10 + second, 40), (10, 9), (10, 55));
		label.Unset<TextBackgroundColor>().Unset<Underline>().Unset<Strikethrough>().Unset<UnderlineColor>().Unset<StrikethroughColor>().Set(new Text(" "));
		Frames();
		Assert.Equal(0, Ink().Right);
	}

	[GpuFact]
	public void TheLineIsBelowTheLettersOrOverThemAndIsInTheShadow()
	{
		Start(size: 100);
		var label = Label(Node(10, 10, 80, 60), "gH", 40, White).Set(new Underline()).Set(new UnderlineColor(Red)).Set(new Strikethrough()).Set(new StrikethroughColor(Green))
			.Set(new TextShadow { Offset = new(0, 40), Color = Blue });
		Frames();
		var baseline = (int)MathF.Floor(10 + Roboto.Ascent(40) + 0.5f);
		var (under, through) = (baseline + (int)MathF.Round(Roboto.Underline(40).Top), baseline + (int)MathF.Round(Roboto.Strikethrough(40).Top));
		var width = (int)Width("gH", 40);
		var row = Enumerable.Range(10, width).Select(x => At(x, under)).ToArray();
		Assert.Contains(Of(Red), row);
		Assert.Contains(Of(White), row);
		Assert.All(Enumerable.Range(10, width), x => Assert.Equal(Of(Green), At(x, through)));
		Assert.All(Enumerable.Range(10, width), x => Assert.Equal(Of(Blue), At(x, through + 40)));
		Assert.All(Enumerable.Range(10, width), x => Assert.Equal(Of(Blue), At(x, under + 40)));
	}

	[GpuTheory]
	[InlineData(TextAlignment.Center)]
	[InlineData(TextAlignment.Right)]
	public void TheLinesLieWhereTheTextDoes(TextAlignment alignment)
	{
		Start(size: 100);
		var label = Label(Node(10, 10, 80, 60), "HHH H", 20, White).Set(new TextJustify(alignment));
		Frames();
		var ink = Ink();
		label.Set(new Underline()).Set(new UnderlineColor(Red));
		Frames();
		var line = Ink(isInk: p => p.X > 200 && p.Y < 50);
		Assert.InRange(ink.Left - line.Left, 0, 3);
		Assert.InRange(line.Right - ink.Right, 0, 3);
	}

	// Roboto has no letters that go from right to left, but U+202E turns those it has.
	[GpuFact]
	public void TextFromRightToLeft()
	{
		Start(size: 100);
		var label = Label(Node(5, 5, 90, 60), "(H L)\nIH", 20, Red);
		label.Set(new TextSpans { Spans = [new() { Start = 1, Length = 1, Color = Green }] }).Set(new TextShadow { Offset = new(3, 2), Color = Blue });
		Frames();
		var expected = Picture();
		label.Set(new Text("\u202E(L H)\n\u202EHI")).Set(new TextSpans { Spans = [new() { Start = 4, Length = 1, Color = Green }] });
		Frames();
		Assert.Equal(expected, Picture());
	}

	[GpuFact]
	public void TheLettersOfAFieldStandAsTheyAreStored()
	{
		// As its caret takes them to be.
		Start(size: 100);
		var label = Label(Node(5, 5, 90, 60), "HI L", 20, Red);
		Frames();
		var expected = Picture();
		label.Set(new Text("\u202EHI L"));
		Frames();
		Assert.NotEqual(expected, Picture());
		label.Set(new TextInput());
		Frames();
		Assert.Equal(expected, Picture());
	}

	[GpuFact]
	public void AShadowIsTheTextMovedAndUnderIt()
	{
		Start(size: 100);
		_h.App.GetResource<UiZoom>().Value = 2;
		var label = Label(Node(5, 5, 40, 20), "Hg", 14, Red);
		// Spans colour the text, not its shadow.
		label.Set(new TextSpans { Spans = [new() { Length = 1, Color = Green }] });
		Frames();
		var plain = new Vector4[100, 100];
		for (var y = 0; y < 100; y++)
			for (var x = 0; x < 100; x++)
				plain[x, y] = At(x, y);

		label.Set(new TextShadow { Offset = new(3, 2), Color = Blue });
		Frames();
		var differ = 0;
		for (var y = 4; y < 100; y++)
		{
			for (var x = 6; x < 100; x++)
			{
				var (over, under) = (plain[x, y], plain[x - 6, y - 4]);
				var (a, b) = ((over.X + over.Y) / 255, (under.X + under.Y) / 255);
				Near(new(over.X, over.Y, b * (1 - a) * 255, 255), At(x, y), 2);
				differ += b > 0 && a == 0 ? 1 : 0;
			}
		}
		Assert.InRange(differ, 20, 1000);
	}

	[GpuFact]
	public void TextPaintsInsideItsBox()
	{
		Start();
		Label(Node(10, 20, 80, 40), "Hgp");
		Frames();
		var box = Command(RenderCommandType.Text).BoundingBox;
		var ink = Ink();
		Assert.InRange(ink.Left, 10, 13);
		Assert.InRange(ink.Right, 10 + box.Width - 4, 10 + box.Width + 1);
		Assert.InRange(ink.Top, 20, 25);
		Assert.InRange(ink.Bottom, 37, 41);
		// Texel for pixel.
		IsGlyph('H', 20, 10, 20 + Ascent(20));
	}

	[GpuFact]
	public void ColourApplies()
	{
		Start();
		var under = Box(0, 50, 100, 50, Blue);
		Label(Node(10, 0, 80, 50), "H", 50, Red);
		Label(under, "H", 50, new UiColor(255, 255, 255, 128));
		Frames();
		// The bar of an H is wide and high enough to be all covered.
		var y = (int)(Roboto.Ascent(50) - Roboto.CapHeight(50) / 2);
		Is(Red, (10 + (int)(Width("H", 50) / 2), y));
		Near(new(128, 128, 255, 255), At((int)(Width("H", 50) / 2), 50 + y));
	}

	[GpuFact]
	public void RightAlignedInkTouchesTheRight()
	{
		Start();
		var node = Node(10, 10, 80, 60);
		(node.Get<UiNode>().FlexDirection, node.Get<UiNode>().AlignItems) = (FlexDirection.Column, AlignItems.Stretch);
		Label(node, "HHHH HHH\nH").Set(new TextJustify(TextAlignment.Right));
		Frames();
		foreach (var line in new[] { 10, 30, 50 })
			Assert.InRange(Ink(line, line + 20).Right, 86, 90);
		Assert.InRange(Ink(50, 70).Left, 74, 80);
	}

	[GpuFact]
	public void WrappedTextHasInkOnEachLine()
	{
		Start();
		Label(Node(10, 0, 50, 100), "HHH HHH HHH");
		Frames();
		Assert.Equal(3, Lines(0, 20));
		Assert.True(Ink().Right <= 60);
	}

	[GpuFact]
	public void NoWrapTextStaysOnOneLine()
	{
		Start();
		Label(Node(10, 0, 50, 100), "HHH HHH").Set(new TextWrap(TextWrapKind.None));
		Frames();
		Assert.Equal(1, Lines(0, 20));
		Assert.InRange(Ink().Right, 10 + Width("HHH HHH") - 4, 100);
	}

	[GpuFact]
	public void LineHeightMovesTheSecondLine()
	{
		Start();
		var label = Label(Node(10, 0, 80, 100), "H\nH");
		Frames();
		var (first, second) = (Ink(0, 20), Ink(20, 40));
		label.Set(new TextSpacing { LineHeight = 40 });
		Frames();
		Assert.Equal(first.Top + 10, Ink(0, 40).Top);
		Assert.Equal(second.Top + 30, Ink(40, 80).Top);
	}

	[GpuFact]
	public void TextSpansColourTheirRange()
	{
		Start();
		Label(Node(0, 0, 100, 40), "HHH").Set(new TextSpans { Spans = [new() { Start = 1, Length = 1, Color = Red }] });
		Frames();
		int first = (int)Width("H"), second = (int)Width("HH");
		var red = Ink(isInk: p => p is { X: > 0, Y: 0, Z: 0 });
		Assert.InRange(red.Left, first, first + 3);
		Assert.InRange(red.Right, second - 3, second + 1);
		Assert.InRange(Ink(isInk: p => p.Y > 0).Right, second + 3, 100);
	}

	[GpuFact]
	public void GlyphsAreRasterizedAtPhysicalSize()
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = 2;
		Label(Node(10, 5, 40, 20), "g");
		Frames();
		Assert.Equal(20, Command(RenderCommandType.Text).BoundingBox.Height);
		IsGlyph('g', 40, 20, 10 + Ascent(40));
	}

	[GpuFact]
	public void AtlasGrowsThenRefills()
	{
		static string Text(int frame) => new(Enumerable.Range(0, 24).Select(i => (char)('!' + (frame * 11 + i) % 90)).ToArray());
		Vector4[] Picture(int page, int frames)
		{
			Start(largestGlyphPage: page);
			var label = Label(Node(0, 0, 100, 100), "");
			for (var i = 0; i < frames; i++)
			{
				label.Set(new Text(Text(i)));
				_h.Frame();
			}
			Assert.Empty(_h.Errors);
			var picture = Enumerable.Range(0, 100 * 100).Select(i => At(i % 100, i / 100)).ToArray();
			Assert.Contains(new(255, 255, 255, 255), picture);
			_h.Dispose();
			return picture;
		}
		// The pages are full in each frame, and emptied before the next.
		for (var frames = 1; frames < 8; frames++)
			Assert.Equal(Picture(4096, frames), Picture(64, frames));
	}

	[GpuFact]
	public void MissingFontDrawsNothingAndIsReportedOnce()
	{
		Start();
		Label(Node(10, 10, 80, 20), "Hello").Set(new TextFont { FontId = 7, Size = 20 });
		Label(Node(10, 50, 80, 20), "H");
		for (var i = 0; i < 4; i++)
			_h.Frame();
		Assert.Equal(0, Ink(0, 50).Right);
		Assert.True(Ink(50, 70).Right > 0);
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(nameof(UiRenderPlugin), source);
		Assert.Contains("id 7", error.Message);
	}

	[GpuFact]
	public void MissingGlyphDrawsTheBox()
	{
		Start();
		Label(Node(10, 10, 80, 40), "\u4e2d", 40);
		Frames();
		var ink = Ink();
		Assert.True(ink.Right - ink.Left > 5 && ink.Bottom - ink.Top > 20, $"{ink}");
		// Hollow, and nothing else than a box.
		Assert.Equal(0, At((ink.Left + ink.Right) / 2, (ink.Top + ink.Bottom) / 2).X);
		Assert.All(Enumerable.Range(ink.Left + 1, ink.Right - ink.Left - 2), x => Assert.True(At(x, ink.Top).X > 0));
	}

	// ── fields ──────────────────────────────────────────────────────────────

	private ActiveTextEdit Edit => _h.App.GetResource<ActiveTextEdit>();

	// A field in one entity, focused, with this selected and the caret at its end.
	private EntityView Field(EntityView field, string text, int from, int to)
	{
		if (!_h.App.IsPluginAdded<UiTextEditPlugin>())
			_h.App.AddPlugin(new UiTextEditPlugin());
		Edit.CaretBlinkHold = true;
		field.Set(new Text(text)).Set(new TextFont { Size = 20 }).Set(new TextColor(White)).Set(new TextWrap(TextWrapKind.None))
			.Set(new TextInput()).Set(new EditableText()).Set(new Interaction());
		Focus(field.ID, from, to);
		return field;
	}

	private void Focus(ulong field, int from, int to)
	{
		_h.App.GetResource<InputFocus>().Entity = field;
		Frames();
		(Edit.State.SelectStart, Edit.State.SelectEnd, Edit.State.Cursor) = (from, to, to);
		Frames();
	}

	private static UiColor Selected(UiColor under)
	{
		var over = SelfEditGeometry.SelectionColor;
		var mixed = Vector3.Lerp(new(under.R, under.G, under.B), new(over.R, over.G, over.B), over.A / 255);
		return new(mixed.X, mixed.Y, mixed.Z);
	}

	private static int Ascent(float px) => (int)MathF.Round(Roboto.Ascent(px));

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void SelectionIsUnderTheGlyphsAndCaretOver(bool withBackground)
	{
		Start();
		var field = withBackground ? Box(10, 10, 80, 24, Blue) : Node(10, 10, 80, 24);
		Field(field, "HH", 0, 2);
		var under = withBackground ? Blue : Black;
		IsGlyph('H', 20, 10, 10 + Ascent(20), Selected(under), from: 15);
		Is(under, (80, 20));

		// The caret covers the letter it stands on.
		_h.App.GetWorld().Set(field.ID, new TextColor(Red));
		Focus(field.ID, 1, 1);
		var caret = _h.App.GetResource<SelfEditOverlay>();
		Is(Red, ((int)MathF.Round(caret.CaretX), (int)caret.CaretY + 1), ((int)MathF.Round(caret.CaretX) + 1, (int)(caret.CaretY + caret.CaretH) - 1));
	}

	// Letter for letter: at a quarter each pixel has its place, and the letters are made anew nowhere.
	[GpuFact]
	public void SelectionAndCaretTurnWithTheirField()
	{
		Vector4[] Paint(float rotation)
		{
			Start();
			var field = Box(10, 38, 80, 24, Blue).Set(UiTransform.FromRotation(rotation));
			Field(field, "HH", 0, 1);
			var picture = Picture();
			_h.Dispose();
			return picture;
		}
		var (upright, turned) = (Paint(0), Paint(MathF.PI / 2));
		var selected = Selected(Blue);
		Assert.Contains(upright, p => Vector4.Distance(p, new(selected.R, selected.G, selected.B, 255)) < 2);
		for (var y = 0; y < 100; y++)
		for (var x = 0; x < 100; x++)
			Assert.True(Vector4.Distance(upright[y * 100 + x], turned[x * 100 + 99 - y]) < 8, $"({x}, {y}): {upright[y * 100 + x]}, turned {turned[x * 100 + 99 - y]}");
	}

	// A field's gradients and image are painted after its background.
	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void SelectionIsOverAllThatFillsItsField(bool withImage)
	{
		Start();
		var field = Box(10, 10, 80, 24, Red);
		field.Set(new UiGradient { Value = [new Gradient { Stops = [(0, Blue), (1, Blue)] }] });
		if (withImage)
			field.Set(new UiImage { ImageData = _h.Images.Add(Image.FromPixels(1, 1, [0, 255, 0, 128])), Tint = White });
		var under = withImage ? new UiColor(0, 128, 127) : Blue;
		Field(field, "HH", 0, 2);
		IsGlyph('H', 20, 10, 10 + Ascent(20), Selected(under), from: 15);
		Is(under, (80, 20));
		// Without a selection there is none.
		Focus(field.ID, 2, 2);
		IsGlyph('H', 20, 10, 10 + Ascent(20), under, from: 15);
	}

	[GpuTheory]
	[InlineData(1)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	public void CaretXMatchesThePrefixWidth(float zoom)
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = zoom;
		var field = Field(Node(5, 5, 60, 24), "", 0, 0);
		// Letters of no ink in the way of the caret.
		foreach (var text in new[] { "", " ", "    " })
		{
			_h.App.GetWorld().Set(field.ID, new Text(text));
			Focus(field.ID, text.Length, text.Length);
			var ink = Ink();
			Assert.Equal((5 + Width(text)) * zoom, ink.Left, 1f);
			Assert.Equal(2 * zoom, ink.Right - ink.Left, 0.5f);
		}

		// Between the letters: the first ends before it, the second begins after it.
		_h.App.GetWorld().Set(field.ID, new Text("HH"));
		Focus(field.ID, 1, 1);
		var top = (int)MathF.Round((5 + Roboto.Ascent(20)) * zoom) + 2; // under the letters
		var bar = Ink(top, top + 1);
		Assert.Equal((5 + Width("H")) * zoom, bar.Left, 1f);
	}

	private const string Wrapped = "HHH HHH\nHHH";

	private ulong Multiline(EntityView frame, string text, int wrap)
	{
		if (!_h.App.IsPluginAdded<UiTextEditPlugin>())
			_h.App.AddPlugin(new UiTextEditPlugin());
		Edit.CaretBlinkHold = true;
		ulong glyph = 0;
		_h.App.AddSystem((Commands c, Res<ActiveTextEdit> edit) =>
		{
			glyph = UiTextField.Spawn(c, edit.Value.Measurer, c.Entity(frame.ID), new UiTextFieldOptions
			{
				Font = new TextFont { Size = 20 }, Color = White, Initial = text, Multiline = true, WrapWidth = wrap,
			});
		}).InStage(Stage.Startup).Build();
		Frames();
		return glyph;
	}

	[GpuFact]
	public void MultilineFieldPaintsValueSelectionAndCaret()
	{
		Start();
		var glyph = Multiline(Node(10, 10, 60, 80), Wrapped, 50);
		Assert.Equal(3, Lines(10, 20));
		IsGlyph('H', 20, 10, 10 + 20 + Ascent(20));

		// The second line is selected, the caret at its end.
		Focus(glyph, 4, 7);
		IsGlyph('H', 20, 10, 10 + Ascent(20));
		IsGlyph('H', 20, 10, 10 + 20 + Ascent(20), Selected(Black), from: 10 + 20 + 5);
		IsGlyph('H', 20, 10, 10 + 40 + Ascent(20));
		var caret = 10 + (int)MathF.Round(Width("HHH"));
		Is(White, (caret, 10 + 20 + 6), (caret + 1, 10 + 20 + 17));
	}

	[GpuFact]
	public void MultilineFieldStaysInsideTheClipOfItsScrollContainer()
	{
		Start();
		var frame = Node(10, 10, 60, 30);
		frame.Get<UiNode>().OverflowY = Overflow.Scroll;
		frame.Set(new ScrollPosition());
		var glyph = Multiline(frame, Wrapped, 50);
		Focus(glyph, 0, Wrapped.Length);
		_h.App.GetWorld().Set(frame.ID, new ScrollPosition { OffsetY = 10 });
		Frames();
		var ink = Ink();
		Assert.True(ink.Top >= 10 && ink.Bottom <= 40, $"{ink}");
		// The second line is scrolled up by half a line.
		IsGlyph('H', 20, 10, 10 + 20 - 10 + Ascent(20), Selected(Black), from: 10 + 20 - 10 + 5);
	}

	// ── with the rest of the UI ─────────────────────────────────────────────

	[GpuFact]
	public void TextIsPaintedInTheOrderOfTheCommands()
	{
		Start();
		var y = (int)(Roboto.Ascent(50) - Roboto.CapHeight(50) / 2);
		var x = (int)(Width("H", 50) / 2);
		Label(Node(0, 0, 50, 50), "H", 50, Red);
		Box(x, 0, 2, 50, Green);
		Label(Node(0, 0, 50, 50), "H", 50, new UiColor(0, 0, 255, 128));
		Frames();
		Near(new(127, 0, 128, 255), At(x - 3, y));
		Near(new(0, 127, 128, 255), At(x, y));
	}

	[GpuFact]
	public void TextIsCutByItsClip()
	{
		Start();
		var clip = Node(10, 10, 20, 12);
		Clip(clip);
		Label(Child(clip, 80, 20), "HHHHH").Set(new TextWrap(TextWrapKind.None));
		Frames();
		var ink = Ink();
		Assert.Equal((30, 22), (ink.Right, ink.Bottom));
		Assert.InRange(ink.Left, 10, 13);
	}

	// Moved by whole pixels or not, its letters stay where they are in it.
	[GpuTheory]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	public void TextAndImagesMoveWithTheirWindow(float zoom)
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = zoom;
		var image = _h.Images.Add(Image.FromPixels(2, 1, [255, 0, 0, 255, 0, 255, 0, 255]));
		var window = Box(0, 0, 41, 33, Blue);
		Label(Child(window, 30, 14), "Hi", 11);
		Child(window, 9, 7).Set(new UiImage { ImageData = image });
		Vector4[]? first = null;
		for (var at = 2; at < 9; at++)
		{
			(window.Get<UiNode>().Left, window.Get<UiNode>().Top) = (Val.Px(at), Val.Px(at * 2));
			window.Set(window.Get<UiNode>());
			Frames();
			var ink = Ink();
			var (width, height) = ((int)(41 * zoom) - 1, (int)(33 * zoom) - 1);
			var picture = Enumerable.Range(0, width * height).Select(i => At(ink.Left + i % width, ink.Top + i / width)).ToArray();
			Assert.Contains(new(255, 0, 0, 255), picture);
			Assert.Equal(first ??= picture, picture);
		}
	}

	[GpuFact]
	public void HostileTextLeavesTheRest()
	{
		Start();
		var rest = Rest();
		foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 3e38f })
		{
			Label(Node(bad, 10, 40, 20), "bad", 12);
			Label(Node(10, 10, bad, 20), "bad", 12).Set(new TextSpacing { LineHeight = bad, Letters = bad });
			Label(Node(10, -bad, 40, bad), "bad", 12).Set(new TextJustify(TextAlignment.Right));
		}
		Frames(3);
		IsUnchanged(rest);

		// Far larger than the output.
		Label(Node(10, 10, 40, 20), "bad", ushort.MaxValue);
		Frames();
		IsSound();
	}
}
