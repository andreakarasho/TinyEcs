using System.Linq;

namespace TinyEcs.Tests
{
	// Random structural changes, compared with a plain dictionary of what each entity has.
	public class ArchetypeModelTests
	{
		private struct A { public int Value; }
		private struct B { public int Value; }
		private struct C { public int Value; }
		private struct D { public int Value; }
		private struct TagE { }
		private struct TagF { }

		private abstract class Kind
		{
			public abstract void Set(World world, ulong id, int value);
			public abstract void Unset(World world, ulong id);
			public abstract int? Read(World world, ulong id);
			public abstract ulong Id(World world);
		}

		// What a tag reads as is 0: the model keeps that for it.
		private sealed class Kind<T>(Func<int, T> make, Func<T, int> value) : Kind where T : struct
		{
			public override void Set(World world, ulong id, int value) => world.Set(id, make(value));
			public override void Unset(World world, ulong id) => world.Unset<T>(id);
			public override int? Read(World world, ulong id) => !world.Has<T>(id) ? null : world.IsTag<T>() ? 0 : value(world.Get<T>(id));
			public override ulong Id(World world) => world.Component<T>().ID;
		}

		private static readonly Kind[] Kinds =
		[
			new Kind<A>(v => new A { Value = v }, c => c.Value),
			new Kind<B>(v => new B { Value = v }, c => c.Value),
			new Kind<C>(v => new C { Value = v }, c => c.Value),
			new Kind<D>(v => new D { Value = v }, c => c.Value),
			new Kind<TagE>(_ => default, _ => 0),
			new Kind<TagF>(_ => default, _ => 0),
		];
		private const int Tags = 4; // from this index on

		private sealed class Model
		{
			public readonly World World = new();
			public readonly Dictionary<ulong, int?[]> Entities = new();
			private readonly Random _random;
			private readonly List<(int With, int Without, Query Query)> _queries = new();

			// How often each component of each entity was told added, less how often it was told removed.
			private readonly Dictionary<(ulong, ulong), int> _told = new();
			private int _depth;

			/// <param name="handlers">Changes come from handlers too, while others are being made.</param>
			public Model(int seed, bool handlers = false)
			{
				_random = new Random(seed);
				if (handlers)
				{
					World.OnComponentAdded += (_, id, component) => Tell(id, component.ID, 1);
					World.OnComponentUnset += (_, id, component) => Tell(id, component.ID, -1);
					World.OnComponentSet += (_, id, _) => Answer(id);
					World.OnComponentReplaced += (_, id, _) => Answer(id);
					World.OnEntityDeleted += (_, id) => Answer(id);
				}
				// The ids of the components are in the order of their first use.
				foreach (var kind in Kinds.OrderBy(_ => _random.Next()))
					kind.Id(World);
				for (var i = 0; i < 12; i++)
					AddQuery();
			}

			private void AddQuery()
			{
				var with = _random.Next(1 << Kinds.Length) & _random.Next(1 << Kinds.Length);
				var without = _random.Next(1 << Kinds.Length) & _random.Next(1 << Kinds.Length) & ~with;
				var builder = World.QueryBuilder();
				for (var k = 0; k < Kinds.Length; k++)
				{
					if ((with >> k & 1) != 0)
						builder.With(Kinds[k].Id(World));
					if ((without >> k & 1) != 0)
						builder.Without(Kinds[k].Id(World));
				}
				_queries.Add((with, without, builder.Build()));
			}

			private void Tell(ulong id, ulong component, int change)
			{
				_told[(id, component)] = _told.GetValueOrDefault((id, component)) + change;
				Answer(id);
			}

			private void Answer(ulong id)
			{
				if (_depth >= 3 || _random.Next(3) != 0)
					return;
				_depth++;
				Change(_random.Next(3) == 0 ? Any() : id, _random.Next(20));
				_depth--;
			}

			private ulong Any() => Entities.Count == 0 ? 0 : Entities.Keys.ElementAt(_random.Next(Entities.Count));

			public void Step()
			{
				var what = _random.Next(22);
				if (what == 20)
					World.RemoveEmptyArchetypes();
				else if (what == 21)
					Compare();
				else
					Change(Any(), what);
			}

			// The world first, then the model: what a handler did to the same component meanwhile is over.
			private void Change(ulong id, int what)
			{
				var k = _random.Next(Kinds.Length);
				if (what < 2)
				{
					Entities[World.Entity()] = new int?[Kinds.Length];
					return;
				}
				if (!Entities.TryGetValue(id, out var components))
					return;

				if (what == 2)
				{
					World.Delete(id);
					Entities.Remove(id);
				}
				else if (what < 12)
				{
					var value = _random.Next(1, 1000);
					components[k] = 0;
					Kinds[k].Set(World, id, value);
					// Unless a handler removed it.
					if (components[k] != null)
						components[k] = k < Tags ? value : 0;
				}
				else
				{
					Kinds[k].Unset(World, id);
					components[k] = null;
				}
			}

