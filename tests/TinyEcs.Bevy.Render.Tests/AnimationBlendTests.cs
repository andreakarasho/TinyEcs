using System.Numerics;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Masks, and animations that are added to others. All frames stop at 0.5 s of the clips.</summary>
public sealed class AnimationBlendTests : AnimationScene
{
	/// <summary>X from one to the other in 1 second.</summary>
	private Handle<AnimationClip> Ramp(float from, float to) => Clip(AnimationCurve.Translation([0, 1], [new(from, 0, 0), new(to, 0, 0)]));

	private Handle<AnimationClip> RelativeTo(Handle<AnimationClip> clip, Handle<AnimationClip> reference, float seconds = 0)
	{
		Assert.True(_clips.TryGet(clip, out var own) & _clips.TryGet(reference, out var other));
		return _clips.Add(own.RelativeTo(other, seconds));
	}

	/// <summary>What moves by a new player of these nodes, half a second after its start.</summary>
	private EntityView Played(AnimationGraph graph, params AnimationNodeIndex[] nodes)
	{
		var player = Player(graph);
		foreach (var node in nodes)
			player.Get<AnimationPlayer>().Play(node);
		var target = Target(player.ID);
		target.Get<Transform>().Translation.X = 7;
		Frame(0.5f);
		return target;
	}

