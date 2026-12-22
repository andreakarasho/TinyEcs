using System;
using System.Collections.Generic;
using System.Linq;
using TinyEcs;
using TinyEcs.Bevy;
using Xunit;

namespace TinyEcs.Tests
{
	using Stage = TinyEcs.Bevy.Stage;

	/// <summary>Observers tied to an entity, when that entity is despawned.</summary>
	public class ObserverDespawnTests
	{
		private struct Hp { public int Value; }
		private struct Armor { public int Value; }
		private struct Tag;

		private readonly App _app = new(ThreadingMode.Single);
		private readonly List<string> _log = [];
		private Action<Commands>? _next;

		public ObserverDespawnTests() => _app.AddSystem((Commands commands) =>
		{
			_next?.Invoke(commands);
			_next = null;
		}).InStage(Stage.Update).Build();

		private World World => _app.GetWorld();

		private void Run(Action<Commands> system)
		{
			_next = system;
			_app.Update();
		}

		private ulong Spawn(Action<EntityCommands> build)
		{
			var id = 0ul;
			Run(commands =>
			{
				var entity = commands.Spawn();
				build(entity);
				id = entity.Id;
			});
			_log.Clear();
			return id;
		}

		private void Despawn(ulong entity, bool direct)
		{
			if (direct)
				World.Delete(entity);
			else
				Run(commands => commands.Entity(entity).Despawn());
			Assert.False(World.Exists(entity));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void EachComponentIsToldOnceWithItsValue(bool direct)
		{
			_app.AddObserver<OnRemove<Hp>>(t => _log.Add($"any {t.Component.Value}"));
			var entity = Spawn(e => e
				.Observe<OnRemove<Hp>>(t => _log.Add($"hp {t.EntityId} {t.Component.Value}"))
				.Observe<OnRemove<Armor>>(t => _log.Add($"armor {t.Component.Value}"))
				.Observe<OnReplace<Armor>>(t => _log.Add($"replaced {t.Component.Value}"))
				.Observe<OnRemove<Tag>>(_ => _log.Add("tag"))
				.Observe<OnDespawn>(_ => _log.Add("despawn"))
				.Insert(new Hp { Value = 1 }).Insert(new Armor { Value = 2 }).Insert(new Tag()));
			var other = Spawn(e => e.Observe<OnRemove<Hp>>(_ => _log.Add("other")).Insert(new Hp { Value = 3 }));

			Despawn(entity, direct);
			Assert.Equal("despawn", _log[0]);
			Assert.Equal(["any 1", "armor 2", "despawn", $"hp {entity} 1", "replaced 2", "tag"], _log.Order(StringComparer.Ordinal));
			Assert.True(World.Exists(other));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void EveryEntityOfATreeIsTold(bool direct)
		{
			var root = 0ul;
			Run(commands =>
			{
				ulong Build(int depth)
				{
					var entity = commands.Spawn().Observe<OnRemove<Hp>>(t => _log.Add($"{t.Component.Value}")).Insert(new Hp { Value = depth });
					if (depth < 3)
						commands.AddChild(entity.Id, Build(depth + 1));
					return entity.Id;
				}
				root = Build(0);
			});

			Despawn(root, direct);
			Assert.Equal(["0", "1", "2", "3"], _log.Order());
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void AHandlerDeletesAndChangesThings(bool direct)
		{
			var victim = Spawn(e => e.Observe<OnRemove<Hp>>(_ => _log.Add("victim")).Insert(new Hp()));
			var entity = 0ul;
			entity = Spawn(e => e
				.Observe<OnRemove<Hp>>(t =>
				{
					_log.Add("hp");
					World.Delete(entity); // is being deleted already
					World.Delete(victim);
					World.Entity(entity).Unset<Armor>();
				})
				.Observe<OnRemove<Armor>>(_ => _log.Add("armor"))
				.Insert(new Hp()).Insert(new Armor()));

			Despawn(entity, direct);
			_app.Update();
			Assert.False(World.Exists(victim));
			Assert.Equal(["armor", "hp", "victim"], _log.Order());
		}

		// The id of a dead entity is used again, and its observers must not stay in memory.
		[Fact]
		public void TheObserversGoWithTheEntity()
		{
			var entity = Spawn(e => e.Observe<OnRemove<Hp>>(_ => _log.Add("hp")).Insert(new Hp()));
			Despawn(entity, direct: true);
			Assert.Equal(["hp"], _log);
			Assert.Empty(World.GetObserverState().EntityObservers);
		}

		[Fact]
		public void ObserversStayWhenTheDespawnFailed()
		{
			var entity = Spawn(e => e.Observe<OnRemove<Hp>>(_ => _log.Add("hp")).Insert(new Hp()));
			var fails = true;
			World.OnEntityDeleted += (_, _) => { if (fails) throw new InvalidOperationException("no"); };
			Assert.Throws<InvalidOperationException>(() => World.Delete(entity));
			fails = false;
			Despawn(entity, direct: true);
			Assert.Equal(["hp"], _log);
		}
	}
}
