using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>A vertex as the GPU gets it: 36 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshVertex
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(36, WGPUVertexStepMode.Vertex,
		[new(WGPUVertexFormat.Float32x3, 0, 0), new(WGPUVertexFormat.Float32x2, 12, 1), new(WGPUVertexFormat.Float32x4, 20, 2)]);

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
		if (mesh.Check() is { } error)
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
}

/// <summary>What 3D needs of a vertex besides: 28 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshSurface
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(28, WGPUVertexStepMode.Vertex, [new(WGPUVertexFormat.Float32x3, 0, 7), new(WGPUVertexFormat.Float32x4, 12, 8)]);

	public Vector3 Normal;
	/// <summary>Zero for a mesh without.</summary>
	public Vector4 Tangent;

	/// <summary>
	/// Replaces <paramref name="surfaces"/> by those of a mesh that <see cref="MeshVertex.Pack"/> found nothing wrong with. A mesh
	/// without normals gets those that <see cref="Mesh.ComputeNormals()"/> would give, and is not changed.
	/// </summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="surfaces">Gets them.</param>
	/// <param name="computed">Room for the normals.</param>
	/// <returns>What is wrong with the mesh; null when nothing is.</returns>
	internal static string? Pack(Mesh mesh, List<MeshSurface> surfaces, List<Vector3> computed)
	{
		surfaces.Clear();
		var count = mesh.Positions?.Length ?? 0;
		if (mesh.Tangents is { } tangents && tangents.Length != count)
			return $"The mesh has {count} positions but {tangents.Length} tangents.";
		if (count == 0)
			return null;

		ReadOnlySpan<Vector3> normals = mesh.Normals;
		if (mesh.Normals is null)
		{
			CollectionsMarshal.SetCount(computed, count);
			mesh.ComputeNormals(CollectionsMarshal.AsSpan(computed));
			normals = CollectionsMarshal.AsSpan(computed);
		}

		CollectionsMarshal.SetCount(surfaces, count);
		var packed = CollectionsMarshal.AsSpan(surfaces);
		for (var i = 0; i < packed.Length; i++)
			packed[i] = new() { Normal = normals[i], Tangent = mesh.Tangents is { } all ? all[i] : Vector4.Zero };
		return null;
	}
}
