using System.Globalization;
using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// A computed style in the UI's own terms: the `Node`, the grid, the paint.
internal static class StyleMap
{
	private static readonly Prop[] Margin = { Prop.MarginLeft, Prop.MarginRight, Prop.MarginTop, Prop.MarginBottom };
	private static readonly Prop[] Padding = { Prop.PaddingLeft, Prop.PaddingRight, Prop.PaddingTop, Prop.PaddingBottom };

	private static AlignItems? Items(string v) => v switch
	{
		"stretch" => AlignItems.Stretch,
		"flex-start" or "self-start" or "left" => AlignItems.Start,
		"start" => AlignItems.LogicalStart,
		"center" => AlignItems.Center,
		"flex-end" or "self-end" or "right" => AlignItems.End,
		"end" => AlignItems.LogicalEnd,
		"baseline" or "first baseline" => AlignItems.Baseline,
		_ => null,
	};

	private static AlignSelf Self(string v) => Items(v) switch
	{
		AlignItems.Stretch => AlignSelf.Stretch,
		AlignItems.Start => AlignSelf.Start,
		AlignItems.LogicalStart => AlignSelf.LogicalStart,
		AlignItems.Center => AlignSelf.Center,
		AlignItems.End => AlignSelf.End,
		AlignItems.LogicalEnd => AlignSelf.LogicalEnd,
		AlignItems.Baseline => AlignSelf.Baseline,
		_ => AlignSelf.Auto,
	};

