using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>How a <see cref="Text2d"/> is laid out, without a GPU.</summary>
public class Text2dLayoutTests
{
	private readonly App _app = new(ThreadingMode.Single);
	private readonly List<Exception> _errors = [];
	private readonly Handle<Font> _font;

	public Text2dLayoutTests()
	{
		_app.SetErrorHandler((_, error) => _errors.Add(error));
		Text2dPlugin.AddBounds(_app);
		_font = _app.GetResource<Assets<Font>>().Add(FontTests.Roboto);
	}

	private EntityView Spawn(string value) => _app.GetWorld().Entity().Set(new Text2d(value) { Font = _font });

	private static (Vector2 Min, Vector2 Max) Bounds(EntityView entity) => (entity.Get<Bounds2d>().Min, entity.Get<Bounds2d>().Max);

	private static float Width(string text)
	{
		var lines = new List<TextLine>();
		LineBreaker.Break(FontTests.Roboto, text, 20, 0, 0, lines);
		return lines[0].Width;
	}

	[Fact]
	public void DefaultsAreThoseOfBevy()
	{
		var text = new Text2d("a");
		Assert.Equal(("a", 20f, Color.White, Justify.Left), (text.Value, text.FontSize, text.Color, text.Justify));
		var entity = Spawn("a");
		_app.Update();
		Assert.Equal(Anchor.Center, entity.Get<Anchor>());
		Assert.Equal(Vector3.One, entity.Get<Transform>().Scale);
		Assert.True(entity.Has<GlobalTransform>() && entity.Has<ViewVisibility>());
	}

	[Fact]
	public void BoxIsAsLargeAsTheText()
	{
		var entity = Spawn("Hello\na");
		_app.Update();
		var size = new Vector2(Width("Hello"), 40);
		Assert.Equal(size, entity.Get<TextLayoutInfo>().Size);
		Assert.Equal((-size / 2, size / 2), Bounds(entity));

		entity.Get<Anchor>() = Anchor.TopLeft;
		entity.Get<Text2d>().Value = "a";
		_app.Update();
		Assert.Equal((new(0, -20), new(Width("a"), 0)), Bounds(entity));
	}

	[Fact]
	public void TextWrapsInItsBounds()
	{
		var entity = Spawn("hello world").Set(new TextBounds { Width = Width("hello world") - 1 }).Set(Anchor.BottomLeft);
		_app.Update();
		Assert.Equal(2, entity.Get<TextLayoutInfo>().Count);
		// As wide as the bounds say, not as the text.
		Assert.Equal((Vector2.Zero, new(Width("hello world") - 1, 40)), Bounds(entity));

		// Without a width it does not.
		entity.Get<TextBounds>().Width = null;
		_app.Update();
		Assert.Equal((Vector2.Zero, new(Width("hello world"), 20)), Bounds(entity));
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(-5, 0)]
	[InlineData(1, 1)]
	[InlineData(20, 1)]
	[InlineData(21, 2)]
	[InlineData(float.PositiveInfinity, 3)]
	[InlineData(float.NaN, 3)]
	public void LinesBelowTheBoundsAreLeftOut(float height, int lines)
	{
		var entity = Spawn("a\nb\nc").Set(new TextBounds { Height = height });
		_app.Update();
		Assert.True(float.IsFinite(entity.Get<TextLayoutInfo>().Size.Y));
		Assert.Equal(lines, entity.Get<TextLayoutInfo>().Count);
	}

	[Theory]
	[InlineData(0f)]
	[InlineData(-1f)]
	[InlineData(float.NaN, 1)]
	[InlineData(float.PositiveInfinity, 1)]
	public void NoWidthIsALetterALine(float width, int lines = 3)
	{
		var entity = Spawn("abc").Set(new TextBounds { Width = width });
		_app.Update();
		Assert.Equal(lines, entity.Get<TextLayoutInfo>().Count);
		Assert.True(float.IsFinite(entity.Get<TextLayoutInfo>().Size.X));
	}

	// What is drawn, though Size is the box: a letter wider than it, and a line that begins in it.
	[Theory]
	[InlineData(Justify.Left, 0f, 1f)]
	[InlineData(Justify.Center, -0.5f, 0.5f)]
	[InlineData(Justify.Right, -1f, 0f)]
	[InlineData(Justify.Justified, 0f, 1f)]
	[InlineData(Justify.Start, 0f, 1f)]
	[InlineData(Justify.End, -1f, 0f)]
	public void BoundsReachAroundWhatIsDrawn(Justify justify, float left, float right)
	{
		var entity = Spawn("W\nlonger").Set(new TextBounds { Width = 0, Height = 1 }).Set(Anchor.TopLeft);
		entity.Get<Text2d>().Justify = justify;
		_app.Update();
		Assert.Equal(new(0, 1), entity.Get<TextLayoutInfo>().Size);
		Assert.Equal((new(left * Width("W"), -20), new(right * Width("W"), 0)), Bounds(entity));
	}

