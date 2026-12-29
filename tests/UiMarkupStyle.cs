using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

/// Pages in the real schedule. `this[id]` is an element's handle, `E(id)` its entity.
internal sealed class PageRig
{
	public readonly App App = new(new World(), ThreadingMode.Single);
	public readonly MarkupDocuments Docs = new();
	public ulong Root, Doc;
	private readonly List<Action<Commands>> _pending = new();

	public PageRig(string? html = null, MarkupHooks? hooks = null)
	{
		App.AddResource(new MouseInput());
		App.AddResource(new KeyboardInput());
		App.AddResource(Docs);
		App.AddPlugin(new UiPlugin());
		App.AddPlugin(new UiWindowPlugin());
		App.AddPlugin(new UiWidgetsPlugin());
		App.AddPlugin(new UiScrollbarPlugin());
		App.AddPlugin(new MarkupPlugin());
		App.AddSystem((Commands c) =>
		{
			foreach (var a in _pending) a(c);
			_pending.Clear();
		}).InStage(TinyEcs.Bevy.Stage.Update).SingleThreaded().Build();
		Docs.Hooks = hooks ?? new();
		App.Update();
		if (html != null)
			Open(html);
	}

	public World World => App.GetWorld();
	public ulong this[string id] => Docs.ElementById(Doc, id) is not 0 and var h ? h : throw new InvalidOperationException($"no #{id}");
	public ulong E(string id) => Docs.EntityOf(this[id]);

	public ulong Open(string html)
	{
		Root = World.Entity().ID;
		Doc = Docs.OpenHtml(Root, html);
		App.Update();
		return Doc;
	}

	public ulong OpenFile(string path, params string[] required)
	{
		Root = World.Entity().ID;
		Doc = Docs.Open(Root, path, required);
		App.Update();
		return Doc;
	}

	public void Update(int frames = 1)
	{
		for (var i = 0; i < frames; i++)
			App.Update();
	}

	/// The next look at the pages' files.
	public void Poll()
	{
		App.GetResource<Time>().Total += MarkupDocuments.PollMs + 1;
		App.Update();
	}

	public void Click(ulong entity)
	{
		_pending.Add(c => c.Entity(entity).EmitTrigger(new UiClick(), propagate: true));
		App.Update();
	}

	public T? Get<T>(ulong e) where T : struct => World.Has<T>(e) ? World.Get<T>(e) : null;
	public bool Has<T>(ulong e) where T : struct => World.Has<T>(e);
	public UiNode Node(string id) => World.Get<UiNode>(E(id));
	public ulong[] Kids(ulong e)
	{
		if (!World.Has<TinyEcs.Children>(e))
			return [];
		var kids = new List<ulong>();
		foreach (var c in World.Get<TinyEcs.Children>(e))
			kids.Add(c);
		return kids.ToArray();
	}
	/// The first text run under the entity.
	public ulong Run(ulong e) => Kids(e).First(c => World.Has<Text>(c));
	public string Text(ulong e) => World.Get<Text>(Run(e)).Value;
	public UiColor Ink(ulong e) => World.Get<TextColor>(Run(e)).Value;
	public UiColor Ink(string id) => Ink(E(id));
	public UiColor? Back(ulong e) => Get<BackgroundColor>(e)?.Value;
	public UiColor? Back(string id) => Back(E(id));

	public (float X, float Y, float W, float H) Box(ulong e)
	{
		Assert.True(App.GetResource<UiLayoutContext>().TryGetElementBoundingBox(e, out var b));
		return (b.X, b.Y, b.Width, b.Height);
	}

	public (float, float, float, float)[] Boxes(params string[] ids)
	{
		Update(2);
		return ids.Select(i => Box(E(i))).ToArray();
	}
}

// What a page's CSS becomes on its entities.
[Collection("Ui")]
public class UiMarkupStyleTests
{
	private static readonly UiColor Red = new(255, 0, 0), Blue = new(0, 0, 255), Green = new(0, 128, 0);

	[Fact]
	public void Text_code_writes_collapses_its_spaces_as_the_css_says()
	{
		var p = new PageRig("<div id=a></div><div id=b style='white-space: pre'></div><div id=c data-own></div><div id=d>x</div>", new() { KeepSpaces = e => e.Attr("data-own") != null });
		foreach (var id in new[] { "a", "b", "c" }) p.Docs.SetText(p[id], " host  ·  2.0 \n x ");
		p.Docs.SetText(p["d"], "");
		p.Update();
		Assert.Equal(("host · 2.0 x", " host  ·  2.0 \n x ", " host  ·  2.0 \n x ", ""), (p.Text(p.E("a")), p.Text(p.E("b")), p.Text(p.E("c")), p.Text(p.E("d"))));
		// Emptied, it keeps its line.
		Assert.True(p.Boxes("d")[0].Item4 > 10);
	}

