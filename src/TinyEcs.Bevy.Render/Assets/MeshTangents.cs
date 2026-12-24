using System.Numerics;

namespace TinyEcs.Bevy.Render;

public sealed partial class Mesh
{
	/// <summary>
	/// Sets <see cref="Normals"/> from the triangles. With <see cref="Indices"/> they are smooth: a vertex gets the mean
	/// of its triangles, weighted by area. Without, every triangle is flat. A vertex whose triangles have no area gets zero.
	/// </summary>
	/// <exception cref="InvalidOperationException">There are no positions, or the indices do not fit them.</exception>
	public void ComputeNormals()
	{
		if (Positions is null)
			throw new InvalidOperationException("The mesh has no positions.");
		if (CheckTriangles() is { } error)
			throw new InvalidOperationException(error);

		var normals = new Vector3[Positions.Length];
		ComputeNormals(normals);
		Normals = normals;
	}

	/// <summary>
	/// Sets the <see cref="MorphTarget.Normals"/> of each of the <see cref="MorphTargets"/> that has none: the normals that <see cref="ComputeNormals()"/> finds for the mesh when
	/// the target is shown with the weight 1, less those that it finds for the mesh at rest. The <see cref="Normals"/> of the mesh are neither read nor set.
	/// </summary>
	/// <exception cref="InvalidOperationException">There are no positions, or the indices or the targets do not fit them.</exception>
	public void ComputeMorphNormals()
	{
		if (Positions is null)
			throw new InvalidOperationException("The mesh has no positions.");
		if ((CheckTriangles() ?? CheckTargets()) is { } error)
			throw new InvalidOperationException(error);

		var resting = new Vector3[Positions.Length];
		ComputeNormals(resting);
		var moved = new Mesh { Positions = new Vector3[Positions.Length], Indices = Indices };
		foreach (var target in MorphTargets ?? [])
		{
			if (target.Normals is not null)
				continue;
			for (var i = 0; i < resting.Length; i++)
				moved.Positions[i] = Positions[i] + MorphDifference.Finite(target.Positions is { } positions ? positions[i] : default);
			var normals = new Vector3[resting.Length];
			moved.ComputeNormals(normals);
			for (var i = 0; i < normals.Length; i++)
				normals[i] -= resting[i];
			target.Normals = normals;
		}
	}

	/// <summary>Writes what <see cref="ComputeNormals()"/> would set, for a mesh without mistakes.</summary>
	internal void ComputeNormals(Span<Vector3> normals)
	{
		normals.Clear();
		for (var i = 0; i < CornerCount; i += 3)
		{
			var (a, b, c) = (Corner(i), Corner(i + 1), Corner(i + 2));
			// Its length is twice the area.
			var normal = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
			normals[a] += normal;
			normals[b] += normal;
			normals[c] += normal;
		}
		for (var i = 0; i < normals.Length; i++)
			normals[i] = NormalizeOrZero(normals[i]);
	}

	/// <summary>
	/// Sets <see cref="Tangents"/>, which a normal map needs, from the directions of <see cref="Uvs"/>. A vertex gets the
	/// mean of its triangles, weighted by angle; where a texture meets its mirror image, the direction across V;
	/// where the UVs give no direction, any that is perpendicular to the normal.
	/// </summary>
	/// <exception cref="InvalidOperationException">
	/// There are no positions, no normals or no UVs, or the parts of the mesh do not fit together.
	/// </exception>
	public void GenerateTangents()
	{
		if (Normals is not { } normals || Uvs is not { } uvs)
			throw new InvalidOperationException("Tangents need normals and UVs.");
		if (Positions is null)
			throw new InvalidOperationException("The mesh has no positions.");
		if (Check() is { } error)
			throw new InvalidOperationException(error);

		var alongU = new Vector3[Positions.Length];
		var alongV = new Vector3[Positions.Length];
		// Whether triangles at the vertex have U where cross(normal, V) points, and whether some have it the other way.
		var upright = new bool[Positions.Length];
		var mirrored = new bool[Positions.Length];
		for (var i = 0; i < CornerCount; i += 3)
		{
			var (a, b, c) = (Corner(i), Corner(i + 1), Corner(i + 2));
			var (ab, ac) = (Positions[b] - Positions[a], Positions[c] - Positions[a]);
			var (uvAb, uvAc) = (uvs[b] - uvs[a], uvs[c] - uvs[a]);
			var area = uvAb.X * uvAc.Y - uvAc.X * uvAb.Y;
			var side = area > 0 ? 1 : area < 0 ? -1 : 0;
			var u = NormalizeOrZero(ab * uvAc.Y - ac * uvAb.Y) * side;
			var v = NormalizeOrZero(ac * uvAb.X - ab * uvAc.X) * side;
			Add(a, b, c);
			Add(b, c, a);
			Add(c, a, b);

			void Add(int at, int next, int last)
			{
				var cos = Vector3.Dot(NormalizeOrZero(Positions[next] - Positions[at]), NormalizeOrZero(Positions[last] - Positions[at]));
				var angle = MathF.Acos(Math.Clamp(cos, -1, 1));
				alongU[at] += u * angle;
				alongV[at] += v * angle;
				var handedness = Vector3.Dot(Vector3.Cross(normals[at], v), u);
				upright[at] |= handedness > 0;
				mirrored[at] |= handedness < 0;
			}
		}

		var tangents = new Vector4[Positions.Length];
		for (var i = 0; i < tangents.Length; i++)
		{
			var normal = NormalizeOrZero(normals[i]);
			var direction = alongU[i] - normal * Vector3.Dot(alongU[i], normal);
			var acrossV = Vector3.Cross(normal, alongV[i]);
			// Where a texture meets its mirror image U cancels out, and what is left of it may point along V.
			if (upright[i] && mirrored[i] && direction.Length() < acrossV.Length() / 2)
				direction = acrossV;
			var tangent = Across(direction, normal);
			if (tangent == Vector3.Zero)
				tangent = Across(acrossV, normal);
			if (tangent == Vector3.Zero)
				tangent = Across(MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, normal);
			// Normal maps have +Y up, V points down.
			tangents[i] = new(tangent, Vector3.Dot(Vector3.Cross(normal, tangent), alongV[i]) > 0 ? -1 : 1);
		}
		Tangents = tangents;
	}

	/// <summary>Three for each triangle.</summary>
	private int CornerCount => Indices?.Length ?? Positions.Length;

	private int Corner(int i) => Indices is { } indices ? (int)indices[i] : i;

	/// <summary>The part of <paramref name="direction"/> perpendicular to a normal, of length 1; zero when next to nothing is left.</summary>
	private static Vector3 Across(Vector3 direction, Vector3 normal)
	{
		var across = direction - normal * Vector3.Dot(direction, normal);
		// Below this, rounding decides the direction.
		return across.Length() > 1e-4f ? Vector3.Normalize(across) : Vector3.Zero;
	}

	private static Vector3 NormalizeOrZero(Vector3 v)
	{
		var length = v.Length();
		return length > 0 ? v / length : Vector3.Zero;
	}
}
