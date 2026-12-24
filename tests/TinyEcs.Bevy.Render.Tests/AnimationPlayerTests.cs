using System.Numerics;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

public sealed class AnimationPlayerTests
{
	private static readonly AnimationTargetId Id = AnimationTargetId.FromNames("Hips");

	private readonly App _app = new(ThreadingMode.Single);
	private readonly World _world;
	private readonly Assets<AnimationClip> _clips;
	private readonly Assets<AnimationGraph> _graphs;

	public AnimationPlayerTests()
	{
		_app.AddPlugin(new AnimationPlugin());
		_world = _app.GetWorld();
		_clips = _app.GetResource<Assets<AnimationClip>>();
		_graphs = _app.GetResource<Assets<AnimationGraph>>();
	}

	private Handle<AnimationClip> Clip(params AnimationCurve[] curves)
	{
		var clip = new AnimationClip();
		foreach (var curve in curves)
			clip.AddCurve(Id, curve);
		return _clips.Add(clip);
	}

	/// <summary>X from 0 to 1 in 1 second.</summary>
	private Handle<AnimationClip> Ramp() => Clip(AnimationCurve.Translation([0, 1], [Vector3.Zero, Vector3.UnitX]));

	/// <summary>Always there, for 1 second.</summary>
	private Handle<AnimationClip> At(Vector3 place) => Clip(AnimationCurve.Translation([0, 1], [place, place]));

	private Handle<AnimationClip> At(float x) => At(new Vector3(x, 0, 0));

	private EntityView Player(AnimationGraph graph) => _world.Entity().Set(new AnimationPlayer()).Set(new AnimationGraphHandle { Graph = _graphs.Add(graph) });

	private EntityView Target(ulong player) => _world.Entity().Set(new Transform()).Set(Id).Set(new AnimatedBy { Player = player });

	/// <summary>A player of these clips, which plays none of them yet, and what moves by it.</summary>
	private (EntityView Player, EntityView Target, AnimationNodeIndex[] Nodes) Scene(params Handle<AnimationClip>[] clips)
	{
		var player = Player(AnimationGraph.FromClips(clips, out var nodes));
		return (player, Target(player.ID), nodes);
	}

	private void Frame(float seconds)
	{
		_app.GetResource<Time>().Frame = seconds;
		_app.Update();
	}

	private static float X(EntityView entity) => entity.Get<Transform>().Translation.X;

	private static void Close(float expected, float actual) => Assert.InRange(actual, expected - 1e-5f, expected + 1e-5f);

	private static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

	[Fact]
	public void PlayMovesTheTarget()
	{
		var (player, target, nodes) = Scene(Ramp());
		var child = _world.Entity().Set(new Transform());
		_world.AddChild(target.ID, child.ID);
		player.Get<AnimationPlayer>().Play(nodes[0]);

		foreach (var x in new[] { 0.25f, 0.5f })
		{
			Frame(0.25f);
			Close(x, X(target));
			Close(x, child.Get<GlobalTransform>().Translation.X);
		}
	}

	[Fact]
	public void AnimatesAnyTransform()
	{
		var player = Player(AnimationGraph.FromClip(Ramp(), out var node)).Set(new Sprite()).Set(new Transform()).Set(Id);
		player.Set(new AnimatedBy { Player = player.ID });
		player.Get<AnimationPlayer>().Play(node);

		Frame(0.25f);

		Close(0.25f, X(player));
	}

