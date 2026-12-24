using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Gltf;

/// <summary>The clips of a file, one for each animation, and the names by which they know the nodes.</summary>
internal sealed class GltfAnimations
{
	private readonly GltfFile _file;
	private readonly List<AnimationClip> _clips = [];

	/// <summary>For each node how the clips name it; null when none moves it.</summary>
	public AnimationTargetId?[] Targets { get; }

	/// <param name="file">The file.</param>
	/// <param name="name">Its name, for errors.</param>
	/// <exception cref="InvalidDataException">One clip moves the same property of two nodes that have the same id.</exception>
	public GltfAnimations(GltfFile file, string name)
	{
		_file = file;
		var ids = IdsOf(file);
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

	/// <summary>Adds the assets.</summary>
	public List<GltfAnimation> Add(Assets<AnimationClip> clips, Assets<AnimationGraph> graphs, out Handle<AnimationGraph> graph)
	{
		var handles = _clips.ConvertAll(clips.Add);
		graph = graphs.Add(AnimationGraph.FromClips([.. handles], out var nodes));
		return [.. handles.Select((clip, i) => new GltfAnimation(_file.Animations[i].Name, clip, nodes[i]))];
	}

	/// <summary>
	/// The id of each node, from the names on the way from a root of the file to it. Bevy leaves out nodes below one without a name, and mixes up sisters of one name: here the first
	/// are called "node 7", and of the others all but the first get their number too.
	/// </summary>
	private static AnimationTargetId[] IdsOf(GltfFile file)
	{
		var ids = new AnimationTargetId[file.Nodes.Count];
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
			}
		}
		return ids;
	}
}
