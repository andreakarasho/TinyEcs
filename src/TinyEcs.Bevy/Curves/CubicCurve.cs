using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// Smooth ways through or along some points (bevy_math's cubic splines). <c>T</c> is <c>float</c>, <c>Vector2</c>, <c>Vector3</c>
/// or <c>Vector4</c>. With <c>cyclic</c> the way ends where it began.
/// <code>
/// var road = CubicCurve.CatmullRom([a, b, c, d], cyclic: true);
/// var there = road.Position(2.5f);   // half way from c to d
/// </code>
/// </summary>
public static class CubicCurve
{
	/// <summary>
	/// Bézier curves, four points each: where it starts, two that pull it, where it ends. Not joined to one another unless the
	/// points say so.
	/// </summary>
	public static CubicCurve<T> Bezier<T>(ReadOnlySpan<T> points) where T : struct
	{
		if (points.Length == 0 || points.Length % 4 != 0)
			throw new ArgumentException($"A Bézier curve takes four points for each segment, and these are {points.Length}.", nameof(points));
		var segments = new CubicSegment<T>[points.Length / 4];
		for (var i = 0; i < segments.Length; i++)
			segments[i] = CubicSegment.Bezier(points[4 * i], points[4 * i + 1], points[4 * i + 2], points[4 * i + 3]);
		return new(segments);
	}

	/// <summary>Through all points, at each with the velocity given for it.</summary>
	public static CubicCurve<T> Hermite<T>(ReadOnlySpan<T> points, ReadOnlySpan<T> velocities, bool cyclic = false) where T : struct
	{
		if (points.Length != velocities.Length)
			throw new ArgumentException($"Each point needs its velocity: {points.Length} points, {velocities.Length} velocities.", nameof(velocities));
		var segments = Segments<T>(points.Length, cyclic);
		for (var i = 0; i < segments.Length; i++)
		{
			var next = (i + 1) % points.Length;
			segments[i] = HermiteSegment<T>(CurveValue.From(points[i]), CurveValue.From(velocities[i]), CurveValue.From(points[next]), CurveValue.From(velocities[next]));
		}
		return new(segments);
	}

	/// <summary>
	/// Through all points. The velocity at each is <paramref name="tension"/> times the way from the one before it to the one
	/// after it: with 0 it stops at each point.
	/// </summary>
	public static CubicCurve<T> CardinalSpline<T>(float tension, ReadOnlySpan<T> points, bool cyclic = false) where T : struct
	{
		var segments = Segments<T>(points.Length, cyclic);
		for (var i = 0; i < segments.Length; i++)
			segments[i] = HermiteSegment<T>(At(points, i, cyclic), Velocity(points, i), At(points, i + 1, cyclic), Velocity(points, i + 1));
		return new(segments);

		Vector4 Velocity(ReadOnlySpan<T> points, int i) => tension * (At(points, i + 1, cyclic) - At(points, i - 1, cyclic));
	}

	/// <summary>Through all points, and smoothly so: the <see cref="CardinalSpline"/> of tension 0.5.</summary>
	public static CubicCurve<T> CatmullRom<T>(ReadOnlySpan<T> points, bool cyclic = false) where T : struct => CardinalSpline(0.5f, points, cyclic);

	/// <summary>Near the points and not through them, but with no jump in the acceleration: for the way of a camera.</summary>
	/// <param name="points">At least four, or two when it is cyclic.</param>
	/// <param name="cyclic">Whether it ends where it began.</param>
	public static CubicCurve<T> BSpline<T>(ReadOnlySpan<T> points, bool cyclic = false) where T : struct
	{
		var needed = cyclic ? 2 : 4;
		if (points.Length < needed)
			throw TooFew(points.Length, needed);
		var segments = new CubicSegment<T>[cyclic ? points.Length : points.Length - 3];
		for (var i = 0; i < segments.Length; i++)
		{
			var (p0, p1, p2, p3) = (At(points, i, cyclic), At(points, i + 1, cyclic), At(points, i + 2, cyclic), At(points, i + 3, cyclic));
			segments[i] = new((p0 + 4 * p1 + p2) / 6, (p2 - p0) / 2, (p0 - 2 * p1 + p2) / 2, (3 * (p1 - p2) + p3 - p0) / 6);
		}
		return new(segments);
	}

	/// <summary>Straight from point to point (Bevy's <c>LinearSpline</c>).</summary>
	public static CubicCurve<T> Linear<T>(ReadOnlySpan<T> points, bool cyclic = false) where T : struct
	{
		var segments = Segments<T>(points.Length, cyclic);
		for (var i = 0; i < segments.Length; i++)
		{
			var from = At(points, i, cyclic);
			segments[i] = new(from, At(points, i + 1, cyclic) - from, default, default);
		}
		return new(segments);
	}

	private static CubicSegment<T>[] Segments<T>(int points, bool cyclic) where T : struct
		=> points < 2 ? throw TooFew(points, 2) : new CubicSegment<T>[cyclic ? points : points - 1];

	private static ArgumentException TooFew(int points, int needed) => new($"It takes at least {needed} points, and there are {points}.", "points");

