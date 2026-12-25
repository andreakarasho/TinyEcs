using System.Numerics;

namespace TinyEcs.Bevy.UI.Paint;

/// <summary>A CSS gradient: at least two stops, ascending in 0..1.</summary>
public sealed class Gradient
{
	public bool Radial;
	/// <summary>Around <see cref="Center"/>, clockwise; a stop at 1 is after a whole turn. Not with <see cref="Radial"/>.</summary>
	public bool Conic;
	/// <summary>Linear: the direction in CSS degrees (0: to the top, 90: to the right). Conic: where it starts.</summary>
	public float Degrees;
	/// <summary>Radial and conic: the centre as a fraction of the box; a radial one is sized to the farthest corner.</summary>
	public Vector2 Center;
	public bool Circle;
	public (float At, Color Color)[] Stops = [];

	/// <summary>The colour at (x, y) of a w x h box.</summary>
	public Color ColorAt(float x, float y, float w, float h)
	{
		float t;
		if (Conic)
		{
			t = MathF.Atan2(x - Center.X * w, Center.Y * h - y) / MathF.Tau - Degrees / 360;
			t -= MathF.Floor(t);
		}
		else if (!Radial)
		{
			var (sin, cos) = MathF.SinCos(Degrees * MathF.PI / 180);
			var length = MathF.Abs(w * sin) + MathF.Abs(h * cos);
			t = ((x - w * 0.5f) * sin - (y - h * 0.5f) * cos) / MathF.Max(length, Epsilon) + 0.5f;
		}
		else
		{
			float cx = Center.X * w, cy = Center.Y * h;
			float dx = MathF.Max(cx, w - cx), dy = MathF.Max(cy, h - cy);
			// An ellipse has the box's proportions: its radii are the farthest sides' times the root of 2.
			var (rx, ry) = Circle ? (Length(dx, dy), Length(dx, dy)) : (dx * 1.41421356f, dy * 1.41421356f);
			t = Length((x - cx) / MathF.Max(rx, Epsilon), (y - cy) / MathF.Max(ry, Epsilon));
		}
		var last = Stops[0];
		if (t < last.At)
			return last.Color;
		foreach (var s in Stops)
		{
			if (t < s.At)
			{
				var k = (t - last.At) / MathF.Max(s.At - last.At, Epsilon);
				Color a = last.Color, b = s.Color;
				// Premultiplied, as in CSS: fading to `transparent` doesn't pass through its black.
				var alpha = a.A + (b.A - a.A) * k;
				float Mix(float p, float q) => alpha <= 0 ? p : (p * a.A + (q * b.A - p * a.A) * k) / alpha;
				return new Color(Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B), alpha);
			}
			last = s;
		}
		return last.Color;
	}

	private const float Epsilon = 1e-7f;

	private static float Length(float x, float y) => MathF.Sqrt(x * x + y * y);
}
