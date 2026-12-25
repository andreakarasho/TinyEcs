using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Input;

/// <summary>What happened to a finger.</summary>
public enum TouchPhase : byte
{
	/// <summary>It was put down.</summary>
	Started,
	/// <summary>It moved, or presses with another force.</summary>
	Moved,
	/// <summary>It was lifted.</summary>
	Ended,
	/// <summary>The system does not follow it any more, as when the window loses the focus: what it began is to be given up.</summary>
	Canceled,
}

/// <summary>An event: a finger on a touch screen. <see cref="Touches"/> has what comes of them.</summary>
public struct TouchInput
{
	/// <summary>What it did.</summary>
	public TouchPhase Phase;
	/// <summary>Where, in the window, in logical pixels from its top left.</summary>
	public Vector2 Position;
	/// <summary>The entity of the window. 0, as for a host that does not tell, is the primary one.</summary>
	public ulong Window;
	/// <summary>How strong it presses, from 0 to 1; null when the system does not say.</summary>
	public float? Force;
	/// <summary>Which finger: the same from <see cref="TouchPhase.Started"/> until it is lifted. It may be that of another finger later.</summary>
	public ulong Id;
}

/// <summary>A finger that is down, or was lifted in this frame.</summary>
public readonly struct Touch
{
	/// <inheritdoc cref="TouchInput.Id"/>
	public ulong Id { get; init; }
	/// <inheritdoc cref="TouchInput.Window"/>
	public ulong Window { get; init; }
	/// <summary>Where it was put down.</summary>
	public Vector2 StartPosition { get; init; }
	/// <summary>How strong it pressed then.</summary>
	public float? StartForce { get; init; }
	/// <summary>Where it was in the last frame; where it was put down, in its first.</summary>
	public Vector2 PreviousPosition { get; init; }
	/// <summary>How strong it pressed in the last frame.</summary>
	public float? PreviousForce { get; init; }
	/// <summary>Where it is, in the window, in logical pixels from its top left.</summary>
	public Vector2 Position { get; init; }
	/// <inheritdoc cref="TouchInput.Force"/>
	public float? Force { get; init; }

	/// <summary>Another one for each finger that is put down, as an id may come back in the same frame. 0 for one that nobody put down.</summary>
	internal int Number { get; init; }

	/// <summary>How far it moved since the last frame.</summary>
	public Vector2 Delta => Position - PreviousPosition;
	/// <summary>How far it is from where it was put down.</summary>
	public Vector2 Distance => Position - StartPosition;
}

/// <summary>
/// The fingers on the touch screen, a resource. A finger that is put down and lifted between two frames is in <see cref="IterJustPressed"/> and
/// <see cref="IterJustReleased"/>, and not in <see cref="Iter"/>.
///
/// A host calls <see cref="Feed"/> in <see cref="InputPlugin.FeedSet"/> for each thing that happens, in order. The rest does <see cref="InputPlugin.TouchSet"/>, which sends the
/// <see cref="TouchInput"/>s as events too. When the window loses the focus or closes, the host says <see cref="TouchPhase.Canceled"/> of each finger in it.
/// </summary>
public sealed class Touches
{
	private readonly List<TouchInput> _fed = [];
	private int _lastNumber;
	// In the order in which they were put down, or lifted.
	private readonly List<Touch> _pressed = [], _justPressed = [], _justReleased = [], _justCanceled = [];

	/// <summary>For a host: something happened to a finger.</summary>
	public void Feed(in TouchInput input) => _fed.Add(input);

	/// <summary>Those that are down, the one that was put down first as the first.</summary>
	public ReadOnlySpan<Touch> Iter() => CollectionsMarshal.AsSpan(_pressed);
	/// <summary>A finger that is down.</summary>
	public Touch? GetPressed(ulong id) => Get(_pressed, id);
	/// <summary>Where the first one is that is down, or was put down in this frame.</summary>
	public Vector2? FirstPressedPosition() => _pressed.Count > 0 ? _pressed[0].Position : _justPressed.Count > 0 ? _justPressed[0].Position : null;

	/// <summary>Those that were put down in this frame, as they were then.</summary>
	public ReadOnlySpan<Touch> IterJustPressed() => CollectionsMarshal.AsSpan(_justPressed);
	/// <summary>Whether a finger was put down in this frame.</summary>
	public bool AnyJustPressed() => _justPressed.Count > 0;
	/// <summary>Whether this one was put down in this frame.</summary>
	public bool JustPressed(ulong id) => Find(_justPressed, id) >= 0;

	/// <summary>Those that were lifted in this frame.</summary>
	public ReadOnlySpan<Touch> IterJustReleased() => CollectionsMarshal.AsSpan(_justReleased);
	/// <summary>Whether a finger was lifted in this frame.</summary>
	public bool AnyJustReleased() => _justReleased.Count > 0;
	/// <summary>Whether this one was lifted in this frame.</summary>
	public bool JustReleased(ulong id) => Find(_justReleased, id) >= 0;
	/// <summary>A finger that was lifted in this frame.</summary>
	public Touch? GetReleased(ulong id) => Get(_justReleased, id);

