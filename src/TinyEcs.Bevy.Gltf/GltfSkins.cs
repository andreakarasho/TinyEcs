using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The skins of a file, and what is spawned of them.</summary>
internal static class GltfSkins
{
	// Many scenes that name many skins would take minutes. What is not looked at only lacks its warning.
	private const long MaxSteps = 50_000_000;

	/// <param name="file">The file. It gets a warning for each skin that a scene does not have whole.</param>
	/// <param name="name">Its name, for errors.</param>
	/// <param name="jointsNeeded">For each mesh how many joints a skin on it has to have.</param>
	/// <exception cref="InvalidDataException">A mesh needs a joint that its skin has not.</exception>
	public static List<GltfSkin> Read(GltfFile file, string name, List<int> jointsNeeded)
	{
		var isUsed = false;
		for (var i = 0; i < file.Nodes.Count; i++)
		{
			if (file.Nodes[i] is not { Mesh: { } mesh, Skin: { } skin } || jointsNeeded[mesh] == 0)
				continue;
			isUsed = true;
			if (jointsNeeded[mesh] > file.Skins[skin].Joints.Length)
				throw new InvalidDataException($"{name}: nodes[{i}]: its mesh needs the joint {jointsNeeded[mesh] - 1}, counted from 0, and skins[{skin}] has {file.Skins[skin].Joints.Length}");
		}
		if (isUsed)
			WarnOfScenes(file, jointsNeeded);
		return file.Skins.ConvertAll(s => new GltfSkin(s.Name, s.Joints, s.InverseBindposes));
	}

	/// <summary>A scene has whole trees, so it has all joints of a skin when it has the trees that they are in.</summary>
	private static void WarnOfScenes(GltfFile file, List<int> jointsNeeded)
	{
		var rootOf = new int[file.Nodes.Count];
		foreach (var (parent, sisters) in file.Sisters())
			foreach (var node in sisters)
				rootOf[node] = parent < 0 ? node : rootOf[parent];
		var trees = file.Skins.ConvertAll(s => s.Joints.Select(joint => rootOf[joint]).Distinct().ToArray());

		// For each tree the skins on its meshes that need another one: mostly none.
		Dictionary<int, HashSet<int>> apart = [];
		for (var i = 0; i < rootOf.Length; i++)
		{
			if (file.Nodes[i] is not { Mesh: { } mesh, Skin: { } skin } || jointsNeeded[mesh] == 0 || trees[skin] is [var only] && only == rootOf[i])
				continue;
			if (!apart.TryGetValue(rootOf[i], out var skins))
				apart.Add(rootOf[i], skins = []);
			skins.Add(skin);
		}
		if (apart.Count == 0)
			return;

		HashSet<int> warned = [];
		var steps = 0L;
		for (var i = 0; i < file.Scenes.Count; i++)
		{
			var here = file.Scenes[i].Nodes.ToHashSet();
			foreach (var root in here)
			{
				if (!apart.TryGetValue(root, out var skins))
					continue;
				foreach (var skin in skins)
				{
					if ((steps += trees[skin].Length) > MaxSteps)
						return;
					if (warned.Contains(skin) || trees[skin].All(here.Contains))
						continue;
					warned.Add(skin);
					file.Warnings.Add($"skins[{skin}]: has joints that are not in scenes[{i}], where the meshes that need them are drawn unbent");
				}
			}
		}
	}

	/// <summary>Gives each of <paramref name="skinned"/> its skin, when all joints of that were spawned. Those of one skin share the arrays, and so their place on the GPU.</summary>
	/// <param name="commands">Of the system.</param>
	/// <param name="skins">Of the file.</param>
	/// <param name="skinned">The entities of the meshes, with their skins.</param>
	/// <param name="entities">What was spawned of each node; 0 for nothing.</param>
	public static void Insert(Commands commands, IReadOnlyList<GltfSkin> skins, List<(ulong Shape, int Skin)> skinned, ulong[] entities)
	{
		// Null for a skin that is not whole.
		Dictionary<int, ulong[]?> joints = [];
		foreach (var (shape, skin) in skinned)
		{
			if (!joints.TryGetValue(skin, out var ids))
			{
				ids = [.. skins[skin].Joints.Select(node => entities[node])];
				joints.Add(skin, ids = ids.Contains(0ul) ? null : ids);
			}
			if (ids is not null)
				commands.Entity(shape).Insert(new SkinnedMesh { InverseBindposes = skins[skin].InverseBindposes, Joints = ids });
		}
	}
}
