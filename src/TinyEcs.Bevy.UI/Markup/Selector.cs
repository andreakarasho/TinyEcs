namespace TinyEcs.Bevy.UI.Markup;

/// What a match reads the interaction states from: the elements' own, none of them, or one element's replaced.
internal readonly struct MatchContext
{
	public readonly bool Stateless;
	private readonly DomNode? _node;
	private readonly ElementState _state;

	public MatchContext(bool stateless) => Stateless = stateless;
	public MatchContext(DomNode node, ElementState state) => (_node, _state) = (node, state);

	public static readonly MatchContext Live = default;
	/// Every element in its plain state.
	public static readonly MatchContext Plain = new(true);

	public ElementState State(DomNode n) => n == _node ? _state : Stateless ? ElementState.None : n.State;
}

internal enum SimpleKind : byte
{
	Universal, Tag, Id, Class, Attr, State, Enabled, Root, Empty, Nth, Is, Not, Where,
}

internal enum AttrOp : byte { Exists, Equals, Includes, Dash, Prefix, Suffix, Contains }

/// One simple selector.
internal sealed class Simple
{
	public SimpleKind Kind;
	public string Name = "", Value = "";
	public AttrOp Op;
	public bool IgnoreCase;
	public ElementState Bits;
	/// Nth: an+b, counted from the end and / or among the element's own type.
	public int A, B;
	public bool FromEnd, OfType;
	public List<Selector>? Args;

	public bool ReadsState => Kind is SimpleKind.State or SimpleKind.Enabled || (Args?.Exists(s => s.ReadsState) ?? false);

	public ElementState StateBits()
	{
		var bits = Kind == SimpleKind.Enabled ? ElementState.Disabled : Kind == SimpleKind.State ? Bits : ElementState.None;
		if (Args != null)
			foreach (var s in Args)
				foreach (var c in s.Compounds)
					bits |= c.StateBits();
		return bits;
	}

	public bool Matches(DomNode e, in MatchContext ctx)
	{
		switch (Kind)
		{
			case SimpleKind.Universal: return true;
			case SimpleKind.Tag: return e.Tag == Name;
			case SimpleKind.Id: return e.Id == Name;
			case SimpleKind.Class: return e.HasClass(Name);
			case SimpleKind.State: return (ctx.State(e) & Bits) != 0;
			case SimpleKind.Enabled: return (ctx.State(e) & ElementState.Disabled) == 0;
			case SimpleKind.Root: return e.Parent == null || !e.Parent.IsElement;
			case SimpleKind.Empty: return !e.Children.Exists(c => c.IsElement || c.Text.Length > 0);
			case SimpleKind.Nth: return MatchesNth(e);
			case SimpleKind.Not:
				foreach (var s in Args!)
					if (s.Matches(e, ctx))
						return false;
				return true;
			case SimpleKind.Is or SimpleKind.Where:
				foreach (var s in Args!)
					if (s.Matches(e, ctx))
						return true;
				return false;
			default:
				return MatchesAttr(e);
		}
	}

	private bool MatchesAttr(DomNode e)
	{
		if (e.Attr(Name) is not { } v)
			return false;
		var cmp = IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
		return Op switch
		{
			AttrOp.Exists => true,
			AttrOp.Equals => v.Equals(Value, cmp),
			AttrOp.Includes => Value.Length > 0 && Array.Exists(v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), w => w.Equals(Value, cmp)),
			AttrOp.Dash => v.Equals(Value, cmp) || v.StartsWith(Value + "-", cmp),
			AttrOp.Prefix => Value.Length > 0 && v.StartsWith(Value, cmp),
			AttrOp.Suffix => Value.Length > 0 && v.EndsWith(Value, cmp),
			_ => Value.Length > 0 && v.Contains(Value, cmp),
		};
	}

	private bool MatchesNth(DomNode e)
	{
		var index = 1;
		if (e.Parent is { } p)
		{
			var kids = p.Children;
			var step = FromEnd ? -1 : 1;
			for (var i = FromEnd ? kids.Count - 1 : 0; kids[i] != e; i += step)
				if (kids[i].IsElement && (!OfType || kids[i].Tag == e.Tag))
					index++;
		}
		var d = index - B;
		return A == 0 ? d == 0 : d % A == 0 && d / A >= 0;
	}
}

