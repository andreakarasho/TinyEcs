using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.UI;

// Keyboard focus, bevy_input_focus-style: ONE resource names the entity that
// receives keyboard input; widgets react to the entity triggers fired on it.
//
//   InputFocus            the focused entity (0 = none). Anything may write it.
//   Focusable             a left press on the entity takes focus.
//   AutoFocus             the entity takes focus when spawned.
//   FocusGained/FocusLost entity triggers, fired when InputFocus changes hands
//                         (and the Focused marker moves with them).
//   UiKeyCapture          keys a focused widget (or its ancestor) handles itself.
//   FocusedKey/FocusedChar bubbling entity triggers: each key press edge and each
//                         composed char, dispatched to the focused entity.
//   TabIndex + TabGroup   Tab / Shift+Tab walk the focusable entities.
//
// Key capture: a focused entity that edits text (EditableText) claims the keys
// that type or move the caret — printable keys, Backspace/Delete, Left/Right/
// Home/End, plus Enter/Tab/Up/Down/PageUp/PageDown when it is multiline. The
// dispatcher consumes those on KeyboardInput in Stage.First, before the host's
// game readers (hotkeys, movement), so a key typed into a field never also
// fires a binding. Enter / Tab / Escape / function keys stay visible to the
// host in a single-line field (submit, next field, close). UiFocusPassthrough
// opts a focused entity out (an always-focused chat line, which shares its keys
// with the game). The editor itself reads the Raw edges.

/// <summary>The entity that receives keyboard input, 0 = none.</summary>
public sealed class InputFocus
{
	public ulong Entity { get; set; }
	/// <summary>Tab with nothing focused goes to the first stop; off when the host uses the key itself.</summary>
	public bool TabFromNothing = true;
	/// <summary>Whether the keyboard belongs to another window of the program than the one that shows the UI: then the UI gets no keys and no characters,
	/// and <see cref="Entity"/> stays as it is. Host-fed; false for a host that does not tell.</summary>
	public bool IsKeyboardElsewhere;

	public ulong Get() => Entity;
	public void Set(ulong entity) => Entity = entity;
	public void Clear() => Entity = 0;
}

/// <summary>Resource: whether to show which element has the <see cref="InputFocus"/>. True once Tab or a direction moved it, false again when an element is pressed. The library shows
/// nothing by itself: it is for what draws the frame around a <see cref="Focused"/> element.</summary>
public sealed class InputFocusVisible
{
	/// <summary>False unless set.</summary>
	public bool Value;
}

/// <summary>A left press on this entity, or on what it holds, gives it <see cref="InputFocus"/>; a press on another
/// element takes it away again.</summary>
public struct Focusable;

/// <summary>Take <see cref="InputFocus"/> as soon as it is inserted (then removed —
/// a one-shot request).</summary>
public struct AutoFocus;

/// <summary>Entity trigger: the entity just became <see cref="InputFocus"/>.</summary>
public struct FocusGained;

/// <summary>Entity trigger: the entity stopped being <see cref="InputFocus"/>.</summary>
public struct FocusLost;

/// <summary>Bubbling entity trigger: a key press edge while the target holds focus.</summary>
public struct FocusedKey
{
	public KeyCode Key;
	public bool Shift, Ctrl, Alt;
}

/// <summary>Bubbling entity trigger: one composed character typed while the target holds focus.</summary>
public struct FocusedChar
{
	public char Value;
}

/// <summary>Focused, but the keyboard is shared with the host: the dispatcher
/// consumes nothing for it (triggers still fire).</summary>
public struct UiFocusPassthrough;

/// <summary>Key groups a focused widget owns (see <see cref="UiKeyCapture"/>).</summary>
[Flags]
public enum UiKeys : byte
{
	None = 0,
	/// <summary>Enter, Space.</summary>
	Activate = 1 << 0,
	/// <summary>Up, Down.</summary>
	Vertical = 1 << 1,
	/// <summary>Left, Right.</summary>
	Horizontal = 1 << 2,
	/// <summary>Home, End.</summary>
	HomeEnd = 1 << 3,
	/// <summary>PageUp, PageDown.</summary>
	Paging = 1 << 4,
	Escape = 1 << 5,
	Arrows = Vertical | Horizontal,
}

