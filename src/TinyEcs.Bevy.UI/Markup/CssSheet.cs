using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>One longhand declaration.</summary>
public readonly record struct Decl(Prop Prop, string Value, bool Important);

/// <summary>A generated box of an element.</summary>
internal enum Pseudo : byte { None, Before, After }

/// <summary>An at-rule the host reads (`@font-face`, and what <see cref="CssSheet.HostAtRules"/> names):
/// its name (lower case), what follows the name and its raw declarations (names lower case).</summary>
public sealed class CssAtRule
{
	public string Name = "", Prelude = "";
	public readonly List<KeyValuePair<string, string>> Decls = new();

	/// <summary>A declaration's value (the last one wins).</summary>
	public string? Get(string name)
	{
		for (var i = Decls.Count - 1; i >= 0; i--)
			if (Decls[i].Key == name)
				return Decls[i].Value;
		return null;
	}
}

internal sealed class Rule
{
	public required List<Selector> Selectors;
	/// It styles this box of the elements its selectors match, not the elements.
	public Pseudo Pseudo;
	public required List<Decl> Decls;
	/// 0: the built-in sheet, 1: the shared one, 2: the page's.
	public byte Origin;
	/// Has an interaction pseudo-class.
	public bool Stateful;
	/// The compounds that carry `:hover` / `:active`, without them: the elements that need to be pick
	/// targets for the rule to ever match.
	public List<Compound> HoverTargets = new();
	/// The elements whose state the rule reads, as (the bits it reads, the compound without them): only a
	/// change of those bits on those elements can change what the rule matches, in their subtrees. Null when
	/// a rule reaches further (a sibling combinator, `:not`): its document restyles whole.
	public List<(ElementState Bits, Compound Target)>? StateTargets;

	/// The highest specificity among the selectors that match, or -1.
	public int Match(DomNode el, in MatchContext ctx)
	{
		var best = -1;
		foreach (var s in Selectors)
			if (s.Specificity > best && s.Matches(el, ctx))
				best = s.Specificity;
		return best;
	}
}

/// <summary>Style sheets and `style=""` declarations, shorthands expanded, `var()`s resolved.</summary>
internal static class CssSheet
{
	/// <summary>The at-rules kept for the host; any other is reported once and skipped.</summary>
	public static readonly HashSet<string> HostAtRules = new() { "font-face" };

	/// The rules of a sheet, appended to `rules` with `origin`; returns its host at-rules.
	public static List<CssAtRule> Parse(string css, byte origin, Dictionary<string, string> vars, List<Rule> rules)
	{
		var at = new List<CssAtRule>();
		foreach (var (prelude, body) in Blocks(css))
		{
			if (prelude.StartsWith('@'))
			{
				var end = 1;
				while (end < prelude.Length && (char.IsAsciiLetterOrDigit(prelude[end]) || prelude[end] == '-'))
					end++;
				var name = prelude[1..end].ToLowerInvariant();
				if (!HostAtRules.Contains(name))
				{
					CssValue.WarnOnce($"unsupported at-rule @{name}");
					continue;
				}
				var rule = new CssAtRule { Name = name, Prelude = prelude[end..].Trim() };
				foreach (var (n, v) in Declarations(body ?? ""))
					rule.Decls.Add(new(n.ToLowerInvariant(), v));
				at.Add(rule);
				continue;
			}
			if (body == null)
				continue;
			var groups = new List<(Pseudo Pseudo, List<Selector> List)>();
			var ok = true;
			foreach (var part in SplitTop(prelude, ','))
			{
				var (sel, pseudo) = SplitPseudo(part);
				if (Selector.Parse(sel) is not { } s)
				{
					CssValue.WarnOnce($"unsupported selector `{prelude}`");
					ok = false;
					break;
				}
				var g = groups.FindIndex(x => x.Pseudo == pseudo);
				if (g >= 0) groups[g].List.Add(s);
				else groups.Add((pseudo, new() { s }));
			}
			if (!ok)
				continue;
			var decls = ParseDecls(body, vars);
			foreach (var (pseudo, list) in groups)
			{
				var rule = new Rule { Selectors = list, Pseudo = pseudo, Decls = decls, Origin = origin };
				Selector.Targets(rule);
				rules.Add(rule);
			}
		}
		return at;
	}

