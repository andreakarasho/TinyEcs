using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Where a ray meets a triangle of a mesh.</summary>
internal struct TriangleHit
{
	/// <summary>In lengths of the ray's direction.</summary>
	public float Distance;
	/// <summary>Counted from 0, in the order of the mesh.</summary>
	public int Triangle;
	/// <summary>How much of the point is of each corner.</summary>
	public Vector3 Barycentric;
}

/// <summary>The triangles of a mesh as rays need them.</summary>
internal sealed class RayMesh
{
	// Triangles of one box. Files have neighbours mostly one after the other, so no order of its own is needed.
	private const int Run = 128;

	private readonly Vector3[] _positions;
	private readonly uint[]? _indices;
	private (Vector3 Min, Vector3 Max)[]? _boxes;
	private MeshJoints[]? _joints;
	private int _jointCount;

	/// <param name="mesh">One that <see cref="Mesh.Check"/> found nothing wrong with.</param>
	public RayMesh(Mesh mesh) => (Mesh, _positions, _indices) = (mesh, mesh.Positions, mesh.Indices);

	/// <summary>The mesh.</summary>
	public Mesh Mesh { get; }

	/// <summary>The positions, as they were when it was made.</summary>
	public ReadOnlySpan<Vector3> Positions => _positions;

	/// <summary>What moves each vertex. The first joint alone when the mesh has none.</summary>
	public ReadOnlySpan<MeshJoints> Joints
	{
		get
		{
			if (_joints is null)
			{
				List<MeshJoints> packed = [];
				MeshJoints.Pack(Mesh, packed);
				_joints = [.. packed];
			}
			return _joints;
		}
	}

	/// <summary>How many joints the mesh needs: up to the last one that moves a vertex.</summary>
	public int JointCount
	{
		get
		{
			if (_jointCount == 0)
			{
				foreach (var by in Joints)
					_jointCount = Math.Max(_jointCount, 1 + Math.Max(Math.Max(by.Joints.A, by.Joints.B), Math.Max(by.Joints.C, by.Joints.D)));
			}
			return _jointCount;
		}
	}

	private int Triangles => (_indices?.Length ?? _positions.Length) / 3;

	/// <summary>The corners of a triangle, by their numbers in the mesh.</summary>
	public (int A, int B, int C) CornersOf(int triangle)
	{
		var first = triangle * 3;
		return _indices is { } indices ? ((int)indices[first], (int)indices[first + 1], (int)indices[first + 2]) : (first, first + 1, first + 2);
	}

	/// <summary>The nearest triangle that a ray in the space of the mesh meets.</summary>
	/// <param name="origin">Where the ray starts.</param>
	/// <param name="direction">Of any length.</param>
	/// <param name="cull">The side that lets it through.</param>
	/// <param name="end">What is farther is not hit.</param>
	/// <param name="hit">The answer.</param>
	public bool TryHit(Vector3 origin, Vector3 direction, CullMode cull, float end, out TriangleHit hit)
	{
		hit = new() { Triangle = -1, Distance = end };
		_boxes ??= Boxes();
		var inverse = Vector3.One / direction;
		for (var i = 0; i < _boxes.Length; i++)
		{
			if (RayMath.Meets(_boxes[i].Min, _boxes[i].Max, origin, inverse, hit.Distance, out _))
				Test(_positions, i * Run, Math.Min((i + 1) * Run, Triangles), origin, direction, cull, ref hit);
		}
		return hit.Triangle >= 0;
	}

	/// <summary>The same with other positions in place of those of the mesh, as many.</summary>
	public bool TryHit(ReadOnlySpan<Vector3> positions, Vector3 origin, Vector3 direction, CullMode cull, float end, out TriangleHit hit)
	{
		hit = new() { Triangle = -1, Distance = end };
		Test(positions, 0, Triangles, origin, direction, cull, ref hit);
		return hit.Triangle >= 0;
	}

