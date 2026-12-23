// Only ever constructed by ThreadedSystemExecutor. A host without OS threads
// (wasi guest) builds its App with a SequentialSystemExecutor, which makes this
// type unreachable and lets the trimmer drop it — no preprocessor gate needed.
using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace TinyEcs.Bevy;

/// <summary>
/// Persistent worker pool that runs the numbered parts of one piece of work in
/// parallel with NO per-dispatch allocation; a batch of conflict-free systems is
/// one such piece. Replaces the per-frame <c>Parallel.ForEach</c> the scheduler used
/// before, which allocated the whole <c>TaskReplicator</c> / <c>RangeWorker</c> / <c>Task</c>
/// scaffolding plus a capturing closure on every call — measured at ~80% of
/// frame-time GC garbage when profiling a real workload.
/// </summary>
/// <remarks>
/// Model: the background workers block on a semaphore. Each
/// <see cref="Run"/> publishes the work, wakes <c>min(workers, parts-1)</c>
/// helpers, runs parts on the CALLING thread too (so the main thread is never
/// idle on small batches), then barriers on a <see cref="CountdownEvent"/>.
/// The number of a part is handed out via <see cref="Interlocked"/> so any number of
/// workers drains the whole work. Every sync primitive is reused across calls,
/// so steady-state allocation is zero. Reflection-free — NativeAOT safe.
///
/// Thread-safety: <see cref="Run"/> is single-caller. The publish→wake→barrier
/// ordering relies on the release/acquire fences of <see cref="SemaphoreSlim"/>
/// and <see cref="CountdownEvent"/>. A helper that wakes late finds no part left, but
/// signals all the same, and only then does <see cref="Run"/> return: none is left
/// over to walk into the next call.
/// </remarks>
internal sealed class ParallelSystemExecutor : IDisposable
{
	private readonly Thread[] _workers;
	private readonly SemaphoreSlim _wake = new(0);
	private readonly CountdownEvent _done = new(1);

	private Action<int, int>? _work;
	private int _parts;
	private int _cursor;
	private volatile bool _shutdown;
	private Exception? _error; // any one of those thrown, rethrown on Run's caller

	/// <summary>The number of workers unless told otherwise.</summary>
	// One helper is woken per system per batch per frame, so pool size drives
	// semaphore traffic, not throughput: sizing it at ProcessorCount - 1 made a
	// 28-core box spend ~1 core in worker wakeups and 25% of the caller thread in
	// SemaphoreSlim.Release. Measured in-world on a real game client, standing
	// still (cores of CPU / fps): 27 -> 2.11/1752, 4 -> 1.93/1949, 2 -> 1.65/2050,
	// 1 -> 1.54/2203. Same ordering during chunk streaming. Small boxes keep the
	// old value; the cap only bites above 5 cores. TINYECS_WORKERS overrides —
	// the sweet spot is workload-dependent and worth re-measuring per game.
	public static int DefaultWorkers =>
		int.TryParse(Environment.GetEnvironmentVariable("TINYECS_WORKERS"), out var configured) && configured > 0
			? configured
			: Math.Min(Math.Max(1, Environment.ProcessorCount - 1), 4);

	/// <param name="workers">How many threads to start; the caller of <see cref="Run"/> is one more.</param>
	/// <param name="name">What their names begin with.</param>
	public ParallelSystemExecutor(int workers, string name)
	{
		_workers = new Thread[workers];
		for (var i = 0; i < workers; i++)
		{
			var t = new Thread(WorkerLoop) { IsBackground = true, Name = $"{name}-{i}" };
			_workers[i] = t;
			t.Start();
		}
	}

	/// <summary>
	/// Runs <c>work(part, parts)</c> once for each part across the pool plus the
	/// calling thread, blocking until all have ended.
	/// An exception thrown by a part is surfaced on the calling thread after
	/// the barrier, mirroring Parallel.ForEach's propagate-on-join behaviour.
	/// </summary>
	public void Run(Action<int, int> work, int parts)
	{
		_work = work;
		_parts = parts;
		_error = null;
		_cursor = 0;

		// The calling thread is itself one worker, so wake at most parts-1 helpers.
		var helpers = Math.Min(_workers.Length, parts - 1);
		if (helpers > 0)
		{
			_done.Reset(helpers);
			_wake.Release(helpers); // release fence publishes _work/_parts/_cursor
		}

		Drain(); // caller participates instead of idling

		// Who leaves earlier hands the next work to helpers of this one.
		var interrupted = false;
		while (helpers > 0)
		{
			try
			{
				_done.Wait();
				break;
			}
			catch (ThreadInterruptedException)
			{
				interrupted = true;
			}
		}
		if (interrupted)
			Thread.CurrentThread.Interrupt();

		// The worker threads root this pool until the app is collected; holding the last
		// work here would keep it from ever being, with its whole World — a test
		// suite of short-lived Apps grew to 11 GB.
		_work = null;

		if (_error is { } error)
		{
			_error = null;
			ExceptionDispatchInfo.Throw(error);
		}
	}

	// Never throws: a part that does must not keep this thread from the others, nor from the barrier.
	private void Drain()
	{
		var work = _work!;
		var parts = _parts;
		int part;
		while ((part = Interlocked.Increment(ref _cursor) - 1) < parts)
		{
			try
			{
				work(part, parts);
			}
			catch (Exception ex)
			{
				_error = ex; // last-writer-wins; enough to surface one failure
			}
		}
	}

	private void WorkerLoop()
	{
		SystemTicks.BeginRun(); // never ended: everything this thread runs is inside a run of the app

		while (true)
		{
			_wake.Wait(); // acquire fence: sees _work/_parts/_cursor published before Release
			if (_shutdown)
				return;

			Drain();
			_done.Signal();
		}
	}

	/// <summary>Tells the workers to end, without waiting for them. No work may be running.</summary>
	internal void Stop()
	{
		_shutdown = true;
		if (_workers.Length > 0) // 0 is no number to release
			_wake.Release(_workers.Length);
	}

	public void Dispose()
	{
		Stop();
		foreach (var t in _workers)
			t.Join();
		_wake.Dispose();
		_done.Dispose();
	}
}
