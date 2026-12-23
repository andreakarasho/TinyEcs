namespace TinyEcs.Tests
{
    public class WorldTest
    {
        [Fact]
        public void World_Create_Destroy()
        {
            using var ctx = new Context();
            ctx.World.Entity();
            ctx.World.Dispose();

            Assert.Equal(0, ctx.World.EntityCount);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(10_000)]
        public async void World_Create_Destroy_Threading(int times)
        {
           using var ctx = new Context();

           var list = new List<Task>();
           for (var i = 0; i < times;i++)
           {
               list.Add(Task.Run(() => ctx.World.Entity()));
           }

           await Task.WhenAll(list.ToArray());

           ctx.World.Dispose();

           Assert.Equal(0, ctx.World.EntityCount);
        }

        [Fact]
        public void TryGetRowFindsAndMisses()
        {
            using var ctx = new Context();
            var world = ctx.World;
            var entities = new ulong[10_000]; // more than one chunk of ids
            for (var i = 0; i < entities.Length; i++)
            {
                var entity = world.Entity().Set(new IntComponent { Value = i });
                if (i % 2 == 0)
                    entity.Set(new FloatComponent());
                entities[i] = entity.ID;
            }
            var dead = entities[^1];
            world.Delete(dead);
            var used = entities[^2];
            world.Delete(used);
            var again = world.Entity().Set(new IntComponent { Value = -1 }).ID;
            Assert.Equal((uint)used, (uint)again);

            var wrong = 0;
            var threads = Enumerable.Range(0, 4).Select(_ => new Thread(() =>
            {
                for (var round = 0; round < 20; round++)
                {
                    for (var i = 0; i < entities.Length - 2; i++)
                    {
                        if (!world.TryGetRow(entities[i], out var archetype, out var row)
                            || archetype.GetReferenceAt<IntComponent>(archetype.GetComponentIndex<IntComponent>(), row).Value != i)
                            Interlocked.Increment(ref wrong);
                    }
                    foreach (var none in new ulong[] { 0, dead, used, 1_000_000_000, uint.MaxValue, ulong.MaxValue })
                    {
                        if (world.TryGetRow(none, out Archetype? _, out int _))
                            Interlocked.Increment(ref wrong);
                    }
                }
            })).ToArray();
            foreach (var thread in threads) thread.Start();
            foreach (var thread in threads) thread.Join();
            Assert.Equal(0, wrong);

            Assert.True(world.TryGetRow(again, out var found, out var at));
            Assert.Equal(-1, found.GetReferenceAt<IntComponent>(found.GetComponentIndex<IntComponent>(), at).Value);
            Assert.Equal(again, found.EntityIdAt(at));

            // More bits than an id has, beside those of a live one.
            Assert.False(world.TryGetRow(again | 1ul << 48, out _, out _));
            Assert.False(world.TryGetRow(again | 1ul << 63, out _, out _));
        }
    }
}
