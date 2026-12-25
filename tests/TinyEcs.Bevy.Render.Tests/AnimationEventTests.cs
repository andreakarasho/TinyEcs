using System.Numerics;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Events in clips. What is written is one word for each frame, with a letter for each event, and "-" for none.</summary>
public sealed class AnimationEventTests : AnimationScene
{
	private record struct Mark(char Letter);

	private readonly List<(ulong Player, char Letter)> _marks = [];

	public AnimationEventTests() => _app.AddObserver<On<Mark>>(mark => _marks.Add((mark.EntityId, mark.Event.Letter)));

	/// <summary>1 second long, with a, b and c at its start, its middle and its end.</summary>
	private Handle<AnimationClip> Abc()
	{
		var clip = Ramp();
		AddMark(clip, 0, 'a');
		AddMark(clip, 0.5f, 'b');
		AddMark(clip, 1, 'c');
		return clip;
	}

	private void AddMark(Handle<AnimationClip> clip, float seconds, char letter) => _clips.GetMut(clip).AddEvent(seconds, new Mark(letter));

	private (EntityView Player, ActiveAnimation Active) Played(Handle<AnimationClip> clip)
	{
		var (player, _, nodes) = Scene(clip);
		return (player, player.Get<AnimationPlayer>().Play(nodes[0]));
	}

	private string Written(int frames, float seconds = 0.25f) => string.Join(' ', Enumerable.Range(0, frames).Select(_ =>
	{
		_marks.Clear();
		Frame(seconds);
		return _marks.Count == 0 ? "-" : string.Concat(_marks.Select(mark => mark.Letter));
	}));

	/// <summary>Adds observers that are tied to entities: that needs commands.</summary>
	private void Observe(Action<Commands> add) => _app.AddSystem((Commands commands, Local<bool> isDone) =>
	{
		if (!isDone.Value)
			add(commands);
		isDone.Value = true;
	}).InStage(Stage.First).Build();

	[Fact]
	public void EventsOfARound()
	{
		Played(Abc()).Active.Repeat();
		Assert.Equal("a - b c a", Written(5));
	}

	[Fact]
	public void EventsOfOneThatEnds()
	{
		Played(Abc());
		Assert.Equal("a - b c - -", Written(6));
	}

	[Fact]
	public void GoingOnAfterTheEnd()
	{
		var active = Played(Abc()).Active;
		Written(4);
		active.Repeat();
		Assert.Equal("a", Written(1));
	}

	[Fact]
	public void TurningRoundAtTheEnd()
	{
		var active = Played(Abc()).Active;
		Written(4);
		active.Repeat().SetSpeed(-1);
		Assert.Equal("- -", Written(2));
	}

	[Fact]
	public void StandingAtTheEndForgetsNothing()
	{
		var active = Played(Abc()).Active;
		Written(4);
		active.Repeat().SetSpeed(0);
		Assert.Equal("-", Written(1));
		active.SetSpeed(1);
		// It goes from the end to the start in no time.
		Assert.Equal("-", Written(1, 0));
		Assert.Equal("a - b c", Written(4));
	}

	[Fact]
	public void ReplayGivesThemAgain()
	{
		var active = Played(Abc()).Active;
		Written(4);
		active.Replay();
		Assert.Equal("a", Written(1));

		Written(4);
		active.SeekTo(1).Repeat();
		Assert.Equal("ca", Written(1));
	}

	[Theory]
	[InlineData(true, "c - b - ac")]
	[InlineData(false, "c - b - a")]
	public void Backwards(bool repeats, string expected)
	{
		var active = Played(Abc()).Active.SetSpeed(-1).SeekTo(1);
		if (repeats)
			active.Repeat();
		Assert.Equal(expected, Written(5));
	}

	[Theory]
	[InlineData(1, "bca")]
	[InlineData(-1, "acb")]
	public void LongFrame(float speed, string expected)
	{
		Played(Abc()).Active.Repeat().SetSpeed(speed).SeekTo(0.25f);
		Assert.Equal(expected, Written(1, 3.2f));
	}

	[Fact]
	public void FrameThatStopsAHairBeforeTheEndHasPassedAll()
	{
		var active = Played(Abc()).Active.Repeat().SetSpeed(1.2716041f).SeekTo(0.7368043f);
		Assert.Equal("cab", Written(1, 0.9933876f));
		// Rounded to the end, which is the start.
		Assert.Equal((0f, 1), (active.SeekTime, active.Completions));
	}

