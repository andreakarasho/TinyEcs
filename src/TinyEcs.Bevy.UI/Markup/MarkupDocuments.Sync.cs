using System.Numerics;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI.Markup;

// The DOM to the entities: the cascade over what an edit or an interaction state touched, then the boxes.
public sealed partial class MarkupDocuments
{
	private static readonly ElementState[] Tracked = { ElementState.Hover, ElementState.Active, ElementState.Focus };
	/// The entities that hold an interaction tag, and the element each marks.
	private readonly Dictionary<ulong, Element>[] _marks = { new(), new(), new() };
	private Vector2 _viewport;

	/// The entity got or lost the tag of `state`.
	internal void Mark(ulong entity, ElementState state, bool on, Query<Data<TinyEcs.Parent>> parents)
	{
		var marks = _marks[Array.IndexOf(Tracked, state)];
		Element? e;
		if (!on)
			marks.Remove(entity, out e);
		else if ((e = Above(entity, parents)) != null)
			marks[entity] = e;
		if (e != null)
			e.Page.StatesMoved = e.Page.Dirty = true;
	}

	/// A widget state the element's own entity got or lost (the user's, or code's through the world).
	internal void Mark(ulong entity, ElementState state, bool on, bool selected = false)
	{
		if (!_byEntity.TryGetValue(entity, out var e))
			return;
		ref var has = ref e.HasChecked;
		if (state == ElementState.Disabled) has = ref e.HasDisabled;
		else if (selected) has = ref e.HasSelected;
		// The sync's own write.
		if (has == on)
			return;
		has = on;
		if (state == ElementState.Disabled) e.Disabled = on;
		else if (selected) e.Selected = on;
		else e.Checked = on;
		e.Page.StatesMoved = e.Page.Dirty = true;
	}

	internal void FieldChanged(ulong entity, string value)
	{
		if (_byEntity.TryGetValue(entity, out var e) && e.Kind == ElementKind.TextInput)
			e.Value = value;
	}

	internal void NumberChanged(ulong entity, float value)
	{
		if (_byEntity.TryGetValue(entity, out var e) && e.Kind == ElementKind.Range)
			e.Number = value;
	}

	internal void Sync(Commands commands, FieldQueries fields, ITextMeasurer measurer, Vector2 viewport, float now)
	{
		var resized = viewport != _viewport;
		_viewport = viewport;
		foreach (var p in _pages)
		{
			if (resized)
			{
				// vw / vh: the cascade's font sizes and the boxes' lengths.
				p.Full = p.Dirty = true;
				foreach (var e in p.Order)
				{
					e.Apply = true;
					foreach (var box in e.Pseudos ?? [])
						if (box != null)
							box.Apply = true;
				}
			}
			p.Rules.Viewport = viewport;
			if (p.Dirty && p.Root != 0 && commands.Exists(p.Root))
				Sync(p, commands, fields, measurer, now);
		}
		foreach (var e in _overlays)
			if (e.Alive && e.Node != null)
				WriteNode(commands, e);
		_overlays.Clear();
	}

	private void Sync(Page p, Commands commands, FieldQueries fields, ITextMeasurer measurer, float now)
	{
		p.Dirty = false;
		foreach (var dead in p.Dead)
			commands.Entity(dead).Despawn();
		p.Dead.Clear();
		if (p.OrderDirty)
		{
			p.Order.Clear();
			Collect(p.Html, p.Order);
			p.OrderDirty = false;
		}
		Cascade(p, commands, p.StatesMoved && MoveStates(p), now);
		foreach (var e in p.Order)
		{
			if (e == p.Html)
				continue;
			if (!e.Built)
				Construct(commands, e, measurer);
			if (e.Boxes)
				SyncBoxes(commands, e);
			Project(commands, e);
			if (e.Pseudos != null)
				foreach (var box in e.Pseudos)
					if (box != null)
					{
						if (box.Boxes)
							SyncRuns(commands, box);
						Project(commands, box);
					}
			SyncWidget(commands, e, fields);
		}
		if (p.LinksDirty)
			Link(p, commands);
		if (p.NamesDirty || p.LinksDirty)
			NameElements(p, commands);
		p.Full = p.StatesMoved = p.LinksDirty = p.NamesDirty = false;
	}

	/// The elements the page's last sync restyled, by id.
	internal List<string?> RestyledIn(ulong document) => PageOf(document)!.Order.FindAll(e => e.Restyled).ConvertAll(e => e.Dom.Id);

