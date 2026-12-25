using System.Diagnostics;
using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// A rectangle whose sides lie along the axes (bevy_math's <c>Aabb2d</c>), for a quick answer to what may touch.
/// Nothing changes one: its methods return a new one.
/// </summary>
public readonly record struct Aabb2d
{
	/// <summary>The corner with the lowest coordinates.</summary>
	public Vector2 Min { get; init; }

	/// <summary>The corner with the highest coordinates.</summary>
	public Vector2 Max { get; init; }

	/// <summary>From its center, and how far it goes from there each way.</summary>
	public Aabb2d(Vector2 center, Vector2 halfSize)
	{
		Debug.Assert(halfSize.X >= 0 && halfSize.Y >= 0);
		(Min, Max) = (center - halfSize, center + halfSize);
	}

	/// <summary>From two opposite corners, the lower one first.</summary>
	public static Aabb2d FromMinMax(Vector2 min, Vector2 max)
	{
		Debug.Assert(max.X >= min.X && max.Y >= min.Y);
		return new() { Min = min, Max = max };
	}

	/// <summary>The smallest one with all points in it.</summary>
	/// <exception cref="ArgumentException">There is none.</exception>
	public static Aabb2d FromPointCloud(ReadOnlySpan<Vector2> points)
	{
		if (points.IsEmpty)
			throw new ArgumentException("There is no rectangle around no points.", nameof(points));
		var (min, max) = (points[0], points[0]);
		foreach (var point in points)
			(min, max) = (Vector2.Min(min, point), Vector2.Max(max, point));
		return new() { Min = min, Max = max };
	}

	/// <summary>Its middle.</summary>
	public Vector2 Center => (Min + Max) / 2;

	/// <summary>How far it goes from its middle each way.</summary>
	public Vector2 HalfSize => (Max - Min) / 2;

	/// <summary>Its area.</summary>
	public float VisibleArea
	{
		get
		{
			var size = Vector2.Max(Max - Min, Vector2.Zero);
			return size.X * size.Y;
		}
	}

	/// <summary>The smallest circle around it.</summary>
	public BoundingCircle BoundingCircle() => new(Center, Vector2.Distance(Min, Max) / 2);

	/// <summary>The point in it that is nearest to <paramref name="point"/>: that one itself when it is in it.</summary>
	public Vector2 ClosestPoint(Vector2 point) => Vector2.Min(Vector2.Max(point, Min), Max);

	/// <summary>Whether all of <paramref name="other"/> is in it.</summary>
	public bool Contains(Aabb2d other) => other.Min.X >= Min.X && other.Min.Y >= Min.Y && Max.X >= other.Max.X && Max.Y >= other.Max.Y;

	/// <summary>Whether the two have a point in common. To touch is enough.</summary>
	public bool Intersects(Aabb2d other) => other.Max.X >= Min.X && other.Max.Y >= Min.Y && Max.X >= other.Min.X && Max.Y >= other.Min.Y;

	/// <inheritdoc cref="Intersects(Aabb2d)"/>
	public bool Intersects(BoundingCircle circle) => Vector2.DistanceSquared(circle.Center, ClosestPoint(circle.Center)) <= circle.Radius * circle.Radius;

	/// <summary>The smallest one around the two.</summary>
	public Aabb2d Merge(Aabb2d other) => new() { Min = Vector2.Min(Min, other.Min), Max = Vector2.Max(Max, other.Max) };

	/// <summary>Larger by <paramref name="amount"/> at each side.</summary>
	public Aabb2d Grow(Vector2 amount) => FromMinMax(Min - amount, Max + amount);

	/// <summary>Smaller by <paramref name="amount"/> at each side, which is at most half of it.</summary>
	public Aabb2d Shrink(Vector2 amount) => FromMinMax(Min + amount, Max - amount);

	/// <summary>With the same center, and its size times <paramref name="scale"/>.</summary>
	public Aabb2d ScaleAroundCenter(Vector2 scale) => new(Center, HalfSize * scale);

	/// <summary>Moved.</summary>
	public Aabb2d TranslatedBy(Vector2 translation) => new() { Min = Min + translation, Max = Max + translation };

	/// <summary>
	/// The one around this one when it is turned about the origin, so mostly larger: turn the points instead where that
	/// matters, and never one that was turned before. Counterclockwise.
	/// </summary>
	public Aabb2d RotatedBy(float radians)
	{
		var (sin, cos) = MathF.SinCos(radians);
		var half = Vector2.Abs(new(cos, sin)) * HalfSize.X + Vector2.Abs(new(sin, cos)) * HalfSize.Y;
		return new(new Vector2(cos * Center.X - sin * Center.Y, sin * Center.X + cos * Center.Y), half);
	}

	/// <summary>Turned about the origin as by <see cref="RotatedBy"/>, then moved.</summary>
	public Aabb2d TransformedBy(Vector2 translation, float radians) => RotatedBy(radians).TranslatedBy(translation);
}

