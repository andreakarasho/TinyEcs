using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI.Widgets;

namespace TinyEcs.Bevy.UI;

/// <summary>A direction on the screen.</summary>
public enum CompassOctant : byte
{
	/// <summary>Up.</summary>
	North,
	/// <summary>Up and to the right.</summary>
	NorthEast,
	/// <summary>To the right.</summary>
	East,
	/// <summary>Down and to the right.</summary>
	SouthEast,
	/// <summary>Down.</summary>
	South,
	/// <summary>Down and to the left.</summary>
	SouthWest,
	/// <summary>To the left.</summary>
	West,
	/// <summary>Up and to the left.</summary>
	NorthWest,
}

/// <summary>On an element that <see cref="AutoDirectionalNavigator"/> goes to and from by where it is on the screen. One with a <see cref="TabIndex"/> that Tab stops at does not need it.</summary>
public struct AutoDirectionalNavigation;

/// <summary>Resource: how <see cref="AutoDirectionalNavigator"/> looks for the nearest element.</summary>
public sealed class AutoNavigationConfig
{
	/// <summary>How much of the smaller of two elements has to lie beside the other, from 0 to 1, when it is looked for straight up, down, left or right. 0: none of it.</summary>
	public float MinAlignmentFactor;
	/// <summary>How far away an element may be, from edge to edge, in px of a <see cref="Node"/>. Null: anywhere.</summary>
	public float? MaxSearchDistance;
	/// <summary>Whether what lies straight in the direction goes before what is nearer, but aside.</summary>
	public bool PreferAligned = true;
}

/// <summary>Resource: ways that you set yourself. They go before those that are found by place.</summary>
public sealed class DirectionalNavigationMap
{
	private const ulong Blocked = ulong.MaxValue;
	private readonly Dictionary<ulong, ulong[]> _neighbors = new();

	/// <summary>From <paramref name="a"/> in a direction to <paramref name="b"/>, and not back.</summary>
	public void AddEdge(ulong a, ulong b, CompassOctant direction)
	{
		if (!_neighbors.TryGetValue(a, out var of))
			_neighbors[a] = of = new ulong[8];
		of[(int)direction] = b;
	}

	/// <summary>There, and back in the other direction.</summary>
	public void AddSymmetricalEdge(ulong a, ulong b, CompassOctant direction)
	{
		AddEdge(a, b, direction);
		AddEdge(b, a, (CompassOctant)(((int)direction + 4) % 8));
	}

	/// <summary>From each to the next one, and back.</summary>
	public void AddEdges(ReadOnlySpan<ulong> entities, CompassOctant direction)
	{
		for (var i = 1; i < entities.Length; i++)
			AddSymmetricalEdge(entities[i - 1], entities[i], direction);
	}

	/// <summary>The same, and from the last to the first.</summary>
	public void AddLoopingEdges(ReadOnlySpan<ulong> entities, CompassOctant direction)
	{
		AddEdges(entities, direction);
		if (entities.Length > 1)
			AddSymmetricalEdge(entities[^1], entities[0], direction);
	}

	/// <summary>From <paramref name="a"/> nothing is to be found in a direction.</summary>
	public void BlockEdge(ulong a, CompassOctant direction) => AddEdge(a, Blocked, direction);

	/// <summary>Takes an entity out, with all ways to it.</summary>
	public void Remove(ulong entity)
	{
		_neighbors.Remove(entity);
		foreach (var of in _neighbors.Values)
			of.AsSpan().Replace(entity, 0ul);
	}

	/// <summary>Takes out everything.</summary>
	public void Clear() => _neighbors.Clear();

	/// <summary>What was set for an entity in a direction. False when nothing was; <paramref name="neighbor"/> is 0 when it is blocked.</summary>
	public bool TryGetNeighbor(ulong entity, CompassOctant direction, out ulong neighbor)
	{
		neighbor = _neighbors.TryGetValue(entity, out var of) ? of[(int)direction] : 0;
		var isSet = neighbor != 0;
		if (neighbor == Blocked)
			neighbor = 0;
		return isSet;
	}
}

