using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using TaffySharp;
using TinyEcs.Bevy.UI;
using Tf = TaffySharp;

namespace TinyEcs.Tests;

public class TaffyLayoutTests
{
	/// 10px per character, font size per line, greedy word wrap.
	private sealed class Mono : ITextMeasurer
	{
		public int Calls;

		public Dimensions MeasureText(ReadOnlySpan<char> text, ushort fontId, ushort fontSize, float letterSpacing, float maxWidth = 0)
		{
			Calls++;
			var lines = new List<int>();
			foreach (var para in text.ToString().Split('\n'))
			{
				var cur = 0;
				var words = para.Split(' ');
				for (var k = 0; k < words.Length; k++)
				{
					var len = words[k].Length;
					if (k > 0 && maxWidth > 0 && (cur + 1 + len) * 10 > maxWidth)
					{
						lines.Add(cur);
						cur = len;
					}
					else
					{
						cur += len + (k > 0 ? 1 : 0);
					}
				}
				lines.Add(cur);
			}
			return new Dimensions(lines.Max() * 10, lines.Count * fontSize);
		}
	}

	private static Dimension Len(float v) => Dimension.Length(v);
	private static Dimension Pct(float v) => Dimension.Percent(v);

	/// What NodeStyle gives a node by default: nothing flexes, children at the start.
	private static Style St(Dimension w, Dimension h) => new()
	{
		Size = new(w, h),
		MinSize = new(LengthPercentageAuto.Length(0), LengthPercentageAuto.Length(0)),
		FlexShrink = 0,
		JustifyContent = TaffySharp.AlignContent.FlexStart,
		AlignItems = Tf.AlignItems.FlexStart,
	};

	private static Style Fx(float w, float h) => St(Len(w), Len(h));

	private static Style Col(Style s)
	{
		s.FlexDirection = Tf.FlexDirection.Column;
		return s;
	}

	private static Style PadGap(Style s, float pad, float gap)
	{
		var p = LengthPercentage.Length(pad);
		s.Padding = new(p, p, p, p);
		s.Gap = new(LengthPercentage.Length(gap), LengthPercentage.Length(gap));
		return s;
	}

	private static Style Abs(Style s, float left, float top)
	{
		s.Position = Position.Absolute;
		s.Inset = new(LengthPercentageAuto.Length(left), LengthPercentageAuto.Auto, LengthPercentageAuto.Length(top), LengthPercentageAuto.Auto);
		return s;
	}

	private abstract record Op;
	private sealed record Open(string Name, Style Style) : Op;
	private sealed record ScrollOp(string Name, Style Style) : Op;
	private sealed record Txt(string Text, TextConfig Config) : Op;
	private sealed record Close : Op;

	private static readonly TextConfig Ten = new() { FontSize = 10 };
	private static Txt T(string s) => new(s, Ten);
	private static readonly Close C = new();

	private static TaffyLayout New(Mono? m = null) => new(new Dimensions(400, 300), m ?? new Mono());

	private static void Declare(TaffyLayout t, params Op[] ops)
	{
		t.BeginLayout();
		foreach (var op in ops)
		{
			switch (op)
			{
				case Open o:
					t.OpenElement(new ElementDeclaration { Id = ElementId.Hash(o.Name) }, o.Style);
					break;
				case ScrollOp o:
					t.OpenElement(new ElementDeclaration { Id = ElementId.Hash(o.Name), Scroll = ScrollConfig.VerticalScroll }, o.Style);
					break;
				case Txt x:
					t.AddText(x.Text, x.Config);
					break;
				default:
					t.CloseElement();
					break;
			}
		}
		t.EndLayout();
	}

	private static (float, float, float, float) Bb(TaffyLayout t, string name)
	{
		var d = t.ElementData(ElementId.Hash(name));
		Assert.True(d.Found, $"{name} not laid out");
		var b = d.BoundingBox;
		return (b.X, b.Y, b.Width, b.Height);
	}

	/// The box of <paramref name="owner"/>'s text run.
	private static (float, float, float, float) TextBb(TaffyLayout t, string owner)
	{
		var b = t.ElementData(ElementId.HashNumber(0, ElementId.Hash(owner).Id)).BoundingBox;
		return (b.X, b.Y, b.Width, b.Height);
	}

