using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class OrFilterTests
	{
		private struct Id { public int Value; }
		private struct A { public int Value; }
		private struct B { public int Value; }
		private struct C { public int Value; }
		private struct TagA { }

		// 1: A   2: B   3: A+B   4: nothing   5: TagA   6: A+C
		private static App Seeded()
		{
			var app = new App(new World(), ThreadingMode.Single);
			var w = app.GetWorld();
			w.Update();	// tick 0 is before every system's first window
			w.Entity().Set(new Id { Value = 1 }).Set(new A());
			w.Entity().Set(new Id { Value = 2 }).Set(new B());
			w.Entity().Set(new Id { Value = 3 }).Set(new A()).Set(new B());
			w.Entity().Set(new Id { Value = 4 });
			w.Entity().Set(new Id { Value = 5 }).Set<TagA>();
			w.Entity().Set(new Id { Value = 6 }).Set(new A()).Set(new C());
			return app;
		}

		private static (string Ids, int Count) Ask<TFilter>(App app)
			where TFilter : struct, IFilter<TFilter>, IQueryFilterAccess, allows ref struct
		{
			var ids = new List<int>();
			var count = 0;
			app.AddSystem((Query<Data<Id>, TFilter> q) =>
			{
				ids.Clear();
				count = q.Count();
				foreach (var (_, id) in q)
				{
					ids.Add(id.Ref.Value);
				}
			}).InStage(Stage.Update).Build();
			app.Update();
			return (string.Join(",", ids.Order()), count);
		}

		[Fact]
		public void MatchesTheEntitiesOfAnyBranch()
			=> Assert.Equal(("1,2,3,6", 4), Ask<Or<With<A>, With<B>>>(Seeded()));

		[Fact]
		public void TakesTags()
			=> Assert.Equal(("2,3,5", 3), Ask<Or<With<TagA>, With<B>>>(Seeded()));

		[Fact]
		public void CombinesWithTheFiltersAroundAndInsideIt()
		{
			Assert.Equal(("1,2,3", 3), Ask<Filter<Or<With<A>, With<B>>, Without<C>>>(Seeded()));
			Assert.Equal(("1,2,3", 3), Ask<Filter<Without<C>, Or<With<A>, With<B>>>>(Seeded()));
			Assert.Equal(("2,3,6", 3), Ask<Or<With<B>, Filter<With<A>, With<C>>>>(Seeded()));
			Assert.Equal(("1,2,3,5,6", 5), Ask<Or<With<TagA>, Or<With<A>, With<B>>>>(Seeded()));
			Assert.Equal(("2,4,5,6", 4), Ask<Or<Without<A>, With<C>>>(Seeded()));
		}

		// The queried component itself stays required, whichever side names it.
		[Fact]
		public void ABranchOnAQueriedComponentDoesNotMakeItOptional()
		{
			var app = Seeded();
			var seen = 0;
			app.AddSystem((Query<Data<A>, Or<Changed<A>, With<B>>> q) =>
			{
				foreach (var (_, a) in q)
				{
					Assert.True(a.IsValid());
					seen++;
				}
			}).InStage(Stage.Update).Build();
			app.Update();
			Assert.Equal(3, seen);
		}

		[Fact]
		public void ChangedBranchesAreRowByRow()
		{
			var app = Seeded();
			var seen = new List<int>();
			var frame = 0;
			app.AddSystem((Commands c, Query<Data<Id>, With<A>> a, Query<Data<Id>, With<B>> b) =>
			{
				frame++;
				foreach (var (e, id) in a)
					if (frame == 2 && id.Ref.Value == 1) c.Entity(e.Ref).Insert(new A { Value = 9 });
				foreach (var (e, id) in b)
					if (frame == 2 && id.Ref.Value == 3) c.Entity(e.Ref).Insert(new B { Value = 9 });
			}).InStage(Stage.Update).Build();
			app.AddSystem((Query<Data<Id>, Or<Changed<A>, Changed<B>>> q) =>
			{
				seen.Clear();
				foreach (var (_, id) in q) seen.Add(id.Ref.Value);
			}).InStage(Stage.PostUpdate).Build();

			app.Update();
			Assert.Equal(new[] { 1, 2, 3, 6 }, seen.Order());
			app.Update();
			Assert.Equal(new[] { 1, 3 }, seen.Order());
			app.Update();
			Assert.Empty(seen);
		}

		[Fact]
		public void ContainsAndTryGetApplyIt()
		{
			var app = Seeded();
			var w = app.GetWorld();
			var only = w.Entity().Set(new Id { Value = 7 }).Set(new C()).ID;
			var both = w.Entity().Set(new Id { Value = 8 }).Set(new B()).ID;
			(bool, bool) result = default;
			app.AddSystem((Query<Data<Id>, Or<With<A>, With<B>>> q) => result = (q.Contains(only), q.Contains(both)))
				.InStage(Stage.Update).Build();
			app.Update();
			Assert.Equal((false, true), result);
		}
	}
}