	/// The declarations of a `style=""` attribute.
	public static List<Decl> ParseDecls(string css, Dictionary<string, string> vars)
	{
		var decls = new List<Decl>();
		foreach (var (name, raw) in Declarations(css))
		{
			if (name.StartsWith("--"))
				continue;
			var value = raw;
			var important = false;
			var bang = value.LastIndexOf('!');
			if (bang >= 0 && CssValue.Is(value[(bang + 1)..].Trim(), "important"))
			{
				important = true;
				value = value[..bang].Trim();
			}
			if (value.Contains("var("))
			{
				if (ResolveVars(value, vars, 32) is not { } resolved)
				{
					CssValue.WarnOnce($"undefined CSS variable in `{name}: {value}`");
					continue;
				}
				value = resolved;
			}
			Expand(name.ToLowerInvariant(), value, important, decls);
		}
		return decls;
	}

	/// The custom properties of a page's sheets: a rule can use one defined further down or in another sheet.
	// shortcut: one flat set per page (no per-element scoping), upgrade when a page overrides a variable on an element.
	public static Dictionary<string, string> PageVars(IEnumerable<string> sheets)
	{
		var vars = new Dictionary<string, string>();
		foreach (var css in sheets)
		{
			if (!css.Contains("--"))
				continue;
			foreach (var (prelude, body) in Blocks(css))
				if (body != null && !prelude.StartsWith('@'))
					foreach (var (name, value) in Declarations(body))
						if (name.StartsWith("--"))
							vars[name] = value;
		}
		return vars;
	}

	/// `value` with its `var(--name[, fallback])`s replaced; null if one is undefined or refers to itself.
	private static string? ResolveVars(string value, Dictionary<string, string> vars, int depth)
	{
		while (true)
		{
			var at = value.IndexOf("var(", StringComparison.Ordinal);
			if (at < 0)
				return value;
			if (depth-- <= 0)
				return null;
			var end = CssValue.Skip(value, at + 3);
			var body = value[(at + 4)..(value[end - 1] == ')' ? end - 1 : end)];
			var comma = body.IndexOf(',');
			var name = (comma < 0 ? body : body[..comma]).Trim();
			if (!vars.TryGetValue(name, out var replacement))
			{
				if (comma < 0)
					return null;
				replacement = body[(comma + 1)..].Trim();
			}
			value = value[..at] + replacement + value[end..];
		}
	}

	/// (what is before the block, its inside; null for a `;` at-rule).
	private static IEnumerable<(string, string?)> Blocks(string css)
	{
		css = CssValue.StripComments(css);
		for (var i = 0; i < css.Length;)
		{
			if (char.IsWhiteSpace(css[i]))
			{
				i++;
				continue;
			}
			if (string.CompareOrdinal(css, i, "<!--", 0, 4) == 0)
			{
				i += 4;
				continue;
			}
			if (string.CompareOrdinal(css, i, "-->", 0, 3) == 0)
			{
				i += 3;
				continue;
			}
			var start = i;
			var atRule = css[i] == '@';
			while (i < css.Length && css[i] != '{' && !(atRule && css[i] == ';'))
				i = CssValue.Skip(css, i);
			var prelude = css[start..i].Trim();
			if (i >= css.Length || css[i] == ';')
			{
				i++;
				if (atRule)
					yield return (prelude, null);
				continue;
			}
			var end = CssValue.Skip(css, i);
			yield return (prelude, css[(i + 1)..(css[end - 1] == '}' ? end - 1 : end)]);
			i = end;
		}
	}

	private static IEnumerable<(string Name, string Value)> Declarations(string body)
	{
		if (body.Contains("/*"))
			body = CssValue.StripComments(body);
		foreach (var d in SplitTop(body, ';'))
		{
			var colon = d.IndexOf(':');
			if (colon <= 0)
				continue;
			var name = d[..colon].Trim();
			if (name.Length > 0 && name.IndexOfAny(Bad) < 0)
				yield return (name, d[(colon + 1)..].Trim());
		}
	}

	private static readonly char[] Bad = { ' ', '\n', '\t', '{', '}', '(' };

	/// `s` split at its top-level `at`s.
	internal static List<string> SplitTop(string s, char at)
	{
		var parts = new List<string>();
		var start = 0;
		for (var i = 0; i < s.Length;)
		{
			if (s[i] == at)
			{
				parts.Add(s[start..i]);
				start = ++i;
				continue;
			}
			i = CssValue.Skip(s, i);
		}
		parts.Add(s[start..]);
		return parts;
	}

