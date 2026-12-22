using System.Numerics;

namespace TinyEcs.Bevy.Render;

public sealed partial class Mesh
{
	/// <summary>
	/// Sets <see cref="Normals"/> from the triangles. With <see cref="Indices"/> they are smooth: a vertex gets the mean
	/// of its triangles, weighted by area. Without, every triangle is flat. A vertex whose triangles have no area gets zero.
	/// </summary>
	/// <exception cref="InvalidOperationException">The indices do not fit the positions.</exception>
	public void ComputeNormals()
	{
		var corners = CountCorners();
		var normals = new Vector3[Positions.Length];
		for (var i = 0; i < corners; i += 3)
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
		Normals = normals;
	}

	/// <summary>
	/// Sets <see cref="Tangents"/>, which a normal map needs, from the directions of <see cref="Uvs"/>. A vertex gets the
	/// mean of its triangles, weighted by angle; where the UVs give no direction, any that is perpendicular to the normal.
	/// </summary>
	/// <exception cref="InvalidOperationException">
	/// There are no normals or no UVs, or they or the indices do not fit the positions.
	/// </exception>
	public void GenerateTangents()
	{
		var corners = CountCorners();
		if (Normals is not { } normals || normals.Length != Positions.Length)
			throw new InvalidOperationException($"Tangents need a normal for each position: {Positions.Length} positions, {Normals?.Length ?? 0} normals.");
		if (Uvs is not { } uvs || uvs.Length != Positions.Length)
			throw new InvalidOperationException($"Tangents need a UV for each position: {Positions.Length} positions, {Uvs?.Length ?? 0} UVs.");

		var alongU = new Vector3[Positions.Length];
		var alongV = new Vector3[Positions.Length];
		for (var i = 0; i < corners; i += 3)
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
			}
		}

		var tangents = new Vector4[Positions.Length];
		for (var i = 0; i < tangents.Length; i++)
		{
			var normal = NormalizeOrZero(normals[i]);
			var tangent = Across(alongU[i], normal);
			if (tangent == Vector3.Zero)
				tangent = Across(MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, normal);
			tangents[i] = new(tangent, Vector3.Dot(Vector3.Cross(normal, tangent), alongV[i]) < 0 ? -1 : 1);
		}
		Tangents = tangents;
	}

	private int Corner(int i) => Indices is { } indices ? (int)indices[i] : i;

	/// <returns>Three for each triangle.</returns>
	private int CountCorners()
	{
		var corners = Indices?.Length ?? Positions.Length;
		if (corners % 3 != 0)
			throw new InvalidOperationException($"The mesh has {corners} {(Indices is null ? "positions and no indices" : "indices")}: not a multiple of 3.");
		foreach (var index in Indices ?? [])
		{
			if (index >= (uint)Positions.Length)
				throw new InvalidOperationException($"The mesh has an index {index} but {Positions.Length} positions.");
		}
		return corners;
	}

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
