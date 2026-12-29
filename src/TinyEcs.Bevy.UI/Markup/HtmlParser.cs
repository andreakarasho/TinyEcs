using System.Net;
using System.Text;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>HTML text to a <see cref="DomNode"/> tree, as a browser builds it for the markup UI pages are
/// written in: implied html / head / body, void elements, raw text elements, entities, and the end tags HTML
/// lets an author leave out (p, li, dt, dd, option, the table parts).</summary>
// shortcut: no adoption agency nor foster parenting (misnested <b><p></b>, text right inside a <table>), add them if a page is written that way.
public sealed class HtmlParser
{
	internal static readonly HashSet<string> Void = new()
		{ "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr" };
	private static readonly HashSet<string> RawText = new() { "style", "script", "xmp", "iframe", "noembed", "noframes", "noscript" };
	private static readonly HashSet<string> HeadOnly = new() { "base", "link", "meta", "title", "style", "script", "template", "noscript" };
	// What closes an open <p>.
	private static readonly HashSet<string> Block = new()
	{
		"address", "article", "aside", "blockquote", "center", "details", "dialog", "dir", "div", "dl", "fieldset", "figcaption",
		"figure", "footer", "header", "hgroup", "main", "menu", "nav", "ol", "p", "search", "section", "summary", "ul",
		"h1", "h2", "h3", "h4", "h5", "h6", "pre", "listing", "form", "table", "hr", "xmp", "plaintext",
	};
	private static readonly HashSet<string> Special = new(Block)
	{
		"body", "html", "head", "button", "template", "li", "dd", "dt", "td", "th", "tr", "tbody", "thead", "tfoot", "caption",
		"textarea", "select", "iframe", "object", "marquee", "applet",
	};
	private static readonly HashSet<string> Scope = new() { "applet", "caption", "html", "table", "td", "th", "marquee", "object", "template" };

	private readonly string _s;
	private int _i;
	private bool _split;
	private readonly List<DomNode> _open = new();
	private readonly DomNode _html = new("html");
	private DomNode? _head, _body;

	private HtmlParser(string s) => _s = s;

	/// <summary>The document's html element; its head and body are always there.</summary>
	public static DomNode ParseDocument(string html)
	{
		var p = new HtmlParser(html.Replace("\r\n", "\n").Replace('\r', '\n'));
		p._open.Add(p._html);
		p.Run();
		p.EnsureBody();
		return p._html;
	}

	/// <summary>The nodes of a piece of body markup.</summary>
	public static List<DomNode> ParseFragment(string html)
	{
		var p = new HtmlParser(html.Replace("\r\n", "\n").Replace('\r', '\n'));
		p._open.Add(p._html);
		p.EnsureBody();
		p.Run();
		var kids = p._body!.Children.ToList();
		foreach (var k in kids)
			k.Parent = null;
		return kids;
	}

	private DomNode Current => _open[^1];

	private void EnsureHead()
	{
		if (_head == null)
			_html.Append(_head = new DomNode("head"));
	}

	private void EnsureBody()
	{
		if (_body != null)
			return;
		EnsureHead();
		_html.Append(_body = new DomNode("body"));
		_open.Clear();
		_open.Add(_html);
		_open.Add(_body);
	}

	private void Run()
	{
		var text = new StringBuilder();
		while (_i < _s.Length)
		{
			var c = _s[_i];
			if (c == '<' && _i + 1 < _s.Length)
			{
				var n = _s[_i + 1];
				if (n == '!' || n == '?')
				{
					Flush(text);
					SkipMarkupDeclaration();
					continue;
				}
				if (n == '/' && _i + 2 < _s.Length && char.IsAsciiLetter(_s[_i + 2]))
				{
					Flush(text);
					_i += 2;
					var name = TagName();
					while (_i < _s.Length && _s[_i] != '>')
						_i++;
					_i++;
					EndTag(name);
					continue;
				}
				if (char.IsAsciiLetter(n))
				{
					Flush(text);
					_i++;
					StartTag();
					continue;
				}
			}
			text.Append(c);
			_i++;
		}
		Flush(text);
	}

	private void SkipMarkupDeclaration()
	{
		if (string.CompareOrdinal(_s, _i, "<!--", 0, 4) == 0)
		{
			var end = _s.IndexOf("-->", _i + 4, StringComparison.Ordinal);
			_i = end < 0 ? _s.Length : end + 3;
			// As a comment node would: the text after it is a node of its own.
			_split = true;
			return;
		}
		var close = _s.IndexOf('>', _i);
		_i = close < 0 ? _s.Length : close + 1;
	}

