using TinyEcs.Bevy;

namespace TinyEcs.Tests
{
    public class DeferredTest
    {
		struct JustForTest { }

		[Fact]
		public void Deferred_CheckWorldState()
		{
			using var ctx = new Context();
			ctx.World.BeginDeferred();
			Assert.True(ctx.World.IsDeferred);
			ctx.World.EndDeferred();
			Assert.False(ctx.World.IsDeferred);
		}

        [Fact]
        public void Deferred_NewEntity()
        {
            using var ctx = new Context();

			var count = ctx.World.EntityCount;

			ctx.World.BeginDeferred();
			var e0 = ctx.World.Entity("An entity");
			var e1 = ctx.World.Entity();
			var e2 = ctx.World.Entity<JustForTest>();

			Assert.True(e0.Exists());
			Assert.True(e1.Exists());
			Assert.True(e2.Exists());
			ctx.World.EndDeferred();

			Assert.True(e0.Exists());
			Assert.True(e1.Exists());
			Assert.True(e2.Exists());

			Assert.Equal(count + 3, ctx.World.EntityCount);
        }

		[Fact]
		public void Deferred_DeleteEntity()
		{
			using var ctx = new Context();
			var count = ctx.World.EntityCount;

			var list = new List<EntityView>();
			for (var i = 0; i < 100; ++i)
				list.Add(ctx.World.Entity());

			ctx.World.BeginDeferred();
			list.ForEach(s => s.Delete());
			ctx.World.EndDeferred();

			Assert.Equal(count, ctx.World.EntityCount);
		}

		[Fact]
		public void Deferred_SetComponent()
		{
			using var ctx = new Context();

			var entity = ctx.World.Entity();

			ctx.World.BeginDeferred();
			entity.Set(new FloatComponent() { Value = 9f });
			entity.Set(new IntComponent() { Value = 123 });
			entity.Set<NormalTag>();
			ctx.World.EndDeferred();

			Assert.True(entity.Has<FloatComponent>());
			Assert.True(entity.Has<IntComponent>());
			Assert.True(entity.Has<NormalTag>());

			Assert.True(entity.Get<FloatComponent>().Value.Equals(9f));
			Assert.True(entity.Get<IntComponent>().Value.Equals(123));
		}

		[Fact]
		public void Deferred_UnsetComponent()
		{
			using var ctx = new Context();

			var entity = ctx.World.Entity();
			entity.Set(new FloatComponent() { Value = 9f });

			ctx.World.BeginDeferred();
			entity.Set(new IntComponent() { Value = 123 });
			entity.Set<NormalTag>();

			entity.Unset<FloatComponent>();
			entity.Unset<IntComponent>();
			ctx.World.EndDeferred();

			entity.Unset<NormalTag>();

			Assert.False(entity.Has<FloatComponent>());
			Assert.False(entity.Has<IntComponent>());
			Assert.False(entity.Has<NormalTag>());
		}

		[Fact]
		public void Deferred_SetUnsetSetInOneBatchEndsSet()
		{
			using var ctx = new Context();
			var entity = ctx.World.Entity();

			ctx.World.BeginDeferred();
			entity.Set(new IntComponent() { Value = 1 });
			entity.Unset<IntComponent>();
			entity.Set(new IntComponent() { Value = 2 });
			ctx.World.EndDeferred();

			Assert.True(entity.Has<IntComponent>());
			Assert.Equal(2, entity.Get<IntComponent>().Value);
		}

		[Fact]
		public void Deferred_UnsetThenSetOnAPresentComponentEndsSet()
		{
			using var ctx = new Context();
			var entity = ctx.World.Entity();
			entity.Set(new IntComponent() { Value = 1 });
			entity.Set<NormalTag>();

			ctx.World.BeginDeferred();
			entity.Unset<IntComponent>();
			entity.Set(new IntComponent() { Value = 2 });
			entity.Unset<NormalTag>();
			entity.Set<NormalTag>();
			ctx.World.EndDeferred();

			Assert.True(entity.Has<IntComponent>());
			Assert.Equal(2, entity.Get<IntComponent>().Value);
			Assert.True(entity.Has<NormalTag>());
		}

