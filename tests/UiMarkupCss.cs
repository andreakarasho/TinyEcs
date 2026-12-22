using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using Xunit;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Tests;

// The CSS reader and the image fit, without a world.
public class UiMarkupCssTests
{
	private static readonly UiColor Green = new(0, 128, 0);

	private static Func<string, string?> Inline(string css)
	{
		var decls = CssSheet.ParseDecls(css, new());
		return name => decls.FindLast(d => Props.Name(d.Prop) == name) is { Value: { } v } ? v : null;
	}

	[Fact]
	public void Colors()
	{
		static UiColor? C(string v) => CssValue.Color(v, Green, out var c) ? c : null;
		Assert.Equal(new UiColor(255, 0, 0), C("red"));
		Assert.Equal(new UiColor(0, 0, 255), C("#00f"));
		Assert.Equal(new UiColor(255, 0, 0, 128), C("#ff000080"));
		Assert.Equal(new UiColor(0, 0, 255), C("rgb(0, 0, 255)"));
		Assert.Equal(new UiColor(255, 0, 0, 127.5f), C("rgba(255,0,0,0.5)"));
		Assert.Equal(0, C("transparent")!.Value.A);
		Assert.Equal(Green, C("currentcolor"));
		Assert.Equal(new UiColor(0, 0, 255), C("hsl(240, 100%, 50%)"));
		Assert.Null(C("nonsense"));
		Assert.Equal("a b", CssValue.Url("url( 'a b' )"));
		Assert.Null(CssValue.Url("none"));
	}

	[Fact]
	public void Shorthands_expand()
	{
		var get = Inline("margin: 1px 2px; border-bottom: thick dashed; flex: none; border-radius: 1px 2px 3px 4px / 9px; padding: inherit; bogus: 1");
		Assert.Equal(("1px", "2px", "1px", "2px"), (get("margin-top"), get("margin-right"), get("margin-bottom"), get("margin-left")));
		Assert.Equal(("thick", "dashed", "currentcolor"), (get("border-bottom-width"), get("border-bottom-style"), get("border-bottom-color")));
		Assert.Null(get("border-color"));
		Assert.Equal(("0", "0", "auto"), (get("flex-grow"), get("flex-shrink"), get("flex-basis")));
		Assert.Equal(("1px", "4px"), (get("border-top-left-radius"), get("border-bottom-left-radius")));
		Assert.Equal("inherit", get("padding-left"));
		Assert.Null(get("bogus"));
		get = Inline("font: inherit");
		Assert.Equal(("inherit", "inherit"), (get("font-size"), get("font-family")));
		get = Inline("font: italic 600 14px/1.5 \"Roboto Mono\", sans-serif");
		Assert.Equal(("italic", "600", "14px", "1.5", "\"Roboto Mono\" , sans-serif"), (get("font-style"), get("font-weight"), get("font-size"), get("line-height"), get("font-family")));
		get = Inline("font-weight: bold; font: 2em serif");
		Assert.Equal(("normal", "2em", "normal", "serif"), (get("font-weight"), get("font-size"), get("line-height"), get("font-family")));
		get = Inline("background: url(a.png) no-repeat #123");
		Assert.Equal(("url(a.png)", "no-repeat", "#123"), (get("background-image"), get("background-repeat"), get("background-color")));
		Assert.Equal((0, 3), ((int)StyleMap.Line("span 3").Start, (int)StyleMap.Line("span 3").Span));
		Assert.Equal((2, 1), ((int)StyleMap.Line("2").Start, (int)StyleMap.Line("2").Span));
	}