	private void Flush(StringBuilder text)
	{
		if (text.Length == 0)
			return;
		var t = text.ToString();
		text.Clear();
		if (_body == null && Current == _html || Current == _head)
		{
			t = t.TrimStart(' ', '\t', '\n', '\f');
			if (t.Length == 0)
				return;
			EnsureBody();
		}
		AddText(Decode(t));
	}

	private void AddText(string t)
	{
		var kids = Current.Children;
		if (!_split && kids.Count > 0 && !kids[^1].IsElement)
			kids[^1].Text += t;
		else
			Current.Append(DomNode.TextRun(t));
		_split = false;
	}

	private static string Decode(string t) => t.Contains('&') ? WebUtility.HtmlDecode(t) : t;

	private string TagName()
	{
		var start = _i;
		while (_i < _s.Length && _s[_i] is not (' ' or '\t' or '\n' or '\f' or '/' or '>'))
			_i++;
		return _s[start.._i].ToLowerInvariant();
	}

	private void StartTag()
	{
		var el = new DomNode(TagName());
		var selfClosed = Attributes(el);
		var tag = el.Tag;
		switch (tag)
		{
			case "html":
				foreach (var (k, v) in el.Attrs)
					if (_html.Attr(k) == null)
						_html.SetAttr(k, v);
				return;
			case "head":
				if (_head == null)
				{
					_html.Append(_head = el);
					_open.Add(el);
				}
				return;
			case "body":
				if (_body == null)
				{
					EnsureHead();
					_html.Append(_body = el);
					_open.Clear();
					_open.Add(_html);
					_open.Add(el);
				}
				else
				{
					foreach (var (k, v) in el.Attrs)
						if (_body.Attr(k) == null)
							_body.SetAttr(k, v);
				}
				return;
		}
		if (_body == null && !InTemplate())
		{
			if (HeadOnly.Contains(tag))
			{
				EnsureHead();
				if (Current == _html)
					_open.Add(_head!);
			}
			else
				EnsureBody();
		}
		CloseImplied(tag);
		Current.Append(el);
		if (Void.Contains(tag))
			return;
		// `/>` closes foreign elements only.
		if (selfClosed && (tag is "svg" or "math" || _open.Exists(o => o.Tag is "svg" or "math")))
			return;
		if (RawText.Contains(tag) || tag is "textarea" or "title")
		{
			var raw = RawUntil(tag);
			if (tag is "textarea")
				raw = raw.StartsWith('\n') ? raw[1..] : raw;
			if (tag is "textarea" or "title")
				raw = Decode(raw);
			if (raw.Length > 0)
				el.Append(DomNode.TextRun(raw));
			return;
		}
		_open.Add(el);
		// The parser drops a newline right after <pre>.
		if (tag is "pre" or "listing" && _i < _s.Length && _s[_i] == '\n')
			_i++;
	}

	private bool InTemplate() => _open.Exists(o => o.Tag == "template");

	/// The end tags <tag> implies.
	private void CloseImplied(string tag)
	{
		if (Block.Contains(tag) && InScope("p", button: true))
			PopThrough("p");
		switch (tag)
		{
			case "h1" or "h2" or "h3" or "h4" or "h5" or "h6" when Current.Tag.Length == 2 && Current.Tag[0] == 'h' && char.IsAsciiDigit(Current.Tag[1]):
				_open.RemoveAt(_open.Count - 1);
				break;
			case "li":
				CloseItem("li", null);
				break;
			case "dt" or "dd":
				CloseItem("dt", "dd");
				break;
			case "button" when InScope("button"):
				PopThrough("button");
				break;
			case "a" when InScope("a"):
				PopThrough("a");
				break;
			case "option" or "optgroup" when Current.Tag == "option":
				_open.RemoveAt(_open.Count - 1);
				break;
			case "tbody" or "thead" or "tfoot" or "caption" or "colgroup":
				PopTo("table", "template");
				break;
			case "tr":
				PopTo("tbody", "thead", "tfoot", "table", "template");
				if (Current.Tag == "table")
					Open("tbody");
				break;
			case "td" or "th":
				PopTo("tr", "table", "template");
				if (Current.Tag == "table")
				{
					Open("tbody");
					Open("tr");
				}
				break;
		}
	}

	private void Open(string tag)
	{
		var el = new DomNode(tag);
		Current.Append(el);
		_open.Add(el);
	}