	private (Vector3 Min, Vector3 Max)[] Boxes()
	{
		var boxes = new (Vector3 Min, Vector3 Max)[(Triangles + Run - 1) / Run];
		for (var i = 0; i < boxes.Length; i++)
		{
			Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
			for (var triangle = i * Run; triangle < Math.Min((i + 1) * Run, Triangles); triangle++)
			{
				var (a, b, c) = CornersOf(triangle);
				Add(_positions[a]);
				Add(_positions[b]);
				Add(_positions[c]);
			}
			boxes[i] = (min, max);

			void Add(Vector3 position)
			{
				if (float.IsFinite(position.X + position.Y + position.Z))
					(min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
			}
		}
		return boxes;
	}

	// The watertight test of Woop, Benthin and Wald: seen along the ray, two triangles get the same number for a common edge, but for its sign, so no ray falls between them.
	private void Test(ReadOnlySpan<Vector3> positions, int first, int end, Vector3 origin, Vector3 direction, CullMode cull, ref TriangleHit hit)
	{
		// Two axes across the ray, which leave out the one that it goes along most. The ray goes to where right x up points, so that a front is clockwise.
		var size = Vector3.Abs(direction);
		var along = size.X > size.Y && size.X > size.Z ? Vector3.UnitX : size.Y > size.Z ? Vector3.UnitY : Vector3.UnitZ;
		var depth = along / Vector3.Dot(direction, along);
		var right = new Vector3(along.Z, along.X, along.Y);
		var up = new Vector3(along.Y, along.Z, along.X);
		if (Vector3.Dot(direction, along) < 0)
			(right, up) = (up, right);
		right -= depth * Vector3.Dot(direction, right);
		up -= depth * Vector3.Dot(direction, up);

		for (var i = first; i < end; i++)
		{
			var (ia, ib, ic) = CornersOf(i);
			// Somebody may have written into the indices since they were checked.
			if ((uint)ia >= (uint)positions.Length || (uint)ib >= (uint)positions.Length || (uint)ic >= (uint)positions.Length)
				continue;
			var (a, b, c) = (positions[ia] - origin, positions[ib] - origin, positions[ic] - origin);
			var (ax, ay) = (Vector3.Dot(a, right), Vector3.Dot(a, up));
			var (bx, by) = (Vector3.Dot(b, right), Vector3.Dot(b, up));
			var (cx, cy) = (Vector3.Dot(c, right), Vector3.Dot(c, up));
			// No fused multiplications: they round one of the two products, and not the same one from the other side of an edge.
			var (ofA, ofB, ofC) = (cx * by - cy * bx, ax * cy - ay * cx, bx * ay - by * ax);
			// All above 0 at the front, all below at the back. What is not a number is neither.
			var isFront = cull != CullMode.Front && ofA >= 0 && ofB >= 0 && ofC >= 0;
			if (!isFront && (cull == CullMode.Back || !(ofA <= 0 && ofB <= 0 && ofC <= 0)))
				continue;
			var shares = new Vector3(ofA, ofB, ofC) / (ofA + ofB + ofC);
			var distance = Vector3.Dot(a, depth) * shares.X + Vector3.Dot(b, depth) * shares.Y + Vector3.Dot(c, depth) * shares.Z;
			if (distance >= 0 && (distance < hit.Distance || (distance == hit.Distance && hit.Triangle < 0)))
				hit = new() { Distance = distance, Triangle = i, Barycentric = shares };
		}
	}
}

/// <summary>The <see cref="RayMesh"/> of each mesh that a ray was cast at, made again when the mesh changes.</summary>
internal sealed class RayMeshes
{
	// By the index of the mesh, with the version they are of.
	private readonly List<(Handle<Mesh> Handle, ulong Version, RayMesh? Mesh)> _made = [];
	private int _next;

	/// <summary>Null when the mesh is not there, or has a mistake, for which it is not drawn either.</summary>
	public RayMesh? Of(Handle<Mesh> handle, Assets<Mesh> meshes)
	{
		if (!meshes.TryGet(handle, out var mesh))
			return null;
		var index = (int)handle.Index;
		while (_made.Count <= index)
			_made.Add(default);
		var version = meshes.Version(handle);
		if (_made[index].Version != version)
			_made[index] = (handle, version, mesh.Positions is { Length: > 0 } && mesh.Check() is null ? new(mesh) : null);
		return _made[index].Mesh;
	}

