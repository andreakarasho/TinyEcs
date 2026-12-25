using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// A ray of a certain length, to ask what it hits (bevy_math's <c>RayCast3d</c>).
/// <code>if (new RayCast3d(gun, forward, 100).AabbIntersectionAt(wall) is { } distance) ...</code>
/// All distances are along the ray, 0 when it starts inside, and null when it hits nothing.
/// </summary>
public readonly record struct RayCast3d
{
	private readonly Vector3 _reciprocal;

	/// <summary>Where it starts.</summary>
	public Vector3 Origin { get; }

	/// <summary>Which way it goes. Its length is 1.</summary>
	public Vector3 Direction { get; }

	/// <summary>How far it goes.</summary>
	public float Max { get; }

	/// <summary>From where it starts, which way it goes, in any length, and how far.</summary>
	/// <exception cref="ArgumentException">The direction has no length, or none that is a number.</exception>
	public RayCast3d(Vector3 origin, Vector3 direction, float max)
	{
		// Divided by it first: the square of a very small or large one is 0 or infinite.
		var largest = MathF.Max(MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y)), MathF.Abs(direction.Z));
		if (!(largest > 0 && float.IsFinite(largest)))
			throw RaySlab.NoDirection();
		(Origin, Direction, Max) = (origin, Vector3.Normalize(direction / largest), max);
		_reciprocal = Vector3.One / Direction;
	}

	/// <summary>How far it goes until it hits a box.</summary>
	public float? AabbIntersectionAt(Aabb3d box)
	{
		var (near, far) = (0f, Max);
		return near <= far
			&& RaySlab.Clip(Origin.X, _reciprocal.X, box.Min.X, box.Max.X, ref near, ref far)
			&& RaySlab.Clip(Origin.Y, _reciprocal.Y, box.Min.Y, box.Max.Y, ref near, ref far)
			&& RaySlab.Clip(Origin.Z, _reciprocal.Z, box.Min.Z, box.Max.Z, ref near, ref far)
			? near : null;
	}

	/// <summary>How far it goes until it hits a sphere.</summary>
	public float? SphereIntersectionAt(BoundingSphere sphere)
	{
		var offset = Origin - sphere.Center;
		var along = Vector3.Dot(offset, Direction);
		// Half of the way through it, squared. Below 0 the ray passes it.
		var inside = sphere.Radius * sphere.Radius - (offset - along * Direction).LengthSquared();
		if (!(inside >= 0))
			return null;
		var half = MathF.Sqrt(inside);
		if (along > half) // it lies behind
			return null;
		var distance = MathF.Max(-along - half, 0);
		return distance <= Max ? distance : null;
	}

	/// <summary>Whether it hits a box.</summary>
	public bool Intersects(Aabb3d box) => AabbIntersectionAt(box) != null;

	/// <summary>Whether it hits a sphere.</summary>
	public bool Intersects(BoundingSphere sphere) => SphereIntersectionAt(sphere) != null;
}

/// <summary>A box that is moved along a ray, to ask what it hits on its way (bevy_math's <c>AabbCast3d</c>).</summary>
/// <param name="Ray">The way that is added to its place.</param>
/// <param name="Aabb">The box, mostly around the origin of its own thing: it starts at this place plus that of the ray.</param>
public readonly record struct AabbCast3d(RayCast3d Ray, Aabb3d Aabb)
{
	/// <inheritdoc cref="RayCast3d(Vector3, Vector3, float)"/>
	public AabbCast3d(Aabb3d aabb, Vector3 origin, Vector3 direction, float max) : this(new(origin, direction, max), aabb) { }

	/// <summary>How far it goes until it touches the other, 0 when it does so at the start, and null when it never does.</summary>
	public float? AabbCollisionAt(Aabb3d other) => Ray.AabbIntersectionAt(new() { Min = other.Min - Aabb.Max, Max = other.Max - Aabb.Min });

	/// <summary>Whether it touches the other on its way.</summary>
	public bool Intersects(Aabb3d other) => AabbCollisionAt(other) != null;
}

/// <summary>A sphere that is moved along a ray, to ask what it hits on its way (bevy_math's <c>BoundingSphereCast</c>).</summary>
/// <param name="Ray">The way that is added to its place.</param>
/// <param name="Sphere">The sphere, mostly around the origin of its own thing: it starts at this place plus that of the ray.</param>
public readonly record struct BoundingSphereCast(RayCast3d Ray, BoundingSphere Sphere)
{
	/// <inheritdoc cref="RayCast3d(Vector3, Vector3, float)"/>
	public BoundingSphereCast(BoundingSphere sphere, Vector3 origin, Vector3 direction, float max) : this(new(origin, direction, max), sphere) { }

	/// <summary>How far it goes until it touches the other, 0 when it does so at the start, and null when it never does.</summary>
	public float? SphereCollisionAt(BoundingSphere other) => Ray.SphereIntersectionAt(new(other.Center - Sphere.Center, other.Radius + Sphere.Radius));

	/// <summary>Whether it touches the other on its way.</summary>
	public bool Intersects(BoundingSphere other) => SphereCollisionAt(other) != null;
}