/// <summary>The keys a widget handles itself when it — or a descendant — holds
/// <see cref="InputFocus"/>: the focus dispatcher consumes them on
/// <see cref="KeyboardInput"/> in Stage.First, before the host's game readers, so a
/// focused button's Enter never also fires a hotkey and a list's arrows never walk
/// the player. The widget plugins insert it on their roles (Button: Activate,
/// ListBox: Vertical + HomeEnd, …) unless one is already there.</summary>
public struct UiKeyCapture
{
	public UiKeys Keys;
	public UiKeyCapture(UiKeys keys) => Keys = keys;
}

/// <summary>Tab-navigation order inside the nearest <see cref="TabGroup"/>
/// (ascending; ties keep tree order). Negative = focusable but skipped by Tab.</summary>
public struct TabIndex
{
	public int Value;
	public TabIndex(int value) => Value = value;
}

/// <summary>A Tab-navigation scope. Groups are visited by ascending Order.
/// Modal: Tab from inside the group cycles within it and never leaves.</summary>
public struct TabGroup
{
	public int Order;
	public bool Modal;
}

public sealed class UiFocusPlugin : IPlugin
{
	/// <summary>Stage.First: key capture + FocusedKey/FocusedChar dispatch + Tab
	/// navigation. Hosts order their input feed before it and their game key
	/// readers after it.</summary>
	public const string DispatchLabel = "ui:focus_dispatch";

	public void Build(App app)
	{
		if (!app.HasResource<InputFocus>()) app.AddResource(new InputFocus());
		if (!app.HasResource<InputFocusVisible>()) app.AddResource(new InputFocusVisible());
		app.AddPlugin(new InputPlugin());

		app.AddSystem((
				Commands commands,
				ResMut<InputFocus> focus,
				ResMut<InputFocusVisible> visible,
				ResMut<KeyboardInput> kb,
				EventReader<CharInput> chars,
				Query<Data<EditableText>> editables,
				Query<Data<MultilineText>> multilines,
				Query<Data<UiFocusPassthrough>> passthrough,
				TabStops stops,
				Query<Data<UiKeyCapture>> keyCapture) =>
			{
				var before = focus.Value.Entity;
				Dispatch(commands, focus, kb, chars, editables, multilines, passthrough, stops, keyCapture);
				visible.Value.Value |= focus.Value.Entity != before; // by Tab
			})
			.InStage(Stage.First)
			.Label(DispatchLabel)
			.SingleThreaded()
			.Build();

		app.AddSystem((Commands commands, Res<InputFocus> focus, Local<ulong> previous) =>
				FireFocusChange(commands, focus, previous))
			.InStage(Stage.PostUpdate)
			.SingleThreaded()
			.Build();

		app.AddObserver<On<UiPointerDown>, ResMut<InputFocus>, ResMut<InputFocusVisible>, Query<Data<Focusable>>, Query<Data<UiFocusPassthrough>>, Query<Data<TinyEcs.Parent>>>((t, focus, visible, focusables, passthrough, parents) =>
		{
			visible.Value.Value = false;
			if (Widgets.WidgetTree.Nearest(t.EntityId, focusables, parents) is var target and not 0)
				focus.Value.Entity = target;
			// A text field keeps its own rules.
			else if (focusables.Contains(focus.Value.Entity) && !passthrough.Contains(focus.Value.Entity)
				&& !Widgets.WidgetTree.IsDescendantOrSelf(t.EntityId, focus.Value.Entity, parents))
				focus.Value.Clear();
		});

		app.AddObserver<OnAdd<AutoFocus>, Commands, ResMut<InputFocus>>((t, commands, focus) =>
		{
			focus.Value.Entity = t.EntityId;
			commands.Entity(t.EntityId).Remove<AutoFocus>();
		});
	}

	private static void FireFocusChange(Commands commands, Res<InputFocus> focus, Local<ulong> previous)
	{
		var now = focus.Value.Entity;
		if (now == previous.Value) return;
		if (previous.Value != 0 && commands.Exists(previous.Value))
		{
			commands.Entity(previous.Value).Remove<Focused>();
			commands.Entity(previous.Value).EmitTrigger(new FocusLost());
		}
		if (now != 0 && commands.Exists(now))
		{
			commands.Entity(now).Insert(new Focused());
			commands.Entity(now).EmitTrigger(new FocusGained());
		}
		previous.Value = now;
	}

