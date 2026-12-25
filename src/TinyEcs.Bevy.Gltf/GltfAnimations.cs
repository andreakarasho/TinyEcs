using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The clips of a file, one for each animation, and the names by which they know the nodes.</summary>
internal sealed class GltfAnimations
{
	private readonly GltfFile _file;
	private readonly string _name;
	private readonly List<AnimationClip> _clips = [];

	/// <summary>For each node how the clips name it; null when none moves it.</summary>
	public AnimationTargetId?[] Targets { get; }

	/// <param name="file">The file.</param>
	/// <param name="name">Its name, for errors and warnings.</param>
	/// <param name="ids">What <see cref="IdsOf"/> gives for it.</param>
	/// <exception cref="InvalidDataException">One clip moves the same property of two nodes that have the same id.</exception>
	public GltfAnimations(GltfFile file, string name, AnimationTargetId[] ids)
	{
		(_file, _name) = (file, name);
		Targets = new AnimationTargetId?[ids.Length];
		for (var i = 0; i < file.Animations.Count; i++)
		{
			var clip = new AnimationClip();
			foreach (var (node, curve) in file.Animations[i].Channels)
			{
				Targets[node] = ids[node];
				try
				{
					clip.AddCurve(ids[node], curve);
				}
				catch (ArgumentException e)
				{
					// The names are all different, but not their hashes, when a file is made for that. Only found here: otherwise such nodes move by the curves of each other.
					throw new InvalidDataException($"{name}: animations[{i}]: nodes[{node}] has the same id as another node: {e.Message}", e);
				}
			}
			_clips.Add(clip);
		}
	}

	/// <summary>Adds the clips to the assets, and below the root of <paramref name="graph"/>.</summary>
	/// <param name="clips">Gets them.</param>
	/// <param name="graph">Gets a node for each.</param>
	/// <param name="context">Of the server that loads the model.</param>
	/// <param name="first">How many animations the model has already.</param>
	/// <param name="name">What they are called; null for the names of the file.</param>
	public List<GltfAnimation> Add(Assets<AnimationClip> clips, AnimationGraph graph, LoadContext? context, int first = 0, string? name = null)
	{
		var handles = _clips.ConvertAll(clip => clips.Add(context, GltfAssetLabel.Animation(first++).ToString(), clip));
		return [.. handles.Select((clip, i) => new GltfAnimation(name ?? _file.Animations[i].Name, clip, graph.AddClip(clip, 1, graph.Root)))];
	}

	/// <summary>What to say of the nodes that the clips move and a model does not have; null when it has all.</summary>
	/// <param name="known">The ids of the nodes of the model.</param>
	/// <param name="ways">What <see cref="IdsOf"/> gives for the file.</param>
	public string? MissingFrom(HashSet<AnimationTargetId> known, (string Name, int Parent)[] ways)
	{
		var (moved, missing, first) = (0, 0, -1);
		for (var node = 0; node < Targets.Length; node++)
		{
			if (Targets[node] is not { } target)
				continue;
			moved++;
			if (known.Contains(target))
				continue;
			missing++;
			if (first < 0)
				first = node;
		}
		if (missing == 0)
			return null;

		List<string> way = [];
		for (var node = first; node >= 0; node = ways[node].Parent)
			way.Add(ways[node].Name);
		way.Reverse();
		// A chain of many nodes, or a long name, would fill the log.
		const int End = 100;
		var called = string.Join('/', way);
		called = called.Length <= End * 2 ? $"'{called}'" : $"'{called[..End]} ... {called[^End..]}'";
		return missing == moved
			? $"{_name}: none of the {moved} nodes that its animations move is in the model, so they move nothing: the names have to be the same from the top of the file on, and the first is {called}"
			: $"{_name}: {missing} of the {moved} nodes that its animations move are not in the model, the first is {called}";
	}

	/// <summary>What to say of the first curve that moves another number of weights than its node of a model has; null when all fit.</summary>
	/// <param name="ids">Those of the nodes of the model.</param>
	/// <param name="nodes">The nodes of the model.</param>
	public string? WeightsThatDiffer(AnimationTargetId[] ids, IReadOnlyList<GltfNode> nodes)
	{
		var counts = new Dictionary<AnimationTargetId, int>();
		for (var i = 0; i < ids.Length; i++)
			counts.TryAdd(ids[i], nodes[i].Weights?.Length ?? 0);
		for (var i = 0; i < _file.Animations.Count; i++)
		{
			foreach (var (node, curve) in _file.Animations[i].Channels)
			{
				if (curve.Property == AnimatedProperty.Weights && counts.TryGetValue(Targets[node]!.Value, out var count) && count != curve.Count)
					return $"{_name}: animations[{i}] moves {curve.Count} weights of nodes[{node}], and that node of the model has {count} morph targets";
			}
		}
		return null;
	}

	/// <summary>
	/// The id of each node, from the names on the way from a root of the file to it. Bevy leaves out nodes below one without a name, and mixes up sisters of one name: here the first
	/// are called "node 7", and of the others all but the first get their number too.
	/// </summary>
	/// <param name="file">The file.</param>
	/// <param name="ways">For each node the name that its id is made of, and its parent; -1 for a root.</param>
	public static AnimationTargetId[] IdsOf(GltfFile file, out (string Name, int Parent)[] ways)
	{
		var ids = new AnimationTargetId[file.Nodes.Count];
		ways = new (string, int)[ids.Length];
		foreach (var (parent, sisters) in file.Sisters())
		{
			var above = parent < 0 ? AnimationTargetId.FromNames() : ids[parent];
			var taken = new HashSet<string>();
			foreach (var node in sisters)
			{
				var name = file.Nodes[node].Name ?? $"node {node}";
				while (!taken.Add(name))
					name += $" {node}";
				ids[node] = above.Then(name);
				ways[node] = (name, parent);
			}
		}
		return ids;
	}
}