	[Fact]
	public void Every_command_carries_the_place_of_the_window_it_is_in()
	{
		var t = New();
		ElementDeclaration El(string name) => new() { Id = ElementId.Hash(name), BackgroundColor = new Color(255, 255, 255, 255) };
		t.BeginLayout();
		t.OpenElement(El("win"), Abs(Fx(100, 50), 10.5f, 4));
		t.OpenElement(El("field"), Fx(40, 20));
		t.AddText("hi", Ten);
		t.CloseElement();
		t.OpenElement(El("popup") with { Floating = new FloatingConfig { ZIndex = 1 } }, Abs(Fx(10, 10), 3, 3));
		t.CloseElement();
		t.CloseElement();
		t.OpenElement(El("other"), Abs(Fx(20, 20), 200.25f, 30));
		t.CloseElement();
		var at = t.EndLayout().ToArray().Select(c => c.Window).ToArray();
		Vector2 win = new(10.5f, 4), other = new(200.25f, 30);
		// The popup is a z root of its own, painted last, and still the window's.
		Assert.Equal([win, win, win, other, win], at);
	}

	// A sticky window is painted after its siblings, and is still a window of its own.
	[Fact]
	public void A_sticky_window_carries_its_own_place()
	{
		var t = New();
		ElementDeclaration El(string name) => new() { Id = ElementId.Hash(name), BackgroundColor = new Color(255, 255, 255, 255) };
		void Window(string name, float width, bool sticky)
		{
			t.OpenElement(El(name) with { Sticky = sticky ? Vector2.Zero : null }, Fx(width, 20));
			t.OpenElement(El(name + "/in"), Fx(5, 5));
			t.CloseElement();
			t.CloseElement();
		}
		t.BeginLayout();
		Window("first", 10.5f, sticky: true);
		Window("second", 20.25f, sticky: false);
		Window("third", 30, sticky: true);
		t.OpenElement(El("float"), Abs(Fx(10, 10), 3, 40));
		t.CloseElement();
		var at = t.EndLayout().ToArray().Select(c => c.Window).ToArray();
		Vector2 first = default, second = new(10.5f, 0), third = new(30.75f, 0);
		Assert.Equal([second, second, first, first, third, third, new(3, 40)], at);
	}

	// With no scroll box around it, a sticky window stays in the flow, whatever another window scrolls.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void A_sticky_window_does_not_follow_another_windows_scroll_box(bool first)
	{
		var t = New();
		void Sticky(string name)
		{
			t.OpenElement(new() { Id = ElementId.Hash(name), Sticky = Vector2.Zero }, Fx(30, 20));
			t.CloseElement();
		}
		void Layout()
		{
			t.BeginLayout();
			if (first) Sticky("window");
			t.OpenElement(new() { Id = ElementId.Hash("list"), Scroll = new ScrollConfig(false, true) }, Fx(100, 50));
			t.OpenElement(new() { Id = ElementId.Hash("content") }, Fx(100, 400));
			Sticky("inside");
			t.CloseElement();
			t.CloseElement();
			if (!first) Sticky("window");
			t.EndLayout();
		}
		Layout();
		t.SetScrollPosition(ElementId.Hash("list"), new Vector2(0, 80));
		Layout();
		Assert.Equal(-80, Bb(t, "content").Item2);
		Assert.Equal((first ? 30f : 0f, 0f, 30f, 20f), Bb(t, "inside"));
		Assert.Equal((first ? 0f : 100f, 0f, 30f, 20f), Bb(t, "window"));
	}

	[Fact]
	public void A_percent_is_of_the_whole_parent_whatever_its_siblings_take()
	{
		var t = New();
		Style P(float a, float b) => St(Pct(a), Pct(b));
		Declare(t, new Open("box", PadGap(Fx(210, 150), 10, 10)), new Open("a", Fx(30, 30)), C, new Open("p1", P(0.5f, 0.5f)), C, new Open("p2", P(0.25f, 1)), C, C);
		// 190 by 130 inside the padding.
		Assert.Equal((10f, 10f, 30f, 30f), Bb(t, "a"));
		Assert.Equal((50f, 10f, 95f, 65f), Bb(t, "p1"));
		Assert.Equal((155f, 10f, 47.5f, 130f), Bb(t, "p2"));

		Declare(t, new Open("box", Col(PadGap(Fx(150, 210), 10, 10))), new Open("a", Fx(30, 30)), C, new Open("p1", P(0.5f, 0.5f)), C, C);
		Assert.Equal((10f, 50f, 65f, 95f), Bb(t, "p1"));
	}

