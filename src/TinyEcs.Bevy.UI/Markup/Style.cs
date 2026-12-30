namespace TinyEcs.Bevy.UI.Markup;

/// <summary>A computed style: a value per <see cref="Prop"/>, null at its initial value. `font-size` is resolved
/// to px and `opacity` carries the ancestors' factor.</summary>
public sealed class Style
{
	private readonly string?[] _values = new string?[Props.Count];
	public float FontSize = 16;
	public float Opacity = 1;

	public string? this[Prop p]
	{
		get => _values[(int)p];
		internal set => _values[(int)p] = value;
	}

	public string? Get(string property) => Props.TryGet(property.ToLowerInvariant(), out var p) ? this[p] : null;

	/// <summary>A keyword value, lower case and trimmed; "" when unset.</summary>
	internal string Keyword(Prop p) => this[p] is { } v ? v.Trim().ToLowerInvariant() : "";

	internal bool Same(Style? o)
	{
		if (o == null || FontSize != o.FontSize || Opacity != o.Opacity)
			return false;
		for (var i = 0; i < _values.Length; i++)
			if (!string.Equals(_values[i], o._values[i]))
				return false;
		return true;
	}

	internal bool Hidden => Keyword(Prop.Visibility) is "hidden" or "collapse";

	/// A float is a block, whatever its `display`. An absolute element doesn't float.
	internal bool Floated => Keyword(Prop.Float) is "left" or "right" && Keyword(Prop.Position) is not ("absolute" or "fixed");

	/// Whether its parent lays it out as inline content (a wrapping row).
	internal bool InlineDisplay => Keyword(Prop.Display) is "" or "inline" or "inline-block" && !Floated;

	internal (bool Bold, bool Italic) BoldItalic()
	{
		var w = Keyword(Prop.FontWeight);
		var bold = w is "bold" or "bolder" || int.TryParse(w, out var n) && n >= 600;
		return (bold, Keyword(Prop.FontStyle) is "italic" or "oblique");
	}
}

/// The rules of a page, indexed by what their last compound asks for, and the cascade over them.
internal sealed class StyleRules
{
	public readonly List<Rule> Rules;
	public readonly bool Stateful;
	/// A rule generates boxes.
	public readonly bool Generates;
	/// Some rule matches an element by its siblings or its children: an edit can restyle elements outside the
	/// edited subtree.
	public readonly bool Sideways;
	/// The compounds a pick target must match (see `Rule.HoverTargets`).
	public readonly List<Compound> HoverTargets = new();

	/// What `vw` and `vh` of fonts are of.
	public System.Numerics.Vector2 Viewport;

	private readonly record struct Entry(long Key, int Rule, Selector Selector);

	private readonly Dictionary<string, List<Entry>> _ids = new(), _classes = new(), _tags = new();
	private readonly List<Entry> _any = new();
	private readonly List<Entry> _hits = new();

	public StyleRules(List<Rule> rules)
	{
		Rules = rules;
		for (var i = 0; i < rules.Count; i++)
		{
			var r = rules[i];
			Stateful |= r.Stateful;
			Generates |= r.Pseudo != Pseudo.None;
			HoverTargets.AddRange(r.HoverTargets);
			foreach (var s in r.Selectors)
			{
				Sideways |= LooksSideways(s);
				// Origin, then specificity, then order.
				var e = new Entry((long)r.Origin << 60 | (long)s.Specificity << 24 | (uint)i, i, s);
				string? id = null, cls = null, tag = null;
				foreach (var p in s.Compounds[^1].Parts)
					if (p.Kind == SimpleKind.Id) id ??= p.Name;
					else if (p.Kind == SimpleKind.Class) cls ??= p.Name;
					else if (p.Kind == SimpleKind.Tag) tag ??= p.Name;
				if (id != null) Add(_ids, id, e);
				else if (cls != null) Add(_classes, cls, e);
				else if (tag != null) Add(_tags, tag, e);
				else _any.Add(e);
			}
		}
	}

	private static bool LooksSideways(Selector s)
		=> s.Combinators.Exists(c => c is '+' or '~')
			|| s.Compounds.Exists(c => c.Parts.Exists(p => p.Kind is SimpleKind.Nth or SimpleKind.Empty || (p.Args?.Exists(LooksSideways) ?? false)));

	private static void Add(Dictionary<string, List<Entry>> to, string name, Entry e)
	{
		if (!to.TryGetValue(name, out var list))
			to[name] = list = new();
		list.Add(e);
	}

	private void Collect(List<Entry>? from, DomNode el, Pseudo pseudo, in MatchContext ctx)
	{
		if (from == null)
			return;
		foreach (var e in from)
			if (Rules[e.Rule].Pseudo == pseudo && e.Selector.Matches(el, ctx))
				_hits.Add(e);
	}

	/// The rules that match `el` (its `pseudo` box), weakest first, in `_hits`.
	private void Match(DomNode el, Pseudo pseudo, in MatchContext ctx)
	{
		_hits.Clear();
		if (_ids.Count > 0 && el.Id is { } id)
			Collect(_ids.GetValueOrDefault(id), el, pseudo, ctx);
		var classes = el.Classes;
		for (var i = 0; i < classes.Length; i++)
			if (classes[..i].IndexOf(classes[i]) < 0)
				Collect(_classes.GetValueOrDefault(classes[i]), el, pseudo, ctx);
		Collect(_tags.GetValueOrDefault(el.Tag), el, pseudo, ctx);
		Collect(_any, el, pseudo, ctx);
		if (_hits.Count > 1)
			_hits.Sort(static (a, b) => a.Key.CompareTo(b.Key));
	}

