using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render.Tests;

namespace TinyEcs.Tests;

/// <summary>Transforms go down the hierarchy in parts: <see cref="TransformPlugin"/> on several threads.</summary>
[Collection("WorkerBytes")]
public class HierarchyPartsTests
{
	private struct A { public int Value; }
	private struct B { public long Value; }
	private struct Tag;

	private readonly Random _random = new(5);

	private static App NewApp(int workers, int fewThings = 1)
		=> new App(new World(), new ThreadedSystemExecutor(workers)) { FewThings = fewThings }.AddPlugin(new TransformPlugin());

	private float Float(float from, float to) => from + _random.NextSingle() * (to - from);

	private Transform AnyTransform() => new()
	{
		Translation = new(Float(-10, 10), Float(-10, 10), Float(-10, 10)),
		Rotation = Quaternion.CreateFromYawPitchRoll(Float(-3, 3), Float(-3, 3), Float(-3, 3)),
		Scale = new(Float(0.9f, 1.1f), Float(0.9f, 1.1f), Float(-1.1f, -0.9f)),
	};

	// With what else it has: 6 kinds, and as many again for each of having a parent and having children.
	private ulong Spawn(World world, int kind, bool transform = true)
	{
		var entity = world.Entity();
		if (kind is 1 or 4)
			entity.Set(new A());
		if (kind is 2 or 4 or 5)
			entity.Set(new B());
		if (kind is 3 or 5)
			entity.Set(new Tag());
		if (transform)
			entity.Set(AnyTransform());
		return entity.ID;
	}

	private void MoveAll(World world, List<ulong> entities)
	{
		foreach (var entity in entities)
		{
			if (world.Has<Transform>(entity))
				world.Get<Transform>(entity) = AnyTransform();
		}
	}

	// From the entity up to its root, as if there were no other. The mapper says who is whose parent, not the component.
	private static Matrix4x4 Walk(World world, ulong entity)
	{
		var own = world.Get<Transform>(entity).ToMatrix();
		var parent = world.GetParent(entity);
		return parent.IsValid() && world.Has<Transform>(parent) ? own * Walk(world, parent) : own;
	}

	private static void AssertAllAreWhereTheyBelong(World world, List<ulong> entities)
	{
		foreach (var entity in entities)
		{
			if (!world.Has<Transform>(entity))
				continue;
			var expected = Walk(world, entity);
			var actual = world.Get<GlobalTransform>(entity).Value;
			if (!MemoryMarshal.AsBytes(new Span<Matrix4x4>(ref expected)).SequenceEqual(MemoryMarshal.AsBytes(new Span<Matrix4x4>(ref actual))))
				Assert.Fail($"Entity {entity}: expected {expected}, got {actual}");
		}
	}

	// Each time all of them move, so that a value of the frame before is a wrong one.
	private void UpdateAndCheck(App app, List<ulong> entities, int frames = 3)
	{
		for (var frame = 0; frame < frames; frame++)
		{
			MoveAll(app.GetWorld(), entities);
			app.Update();
			AssertAllAreWhereTheyBelong(app.GetWorld(), entities);
		}
	}