	internal static void Dispatch(
		Commands commands,
		ResMut<InputFocus> focus,
		ResMut<KeyboardInput> kb,
		EventReader<CharInput> chars,
		Query<Data<EditableText>> editables,
		Query<Data<MultilineText>> multilines,
		Query<Data<UiFocusPassthrough>> passthrough,
		TabStops stops,
		Query<Data<UiKeyCapture>> keyCapture)
	{
		if (focus.Value.IsKeyboardElsewhere)
			return; // the characters are read all the same: a reader keeps none
		var target = focus.Value.Entity;
		var k = kb.Value;
		// Nobody means a widget that is hidden or behind a modal. A text or an element of the app's own may be so and still take keys.
		if (target == 0 || !commands.Exists(target)
			|| stops.IsOutOfReach(target) && !editables.Contains(target) && !passthrough.Contains(target) && WidgetKeys(target, keyCapture, stops.Parents) != UiKeys.None)
		{
			foreach (var _ in chars.Read()) { }
			NavigateTab(k, focus.Value, passthrough, stops);
			return;
		}

		var capture = KeyCaptureMode.None;
		if (editables.TryGet(target, out var editRow) && !passthrough.Contains(target))
		{
			var (_, edit) = editRow;
			capture = edit.Ref.Multiline || multilines.Contains(target) ? KeyCaptureMode.Multiline : KeyCaptureMode.Text;
		}
		var widgetKeys = passthrough.Contains(target) ? UiKeys.None : WidgetKeys(target, keyCapture, stops.Parents);

		bool shift = Held(k, KeyCode.LeftShift) || Held(k, KeyCode.RightShift);
		bool ctrl = Held(k, KeyCode.LeftControl) || Held(k, KeyCode.RightControl);
		bool alt = Held(k, KeyCode.LeftAlt) || Held(k, KeyCode.RightAlt);
		var ec = commands.Entity(target);
		foreach (var key in k.PressedKeys)
		{
			if (k.IsPressedOnceRaw(key) && !k.IsConsumed(key))
				ec.EmitTrigger(new FocusedKey { Key = key, Shift = shift, Ctrl = ctrl, Alt = alt }, propagate: true);
			if ((capture != KeyCaptureMode.None && Captures(capture, key)) || Captures(widgetKeys, key))
				k.Consume(key);
		}
		foreach (var ev in chars.Read())
			ec.EmitTrigger(new FocusedChar { Value = ev.Value }, propagate: true);

		NavigateTab(k, focus.Value, passthrough, stops);
	}

	private static bool Held(KeyboardInput k, KeyCode key) => k.IsPressedRaw(key) || k.IsPressedOnceRaw(key);

	// The focused entity's own capture plus its ancestors': a FocusedKey bubbles,
	// so a menu item's Up/Down is the menu's to handle (and to claim).
	internal static UiKeys WidgetKeys(ulong target, Query<Data<UiKeyCapture>> keyCapture, Query<Data<TinyEcs.Parent>> parents)
	{
		var keys = UiKeys.None;
		var e = target;
		for (var depth = 0; depth < 64 && e != 0; depth++)
		{
			if (keyCapture.TryGet(e, out var row))
			{
				var (_, kc) = row;
				keys |= kc.Ref.Keys;
			}
			if (!parents.TryGet(e, out var p)) break;
			var (_, parent) = p;
			e = parent.Ref.Id;
		}
		return keys;
	}

	private static bool Captures(UiKeys keys, KeyCode key) => key switch
	{
		KeyCode.Enter or KeyCode.Space => (keys & UiKeys.Activate) != 0,
		KeyCode.Up or KeyCode.Down => (keys & UiKeys.Vertical) != 0,
		KeyCode.Left or KeyCode.Right => (keys & UiKeys.Horizontal) != 0,
		KeyCode.Home or KeyCode.End => (keys & UiKeys.HomeEnd) != 0,
		KeyCode.PageUp or KeyCode.PageDown => (keys & UiKeys.Paging) != 0,
		KeyCode.Escape => (keys & UiKeys.Escape) != 0,
		_ => false,
	};

	private enum KeyCaptureMode : byte { None, Text, Multiline }

