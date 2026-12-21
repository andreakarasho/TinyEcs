using System;
using System.Collections.Generic;
using System.IO;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class SchedulesTests
	{
		private struct Marker { public int Value; }
		private enum Screen { A, B }

		private static App NewApp() => new(new World(), ThreadingMode.Single);

		[Fact]
		public void ScheduleIsNotPartOfTheFrame()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Core2d");
			var ran = 0;
			app.AddSchedule(schedule);
			app.AddSystem(() => ran++).InStage(schedule).Build();

			app.Update();
			Assert.Equal(0, ran);
			app.RunSchedule(schedule);
			Assert.Equal(1, ran);
			app.RunSchedule(schedule);
			Assert.Equal(2, ran);
			app.Update();
			Assert.Equal(2, ran);
		}

		[Fact]
		public void ScheduleAppliesCommands()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Spawn");
			var inserted = 0;
			app.AddSchedule(schedule).AddObserver<OnInsert<Marker>>(t => inserted = t.Component.Value);
			ulong id = 0;
			app.AddSystem((Commands c) => { id = c.Spawn().Insert(new Marker { Value = 5 }).Id; }).InStage(schedule).Build();

			app.Update();
			app.RunSchedule(schedule);
			Assert.Equal(5, app.GetWorld().Get<Marker>(id).Value);
			Assert.Equal(5, inserted);
		}

		// Sets, their conditions and a system added after the first run work as in a stage.
		[Fact]
		public void ScheduleIsOrderedLikeAStage()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Core2d");
			SystemSet first = new("first"), second = new("second");
			var ran = new List<string>();
			var evaluated = 0;
			app.AddSchedule(schedule);
			app.ConfigureSets(first, second).Chain();
			app.ConfigureSets(second).RunIf(_ => ++evaluated > 0);
			app.AddSystem(() => ran.Add("b")).InStage(schedule).InSet(second).Build();
			app.RunSchedule(schedule);
			app.AddSystem(() => ran.Add("a")).InStage(schedule).InSet(first).Build();
			app.RunSchedule(schedule);

			Assert.Equal(new[] { "b", "a", "b" }, ran);
			Assert.Equal(2, evaluated);
		}

		[Fact]
		public void EventsReachTheNextSchedule()
		{
			var app = NewApp();
			Stage send = Stage.Custom("Send"), read = Stage.Custom("Read");
			var got = 0;
			app.AddSchedule(send).AddSchedule(read);
			app.AddSystem((EventWriter<Marker> w) => w.Send(new Marker { Value = 3 })).InStage(send).Build();
			app.AddSystem((EventReader<Marker> r) => { foreach (var e in r) got += e.Value; }).InStage(read).Build();

			app.Update();
			app.RunSchedule(send);
			app.RunSchedule(read);
			app.RunSchedule(read);
			Assert.Equal(3, got);
		}

		[Fact]
		public void RunScheduleInsideASystemThrows()
		{
			var app = NewApp();
			Stage schedule = Stage.Custom("Core2d"), nested = Stage.Custom("Nested");
			Exception? inFrame = null, inSchedule = null;
			app.AddSchedule(schedule).AddSchedule(nested);
			app.AddSystem(() => { inFrame = Record.Exception(() => app.RunSchedule(schedule)); }).InStage(Stage.Update).Build();
			app.AddSystem(() => { inSchedule = Record.Exception(() => app.RunSchedule(nested)); }).InStage(schedule).Build();

			app.Update();
			Assert.IsType<InvalidOperationException>(inFrame);
			Assert.Null(inSchedule);
			app.RunSchedule(schedule);
			Assert.IsType<InvalidOperationException>(inSchedule);
		}

		// No frame is running, but the world is: what the schedule queues would not be applied on return.
		[Theory]
		[InlineData("delete")]
		[InlineData("trigger")]
		[InlineData("merge")]
		public void RunScheduleInsideAnObserverBetweenFramesThrows(string how)
		{
			var app = NewApp();
			var world = app.GetWorld();
			var schedule = Stage.Custom("Core2d");
			int ran = 0, observed = 0;
			Exception? thrown = null;
			void Try()
			{
				observed++;
				thrown = Record.Exception(() => app.RunSchedule(schedule));
			}
			app.AddSchedule(schedule).AddSystem(() => ran++).InStage(schedule).Build();
			app.AddObserver<OnDespawn>(_ => Try());
			app.AddObserver<On<Marker>>(_ => Try());
			app.Update();

			var e = world.Entity().ID;
			if (how == "delete")
				world.Delete(e);
			else if (how == "trigger")
				world.EmitTrigger(e, new Marker());
			else
				world.Deferred(w => w.Delete(e));

			Assert.Equal(1, observed);
			Assert.IsType<InvalidOperationException>(thrown);
			Assert.Equal(0, ran);
			app.RunSchedule(schedule);
			Assert.Equal(1, ran);
		}

		[Fact]
		public void AStateQueuedInAScheduleChangesOnceAtTheNextUpdate()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Core2d");
			var log = new List<string>();
			app.AddState(Screen.A).AddSchedule(schedule);
			app.AddSystem((ResMut<NextState<Screen>> next) => next.Value.Set(Screen.B)).InStage(schedule).Build();
			app.AddSystem(() => log.Add("exit A")).OnExit(Screen.A).Build();
			app.AddSystem(() => log.Add("enter B")).OnEnter(Screen.B).Build();
			app.Update();

			app.RunSchedule(schedule);
			app.RunSchedule(schedule);
			Assert.Empty(log);
			Assert.Equal(Screen.A, app.GetState<Screen>());
			app.Update();
			Assert.Equal(new[] { "exit A", "enter B" }, log);
			Assert.Equal(Screen.B, app.GetState<Screen>());
			app.Update();
			Assert.Equal(2, log.Count);
		}

		// As the documentation of RunSchedule says.
		[Fact]
		public void EventObserversWaitForTheNextUpdate()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Core2d");
			var got = 0;
			app.AddSchedule(schedule).RegisterGlobalObserver<Marker>(m => got += m.Value);
			app.AddSystem((EventWriter<Marker> w) => w.Send(new Marker { Value = 3 })).InStage(schedule).Build();
			app.Update();

			app.RunSchedule(schedule);
			Assert.Equal(0, got);
			app.Update();
			Assert.Equal(3, got);
			app.Update();
			Assert.Equal(3, got);
		}

		[Fact]
		public void AThrowingSystemLeavesTheScheduleRunnable()
		{
			var app = NewApp();
			var schedule = Stage.Custom("Core2d");
			var throws = true;
			var ran = 0;
			app.AddSchedule(schedule);
			app.AddSystem(() => { if (throws) throw new ArgumentException("bug"); ran++; }).InStage(schedule).Build();

			Assert.Throws<ArgumentException>(() => app.RunSchedule(schedule));
			throws = false;
			app.RunSchedule(schedule);
			Assert.Equal(1, ran);
			Assert.False(app.GetWorld().IsDeferred);
		}

		// The render app: a second app driven by one system of the first.
		[Fact]
		public void RunScheduleOfAnotherAppInsideASystem()
		{
			var inner = NewApp();
			var schedule = Stage.Custom("Core2d");
			int updated = 0, scheduled = 0;
			inner.AddSchedule(schedule);
			inner.AddSystem(() => updated++).InStage(Stage.Update).Build();
			inner.AddSystem((Commands c) => { scheduled++; c.Spawn().Insert(new Marker()); }).InStage(schedule).Build();
			for (var i = 0; i < 50; i++)
				inner.Update(); // the two worlds' ticks are far apart
			updated = 0;

			foreach (var mode in new[] { ThreadingMode.Single, ThreadingMode.Multi })
			{
				var outer = new App(new World(), mode);
				uint before = 0, afterUpdate = 0, afterSchedule = 0;
				outer.AddSystem(() =>
				{
					before = SystemTicks.Current;
					inner.Update();
					afterUpdate = SystemTicks.Current;
					inner.RunSchedule(schedule);
					inner.RunSchedule(schedule);
					afterSchedule = SystemTicks.Current;
				}).InStage(Stage.Update).SingleThreaded().Build();

				outer.Update();
				Assert.NotEqual(0u, before);
				Assert.Equal(before, afterUpdate);
				Assert.Equal(before, afterSchedule);
			}

			Assert.Equal(2, updated);
			Assert.Equal(4, scheduled);
			var markers = 0;
			foreach (var _ in inner.GetWorld().Query<Data<Marker>>())
				markers++;
			Assert.Equal(4, markers);
		}

		// Several systems of one batch, so some run on the pool's threads.
		[Fact]
		public void AnotherAppRunFromAWorkerKeepsTheTick()
		{
			var app = new App(new World(), ThreadingMode.Multi);
			using var all = new System.Threading.Barrier(2);
			var kept = 0;
			void Run()
			{
				all.SignalAndWait(TimeSpan.FromSeconds(5)); // two threads at once: one is a worker
				var before = SystemTicks.Current;
				var inner = NewApp();
				inner.AddSystem(() => { }).InStage(Stage.Update).Build(); // without a system it takes no tick
				inner.Update();
				if (SystemTicks.Current == before)
					System.Threading.Interlocked.Increment(ref kept);
			}
			app.AddSystem((Local<int> _) => Run()).InStage(Stage.Update).Build();
			app.AddSystem((Local<int> _) => Run()).InStage(Stage.Update).Build();

			for (var i = 0; i < 20; i++)
				app.Update();
			Assert.Equal(40, kept);
		}

		[Fact]
		public void RunsBeforeTheFirstUpdateAndEmpty()
		{
			var app = NewApp();
			Stage empty = Stage.Custom("Empty"), schedule = Stage.Custom("Core2d");
			var order = new List<string>();
			app.AddSchedule(empty).AddSchedule(schedule).AddSchedule(schedule);
			app.AddSystem(() => order.Add("schedule")).InStage(schedule).Build();
			app.AddSystem(() => order.Add("startup")).InStage(Stage.Startup).Build();

			app.RunSchedule(empty);
			app.RunSchedule(schedule);
			app.Update();
			app.RunSchedule(empty);
			Assert.Equal(new[] { "schedule", "startup" }, order);
		}

		[Fact]
		public void UnknownScheduleThrows()
		{
			var app = NewApp();
			var e = Assert.Throws<InvalidOperationException>(() => app.RunSchedule(Stage.Custom("Nowhere")));
			Assert.Contains("Nowhere", e.Message);
			e = Assert.Throws<InvalidOperationException>(() => app.RunSchedule(Stage.Update));
			Assert.Contains("Update", e.Message);
		}

		[Fact]
		public void AStageIsEitherOfTheFrameOrASchedule()
		{
			var app = NewApp();
			Stage late = Stage.Custom("Late"), schedule = Stage.Custom("Core2d");
			app.AddSystem(() => { }).InStage(late).Build();
			app.AddSchedule(schedule);

			Assert.Throws<InvalidOperationException>(() => app.AddSchedule(late));
			Assert.Throws<InvalidOperationException>(() => app.AddStage(schedule));
			Assert.Throws<InvalidOperationException>(() => app.AddStage(late).After(schedule));
		}

		// The least of a few runs of 100 updates: now and then the test process itself adds a few KB to the
		// counter, once, which a loop that only reads the clock sees too. What Update allocates is in every run.
		internal static long AllocatedByWarmUpdates(App app)
		{
			for (var i = 0; i < 50; i++)
				app.Update();

			var least = long.MaxValue;
			for (var run = 0; run < 5; run++)
			{
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 100; i++)
					app.Update();
				least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
			}
			return least;
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void EmptyUpdateAllocatesNothing(bool withState)
		{
			var app = NewApp();
			if (withState)
				app.AddState(Screen.A);
			Assert.Equal(0, AllocatedByWarmUpdates(app));
		}

		[Fact]
		public void AStateChangeLastsOneFrame()
		{
			var app = NewApp();
			app.AddState(Screen.A);
			app.Update();
			var changed = new List<bool>();
			app.AddSystem((Res<State<Screen>> s) => changed.Add(s.Value.IsChanged)).InStage(Stage.Update).Build();

			app.SetState(Screen.B);
			app.Update();
			app.Update();
			Assert.Equal(new[] { true, false }, changed);
		}

		[Fact]
		public void ReportErrorReachesTheHandler()
		{
			var app = NewApp();
			(string, Exception)? got = null;
			app.SetErrorHandler((source, e) => got = (source, e));
			var error = new InvalidOperationException("bad shader");

			app.ReportError("sprite", error);
			Assert.Equal(("sprite", error), got);
		}

		[Fact]
		public void ReportErrorWithoutHandlerDoesNotThrow()
		{
			var stderr = Console.Error;
			var written = new StringWriter();
			Console.SetError(written);
			try
			{
				NewApp().ReportError("sprite", new InvalidOperationException("bad shader"));
			}
			finally
			{
				Console.SetError(stderr);
			}
			Assert.Contains("sprite", written.ToString());
			Assert.Contains("bad shader", written.ToString());
		}
	}
}