/// <summary>System parameter: moves <see cref="InputFocus"/> to what lies in a direction. <see cref="DirectionalNavigationPlugin"/> uses it, and has to be there.</summary>
public sealed class AutoDirectionalNavigator : CompositeSystemParam
{
	internal readonly ResMut<InputFocus> Focus;
	private readonly ResMut<InputFocusVisible> _visible;
	private readonly Res<DirectionalNavigationMap> _map;
	private readonly Res<AutoNavigationConfig> _config;
	private readonly Res<UiLayoutContext> _layout;
	private readonly Query<Data<AutoDirectionalNavigation>> _marked;
	private readonly Query<Data<ScrollPosition>> _scrolls;
	private readonly UiGesturePick _pick;
	private readonly TabStops _stops;

	/// <summary>Made by the system that asks for it.</summary>
	public AutoDirectionalNavigator()
	{
		Focus = Add(new ResMut<InputFocus>());
		_visible = Add(new ResMut<InputFocusVisible>());
		_map = Add(new Res<DirectionalNavigationMap>());
		_config = Add(new Res<AutoNavigationConfig>());
		_layout = Add(new Res<UiLayoutContext>());
		_marked = Add(new Query<Data<AutoDirectionalNavigation>>());
		_scrolls = Add(new Query<Data<ScrollPosition>>());
		_pick = Add(new UiGesturePick());
		_stops = Add(new TabStops());
	}

	/// <summary>
	/// Gives the focus to the neighbor that <see cref="DirectionalNavigationMap"/> has, or else to the nearest element there, and scrolls it into view. Hidden and <see cref="InteractionDisabled"/>
	/// elements are none, nor what is outside of an open <see cref="UiModal"/>, of a <see cref="TabGroup"/> that is modal and has the focus, or of the view of a scroll box that has not.
	/// </summary>
	/// <returns>What has the focus now; 0 when nothing had it, or nothing lies there, and it stays where it was.</returns>
	public ulong Navigate(CompassOctant direction)
	{
		var current = Focus.Value.Entity;
		if (current == 0)
			return 0;
		if (!_map.Value.TryGetNeighbor(current, direction, out var next)
			|| next != 0 && !(_pick.Nodes.Contains(next) && _stops.IsReachable(next, _stops.ModalGroupOf(current)) && _pick.InertUnder(next) == 0))
			next = Nearest(current, direction);
		if (next == 0)
			return 0;
		Focus.Value.Entity = next;
		_visible.Value.Value = true;
		Reveal(next);
		return next;
	}

	/// <summary>Whether it is hidden, or behind an open <see cref="UiModal"/>.</summary>
	internal bool IsOutOfReach(ulong entity) => _stops.Hidden(entity) || _pick.InertUnder(entity) != 0;

	/// <summary>Whether the items of a group lie side by side.</summary>
	internal bool IsRow(ulong group)
	{
		if (!_pick.Nodes.TryGet(group, out var row))
			return false;
		var (_, node) = row;
		return node.Ref.FlexDirection is FlexDirection.Row or FlexDirection.RowReverse;
	}

	private ulong Nearest(ulong current, CompassOctant direction)
	{
		if (!_layout.Value.TryGetElementBounds(current, out var from))
			return 0;
		var group = _stops.ModalGroupOf(current);
		var camera = _layout.Value.CameraOf(current);
		var (best, bestScore) = (0ul, (float.PositiveInfinity, float.PositiveInfinity));
		foreach (var (entity, _) in _marked)
			Consider(entity.Ref);
		foreach (var (entity, index) in _stops.Tabbable)
		{
			if (index.Ref.Value >= 0)
				Consider(entity.Ref);
		}
		return best;

		void Consider(ulong entity)
		{
			if (entity == current || _layout.Value.CameraOf(entity) != camera || !_layout.Value.TryGetElementBounds(entity, out var box) || !(box.Width > 0 && box.Height > 0))
				return;
			var score = Score(from, box, direction, _config.Value, _pick.Scale.Boxes);
			if (score.CompareTo(bestScore) >= 0 || !_stops.IsReachable(entity, group) || _pick.InertUnder(entity) != 0
				|| WidgetTree.IsDescendantOrSelf(current, entity, _pick.Parents) || IsOutOfView(entity, box, current))
				return;
			(best, bestScore) = (entity, score);
		}
	}