	private static bool Captures(KeyCaptureMode mode, KeyCode key)
	{
		switch (key)
		{
			case KeyCode.Back:
			case KeyCode.Delete:
			case KeyCode.Left:
			case KeyCode.Right:
			case KeyCode.Home:
			case KeyCode.End:
			case KeyCode.Space:
				return true;
			case KeyCode.Up:
			case KeyCode.Down:
			case KeyCode.PageUp:
			case KeyCode.PageDown:
			case KeyCode.Enter:
			case KeyCode.Tab:
				return mode == KeyCaptureMode.Multiline;
		}
		var v = (int)key;
		return v is >= (int)KeyCode.D0 and <= (int)KeyCode.D9
			or >= (int)KeyCode.A and <= (int)KeyCode.Z
			or >= (int)KeyCode.NumPad0 and <= (int)KeyCode.Divide
			or >= (int)KeyCode.OemSemicolon and <= (int)KeyCode.OemTilde
			or >= (int)KeyCode.OemOpenBrackets and <= (int)KeyCode.Oem8
			or (int)KeyCode.OemBackslash;
	}

	// ── Tab navigation ────────────────────────────────────────────────────

	private static void NavigateTab(KeyboardInput k, InputFocus focus, Query<Data<UiFocusPassthrough>> passthrough, TabStops stops)
	{
		if (!k.IsPressedOnce(KeyCode.Tab)) return;
		// A line sharing its keys with the host leaves Tab to it; so does nothing focused when Tab is the host's key.
		if (passthrough.Contains(focus.Entity) || focus.Entity == 0 && !focus.TabFromNothing) return;
		bool back = k.IsPressedRaw(KeyCode.LeftShift) || k.IsPressedOnceRaw(KeyCode.LeftShift)
			|| k.IsPressedRaw(KeyCode.RightShift) || k.IsPressedOnceRaw(KeyCode.RightShift);
		var next = stops.Next(focus.Entity, back);
		if (next == 0) return;
		focus.Entity = next;
		k.Consume(KeyCode.Tab);
	}
}

/// <summary>What Tab walks: the <see cref="TabIndex"/> entities by <see cref="TabGroup"/>, then index, then tree order. In a radio group or a tab list only the chosen item is a stop (the first when
/// none is).</summary>
public sealed class TabStops : CompositeSystemParam
{
	internal readonly Query<Data<TabIndex>> Tabbable;
	private readonly Query<Data<TabGroup>> _groups;
	internal readonly Query<Data<TinyEcs.Parent>> Parents;
	private readonly Query<Data<TinyEcs.Children>> _children;
	private readonly Query<Data<Node>> _nodes;
	private readonly Query<Data<InteractionDisabled>> _disabled;
	private readonly Query<Data<Widgets.RadioGroup>> _radioGroups;
	private readonly Query<Data<Widgets.TabList>> _tabLists;
	private readonly Query<Data<Widgets.RadioButton>> _radios;
	private readonly Query<Data<Widgets.Tab>> _tabs;
	private readonly Query<Data<Checked>> _checked;
	private readonly Query<Data<Selected>> _selected;
	private readonly Query<Data<UiModal>> _modals;

	public TabStops()
	{
		Tabbable = Add(new Query<Data<TabIndex>>());
		_groups = Add(new Query<Data<TabGroup>>());
		Parents = Add(new Query<Data<TinyEcs.Parent>>());
		_children = Add(new Query<Data<TinyEcs.Children>>());
		_nodes = Add(new Query<Data<Node>>());
		_disabled = Add(new Query<Data<InteractionDisabled>>());
		_radioGroups = Add(new Query<Data<Widgets.RadioGroup>>());
		_tabLists = Add(new Query<Data<Widgets.TabList>>());
		_radios = Add(new Query<Data<Widgets.RadioButton>>());
		_tabs = Add(new Query<Data<Widgets.Tab>>());
		_checked = Add(new Query<Data<Checked>>());
		_selected = Add(new Query<Data<Selected>>());
		_modals = Add(new Query<Data<UiModal>>());
	}

	private readonly record struct Stop(ulong Entity, ulong Group, int GroupOrder, int Index, int[] Path);