	private static void Collect(Element e, List<Element> into)
	{
		into.Add(e);
		foreach (var c in e.Dom.Children)
			if (c.Element is { } child)
				Collect(child, into);
	}

	// ── the cascade ─────────────────────────────────────────────────────────

	/// Computes every element's state into `NextState`: hover and press also reach its ancestors. True when one moved.
	private bool MoveStates(Page p)
	{
		foreach (var e in p.Order)
			e.NextState = (e.Checked || e.Selected ? ElementState.Checked : 0) | (e.Disabled ? ElementState.Disabled : 0);
		for (var i = 0; i < _marks.Length; i++)
			foreach (var target in _marks[i].Values)
			{
				if (target.Page != p || !target.Alive)
					continue;
				var focus = Tracked[i] == ElementState.Focus;
				if (focus)
					target.NextState |= ElementState.Focus;
				for (var e = target; e != null; e = e.Parent)
					e.NextState |= focus ? ElementState.FocusWithin : Tracked[i];
			}
		foreach (var e in p.Order)
			if (e.NextState != e.Dom.State)
				return true;
		return false;
	}

	/// Restyles what an edit touched with what it holds, the elements a moved state can reach (hovering a row of a
	/// long list is one row's cascade, not the page's), or all of them.
	private void Cascade(Page p, Commands commands, bool moved, float now)
	{
		var rules = p.Rules;
		var all = p.Full || rules.Sideways && p.Order.Exists(e => e.Stale);
		List<(ElementState Bits, Compound Target)>? targets = null;
		if (moved && !all && rules.Stateful)
		{
			targets = new();
			foreach (var r in rules.Rules)
				if (r.Stateful && !(all |= r.StateTargets == null))
					targets.AddRange(r.StateTargets!);
		}
		// Every state first: a rule may read one of an element that comes after its own.
		ElementState bits = 0;
		foreach (var e in p.Order)
		{
			if (moved)
			{
				e.MovedState = e.NextState ^ e.Dom.State;
				e.Dom.State = e.NextState;
				bits |= e.MovedState;
			}
			e.Restyled = all || e.Stale || e.Style == null || e.Parent is { Restyled: true };
			e.Stale = false;
		}
		if (targets != null && !all && bits != 0)
			foreach (var e in p.Order)
				if (e.Parent is { Restyled: true })
					e.Restyled = true;
				else if (!e.Restyled && e.MovedState != 0)
					foreach (var (read, target) in targets)
						if ((read & e.MovedState) != 0 && target.Matches(e.Dom, MatchContext.Plain))
						{
							e.Restyled = true;
							break;
						}
		foreach (var e in p.Order)
		{
			if (!e.Restyled)
				continue;
			e.RootFont = e.Parent == null ? 16 : p.Html.Style!.FontSize;
			var s = rules.Compute(e.Dom, e.Inline, e.Parent?.Style, e.RootFont, MatchContext.Live)!;
			if (rules.Generates && e != p.Html && e.Kind == ElementKind.Plain)
				Generate(commands, e, s);
			if (s.Same(e.Style))
				continue;
			if (e.Style is { } old)
			{
				Transitions.Start(e, old, s, now);
				e.Boxes |= old[Prop.WhiteSpace] != s[Prop.WhiteSpace] || old[Prop.TextTransform] != s[Prop.TextTransform] || old[Prop.Display] != s[Prop.Display];
				// Its parent may lay it out as inline content now.
				if (e.Parent != null && old.InlineDisplay != s.InlineDisplay)
					e.Parent.Boxes = true;
			}
			e.Style = s;
			e.Apply = true;
		}
	}

	/// Keeps the element's `::before` / `::after` boxes as the cascade says.
	private static void Generate(Commands commands, Element e, Style own)
	{
		for (var slot = 0; slot < 2; slot++)
		{
			var s = e.Page.Rules.Compute(e.Dom, null, own, e.RootFont, MatchContext.Live, slot == 0 ? Pseudo.Before : Pseudo.After);
			var text = s == null ? null : StyleMap.Content(s[Prop.Content], e.Dom) is { } content ? StyleMap.Transform(content, s) : null;
			var box = e.Pseudos?[slot];
			if (text == null)
			{
				if (box != null)
				{
					commands.Entity(box.Entity).Despawn();
					e.Pseudos![slot] = null;
					e.Boxes = true;
				}
				continue;
			}
			if (box == null)
			{
				box = new Element(e.Page, e.Dom, 0) { Generated = true, Parent = e, Entity = commands.Spawn().Id, Built = true, GeneratedRuns = new() { DomNode.TextRun("") } };
				(e.Pseudos ??= new Element?[2])[slot] = box;
				e.Boxes = true;
			}
			if (box.GeneratedRuns[0].Text != text)
			{
				box.GeneratedRuns[0].Text = text;
				box.Boxes = true;
			}
			box.RootFont = e.RootFont;
			if (!s!.Same(box.Style))
			{
				e.Boxes |= box.Style != null && box.Style.InlineDisplay != s.InlineDisplay;
				box.Style = s;
				box.Apply = true;
			}
		}
	}