	/// The `Node` of a style. `inline`: the element holds inline content (text or inline children), laid out as
	/// a wrapping row since there is no inline formatting context.
	public static Node Node(Style s, in LengthContext ctx, bool inline)
	{
		var c = ctx;
		// CSS initials that differ from Node's.
		var n = UI.Node.Default with { AlignItems = AlignItems.Stretch, FlexShrink = 1, BoxSizing = BoxSizing.ContentBox };
		var display = s.Keyword(Prop.Display);
		var floated = s.Floated;
		if (floated && display is ("" or "inline"))
			display = "block";
		n.Display = display switch
		{
			"none" => Display.None,
			"flex" or "inline-flex" or "" or "inline" => Display.Flex,
			"grid" or "inline-grid" => Display.Grid,
			_ => Display.Block,
		};
		if (inline && n.Display == Display.Block || display is "" or "inline")
		{
			n.Display = Display.Flex;
			n.FlexWrap = FlexWrap.Wrap;
			n.AlignItems = AlignItems.Start;
			n.JustifyContent = s.Keyword(Prop.TextAlign) switch
			{
				"center" => JustifyContent.Center,
				"right" or "end" => JustifyContent.End,
				_ => JustifyContent.Start,
			};
		}
		switch (s.Keyword(Prop.Position))
		{
			case "absolute" or "fixed": n.PositionType = PositionType.Absolute; break;
			// Only when asked for: a plain element's `left` & co. do nothing, as in CSS.
			case "relative": n.RelativeInsets = true; break;
			case "sticky": n.Sticky = true; break;
		}
		if (floated)
			n.Float = s.Keyword(Prop.Float) == "left" ? Float.Left : Float.Right;
		n.Clear = s.Keyword(Prop.Clear) switch { "left" => Clear.Left, "right" => Clear.Right, "both" => Clear.Both, _ => Clear.None };
		if (s.Keyword(Prop.Direction) == "rtl")
			n.Direction = UiDirection.Rtl;

		Val Len(Prop p) => CssValue.Length(s[p], c, out var v) ? v : Val.Auto;
		n.Left = Len(Prop.Left);
		n.Top = Len(Prop.Top);
		n.Right = Len(Prop.Right);
		n.Bottom = Len(Prop.Bottom);
		n.Width = Len(Prop.Width);
		n.Height = Len(Prop.Height);
		n.MinWidth = Len(Prop.MinWidth);
		n.MinHeight = Len(Prop.MinHeight);
		// `none` doesn't parse: no max.
		n.MaxWidth = Len(Prop.MaxWidth);
		n.MaxHeight = Len(Prop.MaxHeight);
		// A CSS auto margin takes the free space: `Grow` here.
		Val Side(Prop p) => !CssValue.Length(s[p], c, out var v) ? Val.Px(0) : v.IsAuto ? Val.Grow : v;
		n.Margin = new UiRect(Side(Margin[0]), Side(Margin[1]), Side(Margin[2]), Side(Margin[3]));
		n.Padding = new UiRect(Side(Padding[0]), Side(Padding[1]), Side(Padding[2]), Side(Padding[3]));
		Val Border(Prop style, Prop width)
			=> s.Keyword(style) is "" or "none" or "hidden" ? Val.Px(0) : Val.Px(CssValue.BorderWidth(s[width], c, out var w) ? w : 3);
		n.Border = new UiRect(Border(Prop.BorderLeftStyle, Prop.BorderLeftWidth), Border(Prop.BorderRightStyle, Prop.BorderRightWidth),
			Border(Prop.BorderTopStyle, Prop.BorderTopWidth), Border(Prop.BorderBottomStyle, Prop.BorderBottomWidth));

		n.FlexDirection = s.Keyword(Prop.FlexDirection) switch
		{
			"column" => FlexDirection.Column,
			"row-reverse" => FlexDirection.RowReverse,
			"column-reverse" => FlexDirection.ColumnReverse,
			_ => FlexDirection.Row,
		};
		n.FlexWrap = s.Keyword(Prop.FlexWrap) switch
		{
			"wrap" => FlexWrap.Wrap,
			"wrap-reverse" => FlexWrap.WrapReverse,
			"nowrap" => FlexWrap.NoWrap,
			_ => n.FlexWrap,
		};
		n.JustifyContent = s.Keyword(Prop.JustifyContent) switch
		{
			"flex-start" or "left" or "normal" => JustifyContent.Start,
			"start" => JustifyContent.LogicalStart,
			"center" => JustifyContent.Center,
			"flex-end" or "right" => JustifyContent.End,
			"end" => JustifyContent.LogicalEnd,
			"stretch" => JustifyContent.Stretch,
			"space-between" => JustifyContent.SpaceBetween,
			"space-around" => JustifyContent.SpaceAround,
			"space-evenly" => JustifyContent.SpaceEvenly,
			_ => n.JustifyContent,
		};
		var items = s.Keyword(Prop.AlignItems);
		n.AlignItems = items == "normal" ? AlignItems.Stretch : Items(items) ?? n.AlignItems;
		n.AlignSelf = Self(s.Keyword(Prop.AlignSelf));
		n.JustifyItems = Items(s.Keyword(Prop.JustifyItems));
		n.JustifySelf = Self(s.Keyword(Prop.JustifySelf));
		n.AlignContent = s.Keyword(Prop.AlignContent) switch
		{
			"flex-start" => AlignContent.Start,
			"start" => AlignContent.LogicalStart,
			"center" => AlignContent.Center,
			"flex-end" => AlignContent.End,
			"end" => AlignContent.LogicalEnd,
			"stretch" => AlignContent.Stretch,
			"space-between" => AlignContent.SpaceBetween,
			"space-around" => AlignContent.SpaceAround,
			"space-evenly" => AlignContent.SpaceEvenly,
			_ => null,
		};
		if (CssValue.Float(s[Prop.FlexGrow], out var grow)) n.FlexGrow = grow;
		if (CssValue.Float(s[Prop.FlexShrink], out var shrink)) n.FlexShrink = shrink;
		n.FlexBasis = Len(Prop.FlexBasis);
		Val? row = CssValue.Length(s[Prop.RowGap], c, out var rg) ? rg : null, col = CssValue.Length(s[Prop.ColumnGap], c, out var cg) ? cg : null;
		var column = n.FlexDirection is FlexDirection.Column or FlexDirection.ColumnReverse && n.Display == Display.Flex;
		// `Gap` carries the main axis's, for what reads one value; the two below are what lays out.
		n.Gap = (column ? row : col ?? row) ?? Val.Px(0);
		if (row != null || col != null)
			(n.RowGap, n.ColumnGap) = (row ?? Val.Px(0), col ?? Val.Px(0));
		Overflow? Axis(Prop p) => s.Keyword(p) switch
		{
			"hidden" or "clip" => Overflow.Clip,
			"scroll" or "auto" => Overflow.Scroll,
			"visible" => Overflow.Visible,
			_ => null,
		};
		n.Overflow = Axis(Prop.Overflow) ?? Overflow.Visible;
		(n.OverflowX, n.OverflowY) = (Axis(Prop.OverflowX), Axis(Prop.OverflowY));
		var bar = s.Keyword(Prop.ScrollbarWidth);
		if (s.Keyword(Prop.ScrollbarGutter).StartsWith("stable") && bar != "none" && (n.ScrollsX || n.ScrollsY))
			n.ScrollbarWidth = ScrollbarGeometry.ResolveWidth(CssValue.Px(bar, c, out var bw) ? bw : 0, BarStyle(s));
		n.BorderInLayout = s.Keyword(Prop.BorderLayout) == "true";
		if (s.Keyword(Prop.BoxSizing) == "border-box")
			n.BoxSizing = BoxSizing.BorderBox;
		if (s[Prop.AspectRatio] is { } ratio)
		{
			var w = new List<float>();
			foreach (var x in CssValue.Words(ratio))
				if (CssValue.Float(x, out var f))
					w.Add(f);
			n.AspectRatio = w.Count == 1 ? w[0] : w.Count == 2 && w[1] > 0 ? w[0] / w[1] : 0;
		}
		return n;
	}

