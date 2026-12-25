using System.Numerics;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.Render;

/// <summary>What the mouse and each finger do, from frame to frame.</summary>
internal sealed class PointerStates
{
	// When entities were pressed counts for all fingers together: each touch of a double tap may be another one.
	private readonly List<(ulong Entity, float At, int Count)> _taps = [];
	private readonly PointerState _mouse = new([]);
	private readonly List<PointerState> _fingers = [], _free = [];

	public void Update(World world, Commands commands, PointerHits hits, HoverMap map, PickingSettings settings, MouseInput mouse, Touches touches, float now, Query<View<Pickable>> pickables, Query<View<Parent>> parents)
	{
		if (!settings.IsEnabled)
			hits.Entries.Clear();
		hits.Sort();
		map.Entries.Clear();
		map.Pointers.Clear();
		var frame = new PointerState.Frame { World = world, Commands = commands, Hits = hits, Map = map, Settings = settings, Now = now, Pickables = pickables, Parents = parents };

		Span<ButtonEdges> buttons = [Of(MouseButton.Left), Of(MouseButton.Right), Of(MouseButton.Middle)];
		_mouse.Update(frame, mouse.Position, mouse.Window, buttons);

		// Those that were lifted in the last frame, or whose id a new finger has by now.
		for (var i = 0; i < _fingers.Count; i++)
		{
			var finger = _fingers[i];
			var id = finger.Pointer.TouchId.GetValueOrDefault();
			if (!finger.IsGone && !(touches.JustPressed(id) && (touches.JustReleased(id) || touches.JustCanceled(id))))
				continue;
			finger.Leave(frame, isLifted: settings.IsEnabled && touches.GetLifted(finger.Touch) is not null);
			_fingers.RemoveAt(i--);
			_free.Add(finger);
		}
		foreach (ref readonly var touch in touches.IterJustPressed())
		{
			if (Find(touch.Id) >= 0 || touches.WasLost(touch))
				continue;
			var finger = _free.Count > 0 ? _free[^1] : new(_taps);
			if (_free.Count > 0)
				_free.RemoveAt(_free.Count - 1);
			finger.Begin(touch);
			_fingers.Add(finger);
		}
		foreach (var finger in _fingers)
		{
			var id = finger.Pointer.TouchId.GetValueOrDefault();
			var edges = touches.JustPressed(id) ? ButtonEdges.Pressed : ButtonEdges.None;
			if (touches.GetPressed(id) is { } touch)
				edges |= ButtonEdges.Held;
			else if (touches.GetLifted(finger.Touch) is { } lifted)
				(touch, edges, finger.IsGone) = (lifted, edges | ButtonEdges.Released, true);
			else
			{
				// Lost, or forgotten by the game.
				touch = new() { Position = finger.Position, Window = finger.Window };
				(edges, finger.IsGone) = (ButtonEdges.None, true);
			}
			finger.Update(frame, touch.Position, touch.Window, [edges]);
		}
		hits.Entries.Clear();

		ButtonEdges Of(MouseButton button)
			=> mouse.IsPressedOnce(button) ? ButtonEdges.Pressed | ButtonEdges.Held : mouse.IsReleased(button) ? ButtonEdges.Released : mouse.IsPressed(button) ? ButtonEdges.Held : ButtonEdges.None;
	}

	private int Find(ulong id)
	{
		for (var i = 0; i < _fingers.Count; i++)
		{
			if (_fingers[i].Pointer.TouchId == id)
				return i;
		}
		return -1;
	}
}

/// <summary>What became of a button in a frame. A finger can be put down and lifted in one. None of them: somebody else has it now.</summary>
[Flags]
internal enum ButtonEdges : byte
{
	None = 0,
	Pressed = 1,
	Held = 2,
	Released = 4,
}

/// <summary>What one pointer is over, holds down and drags, from frame to frame.</summary>
internal sealed class PointerState(List<(ulong Entity, float At, int Count)> counts)
{
	/// <summary>What is the same for all of them.</summary>
	public readonly ref struct Frame
	{
		public required World World { get; init; }
		public required Commands Commands { get; init; }
		public required PointerHits Hits { get; init; }
		public required HoverMap Map { get; init; }
		public required PickingSettings Settings { get; init; }
		public required float Now { get; init; }
		public required Query<View<Pickable>> Pickables { get; init; }
		public required Query<View<Parent>> Parents { get; init; }
	}

