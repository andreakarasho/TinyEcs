using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>A triangle mesh asset. Front faces are counter-clockwise with Y up; UV (0,0) is the top left.</summary>
public sealed partial class Mesh
{
	/// <summary>Vertex positions.</summary>
	public Vector3[] Positions = [];
	/// <summary>Vertex normals.</summary>
	public Vector3[]? Normals;
	/// <summary>Texture coordinates.</summary>
	public Vector2[]? Uvs;
	/// <summary>
	/// Which way the texture lies on the surface, for a normal map: XYZ along +U, and W, 1 or -1, the side of the
	/// bitangent, W * cross(normal, tangent).
	/// </summary>
	public Vector4[]? Tangents;
	/// <summary>Vertex colours, linear.</summary>
	public Vector4[]? Colors;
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

	private static Mesh Flat(Vector3[] positions, Vector2[] uvs, uint[] indices)
	{
		var normals = new Vector3[positions.Length];
		Array.Fill(normals, Vector3.UnitZ);
		return new() { Positions = positions, Normals = normals, Uvs = uvs, Indices = indices };
	}
}
