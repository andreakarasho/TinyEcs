using System;
using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class AmbiguitiesTests
	{
		private struct Pos { public int X; }
		private struct Vel { public int X; }
		private enum Screen { A }

		// A pair is named in the order it runs, which TINYECS_SHUFFLE would change.
		private static App NewApp() => new(new World(), ThreadingMode.Single) { ShuffleSeed = null };

		private static void WritePos(Query<Data<Pos>> _) { }
		private static void ReadPos(Query<View<Pos>> _) { }
		private static void HasPos(Query<View<Vel>, With<Pos>> _) { }
		private static void Queue(Commands _) { }

		private static ISystemConfigurator Add<T>(App app, Action<T> system, string label) where T : ISystemParam, new()
			=> app.AddSystem(system).InStage(Stage.Update).Label(label);

		private static string[] Find(App app)
			=> app.FindAmbiguities().Select(a => a.ToString()).ToArray();

		[Fact]
		public void TwoSystemsOnTheSameDataWithNoOrderAreReported()
		{
			var app = NewApp();
			Add<Query<Data<Pos>>>(app, WritePos, "write").Build();
			Add<Query<View<Pos>>>(app, ReadPos, "read").Build();

			var found = Assert.Single(app.FindAmbiguities());
			Assert.Equal(("Update", "write", "read"), (found.Schedule, found.First, found.Second));
			Assert.Equal(new[] { typeof(Pos) }, found.Conflicts);
			Assert.Equal("Update: write and read, on Pos", found.ToString());
		}

		[Fact]
		public void AnOrderEvenThroughAnotherSystemIsNone()
		{
			var app = NewApp();
			Add<Query<Data<Pos>>>(app, WritePos, "first").Build();
			Add<Commands>(app, Queue, "between").After("first").Build();
			Add<Query<Data<Pos>>>(app, WritePos, "last").After("between").Build();
			Assert.Empty(Find(app));
		}

		[Fact]
		public void SetsOrderToo()
		{
			SystemSet a = new("a"), b = new("b");
			var app = NewApp();
			app.ConfigureSets(a, b).Chain();
			Add<Query<Data<Pos>>>(app, WritePos, "last").InSet(b).Build();
			Add<Query<Data<Pos>>>(app, WritePos, "first").InSet(a).Build();
			Assert.Empty(Find(app));
		}

		[Fact]
		public void ReadersCommandsEventsAndWhoOnlyAsksForPresenceAreNone()
		{
			var app = NewApp();
			Add<Query<View<Pos>>>(app, ReadPos, "read 1").Build();
			Add<Query<View<Pos>>>(app, ReadPos, "read 2").Build();
			Add<Commands>(app, Queue, "queue 1").Build();
			Add<Commands>(app, Queue, "queue 2").Build();
			app.AddSystem(new ApplyDeferred()).InStage(Stage.Update).Build();
			Assert.Empty(Find(app));

			app = NewApp();
			Add<Query<Data<Pos>>>(app, WritePos, "write").Build();
			Add<Query<View<Vel>, With<Pos>>>(app, HasPos, "has").Build();
			Add<EventWriter<int>>(app, _ => { }, "send").Build();
			Add<EventReader<int>>(app, _ => { }, "receive").Build();
			Assert.Empty(Find(app));
		}

		[Fact]
		public void ASystemThatTakesTheWorldConflictsWithAll()
		{
			var app = NewApp();
			app.AddSystem(new FunctionalSystem(_ => { })).InStage(Stage.Update).Label("exclusive").Build();
			Add<Query<View<Pos>>>(app, ReadPos, "read").Build();
			Assert.Equal(new[] { "Update: exclusive and read, on World" }, Find(app));
		}

		[Fact]
		public void TransitionSystemsAreChecked()
		{
			var app = NewApp();
			app.AddState(Screen.A);
			app.AddSystem((Query<Data<Pos>> q) => WritePos(q)).OnEnter(Screen.A).Label("one").Build();
			app.AddSystem((Query<Data<Pos>> q) => WritePos(q)).OnEnter(Screen.A).Label("two").Build();
			app.AddSystem((Query<Data<Pos>> q) => WritePos(q)).OnExit(Screen.A).Label("alone").Build();
			Assert.Equal(new[] { "OnEnter(A): one and two, on Pos" }, Find(app));
		}

		// It asked the other stage's system to run in this one too.
		[Fact]
		public void AnOrderAgainstASystemOfAnotherStageAddsNothing()
		{
			var app = NewApp();
			var log = new List<string>();
			app.AddSystem((Commands _) => log.Add("update")).InStage(Stage.Update).Label("update").Build();
			app.AddSystem((Commands _) => log.Add("post")).InStage(Stage.PostUpdate).After("update").Build();
			app.Update();
			Assert.Equal(new[] { "update", "post" }, log);
		}
	}
}