	/// A `scrollbar-color` asks for the flat bar instead of the skinned one.
	public static UiScrollbarStyle BarStyle(Style s)
		=> s[Prop.ScrollbarColor] is { } c && !CssValue.Is(c.Trim(), "auto") ? UiScrollbarStyle.Flat : UiScrollbarStyle.Skinned;

	/// `scrollbar-color: thumb track`.
	public static UiScrollbarColors? BarColors(Style s, UiColor current)
		=> s[Prop.ScrollbarColor] is { } v && CssValue.Words(v) is { Count: 2 } w && CssValue.Color(w[0], current, out var thumb) && CssValue.Color(w[1], current, out var track)
			? new UiScrollbarColors { Thumb = thumb, Track = track }
			: null;

	/// `border-*-radius` (px only).
	public static BorderRadius Radius(Style s, in LengthContext ctx)
	{
		var c = ctx;
		float R(Prop p) => s[p] is { } v && CssValue.Words(v) is { Count: > 0 } w && CssValue.Px(w[0], c, out var r) ? r : 0;
		return new BorderRadius
		{
			TopLeft = R(Prop.BorderTopLeftRadius), TopRight = R(Prop.BorderTopRightRadius),
			BottomLeft = R(Prop.BorderBottomLeftRadius), BottomRight = R(Prop.BorderBottomRightRadius),
		};
	}

	/// The first shadow of `box-shadow` (inset ones are skipped).
	public static BoxShadow? Shadow(Style s, in LengthContext c, UiColor current)
	{
		if (s[Prop.BoxShadow] is not { } v)
			return null;
		var l = new List<float>();
		var color = UiColor.Black;
		foreach (var w in CssValue.Words(v))
		{
			if (w == ",")
				break;
			if (CssValue.Is(w, "inset") || CssValue.Is(w, "none"))
				return null;
			if (CssValue.Px(w, c, out var px)) l.Add(px);
			else if (!CssValue.Color(w, current, out color)) return null;
		}
		float L(int i) => i < l.Count ? l[i] : 0;
		return l.Count < 2 ? null : new BoxShadow { Color = color, OffsetX = L(0), OffsetY = L(1), BlurRadius = L(2), SpreadRadius = L(3) };
	}

