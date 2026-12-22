namespace TinyEcs.Bevy;

/// <summary>
/// The change tick captured for the system currently running on THIS thread.
/// <para>
/// bevy_ecs hands each system run its own <c>Tick</c> through
/// <c>SystemMeta</c>. TinyEcs' <see cref="ISystemParam.Fetch"/> seam only
/// carries the <see cref="App"/>, and reading <c>World.CurrentTick</c> inside
/// <c>Fetch</c> would be wrong under parallel execution — a sibling system of
/// the same batch can bump the counter between two params of the same system,
/// leaving them with different windows. So the scheduler captures the tick ONCE
/// per run (<see cref="Advance"/>, called from
/// <see cref="SystemDescriptor.RunProfiled"/>) into this thread-static slot, and
/// every param of that run reads the same value from it.
/// </para>
/// <para>
/// Thread-static is sound because a system descriptor runs start-to-finish on
/// one thread: the batch drain hands a whole descriptor to a single worker.
/// </para>
/// </summary>
public static class SystemTicks
{
	[ThreadStatic]
	private static uint s_current;

	// A single-threaded wasm runtime has one thread: a plain static skips the thread-static lookup
	// every change-detected read paid there.
	private static uint s_single;

	private static bool SingleThread => OperatingSystem.IsWasi() || OperatingSystem.IsBrowser();

	/// <summary>
	/// The change tick of the system run in progress on this thread. Valid for
	/// the duration of a system body, an observer flush, or an OnEnter/OnExit
	/// handler.
	/// </summary>
	public static uint Current => SingleThread ? s_single : s_current;

	/// <summary>
	/// Bump the world's change tick and publish the new value as this thread's
	/// current system tick. Called once per system run and once per observer
	/// flush.
	/// </summary>
	public static uint Advance(TinyEcs.World world)
	{
		var tick = world.BumpTick();
		Publish(tick);
		return tick;
	}

	private static void Publish(uint tick)
	{
		if (SingleThread)
			s_single = tick;
		else
			s_current = tick;
	}

	// App runs (a frame or a schedule) in progress on this thread: more than one when a system of an
	// app runs another app.
	[ThreadStatic]
	private static int s_runs;

	/// <summary>Opens a run of an app on this thread and returns the tick to give <see cref="EndRun"/>.</summary>
	internal static uint BeginRun()
	{
		s_runs++;
		return Current;
	}

	/// <summary>
	/// Closes the run. Inside another one, puts back the tick of the system that asked for it, which
	/// belongs to another world. The outermost leaves its last tick, which triggers sent between two frames read.
	/// </summary>
	internal static void EndRun(uint outerTick)
	{
		if (--s_runs > 0)
			Publish(outerTick);
	}
}
