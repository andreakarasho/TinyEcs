using System.Numerics;

namespace TinyEcs.Bevy.UI.Markup;

// The element API: edits and reads by handle. An edit on a closed page's element does nothing (a window may still
// edit it the frame it closes).
public sealed partial class MarkupDocuments
{
	// ── edits ───────────────────────────────────────────────────────────────

	private static bool Touch(Element e)
	{
		e.Stale = e.Apply = e.Page.Dirty = true;
		return true;
	}

	/// <summary>Replaces the element's text (a text field: its value), its whitespace collapsed as its `white-space` says;
	/// "" still holds a line. Meant for elements that hold only text: their child elements stay.</summary>
	public bool SetText(ulong handle, string text)
	{
		if (Find(handle) is not { } e)
			return false;
		if (e.Kind == ElementKind.TextInput)
		{
			if (e.Value == text)
				return true;
			e.Value = text;
			e.ValueDirty = e.Page.Dirty = true;
			return true;
		}
		// Not the whitespace between its blocks, which shows nothing.
		var runs = e.Dom.Children.FindAll(c => !c.IsElement && (c.Verbatim || c.Run != null || !string.IsNullOrWhiteSpace(c.Text)));
		if (runs.Count == 1 && runs[0].Verbatim && runs[0].Text == text)
			return true;
		if (runs.Count == 0)
			e.Dom.Append(new DomNode("") { Text = text, Verbatim = true });
		else
			(runs[0].Text, runs[0].Verbatim) = (text, true);
		for (var i = 1; i < runs.Count; i++)
		{
			if (runs[i].Run is { } run)
				e.Page.Dead.Add(run.Entity);
			runs[i].Detach();
		}
		e.Boxes = e.Page.Dirty = true;
		for (var up = e; up != null && !e.Page.NamesDirty; up = up.Parent)
			e.Page.NamesDirty = up.Dom.Tag == "label";
		return true;
	}

	private static bool OneClass(string name)
	{
		var ok = name.Length > 0;
		foreach (var c in name) // not Any: it allocates, on every class toggle
			ok &= !char.IsWhiteSpace(c);
		if (ok)
			return true;
		CssValue.WarnOnce($"`{name}` is not one class name");
		return false;
	}

	public bool AddClass(ulong handle, string name) => ToggleClass(handle, name, true);
	public bool RemoveClass(ulong handle, string name) => ToggleClass(handle, name, false);

	public bool ToggleClass(ulong handle, string name, bool on)
	{
		if (Find(handle) is not { } e || !OneClass(name))
			return false;
		if (e.Dom.HasClass(name) == on)
			return true;
		SetClass(e, name, on);
		return Touch(e);
	}

	// Apart from ToggleClass: its lambda's capture would be allocated on every call, the ones that change nothing too.
	private static void SetClass(Element e, string name, bool on)
	{
		var classes = e.Dom.Classes.ToArray().Where(c => c != name);
		e.Dom.SetAttr("class", string.Join(' ', on ? classes.Append(name) : classes));
	}

	/// <summary>An inline style declaration (`width`, `37%`); a shorthand sets its longhands. It beats the sheets and
	/// survives restyles.</summary>
	public bool SetStyle(ulong handle, string property, string value)
	{
		if (Find(handle) is not { } e)
			return false;
		var decls = CssSheet.ParseDecls($"{property}: {value}", e.Page.Vars);
		if (decls.Count == 0 || e.Inline != null && decls.TrueForAll(e.Inline.Contains))
			return decls.Count > 0;
		CssCheck.Report(e.Page.File ?? e.Page.Base, decls, Hooks);
		e.Inline ??= new();
		e.Inline.RemoveAll(d => decls.Exists(n => n.Prop == d.Prop));
		e.Inline.AddRange(decls);
		return Touch(e);
	}

	public bool ClearStyle(ulong handle, string property)
	{
		if (Find(handle) is not { } e)
			return false;
		var decls = CssSheet.ParseDecls($"{property}: initial", e.Page.Vars);
		return e.Inline == null || e.Inline.RemoveAll(d => decls.Exists(n => n.Prop == d.Prop)) == 0 || Touch(e);
	}

	public bool SetAttr(ulong handle, string name, string value) => WriteAttr(handle, name, value);
	public bool RemoveAttr(ulong handle, string name) => WriteAttr(handle, name, null);
	public bool ToggleAttr(ulong handle, string name, bool on) => WriteAttr(handle, name, on ? "" : null);