	/// A selector and the box it ends in: `.a:hover::after` is (`.a:hover`, After).
	private static (string, Pseudo) SplitPseudo(string selector)
	{
		var s = selector.Trim();
		foreach (var (suffix, pseudo) in new[] { ("::before", Pseudo.Before), ("::after", Pseudo.After), (":before", Pseudo.Before), (":after", Pseudo.After) })
			if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			{
				var b = s[..^suffix.Length].Trim();
				return (b.Length == 0 ? "*" : b, pseudo);
			}
		return (s, Pseudo.None);
	}

	/// A sheet in another folder than its page: its relative `background-image` urls resolve against that
	/// folder (`rel`, relative to the page).
	public static void RebaseUrls(List<Rule> rules, int from, string rel)
	{
		for (var r = from; r < rules.Count; r++)
		{
			var decls = rules[r].Decls;
			// A rule split by its boxes shares one list.
			if (r > from && ReferenceEquals(decls, rules[r - 1].Decls))
				continue;
			for (var i = 0; i < decls.Count; i++)
				if (decls[i].Prop == Prop.BackgroundImage && CssValue.Url(decls[i].Value) is { } u && !u.Contains(':'))
					decls[i] = decls[i] with { Value = $"url(\"{rel}/{u}\")" };
		}
	}

	private static readonly Prop[][] Sides =
	{
		new[] { Prop.MarginTop, Prop.MarginRight, Prop.MarginBottom, Prop.MarginLeft },
		new[] { Prop.PaddingTop, Prop.PaddingRight, Prop.PaddingBottom, Prop.PaddingLeft },
		new[] { Prop.Top, Prop.Right, Prop.Bottom, Prop.Left },
		new[] { Prop.BorderTopWidth, Prop.BorderRightWidth, Prop.BorderBottomWidth, Prop.BorderLeftWidth },
		new[] { Prop.BorderTopStyle, Prop.BorderRightStyle, Prop.BorderBottomStyle, Prop.BorderLeftStyle },
		new[] { Prop.BorderTopColor, Prop.BorderRightColor, Prop.BorderBottomColor, Prop.BorderLeftColor },
		// Corners: top-left, top-right, bottom-right, bottom-left.
		new[] { Prop.BorderTopLeftRadius, Prop.BorderTopRightRadius, Prop.BorderBottomRightRadius, Prop.BorderBottomLeftRadius },
	};

	private static readonly Prop[] FontProps = { Prop.FontSize, Prop.FontFamily, Prop.FontWeight, Prop.FontStyle, Prop.LineHeight };

	private static bool IsBorderStyle(string v)
		=> v.ToLowerInvariant() is "none" or "hidden" or "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset";

