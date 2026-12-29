using TinyEcs.Bevy;

namespace TinyEcs.Tests
{
	/// <summary>What may not run beside a system, does not; and several threads give what one gives.</summary>
	public class ParallelSafetyTests
	{
		private sealed class A { public int Value; }
		private sealed class B { public int Value; }
		private struct Hit;

		// Who is inside of it, and whether two ever were.
		private sealed class Room
		{
			private int _inside;
			public bool WasShared;

			public void Stay()
			{
				if (Interlocked.Increment(ref _inside) > 1)
					WasShared = true;
				Thread.Sleep(30);
				Interlocked.Decrement(ref _inside);
			}
		}

		private readonly Room _room = new();

		private App NewApp(ThreadingMode mode = ThreadingMode.Multi)
		{
			var app = new App(mode);
			app.AddResource(new A());
			app.AddResource(new B());
			return app;
		}

		[Fact]
		public void Systems_that_name_different_things_do_meet()
		{
			var app = NewApp();
			app.AddSystem((ResMut<A> _) => _room.Stay()).InStage(Stage.Update).Build();
			app.AddSystem((ResMut<B> _) => _room.Stay()).InStage(Stage.Update).Build();
			for (var i = 0; i < 20 && !_room.WasShared; i++)
				app.Update();
			Assert.True(_room.WasShared); // else the tests below prove nothing
		}

		[Fact]
		public void A_system_that_gets_the_world_runs_alone()
		{
			var app = NewApp();
			app.AddSystem((ResMut<A> _) => _room.Stay()).InStage(Stage.Update).Build();
			app.AddSystem((World _) => _room.Stay()).InStage(Stage.Update).Build();
			app.AddSystem((ResMut<B> _) => _room.Stay()).InStage(Stage.Update).Build();
			app.AddSystem(() => _room.Stay()).InStage(Stage.Update).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			Assert.False(_room.WasShared);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_condition_does_not_run_beside_a_system(bool isOfASet)
		{
			var set = new SystemSet("conditioned");
			var app = NewApp();
			app.AddSystem((ResMut<A> _) => _room.Stay()).InStage(Stage.Update).Build();
			bool Condition(World _) { _room.Stay(); return true; }
			if (isOfASet)
			{
				app.ConfigureSets(set).RunIf(Condition);
				app.AddSystem((ResMut<B> _) => { }).InStage(Stage.Update).InSet(set).Build();
			}
			else
				app.AddSystem((ResMut<B> _) => { }).InStage(Stage.Update).RunIf(Condition).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			Assert.False(_room.WasShared);
		}

		[Theory]
		[InlineData(ThreadingMode.Single, false)]
		[InlineData(ThreadingMode.Multi, false)]
		[InlineData(ThreadingMode.Single, true)]
		[InlineData(ThreadingMode.Multi, true)]
		public void A_condition_sees_what_a_system_before_it_wrote(ThreadingMode mode, bool isOfASet)
		{
			var set = new SystemSet("conditioned");
			var app = NewApp(mode);
			var (ran, frame) = (new List<int>(), 0);
			app.AddSystem((ResMut<A> a) => a.Value.Value++).InStage(Stage.Update).Build();
			var system = app.AddSystem((ResMut<B> _) => ran.Add(frame)).InStage(Stage.Update);
			if (isOfASet)
			{
				app.ConfigureSets(set).RunIf((Res<A> a) => a.Value.Value == 1);
				system.InSet(set).Build();
			}
			else
				system.RunIf((Res<A> a) => a.Value.Value == 1).Build();
			for (; frame < 3; frame++)
				app.Update();
			Assert.Equal([0], ran);
		}

		[Fact]
		public void What_a_condition_reads_is_an_ambiguity()
		{
			var app = NewApp();
			app.AddSystem((ResMut<A> _) => { }).InStage(Stage.Update).Label("writes").Build();
			app.AddSystem((ResMut<B> _) => { }).InStage(Stage.Update).Label("asks").RunIf((Res<A> _) => true).Build();
			var found = Assert.Single(app.FindAmbiguities());
			Assert.Equal(("writes", "asks"), (found.First, found.Second));
			Assert.Equal([typeof(A)], found.Conflicts);
		}

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void A_system_does_not_overtake_one_that_it_shares_data_with(ThreadingMode mode)
		{
			var app = NewApp(mode);
			var seen = new List<int>();
			app.AddSystem((ResMut<A> a) => a.Value.Value++).InStage(Stage.Update).Build();
			app.AddSystem((Res<A> a, ResMut<B> b) => b.Value.Value = a.Value.Value).InStage(Stage.Update).Build();
			app.AddSystem((Res<B> b) => seen.Add(b.Value.Value)).InStage(Stage.Update).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			Assert.Equal([1, 2, 3], seen);
		}

		[Theory]
		[InlineData(ThreadingMode.Single)]
		[InlineData(ThreadingMode.Multi)]
		public void Nothing_overtakes_a_system_that_gets_the_world(ThreadingMode mode)
		{
			var app = NewApp(mode);
			var seen = new List<int>();
			app.AddSystem((ResMut<B> _) => { }).InStage(Stage.Update).Build();
			app.AddSystem((World _) => app.GetResource<A>().Value++).InStage(Stage.Update).Build();
			app.AddSystem((Res<A> a) => seen.Add(a.Value.Value)).InStage(Stage.Update).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			Assert.Equal([1, 2, 3], seen);
		}

		[Fact]
		public void An_observer_does_not_run_beside_a_system()
		{
			var app = NewApp();
			var order = new List<string>();
			app.AddObserver<OnSpawn>(_ => { order.Add("spawn"); _room.Stay(); });
			app.AddObserver<On<Hit>>(_ => { order.Add("hit"); _room.Stay(); });
			app.AddObserver<OnDespawn>(_ => { order.Add("despawn"); _room.Stay(); });
			app.AddSystem((ResMut<A> _) => _room.Stay()).InStage(Stage.Update).Build();
			app.AddSystem((Commands commands) =>
			{
				commands.EmitTrigger(new Hit());
				commands.Spawn().Despawn();
			}).InStage(Stage.Update).Build();
			for (var i = 0; i < 3; i++)
				app.Update();
			Assert.False(_room.WasShared);
			Assert.Equal(Enumerable.Repeat(new[] { "spawn", "hit", "despawn" }, 3).SelectMany(x => x), order);
		}

		[Fact]
		public void The_commands_of_a_system_beside_one_that_throws_are_applied()
		{
			var app = NewApp();
			app.SetErrorHandler((_, _) => { });
			var hits = 0;
			app.AddObserver<On<Hit>>(_ => hits++);
			app.AddSystem((ResMut<A> _) => throw new InvalidOperationException()).InStage(Stage.Update).Build();
			app.AddSystem((Commands commands) => commands.EmitTrigger(new Hit())).InStage(Stage.Update).Build();
			app.Update();
			app.Update();
			Assert.Equal(2, hits);
		}
	}
}
