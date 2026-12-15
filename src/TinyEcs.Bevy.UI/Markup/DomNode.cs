namespace TinyEcs.Bevy.UI.Markup;

/// <summary>A node of a page's DOM: an element (<see cref="Tag"/> set, lower case) or a text run.</summary>
public sealed class DomNode
{
	public readonly string Tag;
	public string Text = "";
	public DomNode? Parent;
	public readonly List<DomNode> Children = new();
	/// <summary>In document order; names are lower case, the first of a repeated name wins.</summary>
	public readonly List<KeyValuePair<string, string>> Attrs = new();
	/// <summary>The interaction state (<see cref="ElementState"/>) selectors match against.</summary>
	internal ElementState State;
	/// <summary>The live element, null in a template or a skipped tag.</summary>
	internal Element? Element;
	/// <summary>A text run's entity.</summary>
	internal TextRunBox? Run;
	/// <summary>A text run code wrote: shown as it is, and kept (a line high) when empty.</summary>
	internal bool Verbatim;
	/// <summary>A text run's text with its whitespace collapsed.</summary>
	internal string Shown = "";

	private string[]? _classes;

	public DomNode(string tag) => Tag = tag;

	public static DomNode TextRun(string text) => new("") { Text = text };

	public bool IsElement => Tag.Length != 0;
	public string? Id => Attr("id");

	public string? Attr(string name)
	{
		foreach (var (k, v) in Attrs)
			if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
				return v;
		return null;
	}

	/// <summary>Sets an attribute, or removes it (<paramref name="value"/> null).</summary>
	public void SetAttr(string name, string? value)
	{
		name = name.ToLowerInvariant();
		_classes = null;
		for (var i = 0; i < Attrs.Count; i++)
		{
			if (Attrs[i].Key != name)
				continue;
			if (value == null) Attrs.RemoveAt(i);
			else Attrs[i] = new(name, value);
			return;
		}
		if (value != null)
			Attrs.Add(new(name, value));
	}

	public ReadOnlySpan<string> Classes => _classes ??= (Attr("class") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

	public bool HasClass(string name)
	{
		foreach (var c in Classes)
			if (c == name)
				return true;
		return false;
	}

	public void Append(DomNode child)
	{
		child.Parent = this;
		Children.Add(child);
	}

	public void Detach()
	{
		Parent?.Children.Remove(this);
		Parent = null;
	}

	/// <summary>This element, then every element below it, in document order.</summary>
	public IEnumerable<DomNode> SelfAndDescendants()
	{
		yield return this;
		foreach (var c in Children)
			if (c.IsElement)
				foreach (var d in c.SelfAndDescendants())
					yield return d;
	}

	public bool IsWithin(DomNode ancestor)
	{
		for (var n = this; n != null; n = n.Parent)
			if (n == ancestor)
				return true;
		return false;
	}

	/// <summary>The text of the node and its descendants.</summary>
	public string TextContent()
	{
		if (!IsElement)
			return Text;
		if (Children.Count == 1)
			return Children[0].TextContent();
		return string.Concat(Children.Select(c => c.TextContent()));
	}

	public DomNode Clone()
	{
		var n = new DomNode(Tag) { Text = Text };
		n.Attrs.AddRange(Attrs);
		foreach (var c in Children)
			n.Append(c.Clone());
		return n;
	}
}

/// <summary>The interaction state bits a page's selectors read of an element.</summary>
[Flags]
public enum ElementState : byte
{
	None = 0,
	Hover = 1,
	Active = 2,
	Focus = 4,
	Checked = 8,
	Disabled = 16,
	/// <summary>The element or one of its descendants holds focus.</summary>
	FocusWithin = 32,
}
