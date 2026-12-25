using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.UI.Widgets;

namespace TinyEcs.Bevy.UI;

// What a screen reader is told of the UI, without a screen reader: AccessibilityTree
// has it, and ActionRequest is what one asks for. A backend for a platform turns
// AccessibilityRequested on, reads the tree when its Version went on, and sends the
// requests. Names are those of bevy_a11y and AccessKit.

/// <summary>What an element is for who does not see it; the names are those of AccessKit.</summary>
public enum AccessibilityRole : byte
{
	/// <summary>Something with a name of which no more is known.</summary>
	Unknown,
	Label, Image, Heading, Link,
	Button, CheckBox, Switch, RadioButton, RadioGroup, Slider, ProgressIndicator,
	TextInput, MultilineTextInput, PasswordInput,
	ListBox, ListBoxOption, Menu, MenuItem, TabList, Tab, TabPanel,
	Dialog, Alert, Group,
}

/// <summary>Component: puts an element in the <see cref="AccessibilityTree"/>, or says better what one is that is there already. Widgets, fields and dialogs need none.
/// Write it in place.</summary>
public struct AccessibilityNode
{
	/// <summary><see cref="AccessibilityRole.Unknown"/> leaves it to the other components.</summary>
	public AccessibilityRole Role;
	/// <summary>What it shows, as the "70%" of a bar of health. Null: what its components say.</summary>
	public string? Value;
}

/// <summary>Component: how an element is called, for one without a text in it as a button with a picture. Write it in place.</summary>
public struct AccessibleLabel
{
	/// <summary>The name.</summary>
	public string Value;

	/// <summary>The name.</summary>
	public AccessibleLabel(string value) => Value = value;
}

/// <summary>Component: the <see cref="Text"/> of this element is read on its own. Texts in a button and the like are its name, and need none; what has none is not read.</summary>
public struct Label;

/// <summary>Resource: whether something reads the <see cref="AccessibilityTree"/>. It is made only then. A backend sets it.</summary>
public sealed class AccessibilityRequested
{
	/// <summary>False unless set.</summary>
	public bool Value;
}

/// <summary>What is true of an element of the <see cref="AccessibilityTree"/>.</summary>
[Flags]
public enum AccessibilityStates : ushort
{
	None = 0,
	Disabled = 1 << 0,
	/// <summary>It can have the <see cref="InputFocus"/>.</summary>
	Focusable = 1 << 1,
	/// <summary>A check box, switch or radio button is on.</summary>
	Checked = 1 << 2,
	Selected = 1 << 3,
	/// <summary>A button of a menu, whose menu is open.</summary>
	Expanded = 1 << 4,
	/// <summary>It opens a menu.</summary>
	HasPopup = 1 << 5,
	ReadOnly = 1 << 6,
	/// <summary>Nothing outside of this dialog can be used.</summary>
	Modal = 1 << 7,
}

/// <summary>An element of the <see cref="AccessibilityTree"/>.</summary>
public readonly record struct AccessibilityElement
{
	/// <summary>The entity: what an <see cref="ActionRequest"/> names.</summary>
	public ulong Entity { get; init; }
	/// <summary>The element it is in, which comes before it; 0 for the window.</summary>
	public ulong Parent { get; init; }
	/// <summary>What it is.</summary>
	public AccessibilityRole Role { get; init; }
	/// <summary>How it is called.</summary>
	public string? Label { get; init; }
	/// <summary>What it says or holds. Null for a password.</summary>
	public string? Value { get; init; }
	/// <summary>What is true of it.</summary>
	public AccessibilityStates States { get; init; }
	/// <summary>Where it is shown, in the units of <see cref="ComputedNode.Position"/>: the top left of the upright box around it, also under a <see cref="UiTransform"/>.</summary>
	public Vector2 Position { get; init; }
	/// <summary>On whose surface that is, as <see cref="ComputedNode.Camera"/>.</summary>
	public ulong Camera { get; init; }
	/// <summary>How large that box is.</summary>
	public Vector2 Size { get; init; }
	/// <summary>The value, the least, the most and the step of a slider; null for all else.</summary>
	public (float Value, float Min, float Max, float Step)? Number { get; init; }
}

/// <summary>Resource: what of the UI is there for who does not see it, of the last layout. Empty until <see cref="AccessibilityRequested"/>.</summary>
public sealed class AccessibilityTree
{
	internal List<AccessibilityElement> Now = [], Before = [];