	[Fact]
	public void Variables_are_replaced_in_the_declarations_that_use_them()
	{
		const string css = @".a { color: var(--ink); padding: var(--gap) 2px; border: 1px solid var(--ink); background: var(--none, rgb(1, 2, 3)) }
			:root { --ink: var(--base); --base: rgb(9, 9, 9); --gap: 4px; --self: var(--self) }
			.b { color: var(--none); width: var(--self); height: 1px }";
		var rules = new List<Rule>();
		CssSheet.Parse(css, 1, CssSheet.PageVars([css]), rules);
		string? Get(string selector, string name) => rules.Find(r => r.Selectors[0].Compounds[0].Parts.Exists(p => p.Name == selector))?.Decls.Find(d => Props.Name(d.Prop) == name) is { Value: { } v } ? v : null;
		Assert.Equal("rgb(9, 9, 9)", Get("a", "color"));
		Assert.Equal(("4px", "2px"), (Get("a", "padding-top"), Get("a", "padding-right")));
		Assert.Equal("rgb(9, 9, 9)", Get("a", "border-top-color"));
		Assert.Equal("rgb(1, 2, 3)", Get("a", "background-color"));
		Assert.Equal((null, null, "1px"), (Get("b", "color"), Get("b", "width"), Get("b", "height")));
	}

