using System.Numerics;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Curves that move <see cref="MorphWeights"/>. All frames stop at 0.5 s of the clips.</summary>
public sealed class AnimationWeightsTests : AnimationScene
{
	/// <summary>Always there, for 1 second.</summary>
	private Handle<AnimationClip> At(params float[] weights) => Ramp(weights, weights);

	/// <summary>From the one to the other in 1 second.</summary>
	private Handle<AnimationClip> Ramp(float[] from, float[] to) => Clip(AnimationCurve.Weights([0, 1], [.. from, .. to], from.Length));

	private Handle<AnimationClip> Ramp(float from, float to) => Ramp([from], [to]);

	private Handle<AnimationClip> RelativeTo(Handle<AnimationClip> clip, Handle<AnimationClip> reference)
	{
		Assert.True(_clips.TryGet(clip, out var own) & _clips.TryGet(reference, out var other));
		return _clips.Add(own.RelativeTo(other));
	}

	/// <summary>What the weights are that begin as <paramref name="start"/>, by a new player of these nodes, half a second after its start.</summary>
	private float[] Played(AnimationGraph graph, float[] start, params AnimationNodeIndex[] nodes)
	{
		var player = Player(graph);
		foreach (var node in nodes)
			player.Get<AnimationPlayer>().Play(node);
		var target = Target(player.ID).Set(new MorphWeights(start));
		Frame(0.5f);
		return Of(target);
	}

	/// <summary>The same for one clip alone.</summary>
	private float[] Played(Handle<AnimationClip> clip, params float[] start) => Played(AnimationGraph.FromClip(clip, out var node), start, node);

