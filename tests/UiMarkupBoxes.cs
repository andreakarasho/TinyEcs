using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

// The page engine's boxes against the ones its Rust original recorded (fixtures/classic_boxes).
[Collection("Ui")]
public class UiMarkupBoxesTests
{
	private static PageRig Page(string css, string body, MarkupHooks? hooks = null)
	{
		var p = new PageRig($"<!doctype html><html><head><style>{css}</style></head><body>{body}</body></html>", hooks);
		p.Update(4);
		return p;
	}

	private static readonly MarkupHooks Sprite = new() { Image = (_, _, r) => r.Repeat ? null : r.Src == "sprite:7" ? new Vector2(30, 20) : Vector2.Zero };

	/// The elements' boxes from the page's corner, as the fixtures list them.
	private static IEnumerable<float> At(PageRig p, params string[] ids)
	{
		p.Update(2);
		var o = p.Box(p.Root);
		return ids.SelectMany(i =>
		{
			var (x, y, w, h) = p.Box(p.E(i));
			return new[] { x - o.X, y - o.Y, w, h };
		});
	}

	private static float[] Doc(PageRig p, ulong e)
	{
		var (x, y, w, h) = p.Box(e);
		return [x, y, w, h];
	}

	private static void Frozen(string key, IEnumerable<float> got, [CallerFilePath] string file = "")
	{
		var text = File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "fixtures", "classic_boxes", key + ".txt"));
		// `Vec2(1.0, 2.0)`: every number but the type's 2.
		var want = Regex.Matches(text.Replace("Vec2", ""), @"-?\d+(\.\d+)?").Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
		// The recorded boxes are in 64ths of a pixel.
		var all = got.ToArray();
		Assert.True(want.Length == all.Length && want.Zip(all).All(x => MathF.Abs(x.First - x.Second) < 1f / 64), $"{key}: [{string.Join(", ", all)}] is not [{string.Join(", ", want)}]");
	}

	private static ulong Window(PageRig p, Val width, Val height, float x = 20, float y = 30)
	{
		var win = p.World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = width, Height = height });
		win.AddChild(p.Root);
		p.Update(3);
		return win.ID;
	}

	[Fact]
	public void Insets_and_the_stretch_size_a_tiled_image()
		=> Frozen("bg_tiled", At(Page(@"body { position: relative; width: 200px; height: 100px } div { background-image: url(""sprite:7"") }
			#mid { position: absolute; top: 0; bottom: 0; width: 60px; background-repeat: repeat }
			#row { position: absolute; left: 100px; top: 0; display: flex; height: 50px; background-image: none } #s { width: 20px; background-repeat: repeat-x }",
			"<div id=mid></div><div id=row><div id=s></div></div>", Sprite), "mid", "s"));

	[Fact]
	public void Borders_take_no_room_unless_they_ask()
	{
		Frozen("border_room", At(Page("#a { width: 50px; height: 50px; border: 2px solid red } #c { width: 100%; height: 10px }", "<div id=a><div id=c></div></div>"), "a", "c"));
		Frozen("border_layout", At(Page(".b { display: flex; width: 50px; height: 30px; border: 3px solid red; align-items: flex-start } .b > div { width: 5px; height: 5px } #on { -ui-border-layout: true }",
			"<div class=b id=off><div id=x></div></div><div class=b id=on><div id=y></div></div>"), "off", "x", "on", "y"));
	}

	[Fact]
	public void Every_element_contains_its_absolute_children()
	{
		Frozen("abs_parent", At(Page(@"body { padding: 20px } #c { position: absolute; left: 5px; top: 5px; width: 4px; height: 4px }
			#a, #b { width: 6px; height: 6px } #a { position: absolute; left: 0; top: 0; background-color: red } #b { background-color: blue }",
			"<div id=p><div id=c></div></div><div id=q><div id=a></div><div id=b></div></div>"), "p", "c", "q", "a", "b"));
		Frozen("static", At(Page(@"body { padding: 10px } .s { position: static } #p { width: 50px; height: 30px } #c { position: absolute; left: 5px; top: 5px; width: 4px; height: 4px }
			#a { position: absolute; left: 0; top: 0; width: 60px; height: 60px; background-color: red } #b { width: 20px; height: 20px; background-color: blue }",
			"<div id=q><div id=a></div><div id=b class=s></div></div><div id=p class=s><div id=c></div></div>"), "b", "p", "c"));
		var body = Page("body { position: relative; background-image: url(sprite:7) } #a { position: absolute; left: 2px; top: 3px; width: 4px; height: 4px }", "<div id=a></div>", Sprite);
		Frozen("bg_body", At(body, "a"));
		Assert.Equal([0f, 0, 30, 20], Doc(body, body.Root));
	}

	[Fact]
	public void A_fixed_box_is_placed_in_its_parent()
	{
		var p = Page(@"body { width: 300px; height: 200px; padding: 50px; overflow: hidden } .wrap { position: relative; width: 120px; height: 30px }
			.dd { position: fixed; top: 40px; left: 0; min-width: 100%; height: 60px; background: rgb(0, 0, 255) }", "<div class=wrap id=w><div class=dd id=dd></div></div>");
		var (w, d) = (p.Box(p.E("w")), p.Box(p.E("dd")));
		Assert.Equal((w.X, w.Y + 40, 120, 60), d);
	}

	[Fact]
	public void A_percent_flex_item_is_of_the_whole_box()
	{
		var p = Page(@"body { width: 400px; height: 300px } #row { display: flex; column-gap: 12px; padding: 0 4px; height: 50px }
			#left { width: 38%; flex-shrink: 0 } #grow { flex: 1 1 0 } #fixed { width: 30px; margin-left: 6px; flex-shrink: 0 }
			#col { display: flex; flex-direction: column; row-gap: 10px; height: 200px } #top { height: 50% } #bar { height: 20px }",
			"<div id=row><div id=left></div><div id=grow></div><div id=fixed></div></div><div id=col><div id=top></div><div id=bar></div></div>");
		string[] ids = ["row", "left", "grow", "fixed", "col", "top", "bar"];
		// 38% of the 392 in the padding; #grow has what that, 30 + 6 and two gaps leave.
		Is([0, 0, 400, 50], [4, 0, 148.96f, 50], [164.96f, 0, 183.04f, 50], [366, 0, 30, 50]);
		p.Docs.SetStyle(p["row"], "padding", "0 20px");
		Is([0, 0, 400, 50], [20, 0, 136.8f, 50], [168.8f, 0, 163.2f, 50], [350, 0, 30, 50]);
		p.Docs.SetStyle(p["left"], "width", "50px");
		Is([0, 0, 400, 50], [20, 0, 50, 50], [82, 0, 250, 50], [350, 0, 30, 50]);

		void Is(params float[][] row)
		{
			// The column is the same each time: half of its 200, a gap, the bar.
			float[] want = [.. row.SelectMany(box => box), 0, 50, 400, 200, 0, 50, 400, 100, 0, 160, 400, 20];
			var got = At(p, ids).ToArray();
			Assert.True(want.Zip(got).All(x => MathF.Abs(x.First - x.Second) < 1f / 64), string.Join(", ", got));
		}
	}

	[Fact]
	public void A_cut_line_ends_in_dots()
	{
		string Drawn(string css)
		{
			var p = Page($"body {{ width: 400px; font-size: 10px }} #a {{ white-space: nowrap; overflow: hidden; {css} }}", "<div id=a>abcdefghijklmnopqrstuvwxyz</div>");
			return p.App.GetResource<UiRenderCommands>().Span.ToArray().Single(c => c.CommandType == TinyEcs.Bevy.UI.Paint.RenderCommandType.Text).Text.Text!;
		}
		const string all = "abcdefghijklmnopqrstuvwxyz";
		Assert.Equal(all, Drawn("width: 60px"));
		Assert.Equal(all, Drawn("width: 300px; text-overflow: ellipsis"));
		// 6 px a letter: ten fit, three of them the dots.
		Assert.Equal("abcdefg...", Drawn("width: 60px; text-overflow: ellipsis"));
		Assert.Equal("...", Drawn("width: 2px; text-overflow: ellipsis"));
	}

	[Fact]
	public void A_value_without_effect_is_reported_once_a_page()
	{
		var hooks = new MarkupHooks { Color = v => v.StartsWith("hue(") ? TinyEcs.Bevy.UI.Paint.Color.Black : null };
		foreach (var (css, ok) in new[]
		{
			("width: 10px", true), ("width: calc(1px + 2px)", false), ("display: table", false), ("color: hue(3)", true), ("color: hsb(1)", false), ("border-top-style: dashed", false),
			("line-height: 2", true), ("line-height: tall", false), ("letter-spacing: 5%", false), ("text-transform: full-width", false), ("box-shadow: 0 1px 2px red", true), ("box-shadow: inset 0 0 1px red", false), ("background-position: center", true), ("overflow-x: overlay", false),
			("z-index: auto", true), ("font-weight: 600", true), ("text-align: justify", false), ("border-top-left-radius: 50%", false),
			("backdrop-filter: blur(8px)", true), ("backdrop-filter: none", true), ("backdrop-filter: blur(50%)", false), ("backdrop-filter: blur(2px) saturate(2)", false),
		})
		{
			var d = CssSheet.ParseDecls(css, new()).Single();
			Assert.True(CssCheck.Understood(d.Prop, d.Value, hooks) == ok, css);
		}
		var said = new List<string>();
		var was = CssValue.Warning;
		CssValue.Warning = said.Add;
		try { Page("#a, #b { display: table; width: 4px } #c { display: table }", "<div id=a></div><div id=b></div>"); }
		finally { CssValue.Warning = was; }
		Assert.Single(said, m => m.EndsWith("`display: table` has no effect"));
	}

	[Fact]
	public void An_emptied_element_keeps_its_line()
	{
		var p = Page("body { width: 200px; font-size: 16px } #s { background-color: red }", "<div id=s></div><div id=t></div>");
		p.Docs.SetText(p["s"], "");
		var got = At(p, "s", "t").ToArray();
		// The fixture's line is its font's (19); this one the test measurer's, 1.2 of the size.
		Assert.Equal([0f, 0, 200, 19, 0, 19, 200, 0], got.Select(v => MathF.Round(v, MidpointRounding.AwayFromZero)));
		Assert.Equal("", p.Docs.TextContent(p["s"]));
	}

	[Fact]
	public void A_body_fills_its_window_or_the_screen()
	{
		var p = Page("body { position: relative; width: 100%; height: 100% } #a { position: absolute; right: 0; bottom: 0; width: 50%; height: 10px; background-color: red }", "<div id=a></div>");
		Window(p, Val.Px(300), Val.Px(200));
		Assert.Equal([20f, 30, 300, 200], Doc(p, p.Root));
		Frozen("window/laid_out", At(p, "a"));

		const string css = "body { position: relative; width: 100%; height: 100% } #input { position: absolute; left: 0; bottom: 6px; width: 100%; height: 22px }";
		p = Page(css, "<div id=input></div>");
		Frozen("full/screen", Doc(p, p.Root).Concat(At(p, "input")));
		Window(p, Val.Percent(100), Val.Percent(100), 0, 0);
		Frozen("full/window", At(p, "input"));

		p = Page("body { position: relative; width: 100%; height: 100% } #a { width: 120px; height: 30px }", "<div id=a></div>");
		Window(p, Val.Auto, Val.Auto);
		// 100% of a window that is as large as what is in it is what is in it.
		Assert.Equal([20f, 30, 120, 30], Doc(p, p.Root));

		p = Page("body { position: absolute; left: 532px; top: 8px; width: 100px; height: 24px } #open { width: 100px; height: 24px; background-color: red }", "<div id=open></div>");
		var win = Window(p, Val.Auto, Val.Auto);
		Frozen("abs_body", At(p, "open").Concat(Doc(p, win)));
	}

	[Fact]
	public void What_hangs_off_the_body_keeps_its_place()
	{
		var p = Page(@"body { position: relative; width: 100px; height: 50px } #k, #h { position: absolute; width: 16px; height: 16px }
			#k { left: 10px; top: -20px; background-color: red } #h { right: 5px; bottom: -29px; background-color: blue }", "<div id=k></div><div id=h></div>");
		Frozen("overhang", Doc(p, p.Root));
		Assert.Equal([10f, -20, 16, 16, 79, 63, 16, 16], At(p, "k", "h"));
	}

	// A list 100x80 of twenty 20px rows.
	private const string ListCss = "body { width: 100px; height: 80px } #list { width: 100px; height: 80px; overflow-y: scroll; background-color: black } #list div { height: 20px; background-color: blue } ";
	private static readonly string List = $"<div id=list>{string.Concat(Enumerable.Range(0, 20).Select(i => $"<div id=r{i}></div>"))}</div>";

	[Fact]
	public void A_scrolled_list_moves_its_rows_and_reserves_its_bar()
	{
		var p = Page(ListCss, List);
		string[] ids = ["list", "r0", "r1", "r5"];
		Frozen("scroll/before", At(p, ids));
		p.Docs.SetStyle(p["list"], "color", "red");
		p.Update();
		Assert.Equal(114, p.Box(p.E("list")).W);
		var layout = p.App.GetResource<UiLayoutContext>();
		layout.SetScrollPosition(p.E("list"), new Vector2(0, 40));
		Frozen("scroll/after", At(p, ids));
		var data = layout.GetScrollContainerData(UiElementId.Of(p.E("list")).Id);
		Frozen("scroll/content", [data.ContentDimensions.Height, data.ContentDimensions.Height - data.ScrollContainerDimensions.Height]);
	}

	[Fact]
	public void A_full_scroll_box_does_not_squeeze_what_has_no_height()
	{
		string Css(string overflow) => "#box { display: flex; flex-direction: column; width: 100px; height: 60px; overflow-y: " + overflow + " } #in { height: 30px; flex: none } #rest { height: 90px; flex: none }";
		const string Body = "<div id=box><div id=title><div id=in></div></div><div id=rest></div></div>";
		var p = Page(Css("auto"), Body);
		Assert.Equal((30f, p.Box(p.E("title")).Y + 30), (p.Box(p.E("title")).H, p.Box(p.E("rest")).Y));
		Assert.Equal(0, Page(Css("visible"), Body) is var q ? q.Box(q.E("title")).H : -1);
	}

	[Fact]
	public void A_sticky_box_stays_in_view_as_far_as_its_parent_reaches()
	{
		var p = Page("#box { width: 100px; height: 100px; overflow: auto scroll; overflow-x: scroll } #row { display: flex; flex-direction: row; flex: none; width: 300px; height: 40px } "
			+ "#num { position: sticky; left: 0; width: 20px; height: 40px; flex: none; background-color: red } #code { width: 280px; flex: none; background-color: blue }",
			"<div id=box><div id=row><div id=num></div><div id=code></div></div></div>");
		var x = p.Box(p.E("num")).X;
		p.App.GetResource<UiLayoutContext>().SetScrollPosition(p.E("box"), new Vector2(150, 0));
		p.Update();
		Assert.Equal((x, x + 20 - 150), (p.Box(p.E("num")).X, p.Box(p.E("code")).X));
		// Over what scrolls under it.
		var painted = p.App.GetResource<UiRenderCommands>().Span.ToArray().Where(c => c.CommandType == TinyEcs.Bevy.UI.Paint.RenderCommandType.Rectangle).Select(c => c.Rectangle.BackgroundColor.R > 0).ToList();
		Assert.Equal([false, true], painted);
	}

	[Fact]
	public void A_new_selected_item_scrolls_into_view_by_its_own_box()
	{
		var p = Page(ListCss, List);
		p.World.Entity(p.E("list")).Set(new ListBox());
		// A dead row leaves its index, and its box in the last layout, to the new one.
		p.Docs.Remove(p["r19"]);
		p.Update(3);
		var old = p.E("r10");
		var row = p.World.Entity().Set(UiNode.Default with { Width = Val.Px(100), Height = Val.Px(20) }).Set(new ListItem());
		p.World.Entity(p.E("list")).AddChild(row);
		row.Set(new Selected());
		p.Update(4);
		// Nineteen rows before it in a view four rows high.
		Assert.Equal(320, p.World.Get<ScrollPosition>(p.E("list")).OffsetY);
		p.World.Entity(old).Set(new Focused());
		p.Update(4);
		Assert.Equal(200, p.World.Get<ScrollPosition>(p.E("list")).OffsetY);
	}

	[Fact]
	public void A_stable_gutter_lays_out_the_bar_on_either_side()
	{
		foreach (var (key, extra) in new[] { ("stable/ltr", ""), ("stable/rtl", "direction: rtl") })
		{
			var p = Page($"{ListCss} #list {{ padding: 0 4px; scrollbar-width: 14px; scrollbar-gutter: stable; {extra} }}", List);
			Frozen(key, At(p, "list", "r0", "r5"));
			var bar = p.App.GetResource<ScrollbarOverlays>().Bars.Single(b => b.Entity == p.E("list"));
			Frozen($"{key}_lane", [bar.TrackX - p.Box(p.Root).X]);
		}
	}

	[Fact]
	public void A_lane_of_the_hosts_keeps_no_strip()
	{
		var p = Page($"{ListCss} #list {{ scrollbar-width: 34px }}", List);
		Assert.Equal(134, p.Box(p.E("list")).W);
		p.Docs.SetScrollLane(p["list"], new UiScrollbarLane { Gap = 8 });
		p.Update(3);
		Frozen("scroll_lane", At(p, "list", "r0"));
	}

	[Fact]
	public void Editing_the_box_keeps_the_gutter()
	{
		var p = Page($"{ListCss} #list {{ padding: 0 4px; scrollbar-width: 14px; scrollbar-gutter: stable }}", List);
		foreach (var (property, value) in new[] { ("width", "120px"), ("width", "110px"), ("padding-right", "6px"), ("padding-left", "2px"), ("width", "90px") })
		{
			p.Docs.SetStyle(p["list"], property, value);
			Frozen($"gutter_edit/{property}_{value}", At(p, "list", "r0"));
		}
	}
}