	/// <summary>An entity, and where it was hit.</summary>
	private readonly record struct Place(ulong Entity, HitData Hit);

	private sealed class Button(PointerButton name, List<(ulong Entity, float At, int Count)> counts)
	{
		public readonly PointerButton Name = name;
		public bool IsDown, IsMoved;
		/// <summary>Where it went down, and when, in milliseconds.</summary>
		public Vector2 From;
		public float Since;
		/// <summary>What it went down on. All of it is dragged once <see cref="IsMoved"/>.</summary>
		public readonly List<Place> Pressed = [];
		/// <summary>What that is dragged over, itself too.</summary>
		public readonly List<Place> Zones = [];
		/// <summary>When entities were last pressed or clicked, and how many times by then.</summary>
		public readonly List<(ulong Entity, float At, int Count)> Counts = counts;
	}

	private readonly Button[] _buttons = [new(PointerButton.Primary, counts), new(PointerButton.Secondary, []), new(PointerButton.Middle, [])];
	// Over: what is hit. Within: that and all above it. Each with what it was in the last frame.
	private List<Place> _over = [], _wasOver = [], _within = [], _wasWithin = [];
	private Vector2 _position;
	private bool _hasPosition;
	private World _world = null!;
	private Commands _commands = null!;

	public PointerId Pointer { get; private set; }
	/// <summary>As it was put down; of a finger alone.</summary>
	public Touch Touch { get; private set; }
	public Vector2 Position => _position;
	public ulong Window { get; private set; }
	/// <summary>A finger that was lifted. In the frame after it is over nothing any more, and then it ends.</summary>
	public bool IsGone { get; set; }

	/// <summary>For another finger.</summary>
	public void Begin(in Touch touch) => (Pointer, Touch, _hasPosition, IsGone) = (PointerId.Touch(touch.Id), touch, false, false);

	/// <summary>Lets everything go, where it was in the last frame, and leaves it.</summary>
	public void Leave(in Frame frame, bool isLifted)
	{
		(_world, _commands) = (frame.World, frame.Commands);
		foreach (var button in _buttons)
		{
			DropGone(button);
			if (button.IsDown && isLifted)
				Release(button, frame.Now);
			else if (button.IsDown)
				Cancel(button);
		}
		(_over, _wasOver, _within, _wasWithin) = (_wasOver, _over, _wasWithin, _within);
		_over.Clear();
		_within.Clear();
		SendHover();
	}

	public void Update(in Frame frame, Vector2 position, ulong window, ReadOnlySpan<ButtonEdges> edges)
	{
		(_world, _commands) = (frame.World, frame.Commands);
		Hover(frame);

		// In the first frame it came from nowhere, and from another window there is no way.
		var delta = _hasPosition && Window == window ? position - _position : Vector2.Zero;
		(_position, _hasPosition, Window) = (position, true, window);
		foreach (var button in _buttons)
			DropGone(button);
		SendHover();
		if (delta != Vector2.Zero)
			SendMove(delta, frame.Settings.DragThreshold);
		for (var i = 0; i < _buttons.Length; i++)
		{
			var (button, now) = (_buttons[i], frame.Settings.IsEnabled && i < edges.Length ? edges[i] : ButtonEdges.None);
			if ((now & ButtonEdges.Pressed) != 0)
			{
				Cancel(button);
				Press(button, frame.Now, (float)frame.Settings.MultiClickInterval.TotalMilliseconds);
			}
			if (button.IsDown && (now & ButtonEdges.Released) != 0)
				Release(button, frame.Now);
			else if (button.IsDown && now == ButtonEdges.None)
				Cancel(button);
		}
	}

	// Observers of all entities would hear of one that is gone, too.
	private void Emit<TEvent>(ulong entity, TEvent value, bool goesUp = true) where TEvent : struct
	{
		if (_world.Exists(entity))
			_commands.Entity(entity).EmitTrigger(value, goesUp);
	}

	private static int Find(List<Place> places, ulong entity)
	{
		for (var i = 0; i < places.Count; i++)
		{
			if (places[i].Entity == entity)
				return i;
		}
		return -1;
	}

