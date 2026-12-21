using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>A vertex as the GPU gets it: 36 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshVertex
{
	public Vector3 Position;
	public Vector2 Uv;
	/// <summary>Linear.</summary>
	public Vector4 Color;

	/// <summary>
	/// Replaces <paramref name="vertices"/> by those of a mesh, and checks its <see cref="Mesh.Indices"/>, which
	/// can go to the GPU as they are.
	/// </summary>
	/// <returns>What is wrong with the mesh, <paramref name="vertices"/> then being empty; null when nothing is.</returns>
	internal static string? Pack(Mesh mesh, List<MeshVertex> vertices)
	{
		vertices.Clear();
		var positions = mesh.Positions ?? [];
		if (Check(mesh, positions.Length) is { } error)
			return error;

		CollectionsMarshal.SetCount(vertices, positions.Length);
		var packed = CollectionsMarshal.AsSpan(vertices);
		for (var i = 0; i < packed.Length; i++)
		{
			packed[i] = new()
			{
				Position = positions[i],
				Uv = mesh.Uvs is { } uvs ? uvs[i] : Vector2.Zero,
				Color = mesh.Colors is { } colors ? colors[i] : Vector4.One,
			};
		}
		return null;
	}

	private static string? Check(Mesh mesh, int count)
	{
		if (mesh.Normals is { } normals && normals.Length != count)
			return $"The mesh has {count} positions but {normals.Length} normals.";
		if (mesh.Uvs is { } uvs && uvs.Length != count)
			return $"The mesh has {count} positions but {uvs.Length} UVs.";
		if (mesh.Colors is { } colors && colors.Length != count)
			return $"The mesh has {count} positions but {colors.Length} colours.";

		if (mesh.Indices is not { } indices)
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
}