/// The simple selectors one element must match.
internal sealed class Compound
{
	public readonly List<Simple> Parts = new();

	public bool Matches(DomNode e, in MatchContext ctx)
	{
		foreach (var p in Parts)
			if (!p.Matches(e, ctx))
				return false;
		return true;
	}

	public ElementState StateBits()
	{
		var bits = ElementState.None;
		foreach (var p in Parts)
			bits |= p.StateBits();
		return bits;
	}

	/// This compound without the pseudo-classes of `states`.
	public Compound Without(ElementState states)
	{
		var c = new Compound();
		foreach (var p in Parts)
		{
			if (p.Args == null)
			{
				if ((p.StateBits() & states) == 0)
					c.Parts.Add(p);
				continue;
			}
			// `:is(:hover)` without its state takes any element.
			var args = p.Args.ConvertAll(s => s.Without(states));
			if (args.TrueForAll(s => s.Compounds.TrueForAll(x => x.Parts.Count > 0)))
				c.Parts.Add(new Simple { Kind = p.Kind, Args = args });
		}
		return c;
	}
}

/// A selector: compounds joined by combinators, matched from the last one.
internal sealed class Selector
{
	public readonly List<Compound> Compounds = new();
	/// What joins compound i to i + 1: ' ', '>', '+' or '~'.
	public readonly List<char> Combinators = new();
	/// Ids, classes and tags, packed as a browser compares them.
	public int Specificity;

	public bool ReadsState => Compounds.Exists(c => c.Parts.Exists(p => p.ReadsState));

	public bool Matches(DomNode e, in MatchContext ctx) => Matches(Compounds.Count - 1, e, ctx);

	private bool Matches(int i, DomNode e, in MatchContext ctx)
	{
		if (!Compounds[i].Matches(e, ctx))
			return false;
		if (i == 0)
			return true;
		switch (Combinators[i - 1])
		{
			case '>':
				return e.Parent is { IsElement: true } p && Matches(i - 1, p, ctx);
			case '+':
				return Previous(e) is { } b && Matches(i - 1, b, ctx);
			case '~':
				for (var s = Previous(e); s != null; s = Previous(s))
					if (Matches(i - 1, s, ctx))
						return true;
				return false;
			default:
				for (var a = e.Parent; a != null; a = a.Parent)
					if (Matches(i - 1, a, ctx))
						return true;
				return false;
		}
	}

	private static DomNode? Previous(DomNode e)
	{
		if (e.Parent == null)
			return null;
		var kids = e.Parent.Children;
		for (var i = kids.IndexOf(e) - 1; i >= 0; i--)
			if (kids[i].IsElement)
				return kids[i];
		return null;
	}

	public Selector Without(ElementState states)
	{
		var s = new Selector { Specificity = Specificity };
		s.Compounds.AddRange(Compounds.ConvertAll(c => c.Without(states)));
		s.Combinators.AddRange(Combinators);
		return s;
	}

	/// Fills the rule's state fields from its selectors.
	public static void Targets(Rule rule)
	{
		rule.StateTargets = new();
		foreach (var s in rule.Selectors)
		{
			if (!s.ReadsState)
				continue;
			rule.Stateful = true;
			Targets(rule, s);
		}
	}

	private static void Targets(Rule rule, Selector s)
	{
		var reaches = s.Combinators.Exists(c => c is '+' or '~') || s.Compounds.Exists(c => c.Parts.Exists(p => p.Kind == SimpleKind.Not));
		if (reaches)
			rule.StateTargets = null;
		foreach (var c in s.Compounds)
		{
			var bits = c.StateBits();
			if (bits == 0)
				continue;
			rule.StateTargets?.Add((bits, c.Without(bits)));
			const ElementState hover = ElementState.Hover | ElementState.Active;
			if ((bits & hover) != 0)
				rule.HoverTargets.Add(c.Without(hover));
			// `:is(.row:hover .icon)`: the state is of another element than this compound's.
			foreach (var p in c.Parts)
				foreach (var inner in p.Args ?? [])
					if (inner.ReadsState && (inner.Compounds.Count > 1 || inner.Compounds[0].Parts.Exists(x => x.Args != null)))
						Targets(rule, inner);
		}
	}

