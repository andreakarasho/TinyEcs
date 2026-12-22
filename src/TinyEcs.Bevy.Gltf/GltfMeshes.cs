using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The meshes of a file, one for each primitive; primitives with the same data share one.</summary>
internal sealed class GltfMeshes
{
	// MeshVertex and MeshSurface.
	private const int VertexBytes = 36 + 28;

	private readonly GltfFile _file;
	private readonly List<Mesh> _made = [];
	/// <summary>For each mesh of the file, the place in <see cref="_made"/> of each primitive.</summary>
	private readonly List<int[]> _primitives = [];
	/// <summary>For <see cref="KeepUsed"/>: all 0 between two calls.</summary>
	private uint[] _places = [];

	/// <summary>Whether a primitive has no material.</summary>
	public bool NeedDefaultMaterial { get; }

	/// <param name="file">The file.</param>
	/// <param name="name">Its name, for errors.</param>
	/// <param name="room">The bytes that the meshes may take, which are taken off.</param>
	/// <exception cref="InvalidDataException">They would take more.</exception>
	public GltfMeshes(GltfFile file, string name, ref long room)
	{
		_file = file;
		Dictionary<(Vector3[], Vector3[]?, Vector4[]?, Vector4[]?, Vector2[]?, uint[]?, bool), int> known = [];
		for (var i = 0; i < file.Meshes.Count; i++)
		{
			var primitives = file.Meshes[i].Primitives;
			var made = new int[primitives.Count];
			for (var j = 0; j < made.Length; j++)
			{
				var from = primitives[j];
				NeedDefaultMaterial |= from.Material is null;
				// The format: without normals, tangents do not count.
				var tangents = from.Normals is null ? null : from.Tangents;
				var makeTangents = tangents is null && from.Material is { } material && file.Materials[material].NormalTexture is not null;
				var key = (from.Positions, from.Normals, tangents, from.Colors, from.Uvs, from.Indices, makeTangents);
				if (!known.TryGetValue(key, out made[j]))
				{
					var mesh = new Mesh { Positions = from.Positions, Normals = from.Normals, Tangents = tangents, Colors = from.Colors, Uvs = from.Uvs, Indices = from.Indices };
					if (!TryFinish(mesh, makeTangents, ref room))
						throw new InvalidDataException($"{name}: meshes[{i}]: the meshes of the file would take too much memory");
					known[key] = made[j] = _made.Count;
					_made.Add(mesh);
				}
			}
			_primitives.Add(made);
		}
	}

	/// <summary>Adds the assets.</summary>
	public List<GltfMesh> Add(Assets<Mesh> meshes, IReadOnlyList<GltfMaterial> materials)
	{
		var handles = _made.ConvertAll(meshes.Add);
		List<GltfMesh> result = [];
		for (var i = 0; i < _primitives.Count; i++)
		{
			var from = _file.Meshes[i];
			var primitives = new GltfPrimitive[_primitives[i].Length];
			for (var j = 0; j < primitives.Length; j++)
				primitives[j] = new(handles[_primitives[i][j]], materials[from.Primitives[j].Material ?? ^1].Material);
			result.Add(new(from.Name, primitives));
		}
		return result;
	}

	/// <summary>Adds what is missing. The arrays belong to other primitives too: it replaces them, and writes into none.</summary>
	/// <returns>False when there is no room for it.</returns>
	private bool TryFinish(Mesh mesh, bool makeTangents, ref long room)
	{
		// First, as many primitives may ask for the work below on the same data.
		if ((room -= (mesh.Indices?.Length ?? 0) * 4L) < 0)
			return false;
		if (mesh.Indices is { } indices)
		{
			if (mesh.Normals is not null)
				KeepUsed(mesh, indices);
			else if (indices.Length * (long)VertexBytes <= room)
			{
				// Flat triangles share no corners.
				Pick(mesh, indices);
				mesh.Indices = null;
			}
			else
				return false;
		}
		if ((room -= mesh.Positions.Length * (long)VertexBytes) < 0)
			return false;

		if (mesh.Normals is null)
			mesh.ComputeNormals();
		if (makeTangents)
		{
			// As the renderer reads a mesh without UVs.
			mesh.Uvs ??= new Vector2[mesh.Positions.Length];
			mesh.GenerateTangents();
		}
		return true;
	}

	/// <summary>
	/// Leaves out the vertices that no triangle has, when they are half of them or more: exporters give the primitives of a mesh one large
	/// accessor, which would go to the GPU once for each.
	/// </summary>
	private void KeepUsed(Mesh mesh, uint[] indices)
	{
		if (_places.Length < mesh.Positions.Length)
			_places = new uint[mesh.Positions.Length];
		var used = 0u;
		foreach (var index in indices)
		{
			if (_places[index] == 0)
				_places[index] = ++used;
		}
		if (used * 2L <= mesh.Positions.Length)
		{
			var (vertices, renumbered) = (new uint[used], new uint[indices.Length]);
			for (var i = 0; i < indices.Length; i++)
			{
				renumbered[i] = _places[indices[i]] - 1;
				vertices[renumbered[i]] = indices[i];
			}
			Pick(mesh, vertices);
			mesh.Indices = renumbered;
		}
		// Not the whole array: that would take its time for each primitive.
		foreach (var index in indices)
			_places[index] = 0;
	}

	/// <summary>Gives the mesh these of its vertices.</summary>
	private static void Pick(Mesh mesh, uint[] vertices)
	{
		mesh.Positions = Of(mesh.Positions)!;
		mesh.Normals = Of(mesh.Normals);
		mesh.Tangents = Of(mesh.Tangents);
		mesh.Colors = Of(mesh.Colors);
		mesh.Uvs = Of(mesh.Uvs);

		T[]? Of<T>(T[]? values) => values is null ? null : Array.ConvertAll(vertices, i => values[i]);
	}
}
