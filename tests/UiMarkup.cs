using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Widgets;
using Xunit;
using BevyStage = TinyEcs.Bevy.Stage;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Tests;

// Pages that live: edits, states, templates, reloads, controls, hooks, overlays and transitions.
[Collection("Ui")]
public class UiMarkupTests
{
	private static readonly UiColor Red = new(255, 0, 0), Blue = new(0, 0, 255), Green = new(0, 128, 0);

	/// What the test image hook was asked to draw.
	private record struct Img(string Src, bool Repeat, float Opacity, bool OneRow = false);

	private static MarkupHooks Images() => new()
	{
		Image = (c, e, r) =>
		{
			c.Entity(e).Insert(new Img(r.Src, r.Repeat, r.Opacity, r.OneRow));
			return new Vector2(10, 10);
		},
		ClearImage = (c, e) => c.Entity(e).Remove<Img>(),
	};

	private sealed class Folder : IDisposable
	{
		public readonly string Dir = Directory.CreateTempSubdirectory("tinyecs_markup_").FullName.Replace('\\', '/');
		private int _edits;

		public string At(string name) => $"{Dir}/{name}";

		public string Write(string name, string text)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
			File.WriteAllText(At(name), text);
			// Past the timestamp's grain.
			File.SetLastWriteTimeUtc(At(name), DateTime.UtcNow.AddSeconds(10 * ++_edits));
			return At(name);
		}

