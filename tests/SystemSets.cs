using System.Collections.Generic;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class SystemSetTests
	{
		private sealed class Flag { public bool On; }

		private static readonly SystemSet A = new("a");
		private static readonly SystemSet B = new("b");
		private static readonly SystemSet C = new("c");
		private static readonly SystemSet Outer = new("outer");

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void ChainedSetsRunInChainOrderWhateverTheDeclarationOrder(ThreadingMode mode)
		{
			var app = new App(new World(), mode);
			var executed = new List<string>();
			app.ConfigureSets(A, B, C).Chain();

			app.AddSystem(() => { lock (executed) executed.Add("c"); }).InStage(Stage.Update).InSet(C).Build();
			app.AddSystem(() => { lock (executed) executed.Add("b1"); }).InStage(Stage.Update).InSet(B).Build();
			app.AddSystem(() => { lock (executed) executed.Add("a"); }).InStage(Stage.Update).InSet(A).Build();
			app.AddSystem(() => { lock (executed) executed.Add("b2"); }).InStage(Stage.Update).InSet(B).Build();

			app.Run();

			Assert.Equal(4, executed.Count);
			Assert.Equal("a", executed[0]);
			Assert.Equal("c", executed[3]);
		}

		[Fact]
		public void SystemOrdersAgainstASetDeclaredLater()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var executed = new List<string>();

			app.AddSystem(() => executed.Add("after")).InStage(Stage.Update).After(A).Build();
			app.AddSystem(() => executed.Add("before")).InStage(Stage.Update).Before(A).Build();
			app.AddSystem(() => executed.Add("a")).InStage(Stage.Update).InSet(A).Build();

			app.Run();

			Assert.Equal(new[] { "before", "a", "after" }, executed);
		}

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void SetConditionIsEvaluatedOncePerStageRunAndSharedByItsSystems(ThreadingMode mode)
		{
			var app = new App(new World(), mode);
			app.AddResource(new Flag { On = true });
			var evaluations = 0;
			var ran = new List<string>();
			app.ConfigureSets(A).RunIf((Res<Flag> f) => { evaluations++; return f.Value.On; });

			// The first system turns the flag off: the second still runs, on the cached answer.
			app.AddSystem((ResMut<Flag> f) => { f.Value.On = false; lock (ran) ran.Add("first"); })
				.InStage(Stage.Update).InSet(A).SingleThreaded().Build();
			app.AddSystem(() => { lock (ran) ran.Add("second"); }).InStage(Stage.Update).InSet(A).Chain().Build();

			app.Run();
			Assert.Equal(new[] { "first", "second" }, ran);
			Assert.Equal(1, evaluations);

			app.Run();
			Assert.Equal(2, ran.Count);
			Assert.Equal(2, evaluations);
		}

		[Fact]
		public void NestedSetTakesItsParentsConditionAndOrdering()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var flag = new Flag { On = false };
			var executed = new List<string>();
			app.ConfigureSets(A).InSet(Outer);
			app.ConfigureSets(Outer).RunIf(_ => flag.On).After(B);

			app.AddSystem(() => executed.Add("a")).InStage(Stage.Update).InSet(A).Build();
			app.AddSystem(() => executed.Add("b")).InStage(Stage.Update).InSet(B).Build();

			app.Run();
			Assert.Equal(new[] { "b" }, executed);

			flag.On = true;
			executed.Clear();
			app.Run();
			Assert.Equal(new[] { "b", "a" }, executed);
		}

		[Fact]
		public void SetOrderingOnlyLinksSystemsOfTheSameStage()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var executed = new List<string>();
			app.ConfigureSets(A, B).Chain();

			app.AddSystem(() => executed.Add("b-update")).InStage(Stage.Update).InSet(B).Build();
			app.AddSystem(() => executed.Add("a-post")).InStage(Stage.PostUpdate).InSet(A).Build();

			app.Run();

			Assert.Equal(new[] { "b-update", "a-post" }, executed);
		}

		[Fact]
		public void SetNestedInItselfThrows()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.ConfigureSets(A).InSet(B);
			app.ConfigureSets(B).InSet(A);
			app.AddSystem(() => { }).InStage(Stage.Update).InSet(A).Build();

			Assert.Throws<System.InvalidOperationException>(() => app.Run());
		}

		private struct Marker { }

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void ApplyDeferredMakesQueuedSpawnsVisibleLaterInTheStage(ThreadingMode mode)
		{
			var app = new App(new World(), mode);
			var seenWithSync = -1;
			var seenWithout = -1;
			app.ConfigureSets(A, B, C).Chain();

			app.AddSystem((Commands c) => { c.Spawn().Insert(new Marker()); }).InStage(Stage.Update).InSet(A).Build();
			app.AddSystem((Query<Data<Marker>> q) => { seenWithout = q.Count(); }).InStage(Stage.Update).InSet(B).Build();
			app.AddSystem(new ApplyDeferred()).InStage(Stage.Update).After(B).Before(C).Build();
			app.AddSystem((Query<Data<Marker>> q) => { seenWithSync = q.Count(); }).InStage(Stage.Update).InSet(C).Build();

			app.Run();

			Assert.Equal(0, seenWithout);
			Assert.Equal(1, seenWithSync);
		}

		private enum Phase { Off, On }

		[Fact]
		public void TransitionSystemsOrderBySetsWhateverTheRegistrationOrder()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var log = new List<string>();
			app.AddState(Phase.Off);
			app.ConfigureSets(A, B).Chain();

			app.AddSystem(() => log.Add("exit-b")).OnExit(Phase.Off).InSet(B).Build();
			app.AddSystem(() => log.Add("exit-a")).OnExit(Phase.Off).InSet(A).Build();
			app.AddSystem(() => log.Add("enter-after-a")).OnEnter(Phase.On).After(A).Build();
			app.AddSystem(() => log.Add("enter-a")).OnEnter(Phase.On).InSet(A).Build();

			app.Run();
			app.SetState(Phase.On);
			app.Run();

			Assert.Equal(new[] { "exit-a", "exit-b", "enter-a", "enter-after-a" }, log);
		}

		[Fact]
		public void TransitionOrderingRunsNoSystemOfAnotherBatch()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var log = new List<string>();
			app.AddState(Phase.Off);

			app.AddSystem(() => log.Add("enter-off")).OnEnter(Phase.Off).InSet(A).Build();
			app.AddSystem(() => log.Add("update-a")).InStage(Stage.Update).InSet(A).Build();
			app.AddSystem(() => log.Add("enter-on")).OnEnter(Phase.On).After(A).Build();

			app.Run();
			log.Clear();
			app.SetState(Phase.On);
			app.Run();

			Assert.Equal(new[] { "update-a", "enter-on" }, log);
		}

		[Fact]
		public void ApplyDeferredRunsTheObserversItsFlushTriggers()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var log = new List<string>();
			app.AddObserver<OnInsert<Marker>>(t => log.Add("observer"));

			app.AddSystem((Commands c) => { c.Spawn().Insert(new Marker()); }).InStage(Stage.Update).Build();
			app.AddSystem(new ApplyDeferred()).InStage(Stage.Update).Chain().Build();
			app.AddSystem(() => log.Add("after")).InStage(Stage.Update).Chain().Build();

			app.Run();

			Assert.Equal(new[] { "observer", "after" }, log);
		}
	}
}
