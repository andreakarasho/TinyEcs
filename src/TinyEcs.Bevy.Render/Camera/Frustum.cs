using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: the box an entity fills, in its own space, for 3D cameras as <see cref="Bounds2d"/> is for 2D ones. An
/// entity that has only one of the two is seen by cameras of that kind alone.
/// </summary>
public struct Aabb
{
	/// <summary>The middle.</summary>
	public Vector3 Center;
	/// <summary>From the middle to the sides.</summary>
	public Vector3 HalfExtents;

	/// <summary>Without an end on any side, for what is never to be culled.</summary>
	internal static readonly Aabb Everywhere = new() { HalfExtents = new(float.PositiveInfinity) };

	/// <summary>Whether it is that. It is seen wherever its entity is, also when that has a scale of 0 or is nowhere.</summary>
	internal readonly bool IsEverywhere => HalfExtents == new Vector3(float.PositiveInfinity);

	/// <summary>False when all of it is farther from a point than that. True also for some boxes that are turned and barely farther.</summary>
	/// <param name="world">The entity's <see cref="GlobalTransform"/>.</param>
	/// <param name="point">In the world.</param>
	/// <param name="range">The distance.</param>
	internal readonly bool IsWithin(in Matrix4x4 world, Vector3 point, float range)
	{
		if (IsEverywhere)
			return true;
		// Of the box around it that is not turned. An infinite side would be multiplied by 0.
		var half = Vector3.Min(HalfExtents, new(1e30f));
		half = Vector3.Abs(new Vector3(world.M11, world.M12, world.M13) * half.X) + Vector3.Abs(new Vector3(world.M21, world.M22, world.M23) * half.Y)
			+ Vector3.Abs(new Vector3(world.M31, world.M32, world.M33) * half.Z);
		var beyond = Vector3.Max(Vector3.Abs(Vector3.Transform(Center, world) - point) - half, Vector3.Zero);
		// What is not a number is outside.
		return beyond.LengthSquared() <= range * range;
	}
}

/// <summary>What a camera or a light sees: the space on the inner side of six planes.</summary>
internal struct Frustum
{
	[InlineArray(6)]
	private struct SixPlanes
	{
		private Vector4 _first;
	}

	// A point p is on the inner side when dot(p, XYZ) + W >= 0. Not of length 1: only the sign counts.
	private SixPlanes _planes;

	/// <summary>Left, right, bottom, top, near and far.</summary>
	[UnscopedRef]
	internal readonly ReadOnlySpan<Vector4> Planes => _planes;

	/// <param name="clipFromWorld">For row vectors, depth 1 at the near plane.</param>
	/// <param name="worldFromView">Where the camera is.</param>
	/// <param name="far">Distance of the far plane, which a perspective does not have in its matrix. It may be infinite.</param>
	/// <param name="hasNear">Whether what is in front of the near plane is outside.</param>
	public static Frustum From(in Matrix4x4 clipFromWorld, in Matrix4x4 worldFromView, float far, bool hasNear = true)
	{
		var columns = Matrix4x4.Transpose(clipFromWorld);
		Vector4 x = Row(columns, 0), y = Row(columns, 1), z = Row(columns, 2), w = Row(columns, 3);

		// By its axes along the plane: they lie in it also when the camera is stretched or mirrored.
		var normal = Vector3.Cross(Row(worldFromView, 0).AsVector3(), Row(worldFromView, 1).AsVector3());
		var depth = Vector3.Dot(normal, Row(worldFromView, 2).AsVector3());
		if (depth < 0)
			(normal, depth) = (-normal, -depth);

		Frustum frustum = default;
		frustum._planes[0] = w + x;
		frustum._planes[1] = w - x;
		frustum._planes[2] = w + y;
		frustum._planes[3] = w - y;
		frustum._planes[4] = hasNear ? w - z : Vector4.UnitW;
		// Not infinite: Intersects multiplies it by 0.
		frustum._planes[5] = new(normal, MathF.Min(far * depth - Vector3.Dot(normal, worldFromView.Translation), float.MaxValue));
		return frustum;

		static Vector4 Row(in Matrix4x4 m, int row) => new(m[row, 0], m[row, 1], m[row, 2], m[row, 3]);
	}

	/// <summary>False when the box is outside. True also for some that are outside, but near an edge.</summary>
	/// <param name="box">In the space of its entity.</param>
	/// <param name="world">The entity's <see cref="GlobalTransform"/>.</param>
	public readonly bool Intersects(in Aabb box, in Matrix4x4 world)
	{
		if (box.IsEverywhere)
			return true;
		var center = new Vector4(Vector3.Transform(box.Center, world), 1);
		// An infinite side would be multiplied by 0.
		var half = Vector3.Min(box.HalfExtents, new(1e30f));
		var x = new Vector4(world.M11, world.M12, world.M13, 0) * half.X;
		var y = new Vector4(world.M21, world.M22, world.M23, 0) * half.Y;
		var z = new Vector4(world.M31, world.M32, world.M33, 0) * half.Z;
		foreach (ref readonly var plane in Planes)
		{
			var reach = MathF.Abs(Vector4.Dot(plane, x)) + MathF.Abs(Vector4.Dot(plane, y)) + MathF.Abs(Vector4.Dot(plane, z));
			// Not `<`: what is not a number is outside.
			if (!(Vector4.Dot(plane, center) >= -reach))
				return false;
		}
		return true;
	}

	/// <summary>The same for a ball in the world.</summary>
	public readonly bool Intersects(Vector3 center, float radius)
	{
		radius = MathF.Min(radius, 1e30f);
		foreach (ref readonly var plane in Planes)
		{
			if (!(Vector4.Dot(plane, new(center, 1)) >= -radius * plane.AsVector3().Length()))
				return false;
		}
		return true;
	}
}