	/// <summary>Each before those in it, in the order of the tree.</summary>
	public ReadOnlySpan<AccessibilityElement> Elements => CollectionsMarshal.AsSpan(Now);
	/// <summary>Which has the <see cref="InputFocus"/>; 0 for none of them.</summary>
	public ulong Focus { get; internal set; }
	/// <summary>Goes on when anything of it changed.</summary>
	public uint Version { get; internal set; }
}

/// <summary>What a screen reader asks an element for.</summary>
public enum AccessibilityAction : byte
{
	/// <summary>As a <see cref="UiClick"/> in its middle.</summary>
	Click,
	/// <summary>Gives it the <see cref="InputFocus"/>.</summary>
	Focus,
	/// <summary>A slider: one <see cref="SliderStep"/> more.</summary>
	Increment,
	/// <summary>A slider: one less.</summary>
	Decrement,
	/// <summary>A slider: to <see cref="ActionRequest.Value"/>.</summary>
	SetValue,
}

/// <summary>Event: a backend sends it when a screen reader asks for something. What is disabled, hidden, behind an open <see cref="UiModal"/> or no more there does nothing.</summary>
public struct ActionRequest
{
	/// <summary>An <see cref="AccessibilityElement.Entity"/>.</summary>
	public ulong Target;
	/// <summary>What to do.</summary>
	public AccessibilityAction Action;
	/// <summary>For <see cref="AccessibilityAction.SetValue"/>.</summary>
	public float Value;
}

/// <summary>
/// Makes the <see cref="AccessibilityTree"/> and does what an <see cref="ActionRequest"/> asks for. It speaks to no screen reader: that takes a backend, of which there is none yet.
/// </summary>
public sealed class UiAccessibilityPlugin : IPlugin
{
	/// <summary>Reads the UI after its layout, in <see cref="UiPlugin.UiStage"/>. A backend comes after it.</summary>
	public static readonly SystemSet UpdateSet = new("ui:accessibility");

	/// <inheritdoc/>
	public void Build(App app)
	{
		app.AddPlugin(new UiFocusPlugin());
		app.AddResource(new AccessibilityRequested());
		var tree = new AccessibilityTree();
		app.AddResource(tree);
		var reader = new AccessibilityReader(app.GetWorld(), tree);

		app.AddSystem((Query<View<Node>, Without<Parent>> roots, Query<View<GhostNode>, Filter<Without<Node>, Without<Parent>>> ghosts, Query<View<CheckboxLabel>> captions, Res<InputFocus> focus, Res<UiLayoutContext> layout)
				=> reader.Read(roots, ghosts, captions, focus.Value.Entity, layout.Value))
			.InStage(UiPlugin.UiStage).InSet(UiPlugin.RenderSet).InSet(UpdateSet).RunIf((Res<AccessibilityRequested> requested) => requested.Value.Value)
			.SingleThreaded().Build();

		app.AddSystem((
				EventReader<ActionRequest> requests, Commands commands, ResMut<InputFocus> focus, Query<View<Node>, Without<InteractionDisabled>> nodes,
				Res<UiLayoutContext> layout, Query<View<Focusable>> focusable, Query<View<TextInput>> fields,
				Query<View<SliderValue, SliderRange, SliderStep>, Filter<With<Slider>, Optional<SliderStep>>> sliders, UiGesturePick pick) =>
			{
				foreach (var request in requests.Read())
				{
					if (!nodes.Contains(request.Target) || !pick.IsInReach(request.Target, layout.Value))
						continue;
					switch (request.Action)
					{
						case AccessibilityAction.Click:
							layout.Value.TryGetElementBounds(request.Target, out var box);
							commands.Entity(request.Target).EmitTrigger(new UiClick { Position = new(box.X + box.Width / 2, box.Y + box.Height / 2) }, propagate: true);
							break;
						case AccessibilityAction.Focus:
							if (focusable.Contains(request.Target) || fields.Contains(request.Target))
								focus.Value.Set(request.Target);
							break;
						default:
							if (!sliders.TryGet(request.Target, out var row))
								break;
							var (_, value, range, step) = row;
							var by = step.IsValid() ? step.Ref.Value : 1;
							var wanted = request.Action switch
							{
								AccessibilityAction.Increment => value.Ref.Value + by,
								AccessibilityAction.Decrement => value.Ref.Value - by,
								_ => request.Value,
							};
							if (float.IsNaN(wanted))
								break;
							commands.Entity(request.Target).EmitTrigger(
								new ValueChange<float> { Source = request.Target, Value = range.Ref.Clamp(wanted), IsFinal = true }, propagate: true);
							break;
					}
				}
			})
			.InStage(Stage.PreUpdate).Build();
	}
}

