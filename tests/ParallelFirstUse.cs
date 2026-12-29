using TinyEcs.Bevy;
using System.Runtime.InteropServices;
using TinyEcs;

namespace TinyEcs.Tests
{
	// The systems of one batch use new component types in the same frame, on several threads.
	public class ParallelFirstUseTests
	{
		[StructLayout(LayoutKind.Sequential, Size = 4)]
		private struct Kind<T> where T : struct;

		private static readonly List<Action<World>> Uses = [];
		private static readonly List<Action<World>> RelationshipReads = [];

		static ParallelFirstUseTests() => AddUse<int>(100); // more than the 64 slots a world begins with

		private static void AddUse<T>(int left) where T : struct
		{
			if (left == 0) return;
			Uses.Add(Use<Kind<T>>);
			RelationshipReads.Add(ReadRelationship<Kind<T>>);
			AddUse<Kind<T>>(left - 1);
		}

		private static void Use<T>(World world) where T : struct
		{
			var info = world.Component<T>();
			Assert.True(info.ID > 0 && info.Size == 4, $"{info.ID}, size {info.Size}");
			Assert.Equal(info, world.GetComponentInfo(info.ID));
			Assert.Equal(typeof(T), world.ComponentType(info.ID));
			Assert.IsType<Column<T>>(world.CreateColumn(info.ID, 1));
		}

		private static void ReadRelationship<T>(World world) where T : struct
		{
			Assert.Equal(0ul, (ulong)world.GetParent<T>(1));
			Assert.Null(world.GetChildren<T>(1));
		}

		private static void OnFourThreads(Func<World> create, List<Action<World>> uses)
		{
			World world = null!;
			Exception? error = null;
			using var barrier = new Barrier(4, _ => world = create());
			var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
			{
				for (var round = 0; round < 1000; round++)
				{
					barrier.SignalAndWait();
					if (Volatile.Read(ref error) != null) continue;
					try { foreach (var use in uses) use(world); }
					catch (Exception e) { Volatile.Write(ref error, e); }
				}
			})).ToArray();
			foreach (var thread in threads) thread.Start();
			foreach (var thread in threads) thread.Join();
			Assert.Null(error);
		}

		[Fact]
		public void Component_types_registered_on_many_threads_are_known_by_id_at_once()
			=> OnFourThreads(() => new World(), Uses);

		[Fact]
		public void Relationship_kinds_without_a_link_are_read_on_many_threads()
			=> OnFourThreads(() => new World(), RelationshipReads);

		[Fact]
		public void Reading_a_relationship_kind_does_not_settle_its_cleanup_policy()
		{
			using var world = new World();
			ReadRelationship<Kind<int>>(world);
			world.SetCleanupPolicy<Kind<int>>(CleanupPolicy.DeleteDescendants);
			var parent = world.Entity().ID;
			var child = world.Entity().ID;
			world.AddChild<Kind<int>>(parent, child);
			Assert.Equal(parent, world.GetParent<Kind<int>>(child));
			world.Delete(parent);
			Assert.False(world.Exists(child));
		}

		[Fact]
		public void Only_a_component_has_a_component_type()
		{
			using var world = new World();
			var known = world.Component<Kind<int>>().ID;
			Assert.Equal(typeof(Kind<int>), world.ComponentType(known));
			foreach (var id in new ulong[] { 0, known + 1, 63, 64, world.Entity().ID, ulong.MaxValue })
			{
				Assert.Null(world.ComponentType(id));
				Assert.Throws<KeyNotFoundException>(() => { world.GetComponentInfo(id); });
				Assert.Throws<KeyNotFoundException>(() => { world.CreateColumn(id, 1); });
			}
		}

		[Fact]
		public void Spawning_beside_a_query_that_names_no_component()
		{
			for (var round = 0; round < 10; round++)
			{
				var app = new App(ThreadingMode.Multi);
				app.AddSystem((Commands commands) =>
				{
					for (var i = 0; i < 20_000; i++)
						commands.Spawn();
				}).InStage(Stage.Update).Build();
				app.AddSystem((Query<Empty, Without<Kind<int>>> query) =>
				{
					for (var i = 0; i < 20_000; i++)
					{
						foreach (var (entities, _) in query)
							Assert.True(entities.IsEmpty || entities[^1].ID != 0);
					}
				}).InStage(Stage.Update).Build();
				app.Update();
				app.Update();
			}
		}
	}
}