	// ── the boxes ───────────────────────────────────────────────────────────

	private static readonly char[] Whitespace = { ' ', '\t', '\n', '\r', '\f' };

	/// Makes the entities under `e` those of its DOM children, in their order.
	private void SyncBoxes(Commands commands, Element e)
	{
		e.Boxes = false;
		if (e.Kind is ElementKind.TextInput or ElementKind.Br)
			return;
		var style = e.Style!;
		var space = style.Keyword(Prop.WhiteSpace);
		var preserve = space.StartsWith("pre") || space == "break-spaces";
		// A flex / grid container's children are its items: a whitespace-only run between them is not rendered.
		var items = style.Keyword(Prop.Display) is "flex" or "inline-flex" or "grid" or "inline-grid";
		var shown = e.Dom.Children.FindAll(c => c.Element != null || !c.IsElement);
		var inline = e.HasText = false;
		for (var i = 0; i < shown.Count; i++)
		{
			if (shown[i].Element is { } child)
			{
				inline |= child.Style!.InlineDisplay && child.Kind != ElementKind.Br;
				continue;
			}
			if (shown[i].Verbatim && Hooks.KeepSpaces?.Invoke(e.Dom) == true)
			{
				shown[i].Shown = shown[i].Text;
				e.HasText = true;
				continue;
			}
			var text = StyleMap.Transform(StyleMap.Collapse(shown[i].Text, space), style);
			if (!preserve && i == 0) text = text.TrimStart(Whitespace);
			if (!preserve && i == shown.Count - 1) text = text.TrimEnd(Whitespace);
			shown[i].Shown = text;
			e.HasText |= shown[i].Verbatim || !string.IsNullOrWhiteSpace(text);
		}
		inline |= e.HasText;
		if (e.Pseudos != null)
			foreach (var box in e.Pseudos)
				inline |= box?.Style is { InlineDisplay: true } s && s.Keyword(Prop.Position) is not ("absolute" or "fixed");
		e.Apply |= inline != e.InlineContent;
		e.InlineContent = inline;

		var want = new List<ulong>(shown.Count + 2);
		if (e.Pseudos?[0] is { } before)
			want.Add(before.Entity);
		if (e.Kind == ElementKind.Range)
			want.Add(e.Part);
		foreach (var c in shown)
		{
			if (c.Element is { } child)
			{
				if (child.Entity == 0)
					child.Entity = commands.Spawn().Id;
				want.Add(child.Entity);
				continue;
			}
			// Whitespace between blocks is dropped; between inline items it is a space.
			var drop = !c.Verbatim && (c.Shown.Length == 0 || string.IsNullOrWhiteSpace(c.Shown) && (items || !inline && !preserve));
			if (!WriteRun(commands, c, drop ? null : c.Shown))
				continue;
			want.Add(c.Run!.Entity);
			// A new run needs its element's font and colour.
			e.Apply |= !c.Run.Styled;
		}
		if (e.Pseudos?[1] is { } after)
			want.Add(after.Entity);
		Place(commands, e, want);
	}

	/// The run of a generated box.
	private static void SyncRuns(Commands commands, Element box)
	{
		box.Boxes = false;
		var run = box.GeneratedRuns[0];
		box.HasText = box.InlineContent = WriteRun(commands, run, run.Text.Length == 0 ? null : run.Text);
		box.Apply = true;
		Place(commands, box, box.HasText ? new() { run.Run!.Entity } : new());
	}

	/// The run's entity with `text`, or none (null). True when it has one.
	private static bool WriteRun(Commands commands, DomNode node, string? text)
	{
		var run = node.Run;
		if (text == null)
		{
			if (run != null)
				commands.Entity(run.Entity).Despawn();
			node.Run = null;
			return false;
		}
		if (run == null)
			node.Run = new TextRunBox { Entity = commands.Spawn().Insert(Node.Default with { FlexShrink = 1 }).Insert(new Text(text)).Id, Text = text };
		else if (run.Text != text)
			commands.Entity(run.Entity).Insert(new Text(run.Text = text));
		return true;
	}