	[Fact]
	public void EndsAndStays()
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]);
		Assert.False(player.Get<AnimationPlayer>().AllFinished);

		for (var i = 0; i < 2; i++)
		{
			Frame(1.5f);
			Assert.Equal((1f, 1f, true, 1), (X(target), active.SeekTime, active.IsFinished, active.Completions));
			Assert.True(player.Get<AnimationPlayer>().AllFinished);
			Assert.True(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
			target.Get<Transform>().Translation.X = 7; // it writes the last pose again
		}

		player.Get<AnimationPlayer>().Stop(nodes[0]);
		Frame(0.25f);
		Assert.Equal(7, X(target));
		Assert.False(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
	}

	public static TheoryData<RepeatAnimation, float, float, float, float, int, bool> Repeating => new()
	{
		{ RepeatAnimation.Forever, 1, 0, 10.25f, 0.25f, 10, false },
		{ RepeatAnimation.Forever, 1, 0, 1, 0, 1, false },
		{ RepeatAnimation.Count(2), 1, 0, 1.5f, 0.5f, 1, false },
		{ RepeatAnimation.Count(2), 1, 0, 2.5f, 1, 2, true },
		{ RepeatAnimation.Count(0), 1, 0, 0.5f, 0, 0, true },
		{ RepeatAnimation.Forever, -1, 0.5f, 0.75f, 0.75f, 1, false },
		{ RepeatAnimation.Forever, -2, 0.5f, 1.5f, 0.5f, 3, false },
		{ RepeatAnimation.Count(2), -1, 0.5f, 9, 0, 2, true },
		{ RepeatAnimation.Never, -1, 0.5f, 0.75f, 0, 1, true },
		{ default, 1, 0, 1, 1, 1, true },
		{ RepeatAnimation.Forever, 1, 0, 1e6f, 0, 1000000, false },
		{ RepeatAnimation.Forever, 1e30f, 0, 1e6f, 0, int.MaxValue, false },
		// 1 + (1 - 2^-30), of which what is left rounds to the end that was counted.
		{ RepeatAnimation.Forever, 1 - 1f / 32768, 1, 1 + 1f / 32768, 0, 1, false },
	};

	[Theory]
	[MemberData(nameof(Repeating))]
	public void Repeats(RepeatAnimation repeat, float speed, float from, float seconds, float x, int completions, bool isFinished)
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).SetRepeat(repeat).SetSpeed(speed).SeekTo(from);

		Frame(seconds);

		Close(x, X(target));
		Assert.Equal((completions, isFinished), (active.Completions, active.IsFinished));
	}

	[Fact]
	public void CountsAreNotNegative() => Assert.Throws<ArgumentOutOfRangeException>(() => RepeatAnimation.Count(-1));

	[Theory]
	[InlineData(0, 1)]
	[InlineData(0.1f, 1)]
	[InlineData(1e6f, 1)]
	[InlineData(1e6f, -1)]
	public void NothingToDivideBy(float seconds, float speed)
	{
		var (player, target, nodes) = Scene(Clip(AnimationCurve.Translation([0], [new(5, 0, 0)])));
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).Repeat().SetSpeed(speed);

		for (var i = 1; i <= 3; i++)
		{
			Frame(seconds);
			Assert.Equal((5f, 0f, i), (X(target), active.SeekTime, active.Completions));
		}
	}

	[Fact]
	public void FrameWithoutTimeCompletesNothing()
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).Repeat();

		Frame(0);

		Assert.Equal((0f, 0), (X(target), active.Completions));
	}

	[Theory]
	[InlineData(float.NaN, 1)]
	[InlineData(float.PositiveInfinity, 1)]
	[InlineData(0.25f, float.NaN)]
	[InlineData(0, float.NegativeInfinity)]
	public void TimeThatIsNoNumberStandsStill(float seconds, float speed)
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).SeekTo(0.5f).SetSpeed(speed);

		Frame(seconds);

		Assert.Equal((0.5f, 0.5f, 0), (X(target), active.SeekTime, active.Completions));
	}

	[Theory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void TimeThatIsNoNumberFadesNothing(float seconds)
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero);
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1));
		Frame(0.25f);

		Frame(seconds);
		Close(0.25f, X(target));
		Frame(0.25f);
		Close(0.5f, X(target));
	}

	[Theory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void FadeThatBeginsWhenTimeIsNoNumberIsAtItsBeginning(float seconds)
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero);
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1));

		Frame(seconds);
		Close(0, X(target));
		Frame(0.25f);
		Close(0.25f, X(target));
	}

	[Fact]
	public void PlayGoesOnAndStartBeginsAnew()
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.25f);

		Assert.Same(active, player.Get<AnimationPlayer>().Play(nodes[0]));
		Assert.Same(active, player.Get<AnimationPlayer>().Animation(nodes[0]));
		Frame(0.25f);
		Close(0.5f, X(target));

		Frame(2);
		Assert.True(active.IsFinished);
		player.Get<AnimationPlayer>().Start(nodes[0]);
		Frame(0.25f);
		Close(0.25f, X(target));
		Assert.Equal((0, false), (active.Completions, active.IsFinished));
	}

	[Theory]
	[InlineData("SeekTo", 1, 1, true)]
	[InlineData("Repeat", 1, 0.25f, false)]
	[InlineData("Replay", 1, 0.25f, false)]
	[InlineData("Repeat", -1, 0.75f, false)]
	[InlineData("Replay", -1, 0, true)] // from time 0 it is at its end at once
	[InlineData("Replay, SeekTo", -1, 0.75f, false)]
	public void WhatIsFinishedGoesOn(string how, float speed, float x, bool isFinished)
	{
		var (player, target, nodes) = Scene(Ramp());
		var end = speed < 0 ? 1 : 0;
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).SetSpeed(speed).SeekTo(end);
		Frame(2);
		Assert.True(active.IsFinished);

		_ = how switch
		{
			"SeekTo" => active.SeekTo(1),
			"Repeat" => active.Repeat(),
			"Replay" => active.Replay(),
			_ => active.Replay().SeekTo(end),
		};
		Frame(0.25f);

		Close(x, X(target));
		Assert.Equal(isFinished, active.IsFinished);
	}

	[Fact]
	public void PauseHoldsAndResumeGoesOn()
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.25f);

		active.Pause();
		Frame(0.25f);
		Assert.True(active.IsPaused);
		Close(0.25f, X(target));

		active.Resume();
		Frame(0.25f);
		Close(0.5f, X(target));

		player.Get<AnimationPlayer>().PauseAll();
		Frame(0.25f);
		Close(0.5f, X(target));

		player.Get<AnimationPlayer>().ResumeAll();
		Frame(0.25f);
		Close(0.75f, X(target));
	}

	[Fact]
	public void SpeedAndSeek()
	{
		var (player, target, nodes) = Scene(Ramp());
		var active = player.Get<AnimationPlayer>().Play(nodes[0]).SetSpeed(2).SeekTo(0.25f);

		Frame(0.25f);

		Close(0.75f, X(target));
		Assert.Equal((2f, 1f, 0.75f), (active.Speed, active.Weight, active.SeekTime));
	}

	[Fact]
	public void BackwardsFromTheEnd()
	{
		var (player, target, nodes) = Scene(Ramp());
		player.Get<AnimationPlayer>().Play(nodes[0]).SetSpeed(-1).SeekTo(1);

		Frame(0);
		Close(1, X(target));
		Frame(0.25f);
		Close(0.75f, X(target));
	}

	[Fact]
	public void WeightsAreRelative()
	{
		var (player, target, nodes) = Scene(At(1), At(3));
		player.Get<AnimationPlayer>().Play(nodes[0]);
		player.Get<AnimationPlayer>().Play(nodes[1]).SetWeight(3);

		Frame(0.1f);

		Close((1 * 1 + 3 * 3) / 4f, X(target));
	}

	[Fact]
	public void NestedWeights()
	{
		var graph = new AnimationGraph();
		var blend = graph.AddBlend(0.5f, graph.Root);
		AnimationNodeIndex[] nodes = [graph.AddClip(At(0), 1, blend), graph.AddClip(At(2), 1, blend), graph.AddClip(At(5), 0.5f, graph.Root)];
		var player = Player(graph);
		var target = Target(player.ID);
		foreach (var node in nodes)
			player.Get<AnimationPlayer>().Play(node);

		Frame(0.1f);
		Close(0.5f * (0 + 2) / 2 + 0.5f * 5, X(target));

		// A blend of which nothing plays has no part in it.
		player.Get<AnimationPlayer>().Stop(nodes[0]);
		player.Get<AnimationPlayer>().Stop(nodes[1]);
		Frame(0.1f);
		Close(5, X(target));
	}

	[Fact]
	public void PropertyOfOneClipIsWhole()
	{
		var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1);
		var (player, target, nodes) = Scene(
			Clip(AnimationCurve.Translation([0], [new(2, 0, 0)]), AnimationCurve.Rotation([0], [Quaternion.Identity])),
			Clip(AnimationCurve.Scale([0], [new(3)]), AnimationCurve.Rotation([0], [-turned])));
		foreach (var node in nodes)
			player.Get<AnimationPlayer>().Play(node);

		Frame(0.1f);

		var transform = target.Get<Transform>();
		Close(new Vector3(2, 0, 0), transform.Translation);
		Close(new Vector3(3), transform.Scale);
		// Halfway, and the short way round.
		Assert.InRange(MathF.Abs(Quaternion.Dot(Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f), transform.Rotation)), 0.99999f, 1.00001f);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(-1)]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void WeightZeroLeavesItAlone(float weight)
	{
		var graph = new AnimationGraph();
		var blend = graph.AddBlend(weight, graph.Root);
		AnimationNodeIndex byHand = graph.AddClip(At(1), 1, graph.Root), inGraph = graph.AddClip(At(2), weight, graph.Root),
			below = graph.AddClip(At(3), 1, blend), right = graph.AddClip(At(4), 1, graph.Root);
		var player = Player(graph);
		var target = Target(player.ID);
		target.Get<Transform>().Translation.X = 7;
		player.Get<AnimationPlayer>().Play(byHand).SetWeight(weight);
		// Both below 0 are not above it together.
		player.Get<AnimationPlayer>().Play(inGraph).SetWeight(weight);
		var active = player.Get<AnimationPlayer>().Play(below);

		Frame(0.25f);
		Assert.Equal((7f, 0.25f), (X(target), active.SeekTime));

		player.Get<AnimationPlayer>().Play(right);
		Frame(0.25f);
		Assert.Equal(4, X(target));
	}

	[Fact]
	public void FadesAsBevy()
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero).Repeat();
		Frame(0.25f);
		Close(0, X(target));

		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1)).Repeat();
		for (var i = 1; i <= 4; i++)
		{
			Assert.True(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
			Frame(0.25f);
			Close(i * 0.25f, X(target));
		}
		Assert.False(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
		Assert.Equal(1, player.Get<AnimationPlayer>().Animation(nodes[1])!.Weight);
	}

	[Fact]
	public void ThirdFadeWhileFading()
	{
		// Each stands on an axis of its own, so where the target is are the weights.
		var (player, target, nodes) = Scene(At(Vector3.UnitX), At(Vector3.UnitY), At(Vector3.UnitZ));
		player.Set(new AnimationTransitions());
		void Play(int node, float seconds) => player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[node], TimeSpan.FromSeconds(seconds)).Repeat();
		Play(0, 0);
		Play(1, 1);
		Frame(0.2f);
		Frame(0.2f);
		float a = 1 - 0.4f, b = 1 - a;
		Close(new Vector3(a, b, 0), target.Get<Transform>().Translation);

		Play(2, 2);
		for (var i = 0; i < 6; i++)
		{
			Frame(0.2f);
			a = MathF.Max(a - 0.2f / 1, 0);
			b = MathF.Max(b - 0.2f / 2, 0);
			// The newest first: what it leaves is for those before.
			var y = b;
			var x = a * (1 - y);
			Close(new Vector3(x, y, 1 - y - x), target.Get<Transform>().Translation);
		}
		Assert.Equal([false, false, true], nodes.Select(node => player.Get<AnimationPlayer>().IsPlaying(node)));
	}

	[Fact]
	public void BackToWhatFadesOut()
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		void Play(int node) => player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[node], TimeSpan.FromSeconds(1)).Repeat();
		Play(0);
		Play(1);
		Frame(0.25f);
		Play(0);
		// From what it had, 0.25, down by a quarter.
		Frame(0.25f);
		Close(0, X(target));
		Assert.True(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
		Assert.False(player.Get<AnimationPlayer>().IsPlaying(nodes[1]));

		// The same once more begins anew and fades nothing.
		Play(0);
		Frame(0.25f);
		Assert.Equal((1f, 0.25f), (player.Get<AnimationPlayer>().Animation(nodes[0])!.Weight, player.Get<AnimationPlayer>().Animation(nodes[0])!.SeekTime));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(0.25f)]
	public void ZeroDurationSwitchesAtOnce(float seconds)
	{
		var (player, target, nodes) = Scene(At(0), At(1), At(2));
		player.Set(new AnimationTransitions());
		void Play(int node, float duration) => player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[node], TimeSpan.FromSeconds(duration));
		Play(0, 0);
		Play(1, 1); // still going on
		Frame(0.25f);
		Play(2, 0);

		Frame(seconds);

		Assert.Equal(2, X(target));
		Assert.Equal([false, false, true], nodes.Select(node => player.Get<AnimationPlayer>().IsPlaying(node)));
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	[InlineData(false, float.PositiveInfinity)]
	public void WhatHasNoWeightToLoseIsStoppedAtOnce(bool isPaused, float weight)
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		var old = player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero);
		Frame(0.25f);
		old.SetWeight(weight);
		if (isPaused)
			old.Pause();
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1));

		Assert.False(player.Get<AnimationPlayer>().IsPlaying(nodes[0]));
		Frame(0.25f);
		Assert.Equal(1, X(target));
	}

	[Fact]
	public void WhatThePlayerStartedPlaysOn()
	{
		var (player, target, nodes) = Scene(At(0), At(1));
		player.Set(new AnimationTransitions());
		var a = player.Get<AnimationPlayer>().Play(nodes[0]).Repeat();
		var b = player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1)).Repeat();

		for (var i = 0; i < 6; i++)
			Frame(0.25f);

		Assert.Equal((1f, 1f), (a.Weight, b.Weight));
		Close(0.5f, X(target));
	}

	[Fact]
	public void OneValueForManyEntities()
	{
		var graph = AnimationGraph.FromClip(Ramp(), out var node);
		var handle = new AnimationGraphHandle { Graph = _graphs.Add(graph) };
		AnimationPlayer one = new();
		one.Play(node).Repeat();
		var players = Enumerable.Range(0, 3).Select(_ => _world.Entity().Set(one).Set(handle)).ToArray();
		var targets = players.Select(player => Target(player.ID)).ToArray();

		Frame(0.25f);
		Assert.All(targets, target => Close(0.25f, X(target)));

		players[1].Get<AnimationPlayer>().Animation(node)!.Pause();
		Frame(0.25f);
		Assert.Equal([0.5f, 0.25f, 0.5f], targets.Select(X));

		players[0].Delete();
		Frame(0.25f);
		Assert.Equal([0.5f, 0.25f, 0.75f], targets.Select(X));
	}

	public static IEnumerable<object[]> InTheFrameOfTheSpawn => from what in new[] { "seek", "speed", "play", "fade" } from how in new[] { "by commands", "directly", "in place of others" } select (object[])[what, how];

	[Theory]
	[MemberData(nameof(InTheFrameOfTheSpawn))]
	public void OneValueIsChangedForEachInTheFrameOfTheSpawn(string what, string how)
	{
		var graph = AnimationGraph.FromClips([Clip(AnimationCurve.Translation([0, 8], [Vector3.Zero, new(8, 0, 0)])), At(10), At(11), At(12), At(13)], out var nodes);
		var handle = new AnimationGraphHandle { Graph = _graphs.Add(graph) };
		AnimationPlayer player = new();
		AnimationTransitions transitions = new();
		var active = transitions.Play(ref player, nodes[0], TimeSpan.Zero).Repeat();
		List<ulong> players = [];
		var isFirst = true;
		if (how == "by commands")
			_app.AddSystem((Commands commands) =>
			{
				for (var i = 0; isFirst && i < 4; i++)
					players.Add(commands.Spawn().Insert(player).Insert(transitions).Insert(handle).Id);
			}).InStage(Stage.First).Build();
		else
			players.AddRange(Enumerable.Range(0, 4).Select(_ => _world.Entity().Set(handle).ID));
		if (how == "in place of others")
		{
			players.ForEach(id => _world.Entity(id).Set(new AnimationPlayer()).Set(new AnimationTransitions()));
			Frame(0);
		}
		if (how != "by commands")
			players.ForEach(id => _world.Entity(id).Set(player).Set(transitions));
		_app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>> all) =>
		{
			for (var i = 0; isFirst && i < 4; i++)
			{
				var (_, own, fades) = all.Get(players[i]);
				switch (what)
				{
					case "seek": own.Ref.Animation(nodes[0])!.SeekTo(i * 2); break;
					case "speed": own.Ref.Animation(nodes[0])!.SetSpeed(i); break;
					case "play":
						own.Ref.StopAll();
						own.Ref.Play(nodes[1 + i]);
						break;
					case "fade": fades.Ref.Play(ref own.Ref, nodes[1 + i], TimeSpan.FromSeconds(1)).Repeat(); break;
				}
			}
			isFirst = false;
		}).InStage(Stage.Update).Build();
		_app.AddSystem((Commands commands) =>
		{
			for (var i = 0; isFirst && i < 4; i++)
				commands.Spawn().Insert(new Transform()).Insert(Id).Insert(new AnimatedBy { Player = players[i] });
		}).InStage(Stage.PreUpdate).Build();

		Frame(0.5f);

		var targets = players.Select(id => Assert.Single(Targets(), target => target.Get<AnimatedBy>().Player == id)).ToArray();
		for (var i = 0; i < 4; i++)
			Close(what switch { "seek" => i * 2 + 0.5f, "speed" => i * 0.5f, "play" => 10 + i, _ => (0.5f + 10 + i) / 2 }, X(targets[i]));
		// What the first plays is still what was started before the spawn.
		Assert.Equal(what != "play", _world.Get<AnimationPlayer>(players[0]).Animation(nodes[0]) == active);
	}

	private EntityView[] Targets()
	{
		List<EntityView> found = [];
		foreach (var (entity, _) in _world.Query<Data<AnimatedBy>>())
			found.Add(_world.Entity(entity.Ref));
		return [.. found];
	}

	[Fact]
	public void ObserversOfAnInsertedPlayerSeeItsOwnState()
	{
		var graph = AnimationGraph.FromClip(Ramp(), out var node);
		AnimationPlayer value = new();
		value.Play(node);
		List<ActiveAnimation> seen = [];
		_app.AddObserver<OnAdd<AnimationPlayer>>(trigger => seen.Add(_world.Get<AnimationPlayer>(trigger.EntityId).Animation(node)!));

		_world.Entity().Set(value);
		_world.Entity().Set(value);
		Frame(0);

		Assert.Equal(2, seen.Distinct().Count());
	}

	[Fact]
	public void WhatIsGoneAgainInTheSameFlushOwnsNothing()
	{
		var app = new App(ThreadingMode.Single);
		var world = app.GetWorld();
		// Before those of the plugin: these are gone when it comes to them.
		app.AddObserver<OnInsert<Sprite>>(trigger => world.Delete(trigger.EntityId));
		app.AddObserver<OnAdd<AnimationPlayer>>(trigger =>
		{
			if (world.Has<AnimatedBy>(trigger.EntityId))
				world.Delete(trigger.EntityId);
			else if (world.Has<AnimationTargetId>(trigger.EntityId))
				world.Unset<AnimationPlayer>(trigger.EntityId);
		});
		app.AddPlugin(new AnimationPlugin());
		AnimationPlayer value = new();
		var active = value.Play(new(1));

		world.Entity().Set(value).Delete();
		world.Entity().Set(value).Unset<AnimationPlayer>();
		world.Entity().Set(new AnimatedBy()).Set(value);
		world.Entity().Set(Id).Set(value);
		var stays = world.Entity().Set(value);
		var next = world.Entity().Set(value);
		app.Update();

		Assert.Same(active, stays.Get<AnimationPlayer>().Animation(new(1)));
		Assert.NotSame(active, next.Get<AnimationPlayer>().Animation(new(1)));

		// Its own value once more changes nothing, that of another gives a copy.
		var own = next.Get<AnimationPlayer>().Animation(new(1));
		stays.Set(value);
		next.Set(next.Get<AnimationPlayer>());
		app.Update();
		Assert.Same(active, stays.Get<AnimationPlayer>().Animation(new(1)));
		Assert.Same(own, next.Get<AnimationPlayer>().Animation(new(1)));
		next.Set(value);
		app.Update();
		Assert.Same(active, stays.Get<AnimationPlayer>().Animation(new(1)));
		Assert.NotSame(active, next.Get<AnimationPlayer>().Animation(new(1)));
	}

	[Fact]
	public void ValueWrittenInPlaceIsOwnedInTheFrame()
	{
		var (first, _, nodes) = Scene(Ramp(), Ramp());
		first.Set(new AnimationTransitions());
		first.Get<AnimationTransitions>().Play(ref first.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero);
		var second = _world.Entity().Set(new AnimationPlayer()).Set(new AnimationTransitions());
		Frame(0);

		// No observer sees this.
		second.Get<AnimationPlayer>() = first.Get<AnimationPlayer>();
		second.Get<AnimationTransitions>() = first.Get<AnimationTransitions>();
		Frame(0);

		second.Get<AnimationTransitions>().Play(ref second.Get<AnimationPlayer>(), nodes[1], TimeSpan.Zero);
		Assert.Equal((true, false), (first.Get<AnimationPlayer>().IsPlaying(nodes[0]), second.Get<AnimationPlayer>().IsPlaying(nodes[0])));
		first.Get<AnimationTransitions>().Play(ref first.Get<AnimationPlayer>(), nodes[1], TimeSpan.Zero);
		Assert.False(first.Get<AnimationPlayer>().IsPlaying(nodes[0]));
	}

	[Fact]
	public void OwnerThatIsGoneLeavesItsState()
	{
		var graph = AnimationGraph.FromClip(Ramp(), out var node);
		var handle = new AnimationGraphHandle { Graph = _graphs.Add(graph) };
		var first = _world.Entity().Set(new AnimationPlayer()).Set(handle);
		var active = first.Get<AnimationPlayer>().Play(node);
		Frame(0.25f);
		var value = first.Get<AnimationPlayer>();

		// Beside the first it is a copy, which goes on from where that is.
		var second = _world.Entity().Set(value).Set(handle);
		Frame(0.25f);
		Assert.NotSame(active, second.Get<AnimationPlayer>().Animation(node));
		Assert.Equal((0.5f, 0.5f), (active.SeekTime, second.Get<AnimationPlayer>().Animation(node)!.SeekTime));

		// Without it, it is that state itself, whether the entity is gone or only its player.
		first.Unset<AnimationPlayer>();
		var third = _world.Entity().Set(value).Set(handle);
		Frame(0.25f);
		Assert.Same(active, third.Get<AnimationPlayer>().Animation(node));
		third.Delete();
		var fourth = _world.Entity().Set(value).Set(handle);
		Frame(0.125f);
		Assert.Same(active, fourth.Get<AnimationPlayer>().Animation(node));
		Assert.Equal(0.875f, active.SeekTime);

		// Or has another one.
		fourth.Set(new AnimationPlayer());
		var fifth = _world.Entity().Set(value).Set(handle);
		Frame(0.0625f);
		Assert.Same(active, fifth.Get<AnimationPlayer>().Animation(node));
	}

	[Fact]
	public void OneTransitionForManyEntities()
	{
		var graph = AnimationGraph.FromClips([At(0), At(1)], out var nodes);
		AnimationPlayer player = new();
		AnimationTransitions transitions = new();
		transitions.Play(ref player, nodes[0], TimeSpan.Zero).Repeat();
		transitions.Play(ref player, nodes[1], TimeSpan.FromSeconds(1)).Repeat();
		var handle = new AnimationGraphHandle { Graph = _graphs.Add(graph) };
		var players = Enumerable.Range(0, 3).Select(_ => _world.Entity().Set(player).Set(transitions).Set(handle)).ToArray();
		var targets = players.Select(entity => Target(entity.ID)).ToArray();

		for (var i = 1; i <= 4; i++)
		{
			Frame(0.25f);
			Assert.All(targets, target => Close(i * 0.25f, X(target)));
		}

		players[1].Get<AnimationTransitions>().Play(ref players[1].Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero);
		Frame(0.25f);
		Assert.Equal([1f, 0, 1], targets.Select(X));
	}

	[Theory]
	[InlineData("no graph handle")]
	[InlineData("graph removed")]
	[InlineData("clip removed")]
	[InlineData("node of another graph")]
	[InlineData("player taken off")]
	[InlineData("player despawned")]
	[InlineData("id given to another")]
	[InlineData("target of nothing")]
	public void MissingThingsMoveNothing(string missing)
	{
		var clip = Ramp();
		var (player, target, nodes) = Scene(clip);
		player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.25f);
		Close(0.25f, X(target));

		var id = player.ID;
		switch (missing)
		{
			case "no graph handle": player.Unset<AnimationGraphHandle>(); break;
			case "graph removed": _graphs.Remove(player.Get<AnimationGraphHandle>().Graph); break;
			case "clip removed": _clips.Remove(clip); break;
			case "node of another graph":
				player.Get<AnimationPlayer>().StopAll();
				player.Get<AnimationPlayer>().Play(new(9));
				player.Get<AnimationPlayer>().Play(new(-1));
				break;
			case "player taken off": player.Unset<AnimationPlayer>(); break;
			case "player despawned": player.Delete(); break;
			case "id given to another":
				player.Delete();
				var other = _world.Entity().Set(new Transform());
				Assert.Equal((uint)id, (uint)other.ID);
				break;
			case "target of nothing": target.Set(new AnimatedBy()); break;
		}

		target.Get<Transform>().Translation.X = 7;
		Frame(0.25f);
		Frame(0.25f);
		Assert.Equal(7, X(target));
	}

	[Fact]
	public void PluginKeepsTheClockThatIsThere()
	{
		var time = new Time();
		var app = new App(ThreadingMode.Single);
		app.AddResource(time);
		app.AddPlugin(new AnimationPlugin());

		Assert.Same(time, app.GetResource<Time>());
		Assert.True(app.IsPluginAdded<TransformPlugin>());
		Assert.Empty(app.FindAmbiguities());
	}

	[Fact]
	public void SystemsKnowWhatTheyTouch()
	{
		_app.AddSystem((Query<Data<AnimationPlayer>> _) => { }).InStage(Stage.PostUpdate).Build();
		_app.AddSystem((Query<Data<AnimationGraphHandle>> _) => { }).InStage(Stage.PostUpdate).Build();
		_app.AddSystem((Query<Data<AnimatedBy>> _) => { }).InStage(Stage.PostUpdate).Build();
		_app.AddSystem((ResMut<Assets<AnimationGraph>> _) => { }).InStage(Stage.PostUpdate).Build();
		_app.AddSystem((ResMut<Assets<AnimationClip>> _) => { }).InStage(Stage.PostUpdate).Build();

		// How many of the three systems have to do with each.
		var conflicts = _app.FindAmbiguities().SelectMany(found => found.Conflicts).ToLookup(type => type);
		int Of<T>() => conflicts[typeof(T)].Count();
		Assert.Equal((3, 1, 1, 1, 2), (Of<AnimationPlayer>(), Of<AnimationGraphHandle>(), Of<AnimatedBy>(), Of<Assets<AnimationGraph>>(), Of<Assets<AnimationClip>>()));
		Assert.Equal(5, conflicts.Count);
	}
}