	private bool WriteAttr(ulong handle, string name, string? value)
	{
		if (Find(handle) is not { } e)
			return false;
		name = name.ToLowerInvariant();
		if (name == "id")
		{
			CssValue.WarnOnce("an element's id can't change");
			return false;
		}
		// Never skipped: the user may have moved the widget away from what its attribute says.
		if (name == "disabled") e.Disabled = value != null;
		else if (name == "checked") e.Checked = value != null;
		else if (e.Kind == ElementKind.Range && name == "value")
		{
			e.Dom.SetAttr(name, value);
			e.Number = InitialNumber(e.Dom);
			e.RangeDirty = e.Page.Dirty = true;
		}
		else if (e.Dom.Attr(name) == value)
			return true;
		e.Dom.SetAttr(name, value);
		if (name == "style")
			e.Inline = value == null ? null : CssSheet.ParseDecls(value, e.Page.Vars);
		else if (e.Kind == ElementKind.Range && name is "min" or "max" or "step")
		{
			e.Number = RangeOf(e.Dom).Clamp(e.Number);
			e.RangeDirty = true;
		}
		e.LimitDirty |= e.Kind == ElementKind.TextInput && name is "maxlength" or "inputmode";
		e.Page.LinksDirty |= name is "for" or "name";
		e.Page.NamesDirty |= name is "aria-label" or "alt" or "title" or "placeholder";
		e.Page.StatesMoved = true;
		return Touch(e);
	}

	/// <summary>Shows or hides the element (`display: none` inline).</summary>
	public bool SetShown(ulong handle, bool on) => on ? ClearStyle(handle, "display") : SetStyle(handle, "display", "none");

	/// <summary>Removes the element and what it holds (the body stays).</summary>
	public bool Remove(ulong handle)
	{
		if (Find(handle) is not { } e || e == e.Page.Body || e == e.Page.Html)
			return false;
		if (e.Entity != 0)
			e.Page.Dead.Add(e.Entity);
		e.Parent!.Boxes = true;
		Forget(e);
		e.Dom.Detach();
		Restructured(e.Page);
		return true;
	}

	private static void Restructured(Page p)
	{
		p.OrderDirty = p.Dirty = p.StatesMoved = p.NamesDirty = true;
		p.Full |= p.Rules.Sideways;
	}

	/// <summary>Removes the template clones and generated markup directly under the element.</summary>
	public bool ClearClones(ulong handle)
	{
		if (Find(handle) is not { } e)
			return false;
		foreach (var c in e.Children.Where(c => c.Clone).ToList())
			Remove(c.Handle);
		return true;
	}

	/// Nothing makes boxes for what is in it.
	private static bool HasNoChildren(Element e) => HtmlParser.Void.Contains(e.Dom.Tag) || e.Dom.Tag == "textarea";

	/// <summary>Replaces what earlier calls and clones put under the element with this markup. Its ids register like
	/// the page's own. False for an element that has no children, as an `input`.</summary>
	public bool SetHtml(ulong handle, string html)
	{
		if (Find(handle) is not { } e || HasNoChildren(e))
			return false;
		ClearClones(handle);
		foreach (var n in HtmlParser.ParseFragment(html))
			if (n.IsElement && !Skipped.Contains(n.Tag))
			{
				e.Dom.Append(n);
				Attach(e.Page, n, e, clone: true);
			}
		e.Boxes = true;
		Restructured(e.Page);
		return true;
	}

	/// <summary>Clones the content of `template id=template` to the end of <paramref name="container"/>; returns the
	/// clone's first element, 0 without such a template or in an element that has no children. Ids inside a template aren't registered: find the clone's
	/// parts with <see cref="Part"/>.</summary>
	public ulong CloneTemplate(ulong container, string template)
	{
		if (Find(container) is not { } e || HasNoChildren(e))
			return 0;
		if (!e.Page.Templates.TryGetValue(template, out var t))
		{
			CssValue.WarnOnce($"no <template id={template}>");
			return 0;
		}
		ulong first = 0;
		foreach (var c in t.Children)
		{
			if (!c.IsElement)
				continue;
			var n = c.Clone();
			e.Dom.Append(n);
			var made = Attach(e.Page, n, e, ids: false, clone: true);
			if (first == 0)
				first = made.Handle;
		}
		e.Boxes = true;
		Restructured(e.Page);
		return first;
	}

	private readonly List<Element> _overlays = new();

	/// <summary>Places the element's box over its CSS (null: the CSS's again), without a restyle.</summary>
	public bool SetOverlay(ulong handle, OverlayBox? box)
	{
		if (Find(handle) is not { } e)
			return false;
		if (e.Overlay != box)
		{
			e.Overlay = box;
			_overlays.Add(e);
		}
		return true;
	}