	/// `backdrop-filter: blur(...)`, the only filter.
	public static BackdropBlur? Backdrop(Style s, in LengthContext c)
		=> s[Prop.BackdropFilter] is { } v && CssValue.Function(v.Trim(), "blur") is { } r && CssValue.Px(r, c, out var px) && px > 0 ? new BackdropBlur { Radius = px } : null;

	public static TextWrapKind Wrap(Style s) => s.Keyword(Prop.WhiteSpace) switch
	{
		"nowrap" => TextWrapKind.None,
		"pre" => TextWrapKind.Newlines,
		_ => TextWrapKind.Words,
	};

	/// `line-height` and `letter-spacing`, null when both are the font's.
	public static TextSpacing? Spacing(Style s)
	{
		float Px(Prop p, float unit) => CssValue.SplitNumber(s[p], out var n, out var of) ? of == "px" ? n : n * unit : 0;
		var spacing = new TextSpacing { LineHeight = MathF.Max(0, Px(Prop.LineHeight, s.FontSize)), Letters = Px(Prop.LetterSpacing, 0) };
		return spacing is { LineHeight: 0, Letters: 0 } ? null : spacing;
	}

	/// `text-transform`.
	public static string Transform(string text, Style s)
	{
		switch (s.Keyword(Prop.TextTransform))
		{
			case "uppercase": return text.ToUpperInvariant();
			case "lowercase": return text.ToLowerInvariant();
			case "capitalize":
				var c = text.ToCharArray();
				for (var i = 0; i < c.Length; i++)
					if (i == 0 || char.IsWhiteSpace(c[i - 1]))
						c[i] = char.ToUpperInvariant(c[i]);
				return new string(c);
			default: return text;
		}
	}