	private static bool Global(string v) => v.Length is 5 or 7 && v[0] is 'i' or 'u' or 'I' or 'U'
		&& (CssValue.Is(v, "inherit") || CssValue.Is(v, "initial") || CssValue.Is(v, "unset"));

	/// The style of `el`, or of its `pseudo` box (whose parent is the element; null when no rule makes one).
	/// `rootFont`: the html element's.
	public Style? Compute(DomNode el, List<Decl>? inline, Style? parent, float rootFont, in MatchContext ctx, Pseudo pseudo = Pseudo.None)
	{
		Match(el, pseudo, ctx);
		if (pseudo != Pseudo.None && _hits.Count == 0)
			return null;
		var s = new Style();
		var important = false;
		foreach (var h in _hits)
			foreach (var d in Rules[h.Rule].Decls)
			{
				important |= d.Important;
				if (!d.Important) s[d.Prop] = d.Value;
			}
		if (inline != null)
			foreach (var d in inline)
				if (!d.Important) s[d.Prop] = d.Value;
		if (important)
			foreach (var h in _hits)
				foreach (var d in Rules[h.Rule].Decls)
					if (d.Important) s[d.Prop] = d.Value;
		if (inline != null)
			foreach (var d in inline)
				if (d.Important) s[d.Prop] = d.Value;

		for (var p = (Prop)0; (int)p < Props.Count; p++)
		{
			var v = s[p];
			if (v == null)
			{
				if (parent != null && Props.Inherited(p))
					s[p] = parent[p];
			}
			else if (Global(v))
			{
				var inherit = CssValue.Is(v, "inherit") || CssValue.Is(v, "unset") && Props.Inherited(p);
				s[p] = inherit ? parent?[p] : null;
			}
		}
		var parentFont = parent?.FontSize ?? 16;
		s.FontSize = s[Prop.FontSize] is { } fs && CssValue.FontSize(fs, parentFont, rootFont, Viewport, out var size) ? size : parentFont;
		s[Prop.FontSize] = s.FontSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px";
		// Relative to this element's font, a descendant inherits the px; a bare number is times its own font.
		var font = new LengthContext(s.FontSize, rootFont, Viewport.X, Viewport.Y);
		foreach (var p in Spacing)
			if (CssValue.SplitNumber(s[p], out var spacing, out var of) && of is not ("" or "px")
				&& (of == "%" && p == Prop.LineHeight ? spacing * s.FontSize / 100 : CssValue.Px(s[p], font, out var px) ? px : float.NaN) is var length && !float.IsNaN(length))
				s[p] = length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px";
		var own = CssValue.SplitNumber(s[Prop.Opacity], out var o, out var unit) ? Math.Clamp(unit == "%" ? o / 100 : o, 0, 1) : 1;
		s.Opacity = own * (parent?.Opacity ?? 1);
		if (CssValue.Is(s[Prop.Color], "currentcolor"))
			s[Prop.Color] = parent?[Prop.Color];
		return s;
	}

	private static readonly Prop[] Spacing = { Prop.LineHeight, Prop.LetterSpacing };

	/// The built-in sheet.
	public const string UserAgent = @"
html, body, div, section, article, header, footer, main, nav, aside, form, fieldset, ul, ol, li, dl, dt, dd,
p, h1, h2, h3, h4, h5, h6, hr, pre, blockquote, figure, table, tr, details, summary { display: block }
body { margin: 0 }
p, ul, ol, blockquote, pre { margin-top: 1em; margin-bottom: 1em }
h1 { font-size: 2em; font-weight: bold; margin-top: 0.67em; margin-bottom: 0.67em }
h2 { font-size: 1.5em; font-weight: bold; margin-top: 0.83em; margin-bottom: 0.83em }
h3 { font-size: 1.17em; font-weight: bold; margin-top: 1em; margin-bottom: 1em }
h4 { font-weight: bold; margin-top: 1.33em; margin-bottom: 1.33em }
h5 { font-size: 0.83em; font-weight: bold; margin-top: 1.67em; margin-bottom: 1.67em }
h6 { font-size: 0.67em; font-weight: bold; margin-top: 2.33em; margin-bottom: 2.33em }
b, strong, th { font-weight: bold }
i, em { font-style: italic }
pre { white-space: pre }
ul, ol { padding-left: 40px }
hr { height: 1px; background-color: #888; margin-top: 0.5em; margin-bottom: 0.5em; border-style: none }
button { display: inline-block; padding: 2px 6px; border: 1px solid #767676; background-color: #efefef; color: #000; text-align: center }
input { display: inline-block; width: 150px; height: 20px; padding: 0 3px; border: 1px solid #767676; background-color: #fff; color: #000; overflow: hidden }
input[type=checkbox] { width: 13px; height: 13px; padding: 0; margin: 3px; border: 1px solid #767676; background-color: #fff }
input[type=checkbox]:checked { background-color: #0075ff }
input[type=radio] { width: 13px; height: 13px; padding: 0; margin: 3px; border: 1px solid #767676; border-radius: 7px; background-color: #fff }
input[type=radio]:checked { background-color: #0075ff }
input[type=range] { width: 129px; height: 16px; padding: 0; margin: 2px; border: none; background-color: #efefef; color: #767676 }
textarea { display: inline-block; width: 200px; height: 40px; padding: 2px; border: 1px solid #767676; background-color: #fff; color: #000; overflow: hidden }
:disabled { color: #888 }
img { display: inline-block }
";
}
