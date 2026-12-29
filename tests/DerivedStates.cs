using TinyEcs.Bevy;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class DerivedStateTests
{
	private enum Screen { Menu, Game, Paused }
	private enum Weather { Dry, Wet }
	private enum InGame { Yes }
	private enum Umbrella { Open }
	private enum Phase { Setup, Battle, End }
	private enum Turn { Mine, Theirs }

	private static App NewApp(Screen start = Screen.Menu)
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddState(start);
		return app;
	}

	private static App WithInGame(App app)
		=> app.AddComputedState<InGame, Screen>(screen => screen is Screen.Game or Screen.Paused ? InGame.Yes : null);

	private static App WithPhase(App app)
		=> app.AddSubState<Phase, Screen>(screen => screen == Screen.Game ? Phase.Setup : null);

	private static void Record<T>(App app, List<string> log) where T : struct, Enum
	{
		foreach (var value in Enum.GetValues<T>())
		{
			app.AddSystem(() => log.Add($"+{value}")).OnEnter(value).Build();
			app.AddSystem(() => log.Add($"-{value}")).OnExit(value).Build();
		}
	}

	[Fact]
	public void AComputedStateFollowsItsSource()
	{
		var app = WithInGame(NewApp());
		var log = new List<string>();
		Record<InGame>(app, log);
		var ran = 0;
		app.AddSystem(() => ran++).InStage(Stage.Update).RunIfState(InGame.Yes).Build();
		app.Update();
		Assert.False(app.HasState<InGame>());
		Assert.Throws<InvalidOperationException>(() => app.GetState<InGame>());
		Assert.Equal(0, ran);

		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(InGame.Yes, app.GetState<InGame>());
		Assert.Equal(["+Yes"], log);

		// Another source value, the same result: no transition.
		app.QueueState(Screen.Paused);
		app.Update();
		app.Update();
		Assert.Equal(["+Yes"], log);
		Assert.Equal(2, ran);

		app.QueueState(Screen.Menu);
		app.Update();
		app.Update();
		Assert.Equal(["+Yes", "-Yes"], log);
		Assert.False(app.HasState<InGame>());
		Assert.Equal(3, ran);
	}

	[Fact]
	public void ItIsThereFromTheStartAndEnteredWithTheOthers()
	{
		var app = WithInGame(NewApp(Screen.Game));
		var log = new List<string>();
		Record<InGame>(app, log);
		var inStartup = false;
		app.AddSystem((Res<State<InGame>> state) => inStartup = state.Value.Exists && state.Value.Current == InGame.Yes)
			.InStage(Stage.Startup).Build();

		app.Update();

		Assert.True(inStartup);
		Assert.Equal(["+Yes"], log);
	}

	[Fact]
	public void SetStateChangesItAtOnce()
	{
		var app = WithInGame(NewApp());
		app.SetState(Screen.Game);
		Assert.True(app.HasState<InGame>());
		app.SetState(Screen.Menu);
		Assert.False(app.HasState<InGame>());
	}

	[Fact]
	public void SeveralSourcesChangeItOnce()
	{
		var app = NewApp();
		app.AddState(Weather.Dry);
		var asked = new List<(Screen?, Weather?)>();
		app.AddComputedState<Umbrella, Screen, Weather>((screen, weather) =>
		{
			asked.Add((screen, weather));
			return screen == Screen.Game && weather == Weather.Wet ? Umbrella.Open : null;
		});
		var log = new List<string>();
		Record<Umbrella>(app, log);
		app.Update();
		asked.Clear();

		app.QueueState(Screen.Game);
		app.QueueState(Weather.Wet);
		app.Update();

		Assert.Equal([(Screen.Game, Weather.Wet)], asked.Distinct());
		Assert.Equal(["+Open"], log);
	}

	// A source that is itself sometimes not there comes as null.
	[Fact]
	public void OneCanFollowAnotherDerivedOne()
	{
		var app = WithPhase(NewApp());
		app.AddComputedState<Umbrella, Phase>(phase => phase is null ? Umbrella.Open : null);
		app.Update();
		Assert.True(app.HasState<Umbrella>());

		app.QueueState(Screen.Game);
		app.Update();

		Assert.True(app.HasState<Phase>());
		Assert.False(app.HasState<Umbrella>());
	}

	[Fact]
	public void ASubStateBeginsWithItsSourceAndIsThenFree()
	{
		var app = WithPhase(NewApp());
		var log = new List<string>();
		Record<Phase>(app, log);
		app.Update();
		Assert.False(app.HasState<Phase>());

		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(Phase.Setup, app.GetState<Phase>());

		app.AddSystem((ResMut<NextState<Phase>> next) => next.Value.Set(Phase.Battle)).InStage(Stage.Update)
			.RunIfState(Phase.Setup).Build();
		app.Update();
		Assert.Equal(Phase.Battle, app.GetState<Phase>());

		app.QueueState(Screen.Menu);
		app.Update();
		Assert.False(app.HasState<Phase>());

		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(["+Setup", "-Setup", "+Battle", "-Battle", "+Setup"], log);
	}

	[Fact]
	public void WhatIsQueuedForASubStateCountsOnlyIfItIsThere()
	{
		var app = WithPhase(NewApp());
		app.QueueState(Phase.End);
		app.Update();
		Assert.False(app.HasState<Phase>());

		// Not kept from before.
		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(Phase.Setup, app.GetState<Phase>());

		// In the frame in which it ends.
		app.QueueState(Phase.End);
		app.QueueState(Screen.Menu);
		app.Update();
		Assert.False(app.HasState<Phase>());

		// In the frame in which it begins: instead of the first value.
		app.QueueState(Phase.Battle);
		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(Phase.Battle, app.GetState<Phase>());
	}

	// The last word counts, as with other states.
	[Fact]
	public void SetStateOfASubStateDropsWhatWasQueued()
	{
		var app = WithPhase(NewApp(Screen.Game));
		app.QueueState(Phase.Battle);
		app.SetState(Phase.End);
		app.Update();
		Assert.Equal(Phase.End, app.GetState<Phase>());
	}

	// Whatever was named first: what a source has made goes before it, and comes after it.
	[Fact]
	public void ExitsGoFromTheLeavesAndEntersFromTheRoot()
	{
		var app = NewApp();
		var log = new List<string>();
		Record<Turn>(app, log);
		Record<Phase>(app, log);
		Record<Screen>(app, log);
		WithPhase(app);
		app.AddSubState<Turn, Phase>(phase => phase == Phase.Setup ? Turn.Mine : null);
		app.Update();
		log.Clear();

		app.QueueState(Screen.Game);
		app.Update();
		Assert.Equal(["-Menu", "+Game", "+Setup", "+Mine"], log);
		log.Clear();

		app.QueueState(Screen.Menu);
		app.Update();
		Assert.Equal(["-Mine", "-Setup", "-Game", "+Menu"], log);
	}

	[Fact]
	public void DespawnOnExitWorksWhenItEnds()
	{
		var app = WithInGame(NewApp(Screen.Game));
		var world = app.GetWorld();
		var enemy = world.Entity().Set(new DespawnOnExit<InGame>(InGame.Yes));
		app.Update();
		app.QueueState(Screen.Paused);
		app.Update();
		Assert.True(world.Exists(enemy.ID));

		app.QueueState(Screen.Menu);
		app.Update();
		Assert.False(world.Exists(enemy.ID));
	}

	[Fact]
	public void OnExitSystemsSeeWhatItWas()
	{
		var app = WithPhase(NewApp(Screen.Game));
		(bool, Phase, bool) seen = default;
		app.AddSystem((Res<State<Phase>> phase) => seen = (phase.Value.Exists, phase.Value.Previous, phase.Value.IsChanged)).OnExit(Phase.Setup).Build();
		app.Update();

		app.QueueState(Screen.Menu);
		app.Update();

		Assert.Equal((false, Phase.Setup, true), seen);
		Assert.False(app.GetResource<State<Phase>>().IsChanged);
	}

	[Fact]
	public void OnlyWhatMakesSenseIsAllowed()
	{
		var app = NewApp();
		// Sources come first: so there can be no circle.
		Assert.Throws<InvalidOperationException>(() => app.AddComputedState<InGame, Weather>(_ => InGame.Yes));
		WithInGame(app);
		Assert.Throws<InvalidOperationException>(() => WithInGame(app));
		Assert.Throws<InvalidOperationException>(() => app.AddState(InGame.Yes));
		Assert.Throws<InvalidOperationException>(() => app.SetState(InGame.Yes));
		Assert.Throws<InvalidOperationException>(() => app.QueueState(InGame.Yes));
		app.SetState(Screen.Game);
		Assert.Throws<InvalidOperationException>(() => app.QueueState(InGame.Yes));
		app.SetState(Screen.Menu);
		Assert.False(app.HasResource<NextState<InGame>>());
		Assert.Throws<InvalidOperationException>(() => app.AddComputedState<Screen, InGame>(_ => Screen.Menu));

		WithPhase(app);
		Assert.Throws<InvalidOperationException>(() => app.SetState(Phase.End));
		app.SetState(Screen.Game);
		app.SetState(Phase.End);
		Assert.Equal(Phase.End, app.GetState<Phase>());
	}

	[Fact]
	public void AFrameWithoutAChangeAllocatesNothing()
	{
		var app = WithInGame(NewApp(Screen.Game));
		WithPhase(app);
		for (var i = 0; i < 50; i++)
			app.Update();

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 50; i++)
			app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	// With and without a derived state in the app, which they do not know: the change is never lost.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AStateSetByAnOnEnterSystemIsLeftAndEnteredToo(bool withDerived)
	{
		var app = NewApp();
		app.AddState(Weather.Dry);
		if (withDerived)
			WithInGame(app);
		var log = new List<string>();
		Record<Screen>(app, log);
		Record<Weather>(app, log);
		app.AddSystem(() => app.SetState(Weather.Wet)).OnEnter(Screen.Game).Build();
		app.Update();
		log.Clear();

		app.QueueState(Screen.Game);
		app.Update();
		app.Update();
		app.Update();

		Assert.Equal(["-Menu", "+Game", "-Dry", "+Wet"], log);
		Assert.False(app.GetResource<State<Weather>>().IsChanged);
	}

	[Fact]
	public void AStateSetInItsOwnTransitionIsLeftInTheNextFrame()
	{
		var app = WithInGame(NewApp());
		var log = new List<string>();
		Record<InGame>(app, log);
		Record<Screen>(app, log);
		// Twice: what was entered is what is left, not what was there for a moment.
		app.AddSystem(() => { app.SetState(Screen.Game); app.SetState(Screen.Menu); }).OnEnter(Screen.Paused).Build();
		app.Update();
		log.Clear();

		app.QueueState(Screen.Paused);
		app.Update();
		Assert.Equal(["-Menu", "+Paused", "+Yes"], log);
		log.Clear();
		app.Update();
		app.Update();
		Assert.Equal(["-Yes", "-Paused", "+Menu"], log);
	}

	[Fact]
	public void ASubStateSetInItsOwnOnEnterIsLeftInTheNextFrame()
	{
		var app = WithPhase(NewApp());
		var log = new List<string>();
		Record<Phase>(app, log);
		app.AddSystem(() => app.SetState(Phase.Battle)).OnEnter(Phase.Setup).Build();
		app.Update();

		app.QueueState(Screen.Game);
		app.Update();
		app.Update();
		app.Update();

		Assert.Equal(["+Setup", "-Setup", "+Battle"], log);
	}

	// Two states that know nothing of each other: as before there were derived ones, each leaves and enters in turn.
	[Fact]
	public void WithoutDerivedStatesTheOrderIsThatOfAlways()
	{
		var app = NewApp();
		app.AddState(Weather.Dry);
		var log = new List<string>();
		Record<Screen>(app, log);
		Record<Weather>(app, log);
		app.Update();
		log.Clear();

		app.QueueState(Screen.Game);
		app.QueueState(Weather.Wet);
		app.Update();

		Assert.Equal(["-Menu", "+Game", "-Dry", "+Wet"], log);
	}

		private enum Room { A, B, C }

		// What runs in the two frames after the states are set.
		private static (string Log, Room State) Rooms(bool hasDerived, bool isStarted, Action<App>? add, params Room[] states)
		{
			var app = new App(ThreadingMode.Single);
			app.AddState(Room.A);
			if (hasDerived)
				app.AddComputedState<InRoomB, Room>(room => room == Room.B ? InRoomB.Yes : null);
			var log = new List<string>();
			foreach (var room in Enum.GetValues<Room>())
			{
				app.AddSystem((World _) => log.Add($"+{room}")).OnEnter(room).Build();
				app.AddSystem((World _) => log.Add($"-{room}")).OnExit(room).Build();
			}
			add?.Invoke(app);
			if (isStarted)
			{
				app.Update();
				log.Clear();
			}
			foreach (var state in states)
				app.SetState(state);
			for (var i = 0; i < 4; i++)
				app.Update();
			return (string.Join(' ', log), app.GetState<Room>());
		}

		private enum InRoomB { Yes }

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Every_state_that_is_left_or_entered_is_told(bool hasDerived)
		{
			Assert.Equal(("+A", Room.A), Rooms(hasDerived, false, null));
			Assert.Equal(("+B", Room.B), Rooms(hasDerived, false, null, Room.B)); // A never began
			Assert.Equal(("+A", Room.A), Rooms(hasDerived, false, null, Room.A));
			Assert.Equal(("-A +B", Room.B), Rooms(hasDerived, true, null, Room.B));
			Assert.Equal(("-A +B", Room.B), Rooms(hasDerived, true, null, Room.B, Room.B));
			Assert.Equal(("-A +C", Room.C), Rooms(hasDerived, true, null, Room.B, Room.C));
			Assert.Equal(("", Room.A), Rooms(hasDerived, true, null, Room.B, Room.A));
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_state_set_while_another_is_entered_or_left_is_entered_too(bool hasDerived)
		{
			Assert.Equal(("-A +B -B +C", Room.C), Rooms(hasDerived, true,
				app => app.AddSystem((World _) => app.SetState(Room.C)).OnEnter(Room.B).Build(), Room.B));
			Assert.Equal(("-A +B -B +C", Room.C), Rooms(hasDerived, true,
				app => app.AddSystem((ResMut<NextState<Room>> next) => next.Value.Set(Room.C)).OnEnter(Room.B).Build(), Room.B));
		}
}