	[Fact]
	public void Line_height_letter_spacing_and_text_transform_shape_the_text()
	{
		// The test measurer: a letter is 0.6 of the font wide, a line 1.2 tall.
		var p = new PageRig("<style>div { font-size: 10px; align-self: flex-start } body { display: flex; flex-direction: column }</style><div id=a>ab cd</div>"
			+ "<div id=b style='line-height: 2; letter-spacing: 0.1em; text-transform: uppercase'>ab cd<span id=in style='font-size: 20px'>xy</span></div>"
			+ "<div id=c style='line-height: 150%; text-transform: capitalize'><span id=d style='font-size: 20px'>ab cd</span></div>");
		p.Update(2);
		Assert.Equal((30f, 12f), (p.Box(p.Run(p.E("a"))).W, p.Box(p.Run(p.E("a"))).H));
		Assert.Equal((34f, 20f, "AB CD"), (p.Box(p.Run(p.E("b"))).W, p.Box(p.Run(p.E("b"))).H, p.Text(p.E("b"))));
		// A number is times the font it lands on, an em or a percent the px where it was written.
		Assert.Equal((25f, 40f), (p.Box(p.Run(p.E("in"))).W, p.Box(p.Run(p.E("in"))).H));
		Assert.Equal((15f, "Ab Cd"), (p.Box(p.Run(p.E("d"))).H, p.Text(p.E("d"))));
		p.Docs.SetStyle(p["b"], "text-transform", "none");
		p.Docs.SetStyle(p["b"], "line-height", "normal");
		p.Update(3);
		Assert.Equal((12f, "ab cd"), (p.Box(p.Run(p.E("b"))).H, p.Text(p.E("b"))));
	}

	[Fact]
	public void A_button_taller_than_its_label_centres_it()
	{
		var p = new PageRig("<style>button { border: none; padding: 0; width: 100px } #t { height: 60px }</style><button id=t>Add</button><button id=auto>Add</button>");
		p.Update(2);
		var (box, label) = (p.Box(p.E("t")), p.Box(p.Run(p.E("t"))));
		Assert.Equal(box.Y + (60 - label.H) / 2, label.Y, 0.6f);
		Assert.Equal(p.Box(p.E("auto")).Y, p.Box(p.Run(p.E("auto"))).Y, 0.1f);
	}

	[Fact]
	public void A_page_is_a_tree_of_entities_with_its_ids()
	{
		var p = new PageRig("<div id=a><span id=b>hi  there\n you</span></div><section id=s><div></div></section>");
		Assert.Equal(p.Root, p.World.Get<TinyEcs.Parent>(p.E("a")).Id);
		Assert.Equal(p.E("a"), p.World.Get<TinyEcs.Parent>(p.E("b")).Id);
		Assert.Equal("a", p.Get<UiName>(p.E("a"))!.Value.Value);
		Assert.Equal("hi there you", p.Text(p.E("b")));
		Assert.Equal(Display.Flex, p.Node("a").Display);
		Assert.Equal(Display.Block, p.Node("s").Display);
		Assert.Equal(p.Doc, p.Get<MarkupElement>(p.E("b"))!.Value.Document);
	}

