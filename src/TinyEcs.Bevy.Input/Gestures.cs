using System.Numerics;

namespace TinyEcs.Bevy.Input;

/// <summary>An event: two fingers go apart, above 0, or together. By 1 plus this a picture is to grow, to stay under the fingers.</summary>
public record struct PinchGesture(float Value);

/// <summary>An event: two fingers turn around each other, by an angle in radians since the last frame. Counterclockwise is above 0, as it is in 2D for a <see cref="Quaternion"/> around Z.</summary>
public record struct RotationGesture(float Value);

/// <summary>An event: two fingers move together, by so many logical pixels since the last frame, Y down.</summary>
public record struct PanGesture(Vector2 Value);

internal static class Gestures
{
	/// <summary>Of a frame in which two fingers are down, no more, in one window. Each of the three is sent when there is something of it.</summary>
	public static void Send(Touches touches, EventWriter<PinchGesture> pinches, EventWriter<RotationGesture> rotations, EventWriter<PanGesture> pans)
	{
		if (touches.Iter() is not [var a, var b] || a.Window != b.Window || touches.AnyJustPressed())
			return;
		var pan = (a.Delta + b.Delta) / 2;
		if (pan != Vector2.Zero)
			pans.Send(new(pan));
		var (from, to) = (b.PreviousPosition - a.PreviousPosition, b.Position - a.Position);
		// Two that lie on each other have no direction, and any distance is infinitely more.
		if (!(from.Length() >= 1 && to.Length() >= 1))
			return;
		var pinch = to.Length() / from.Length() - 1;
		if (pinch != 0)
			pinches.Send(new(pinch));
		// Y is down.
		var angle = MathF.Atan2(from.Y * to.X - from.X * to.Y, Vector2.Dot(from, to));
		if (angle != 0)
			rotations.Send(new(angle));
	}
}
