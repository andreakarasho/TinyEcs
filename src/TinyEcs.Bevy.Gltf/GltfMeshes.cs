using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The meshes of a file, one for each primitive; primitives with the same data share one.</summary>
internal sealed class GltfMeshes
{
	// MeshVertex and MeshSurface.
	private const int VertexBytes = 36 + 28;
	/// <summary>Of a vertex, when the mesh has joints or morph targets.</summary>
	private const int JointBytes = 20;
	private const int Uvs1Bytes = 8;
	/// <summary>Of a vertex for each morph target, on the GPU. In main memory it has up to 36: three vectors.</summary>
	private const int TargetBytes = 24;
	/// <summary>Of a morph target without any vertex, about: its objects and the heads of its arrays, as a file may have millions of empty ones.</summary>
	private const int TargetObjectBytes = 200;

	/// <summary>The targets of a mesh, as a part of a key. The names are compared as one array.</summary>
	private readonly struct TargetsKey(TargetData[] targets, string[] names) : IEquatable<TargetsKey>
	{
		private readonly TargetData[] _targets = targets;
		private readonly string[] _names = names;

		public bool Equals(TargetsKey other) => ReferenceEquals(_names, other._names) && _targets.AsSpan().SequenceEqual(other._targets);

		public override bool Equals(object? other) => other is TargetsKey key && Equals(key);

		public override int GetHashCode()
		{
			var hash = new HashCode();
			hash.Add(_names);
			foreach (var target in _targets)
				hash.Add(target);
			return hash.ToHashCode();
		}
	}

	private readonly GltfFile _file;
	private readonly List<Mesh> _made = [];
	/// <summary>For each of <see cref="_made"/> how many joints a skin on it has to have; 0 when it has none itself.</summary>
	private readonly List<int> _needed = [];
	/// <summary>For each mesh of the file, the place in <see cref="_made"/> of each primitive.</summary>
	private readonly List<int[]> _primitives = [];
	/// <summary>For <see cref="TryKeepUsed"/>: all 0 between two calls.</summary>
	private uint[] _places = [];

	/// <summary>Whether a primitive has no material.</summary>
	public bool NeedDefaultMaterial { get; }

	/// <summary>For each mesh of the file how many joints a skin on it has to have; 0 when none of its primitives has joints.</summary>
	public List<int> JointsNeeded { get; } = [];

	/// <param name="file">The file.</param>
	/// <param name="name">Its name, for errors.</param>
	/// <param name="room">The bytes that the meshes, and the weights of their morph targets, may take, which are taken off.</param>
	/// <exception cref="InvalidDataException">They would take more.</exception>
	public GltfMeshes(GltfFile file, string name, ref long room)
	{
		_file = file;
		// Joints, weights and targets are one in it, as a tuple of more than eight leaves the first out of its hash code.
		Dictionary<(Vector3[], Vector3[]?, Vector4[]?, Vector4[]?, (Vector2[]?, Vector2[]?), (VertexJoints[]?, Vector4[]?, TargetsKey), uint[]?, bool), int> known = [];
		Dictionary<string, string[]> knownNames = [];
		for (var i = 0; i < file.Meshes.Count; i++)
		{
			var primitives = file.Meshes[i].Primitives;
			// One array for the same names, found once for a mesh: a name may be long, and many primitives ask for it.
			var names = file.Meshes[i].TargetNames;
			var together = string.Concat(names.Select(called => $"{called.Length} {called}"));
			if (!knownNames.TryAdd(together, names))
				names = knownNames[together];
			var made = new int[primitives.Count];
			var needed = 0;
			for (var j = 0; j < made.Length; j++)
			{
				var from = primitives[j];
				NeedDefaultMaterial |= from.Material is null;
				// The format: without normals, tangents do not count.
				var tangents = from.Normals is null ? null : from.Tangents;
				var makeTangents = tangents is null && from.Material is { } material && NeedsTangents(file.Materials[material]);
				var key = (from.Positions, from.Normals, tangents, from.Colors, (from.Uvs, from.Uvs1), (from.Joints, from.JointWeights, new TargetsKey(from.Targets, from.Targets.Length > 0 ? names : [])), from.Indices, makeTangents);
				if (!known.TryGetValue(key, out made[j]))
				{
					var mesh = new Mesh { Positions = from.Positions, Normals = from.Normals, Tangents = tangents, Colors = from.Colors, Uvs = from.Uvs, Uvs1 = from.Uvs1, Joints = from.Joints, JointWeights = from.JointWeights, Indices = from.Indices };
					if (from.Targets.Length > 0)
						mesh.MorphTargets = [.. from.Targets.Select((target, number) => new MorphTarget
						{
							Name = names.Length > 0 ? names[number] : null,
							Positions = target.Positions,
							// The format: those of a mesh without normals are to be made, as its normals are.
							Normals = from.Normals is null ? null : target.Normals,
							Tangents = tangents is null ? null : target.Tangents,
						})];
					if (!TryFinish(mesh, makeTangents, ref room))
						throw new InvalidDataException($"{name}: meshes[{i}]: the meshes of the file would take too much memory");
					known[key] = made[j] = _made.Count;
					_made.Add(mesh);
					_needed.Add(CountJoints(mesh));
				}
				needed = Math.Max(needed, _needed[made[j]]);
			}
			JointsNeeded.Add(needed);
			_primitives.Add(made);
		}
		// Each node that is spawned gets weights of its own, and many can name one mesh.
		for (var i = 0; i < file.Nodes.Count; i++)
			if (file.Nodes[i].Mesh is { } mesh && (room -= file.Meshes[mesh].Weights.Length * 4L) < 0)
				throw new InvalidDataException($"{name}: nodes[{i}]: the weights of its morph targets would take too much memory");
	}