			public void Compare()
			{
				foreach (var (id, components) in Entities)
				{
					Assert.True(World.Exists(id));
					Assert.Equal(components, Kinds.Select(kind => kind.Read(World, id)));
				}
				Assert.Equal(Entities.Count, World.EntityCount);
				Assert.All(_told, t => Assert.Equal(World.Exists(t.Key.Item1) && World.Has(t.Key.Item1, t.Key.Item2) ? 1 : 0, t.Value));

				AddQuery(); // one that was never asked, beside those that remember
				foreach (var (with, without, query) in _queries)
				{
					var expected = Entities.Where(e => Fits(e.Value, with, without)).Select(e => e.Key).Order().ToArray();
					var found = new List<ulong>();
					var it = query.Iter();
					while (it.Next())
					{
						foreach (var entity in it.Entities())
							found.Add(entity.ID);
					}
					Assert.Equal(expected, found.Order());
					Assert.Equal(expected.Length, query.Count());
					Assert.All(Entities.Keys, id => Assert.Equal(expected.Contains(id), query.Matches(id)));

					var terms = new List<IQueryTerm>();
					for (var k = 0; k < Kinds.Length; k++)
					{
						if ((with >> k & 1) != 0)
							terms.Add(new WithTerm(Kinds[k].Id(World)));
						if ((without >> k & 1) != 0)
							terms.Add(new WithoutTerm(Kinds[k].Id(World)));
					}
					found.Clear();
					using var uncached = World.GetQueryIterator(terms.ToArray());
					while (uncached.Next(out var archetype))
					{
						foreach (var entity in archetype!.Entities)
							found.Add(entity.ID);
					}
					Assert.Equal(expected, found.Order());
				}
				_queries.RemoveAt(_queries.Count - 1);
			}

			private static bool Fits(int?[] components, int with, int without)
				=> Enumerable.Range(0, Kinds.Length).All(k => components[k] == null ? (with >> k & 1) == 0 : (without >> k & 1) == 0);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void RandomSetsAndUnsetsFollowTheModel(bool handlers)
		{
			for (var seed = 0; seed < 150; seed++)
			{
				var model = new Model(seed, handlers);
				for (var step = 0; step < 300; step++)
					model.Step();
				model.Compare();
			}
		}

		[Fact]
		public void AComponentBringsNoOther()
		{
			using var world = new World();
			ulong first = world.Entity(), second = world.Entity();
			world.Set(first, new A { Value = 1 });
			world.Set(first, new B { Value = 2 });
			world.Set(first, new C { Value = 3 });
			world.Unset<A>(first); // makes { B, C }, which no smaller archetype leads to

			world.Set(second, new C { Value = 9 });
			Assert.False(world.Has<B>(second));
			Assert.Equal(9, world.Get<C>(second).Value);
		}

		[Fact]
		public void NoTransitionLeadsToARemovedArchetype()
		{
			using var world = new World();
			ulong first = world.Entity(), second = world.Entity();
			world.Set(first, new B());
			world.Set(first, new C()); // { B, C }
			world.Set(second, new A());
			world.Set(second, new B());
			world.Set(second, new C()); // { A, B, C }, one component more than { B, C }
			var both = world.QueryBuilder().With<B>().With<C>().Build();
			world.Delete(first);
			world.RemoveEmptyArchetypes();

			world.Unset<A>(second);
			Assert.Equal(1, both.Count());
			Assert.Same(world.Archetype(world.Component<B>(), world.Component<C>()), world.GetRecord(second).Archetype);
		}

		[Fact]
		public void AQuerySeesAnArchetypeThatWasRemovedAndMadeAgain()
		{
			using var world = new World();
			ulong id = world.Entity();
			var query = world.QueryBuilder().With<A>().Build();
			world.Set(id, new A());
			Assert.Equal(1, query.Count());
			world.Unset<A>(id);
			world.RemoveEmptyArchetypes();
			Assert.Equal(0, query.Count());

			world.Set(id, new A());
			Assert.Equal(1, query.Count());
		}

		[Fact]
		public void AQueryOfANewWorldSeesTheEntitiesWithoutComponents()
		{
			using var world = new World();
			world.Entity();
			Assert.Equal(1, world.QueryBuilder().Without<A>().Build().Count());
		}

		[Fact]
		public void TheUncachedIteratorGoesOnAfterAnExcludedArchetype()
		{
			using var world = new World();
			world.Set(world.Entity(), new A());
			world.Set(world.Entity(), new B());

			foreach (var (with, without) in new[] { (world.Component<A>().ID, world.Component<B>().ID), (world.Component<B>().ID, world.Component<A>().ID) })
			{
				using var it = world.GetQueryIterator([new WithTerm(with), new WithoutTerm(without)]);
				Assert.True(it.Next(out var archetype));
				Assert.Equal(1, archetype!.Count);
			}
		}
	}
}
