using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.Render.Tests;

public class UiTextTests
{
	private static readonly Font Roboto = FontTests.Roboto;

	/// Clips nothing.
	private static readonly UiScissor All = new(-1 << 24, -1 << 24, 1 << 25, 1 << 25);

	private static UiSpace Space(float scale) => new() { PixelsPerUnit = new Vector2(scale) };

	/// The text painter with Roboto as font 0.
	private sealed class Painter
	{
		public readonly List<ushort> Missing = new();
		public readonly FontTextMeasurer Measurer;
		public readonly GlyphAtlas Atlas;
		public readonly UiText Text;
		public readonly SelfEditOverlay Overlay = new();
		public readonly List<UiPiece> Quads = new();

		public Painter(int largest = 1024)
		{
			var fonts = new UiFontRegistry();
			fonts.Register(0, Roboto);
			Measurer = new FontTextMeasurer(fonts) { MissingFont = Missing.Add };
			Atlas = new GlyphAtlas(largest);
			Text = new UiText(Measurer, Atlas);
		}

		public UiPiece[] Paint(RenderCommand command, float scale = 1, TextSpan[]? spans = null, UiScissor? clip = null)
		{
			Quads.Clear();
			Text.Text(command, spans, default, Overlay, false, Space(scale), clip ?? All, Quads);
			return Quads.ToArray();
		}

		/// The box the layout gives a text that may be as wide as maxWidth.
		public RenderCommand Measured(string text, float maxWidth = 0, float letterSpacing = 0, float x = 0, float y = 0)
		{
			var size = Measurer.MeasureText(text, 0, 20, letterSpacing, maxWidth);
			return Command(text, new BoundingBox(x, y, size.Width, size.Height), letterSpacing);
		}
	}

	private static RenderCommand Command(string text, BoundingBox box, float letterSpacing = 0) => new()
	{
		CommandType = RenderCommandType.Text,
		Id = 5,
		BoundingBox = box,
		Text = new TextRenderData { Text = text, FontSize = 20, TextColor = UiColor.White, LetterSpacing = letterSpacing },
	};

	private static float Width(string text) => new Painter().Measurer.MeasureWidth(text, 0, 20);

	/// The baseline of a quad, from its glyph's own offset.
	private static float Baseline(UiPiece quad, char c, float px)
	{
		Roboto.Rasterize(Roboto.Glyph(c), px, out var bitmap);
		return quad.Rect.Min.Y - bitmap.Top;
	}

	/// What the quads put on a surface.
	private static byte[] Picture(GlyphAtlas atlas, IEnumerable<UiPiece> quads, int width, int height)
	{
		var picture = new byte[width * height];
		foreach (var q in quads)
			for (var y = 0; y < q.Texels.Size.Y; y++)
				for (var x = 0; x < q.Texels.Size.X; x++)
				{
					int px = (int)q.Rect.Min.X + x, py = (int)q.Rect.Min.Y + y;
					if (px < 0 || py < 0 || px >= width || py >= height)
						continue;
					var page = atlas.Pages[q.Page];
					ref var to = ref picture[py * width + px];
					to = Math.Max(to, page.Coverage[((int)q.Texels.Min.Y + y) * page.Size + (int)q.Texels.Min.X + x]);
				}
		return picture;
	}

	// ── the atlas ───────────────────────────────────────────────────────────

	[Fact]
	public void AtlasKeepsAGlyphsCoverageWhereItSays()
	{
		var atlas = new GlyphAtlas(1024);
		foreach (var c in "Hgq@")
		{
			Assert.True(atlas.TryGet(Roboto, Roboto.Glyph(c), 40, out var slot));
			Roboto.Rasterize(Roboto.Glyph(c), 40, out var bitmap);
			Assert.Equal((bitmap.Width, bitmap.Height, (float)bitmap.Left, (float)bitmap.Top), (slot.Width, slot.Height, slot.Left, slot.Top));
			Assert.Equal(((float)slot.Width, (float)slot.Height), (slot.QuadWidth, slot.QuadHeight));
			var page = atlas.Pages[slot.Page];
			for (var y = -1; y <= slot.Height; y++)
				for (var x = -1; x <= slot.Width; x++)
				{
					var inside = x >= 0 && y >= 0 && x < slot.Width && y < slot.Height;
					// An empty texel around, so smooth sampling does not reach a neighbour.
					Assert.Equal(inside ? bitmap.Coverage[y * bitmap.Width + x] : 0, page.Coverage[(slot.Y + y) * page.Size + slot.X + x]);
				}
		}
	}