	[Fact]
	public void SpeedCounts()
	{
		Played(Abc()).Active.SetSpeed(2);
		Assert.Equal("a bc", Written(2));
	}

	[Fact]
	public void SeekingJumpsOver()
	{
		Played(Abc()).Active.SeekTo(0.6f);
		Assert.Equal("-", Written(1));
	}

	// As if it was sent to that end, however many rounds away.
	[Theory]
	[InlineData(5, 1, "ca")]
	[InlineData(-3, -1, "ac")]
	public void SeekingBeyondAnEndIsToThatEnd(float seconds, float speed, string expected)
	{
		Played(Abc()).Active.Repeat().SetSpeed(speed).SeekTo(seconds);
		Assert.Equal(expected, Written(1));
	}

	[Theory]
	[InlineData("paused")]
	[InlineData("speed")]
	[InlineData("time")]
	[InlineData("weight")]
	[InlineData("weight of the node")]
	[InlineData("weight above")]
	public void NothingWhileItStands(string why)
	{
		var graph = new AnimationGraph();
		var outer = graph.AddBlend(why == "weight above" ? 0 : 1, graph.Root);
		var node = graph.AddClip(Abc(), why == "weight of the node" ? 0 : 1, graph.AddBlend(1, outer));
		var active = Player(graph).Get<AnimationPlayer>().Play(node);
		if (why == "paused")
			active.Pause();
		else if (why == "speed")
			active.SetSpeed(0);
		else if (why == "weight")
			active.SetWeight(0);

		Assert.Equal("- -", Written(2, why == "time" ? float.NaN : 0.25f));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NothingWhileOneWithoutLengthStands(bool repeats)
	{
		var clip = _clips.Add(new AnimationClip());
		AddMark(clip, 0, 'a');
		var active = Played(clip).Active.SetSpeed(0);
		if (repeats)
			active.Repeat();
		Assert.Equal("- -", Written(2));
		Assert.Equal(repeats ? 2 : 1, active.Completions);
		// It was not triggered yet, also when it is at its end.
		active.Repeat().SetSpeed(1);
		Assert.Equal("a a", Written(2));
		Assert.Equal("a", Written(1, 0));
	}

	[Fact]
	public void FrameWithoutTime()
	{
		var active = Played(Abc()).Active;
		Assert.Equal("-", Written(1, 0));
		Assert.Equal("a", Written(1));
		active.SeekTo(1);
		Assert.Equal("c", Written(1, 0));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(-1)]
	public void SameTimeInTheOrderAdded(float speed)
	{
		var clip = Ramp();
		foreach (var letter in "xyz")
			AddMark(clip, 0.5f, letter);
		Played(clip).Active.SetSpeed(speed).SeekTo(0.5f);
		Assert.Equal("xyz", Written(1));
	}

	[Fact]
	public void LengthensTheClip()
	{
		var clip = _clips.GetMut(Ramp());
		clip.AddEvent(0.5f, new Mark());
		Assert.Equal(1, clip.Duration);
		clip.AddEvent(2, new Mark());
		Assert.Equal(2, clip.Duration);
	}

	[Fact]
	public void WhatIsAfterTheEndIsNotReached()
	{
		var clip = Abc();
		_clips.GetMut(clip).Duration = 0.6f;
		Played(clip).Active.Repeat();
		Assert.Equal("a - ba", Written(3));
		Assert.Equal("ba", Written(1, 5));
	}

	[Theory]
	[InlineData(-1)]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void RefusesWrongTimes(float seconds)
	{
		var clip = new AnimationClip();
		Assert.Throws<ArgumentOutOfRangeException>(() => clip.AddEvent(seconds, new Mark()));
		Assert.Equal(0, clip.Duration);
	}

	[Fact]
	public void GoToTheirOwnPlayer()
	{
		var (first, _, nodes) = Scene(Abc());
		var second = _world.Entity().Set(new AnimationPlayer()).Set(first.Get<AnimationGraphHandle>());
		var parent = _world.Entity();
		parent.AddChild(second);
		first.Get<AnimationPlayer>().Play(nodes[0]).Repeat();
		second.Get<AnimationPlayer>().Play(nodes[0]).Repeat().SeekTo(0.5f);
		var (own, above) = ("", "");
		Observe(commands =>
		{
			commands.Entity(second).Observe<On<Mark>>(mark => own += mark.Event.Letter);
			commands.Entity(parent).Observe<On<Mark>>(mark => above += mark.Event.Letter);
		});

		Frame(0.25f);
		Assert.Equal([(first.ID, 'a'), (second.ID, 'b')], _marks);
		Assert.Equal(("b", ""), (own, above));
		Frame(0.25f);
		Assert.Equal([(first.ID, 'a'), (second.ID, 'b'), (second.ID, 'c')], _marks);
		Assert.Equal(("bc", ""), (own, above));
	}

	[Fact]
	public void AreThereWhileFading()
	{
		Handle<AnimationClip>[] clips = [Ramp(), Ramp()];
		for (var i = 0; i < 4; i++)
		{
			AddMark(clips[0], i * 0.25f, 'x');
			AddMark(clips[1], i * 0.25f, 'y');
		}
		var (player, _, nodes) = Scene(clips);
		player.Set(new AnimationTransitions());
		ref var transitions = ref player.Get<AnimationTransitions>();
		ref var own = ref player.Get<AnimationPlayer>();
		transitions.Play(ref own, nodes[0], TimeSpan.Zero).Repeat();
		Assert.Equal("x x", Written(2));
		transitions.Play(ref own, nodes[1], TimeSpan.FromSeconds(0.5)).Repeat();
		// Its weight is 0.5, then 0.
		Assert.Equal("xy y y", Written(3));
	}

	[Fact]
	public void MaskedOnesTrigger()
	{
		var graph = AnimationGraph.FromClip(Abc(), out var node);
		graph.AddTargetToMaskGroup(Id, 5);
		graph.SetMask(node, 5);
		Player(graph).Get<AnimationPlayer>().Play(node);
		Assert.Equal("a", Written(1));
	}

	[Fact]
	public void RelativeOnesHaveThem()
	{
		var clip = Abc();
		var relative = _clips.Add(_clips.GetMut(clip).RelativeTo(new AnimationClip()));
		AddMark(clip, 0, 'x');
		AddMark(relative, 0, 'y');
		var active = Played(relative).Active;
		Assert.Equal("ay - b c", Written(4));
		active.Replay().SeekTo(1).SetSpeed(-1);
		Assert.Equal("cbay", Written(1, 2));
		Played(clip);
		Assert.Equal("ax - b c", Written(4));
	}

	[Fact]
	public void SeesThePoseOfTheFrame()
	{
		var (player, target, nodes) = Scene(Abc());
		player.Get<AnimationPlayer>().Play(nodes[0]).SeekTo(0.5f);
		var x = 0f;
		_app.AddObserver<On<Mark>>(_ => x = target.Get<GlobalTransform>().Translation.X);
		Assert.Equal("b", Written(1));
		Close(0.75f, x);
	}

	[Theory]
	[InlineData("stop")]
	[InlineData("start")]
	[InlineData("despawn")]
	[InlineData("remove")]
	[InlineData("remove clip")]
	public void ObserverMayDoAnything(string what)
	{
		var clip = Abc();
		AddMark(clip, 0.1f, 'x');
		var (player, _, nodes) = Scene(clip, Abc());
		var other = _world.Entity().Set(new AnimationPlayer()).Set(player.Get<AnimationGraphHandle>());
		foreach (var one in new[] { player, other })
			one.Get<AnimationPlayer>().Play(nodes[0]).Repeat();
		var own = "";
		Observe(commands => commands.Entity(player).Observe<On<Mark>>(mark => own += mark.Event.Letter));
		_app.AddObserver<On<Mark>, Commands, ResMut<Assets<AnimationClip>>>((mark, commands, clips) =>
		{
			if (mark.EntityId != player.ID || mark.Event.Letter != 'a')
				return;
			switch (what)
			{
				case "stop": player.Get<AnimationPlayer>().StopAll(); break;
				case "start": player.Get<AnimationPlayer>().Start(nodes[1]); break;
				case "despawn": commands.Entity(player).Despawn(); break;
				case "remove": commands.Entity(player).Remove<AnimationPlayer>(); break;
				default: clips.Value.Remove(clip); break;
			}
		});

		Frame(0.25f);
		Assert.Equal([(player.ID, 'a'), (player.ID, 'x'), (other.ID, 'a'), (other.ID, 'x')], _marks);
		Assert.Equal(what != "despawn", _world.Exists(player));
		// Also when it despawned itself: that is done at the end of the stage.
		Assert.Equal("ax", own);
		own = "";
		// Each goes on as it was left.
		Assert.Equal(what switch
		{
			"start" => "a bab",
			"remove clip" => "- -",
			_ => "- b",
		}, Written(2));
		Assert.Equal(what == "start" ? "aba" : "", own);
	}

	[Fact]
	public void PlayerThatIsGoneBeforeItsEventsHasOnlyGlobalObservers()
	{
		var player = Played(Abc()).Player;
		var own = "";
		Observe(commands => commands.Entity(player).Observe<On<Mark>>(mark => own += mark.Event.Letter));
		_app.AddSystem((Commands commands) => commands.Entity(player).Despawn()).InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Label("despawn").Build();
		_app.AddSystem(new ApplyDeferred()).InStage(Stage.PostUpdate).After("despawn").Before(TransformSystems.Propagate).Build();

		Assert.Equal("a -", Written(2));
		Assert.Equal("", own);
	}

	[Fact]
	public void FrameThatThrewLeavesNoEvents()
	{
		Played(Abc());
		var throws = true;
		_app.AddSystem((Res<Time> _) =>
		{
			if (throws)
				throw new InvalidOperationException("once");
		}).InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(TransformSystems.Propagate).Build();

		Assert.Throws<InvalidOperationException>(() => Frame(0.25f));
		throws = false;
		Assert.Equal("- b", Written(2));
	}

	[Fact]
	public void NothingComesAgainWhileTheSetDoesNotRun()
	{
		var runs = true;
		_app.ConfigureSets(AnimationSystems.Animate).RunIf(_ => runs);
		Played(Abc());
		Assert.Equal("a", Written(1));
		runs = false;
		Assert.Equal("- -", Written(2));
	}

	/// <summary>No scheduler knows what an observer touches.</summary>
	[Fact]
	public void ObserversRunBesideNoOtherSystem()
	{
		using var executor = new ThreadedSystemExecutor(3);
		var app = new App(new World(), executor);
		app.AddPlugin(new AnimationPlugin());
		app.AddResource(new List<string>());
		var clip = new AnimationClip();
		clip.AddEvent(0, new Mark('a'));
		clip.Duration = 1;
		var graph = AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node);
		var player = app.GetWorld().Entity().Set(new AnimationPlayer()).Set(new AnimationGraphHandle { Graph = app.GetResource<Assets<AnimationGraph>>().Add(graph) });
		player.Get<AnimationPlayer>().Play(node);

		var (inside, overlaps) = (0, 0);
		void Write(List<string> names, string name)
		{
			Interlocked.Increment(ref inside);
			// Long enough for the other to come, if it may.
			if (SpinWait.SpinUntil(() => Volatile.Read(ref inside) > 1, 200))
				Interlocked.Increment(ref overlaps);
			else
				names.Add(name);
			Interlocked.Decrement(ref inside);
		}
		app.AddObserver<On<Mark>, ResMut<List<string>>>((_, names) => Write(names.Value, "observer"));
		app.AddSystem((ResMut<List<string>> names) => Write(names.Value, "system")).InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();
		app.GetResource<Time>().Frame = 0.25f;
		app.Update();

		Assert.Equal(0, overlaps);
		Assert.Equal(["observer", "system"], app.GetResource<List<string>>().Order());
	}