/// <summary>Walks the UI and writes the <see cref="AccessibilityTree"/>.</summary>
internal sealed class AccessibilityReader(World world, AccessibilityTree tree)
{
	private readonly List<char> _text = [];
	private readonly List<ulong> _roots = [];
	// Names put together from several texts, by entity: the same string again while they stay.
	private readonly Dictionary<ulong, string> _names = [];
	private readonly Dictionary<ulong, ulong> _captions = [], _openMenus = [];

	public void Read(Query<View<Node>, Without<Parent>> roots, Query<View<GhostNode>, Filter<Without<Node>, Without<Parent>>> ghosts, Query<View<CheckboxLabel>> captions, ulong focus, UiLayoutContext layout)
	{
		(tree.Now, tree.Before) = (tree.Before, tree.Now);
		tree.Now.Clear();
		_captions.Clear();
		foreach (var (entity, caption) in captions)
			_captions[caption.Ref.Target] = entity.Ref;
		// In the order they were made in, not in that of their components.
		_roots.Clear();
		foreach (var (entity, _) in roots)
			_roots.Add(entity.Ref);
		foreach (var (entity, _) in ghosts)
			_roots.Add(entity.Ref);
		_roots.Sort();
		_openMenus.Clear();
		// Menus are often no children of their buttons: those that are open are known first.
		foreach (var root in _roots)
			FindMenus(root, layout);
		foreach (var root in _roots)
			Walk(root, 0, layout);

		var has = false;
		foreach (ref readonly var element in CollectionsMarshal.AsSpan(tree.Now))
			has |= element.Entity == focus;
		var now = has ? focus : 0;
		if (now == tree.Focus && CollectionsMarshal.AsSpan(tree.Now).SequenceEqual(CollectionsMarshal.AsSpan(tree.Before)))
			return;
		tree.Focus = now;
		tree.Version++;
		// Those of entities that are gone.
		if (_names.Count > 2 * tree.Now.Count + 64)
			_names.Clear();
	}

	// Or goes through it, for a ghost.
	private bool IsShown(ulong entity) => world.Exists(entity) && (world.Has<Node>(entity) ? world.Get<Node>(entity).Display != Display.None : world.Has<GhostNode>(entity));

	private void FindMenus(ulong entity, UiLayoutContext layout)
	{
		if (!IsShown(entity))
			return;
		if (world.Has<MenuPopup>(entity) && !layout.IsHidden(entity))
			_openMenus[world.Get<MenuPopup>(entity).Owner] = entity;
		if (world.Has<Children>(entity))
			foreach (var child in world.Get<Children>(entity))
				FindMenus(child, layout);
	}

	private void Walk(ulong entity, ulong parent, UiLayoutContext layout)
	{
		if (!IsShown(entity))
			return;
		var role = RoleOf(entity, out var isThere);
		if (isThere && world.Has<Node>(entity) && !layout.IsHidden(entity))
		{
			tree.Now.Add(Element(entity, parent, role, layout));
			parent = entity;
		}
		if (world.Has<Children>(entity))
			foreach (var child in world.Get<Children>(entity))
				Walk(child, parent, layout);
	}

	private AccessibilityRole RoleOf(ulong entity, out bool isThere)
	{
		isThere = true;
		var isNamed = world.Has<AccessibleLabel>(entity);
		if (world.Has<AccessibilityNode>(entity))
		{
			if (world.Get<AccessibilityNode>(entity).Role is not AccessibilityRole.Unknown and var role)
				return role;
			isNamed = true;
		}
		// A widget is often a Button too: that comes last of them.
		if (world.Has<Checkbox>(entity)) return AccessibilityRole.CheckBox;
		if (world.Has<RadioButton>(entity)) return AccessibilityRole.RadioButton;
		if (world.Has<Slider>(entity)) return AccessibilityRole.Slider;
		if (world.Has<ListItem>(entity)) return AccessibilityRole.ListBoxOption;
		if (world.Has<MenuItem>(entity)) return AccessibilityRole.MenuItem;
		if (world.Has<Tab>(entity)) return AccessibilityRole.Tab;
		if (world.Has<RadioGroup>(entity)) return AccessibilityRole.RadioGroup;
		if (world.Has<ListBox>(entity)) return AccessibilityRole.ListBox;
		if (world.Has<MenuPopup>(entity)) return AccessibilityRole.Menu;
		if (world.Has<TabList>(entity)) return AccessibilityRole.TabList;
		// The frame around a field may have the marker too, but no text.
		if (world.Has<TextInput>(entity) && (world.Has<Text>(entity) || world.Has<MultilineText>(entity)))
			return world.Has<MaskedText>(entity) ? AccessibilityRole.PasswordInput
				: world.Has<MultilineText>(entity) || world.Has<EditableText>(entity) && world.Get<EditableText>(entity).Multiline ? AccessibilityRole.MultilineTextInput
				: AccessibilityRole.TextInput;
		if (world.Has<Button>(entity) || world.Has<MenuButton>(entity)) return AccessibilityRole.Button;
		if (world.Has<UiModal>(entity)) return AccessibilityRole.Dialog;
		if (world.Has<Label>(entity)) return AccessibilityRole.Label;
		// Most pictures only adorn: one with a name says something.
		if (isNamed && world.Has<UiImage>(entity)) return AccessibilityRole.Image;
		isThere = isNamed;
		return AccessibilityRole.Unknown;
	}

