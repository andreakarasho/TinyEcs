using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>What points at something: the mouse, which is the default, or a finger on a touch screen.</summary>
public readonly record struct PointerId
{
	// 0 for the mouse, for a finger one more than its id. No system gives the last id of all, which would be the mouse.
	private readonly ulong _number;

	private PointerId(ulong number) => _number = number;

	/// <summary>The mouse.</summary>
	public static PointerId Mouse => default;

	/// <summary>The finger with this <see cref="Input.TouchInput.Id"/>.</summary>
	public static PointerId Touch(ulong id) => new(unchecked(id + 1));

	/// <summary>Whether it is the mouse.</summary>
	public bool IsMouse => _number == 0;

	/// <summary>The <see cref="Input.TouchInput.Id"/> of a finger; null for the mouse.</summary>
	public ulong? TouchId => _number == 0 ? null : _number - 1;

	/// <inheritdoc/>
	public override string ToString() => TouchId is { } id ? $"Touch({id})" : "Mouse";
}

/// <summary>A button of the pointer.</summary>
public enum PointerButton : byte
{
	/// <summary>The left one of a mouse, and a finger that is down.</summary>
	Primary,
	/// <summary>The right one.</summary>
	Secondary,
	/// <summary>The middle one.</summary>
	Middle,
}

/// <summary>Event: the pointer came over an entity, or over another part of it. It goes up to the parents, as all but <see cref="PointerEnter"/> and <see cref="PointerLeave"/>.</summary>
public struct PointerOver
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where on the entity.</summary>
	public HitData Hit;
	/// <summary>Where in the window, in logical pixels from its top left, Y down.</summary>
	public Vector2 Position;
}

/// <summary>Event: the pointer is not over an entity any more: one of them moved, or something is in front of it. An entity that is gone hears nothing, but its parents get their <see cref="PointerLeave"/>.</summary>
public struct PointerOut
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where it last was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
}

/// <summary>Event: the pointer came over an entity or one of its descendants, and was over none of them before. Each entity hears its own: it does not go up.</summary>
public struct PointerEnter
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where on what is hit.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
}

/// <summary>Event: the pointer is neither over an entity nor over a descendant of it any more. Each entity hears its own: it does not go up.</summary>
public struct PointerLeave
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where it last was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
}

/// <summary>Event: the pointer moved, and is over an entity. Not sent when the entity moves under a pointer that rests.</summary>
public struct PointerMove
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <summary>Since the last frame, in logical pixels.</summary>
	public Vector2 Delta;
}

/// <summary>Event: a button went down over an entity.</summary>
public struct PointerPress
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <summary>Which one.</summary>
	public PointerButton Button;
	/// <summary>1, or more when the entity was pressed or clicked no longer ago than <see cref="PickingSettings.MultiClickInterval"/>.</summary>
	public int Count;
}

/// <summary>Event: a button went up over an entity, wherever it went down.</summary>
public struct PointerRelease
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
}

/// <summary>Event: a button went down and up over the same entity. Also when it was dragged in between, as in Bevy: see <see cref="WasDragged"/>.</summary>
public struct PointerClick
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>Since the press.</summary>
	public TimeSpan Duration;
	/// <summary>That of the press: 2 for a double click.</summary>
	public int Count;
	/// <summary>There was a <see cref="PointerDragStart"/> since the press.</summary>
	public bool WasDragged;
}

/// <summary>Event: a button that is down was lost, and there will be no click and no drop: the window lost the focus, something consumed the release, or picking was turned off. To the entity that was pressed.</summary>
public struct PointerCancel
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where the press was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
}

/// <summary>Event: the pointer moved for the first time since a button went down over an entity, by however little unless <see cref="PickingSettings.DragThreshold"/> says otherwise.</summary>
public struct PointerDragStart
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where the press was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
}

/// <summary>Event: the pointer moved while an entity is dragged, wherever it is.</summary>
public struct PointerDrag
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where the press was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>Since the press, in logical pixels.</summary>
	public Vector2 Distance;
	/// <summary>Since the last frame, in logical pixels; of the first one since the press.</summary>
	public Vector2 Delta;
}

/// <summary>Event: the button went up again, or was lost, after <see cref="PointerDragStart"/>. Each drag has one, unless its entity is gone.</summary>
public struct PointerDragEnd
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where the press was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <inheritdoc cref="PointerDrag.Distance"/>
	public Vector2 Distance;
}

/// <summary>Event: something is dragged over an entity, to which this is sent. Not to what is dragged.</summary>
public struct PointerDragEnter
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>What is dragged.</summary>
	public ulong Dragged;
}

/// <summary>Event: the pointer moved over an entity while something is dragged.</summary>
public struct PointerDragOver
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>What is dragged.</summary>
	public ulong Dragged;
}

/// <summary>Event: what is dragged is not over an entity any more, or its drag ended there. Each <see cref="PointerDragEnter"/> is followed by one, also when what was dragged is gone.</summary>
public struct PointerDragLeave
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <summary>Where it last was.</summary>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>What was dragged. It may be gone.</summary>
	public ulong Dragged;
}

/// <summary>Event: the button went up while something was dragged over an entity, to which this is sent.</summary>
public struct PointerDragDrop
{
	/// <summary>The mouse, or which finger.</summary>
	public PointerId Pointer;
	/// <inheritdoc cref="PointerOver.Hit"/>
	public HitData Hit;
	/// <inheritdoc cref="PointerOver.Position"/>
	public Vector2 Position;
	/// <inheritdoc cref="PointerPress.Button"/>
	public PointerButton Button;
	/// <summary>What was dragged here.</summary>
	public ulong Dropped;
}