	// Though sums of heights are rounded: a line that begins where the box ends is left out.
	[Fact]
	public void BoundsOfWholeLinesHaveNoneTooMany()
	{
		var entity = Spawn("a\nb\nc\nd\ne\nf\ng\nh\ni\nj").Set(new TextBounds());
		var wrong = new List<(float, int, int)>();
		for (var tenths = 40; tenths <= 640; tenths++)
		for (var lines = 1; lines <= 9; lines++)
		{
			entity.Get<Text2d>().FontSize = tenths * 0.1f;
			entity.Get<TextBounds>().Height = FontTests.Roboto.LineHeight(tenths * 0.1f) * lines;
			_app.Update();
			if (entity.Get<TextLayoutInfo>().Count != lines)
				wrong.Add((tenths * 0.1f, lines, entity.Get<TextLayoutInfo>().Count));
		}
		Assert.Empty(wrong);
	}

	[Fact]
	public void LinesLeftOutDoNotWidenIt()
	{
		var entity = Spawn("a\nmuch longer").Set(new TextBounds { Height = 20 });
		_app.Update();
		Assert.Equal(new(Width("a"), 20), entity.Get<TextLayoutInfo>().Size);
	}

	[Theory]
	[InlineData("", 20f)]
	[InlineData(null, 20f)]
	[InlineData("a", 0f)]
	[InlineData("a", -3f)]
	[InlineData("a", float.NaN)]
	[InlineData("a", float.PositiveInfinity)]
	public void NothingToWriteHasNoSize(string? value, float size)
	{
		var entity = Spawn(value!);
		entity.Get<Text2d>().FontSize = size;
		_app.Update();
		Assert.Equal((Vector2.Zero, 0), (entity.Get<TextLayoutInfo>().Size, entity.Get<TextLayoutInfo>().Count));
		Assert.Empty(_errors);
	}

	[Fact]
	public void TextWithoutAFontIsReportedOnce()
	{
		_app.GetWorld().Entity().Set(new Text2d("a"));
		_app.GetWorld().Entity().Set(new Text2d("b"));
		_app.Update();
		_app.Update();
		Assert.Contains("no Font", Assert.Single(_errors).Message);
	}

	// As an image that is not there yet.
	[Fact]
	public void RemovedFontIsNoError()
	{
		var entity = Spawn("a");
		_app.Update();
		_app.GetResource<Assets<Font>>().Remove(_font);
		_app.Update();
		Assert.Equal(Vector2.Zero, entity.Get<TextLayoutInfo>().Size);
		Assert.Empty(_errors);
	}

	private EntityView Child(EntityView parent, Text2dSpan span)
	{
		var child = _app.GetWorld().Entity().Set(span);
		parent.AddChild(child.ID);
		return child;
	}

	/// <summary>The letters of a text with its spans, and where each run ends, with its size.</summary>
	private (string Letters, (int, float)[] Runs) Written(EntityView entity)
	{
		var (lines, info) = (_app.GetResource<TextLines>(), entity.Get<TextLayoutInfo>());
		return (string.Concat(lines.Letters.Skip(info.FirstLetter).Take(info.Letters)), [.. lines.Runs.Skip(info.FirstRun).Take(info.Runs).Select(run => (run.End, run.FontSize))]);
	}

	[Fact]
	public void SpansGoOnWithTheText()
	{
		var before = Spawn("before");
		var text = Spawn("one ");
		var two = Child(text, new("two ") { FontSize = 40 });
		Child(two, new("of two "));
		Child(two, new("small") { FontSize = 10 });
		_app.GetWorld().Entity().Set(new Transform()); // no span, and one that is a text
		text.AddChild(_app.GetWorld().Entity().Set(new Transform()).ID);
		var own = Spawn("own");
		own.Set(new Text2dSpan("both"));
		text.AddChild(own.ID);
		Child(text, new("\nthree"));
		_app.Update();
		Assert.Equal("before", Written(before).Letters);
		Assert.Equal("own", Written(own).Letters);
		var (letters, runs) = Written(text);
		Assert.Equal("one two of two small\nthree", letters);
		Assert.Equal([(4, 20f), (8, 40f), (15, 40f), (20, 10f), (26, 20f)], runs);
		var width = Width("one ") + 2 * Width("two of two ") + Width("small") / 2;
		Assert.Equal(width, text.Get<TextLayoutInfo>().Size.X, 0.01f);
		Assert.Equal(60, text.Get<TextLayoutInfo>().Size.Y, 0.01f);

		// Written in place, and gone.
		two.Get<Text2dSpan>().Value = "2";
		two.Get<Text2dSpan>().FontSize = null;
		_app.Update();
		Assert.Equal("one 2of two small\nthree", Written(text).Letters);
		Assert.Equal((20f, 20f), (Written(text).Runs[1].Item2, Written(text).Runs[2].Item2));
		two.Delete();
		_app.Update();
		Assert.Equal("one \nthree", Written(text).Letters);
		Assert.Empty(_errors);
	}

	[Fact]
	public void SpansWrapWithTheText()
	{
		var text = Spawn("aa ").Set(new TextBounds { Width = Width("aa bb") + 1, Height = 70 });
		Child(text, new("bb cc") { FontSize = 20 });
		Child(text, new(" dd ee") { FontSize = 30 });
		_app.Update();
		// "aa bb", "cc" with "dd" if it fits, and so on: no line is wider than the bounds.
		var lines = _app.GetResource<TextLines>().All;
		Assert.All(lines, line => Assert.True(line.Width <= Width("aa bb") + 1));
		Assert.Equal(["aa bb", "cc", "dd"], lines.Select(line => Written(text).Letters.Substring(line.Start, line.Length)));
		Assert.Equal([20f, 20f, 30f], lines.Select(line => line.Height)); // the fourth begins at 70
	}