	[Fact]
	public void SameGlyphIsOneSlotPerSize()
	{
		var atlas = new GlyphAtlas(1024);
		atlas.TryGet(Roboto, Roboto.Glyph('a'), 20, out var first);
		atlas.Pages[0].TakeChanged();
		atlas.TryGet(Roboto, Roboto.Glyph('a'), 20, out var again);
		Assert.Equal(first, again);
		Assert.True(atlas.Pages[0].TakeChanged().IsEmpty);
		atlas.TryGet(Roboto, Roboto.Glyph('a'), 20.5f, out var other);
		Assert.NotEqual((first.X, first.Y), (other.X, other.Y));
	}

	[Fact]
	public void SpaceTakesNoSlotAndAMissingGlyphIsABox()
	{
		var atlas = new GlyphAtlas(1024);
		atlas.Pages[0].TakeChanged();
		Assert.False(atlas.TryGet(Roboto, Roboto.Glyph(' '), 20, out _));
		Assert.False(atlas.TryGet(Roboto, Roboto.Glyph('a'), 0, out _));
		Assert.False(atlas.TryGet(Roboto, Roboto.Glyph('a'), float.NaN, out _));
		Assert.True(atlas.Pages[0].TakeChanged().IsEmpty);
		Assert.True(atlas.TryGet(Roboto, 0, 20, out var box));
		Assert.True(box.Width > 1);
	}

	[Fact]
	public void ChangedIsWhatWasAdded()
	{
		var page = new GlyphAtlas(1024).Pages[0];
		Assert.Equal(RectInt.FromSize(0, 0, page.Size, page.Size), page.TakeChanged());

		var atlas = new GlyphAtlas(1024);
		page = atlas.Pages[0];
		page.TakeChanged();
		atlas.TryGet(Roboto, Roboto.Glyph('a'), 20, out var a);
		atlas.TryGet(Roboto, Roboto.Glyph('b'), 40, out var b);
		var changed = page.TakeChanged();
		foreach (var slot in new[] { a, b })
			Assert.True(changed.Min.X <= slot.X && changed.Min.Y <= slot.Y && changed.Max.X >= slot.X + slot.Width && changed.Max.Y >= slot.Y + slot.Height);
		Assert.True(changed.Max.X < page.Size && changed.Max.Y < page.Size);
		Assert.True(page.TakeChanged().IsEmpty);
	}

	[Fact]
	public void AtlasGrowsAndKeepsItsSlots()
	{
		var atlas = new GlyphAtlas(1024);
		var page = atlas.Pages[0];
		atlas.TryGet(Roboto, Roboto.Glyph('a'), 40, out var first);
		var (size, generation) = (page.Size, page.Generation);
		for (var c = 'b'; page.Size == size; c++)
			atlas.TryGet(Roboto, Roboto.Glyph(c), 40, out _);

		Assert.Same(page, Assert.Single(atlas.Pages));
		Assert.NotEqual(generation, page.Generation);
		Assert.Equal(RectInt.FromSize(0, 0, page.Size, page.Size), page.TakeChanged());
		Roboto.Rasterize(Roboto.Glyph('a'), 40, out var bitmap);
		for (var y = 0; y < first.Height; y++)
			Assert.Equal(bitmap.Coverage.AsSpan(y * bitmap.Width, bitmap.Width).ToArray(),
				page.Coverage.AsSpan((first.Y + y) * page.Size + first.X, first.Width).ToArray());
	}

	[Fact]
	public void SlotsDoNotOverlap()
	{
		var atlas = new GlyphAtlas(2048);
		var random = new Random(3);
		var taken = new HashSet<(int, int, int)>();
		for (var n = 0; n < 600; n++)
		{
			if (!atlas.TryGet(Roboto, Roboto.Glyph(random.Next('!', 'z')), random.Next(8, 60) + n / 1000f, out var s))
				continue;
			Assert.True(s.X > 0 && s.Y > 0 && s.X + s.Width < atlas.Pages[s.Page].Size && s.Y + s.Height < atlas.Pages[s.Page].Size);
			for (var y = 0; y < s.Height; y++)
				for (var x = 0; x < s.Width; x++)
					Assert.True(taken.Add((s.Page, s.X + x, s.Y + y)));
		}
	}