		[Fact]
		public void Deferred_GetComponent()
		{
			using var ctx = new Context();

			var entity = ctx.World.Entity();
			entity.Set(new BoolComponent() { Value = false });

			ctx.World.BeginDeferred();

			entity.Set(new FloatComponent() { Value = 9f });
			entity.Set(new IntComponent() { Value = 123 });
			entity.Set<NormalTag>();
			Assert.True(entity.Has<BoolComponent>());
			Assert.False(entity.Has<FloatComponent>());
			Assert.False(entity.Has<IntComponent>());
			Assert.False(entity.Has<NormalTag>());

			entity.Get<FloatComponent>().Value = 1f;
			entity.Get<IntComponent>().Value = 10;
			entity.Get<BoolComponent>().Value = true;
			Assert.False(entity.Has<FloatComponent>());
			Assert.False(entity.Has<IntComponent>());
			Assert.False(entity.Has<NormalTag>());

			ctx.World.EndDeferred();

			Assert.True(entity.Has<BoolComponent>());
			Assert.True(entity.Has<FloatComponent>());
			Assert.True(entity.Has<IntComponent>());
			Assert.True(entity.Has<NormalTag>());

			Assert.True(entity.Get<BoolComponent>().Value);
			Assert.Equal(1f, entity.Get<FloatComponent>().Value);
			Assert.Equal(10, entity.Get<IntComponent>().Value);
		}

		[Fact]
		public void Deferred_Nested_DeferredOp()
		{
			using var ctx = new Context();

			var entity = ctx.World.Entity();

			ctx.World.BeginDeferred();
			{
				Assert.True(ctx.World.IsDeferred);
				entity.Set(new FloatComponent() { Value = 9f });

				ctx.World.BeginDeferred();
				{
					Assert.True(ctx.World.IsDeferred);
					entity.Set(new IntComponent() { Value = 123 });
					entity.Set<NormalTag>();

					ctx.World.BeginDeferred();
					{
						Assert.True(ctx.World.IsDeferred);
						entity.Get<FloatComponent>().Value = 1f;
						entity.Get<IntComponent>().Value = 1;
					}
					ctx.World.EndDeferred();
					Assert.True(ctx.World.IsDeferred);
				}
				ctx.World.EndDeferred();
				Assert.True(ctx.World.IsDeferred);

				entity.Get<FloatComponent>().Value = 5f;
				entity.Get<IntComponent>().Value = 5;
			}
			ctx.World.EndDeferred();
			Assert.False(ctx.World.IsDeferred);


			Assert.True(entity.Has<FloatComponent>());
			Assert.True(entity.Has<IntComponent>());
			Assert.True(entity.Has<NormalTag>());

			Assert.Equal(5f, entity.Get<FloatComponent>().Value);
			Assert.Equal(5, entity.Get<IntComponent>().Value);
		}

		[Fact]
		public void Deferred_ThrowingSystemDoesNotLeakTheStageLock()
		{
			// A system throwing out of a stage must not skip EndDeferred: with Locks
			// stuck > 0 Merge() never runs again and every later structural command
			// queues forever while the app keeps ticking.
			using var world = new World();
			var app = new App(world);

			bool thrown = false;
			app.AddSystem((Commands cmd) =>
			{
				if (!thrown)
				{
					thrown = true;
					throw new InvalidOperationException("boom");
				}
				cmd.Spawn().Insert(new IntComponent { Value = 42 });
			})
			.InStage(Stage.Update)
			.Build();

			Assert.Throws<InvalidOperationException>(() => app.Update());
			Assert.False(world.IsDeferred);

			var count = world.EntityCount;
			app.Update();
			Assert.Equal(count + 1, world.EntityCount);
		}

		private struct Number { public int Value; }