	/// <summary>The weights of an entity where the clips after the first are added to it.</summary>
	private float[] Sum(float[] start, Handle<AnimationClip>? stands, params (Handle<AnimationClip> Clip, float Weight)[] added)
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		// One that does not play leaves its place empty.
		var first = graph.AddClip(stands ?? At(100), 1, both);
		var nodes = added.Select(one => graph.AddClip(one.Clip, one.Weight, both)).ToArray();
		return Played(graph, start, stands is null ? nodes : [first, .. nodes]);
	}

	private static float[] Of(EntityView entity) => entity.Get<MorphWeights>().Weights.ToArray();

	private static void Close(float[] expected, float[] actual, float by = 1e-5f)
		=> Assert.True(expected.Length == actual.Length && expected.Zip(actual).All(pair => MathF.Abs(pair.First - pair.Second) < by),
			$"expected {string.Join(", ", expected)}, got {string.Join(", ", actual)}");

	[Theory]
	[InlineData(Interpolation.Linear, new float[] { 0, 1, 1, 3 }, 0.5f, 2)]
	[InlineData(Interpolation.Step, new float[] { 0, 1, 1, 3 }, 0, 1)]
	[InlineData(Interpolation.CubicSpline, new float[] { 0, 0, 0, 1, 4, 0, 0, 0, 1, 3, 0, 0 }, 1, 2)]
	public void EachInterpolation(Interpolation interpolation, float[] values, float first, float second)
		=> Close([first, second], Played(Clip(AnimationCurve.Weights([0, 1], values, 2, interpolation)), 7, 7));

	[Theory]
	[InlineData(Interpolation.Linear)]
	[InlineData(Interpolation.CubicSpline)]
	public void HoldsBeforeAndAfter(Interpolation interpolation)
	{
		float[] Values(params float[][] keys) => [.. keys.SelectMany(key => interpolation == Interpolation.CubicSpline ? [50, 50, .. key, 50, 50] : key)];
		foreach (var (times, values, seconds, expected) in new (float[], float[], float, float[])[]
		{
			([0.25f, 0.75f], Values([1, 2], [3, 4]), 0, [1, 2]),
			([0.25f, 0.75f], Values([1, 2], [3, 4]), 1, [3, 4]),
			([0.25f], Values([1, 2]), 0, [1, 2]),
			([0.25f], Values([1, 2]), 0.25f, [1, 2]),
			([0.25f], Values([1, 2]), 1, [1, 2]),
		})
		{
			var clip = new AnimationClip();
			clip.AddCurve(Id, AnimationCurve.Weights(times, values, 2, interpolation));
			clip.Duration = 2;
			var (player, target, nodes) = Scene(_clips.Add(clip));
			target.Set(new MorphWeights(7, 7));
			player.Get<AnimationPlayer>().Play(nodes[0]).SeekTo(seconds);
			Frame(0);
			Close(expected, Of(target));
		}
	}

	[Fact]
	public void WhatIsTooLargeIsFinite()
		=> Close([float.MaxValue, 2], Played(Clip(AnimationCurve.Weights([0, 1], [0, 0, float.MaxValue, 2, float.MaxValue, 0, 0, 0, float.MaxValue, 2, 0, 0], 2, Interpolation.CubicSpline)), 7, 7));

	[Fact]
	public void FadesWeightByWeight()
	{
		var graph = new AnimationGraph();
		Close([0.75f, 1], Played(graph, [7, 7], graph.AddClip(At(0, 1), 1, graph.Root), graph.AddClip(At(1, 1), 3, graph.Root)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ShorterOneCountsAsZero(bool isLongerFirst)
	{
		Handle<AnimationClip>[] clips = [At(1, 1), At(1, 1, 1)];
		var graph = AnimationGraph.FromClips(isLongerFirst ? [clips[1], clips[0]] : clips, out var nodes);
		Close([1, 1, 0.5f], Played(graph, [7, 7, 7], nodes));
	}

	[Fact]
	public void MoreAndFewerThanTheEntityHas()
	{
		Close([1, 2], Played(At(1, 2, 3), 7, 7));
		Close([1, 2, 7], Played(At(1, 2), 7, 7, 7));
	}

	[Fact]
	public void EntityWithoutWeights()
	{
		var clip = Clip(AnimationCurve.Weights([0], [1], 1), AnimationCurve.Translation([0], [Vector3.UnitX]));
		var (player, without, nodes) = Scene(clip);
		var empty = Target(player.ID).Set(default(MorphWeights));
		player.Get<AnimationPlayer>().Play(nodes[0]);

		Frame(0.5f);

		Assert.Equal((1f, 1f), (X(without), X(empty)));
		Assert.False(without.Has<MorphWeights>());
		Assert.Empty(Of(empty));
	}

	[Fact]
	public void Masked()
	{
		var graph = AnimationGraph.FromClips([At(0.2f), At(1)], out var nodes);
		graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(nodes[1], 5);
		Close([0.2f], Played(graph, [7], nodes));
		graph.SetMask(nodes[0], 5);
		Close([7], Played(graph, [7], nodes));
	}

	[Fact]
	public void Added()
	{
		Close([0.45f], Sum([7], At(0.2f), (Ramp(0, 1), 0.5f)));
		Close([0.95f], Sum([7], At(0.2f), (RelativeTo(At(1), At(0.25f)), 1)));
	}

	[Fact]
	public void AddedAloneIsItself()
	{
		Close([0.4f], Sum([7], null, (Ramp(0.2f, 0.6f), 1)));
		Close([0.3f], Sum([7], null, (Ramp(0.2f, 0.6f), 0.5f)));
	}

	[Fact]
	public void AddedOfOtherLengths()
	{
		var two = Ramp([0, 0.2f], [1, 0.6f]);
		Close([0.2f + 0.5f, 0.4f, 7], Sum([7, 7, 7], At(0.2f), (two, 1)));
		// What is added beside it and has no second weight does not count there either.
		Close([0.2f + 0.5f + 0.5f, 0.4f, 7], Sum([7, 7, 7], At(0.2f), (Ramp(0, 1), 1), (two, 1)));
		Close([0.2f + 0.5f + 0.5f, 0.4f, 7], Sum([7, 7, 7], At(0.2f), (two, 1), (Ramp(0, 1), 1)));
	}

	[Fact]
	public void ReferenceOfOtherLengths()
	{
		var clip = Ramp([0.1f, 0.2f], [1, 0.6f]);
		// Where the reference has no weight, the first key counts, as for a property that it does not move.
		Close([1 + 0.55f - 0.25f, 1 + 0.4f - 0.2f], Sum([7, 7], At(1, 1), (RelativeTo(clip, At(0.25f)), 1)));
		Close([1 + 0.55f - 0.25f, 1 + 0.4f - 0.3f], Sum([7, 7], At(1, 1), (RelativeTo(clip, At(0.25f, 0.3f, 9)), 1)));
	}

	[Fact]
	public void BesideATransform()
	{
		var (player, target, nodes) = Scene(Clip(AnimationCurve.Translation([0, 1], [Vector3.Zero, Vector3.UnitX]), AnimationCurve.Weights([0, 1], [0, 1, 1, 3], 2)));
		target.Set(new MorphWeights(7, 7));
		player.Get<AnimationPlayer>().Play(nodes[0]);

		Frame(0.5f);

		Close(0.5f, X(target));
		Close([0.5f, 2], Of(target));
	}

	// After the plugin separated them, and before the parts write.
	[Fact]
	public void OneValueWrittenInPlaceRightBefore()
	{
		var (first, a, nodes) = Scene(At(1));
		var (second, b, others) = Scene(At(2));
		first.Get<AnimationPlayer>().Play(nodes[0]);
		second.Get<AnimationPlayer>().Play(others[0]);
		a.Set(new MorphWeights(7));
		b.Set(new MorphWeights(7));
		_app.AddSystem((Query<Data<MorphWeights>> all) =>
		{
			var (_, from) = all.Get(a.ID);
			var (_, to) = all.Get(b.ID);
			to.Ref = from.Ref;
		}).InStage(Stage.PostUpdate).After(MorphWeightsPlugin.Separated).Before(AnimationSystems.Animate).Build();

		Frame(0.5f);

		Assert.Equal((1f, 2f), (a.Get<MorphWeights>()[0], b.Get<MorphWeights>()[0]));
	}

	public static TheoryData<string, Action> NoCurves => new()
	{
		{ "count", () => AnimationCurve.Weights([0], [], 0) },
		{ "count", () => AnimationCurve.Weights([0], [1], -1) },
		{ "3 value", () => AnimationCurve.Weights([0, 1], [1, 2, 3], 2) },
		{ "2 value", () => AnimationCurve.Weights([0], [1, 2], 2, Interpolation.CubicSpline) },
		{ "2 value", () => AnimationCurve.Weights([0], [1, 2], int.MaxValue, Interpolation.CubicSpline) },
		{ "The value of key 1 of a Weights curve is not finite: NaN", () => AnimationCurve.Weights([0, 1], [1, 2, 3, float.NaN], 2) },
		{ "The in-tangent of key 0", () => AnimationCurve.Weights([0], [1, float.NaN, 1, 1, 1, 1], 2, Interpolation.CubicSpline) },
		{ "The value of key 0", () => AnimationCurve.Weights([0], [1, 1, float.NaN, 1, 1, 1], 2, Interpolation.CubicSpline) },
		{ "The out-tangent of key 0", () => AnimationCurve.Weights([0], [1, 1, 1, 1, float.NaN, 1], 2, Interpolation.CubicSpline) },
		{ "no keys", () => AnimationCurve.Weights([], [], 1) },
		{ "key 1", () => AnimationCurve.Weights([1, 1], [1, 1], 1) },
		{ "values", () => AnimationCurve.Weights([0], null!, 1) },
	};

	[Theory]
	[MemberData(nameof(NoCurves))]
	public void RefusesWrongCurves(string says, Action make)
		=> Assert.Contains(says, Assert.ThrowsAny<ArgumentException>(make).Message);

	[Fact]
	public void TwoCurvesOfOneTarget()
	{
		var clip = new AnimationClip();
		clip.AddCurve(Id, AnimationCurve.Weights([1], [1], 1));

		Assert.Throws<ArgumentException>(() => clip.AddCurve(Id, AnimationCurve.Weights([9], [1, 1], 2)));
		Assert.Equal(1, clip.Duration);
		Close([1], Played(_clips.Add(clip), 7));
	}

	/// <summary>A node of a random graph, with the values of its curve at 0.5 s and what is taken away from them when it is added; null without a curve.</summary>
	private sealed record Node(string Kind, float Weight, bool IsMasked, (float[] Values, float[] From)? Curve, Node[] Below);

	// One weight by itself. What moves the weights but not this one counts as 0 in a mix, and not at all in a sum.
	private static (float? Value, bool Moves) PoseOf(Node node, int weight)
	{
		if (node.IsMasked || node.Weight == 0)
			return default;
		if (node.Kind == "clip")
			return node.Curve is { } own ? (weight < own.Values.Length ? own.Values[weight] : null, true) : default;
		if (node.Kind == "blend")
		{
			var all = node.Below.Select(below => (Of: PoseOf(below, weight), below.Weight)).Where(one => one.Of.Moves).ToArray();
			return (Mix(all.Select(one => (one.Of.Value, one.Weight))), all.Length > 0);
		}
		var stands = node.Below.Length == 0 ? default : PoseOf(node.Below[0], weight);
		var added = node.Below.Skip(1).Select(below => (Of: DifferenceOf(below, weight), below.Weight)).Where(one => one.Of.Moves).ToArray();
		var here = added.Where(one => one.Of.By is not null).ToArray();
		return ((stands.Value ?? Mix(here.Select(one => (one.Of.From, one.Weight)))) + here.Sum(one => one.Of.By * one.Weight), stands.Moves || added.Length > 0);
	}

	private static (float? By, float? From, bool Moves) DifferenceOf(Node node, int weight)
	{
		if (node.IsMasked || node.Weight == 0)
			return default;
		if (node.Kind == "clip")
		{
			if (node.Curve is not { } own)
				return default;
			return weight < own.Values.Length ? (own.Values[weight] - own.From[weight], own.From[weight], true) : (null, null, true);
		}
		var all = node.Below.Select(below => (Of: DifferenceOf(below, weight), below.Weight)).Where(one => one.Of.Moves).ToArray();
		if (node.Kind == "blend")
			return (Mix(all.Select(one => (one.Of.By, one.Weight))), Mix(all.Select(one => (one.Of.From, one.Weight))), all.Length > 0);
		var here = all.Where(one => one.Of.By is not null).ToArray();
		return (here.Length == 0 ? null : here.Sum(one => one.Of.By * one.Weight), Mix(here.Select(one => (one.Of.From, one.Weight))), all.Length > 0);
	}

	private static float? Mix(IEnumerable<(float? Value, float Weight)> all)
		=> all.Any(one => one.Value is not null) ? all.Sum(one => (one.Value ?? 0) * one.Weight) / all.Sum(one => one.Weight) : null;

	[Fact]
	public void AgreesWithAPlainFormula()
	{
		var random = new Random(4);
		float[] Any(int count) => [.. Enumerable.Range(0, count).Select(_ => random.NextSingle() * 2 - 1)];

		Node AnyNode(int depth)
		{
			var kind = depth == 4 || random.Next(2) == 0 ? "clip" : random.Next(2) == 0 ? "blend" : "additive";
			var count = random.Next(1, 7);
			return new(kind, random.Next(6) == 0 ? 0 : 0.1f + random.NextSingle(), random.Next(8) == 0, random.Next(5) == 0 ? null : (Any(count), Any(count)),
				kind == "clip" ? [] : [.. Enumerable.Range(0, random.Next(5)).Select(_ => AnyNode(depth + 1))]);
		}

		var expected = new List<(EntityView Target, float[] Weights)>();
		int moved = 0, still = 0;
		for (var g = 0; g < 300; g++)
		{
			var root = new Node("blend", 1, false, null, [.. Enumerable.Range(0, 3).Select(_ => AnyNode(1))]);
			var graph = new AnimationGraph();
			graph.AddTargetToMaskGroup(Id, 5);
			var player = Player(graph);
			void Build(Node node, AnimationNodeIndex parent)
			{
				AnimationNodeIndex index;
				if (node.Kind == "clip")
				{
					var clip = new AnimationClip();
					if (node.Curve is var (values, from))
					{
						// By the first key, or by another clip.
						var isRelative = random.Next(2) == 0;
						clip.AddCurve(Id, AnimationCurve.Weights([0, 0.5f, 1], [.. isRelative ? Any(from.Length) : from, .. values, .. Any(from.Length)], from.Length));
						if (isRelative)
						{
							var reference = new AnimationClip();
							reference.AddCurve(Id, AnimationCurve.Weights([0], from, from.Length));
							clip = clip.RelativeTo(reference);
						}
					}
					clip.Duration = 1;
					index = graph.AddClip(_clips.Add(clip), node.Weight, parent);
					player.Get<AnimationPlayer>().Play(index);
				}
				else
					index = node.Kind == "blend" ? graph.AddBlend(node.Weight, parent) : graph.AddAdditiveBlend(node.Weight, parent);
				if (node.IsMasked)
					graph.SetMask(index, 5);
				foreach (var below in node.Below)
					Build(below, index);
			}
			foreach (var node in root.Below)
				Build(node, graph.Root);

			var old = Any(random.Next(1, 7));
			var pose = Enumerable.Range(0, old.Length).Select(weight => PoseOf(root, weight).Value).ToArray();
			moved += pose.Count(weight => weight is not null);
			still += pose.Count(weight => weight is null);
			expected.Add((Target(player.ID).Set(new MorphWeights(old)), [.. pose.Zip(old, (own, before) => own ?? before)]));
		}

		Frame(0.5f);

		Assert.All(expected, one => Close(one.Weights, Of(one.Target), 1e-4f));
		// Both happen often enough to mean something.
		Assert.True(moved > 500 && still > 100, $"{moved} moved, {still} left alone");
	}
}