	[Fact]
	public void FrameWithMoreGlyphsThanTheLargestPageIsRight()
	{
		var (small, large) = (new Painter(64), new Painter(2048));
		var text = new string(Enumerable.Range('!', 90).Select(c => (char)c).ToArray());
		var command = small.Measured(text, 300);
		var expected = Picture(large.Atlas, large.Paint(command), 300, 200);
		Assert.Contains((byte)255, expected);

		for (var frame = 0; frame < 4; frame++)
		{
			small.Atlas.BeginFrame();
			var quads = small.Paint(command);
			Assert.True(small.Atlas.Pages.Count > 1);
			Assert.All(small.Atlas.Pages, p => Assert.Equal(64, p.Size));
			Assert.Equal(expected, Picture(small.Atlas, quads, 300, 200));
		}
	}

	[Fact]
	public void FullAtlasIsRefilledWithWhatIsInUse()
	{
		var p = new Painter(64);
		var pages = 0;
		for (var frame = 0; frame < 200; frame++)
		{
			p.Atlas.BeginFrame();
			// Other glyphs every frame, few in each.
			var text = $"{(char)('!' + frame % 90)}{(char)('!' + (frame + 7) % 90)}";
			var command = p.Measured(text);
			var other = new Painter();
			Assert.Equal(Picture(other.Atlas, other.Paint(command), 60, 30), Picture(p.Atlas, p.Paint(command), 60, 30));
			pages = Math.Max(pages, p.Atlas.Pages.Count);
		}
		Assert.Equal(2, pages);
		var generations = p.Atlas.Pages.Select(x => x.Generation).ToArray();
		Assert.Equal(generations.Distinct(), generations);
	}

	// A frame that needs several pages does not make its glyphs again each time.
	[Fact]
	public void SteadyFrameOfSeveralPagesUploadsNothing()
	{
		var p = new Painter(64);
		var command = p.Measured(new string(Enumerable.Range('!', 90).Select(c => (char)c).ToArray()), 300);
		for (var frame = 0; frame < 4; frame++)
		{
			foreach (var page in p.Atlas.Pages)
				page.TakeChanged();
			p.Atlas.BeginFrame();
			p.Paint(command);
		}
		Assert.All(p.Atlas.Pages, page => Assert.True(page.TakeChanged().IsEmpty));
	}

	// After a splash that needed several pages, they go: once, and not for a text that comes and goes.
	[Fact]
	public void PagesThatAreNotUsedGo()
	{
		var p = new Painter(64);
		var (splash, label) = (p.Measured(new string(Enumerable.Range('!', 90).Select(c => (char)c).ToArray()), 300), p.Measured("abc"));
		int Generations(RenderCommand[] frames, int count)
		{
			var emptied = 0;
			for (var i = 0; i < count; i++)
			{
				var before = p.Atlas.Pages[0].Generation;
				p.Atlas.BeginFrame();
				p.Paint(frames[i % frames.Length]);
				emptied += p.Atlas.Pages[0].Generation == before ? 0 : 1;
			}
			return emptied;
		}

		Generations([splash], 3);
		var pages = p.Atlas.Pages.Count;
		Assert.True(pages > 2);
		Assert.Equal(0, Generations([splash], 200));
		Assert.Equal(0, Generations([splash, label], 200));
		Assert.Equal(pages, p.Atlas.Pages.Count);

		Assert.Equal(1, Generations([label], 200));
		Assert.Single(p.Atlas.Pages);
		var other = new Painter();
		Assert.Equal(Picture(other.Atlas, other.Paint(label), 60, 30), Picture(p.Atlas, p.Paint(label), 60, 30));
	}

	[Fact]
	public void GlyphLargerThanTheLargestPageIsStretched()
	{
		var atlas = new GlyphAtlas(256);
		Assert.True(atlas.TryGet(Roboto, Roboto.Glyph('H'), 60_000, out var slot));
		Assert.True(slot.Width < 256 && slot.Height < 256);
		// 1456 / 2400 of the height, standing on the baseline.
		Assert.InRange(slot.QuadHeight / 60_000, 0.59f, 0.63f);
		Assert.Equal(-slot.QuadHeight, slot.Top, 1f);
	}

	// ── text ────────────────────────────────────────────────────────────────