	/// <summary>Gives a scroll box a bar beside it instead of the strip inside it (null: the strip again).</summary>
	public bool SetScrollLane(ulong handle, UiScrollbarLane? lane)
	{
		if (Find(handle) is not { } e)
			return false;
		e.Lane = lane;
		_overlays.Add(e);
		return WithEntity(handle, c =>
		{
			if (lane is { } l) c.Insert(l);
			else c.Remove<UiScrollbarLane>();
		});
	}

	/// <summary>A range's value.</summary>
	public bool SetNumber(ulong handle, float value)
	{
		if (Find(handle) is not { Kind: ElementKind.Range } e)
			return false;
		e.Number = RangeOf(e.Dom).Clamp(value);
		e.RangeDirty = e.Page.Dirty = true;
		return true;
	}

	/// <summary>A text field's characters masked or shown, its value kept.</summary>
	public bool SetMasked(ulong handle, bool on)
	{
		if (Find(handle) is not { Kind: ElementKind.TextInput } e)
			return false;
		e.Mask = on;
		e.Page.Dirty = true;
		return true;
	}

	/// <summary>The `:checked` state of a checkbox, its attribute left alone.</summary>
	public bool SetChecked(ulong handle, bool on)
	{
		if (Find(handle) is not { } e)
			return false;
		e.Checked = on;
		e.Page.StatesMoved = e.Page.Dirty = true;
		return true;
	}

	/// <summary>The `:disabled` state, its attribute left alone.</summary>
	public bool SetDisabled(ulong handle, bool on)
	{
		if (Find(handle) is not { } e)
			return false;
		e.Disabled = on;
		e.Page.StatesMoved = e.Page.Dirty = true;
		return true;
	}

	/// <summary>The `:checked` state of a row or tab that is no checkbox.</summary>
	public bool SetSelected(ulong handle, bool on)
	{
		if (Find(handle) is not { } e)
			return false;
		e.Selected = on;
		e.Page.StatesMoved = e.Page.Dirty = true;
		return true;
	}

	/// <summary>Runs on the element's entity at the next sync: the host's own components on it.</summary>
	public bool WithEntity(ulong handle, Action<EntityCommands> edit) => Queue(handle, edit, false);

	/// <summary><see cref="WithEntity"/> on what takes the keyboard for the element (a text field's glyph).</summary>
	public bool WithFocusTarget(ulong handle, Action<EntityCommands> edit) => Queue(handle, edit, true);

	private bool Queue(ulong handle, Action<EntityCommands> edit, bool focusTarget)
	{
		if (Find(handle) is not { } e)
			return false;
		(e.Ops ??= new()).Add((edit, focusTarget));
		e.Page.Dirty = true;
		return true;
	}

	/// <summary>Applies the element's style again: what a hook answers for it changed (an image's pixels are in).</summary>
	public void Restyle(ulong handle)
	{
		if (Find(handle) is { } e)
			e.Apply = e.Page.Dirty = true;
	}

	/// <summary>Applies every style again: what the hooks answer changed (the fonts).</summary>
	public void RestyleAll()
	{
		foreach (var e in _elements.Values)
			e.Apply = e.Page.Dirty = true;
	}

	// ── reads ───────────────────────────────────────────────────────────────

	public bool Exists(ulong handle) => _elements.ContainsKey(handle);

	/// <summary>The element with `id` in the document of `scope` (the document or any of its elements).</summary>
	public ulong ElementById(ulong scope, string id) => PageOf(scope)?.Ids.GetValueOrDefault(id)?.Handle ?? 0;

	public IEnumerable<string> Ids(ulong document) => PageOf(document)?.Ids.Keys ?? Enumerable.Empty<string>();

	/// <summary>The files the document was read from.</summary>
	public IReadOnlyList<string> SourcesOf(ulong document) => PageOf(document)?.Sources ?? (IReadOnlyList<string>)[];

	/// <summary>`scope` or the element under it with `data-part="name"`.</summary>
	public ulong Part(ulong scope, string name)
	{
		if (Find(scope) is { } e)
			foreach (var d in e.Dom.SelfAndDescendants())
				if (d.Element is { } x && d.Attr("data-part") == name)
					return x.Handle;
		return 0;
	}

	public ulong DocumentOf(ulong handle) => PageOf(handle)?.Handle ?? 0;

	public ulong ParentOf(ulong handle) => Find(handle) is { Parent: { } p } e && p != e.Page.Html ? p.Handle : 0;

	public bool IsWithin(ulong handle, ulong ancestor) => Find(handle) is { } e && Find(ancestor) is { } a && e.Dom.IsWithin(a.Dom);

	public ulong[] ChildrenOf(ulong handle) => Find(handle)?.Children.Select(c => c.Handle).ToArray() ?? [];