	/// Adds the longhands of `name: value`.
	internal static void Expand(string name, string value, bool important, List<Decl> to)
	{
		void Add(Prop p, string v) => to.Add(new(p, v, important));
		var w = CssValue.Words(value);
		var global = w.Count == 1 && w[0].ToLowerInvariant() is "inherit" or "initial" or "unset";

		// A box shorthand: 1-4 values, top / right / bottom / left.
		void Box(Prop[] sides, List<string> v)
		{
			if (global)
				v = new() { value };
			if (v.Count is 0 or > 4)
				return;
			Add(sides[0], v[0]);
			Add(sides[1], v.Count > 1 ? v[1] : v[0]);
			Add(sides[2], v.Count > 2 ? v[2] : v[0]);
			Add(sides[3], v.Count > 3 ? v[3] : v.Count > 1 ? v[1] : v[0]);
		}

		switch (name)
		{
			case "margin": Box(Sides[0], w); return;
			case "padding": Box(Sides[1], w); return;
			case "inset": Box(Sides[2], w); return;
			case "border-width": Box(Sides[3], w); return;
			case "border-style": Box(Sides[4], w); return;
			case "border-color":
				Add(Prop.BorderColor, w.Count > 0 ? w[0] : value);
				Box(Sides[5], w);
				return;
			case "border-radius":
				var slash = w.IndexOf("/");
				Box(Sides[6], slash < 0 ? w : w[..slash]);
				return;
			case "border" or "border-top" or "border-right" or "border-bottom" or "border-left":
			{
				string width = "medium", style = "none", color = "currentcolor";
				if (global)
					width = style = color = value;
				else
					foreach (var word in w)
					{
						if (IsBorderStyle(word)) style = word;
						else if (CssValue.Color(word, UiColor.Black, out _)) color = word;
						else width = word;
					}
				for (var i = 0; i < 4; i++)
				{
					if (name != "border" && name != (i switch { 0 => "border-top", 1 => "border-right", 2 => "border-bottom", _ => "border-left" }))
						continue;
					Add(Sides[3][i], width);
					Add(Sides[4][i], style);
					Add(Sides[5][i], color);
				}
				if (name == "border")
					Add(Prop.BorderColor, color);
				return;
			}
			case "flex":
			{
				string grow, shrink, basis;
				if (global && !CssValue.Is(w[0], "initial"))
					grow = shrink = basis = value;
				else
					switch (value.Trim().ToLowerInvariant())
					{
						case "none": (grow, shrink, basis) = ("0", "0", "auto"); break;
						case "auto": (grow, shrink, basis) = ("1", "1", "auto"); break;
						case "initial": (grow, shrink, basis) = ("0", "1", "auto"); break;
						default:
							var nums = new List<string>();
							basis = "0%";
							foreach (var word in w)
								if (nums.Count < 2 && CssValue.Float(word, out _)) nums.Add(word);
								else basis = word;
							grow = nums.Count > 0 ? nums[0] : "1";
							shrink = nums.Count > 1 ? nums[1] : "1";
							break;
					}
				Add(Prop.FlexGrow, grow);
				Add(Prop.FlexShrink, shrink);
				Add(Prop.FlexBasis, basis);
				return;
			}
			case "font":
			{
				if (global)
				{
					foreach (var p in FontProps)
						Add(p, value);
					return;
				}
				// [style || weight] size[/line-height] family; what it leaves out goes back to its initial value.
				string weight = "normal", style = "normal", line = "normal";
				var i = 0;
				for (; i < w.Count && !(CssValue.FontSize(w[i], 16, 16, default, out _) && !CssValue.Float(w[i], out _)); i++)
					if (w[i].ToLowerInvariant() is "italic" or "oblique") style = w[i];
					else if (w[i].ToLowerInvariant() is "bold" or "bolder" or "lighter" || CssValue.Float(w[i], out _)) weight = w[i];
				var family = i + 1;
				if (family < w.Count - 1 && w[family] == "/")
					(line, family) = (w[family + 1], family + 2);
				if (family >= w.Count)
				{
					CssValue.WarnOnce($"unsupported font `{value}` (a size and a family at least)");
					return;
				}
				Add(Prop.FontStyle, style);
				Add(Prop.FontWeight, weight);
				Add(Prop.FontSize, w[i]);
				Add(Prop.LineHeight, line);
				Add(Prop.FontFamily, string.Join(' ', w.Skip(family)));
				return;
			}
			case "flex-flow":
				foreach (var word in w)
					Add(word.Contains("wrap", StringComparison.OrdinalIgnoreCase) ? Prop.FlexWrap : Prop.FlexDirection, word);
				return;
			case "gap" or "grid-gap":
				Add(Prop.RowGap, w.Count > 0 ? w[0] : value);
				Add(Prop.ColumnGap, w.Count > 1 ? w[1] : w.Count > 0 ? w[0] : value);
				return;
			case "background":
			{
				if (global)
				{
					Add(Prop.BackgroundColor, value);
					Add(Prop.BackgroundImage, value);
					return;
				}
				var color = w.Find(x => CssValue.Color(x, UiColor.Black, out _));
				// An image is one url (what `background-image` takes), else the gradients.
				var url = w.Find(x => CssValue.Url(x) != null);
				var layers = url != null ? new List<string> { url } : w.FindAll(CssValue.IsGradient);
				if (color == null && layers.Count == 0 && !CssValue.Is(value.Trim(), "none"))
				{
					CssValue.WarnOnce($"unsupported background `{value}` (only a color, an image and gradients)");
					return;
				}
				// As in CSS the shorthand sets both: a plain colour replaces a gradient.
				Add(Prop.BackgroundColor, color ?? "transparent");
				Add(Prop.BackgroundImage, layers.Count == 0 ? "none" : string.Join(", ", layers));
				// shortcut: of the rest only the repeat is read (no position, no size), spell those with their longhands.
				if (w.Find(x => x.ToLowerInvariant() is "repeat" or "repeat-x" or "repeat-y" or "no-repeat" or "round" or "space") is { } repeat)
					Add(Prop.BackgroundRepeat, repeat);
				return;
			}
			case "transition":
			{
				if (global)
				{
					for (var p = Prop.TransitionProperty; p <= Prop.TransitionDelay; p++)
						Add(p, value);
					return;
				}
				List<string> props = new(), durations = new(), curves = new(), delays = new();
				foreach (var item in CssValue.Split(w))
				{
					static bool Curve(string x) => x.Contains('(') || x.ToLowerInvariant() is "linear" or "ease" or "ease-in" or "ease-out" or "ease-in-out";
					var times = item.FindAll(x => CssValue.TimeMs(x, out _));
					props.Add(item.Find(x => !CssValue.TimeMs(x, out _) && !Curve(x)) ?? "all");
					durations.Add(times.Count > 0 ? times[0] : "0s");
					delays.Add(times.Count > 1 ? times[1] : "0s");
					curves.Add(item.Find(Curve) ?? "ease");
				}
				Add(Prop.TransitionProperty, string.Join(", ", props));
				Add(Prop.TransitionDuration, string.Join(", ", durations));
				Add(Prop.TransitionTimingFunction, string.Join(", ", curves));
				Add(Prop.TransitionDelay, string.Join(", ", delays));
				return;
			}
			// One value keeps `overflow`'s own meaning (Scroll: a vertical list); two are the axes.
			case "overflow":
				Add(Prop.Overflow, w.Count == 2 ? "initial" : value);
				Add(Prop.OverflowX, w.Count == 2 ? w[0] : "initial");
				Add(Prop.OverflowY, w.Count == 2 ? w[1] : "initial");
				return;
			case "grid-column-start": Add(Prop.GridColumn, value); return;
			case "grid-row-start": Add(Prop.GridRow, value); return;
			case "grid-column":
				Add(Prop.GridColumn, value);
				Add(Prop.GridColumnEnd, "initial");
				return;
			case "grid-row":
				Add(Prop.GridRow, value);
				Add(Prop.GridRowEnd, "initial");
				return;
			case "grid-area":
			{
				var parts = CssValue.Split(w, "/").ConvertAll(p => string.Join(" ", p));
				string Part(int i) => i < parts.Count ? parts[i] : "auto";
				static string Line(string a, string b) => b == "auto" ? a : $"{a} / {b}";
				Add(Prop.GridRow, parts.Count == 1 ? Part(0) : Line(Part(0), Part(2)));
				Add(Prop.GridRowEnd, "initial");
				Add(Prop.GridColumn, parts.Count == 1 ? Part(0) : Line(Part(1), Part(3)));
				Add(Prop.GridColumnEnd, "initial");
				return;
			}
			case "place-items": Pair(Prop.AlignItems, Prop.JustifyItems); return;
			case "place-content": Pair(Prop.AlignContent, Prop.JustifyContent); return;
			case "place-self": Pair(Prop.AlignSelf, Prop.JustifySelf); return;
			case "grid-template" or "grid":
			{
				if (global)
				{
					Add(Prop.GridTemplateRows, value);
					Add(Prop.GridTemplateColumns, value);
					Add(Prop.GridTemplateAreas, value);
					return;
				}
				// shortcut: `grid: auto-flow ...` is not parsed, spell it with grid-auto-flow and grid-auto-rows/columns.
				if (name == "grid" && w.Exists(x => CssValue.Is(x, "auto-flow")))
				{
					CssValue.WarnOnce($"unsupported grid `{value}` (use grid-auto-flow)");
					return;
				}
				var at = w.IndexOf("/");
				var left = at < 0 ? w : w[..at];
				var right = at < 0 ? new List<string>() : w[(at + 1)..];
				List<string> rows = new(), areas = new();
				var sized = true;
				foreach (var word in left)
				{
					if (word[0] is '"' or '\'')
					{
						if (!sized)
							rows.Add("auto");
						areas.Add(word);
						sized = false;
					}
					else
					{
						rows.Add(word);
						sized |= word[0] != '[';
					}
				}
				if (!sized)
					rows.Add("auto");
				static string OrNone(List<string> v) => v.Count == 0 ? "none" : string.Join(" ", v);
				Add(Prop.GridTemplateRows, OrNone(rows));
				Add(Prop.GridTemplateColumns, OrNone(right));
				Add(Prop.GridTemplateAreas, OrNone(areas));
				return;
			}
			default:
				if (Props.TryGet(name, out var prop)) Add(prop, value);
				else CssValue.WarnOnce($"unsupported CSS property `{name}`");
				return;
		}

		void Pair(Prop align, Prop justify)
		{
			Add(align, w.Count > 0 ? w[0] : value);
			Add(justify, w.Count > 1 ? w[1] : w.Count > 0 ? w[0] : value);
		}
	}
}