	/// <summary>The entity Tab (or Shift+Tab when <paramref name="back"/>) moves focus
	/// to from <paramref name="current"/>; 0 when there is nowhere to go.</summary>
	public ulong Next(ulong current, bool back)
	{
		var modalGroup = ModalGroupOf(current);
		var stops = new List<Stop>();
		foreach (var (ent, idx) in Tabbable)
		{
			var group = GroupOf(ent.Ref, out var order);
			if (idx.Ref.Value < 0 || modalGroup != 0 && group != modalGroup || _disabled.Contains(ent.Ref) || Hidden(ent.Ref) || !RovingStop(ent.Ref))
				continue;
			stops.Add(new Stop(ent.Ref, group, order, idx.Ref.Value, PathOf(ent.Ref)));
		}
		if (stops.Count == 0) return 0;
		stops.Sort(static (a, b) =>
		{
			var c = a.GroupOrder.CompareTo(b.GroupOrder);
			if (c == 0) c = a.Group.CompareTo(b.Group);
			if (c == 0) c = a.Index.CompareTo(b.Index);
			return c != 0 ? c : a.Path.AsSpan().SequenceCompareTo(b.Path);
		});

		var at = stops.FindIndex(s => s.Entity == current);
		if (at < 0) return back ? stops[^1].Entity : stops[0].Entity;
		var n = stops.Count;
		return stops[(at + (back ? n - 1 : 1)) % n].Entity;
	}

	/// <summary>The group around an entity that Tab does not leave; 0 for none.</summary>
	internal ulong ModalGroupOf(ulong entity)
	{
		var group = entity != 0 ? GroupOf(entity, out _) : 0;
		if (group == 0 || !_groups.TryGet(group, out var row)) return 0;
		var (_, g) = row;
		return g.Ref.Modal ? group : 0;
	}

	/// <summary>Whether an entity is shown, enabled and in a modal group, if there is one.</summary>
	internal bool IsReachable(ulong entity, ulong modalGroup)
		=> !_disabled.Contains(entity) && !Hidden(entity) && (modalGroup == 0 || GroupOf(entity, out _) == modalGroup);

	/// <summary>Whether it is hidden, or behind an open <see cref="UiModal"/>.</summary>
	internal bool IsOutOfReach(ulong entity) => Hidden(entity) || UiGesturePick.InertUnder(entity, _modals, Parents) != 0;

	internal ulong ParentOf(ulong entity)
	{
		if (!Parents.TryGet(entity, out var row)) return 0;
		var (_, p) = row;
		return p.Ref.Id;
	}

	/// The entity's place in the tree: its root, then each ancestor's index among its siblings.
	private int[] PathOf(ulong entity)
	{
		var path = new List<int>();
		for (var e = entity; path.Count < 64;)
		{
			var parent = ParentOf(e);
			if (parent == 0 || !_children.TryGet(parent, out var row))
			{
				path.Add((int)(uint)e);
				break;
			}
			var (_, kids) = row;
			var at = 0;
			foreach (var child in kids.Ref)
			{
				if (child == e) break;
				at++;
			}
			path.Add(at);
			e = parent;
		}
		path.Reverse();
		return path.ToArray();
	}

	private ulong GroupOf(ulong entity, out int order)
	{
		order = 0;
		var group = Widgets.WidgetTree.Nearest(entity, _groups, Parents);
		if (group != 0 && _groups.TryGet(group, out var row))
		{
			var (_, g) = row;
			order = g.Ref.Order;
		}
		return group;
	}

	private bool Hidden(ulong entity)
	{
		var e = entity;
		for (var depth = 0; depth < 64 && e != 0; depth++, e = ParentOf(e))
			if (_nodes.TryGet(e, out var row))
			{
				var (_, node) = row;
				if (node.Ref.Display == Display.None) return true;
			}
		return false;
	}

	private bool RovingStop(ulong entity)
	{
		var radio = _radios.Contains(entity);
		if (!radio && !_tabs.Contains(entity)) return true;
		var owner = radio ? Widgets.WidgetTree.Nearest(entity, _radioGroups, Parents) : Widgets.WidgetTree.Nearest(entity, _tabLists, Parents);
		if (owner == 0 || Chosen(entity)) return true;
		var members = new List<ulong>();
		if (radio) Widgets.WidgetTree.Collect(owner, _radios, _children, _nodes, _disabled, members);
		else Widgets.WidgetTree.Collect(owner, _tabs, _children, _nodes, _disabled, members);
		return members.Count > 0 && members[0] == entity && !members.Exists(Chosen);
	}

	private bool Chosen(ulong entity) => _checked.Contains(entity) || _selected.Contains(entity);
}