	private AccessibilityElement Element(ulong entity, ulong parent, AccessibilityRole role, UiLayoutContext layout)
	{
		var isField = role is AccessibilityRole.TextInput or AccessibilityRole.MultilineTextInput or AccessibilityRole.PasswordInput;
		var label = world.Has<AccessibleLabel>(entity) ? world.Get<AccessibleLabel>(entity).Value
			: _captions.TryGetValue(entity, out var caption) && world.Exists(caption) ? TextIn(caption)
			: role is AccessibilityRole.Button or AccessibilityRole.CheckBox or AccessibilityRole.Switch or AccessibilityRole.RadioButton or AccessibilityRole.ListBoxOption
				or AccessibilityRole.MenuItem or AccessibilityRole.Tab or AccessibilityRole.Link or AccessibilityRole.Heading ? TextIn(entity)
			: null;
		var value = world.Has<AccessibilityNode>(entity) && world.Get<AccessibilityNode>(entity).Value is { } own ? own
			: role == AccessibilityRole.PasswordInput || world.Has<MaskedText>(entity) ? null
			: isField && world.Has<MultilineText>(entity) ? world.Get<MultilineText>(entity).Value
			: (isField || role == AccessibilityRole.Label) && world.Has<Text>(entity) ? world.Get<Text>(entity).Value
			: null;

		var states = AccessibilityStates.None;
		void If(bool has, AccessibilityStates state) => states |= has ? state : 0;
		If(world.Has<InteractionDisabled>(entity), AccessibilityStates.Disabled);
		If(world.Has<Focusable>(entity) || isField, AccessibilityStates.Focusable);
		If(world.Has<Checked>(entity), AccessibilityStates.Checked);
		If(world.Has<Selected>(entity), AccessibilityStates.Selected);
		If(world.Has<MenuButton>(entity), AccessibilityStates.HasPopup);
		If(_openMenus.ContainsKey(entity), AccessibilityStates.Expanded);
		If(world.Has<ReadOnlyText>(entity), AccessibilityStates.ReadOnly);
		If(world.Has<UiModal>(entity), AccessibilityStates.Modal);

		(float, float, float, float)? number = null;
		if (role == AccessibilityRole.Slider && world.Has<SliderValue>(entity) && world.Has<SliderRange>(entity))
		{
			var range = world.Get<SliderRange>(entity);
			number = (world.Get<SliderValue>(entity).Value, MathF.Min(range.Start, range.End), MathF.Max(range.Start, range.End),
				world.Has<SliderStep>(entity) ? world.Get<SliderStep>(entity).Value : 1);
		}
		// Not a ComputedNode: what paints nothing has none.
		layout.TryGetElementBounds(entity, out var box);
		return new()
		{
			Entity = entity, Parent = parent, Role = role, Label = label, Value = value, States = states, Position = new(box.X, box.Y), Size = new(box.Width, box.Height), Number = number,
			Camera = layout.CameraOf(entity),
		};
	}

	/// <summary>The texts in an element, with a space between two; null without any.</summary>
	private string? TextIn(ulong entity)
	{
		_text.Clear();
		Collect(entity, true);
		if (_text.Count == 0)
			return null;
		var text = CollectionsMarshal.AsSpan(_text);
		if (_names.TryGetValue(entity, out var name) && text.SequenceEqual(name))
			return name;
		return _names[entity] = new(text);

		void Collect(ulong entity, bool isFirst)
		{
			// What is a field or has a role of its own is read as itself.
			if (!IsShown(entity) || !isFirst && (world.Has<TextInput>(entity) || world.Has<Label>(entity)))
				return;
			if (world.Has<Text>(entity) && world.Get<Text>(entity).Value is { Length: > 0 } text)
			{
				if (_text.Count > 0)
					_text.Add(' ');
				_text.AddRange(text.AsSpan());
			}
			if (world.Has<Children>(entity))
				foreach (var child in world.Get<Children>(entity))
					Collect(child, false);
		}
	}
}