	/// <summary>Lets go of a mesh that was removed: it looks at one with each call.</summary>
	public void Trim(Assets<Mesh> meshes)
	{
		if (_made.Count == 0)
			return;
		_next = (_next + 1) % _made.Count;
		if (_made[_next].Mesh is not null && !meshes.TryGet(_made[_next].Handle, out _))
			_made[_next] = default;
	}
}

internal static class RayMath
{
	/// <summary>Whether a ray meets a box before its end. What is not a number counts as met.</summary>
	/// <param name="min">The lowest corner of the box.</param>
	/// <param name="max">The highest one.</param>
	/// <param name="origin">Where the ray starts.</param>
	/// <param name="inverse">1 divided by its direction.</param>
	/// <param name="end">In lengths of the direction, as <paramref name="near"/>.</param>
	/// <param name="near">Where the ray comes in; 0 when it starts inside.</param>
	public static bool Meets(Vector3 min, Vector3 max, Vector3 origin, Vector3 inverse, float end, out float near)
	{
		(min, max) = (min - origin, max - origin);
		// A little larger than it is, for what rounding takes away at an edge.
		var more = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max)) * 1e-6f;
		var (a, b) = ((min - more) * inverse, (max + more) * inverse);
		var (into, outOf) = (Vector3.Min(a, b), Vector3.Max(a, b));
		near = MathF.Max(MathF.Max(into.X, into.Y), MathF.Max(into.Z, 0));
		var far = MathF.Min(MathF.Min(outOf.X, outOf.Y), outOf.Z);
		if (near > far || near > end)
			return false;
		if (float.IsNaN(near))
			near = 0;
		return true;
	}

	/// <summary>The same for the box of an entity, by the box around it in the world.</summary>
	/// <param name="box">In the space of the entity.</param>
	/// <param name="world">The entity's <see cref="GlobalTransform"/>.</param>
	/// <param name="origin">Where the ray starts.</param>
	/// <param name="inverse">1 divided by its direction.</param>
	/// <param name="end">In lengths of the direction, as <paramref name="near"/>.</param>
	/// <param name="near">Where the ray comes in; 0 when it starts inside.</param>
	public static bool Meets(in Aabb box, in Matrix4x4 world, Vector3 origin, Vector3 inverse, float end, out float near)
	{
		near = 0;
		if (box.IsEverywhere)
			return true;
		var center = Vector3.Transform(box.Center, world);
		// An infinite side would be multiplied by 0.
		var extents = Vector3.Min(box.HalfExtents, new(1e30f));
		var half = Vector3.Abs(new Vector3(world.M11, world.M12, world.M13) * extents.X) + Vector3.Abs(new Vector3(world.M21, world.M22, world.M23) * extents.Y)
			+ Vector3.Abs(new Vector3(world.M31, world.M32, world.M33) * extents.Z);
		return Meets(center - half, center + half, origin, inverse, end, out near);
	}

	/// <summary>Casts a ray at a mesh that nothing bends.</summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="world">Where it is.</param>
	/// <param name="ray">In the world.</param>
	/// <param name="cull">The side that lets it through.</param>
	/// <param name="end">What is farther is not hit.</param>
	/// <param name="moved">Room for positions.</param>
	/// <param name="hit">The answer.</param>
	public static bool TryHit(RayMesh mesh, in Matrix4x4 world, in Ray3d ray, CullMode cull, float end, List<Vector3> moved, out RayMeshHit hit)
	{
		hit = default;
		var at = new MeshInstance(world);
		if (at.TryInvertAxes(out var fromWorld))
		{
			// From the mesh, not from the middle of the world, which may be far from both. The direction gets another length, so that distances stay.
			if (!mesh.TryHit(Vector3.Transform(ray.Origin - at.Origin, fromWorld), Vector3.TransformNormal(ray.Direction, fromWorld), cull, end, out var inside))
				return false;
			hit = Answer(mesh, ray, inside, at, FaceOf(mesh.Positions, mesh.CornersOf(inside.Triangle)));
			return true;
		}

		// It has no space of its own to cast in: a flat one, but also one that is far too small.
		at.Origin -= ray.Origin;
		CollectionsMarshal.SetCount(moved, mesh.Positions.Length);
		var positions = CollectionsMarshal.AsSpan(moved);
		for (var i = 0; i < positions.Length; i++)
			positions[i] = at.Transform(mesh.Positions[i]);
		if (!mesh.TryHit(positions, Vector3.Zero, ray.Direction, at.IsMirrored ? Other(cull) : cull, end, out var flat))
			return false;
		hit = Answer(mesh, ray, flat, at, default);
		if (hit.Normal == default)
			hit.Normal = OrZero(FaceOf(positions, mesh.CornersOf(flat.Triangle))) * (at.IsMirrored ? -1 : 1);
		return true;
	}

	/// <summary>The side that is meant in the world, for a mesh that is mirrored there.</summary>
	public static CullMode Other(CullMode cull) => cull switch { CullMode.Back => CullMode.Front, CullMode.Front => CullMode.Back, _ => cull };

	/// <summary>To the front of a triangle, by its corners. Not of length 1.</summary>
	public static Vector3 FaceOf(ReadOnlySpan<Vector3> positions, (int A, int B, int C) corners)
		=> Vector3.Cross(positions[corners.B] - positions[corners.A], positions[corners.C] - positions[corners.A]);

	/// <summary>A normal in the world, as the shaders of 3D compute it: also of a flat matrix, which has no inverse.</summary>
	public static Vector3 NormalIn(in MeshInstance at, Vector3 normal)
		=> (Vector3.Cross(at.YAxis, at.ZAxis) * normal.X + Vector3.Cross(at.ZAxis, at.XAxis) * normal.Y + Vector3.Cross(at.XAxis, at.YAxis) * normal.Z) * (at.IsMirrored ? -1 : 1);

	/// <summary>Of length 1; zero when it has no direction.</summary>
	public static Vector3 OrZero(Vector3 value)
	{
		// Of large or small axes the square of the length is no number that a float holds.
		value /= MathF.Max(MathF.Abs(value.X), MathF.Max(MathF.Abs(value.Y), MathF.Abs(value.Z)));
		value = Vector3.Normalize(value);
		return float.IsFinite(value.X + value.Y + value.Z) ? value : default;
	}

	/// <summary>The value of a vertex at a hit; zero when the mesh has none.</summary>
	public static Vector3 Mix(ReadOnlySpan<Vector3> values, (int A, int B, int C) corners, Vector3 shares)
		=> Math.Max(corners.A, Math.Max(corners.B, corners.C)) < values.Length ? values[corners.A] * shares.X + values[corners.B] * shares.Y + values[corners.C] * shares.Z : default;

	/// <summary>All but the normal.</summary>
	public static RayMeshHit Answer(RayMesh mesh, in Ray3d ray, in TriangleHit hit)
	{
		var (a, b, c) = mesh.CornersOf(hit.Triangle);
		var uvs = mesh.Mesh.Uvs;
		return new()
		{
			Point = ray.At(hit.Distance),
			Distance = hit.Distance,
			BarycentricCoords = hit.Barycentric,
			TriangleIndex = hit.Triangle,
			Uv = uvs is not null && Math.Max(a, Math.Max(b, c)) < uvs.Length ? uvs[a] * hit.Barycentric.X + uvs[b] * hit.Barycentric.Y + uvs[c] * hit.Barycentric.Z : null,
		};
	}

	private static RayMeshHit Answer(RayMesh mesh, in Ray3d ray, in TriangleHit hit, in MeshInstance at, Vector3 face)
	{
		var answer = Answer(mesh, ray, hit);
		answer.Normal = OrZero(NormalIn(at, Mix(mesh.Mesh.Normals, mesh.CornersOf(hit.Triangle), hit.Barycentric)));
		if (answer.Normal == default)
			answer.Normal = OrZero(NormalIn(at, face));
		return answer;
	}
}

/// <summary>Where a ray meets a mesh.</summary>
public struct RayMeshHit
{
	/// <summary>In the world.</summary>
	public Vector3 Point;
	/// <summary>
	/// In the world, of length 1: that of the mesh there, or of the triangle when the mesh has no <see cref="Mesh.Normals"/>. It points to the front, so away from the ray where that
	/// meets the back of a triangle.
	/// </summary>
	public Vector3 Normal;
	/// <summary>How much of the point is of each corner of the triangle; they add up to 1.</summary>
	public Vector3 BarycentricCoords;
	/// <summary>From the origin of the ray.</summary>
	public float Distance;
	/// <summary>The texture coordinates there; null when the mesh has none.</summary>
	public Vector2? Uv;
	/// <summary>Which triangle of the mesh, counted from 0.</summary>
	public int TriangleIndex;
}
