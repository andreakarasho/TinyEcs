using System.Diagnostics;
using System.Runtime.CompilerServices;
using TinyEcs.Bevy;
using Stage = TinyEcs.Bevy.Stage;

namespace TinyEcs.Tests;

/// <summary>Work in numbered parts: <c>App.RunParts</c> and the executors below it.</summary>
public class WorkerPartsTests
{
	private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

	// On a thread of its own, so that a deadlock fails the test instead of hanging the suite.
	private static void Within(Action test)
	{
		Exception? error = null;
		var thread = new Thread(() =>
		{
			try { test(); }
			catch (Exception e) { error = e; }
		}) { IsBackground = true };
		thread.Start();
		Assert.True(thread.Join(Limit), "It hangs.");
		if (error != null)
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
	}

	private static void WaitFor(ManualResetEventSlim signal) => Assert.True(signal.Wait(Limit), "Nobody gave the signal.");

	// Comes back when as many threads as there are parts are in here.
	private static void Meet(ref int arrived, int parts)
	{
		Interlocked.Increment(ref arrived);
		var start = Stopwatch.GetTimestamp();
		while (Volatile.Read(ref arrived) < parts)
		{
			if (Stopwatch.GetElapsedTime(start) > Limit)
				throw new TimeoutException("The parts do not run at once.");
			Thread.Yield();
		}
	}