		// The tables a large flush grew are emptied in another way by the small ones after it.
		[Fact]
		public void Deferred_SmallFlushAfterALargeOneLeavesNothing()
		{
			using var ctx = new Context();
			var world = ctx.World;
			var entities = new EntityView[1000];
			for (var i = 0; i < entities.Length; i++)
				entities[i] = world.Entity();
			Set(entities, 1);
			world.BeginDeferred();
			foreach (var entity in entities)
				entity.Unset<Number>();
			world.EndDeferred();
			Set(entities, 2);

			for (var round = 0; round < 3; round++)
			{
				var few = entities.AsSpan(round, 3).ToArray();
				world.BeginDeferred();
				foreach (var entity in few)
					entity.Unset<Number>();
				world.EndDeferred();
				Assert.All(few, entity => Assert.False(entity.Has<Number>()));
				Set(few, 3);
				foreach (var entity in few)
					entity.Set(new Number { Value = 4 });

				world.BeginDeferred();
				foreach (var entity in few)
				{
					// Not what was queued before.
					Assert.Equal(4, entity.Get<Number>().Value);
					entity.Set(new Number { Value = 5 });
					Assert.Equal(5, entity.Get<Number>().Value);
				}
				Assert.Equal(2, entities[^1].Get<Number>().Value);
				// Set in place, as no unset is queued any more.
				var inPlace = 0;
				foreach (var (_, number) in world.Query<Data<Number>>())
					inPlace += number.Ref.Value == 5 ? 1 : 0;
				Assert.Equal(few.Length, inPlace);
				world.EndDeferred();
				Assert.All(few, entity => Assert.Equal(5, entity.Get<Number>().Value));
				Set(few, 2);
			}

			void Set(EntityView[] all, int value)
			{
				world.BeginDeferred();
				foreach (var entity in all)
					entity.Set(new Number { Value = value });
				world.EndDeferred();
			}
		}

		[Fact]
		public void Deferred_LargeAndSmallFlushesByTurnsAllocateOnlyTheValues()
		{
			using var ctx = new Context();
			var world = ctx.World;
			var entities = new EntityView[10_000];
			for (var i = 0; i < entities.Length; i++)
				entities[i] = world.Entity();
			for (var i = 0; i < 5; i++)
				Round();
			var before = GC.GetAllocatedBytesForCurrentThread();
			Round();
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			// A boxed value for each set; the tables for them would take three times as much.
			Assert.InRange(allocated, 0, 10_001 * 24 + 1000);

			void Round()
			{
				Flush(entities);
				Flush(entities.AsSpan(0, 1));
			}

			void Flush(ReadOnlySpan<EntityView> all)
			{
				world.BeginDeferred();
				foreach (var entity in all)
					entity.Set(new Number { Value = 1 });
				world.EndDeferred();
				world.BeginDeferred();
				foreach (var entity in all)
					entity.Unset<Number>();
				world.EndDeferred();
			}
		}

		// Flushes of every size, with sets between them that show what an earlier one left behind.
		[Theory]
		[InlineData(1)]
		[InlineData(2)]
		[InlineData(3)]
		public void Deferred_RandomOperationsEndAsIfAppliedInOrder(int seed)
		{
			using var ctx = new Context();
			var world = ctx.World;
			var random = new Random(seed);
			var entities = new EntityView[2000];
			var alive = new bool[entities.Length];
			var numbers = new int?[entities.Length];
			var tags = new bool[entities.Length];

			for (var round = 0; round < 300; round++)
			{
				for (var i = 0; i < entities.Length; i++)
				{
					if (!alive[i])
						(entities[i], alive[i], numbers[i], tags[i]) = (world.Entity(), true, null, false);
				}

				var count = random.Next(10) switch { 0 => 10_000, 1 or 2 => random.Next(30, 300), _ => random.Next(1, 30) };
				// Few entities, so that one often meets several operations.
				var some = random.Next(1, count + 1);
				world.BeginDeferred();
				Operations(count, Math.Min(some, entities.Length));
				world.EndDeferred();
				Check();
				Operations(random.Next(10), entities.Length);
			}
			Check();

			void Operations(int count, int among)
			{
				var first = random.Next(entities.Length - among + 1);
				for (var n = 0; n < count; n++)
				{
					var i = first + random.Next(among);
					var entity = entities[i];
					if (!alive[i])
						continue;
					switch (random.Next(21))
					{
						case < 8:
							var value = random.Next();
							entity.Set(new Number { Value = value });
							numbers[i] = value;
							break;
						case < 13:
							entity.Unset<Number>();
							numbers[i] = null;
							break;
						case < 15:
							entity.Set<NormalTag>();
							tags[i] = true;
							break;
						case < 17:
							entity.Unset<NormalTag>();
							tags[i] = false;
							break;
						case < 20:
							if (numbers[i] is not { } expected)
								break;
							ref var number = ref entity.Get<Number>();
							Assert.Equal(expected, number.Value);
							numbers[i] = number.Value = random.Next();
							break;
						default:
							entity.Delete();
							alive[i] = false;
							break;
					}
				}
			}

			void Check()
			{
				for (var i = 0; i < entities.Length; i++)
				{
					Assert.Equal(alive[i], entities[i].Exists());
					if (!alive[i])
						continue;
					Assert.Equal(tags[i], entities[i].Has<NormalTag>());
					Assert.Equal(numbers[i], entities[i].Has<Number>() ? entities[i].Get<Number>().Value : null);
				}
			}
		}