	/// <summary>X where one clip is added to another.</summary>
	private float Added(Handle<AnimationClip> clip, float weight = 1, float baseWeight = 1)
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		return X(Played(graph, graph.AddClip(At(10), baseWeight, both), graph.AddClip(clip, weight, both)));
	}

	private static void Close(Quaternion expected, Quaternion actual)
		=> Assert.True(Apart(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

	/// <summary>The same turn has two signs.</summary>
	private static float Apart(Quaternion a, Quaternion b) => MathF.Min((a - b).Length(), (a + b).Length());

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 2)]
	public void MaskLeavesATargetToTheOthers(bool isInGroup, float x)
	{
		var graph = AnimationGraph.FromClips([At(1), At(3)], out var nodes);
		if (isInGroup)
			graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(nodes[1], 5);

		Close(x, X(Played(graph, nodes)));
	}

	[Fact]
	public void MaskCountsForAllBelow()
	{
		var graph = new AnimationGraph();
		var first = graph.AddClip(At(1), 1, graph.Root);
		var blend = graph.AddBlend(1, graph.Root);
		var second = graph.AddClip(At(3), 1, graph.AddBlend(1, blend));
		graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(blend, 5);

		Close(1, X(Played(graph, first, second)));
	}

	[Fact]
	public void MaskOfTheRootLeavesAlone()
	{
		var graph = AnimationGraph.FromClip(At(1), out var node);
		graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(graph.Root, 5);

		Assert.Equal(7, X(Played(graph, node)));
	}

	[Fact]
	public void OneMaskedGroupIsEnough()
	{
		var graph = AnimationGraph.FromClips([At(1), At(3)], out var nodes);
		graph.AddTargetToMaskGroup(Id, 0);
		graph.AddTargetToMaskGroup(Id, 63);
		graph.SetMask(nodes[1], 63);

		Close(1, X(Played(graph, nodes)));
	}

	[Fact]
	public void MaskChangesWhilePlaying()
	{
		var graph = AnimationGraph.FromClips([At(1), At(3)], out var nodes);
		var player = Player(graph);
		var other = _world.Entity().Set(new AnimationPlayer()).Set(player.Get<AnimationGraphHandle>());
		foreach (var node in nodes)
		{
			player.Get<AnimationPlayer>().Play(node);
			other.Get<AnimationPlayer>().Play(node);
		}
		EntityView[] targets = [Target(player.ID), Target(other.ID)];

		Frame(0.1f);
		Assert.All(targets, target => Close(2, X(target)));
		graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(nodes[1], 5);
		Frame(0.1f);
		Assert.All(targets, target => Close(1, X(target)));
		graph.SetMask(nodes[1], 4); // in place of the one before
		Frame(0.1f);
		Assert.All(targets, target => Close(2, X(target)));
		graph.SetMask(nodes[1], 4, 5);
		Frame(0.1f);
		Assert.All(targets, target => Close(1, X(target)));
		graph.SetMask(nodes[1]);
		Frame(0.1f);
		Assert.All(targets, target => Close(2, X(target)));

		// Another graph with the same nodes and mask, but without groups, and back.
		graph.SetMask(nodes[1], 5);
		var masked = player.Get<AnimationGraphHandle>();
		var ungrouped = AnimationGraph.FromClips([At(1), At(3)], out _);
		ungrouped.SetMask(nodes[1], 5);
		player.Set(new AnimationGraphHandle { Graph = _graphs.Add(ungrouped) });
		Frame(0.1f);
		Close(2, X(targets[0]));
		Close(1, X(targets[1]));
		player.Set(masked);
		Frame(0.1f);
		Assert.All(targets, target => Close(1, X(target)));

		_graphs.Remove(masked.Graph);
		foreach (var target in targets)
			target.Get<Transform>().Translation.X = 7;
		Frame(0.1f);
		Assert.All(targets, target => Close(7, X(target)));
	}

	[Fact]
	public void RefusesWrongGroupsAndNodes()
	{
		var graph = AnimationGraph.FromClip(At(1), out var node);
		foreach (var group in new[] { -1, 64 })
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => graph.AddTargetToMaskGroup(Id, group));
			Assert.Throws<ArgumentOutOfRangeException>(() => graph.SetMask(node, 5, group));
		}
		foreach (var stranger in new AnimationNodeIndex[] { new(-1), new(2) })
		{
			Assert.Throws<ArgumentException>(() => graph.SetMask(stranger, 5));
			Assert.Throws<ArgumentException>(() => graph.AddAdditiveBlend(1, stranger));
		}
		Assert.Throws<ArgumentException>(() => graph.AddAdditiveBlend(1, node));

		// What was refused changed nothing.
		graph.AddTargetToMaskGroup(Id, 5);
		Close(1, X(Played(graph, node)));
	}

	[Theory]
	[InlineData(0, 10)]
	[InlineData(0.5f, 10.5f)]
	[InlineData(1, 11)]
	[InlineData(2, 12)]
	public void AddsTheWayFromTheStart(float weight, float x) => Close(x, Added(Ramp(2, 4), weight));

	[Fact]
	public void BaseHasNoShare() => Close(11, Added(Ramp(2, 4), baseWeight: 0.5f));

	[Fact]
	public void AddsToAMix()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var mix = graph.AddBlend(1, both);

		Close(11, X(Played(graph, graph.AddClip(At(8), 1, mix), graph.AddClip(At(12), 1, mix), graph.AddClip(Ramp(2, 4), 1, both))));
	}

	[Fact]
	public void RelativeToAnother()
	{
		Close(10, Added(At(5)));
		Close(12, Added(RelativeTo(At(5), At(3))));
		Close(12, Added(RelativeTo(At(5), Ramp(0, 6), 0.5f)));
	}

	[Fact]
	public void RelativeToWhatDoesNotMoveIt()
	{
		var other = new AnimationClip();
		other.AddCurve(AnimationTargetId.FromNames("Head"), AnimationCurve.Translation([0], [new(100, 0, 0)]));
		other.AddCurve(Id, AnimationCurve.Scale([0], [new(100)]));

		Close(11, Added(RelativeTo(Ramp(2, 4), _clips.Add(other))));
	}

	[Fact]
	public void RelativeClipIsOneOfItsOwn()
	{
		var clip = new AnimationClip();
		clip.AddCurve(Id, AnimationCurve.Translation([0, 1], [new(2, 0, 0), new(4, 0, 0)]));
		clip.Duration = 3;
		Assert.True(_clips.TryGet(At(1), out var one));
		var relative = clip.RelativeTo(one);

		Assert.Equal(3, relative.Duration);
		// Played as before, and the old one is added as before.
		Close(3, X(Played(AnimationGraph.FromClip(_clips.Add(relative), out var node), node)));
		Close(11, Added(_clips.Add(clip)));
		Close(12, Added(_clips.Add(relative)));
		relative.AddCurve(AnimationTargetId.FromNames("Head"), AnimationCurve.Translation([0], [Vector3.Zero]));
		Assert.False(clip.TryGetCurves(AnimationTargetId.FromNames("Head"), out _));
		Assert.Throws<ArgumentNullException>(() => clip.RelativeTo(null!));
	}

	[Theory]
	[InlineData(1, 3)]
	[InlineData(0.5f, 2.5f)]
	public void AddedAloneIsItself(float weight, float x)
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(At(10), 1, both);
		var added = graph.AddClip(Ramp(2, 4), weight, both);
		Close(x, X(Played(graph, added)));

		graph.AddTargetToMaskGroup(Id, 1);
		graph.SetMask(stands, 1);
		Close(x, X(Played(graph, stands, added)));
	}

	[Fact]
	public void MixOfDifferences()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(At(10), 1, both);
		var mix = graph.AddBlend(1, both);
		AnimationNodeIndex a = graph.AddClip(Ramp(2, 4), 1, mix), b = graph.AddClip(Ramp(0, 6), 3, mix);

		Close(10 + (1 * 1 + 3 * 3) / 4f, X(Played(graph, stands, a, b)));
		Close((1 * 2 + 3 * 0) / 4f + (1 * 1 + 3 * 3) / 4f, X(Played(graph, a, b)));
	}

	[Fact]
	public void SumOfDifferences()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(At(10), 1, both);
		var sum = graph.AddAdditiveBlend(2, both);

		Close(10 + 2 * (0.3f * 1 + 0.5f * 3), X(Played(graph, stands, graph.AddClip(Ramp(2, 4), 0.3f, sum), graph.AddClip(Ramp(0, 6), 0.5f, sum))));
	}

	[Fact]
	public void NothingJumpsWhenAFadeEnds()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		graph.AddClip(At(20), 1, both);
		var mix = graph.AddBlend(1, both);
		AnimationNodeIndex leaves = graph.AddClip(At(0), 1, mix), stays = graph.AddClip(At(10), 1, mix);
		var player = Player(graph);
		var target = Target(player.ID);
		player.Get<AnimationPlayer>().Play(stays);
		var fading = player.Get<AnimationPlayer>().Play(leaves).SetWeight(0.001f);

		Frame(0.1f);
		var before = X(target);
		Assert.NotEqual(10, before);
		fading.SetWeight(0);
		Frame(0.1f);
		Close(10, X(target));
		Assert.InRange(before, 10 - 0.02f, 10 + 0.02f);
	}

	[Fact]
	public void NothingGrows()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(Clip(AnimationCurve.Scale([0], [new(2)])), 1, both);
		var added = graph.AddClip(Clip(AnimationCurve.Translation([0, 1], [new(2, 0, 0), new(4, 0, 0)]),
			AnimationCurve.Rotation([0, 1], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1)])), 1, both);
		var target = Played(graph, stands, added);
		Close(3, X(target));
		var first = target.Get<Transform>();

		for (var i = 0; i < 100; i++)
			Frame(0);

		Assert.Equal(first, target.Get<Transform>());
	}

	[Theory]
	[InlineData(0.5f)]
	[InlineData(1)]
	[InlineData(2)]
	public void RotationsAddInTheSpaceOfTheParent(float weight)
	{
		var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(Clip(AnimationCurve.Rotation([0], [quarter])), 1, both);
		var added = graph.AddClip(Clip(AnimationCurve.Rotation([0, 1], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2)])), weight, both);

		// The one on the right turns first.
		Close(Quaternion.CreateFromAxisAngle(Vector3.UnitX, weight * MathF.PI / 4) * quarter, Played(graph, stands, added).Get<Transform>().Rotation);
	}

	[Fact]
	public void ScalesAdd()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var stands = graph.AddClip(Clip(AnimationCurve.Scale([0], [new(2)])), 1, both);
		var added = graph.AddClip(Clip(AnimationCurve.Scale([0, 1], [new(1), new(3)])), 1, both);

		Close(new Vector3(3), Played(graph, stands, added).Get<Transform>().Scale);
	}

	[Fact]
	public void WhatIsTooLargeIsNotAdded()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		var stands = graph.AddClip(Clip(AnimationCurve.Translation([0], [new(10, 0, 0)]), AnimationCurve.Rotation([0], [quarter])), 1, both);
		// The product of both weights is no float.
		var added = graph.AddClip(Clip(AnimationCurve.Translation([0, 1], [Vector3.Zero, Vector3.UnitX]),
			AnimationCurve.Rotation([0, 1], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1)])), float.MaxValue, both);
		var player = Player(graph);
		var target = Target(player.ID);
		player.Get<AnimationPlayer>().Play(stands);
		player.Get<AnimationPlayer>().Play(added).SetWeight(float.MaxValue);

		Frame(0.5f);

		Close(new Vector3(10, 0, 0), target.Get<Transform>().Translation);
		Close(quarter, target.Get<Transform>().Rotation);
	}

	/// <summary>A node of a random graph, with what is in it at 0.5 s.</summary>
	private sealed record Node(string Kind, float Weight, int[] Mask, bool Plays, Node[] Below)
	{
		/// <summary>For each target and property that it moves: the value, and what is taken away when it is added.</summary>
		public Dictionary<(int Target, AnimatedProperty Property), (Vector3 Value, Vector3 From)> Vectors { get; } = [];
		public Dictionary<int, (Quaternion Value, Quaternion From)> Turns { get; } = [];
	}

	private sealed record Maths<T>(T Nothing, Func<T, T, T> Minus, Func<T, T, float, T> Plus, Func<T, T, float, T> Between);

	private static readonly Maths<Vector3> s_vectors = new(Vector3.Zero, (a, b) => a - b, (to, by, weight) => to + by * weight, (a, b, part) => a * (1 - part) + b * part);

	private static readonly Maths<Quaternion> s_turns = new(Quaternion.Identity, (a, b) => a * Quaternion.Conjugate(b), (to, by, weight) =>
	{
		if (by.W < 0)
			by = -by;
		Vector3 axis = new(by.X, by.Y, by.Z);
		return axis.Length() < 1e-9f ? to
			: Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), 2 * MathF.Atan2(axis.Length(), by.W) * weight) * to);
	}, (a, b, part) => Quaternion.Normalize(Quaternion.Slerp(a, b, part)));

	private static bool HasPart(Node node, int[] groups) => node.Weight > 0 && !node.Mask.Intersect(groups).Any() && (node.Kind != "clip" || node.Plays);

	/// <summary>What a node makes of a property; null when it does not move it.</summary>
	private static T? PoseOf<T>(Node node, int[] groups, Func<Node, (T Value, T From)?> valueOf, Maths<T> maths) where T : struct
	{
		if (!HasPart(node, groups))
			return null;
		if (node.Kind == "clip")
			return valueOf(node)?.Value;
		if (node.Kind == "blend")
			return Mix(node.Below.Select(below => (PoseOf(below, groups, valueOf, maths), below.Weight)), maths);

		var differences = node.Below.Skip(1).Select(below => (Of: DifferenceOf(below, groups, valueOf, maths), below.Weight)).Where(one => one.Of is not null).ToArray();
		var start = node.Below.Length == 0 ? null : PoseOf(node.Below[0], groups, valueOf, maths);
		start ??= Mix(differences.Select(one => ((T?)one.Of!.Value.From, one.Weight)), maths);
		return start is { } pose ? differences.Aggregate(pose, (sum, one) => maths.Plus(sum, one.Of!.Value.By, one.Weight)) : null;
	}

	private static (T By, T From)? DifferenceOf<T>(Node node, int[] groups, Func<Node, (T Value, T From)?> valueOf, Maths<T> maths) where T : struct
	{
		if (!HasPart(node, groups))
			return null;
		if (node.Kind == "clip")
			return valueOf(node) is { } own ? (maths.Minus(own.Value, own.From), own.From) : null;

		var below = node.Below.Select(below => (Of: DifferenceOf(below, groups, valueOf, maths), below.Weight)).Where(one => one.Of is not null).ToArray();
		if (Mix(below.Select(one => ((T?)one.Of!.Value.From, one.Weight)), maths) is not { } from)
			return null;
		return (node.Kind == "blend"
			? Mix(below.Select(one => ((T?)one.Of!.Value.By, one.Weight)), maths)!.Value
			: below.Aggregate(maths.Nothing, (sum, one) => maths.Plus(sum, one.Of!.Value.By, one.Weight)), from);
	}

	private static T? Mix<T>(IEnumerable<(T? Value, float Weight)> all, Maths<T> maths) where T : struct
	{
		T? mix = null;
		var total = 0f;
		foreach (var (value, weight) in all)
		{
			if (value is null)
				continue;
			total += weight;
			mix = mix is null ? value : maths.Between(mix.Value, value.Value, weight / total);
		}
		return mix;
	}

	[Fact]
	public void AgreesWithAPlainFormula()
	{
		const int graphs = 300, targets = 4;
		var random = new Random(3);
		Vector3 Vector() => new(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1);
		Quaternion Turn() => Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector()), random.NextSingle() * 3);
		int[] Groups(int oneIn) => [.. Enumerable.Range(0, 4).Where(_ => random.Next(oneIn) == 0).Select(group => group * 21)];
		var ids = Enumerable.Range(0, targets).Select(i => AnimationTargetId.FromNames($"bone {i}")).ToArray();

		Handle<AnimationClip> FillClip(Node node)
		{
			AnimationClip clip = new(), reference = new();
			var isRelative = random.Next(3) == 0;
			for (var i = 0; i < targets; i++)
			{
				foreach (var property in new[] { AnimatedProperty.Translation, AnimatedProperty.Rotation, AnimatedProperty.Scale })
				{
					if (random.Next(4) == 0)
						continue;
					var hasReference = isRelative && random.Next(3) != 0;
					if (property == AnimatedProperty.Rotation)
					{
						Quaternion first = Turn(), value = Turn(), other = Turn();
						clip.AddCurve(ids[i], AnimationCurve.Rotation([0, 0.5f, 1], [first, value, Turn()]));
						if (hasReference)
							reference.AddCurve(ids[i], AnimationCurve.Rotation([0, 0.25f], [Turn(), other]));
						node.Turns.Add(i, (value, hasReference ? other : first));
						continue;
					}
					Func<float[], Vector3[], Interpolation, AnimationCurve> curve = property == AnimatedProperty.Scale ? AnimationCurve.Scale : AnimationCurve.Translation;
					Vector3 from = Vector(), to = Vector(), at = Vector();
					clip.AddCurve(ids[i], curve([0, 0.5f, 1], [from, to, Vector()], Interpolation.Linear));
					if (hasReference)
						reference.AddCurve(ids[i], curve([0, 0.25f], [Vector(), at], Interpolation.Linear));
					node.Vectors.Add((i, property), (to, hasReference ? at : from));
				}
			}
			clip.Duration = 1;
			return _clips.Add(isRelative ? clip.RelativeTo(reference, 0.25f) : clip);
		}

		Node Any(int depth)
		{
			var kind = depth == 4 || random.Next(2) == 0 ? "clip" : random.Next(2) == 0 ? "blend" : "additive";
			return new(kind, random.Next(6) == 0 ? 0 : random.NextSingle() * 2, Groups(12), random.Next(6) != 0,
				kind == "clip" ? [] : [.. Enumerable.Range(0, random.Next(5)).Select(_ => Any(depth + 1))]);
		}

		var expected = new List<(EntityView Target, Transform Pose)>();
		int moved = 0, still = 0;
		for (var g = 0; g < graphs; g++)
		{
			var root = new Node("blend", 1, Groups(20), true, [.. Enumerable.Range(0, 3).Select(_ => Any(1))]);
			var graph = new AnimationGraph();
			graph.SetMask(graph.Root, root.Mask);
			var player = Player(graph);
			void Build(Node node, AnimationNodeIndex parent)
			{
				var index = node.Kind switch
				{
					"clip" => graph.AddClip(FillClip(node), node.Weight, parent),
					"blend" => graph.AddBlend(node.Weight, parent),
					_ => graph.AddAdditiveBlend(node.Weight, parent),
				};
				graph.SetMask(index, node.Mask);
				if (node.Kind == "clip" && node.Plays)
					player.Get<AnimationPlayer>().Play(index);
				foreach (var below in node.Below)
					Build(below, index);
			}
			foreach (var node in root.Below)
				Build(node, graph.Root);

			for (var i = 0; i < targets; i++)
			{
				var groups = Groups(4);
				foreach (var group in groups)
					graph.AddTargetToMaskGroup(ids[i], group);
				Transform old = new() { Translation = Vector(), Rotation = Turn(), Scale = Vector() };
				Vector3? Of(AnimatedProperty property) => PoseOf(root, groups, node => node.Vectors.TryGetValue((i, property), out var own) ? own : null, s_vectors);
				var turn = PoseOf(root, groups, node => node.Turns.TryGetValue(i, out var own) ? own : null, s_turns);
				_ = turn is null ? still++ : moved++;
				expected.Add((_world.Entity().Set(old).Set(ids[i]).Set(new AnimatedBy { Player = player.ID }), new()
				{
					Translation = Of(AnimatedProperty.Translation) ?? old.Translation,
					Rotation = turn ?? old.Rotation,
					Scale = Of(AnimatedProperty.Scale) ?? old.Scale,
				}));
			}
		}

		Frame(0.5f);

		foreach (var (target, pose) in expected)
		{
			var actual = target.Get<Transform>();
			Assert.True(Vector3.Distance(pose.Translation, actual.Translation) < 1e-4f && Vector3.Distance(pose.Scale, actual.Scale) < 1e-4f && Apart(pose.Rotation, actual.Rotation) < 1e-4f,
				$"expected {pose.Translation} {pose.Rotation} {pose.Scale}, got {actual.Translation} {actual.Rotation} {actual.Scale}");
		}
		// Both happen often enough to mean something.
		Assert.True(moved > 500 && still > 100, $"{moved} moved, {still} left alone");
	}
}
