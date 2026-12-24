using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests;

using Stage = TinyEcs.Bevy.Stage;

public class TimersTests
{
	private struct Cooldown { public Time.Timer Timer; }

	private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

	[Fact]
	public void ATimerFinishesOnceAndStaysFinished()
	{
		var timer = Time.Timer.FromSeconds(1, TimerMode.Once);
		Assert.Equal((false, false, 0f, S(1)), (timer.IsFinished, timer.JustFinished, timer.Fraction, timer.Remaining));
		timer.Tick(S(0.25));
		Assert.Equal((false, false, 0.25f, S(0.75)), (timer.IsFinished, timer.JustFinished, timer.Fraction, timer.Remaining));
		Assert.True(timer.Tick(S(0.75)).JustFinished); // exactly its duration
		timer.Tick(S(5));
		Assert.Equal((true, false, 1f, TimeSpan.Zero), (timer.IsFinished, timer.JustFinished, timer.Fraction, timer.Remaining));
		Assert.Equal((0, S(1)), (timer.TimesFinishedThisTick, timer.Elapsed));
	}

	[Fact]
	public void ARepeatingTimerKeepsWhatIsOver()
	{
		var timer = Time.Timer.FromSeconds(1, TimerMode.Repeating);
		timer.Tick(S(1.25));
		Assert.Equal((true, true, 1, S(0.25)), (timer.IsFinished, timer.JustFinished, timer.TimesFinishedThisTick, timer.Elapsed));
		timer.Tick(S(0.25));
		Assert.Equal((false, false, 0, S(0.5)), (timer.IsFinished, timer.JustFinished, timer.TimesFinishedThisTick, timer.Elapsed));
		timer.Tick(S(3.5));
		Assert.Equal((4, TimeSpan.Zero, S(1)), (timer.TimesFinishedThisTick, timer.Elapsed, timer.Remaining));
	}

	[Theory]
	[InlineData(TimerMode.Once)]
	[InlineData(TimerMode.Repeating)]
	public void APausedTimerStands(TimerMode mode)
	{
		var timer = Time.Timer.FromSeconds(1, mode);
		timer.Tick(S(0.5));
		timer.Pause();
		Assert.False(timer.Tick(S(9)).JustFinished);
		Assert.Equal((true, S(0.5)), (timer.IsPaused, timer.Elapsed));
		timer.Unpause();
		Assert.True(timer.Tick(S(0.5)).JustFinished);

		// Paused in the tick it finished in: that was one tick.
		timer.Pause();
		timer.Tick(S(1));
		Assert.Equal((mode == TimerMode.Once, false), (timer.IsFinished, timer.JustFinished));
	}

	[Fact]
	public void ResetBeginsAnewAndKeepsThePause()
	{
		var timer = Time.Timer.FromSeconds(1, TimerMode.Once);
		timer.Tick(S(2));
		timer.Pause();
		timer.Reset();
		Assert.Equal((false, false, TimeSpan.Zero, true), (timer.IsFinished, timer.JustFinished, timer.Elapsed, timer.IsPaused));
		timer.Unpause();
		Assert.True(timer.Tick(S(1)).JustFinished);
	}

	[Fact]
	public void TheDurationMayChange()
	{
		var timer = Time.Timer.FromSeconds(2, TimerMode.Repeating);
		timer.Tick(S(1.5));
		timer.Duration = S(0.5);
		Assert.Equal((TimeSpan.Zero, 1f, false), (timer.Remaining, timer.Fraction, timer.IsFinished));
		Assert.Equal(3, timer.Tick(TimeSpan.Zero).TimesFinishedThisTick);
	}

	[Theory]
	[InlineData(TimerMode.Once, 1)]
	[InlineData(TimerMode.Repeating, 3)]
	public void ATimerWithoutLengthFinishesAtOnce(TimerMode mode, int times)
	{
		var timer = new Time.Timer(TimeSpan.Zero, mode);
		Assert.Equal(1f, timer.Fraction);
		var finished = 0;
		for (var i = 0; i < 3; i++)
			finished += timer.Tick(S(1)).TimesFinishedThisTick;
		Assert.Equal(times, finished);
	}

	[Fact]
	public void TheShortestTimerDoesNotOverflow()
	{
		var timer = new Time.Timer(new TimeSpan(1), TimerMode.Repeating);
		Assert.Equal(int.MaxValue, timer.Tick(TimeSpan.FromDays(1)).TimesFinishedThisTick);
	}

	[Fact]
	public void NegativeTimesThrow()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => Time.Timer.FromSeconds(-1, TimerMode.Once));
		Assert.Throws<ArgumentOutOfRangeException>(() => { var t = new Time.Timer(); t.Tick(S(-1)); });
		Assert.Throws<ArgumentOutOfRangeException>(() => { var s = new Time.Stopwatch(); s.Tick(S(-1)); });
	}

	[Fact]
	public void AStopwatchAddsUpUnlessPaused()
	{
		var watch = new Time.Stopwatch();
		watch.Tick(S(1)).Tick(S(0.5));
		watch.Pause();
		watch.Tick(S(9));
		Assert.Equal((S(1.5), true), (watch.Elapsed, watch.IsPaused));
		watch.Unpause();
		watch.Tick(S(1));
		Assert.Equal(S(2.5), watch.Elapsed);
		watch.Reset();
		Assert.Equal(TimeSpan.Zero, watch.Elapsed);
	}

	[Fact]
	public void ATimerInAComponentAndInALocalGoesOn()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new TimePlugin());
		app.GetWorld().Entity().Set(new Cooldown { Timer = Time.Timer.FromSeconds(1, TimerMode.Once) });
		var log = new List<string>();
		app.AddSystem((Query<Data<Cooldown>> cooldowns, Res<Time> time, Local<Time.Stopwatch> watch) =>
		{
			watch.Value.Tick(time.Value.Delta);
			foreach (var (_, cooldown) in cooldowns)
			{
				if (cooldown.Ref.Timer.Tick(time.Value.Delta).JustFinished)
					log.Add($"{watch.Value.Elapsed.TotalSeconds}");
			}
		}).InStage(Stage.Update).Build();
		app.GetResource<Time>().Frame = 0.5f;
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Equal(["1"], log);
	}

	[Fact]
	public void ConditionsByTheTimeOfTheGameOfTheStepAndByRealTime()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new TimePlugin());
		int game = 0, step = 0, real = 0;
		app.AddSystem(() => game++).InStage(Stage.Update).RunIf(app.OnTimer(S(0.5))).Build();
		app.AddSystem(() => step++).InStage(Stage.FixedUpdate).RunIf(app.OnTimer(S(1 / 32.0))).Build();
		app.AddSystem(() => real++).InStage(Stage.Update).RunIf(app.OnRealTimer(S(0.5))).Build();
		app.GetResource<Time>().Frame = 0.25f;
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Equal((2, 32, 2), (game, step, real)); // a second has 64 steps
		app.GetResource<Time.Virtual>().Pause();
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Equal((2, 32, 4), (game, step, real));
	}

	[Fact]
	public void AnEarlierConditionStopsTheTimer()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new TimePlugin());
		var open = false;
		var ran = 0;
		app.AddSystem(() => ran++).InStage(Stage.Update).RunIf(_ => open).RunIf(app.OnTimer(S(1))).Build();
		app.GetResource<Time>().Frame = 0.5f;
		app.Update();
		app.Update();
		open = true;
		app.Update();
		Assert.Equal(0, ran);
		app.Update();
		Assert.Equal(1, ran);
	}
}