	private void Hover(in Frame frame)
	{
		var (map, pickables, parents, first) = (frame.Map, frame.Pickables, frame.Parents, frame.Map.Entries.Count);
		(_over, _wasOver, _within, _wasWithin) = (_wasOver, _over, _wasWithin, _within);
		_over.Clear();
		_within.Clear();
		HoverIn(frame.Hits, 0);
		if (map.Entries.Count > first)
			map.Pointers.Add((Pointer, first, map.Entries.Count - first));

		// What is seen through a node, or with 0 what is not; whether that hides what is behind the node.
		bool HoverIn(PointerHits hits, ulong node)
		{
			foreach (var entry in hits.Entries)
			{
				if (entry.Pointer != Pointer || entry.Node != node)
					continue;
				if (entry.Entity == 0)
					return true;
				if (!_world.Exists(entry.Entity))
					continue;
				var pickable = pickables.TryGet(entry.Entity, out var row) ? Of(row) : default;
				if (pickable.IsHoverable && Find(_over, entry.Entity) < 0)
				{
					var hit = entry.Hit;
					if (node != 0 && hit.Surface == 0)
						hit.Surface = hit.Camera;
					_over.Add(new(entry.Entity, hit));
					map.Entries.Add((entry.Entity, hit));
					// What is there already has all above it there too.
					for (var entity = entry.Entity; entity != 0 && Find(_within, entity) < 0; entity = ParentOf(entity))
						_within.Add(new(entity, hit));
				}
				// Not from one node into the next: it may show itself.
				if (node == 0 && HoverIn(hits, entry.Entity) || pickable.ShouldBlockLower)
					return true;
			}
			return false;
		}

		static Pickable Of(View<Pickable> row)
		{
			row.Deconstruct(out PtrRO<Pickable> pickable);
			return pickable.Ref;
		}

		ulong ParentOf(ulong entity)
		{
			if (!parents.TryGet(entity, out var row))
				return 0;
			row.Deconstruct(out PtrRO<Parent> parent);
			return parent.Ref.Id;
		}
	}

	// What was pressed or dragged over and is not there any more. An id may come back for another entity, but not in the frames that a button is down.
	private void DropGone(Button button)
	{
		for (var i = button.Pressed.Count - 1; i >= 0; i--)
		{
			var place = button.Pressed[i];
			var isGone = !_world.Exists(place.Entity);
			if (!isGone && (place.Hit.Surface == 0 || _world.Exists(place.Hit.Surface)))
				continue;
			// It is there, but nowhere on the screen: the button will not go up over it.
			if (!isGone)
				Emit(place.Entity, new PointerCancel { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name });
			if (!isGone && button.IsMoved)
				Emit(place.Entity, new PointerDragEnd { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Distance = _position - button.From });
			if (button.IsMoved)
				LeaveZones(button, place.Entity);
			button.Pressed.RemoveAt(i);
		}
	}

	private void LeaveZones(Button button, ulong dragged)
	{
		foreach (var zone in button.Zones)
		{
			if (zone.Entity != dragged)
				Emit(zone.Entity, new PointerDragLeave { Pointer = Pointer, Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = dragged });
		}
	}

	private void SendHover()
	{
		foreach (var place in _wasOver)
		{
			if (Find(_over, place.Entity) < 0)
				Emit(place.Entity, new PointerOut { Pointer = Pointer, Hit = place.Hit, Position = _position });
		}
		// Children before their parents, and the other way round when it enters.
		foreach (var place in _wasWithin)
		{
			if (Find(_within, place.Entity) < 0)
				Emit(place.Entity, new PointerLeave { Pointer = Pointer, Hit = place.Hit, Position = _position }, goesUp: false);
		}
		foreach (var button in _buttons)
		{
			for (var i = button.Zones.Count - 1; i >= 0; i--)
			{
				var zone = button.Zones[i];
				if (Find(_over, zone.Entity) is >= 0 and var at)
				{
					button.Zones[i] = _over[at];
					continue;
				}
				foreach (var dragged in button.Pressed)
				{
					if (dragged.Entity != zone.Entity)
						Emit(zone.Entity, new PointerDragLeave { Pointer = Pointer, Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = dragged.Entity });
				}
				button.Zones.RemoveAt(i);
			}
			if (button.IsMoved)
				EnterZones(button);
		}
		for (var i = _within.Count - 1; i >= 0; i--)
		{
			if (Find(_wasWithin, _within[i].Entity) < 0)
				Emit(_within[i].Entity, new PointerEnter { Pointer = Pointer, Hit = _within[i].Hit, Position = _position }, goesUp: false);
		}
		foreach (var place in _over)
		{
			if (Find(_wasOver, place.Entity) < 0)
				Emit(place.Entity, new PointerOver { Pointer = Pointer, Hit = place.Hit, Position = _position });
		}
	}

