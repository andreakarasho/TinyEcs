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