	/// An open list item a new one closes, unless a special element other than a plain block is between.
	private void CloseItem(string a, string? b)
	{
		for (var i = _open.Count - 1; i > 0; i--)
		{
			var t = _open[i].Tag;
			if (t == a || t == b)
			{
				_open.RemoveRange(i, _open.Count - i);
				break;
			}
			if (Special.Contains(t) && t is not ("address" or "div" or "p"))
				break;
		}
		if (InScope("p", button: true))
			PopThrough("p");
	}

	/// Pops down to the innermost of these, when one is open.
	private void PopTo(params ReadOnlySpan<string> tags)
	{
		for (var i = _open.Count - 1; i > 0; i--)
			if (tags.Contains(_open[i].Tag))
			{
				_open.RemoveRange(i + 1, _open.Count - i - 1);
				return;
			}
	}

	private bool InScope(string tag, bool button = false)
	{
		for (var i = _open.Count - 1; i > 0; i--)
		{
			var t = _open[i].Tag;
			if (t == tag)
				return true;
			if (Scope.Contains(t) || (button && t == "button"))
				return false;
		}
		return false;
	}

	private void PopThrough(string tag)
	{
		var i = _open.FindLastIndex(o => o.Tag == tag);
		if (i > 0)
			_open.RemoveRange(i, _open.Count - i);
	}

	private void EndTag(string tag)
	{
		switch (tag)
		{
			case "head" when Current == _head:
				_open.RemoveAt(_open.Count - 1);
				return;
			// What follows </body> still goes in the body.
			case "body" or "html" or "head":
				return;
			case "p" when _body != null && !InScope("p", button: true):
				Current.Append(new DomNode("p"));
				return;
			case "br":
				EnsureBody();
				Current.Append(new DomNode("br"));
				return;
		}
		for (var i = _open.Count - 1; i > 0; i--)
		{
			var o = _open[i];
			if (o == _body || o == _head)
				return;
			if (o.Tag == tag)
			{
				_open.RemoveRange(i, _open.Count - i);
				return;
			}
			// An inline end tag doesn't reach out of a block; a block's closes what it still holds.
			if (Special.Contains(o.Tag) && (!Special.Contains(tag) || Scope.Contains(o.Tag)))
				return;
		}
	}

	/// Reads the attributes up to the tag's end; true for `/>`.
	private bool Attributes(DomNode el)
	{
		while (_i < _s.Length)
		{
			var c = _s[_i];
			if (c is ' ' or '\t' or '\n' or '\f')
			{
				_i++;
				continue;
			}
			if (c == '>')
			{
				_i++;
				return false;
			}
			if (c == '/')
			{
				_i++;
				if (_i < _s.Length && _s[_i] == '>')
				{
					_i++;
					return true;
				}
				continue;
			}
			var start = _i++;
			while (_i < _s.Length && _s[_i] is not (' ' or '\t' or '\n' or '\f' or '/' or '>' or '='))
				_i++;
			var name = _s[start.._i].ToLowerInvariant();
			SkipSpace();
			var value = "";
			if (_i < _s.Length && _s[_i] == '=')
			{
				_i++;
				SkipSpace();
				if (_i < _s.Length && _s[_i] is '"' or '\'')
				{
					var end = _s.IndexOf(_s[_i], _i + 1);
					if (end < 0)
						end = _s.Length;
					value = _s[(_i + 1)..end];
					_i = Math.Min(end + 1, _s.Length);
				}
				else
				{
					start = _i;
					while (_i < _s.Length && _s[_i] is not (' ' or '\t' or '\n' or '\f' or '>'))
						_i++;
					value = _s[start.._i];
				}
			}
			if (el.Attr(name) == null)
				el.Attrs.Add(new(name, Decode(value)));
		}
		return false;
	}

	private void SkipSpace()
	{
		while (_i < _s.Length && _s[_i] is ' ' or '\t' or '\n' or '\f')
			_i++;
	}

	private string RawUntil(string tag)
	{
		var start = _i;
		for (var at = _i; ; at++)
		{
			at = _s.IndexOf("</", at, StringComparison.Ordinal);
			if (at < 0)
			{
				_i = _s.Length;
				return _s[start..];
			}
			var after = at + 2 + tag.Length;
			if (string.Compare(_s, at + 2, tag, 0, tag.Length, StringComparison.OrdinalIgnoreCase) != 0
				|| (after < _s.Length && _s[after] is not (' ' or '\t' or '\n' or '\f' or '/' or '>')))
				continue;
			var close = _s.IndexOf('>', after);
			_i = close < 0 ? _s.Length : close + 1;
			return _s[start..at];
		}
	}
}