	private void EnterZones(Button button)
	{
		// Without anything that is dragged nothing is dragged over.
		if (button.Pressed.Count == 0)
			return;
		foreach (var place in _over)
		{
			if (Find(button.Zones, place.Entity) >= 0)
				continue;
			button.Zones.Add(place);
			foreach (var dragged in button.Pressed)
			{
				if (dragged.Entity != place.Entity)
					Emit(place.Entity, new PointerDragEnter { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Dragged = dragged.Entity });
			}
		}
	}

	private void SendMove(Vector2 delta, float threshold)
	{
		foreach (var button in _buttons)
		{
			if (!button.IsDown)
				continue;
			var distance = _position - button.From;
			var step = delta;
			if (!button.IsMoved)
			{
				if (MathF.Max(MathF.Abs(distance.X), MathF.Abs(distance.Y)) < threshold)
					continue;
				// With what it moved before the drag started, so that the steps add up to the distance.
				step = distance;
				button.IsMoved = true;
				foreach (var place in button.Pressed)
					Emit(place.Entity, new PointerDragStart { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name });
				EnterZones(button);
			}
			foreach (var place in button.Pressed)
			{
				Emit(place.Entity, new PointerDrag { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Distance = distance, Delta = step });
				foreach (var zone in button.Zones)
				{
					if (zone.Entity != place.Entity)
						Emit(zone.Entity, new PointerDragOver { Pointer = Pointer, Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = place.Entity });
				}
			}
		}
		foreach (var place in _over)
			Emit(place.Entity, new PointerMove { Pointer = Pointer, Hit = place.Hit, Position = _position, Delta = delta });
	}

	private void Press(Button button, float now, float interval)
	{
		(button.IsDown, button.IsMoved, button.From, button.Since) = (true, false, _position, now);
		for (var i = button.Counts.Count - 1; i >= 0; i--)
		{
			if (!(now - button.Counts[i].At <= interval))
				button.Counts.RemoveAt(i);
		}
		foreach (var place in _over)
		{
			button.Pressed.Add(place);
			Emit(place.Entity, new PointerPress { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Count = Count(button, place.Entity, now, 1) });
		}
	}

	// 1 for one that is not known.
	private static int Count(Button button, ulong entity, float now, int more)
	{
		for (var i = 0; i < button.Counts.Count; i++)
		{
			var (known, _, count) = button.Counts[i];
			if (known != entity)
				continue;
			button.Counts[i] = (entity, now, count + more);
			return count + more;
		}
		button.Counts.Add((entity, now, 1));
		return 1;
	}

	private void Release(Button button, float now)
	{
		foreach (var place in _over)
		{
			if (Find(button.Pressed, place.Entity) >= 0)
			{
				Emit(place.Entity, new PointerClick
				{
					Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Duration = TimeSpan.FromMilliseconds(Math.Max(now - button.Since, 0)), Count = Count(button, place.Entity, now, 0),
					WasDragged = button.IsMoved,
				});
			}
			Emit(place.Entity, new PointerRelease { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name });
		}
		End(button, isDropped: true);
	}

	private void Cancel(Button button)
	{
		foreach (var place in button.Pressed)
			Emit(place.Entity, new PointerCancel { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name });
		End(button, isDropped: false);
	}

	private void End(Button button, bool isDropped)
	{
		if (button.IsMoved)
		{
			foreach (var place in button.Pressed)
			{
				foreach (var zone in button.Zones)
				{
					if (isDropped && zone.Entity != place.Entity)
						Emit(zone.Entity, new PointerDragDrop { Pointer = Pointer, Hit = zone.Hit, Position = _position, Button = button.Name, Dropped = place.Entity });
				}
				Emit(place.Entity, new PointerDragEnd { Pointer = Pointer, Hit = place.Hit, Position = _position, Button = button.Name, Distance = _position - button.From });
				LeaveZones(button, place.Entity);
			}
		}
		(button.IsDown, button.IsMoved) = (false, false);
		button.Pressed.Clear();
		button.Zones.Clear();
	}
}
