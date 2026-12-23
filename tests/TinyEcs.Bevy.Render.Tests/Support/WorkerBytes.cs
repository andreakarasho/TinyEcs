namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Counts what an app allocates, on the threads of its executor too.</summary>
internal static class WorkerBytes
{
	private static readonly Action<int, int> s_add = Add;
	private static Thread? s_caller;
	private static int s_arrived;
	private static long s_bytes;

	/// <summary>The bytes that all workers and the caller have allocated so far. Asking allocates nothing.</summary>
	public static long Of(App app)
	{
		s_caller = Thread.CurrentThread;
		s_bytes = GC.GetAllocatedBytesForCurrentThread();
		if (app._executor is ThreadedSystemExecutor { Threads: var threads } executor)
		{
			Ask(executor._pool, threads);
			Ask(executor._parts, threads);
		}
		return s_bytes;
	}

	/// <summary>What 100 frames allocate once all is warm: the least of up to 5 times that many.</summary>
	// On .NET 11 a lock allocates 56 bytes when two threads first want it at once, which may be late. A pool has two such
	// locks, and there are two pools: 4 rounds are spoiled at most. What is allocated each frame is in all of the 5.
	public static long OfWarmFrames(App app)
	{
		for (var i = 0; i < 50; i++)
			app.Update();
		var least = long.MaxValue;
		for (var round = 0; round < 5 && least > 0; round++)
		{
			var before = Of(app);
			for (var i = 0; i < 100; i++)
				app.Update();
			least = Math.Min(least, Of(app) - before);
		}
		return least;
	}

	private static void Ask(ParallelSystemExecutor? pool, int threads)
	{
		s_arrived = 0;
		pool?.Run(s_add, threads);
	}

	// As many parts as threads, and none ends before all have begun: each thread has one.
	private static void Add(int part, int parts)
	{
		Interlocked.Increment(ref s_arrived);
		while (Volatile.Read(ref s_arrived) < parts)
			Thread.Yield();
		if (Thread.CurrentThread != s_caller)
			Interlocked.Add(ref s_bytes, GC.GetAllocatedBytesForCurrentThread());
	}
}