	[Fact]
	public void SpanWithoutATextOrASize()
	{
		var text = Spawn("");
		Child(text, new(null!));
		Child(text, new("a") { FontSize = 0 });
		Child(text, default);
		_app.Update();
		Assert.Equal((Vector2.Zero, 0), (text.Get<TextLayoutInfo>().Size, text.Get<TextLayoutInfo>().Count));
		Child(text, new("b"));
		_app.Update();
		Assert.Equal(new Vector2(Width("b"), 20), text.Get<TextLayoutInfo>().Size);
		// One alone is nothing.
		_app.GetWorld().Entity().Set(new Text2dSpan("alone"));
		_app.Update();
		Assert.Empty(_errors);
	}

	[Fact]
	public void FontOfASpan()
	{
		var fonts = _app.GetResource<Assets<Font>>();
		var heavy = fonts.Add(FontTests.Roboto.Heavier());
		// Its own text needs none when it has no letters.
		var text = _app.GetWorld().Entity().Set(new Text2d(""));
		var span = Child(text, new("a") { Font = heavy });
		Child(span, new("b"));
		_app.Update();
		Assert.Empty(_errors);
		Assert.All(_app.GetResource<TextLines>().Runs, run => Assert.Equal(heavy, run.Handle));
		Assert.Equal(2, _app.GetResource<TextLines>().Runs.Count);
		// All waits for a font that is not there, and nothing of it is left.
		var other = Spawn("other");
		fonts.Remove(heavy);
		text.Get<Text2d>() = new("c") { Font = _font };
		_app.Update();
		Assert.Equal((0, "other"), (text.Get<TextLayoutInfo>().Count, Written(other).Letters));
		Assert.Equal((5, 1), (_app.GetResource<TextLines>().Letters.Count, _app.GetResource<TextLines>().Runs.Count));
		Assert.Empty(_errors);
		Child(text, new("d") { Font = default(Handle<Font>) });
		_app.Update();
		_app.Update();
		Assert.Contains("no Font", Assert.Single(_errors).Message);
	}

	[Fact]
	public void BoundsAreOrdered()
	{
		Mesh2dPlugin.AddBounds(_app);
		SpritePlugin.AddBounds(_app);
		Assert.Empty(_app.FindAmbiguities());
	}

	[Theory]
	[InlineData(20f, 20f)]
	[InlineData(22.5f, 22.5f)]
	[InlineData(27.4f, 27.5f)]
	[InlineData(65f, 64f)]
	[InlineData(500f, 496f)]
	[InlineData(5000f, 512f)]
	[InlineData(0f, 0f)]
	public void SizesInTheAtlasAreFew(float pixels, float expected) => Assert.Equal(expected, Text2dDrawer.GlyphSize(pixels));
}

