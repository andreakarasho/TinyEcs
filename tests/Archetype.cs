using System.Runtime.CompilerServices;

namespace TinyEcs.Tests
{
	public class ArchetypeTest
	{
		[Theory]
		[InlineData(10)]
        [InlineData(4096)]
		[InlineData(5000)]
        [InlineData(4096 * 2)]
		public void Archetype_Check_Linear_Entities_Adding_Only(int amount)
		{
			using var ctx = new Context();

			var arch = ctx.World.Root;

			for (var i = 0; i < amount; ++i)
				arch.Add((ulong)(i + 1));

			Assert.Equal(amount, arch.Count);
		}

		[Theory]
		[InlineData(10)]
        [InlineData(4096)]
		[InlineData(5000)]
        [InlineData(4096 * 2)]
		public void Archetype_Check_Linear_Entities_Adding_Removing(int amount)
		{
			using var ctx = new Context();

			var entities = new List<EntityView>();
			for (var i = 0; i < amount; ++i)
				entities.Add(ctx.World.Entity());


			entities.First().Delete();
			entities.Last().Delete();
			entities[entities.Count / 2].Delete();

			var arch = ctx.World.Root;
			Assert.Equal(amount - 3, arch.Count);
		}

		private struct Holder { public byte[] Bytes; }

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void What_an_entity_held_is_released_with_it(bool isMoved)
		{
			using var world = new World();
			var held = Hold(world, isMoved);
			GC.Collect();
			Assert.False(held.IsAlive);
			GC.KeepAlive(world);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static WeakReference Hold(World world, bool isMoved)
		{
			var bytes = new byte[100];
			var entity = world.Entity().Set(new Holder { Bytes = bytes });
			if (isMoved)
				entity.Unset<Holder>();
			else
				entity.Delete();
			return new WeakReference(bytes);
		}

		[Fact]
		public void An_entity_made_in_an_archetype_has_default_values_that_are_new()
		{
			using var world = new World();
			var archetype = world.Archetype(world.Component<IntComponent>());
			world.Entity().Set(new IntComponent { Value = 7 }).Delete();
			world.Update();
			var tick = world.CurrentTick;

			var entity = world.Entity(archetype);
			Assert.Equal(0, entity.Get<IntComponent>().Value);
			Assert.Equal(tick, world.GetAddedTick<IntComponent>(entity.ID));
			Assert.Equal(tick, world.GetChangedTick<IntComponent>(entity.ID));
		}
	}
}