	/// <summary>Against an animation that goes eighths of a second, one after the other. In those all numbers are exact.</summary>
	[Fact]
	public void AgreesWithSmallSteps()
	{
		var random = new Random(3);
		var count = 0;
		for (var run = 0; run < 300; run++)
		{
			var length = random.Next(1, 9);
			var clip = new AnimationClip { Duration = length / 8f };
			var events = Enumerable.Range(0, random.Next(1, 6)).Select(i => (At: random.Next(length + 1), Letter: (char)('a' + i))).ToArray();
			foreach (var (at, letter) in events)
				clip.AddEvent(at / 8f, new Mark(letter));

			var (place, speed, left, isGiven) = (random.Next(length + 1), 1, 1, false);
			var active = Played(_clips.Add(clip)).Active.SeekTo(place / 8f);
			for (var frame = 0; frame < 12; frame++)
			{
				switch (random.Next(6))
				{
					case 0:
						active.SetSpeed(speed = random.Next(-3, 4));
						break;
					case 1:
						active.SeekTo((place = random.Next(length + 1)) / 8f);
						isGiven = false;
						break;
					case 2:
						active.Replay().Repeat();
						(place, left, isGiven) = (0, int.MaxValue, false);
						break;
					case 3:
						active.SetRepeat(RepeatAnimation.Count(active.Completions + 2));
						left = 2;
						break;
				}
				var eighths = random.Next(4) == 0 ? random.Next(30) : random.Next(4);
				var expected = "";
				void Pass()
				{
					foreach (var (at, letter) in events)
						if (at == place && !isGiven && !expected.Contains(letter))
							expected += letter;
					isGiven = false;
				}
				var (step, start, end) = speed < 0 ? (-1, length, 0) : (1, 0, length);
				for (var steps = eighths * Math.Abs(speed); left > 0; steps--)
				{
					// Forwards the end is the same place as the start, and is left at once. Backwards it stays there.
					var isAtEnd = place == end && speed != 0 && (step > 0 || steps > 0);
					if (steps == 0 && !isAtEnd)
						break;
					Pass();
					if (isAtEnd)
					{
						left -= left == int.MaxValue ? 0 : 1;
						if (left == 0)
						{
							isGiven = true;
							break;
						}
						place = start;
						if (steps == 0)
							break;
						Pass();
					}
					place += step;
				}

				var written = Written(1, eighths / 8f);
				Assert.True(written == (expected == "" ? "-" : expected), $"run {run}, frame {frame}: expected {expected}, got {written}");
				Assert.Equal((place / 8f, left == 0), (active.SeekTime, active.IsFinished));
				count += expected.Length;
			}
			active.SetWeight(0);
		}
		Assert.True(count > 1000);
	}