	[Fact]
	public void The_cascade_orders_by_importance_inline_specificity_and_position()
	{
		var p = new PageRig(@"<style>
			#x { color: red } .c { color: blue } div { color: green }
			.d { color: red } .d { color: blue }
			.imp { color: blue !important } #y { color: red }
			</style><div id=x class=c>t</div><div id=d class=d>t</div><div id=y class=imp style='color: green'>t</div><div id=z style='color: green' class=c>t</div>");
		Assert.Equal((Red, Blue, Blue, Green), (p.Ink("x"), p.Ink("d"), p.Ink("y"), p.Ink("z")));
	}

	[Fact]
	public void Inherited_properties_and_the_global_keywords()
	{
		var p = new PageRig(@"<style>body { color: #00f; font-size: 20px; background-color: red } .i { background-color: inherit } .n { color: initial }</style>
			<div id=a><span id=b>deep</span></div><div id=i class=i></div><div id=n class=n>x</div>");
		Assert.Equal(Blue, p.Ink("b"));
		Assert.Equal(20, p.Get<TextFont>(p.Run(p.E("b")))!.Value.Size);
		Assert.Null(p.Back("a"));
		Assert.Equal(Red, p.Back(p.Root));
		Assert.Equal(Red, p.Back("i"));
		Assert.Equal(UiColor.Black, p.Ink("n"));
	}

	[Fact]
	public void Lengths_resolve_against_the_font_the_root_and_the_viewport()
	{
		var p = new PageRig("<style>html { font-size: 10px } #a { font-size: 2em; width: 5em; padding-left: 1rem; height: 50%; min-width: 10vw; margin-top: auto }</style><div id=a>x</div>");
		var n = p.Node("a");
		Assert.Equal(20, p.Get<TextFont>(p.Run(p.E("a")))!.Value.Size);
		Assert.Equal((Val.Px(100), Val.Px(10), Val.Percent(50), Val.Px(128), Val.Grow), (n.Width, n.Padding.Left, n.Height, n.MinWidth, n.Margin.Top));
	}

	[Fact]
	public void Properties_map_to_the_node()
	{
		var p = new PageRig(@"<style>
			#f { display: flex; flex-flow: column wrap; justify-content: space-between; align-items: center; gap: 4px 6px;
				margin: 1px 2px 3px 4px; padding: 5px 6px; border: 2px solid red; border-radius: 3px; overflow: hidden;
				position: absolute; left: 7px; top: 8px; max-width: 300px; z-index: 5; box-sizing: border-box; aspect-ratio: 16 / 9;
				box-shadow: 1px 2px 3px 4px rgba(0, 0, 0, 0.5); backdrop-filter: blur(8px) }
			#c { flex: 2; align-self: flex-end; overflow-y: auto }
			#g { display: grid; grid-template-columns: repeat(2, 1fr) 100px auto; grid-template-rows: 20px min-content 50% }
			#gi { grid-column: 1 / span 2; grid-row: 2 / 4 }
			#none { display: none }
			</style><div id=f><div id=c></div></div><div id=g><div id=gi></div></div><div id=none></div>");
		var f = p.Node("f");
		Assert.Equal((Display.Flex, FlexDirection.Column, FlexWrap.Wrap, JustifyContent.SpaceBetween, AlignItems.Center), (f.Display, f.FlexDirection, f.FlexWrap, f.JustifyContent, f.AlignItems));
		Assert.Equal(Val.Px(4), f.Gap);
		Assert.Equal(new UiRect(Val.Px(4), Val.Px(2), Val.Px(1), Val.Px(3)), f.Margin);
		Assert.Equal(new UiRect(Val.Px(6), Val.Px(6), Val.Px(5), Val.Px(5)), f.Padding);
		Assert.Equal(UiRect.All(2), f.Border);
		Assert.Equal((Overflow.Clip, PositionType.Absolute, BoxSizing.BorderBox), (f.Overflow, f.PositionType, f.BoxSizing));
		Assert.Equal((Val.Px(7), Val.Px(8), Val.Auto, Val.Px(300)), (f.Left, f.Top, f.Right, f.MaxWidth));
		Assert.Equal(16.0 / 9, f.AspectRatio, 5);
		var fe = p.E("f");
		Assert.Equal(Red, p.Get<BorderColor>(fe)!.Value.Value);
		Assert.Equal(BorderRadius.All(3), p.Get<BorderRadius>(fe));
		Assert.Equal(5, p.Get<ZIndex>(fe)!.Value.Value);
		var sh = p.Get<BoxShadow>(fe)!.Value;
		Assert.Equal((1f, 2f, 3f, 4f), (sh.OffsetX, sh.OffsetY, sh.BlurRadius, sh.SpreadRadius));
		Assert.InRange(sh.Color.A, 126.5f, 128.5f);
		Assert.Equal(new BackdropBlur { Radius = 8 }, p.Get<BackdropBlur>(fe));
		Assert.Null(p.Get<BackdropBlur>(p.E("c")));

		var c = p.Node("c");
		Assert.Equal((2f, 1f, Val.Percent(0)), (c.FlexGrow!.Value, c.FlexShrink!.Value, c.FlexBasis));
		Assert.Equal((AlignSelf.End, true, false, BoxSizing.ContentBox), (c.AlignSelf, c.ScrollsY, c.ScrollsX, c.BoxSizing));

		Assert.Equal(Display.Grid, p.Node("g").Display);
		var t = p.Get<GridTemplate>(p.E("g"))!.Value;
		Same([GridTrack.Fr(1), GridTrack.Fr(1), GridTrack.Px(100), GridTrack.Auto], t.Columns!);
		Same([GridTrack.Px(20), GridTrack.Of(new(GridBreadthKind.MinContent)), GridTrack.Percent(50)], t.Rows!);
		Assert.Equal(new GridPlacement { ColumnStart = 1, ColumnSpan = 2, RowStart = 2, RowSpan = 2 }, p.Get<GridPlacement>(p.E("gi")));
		Assert.Equal(Display.None, p.Node("none").Display);
	}

	private static void Same(GridTrack[] want, GridTrack[] got)
	{
		Assert.Equal(want.Length, got.Length);
		Assert.All(want.Zip(got), x => Assert.True(Track(x.First, x.Second), $"{x.First} is not {x.Second}"));
	}

	private static bool Track(GridTrack a, GridTrack b)
		=> (a.Kind, a.Min, a.Max, a.Limit, a.Count) == (b.Kind, b.Min, b.Max, b.Limit, b.Count) && a.Tracks.Length == b.Tracks.Length && a.Tracks.Zip(b.Tracks).All(x => Track(x.First, x.Second));

	[Fact]
	public void Inline_content_is_a_wrapping_row_and_whitespace_collapses()
	{
		var p = new PageRig("<p id=p>  Hello   <b>big</b>  world </p><pre id=pre>a\n  b</pre><div id=nw style='white-space: nowrap'>x</div>\n<div id=blocks>\n  <div></div>\n  <div></div>\n</div>"
			+ "<div id=f style='display: flex'>\n  <span>a</span>\n  <span>b</span>\n</div><div id=i><span>a</span> <span>b</span></div>");
		Assert.Equal(["Hello ", " world"], p.Kids(p.E("p")).Where(p.Has<Text>).Select(c => p.World.Get<Text>(c).Value));
		Assert.Equal((Display.Flex, FlexWrap.Wrap), (p.Node("p").Display, p.Node("p").FlexWrap));
		Assert.Equal("a\n  b", p.Text(p.E("pre")));
		Assert.Equal(TextWrapKind.Newlines, p.Get<TextWrap>(p.Run(p.E("pre")))!.Value.Kind);
		Assert.Equal(TextWrapKind.None, p.Get<TextWrap>(p.Run(p.E("nw")))!.Value.Kind);
		Assert.Equal(2, p.Kids(p.E("blocks")).Length);
		Assert.Equal(Display.Block, p.Node("blocks").Display);
		Assert.Equal(2, p.Kids(p.E("f")).Length);
		Assert.Equal(3, p.Kids(p.E("i")).Length);
	}

	[Fact]
	public void Text_align_justifies_each_line()
	{
		var p = new PageRig("<p id=c style='text-align: center'>a b</p><p id=r style='text-align: right'>a</p><p id=l>a</p>");
		TextAlignment? Justify(string id) => p.Get<TextJustify>(p.Run(p.E(id)))?.Value;
		Assert.Equal((TextAlignment.Center, TextAlignment.Right, null), (Justify("c"), Justify("r"), Justify("l")));
	}

	[Fact]
	public void Scroll_boxes_get_the_ui_scrollbar()
	{
		var p = new PageRig(@"<div id=s style='overflow-y: scroll; height: 20px'></div><div id=f style='overflow: auto; scrollbar-color: rgb(255, 0, 0) #0000ff; scrollbar-width: 8px'></div>
			<div id=n style='overflow: scroll; scrollbar-width: none'></div><div id=h style='overflow: hidden'></div>");
		(float, UiScrollbarStyle)? Bar(string id) => p.Get<UiScrollbar>(p.E(id)) is { } b ? (b.Width, b.Style) : null;
		Assert.Equal((0f, UiScrollbarStyle.Skinned), Bar("s"));
		Assert.Equal((8f, UiScrollbarStyle.Flat), Bar("f"));
		Assert.Null(Bar("n"));
		Assert.Null(Bar("h"));
		Assert.True(p.Has<ScrollPosition>(p.E("s")));
		Assert.Equal(new UiScrollbarColors { Thumb = Red, Track = Blue }, p.Get<UiScrollbarColors>(p.E("f")));
		Assert.Null(p.Get<UiScrollbarColors>(p.E("s")));
	}

	[Fact]
	public void Overflow_axes_and_the_gutter_map()
	{
		var p = new PageRig(@"<style>#late { overflow-y: scroll } #late { overflow: hidden }</style>
			<div id=one style='overflow: scroll'></div><div id=x style='overflow-x: auto'></div><div id=y style='overflow-y: scroll; overflow-x: hidden'></div>
			<div id=two style='overflow: scroll hidden'></div><div id=late></div><div id=n></div>
			<div id=g style='overflow-y: scroll; scrollbar-gutter: stable; scrollbar-width: 9px'></div><div id=d style='overflow-y: scroll; scrollbar-gutter: stable; scrollbar-color: red black'></div>
			<div id=none style='overflow-y: scroll; scrollbar-gutter: stable; scrollbar-width: none'></div><div id=still style='scrollbar-gutter: stable'></div>");
		(bool, bool, bool) Axes(string id) => (p.Node(id).ScrollsX, p.Node(id).ScrollsY, p.Node(id).Clips);
		Assert.Equal((false, true, true), Axes("one"));
		Assert.Equal((true, false, true), Axes("x"));
		Assert.Equal((false, true, true), Axes("y"));
		Assert.Equal((true, false, true), Axes("two"));
		Assert.Equal((false, false, true), Axes("late"));
		Assert.Equal((false, false, false), Axes("n"));
		Assert.Equal([9f, 8, 0, 0, 0], new[] { "g", "d", "none", "y", "still" }.Select(i => p.Node(i).ScrollbarWidth));
	}

	[Fact]
	public void Border_sides_take_their_own_colour()
	{
		var p = new PageRig("<div id=a style='border: 1px solid red; border-left-color: blue'></div><div id=b style='border: 1px solid red'></div><div id=c style='border-style: solid; border-width: 1px; border-color: red green'></div>");
		Assert.Equal(new BorderSideColors { Top = Red, Right = Red, Bottom = Red, Left = Blue }, p.Get<BorderSideColors>(p.E("a")));
		Assert.Equal(Red, p.Get<BorderColor>(p.E("a"))!.Value.Value);
		Assert.Null(p.Get<BorderSideColors>(p.E("b")));
		Assert.Equal(new BorderSideColors { Top = Red, Right = Green, Bottom = Red, Left = Green }, p.Get<BorderSideColors>(p.E("c")));
	}

	[Fact]
	public void Gaps_and_alignments_map()
	{
		var p = new PageRig(@"<div id=a style='gap: 4px 6px'></div><div id=r style='row-gap: 3px'></div><div id=n></div>
			<div id=l style='align-content: space-between; justify-items: center; justify-self: end; align-items: baseline; align-self: baseline; justify-content: end'></div>
			<div id=p style='place-items: center end; place-content: space-around; place-self: start stretch'></div>
			<div id=f style='align-items: flex-end; align-content: flex-start; justify-content: flex-end'></div>");
		Assert.Equal((Val.Px(4), Val.Px(6)), (p.Node("a").RowGap!.Value, p.Node("a").ColumnGap!.Value));
		Assert.Equal((Val.Px(3), Val.Px(0)), (p.Node("r").RowGap!.Value, p.Node("r").ColumnGap!.Value));
		Assert.Null(p.Node("n").RowGap);
		var l = p.Node("l");
		Assert.Equal((AlignContent.SpaceBetween, AlignItems.Center, AlignSelf.LogicalEnd, AlignItems.Baseline, AlignSelf.Baseline, JustifyContent.LogicalEnd),
			(l.AlignContent!.Value, l.JustifyItems!.Value, l.JustifySelf, l.AlignItems, l.AlignSelf, l.JustifyContent));
		var q = p.Node("p");
		Assert.Equal((AlignItems.Center, AlignItems.LogicalEnd, AlignContent.SpaceAround, JustifyContent.SpaceAround, AlignSelf.LogicalStart, AlignSelf.Stretch),
			(q.AlignItems, q.JustifyItems!.Value, q.AlignContent!.Value, q.JustifyContent, q.AlignSelf, q.JustifySelf));
		var f = p.Node("f");
		Assert.Equal((AlignItems.End, AlignContent.Start, JustifyContent.End), (f.AlignItems, f.AlignContent!.Value, f.JustifyContent));
	}

	[Fact]
	public void Grid_properties_map()
	{
		var p = new PageRig(@"<style>
			#g { display: grid; grid-template-columns: [a] minmax(10px, 1fr) [b c] fit-content(50%) repeat(2, [d] 4px) repeat(auto-fill, minmax(44px, 1fr)); grid-template-rows: fit-content(20px) 1fr;
				grid-auto-rows: 10px minmax(0, auto); grid-auto-columns: max-content; grid-auto-flow: column dense; grid-template-areas: ""h h"" "". s"" }
			#i { grid-area: h } #j { grid-column: -1 / -3; grid-row: a / span 2 } #k { grid-area: 1 / 2 / 3 / 4 } #l { grid-column-start: 2; grid-column-end: x }
			#t { display: grid; grid-template: ""a b"" 10px ""c c"" / 1fr 2fr } #u { display: grid; grid: 5px 1fr / 3fr } #none { display: grid; grid-template-columns: none }
			#bad { display: grid; grid-template-areas: ""a b"" ""b a"" }
			</style><div id=g><div id=i></div><div id=j></div><div id=k></div><div id=l></div></div><div id=t></div><div id=u></div><div id=none></div><div id=bad></div>");
		GridTemplate T(string id) => p.Get<GridTemplate>(p.E(id))!.Value;
		static GridBreadth B(GridBreadthKind k, float v = 0) => new(k, v);
		var t = T("g");
		Same([GridTrack.MinMax(B(GridBreadthKind.Px, 10), B(GridBreadthKind.Fr, 1)), GridTrack.FitContent(Val.Percent(50)), GridTrack.Px(4), GridTrack.Px(4),
			GridTrack.AutoRepeat(false, [GridTrack.MinMax(B(GridBreadthKind.Px, 44), B(GridBreadthKind.Fr, 1))])], t.Columns!);
		Assert.Equal(["a", "b,c", "d", "d", "", ""], t.ColumnNames!.Select(n => string.Join(',', n)));
		Same([GridTrack.FitContent(Val.Px(20)), GridTrack.Fr(1)], t.Rows!);
		Same([GridTrack.Px(10), GridTrack.MinMax(B(GridBreadthKind.Px), B(GridBreadthKind.Auto))], t.AutoRows!);
		Same([GridTrack.Of(B(GridBreadthKind.MaxContent))], t.AutoColumns!);
		Assert.Equal(GridAutoFlow.ColumnDense, t.AutoFlow);
		Assert.Equal([new GridArea("h", 1, 2, 1, 3), new GridArea("s", 2, 3, 2, 3)], t.Areas!);

		Assert.Equal(GridPlacementNames.Area("h"), p.Get<GridPlacementNames>(p.E("i")));
		var j = p.Get<GridPlacement>(p.E("j"))!.Value;
		Assert.Equal((-1, -3, 2), ((int)j.ColumnStart, (int)j.ColumnEnd, (int)j.RowSpan));
		Assert.Equal("a", p.Get<GridPlacementNames>(p.E("j"))!.Value.RowStart);
		var k = p.Get<GridPlacement>(p.E("k"))!.Value;
		Assert.Equal((1, 2, 2, 2), ((int)k.RowStart, (int)k.RowSpan, (int)k.ColumnStart, (int)k.ColumnSpan));
		Assert.Equal((2, "x"), ((int)p.Get<GridPlacement>(p.E("l"))!.Value.ColumnStart, p.Get<GridPlacementNames>(p.E("l"))!.Value.ColumnEnd!));

		Same([GridTrack.Px(10), GridTrack.Auto], T("t").Rows!);
		Same([GridTrack.Fr(1), GridTrack.Fr(2)], T("t").Columns!);
		Assert.Equal(3, T("t").Areas!.Length);
		Same([GridTrack.Px(5), GridTrack.Fr(1)], T("u").Rows!);
		Same([GridTrack.Fr(3)], T("u").Columns!);
		Assert.Null(p.Get<GridTemplate>(p.E("none")));
		Assert.Null(p.Get<GridTemplate>(p.E("bad")));
	}

	[Fact]
	public void Auto_fill_reflows_with_the_container_width()
	{
		var p = new PageRig("<div id=g style='display: grid; width: 100px; grid-template-columns: repeat(auto-fill, minmax(44px, 1fr))'><div id=a style='height: 10px'></div><div id=b style='height: 10px'></div><div id=c style='height: 10px'></div></div>");
		Assert.Equal([(0f, 0f, 50f, 10f), (50, 0, 50, 10), (0, 10, 50, 10)], p.Boxes("a", "b", "c"));
		p.Docs.SetStyle(p["g"], "width", "150px");
		Assert.Equal([(0f, 0f, 50f, 10f), (50, 0, 50, 10), (100, 0, 50, 10)], p.Boxes("a", "b", "c"));
	}

	[Fact]
	public void Grid_areas_and_named_lines_lay_out()
	{
		var p = new PageRig(@"<style>#g { display: grid; width: 100px; grid-template: [top] ""h h"" 10px [mid] ""s m"" 20px [low] / [l] 30px [c] 1fr [r] }</style>
			<div id=g><div id=h style='grid-area: h'></div><div id=s style='grid-area: s'></div><div id=m style='grid-area: m'></div><div id=e style='grid-column: c / r; grid-row: 3'></div></div>");
		var boxes = p.Boxes("h", "s", "m", "e");
		Assert.Equal([(0f, 0f, 100f, 10f), (0, 10, 30, 20), (30, 10, 70, 20)], boxes[..3]);
		Assert.Equal(30, boxes[3].Item1);
	}

	[Fact]
	public void Relative_insets_and_layout_borders_take_their_css_meaning()
	{
		CssHostNames();
		var p = new PageRig(@"<style>.b { display: flex; width: 50px; height: 30px; border: 3px solid red; align-items: flex-start }</style>
			<div id=p style='display: block; width: 100px'><div id=r style='position: relative; left: 5px; top: 7px; height: 10px'></div><div id=s style='left: 5px; top: 7px; height: 10px'></div></div>
			<div class=b id=paint><div id=a style='width: 5px; height: 5px'></div></div>
			<div class=b id=on style='-ui-border-layout: true'><div id=b style='width: 5px; height: 5px'></div></div>
			<div class=b id=bb style='-ui-border-layout: true; box-sizing: border-box'><div id=c style='width: 5px; height: 5px'></div></div>");
		Assert.Equal([(5f, 7f, 100f, 10f), (0, 10, 100, 10)], p.Boxes("r", "s"));
		var g = p.Boxes("paint", "a", "on", "b", "bb", "c");
		(float, float, float, float) In(int box) => (g[box].Item3, g[box].Item4, g[box + 1].Item1 - g[box].Item1, g[box + 1].Item2 - g[box].Item2);
		Assert.Equal((50, 30, 0, 0), In(0));
		Assert.Equal((56, 36, 3, 3), In(2));
		Assert.Equal((50, 30, 3, 3), In(4));
	}

	private static void CssHostNames() => Props.Alias("-host-image-slice", Prop.ImageSlice);

	[Fact]
	public void Floats_clears_and_direction_map()
	{
		var p = new PageRig(@"<div id=p style='display: block; width: 100px'><span id=l style='float: left; width: 30px; height: 10px'></span><span id=r style='float: right; width: 30px; height: 10px'></span><div id=c style='clear: both; height: 5px'></div></div>
			<div id=rtl style='direction: rtl'><div id=kid></div></div><div id=abs style='float: left; position: absolute'></div>");
		Assert.Equal((Float.Left, Float.Right, Clear.Both), (p.Node("l").Float, p.Node("r").Float, p.Node("c").Clear));
		Assert.Equal((Display.Block, UiDirection.Rtl, Float.None), (p.Node("p").Display, p.Node("kid").Direction, p.Node("abs").Float));
		Assert.Equal([(0f, 0f, 30f, 10f), (70, 0, 30, 10), (0, 10, 100, 5)], p.Boxes("l", "r", "c"));
	}

	[Fact]
	public void A_grid_scrolls_by_all_of_its_rows()
	{
		var p = new PageRig("<style>#g { display: grid; grid-template-columns: repeat(5, 50px); grid-auto-rows: 50px; align-content: start; width: 258px; height: 200px; overflow-y: scroll } .s { width: 46px; height: 46px; margin: 2px }</style><div id=g>"
			+ string.Concat(Enumerable.Repeat("<div class=s></div>", 40)) + "</div>");
		p.Update(4);
		var data = p.App.GetResource<UiLayoutContext>().GetScrollContainerData(UiElementId.Of(p.E("g")).Id);
		Assert.Equal(398, data.ContentDimensions.Height);
	}

	[Fact]
	public void An_absolute_box_is_clipped_by_its_scroll_box_and_a_fixed_one_is_not()
	{
		var p = new PageRig("<div style='overflow-y: scroll; height: 20px'><div id=a style='position: absolute'></div><div id=f style='position: fixed'></div><div id=p></div></div>");
		Assert.Equal((true, false, false), (p.Has<ClipToParent>(p.E("a")), p.Has<ClipToParent>(p.E("f")), p.Has<ClipToParent>(p.E("p"))));
		p.Docs.SetStyle(p["a"], "position", "static");
		p.Update();
		Assert.False(p.Has<ClipToParent>(p.E("a")));
	}

	[Fact]
	public void Gradients_parse_their_direction_stops_and_layers()
	{
		var p = new PageRig("<style>#a { background: radial-gradient(circle at 10% 0%, rgba(1, 2, 3, 0.5), transparent 28%), linear-gradient(90deg, #f00, #00f 40%, #0f0) } #b { background: linear-gradient(red, blue); } #b.plain { background: #0f0 } #c { background-image: linear-gradient(to left, red, blue); opacity: 0.5 }</style><body><div id=a></div><div id=b></div><div id=c></div></body>");
		var layers = p.Get<UiGradient>(p.E("a"))!.Value.Value;
		Assert.Equal(2, layers.Length);
		Assert.Equal((true, true, new Vector2(0.1f, 0)), (layers[0].Radial, layers[0].Circle, layers[0].Center));
		Assert.Equal((0.28f, 1f, 0f), (layers[0].Stops[1].At, layers[0].Stops[1].Color.R, layers[0].Stops[1].Color.A));
		Assert.Equal(90, layers[1].Degrees);
		Assert.Equal([(0, Red), (0.4f, Blue), (1, new UiColor(0, 255, 0))], layers[1].Stops);
		Assert.Null(p.Back("a"));
		var c = p.Get<UiGradient>(p.E("c"))!.Value.Value[0];
		Assert.Equal((-90f, 127.5f), (c.Degrees > 180 ? c.Degrees - 360 : c.Degrees, c.Stops[0].Color.A));
		p.Docs.AddClass(p["b"], "plain");
		p.Update();
		Assert.Null(p.Get<UiGradient>(p.E("b")));
		Assert.Equal(new UiColor(0, 255, 0), p.Back("b"));
	}

	[Fact]
	public void Conic_gradients_parse_their_start_centre_and_angles()
	{
		var p = new PageRig("<style>#a { background: conic-gradient(from 0.25turn at 20% 70%, #f00, #00f 90deg 50%, #0f0) } #b { background: conic-gradient(#f00, #00f) } #c { background: linear-gradient(#f00 90deg, #00f) }</style><body><div id=a></div><div id=b></div><div id=c></div></body>");
		Gradient Of(string id) => p.Get<UiGradient>(p.E(id))!.Value.Value[0];
		var a = Of("a");
		Assert.Equal((true, false, 90f, new Vector2(0.2f, 0.7f)), (a.Conic, a.Radial, a.Degrees, a.Center));
		Assert.Equal([(0, Red), (0.25f, Blue), (0.5f, Blue), (1, new UiColor(0, 255, 0))], a.Stops);
		Assert.Equal((true, 0f, new Vector2(0.5f)), (Of("b").Conic, Of("b").Degrees, Of("b").Center));
		Assert.Equal([(0, Red), (1, Blue)], Of("c").Stops);
	}

	[Fact]
	public void A_font_size_can_follow_the_viewport()
	{
		var p = new PageRig("<style>#a { font-size: 5vw; width: 2em; line-height: 10vh } #b { font-size: 10vmin }</style><div id=a>x</div><div id=b>x</div>");
		Assert.Equal((64, Val.Px(128)), (p.Get<TextFont>(p.Run(p.E("a")))!.Value.Size, p.Node("a").Width));
		Assert.Equal("72px", p.Docs.ComputedStyle(p["a"], "line-height"));
		Assert.Equal(72, p.Get<TextFont>(p.Run(p.E("b")))!.Value.Size);
		p.App.GetResource<UiSurface>().LogicalSize = new(400, 300);
		p.Update(2);
		Assert.Equal((20, Val.Px(40)), (p.Get<TextFont>(p.Run(p.E("a")))!.Value.Size, p.Node("a").Width));
	}

	[Fact]
	public void Generated_boxes_follow_the_viewport()
	{
		var p = new PageRig("<style>#a::before { content: 'x'; width: 10vw; display: block } #a::after { content: 'y'; width: 20vw; display: block }</style><div id=a></div>");
		Val[] Widths() => p.Kids(p.E("a")).Select(k => p.World.Get<UiNode>(k).Width).ToArray();
		Assert.Equal([Val.Px(128), Val.Px(256)], Widths());
		p.App.GetResource<UiSurface>().LogicalSize = new(400, 300);
		p.Update(2);
		Assert.Equal([Val.Px(40), Val.Px(80)], Widths());
	}

	/// Neither paints anything itself, so both rank by the first thing that is painted in them, which is the same.
	[Fact]
	public void Of_nested_elements_the_inner_one_is_hovered()
	{
		var p = new PageRig("<style>div { width: 50px; height: 20px } :hover { color: red }</style><div id=a><div id=b><div id=c>t</div></div></div>");
		p.Update(2);
		p.App.GetResource<UiPointer>().Position = new(45, 5);
		p.App.GetResource<MouseInput>().SetSnapshot(new(45, 5), MouseButtons.None);
		p.Update(3);
		Assert.Equal(p.E("c"), p.App.GetResource<UiLayoutContext>().HoveredEntity);
	}

	[Theory]
	[InlineData(".row:hover .icon")]
	[InlineData(":is(.row:hover .icon)")]
	[InlineData(":where(.list > .row:hover) .icon")]
	[InlineData(":is(:where(.row:hover) .icon)")]
	[InlineData(".icon:not(:not(.row:hover .icon))")]
	[InlineData(":is(.before:hover + .row .icon)")]
	[InlineData(".before:hover + .row .icon")]
	[InlineData(".icon:not(.row:not(:hover) .icon)")]
	public void A_state_restyles_wherever_the_selector_has_it(string selector)
	{
		var p = new PageRig("<style>.icon { color: blue } " + selector + " { color: red }</style><div class=list>"
			+ "<div id=b class=before style='width:50px;height:20px'></div><div id=r class=row style='width:50px;height:20px'><span id=i class=icon>t</span></div></div>");
		p.Update(2);
		var on = p.Box(p.E(selector.Contains("before") ? "b" : "r"));
		void Point(float x, float y)
		{
			var pointer = p.App.GetResource<UiPointer>();
			pointer.Position = new(x, y);
			p.App.GetResource<MouseInput>().SetSnapshot(pointer.Position, MouseButtons.None);
			p.Update(3);
		}
		for (var i = 0; i < 2; i++)
		{
			Point(700, 500);
			Assert.Equal(new UiColor(0, 0, 255, 255), p.Ink("i"));
			Point(on.X + 45, on.Y + 2);
			Assert.Equal(Red, p.Ink("i"));
		}
	}
}
