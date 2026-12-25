using System.Diagnostics;
using System.Numerics;

namespace TinyEcs.Bevy;

/// <summary>
/// A box whose sides lie along the axes (bevy_math's <c>Aabb3d</c>), for a quick answer to what may touch.
/// Nothing changes one: its methods return a new one.
/// <para>Not the <c>Aabb</c> of the renderer: that one is a component, in the space of its entity.</para>
/// </summary>
public readonly record struct Aabb3d
{
	/// <summary>The corner with the lowest coordinates.</summary>
	public Vector3 Min { get; init; }

	/// <summary>The corner with the highest coordinates.</summary>
	public Vector3 Max { get; init; }

	/// <summary>From its center, and how far it goes from there each way.</summary>
	public Aabb3d(Vector3 center, Vector3 halfSize)
	{
		Debug.Assert(halfSize.X >= 0 && halfSize.Y >= 0 && halfSize.Z >= 0);
		(Min, Max) = (center - halfSize, center + halfSize);
	}

	/// <summary>From two opposite corners, the lower one first.</summary>
	public static Aabb3d FromMinMax(Vector3 min, Vector3 max)
	{
		Debug.Assert(max.X >= min.X && max.Y >= min.Y && max.Z >= min.Z);
		return new() { Min = min, Max = max };
	}

	/// <summary>The smallest one with all points in it.</summary>
	/// <exception cref="ArgumentException">There is none.</exception>
	public static Aabb3d FromPointCloud(ReadOnlySpan<Vector3> points)
	{
		if (points.IsEmpty)
			throw new ArgumentException("There is no box around no points.", nameof(points));
		var (min, max) = (points[0], points[0]);
		foreach (var point in points)
			(min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
		return new() { Min = min, Max = max };
	}

	/// <summary>Its middle.</summary>
	public Vector3 Center => (Min + Max) / 2;

	/// <summary>How far it goes from its middle each way.</summary>
	public Vector3 HalfSize => (Max - Min) / 2;

	/// <summary>Half of its surface: how likely a ray hits it, to compare two.</summary>
	public float VisibleArea
	{
		get
		{
			var size = Vector3.Max(Max - Min, Vector3.Zero);
			return size.X * (size.Y + size.Z) + size.Y * size.Z;
		}
	}

	/// <summary>The smallest sphere around it.</summary>
	public BoundingSphere BoundingSphere() => new(Center, Vector3.Distance(Min, Max) / 2);

	/// <summary>The point in it that is nearest to <paramref name="point"/>: that one itself when it is in it.</summary>
	public Vector3 ClosestPoint(Vector3 point) => Vector3.Min(Vector3.Max(point, Min), Max);

	/// <summary>Whether all of <paramref name="other"/> is in it.</summary>
	public bool Contains(Aabb3d other) => other.Min.X >= Min.X && other.Min.Y >= Min.Y && other.Min.Z >= Min.Z && Max.X >= other.Max.X && Max.Y >= other.Max.Y && Max.Z >= other.Max.Z;

	/// <summary>Whether the two have a point in common. To touch is enough.</summary>
	public bool Intersects(Aabb3d other) => other.Max.X >= Min.X && other.Max.Y >= Min.Y && other.Max.Z >= Min.Z && Max.X >= other.Min.X && Max.Y >= other.Min.Y && Max.Z >= other.Min.Z;

	/// <inheritdoc cref="Intersects(Aabb3d)"/>
	public bool Intersects(BoundingSphere sphere) => Vector3.DistanceSquared(sphere.Center, ClosestPoint(sphere.Center)) <= sphere.Radius * sphere.Radius;

	/// <summary>The smallest one around the two.</summary>
	public Aabb3d Merge(Aabb3d other) => new() { Min = Vector3.Min(Min, other.Min), Max = Vector3.Max(Max, other.Max) };

	/// <summary>Larger by <paramref name="amount"/> at each side.</summary>
	public Aabb3d Grow(Vector3 amount) => FromMinMax(Min - amount, Max + amount);

	/// <summary>Smaller by <paramref name="amount"/> at each side, which is at most half of it.</summary>
	public Aabb3d Shrink(Vector3 amount) => FromMinMax(Min + amount, Max - amount);

	/// <summary>With the same center, and its size times <paramref name="scale"/>.</summary>
	public Aabb3d ScaleAroundCenter(Vector3 scale) => new(Center, HalfSize * scale);

	/// <summary>Moved.</summary>
	public Aabb3d TranslatedBy(Vector3 translation) => new() { Min = Min + translation, Max = Max + translation };

	/// <summary>
	/// The one around this one when it is turned about the origin, so mostly larger: turn the points instead where that
	/// matters, and never one that was turned before.
	/// </summary>
	public Aabb3d RotatedBy(Quaternion rotation)
	{
		var half = Vector3.Abs(Vector3.Transform(Vector3.UnitX, rotation)) * HalfSize.X
			+ Vector3.Abs(Vector3.Transform(Vector3.UnitY, rotation)) * HalfSize.Y
			+ Vector3.Abs(Vector3.Transform(Vector3.UnitZ, rotation)) * HalfSize.Z;
		return new(Vector3.Transform(Center, rotation), half);
	}

	/// <summary>Turned about the origin as by <see cref="RotatedBy"/>, then moved.</summary>
	public Aabb3d TransformedBy(Vector3 translation, Quaternion rotation) => RotatedBy(rotation).TranslatedBy(translation);
}

/// <summary>A sphere around something (bevy_math's <c>BoundingSphere</c>). Nothing changes one: its methods return a new one.</summary>
public readonly record struct BoundingSphere
{
	/// <summary>Its middle.</summary>
	public Vector3 Center { get; init; }

	/// <summary>How far it goes from there.</summary>
	public float Radius { get; init; }

	/// <summary>From its middle and its radius, which is not negative.</summary>
	public BoundingSphere(Vector3 center, float radius)
	{
		Debug.Assert(radius >= 0);
		(Center, Radius) = (center, radius);
	}

	/// <summary>One with all points in it, around their average: not always the smallest.</summary>
	/// <exception cref="ArgumentException">There is none.</exception>
	public static BoundingSphere FromPointCloud(ReadOnlySpan<Vector3> points)
	{
		if (points.IsEmpty)
			throw new ArgumentException("There is no sphere around no points.", nameof(points));
		var center = Vector3.Zero;
		foreach (var point in points)
			center += point;
		center /= points.Length;
		var squared = 0f;
		foreach (var point in points)
			squared = MathF.Max(squared, Vector3.DistanceSquared(center, point));
		return new(center, MathF.Sqrt(squared));
	}

	/// <summary>Half of its surface, as <see cref="Aabb3d.VisibleArea"/>.</summary>
	public float VisibleArea => 2 * MathF.PI * Radius * Radius;

	/// <summary>The box around it.</summary>
	public Aabb3d Aabb3d() => new(Center, new Vector3(Radius));

	/// <summary>The point in it that is nearest to <paramref name="point"/>: that one itself when it is in it.</summary>
	public Vector3 ClosestPoint(Vector3 point)
	{
		var away = point - Center;
		var squared = away.LengthSquared();
		return squared <= Radius * Radius ? point : Center + away * (Radius / MathF.Sqrt(squared));
	}

	/// <summary>Whether all of <paramref name="other"/> is in it.</summary>
	public bool Contains(BoundingSphere other)
	{
		var room = Radius - other.Radius;
		return room >= 0 && Vector3.DistanceSquared(Center, other.Center) <= room * room;
	}

	/// <summary>Whether the two have a point in common. To touch is enough.</summary>
	public bool Intersects(BoundingSphere other)
	{
		var reach = Radius + other.Radius;
		return Vector3.DistanceSquared(Center, other.Center) <= reach * reach;
	}

	/// <inheritdoc cref="Intersects(BoundingSphere)"/>
	public bool Intersects(Aabb3d box) => box.Intersects(this);

	/// <summary>The smallest one around the two.</summary>
	public BoundingSphere Merge(BoundingSphere other)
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
	public BoundingSphere Grow(float amount) => new(Center, Radius + amount);

	/// <summary>Smaller by <paramref name="amount"/> all around, which is at most its radius.</summary>
	public BoundingSphere Shrink(float amount) => new(Center, Radius - amount);

	/// <summary>With the same center, and its radius times <paramref name="scale"/>.</summary>
	public BoundingSphere ScaleAroundCenter(float scale) => new(Center, Radius * scale);

	/// <summary>Moved.</summary>
	public BoundingSphere TranslatedBy(Vector3 translation) => this with { Center = Center + translation };

	/// <summary>Turned about the origin.</summary>
	public BoundingSphere RotatedBy(Quaternion rotation)
		=> this with { Center = Vector3.Transform(Center, rotation) };

	/// <summary>Turned about the origin, then moved.</summary>
	public BoundingSphere TransformedBy(Vector3 translation, Quaternion rotation) => RotatedBy(rotation).TranslatedBy(translation);
}