	// ── parsing ─────────────────────────────────────────────────────────────

	/// Null when a part of it isn't supported.
	public static Selector? Parse(string text)
	{
		var p = new Parser(text.Trim());
		return p.Selector();
	}

	private ref struct Parser
	{
		private readonly string _s;
		private int _i;

		public Parser(string s)
		{
			_s = s;
			_i = 0;
		}

		private static bool Space(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

		public Selector? Selector()
		{
			var sel = new Selector();
			int ids = 0, classes = 0, tags = 0;
			while (true)
			{
				var c = new Compound();
				if (!Compound(c, ref ids, ref classes, ref tags) || c.Parts.Count == 0)
					return null;
				sel.Compounds.Add(c);
				var space = false;
				while (_i < _s.Length && Space(_s[_i]))
				{
					space = true;
					_i++;
				}
				if (_i >= _s.Length)
					break;
				if (_s[_i] is '>' or '+' or '~')
				{
					sel.Combinators.Add(_s[_i++]);
					while (_i < _s.Length && Space(_s[_i]))
						_i++;
				}
				else if (space) sel.Combinators.Add(' ');
				else return null;
			}
			sel.Specificity = Math.Min(ids, 1023) << 20 | Math.Min(classes, 1023) << 10 | Math.Min(tags, 1023);
			return sel;
		}

		private string? Ident()
		{
			var start = _i;
			while (_i < _s.Length && (char.IsAsciiLetterOrDigit(_s[_i]) || _s[_i] is '-' or '_' or '\\' || _s[_i] > 127))
				_i += _s[_i] == '\\' ? 2 : 1;
			_i = Math.Min(_i, _s.Length);
			if (_i == start)
				return null;
			var t = _s[start.._i];
			return t.Contains('\\') ? CssValue.Unescape(t) : t;
		}

		private bool Compound(Compound c, ref int ids, ref int classes, ref int tags)
		{
			while (_i < _s.Length)
			{
				switch (_s[_i])
				{
					case '*':
						_i++;
						c.Parts.Add(new Simple { Kind = SimpleKind.Universal });
						break;
					case '#':
						_i++;
						if (Ident() is not { } id) return false;
						c.Parts.Add(new Simple { Kind = SimpleKind.Id, Name = id });
						ids++;
						break;
					case '.':
						_i++;
						if (Ident() is not { } cls) return false;
						c.Parts.Add(new Simple { Kind = SimpleKind.Class, Name = cls });
						classes++;
						break;
					case '[':
						if (Attribute() is not { } a) return false;
						c.Parts.Add(a);
						classes++;
						break;
					case ':':
						_i++;
						if (Pseudo(ref ids, ref classes, ref tags) is not { } ps) return false;
						c.Parts.Add(ps);
						break;
					default:
						if (Ident() is not { } tag || c.Parts.Count > 0) return tag0();
						c.Parts.Add(new Simple { Kind = SimpleKind.Tag, Name = tag.ToLowerInvariant() });
						tags++;
						break;
				}
			}
			return true;
			// Whitespace or a combinator ends the compound.
			bool tag0() => true;
		}

		private Simple? Attribute()
		{
			var end = CssValue.Skip(_s, _i);
			var body = _s[(_i + 1)..(end - 1)].Trim();
			_i = end;
			var at = body.IndexOf('=');
			if (at < 0)
				return new Simple { Kind = SimpleKind.Attr, Name = body.ToLowerInvariant() };
			var op = AttrOp.Equals;
			var name = body[..at];
			if (name.Length > 0 && name[^1] is '~' or '|' or '^' or '$' or '*')
			{
				op = name[^1] switch { '~' => AttrOp.Includes, '|' => AttrOp.Dash, '^' => AttrOp.Prefix, '$' => AttrOp.Suffix, _ => AttrOp.Contains };
				name = name[..^1];
			}
			var value = body[(at + 1)..].Trim();
			var ignore = false;
			if (value.Length > 2 && value[^1] is 'i' or 'I' && (Space(value[^2]) || value[^2] is '"' or '\''))
			{
				ignore = true;
				value = value[..^1].Trim();
			}
			name = name.Trim().ToLowerInvariant();
			// HTML compares these attributes' values in any case.
			return new Simple { Kind = SimpleKind.Attr, Name = name, Op = op, Value = CssValue.Unquote(value), IgnoreCase = ignore || name is "type" or "checked" or "disabled" or "dir" };
		}

		private Simple? Pseudo(ref int ids, ref int classes, ref int tags)
		{
			if (Ident()?.ToLowerInvariant() is not { } name)
				return null;
			string? arg = null;
			if (_i < _s.Length && _s[_i] == '(')
			{
				var end = CssValue.Skip(_s, _i);
				arg = _s[(_i + 1)..(end - 1)].Trim();
				_i = end;
			}
			if (name is "is" or "matches" or "where" or "not")
			{
				if (arg == null)
					return null;
				var list = new List<Selector>();
				foreach (var part in CssSheet.SplitTop(arg, ','))
				{
					if (Markup.Selector.Parse(part) is not { } s)
						return null;
					list.Add(s);
				}
				if (name != "where")
				{
					var most = list.Max(s => s.Specificity);
					ids += most >> 20;
					classes += most >> 10 & 1023;
					tags += most & 1023;
				}
				return new Simple { Kind = name == "not" ? SimpleKind.Not : name == "where" ? SimpleKind.Where : SimpleKind.Is, Args = list };
			}
			classes++;
			Simple State(ElementState s) => new() { Kind = SimpleKind.State, Bits = s };
			Simple Nth(int a, int b, bool end = false, bool type = false) => new() { Kind = SimpleKind.Nth, A = a, B = b, FromEnd = end, OfType = type };
			switch (name)
			{
				case "hover": return State(ElementState.Hover);
				case "active": return State(ElementState.Active);
				case "focus" or "focus-visible": return State(ElementState.Focus);
				case "focus-within": return State(ElementState.FocusWithin);
				case "checked": return State(ElementState.Checked);
				case "disabled": return State(ElementState.Disabled);
				case "enabled": return new Simple { Kind = SimpleKind.Enabled };
				case "root": return new Simple { Kind = SimpleKind.Root };
				case "empty": return new Simple { Kind = SimpleKind.Empty };
				case "first-child": return Nth(0, 1);
				case "last-child": return Nth(0, 1, end: true);
				case "first-of-type": return Nth(0, 1, type: true);
				case "last-of-type": return Nth(0, 1, end: true, type: true);
				case "only-child" or "only-of-type":
				{
					var type = name == "only-of-type";
					var one = new Selector();
					var c = new Compound();
					c.Parts.Add(Nth(0, 1, type: type));
					c.Parts.Add(Nth(0, 1, end: true, type: type));
					one.Compounds.Add(c);
					return new Simple { Kind = SimpleKind.Is, Args = new() { one } };
				}
				case "nth-child" or "nth-last-child" or "nth-of-type" or "nth-last-of-type":
					return arg != null && AnPlusB(arg, out var a, out var b) ? Nth(a, b, name.Contains("last"), name.EndsWith("type")) : null;
				default:
					return null;
			}
		}

		private static bool AnPlusB(string s, out int a, out int b)
		{
			s = s.Replace(" ", "").ToLowerInvariant();
			(a, b) = (0, 0);
			if (s == "odd") (a, b) = (2, 1);
			else if (s == "even") a = 2;
			else
			{
				var n = s.IndexOf('n');
				if (n < 0)
					return int.TryParse(s, out b);
				var head = s[..n];
				if (head is "" or "+") a = 1;
				else if (head == "-") a = -1;
				else if (!int.TryParse(head, out a)) return false;
				var tail = s[(n + 1)..];
				return tail.Length == 0 || int.TryParse(tail, out b);
			}
			return true;
		}
	}
}