	[Theory]
	[InlineData(1f)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	[InlineData(0.7f)]
	public void TextBreaksInItsOwnBoxAsItWasMeasured(float scale)
	{
		var p = new Painter(2048);
		var random = new Random(2);
		for (var n = 0; n < 40; n++)
		{
			var text = string.Join(' ', Enumerable.Range(0, random.Next(1, 30)).Select(_ =>
				new string(Enumerable.Range(0, random.Next(1, 14)).Select(_ => (char)random.Next('A', 'z')).ToArray())));
			float maxWidth = random.Next(20, 300) + 0.3f, spacing = random.Next(0, 3);
			var wide = p.Measured(text, maxWidth, spacing);
			wide.BoundingBox.Width = maxWidth;
			var expected = p.Paint(wide, scale);

			// Its own width, and what is left of that after arithmetic with a far position.
			var own = p.Measured(text, maxWidth, spacing);
			var hair = own;
			hair.BoundingBox.Width = own.BoundingBox.Width + 1234.7f - 1234.7f - 0.0005f;

			Assert.Equal(expected, p.Paint(own, scale));
			Assert.Equal(expected, p.Paint(hair, scale));
		}
	}

	// Through the layout: boxes at fractions of a unit, less padding and percents.
	[Fact]
	public void TextHasTheLinesItsLaidOutBoxHasRoomFor()
	{
		var p = new Painter();
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(1013.7f, 5000), TextMeasurer = p.Measurer });
		const string text = "Some words that wrap here and there,\nand a longer, second line of them.";
		app.AddSystem((Commands c) =>
		{
			for (var i = 0; i < 120; i++)
			{
				var box = c.Spawn().Insert(new Node
				{
					FlexDirection = i % 2 == 0 ? FlexDirection.Row : FlexDirection.Column,
					PositionType = PositionType.Absolute, Left = Val.Px(i * 1.37f), Top = Val.Px(i * 0.77f),
					Width = Val.Percent(7 + i * 0.31f), Padding = UiRect.All(3.3f),
				});
				var run = c.Spawn().Insert(new Node { Width = i % 3 == 0 ? Val.Percent(100) : Val.Auto })
					.Insert(new Text(text)).Insert(new TextFont { Size = 20 });
				if (i % 5 == 0)
					run.Insert(new TextWrap(TextWrapKind.Newlines));
				c.AddChild(box.Id, run.Id);
			}
		}).InStage(Stage.Startup).Build();
		app.Update();
		app.Update();

