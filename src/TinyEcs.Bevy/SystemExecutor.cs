using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace TinyEcs.Bevy;

/// <summary>
/// Strategy for running one stage's systems. Selected once at <see cref="App"/>
/// construction — either mapped from <see cref="ThreadingMode"/> or injected
/// directly via <c>new App(world, new SequentialSystemExecutor())</c>. Injecting
/// <see cref="SequentialSystemExecutor"/> keeps every thread primitive out of the
/// reachable code, which is what a single-threaded wasi guest needs (no
/// preprocessor gate required).
/// </summary>
public abstract class SystemExecutor
{
	// Internal so the strategy set stays closed: external assemblies can't
	// override an internal abstract, and the two shipped executors cover the
	// only two execution models the scheduler supports.
	internal abstract void ExecuteStage(App.StageRuntime runtime, TinyEcs.World world);

	/// <summary>How many threads <see cref="RunParts"/> has, the caller among them. Asking starts none.</summary>
	internal abstract int Threads { get; }

	/// <summary>
	/// Runs <c>work(part, parts)</c> once for each part from 0, and comes back when all have ended. If some
	/// threw, it then throws one of those exceptions. Any thread may call it at any time, also from within a part.
	/// </summary>
	internal abstract void RunParts(Action<int, int> work, int parts);

	private protected static void RunAlone(Action<int, int> work, int parts)
	{
		Exception? error = null;
		for (var part = 0; part < parts; part++)
		{
			try
			{
				work(part, parts);
			}
			catch (Exception e)
			{
				error = e;
			}
		}
		if (error != null)
			ExceptionDispatchInfo.Throw(error);
	}
}

/// <summary>
/// Runs every system of the stage on the calling thread, in topological order.
/// No thread is ever created. Used for <see cref="ThreadingMode.Single"/>, for
/// <see cref="Stage.Startup"/> (always sequential for deterministic init), and
/// for hosts without OS threads (wasi guest).
/// </summary>
public sealed class SequentialSystemExecutor : SystemExecutor
{
	internal override void ExecuteStage(App.StageRuntime runtime, TinyEcs.World world)
	{
		foreach (var descriptor in runtime.Sorted!)
		{
			if (descriptor.ShouldRun(world))
				descriptor.RunProfiled(world);
		}
	}

	internal override int Threads => 1;

	internal override void RunParts(Action<int, int> work, int parts) => RunAlone(work, parts);
}

/// <summary>
/// Runs the stage's cached conflict-free batches; single-system batches run
/// inline on the calling thread, multi-system batches fan out across the
/// persistent <see cref="ParallelSystemExecutor"/> worker pool. The pool is
/// created lazily on the first multi-system batch, so apps whose schedule never
/// yields a parallel batch spawn no worker threads. The parts of <see cref="RunParts"/>
/// have a second pool, made lazily too: a system may ask for it while the first one is busy with systems.
/// </summary>
public sealed class ThreadedSystemExecutor : SystemExecutor, IDisposable
{
	private readonly int _workers;
	private readonly Action<int, int> _runSystem;
	internal ParallelSystemExecutor? _pool;
	internal ParallelSystemExecutor? _parts; // only who has set _partsBusy touches it
	private bool _partsBusy;

	// The batch in progress, for _runSystem.
	private readonly List<SystemDescriptor> _batch = [];
	private TinyEcs.World? _world;

	public ThreadedSystemExecutor() : this(ParallelSystemExecutor.DefaultWorkers)
	{
	}

	/// <param name="workers">Threads beside the caller, of each of the two pools.</param>
	internal ThreadedSystemExecutor(int workers)
	{
		_workers = workers;
		_runSystem = RunSystem;
	}

	internal override void ExecuteStage(App.StageRuntime runtime, TinyEcs.World world)
	{
		foreach (var batch in runtime.Batches!)
		{
			if (batch.Count == 1)
			{
				var descriptor = batch[0];
				if (descriptor.ShouldRun(world))
					descriptor.RunProfiled(world);
			}
			else
			{
				RunBatch(batch, world);
			}
		}
	}

	private void RunBatch(List<SystemDescriptor> batch, TinyEcs.World world)
	{
		var observers = world.GetObserverState();
		_world = world;
		try
		{
			// Here, not on the workers: a condition may read what a system of the batch writes.
			foreach (var descriptor in batch)
			{
				if (!descriptor.ShouldRun(world))
					continue;
				_batch.Add(descriptor);
				if (descriptor.System is ParameterizedSystem system)
					system.KeepsCommands = true;
			}
			observers.KeepsSpawned = true;
			// The batch is conflict-free: that is the invariant of BuildOneBatch.
			if (_batch.Count > 1)
				(_pool ??= new ParallelSystemExecutor(_workers, "tinyecs-worker")).Run(_runSystem, _batch.Count);
			else if (_batch.Count == 1)
				_batch[0].RunProfiled(world);
		}
		finally
		{
			try
			{
				world.TellSpawned();
				foreach (var descriptor in _batch)
					descriptor.ApplyKept(world);
			}
			finally
			{
				// This has a finalizer, which would keep the world of a dropped app for one more collection.
				_batch.Clear();
				_world = null;
			}
		}
	}

	private void RunSystem(int index, int count) => _batch[index].RunProfiled(_world!);

	internal override int Threads => _workers + 1;

	internal override void RunParts(Action<int, int> work, int parts)
	{
		// Taken: by another system, or by the call this one is made from. Waiting for that one would be a deadlock.
		if (parts < 2 || _workers == 0 || Interlocked.Exchange(ref _partsBusy, true))
		{
			RunAlone(work, parts);
			return;
		}
		try
		{
			(_parts ??= new ParallelSystemExecutor(_workers, "tinyecs-part")).Run(work, parts);
		}
		finally
		{
			// After the call, so that the finalizer cannot stop the workers in the middle of it.
			Volatile.Write(ref _partsBusy, false);
		}
	}

	public void Dispose()
	{
		_pool?.Dispose();
		_parts?.Dispose();
		GC.SuppressFinalize(this);
	}

	// An app is dropped, not disposed: the workers keep only their pool alive, so this runs when the
	// app is collected and ends them.
	~ThreadedSystemExecutor()
	{
		_pool?.Stop();
		_parts?.Stop();
	}
}
