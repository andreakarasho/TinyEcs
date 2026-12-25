using System.Runtime.InteropServices;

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
/// <remarks>What is changed while it is played counts from the next frame on, for all players of it.</remarks>
public sealed class AnimationGraph
{
	internal sealed class Node(Handle<AnimationClip>? clip, float weight, bool isAdditive = false)
	{
		/// <summary>Null for a blend.</summary>
		public readonly Handle<AnimationClip>? Clip = clip;
		public readonly float Weight = weight;
		/// <summary>Whether the children after the first are added to it.</summary>
		public readonly bool IsAdditive = isAdditive;
		/// <summary>A bit for each group that it leaves alone, with all below it.</summary>
		public ulong Mask;
		/// <summary>In the order they were added.</summary>
		public readonly List<AnimationNodeIndex> Children = [];
	}

	/// <summary>By index; the first is the root.</summary>
	internal List<Node> Nodes { get; } = [new(null, 1)];

	/// <summary>A bit for each group that a target is in; null while no target is in any.</summary>
	internal Dictionary<AnimationTargetId, ulong>? Groups { get; private set; }

	/// <summary>The blend that holds all others.</summary>
	public AnimationNodeIndex Root => new(0);

	/// <summary>Adds a clip below a blend.</summary>
	/// <exception cref="ArgumentException"><paramref name="parent"/> is not a blend of this graph.</exception>
	public AnimationNodeIndex AddClip(Handle<AnimationClip> clip, float weight, AnimationNodeIndex parent)
		=> Add(new(clip, weight), parent);

	/// <summary>Adds a blend below a blend.</summary>
	/// <exception cref="ArgumentException"><paramref name="parent"/> is not a blend of this graph.</exception>
	public AnimationNodeIndex AddBlend(float weight, AnimationNodeIndex parent) => Add(new(null, weight), parent);

	/// <summary>
	/// Adds a blend below a blend that adds its children up: the first is the base, and of each other one the difference to its reference is added,
	/// times its weight. See <see cref="AnimationClip.RelativeTo"/> for the reference. The first is the one that was added to the graph first,
	/// whatever was played first.
	/// </summary>
	/// <remarks>
	/// The weight of the base only says whether it has a part. But where this blend is itself added to something, its first child is a difference
	/// like the others, and its weight counts. Unlike in Bevy, the reference of what is added stands in for a base that does not move a property.
	/// </remarks>
	/// <exception cref="ArgumentException"><paramref name="parent"/> is not a blend of this graph.</exception>
	public AnimationNodeIndex AddAdditiveBlend(float weight, AnimationNodeIndex parent) => Add(new(null, weight, true), parent);

	/// <summary>Puts a target into a group for <see cref="SetMask"/>. It may be in several.</summary>
	/// <param name="target">What the group is to hold.</param>
	/// <param name="group">From 0 to 63.</param>
	/// <exception cref="ArgumentOutOfRangeException">There is no such group.</exception>
	public void AddTargetToMaskGroup(AnimationTargetId target, int group)
	{
		var bit = Bit(group);
		Groups ??= [];
		CollectionsMarshal.GetValueRefOrAddDefault(Groups, target, out _) |= bit;
	}

	/// <summary>
	/// Sets which groups a node leaves alone, with all below it, in place of those that were set before. For a target in one of them the node counts
	/// as one that does not move it.
	/// </summary>
	/// <param name="node">Any node, also <see cref="Root"/>.</param>
	/// <param name="groups">From 0 to 63. None for a node that leaves nothing alone.</param>
	/// <exception cref="ArgumentException"><paramref name="node"/> is not a node of this graph.</exception>
	/// <exception cref="ArgumentOutOfRangeException">There is no such group.</exception>
	public void SetMask(AnimationNodeIndex node, params ReadOnlySpan<int> groups)
	{
		if ((uint)node.Value >= (uint)Nodes.Count)
			throw new ArgumentException($"There is no node {node.Value} in this graph.", nameof(node));
		var mask = 0ul;
		foreach (var group in groups)
			mask |= Bit(group);
		Nodes[node.Value].Mask = mask;
	}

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

	private static ulong Bit(int group)
	{
		if (group is < 0 or > 63)
			throw new ArgumentOutOfRangeException(nameof(group), group, "The groups of a mask are 0 to 63.");
		return 1ul << group;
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