	// Beyond the ends of an open one the way goes on straight.
	private static Vector4 At<T>(ReadOnlySpan<T> points, int i, bool cyclic) where T : struct
	{
		if (cyclic)
			return CurveValue.From(points[(i + points.Length) % points.Length]);
		if (i < 0)
			return 2 * CurveValue.From(points[0]) - CurveValue.From(points[1]);
		if (i >= points.Length)
			return 2 * CurveValue.From(points[^1]) - CurveValue.From(points[^2]);
		return CurveValue.From(points[i]);
	}

	private static CubicSegment<T> HermiteSegment<T>(Vector4 p0, Vector4 v0, Vector4 p1, Vector4 v1) where T : struct
		=> new(p0, v0, 3 * (p1 - p0) - 2 * v0 - v1, 2 * (p0 - p1) + v0 + v1);
}

/// <summary>A chain of <see cref="CubicSegment{T}"/>, made by <see cref="CubicCurve"/>. Its time goes from 0 to the number of segments.</summary>
public sealed class CubicCurve<T> where T : struct
{
	private readonly CubicSegment<T>[] _segments;

	internal CubicCurve(CubicSegment<T>[] segments) => _segments = segments;

	/// <summary>Its parts. The one at <c>i</c> has the times from <c>i</c> to <c>i + 1</c>.</summary>
	public ReadOnlySpan<CubicSegment<T>> Segments => _segments;

	/// <summary>
	/// Where it is at <paramref name="t"/>, from 0 to the number of <see cref="Segments"/>. Beyond that the first and the last
	/// one go on, also when it is cyclic: take the remainder there.
	/// </summary>
	public T Position(float t) => SegmentAt(ref t).Position(t);

	/// <summary>How fast it goes there, in units per segment, and so which way.</summary>
	public T Velocity(float t) => SegmentAt(ref t).Velocity(t);

	/// <summary>How its velocity changes there.</summary>
	public T Acceleration(float t) => SegmentAt(ref t).Acceleration(t);

	private ref readonly CubicSegment<T> SegmentAt(ref float t)
	{
		// The cast of NaN or of what is too large for an int is one of the ends.
		var i = Math.Clamp((int)MathF.Floor(t), 0, _segments.Length - 1);
		t -= i;
		return ref _segments[i];
	}
}

/// <summary>One part of a <see cref="CubicCurve{T}"/>, or a curve of its own: <c>a + bt + ct² + dt³</c>, from 0 to 1.</summary>
public readonly record struct CubicSegment<T> where T : struct
{
	private readonly Vector4 _a, _b, _c, _d;

	internal CubicSegment(Vector4 a, Vector4 b, Vector4 c, Vector4 d) => (_a, _b, _c, _d) = (a, b, c, d);

	/// <summary>Where it is at <paramref name="t"/>.</summary>
	public T Position(float t) => CurveValue.To<T>(_a + (_b + (_c + _d * t) * t) * t);

	/// <summary>How fast it goes at <paramref name="t"/>.</summary>
	public T Velocity(float t) => CurveValue.To<T>(_b + (2 * _c + 3 * t * _d) * t);

	/// <summary>How its velocity changes at <paramref name="t"/>.</summary>
	public T Acceleration(float t) => CurveValue.To<T>(2 * _c + 6 * t * _d);
}

/// <summary>Curves of a single segment.</summary>
public static class CubicSegment
{
	/// <summary>A Bézier curve from the first point to the last, pulled by the two others.</summary>
	public static CubicSegment<T> Bezier<T>(T start, T control1, T control2, T end) where T : struct
	{
		var (p0, p1, p2, p3) = (CurveValue.From(start), CurveValue.From(control1), CurveValue.From(control2), CurveValue.From(end));
		return new(p0, 3 * (p1 - p0), 3 * (p0 - 2 * p1 + p2), 3 * (p1 - p2) + p3 - p0);
	}

	/// <summary>
	/// The <c>cubic-bezier(x1, y1, x2, y2)</c> of CSS, to be asked with <see cref="Ease"/> (Bevy's <c>new_bezier_easing</c>).
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">An x is not in 0..1: the curve would have two values at one time.</exception>
	public static CubicSegment<Vector2> BezierEasing(Vector2 control1, Vector2 control2)
	{
		if (!(control1.X is >= 0 and <= 1))
			throw new ArgumentOutOfRangeException(nameof(control1), control1, "Its x has to be from 0 to 1.");
		if (!(control2.X is >= 0 and <= 1))
			throw new ArgumentOutOfRangeException(nameof(control2), control2, "Its x has to be from 0 to 1.");
		return Bezier(Vector2.Zero, control1, control2, Vector2.One);
	}

	/// <summary>The y of a <see cref="BezierEasing"/> where its x is <paramref name="time"/>, which is limited to 0..1.</summary>
	public static float Ease(this in CubicSegment<Vector2> easing, float time)
	{
		if (!(time > 0))
			return 0;
		if (time >= 1)
			return 1;

		// By halves: x only grows, and where it hardly does, Newton's way leaps too far.
		var (low, high) = (0f, 1f);
		for (var i = 0; i < 24; i++)
		{
			var middle = (low + high) / 2;
			if (easing.Position(middle).X < time)
				low = middle;
			else
				high = middle;
		}
		return easing.Position((low + high) / 2).Y;
	}
}
