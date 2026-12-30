using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// Tells a page's author which of its declarations the engine reads but does nothing with.
internal static class CssCheck
{
	private static readonly LengthContext Any = new(16, 16, 1000, 1000);

	/// Warns, once per page, about each declaration without an effect.
	public static void Report(string page, IEnumerable<Decl> decls, MarkupHooks hooks)
	{
		foreach (var d in decls)
			if (!Understood(d.Prop, d.Value, hooks))
				CssValue.WarnOnce($"{page}: `{Props.Name(d.Prop)}: {d.Value}` has no effect");
	}

	private static bool In(string v, string keywords) => v.Length > 0 && v.IndexOf(' ') < 0 && $" {keywords} ".Contains($" {v} ", StringComparison.Ordinal);

	internal static bool Understood(Prop p, string value, MarkupHooks hooks)
	{
		var v = value.Trim().ToLowerInvariant();
		// The initial value asks for nothing.
		if (In(v, "inherit initial unset") || v.Length == 0)
			return true;
		bool Len(string x) => CssValue.Length(x, Any, out _);
		bool Colour(string x) => CssValue.Color(x, UiColor.Black, out _);
		switch (p)
		{
			case Prop.Display: return In(v, "none flex inline-flex inline grid inline-grid block inline-block");
			case Prop.Position: return In(v, "static relative absolute fixed sticky");
			case Prop.Top or Prop.Right or Prop.Bottom or Prop.Left or Prop.Width or Prop.Height or Prop.MinWidth or Prop.MinHeight or Prop.FlexBasis
				or Prop.MarginTop or Prop.MarginRight or Prop.MarginBottom or Prop.MarginLeft or Prop.PaddingTop or Prop.PaddingRight or Prop.PaddingBottom or Prop.PaddingLeft:
				return Len(v);
			case Prop.RowGap or Prop.ColumnGap: return v == "normal" || Len(v);
			case Prop.MaxWidth or Prop.MaxHeight: return v == "none" || Len(v);
			case Prop.BorderTopWidth or Prop.BorderRightWidth or Prop.BorderBottomWidth or Prop.BorderLeftWidth: return CssValue.BorderWidth(v, Any, out _);
			// Every other style draws as a solid line.
			case Prop.BorderTopStyle or Prop.BorderRightStyle or Prop.BorderBottomStyle or Prop.BorderLeftStyle: return In(v, "none hidden solid");
			case Prop.BorderColor or Prop.BorderTopColor or Prop.BorderRightColor or Prop.BorderBottomColor or Prop.BorderLeftColor or Prop.BackgroundColor: return Colour(value);
			case Prop.Color: return Colour(value) || hooks.Color?.Invoke(value) != null;
			case Prop.BorderTopLeftRadius or Prop.BorderTopRightRadius or Prop.BorderBottomRightRadius or Prop.BorderBottomLeftRadius:
				return CssValue.Words(v) is { Count: 1 } r && CssValue.Px(r[0], Any, out _);
			case Prop.BackgroundImage: return v == "none" || CssValue.Url(value) != null || CssValue.IsGradient(v);
			case Prop.BackgroundRepeat: return In(v, "repeat repeat-x repeat-y no-repeat round space");
			case Prop.BackgroundSize: return CssValue.Words(v) is var size && (size.Count == 1 && In(v, "cover contain") || size.Count is 1 or 2 && size.TrueForAll(Len));
			case Prop.BackgroundPosition: return ImageFit.Position(v, Any) != null;
			case Prop.Opacity: return CssValue.SplitNumber(v, out _, out var unit) && unit is "" or "%";
			case Prop.ScrollbarWidth: return In(v, "auto thin none") || CssValue.Px(v, Any, out _);
			case Prop.ScrollbarColor: return v == "auto" || CssValue.Words(value) is { Count: 2 } bar && bar.TrueForAll(Colour);
			case Prop.FontSize: return CssValue.FontSize(v, 16, 16, default, out _);
			case Prop.FontWeight: return In(v, "normal bold bolder lighter") || int.TryParse(v, out _);
			case Prop.FontStyle: return In(v, "normal italic oblique");
			case Prop.LineHeight: return v == "normal" || CssValue.SplitNumber(v, out _, out var lu) && (lu is "" or "%" || Len(v));
			case Prop.LetterSpacing: return v == "normal" || CssValue.Px(v, Any, out _);
			case Prop.TextTransform: return In(v, "none uppercase lowercase capitalize");
			case Prop.TextAlign: return In(v, "left right center start end");
			case Prop.WhiteSpace: return In(v, "normal nowrap pre pre-wrap pre-line break-spaces");
			case Prop.Visibility: return In(v, "visible hidden collapse");
			case Prop.FlexDirection: return In(v, "row column row-reverse column-reverse");
			case Prop.FlexWrap: return In(v, "nowrap wrap wrap-reverse");
			case Prop.FlexGrow or Prop.FlexShrink: return CssValue.Float(v, out _);
			case Prop.JustifyContent: return In(v, "flex-start left normal start center flex-end right end stretch space-between space-around space-evenly");
			case Prop.AlignContent: return In(v, "normal flex-start start center flex-end end stretch space-between space-around space-evenly");
			case Prop.AlignItems or Prop.JustifyItems: return v == "first baseline" || In(v, "normal stretch flex-start self-start left start center flex-end self-end right end baseline");
			case Prop.AlignSelf or Prop.JustifySelf: return v == "first baseline" || In(v, "auto normal stretch flex-start self-start left start center flex-end self-end right end baseline");
			case Prop.Overflow or Prop.OverflowX or Prop.OverflowY: return In(v, "visible hidden clip scroll auto");
			case Prop.ZIndex: return v == "auto" || int.TryParse(v, out _);
			case Prop.BoxShadow:
				return v == "none" || CssValue.Words(value) is var sh && !sh.Contains(",") && sh.TrueForAll(x => CssValue.Px(x, Any, out _) || Colour(x));
			case Prop.BackdropFilter: return v == "none" || CssValue.Function(v, "blur") is { } blur && CssValue.Px(blur, Any, out _);
			case Prop.BoxSizing: return In(v, "border-box content-box");
			case Prop.AspectRatio: return v == "auto" || CssValue.Words(v).Exists(x => CssValue.Float(x, out _));
			case Prop.ScrollbarGutter: return In(v, "auto stable");
			case Prop.Float: return In(v, "none left right");
			case Prop.Clear: return In(v, "none left right both");
			case Prop.Direction: return In(v, "ltr rtl");
			case Prop.PointerEvents: return In(v, "auto none");
			case Prop.TextOverflow: return In(v, "clip ellipsis");
			// The ones left warn where they are read, or take anything.
			default: return true;
		}
	}
}