		// The flushes before decide how the tables are emptied, not what a program sees.
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Deferred_WhatAThrowingHookLeavesIsAppliedButNotSeen(bool afterALargeFlush)
		{
			using var ctx = new Context();
			var world = ctx.World;
			var entities = new EntityView[1000];
			for (var i = 0; i < entities.Length; i++)
				entities[i] = world.Entity();
			var (first, set, unset, deleted) = (entities[0], entities[1], entities[2], entities[3]);
			if (afterALargeFlush)
			{
				world.Deferred(_ => Array.ForEach(entities, e => e.Set(new Number { Value = 1 })));
				world.Deferred(_ => Array.ForEach(entities, e => e.Unset<Number>()));
			}
			unset.Set(new Number { Value = 5 });
			var throws = true;
			world.OnComponentSet += (_, entity, _) =>
			{
				if (throws && entity == first.ID)
					throw new InvalidOperationException("boom");
			};

			world.BeginDeferred();
			world.BeginDeferred();
			first.Set(new Number { Value = 6 });
			set.Set(new Number { Value = 7 });
			unset.Unset<Number>();
			deleted.Set(new Number { Value = 8 });
			world.EndDeferred();
			Assert.Throws<InvalidOperationException>(world.EndDeferred);
			throws = false;
			Assert.False(world.IsDeferred || world.IsMerging);
			deleted.Delete();

			world.BeginDeferred();
			Assert.ThrowsAny<Exception>(() => set.Get<Number>().Value);
			Assert.ThrowsAny<Exception>(() => deleted.Get<Number>().Value);
			// In place, so the unset that is left takes it away.
			unset.Set(new Number { Value = 9 });
			Assert.Equal(9, unset.Get<Number>().Value);
			world.EndDeferred();

			Assert.Equal(7, set.Get<Number>().Value);
			Assert.False(unset.Has<Number>());
			Assert.False(deleted.Exists());
		}

		// By time, as nothing else shows it: 1.0 to 1.3 times as long, over 200 times when what is left of the large one counts.
		[Fact]
		public void Deferred_SmallFlushesTakeNoLongerAfterALargeOne()
		{
			using var ctx = new Context();
			var world = ctx.World;
			var entities = new EntityView[400_000];
			for (var i = 0; i < entities.Length; i++)
				entities[i] = world.Entity();

			var before = Small();
			Flush(entities);
			Assert.InRange(Small() / before, 0, 10);
			// Too few of the places the tables have now to clear them all.
			Flush(entities.AsSpan(0, 6_000));
			Assert.InRange(Small() / before, 0, 10);

			// The best of 10 times 1,000 flushes.
			double Small()
			{
				var best = double.MaxValue;
				for (var i = 0; i < 10; i++)
				{
					var start = System.Diagnostics.Stopwatch.GetTimestamp();
					for (var j = 0; j < 500; j++)
						Flush(entities.AsSpan(0, 1));
					best = Math.Min(best, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
				}
				return best;
			}

			void Flush(ReadOnlySpan<EntityView> all)
			{
				world.BeginDeferred();
				foreach (var entity in all)
					entity.Set(new Number { Value = 1 });
				world.EndDeferred();
				world.BeginDeferred();
				foreach (var entity in all)
					entity.Unset<Number>();
				world.EndDeferred();
			}
		}

        [Fact]
        public void A_deferred_block_that_throws_leaves_the_world_as_usual()
        {
            using var world = new World();
            var entity = world.Entity();
            Assert.Throws<InvalidOperationException>(() => world.Deferred(w =>
            {
                w.Set(entity.ID, new Number { Value = 1 });
                throw new InvalidOperationException();
            }));
            Assert.False(world.IsDeferred);
            Assert.Equal(1, entity.Get<Number>().Value);
            entity.Unset<Number>();
            Assert.False(entity.Has<Number>());
        }
    }
}
