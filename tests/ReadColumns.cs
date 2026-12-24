using System;
using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	public class ReadColumnTests
	{
		private struct Pos { public int X; }
		private struct Vel { public int X; }

		private readonly App _app = new(new World(), ThreadingMode.Single);

		[Fact]
		public void ReadsOneColumnAndWritesTheOther()
		{
			var world = _app.GetWorld();
			var entities = Enumerable.Range(1, 100).Select(i => world.Entity().Set(new Pos { X = i }).Set(new Vel { X = 1000 * i }).ID).ToArray();
			var other = world.Entity().Set(new Vel { X = 7 }).ID;
			var found = 0;
			_app.AddSystem((Query<Data<Read<Pos>, Vel>> q) =>
			{
				foreach (var (id, pos, vel) in q)
				{
					Assert.Equal(entities[pos.Ref.Value.X - 1], id.Ref);
					vel.Ref.X += pos.Ref.Value.X;
				}
				Assert.False(q.Contains(other));
				Assert.True(q.TryGet(entities[41], out var row));
				var (one, _) = row;
				found = one.Ref.Value.X;
			}).InStage(Stage.Update).Build();

			_app.Update();
			Assert.Equal(42, found);
			Assert.All(entities, (id, i) => Assert.Equal(1001 * (i + 1), world.Get<Vel>(id).X));
			Assert.Equal(7, world.Get<Vel>(other).X);
		}

		[Fact]
		public void OnlyTheOthersCountAsWritten()
		{
			static void Is(ISystemParam param, Type[] read, Type[] written)
			{
				var access = param.GetAccess();
				Assert.Equal(new HashSet<Type>(read), access.ReadResources);
				Assert.Equal(new HashSet<Type>(written), access.WriteResources);
			}
			Is(new Query<Data<Read<Pos>, Vel>>(), [typeof(Pos), typeof(Vel)], [typeof(Vel)]);
			Is(new Query<Data<Vel, Read<Pos>>>(), [typeof(Pos), typeof(Vel)], [typeof(Vel)]);
			Is(new Query<Data<Read<Pos>, Read<Vel>>>(), [typeof(Pos), typeof(Vel)], []);
			Is(new Query<View<Read<Pos>, Vel>>(), [typeof(Pos), typeof(Vel)], []);
			Is(new Query<Data<Pos, Vel>>(), [typeof(Pos), typeof(Vel)], [typeof(Pos), typeof(Vel)]);
		}

		[Fact]
		public void OthersWhoReadItNeedNoOrder()
		{
			_app.AddSystem((Query<Data<Read<Pos>, Vel>> _) => { }).InStage(Stage.Update).Build();
			_app.AddSystem((Query<View<Pos>> _) => { }).InStage(Stage.Update).Build();
			Assert.Empty(_app.FindAmbiguities());

			_app.AddSystem((Query<View<Vel>> _) => { }).InStage(Stage.Update).Build();
			Assert.Equal(new[] { typeof(Vel) }, Assert.Single(_app.FindAmbiguities()).Conflicts);
		}

		[Fact]
		public void FiltersNameTheComponentItself()
		{
			var world = _app.GetWorld();
			var both = world.Entity().Set(new Pos { X = 1 }).Set(new Vel { X = 2 }).ID;
			world.Entity().Set(new Vel { X = 3 });
			var seen = new List<(int, int)>();
			var changed = new List<ulong>();
			_app.AddSystem((Query<Data<Read<Pos>, Vel>, Optional<Pos>> all, Query<Data<Read<Pos>, Vel>, Changed<Pos>> changes) =>
			{
				seen.Clear();
				changed.Clear();
				foreach (var (pos, vel) in all)
					seen.Add((pos.IsValid() ? pos.Ref.Value.X : -1, vel.Ref.X));
				foreach (var (id, _, _) in changes)
					changed.Add(id.Ref);
			}).InStage(Stage.Update).Build();

			_app.Update();
			Assert.Equal(new[] { (-1, 3), (1, 2) }, seen.Order());
			Assert.Equal(new[] { both }, changed);

			_app.Update();
			Assert.Empty(changed);

			world.Set(both, new Pos { X = 5 });
			_app.Update();
			Assert.Contains((5, 2), seen);
			Assert.Equal(new[] { both }, changed);
		}

		[Fact]
		public void WorksOnTheWorldToo()
		{
			var world = _app.GetWorld();
			var id = world.Entity().Set(new Pos { X = 3 }).Set(new Vel()).ID;
			foreach (var (pos, vel) in world.Query<Data<Read<Pos>, Vel>>())
				vel.Ref.X = pos.Ref.Value.X;
			Assert.Equal(3, world.Get<Vel>(id).X);
		}

		[Fact]
		public void ItIsNoComponent()
		{
			var world = _app.GetWorld();
			var entity = world.Entity();
			var error = Assert.Throws<InvalidOperationException>(() => { entity.Set(new Read<Pos>()); });
			Assert.Contains(nameof(Pos), error.Message);
			Assert.Throws<InvalidOperationException>(() => { world.QueryBuilder().Without<Read<Pos>>(); });
		}
	}
}
