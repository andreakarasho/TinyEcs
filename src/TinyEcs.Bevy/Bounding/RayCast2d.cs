using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// A ray of a certain length, to ask what it hits (bevy_math's <c>RayCast2d</c>).
/// <code>if (new RayCast2d(gun, forward, 100).AabbIntersectionAt(wall) is { } distance) ...</code>
/// All distances are along the ray, 0 when it starts inside, and null when it hits nothing.
/// </summary>
public readonly record struct RayCast2d
{
	private readonly Vector2 _reciprocal;

	/// <summary>Where it starts.</summary>
	public Vector2 Origin { get; }

	/// <summary>Which way it goes. Its length is 1.</summary>
	public Vector2 Direction { get; }

	/// <summary>How far it goes.</summary>
	public float Max { get; }

	/// <summary>From where it starts, which way it goes, in any length, and how far.</summary>
	/// <exception cref="ArgumentException">The direction has no length, or none that is a number.</exception>
	public RayCast2d(Vector2 origin, Vector2 direction, float max)
	{
		// Divided by it first: the square of a very small or large one is 0 or infinite.
		var largest = MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));
		if (!(largest > 0 && float.IsFinite(largest)))
			throw RaySlab.NoDirection();
		(Origin, Direction, Max) = (origin, Vector2.Normalize(direction / largest), max);
		_reciprocal = Vector2.One / Direction;
	}

	/// <summary>How far it goes until it hits a rectangle.</summary>
	public float? AabbIntersectionAt(Aabb2d rectangle)
	{
		var (near, far) = (0f, Max);
		return near <= far
			&& RaySlab.Clip(Origin.X, _reciprocal.X, rectangle.Min.X, rectangle.Max.X, ref near, ref far)
			&& RaySlab.Clip(Origin.Y, _reciprocal.Y, rectangle.Min.Y, rectangle.Max.Y, ref near, ref far)
			? near : null;
	}

	/// <summary>How far it goes until it hits a circle.</summary>
	public float? CircleIntersectionAt(BoundingCircle circle)
	{
		var offset = Origin - circle.Center;
		var along = Vector2.Dot(offset, Direction);
		// Half of the way through it, squared. Below 0 the ray passes it.
		var inside = circle.Radius * circle.Radius - (offset - along * Direction).LengthSquared();
		if (!(inside >= 0))
			return null;
		var half = MathF.Sqrt(inside);
		if (along > half) // it lies behind
			return null;
		var distance = MathF.Max(-along - half, 0);
		return distance <= Max ? distance : null;
	}

	/// <summary>Whether it hits a rectangle.</summary>
	public bool Intersects(Aabb2d rectangle) => AabbIntersectionAt(rectangle) != null;

	/// <summary>Whether it hits a circle.</summary>
	public bool Intersects(BoundingCircle circle) => CircleIntersectionAt(circle) != null;
}

/// <summary>A rectangle that is moved along a ray, to ask what it hits on its way (bevy_math's <c>AabbCast2d</c>).</summary>
/// <param name="Ray">The way that is added to its place.</param>
/// <param name="Aabb">The rectangle, mostly around the origin of its own thing: it starts at this place plus that of the ray.</param>
public readonly record struct AabbCast2d(RayCast2d Ray, Aabb2d Aabb)
{
	/// <inheritdoc cref="RayCast2d(Vector2, Vector2, float)"/>
	public AabbCast2d(Aabb2d aabb, Vector2 origin, Vector2 direction, float max) : this(new(origin, direction, max), aabb) { }

	/// <summary>How far it goes until it touches the other, 0 when it does so at the start, and null when it never does.</summary>
	public float? AabbCollisionAt(Aabb2d other) => Ray.AabbIntersectionAt(new() { Min = other.Min - Aabb.Max, Max = other.Max - Aabb.Min });

	/// <summary>Whether it touches the other on its way.</summary>
	public bool Intersects(Aabb2d other) => AabbCollisionAt(other) != null;
}

/// <summary>A circle that is moved along a ray, to ask what it hits on its way (bevy_math's <c>BoundingCircleCast</c>).</summary>
/// <param name="Ray">The way that is added to its place.</param>
/// <param name="Circle">The circle, mostly around the origin of its own thing: it starts at this place plus that of the ray.</param>
public readonly record struct BoundingCircleCast(RayCast2d Ray, BoundingCircle Circle)
{
	/// <inheritdoc cref="RayCast2d(Vector2, Vector2, float)"/>
	public BoundingCircleCast(BoundingCircle circle, Vector2 origin, Vector2 direction, float max) : this(new(origin, direction, max), circle) { }

	/// <summary>How far it goes until it touches the other, 0 when it does so at the start, and null when it never does.</summary>
	public float? CircleCollisionAt(BoundingCircle other) => Ray.CircleIntersectionAt(new(other.Center - Circle.Center, other.Radius + Circle.Radius));

	/// <summary>Whether it touches the other on its way.</summary>
	public bool Intersects(BoundingCircle other) => CircleCollisionAt(other) != null;
}

/// <summary>The part of a ray between two planes across one axis.</summary>
internal static class RaySlab
{
	public static bool Clip(float origin, float reciprocal, float min, float max, ref float near, ref float far)
	{
		// Along the planes: between them all the way, or nowhere. The formula would give infinity or NaN. 0 is that of a
		// default ray, which goes nowhere.
		if (!float.IsNormal(reciprocal))
			return origin >= min && origin <= max;

		var (a, b) = ((min - origin) * reciprocal, (max - origin) * reciprocal);
		near = MathF.Max(near, MathF.Min(a, b));
		far = MathF.Min(far, MathF.Max(a, b));
		return near <= far;
	}

	public static ArgumentException NoDirection() => new("A ray needs a direction: this one has no length, or one that is not a number.", "direction");
}