	// That of Bevy, less is better. Among equals, as those that overlap, the one whose middle is nearer.
	private static (float, float) Score(in Paint.BoundingBox from, in Paint.BoundingBox to, CompassOctant direction, AutoNavigationConfig config, float scale)
	{
		var none = (float.PositiveInfinity, float.PositiveInfinity);
		var way = new Vector2(to.X + to.Width / 2, to.Y + to.Height / 2) - new Vector2(from.X + from.Width / 2, from.Y + from.Height / 2);
		var (x, y) = direction switch
		{
			CompassOctant.North => (0, -1),
			CompassOctant.NorthEast => (1, -1),
			CompassOctant.East => (1, 0),
			CompassOctant.SouthEast => (1, 1),
			CompassOctant.South => (0, 1),
			CompassOctant.SouthWest => (-1, 1),
			CompassOctant.West => (-1, 0),
			_ => (-1, -1),
		};
		if (x != 0 && !(way.X * x > 0) || y != 0 && !(way.Y * y > 0))
			return none;
		var beside = x == 0 ? Overlap(from.X, from.Width, to.X, to.Width) : y == 0 ? Overlap(from.Y, from.Height, to.Y, to.Height) : 1;
		if (beside < config.MinAlignmentFactor)
			return none;
		var gap = new Vector2(Gap(from.X, from.Width, to.X, to.Width), Gap(from.Y, from.Height, to.Y, to.Height)).Length();
		if (gap > config.MaxSearchDistance * scale)
			return none;
		var length = way.Length();
		var straight = MathF.Max(Vector2.Dot(way / length, Vector2.Normalize(new(x, y))), 0);
		return (config.PreferAligned ? gap + (1 - straight) * gap * 2 : gap, length);

		static float Gap(float a, float aSize, float b, float bSize) => MathF.Max(MathF.Max(b - (a + aSize), a - (b + bSize)), 0);
		static float Overlap(float a, float aSize, float b, float bSize) => MathF.Max(MathF.Min(a + aSize, b + bSize) - MathF.Max(a, b), 0) / MathF.Min(aSize, bSize);
	}

	// What a box has scrolled away lies somewhere under its neighbors. Only from inside of that box one goes there.
	private bool IsOutOfView(ulong entity, in Paint.BoundingBox box, ulong current)
	{
		for (var (depth, at) = (0, entity); depth < 64; depth++)
		{
			// A float is drawn outside of what holds it.
			if (_pick.Nodes.TryGet(at, out var row))
			{
				var (_, own) = row;
				if (own.Ref.PositionType == PositionType.Absolute && !_pick.ClipToParents.Contains(at))
					return false;
			}
			var above = at = _stops.ParentOf(at);
			if (above == 0 || WidgetTree.IsDescendantOrSelf(current, above, _pick.Parents))
				return false;
			if (!_pick.Nodes.TryGet(above, out row))
				continue;
			var (_, node) = row;
			if (node.Ref.Clips && _layout.Value.TryGetElementBounds(above, out var view)
				&& (box.X >= view.X + view.Width || box.Y >= view.Y + view.Height || box.X + box.Width <= view.X || box.Y + box.Height <= view.Y))
				return true;
		}
		return false;
	}

	// In every scroll box around it, both ways, by as little as it takes.
	private void Reveal(ulong entity)
	{
		if (!_layout.Value.TryGetElementBoundingBox(entity, out var item))
			return;
		for (var (depth, above) = (0, _stops.ParentOf(entity)); depth < 64 && above != 0; depth++, above = _stops.ParentOf(above))
		{
			if (!_scrolls.TryGet(above, out var row) || !_layout.Value.TryGetElementBoundingBox(above, out var view) || !_layout.Value.TryGetScrollData(above, out var data))
				continue;
			var (_, scroll) = row;
			var x = data.Config.Horizontal ? Shift(item.X, item.Width, view.X, view.Width, scroll.Ref.OffsetX, data.MaxScrollX) : 0;
			var y = data.Config.Vertical ? Shift(item.Y, item.Height, view.Y, view.Height, scroll.Ref.OffsetY, data.MaxScrollY) : 0;
			if (x == 0 && y == 0)
				continue;
			(scroll.Ref.OffsetX, scroll.Ref.OffsetY) = (scroll.Ref.OffsetX + x, scroll.Ref.OffsetY + y);
			_scrolls.SetChanged<ScrollPosition>(above);
			(item.X, item.Y) = (item.X - x, item.Y - y);
		}

		static float Shift(float at, float size, float view, float viewSize, float offset, float most)
		{
			var (before, after) = (view - at, at + size - (view + viewSize));
			// One that covers the view is in it.
			var by = before > 0 && after > 0 ? 0 : before > 0 ? -before : after > 0 ? MathF.Min(after, -before) : 0;
			return Math.Clamp(offset + by, 0, MathF.Max(most, 0)) - offset;
		}
	}
}