	[Theory]
	[InlineData(0, 1)]
	[InlineData(1, 1)]
	[InlineData(4, 1)]
	[InlineData(4, 1000)] // some of the levels alone
	public void RandomForest(int workers, int fewThings)
	{
		var app = NewApp(workers, fewThings);
		var world = app.GetWorld();
		var entities = Enumerable.Range(0, 5000).Select(i => Spawn(world, _random.Next(6), transform: i % 50 != 7)).ToList();

		// A parent is any of those before it, or the last one, for depth. The rows are in another order than the trees.
		var order = entities.OrderBy(_ => _random.Next()).ToArray();
		var depths = new Dictionary<ulong, int> { [order[0]] = 0 };
		for (var i = 1; i < order.Length; i++)
		{
			var parent = order[_random.Next(3) == 0 ? _random.Next(i) : i - 1];
			if (_random.Next(100) == 0 || depths[parent] == 30)
				depths[order[i]] = 0;
			else
			{
				world.AddChild(parent, order[i]);
				depths[order[i]] = depths[parent] + 1;
			}
		}
		Assert.Equal(30, depths.Values.Max());
		Assert.True(depths.Values.Count(d => d == 0) > 20);

		UpdateAndCheck(app, entities);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void AllUnderOneRoot(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var entities = new List<ulong>();
		ulong Child(ulong parent)
		{
			var child = Spawn(world, entities.Count % 6);
			world.AddChild(parent, child);
			entities.Add(child);
			return child;
		}

		var root = Spawn(world, 0);
		entities.Add(root);
		for (var i = 0; i < 10_000; i++)
			Child(root);
		root = Spawn(world, 0);
		entities.Add(root);
		for (var i = 0; i < 100; i++)
		{
			var child = Child(root);
			for (var k = 0; k < 100; k++)
				Child(child);
		}

		UpdateAndCheck(app, entities);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void OneLongChain(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var entities = Enumerable.Range(0, 2000).Select(i => Spawn(world, i % 6)).ToList();
		for (var i = entities.Count - 1; i > 0; i--)
			world.AddChild(entities[i - 1], entities[i]);
		foreach (var entity in entities) // or 1.1 to the power of 2000
			world.Get<Transform>(entity).Scale = Vector3.One;

		app.Update();
		AssertAllAreWhereTheyBelong(world, entities);
		Assert.True(float.IsFinite(world.Get<GlobalTransform>(entities[^1]).Translation.Length()));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ParentWithoutTransformIsNoParent(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		// The second has had a transform: what is left of it does not count.
		var untouched = Matrix4x4.CreateTranslation(1000, 0, 0);
		var parents = new[] { Spawn(world, 1, transform: false), world.Entity().Set(new GlobalTransform { Value = untouched }).ID };
		foreach (var parent in parents)
		{
			var child = world.Entity().Set(Transform.FromXY(3, 0)).ID;
			var grandchild = world.Entity().Set(Transform.FromXY(1, 0)).ID;
			world.AddChild(parent, child);
			world.AddChild(child, grandchild);

			app.Update();
			Assert.Equal(new Vector3(3, 0, 0), world.Get<GlobalTransform>(child).Translation);
			Assert.Equal(new Vector3(4, 0, 0), world.Get<GlobalTransform>(grandchild).Translation);
		}
		Assert.Equal(untouched, world.Get<GlobalTransform>(parents[1]).Value);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ChildWithoutTransformEndsTheWalk(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var root = world.Entity().Set(Transform.FromXY(100, 0)).ID;
		var before = world.Entity().Set(Transform.FromXY(1, 0)).ID;
		var plain = Spawn(world, 2, transform: false);
		var after = world.Entity().Set(Transform.FromXY(2, 0)).ID;
		var below = world.Entity().Set(Transform.FromXY(3, 0)).ID;
		foreach (var child in new[] { before, plain, after })
			world.AddChild(root, child);
		world.AddChild(plain, below);

		app.Update();
		Assert.Equal(101, world.Get<GlobalTransform>(before).Translation.X);
		Assert.Equal(102, world.Get<GlobalTransform>(after).Translation.X);
		Assert.Equal(3, world.Get<GlobalTransform>(below).Translation.X);
	}

	// Children is public: one list may be under several parents. Each child is written once, for the parent that it names.
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void ASharedListBelongsToTheParentThatIsNamed(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var parent = world.Entity().Set(Transform.FromXYZ(1, 1, 1)).ID;
		var children = new List<ulong>();
		for (var i = 0; i < 2000; i++)
		{
			children.Add(world.Entity().Set(new Transform()).ID);
			world.AddChild(parent, children[^1]);
		}
		for (var other = 2; other < 6; other++)
			world.Entity().Set(Transform.FromXYZ(other, other, other)).Set(world.Get<Children>(parent));

		for (var frame = 0; frame < 500; frame++)
		{
			app.Update();
			foreach (var child in children)
				Assert.Equal(Vector3.One, world.Get<GlobalTransform>(child).Translation);
		}
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ParentUnsetByHandMakesARoot(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var parent = world.Entity().Set(Transform.FromXY(100, 0)).ID;
		var child = world.Entity().Set(Transform.FromXY(10, 0)).ID;
		var grandchild = world.Entity().Set(Transform.FromXY(1, 0)).ID;
		world.AddChild(parent, child);
		world.AddChild(child, grandchild);
		world.Unset<Parent>(child);

		app.Update();
		Assert.Equal(10, world.Get<GlobalTransform>(child).Translation.X);
		Assert.Equal(11, world.Get<GlobalTransform>(grandchild).Translation.X);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ACycleBelowARootEnds(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var entities = Enumerable.Range(0, 3).Select(_ => world.Entity().Set(Transform.FromXY(1, 0)).ID).ToArray();
		for (var i = 0; i < 3; i++)
			world.AddChild(entities[i], entities[(i + 1) % 3]);
		world.Unset<Parent>(entities[0]);

		// On a thread of its own: without an end the test fails, and does not hang.
		var thread = new Thread(app.Update) { IsBackground = true };
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "It goes round and round.");
		Assert.Equal([1, 2, 3], entities.Select(e => world.Get<GlobalTransform>(e).Translation.X));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void ChangesBetweenFrames(int workers)
	{
		var app = NewApp(workers);
		var world = app.GetWorld();
		var entities = Enumerable.Range(0, 1000).Select(_ => Spawn(world, _random.Next(6))).ToList();
		for (var i = 1; i < entities.Count; i++)
		{
			if (i % 10 != 0)
				world.AddChild(entities[_random.Next(i)], entities[i]);
		}

		int removedArchetypes = 0, despawned = 0;
		for (var frame = 0; frame < 100; frame++)
		{
			for (var change = 0; change < 50; change++)
			{
				var entity = entities[_random.Next(entities.Count)];
				var other = entities[_random.Next(entities.Count)];
				switch (_random.Next(8))
				{
					// Only what has little below it, or all would be gone soon.
					case 0 when !world.Has<Children>(entity) || _random.Next(20) == 0:
						world.Delete(entity);
						despawned += entities.RemoveAll(e => !world.Exists(e));
						break;
					case 1 or 2 when !IsBelow(other, entity):
						world.AddChild(other, entity);
						break;
					case 3:
						world.RemoveChild(entity);
						break;
					case 4 when world.Has<A>(entity):
						world.Unset<A>(entity);
						break;
					case 4:
						world.Set(entity, new A());
						break;
					case 5 when world.Has<Tag>(entity):
						world.Unset<Tag>(entity);
						break;
					case 5:
						world.Set(entity, new Tag());
						break;
					case 6 when world.Has<Transform>(entity) && _random.Next(3) == 0:
						world.Unset<Transform>(entity);
						break;
					case 6:
						world.Set(entity, AnyTransform());
						break;
					case 7:
						entities.Add(Spawn(world, _random.Next(6)));
						world.AddChild(other, entities[^1]);
						break;
				}
			}
			if (frame % 3 == 0)
				removedArchetypes += world.RemoveEmptyArchetypes();

			UpdateAndCheck(app, entities, frames: 1);
		}
		Assert.True(removedArchetypes > 0 && despawned > 100 && entities.Count > 300, $"{removedArchetypes} {despawned} {entities.Count}");

		bool IsBelow(ulong entity, ulong top)
		{
			for (; entity.IsValid(); entity = world.GetParent(entity))
			{
				if (entity == top)
					return true;
			}
			return false;
		}
	}

	// Commands.Spawn makes its entity at once, while parts of the walk look up others in the same table.
	[Fact]
	public void ASystemSpawnsMeanwhile()
	{
		var app = NewApp(4);
		var world = app.GetWorld();
		// Used ids, whose generation is not 0: an entry of the table that is still empty has that one.
		foreach (var used in Enumerable.Range(0, 2050).Select(_ => world.Entity().ID).ToArray())
			world.Delete(used);
		var entities = Enumerable.Range(0, 2000).Select(i => Spawn(world, i % 6)).ToList();
		Assert.All(entities, e => Assert.NotEqual(e, (uint)e));
		for (var i = 1; i < entities.Count; i++)
			world.AddChild(entities[_random.Next(i)], entities[i]);
		// Deeper than all others: so the root is written first, and the end of this chain last.
		for (var i = 0; i < 50; i++)
		{
			var child = Spawn(world, i % 6);
			world.AddChild(i == 0 ? entities[0] : entities[^1], child);
			entities.Add(child);
		}
		float X(ulong entity) => Volatile.Read(ref world.Get<GlobalTransform>(entity).Value.M41);

		app.Update(); // only now they have a GlobalTransform
		float first = 0, last = 0;
		var meanwhile = 0;
		app.AddSystem((Commands commands) =>
		{
			for (var i = 0; i < 3000; i++)
			{
				var began = X(entities[0]) != first;
				commands.Spawn();
				if (began && X(entities[^1]) == last)
					meanwhile++;
			}
		}).InStage(Stage.PostUpdate).Build();

		var overlaps = 0;
		var before = world.EntityCount;
		for (var frame = 0; frame < 300; frame++)
		{
			(first, last, meanwhile) = (X(entities[0]), X(entities[^1]), 0);
			UpdateAndCheck(app, entities, frames: 1);
			if (meanwhile > 0)
				overlaps++;
		}
		Assert.Equal(900_000, world.EntityCount - before);
		Assert.True(overlaps > 0, "The two never ran at the same time: this has tested nothing.");
	}

	[Fact]
	public void NoAllocationWhenWarm()
	{
		var app = NewApp(4);
		var world = app.GetWorld();
		var root = Spawn(world, 0);
		for (var i = 0; i < 1000; i++)
		{
			var child = Spawn(world, i % 6);
			if (i % 2 == 0)
				world.AddChild(root, child);
			for (var k = 0; k < 3; k++)
				world.AddChild(child, Spawn(world, k));
		}
		Assert.Equal(0, WorkerBytes.OfWarmFrames(app));
	}

	// What the test above stands on.
	[Fact]
	public void WorkerBytesSeesEachThread()
	{
		using var executor = new ThreadedSystemExecutor(4);
		var app = new App(new World(), executor);
		var allocates = false;
		var arrived = 0;
		void Allocate(int _, int parts)
		{
			Interlocked.Increment(ref arrived);
			while (Volatile.Read(ref arrived) < parts)
				Thread.Yield();
			if (allocates)
				GC.KeepAlive(new byte[1000]);
		}
		Action<int, int> work = Allocate;
		app.RunParts(work, 5);

		foreach (var expected in new[] { 0, 5 })
		{
			allocates = expected > 0;
			arrived = 0;
			var before = WorkerBytes.Of(app);
			app.RunParts(work, 5);
			Assert.Equal(expected, (WorkerBytes.Of(app) - before) / 1000);
		}

		app.AddSystem((Local<int> _) =>
		{
			arrived = 0;
			app.RunParts(work, 5);
		}).InStage(Stage.Update).Build();
		Assert.InRange(WorkerBytes.OfWarmFrames(app), 500_000, 520_000);
	}

	[Fact]
	public void RowsAreSharedOutInOrder()
	{
		using var world = new World();
		var query = world.QueryBuilder().With<Transform>().Build();
		var rows = new QueryRows();
		Assert.Equal(0, rows.Match(query));
		foreach (var _ in rows.Of(0, 1))
			Assert.Fail("Nothing has a transform.");

		foreach (var count in new[] { 1, 40, 0, 0, 7, 100, 3 })
		{
			var kind = _random.Next(6);
			for (var i = 0; i < count; i++)
				Spawn(world, kind);
		}
		var gone = Spawn(world, 5); // an archetype with nothing in it
		world.Set(gone, new Other());
		world.Delete(gone);

		var expected = new List<ulong>();
		var iterator = query.Iter();
		while (iterator.Next())
		{
			for (var row = 0; row < iterator.Count; row++)
				expected.Add(iterator.Archetype.EntityIdAt(row));
		}
		foreach (var parts in new[] { 1, 2, 3, 10, 151, 200 })
		{
			Assert.Equal(151, rows.Match(query));
			var all = new List<ulong>();
			for (var part = 0; part < parts; part++)
			{
				var before = all.Count;
				foreach (var (archetype, first, count) in rows.Of(part, parts))
				{
					Assert.True(count > 0);
					for (var row = first; row < first + count; row++)
						all.Add(archetype.EntityIdAt(row));
				}
				Assert.InRange(all.Count - before, 151 / parts, 151 / parts + 1);
			}
			Assert.Equal(expected, all);
		}
	}

	private struct Other { public int Value; }
}