		var lineCounts = new HashSet<int>();
		foreach (var command in app.GetResource<UiRenderCommands>().Span)
		{
			if (command.CommandType != RenderCommandType.Text)
				continue;
			foreach (var scale in new[] { 1f, 1.25f, 1.5f })
			{
				p.Paint(command, scale);
				var first = MathF.Truncate(command.BoundingBox.Y) * scale;
				var lines = p.Quads.Select(q => (int)(((q.Rect.Min.Y + q.Rect.Max.Y) / 2 - first) / (20 * scale))).Distinct().Count();
				Assert.Equal(command.BoundingBox.Height, lines * 20f, 0.01f);
				lineCounts.Add(lines);
			}
		}
		Assert.True(lineCounts.Count > 3);
	}

	[Fact]
	public void QuadsStayInTheMeasuredBox()
	{
		var p = new Painter();
		foreach (var scale in new[] { 1f, 1.5f, 2f })
		{
			var command = p.Measured("Hello, wrapped world of quads", 100, 0, 10, 20);
			var quads = p.Paint(command, scale);
			Assert.Equal(25, quads.Length);
			foreach (var q in quads)
			{
				Assert.InRange(q.Rect.Min.X, 10 * scale - 1, (10 + command.BoundingBox.Width) * scale);
				Assert.InRange(q.Rect.Max.X, 10 * scale, (10 + command.BoundingBox.Width) * scale + 1);
				Assert.InRange(q.Rect.Min.Y, 20 * scale - 1, (20 + command.BoundingBox.Height) * scale);
				Assert.InRange(q.Rect.Max.Y, 20 * scale, (20 + command.BoundingBox.Height) * scale + 1);
			}
		}
	}

	[Fact]
	public void WrapModeSaysWhereLinesBreak()
	{
		var p = new Painter();
		int Lines(TextWrapMode wrap, float width)
		{
			var command = Command("HHH HHH\nHHH", new BoundingBox(0, 0, width, 60));
			command.Text.WrapMode = wrap;
			return p.Paint(command).Select(q => q.Rect.Min.Y).Distinct().Count();
		}
		var narrow = Width("HHH") + 1;
		Assert.Equal(3, Lines(TextWrapMode.Words, narrow));
		Assert.Equal(2, Lines(TextWrapMode.Newlines, narrow));
		Assert.Equal(2, Lines(TextWrapMode.None, narrow));
		Assert.Equal(2, Lines(TextWrapMode.Words, 500));
		// Measured without a limit, as the layout does at no width.
		Assert.Equal(2, Lines(TextWrapMode.Words, 0));
	}

	[Fact]
	public void LettersAreWhereTheirPrefixEnds()
	{
		var p = new Painter();
		foreach (var scale in new[] { 1f, 1.5f, 2f })
		{
			var quads = p.Paint(p.Measured("AVATo"), scale);
			for (var i = 1; i < quads.Length; i++)
			{
				Roboto.Rasterize(Roboto.Glyph("AVATo"[i]), 20 * scale, out var bitmap);
				var pen = quads[i].Rect.Min.X - bitmap.Left;
				Assert.Equal(p.Measurer.MeasureWidth("AVATo"[..(i + 1)], 0, 20) - Roboto.Advance(Roboto.Glyph("AVATo"[i]), 20), pen / scale, 0.51f / scale);
			}
		}

		// Kerning and spacing, each on its own.
		var plain = p.Paint(p.Measured("AV"));
		Assert.True(plain[1].Rect.Min.X - plain[0].Rect.Min.X < Roboto.Advance(Roboto.Glyph('A'), 20));
		var spaced = p.Paint(p.Measured("AV", letterSpacing: 7));
		Assert.Equal(plain[0].Rect, spaced[0].Rect);
		Assert.Equal(7, spaced[1].Rect.Min.X - plain[1].Rect.Min.X);
	}

	[Fact]
	public void EachLineIsAlignedInTheBox()
	{
		var p = new Painter();
		var command = Command("HHHH\nH", new BoundingBox(10, 0, 200, 40));
		var left = p.Paint(command);
		command.Text.Alignment = TextAlignment.Right;
		var right = p.Paint(command);
		command.Text.Alignment = TextAlignment.Center;
		var centre = p.Paint(command);

		Assert.Equal(left[0].Rect.Min.X, left[4].Rect.Min.X);
		foreach (var (i, line) in new[] { (0, "HHHH"), (4, "H") })
		{
			var room = 200 - Width(line);
			Assert.Equal(room, right[i].Rect.Min.X - left[i].Rect.Min.X, 1f);
			Assert.Equal(room / 2, centre[i].Rect.Min.X - left[i].Rect.Min.X, 1f);
		}
	}

	[Fact]
	public void LineHeightMovesTheLines()
	{
		var p = new Painter();
		var command = Command("H\nH", new BoundingBox(0, 0, 100, 100));
		var natural = p.Paint(command);
		Assert.Equal(20, natural[1].Rect.Min.Y - natural[0].Rect.Min.Y);
		Assert.Equal(MathF.Round(Roboto.Ascent(20)), Baseline(natural[0], 'H', 20));

		command.Text.LineHeight = 36;
		var spaced = p.Paint(command);
		Assert.Equal(36, spaced[1].Rect.Min.Y - spaced[0].Rect.Min.Y);
		// Half of what it adds is above the line.
		Assert.Equal(8, spaced[0].Rect.Min.Y - natural[0].Rect.Min.Y);
	}

	[Fact]
	public void OriginIsAWholeLayoutUnit()
	{
		var p = new Painter();
		var whole = p.Paint(Command("Hi", new BoundingBox(10, 20, 100, 20)), 1.5f);
		Assert.Equal(whole, p.Paint(Command("Hi", new BoundingBox(10.9f, 20.9f, 100, 20)), 1.5f));
	}

	[Fact]
	public void GlyphsAreRasterizedAtPhysicalSize()
	{
		var p = new Painter();
		var once = p.Paint(p.Measured("H"))[0];
		var twice = p.Paint(p.Measured("H"), 2)[0];
		Roboto.Rasterize(Roboto.Glyph('H'), 40, out var bitmap);
		Assert.Equal(new Vector2(bitmap.Width, bitmap.Height), twice.Rect.Size);
		// A texel for a pixel, on whole pixels.
		Assert.Equal(twice.Texels.Size, twice.Rect.Size);
		Assert.Equal(once.Texels.Size, once.Rect.Size);
		Assert.Equal(twice.Rect.Min, new Vector2(MathF.Round(twice.Rect.Min.X), MathF.Round(twice.Rect.Min.Y)));
	}

	[Fact]
	public void SpansColourTheirRange()
	{
		var p = new Painter();
		var command = p.Measured("ab 😀cd");
		var colors = p.Paint(command, spans:
		[
			new() { Start = 1, Length = 4, Color = UiColor.Red },
			new() { Start = 6, Length = int.MaxValue, Color = UiColor.Green },
			new() { Start = -3, Length = -5, Color = UiColor.Blue },
		]).Select(q => q.Color).ToArray();
		// The last two are nonsense, and the pair is one glyph.
		Assert.Equal(new[] { UiColor.White, UiColor.Red, UiColor.Red, UiColor.White, UiColor.White }, colors);

		command.Text.TextColor = UiColor.Transparent;
		Assert.Equal(UiColor.Red, Assert.Single(p.Paint(command, spans: [new() { Start = 0, Length = 1, Color = UiColor.Red }])).Color);
	}

	[Fact]
	public void PairsBreaksAndLoneSurrogates()
	{
		var p = new Painter();
		Assert.Single(p.Paint(p.Measured("😀")));
		var crlf = p.Paint(p.Measured("H\r\nH"));
		Assert.Equal(2, crlf.Length);
		Assert.Equal(20, crlf[1].Rect.Min.Y - crlf[0].Rect.Min.Y);
		Assert.Equal(3, p.Paint(p.Measured("H\uD83DH")).Length);
		Assert.Equal(2, p.Paint(p.Measured("H\uDE00")).Length);
		// Half a character at the end: not there yet, as measured.
		Assert.Single(p.Paint(p.Measured("H\uD83D")));
		Assert.Single(p.Paint(p.Measured("H \uD83D", Width("H"))));
	}

	[Fact]
	public void MissingFontDrawsNothingAndIsReportedOnce()
	{
		var p = new Painter();
		var command = Command("hello", new BoundingBox(0, 0, 100, 20));
		command.Text.FontId = 7;
		for (var i = 0; i < 3; i++)
			Assert.Empty(p.Paint(command));
		Assert.Equal(new ushort[] { 7 }, p.Missing);
	}

	[Theory]
	[InlineData("")]
	[InlineData(null)]
	[InlineData("\n\r\n\n")]
	[InlineData("   ")]
	[InlineData("some words that wrap")]
	public void NothingThrowsOnOddSizes(string? text)
	{
		var p = new Painter(64);
		foreach (var fontSize in new ushort[] { 0, 1, 20, ushort.MaxValue })
			foreach (var size in new[] { 0f, -5f, 0.001f, 50f })
				foreach (var scale in new[] { 0f, 0.01f, 1f })
					foreach (var wrap in Enum.GetValues<TextWrapMode>())
					{
						var command = Command(text!, new BoundingBox(0, 0, size, size));
						(command.Text.FontSize, command.Text.WrapMode, command.Text.Alignment) = (fontSize, wrap, TextAlignment.Center);
						foreach (var quad in p.Paint(command, scale))
							Assert.True(float.IsFinite(quad.Rect.Min.X) && float.IsFinite(quad.Rect.Max.Y));
						p.Text.Multiline(new MultilineText((int)size, text!) { SelStart = 0, SelEnd = 99, CaretOn = true },
							new TextFont { Size = fontSize }, UiColor.White, command.BoundingBox, 1, Space(scale), All, p.Quads);
					}
	}

	[Fact]
	public void VeryLongLine()
	{
		var p = new Painter();
		Assert.Equal(200_000, p.Paint(p.Measured(new string('a', 200_000))).Length);
	}

	[Fact]
	public void WhatIsOutsideTheClipIsLeftOut()
	{
		var p = new Painter();
		var command = p.Measured(string.Join('\n', Enumerable.Repeat("Ågj, words of a line, and more of them", 60)));
		foreach (var scale in new[] { 1f, 1.5f })
			foreach (var clip in new UiScissor[] { new(0, 0, 60, 40), new(75, 333, 41, 27), new(200, 600, 100, 100) })
			{
				byte[] Shown(UiPiece[] quads)
				{
					var picture = Picture(p.Atlas, quads, 300, 700);
					for (var i = 0; i < picture.Length; i++)
						if (i % 300 < clip.X || i % 300 >= clip.X + clip.Width || i / 300 < clip.Y || i / 300 >= clip.Y + clip.Height)
							picture[i] = 0;
					return picture;
				}
				var all = p.Paint(command, scale);
				var some = p.Paint(command, scale, clip: clip);
				Assert.True(some.Length < all.Length / 5);
				Assert.Equal(Shown(all), Shown(some));
				Assert.Contains((byte)255, Shown(some));
			}
	}

	// Set closer than they are wide, letters run to the left: the pen starts past the clip and ends in it.
	[Fact]
	public void LettersThatRunBackAreNotLeftOut()
	{
		var p = new Painter();
		var command = Command(new string('H', 40), new BoundingBox(300, 0, 1000, 30), letterSpacing: -25);
		var all = p.Paint(command);
		var some = p.Paint(command, clip: new(0, 0, 100, 30));
		Assert.Equal(all.Count(q => q.Rect.Max.X > 0 && q.Rect.Min.X < 100), some.Count(q => q.Rect.Max.X > 0 && q.Rect.Min.X < 100));
		Assert.Contains(some, q => q.Rect.Min.X is > 0 and < 100);
	}

	// ── selection and caret ─────────────────────────────────────────────────

	[Fact]
	public void SelectionIsUnderTheGlyphsAndCaretOver()
	{
		var p = new Painter();
		var command = p.Measured("Hi", x: 10, y: 10);
		var o = p.Overlay;
		(o.Active, o.CaretOn, o.SelPaintId, o.CaretPaintId) = (true, true, 5, 5);
		(o.CaretX, o.CaretY, o.CaretW, o.CaretH, o.CaretColor) = (24.4f, 11.2f, 2, 15, UiColor.Red);
		o.AddSelRect(10, 11.2f, 8.4f, 15);

		var quads = p.Paint(command, 1.5f);
		Assert.Equal(4, quads.Length);
		Assert.Equal(SelfEditGeometry.SelectionColor, quads[0].Color);
		Assert.Equal(new Rect { Min = new Vector2(15, 17), Max = new Vector2(15 + 13, 17 + 23) }, quads[0].Rect);
		Assert.Equal(Vector2.Zero, quads[0].Texels.Size);
		Assert.Equal(UiColor.Red, quads[3].Color);
		Assert.Equal(new Rect { Min = new Vector2(37, 17), Max = new Vector2(40, 40) }, quads[3].Rect);

		// Never thinner than a pixel.
		Assert.Equal(1, p.Paint(command, 0.1f)[^1].Rect.Size.X);

		// The selection goes on the field's rectangle when it has one.
		o.SelPaintId = 6;
		Assert.Equal(3, p.Paint(command).Length);
		p.Quads.Clear();
		UiText.Selection(o, 6, Space(1), p.Quads);
		UiText.Caret(o, 6, Space(1), p.Quads);
		Assert.Equal(SelfEditGeometry.SelectionColor, Assert.Single(p.Quads).Color);

		// An empty field still has its caret; another field, or none, has nothing.
		command.Text.Text = "";
		Assert.Equal(UiColor.Red, Assert.Single(p.Paint(command)).Color);
		command.Id = 9;
		Assert.Empty(p.Paint(command));
		(command.Id, o.Active) = (5, false);
		Assert.Empty(p.Paint(command));
	}

	private static UiPiece[] Field(Painter p, MultilineText field, float scale = 1)
	{
		p.Quads.Clear();
		p.Text.Multiline(field, new TextFont { Size = 20 }, UiColor.Red, new BoundingBox(10.6f, 20.6f, field.WrapWidth, 80), 1, Space(scale), All, p.Quads);
		return p.Quads.ToArray();
	}

	[Fact]
	public void MultilineValueWrapsAsTheEditorMeasuresIt()
	{
		var p = new Painter();
		const string text = "hello world again\n\nlast";
		var rows = new List<TextRow>();
		p.Measurer.WrapRows(text, 0, 20, 60, null, rows);

		var quads = Field(p, new MultilineText(60, text));

		Assert.Equal(text.Count(char.IsLetter), quads.Length);
		Assert.All(quads, q => Assert.Equal(UiColor.Red, q.Color));
		// The first letter of each row, whose pen is at the field's left.
		var letters = 0;
		for (var i = 0; i < rows.Count; i++)
		{
			var row = text.Substring(rows[i].Start, rows[i].Count);
			if (row.Trim().Length == 0)
				continue;
			Assert.Equal(20 + i * 20 + MathF.Round(Roboto.Ascent(20)), Baseline(quads[letters], row[0], 20));
			Assert.InRange(quads[letters].Rect.Min.X, 10, 13);
			letters += row.Count(char.IsLetter);
		}
	}

	[Fact]
	public void MultilineSelectionHasABandPerRow()
	{
		var p = new Painter();
		const string text = "hello world\n\nlast";
		// From the "l"s of the first row to the "la" of the last.
		var bands = Field(p, new MultilineText(60, text) { SelStart = 2, SelEnd = 15 })
			.TakeWhile(q => q.Color == SelfEditGeometry.SelectionColor).ToArray();

		var (top, height, _) = p.Measurer.CaretMetrics(0, 20);
		Assert.Equal(4, bands.Length);
		for (var i = 0; i < 4; i++)
		{
			Assert.Equal(MathF.Round(20 + i * 20 + top), bands[i].Rect.Min.Y);
			Assert.Equal(MathF.Round(height), bands[i].Rect.Size.Y);
		}
		Assert.Equal(10 + Width("he"), bands[0].Rect.Min.X, 1f);
		Assert.Equal(10 + Width("hello ") + SelfEditGeometry.NewlineStubWidth, bands[0].Rect.Max.X, 1.01f);
		Assert.Equal(10 + Width("world") + SelfEditGeometry.NewlineStubWidth, bands[1].Rect.Max.X, 1.01f);
		// An empty row shows its break.
		Assert.Equal((10f, 4f), (bands[2].Rect.Min.X, bands[2].Rect.Size.X));
		Assert.Equal(10 + Width("la"), bands[3].Rect.Max.X, 1.01f);

		// Up to a break, that break is not in it; a range past the text is cut.
		Assert.Equal(Width("world"), Field(p, new MultilineText(60, text) { SelStart = 6, SelEnd = 11 })[0].Rect.Size.X, 1.01f);
		Assert.Equal(1, Field(p, new MultilineText(60, "ab") { SelStart = 1, SelEnd = 500 }).Count(q => q.Color == SelfEditGeometry.SelectionColor));
		Assert.All(Field(p, new MultilineText(60, text)), q => Assert.Equal(UiColor.Red, q.Color));
		// A field of unknown width does not wrap, and still shows its selection.
		Assert.Equal(Width("hello"), Field(p, new MultilineText(0, "hello") { SelStart = 0, SelEnd = 5 })[0].Rect.Size.X, 1.01f);
	}

	[Fact]
	public void MultilineCaretIsWhereTheEditorPutsIt()
	{
		var p = new Painter();
		var caret = Field(p, new MultilineText(60, "ab") { CaretOn = true, CaretX = Width("a"), CaretY = 23, CaretH = 15 }, 2)[^1];
		Assert.Equal((10 + Width("a")) * 2, caret.Rect.Min.X, 1f);
		Assert.Equal((86f, 4f, 30f), (caret.Rect.Min.Y, caret.Rect.Size.X, caret.Rect.Size.Y));
		Assert.Equal(UiColor.Red, caret.Color);
		Assert.Equal(2, Field(p, new MultilineText(60, "ab") { CaretX = 5, CaretH = 15 }).Length);
		// After spaces that hang past the wrap it stays in the field.
		Assert.Equal(70, Field(p, new MultilineText(60, "ab") { CaretOn = true, CaretX = 400, CaretH = 15 })[^1].Rect.Max.X);
	}

	// Without a Text the layout has nothing to publish for it.
	[Fact]
	public void MultilineFieldGetsACommand()
	{
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new UiPlugin { LogicalSize = new Vector2(200, 100) });
		UiText.RequireMultilineCommand(app);
		ulong field = 0;
		app.AddSystem((Commands c) => field = c.Spawn()
			.Insert(new Node { Width = Val.Px(60), Height = Val.Px(20) })
			.Insert(new MultilineText(60, "abc")).Id).InStage(Stage.Startup).Build();

		app.Update();
		app.Update();

		var command = Assert.Single(app.GetResource<UiRenderCommands>().Span.ToArray(), c => c.CommandType == RenderCommandType.Custom);
		Assert.Equal(SelfEditGeometry.NodeElementId(field), command.Id);
		Assert.Null(command.Custom.CustomData);
		Assert.Equal(60, command.BoundingBox.Width);
	}

	[Fact]
	public void TextAllocatesNothingOnceWarm()
	{
		var p = new Painter(64);
		var command = p.Measured("AV hello world, several words that wrap 😀\r\nand a second line", 100);
		TextSpan[] spans = [new() { Start = 3, Length = 5, Color = UiColor.Red }];
		var o = p.Overlay;
		(o.Active, o.CaretOn, o.SelPaintId, o.CaretPaintId, o.CaretW, o.CaretH) = (true, true, 5, 5, 2, 15);
		o.AddSelRect(0, 0, 10, 10);
		var field = new MultilineText(60, "a wrapped field\nof lines") { SelStart = 3, SelEnd = 20, CaretOn = true, CaretX = 5, CaretH = 15 };

		var before = 0L;
		for (var frame = 0; frame < 110; frame++)
		{
			if (frame == 10)
				before = GC.GetAllocatedBytesForCurrentThread();
			p.Atlas.BeginFrame();
			p.Quads.Clear();
			p.Text.Text(command, spans, default, o, false, Space(1.5f), All, p.Quads);
			p.Text.Multiline(field, new TextFont { Size = 20 }, UiColor.White, new BoundingBox(0, 0, 60, 80), 1, Space(1.5f), All, p.Quads);
			foreach (var page in p.Atlas.Pages)
				page.TakeChanged();
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.True(p.Atlas.Pages.Count > 1);
	}
}