	/// <summary>Adds the assets.</summary>
	public List<GltfMesh> Add(Assets<Mesh> meshes, IReadOnlyList<GltfMaterial> materials, LoadContext? context)
	{
		var handles = new Handle<Mesh>[_made.Count];
		List<GltfMesh> result = [];
		for (var i = 0; i < _primitives.Count; i++)
		{
			var from = _file.Meshes[i];
			var primitives = new GltfPrimitive[_primitives[i].Length];
			for (var j = 0; j < primitives.Length; j++)
			{
				var made = _primitives[i][j];
				if (handles[made] == default)
					handles[made] = meshes.Add(context, GltfAssetLabel.Primitive(i, j).ToString(), _made[made]);
				else
					context?.AddLabeledAsset(GltfAssetLabel.Primitive(i, j).ToString(), _made[made]);
				primitives[j] = new(handles[made], materials[from.Primitives[j].Material ?? ^1].Material) { HasJoints = _needed[made] > 0, HasTargets = from.Primitives[j].Targets.Length > 0 };
			}
			result.Add(new(from.Name, primitives) { MorphTargetNames = from.TargetNames });
		}
		return result;
	}

	private static bool NeedsTangents(MaterialData material) => material.NormalTexture is not null || material.Clearcoat > 0 && material.ClearcoatNormalTexture is not null || material.AnisotropyStrength > 0;

	/// <summary>As the renderer counts them: a joint that does not move its vertex is not needed.</summary>
	private static int CountJoints(Mesh mesh)
	{
		var needed = 0;
		for (var i = 0; i < mesh.Joints?.Length; i++)
		{
			var (a, b, c, d) = MeshJoints.Of(mesh.Joints[i], mesh.JointWeights![i]).Joints;
			needed = Math.Max(needed, 1 + Math.Max(Math.Max(a, b), Math.Max(c, d)));
		}
		return needed;
	}

	/// <summary>Adds what is missing. The arrays belong to other primitives too: it replaces them, and writes into none.</summary>
	/// <returns>False when there is no room for it.</returns>
	private bool TryFinish(Mesh mesh, bool makeTangents, ref long room)
	{
		var targets = mesh.MorphTargets?.Length ?? 0;
		var vertexBytes = VertexBytes + (mesh.Joints is null && targets == 0 ? 0 : JointBytes) + (mesh.Uvs1 is null ? 0 : Uvs1Bytes) + (long)TargetBytes * targets;
		// First, as many primitives may ask for the work below on the same data.
		if ((room -= (mesh.Indices?.Length ?? 0) * 4L + (long)TargetObjectBytes * targets) < 0)
			return false;
		if (mesh.Indices is { } indices)
		{
			if (mesh.Normals is not null)
			{
				if (!TryKeepUsed(mesh, indices, room / vertexBytes))
					return false;
			}
			else if (indices.Length * vertexBytes <= room)
			{
				// Flat triangles share no corners.
				Pick(mesh, indices);
				mesh.Indices = null;
			}
			else
				return false;
		}
		if ((room -= mesh.Positions.Length * vertexBytes) < 0)
			return false;

		if (mesh.Normals is null)
		{
			mesh.ComputeNormals();
			mesh.ComputeMorphNormals();
		}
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
	/// <returns>False when more than <paramref name="most"/> are used. Then nothing was copied, and the file is to be refused.</returns>
	private bool TryKeepUsed(Mesh mesh, uint[] indices, long most)
	{
		if (_places.Length < mesh.Positions.Length)
			_places = new uint[mesh.Positions.Length];
		var used = 0u;
		foreach (var index in indices)
		{
			if (_places[index] == 0)
				_places[index] = ++used;
		}
		if (used > most)
			return false;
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
		return true;
	}

	/// <summary>Gives the mesh these of its vertices.</summary>
	private static void Pick(Mesh mesh, uint[] vertices)
	{
		mesh.Positions = Of(mesh.Positions)!;
		mesh.Normals = Of(mesh.Normals);
		mesh.Tangents = Of(mesh.Tangents);
		mesh.Colors = Of(mesh.Colors);
		mesh.Uvs = Of(mesh.Uvs);
		mesh.Uvs1 = Of(mesh.Uvs1);
		mesh.Joints = Of(mesh.Joints);
		mesh.JointWeights = Of(mesh.JointWeights);
		foreach (var target in mesh.MorphTargets ?? [])
			(target.Positions, target.Normals, target.Tangents) = (Of(target.Positions), Of(target.Normals), Of(target.Tangents));

		T[]? Of<T>(T[]? values) => values is null ? null : Array.ConvertAll(vertices, i => values[i]);
	}
}