	/// CSS white space processing of a text run.
	public static string Collapse(string text, string whiteSpace)
	{
		if (whiteSpace is "pre" or "pre-wrap" or "break-spaces")
			return text;
		if (whiteSpace == "pre-line")
			return string.Join('\n', text.Split('\n').Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
		var sb = new System.Text.StringBuilder(text.Length);
		var space = false;
		foreach (var ch in text)
		{
			if (ch is ' ' or '\t' or '\n' or '\r' or '\f')
			{
				space = true;
				continue;
			}
			if (space) sb.Append(' ');
			space = false;
			sb.Append(ch);
		}
		if (space) sb.Append(' ');
		return sb.Length == text.Length ? text : sb.ToString();
	}

	/// The text of a `content` value, null when it makes no box.
	public static string? Content(string? v, DomNode el)
	{
		if (v == null || v.Trim().ToLowerInvariant() is "none" or "normal")
			return null;
		var text = "";
		foreach (var w in CssValue.Words(v))
		{
			if (w[0] is '"' or '\'') text += CssValue.Unquote(w);
			else if (CssValue.Function(w, "attr") is { } name) text += el.Attr(name.Trim()) ?? "";
			else CssValue.WarnOnce($"unsupported content `{w}` (only strings and attr())");
		}
		return text;
	}

	// ── gradients ───────────────────────────────────────────────────────────

	/// The gradients of `background-image`, the first on top, faded by `opacity`.
	public static Gradient[]? Gradients(Style s, UiColor current, float opacity)
	{
		if (s[Prop.BackgroundImage] is not { } v || !CssValue.IsGradient(v))
			return null;
		var all = new List<Gradient>();
		foreach (var w in CssValue.Words(v))
			if (w != "," && Gradient(w, current, opacity) is { } g)
				all.Add(g);
		return all.Count == 0 ? null : all.ToArray();
	}

	// shortcut: no repeating gradients, sized radials (`closest-side`, lengths) or stops in px, add them if a page needs them.
	private static Gradient? Gradient(string w, UiColor current, float opacity)
	{
		var radial = w.StartsWith("radial-gradient(", StringComparison.OrdinalIgnoreCase);
		var conic = w.StartsWith("conic-gradient(", StringComparison.OrdinalIgnoreCase);
		if (!radial && !conic && !w.StartsWith("linear-gradient(", StringComparison.OrdinalIgnoreCase))
		{
			CssValue.WarnOnce($"unsupported gradient `{w}`");
			return null;
		}
		var args = CssValue.Split(CssValue.Words(w[(w.IndexOf('(') + 1)..^1]));
		var g = new Gradient { Radial = radial, Conic = conic, Degrees = conic ? 0 : 180, Center = new Vector2(0.5f, 0.5f) };
		if (!args[0].Exists(x => CssValue.Color(x, current, out _)))
		{
			if (radial || conic) RadialShape(args[0], g);
			else if (Direction(args[0]) is { } d) g.Degrees = d;
			else return null;
			if (conic && args[0].Count > 1 && CssValue.Is(args[0][0], "from"))
			{
				if (Direction([args[0][1]]) is not { } start)
					return null;
				g.Degrees = start;
			}
			args.RemoveAt(0);
		}
		g.Stops = Stops(args, current, opacity, conic);
		if (g.Stops.Length >= 2)
			return g;
		CssValue.WarnOnce($"a gradient needs two colors: `{w}`");
		return null;
	}

	// shortcut: `to top right` is 45deg, not CSS's angle through the box's corners, which needs the box; pass the corner along if a non-square box shows it.
	private static float? Direction(List<string> words)
	{
		if (words.Count == 0)
			return null;
		if (!CssValue.Is(words[0], "to"))
		{
			if (!CssValue.SplitNumber(words[0], out var n, out var unit))
				return null;
			return unit switch { "deg" or "" => n, "rad" => n * 180 / MathF.PI, "turn" => n * 360, "grad" => n * 0.9f, _ => null };
		}
		float x = 0, y = 0;
		for (var i = 1; i < words.Count; i++)
			switch (words[i].ToLowerInvariant())
			{
				case "top": y = 1; break;
				case "bottom": y = -1; break;
				case "left": x = -1; break;
				case "right": x = 1; break;
				default: return null;
			}
		return MathF.Atan2(x, y) * 180 / MathF.PI;
	}

	private static void RadialShape(List<string> words, Gradient g)
	{
		g.Circle = words.Exists(w => CssValue.Is(w, "circle"));
		static float? Place(string w) => w.ToLowerInvariant() switch
		{
			"left" or "top" => 0,
			"center" => 0.5f,
			"right" or "bottom" => 1,
			_ => CssValue.SplitNumber(w, out var n, out var unit) && unit == "%" ? n / 100 : null,
		};
		static bool Vertical(string w) => w.ToLowerInvariant() is "top" or "bottom";
		static bool Horizontal(string w) => w.ToLowerInvariant() is "left" or "right";
		var at = words.FindIndex(w => CssValue.Is(w, "at"));
		if (at < 0)
			return;
		var p = words.GetRange(at + 1, words.Count - at - 1);
		var (x, y) = (g.Center.X, g.Center.Y);
		if (p.Count == 2)
		{
			var (a, b) = Vertical(p[0]) || Horizontal(p[1]) ? (p[1], p[0]) : (p[0], p[1]);
			(x, y) = (Place(a) ?? x, Place(b) ?? y);
		}
		else if (p.Count == 1)
		{
			if (Vertical(p[0])) y = Place(p[0]) ?? y;
			else x = Place(p[0]) ?? x;
		}
		g.Center = new Vector2(x, y);
	}

	/// The stops, with the positions CSS leaves out filled in.
	private static (float, UiColor)[] Stops(List<List<string>> args, UiColor current, float opacity, bool angles)
	{
		var stops = new List<(float? At, UiColor Color)>();
		foreach (var arg in args)
		{
			UiColor color = default;
			if (!arg.Exists(w => CssValue.Color(w, current, out color)))
				continue;
			var n = stops.Count;
			foreach (var w in arg)
				if (stops.Count < n + 2 && CssValue.SplitNumber(w, out var v, out var unit))
				{
					if (unit == "%")
						stops.Add((v / 100, color));
					else if (angles && unit != "" && Direction([w]) is { } degrees)
						stops.Add((degrees / 360, color));
				}
			if (stops.Count == n)
				stops.Add((null, color));
		}
		if (stops.Count < 2)
			return [];
		stops[0] = (stops[0].At ?? 0, stops[0].Color);
		stops[^1] = (stops[^1].At ?? 1, stops[^1].Color);
		for (var i = 1; i < stops.Count; i++)
		{
			if (stops[i].At != null)
				continue;
			var end = stops.FindIndex(i, s => s.At != null);
			float from = stops[i - 1].At!.Value, to = stops[end].At!.Value;
			for (var k = i; k < end; k++)
				stops[k] = (from + (to - from) * (k - i + 1) / (end - i + 1), stops[k].Color);
			i = end;
		}
		var all = new (float, UiColor)[stops.Count];
		var last = 0f;
		for (var i = 0; i < all.Length; i++)
		{
			var (at, c) = stops[i];
			last = MathF.Max(last, at!.Value);
			// `transparent` is black only by name: it takes a neighbour's colour, so a cell blending towards it stays that colour.
			var hue = c;
			if (c.A <= 0)
			{
				var j = stops.FindIndex(i, s => s.Color.A > 0);
				if (j < 0) j = stops.FindLastIndex(i, s => s.Color.A > 0);
				if (j >= 0) hue = stops[j].Color;
			}
			all[i] = (last, hue with { A = c.A * opacity });
		}
		return all;
	}

	// ── grid ────────────────────────────────────────────────────────────────

	private static bool Breadth(string w, in LengthContext c, out GridBreadth b)
	{
		b = default;
		switch (w.ToLowerInvariant())
		{
			case "auto": return true;
			case "min-content": b = new(GridBreadthKind.MinContent); return true;
			case "max-content": b = new(GridBreadthKind.MaxContent); return true;
		}
		if (w.EndsWith("fr", StringComparison.OrdinalIgnoreCase) && CssValue.Float(w.AsSpan(0, w.Length - 2), out var fr))
		{
			b = new(GridBreadthKind.Fr, fr);
			return true;
		}
		if (!CssValue.Length(w, c, out var v) || v.IsAuto)
			return false;
		b = new(v.Type == ValType.Percent ? GridBreadthKind.Percent : GridBreadthKind.Px, v.Value);
		return true;
	}

	private static GridTrack? Track(string w, in LengthContext c)
	{
		if (CssValue.Function(w, "minmax") is { } mm)
		{
			var i = mm.IndexOf(',');
			return i >= 0 && Breadth(mm[..i].Trim(), c, out var min) && Breadth(mm[(i + 1)..].Trim(), c, out var max) ? GridTrack.MinMax(min, max) : null;
		}
		if (CssValue.Function(w, "fit-content") is { } fit)
			return CssValue.Length(fit.Trim(), c, out var v) && !v.IsAuto ? GridTrack.FitContent(v) : null;
		return Breadth(w, c, out var b) ? GridTrack.Of(b) : null;
	}

	/// Tracks and the line names before / between / after them (none when nothing is named). A `repeat(n, ...)`
	/// is expanded, an auto one stays a repeat.
	private static (GridTrack[]? Tracks, string[][]? Names) Tracks(string? v, in LengthContext c)
	{
		if (v == null)
			return (null, null);
		var tracks = new List<GridTrack>();
		var names = new List<List<string>> { new() };
		Push(v, c, tracks, names);
		return (tracks.Count == 0 ? null : tracks.ToArray(), names.TrueForAll(n => n.Count == 0) ? null : names.Select(n => n.ToArray()).ToArray());
	}

	private static void Push(string v, in LengthContext c, List<GridTrack> tracks, List<List<string>> names)
	{
		foreach (var w in CssValue.Words(v))
		{
			if (w[0] == '[')
			{
				names[^1].AddRange(w.Trim('[', ']').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
				continue;
			}
			if (CssValue.Is(w, "none"))
				continue;
			if (CssValue.Function(w, "repeat") is { } rep)
			{
				// `Function` trims every closing parenthesis: the list's own come back.
				rep = w[(w.IndexOf('(') + 1)..^1];
				var i = rep.IndexOf(',');
				var count = (i < 0 ? rep : rep[..i]).Trim().ToLowerInvariant();
				var list = i < 0 ? "" : rep[(i + 1)..];
				if (count is "auto-fill" or "auto-fit")
				{
					var (inner, lines) = Tracks(list, c);
					tracks.Add(GridTrack.AutoRepeat(count == "auto-fit", inner ?? [], lines));
					names.Add(new());
				}
				else if (ushort.TryParse(count, out var n))
					for (var k = 0; k < n; k++)
						Push(list, c, tracks, names);
				else
					CssValue.WarnOnce($"unsupported grid repeat `{w}`");
				continue;
			}
			if (Track(w, c) is { } t)
			{
				tracks.Add(t);
				names.Add(new());
			}
			else
				CssValue.WarnOnce($"unsupported grid track `{w}`");
		}
	}

	/// `grid-template-areas`: each quoted row's cells, `.` for none. A name that isn't a rectangle is dropped, as
	/// a browser drops the whole property.
	private static GridArea[]? Areas(string? v)
	{
		if (v == null)
			return null;
		var areas = new List<(GridArea Area, int Cells)>();
		ushort r = 0;
		foreach (var row in CssValue.Words(v))
		{
			if (CssValue.Is(row, "none"))
				continue;
			r++;
			ushort col = 0;
			foreach (var cell in row.Trim('"', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
			{
				col++;
				if (cell.Trim('.').Length == 0)
					continue;
				var i = areas.FindIndex(a => a.Area.Name == cell);
				if (i < 0)
				{
					areas.Add((new GridArea(cell, r, (ushort)(r + 1), col, (ushort)(col + 1)), 1));
					continue;
				}
				var a = areas[i].Area;
				a = a with
				{
					RowEnd = Math.Max(a.RowEnd, (ushort)(r + 1)),
					ColumnStart = Math.Min(a.ColumnStart, col),
					ColumnEnd = Math.Max(a.ColumnEnd, (ushort)(col + 1)),
				};
				areas[i] = (a, areas[i].Cells + 1);
			}
		}
		areas.RemoveAll(x =>
		{
			var rect = (x.Area.RowEnd - x.Area.RowStart) * (x.Area.ColumnEnd - x.Area.ColumnStart) == x.Cells;
			if (!rect)
				CssValue.WarnOnce($"grid area `{x.Area.Name}` is not a rectangle");
			return !rect;
		});
		return areas.Count == 0 ? null : areas.Select(a => a.Area).ToArray();
	}

	private static readonly Prop[] TemplateProps =
		{ Prop.GridTemplateColumns, Prop.GridTemplateRows, Prop.GridAutoRows, Prop.GridAutoColumns, Prop.GridAutoFlow, Prop.GridTemplateAreas };
	private static readonly Prop[] PlacementProps = { Prop.GridColumn, Prop.GridColumnEnd, Prop.GridRow, Prop.GridRowEnd };

	/// Whether the two styles say the same of a grid container.
	public static bool SameTemplate(Style a, Style b) => a.FontSize == b.FontSize && Array.TrueForAll(TemplateProps, p => a[p] == b[p]);

	/// The `GridTemplate` of a style, null when it says nothing about the grid.
	public static GridTemplate? Template(Style s, in LengthContext c)
	{
		if (Array.TrueForAll(TemplateProps, p => s[p] == null))
			return null;
		static GridTrack[]? Plain((GridTrack[]? Tracks, string[][]?) t)
			=> t.Tracks is { } all && Array.FindAll(all, x => x.Kind is GridTrackKind.MinMax or GridTrackKind.FitContent) is { Length: > 0 } plain ? plain : null;
		var t = new GridTemplate();
		(t.Columns, t.ColumnNames) = Tracks(s[Prop.GridTemplateColumns], c);
		(t.Rows, t.RowNames) = Tracks(s[Prop.GridTemplateRows], c);
		t.AutoRows = Plain(Tracks(s[Prop.GridAutoRows], c));
		t.AutoColumns = Plain(Tracks(s[Prop.GridAutoColumns], c));
		var flow = s.Keyword(Prop.GridAutoFlow);
		t.AutoFlow = (flow.Contains("column"), flow.Contains("dense")) switch
		{
			(false, false) => GridAutoFlow.Row,
			(true, false) => GridAutoFlow.Column,
			(false, true) => GridAutoFlow.RowDense,
			_ => GridAutoFlow.ColumnDense,
		};
		t.Areas = Areas(s[Prop.GridTemplateAreas]);
		return t == default ? null : t;
	}

	/// One `grid-column` / `grid-row`: `a`, `a / b`, `span n`, `a / span n`, each line a number (negative from the
	/// end) or a name, a lone name meaning the area of that name.
	// shortcut: no `name 2` (nth line of a name) nor `span name`, add them if a page needs them.
	internal static (short Start, short End, ushort Span, string? NameStart, string? NameEnd) Line(string v)
	{
		static (short? Line, ushort? Span, string? Name) Side(string x)
		{
			var w = x.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
			if (w.Length == 0 || w.Length == 1 && CssValue.Is(w[0], "auto"))
				return default;
			if (w.Length == 1)
				return short.TryParse(w[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? (n, null, null) : (null, null, w[0]);
			if (w.Length == 2 && CssValue.Is(w[0], "span") && ushort.TryParse(w[1], out var span))
				return (null, span, null);
			CssValue.WarnOnce($"unsupported grid line `{x}`");
			return default;
		}
		var slash = v.IndexOf('/');
		var a = Side(slash < 0 ? v : v[..slash]);
		(short Start, short End, ushort Span, string? NameStart, string? NameEnd) o = (a.Line ?? 0, 0, a.Span ?? 1, a.Name, slash < 0 ? a.Name : null);
		if (slash < 0)
			return o;
		var b = Side(v[(slash + 1)..]);
		// Forward between positive lines: as a span, which is what `GridPlacement` first had.
		if (b.Line is { } e && o.Start > 0 && e > o.Start) o.Span = (ushort)(e - o.Start);
		else if (b.Line is { } end) o.End = end;
		else if (b.Span is { } n) o.Span = n;
		else if (b.Name is { } name) o.NameEnd = name;
		return o;
	}

	public static (GridPlacement?, GridPlacementNames?) Placement(Style s)
	{
		if (Array.TrueForAll(PlacementProps, p => s[p] == null))
			return (null, null);
		(short Start, short End, ushort Span, string? NameStart, string? NameEnd) Axis(Prop main, Prop end)
		{
			if (s[end] is { } e)
				return Line($"{(s[main] ?? "auto").Split('/')[0]} / {e}");
			return Line(s[main] ?? "auto");
		}
		var col = Axis(Prop.GridColumn, Prop.GridColumnEnd);
		var row = Axis(Prop.GridRow, Prop.GridRowEnd);
		var names = new GridPlacementNames { ColumnStart = col.NameStart, ColumnEnd = col.NameEnd, RowStart = row.NameStart, RowEnd = row.NameEnd };
		return (new GridPlacement
		{
			ColumnStart = col.Start, ColumnSpan = col.Span, RowStart = row.Start, RowSpan = row.Span, ColumnEnd = col.End, RowEnd = row.End,
		}, names == default ? null : names);
	}
}