	/// Makes `want` the page's entities under `e`, moving only what is out of place.
	private static void Place(Commands commands, Element e, List<ulong> want)
	{
		var kids = e.Kids;
		if (kids.Count > 0)
		{
			var keep = new HashSet<ulong>(want);
			kids.RemoveAll(k => !keep.Contains(k));
		}
		for (var i = 0; i < want.Count; i++)
		{
			if (i < kids.Count && kids[i] == want[i])
				continue;
			kids.Remove(want[i]);
			kids.Insert(i, want[i]);
			commands.AddChild(e.Entity, want[i], i);
		}
	}

	/// How controls and pictures are called: as their attributes say, else as their label, else by what a browser takes then.
	private static void NameElements(Page p, Commands commands)
	{
		Dictionary<Element, string>? labels = null;
		foreach (var e in p.Order)
			if (e.LabelTarget is { } target)
				(labels ??= new()).TryAdd(target, e.Dom.TextContent().Trim());
		foreach (var e in p.Order)
		{
			if (e == p.Html)
				continue;
			var name = Said(e.Dom.Attr("aria-label")) ?? Said(labels?.GetValueOrDefault(e)) ?? (e.Dom.Tag == "img" ? Said(e.Dom.Attr("alt")) : null)
				?? (e.Interactive ? Said(e.Dom.Attr("title")) : null) ?? Said(e.Dom.Attr("placeholder"));
			if (name == e.Name)
				continue;
			e.Name = name;
			var c = commands.Entity(e.FocusTarget);
			if (name != null) c.Insert(new AccessibleLabel(name));
			else c.Remove<AccessibleLabel>();
		}

		static string? Said(string? name) => string.IsNullOrWhiteSpace(name) ? null : name;
	}

	/// `label`s: a click on one acts on its control (`for=`, or the one inside). Radio buttons: one group per
	/// `name`, on the nearest element holding them all.
	private void Link(Page p, Commands commands)
	{
		static bool Labelable(Element? e) => e is { Kind: ElementKind.TextInput } or { Dom.Tag: "input" };
		var radios = new Dictionary<string, List<Element>>();
		foreach (var e in p.Order)
			if (e.Dom.Tag == "label")
			{
				e.LabelTarget = e.Dom.Attr("for") is { } id ? p.Ids.GetValueOrDefault(id) : e.Dom.SelfAndDescendants().Select(d => d.Element).FirstOrDefault(Labelable);
				if (!Labelable(e.LabelTarget)) e.LabelTarget = null;
				else Pickable(commands.Entity(e.Entity), e);
			}
			else if (e.Dom.Tag == "input" && InputType(e.Dom) == "radio")
			{
				var name = e.Dom.Attr("name") ?? "";
				if (!radios.TryGetValue(name, out var members))
					radios[name] = members = new();
				members.Add(e);
			}
		var owners = new Dictionary<Element, string>();
		foreach (var (name, members) in radios)
		{
			var owner = members[0].Parent;
			while (owner != null && !members.TrueForAll(m => m.Dom.IsWithin(owner.Dom)))
				owner = owner.Parent;
			if (owner != null && owner != p.Html && !owners.TryAdd(owner, name))
				CssValue.WarnOnce($"radio groups `{owners[owner]}` and `{name}` share their nearest container: wrap each group in its own element");
		}
		foreach (var e in p.Order)
		{
			var want = owners.ContainsKey(e);
			if (want == e.RadioGroup)
				continue;
			e.RadioGroup = want;
			if (want) commands.Entity(e.Entity).Insert(new Widgets.RadioGroup()).Insert(new Widgets.SelfUpdate());
			else commands.Entity(e.Entity).Remove<Widgets.RadioGroup>().Remove<Widgets.SelfUpdate>();
		}
	}

	/// The control a click on the entity acts on through a label; null without one (or on the control itself).
	internal Element? Labelled(ulong entity, Query<Data<TinyEcs.Parent>> parents)
	{
		var e = Above(entity, parents);
		for (var up = e; up != null; up = up.Parent)
			if (up.LabelTarget is { } target)
				return target.Alive && !target.Disabled && !e!.Dom.IsWithin(target.Dom) ? target : null;
		return null;
	}
}
