namespace TinyEcs.Bevy.Animation;

/// <summary>Names a node of an <see cref="AnimationGraph"/>.</summary>
public readonly record struct AnimationNodeIndex(int Value);

/// <summary>Component beside an animation player: the graph whose nodes it plays.</summary>
public struct AnimationGraphHandle
{
	/// <summary>The graph.</summary>
	public Handle<AnimationGraph> Graph;
}

/// <summary>An asset: a tree of clips and of blends of them.</summary>
public sealed class AnimationGraph
{
	internal sealed class Node(Handle<AnimationClip>? clip, float weight)
	{
		/// <summary>Null for a blend.</summary>
		public readonly Handle<AnimationClip>? Clip = clip;
		public readonly float Weight = weight;
		/// <summary>In the order they were added.</summary>
		public readonly List<AnimationNodeIndex> Children = [];
	}

	/// <summary>By index; the first is the root.</summary>
	internal List<Node> Nodes { get; } = [new(null, 1)];

	/// <summary>The blend that holds all others.</summary>
	public AnimationNodeIndex Root => new(0);

	/// <summary>Adds a clip below a blend.</summary>
	/// <exception cref="ArgumentException"><paramref name="parent"/> is not a blend of this graph.</exception>
	public AnimationNodeIndex AddClip(Handle<AnimationClip> clip, float weight, AnimationNodeIndex parent)
		=> Add(new(clip, weight), parent);

	/// <summary>Adds a blend below a blend.</summary>
	/// <exception cref="ArgumentException"><paramref name="parent"/> is not a blend of this graph.</exception>
	public AnimationNodeIndex AddBlend(float weight, AnimationNodeIndex parent) => Add(new(null, weight), parent);

	/// <summary>A graph of one clip, at <paramref name="node"/>.</summary>
	public static AnimationGraph FromClip(Handle<AnimationClip> clip, out AnimationNodeIndex node)
	{
		var graph = new AnimationGraph();
		node = graph.AddClip(clip, 1, graph.Root);
		return graph;
	}

	/// <summary>A graph with these clips below the root, at <paramref name="nodes"/> in the same order.</summary>
	public static AnimationGraph FromClips(ReadOnlySpan<Handle<AnimationClip>> clips, out AnimationNodeIndex[] nodes)
	{
		var graph = new AnimationGraph();
		nodes = new AnimationNodeIndex[clips.Length];
		for (var i = 0; i < clips.Length; i++)
			nodes[i] = graph.AddClip(clips[i], 1, graph.Root);
		return graph;
	}

	private AnimationNodeIndex Add(Node node, AnimationNodeIndex parent)
	{
		if ((uint)parent.Value >= (uint)Nodes.Count || Nodes[parent.Value].Clip is not null)
			throw new ArgumentException($"Node {parent.Value} is not a blend of this graph.", nameof(parent));

		var index = new AnimationNodeIndex(Nodes.Count);
		Nodes[parent.Value].Children.Add(index);
		Nodes.Add(node);
		return index;
	}
}
