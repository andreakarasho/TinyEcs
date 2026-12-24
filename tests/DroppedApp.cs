using System.Runtime.CompilerServices;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public class DroppedAppTests
{
	private struct A { public int Value; }
	private struct B { public int Value; }
	private struct C { public int Value; }

	// Nothing a thread keeps, like the array it caches for ArrayPool.Shared, may lead to the world.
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

	[Fact]
	public void ADroppedAppEndsItsWorkerThreads()
	{
		var workers = RunAndDropForWorkers();
		Assert.NotEmpty(workers);

		GC.Collect();
		GC.WaitForPendingFinalizers();

		Assert.All(workers, t => Assert.True(t.Join(TimeSpan.FromSeconds(5)), t.Name + " still runs"));
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static Thread[] RunAndDropForWorkers()
	{
		var caller = Thread.CurrentThread;
		var workers = new HashSet<Thread>();
		var app = new App(new World(), ThreadingMode.Multi);
		for (var i = 0; i < 12; i++)
		{
			app.AddSystem((Local<int> _) =>
			{
				if (Thread.CurrentThread != caller)
					lock (workers)
						workers.Add(Thread.CurrentThread);
				Thread.Sleep(1);
			}).InStage(TinyEcs.Bevy.Stage.Update).Build();
		}

		app.Update();
		return workers.ToArray();
	}
}