/// <summary>
/// Moves the focus of the UI with the arrow keys, the d-pad and the left stick of a gamepad, and clicks with its south button. Add it when the UI is to be used so: a game that needs the pad all the
/// time does not. While nothing has the focus it does nothing, so give it to the first element of a menu, with <see cref="AutoFocus"/>.
/// <list type="bullet">
/// <item>Held down, it goes on after 400 ms, every 100 ms.</item>
/// <item>Arrows that the focused widget uses itself (<see cref="UiKeyCapture"/>) stay its own; Tab leaves it. All others are consumed while an element has the focus.</item>
/// <item>A pad moves a <see cref="Slider"/> along its axis, the choice of a focused <see cref="RadioGroup"/> or <see cref="TabList"/> along its <see cref="Node.FlexDirection"/>, that of a <see cref="ListBox"/> and the items of an open menu up and down, and leaves them in any other direction.</item>
/// <item>South sends a <see cref="UiClick"/>. East closes an open menu that has the focus; otherwise it is left to the game, as are all other buttons.</item>
/// <item>With a <see cref="UiFocusPassthrough"/> on what is focused, or when that is hidden or behind an open <see cref="UiModal"/>, it does nothing.</item>
/// </list>
/// </summary>
public sealed class DirectionalNavigationPlugin : IPlugin
{
	private const float DelayMs = 400, EveryMs = 100;
	// A stick has to go further to begin than to stay, or it trembles at the edge.
	// And another way has to be clearly further out than the one it goes, or it changes all the time near a diagonal.
	private const float StickOn = 0.6f, StickOff = 0.4f, StickMargin = 0.2f;

	private sealed class Held
	{
		public Way Way;
		// Of each gamepad where its stick was.
		public readonly Dictionary<ulong, Way> Sticks = [];
		public float NextAt;
	}

	private enum Way : byte { None, Up, Right, Down, Left }

	/// <inheritdoc/>
	public void Build(App app)
	{
		app.AddPlugin(new UiFocusPlugin());
		app.AddPlugin(new TimePlugin());
		if (!app.HasResource<DirectionalNavigationMap>()) app.AddResource(new DirectionalNavigationMap());
		if (!app.HasResource<AutoNavigationConfig>()) app.AddResource(new AutoNavigationConfig());

		app.AddSystem((Commands commands, AutoDirectionalNavigator navigator, ResMut<KeyboardInput> keyboard, Query<View<Gamepad>> pads, Res<Time.Real> time, Local<Held> held,
				Query<Data<UiFocusPassthrough>> passthrough, Query<Data<UiKeyCapture>> captures, Query<Data<TinyEcs.Parent>> parents,
				Query<Data<Slider>> sliders, Query<Data<ListBox>> lists, Query<Data<RadioGroup>> radios, Query<Data<TabList>> tabs, Query<Data<MenuPopup>> menus, Query<Data<InteractionDisabled>> disabled, Query<Data<ComputedNode>> boxes) =>
			{
				var focused = navigator.Focus.Value.Entity;
				if (focused == 0 || !commands.Exists(focused) || passthrough.Contains(focused) || navigator.IsOutOfReach(focused))
				{
					// What is held now began without the focus.
					held.Value.Way = Way.None;
					foreach (var (pad, state) in pads)
						StepStick(held.Value, pad.Ref, state.Ref.LeftStick, out _);
					return;
				}

				var way = Next(held.Value, navigator.Focus.Value.IsKeyboardElsewhere ? null : keyboard.Value, pads, time.Value.Total, out var isPad);
				if (way != Way.None && isPad && Uses(way))
					Press((KeyCode)(way switch { Way.Up => KeyCode.Up, Way.Right => KeyCode.Right, Way.Down => KeyCode.Down, _ => KeyCode.Left }));
				else if (way != Way.None)
					navigator.Navigate(way switch { Way.Up => CompassOctant.North, Way.Right => CompassOctant.East, Way.Down => CompassOctant.South, _ => CompassOctant.West });

				foreach (var (_, pad) in pads)
				{
					if (pad.Ref.JustPressed(GamepadButton.South) && !disabled.Contains(focused))
					{
						var at = Vector2.Zero;
						if (boxes.TryGet(focused, out var row))
						{
							var (_, box) = row;
							at = box.Ref.Position + box.Ref.Size / 2;
						}
						commands.Entity(focused).EmitTrigger(new UiClick { Position = at }, propagate: true);
					}
					if (pad.Ref.JustPressed(GamepadButton.East) && (UiFocusPlugin.WidgetKeys(focused, captures, parents) & UiKeys.Escape) != 0)
						Press(KeyCode.Escape);
				}

				void Press(KeyCode key) => commands.Entity(focused).EmitTrigger(new FocusedKey { Key = key }, propagate: true);

				bool Uses(Way way)
				{
					var isVertical = way is Way.Up or Way.Down;
					if (sliders.TryGet(focused, out var row))
					{
						var (_, slider) = row;
						return isVertical == (slider.Ref.Orientation == ScrollbarOrientation.Vertical);
					}
					if (radios.Contains(focused) || tabs.Contains(focused))
						return isVertical != navigator.IsRow(focused);
					return isVertical && (lists.Contains(focused) || WidgetTree.Nearest(focused, menus, parents) != 0);
				}
			})
			.InStage(Stage.First).After(UiFocusPlugin.DispatchLabel).SingleThreaded().Build();
	}

