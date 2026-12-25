using System.Numerics;
using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.Render;

/// <summary>What the pointer is over, holds down and drags, from frame to frame.</summary>
internal sealed class PointerState
{
	/// <summary>An entity, and where it was hit.</summary>
	private readonly record struct Place(ulong Entity, HitData Hit);

	private sealed class Button(PointerButton name, MouseButton key)
	{
		public readonly PointerButton Name = name;
		public readonly MouseButton Key = key;
		public bool IsDown, IsMoved;
		/// <summary>Where it went down, and when, in milliseconds.</summary>
		public Vector2 From;
		public float Since;
		/// <summary>What it went down on. All of it is dragged once <see cref="IsMoved"/>.</summary>
		public readonly List<Place> Pressed = [];
		/// <summary>What that is dragged over, itself too.</summary>
		public readonly List<Place> Zones = [];
		/// <summary>When entities were last pressed or clicked, and how many times by then.</summary>
		public readonly List<(ulong Entity, float At, int Count)> Counts = [];
	}

	private readonly Button[] _buttons = [new(PointerButton.Primary, MouseButton.Left), new(PointerButton.Secondary, MouseButton.Right), new(PointerButton.Middle, MouseButton.Middle)];
	// Over: what is hit. Within: that and all above it. Each with what it was in the last frame.
	private List<Place> _over = [], _wasOver = [], _within = [], _wasWithin = [];
	private Vector2 _position;
	private bool _hasPosition;
	private World _world = null!;
	private Commands _commands = null!;

	public void Update(World world, Commands commands, PointerHits hits, HoverMap map, PickingSettings settings, MouseInput mouse, float now, Query<View<Pickable>> pickables, Query<View<Parent>> parents)
	{
		(_world, _commands) = (world, commands);
		Hover(settings.IsEnabled ? hits : null, map, pickables, parents);
		hits.Entries.Clear();

		// In the first frame it came from nowhere.
		var delta = _hasPosition ? mouse.Position - _position : Vector2.Zero;
		(_position, _hasPosition) = (mouse.Position, true);
		foreach (var button in _buttons)
			DropGone(button);
		SendHover();
		if (delta != Vector2.Zero)
			SendMove(delta, settings.DragThreshold);
		foreach (var button in _buttons)
		{
			if (settings.IsEnabled && mouse.IsPressedOnce(button.Key))
			{
				Cancel(button);
				Press(button, now, (float)settings.MultiClickInterval.TotalMilliseconds);
			}
			else if (button.IsDown && settings.IsEnabled && mouse.IsReleased(button.Key))
				Release(button, now);
			// Neither held nor let go: somebody else has it now.
			else if (button.IsDown && !(settings.IsEnabled && mouse.IsPressed(button.Key)))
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

	private void Hover(PointerHits? hits, HoverMap map, Query<View<Pickable>> pickables, Query<View<Parent>> parents)
	{
		(_over, _wasOver, _within, _wasWithin) = (_wasOver, _over, _wasWithin, _within);
		_over.Clear();
		_within.Clear();
		map.Entries.Clear();
		if (hits is null)
			return;
		hits.Sort();
		foreach (var entry in hits.Entries)
		{
			if (entry.Entity == 0)
				break;
			if (!_world.Exists(entry.Entity))
				continue;
			var pickable = pickables.TryGet(entry.Entity, out var row) ? Of(row) : default;
			if (pickable.IsHoverable && Find(_over, entry.Entity) < 0)
			{
				_over.Add(new(entry.Entity, entry.Hit));
				map.Entries.Add((entry.Entity, entry.Hit));
				// What is there already has all above it there too.
				for (var entity = entry.Entity; entity != 0 && Find(_within, entity) < 0; entity = ParentOf(entity))
					_within.Add(new(entity, entry.Hit));
			}
			if (pickable.ShouldBlockLower)
				break;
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
			if (_world.Exists(button.Pressed[i].Entity))
				continue;
			if (button.IsMoved)
				LeaveZones(button, button.Pressed[i].Entity);
			button.Pressed.RemoveAt(i);
		}
	}

	private void LeaveZones(Button button, ulong dragged)
	{
		foreach (var zone in button.Zones)
		{
			if (zone.Entity != dragged)
				Emit(zone.Entity, new PointerDragLeave { Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = dragged });
		}
	}

	private void SendHover()
	{
		foreach (var place in _wasOver)
		{
			if (Find(_over, place.Entity) < 0)
				Emit(place.Entity, new PointerOut { Hit = place.Hit, Position = _position });
		}
		// Children before their parents, and the other way round when it enters.
		foreach (var place in _wasWithin)
		{
			if (Find(_within, place.Entity) < 0)
				Emit(place.Entity, new PointerLeave { Hit = place.Hit, Position = _position }, goesUp: false);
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
						Emit(zone.Entity, new PointerDragLeave { Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = dragged.Entity });
				}
				button.Zones.RemoveAt(i);
			}
			if (button.IsMoved)
				EnterZones(button);
		}
		for (var i = _within.Count - 1; i >= 0; i--)
		{
			if (Find(_wasWithin, _within[i].Entity) < 0)
				Emit(_within[i].Entity, new PointerEnter { Hit = _within[i].Hit, Position = _position }, goesUp: false);
		}
		foreach (var place in _over)
		{
			if (Find(_wasOver, place.Entity) < 0)
				Emit(place.Entity, new PointerOver { Hit = place.Hit, Position = _position });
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
					Emit(place.Entity, new PointerDragEnter { Hit = place.Hit, Position = _position, Button = button.Name, Dragged = dragged.Entity });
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
					Emit(place.Entity, new PointerDragStart { Hit = place.Hit, Position = _position, Button = button.Name });
				EnterZones(button);
			}
			foreach (var place in button.Pressed)
			{
				Emit(place.Entity, new PointerDrag { Hit = place.Hit, Position = _position, Button = button.Name, Distance = distance, Delta = step });
				foreach (var zone in button.Zones)
				{
					if (zone.Entity != place.Entity)
						Emit(zone.Entity, new PointerDragOver { Hit = zone.Hit, Position = _position, Button = button.Name, Dragged = place.Entity });
				}
			}
		}
		foreach (var place in _over)
			Emit(place.Entity, new PointerMove { Hit = place.Hit, Position = _position, Delta = delta });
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
			Emit(place.Entity, new PointerPress { Hit = place.Hit, Position = _position, Button = button.Name, Count = Count(button, place.Entity, now, 1) });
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
					Hit = place.Hit, Position = _position, Button = button.Name, Duration = TimeSpan.FromMilliseconds(Math.Max(now - button.Since, 0)), Count = Count(button, place.Entity, now, 0),
					WasDragged = button.IsMoved,
				});
			}
			Emit(place.Entity, new PointerRelease { Hit = place.Hit, Position = _position, Button = button.Name });
		}
		End(button, isDropped: true);
	}

	private void Cancel(Button button)
	{
		foreach (var place in button.Pressed)
			Emit(place.Entity, new PointerCancel { Hit = place.Hit, Position = _position, Button = button.Name });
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
						Emit(zone.Entity, new PointerDragDrop { Hit = zone.Hit, Position = _position, Button = button.Name, Dropped = place.Entity });
				}
				Emit(place.Entity, new PointerDragEnd { Hit = place.Hit, Position = _position, Button = button.Name, Distance = _position - button.From });
				LeaveZones(button, place.Entity);
			}
		}
		(button.IsDown, button.IsMoved) = (false, false);
		button.Pressed.Clear();
		button.Zones.Clear();
	}
}
