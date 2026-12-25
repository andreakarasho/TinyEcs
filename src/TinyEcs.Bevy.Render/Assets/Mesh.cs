using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>The four joints that move a vertex, by their places in the list of joints of a skin.</summary>
/// <param name="A">The first one, which moves a vertex without weights alone.</param>
/// <param name="B">The second one.</param>
/// <param name="C">The third one.</param>
/// <param name="D">The fourth one.</param>
public readonly record struct VertexJoints(ushort A, ushort B, ushort C, ushort D);

/// <summary>A triangle mesh asset. Front faces are counter-clockwise with Y up; UV (0,0) is the top left.</summary>
public sealed partial class Mesh
{
	/// <summary>Vertex positions.</summary>
	public Vector3[] Positions = [];
	/// <summary>Vertex normals.</summary>
	public Vector3[]? Normals;
	/// <summary>Texture coordinates.</summary>
	public Vector2[]? Uvs;
	/// <summary>A second set, in which no two places of the surface have the same: for a <c>Lightmap</c> in 3D. Null for none, which saves 8 bytes for each vertex.</summary>
	public Vector2[]? Uvs1;
	/// <summary>
	/// Which way the texture lies on the surface, for a normal map: XYZ along +U, and W, 1 or -1, the sign of the
	/// bitangent: B = w * cross(N, T), up in the image (against V), as in Bevy and glTF.
	/// </summary>
	public Vector4[]? Tangents;
	/// <summary>Vertex colours, linear.</summary>
	public Vector4[]? Colors;
	/// <summary>The joints that bend the mesh, for an entity with a skin; without one it is drawn as it is. They need <see cref="JointWeights"/>.</summary>
	public VertexJoints[]? Joints;
	/// <summary>
	/// How much each of the <see cref="Joints"/> of a vertex moves it. They are made to add up to 1, and one that is below 0 or not finite counts as 0. When all are 0,
	/// the first joint alone moves the vertex.
	/// </summary>
	public Vector4[]? JointWeights;
	/// <summary>
	/// Expressions of a face and the like, each of which moves the vertices by as much as the weight of it says. In 2D, and for an entity without weights, the mesh is drawn as it is.
	/// </summary>
	public MorphTarget[]? MorphTargets;
	/// <summary>Three per triangle; null when the positions are already in triangle order.</summary>
	public uint[]? Indices;

	/// <summary>A rectangle centred on the origin.</summary>
	public static Mesh Rectangle(float w, float h)
	{
		var (x, y) = (w / 2, h / 2);
		return Flat(
			[new(x, y, 0), new(-x, y, 0), new(-x, -y, 0), new(x, -y, 0)],
			[new(1, 0), new(0, 0), new(0, 1), new(1, 1)],
			[0, 1, 2, 0, 2, 3]);
	}

	/// <summary>A circle centred on the origin, with <paramref name="resolution"/> vertices.</summary>
	public static Mesh Circle(float radius, int resolution = 32) => RegularPolygon(radius, resolution);

	/// <summary>A triangle; the corners may be given in either winding.</summary>
	public static Mesh Triangle(Vector2 a, Vector2 b, Vector2 c)
	{
		var (ab, ac) = (b - a, c - a);
		if (ab.X * ac.Y - ab.Y * ac.X < 0)
			(b, c) = (c, b);

		var min = Vector2.Min(a, Vector2.Min(b, c));
		var max = Vector2.Max(a, Vector2.Max(b, c));
		// A flat triangle has no height or width to divide by.
		var size = Vector2.Max(max - min, new(float.Epsilon));
		Vector2 Uv(Vector2 p) => new((p.X - min.X) / size.X, (max.Y - p.Y) / size.Y);

		return Flat([new(a, 0), new(b, 0), new(c, 0)], [Uv(a), Uv(b), Uv(c)], [0, 1, 2]);
	}

	/// <summary>A regular polygon centred on the origin, its first vertex at the top.</summary>
	public static Mesh RegularPolygon(float circumradius, int sides)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);

		var positions = new Vector3[sides];
		var uvs = new Vector2[sides];
		for (var i = 0; i < sides; i++)
		{
			var (sin, cos) = MathF.SinCos(MathF.PI / 2 + i * MathF.Tau / sides);
			positions[i] = new(cos * circumradius, sin * circumradius, 0);
			uvs[i] = new((1 + cos) / 2, (1 - sin) / 2);
		}

		var indices = new uint[(sides - 2) * 3];
		for (var i = 0; i < sides - 2; i++)
		{
			indices[i * 3 + 1] = (uint)i + 1;
			indices[i * 3 + 2] = (uint)i + 2;
		}

		return Flat(positions, uvs, indices);
	}

	/// <returns>What is wrong with the mesh; null when nothing is.</returns>
	internal string? Check()
	{
		var count = Positions?.Length ?? 0;
		if (Normals is { } normals && normals.Length != count)
			return $"The mesh has {count} positions but {normals.Length} normals.";
		if (Uvs is { } uvs && uvs.Length != count)
			return $"The mesh has {count} positions but {uvs.Length} UVs.";
		if (Uvs1 is { } second && second.Length != count)
			return $"The mesh has {count} positions but {second.Length} UVs in its second set.";
		if (Colors is { } colors && colors.Length != count)
			return $"The mesh has {count} positions but {colors.Length} colours.";
		if (Joints is { } joints && joints.Length != count)
			return $"The mesh has {count} positions but {joints.Length} joints.";
		if (JointWeights is { } weights && weights.Length != count)
			return $"The mesh has {count} positions but {weights.Length} joint weights.";
		if (Joints is null != JointWeights is null)
			return Joints is null ? "The mesh has joint weights but no joints." : "The mesh has joints but no joint weights.";
		return CheckTargets() ?? CheckTriangles();
	}

	/// <summary>The part of <see cref="Check"/> that concerns the morph targets.</summary>
	private string? CheckTargets()
	{
		var count = Positions?.Length ?? 0;
		for (var i = 0; i < MorphTargets?.Length; i++)
		{
			if (MorphTargets[i] is not { } target)
				return $"The mesh has no morph target {i}, counted from 0.";
			var (length, what) = target.Positions is { } positions && positions.Length != count ? (positions.Length, "positions")
				: target.Normals is { } normals && normals.Length != count ? (normals.Length, "normals")
				: target.Tangents is { } tangents && tangents.Length != count ? (tangents.Length, "tangents")
				: default;
			if (what is not null)
				return $"The mesh has {count} positions but its morph target {i}, counted from 0, has {length} {what}.";
		}
		return null;
	}

	/// <summary>The part of <see cref="Check"/> that concerns the positions and the indices alone.</summary>
	private string? CheckTriangles()
	{
		var count = Positions?.Length ?? 0;
		if (Indices is not { } indices)
			return count % 3 == 0 ? null : $"The mesh has {count} positions and no indices: not a multiple of 3.";
		if (indices.Length % 3 != 0)
			return $"The mesh has {indices.Length} indices: not a multiple of 3.";
		foreach (var index in indices)
		{
			if (index >= (uint)count)
				return $"The mesh has an index {index} but {count} positions.";
		}
		return null;
	}

	private static Mesh Flat(Vector3[] positions, Vector2[] uvs, uint[] indices)
	{
		var normals = new Vector3[positions.Length];
		Array.Fill(normals, Vector3.UnitZ);
		return new() { Positions = positions, Normals = normals, Uvs = uvs, Indices = indices };
	}
}