		public void Dispose() => Directory.Delete(Dir, true);
	}

	// ── edits ───────────────────────────────────────────────────────────────

	[Fact]
	public void Edits_restyle_in_place()
	{
		var p = new PageRig(@"<style>.on { color: red } [data-state=warn] { color: blue } #bar:hover { background-color: black }</style>
			<div id=label>old</div><div id=empty></div><div id=bar style='width: 10px'></div><div id=flag>f</div><button id=b>b</button>");
		var run = p.Run(p.E("label"));
		var d = p.Docs;
		d.SetText(p["label"], "new");
		d.SetText(p["empty"], "filled");
		d.AddClass(p["label"], "on");
		d.SetStyle(p["bar"], "width", "37%");
		d.SetAttr(p["flag"], "data-state", "warn");
		d.SetAttr(p["b"], "disabled", "");
		p.Update();
		Assert.Equal(run, p.Run(p.E("label")));
		Assert.Equal(("new", "filled"), (p.Text(p.E("label")), p.Text(p.E("empty"))));
		Assert.Equal(16, p.Get<TextFont>(p.Run(p.E("empty")))!.Value.Size);
		Assert.Equal((Red, Blue), (p.Ink("label"), p.Ink("flag")));
		Assert.True(p.Has<InteractionDisabled>(p.E("b")));
		Assert.Equal(Val.Percent(37), p.Node("bar").Width);
		// A restyle (hover) keeps the inline style.
		p.World.Set(p.E("bar"), new Hovered());
		p.Update(2);
		Assert.Equal(UiColor.Black, p.Back("bar"));
		Assert.Equal(Val.Percent(37), p.Node("bar").Width);
		d.ToggleClass(p["label"], "on", false);
		d.ClearStyle(p["bar"], "width");
		d.RemoveAttr(p["flag"], "data-state");
		d.RemoveAttr(p["b"], "disabled");
		// A shorthand sets and clears its longhands.
		d.SetStyle(p["bar"], "margin", "1px 2px");
		p.Update();
		Assert.Equal((UiColor.Black, UiColor.Black), (p.Ink("label"), p.Ink("flag")));
		Assert.Equal((Val.Auto, Val.Px(2)), (p.Node("bar").Width, p.Node("bar").Margin.Left));
		Assert.False(p.Has<InteractionDisabled>(p.E("b")));
		d.ClearStyle(p["bar"], "margin");
		p.Update();
		Assert.Equal(Val.Px(0), p.Node("bar").Margin.Left);
	}

	[Fact]
	public void Generated_markup_replaces_the_last_and_its_ids_resolve()
	{
		var p = new PageRig("<style>.big { width: 40px }</style><body><div id=pane></div></body>");
		p.Docs.SetHtml(p["pane"], "<p id=a class=big>one</p><div id=nest></div>");
		p.Docs.SetHtml(p["nest"], "<p id=b>two</p>");
		Assert.NotEqual(0ul, p["b"]);
		p.Update();
		var a = p.E("a");
		Assert.Equal(Val.Px(40), p.Node("a").Width);
		p.Docs.SetHtml(p["pane"], "<p id=c>three</p>");
		p.Update();
		Assert.Equal((0ul, 0ul), (p.Docs.ElementById(p.Doc, "a"), p.Docs.ElementById(p.Doc, "b")));
		Assert.False(p.World.Exists(a));
		Assert.Equal([p.E("c")], p.Kids(p.E("pane")));
		// Markup built with its parent is replaced too.
		p.Docs.SetHtml(p["pane"], "<div id=slot><p id=old>first</p></div>");
		p.Docs.SetHtml(p["slot"], "<p id=new>second</p>");
		p.Update();
		Assert.Equal(0ul, p.Docs.ElementById(p.Doc, "old"));
		Assert.Single(p.Kids(p.E("slot")));
	}

	[Fact]
	public void A_class_already_as_asked_allocates_nothing()
	{
		var p = new PageRig("<div id=a class=on>a</div>");
		p.Docs.ToggleClass(p["a"], "on", true);
		var a = p["a"];
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
		{
			p.Docs.ToggleClass(a, "on", true);
			p.Docs.ToggleClass(a, "off", false);
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.False(p.Docs.ToggleClass(a, "two names", true));
	}

	[Fact]
	public void Templates_clone_rows()
	{
		var p = new PageRig(@"<style>.row { display: flex; color: green } .row:hover { color: red } .row.sel { color: blue }</style>
			<template id=row><div class=row><span data-part=name id=dup></span> <span data-part=value>0</span></div></template>
			<div id=head>head</div><div id=list></div>");
		var d = p.Docs;
		var rows = Enumerable.Range(0, 3).Select(i =>
		{
			var row = d.CloneTemplate(p["list"], "row");
			d.SetText(d.Part(row, "name"), $"skill {i}");
			return row;
		}).ToArray();
		Assert.Equal(0ul, d.CloneTemplate(p["list"], "nope"));
		p.Update();
		ulong Part(int row, string name) => d.EntityOf(d.Part(rows[row], name));
		Assert.Equal(rows.Select(d.EntityOf), p.Kids(p.E("list")));
		Assert.Equal(("skill 1", "0"), (p.Text(Part(1, "name")), p.Text(Part(1, "value"))));
		Assert.Equal(Green, p.Ink(Part(1, "name")));
		Assert.True(p.Has<Interaction>(d.EntityOf(rows[0])));
		Assert.Equal(0ul, d.ElementById(p.Doc, "dup"));
		d.AddClass(rows[2], "sel");
		p.World.Set(d.EntityOf(rows[0]), new Hovered());
		p.Update(2);
		Assert.Equal((Blue, Red), (p.Ink(Part(2, "name")), p.Ink(Part(0, "name"))));
		var gone = d.EntityOf(rows[1]);
		d.Remove(rows[1]);
		p.Update();
		Assert.False(p.World.Exists(gone));
		Assert.Equal([d.EntityOf(rows[0]), d.EntityOf(rows[2])], p.Kids(p.E("list")));
		d.ClearClones(p["list"]);
		p.Update();
		Assert.Empty(p.Kids(p.E("list")));
		var again = d.CloneTemplate(p["list"], "row");
		p.Update();
		Assert.Equal(Green, p.Ink(d.EntityOf(d.Part(again, "value"))));
	}

	[Fact]
	public void Edits_on_a_closed_page_are_ignored()
	{
		var p = new PageRig("<template id=row><div class=row>r</div></template><div id=a>a</div><div id=list></div><input id=f>");
		var (a, list, f, entity) = (p["a"], p["list"], p["f"], p.E("a"));
		p.World.Entity(p.Root).Delete();
		p.Update();
		Assert.False(p.World.Exists(entity));
		Assert.Equal((0ul, 0ul), (p.Docs.ElementById(a, "a"), p.Docs.CloneTemplate(list, "row")));
		Assert.False(p.Docs.SetText(a, "x") || p.Docs.SetStyle(a, "width", "1px") || p.Docs.SetText(f, "v") || p.Docs.Remove(a) || p.Docs.ClearClones(list));
		p.Update();
	}

	[Fact]
	public void Reads_see_the_edits_at_once()
	{
		var p = new PageRig("<style>body { font-size: 10px } .big { font-family: big; font-size: 2em } #q { width: 4px }</style><div class=big><p id=p>x</p></div><p id=q>y</p>",
			new() { Font = r => (ushort)(r.Family.Contains("big") ? 7 : 1) });
		Assert.Equal(((ushort)7, (ushort)20), p.Docs.ComputedFont(p["p"]) is { } f ? (f.FontId, f.Size) : default);
		p.Docs.SetStyle(p["q"], "font-size", "13px");
		p.Docs.SetStyle(p["q"], "width", "5px");
		Assert.Equal((ushort)13, p.Docs.ComputedFont(p["q"])!.Value.Size);
		Assert.Equal(("5px", "4px"), (p.Docs.ComputedStyle(p["q"], "width"), p.Docs.SheetStyle(p["q"], "width")));
		Assert.Equal("y", p.Docs.TextContent(p["q"]));
	}

	[Fact]
	public void Malformed_pages_do_not_fail()
	{
		var p = new PageRig(@"<style>div { colr: red; color: ; ;; } p { color: rgb(1,) } @media screen { div { color: red } } .a:nth-col(2) { color: red } .ok { color: blue } .open { color: red</style>
			<div class=ok id=ok>ok<p>unclosed <b>bold<div></span>&&<<>> <img> <input type=range> <select><option>x</select></div></table>");
		Assert.Equal(Blue, p.Ink("ok"));
		Assert.NotEqual(0ul, p.Open(""));
	}

	// ── states ──────────────────────────────────────────────────────────────

	[Fact]
	public void Pseudo_classes_restyle_in_place()
	{
		var p = new PageRig(@"<style>button { background-color: black } button:hover { background-color: white } button:active { background-color: red }
			.row:hover .lbl { color: blue } input:checked { background-color: green } button:disabled { background-color: blue }</style>
			<button id=b>x</button><div class=row id=row><span class=lbl id=lbl>l</span><button id=inner>i</button></div><input type=checkbox id=c>");
		var (b, inner, lbl, c) = (p.E("b"), p.E("inner"), p.E("lbl"), p.E("c"));
		Assert.True(p.Has<Interaction>(p.E("row")));
		Assert.Equal(UiColor.Black, p.Back(b));
		var run = p.Run(lbl);
		p.World.Set(b, new Hovered());
		p.Update(2);
		Assert.Equal(UiColor.White, p.Back(b));
		p.World.Set(b, new Pressed());
		p.Update(2);
		Assert.Equal(Red, p.Back(b));
		p.World.Unset<Pressed>(b);
		p.World.Unset<Hovered>(b);
		p.Update();
		Assert.Equal(UiColor.Black, p.Back(b));
		// Hovering a descendant hovers its ancestors.
		p.World.Set(inner, new Hovered());
		p.Update(2);
		Assert.Equal(Blue, p.Ink(lbl));
		Assert.Equal(run, p.Run(lbl));
		p.World.Unset<Hovered>(inner);
		p.World.Set(c, new Checked());
		p.World.Set(b, new InteractionDisabled());
		p.Update(2);
		Assert.Equal((UiColor.Black, Green, Blue), (p.Ink(lbl), p.Back(c), p.Back(b)));
	}

	[Fact]
	public void Focus_within_selected_rows_and_a_fields_own_focus()
	{
		var p = new PageRig(@"<style>div, li { background-color: red } #w:focus-within, #v:focus, li:checked { background-color: blue } input { color: red } input:focus { color: blue }</style>
			<div id=w><input id=t value=x></div><div id=v><input id=u value=y></div><ul><li id=a>a</li></ul>");
		var glyph = p.Docs.FocusTargetOf(p["t"]);
		Assert.Equal(Red, p.Get<TextColor>(glyph)!.Value.Value);
		p.World.Set(glyph, new Focused());
		p.World.Set(p.Docs.FocusTargetOf(p["u"]), new Focused());
		p.World.Set(p.E("a"), new Selected());
		p.Update(2);
		Assert.Equal((Blue, Red, Blue), (p.Back("w"), p.Back("v"), p.Back("a")));
		Assert.Equal(Blue, p.Get<TextColor>(glyph)!.Value.Value);
		Assert.True(p.Docs.IsChecked(p["a"]));
	}

	[Fact]
	public void A_state_change_restyles_only_what_can_read_it()
	{
		static string Page(string css) => $"<style>{css}</style><body><div id=list><div id=a class=row><span id=inner>x</span></div><div id=b class=row>y</div></div><div id=other>z</div></body>";
		List<string?> Hover(PageRig p, string id)
		{
			p.World.Set(p.E(id), new Hovered());
			p.Update();
			List<string?> touched = new();
			// The sync that read the state is this one or the next, by the stage the tag was flushed in.
			for (var i = 0; i < 2 && touched.Count == 0; i++, p.Update())
				touched = p.Docs.RestyledIn(p.Doc);
			p.World.Unset<Hovered>(p.E(id));
			p.Update(2);
			return touched;
		}
		var p = new PageRig(Page(".row:hover { color: #ff0000 } .row:hover span { color: #0000ff } :disabled { color: #008000 }"));
		Assert.Equal(["a", "inner"], Hover(p, "a"));
		Assert.Empty(Hover(p, "other"));
		p.World.Set(p.E("a"), new Hovered());
		p.Update(2);
		Assert.Equal((Blue, UiColor.Black), (p.Ink("inner"), p.Ink("b")));
		p.World.Unset<Hovered>(p.E("a"));
		p.World.Set(p.E("b"), new Hovered());
		p.Update(2);
		Assert.Equal((UiColor.Black, Red), (p.Ink("inner"), p.Ink("b")));
		foreach (var css in new[] { ".row:hover + .row { color: #ff0000 }", ":not(:hover) { color: #ff0000 }" })
			Assert.Contains("other", Hover(new PageRig(Page(css)), "a"));
	}

	[Fact]
	public void Before_and_after_are_boxes_at_the_ends_that_follow_the_cascade()
	{
		var p = new PageRig(@"<style>#a::before { content: """"; width: 9px; height: 9px; background: #ff0000 } #a::after, .also { content: ""\2022"" attr(data-x); color: #0000ff } #b:before { width: 1px } #c.on::after { content: ""on"" } </style><body><div id=a data-x=""!"" class=also>text</div><div id=b></div><div id=c></div></body>");
		var kids = p.Kids(p.E("a"));
		Assert.Equal(3, kids.Length);
		Assert.Equal(Val.Px(9), p.World.Get<UiNode>(kids[0]).Width);
		Assert.Equal(Red, p.Back(kids[0]));
		Assert.Equal("text", p.Get<Text>(kids[1])!.Value.Value);
		Assert.Equal(("•!", Blue), (p.Text(kids[2]), p.Ink(kids[2])));
		Assert.Empty(p.Kids(p.E("b")));
		p.Docs.AddClass(p["c"], "on");
		p.Update();
		var kid = p.Kids(p.E("c"))[0];
		Assert.Equal("on", p.Text(kid));
		p.Docs.SetText(p["c"], "first");
		p.Update();
		Assert.Equal((2, kid), (p.Kids(p.E("c")).Length, p.Kids(p.E("c"))[1]));
		p.Docs.RemoveClass(p["c"], "on");
		p.Update();
		Assert.Single(p.Kids(p.E("c")));
	}

	[Fact]
	public void Pointer_events_none_reaches_the_runs_and_stops_where_a_descendant_says_auto()
	{
		var p = new PageRig("<div id=a style='pointer-events: none'>x<button id=b style='pointer-events: auto'>y</button></div>");
		Assert.True(p.Has<UiPointerEventsNone>(p.E("a")) && p.Has<UiPointerEventsNone>(p.Run(p.E("a"))));
		Assert.False(p.Has<UiPointerEventsNone>(p.E("b")) || p.Has<UiPointerEventsNone>(p.Run(p.E("b"))));
	}

	// ── hooks ───────────────────────────────────────────────────────────────

	[Fact]
	public void Images_size_clear_tile_and_fade()
	{
		Props.Alias("-host-image-slice", Prop.ImageSlice);
		var p = new PageRig(@"<style>.box { background-image: url('gump:1') } .box.off { background-image: none } .tile { background-repeat: repeat }
			#fade { opacity: 0.5; background-color: #ff0000 } #inner { opacity: 50% }</style>
			<div id=a class=box></div><div id=t class='box tile'></div><div id=row class=box style='background-repeat: repeat-x'></div>
			<div id=fade><div id=inner class=box style='background-color: #0000ff'>x</div></div><img id=i src='art:2'><img id=w src='art:3' style='width: 80px'>", Images());
		var (a, inner, i) = (p.E("a"), p.E("inner"), p.E("i"));
		Assert.Equal(new Img("gump:1", false, 1), p.Get<Img>(a));
		Assert.True(p.Get<Img>(p.E("t"))!.Value is { Repeat: true, OneRow: false });
		Assert.True(p.Get<Img>(p.E("row"))!.Value is { Repeat: true, OneRow: true });
		Assert.Equal("art:2", p.Get<Img>(i)!.Value.Src);
		Assert.Equal((Val.Px(80), Val.Auto, 1f), (p.Node("w").Width, p.Node("w").Height, p.Node("w").AspectRatio));
		p.Docs.AddClass(p["a"], "off");
		p.Update();
		Assert.Null(p.Get<Img>(a));
		Assert.Equal(Val.Auto, p.Node("a").Width);
		p.Docs.RemoveClass(p["a"], "off");
		p.Update();
		Assert.Equal(Val.Px(10), p.Node("a").Width);
		p.Docs.SetStyle(p["a"], "-host-image-slice", "4");
		p.Update();
		Assert.Equal(Val.Auto, p.Node("a").Width);
		Assert.Equal(127.5f, p.Back("fade")!.Value.A);
		Assert.Equal((63.75f, 63.75f, 0.25f), (p.Back(inner)!.Value.A, p.Ink(inner).A, p.Get<Img>(inner)!.Value.Opacity));
		p.Docs.RemoveAttr(p["i"], "src");
		p.Update();
		Assert.Null(p.Get<Img>(i));
	}

	[Fact]
	public void Fonts_and_colours_come_from_the_host()
	{
		var p = new PageRig("<h1 id=h>Title</h1><p id=p style='font-family: uo'>x</p><span id=hue style='color: hue(1)'>h</span>", new()
		{
			Font = r => (ushort)(r.Bold ? 7 : r.Family.Contains("uo") ? 3 : 1),
			Color = v => v == "hue(1)" ? Green : null,
		});
		var h = p.Get<TextFont>(p.Run(p.E("h")))!.Value;
		Assert.Equal((7, 32), (h.FontId, h.Size));
		Assert.Equal(3, p.Get<TextFont>(p.Run(p.E("p")))!.Value.FontId);
		Assert.Equal(Green, p.Ink("hue"));
	}

	[Fact]
	public void The_apply_hook_sees_attributes_and_other_states()
	{
		(string?, string?, string?, string?) seen = default;
		var p = new PageRig("<style>button { background-color: red } button:hover { background-color: blue } button:active { background-color: green }</style><button id=b title='Close it'>x</button>", new()
		{
			Apply = (_, e) =>
			{
				if (e.Tag == "button")
					seen = (e.Attr("title"), e.PropertyWhen(ElementState.None, "background-color"), e.PropertyWhen(ElementState.Hover, "background-color"), e.PropertyWhen(ElementState.Hover | ElementState.Active, "background-color"));
			},
		});
		Assert.Equal(("Close it", "red", "blue", "green"), seen);
		p.Docs.SetAttr(p["b"], "title", "Other");
		p.Update();
		Assert.Equal("Other", seen.Item1);
	}

	// ── controls ────────────────────────────────────────────────────────────

	[Fact]
	public void Form_controls_are_the_ui_widgets()
	{
		var p = new PageRig(@"<input type=range id=r min=10 max=20 step=2 value=14 style='border-radius: 8px'>
			<div id=g1><input type=radio name=a id=a1 checked><input type=radio name=a id=a2></div>
			<div id=g2><label><input type=radio name=b id=b1></label><input type=radio name=b id=b2></div>
			<textarea id=ta>line one</textarea><input id=num type=number value=12><input id=max maxlength=3 value=abc><input id=im inputmode=numeric>
			<button id=b disabled>OK</button><input id=pw type=password value=secret><input id=cb type=checkbox checked>");
		var r = p.E("r");
		Assert.Equal((10f, 20f, 2f, 14f), (p.Get<SliderRange>(r)!.Value.Start, p.Get<SliderRange>(r)!.Value.End, p.Get<SliderStep>(r)!.Value.Value, p.Get<SliderValue>(r)!.Value.Value));
		Assert.Equal(BorderRadius.All(8), p.Get<BorderRadius>(p.Kids(r).Single(p.Has<SliderThumb>)));
		Assert.True(p.Has<RadioGroup>(p.E("g1")) && p.Has<RadioGroup>(p.E("g2")) && !p.Has<RadioGroup>(p.Root));
		Assert.True(p.Has<RadioButton>(p.E("a2")) && p.Has<Checked>(p.E("a1")));
		p.Click(p.E("a2"));
		p.Update();
		Assert.True(p.Has<Checked>(p.E("a2")) && !p.Has<Checked>(p.E("a1")));
		Assert.Equal((true, false), (p.Docs.IsChecked(p["a2"]), p.Docs.IsChecked(p["a1"])));
		Assert.Equal("line one", p.Docs.InputValue(p["ta"]));
		(int, bool)? Limit(string id) => p.Get<TextLimit>(p.Docs.FocusTargetOf(p[id])) is { } l ? (l.MaxChars, l.DigitsOnly) : null;
		Assert.Equal(((0, true), (3, false), (0, true), null), (Limit("num"), Limit("max"), Limit("im"), Limit("ta")));
		p.Docs.SetText(p["max"], "xy");
		p.Docs.SetText(p["pw"], "other");
		p.Update();
		Assert.Equal("xy", p.Get<Text>(p.Docs.FocusTargetOf(p["max"]))!.Value.Value);
		Assert.Equal("other", p.Get<MaskedText>(p.Docs.FocusTargetOf(p["pw"]))!.Value.Value);
		Assert.True(p.Has<Button>(p.E("b")) && p.Has<Interaction>(p.E("b")) && p.Has<InteractionDisabled>(p.E("b")));
		Assert.True(p.Has<Checkbox>(p.E("cb")) && p.Has<Checked>(p.E("cb")));
		Assert.Equal(new UiColor(0, 0x75, 255), p.Back("cb"));
	}

	[Fact]
	public void Attributes_drive_a_range_live()
	{
		var p = new PageRig("<input type=range id=r min=0 max=10 value=8>");
		(float, float, float, float) Range()
		{
			p.Update();
			var (r, v, s) = (p.Get<SliderRange>(p.E("r"))!.Value, p.Get<SliderValue>(p.E("r"))!.Value.Value, p.Get<SliderStep>(p.E("r"))!.Value.Value);
			return (r.Start, r.End, v, s);
		}
		p.Docs.SetAttr(p["r"], "max", "5");
		Assert.Equal((0, 5, 5, 1), Range());
		p.Docs.SetAttr(p["r"], "min", "2");
		p.Docs.SetAttr(p["r"], "value", "3");
		p.Docs.SetAttr(p["r"], "step", "0.5");
		Assert.Equal((2, 5, 3, 0.5f), Range());
		Assert.Equal(3, p.Docs.NumberOf(p["r"]));
	}

	[Fact]
	public void Cloned_radios_group_by_name_across_clones()
	{
		var p = new PageRig("<template id=row><label class=row><input type=radio name=pick data-part=r></label></template><div id=list></div>");
		var rows = Enumerable.Range(0, 3).Select(_ => p.Docs.CloneTemplate(p["list"], "row")).ToArray();
		p.Update();
		Assert.True(p.Has<RadioGroup>(p.E("list")));
		Assert.DoesNotContain(rows, r => p.Has<RadioGroup>(p.Docs.EntityOf(r)));
		ulong Radio(int i) => p.Docs.EntityOf(p.Docs.Part(rows[i], "r"));
		p.Click(Radio(0));
		p.Click(Radio(2));
		p.Update();
		Assert.True(p.Has<Checked>(Radio(2)) && !p.Has<Checked>(Radio(0)));
	}

	[Fact]
	public void A_text_field_hook_builds_the_fields()
	{
		var built = new Dictionary<string, (bool, bool, int, string?)>();
		var p = new PageRig("<input id=t value=v style='color: hue(5)'><textarea id=ta style='width: 120px; padding: 2px'>x</textarea><input id=p type=password value=w>", new()
		{
			TextField = (c, r) =>
			{
				built[r.Initial] = (r.Multiline, r.Masked, r.WrapWidth, r.ColorValue);
				var glyph = c.Spawn().Insert(new Text(r.Initial)).Id;
				c.AddChild(r.Frame, glyph);
				return glyph;
			},
		});
		Assert.Equal((false, false, 0, "hue(5)"), built["v"]);
		Assert.Equal((true, false, 120), (built["x"].Item1, built["x"].Item2, built["x"].Item3));
		Assert.True(built["w"].Item2);
		Assert.Equal("v", p.Get<Text>(p.Docs.FocusTargetOf(p["t"]))!.Value.Value);
	}

	[Fact]
	public void A_pre_textarea_is_a_css_styled_code_field()
	{
		var p = new PageRig("<textarea id=c style='white-space: pre; font-size: 18px'>a\nb</textarea><textarea id=w>x</textarea>");
		var c = p.E("c");
		Assert.Equal(c, p.Docs.FocusTargetOf(p["c"]));
		Assert.True(p.Get<EditableText>(c)!.Value.Multiline);
		Assert.Equal((TextWrapKind.None, 18, "a\nb"), (p.Get<TextWrap>(c)!.Value.Kind, p.Get<TextFont>(c)!.Value.Size, p.Docs.InputValue(p["c"])));
		Assert.False(p.Has<EditableText>(p.E("w")));
		p.Docs.SetStyle(p["c"], "font-size", "11px");
		p.Docs.SetText(p["c"], "z");
		p.Update();
		Assert.Equal((11, "z"), (p.Get<TextFont>(c)!.Value.Size, p.Get<Text>(c)!.Value.Value));
	}

	[Fact]
	public void A_page_opened_before_its_root_waits_for_it()
	{
		var p = new PageRig();
		var loaded = 0;
		p.App.AddObserver<On<MarkupLoaded>>(_ => loaded++);
		using var dir = new Folder();
		var doc = p.Docs.Open(0, dir.Write("a.html", "<div id=a>x</div>"));
		p.Docs.SetText(p.Docs.ElementById(doc, "a"), "early");
		p.Update(2);
		Assert.Equal((0, 0ul), (loaded, p.Docs.EntityOf(p.Docs.ElementById(doc, "a"))));
		p.Docs.Attach(doc, p.World.Entity().ID);
		p.Update(2);
		Assert.Equal((1, "early"), (loaded, p.Text(p.Docs.EntityOf(p.Docs.ElementById(doc, "a")))));
	}

	[Fact]
	public void A_host_root_sized_by_its_content_ignores_its_own_size()
	{
		var p = new PageRig("<body style='width: 120px; height: 40px'></body>");
		var host = p.World.Entity().Set(new UiNode { PositionType = PositionType.Absolute, Width = Val.Px(7), Height = Val.Px(7) }).Set(new UiSizedByContent());
		host.AddChild(p.World.Entity(p.Root));
		p.Update(2);
		Assert.Equal((0f, 0f, 120f, 40f), p.Box(host));
		p.World.Entity(host).Unset<UiSizedByContent>();
		p.Update(2);
		Assert.Equal((0f, 0f, 7f, 7f), p.Box(host));
	}

	[Fact]
	public void State_setters_limits_masks_and_the_focus_target()
	{
		var p = new PageRig("<button id=b>b</button><input id=cb type=checkbox><input id=t maxlength=3><style>#b:disabled, #cb:checked { background-color: red }</style>");
		var d = p.Docs;
		d.SetDisabled(p["b"], true);
		d.SetChecked(p["cb"], true);
		d.SetAttr(p["t"], "maxlength", "5");
		d.SetText(p["t"], "abc");
		d.SetMasked(p["t"], true);
		d.WithFocusTarget(p["t"], c => c.Insert(new UiFocusPassthrough()));
		p.Update(2);
		Assert.Equal((Red, Red), (p.Back("b"), p.Back("cb")));
		Assert.True(p.Has<InteractionDisabled>(p.E("b")) && p.Has<Checked>(p.E("cb")));
		var glyph = d.FocusTargetOf(p["t"]);
		Assert.Equal(5, p.Get<TextLimit>(glyph)!.Value.MaxChars);
		Assert.Equal("abc", p.Get<MaskedText>(glyph)!.Value.Value);
		Assert.True(p.Has<UiFocusPassthrough>(glyph));
		d.SetMasked(p["t"], false);
		p.Update(2);
		Assert.False(p.Has<MaskedText>(glyph));
		Assert.Equal("abc", p.World.Get<Text>(glyph).Value);
	}

	[Fact]
	public void Controls_are_tab_stops_in_document_order()
	{
		var p = new PageRig("<div id=d>x</div><button id=a>a</button><input id=t><button id=off disabled>o</button><button id=z>z</button>");
		p.Update(2);
		var kb = p.App.GetResource<KeyboardInput>();
		var focus = p.App.GetResource<InputFocus>();
		var seen = new List<ulong>();
		for (var i = 0; i < 4; i++)
		{
			kb.SetSnapshot([TinyEcs.Bevy.Input.KeyCode.Tab]); kb.Update(0f); p.Update();
			kb.SetSnapshot([]); kb.Update(0f); p.Update();
			seen.Add(focus.Entity);
		}
		Assert.Equal(new[] { p.E("a"), p.Docs.FocusTargetOf(p["t"]), p.E("z"), p.E("a") }, seen);
	}

	[Fact]
	public void Labels_act_on_their_control()
	{
		var p = new PageRig(@"<label id=lr><input id=r type=radio name=g> Male</label><input type=radio name=g><label id=lt for=t>Name</label><input id=t autofocus>
			<button id=b tabindex=3>x</button><label id=lc><input id=cb type=checkbox><span id=s>Music</span></label>");
		p.Update(2);
		var focus = p.App.GetResource<InputFocus>();
		var glyph = p.Docs.FocusTargetOf(p["t"]);
		Assert.Equal(glyph, focus.Entity);
		Assert.Equal(3, p.Get<TabIndex>(p.E("b"))!.Value.Value);
		p.Click(p.E("lr"));
		p.Update(2);
		Assert.True(p.Has<Checked>(p.E("r")));
		focus.Clear();
		p.Click(p.E("lt"));
		Assert.Equal(glyph, focus.Entity);
		// From the label's text, once; and a click on the control itself is its own.
		p.Click(p.E("s"));
		p.Update(2);
		Assert.True(p.Has<Checked>(p.E("cb")));
		p.Click(p.E("cb"));
		p.Update(2);
		Assert.False(p.Has<Checked>(p.E("cb")));
	}

	[Fact]
	public void A_placeholder_shows_while_the_field_is_empty()
	{
		var p = new PageRig("<input id=s placeholder='Search servers'>");
		var hint = p.Kids(p.E("s")).Single(p.Has<MarkupPlaceholder>);
		Assert.Equal("Search servers", p.Get<Text>(hint)!.Value.Value);
		Assert.True(p.Has<UiPointerEventsNone>(hint));
		Assert.NotEqual(Display.None, p.World.Get<UiNode>(hint).Display);
		p.Docs.SetText(p["s"], "uo");
		p.Update();
		Assert.Equal(Display.None, p.World.Get<UiNode>(hint).Display);
	}

	// ── overlays and transitions ────────────────────────────────────────────

	[Fact]
	public void Overlays_move_without_a_restyle_and_win_over_the_css()
	{
		var applies = 0;
		var p = new PageRig(@"<style>.p { position: absolute; left: 5px; top: 6px; width: 50px; display: block } .p.x { color: red }</style>
			<div id=list></div><template id=t><div class=p><span data-part=name>x</span></div></template>", new() { Apply = (_, _) => applies++ });
		var plates = Enumerable.Range(0, 300).Select(_ => p.Docs.CloneTemplate(p["list"], "t")).ToArray();
		p.Docs.SetOverlay(plates[0], new OverlayBox(Hidden: true));
		p.Update(2);
		var restyled = applies;
		UiNode Node(int i) => p.World.Get<UiNode>(p.Docs.EntityOf(plates[i]));
		Assert.Equal(Display.None, Node(0).Display);
		for (var frame = 1; frame <= 30; frame++)
		{
			for (var i = 1; i < plates.Length; i++)
				p.Docs.SetOverlay(plates[i], new OverlayBox(new Vector2(i, frame)));
			p.Update();
		}
		Assert.Equal(restyled, applies);
		Assert.Equal((Val.Px(7), Val.Px(30), Val.Px(50)), (Node(7).Left, Node(7).Top, Node(7).Width));
		// A restyle lays the box over the CSS again.
		p.Docs.AddClass(plates[7], "x");
		p.Update();
		Assert.True(applies > restyled);
		Assert.Equal(Val.Px(7), Node(7).Left);
		// Hidden, then shown: back to the CSS's display.
		var display = Node(7).Display;
		p.Docs.SetOverlay(plates[7], new OverlayBox(new Vector2(1, 2), Hidden: true));
		p.Update();
		Assert.Equal(Display.None, Node(7).Display);
		p.Docs.SetOverlay(plates[7], new OverlayBox(new Vector2(1, 2), Val.Percent(40)));
		p.Update();
		Assert.Equal((display, Val.Percent(40)), (Node(7).Display, Node(7).Width));
		p.Docs.SetOverlay(plates[7], null);
		p.Update();
		Assert.Equal((Val.Px(5), Val.Px(50)), (Node(7).Left, Node(7).Width));
	}

	[Fact]
	public void A_transition_paints_the_commands_without_a_layout_per_frame()
	{
		var p = new PageRig("<style>#a { width: 50px; height: 20px; background: #ff0000; color: #ff0000; border: 1px solid #ff0000; transition: background-color 100ms linear, color 100ms linear, border-color 100ms linear } #a.on { background: #0000ff; color: #0000ff; border-color: #0000ff } #b { width: 50px; height: 20px; background: #ff0000 } #b.on { background: #0000ff } #c { width: 50px; height: 20px; transition: background-color 100ms linear } #c.on { background: #0000ff }</style><body><div id=a>x</div><div id=b></div><div id=c></div></body>");
		var layout = p.App.GetResource<UiLayoutContext>();
		UiColor? Of(RenderCommandType type, string? id, Func<RenderCommand, UiColor> color)
		{
			foreach (var c in p.App.GetResource<UiRenderCommands>().Span)
				if (c.CommandType == type && (id == null || c.Id == UiElementId.Of(p.E(id)).Id))
					return color(c);
			return null;
		}
		UiColor? Fill(string id) => Of(RenderCommandType.Rectangle, id, c => c.Rectangle.BackgroundColor);
		UiColor? Border() => Of(RenderCommandType.Border, "a", c => c.Border.Color);
		UiColor? Ink() => Of(RenderCommandType.Text, null, c => c.Text.TextColor);
		void At(float ms)
		{
			p.App.GetResource<Time>().Total = ms;
			p.Update();
		}
		Assert.Equal(Red, Fill("a"));
		At(1000);
		foreach (var id in new[] { "a", "b", "c" })
			p.Docs.AddClass(p[id], "on");
		At(1000);
		Assert.Equal((Red, Blue), (Fill("a"), Fill("b")));
		Assert.Equal((255f, 0f), (Fill("c")!.Value.B, Fill("c")!.Value.A));
		var solved = layout.LayoutGeneration;
		At(1025);
		At(1050);
		Assert.Equal(solved, layout.LayoutGeneration);
		var half = Fill("a")!.Value;
		Assert.InRange(half.R, 126.5f, 128.5f);
		Assert.InRange(half.B, 126.5f, 128.5f);
		Assert.Equal((half, half), (Ink(), Border()));
		Assert.InRange(Fill("c")!.Value.A, 126.5f, 128.5f);
		// Back halfway: from the middle, not from blue.
		p.Docs.RemoveClass(p["a"], "on");
		At(1050);
		Assert.Equal(half, Fill("a"));
		At(1100);
		Assert.True(Fill("a")!.Value.R > 190);
		At(1200);
		Assert.Equal((Red, Red, Red), (Fill("a"), Ink(), Border()));
		Assert.Equal(255, Fill("c")!.Value.B);
		Assert.True(p.Docs.Transitions.Idle);
	}

	// ── files ───────────────────────────────────────────────────────────────

	[Fact]
	public void A_changed_file_loads_again_into_the_same_root_and_document()
	{
		using var dir = new Folder();
		var page = dir.Write("page.html", "<link rel=stylesheet href=page.css><div id=one>a</div>");
		dir.Write("page.css", "div { color: red }");
		var p = new PageRig();
		var loads = 0;
		p.App.AddObserver<On<MarkupLoaded>>(_ => loads++);
		p.OpenFile(page);
		Assert.Equal((1, Red), (loads, p.Ink("one")));
		var doc = p.Doc;
		dir.Write("page.css", "div { color: blue }");
		p.Poll();
		Assert.Equal((2, Blue), (loads, p.Ink("one")));
		var old = p.E("one");
		dir.Write("page.html", "<link rel=stylesheet href=page.css><div id=two>b</div>");
		p.Poll();
		Assert.Equal((0ul, doc), (p.Docs.ElementById(doc, "one"), p.Docs.DocumentOf(p["two"])));
		Assert.False(p.World.Exists(old));
		// Unreadable: the old tree stays.
		File.Delete(page);
		p.Poll();
		Assert.NotEqual(0ul, p["two"]);
		Assert.Equal(3, loads);
	}

	[Fact]
	public void Built_in_copies_back_missing_and_broken_pages()
	{
		using var dir = new Folder();
		var p = new PageRig();
		p.Docs.Embedded[dir.At("p.html")] = "<link rel=stylesheet href=p.css><div id=a>x</div><div id=b data-required>y</div>";
		p.Docs.Embedded[dir.At("p.css")] = "div { color: red }";
		p.OpenFile(dir.At("p.html"), "a");
		Assert.Equal(Red, p.Ink("b"));
		// A page on disk without #b: the built-in page, once (no stray tree from the first build).
		dir.Write("p.html", "<link rel=stylesheet href=p.css><div id=a>x</div>");
		p.Poll();
		Assert.Equal((2, Red), (p.Kids(p.Root).Length, p.Ink("b")));
		// The old page's sheet on disk doesn't style the fallback: it was written for the old page.
		dir.Write("p.css", "div { color: blue }");
		p.Poll();
		Assert.Equal(Red, p.Ink("b"));
	}

	[Fact]
	public void A_fill_runs_on_every_load_before_the_page_shows()
	{
		using var dir = new Folder();
		var page = dir.Write("p.html", "<template id=t><p class=r data-part=x></p></template><div id=title></div><div id=list></div>");
		var p = new PageRig();
		p.App.AddObserver<On<MarkupFill>>(t =>
		{
			var doc = t.Event.Document;
			p.Docs.SetText(p.Docs.ElementById(doc, "title"), "n = 2");
			for (var i = 0; i < 2; i++)
				p.Docs.SetText(p.Docs.CloneTemplate(p.Docs.ElementById(doc, "list"), "t"), $"{i}");
		});
		p.OpenFile(page);
		Assert.Equal(("n = 2", 2), (p.Text(p.E("title")), p.Kids(p.E("list")).Length));
		dir.Write("p.html", "<template id=t><p class=r data-part=x></p></template><div id=list></div><div id=title></div>");
		p.Poll();
		Assert.Equal(("n = 2", 2), (p.Text(p.E("title")), p.Kids(p.E("list")).Length));
	}

	[Fact]
	public void A_page_opened_in_update_shows_the_same_frame()
	{
		using var dir = new Folder();
		var page = dir.Write("page.html", "<div id=one>a</div>");
		var p = new PageRig();
		p.App.AddSystem((Commands c) =>
		{
			if (p.Doc == 0)
				p.Doc = p.Docs.Open(c.Spawn().Id, page);
		}).InStage(BevyStage.Update).SingleThreaded().Build();
		p.Update();
		Assert.Equal("a", p.Text(p.E("one")));
		Assert.True(p.App.GetResource<UiLayoutContext>().TryGetElementBoundingBox(p.E("one"), out _));
	}

	[Fact]
	public void Variables_belong_to_their_page_across_its_sheets_and_inline_styles()
	{
		static string Page(string w) => $"<style>#a {{ width: var(--w) }}</style><style>:root {{ --w: {w} }}</style><div id=a></div><div id=b style='width: var(--w)'></div>";
		var p = new PageRig(Page("10px"));
		var one = p.Doc;
		p.Open(Page("20px"));
		Assert.Equal(Val.Px(20), p.Node("b").Width);
		p.Doc = one;
		Assert.Equal((Val.Px(10), Val.Px(10)), (p.Node("a").Width, p.Node("b").Width));
		p.Docs.SetStyle(p["a"], "height", "var(--w)");
		p.Update();
		Assert.Equal(Val.Px(10), p.Node("a").Height);
	}

	[Fact]
	public void A_reloaded_page_drops_what_its_old_body_wore()
	{
		using var dir = new Folder();
		dir.Write("p.html", "<body style='background-image: url(gump:1); background-color: red'><div id=a></div></body>");
		var p = new PageRig(null, Images());
		p.OpenFile(dir.At("p.html"));
		Assert.Equal(("gump:1", Red), (p.Get<Img>(p.Root)!.Value.Src, p.Back(p.Root)));
		dir.Write("p.html", "<body><div id=a></div></body>");
		p.Docs.Reload();
		p.Update();
		Assert.Null(p.Get<Img>(p.Root));
		Assert.Null(p.Back(p.Root));
	}

	[Fact]
	public void A_theme_folder_is_read_before_the_pages_own_and_follows_a_switch()
	{
		using var dir = new Folder();
		dir.Write("ui/p.html", "<link rel=stylesheet href=p.css><div id=a></div>");
		dir.Write("ui/p.css", "#a { width: 10px }");
		dir.Write("theme/p.css", "#a { width: 20px }");
		var p = new PageRig();
		p.OpenFile(dir.At("ui/p.html"));
		Assert.Equal(Val.Px(10), p.Node("a").Width);
		p.Docs.Theme = new(dir.At("ui"), dir.At("theme"));
		p.Docs.Reload();
		p.Update();
		Assert.Equal(Val.Px(20), p.Node("a").Width);
		p.Docs.Theme = null;
		p.Docs.Reload();
		p.Update();
		Assert.Equal(Val.Px(10), p.Node("a").Width);
	}

	[Fact]
	public void A_page_that_asks_takes_the_shared_sheet_under_its_own()
	{
		using var dir = new Folder();
		dir.Write("other/p.css", ":root { --w: var(--theme-w, 4px) } .k { width: 10px } #b { width: var(--w) }");
		dir.Write("other/yes.html", "<link rel=stylesheet href=p.css><body data-theme><div id=a class=k></div><div id=b></div></body>");
		dir.Write("other/no.html", "<link rel=stylesheet href=p.css><body><div id=a class=k></div><div id=b></div></body>");
		dir.Write("theme/theme.css", ":root { --theme-w: 9px } body { background-image: url(images/w.png) } #a { width: 30px; height: 7px }");
		var p = new PageRig(null, Images());
		p.Docs.Shared = new(dir.At("ui/theme.css"), "#a { height: 3px }");
		var no = p.OpenFile(dir.At("other/no.html"));
		var noRoot = p.Root;
		var yes = p.OpenFile(dir.At("other/yes.html"));
		Assert.Equal(Val.Px(3), p.Node("a").Height);
		p.Docs.Theme = new(dir.At("ui"), dir.At("theme"));
		p.Docs.Reload();
		p.Update();
		// Its own sheet wins even against the shared sheet's stronger selector; the rest is the theme's.
		Assert.Equal((Val.Px(10), Val.Px(7), Val.Px(9)), (p.Node("a").Width, p.Node("a").Height, p.Node("b").Width));
		Assert.Equal("theme:/images/w.png", p.Get<Img>(p.Root)!.Value.Src);
		Assert.Null(p.Get<Img>(noRoot));
		p.Doc = no;
		Assert.Equal((Val.Auto, Val.Px(4)), (p.Node("a").Height, p.Node("b").Width));
	}

	[Fact]
	public void An_image_address_is_read_like_a_sheets()
	{
		using var dir = new Folder();
		dir.Write("theme/images/w.png", "");
		var docs = new MarkupDocuments { Shared = new(dir.At("ui/theme.css"), "") };
		string File(string src) => docs.ImageFile(new ImageRequest { Src = src, Base = dir.At("ui/pages") });

		Assert.Equal(dir.At("ui/pages/a.png"), File("a.png"));
		Assert.Equal(dir.At("ui/images/w.png"), File("../images/./w.png"));
		Assert.Equal(dir.At("ui/images/w.png"), File("theme:/images/w.png"));
		docs.Theme = new(dir.At("ui"), dir.At("theme"));
		Assert.Equal(dir.At("theme/images/w.png"), File("../images/w.png"));
		Assert.Equal(dir.At("theme/images/w.png"), File("theme:/images/w.png"));
		Assert.Equal(dir.At("ui/pages/a.png"), File("a.png"));
		// A page can't make its host connect to a share.
		Assert.Equal("/server/share/a.png", File("//server/share/a.png"));
	}

	/// They have no children, and an element that never gets boxes would hold up the rest of the page.
	[Theory]
	[InlineData("<input id=x>")]
	[InlineData("<textarea id=x></textarea>")]
	[InlineData("<br id=x>")]
	public void SetHtml_refuses_an_element_without_children_and_the_other_edits_happen(string tag)
	{
		var p = new PageRig(tag + "<div id=list></div>");
		var errors = new List<string>();
		p.App.SetErrorHandler((_, e) => errors.Add(e.Message));
		Assert.False(p.Docs.SetHtml(p["x"], "<b>k</b>"));
		Assert.True(p.Docs.SetHtml(p["list"], "<p id=n>new row</p>"));
		p.Update(2);
		Assert.Equal("new row", p.Text(p.E("n")));
		Assert.Empty(errors);
	}
}