	[Fact]
	public void A_growing_sibling_takes_what_a_percent_leaves()
	{
		var t = New();
		var grow = St(Dimension.Auto, Len(10));
		grow.FlexGrow = 1;
		grow.FlexBasis = Len(0);
		Declare(t, new Open("row", PadGap(Fx(300, 100), 0, 10)), new Open("p", St(Pct(0.5f), Len(10))), C, new Open("g", grow), C, new Open("f", Fx(40, 10)), C, C);
		// 300 less 150, 40 and two gaps.
		Assert.Equal(150f, Bb(t, "p").Item3);
		Assert.Equal(90f, Bb(t, "g").Item3);
		Assert.Equal(260f, Bb(t, "f").Item1);
	}

	[Fact]
	public void Text_in_a_row_wraps_to_what_its_siblings_leave()
	{
		var t = New();
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T("hello there general kenobi"), C);
		// Four words, no two of which fit. The box is what it was given, not its widest line.
		Assert.Equal((0f, 0f, 100f, 40f), TextBb(t, "row"));
		Assert.Equal(40f, Bb(t, "row").Item4);
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T("aaaa bbbb"), new Open("btn", Fx(30, 10)), C, C);
		Assert.Equal((0f, 0f, 70f, 20f), TextBb(t, "row"));
		Assert.Equal(70f, Bb(t, "btn").Item1);
		// No narrower than its longest word: then the sibling is over the edge.
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T("aaaa bbbb"), new Open("btn", Fx(80, 10)), C, C);
		Assert.Equal((0f, 0f, 40f, 20f), TextBb(t, "row"));
		Assert.Equal(40f, Bb(t, "btn").Item1);
		// Chinese has a break behind each letter.
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T("aa\u4E2D\u6587\u4E2D\u6587"), new Open("btn", Fx(80, 10)), C, C);
		Assert.Equal((0f, 0f, 20f), (TextBb(t, "row").Item1, TextBb(t, "row").Item2, TextBb(t, "row").Item3));
	}

	/// Beside a button that leaves 20: a text gets as narrow as a letter where lines may break behind each, else as its word.
	[Theory]
	[InlineData("\u4E2D\u6587\u4E2D\u6587", 20)] // Chinese
	[InlineData("\U00020000\U00020001\U00020002", 20)] // the rarer half of it, two chars each
	[InlineData("\uAC00\uAC01\uAC02\uAC03", 40)] // Korean
	[InlineData("\uFE8D\uFE8F\uFE95\uFE99", 40)] // Arabic and Hebrew forms
	[InlineData("\uFB2A\uFB2B\uFB2C\uFB2D", 40)]
	[InlineData("\uE000\uE001\uE002\uE003", 40)] // icons of a font
	[InlineData("\U0001F600\U0001F601\U0001F602", 60)] // emoji
	public void Only_Chinese_and_Japanese_break_behind_each_letter(string text, float width)
	{
		var t = New();
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T(text), new Open("btn", Fx(80, 10)), C, C);
		Assert.Equal(width, TextBb(t, "row").Item3);
	}

	[Fact]
	public void Text_wraps_only_under_a_sized_parent()
	{
		var t = New();
		var nowrap = new TextConfig { FontSize = 10, WrapMode = TextWrapMode.None };
		Declare(t,
			new Open("col", Col(PadGap(St(Len(100), Dimension.Auto), 5, 0))),
			T("hello there general kenobi"),
			// Sized by its content: grows to its text, overflowing the column.
			new Open("fit", St(Dimension.Auto, Dimension.Auto)), T("you are a bold one"), C,
			new Open("nowrap", St(Len(50), Dimension.Auto)), new Txt("no wrap at all", nowrap), C,
			C);
		Assert.Equal((5f, 5f, 70f, 40f), TextBb(t, "col"));
		Assert.Equal(180f, Bb(t, "fit").Item3);
		Assert.Equal(10f, TextBb(t, "fit").Item4);
		Assert.Equal((5f, 55f, 140f, 10f), TextBb(t, "nowrap"));
	}

	[Fact]
	public void Newlines_text_breaks_at_newlines_only()
	{
		var t = New();
		var pre = new TextConfig { FontSize = 10, WrapMode = TextWrapMode.Newlines };
		const string text = "hello there\ngeneral kenobi";
		Declare(t,
			new Open("col", Col(St(Len(100), Dimension.Auto))), new Txt(text, pre), C,
			new Open("row", St(Len(100), Dimension.Auto)), new Txt(text, pre), C);
		Assert.Equal((0f, 0f, 140f, 20f), TextBb(t, "col"));
		Assert.Equal((100f, 0f, 140f, 20f), TextBb(t, "row"));
		Assert.Equal(20f, Bb(t, "col").Item4);

		// The same run wraps once its mode says so, and is whole again after.
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), T(text), C);
		Assert.Equal((0f, 0f, 100f, 40f), TextBb(t, "row"));
		Declare(t, new Open("row", St(Len(100), Dimension.Auto)), new Txt(text, pre), C);
		Assert.Equal((0f, 0f, 140f, 20f), TextBb(t, "row"));
	}

	[Fact]
	public void Scroll_offsets_children_not_absolute_ones()
	{
		var t = New();
		Op[] ops =
		[
			new ScrollOp("list", Col(PadGap(Fx(100, 50), 4, 2))),
			new Open("r1", Fx(92, 40)), C,
			new Open("r2", Fx(92, 40)), new Open("pin", Abs(Fx(5, 5), 1, 1)), C, C,
			new Open("r3", Fx(120, 40)), C,
			new Open("badge", Abs(Fx(5, 5), 1, 1)), C,
			C,
		];
		Declare(t, ops);
		t.SetScrollPosition(ElementId.Hash("list"), new Vector2(0, 30));
		Declare(t, ops);
		var s = t.Scroll[0];
		Assert.True(s.OpenThisFrame);
		Assert.Equal((128f, 132f, 50f, 30f), (s.Content.Width, s.Content.Height, s.Container.Height, s.Position.Y));
		Assert.Equal((4f, -26f, 92f, 40f), Bb(t, "r1"));
		// In a scrolled row: scrolls with it. On the container itself: stays put.
		Assert.Equal((5f, 17f), (Bb(t, "pin").Item1, Bb(t, "pin").Item2));
		Assert.Equal((1f, 1f), (Bb(t, "badge").Item1, Bb(t, "badge").Item2));
	}

	[Fact]
	public void Scroll_position_is_clamped_to_the_content()
	{
		var t = New();
		t.Scroll.Add(new TaffyLayout.ScrollState { Id = ElementId.Hash("list").Id, Position = new Vector2(5, 500) });
		t.Scroll.Add(new TaffyLayout.ScrollState { Id = 7 });
		Declare(t, new ScrollOp("list", Col(Fx(100, 50))), new Open("r1", Fx(10, 60)), C, C);
		Assert.Equal(new Vector2(0, 10), t.Scroll[0].Position);
		Assert.Equal(-10f, Bb(t, "r1").Item2);
		// The stale entry stays (UpdateScrollContainers prunes it), after the live ones.
		Assert.Equal((2, 7u, false), (t.Scroll.Count, t.Scroll[1].Id, t.Scroll[1].OpenThisFrame));
	}

	[Fact]
	public void Overflow_follows_the_alignment()
	{
		var t = New();
		var parent = Fx(100, 40);
		parent.JustifyContent = TaffySharp.AlignContent.Center;
		parent.AlignItems = Tf.AlignItems.FlexEnd;
		Declare(t, new Open("box", parent), new Open("a", Fx(80, 60)), C, new Open("b", Fx(80, 10)), C, C);
		Assert.Equal((-30f, -20f, 80f, 60f), Bb(t, "a"));
		Assert.Equal((50f, 30f, 80f, 10f), Bb(t, "b"));
	}

	[Fact]
	public void Absolute_insets_resolve_against_the_parent_box()
	{
		var t = New();
		var pin = Fx(20, 20);
		pin.Position = Position.Absolute;
		pin.Inset = new(LengthPercentageAuto.Auto, LengthPercentageAuto.Length(10), LengthPercentageAuto.Auto, LengthPercentageAuto.Length(5));
		var half = St(Pct(0.25f), Len(10));
		half.Position = Position.Absolute;
		half.Inset = new(LengthPercentageAuto.Percent(0.5f), LengthPercentageAuto.Auto, LengthPercentageAuto.Length(0), LengthPercentageAuto.Auto);
		Declare(t, new Open("box", PadGap(Fx(200, 100), 10, 0)), new Open("pin", pin), C, new Open("half", half), C, C);
		Assert.Equal((170f, 75f, 20f, 20f), Bb(t, "pin"));
		Assert.Equal((100f, 0f, 50f, 10f), Bb(t, "half"));
	}

	private static List<(uint, BoundingBox)> All(TaffyLayout t) => t.Elems.Select(e => (e.Id, e.BBox)).ToList();

	[Fact]
	public void The_tree_is_retained_and_only_changes_relayout()
	{
		var m = new Mono();
		var t = New(m);
		// One style instance per element, as the layout system's cache hands them back.
		var col = Col(PadGap(St(Len(100), Dimension.Auto), 5, 2));
		var a = St(Dimension.Auto, Dimension.Auto);
		var b = Fx(50, 20);
		var row = St(Len(200), Dimension.Auto);
		var p = St(Pct(0.5f), Len(10));
		Op[] Frame(string label, bool bInRow)
		{
			var ops = new List<Op> { new Open("col", col), new Open("a", a), T(label), C };
			if (!bInRow)
				ops.AddRange([new Open("b", b), C]);
			ops.AddRange([C, new Open("row", row), T("hello there general kenobi"), new Open("p", p), C]);
			if (bInRow)
				ops.AddRange([new Open("b", b), C]);
			ops.Add(C);
			return ops.ToArray();
		}
		Declare(t, Frame("aaa", false));
		var first = All(t);
		Assert.True(m.Calls > 0);
		Assert.Equal(t.Elems.Count, t.Tree.TotalNodeCount());

		// Unchanged: identical boxes, and Taffy's cache answers without measuring.
		m.Calls = 0;
		Declare(t, Frame("aaa", false));
		Assert.Equal(first, All(t));
		Assert.Equal(0, m.Calls);

		// A changed leaf is measured again and moves what depends on it.
		Declare(t, Frame("aaaa bbbb cccc", false));
		Assert.True(m.Calls > 0);
		Assert.Equal(140f, Bb(t, "a").Item3);
		Assert.Equal(5f + 10 + 2, Bb(t, "b").Item2);

		// Moved to another parent: laid out there; the tree keeps one node per element.
		Declare(t, Frame("aaa", true));
		// Behind the column of 100, the text, which shrinks to its longest word, and half of 200.
		Assert.Equal(100f + 70 + 100, Bb(t, "b").Item1);
		Assert.Equal(t.Elems.Count, t.Tree.TotalNodeCount());
		// ...and back, then dropped.
		Declare(t, Frame("aaa", false));
		Assert.Equal(first, All(t));
		Declare(t, new Open("col", Fx(10, 10)), C);
		Assert.Equal(2, t.Tree.TotalNodeCount());
	}

	// ── emit ─────────────────────────────────────────────────────────────

	private static ElementDeclaration El(string name) => new() { Id = ElementId.Hash(name) };
	private static ElementDeclaration Bg(string name) => new() { Id = ElementId.Hash(name), BackgroundColor = new Color(9, 9, 9, 255) };

	/// An absolute element's paint: its own z root, clipped to its parent's clip or not.
	private static ElementDeclaration Float(string name, short z, bool clipToParent)
	{
		var d = Bg(name);
		d.Floating = new FloatingConfig { AttachTo = FloatingAttachTo.Parent, ZIndex = z, ClipTo = clipToParent ? FloatingClipTo.AttachedParent : FloatingClipTo.None };
		return d;
	}

	private static ElementDeclaration Clip(string name) => new() { Id = ElementId.Hash(name), Layout = new LayoutConfig { ClipContent = true } };

	[Fact]
	public void Configs_paint_in_order_around_the_text()
	{
		var t = New();
		t.BeginLayout();
		var a = Bg("a");
		a.CornerRadius = new CornerRadius(4, 4, 4, 4);
		a.Border = new BorderConfig { Color = new Color(1, 2, 3, 255), Width = new BorderWidth(2, 2, 2, 2) };
		a.Shadow = new ShadowConfig { Color = new Color(0, 0, 0, 255), OffsetX = 2, OffsetY = 3, BlurRadius = 4 };
		a.BackdropBlur = 8;
		a.Image = new ImageConfig { Tint = new Color(5, 5, 5, 255) };
		a.Custom = new CustomConfig();
		t.OpenElement(a, Fx(200, 100));
		t.AddText("hi", Ten);
		// A corner radius without a visible background paints nothing.
		var b = El("b");
		b.CornerRadius = new CornerRadius(2, 2, 2, 2);
		t.OpenElement(b, Fx(50, 20));
		t.CloseElement();
		t.CloseElement();
		var kinds = t.EndLayout().ToArray().Select(c => c.CommandType).ToArray();
		Assert.Equal(
			[RenderCommandType.Backdrop, RenderCommandType.Shadow, RenderCommandType.Rectangle, RenderCommandType.Image, RenderCommandType.Custom, RenderCommandType.Text, RenderCommandType.Border],
			kinds);
	}

	[Fact]
	public void Scroll_scissors_and_culling()
	{
		var t = New();
		List<string> Run()
		{
			t.BeginLayout();
			var sc = El("sc");
			sc.Scroll = ScrollConfig.VerticalScroll;
			t.OpenElement(sc, Col(Fx(100, 100)));
			for (var i = 0; i < 6; i++)
			{
				t.OpenElement(Bg($"row{i}"), Fx(80, 40));
				t.CloseElement();
			}
			t.CloseElement();
			// Off the viewport entirely.
			t.OpenElement(Float("off", 0, false), Abs(Fx(10, 10), 1000, 0));
			t.CloseElement();
			return t.EndLayout().ToArray().Select(c => $"{c.CommandType} {c.Id} ").ToList();
		}
		Run();
		t.SetScrollPosition(ElementId.Hash("sc"), new Vector2(0, 90));
		var got = Run();
		Assert.StartsWith("ScissorStart", got[0]);
		// Rows scrolled above the clip are culled; row1 (-50..-10) too, row2 (-10..30) is kept.
		foreach (var (name, kept) in new[] { ("row0", false), ("row1", false), ("row2", true), ("off", false) })
			Assert.True(got.Any(k => k.Contains($" {ElementId.Hash(name).Id} ")) == kept, name);
	}

	[Fact]
	public void Absolute_elements_paint_by_z_and_clip_to_their_parent()
	{
		var t = New();
		t.BeginLayout();
		t.OpenElement(Bg("bg"), Fx(300, 200));
		t.OpenElement(Float("top", 5, false), Abs(Fx(150, 30), 20, 20));
		t.CloseElement();
		t.OpenElement(Clip("clip"), Fx(100, 100));
		t.OpenElement(Clip("inner"), Fx(60, 60));
		t.OpenElement(Float("clipped", 2, true), Abs(Fx(150, 30), 20, 20));
		t.CloseElement();
		t.CloseElement();
		t.CloseElement();
		t.OpenElement(Float("same_z", 2, false), Abs(Fx(150, 30), 20, 20));
		t.CloseElement();
		t.CloseElement();
		var cmds = t.EndLayout().ToArray();
		uint Id(string n) => ElementId.Hash(n).Id;
		var order = cmds.Select(c => (c.CommandType, c.Id)).ToArray();
		(RenderCommandType, uint)[] want =
		[
			(RenderCommandType.Rectangle, Id("bg")),
			(RenderCommandType.ScissorStart, Id("clip")),
			(RenderCommandType.ScissorStart, Id("inner")),
			(RenderCommandType.ScissorEnd, Id("inner")),
			(RenderCommandType.ScissorEnd, Id("clip")),
			(RenderCommandType.ScissorStart, Id("clipped")),
			(RenderCommandType.Rectangle, Id("clipped")),
			(RenderCommandType.ScissorEnd, Id("clipped")),
			(RenderCommandType.Rectangle, Id("same_z")),
			(RenderCommandType.Rectangle, Id("top")),
		];
		Assert.Equal(want, order);
		// The clipped one's scissor is its clip chain: inner within clip.
		var s = cmds.First(c => c.Id == Id("clipped") && c.CommandType == RenderCommandType.ScissorStart);
		Assert.Equal((0f, 0f, 60f, 60f), (s.BoundingBox.X, s.BoundingBox.Y, s.BoundingBox.Width, s.BoundingBox.Height));
	}

	[Fact]
	public void Clips_that_do_not_meet_paint_nothing()
	{
		var t = New();
		t.BeginLayout();
		t.OpenElement(Clip("viewport"), Col(Fx(100, 50)));
		t.OpenElement(El("above"), Fx(100, 80));
		t.CloseElement();
		// Below the viewport, with the float right on its top edge: a slider's thumb scrolled out.
		t.OpenElement(Clip("track"), Fx(100, 16));
		t.OpenElement(Float("thumb", 0, true), Abs(Fx(16, 16), 0, 0));
		t.CloseElement();
		t.CloseElement();
		t.CloseElement();
		var cmds = t.EndLayout().ToArray();
		Assert.DoesNotContain(cmds, c => c.CommandType == RenderCommandType.Rectangle);
	}

	// ── scroll ───────────────────────────────────────────────────────────

	private static TaffyLayout ScrollList(Vector2 pointer, out Op[] ops)
	{
		var t = New();
		ops =
		[
			new ScrollOp("outer", Col(Fx(200, 100))),
			new ScrollOp("inner", Col(Fx(100, 50))), new Open("r", Fx(10, 200)), C, C,
			new Open("tall", Fx(10, 300)), C,
			C,
		];
		Declare(t, ops);
		t.SetPointerState(pointer);
		return t;
	}

	[Fact]
	public void Wheel_scrolls_innermost_under_pointer_and_clamps()
	{
		var t = ScrollList(new Vector2(10, 10), out var ops);
		t.UpdateScrollContainers(new Vector2(0, -2));
		Declare(t, ops);
		Assert.Equal(60f, t.ScrollContainerData(ElementId.Hash("inner")).ScrollPosition.Y);
		Assert.Equal(0f, t.ScrollContainerData(ElementId.Hash("outer")).ScrollPosition.Y);
		// Clamped to content - container (200 - 50).
		t.UpdateScrollContainers(new Vector2(0, -100));
		Assert.Equal(150f, t.ScrollContainerData(ElementId.Hash("inner")).ScrollPosition.Y);
		Declare(t, ops);
		// Outside the inner one: the outer scrolls.
		t.SetPointerState(new Vector2(150, 80));
		t.UpdateScrollContainers(new Vector2(0, -1));
		Assert.Equal(30f, t.ScrollContainerData(ElementId.Hash("outer")).ScrollPosition.Y);
	}

	[Fact]
	public void Prunes_containers_not_laid_out()
	{
		var t = ScrollList(new Vector2(10, 10), out _);
		Declare(t, new Open("x", Fx(10, 10)), C);
		t.UpdateScrollContainers(Vector2.Zero);
		Assert.False(t.ScrollContainerData(ElementId.Hash("inner")).Found);
		Assert.Empty(t.Scroll);
	}

	[Fact]
	public void Vertical_wheel_scrolls_horizontal_only_sideways()
	{
		var t = New();
		var row = Fx(100, 50);
		t.BeginLayout();
		t.OpenElement(new ElementDeclaration { Id = ElementId.Hash("x"), Scroll = new ScrollConfig { Horizontal = true } }, row);
		t.OpenElement(El("w"), Fx(300, 10));
		t.CloseElement();
		t.CloseElement();
		t.EndLayout();
		t.SetPointerState(new Vector2(10, 10));
		t.UpdateScrollContainers(new Vector2(0, -1));
		Assert.Equal(new Vector2(30, 0), t.ScrollContainerData(ElementId.Hash("x")).ScrollPosition);
	}

	[Fact]
	public void Set_scroll_position_ignores_unknown_ids()
	{
		var t = New();
		t.SetScrollPosition(ElementId.Hash("nope"), new Vector2(1, 2));
		Assert.Empty(t.Scroll);
		Assert.False(t.ScrollContainerData(ElementId.Hash("nope")).Found);
	}
}