	[Fact]
	public void Font_at_rules_are_kept_for_the_host_and_style_rules_still_parse()
	{
		var rules = new List<Rule>();
		var at = CssSheet.Parse(@"@font-face { font-family: ""Cinzel""; src: url('fonts/C.ttf') format('truetype'); FONT-WEIGHT: 700 }
			p { color: red }
			@media screen { p { color: blue } }", 1, new(), rules);
		Assert.Single(rules);
		var face = Assert.Single(at);
		Assert.Equal(("font-face", "\"Cinzel\"", "url('fonts/C.ttf') format('truetype')", "700"), (face.Name, face.Get("font-family"), face.Get("src"), face.Get("font-weight")));
	}

	// ── the image fit ───────────────────────────────────────────────────────

	private static readonly LengthContext C = new(10, 16, 800, 600);

	private static ImageFit Fit(string size, string position)
	{
		var s = new Style();
		s[Prop.BackgroundSize] = size;
		s[Prop.BackgroundPosition] = position;
		return ImageFit.Parse(s, C);
	}

	private static (float, float, float, float) At(string v)
	{
		var (x, y) = ImageFit.Position(v, C)!.Value;
		return (x.Percent, x.Px, y.Percent, y.Px);
	}

	private static FitRects Rect(float x, float y, float w, float h, int sx, int sy, int sw, int sh) => new(new Vector4(x, y, w, h), (sx, sy, sw, sh));

	[Fact]
	public void A_sliced_image_keeps_its_corners_and_stretches_the_rest()
	{
		Assert.Equal((16f, 1f), ImageFit.ParseSlice("16px"));
		Assert.Equal((16f, 2f), ImageFit.ParseSlice("16 2"));
		Assert.Equal((0f, 1f), ImageFit.ParseSlice("none"));
		static List<FitRects> Nine(ImageFit f, float w, float h)
		{
			var r = new List<FitRects>();
			f.Nine(w, h, 48, 48, 1, r);
			return r;
		}
		Assert.Empty(Nine(ImageFit.Stretch, 200, 100));
		var sliced = ImageFit.Stretch with { Slice = 16 };
		var nine = Nine(sliced, 200, 100);
		Assert.Equal(9, nine.Count);
		Assert.Equal(Rect(0, 0, 16, 16, 0, 0, 16, 16), nine[0]);
		Assert.Equal(Rect(16, 16, 168, 68, 16, 16, 16, 16), nine[4]);
		Assert.Equal(Rect(184, 84, 16, 16, 32, 32, 16, 16), nine[8]);
		Assert.Equal(new Vector4(0, 0, 32, 32), Nine(sliced with { SliceScale = 2 }, 200, 100)[0].Dest);
		Assert.Equal(4, Nine(sliced, 20, 20).Count);
	}

	[Fact]
	public void Positions_as_css_writes_them()
	{
		Assert.Equal((100, 0, 100, 0), At("right bottom"));
		Assert.Equal((100, 0, 100, 0), At("bottom right"));
		Assert.Equal((100, 0, 100, 0), At("bottom 0 right 0"));
		Assert.Equal((100, -10, 20, 0), At("right 10px top 20%"));
		Assert.Equal((50, 0, 50, 0), At("center"));
		Assert.Equal((50, 0, 0, 0), At("top"));
		Assert.Equal((0, 0, 50, 0), At("left"));
		Assert.Equal((25, 0, 0, 20), At("25% 2em"));
		Assert.Null(ImageFit.Position("nonsense here", C));
		// The whole image, also what the box cuts off.
		Assert.Equal(new Vector4(0, -25, 100, 100), Fit("cover", "center").Placed(100, 50, 20, 20));
		Assert.Null(Fit("cover", "center").Placed(100, 50, 0, 20));
	}

	[Fact]
	public void Cover_crops_and_contain_letterboxes()
	{
		Assert.Equal(Rect(0, 0, 90, 30, 0, 0, 16, 8), ImageFit.Stretch.Rects(90, 30, 16, 8));
		Assert.Equal(ImageFit.Stretch, Fit("100% 100%", "left top"));
		Assert.Equal(Rect(0, 0, 800, 600, 960, 0, 2880, 2160), Fit("cover", "right bottom").Rects(800, 600, 3840, 2160));
		Assert.Equal(Rect(0, 0, 800, 600, 0, 0, 2880, 2160), Fit("cover", "left top").Rects(800, 600, 3840, 2160));
		Assert.Equal((0, 45, 100, 10), Fit("cover", "center").Rects(1000, 100, 100, 100)!.Value.Source);
		Assert.Equal(Rect(0, 100, 400, 200, 0, 0, 200, 100), Fit("contain", "center").Rects(400, 400, 200, 100));
		Assert.Equal(new Vector4(200, 0, 200, 400), Fit("contain", "right bottom").Rects(400, 400, 100, 200)!.Value.Dest);
	}

	[Fact]
	public void Auto_and_explicit_sizes()
	{
		Assert.Equal(Rect(0, 0, 40, 20, 0, 0, 40, 20), Fit("auto", "left top").Rects(100, 100, 40, 20));
		Assert.Equal(new Vector4(20, 60, 80, 40), Fit("auto", "right bottom").Rects(100, 100, 40, 20, 2)!.Value.Dest);
		Assert.Equal(new Vector4(0, 0, 50, 25), Fit("50px auto", "left top").Rects(100, 100, 40, 20)!.Value.Dest);
		Assert.Equal(Rect(0, 0, 100, 50, 0, 0, 20, 20), Fit("200px 100%", "left top").Rects(100, 50, 40, 20));
		Assert.Null(Fit("10px 10px", "200px 0").Rects(100, 100, 4, 4));
		Assert.Equal(Rect(0, 0, 680, 300, 0, 0, 1014, 1), ImageFit.Stretch.Rects(680, 300, 1014, 1));
	}

	[Fact]
	public void A_rotation_is_degrees()
	{
		Assert.Equal(Math.PI / 4, ImageFit.ParseRotation("45deg"), 5);
		Assert.Equal(-Math.PI / 2, ImageFit.ParseRotation(" -90deg "), 5);
		foreach (var no in new[] { null, "45", "deg", "1turn" })
			Assert.Equal(0, ImageFit.ParseRotation(no));
	}

	// ── transitions ─────────────────────────────────────────────────────────

	[Fact]
	public void The_timing_curves_run_from_zero_to_one()
	{
		Assert.Equal(0.25, Transitions.Curve.Parse("linear").At(0.25f), 2);
		Assert.True(Transitions.Curve.Parse("ease-in").At(0.5f) < 0.5f);
		Assert.True(Transitions.Curve.Parse("ease-out").At(0.5f) > 0.5f);
		Assert.True(Transitions.Curve.Parse("cubic-bezier(0, 0, 1, 1)").At(1) > 0.99f);
	}

	[Fact]
	public void A_property_takes_its_own_item_of_the_transition_lists()
	{
		var s = new Style();
		s[Prop.TransitionProperty] = "color, border-color";
		s[Prop.TransitionDuration] = "100ms, 0.5s";
		s[Prop.TransitionDelay] = "20ms";
		Assert.Equal((100f, 20f), (Transitions.TimingOf(s, Prop.Color)!.Value.Duration, Transitions.TimingOf(s, Prop.Color)!.Value.Delay));
		Assert.Equal(500, Transitions.TimingOf(s, Prop.BorderLeftColor)!.Value.Duration);
		Assert.Null(Transitions.TimingOf(s, Prop.BackgroundColor));
	}
}