/// <summary>A circle around something (bevy_math's <c>BoundingCircle</c>). Nothing changes one: its methods return a new one.</summary>
public readonly record struct BoundingCircle
{
	/// <summary>Its middle.</summary>
	public Vector2 Center { get; init; }

	/// <summary>How far it goes from there.</summary>
	public float Radius { get; init; }

	/// <summary>From its middle and its radius, which is not negative.</summary>
	public BoundingCircle(Vector2 center, float radius)
	{
		Debug.Assert(radius >= 0);
		(Center, Radius) = (center, radius);
	}

	/// <summary>One with all points in it, around their average: not always the smallest.</summary>
	/// <exception cref="ArgumentException">There is none.</exception>
	public static BoundingCircle FromPointCloud(ReadOnlySpan<Vector2> points)
	{
		if (points.IsEmpty)
			throw new ArgumentException("There is no circle around no points.", nameof(points));
		var center = Vector2.Zero;
		foreach (var point in points)
			center += point;
		center /= points.Length;
		var squared = 0f;
		foreach (var point in points)
			squared = MathF.Max(squared, Vector2.DistanceSquared(center, point));
		return new(center, MathF.Sqrt(squared));
	}

	/// <summary>Its area.</summary>
	public float VisibleArea => MathF.PI * Radius * Radius;

	/// <summary>The rectangle around it.</summary>
	public Aabb2d Aabb2d() => new(Center, new Vector2(Radius));

	/// <summary>The point in it that is nearest to <paramref name="point"/>: that one itself when it is in it.</summary>
	public Vector2 ClosestPoint(Vector2 point)
	{
		var away = point - Center;
		var squared = away.LengthSquared();
		return squared <= Radius * Radius ? point : Center + away * (Radius / MathF.Sqrt(squared));
	}

	/// <summary>Whether all of <paramref name="other"/> is in it.</summary>
	public bool Contains(BoundingCircle other)
	{
		var room = Radius - other.Radius;
		return room >= 0 && Vector2.DistanceSquared(Center, other.Center) <= room * room;
	}

	/// <summary>Whether the two have a point in common. To touch is enough.</summary>
	public bool Intersects(BoundingCircle other)
	{
		var reach = Radius + other.Radius;
		return Vector2.DistanceSquared(Center, other.Center) <= reach * reach;
	}

	/// <inheritdoc cref="Intersects(BoundingCircle)"/>
	public bool Intersects(Aabb2d rectangle) => rectangle.Intersects(this);

	/// <summary>The smallest one around the two.</summary>
	public BoundingCircle Merge(BoundingCircle other)
	{
		var way = other.Center - Center;
		var length = way.Length();
		if (Radius >= length + other.Radius)
			return this;
		if (other.Radius >= length + Radius)
			return other;
		return new((Center + other.Center) / 2 + way * ((other.Radius - Radius) / (2 * length)), (length + Radius + other.Radius) / 2);
	}

	/// <summary>Larger by <paramref name="amount"/> all around.</summary>
	public BoundingCircle Grow(float amount) => new(Center, Radius + amount);

	/// <summary>Smaller by <paramref name="amount"/> all around, which is at most its radius.</summary>
	public BoundingCircle Shrink(float amount) => new(Center, Radius - amount);

	/// <summary>With the same center, and its radius times <paramref name="scale"/>.</summary>
	public BoundingCircle ScaleAroundCenter(float scale) => new(Center, Radius * scale);

	/// <summary>Moved.</summary>
	public BoundingCircle TranslatedBy(Vector2 translation) => this with { Center = Center + translation };

	/// <summary>Turned about the origin. Counterclockwise.</summary>
	public BoundingCircle RotatedBy(float radians)
	{
		var (sin, cos) = MathF.SinCos(radians);
		return this with { Center = new(cos * Center.X - sin * Center.Y, sin * Center.X + cos * Center.Y) };
	}

	/// <summary>Turned about the origin, then moved.</summary>
	public BoundingCircle TransformedBy(Vector2 translation, float radians) => RotatedBy(radians).TranslatedBy(translation);
}