	public string? Attr(ulong handle, string name) => Find(handle)?.Dom.Attr(name);

	public string? TagOf(ulong handle) => Find(handle)?.Dom.Tag;

	/// <summary>The nearest id at or above the element, "" without one.</summary>
	public string NearestId(ulong handle)
	{
		for (var e = Find(handle); e != null; e = e.Parent)
			if (e.Dom.Id is { Length: > 0 } id)
				return id;
		return "";
	}

	/// <summary>A text field's value, else null.</summary>
	public string? InputValue(ulong handle) => Find(handle) is { Kind: ElementKind.TextInput } e ? e.Value : null;

	/// <summary>A range's value, else null.</summary>
	public float? NumberOf(ulong handle) => Find(handle) is { Kind: ElementKind.Range } e ? e.Number : null;

	public string? TextContent(ulong handle) => Find(handle)?.Dom.TextContent();

	/// <summary>Whether it matches `:checked`.</summary>
	public bool IsChecked(ulong handle) => Find(handle) is { } e && (e.Checked || e.Selected);

	public bool IsDisabled(ulong handle) => Find(handle) is { Disabled: true };

	public List<(ulong Element, string Value)> ElementsWithAttr(ulong document, string name)
	{
		var all = new List<(ulong, string)>();
		if (PageOf(document) is { } p)
			foreach (var d in p.Body.Dom.SelfAndDescendants())
				if (d.Element is { } e && d.Attr(name) is { } v)
					all.Add((e.Handle, v));
		return all;
	}

	/// <summary>A property of the style the cascade gives the element now, the edits since the last sync included.</summary>
	public string? ComputedStyle(ulong handle, string property) => Find(handle) is { } e ? Fresh(e).Get(property) : null;

	/// <summary>The font the element's text gets.</summary>
	public TextFont? ComputedFont(ulong handle) => Find(handle) is { } e ? FontOf(Fresh(e)) : null;

	private static Style Fresh(Element e)
		=> !e.Page.Dirty && e.Style != null
			? e.Style
			: e.Page.Rules.Compute(e.Dom, e.Inline, e.Parent == null ? null : Fresh(e.Parent), e.Page.Html.Style?.FontSize ?? 16, MatchContext.Live)!;

	/// <summary>A property as the sheets alone give it (plain state, no inline style, no inheritance): what the page's
	/// author wrote, not what code set.</summary>
	public string? SheetStyle(ulong handle, string property)
		=> Find(handle) is { } e ? e.Page.Rules.Compute(e.Dom, null, null, 16, MatchContext.Plain)!.Get(property) : null;

	/// <summary>The element's entity, 0 until its page's next sync.</summary>
	public ulong EntityOf(ulong handle) => Find(handle)?.Entity ?? 0;

	/// <summary>The element's entity, made now when its page has yet to sync (0: no such element). Its page's sync
	/// puts it in its place.</summary>
	public ulong EnsureEntity(ulong handle, World world)
	{
		if (Find(handle) is not { } e)
			return 0;
		// The page's own entity is the window it is attached to.
		if (e.Entity == 0 && e != e.Page.Body && e != e.Page.Html)
		{
			var entity = world.Entity();
			entity.Set(Node.Default);
			e.Entity = entity.ID;
			_byEntity[e.Entity] = e;
		}
		return e.Entity;
	}

	/// <summary>The entity that holds a text field's `Text` (0: no text field, or not in the world yet).</summary>
	public ulong FieldOf(ulong handle) => Find(handle) is { Kind: ElementKind.TextInput } e ? e.Part : 0;

	/// <summary>What takes the keyboard for the element: a text field's glyph, else its entity.</summary>
	public ulong FocusTargetOf(ulong handle) => Find(handle)?.FocusTarget ?? 0;

	/// <summary>The element an entity stands for (a text field's glyph: the field), 0 for another entity.</summary>
	public ulong ElementOf(ulong entity) => _byEntity.GetValueOrDefault(entity)?.Handle ?? 0;

	/// <summary>The nearest element at or above an entity.</summary>
	public ulong ElementAbove(ulong entity, Query<Data<TinyEcs.Parent>> parents) => Above(entity, parents)?.Handle ?? 0;

	private Element? Above(ulong entity, Query<Data<TinyEcs.Parent>> parents)
	{
		for (var depth = 0; depth < 64 && entity != 0; depth++)
		{
			if (_byEntity.TryGetValue(entity, out var e))
				return e;
			if (!parents.TryGet(entity, out var row))
				return null;
			var (_, p) = row;
			entity = p.Ref.Id;
		}
		return null;
	}
}