	// Which way to go in this frame. The last one that was pressed is the one that goes on while it is held.
	private static Way Next(Held held, KeyboardInput? keyboard, Query<View<Gamepad>> pads, float now, out bool isPad)
	{
		var (pressed, stays) = (Way.None, false);
		isPad = false;
		for (var way = Way.Up; keyboard is not null && way <= Way.Left; way++)
		{
			var key = way switch { Way.Up => KeyCode.Up, Way.Right => KeyCode.Right, Way.Down => KeyCode.Down, _ => KeyCode.Left };
			if (keyboard.IsPressedOnce(key))
				pressed = way;
			stays |= way == held.Way && keyboard.IsPressed(key);
			keyboard.Consume(key);
		}
		var padStays = false;
		foreach (var (entity, pad) in pads)
		{
			var stick = StepStick(held, entity.Ref, pad.Ref.LeftStick, out var isNew);
			if (isNew)
				(pressed, isPad) = (stick, true);
			padStays |= stick != Way.None && stick == held.Way;
			for (var way = Way.Up; way <= Way.Left; way++)
			{
				var button = way switch { Way.Up => GamepadButton.DPadUp, Way.Right => GamepadButton.DPadRight, Way.Down => GamepadButton.DPadDown, _ => GamepadButton.DPadLeft };
				if (pad.Ref.JustPressed(button))
					(pressed, isPad) = (way, true);
				padStays |= way == held.Way && pad.Ref.Pressed(button);
			}
		}

		if (pressed != Way.None)
		{
			(held.Way, held.NextAt) = (pressed, now + DelayMs);
			return pressed;
		}
		isPad = padStays;
		if (!stays && !padStays)
			held.Way = Way.None;
		if (held.Way == Way.None || now < held.NextAt)
			return Way.None;
		held.NextAt = now + EveryMs;
		return held.Way;
	}

	// Where the stick of a gamepad is, and whether it went there just now.
	private static Way StepStick(Held held, ulong pad, Vector2 stick, out bool isNew)
	{
		var was = held.Sticks.GetValueOrDefault(pad);
		var way = MathF.Abs(stick.X) > MathF.Abs(stick.Y) ? stick.X > 0 ? Way.Right : Way.Left : stick.Y > 0 ? Way.Up : Way.Down;
		if (Out(way) <= StickOn)
			way = Way.None;
		if (Out(was) > StickOff && (way == Way.None || Out(way) < Out(was) + StickMargin))
			way = was;
		isNew = way != was && way != Way.None;
		if (way != was)
			held.Sticks[pad] = way;
		return way;

		float Out(Way way) => way switch { Way.Up => stick.Y, Way.Right => stick.X, Way.Down => -stick.Y, Way.Left => -stick.X, _ => 0 };
	}
}