	// ---- For a target

	private static readonly AnimationTargetId Left = AnimationTargetId.FromNames("Left"), Right = AnimationTargetId.FromNames("Right");

	private ulong Foot(AnimationTargetId id, ulong player) => _world.Entity().Set(id).Set(new AnimatedBy { Player = player }).ID;

	[Fact]
	public void EventForATarget()
	{
		var clip = Ramp();
		_clips.GetMut(clip).AddEventToTarget(Right, 0.1f, new Mark('r'));
		_clips.GetMut(clip).AddEventToTarget(Left, 0.1f, new Mark('l'));
		AddMark(clip, 0.1f, 'p');
		_clips.GetMut(clip).AddEventToTarget(Left, 0.2f, new Mark('m'));
		_clips.GetMut(clip).AddEventToTarget(Left, 0.6f, new Mark('n'));
		_clips.GetMut(clip).AddEventToTarget(AnimationTargetId.FromNames("nobody"), 0.1f, new Mark('x'));
		var (first, second) = (Played(clip).Player, Played(clip).Player);
		var (left, right, others) = (Foot(Left, first.ID), Foot(Right, first.ID), Foot(Left, second.ID));
		Foot(Left, 0);

		Frame(0.5f);
		// In the order of the clip, for each player. That of the second has no right foot.
		Assert.Equal([(right, 'r'), (left, 'l'), (first.ID, 'p'), (left, 'm'), (others, 'l'), (second.ID, 'p'), (others, 'm')], _marks);
		_marks.Clear();
		Frame(0.5f);
		Assert.Equal([(left, 'n'), (others, 'n')], _marks);
		_marks.Clear();
		Frame(0.5f);
		Assert.Empty(_marks);
	}

	[Fact]
	public void EventForSeveralEntitiesOfOneId()
	{
		var clip = new AnimationClip();
		clip.AddEventToTarget(Left, 0.5f, new Mark('l'));
		Assert.Equal(0.5f, clip.Duration);
		var player = Played(_clips.Add(clip)).Player.ID;
		ulong[] feet = [Foot(Left, player), Foot(Left, player), Foot(Left, player)];
		Frame(1);
		Assert.Equal(feet.Select(foot => (foot, 'l')), _marks.Order());
	}

	[Fact]
	public void MaskedTargetGetsNoEvent()
	{
		var clip = new AnimationClip { Duration = 1 };
		clip.AddEventToTarget(Left, 0, new Mark('l'));
		clip.AddEventToTarget(Right, 0, new Mark('r'));
		var graph = AnimationGraph.FromClip(_clips.Add(clip), out var node);
		graph.AddTargetToMaskGroup(Left, 3);
		graph.SetMask(graph.Root, 3);
		var player = Player(graph);
		player.Get<AnimationPlayer>().Play(node);
		Foot(Left, player.ID);
		Foot(Right, player.ID);
		Assert.Equal("r", Written(1));
	}
}
