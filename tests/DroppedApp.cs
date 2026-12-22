using System.Runtime.CompilerServices;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public class DroppedAppTests
{
	private struct A { public int Value; }
	private struct B { public int Value; }
	private struct C { public int Value; }

	// The worker threads outlive their app: nothing they keep, like the array a thread caches for
	// ArrayPool.Shared, may lead to its world.
	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	[InlineData(ThreadingMode.Auto)]
	public void ADroppedAppFreesItsWorld(ThreadingMode mode)
	{
		var worlds = new List<WeakReference>();
		for (var i = 0; i < 10; i++)
			worlds.Add(RunAndDrop(mode));

		for (var i = 0; i < 10 && worlds.Exists(w => w.IsAlive); i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		Assert.Equal(0, worlds.Count(w => w.IsAlive));
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference RunAndDrop(ThreadingMode mode)
	{
		var world = new World();
		var app = new App(world, mode);
		// One query each, or the first system matches the archetypes for all of them. The sleep
		// leaves the workers time to take their share of the batch.
		app.AddSystem((Query<Data<A>> q) => { foreach (var _ in q) { } Thread.Sleep(1); }).InStage(TinyEcs.Bevy.Stage.Update).Build();
		app.AddSystem((Query<Data<B>> q) => { foreach (var _ in q) { } Thread.Sleep(1); }).InStage(TinyEcs.Bevy.Stage.Update).Build();
		app.AddSystem((Query<Data<C>> q) => { foreach (var _ in q) { } Thread.Sleep(1); }).InStage(TinyEcs.Bevy.Stage.Update).Build();

		app.Update();
		world.Entity().Set(new A()); // a new archetype: the queries match again, on the workers
		app.Update();
		return new WeakReference(world);
	}
}
