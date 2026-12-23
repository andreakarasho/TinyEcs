using System;
using System.Collections.Generic;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ErrorHandlingTests
	{
		private struct Hp { public int Value; }
		private struct Marker { public int Value; }
		private struct Boom { public int Value; }

		private static void UpdateIgnoringErrors(App app)
		{
			try { app.Update(); } catch (InvalidOperationException) { }
		}

		// Spawns a Marker through Commands and says whether the world applied it.
		private static bool CommandsStillApply(App app, Action update)
		{
			update();
			update();
			var n = 0;
			foreach (var _ in app.GetWorld().Query<Data<Marker>>())
				n++;
			return n > 0;
		}

		[Fact]
		public void AThrowingObserverDoesNotLeaveTheWorldDeferred()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddObserver<OnInsert<Hp>>(_ => throw new InvalidOperationException("bug"));
			var frame = 0;
			app.AddSystem((Commands c) =>
			{
				if (frame++ == 0) c.Spawn().Insert(new Hp());
				else c.Spawn().Insert(new Marker());
			}).InStage(Stage.Update).Build();

			Assert.True(CommandsStillApply(app, () => UpdateIgnoringErrors(app)));
			Assert.False(app.GetWorld().IsDeferred);
		}

		// OnRemove runs inside the deferred merge, unlike OnInsert.
		[Fact]
		public void AnObserverThrowingInsideTheMergeDoesNotLeaveTheWorldMerging()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddObserver<OnRemove<Hp>>(_ => throw new InvalidOperationException("bug"));
			var id = app.GetWorld().Entity().Set(new Hp()).ID;
			var frame = 0;
			app.AddSystem((Commands c) =>
			{
				if (frame++ == 0) c.Entity(id).Remove<Hp>();
				else c.Spawn().Insert(new Marker());
			}).InStage(Stage.Update).Build();

			Assert.True(CommandsStillApply(app, () => UpdateIgnoringErrors(app)));
			Assert.False(app.GetWorld().IsMerging);
		}

		private static List<string> Record(App app)
		{
			var errors = new List<string>();
			app.SetErrorHandler((source, e) => { lock (errors) errors.Add($"{source}: {e.Message}"); });
			return errors;
		}

		private static void ThrowingSystem(Commands c)
		{
			c.Spawn().Insert(new Boom());
			throw new InvalidOperationException("bug");
		}

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void TheFrameGoesOnPastAThrowingSystem(ThreadingMode mode)
		{
			var app = new App(new World(), mode);
			var errors = Record(app);
			int sameStage = 0, laterStage = 0;
			var throwing = ThrowingSystem;
			app.AddSystem(throwing).InStage(Stage.Update).Build();
			app.AddSystem(() => sameStage++).InStage(Stage.Update).Build();
			app.AddSystem(() => laterStage++).InStage(Stage.PostUpdate).Build();

			app.Update();
			app.Update();

			Assert.Equal(new[] { "ErrorHandlingTests.ThrowingSystem: bug", "ErrorHandlingTests.ThrowingSystem: bug" }, errors);
			Assert.Equal(2, sameStage);
			Assert.Equal(2, laterStage);
			// The commands of a run that failed are dropped, not applied by the next one.
			foreach (var _ in app.GetWorld().Query<Data<Boom>>())
				Assert.Fail("a failed run's commands were applied");
		}

		[Fact]
		public void WithoutAHandlerTheExceptionReachesTheCaller()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var throwing = ThrowingSystem;
			app.AddSystem(throwing).InStage(Stage.Update).Build();
			Assert.Throws<InvalidOperationException>(() => app.Update());
		}

		// Without workers the thread that got the exception has to go on with the others itself.
		[Theory]
		[InlineData(0)]
		[InlineData(4)]
		public void WithoutAHandlerTheOthersOfAParallelBatchStillRun(int workers)
		{
			using var executor = new ThreadedSystemExecutor(workers);
			var app = new App(new World(), executor);
			int second = 0, third = 0;
			app.AddSystem((Local<int> _) => throw new InvalidOperationException("bug")).InStage(Stage.Update).Build();
			app.AddSystem((Local<int> _) => { second++; }).InStage(Stage.Update).Build();
			app.AddSystem((Local<int> _) => { third++; }).InStage(Stage.Update).Build();

			for (var frame = 1; frame <= 3; frame++)
			{
				Assert.Equal("bug", Assert.Throws<InvalidOperationException>(() => app.Update()).Message);
				Assert.Equal((frame, frame), (second, third));
			}
		}

		[Fact]
		public void AThrowingConditionSkipsItsSystem()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var errors = Record(app);
			var set = new SystemSet("gated");
			var ran = 0;
			app.ConfigureSets(set).RunIf(_ => throw new InvalidOperationException("set condition"));
			app.AddSystem(() => ran++).InStage(Stage.Update).RunIf(_ => throw new InvalidOperationException("condition")).Build();
			app.AddSystem(() => ran++).InStage(Stage.Update).InSet(set).Build();

			app.Update();

			Assert.Equal(0, ran);
			Assert.Equal(2, errors.Count);
			Assert.Contains(errors, e => e.EndsWith(": condition"));
			Assert.Contains("gated: set condition", errors);
		}

		[Fact]
		public void TheOtherObserversRunPastAThrowingOne()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var errors = Record(app);
			int inserted = 0, removed = 0, events = 0;
			app.AddObserver<OnInsert<Hp>>(_ => throw new InvalidOperationException("insert"));
			app.AddObserver<OnInsert<Hp>>(_ => inserted++);
			app.AddObserver<OnRemove<Hp>>(_ => throw new InvalidOperationException("remove"));
			app.AddObserver<OnRemove<Hp>>(_ => removed++);
			app.RegisterGlobalObserver<int>(_ => throw new InvalidOperationException("event"));
			app.RegisterGlobalObserver<int>(_ => events++);
			ulong id = 0;
			app.AddSystem((Commands c, EventWriter<int> w) =>
			{
				if (id == 0) { id = c.Spawn().Insert(new Hp()).Id; w.Send(1); }
				else if (c.Exists(id)) c.Entity(id).Despawn();
			}).InStage(Stage.Update).Build();

			app.Update();
			app.Update();

			Assert.Equal((1, 1, 1), (inserted, removed, events));
			Assert.Equal(3, errors.Count);
			Assert.False(app.GetWorld().Exists(id));
		}

		private enum Screen { A, B }

		[Fact]
		public void AStateTransitionGoesOnPastAThrowingSystem()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var errors = Record(app);
			var entered = 0;
			app.AddState(Screen.A);
			app.AddSystem(() => throw new InvalidOperationException("exit")).OnExit(Screen.A).Build();
			app.AddSystem(() => entered++).OnEnter(Screen.B).Build();
			app.AddSystem((ResMut<NextState<Screen>> next) => next.Value.Set(Screen.B)).InStage(Stage.Update).Build();

			app.Update();

			Assert.Equal(1, entered);
			Assert.Single(errors);
		}
	}
}