/// <summary>Text on the GPU. The target is 64x64 with its centre at the origin; 1 unit is 1 pixel.</summary>
public class Text2dDrawTests : IDisposable
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255);

	private RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	private Handle<Font>? _font;

	private EntityView Spawn(Text2d text, Transform? at = null)
	{
		text.Font = _font ??= _h.App.GetResource<Assets<Font>>().Add(FontTests.Roboto);
		return _h.App.GetWorld().Entity().Set(at ?? new()).Set(text);
	}

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private int[] Reds() => Enumerable.Range(0, 64 * 64).Select(i => _h.Pixel(i % 64, i / 64).R).ToArray();

	/// <summary>The pixels that are not black.</summary>
	private (int Left, int Top, int Right, int Bottom) Ink()
	{
		var ink = Enumerable.Range(0, 64 * 64).Where(i => _h.Pixel(i % 64, i / 64) != Black).ToArray();
		Assert.NotEmpty(ink);
		return (ink.Min(i => i % 64), ink.Min(i => i / 64), ink.Max(i => i % 64) + 1, ink.Max(i => i / 64) + 1);
	}

	private static int Srgb(float linear) => (int)MathF.Round(255 * (linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f));

	/// <summary>That each pixel has what the font gives for a letter of this size, with its box at some whole pixel.</summary>
	private void IsSharp(char letter, float size)
	{
		Assert.True(FontTests.Roboto.Rasterize(FontTests.Roboto.Glyph(letter), size, out var expected));
		var (left, top, right, bottom) = Ink();
		// The outermost pixels may be too faint to be seen.
		var found = false;
		for (var x = right - expected.Width; x <= left && !found; x++)
			for (var y = bottom - expected.Height; y <= top && !found; y++)
				found = Enumerable.Range(0, 64 * 64).All(i =>
				{
					var (u, v) = (i % 64 - x, i / 64 - y);
					var coverage = u >= 0 && v >= 0 && u < expected.Width && v < expected.Height ? expected.Coverage[v * expected.Width + u] : 0;
					return Math.Abs(_h.Pixel(i % 64, i / 64).R - Srgb(coverage / 255f)) <= 3;
				});
		Assert.True(found, $"'{letter}' of {size} pixels is not as the font makes it");
	}

	[GpuTheory]
	[InlineData(1f, 1f, 0f, 0f)]
	// A window with a scale, or a camera that zooms.
	[InlineData(1.5f, 1f, 0f, 0f)]
	[InlineData(1.25f, 1f, 0f, 0f)]
	[InlineData(2f, 1f, 0f, 0f)]
	[InlineData(0.5f, 1f, 0f, 0f)]
	// The entity's own scale.
	[InlineData(1f, 2f, 0f, 0f)]
	[InlineData(2f, 0.75f, 0f, 0f)]
	// Between the pixels.
	[InlineData(1f, 1f, 3.3f, -5.6f)]
	[InlineData(1.5f, 1f, -2.4f, 1.1f)]
	public void LettersAreAsTheFontMakesThem(float zoom, float scale, float x, float y)
	{
		Frame();
		_h.Get<Projection>(_h.Camera).Scale = 1 / zoom;
		Spawn(new("R"), Transform.FromXY(x, y) with { Scale = new(scale) });
		Frame();
		IsSharp('R', 20 * zoom * scale);
	}

	[GpuFact]
	public void EachCameraHasItsOwnSize()
	{
		_h.Get<Camera>(_h.Camera).Viewport = new() { Width = 32, Height = 64 };
		var other = _h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black), new() { X = 32, Width = 32, Height = 64 });
		Frame();
		_h.Get<Projection>(other).Scale = 0.5f;
		Spawn(new("I"));
		Frame();
		int HeightOfInk(int from) => Enumerable.Range(0, 64).Count(y => Enumerable.Range(from, 32).Any(x => _h.Pixel(x, y).R > 100));
		Assert.True(FontTests.Roboto.Rasterize(FontTests.Roboto.Glyph('I'), 20, out var small));
		Assert.True(FontTests.Roboto.Rasterize(FontTests.Roboto.Glyph('I'), 40, out var large));
		Assert.InRange(HeightOfInk(0), small.Height - 1, small.Height);
		Assert.InRange(HeightOfInk(32), large.Height - 1, large.Height);
	}

	[GpuFact]
	public void LettersKeepTheirDistancesWhenTextMoves()
	{
		var text = Spawn(new("wave") { FontSize = 13.7f });
		Frame();
		int[] Shape()
		{
			var (left, top, right, bottom) = Ink();
			return [right - left, bottom - top, .. from y in Enumerable.Range(top, bottom - top) from x in Enumerable.Range(left, right - left) select _h.Pixel(x, y).R / 4];
		}
		var shape = Shape();
		for (var i = 0; i < 10; i++)
		{
			text.Get<Transform>().Translation.X += 0.27f;
			text.Get<Transform>().Translation.Y -= 0.13f;
			Frame();
			Assert.Equal(shape, Shape());
		}
	}

	[GpuFact]
	public void TurnedTextIsTurned()
	{
		Spawn(new("IIIII"), new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) });
		Frame();
		var (left, top, right, bottom) = Ink();
		Assert.InRange(right - left, 12, 17);
		Assert.InRange(bottom - top, 20, 40);
		// And as bright as upright, but for the edges.
		Assert.InRange(Reds().Max(), 200, 255);
	}

	// Without MSAA: the edges are smooth because of what the atlas has around the letter.
	[GpuFact]
	public void TurnedLettersHaveSmoothEdges()
	{
		_h.App.GetWorld().Entity(_h.Camera).Set(Msaa.Off);
		Spawn(new("I") { FontSize = 60 }, new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.1f) });
		Frame();
		Assert.InRange(Reds().Count(red => red is > 20 and < 235), 40, 400);
	}

	[GpuFact]
	public void MirroredTextIsMirrored()
	{
		var text = Spawn(new("L") { FontSize = 40 });
		Frame();
		var plain = Reds();
		text.Get<Transform>().Scale.X = -1;
		Frame();
		var mirrored = Reds();
		int Sum(int[] reds, int from) => Enumerable.Range(0, 64 * 64).Where(i => i % 64 / 32 == from).Sum(i => reds[i]);
		Assert.True(Sum(plain, 0) > Sum(plain, 1) * 1.2f && Sum(mirrored, 1) > Sum(mirrored, 0) * 1.2f);
	}

	[GpuFact]
	public void LinesAreJustified()
	{
		var text = Spawn(new("III\nI"));
		int[] LeftOf(Justify justify)
		{
			text.Get<Text2d>().Justify = justify;
			Frame();
			// Of the first line and of the second.
			return [.. new[] { 12, 32 }.Select(top => Enumerable.Range(0, 64).First(x => Enumerable.Range(top, 20).Any(y => _h.Pixel(x, y).R > 100)))];
		}
		var (left, center, right) = (LeftOf(Justify.Left), LeftOf(Justify.Center), LeftOf(Justify.Right));
		Assert.Equal((left[0], left[0]), (center[0], right[0]));
		Assert.Equal(left[0], left[1]);
		var step = FontTests.Roboto.Advance(FontTests.Roboto.Glyph('I'), 20);
		Assert.InRange(center[1] - left[1], step - 1, step + 1);
		Assert.InRange(right[1] - left[1], 2 * step - 1, 2 * step + 1);
		// Without lines that wrap there is nothing to widen.
		Assert.Equal([left, right, left], new[] { Justify.Start, Justify.End, Justify.Justified }.Select(LeftOf));
	}

	// Roboto has no letters that go from right to left, but U+202E turns those it has.
	[GpuFact]
	public void TextFromRightToLeft()
	{
		var text = Spawn(new("(H L)\nHI"));
		Child(text, new("L") { Color = Color.Srgb(1, 0, 0) });
		Frame();
		var (left, lines) = (Reds(), Words(12));
		text.Get<Text2d>().Value = "\u202E(L H)\n\u202E";
		foreach (var child in text.Get<Children>())
			_h.App.GetWorld().Entity(child).Get<Text2dSpan>() = new("L") { Color = Color.Srgb(1, 0, 0) };
		Child(text, new("IH"));
		Frame();
		Assert.Equal(lines, Words(12));
		Assert.Equal(left, Reds());
		Assert.Empty(_h.Errors);
	}

	// U+200F has no picture and says that its paragraph begins at the right.
	[GpuFact]
	public void StartIsAtTheRightWhereTextBeginsThere()
	{
		var text = Spawn(new("HHH\n\u200FI!")).Set(new TextBounds { Width = 60 });
		(int, int)[] Of(Justify justify)
		{
			text.Get<Text2d>().Justify = justify;
			Frame();
			return [Words(12)[0], Words(32)[0]];
		}
		var (left, right) = (Of(Justify.Left), Of(Justify.Right));
		Assert.True(left[1].Item1 < right[1].Item1);
		Assert.Equal([left[0], right[1]], Of(Justify.Start));
		Assert.Equal([right[0], left[1]], Of(Justify.End));
		Assert.Equal([left[0], right[1]], Of(Justify.Justified));
	}

	/// <summary>Where ink begins and ends in 20 rows, by its gaps of more than 3 pixels.</summary>
	private (int From, int To)[] Words(int top)
	{
		var words = new List<(int From, int To)>();
		foreach (var x in Enumerable.Range(0, 64).Where(x => Enumerable.Range(top, 20).Any(y => _h.Pixel(x, y).R > 60)))
		{
			if (words.Count > 0 && x - words[^1].To <= 3)
				words[^1] = (words[^1].From, x);
			else
				words.Add((x, x));
		}
		return [.. words];
	}

	[GpuFact]
	public void JustifiedLinesReachBothSides()
	{
		var text = Spawn(new("H H H H H\nH H")).Set(new TextBounds { Width = 60 });
		Frame();
		var left = (Words(2), Words(22), Words(42));
		text.Get<Text2d>().Justify = Justify.Justified;
		Frame();
		var (first, second, third) = (Words(2), Words(22), Words(42));
		// The first one wraps: from 2 to 62, with gaps of one size.
		Assert.Equal(left.Item1.Length, first.Length);
		Assert.True(first.Length >= 3);
		Assert.Equal(left.Item1[0], first[0]);
		Assert.InRange(first[^1].To, 58, 61);
		Assert.True(left.Item1[^1].To < first[^1].To);
		var gaps = first.Zip(first.Skip(1)).Select(pair => pair.Second.From - pair.First.To).ToArray();
		Assert.InRange(gaps.Max() - gaps.Min(), 0, 1);
		// The last ones of a paragraph stay as they are.
		Assert.Equal(left.Item2, second);
		Assert.Equal(left.Item3, third);
	}

	// Its first line fills the box too, and does not begin where a shorter one would.
	[GpuTheory]
	[InlineData("\u200FH H H H H\nH H")]
	[InlineData("\u202EH H H H H\u202C\nH H")]
	public void JustifiedLinesFromTheRightStayInTheirBox(string value)
	{
		var text = Spawn(new("H H H H H\nH H") { Justify = Justify.Justified }).Set(new TextBounds { Width = 60 });
		Frame();
		var (box, first) = (text.Get<TextLayoutInfo>().Written, Words(2));
		text.Get<Text2d>().Value = value;
		Frame();
		Assert.Equal(box, text.Get<TextLayoutInfo>().Written);
		var turned = Words(2);
		Assert.Equal(first.Length, turned.Length);
		Assert.InRange(turned[0].From - first[0].From, -1, 1);
		Assert.InRange(turned[^1].To - first[^1].To, -1, 1);

		// A word that is cut has no space to widen: it stays at the right.
		text.Get<Text2d>().Value = "\u200FHHHHHHHH";
		Frame();
		Assert.InRange(Words(2)[^1].To, 58, 61);
	}

	// The spaces of all runs are widened alike, and a word that is cut has none.
	[GpuFact]
	public void JustifiedSpansAndCutWords()
	{
		var text = Spawn(new("H ") { Justify = Justify.Justified }).Set(new TextBounds { Width = 60 });
		Child(text, new("H ") { Color = Color.Srgb(1, 0, 0) });
		Child(text, new("H HHHHHH"));
		Frame();
		var first = Words(2);
		Assert.Equal(3, first.Length);
		Assert.InRange(first[^1].To, 58, 61);
		text.Get<Text2d>().Value = "";
		foreach (var child in text.Get<Children>())
			_h.Get<Text2dSpan>(child).Value = "HHHHHHHH";
		Frame();
		Assert.Single(Words(2));
	}

	private EntityView Child(EntityView parent, Text2dSpan span)
	{
		var child = _h.App.GetWorld().Entity().Set(span);
		parent.AddChild(child.ID);
		return child;
	}

	// A word in several colours lies as in one.
	[GpuFact]
	public void SpansHaveColorsOfTheirOwn()
	{
		var text = Spawn(new("AVAV") { FontSize = 24 });
		Frame();
		var whole = Reds();
		text.Get<Text2d>().Value = "A";
		text.Get<Text2d>().Color = Color.Red;
		var span = Child(text, new("V") { Color = Color.Green });
		Child(span, new("A"));
		Child(text, new("V"));
		Frame();
		var pixels = Enumerable.Range(0, 64 * 64).Select(i => _h.Pixel(i % 64, i / 64)).ToArray();
		Assert.All(pixels, pixel => Assert.Equal(0, pixel.B));
		// What is only in one of them, as they touch.
		Assert.All(whole.Zip(pixels), pair => Assert.True(pair.Second.R == 0 && pair.Second.G == pair.First || pair.Second.G == 0 && pair.Second.R == pair.First || pair.Second is { R: > 0, G: > 0 }));
		int Middle(Func<(int R, int G, int B, int A), int> of) => pixels.Select((pixel, i) => of(pixel) > 200 ? i % 64 : -1).Where(x => x >= 0).Order().ToArray() is var all ? all[all.Length / 2] : 0;
		Assert.InRange(Middle(pixel => pixel.G), 20, 44);
		Assert.True(pixels[(32 * 64)..].Any(pixel => pixel.G > 200) && pixels.Any(pixel => pixel.R > 200));
	}

	[GpuFact]
	public void SpansOfOtherSizesStandOnOneLine()
	{
		var text = Spawn(new("I") { FontSize = 20, Color = Color.Red });
		Child(text, new("I") { FontSize = 50, Color = Color.Green });
		Frame();
		(int Top, int Bottom) Ink(Func<(int R, int G, int B, int A), int> of)
			=> Enumerable.Range(0, 64).Where(y => Enumerable.Range(0, 64).Any(x => of(_h.Pixel(x, y)) > 100)).ToArray() is var rows ? (rows[0], rows[^1]) : default;
		var (small, large) = (Ink(pixel => pixel.R), Ink(pixel => pixel.G));
		Assert.Equal(small.Bottom, large.Bottom);
		Assert.InRange(large.Bottom - large.Top, 28, 32);
		Assert.InRange(small.Bottom - small.Top, 10, 13);
		// Sharp: made as large as it is seen.
		Assert.True(FontTests.Roboto.Rasterize(FontTests.Roboto.Glyph('I'), 50, out var glyph));
		Assert.Equal(glyph.Height, large.Bottom - large.Top + 1);
	}

	[GpuFact]
	public void AnchorIsAPointOfTheBox()
	{
		Spawn(new("H") { FontSize = 24 }).Set(Anchor.BottomRight);
		Frame();
		var (left, top, right, bottom) = Ink();
		Assert.True(right <= 32 && bottom <= 32 && left > 10 && top >= 8, $"{(left, top, right, bottom)}");
	}

	// The I is about 3 pixels wide in the middle.
	[GpuTheory]
	[InlineData(-1f, 0, 0, 255)]
	[InlineData(1f, 255, 0, 0)]
	public void ZOrdersItAmongSpritesAndMeshes(float z, int r, int g, int b)
	{
		foreach (var alphaMode in new[] { SpriteAlphaMode.Blend, SpriteAlphaMode.Opaque })
		{
			var sprite = _h.Spawn(Sprite.FromColor(Color.Blue, new(60, 60)) with { AlphaMode = alphaMode });
			var text = Spawn(new("I") { FontSize = 60, Color = Color.Red }, Transform.FromXYZ(0, 0, z));
			Frame();
			Assert.Equal((r, g, b, 255), _h.Pixel(32, 32));
			_h.App.GetWorld().Delete(sprite);
			text.Delete();
		}
		_h.App.GetWorld().Entity().Set(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(60, 60)) })
			.Set(new MeshMaterial2d<ColorMaterial> { Material = _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = Color.Blue }) });
		Spawn(new("I") { FontSize = 60, Color = Color.Red }, Transform.FromXYZ(0, 0, z));
		Frame();
		Assert.Equal((r, g, b, 255), _h.Pixel(32, 32));
	}

	[GpuFact]
	public void AlphaBlendsInLinearLightAsSpritesDo()
	{
		Spawn(new("I") { FontSize = 60, Color = Color.White with { A = 0.5f } });
		_h.Spawn(Sprite.FromColor(Color.White with { A = 0.5f }, new(4, 4)), Transform.FromXY(-20, 0));
		Frame();
		Assert.Equal(_h.Pixel(12, 32), _h.Pixel(32, 32));
		Assert.InRange(_h.Pixel(32, 32).R, 186, 190);
	}

	[GpuFact]
	public void OnlyCamerasOfItsLayersShowIt()
	{
		Spawn(new("I") { FontSize = 60 }).Set(RenderLayers.Layer(1));
		Frame();
		Assert.Equal(Black, _h.Pixel(32, 32));
		_h.App.GetWorld().Entity(_h.Camera).Set(new RenderLayers { Mask = 2 });
		Frame();
		Assert.NotEqual(Black, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void HiddenTextIsNotDrawn()
	{
		var text = Spawn(new("I") { FontSize = 60 }).Set(Visibility.Hidden);
		Frame();
		Assert.Equal(Black, _h.Pixel(32, 32));
		text.Get<Visibility>() = Visibility.Inherited;
		Frame();
		Assert.NotEqual(Black, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void ItIsNotDrawnBy3dCameras()
	{
		_h.App.GetWorld().Delete(_h.Camera);
		_h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 60)).Set(new Camera3d()).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = _h.Target } });
		Spawn(new("I") { FontSize = 60 });
		Frame();
		Assert.Equal(Black, _h.Pixel(32, 32));
	}

	private GlyphAtlas Atlas => (GlyphAtlas)typeof(Text2dDrawer).GetField("_atlas", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
		.GetValue(_h.Render.App.GetResource<Text2dDrawer>())!;

	[GpuFact]
	public void WhatIsOutOfViewIsNotMade()
	{
		var text = Spawn(new("I"), Transform.FromXY(500, 0)).Set(new NoFrustumCulling());
		Spawn(new("."), new());
		Frame();
		var items = _h.Render.App.GetResource<RenderPhases>()[0].Transparent;
		Assert.Single(items);
		// Of a long line only the letters around the picture.
		text.Get<Text2d>().Value = new('I', 10_000);
		text.Get<Transform>().Translation = default;
		Frame();
		Assert.InRange(items.Count, 10, 60);
		// And of many lines those around it.
		text.Get<Text2d>().Value = string.Concat(Enumerable.Repeat("I\n", 1000));
		Frame();
		Assert.InRange(items.Count, 3, 12);
	}

	// Pages of 64 texels: the letters of 30 pixels take several, and in the next frame the atlas starts anew.
	[GpuFact]
	public void FullAtlasGoesOnInMorePages()
	{
		_h.Render.App.GetResource<Text2dDrawer>().LargestPage = 64;
		const string letters = "ABCDEFGHKLMNOPQRSTUVWXYZ";
		var texts = letters.Select((letter, i) => Spawn(new($"{letter}") { FontSize = 30 }, Transform.FromXY(1000 + i * 100, 0))).ToArray();
		Frame();
		for (var i = 0; i < letters.Length; i++)
		{
			_h.Get<Transform>(_h.Camera).Translation.X = 1000 + i * 100;
			Frame();
			IsSharp(letters[i], 30);
		}
		// All at once.
		_h.Get<Transform>(_h.Camera).Translation.X = 0;
		foreach (var text in texts)
			text.Get<Transform>().Translation.X = 0;
		Frame();
		Frame();
		Assert.InRange(Atlas.Pages.Count, 3, 6);
		Assert.Equal(letters.Length, _h.Render.App.GetResource<RenderPhases>()[0].Transparent.Count);
		// It is still right after that.
		for (var i = 1; i < texts.Length; i++)
			texts[i].Delete();
		for (var i = 0; i < 70; i++)
			Frame();
		IsSharp('A', 30);
		Assert.Single(Atlas.Pages);
	}

	[GpuFact]
	public void HugeTextIsStretchedAndNoError()
	{
		Spawn(new("I") { FontSize = 20 }, new() { Scale = new(1e4f) });
		Frame();
		Assert.Equal(255, _h.Pixel(32, 32).R);
	}

	[GpuTheory]
	[InlineData(0f, 1f)]
	[InlineData(float.NaN, 1f)]
	[InlineData(float.PositiveInfinity, 1f)]
	[InlineData(1f, float.NaN)]
	[InlineData(1f, float.PositiveInfinity)]
	public void TextThatIsNowhereIsNoError(float scale, float z)
	{
		Spawn(new("I"), Transform.FromXYZ(0, 0, z) with { Scale = new(scale) }).Set(new NoFrustumCulling());
		Frame();
		Assert.Equal(Black, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void RemovedFontIsForgotten()
	{
		Spawn(new("I") { FontSize = 60 });
		Frame();
		var generation = Atlas.Pages[0].Generation;
		_h.App.GetResource<Assets<Font>>().Remove(_font!.Value);
		Frame();
		Assert.NotEqual(generation, Atlas.Pages[0].Generation);
		Assert.Equal(Black, _h.Pixel(32, 32));
	}

	private static bool Keeps(GlyphAtlas atlas, Font font)
		=> ((System.Collections.IDictionary)typeof(GlyphAtlas).GetField("_slots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(atlas)!)
			.Keys.Cast<(Font Font, int, float)>().Any(key => key.Font == font);

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void FontThatGoesAfterTheLayoutIsForgotten(bool isReplaced)
	{
		var fonts = _h.App.GetResource<Assets<Font>>();
		var old = Font.FromFile("Content/fonts/Roboto-Regular.ttf");
		var handle = fonts.Add(old);
		_h.App.GetWorld().Entity().Set(new Transform()).Set(new Text2d("I") { Font = handle, FontSize = 60 });
		var goes = false;
		_h.App.AddSystem((ResMut<Assets<Font>> all) =>
		{
			if (goes && isReplaced)
				all.Value.GetMut(handle) = FontTests.Roboto;
			else if (goes)
				all.Value.Remove(handle);
			goes = false;
		}).InStage(Stage.Last).Build();
		Frame();
		Assert.True(Keeps(Atlas, old));
		goes = true;
		Frame();
		Assert.False(Keeps(Atlas, old));
		Frame();
		Assert.Equal(isReplaced, _h.Pixel(32, 32) != Black);
	}

	[GpuFact]
	public void TextThatWasNotLaidOutWaits()
	{
		var world = _h.App.GetWorld();
		var text = Spawn(new("a long text\nof some\nlines"));
		var other = Spawn(new("I") { FontSize = 60 });
		var change = 0;
		_h.App.AddSystem(() =>
		{
			if (change == 1)
				text.Unset<Text2d>();
			else if (change == 2)
				text.Set(new Text2d("another") { Font = _font!.Value });
		}).InStage(Stage.Last).SingleThreaded().Build();
		Frame();
		for (change = 1; change < 3; change++)
		{
			Frame();
			Assert.NotEqual(Black, _h.Pixel(32, 32)); // the other one is not lost with it
		}
		Frame();
		other.Delete();
		Frame();
		Assert.Contains(Reds(), red => red > 200);
		// It is not culled without: it is not a text any more.
		text.Unset<Bounds2d>();
		Frame();
		Frame();
	}

	[GpuFact]
	public void LettersOutOfTheirBoxStayInView()
	{
		var text = Spawn(new("H") { FontSize = 60 }, Transform.FromXY(0, 34)).Set(new TextBounds { Height = 1 }).Set(Anchor.TopCenter);
		Frame();
		Assert.True(Reds().Count(red => red > 200) > 100);
		text.Get<Transform>().Translation.Y = 100;
		Frame();
		Assert.False(text.Get<ViewVisibility>().Value);
	}

	[GpuFact]
	public void AtlasShrinksWhileNoTextIsSeen()
	{
		_h.Render.App.GetResource<Text2dDrawer>().LargestPage = 64;
		var text = Spawn(new("ABCDEFGHKL\nMNOPQRSTUV") { FontSize = 30 }, new() { Scale = new(0.2f) });
		_h.App.GetWorld().Entity(_h.Camera).Set(new Projection { Scale = 0.2f });
		Frame();
		Frame();
		Assert.True(Atlas.Pages.Count > 1);
		text.Set(Visibility.Hidden);
		for (var i = 0; i < 70; i++)
			Frame();
		Assert.Single(Atlas.Pages);
	}

	// Both halves are one letter, and one alone is the font's missing glyph.
	[GpuFact]
	public void HalvesOfCharactersAreNoError()
	{
		// The first half of a character that ends a text is left out. Not as data of a theory: xunit would replace the halves.
		var text = Spawn(new("a"));
		foreach (var (value, letters) in new[] { ("\U0001F600", 1), ("a\uD83D", 1), ("\uDE00a", 2) })
		{
			text.Get<Text2d>().Value = value;
			Frame();
			Assert.Equal(letters, _h.Render.App.GetResource<RenderPhases>()[0].Transparent.Count);
		}
	}

	[GpuFact]
	public void TurnedCameraTurnsIt()
	{
		Spawn(new("IIIII"));
		Frame();
		_h.Get<Transform>(_h.Camera).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		Frame();
		var (left, top, right, bottom) = Ink();
		Assert.True(bottom - top > right - left);
	}

	[GpuFact]
	public void WorksWithHdrAndWithoutMsaa()
	{
		_h.App.GetWorld().Entity(_h.Camera).Set<Hdr>().Set(Msaa.Off);
		Spawn(new("R"));
		Frame();
		IsSharp('R', 20);
	}

	[GpuFact]
	public void TextWithoutGlyphsMakesNothing()
	{
		Spawn(new("   \n  "));
		Frame();
		Assert.Empty(_h.Render.App.GetResource<RenderPhases>()[0].Transparent);
	}

	// Texts that change each frame, as a score, and a camera that moves and zooms.
	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		string[] scores = [.. Enumerable.Range(0, 100).Select(i => $"Score: {i}\nof a player")];
		var texts = Enumerable.Range(0, 100).Select(i => Spawn(new("") { FontSize = 8 + i % 5 }, Transform.FromXYZ(i % 10 * 6 - 30, i / 10 * 6 - 30, i % 3)).Set(new TextBounds { Width = 30 })).ToArray();
		var frame = 0;
		_h.App.AddSystem((Query<Data<Text2d, Transform>> all) =>
		{
			frame++;
			foreach (var (text, transform) in all)
			{
				text.Ref.Value = scores[frame % 100];
				transform.Ref.Translation.X += frame % 2 == 0 ? 0.3f : -0.3f;
			}
		}).InStage(Stage.Update).Build();
		_h.App.AddSystem((Query<Data<Projection>> cameras) =>
		{
			foreach (var (_, projection) in cameras)
				projection.Ref.Scale = 1 + frame % 10 * 0.05f;
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 100; i++)
			Frame();
		Assert.True(_h.Render.App.GetResource<RenderPhases>()[0].Transparent.Count > 500);
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
		Assert.Empty(_h.Errors);
	}
}
