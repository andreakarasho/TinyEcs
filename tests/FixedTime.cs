using TinyEcs.Bevy;
using TinyEcs.Bevy.Render.Tests;
using Xunit;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class FixedTimeTests
{
	private struct Body { public int X; }

	private const float Step = 1 / 64f;

	private static App NewApp(ThreadingMode mode = ThreadingMode.Single)
		=> new App(new World(), mode).AddPlugin(new TimePlugin());

	private static void Frame(App app, float seconds)
	{
		var time = app.GetResource<Time>();
		time.Frame = seconds;
		time.Total += seconds * 1000;
		app.Update();
	}

	private static List<string> Log(App app, params Stage[] stages)
	{
		var log = new List<string>();
		foreach (var stage in stages)
			app.AddSystem(() => log.Add(stage.Name)).InStage(stage).Build();
		return log;
	}

	[Fact]
	public void StepsRunBetweenPreUpdateAndUpdateInTheOrderOfBevy()
	{
		var app = NewApp();
		var custom = Stage.Custom("Custom");
		app.AddStage(custom).After(Stage.PreUpdate).Before(Stage.Update);
		var log = Log(app, Stage.FixedLast, Stage.FixedPostUpdate, Stage.FixedUpdate, Stage.FixedPreUpdate, Stage.FixedFirst,
			Stage.Update, custom, Stage.PreUpdate);

		Frame(app, 2 * Step);

		string[] step = ["FixedFirst", "FixedPreUpdate", "FixedUpdate", "FixedPostUpdate", "FixedLast"];
		Assert.Equal(["PreUpdate", "Custom", .. step, .. step, "Update"], log);
	}

	[Theory]
	[InlineData(1 / 256f, new[] { 0, 0, 0, 1, 0, 0, 0, 1 })]
	[InlineData(1 / 64f, new[] { 1, 1, 1 })]
	[InlineData(1 / 32f, new[] { 2, 2, 2 })]
	[InlineData(3 / 128f, new[] { 1, 2, 1, 2 })]
	[InlineData(0f, new[] { 0, 0 })]
	public void AFrameRunsAsManyStepsAsItsTimeAsksFor(float frame, int[] expected)
	{
		var app = NewApp();
		var steps = 0;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		foreach (var count in expected)
		{
			steps = 0;
			Frame(app, frame);
			Assert.Equal(count, steps);
		}
	}

	// 1 / 60 s is no whole number of ticks: neither the frames nor the steps may lose or win one over an hour.
	[Fact]
	public void StepsDoNotDriftFromTheTimeOfTheGame()
	{
		var app = NewApp();
		var steps = 0L;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		for (var i = 0; i < 60 * 60 * 60; i++)
			Frame(app, 1 / 60f);
		var game = app.GetResource<Time.Virtual>();
		var fixedTime = app.GetResource<Time.Fixed>();
		Assert.Equal(game.Elapsed, fixedTime.Elapsed + fixedTime.Overstep);
		Assert.Equal(steps * fixedTime.Timestep, fixedTime.Elapsed);
		Assert.InRange(game.Elapsed.TotalSeconds, 3599.9, 3600.1);
	}

	[Fact]
	public void TimeIsTheStepInsideAndTheFrameOutside()
	{
		var app = NewApp();
		var log = new List<(string, float, float, TimeSpan)>();
		void Note(string where, Stage stage) => app.AddSystem((Res<Time> time) =>
			log.Add((where, time.Value.Frame, time.Value.Total, time.Value.Delta))).InStage(stage).Build();
		Note("pre", Stage.PreUpdate);
		Note("step", Stage.FixedUpdate);
		Note("update", Stage.Update);

		Frame(app, 2.5f * Step);

		var frame = TimeSpan.FromSeconds(2.5 / 64);
		Assert.Equal(
		[
			("pre", 2.5f * Step, 2.5f * Step * 1000, frame),
			("step", Step, Step * 1000, TimeSpan.FromSeconds(1 / 64.0)),
			("step", Step, 2 * Step * 1000, TimeSpan.FromSeconds(1 / 64.0)),
			("update", 2.5f * Step, 2.5f * Step * 1000, frame),
		], log);
		Assert.Equal(0.5f, app.GetResource<Time.Fixed>().OverstepFraction);
		Assert.Equal(TimeSpan.FromSeconds(0.5 / 64), app.GetResource<Time.Fixed>().Overstep);
	}

	[Fact]
	public void TheTimestepCanBeSetBeforeAndAfterThePluginAndInAStep()
	{
		var app = new App(new World(), ThreadingMode.Single).AddResource(Time.Fixed.FromHz(10));
		app.AddPlugin(new TimePlugin());
		var steps = 0;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		Frame(app, 0.2f);
		Assert.Equal(2, steps);

		app.GetResource<Time.Fixed>().Timestep = TimeSpan.FromMilliseconds(50);
		Frame(app, 0.2f);
		Assert.Equal(6, steps);

		// The first step of 50 ms leaves 150, which are three quarters of one of 200.
		app.AddSystem((ResMut<Time.Fixed> time) => time.Value.Timestep = TimeSpan.FromMilliseconds(200)).InStage(Stage.FixedLast).Build();
		Frame(app, 0.2f);
		Assert.Equal(7, steps);
		Assert.Equal(0.75, app.GetResource<Time.Fixed>().OverstepFraction, 4);
	}

	[Fact]
	public void PauseStopsTheGameButNotRealTime()
	{
		var app = NewApp();
		var steps = 0;
		(float Frame, float Total) seen = default;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		app.AddSystem((Res<Time> time) => seen = (time.Value.Frame, time.Value.Total)).InStage(Stage.Update).Build();
		var game = app.GetResource<Time.Virtual>();

		Frame(app, Step);
		game.Pause();
		Assert.True(game.IsPaused);
		for (var i = 0; i < 3; i++)
			Frame(app, Step);
		Assert.Equal(1, steps);
		Assert.Equal((0f, Step * 1000), seen);
		Assert.Equal(TimeSpan.Zero, game.Delta);
		Assert.Equal(TimeSpan.FromSeconds(1 / 64.0), game.Elapsed);
		Assert.Equal(TimeSpan.FromSeconds(1 / 64.0), app.GetResource<Time.Real>().Delta);
		Assert.Equal(TimeSpan.FromSeconds(4 / 64.0), app.GetResource<Time.Real>().Elapsed);

		game.Toggle();
		Frame(app, Step);
		Assert.Equal(2, steps);
		Assert.Equal((Step, 2 * Step * 1000), seen);
	}

	[Fact]
	public void SpeedChangesTheTimeOfTheGameAndTheNumberOfStepsNotTheirLength()
	{
		var app = NewApp();
		var steps = new List<float>();
		(float Frame, float Total) seen = default;
		app.AddSystem((Res<Time> time) => steps.Add(time.Value.Frame)).InStage(Stage.FixedUpdate).Build();
		app.AddSystem((Res<Time> time) => seen = (time.Value.Frame, time.Value.Total)).InStage(Stage.Update).Build();

		app.GetResource<Time.Virtual>().RelativeSpeed = 2;
		Frame(app, 0);
		Frame(app, Step);
		Assert.Equal([Step, Step], steps);
		Assert.Equal((2 * Step, 2 * Step * 1000), seen);

		app.GetResource<Time.Virtual>().RelativeSpeed = 0.5f;
		Frame(app, Step);
		Assert.Equal(2, steps.Count);
		Assert.Equal((0.5f * Step, 2.5f * Step * 1000), seen);
		Frame(app, Step);
		Assert.Equal(3, steps.Count);
	}

	// A host that sets the time once, as many tests do, gets that time in every frame.
	[Fact]
	public void TheHostGetsBackWhatItWrote()
	{
		var app = NewApp();
		var time = app.GetResource<Time>();
		time.Frame = Step;
		time.Total = 500;
		app.GetResource<Time.Virtual>().RelativeSpeed = 2;
		for (var i = 0; i < 3; i++)
		{
			app.Update();
			Assert.Equal((Step, 500f), (time.Frame, time.Total));
			Assert.Equal(TimeSpan.FromSeconds(2 / 64.0), app.GetResource<Time.Virtual>().Delta);
		}
	}

	// As the Raylib sample does.
	[Fact]
	public void AHostMayFeedTimeInFirst()
	{
		var app = NewApp();
		app.AddSystem((ResMut<Time> time) =>
		{
			time.Value.Frame = Step;
			time.Value.Total += Step * 1000;
		}).InStage(Stage.First).Build();
		var steps = 0;
		float total = 0;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		app.AddSystem((Res<Time> time) => total = time.Value.Total).InStage(Stage.Update).Build();
		app.Update();
		app.GetResource<Time.Virtual>().Pause();
		app.Update();
		app.Update();
		app.GetResource<Time.Virtual>().Unpause();
		app.Update();
		Assert.Equal(2, steps);
		Assert.Equal(2 * Step * 1000, total);
		Assert.Equal(4 * Step * 1000, app.GetResource<Time>().Total);
	}

	// Nobody asked for a pause or another speed: the numbers are those of the host, to the last bit, and no frame is cut.
	[Theory]
	[InlineData(1 / 60f, 1234567.9f)]
	[InlineData(3f, 0.1f)]
	[InlineData(float.NaN, float.NaN)]
	[InlineData(-1f, -5f)]
	public void WithoutPauseAndSpeedTimeIsWhatTheHostWrote(float frame, float total)
	{
		var app = NewApp();
		(float, float) seen = default;
		app.AddSystem((Res<Time> time) => seen = (time.Value.Frame, time.Value.Total)).InStage(Stage.PostUpdate).Build();
		for (var i = 0; i < 3; i++)
		{
			app.GetResource<Time>().Frame = frame;
			app.GetResource<Time>().Total = total;
			app.Update();
			Assert.Equal((frame, total), seen);
		}
	}

	[Theory]
	[InlineData(float.NaN, 0)]
	[InlineData(-1f, 0)]
	[InlineData(float.NegativeInfinity, 0)]
	[InlineData(10f, 16)]
	[InlineData(float.MaxValue, 16)]
	[InlineData(float.PositiveInfinity, 16)]
	public void ABadFrameTimeNeitherThrowsNorRunsForever(float frame, int expected)
	{
		var app = NewApp();
		var steps = 0;
		app.AddSystem(() => steps++).InStage(Stage.FixedUpdate).Build();
		app.GetResource<Time>().Frame = frame;
		app.GetResource<Time>().Total = frame;
		app.Update();
		Assert.Equal(expected, steps);

		// And the frames after it are as if it had not been.
		app.GetResource<Time>().Total = 0;
		Frame(app, Step);
		Assert.Equal(expected + 1, steps);
	}

	[Fact]
	public void ABadTotalWhilePausedDoesNotStay()
	{
		var app = NewApp();
		float total = 0;
		app.AddSystem((Res<Time> time) => total = time.Value.Total).InStage(Stage.Update).Build();
		var time = app.GetResource<Time>();
		app.GetResource<Time.Virtual>().Pause();
		foreach (var t in new[] { 100f, float.NaN, float.PositiveInfinity, 200, 300 })
		{
			time.Total = t;
			app.Update();
		}
		Assert.InRange(total, 0, 200);
	}

	[Fact]
	public void TheLongestFrameCanBeSet()
	{
		var app = NewApp();
		var game = app.GetResource<Time.Virtual>();
		Assert.Equal(TimeSpan.FromMilliseconds(250), game.MaxDelta);
		Frame(app, 10);
		Assert.Equal(TimeSpan.FromMilliseconds(250), game.Delta);
		Assert.Equal(TimeSpan.FromSeconds(10), app.GetResource<Time.Real>().Delta);

		game.MaxDelta = TimeSpan.FromSeconds(1);
		game.RelativeSpeed = 3; // it comes after the cut
		Frame(app, 10);
		Assert.Equal(TimeSpan.FromSeconds(3), game.Delta);
	}

	[Fact]
	public void SenselessSettingsThrow()
	{
		var game = new Time.Virtual();
		foreach (var speed in new[] { -1f, float.NaN, float.PositiveInfinity })
			Assert.Throws<ArgumentOutOfRangeException>(() => game.RelativeSpeed = speed);
		Assert.Throws<ArgumentOutOfRangeException>(() => game.MaxDelta = TimeSpan.Zero);
		Assert.Throws<ArgumentOutOfRangeException>(() => new Time.Fixed { Timestep = TimeSpan.Zero });
		foreach (var hz in new[] { 0, -1, double.NaN, 1e300 })
			Assert.Throws<ArgumentOutOfRangeException>(() => Time.Fixed.FromHz(hz));
		game.RelativeSpeed = 0;
		Assert.False(game.IsPaused);
	}

	[Fact]
	public void AHugeSpeedDoesNotOverflow()
	{
		var app = NewApp();
		app.GetResource<Time.Virtual>().RelativeSpeed = float.MaxValue;
		app.GetResource<Time.Fixed>().Timestep = TimeSpan.FromHours(1);
		Frame(app, Step);
		Assert.Equal(TimeSpan.FromDays(1), app.GetResource<Time.Virtual>().Delta);
	}

	// One change every fourth frame has a step: seen once, by the first step after it.
	[Fact]
	public void AFixedSystemSeesEachChangeOnce()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var entity = world.Entity().Set(new Body()).ID;
		var seen = new List<string>();
		var frame = 0;
		app.AddSystem((Query<Data<Body>> bodies) =>
		{
			if (frame is not (1 or 5))
				return;
			foreach (var (_, body) in bodies)
				body.Ref.X = frame;
			bodies.SetChanged<Body>(entity);
		}).InStage(Stage.PreUpdate).Build();
		app.AddSystem((Query<Data<Body>, Changed<Body>> changed) =>
		{
			foreach (var (_, body) in changed)
				seen.Add($"{frame}:{body.Ref.X}");
		}).InStage(Stage.FixedUpdate).Build();

		for (; frame < 4; frame++)
			Frame(app, Step / 4);
		for (; frame < 8; frame++)
			Frame(app, 3 * Step);
		Assert.Equal(["3:1", "5:5"], seen);
	}

	// Changes of a step: the next step sees them if it ran before, and what runs after the steps sees them in the same frame.
	[Fact]
	public void WhatAStepChangesIsSeenByTheNextStepAndByUpdate()
	{
		var app = NewApp();
		var entity = app.GetWorld().Entity().Set(new Body()).ID;
		var log = new List<string>();
		var step = 0;
		app.AddSystem((Query<Data<Body>, Changed<Body>> changed) => { foreach (var (_, body) in changed) log.Add($"pre {body.Ref.X}"); })
			.InStage(Stage.FixedPreUpdate).Build();
		app.AddSystem((Query<Data<Body>> bodies) =>
		{
			foreach (var (_, body) in bodies)
				body.Ref.X = ++step;
			bodies.SetChanged<Body>(entity);
		}).InStage(Stage.FixedUpdate).Build();
		app.AddSystem((Query<Data<Body>, Changed<Body>> changed) => { foreach (var (_, body) in changed) log.Add($"update {body.Ref.X}"); })
			.InStage(Stage.Update).Build();
		Frame(app, 2 * Step);
		Frame(app, 0);
		Assert.Equal(["pre 0", "pre 1", "update 2"], log);
	}

	[Fact]
	public void CommandsOfAStepAreAppliedBeforeTheNextStageAndStep()
	{
		var app = NewApp();
		var counts = new List<int>();
		var spawned = 0;
		app.AddObserver<OnInsert<Body>>(_ => spawned++);
		app.AddSystem((Query<Data<Body>> bodies) => counts.Add(bodies.Count())).InStage(Stage.FixedFirst).Build();
		app.AddSystem((Commands commands) => commands.Spawn().Insert(new Body())).InStage(Stage.FixedUpdate).Build();
		app.AddSystem((Query<Data<Body>> bodies) => counts.Add(bodies.Count() * 10 + spawned)).InStage(Stage.FixedPostUpdate).Build();
		Frame(app, 2 * Step);
		Assert.Equal([0, 11, 1, 22], counts);
	}

	[Fact]
	public void SetsAndTheirConditionsAreThoseOfAStage()
	{
		var app = NewApp();
		SystemSet first = new("first"), second = new("second");
		var log = new List<string>();
		var asked = 0;
		app.ConfigureSets(first, second).Chain();
		app.ConfigureSets(second).RunIf(_ => ++asked % 2 == 0);
		app.AddSystem(() => log.Add("c")).InStage(Stage.FixedUpdate).InSet(second).Build();
		app.AddSystem(() => log.Add("b")).InStage(Stage.FixedUpdate).InSet(second).Build();
		app.AddSystem(() => log.Add("a")).InStage(Stage.FixedUpdate).InSet(first).Build();
		Frame(app, 3 * Step);
		Assert.Equal(["a", "a", "c", "b", "a"], log);
		Assert.Equal(3, asked);
	}

	[Fact]
	public void FramesAreCountedNotSteps()
	{
		var app = NewApp();
		app.AddSystem(() => { }).InStage(Stage.FixedUpdate).Build();
		Frame(app, Step);
		var before = app.GetWorld().FrameCount;
		Frame(app, 4 * Step);
		Assert.Equal(before + 1, app.GetWorld().FrameCount);
	}

	[Fact]
	public void AStepThatThrowsEndsTheFrameAndLeavesNoStepsBehind()
	{
		var app = NewApp();
		int steps = 0, updates = 0;
		var broken = true;
		app.AddSystem(() =>
		{
			steps++;
			if (broken)
				throw new InvalidOperationException("step");
		}).InStage(Stage.FixedUpdate).Build();
		app.AddSystem(() => updates++).InStage(Stage.Update).Build();
		var time = app.GetResource<Time>();
		for (var i = 0; i < 5; i++)
		{
			Assert.Throws<InvalidOperationException>(() => Frame(app, 10.5f * Step));
			Assert.Equal(10.5f * Step, time.Frame);
		}
		Assert.Equal((5, 0), (steps, updates));

		broken = false;
		steps = 0;
		Frame(app, Step);
		Assert.Equal((1, 1), (steps, updates)); // 5 times half a step was left, of which 2 were whole
		Assert.Equal(0.5f, app.GetResource<Time.Fixed>().OverstepFraction);
	}

	[Fact]
	public void WithAnErrorHandlerTheOtherStepsRun()
	{
		var app = NewApp();
		var errors = 0;
		var updates = 0;
		app.SetErrorHandler((_, _) => errors++);
		app.AddSystem(() => throw new InvalidOperationException()).InStage(Stage.FixedUpdate).Build();
		app.AddSystem(() => updates++).InStage(Stage.Update).Build();
		Frame(app, 3 * Step);
		Assert.Equal((3, 1), (errors, updates));
	}

	[Fact]
	public void WithoutThePluginFixedSystemsSayWhatIsMissing()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.Update(); // a program without them needs no clock
		app.AddSystem(() => { }).InStage(Stage.FixedPostUpdate).Build();
		Assert.Contains("TimePlugin", Assert.Throws<InvalidOperationException>(app.Update).Message);
		app.AddPlugin(new TimePlugin());
		app.Update();
	}

	[Fact]
	public void ThePluginKeepsTheClocksThatAreThere()
	{
		var time = new Time { Frame = Step };
		var app = new App(new World(), ThreadingMode.Single).AddResource(time);
		app.AddPlugin(new DelayedActionPlugin());
		Assert.Same(time, app.GetResource<Time>());
		app.Update();
		Assert.Equal(TimeSpan.FromSeconds(1 / 64.0), app.GetResource<Time.Fixed>().Elapsed);
	}

	[Fact]
	public void FixedStagesTakeNoPlaceAmongTheOthers()
	{
		var app = NewApp();
		Assert.Throws<InvalidOperationException>(() => app.AddStage(Stage.Custom("Mine")).After(Stage.FixedUpdate));
	}

	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void ManyFixedSystemsRunOnThreadsAndAllocateNothing(ThreadingMode mode)
	{
		var app = NewApp(mode);
		var counts = new int[8];
		for (var i = 0; i < counts.Length; i++)
		{
			var mine = i;
			app.AddSystem((Res<Time> time, EventReader<int> events, Query<View<Body>, Changed<Body>> bodies) =>
			{
				if (time.Value.Frame == Step)
					counts[mine]++;
			}).InStage(Stage.FixedUpdate).Build();
		}
		app.AddSystem((EventWriter<int> events) => events.Send(1)).InStage(Stage.Update).Build();
		app.GetResource<Time>().Frame = 1.75f * Step;
		app.GetResource<Time.Virtual>().RelativeSpeed = 1.5f;
		Assert.Equal(0, WorkerBytes.OfWarmFrames(app));
		Assert.All(counts, count => Assert.Equal(app.GetResource<Time.Fixed>().Elapsed / app.GetResource<Time.Fixed>().Timestep, count));
	}
}
