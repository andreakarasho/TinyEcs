using System;
using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ColumnTicksTests
	{
		private struct A { public int Value; }
		private struct B { public int Value; }
		private struct Other { public int Value; }

		private static bool AnyChangedSince(World world, uint tick)
		{
			var it = world.QueryBuilder().With<A>().Build().Iter();
			while (it.Next())
				if (it.ChangedSince<A>(tick))
					return true;
			return false;
		}

		[Fact]
		public void AColumnKnowsWhetherAnyRowChangedSinceATick()
		{
			var world = new World();
			var e = world.Entity().Set(new A());
			var before = world.CurrentTick;
			Assert.False(AnyChangedSince(world, before));

			world.Update();
			e.Set(new A { Value = 1 });
			Assert.True(AnyChangedSince(world, before));
			Assert.False(AnyChangedSince(world, world.CurrentTick));

			// A move to another archetype brings the change along, and is none by itself.
			world.Update();
			e.Set(new Other());
			Assert.True(AnyChangedSince(world, before));
			Assert.False(AnyChangedSince(world, before + 1));
		}

		// Skipping a column must never lose a change: random edits against a plain model, for consumers
		// that run now and then.
		[Theory]
		[InlineData(1)]
		[InlineData(2)]
		[InlineData(3)]
		public void ChangedAddedAndOrReportExactlyWhatAModelDoes(int seed)
		{
			var random = new Random(seed);
			var app = new App(new World(), ThreadingMode.Single);
			var world = app.GetWorld();
			HashSet<ulong> changedA = new(), addedA = new(), changedB = new(), alive = new(), hasA = new(), hasB = new();
			var runConsumers = false;
			var checks = 0;

			app.AddSystem((Commands c, Query<Data<A>> a, Query<Data<B>> b) =>
			{
				var pool = alive.Order().ToArray();
				for (var i = random.Next(4); i > 0; i--)
				{
					var id = pool.Length == 0 || random.Next(4) == 0 ? c.Spawn().Id : pool[random.Next(pool.Length)];
					var fresh = alive.Add(id);
					if (!fresh && !world.Exists(id)) continue;
					switch (fresh ? 0 : random.Next(8))
					{
						case 0:
						case 1:
							c.Entity(id).Insert(new A());
							changedA.Add(id);
							if (hasA.Add(id)) addedA.Add(id);
							break;
						case 2:
							c.Entity(id).Insert(new B());
							changedB.Add(id);
							hasB.Add(id);
							break;
						case 3: c.Entity(id).Insert(new Other()); break;
						case 4: c.Entity(id).Remove<Other>(); break;
						case 5:
							if (hasA.Contains(id) && a.Contains(id)) { a.SetChanged<A>(id); changedA.Add(id); }
							break;
						case 6:
							if (hasB.Contains(id) && b.Contains(id)) { b.SetChanged<B>(id); changedB.Add(id); }
							break;
						case 7:
							c.Entity(id).Despawn();
							foreach (var set in new[] { alive, hasA, hasB, changedA, changedB, addedA }) set.Remove(id);
							pool = alive.Order().ToArray();
							break;
					}
				}
			}).InStage(Stage.Update).Build();

			app.AddSystem((Query<Data<A>, Changed<A>> qa, Query<Data<A>, Added<A>> qAdded,
				Query<Data<A>, Or<Changed<A>, Changed<B>>> either) =>
			{
				List<ulong> ca = new(), ad = new(), any = new();
				foreach (var (e, _) in qa) ca.Add(e.Ref);
				foreach (var (e, _) in qAdded) ad.Add(e.Ref);
				foreach (var (e, _) in either) any.Add(e.Ref);
				Assert.Equal(changedA.Order(), ca.Order());
				Assert.Equal(addedA.Order(), ad.Order());
				Assert.Equal(changedA.Union(changedB.Where(hasA.Contains)).Order(), any.Order());
				checks++;
				changedA.Clear();
				addedA.Clear();
				changedB.Clear();
			}).InStage(Stage.PostUpdate).RunIf(_ => runConsumers).Build();

			for (var frame = 0; frame < 2000; frame++)
			{
				runConsumers = random.Next(3) == 0;
				app.Update();
			}
			Assert.True(checks > 500);
		}

		[Fact]
		public void MarkChangedIsSeenThroughTheColumn()
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.GetWorld().Update();	// tick 0 is before every system's first window
			app.GetWorld().Entity().Set(new A());
			int frame = 0, seen = 0;
			app.AddSystem((Query<Data<A>, MarkChanged<A>> q) => { foreach (var _ in q) { } })
				.InStage(Stage.Update).RunIf(_ => frame == 3).Build();
			app.AddSystem((Query<Data<A>, Changed<A>> q) => { seen = 0; foreach (var _ in q) seen++; })
				.InStage(Stage.PostUpdate).Build();
			var counts = new List<int>();
			for (frame = 0; frame < 5; frame++) { app.Update(); counts.Add(seen); }
			Assert.Equal(new[] { 1, 0, 0, 1, 0 }, counts);
		}
	}
}
