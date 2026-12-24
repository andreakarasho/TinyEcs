using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>A vertex as the GPU gets it: 36 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshVertex
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(36, PerInstance: false,
		[new(VertexFormat.Float32x3, 0, 0), new(VertexFormat.Float32x2, 12, 1), new(VertexFormat.Float32x4, 20, 2)]);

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
	public static readonly VertexBuffer Buffer = new(28, PerInstance: false, [new(VertexFormat.Float32x3, 0, 7), new(VertexFormat.Float32x4, 12, 8)]);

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

/// <summary>What bends a vertex: 20 bytes, no padding.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshJoints
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(20, PerInstance: false,
		[new(VertexFormat.Uint16x4, 0, 11), new(VertexFormat.Unorm16x4, 8, 12), new(VertexFormat.Uint32, 16, 14)]);

	/// <summary>0 for one without weight.</summary>
	public VertexJoints Joints;
	/// <summary>Of 65535, which they add up to.</summary>
	public ushort WeightA, WeightB, WeightC, WeightD;
	/// <summary>
	/// Its number in the mesh, by which it finds its <see cref="MorphDifference"/>s. <c>@builtin(vertex_index)</c> counts from the beginning of the buffer, and a shader of a user may ask for that itself.
	/// </summary>
	public uint Vertex;

	/// <summary>
	/// What moves a vertex, on the CPU as on the GPU: a weight that is below 0 or not finite counts as 0, they are divided by their sum, and when all are 0 the first
	/// joint has all.
	/// </summary>
	internal static MeshJoints Of(VertexJoints joints, Vector4 weights)
	{
		// The sum of four floats fits into a double, however large or small they are.
		static double Clean(float weight) => float.IsFinite(weight) && weight > 0 ? weight : 0;
		var (a, b, c, d) = (Clean(weights.X), Clean(weights.Y), Clean(weights.Z), Clean(weights.W));
		var sum = a + b + c + d;
		if (sum == 0)
			(a, sum) = (1, 1);

		Span<int> parts = [Part(a), Part(b), Part(c), Part(d)];
		int Part(double weight) => (int)Math.Round(weight / sum * ushort.MaxValue);
		// What rounding leaves goes to the largest, where it matters least.
		var (largest, left) = (0, (int)ushort.MaxValue);
		for (var i = 0; i < parts.Length; i++)
		{
			left -= parts[i];
			if (parts[i] > parts[largest])
				largest = i;
		}
		parts[largest] += left;
		return new()
		{
			Joints = new(parts[0] > 0 ? joints.A : (ushort)0, parts[1] > 0 ? joints.B : (ushort)0, parts[2] > 0 ? joints.C : (ushort)0, parts[3] > 0 ? joints.D : (ushort)0),
			WeightA = (ushort)parts[0], WeightB = (ushort)parts[1], WeightC = (ushort)parts[2], WeightD = (ushort)parts[3],
		};
	}

	/// <summary>
	/// Replaces <paramref name="into"/> by those of a mesh that <see cref="MeshVertex.Pack"/> found nothing wrong with. The first joint alone moves one without joints, which has morph targets.
	/// </summary>
	internal static void Pack(Mesh source, List<MeshJoints> into)
	{
		CollectionsMarshal.SetCount(into, source.Positions.Length);
		var packed = CollectionsMarshal.AsSpan(into);
		for (var i = 0; i < packed.Length; i++)
			packed[i] = (source.Joints is { } joints ? Of(joints[i], source.JointWeights![i]) : Of(default, default)) with { Vertex = (uint)i };
	}
}