	/// <summary>Those that were lost in this frame.</summary>
	public ReadOnlySpan<Touch> IterJustCanceled() => CollectionsMarshal.AsSpan(_justCanceled);
	/// <summary>Whether a finger was lost in this frame.</summary>
	public bool AnyJustCanceled() => _justCanceled.Count > 0;
	/// <summary>Whether this one was lost in this frame.</summary>
	public bool JustCanceled(ulong id) => Find(_justCanceled, id) >= 0;

	/// <summary>This very finger, while it is down.</summary>
	internal Touch? GetHeld(in Touch touch) => GetPressed(touch.Id) is { } held && held.Number == touch.Number ? held : null;
	/// <summary>Whether this very finger was lost in this frame.</summary>
	internal bool WasLost(in Touch touch) => Get(_justCanceled, touch.Id) is { } lost && lost.Number == touch.Number;
	/// <summary>This very finger, when it was lifted in this frame. As it is given, when another one with its id was lifted after it: where it was itself nobody knows any more.</summary>
	internal Touch? GetLifted(in Touch touch) => GetReleased(touch.Id) is { } lifted && lifted.Number >= touch.Number && !WasLost(touch) ? lifted.Number == touch.Number ? lifted : touch : null;

	/// <summary>Takes a finger as lifted for the rest of the frame and after, until it is put down again.</summary>
	public void Release(ulong id)
	{
		if (Take(id) is { } touch)
			Put(_justReleased, touch);
	}

	/// <summary><see cref="Release"/> of all that are down.</summary>
	public void ReleaseAll()
	{
		foreach (var touch in _pressed)
			Put(_justReleased, touch);
		_pressed.Clear();
	}

	/// <summary>Forgets what happened in this frame. Those that are down stay so.</summary>
	public void Clear()
	{
		_justPressed.Clear();
		_justReleased.Clear();
		_justCanceled.Clear();
	}

	/// <summary>Forgets everything.</summary>
	public void ResetAll()
	{
		Clear();
		_pressed.Clear();
	}

	/// <summary>Takes what was fed since the last frame, and sends it.</summary>
	internal void Update(EventWriter<TouchInput> events)
	{
		Clear();
		foreach (ref var touch in CollectionsMarshal.AsSpan(_pressed))
		{
			if (touch.PreviousPosition != touch.Position || touch.PreviousForce != touch.Force)
				touch = touch with { PreviousPosition = touch.Position, PreviousForce = touch.Force };
		}
		foreach (ref readonly var input in CollectionsMarshal.AsSpan(_fed))
		{
			Apply(input);
			events.Send(input);
		}
		_fed.Clear();
	}

	private void Apply(in TouchInput input)
	{
		var touch = new Touch
		{
			Id = input.Id, Window = input.Window, StartPosition = input.Position, StartForce = input.Force,
			PreviousPosition = input.Position, PreviousForce = input.Force, Position = input.Position, Force = input.Force,
		};
		switch (input.Phase)
		{
			case TouchPhase.Started:
				touch = touch with { Number = ++_lastNumber };
				Put(_pressed, touch);
				Put(_justPressed, touch);
				break;
			case TouchPhase.Moved when Find(_pressed, input.Id) is >= 0 and var at:
				_pressed[at] = _pressed[at] with { Position = input.Position, Force = input.Force };
				break;
			// One that nobody has put down is lifted too, as in Bevy.
			case TouchPhase.Ended:
				Put(_justReleased, Take(input.Id) is { } lifted ? lifted with { Position = input.Position, Force = input.Force } : touch);
				break;
			case TouchPhase.Canceled:
				Put(_justCanceled, Take(input.Id) is { } lost ? lost with { Position = input.Position, Force = input.Force } : touch);
				break;
		}
	}

	private Touch? Take(ulong id)
	{
		if (Find(_pressed, id) is not (>= 0 and var at))
			return null;
		var touch = _pressed[at];
		_pressed.RemoveAt(at);
		return touch;
	}

	private static void Put(List<Touch> touches, in Touch touch)
	{
		if (Find(touches, touch.Id) is >= 0 and var at)
		{
			// One that nobody put down is not in the way of a known one.
			if (touch.Number == 0 && touches[at].Number != 0)
				return;
			touches.RemoveAt(at);
		}
		touches.Add(touch);
	}

	private static Touch? Get(List<Touch> touches, ulong id) => Find(touches, id) is >= 0 and var at ? touches[at] : null;

	private static int Find(List<Touch> touches, ulong id)
	{
		for (var i = 0; i < touches.Count; i++)
		{
			if (touches[i].Id == id)
				return i;
		}
		return -1;
	}
}