	[Theory]
	[InlineData(0, 1)]
	[InlineData(0, 3)]
	[InlineData(0, 100)]
	[InlineData(1, 1)]
	[InlineData(1, 3)]
	[InlineData(1, 100)]
	[InlineData(4, 1)]
	[InlineData(4, 3)]
	[InlineData(4, 100)]
	public void EachPartRunsOnce(int workers, int parts) => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(workers);
		Assert.Equal(workers + 1, executor.Threads);
		var runs = new int[parts];
		var wrong = 0;
		// Many short calls, one right after another: a worker is often late for its own.
		for (var call = 1; call <= 2000; call++)
		{
			executor.RunParts((part, of) =>
			{
				if (of != parts)
					Interlocked.Increment(ref wrong);
				Interlocked.Increment(ref runs[part]);
			}, parts);
			Assert.All(runs, n => Assert.Equal(call, n));
		}
		Assert.Equal(0, wrong);
	});

	[Fact]
	public void AsManyPartsAsThreadsRunAtOnce() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var threads = new Thread[5];
		var arrived = 0;
		executor.RunParts((part, parts) =>
		{
			threads[part] = Thread.CurrentThread;
			Meet(ref arrived, parts);
		}, 5);

		Assert.Equal(5, threads.Distinct().Count());
		Assert.Contains(Thread.CurrentThread, threads);
		Assert.Equal(["tinyecs-part-0", "tinyecs-part-1", "tinyecs-part-2", "tinyecs-part-3"],
			threads.Where(t => t != Thread.CurrentThread).Select(t => t.Name).Order());
	});

	[Fact]
	public void FewThingsStayWithTheCaller() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var app = new App(new World(), executor);
		Assert.Equal(1, app.PartsFor(0));
		Assert.Equal(1, app.PartsFor(1999));
		Assert.True(app.PartsFor(2000) > 1);
		app.FewThings = 1;
		Assert.True(app.PartsFor(1) > 1);

		Thread? ran = null;
		app.RunParts((_, _) => ran = Thread.CurrentThread, 1);
		Assert.Same(Thread.CurrentThread, ran);
		Assert.Null(executor._parts);
	});

	[Fact]
	public void SingleStartsNoThread() => Within(() =>
	{
		foreach (var app in new[] { new App(new World(), ThreadingMode.Single), new App(new World(), new SequentialSystemExecutor()) })
		{
			var threads = new Thread[100];
			app.RunParts((part, _) => threads[part] = Thread.CurrentThread, 100);
			Assert.All(threads, t => Assert.Same(Thread.CurrentThread, t));
			Assert.Equal(1, app.PartsFor(1_000_000));
		}
	});

	[Theory]
	[InlineData(-1)] // the sequential one
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void WhatAPartThrowsReachesTheCaller(int workers) => Within(() =>
	{
		SystemExecutor executor = workers < 0 ? new SequentialSystemExecutor() : new ThreadedSystemExecutor(workers);
		for (var call = 0; call < 5; call++)
		{
			var ended = 0;
			var e = Assert.Throws<InvalidOperationException>(() => executor.RunParts((part, _) =>
			{
				if (part is 2 or 7)
					throw new InvalidOperationException("part " + part);
				Thread.Sleep(1);
				Interlocked.Increment(ref ended);
			}, 10));
			Assert.Contains(e.Message, new[] { "part 2", "part 7" });
			Assert.Equal(8, ended);

			var next = 0;
			executor.RunParts((_, _) => Interlocked.Increment(ref next), 10);
			Assert.Equal(10, next);
		}
		(executor as IDisposable)?.Dispose();
	});

	[Fact]
	public void InterruptedCallerStillWaits() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(1);
		var caller = Thread.CurrentThread;
		int arrived = 0, ended = 0;
		executor.RunParts((_, parts) =>
		{
			Meet(ref arrived, parts); // so each thread has one
			if (Thread.CurrentThread == caller)
				caller.Interrupt();
			else
				Thread.Sleep(100);
			Interlocked.Increment(ref ended);
		}, 2);
		Assert.Equal(2, ended);
		// It is told once it may leave.
		Assert.Throws<ThreadInterruptedException>(() => Thread.Sleep(1));
	});

	[Fact]
	public void CallWithinACall() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var runs = new int[5, 20];
		var elsewhere = 0;
		var arrived = 0;
		executor.RunParts((outer, parts) =>
		{
			Meet(ref arrived, parts); // so each thread asks from within
			var caller = Thread.CurrentThread;
			executor.RunParts((inner, _) =>
			{
				if (Thread.CurrentThread != caller)
					Interlocked.Increment(ref elsewhere);
				Interlocked.Increment(ref runs[outer, inner]);
			}, 20);
		}, 5);

		Assert.All(runs.Cast<int>(), n => Assert.Equal(1, n));
		Assert.Equal(0, elsewhere);
	});

	[Fact]
	public void CallsFromTwoSystemsAtOnce() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var app = new App(new World(), executor);
		using var firstRuns = new ManualResetEventSlim();
		using var secondEnded = new ManualResetEventSlim();
		int[] first = new int[10], second = new int[10];
		var elsewhere = 0;
		// The first call cannot end before the second one has.
		app.AddSystem((Local<int> _) => app.RunParts((part, _) =>
		{
			firstRuns.Set();
			WaitFor(secondEnded);
			Interlocked.Increment(ref first[part]);
		}, 10)).InStage(Stage.Update).Build();
		app.AddSystem((Local<int> _) =>
		{
			WaitFor(firstRuns);
			var caller = Thread.CurrentThread;
			app.RunParts((part, _) =>
			{
				if (Thread.CurrentThread != caller)
					Interlocked.Increment(ref elsewhere);
				Interlocked.Increment(ref second[part]);
			}, 10);
			secondEnded.Set();
		}).InStage(Stage.Update).Build();

		app.Update();
		Assert.All(first.Concat(second), n => Assert.Equal(1, n));
		Assert.Equal(0, elsewhere);
	});

	[Fact]
	public void SystemsInParallelMayUseParts() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var app = new App(new World(), executor);
		int[] first = new int[100], second = new int[100];
		app.AddSystem((Local<int> _) => app.RunParts((part, _) => Interlocked.Increment(ref first[part]), 100)).InStage(Stage.Update).Build();
		app.AddSystem((Local<int> _) => app.RunParts((part, _) => Interlocked.Increment(ref second[part]), 100)).InStage(Stage.Update).Build();

		for (var frame = 1; frame <= 1000; frame++)
		{
			app.Update();
			Assert.All(first.Concat(second), n => Assert.Equal(frame, n));
		}
	});

	[Fact]
	public void ACallKeepsNothing() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var used = RunWithSomething(executor);
		GC.Collect();
		Assert.False(used.IsAlive);
	});

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference RunWithSomething(SystemExecutor executor)
	{
		var something = new int[1];
		var arrived = 0;
		executor.RunParts((_, parts) =>
		{
			Interlocked.Increment(ref something[0]);
			Meet(ref arrived, parts);
		}, 5);
		Assert.Equal(5, something[0]);
		return new WeakReference(something);
	}

	[Fact]
	public void DroppedAppEndsItsThreads()
	{
		var (threads, world) = RunAndDrop();
		Assert.Equal(4, threads.Count(t => t.Name!.StartsWith("tinyecs-part-")));

		for (var i = 0; i < 10 && world.IsAlive; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}

		Assert.False(world.IsAlive);
		Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromSeconds(5)), t.Name + " still runs"));
	}

	// Two systems at once, so that the first call for the threads comes from two sides.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static (Thread[] Threads, WeakReference World) RunAndDrop()
	{
		var caller = Thread.CurrentThread;
		var threads = new HashSet<Thread>();
		var world = new World();
		var app = new App(world, new ThreadedSystemExecutor(4));
		void Run()
		{
			app.RunParts((_, _) =>
			{
				if (Thread.CurrentThread != caller)
					lock (threads)
						threads.Add(Thread.CurrentThread);
				Thread.Sleep(1);
			}, 40);
		}
		app.AddSystem((Local<int> _) => Run()).InStage(Stage.Update).Build();
		app.AddSystem((Local<int> _) => Run()).InStage(Stage.Update).Build();

		for (var i = 0; i < 2; i++)
			app.Update();
		return (threads.ToArray(), new WeakReference(world));
	}

	[ThreadStatic]
	private static long s_before;

	[Fact]
	public void WarmRunAllocatesNothing() => Within(() =>
	{
		using var executor = new ThreadedSystemExecutor(4);
		var arrived = 0;
		var sum = 0;
		var bytes = new long[5];
		// As many parts as threads, and none ends before all have begun: each thread has one.
		Action<int, int> begin = (_, parts) =>
		{
			Meet(ref arrived, parts);
			s_before = GC.GetAllocatedBytesForCurrentThread();
		};
		Action<int, int> end = (part, parts) =>
		{
			bytes[part] = GC.GetAllocatedBytesForCurrentThread() - s_before;
			Meet(ref arrived, parts);
		};
		Action<int, int> work = (part, _) => Interlocked.Add(ref sum, part);

		// The first one warms. On .NET 11 a lock allocates 56 bytes when two threads first want it at once, which may be late.
		// The pool has two such locks, so 2 rounds more are spoiled at most. What each call allocates is in all of them.
		for (var round = 0; round < 2 || round < 6 && bytes.Any(b => b != 0); round++)
		{
			arrived = 0;
			executor.RunParts(begin, 5);
			for (var i = 0; i < 1000; i++)
				executor.RunParts(work, 20);
			arrived = 0;
			executor.RunParts(end, 5);
		}
		Assert.Equal(new long[5], bytes);
	});
}
