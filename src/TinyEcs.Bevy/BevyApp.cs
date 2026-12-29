using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using TinyEcs.Collections;

namespace TinyEcs.Bevy;

// ============================================================================
// Threading Mode
// ============================================================================

public enum ThreadingMode
{
	/// <summary>
	/// Automatically determine threading based on system count and dependencies
	/// </summary>
	Auto,

	/// <summary>
	/// Force single-threaded execution for all systems
	/// </summary>
	Single,

	/// <summary>
	/// Enable multi-threaded execution where possible
	/// </summary>
	Multi
}

// ============================================================================
// Core Interfaces
// ============================================================================

public interface IPlugin
{
	void Build(App app);
}

public interface ISystem
{
	void Run(TinyEcs.World world);
}

// ============================================================================
// Stage System
// ============================================================================

/// <summary>
/// Schedule stage marker.
/// </summary>
/// <remarks>
/// Stages use reference equality. Use the static instances (<see cref="Startup"/>, <see cref="Update"/>, etc.)
/// or cache a <see cref="Custom(string)"/> result in a static field — calling <c>Stage.Custom("foo")</c>
/// twice creates two distinct stages.
/// </remarks>
public class Stage
{
	public string Name { get; }
	internal List<SystemDescriptor> Systems { get; } = new();

	private Stage(string name)
	{
		Name = name;
	}

	// Default Bevy stages
	public static readonly Stage Startup = new("Startup");
	public static readonly Stage First = new("First");
	public static readonly Stage PreUpdate = new("PreUpdate");
	public static readonly Stage Update = new("Update");
	public static readonly Stage PostUpdate = new("PostUpdate");
	public static readonly Stage Last = new("Last");

	// Schedules, run just before Update as many times as Time.Fixed asks for (App.RunFixedSteps).
	/// <summary>The first stage of a fixed step.</summary>
	public static readonly Stage FixedFirst = new("FixedFirst");
	/// <summary>In a fixed step, before <see cref="FixedUpdate"/>.</summary>
	public static readonly Stage FixedPreUpdate = new("FixedPreUpdate");
	/// <summary>
	/// The logic of the game that needs steps of the same length, as physics. It runs none, one or several times per
	/// frame, 64 times a second of <see cref="Time.Virtual"/> unless <see cref="Time.Fixed"/> says otherwise, and in it
	/// <see cref="Time"/> is that of the step. Needs <see cref="TimePlugin"/>.
	/// </summary>
	public static readonly Stage FixedUpdate = new("FixedUpdate");
	/// <summary>In a fixed step, after <see cref="FixedUpdate"/>.</summary>
	public static readonly Stage FixedPostUpdate = new("FixedPostUpdate");
	/// <summary>The last stage of a fixed step.</summary>
	public static readonly Stage FixedLast = new("FixedLast");

	// Factory for custom stages
	public static Stage Custom(string name) => new(name);

	public override string ToString() => Name;
}

// Stage descriptor for ordering
public class StageDescriptor
{
	public Stage Stage { get; }
	public List<Stage> BeforeStages { get; } = new();

	public StageDescriptor(Stage stage)
	{
		Stage = stage;
	}
}

// ============================================================================
// World Extensions (Query helpers only — Bevy state lives on App)
// ============================================================================

public static class WorldExtensions
{
	// Ad-hoc, STATELESS query helpers. Unlike the Query<> system param they keep
	// no per-consumer last_run, so they cannot do per-system change detection.
	// The window is the PREVIOUS FRAME's tick span, (PreviousFrameTick,
	// FrameTick]: frame-granular, reported exactly once, one frame behind. A
	// write made earlier in the CURRENT frame is therefore NOT visible here —
	// that is the one thing the Query<> system param does and these can't, so
	// same-frame producer/consumer wiring must use a real system param.
	// (MarkChanged<T> is unaffected: it stamps the iterator's live tick.)
	private static (uint LastRun, uint ThisRun) AdHocWindow(TinyEcs.World world)
		=> (world.PreviousFrameTick, world.FrameTick);

	/// <summary>
	/// Create an ad-hoc query. See the note on <see cref="WorldExtensions"/>
	/// for the frame-granular change-detection window these helpers use.
	/// </summary>
	public static BevyQueryIter<TQueryData, Empty> Query<TQueryData>(this TinyEcs.World world)
		where TQueryData : struct, IData<TQueryData>, allows ref struct
	{
		var (lastRun, thisRun) = AdHocWindow(world);

		var builder = world.QueryBuilder();
		TQueryData.Build(builder);
		var query = builder.Build();

		return new BevyQueryIter<TQueryData, Empty>(lastRun, thisRun, query.Iter());
	}

	/// <summary>
	/// Create an ad-hoc filtered query. See the note on
	/// <see cref="WorldExtensions"/> for the frame-granular change-detection
	/// window these helpers use.
	/// </summary>
	public static BevyQueryIter<TQueryData, TQueryFilter> Query<TQueryData, TQueryFilter>(this TinyEcs.World world)
		where TQueryData : struct, IData<TQueryData>, allows ref struct
		where TQueryFilter : struct, IFilter<TQueryFilter>, allows ref struct
	{
		var (lastRun, thisRun) = AdHocWindow(world);

		var builder = world.QueryBuilder();
		TQueryData.Build(builder);
		TQueryFilter.Build(builder);
		var query = builder.Build();

		return new BevyQueryIter<TQueryData, TQueryFilter>(lastRun, thisRun, query.Iter());
	}
}

internal interface IStateChangeDetector
{
	/// <summary>Finds what changed since the last frame, for the two others.</summary>
	void Detect();
	void Exit();
	void Enter();
	/// <summary>Records what was entered as what the next frame compares with. What was set since is a change of that frame.</summary>
	void Settle();
}

internal class AppState
{
	// SyncRoot is retained for multi-step atomic operations only:
	// - SetState (write Previous + write Current as a pair)
	// - QueueState (read current state then conditionally write pending)
	// - ProcessStateTransitions (snapshot pending+detectors then clear)
	// - StateChangeDetector.Detect (atomic processed-set Contains/Add)
	//
	// Single-key dictionary reads/writes on the ConcurrentDictionary fields below
	// no longer need this lock — those collections are independently thread-safe.
	public object SyncRoot { get; } = new object();
	public ConcurrentDictionary<Type, object> Resources { get; } = new();
	public ConcurrentDictionary<Type, IEventChannel> EventChannels { get; } = new();
	public ConcurrentDictionary<Type, object> States { get; } = new();
	public ConcurrentDictionary<Type, object> PreviousStates { get; } = new();
	public HashSet<Type> StatesProcessedThisFrame { get; } = new();
	// Set since the last frame's end, where Previous catches up with Current.
	public HashSet<Type> StatesSet { get; } = new();
	public List<IStateChangeDetector> StateChangeDetectors { get; } = new();
	public Dictionary<Type, IQueuedStateTransition> PendingStateChanges { get; } = new();
}

internal sealed class ResourceBox<T> where T : notnull
{
	public T Value;

	public ResourceBox(T value)
	{
		Value = value;
	}
}

public sealed class State<TState> where TState : struct, Enum
{
	// State/NextState always route through the owning App; the World-side path
	// has been removed now that the Bevy layer owns its own per-app state.
	private readonly App _app;

	internal State(App app)
	{
		_app = app;
	}

	/// <summary>Its value. It throws when <see cref="Exists"/> is false.</summary>
	public TState Current => _app.GetState<TState>();

	/// <summary>False only for a computed state or a sub-state while it is not there.</summary>
	public bool Exists => _app.HasState<TState>();

	/// <summary>
	/// What it was before the last change, or its value when there was none. It throws when <see cref="Exists"/> is false,
	/// but for the frame in which a computed state or a sub-state ends.
	/// </summary>
	public TState Previous => _app.GetPreviousState<TState>() ?? _app.GetState<TState>();
	public bool IsChanged => _app.StateChanged<TState>();
	public bool IsQueued => _app.HasQueuedState<TState>();
}

public sealed class NextState<TState> where TState : struct, Enum
{
	private readonly App _app;

	internal NextState(App app)
	{
		_app = app;
	}

	public void Set(TState nextState) => _app.QueueState(nextState);

	public bool IsQueued => _app.HasQueuedState<TState>();
	public void Clear() => _app.ClearQueuedState<TState>();
}

internal interface IQueuedStateTransition
{
	void Apply(App app);
}

internal readonly struct QueuedStateTransition<TState> : IQueuedStateTransition where TState : struct, Enum
{
	public readonly TState Next;

	public QueuedStateTransition(TState next)
	{
		Next = next;
	}

	public void Apply(App app) => app.StoreState(Next);
}

internal interface IEventChannel
{
	/// <summary>How a system parameter names the channel in <see cref="ISystemParam.GetAccess"/>.</summary>
	Type Access { get; }
	/// <summary>A system of a fixed stage reads it, which does not run in every frame.</summary>
	bool ReadInSteps { get; set; }
	void Publish();
	void Flush(bool stepped);
}

internal sealed class EventChannel<T> : IEventChannel
{
	private readonly object _lock = new();
	private readonly List<Action<T>> _observers = new();
	// An event lasts two flushes (bevy_ecs's double buffer), so a system that runs before its writer
	// still reads it in the next frame. Only the first _published are readable. The first _old have seen a
	// flush, the first _observed went to the observers.
	private readonly List<T> _events = new();
	private ulong _dropped;
	private int _published;
	private int _old;
	private int _observed;

	public Type Access => typeof(EventChannel<T>);
	public bool ReadInSteps { get; set; }

	internal void Enqueue(T evt)
	{
		lock (_lock)
		{
			_events.Add(evt);
		}
	}

	internal void RegisterObserver(Action<T> observer)
	{
		lock (_lock)
		{
			_observers.Add(observer);
		}
	}

	/// <param name="next">The number, from the channel's first event ever, of the reader's next one.</param>
	internal void CopyEvents(ref ulong next, List<T> target)
	{
		lock (_lock)
		{
			var from = next > _dropped ? (int)(next - _dropped) : 0;
			target.AddRange(CollectionsMarshal.AsSpan(_events)[from.._published]);
			next = _dropped + (ulong)_published;
		}
	}

	/// <summary>
	/// Makes readable what was sent so far. Between two stages, where the commands apply too: an event
	/// never comes before the entity it is about.
	/// </summary>
	public void Publish()
	{
		lock (_lock)
		{
			_published = _events.Count;
		}
	}

	/// <summary>
	/// The end of a frame. One without a fixed step drops nothing that a fixed system reads (bevy_ecs waits in the same
	/// way), or with four frames per step it would miss half of it.
	/// </summary>
	public void Flush(bool stepped)
	{
		// Rented only once something is added: the runtime empties the pool when memory is scarce, and then a frame without events would allocate.
		using var toNotify = default(PooledList<T>);
		using var observersSnapshot = default(PooledList<Action<T>>);
		bool haveWork = false;

		lock (_lock)
		{
			// Snapshot un-notified events for observers (each event delivered exactly once).
			if (_observers.Count > 0 && _observed < _events.Count)
			{
				for (var i = _observed; i < _events.Count; i++)
				{
					toNotify.Add(_events[i]);
				}
				foreach (var obs in _observers)
				{
					observersSnapshot.Add(obs);
				}
				haveWork = true;
			}

			if (stepped || !ReadInSteps)
			{
				_events.RemoveRange(0, _old);
				_dropped += (ulong)_old;
				_old = _events.Count;
			}
			_observed = _published = _events.Count;
		}

		if (!haveWork)
		{
			return;
		}

		foreach (var evt in toNotify.AsSpan)
		{
			foreach (var observer in observersSnapshot.AsSpan)
			{
				observer(evt);
			}
		}
	}
}

// ============================================================================
// System Descriptor
// ============================================================================

public class SystemDescriptor
{
	public ISystem System { get; }
	public List<Func<TinyEcs.World, bool>> RunConditions { get; } = new();
	public HashSet<SystemDescriptor> BeforeSystems { get; } = new();
	public HashSet<SystemDescriptor> AfterSystems { get; } = new();
	public string? Label { get; set; }
	public Stage? Stage { get; set; }

	/// <summary>The sets the system is in (<see cref="ISystemConfigurator.InSet"/>).</summary>
	public HashSet<SystemSet> Sets { get; } = new();
	// Ordering against sets: the sets this system runs after / before.
	internal readonly HashSet<SystemSet> AfterSets = new();
	internal readonly HashSet<SystemSet> BeforeSets = new();
	// The sets with run conditions the system must pass, outermost first. Resolved with the
	// execution order (App.ResolveSets).
	internal SetDescriptor[] ConditionedSets = [];

	/// <summary>
	/// Override threading mode for this specific system. Null means use App default.
	/// </summary>
	public ThreadingMode? ThreadingMode { get; set; }

	public SystemDescriptor(ISystem system)
	{
		System = system;
	}

	public bool ShouldRun(TinyEcs.World world)
	{
		var sets = ConditionedSets;
		if (sets.Length > 0)
		{
			var stageRun = App!.StageRun;
			for (var i = 0; i < sets.Length; i++)
			{
				if (!sets[i].Evaluate(world, stageRun))
					return false;
			}
		}

		// Plain loop, NOT RunConditions.All(c => c(world)): that lambda captures
		// `world` (a per-call closure) and the delegate handed to LINQ .All is a
		// Func<Func<World,bool>,bool> — both allocated for EVERY system EVERY
		// frame (~49 MB/s in profiling). This path is the hottest in the engine.
		var conditions = RunConditions;
		if (conditions.Count == 0)
			return true;

		// A run condition IS a system in bevy_ecs, with its own change tick. We
		// are called BEFORE RunProfiled publishes the system's tick, so without
		// this the condition's Query params would Fetch against whatever
		// thread-static SystemTicks.Current the last system on this worker left
		// — possibly OLDER than the condition's own stored _lastRun. Skipped for
		// condition-less systems so their RunProfiled tick stays the only bump.
		SystemTicks.Advance(world);

		try
		{
			for (var i = 0; i < conditions.Count; i++)
			{
				if (!conditions[i](world))
					return false;
			}
			return true;
		}
		catch (Exception e)
		{
			if (!world.HandleError(ProfName, e))
				throw;
			return false;
		}
	}

	/// <summary>
	/// What it and its own conditions touch; null when that is unknown, and may be anything. Of a condition without
	/// system parameters nothing is known, and it is left out: it still never runs beside a system.
	/// </summary>
	internal SystemParamAccess? GetAccess()
	{
		if (System is not ParameterizedSystem system)
			return null;
		return RunConditions.Count == 0 ? system.GetAccess() : RunCondition.With(system.GetAccess(), RunConditions);
	}

	/// <summary>Whether it runs alone. One that gets the whole world does, unless it was told otherwise.</summary>
	internal bool RunsAlone => ThreadingMode == Bevy.ThreadingMode.Single || ThreadingMode == null && System is not ParameterizedSystem;

	/// <summary>Applies the commands of a run beside others.</summary>
	internal void ApplyKept(TinyEcs.World world)
	{
		try
		{
			(System as ParameterizedSystem)?.ApplyKept(world);
		}
		catch (Exception e)
		{
			if (!world.HandleError(ProfName, e))
				throw;
		}
	}

	// --- profiling (opt-in via SystemProfiler.Enabled) ---
	// A descriptor never runs on two threads at once (it lives in exactly one
	// parallel batch), so these counters need no locking. In a fixed stage it can
	// run several times per frame, which add up.
	public long ProfTicks;
	public long ProfCalls;
	public long ProfMaxTicks;
	// Ticks spent in THIS frame (valid when ProfFrameId == App.ProfFrameId) — feeds the spike dump.
	public long ProfFrameTicks;
	public long ProfFrameId;

	// Owning App, stamped at registration — lets RunProfiled fetch the SystemProfiler resource.
	internal App? App;

	/// <summary>Readable label for the profile table: explicit Label, else the stamped system name, else the impl type.</summary>
	public string ProfName => Label ?? (System as ParameterizedSystem)?.Name ?? System.GetType().Name;

	/// <summary>Runs the system, timing it when the SystemProfiler resource is Enabled. Resource fetch + bool check when off.</summary>
	public void RunProfiled(TinyEcs.World world)
	{
		// One change tick per system RUN (bevy_ecs), captured atomically and
		// published to this thread so every param of this run shares it. Must
		// happen before the params Fetch, hence before System.Run.
		SystemTicks.Advance(world);

		var profiler = App?.Profiler;
		if (profiler is not { Enabled: true })
		{
			RunHandled(world);
			return;
		}

		var start = global::System.Diagnostics.Stopwatch.GetTimestamp();
		RunHandled(world);
		var dt = global::System.Diagnostics.Stopwatch.GetTimestamp() - start;
		ProfTicks += dt;
		ProfCalls++;
		if (dt > ProfMaxTicks)
			ProfMaxTicks = dt;
		var fid = App!.ProfFrameId;
		if (ProfFrameId != fid) { ProfFrameId = fid; ProfFrameTicks = 0; }
		ProfFrameTicks += dt;
	}

	private void RunHandled(TinyEcs.World world)
	{
		try
		{
			System.Run(world);
		}
		catch (Exception e)
		{
			if (!world.HandleError(ProfName, e))
				throw;
		}
	}
}

// ============================================================================
// System Implementation Helpers
// ============================================================================

/// <summary>A run condition with system parameters, which says what it reads.</summary>
internal sealed class RunCondition(Func<bool> holds, params ISystemParam[] parameters)
{
	public bool Holds(TinyEcs.World _) => holds();

	/// <summary><paramref name="access"/> with what those of the conditions read that are of this kind.</summary>
	public static SystemParamAccess With(SystemParamAccess access, List<Func<TinyEcs.World, bool>> conditions)
	{
		var all = new SystemParamAccess();
		all.Add(access);
		foreach (var condition in conditions)
		{
			foreach (var param in (condition.Target as RunCondition)?.Parameters ?? [])
				all.Add(param.GetAccess());
		}
		return all;
	}

	private ISystemParam[] Parameters => parameters;
}

public class FunctionalSystem : ISystem
{
	private readonly Action<TinyEcs.World> _systemFn;

	public FunctionalSystem(Action<TinyEcs.World> systemFn)
	{
		_systemFn = systemFn;
	}

	public void Run(TinyEcs.World world) => _systemFn(world);
}

// ============================================================================
// Fluent Configuration Interfaces
// ============================================================================

// Step 1: Must choose stage or state transition before configuring further.
public interface ISystemStageSelector
{
	ISystemConfigurator InStage(Stage stage);
	ISystemConfigurator OnEnter<TState>(TState state) where TState : struct, Enum;
	ISystemConfigurator OnExit<TState>(TState state) where TState : struct, Enum;
}

// Step 2: Configure the system. All configuration methods return the same
// interface, so they can be called in any order and any number of times.
//
// Semantics:
//   - Label("a").Label("b"): "last label wins" - only "b" resolves; "a" is removed.
//   - After/Before/Chain are additive - multiple calls add multiple dependencies.
//   - RunIf calls are additive - all conditions must pass for the system to run.
public interface ISystemConfigurator
{
	ISystemConfigurator RunIf(Func<TinyEcs.World, bool> condition);
	ISystemConfigurator RunIfResourceExists<T>() where T : notnull;
	ISystemConfigurator RunIfResourceEquals<T>(T value) where T : notnull, IEquatable<T>;
	ISystemConfigurator RunIfState<TState>(TState state) where TState : struct, Enum;
	ISystemConfigurator SingleThreaded();
	ISystemConfigurator WithThreadingMode(ThreadingMode mode);
	ISystemConfigurator After(string label);
	ISystemConfigurator Before(string label);
	ISystemConfigurator Label(string label);
	/// <summary>Puts the system in <paramref name="set"/> (additive: a system can be in several).</summary>
	ISystemConfigurator InSet(SystemSet set);
	/// <summary>Runs after every system of <paramref name="set"/> in the same stage.</summary>
	ISystemConfigurator After(SystemSet set);
	/// <summary>Runs before every system of <paramref name="set"/> in the same stage.</summary>
	ISystemConfigurator Before(SystemSet set);
	ISystemConfigurator Chain();
	App Build();
}

// ============================================================================
// App Builder (uses TinyEcs.World under the hood)
// ============================================================================

public partial class App
{
	/// <summary>
	/// Per-stage runtime state: raw system list, topologically sorted view,
	/// and the cached parallel-batch plan. Consolidates what used to be three
	/// parallel dictionaries (raw systems, sorted, cached batches) all keyed
	/// on <see cref="Stage"/>.
	/// </summary>
	internal sealed class StageRuntime
	{
		public readonly List<SystemDescriptor> Systems = new();
		public List<SystemDescriptor>? Sorted;
		public List<List<SystemDescriptor>>? Batches;
	}

	internal readonly TinyEcs.World _world;
	private readonly AppState _appState = new();
	internal readonly SystemExecutor _executor;
	// Stage.Startup always runs sequentially regardless of the chosen executor,
	// for deterministic initialization. Stateless, so one shared instance.
	private static readonly SequentialSystemExecutor StartupExecutor = new();
	internal readonly Dictionary<Stage, StageRuntime> _stageRuntimes = new();
	private readonly List<StageDescriptor> _stageDescriptors = new();
	private readonly Dictionary<Stage, StageDescriptor> _stageDescriptorByStage = new();
	private readonly Dictionary<string, SystemDescriptor> _labeledSystems = new();
	private SystemDescriptor? _previousSystem = null;
	private readonly HashSet<Type> _installedPlugins = new();

	// State transition systems - use object as key to store boxed enum values (no toString() allocation)
	internal readonly Dictionary<(Type StateType, object StateValue), List<SystemDescriptor>> _onEnterSystems = new();
	internal readonly Dictionary<(Type StateType, object StateValue), List<SystemDescriptor>> _onExitSystems = new();
	private readonly HashSet<Type> _registeredStateTypes = new();
	// A state no OnEnter / OnExit system names has transitions too (DespawnOnExit). Registered at the
	// first build, after those that are named, whose order does not depend on AddState.
	private readonly List<Action> _stateDetectors = new();

	// Startup tracking
	private bool _startupHasRun = false;

	// Cached sorted results - computed once after app is built
	private List<StageDescriptor>? _sortedStages = null;
	private bool _executionOrderDirty = false;

	public App(TinyEcs.World world, ThreadingMode threadingMode = ThreadingMode.Auto)
		: this(world, CreateExecutor(threadingMode))
	{
	}

	/// <summary>
	/// Create an App with an explicit system executor. Pass a
	/// <see cref="SequentialSystemExecutor"/> on hosts without OS threads (wasi
	/// guest) — the threaded scheduler is then unreachable and trims out of the
	/// binary entirely.
	/// </summary>
	public App(TinyEcs.World world, SystemExecutor executor)
	{
		_world = world;
		_executor = executor;

		// Initialize Startup stage (runs once)
		AddStage(Stage.Startup);

		// Initialize default stages in order
		AddStage(Stage.First);
		AddStage(Stage.PreUpdate).After(Stage.First);
		AddStage(Stage.Update).After(Stage.PreUpdate);
		AddStage(Stage.PostUpdate).After(Stage.Update);
		AddStage(Stage.Last).After(Stage.PostUpdate);
		foreach (var stage in s_fixedStages)
			AddSchedule(stage);

		// Core profiling resource (opt-in via TINYECS_PROFILE / the Enabled field).
		// Always registered so Res/ResMut<SystemProfiler> resolves in any consumer.
		AddResource(new SystemProfiler());
	}

	/// <summary>
	/// Create a new App with a new World and optional threading mode
	/// </summary>
	public App(ThreadingMode threadingMode = ThreadingMode.Auto) : this(new World(), threadingMode)
	{
	}

	private static SystemExecutor CreateExecutor(ThreadingMode mode) => mode switch
	{
		ThreadingMode.Single => new SequentialSystemExecutor(),
		ThreadingMode.Multi => new ThreadedSystemExecutor(),
		// Auto: parallel only pays off with more than one core.
		_ => Environment.ProcessorCount > 1
			? new ThreadedSystemExecutor()
			: new SequentialSystemExecutor(),
	};

	/// <summary>With less than that many things a system does its work alone.</summary>
	// To cull boxes and write their instances, two calls of RunParts with 4 workers, took on 28 threads, alone / in
	// parts, in microseconds: 500 things 14 / 15, 1000 29 / 19, 2000 57 / 28, 5000 144 / 47, 100,000 2905 / 601. An
	// empty call takes 8, and 14 go by until all are awake. Below 2000 there are 30 to win at most, for four cores woken.
	internal int FewThings = 2000;

	/// <summary>In how many parts to go through so many things: 1 for less than <see cref="FewThings"/>, or without threads.</summary>
	// Two for each thread: with 100,000 even things 1, 2 and 4 took the same (611, 601, 594 microseconds), but
	// with only the first half of them in view 593, 373 and 370. For the workers, 1 / 2 / 3 / 4 / 7 of them took
	// 1458 / 1028 / 736 / 601 / 554, and 7 are slower than 4 up to 5000 things: they keep the number of the systems.
	internal int PartsFor(int things) => things < FewThings || _executor.Threads == 1 ? 1 : _executor.Threads * 2;

	/// <summary>
	/// Runs <c>work(part, parts)</c> once for each part from 0, on several threads where the app has them, and comes back
	/// when all have ended. If some threw, it then throws one of those exceptions. Systems may call it at the same time,
	/// and a part may as well: who finds the threads taken runs its parts alone. A part only reads the world and writes
	/// to components in place: no <see cref="Commands"/>, no <see cref="Query{TQueryData}"/>, no filter that asks for ticks.
	/// </summary>
	internal void RunParts(Action<int, int> work, int parts) => _executor.RunParts(work, parts);

	// Call this after all systems and stages are added (before first Run())
	private void BuildExecutionOrder()
	{
		if (_sortedStages != null && !_executionOrderDirty)
			return; // Already built and not dirty

		// Clear caches if rebuilding
		if (_executionOrderDirty)
		{
			foreach (var runtime in _stageRuntimes.Values)
			{
				runtime.Sorted = null;
				runtime.Batches = null;
			}
			_executionOrderDirty = false;
		}

		if (_shuffleSeed is { } seed)
			ShuffleSystems(seed);

		foreach (var register in _stateDetectors)
			register();
		_stateDetectors.Clear();

		// Set membership becomes conditions and system edges before the systems sort.
		ResolveSets();

		// Sort stages once
		_sortedStages = TopologicalSortStages();

		// Sort systems for each stage once and build parallel batches
		foreach (var (_, runtime) in _stageRuntimes)
		{
			if (runtime.Systems.Count > 0)
			{
				var sortedSystems = TopologicalSortSystems(runtime.Systems);
				runtime.Sorted = sortedSystems;
				runtime.Batches = BuildParallelBatches(sortedSystems);
			}
		}

		FindEventsReadInSteps();
	}

	private int? _shuffleSeed = int.TryParse(Environment.GetEnvironmentVariable("TINYECS_SHUFFLE"), out var seed) ? seed : null;

	/// <summary>
	/// Runs the systems that no ordering constrains in a random order, the same for the same seed
	/// (bevy_ecs's <c>shuffle_seed</c>). Null, the default, runs them in declaration order. For tests:
	/// what breaks under some seed relied on the declaration order and needs a
	/// <see cref="ISystemConfigurator.After(SystemSet)"/>, a <c>Before</c> or a <c>Chain</c>.
	/// Set it before the first <see cref="Update"/>: a build already shuffled is not put back.
	/// Starts as the <c>TINYECS_SHUFFLE</c> environment variable, so a whole suite can run shuffled.
	/// </summary>
	public int? ShuffleSeed
	{
		get => _shuffleSeed;
		set
		{
			_shuffleSeed = value;
			MarkExecutionOrderDirty();
		}
	}

	// Both sorts keep the order of their input wherever no edge decides, so shuffling it is enough.
	private void ShuffleSystems(int seed)
	{
		var random = new Random(seed);
		foreach (var runtime in _stageRuntimes.Values)
			random.Shuffle(CollectionsMarshal.AsSpan(runtime.Systems));
		foreach (var systems in _onEnterSystems.Values)
			random.Shuffle(CollectionsMarshal.AsSpan(systems));
		foreach (var systems in _onExitSystems.Values)
			random.Shuffle(CollectionsMarshal.AsSpan(systems));
	}

	public App AddResource<T>(T resource) where T : notnull
	{
		// ConcurrentDictionary indexer is thread-safe.
		_appState.Resources[typeof(T)] = new ResourceBox<T>(resource);
		Interlocked.Increment(ref _resourceEpoch);
		(resource as IAddedResource)?.Added(this);
		return this;
	}

	private int _resourceEpoch;

	/// <summary>Bumped whenever a resource is added, replaced or removed: a cached <see cref="ResourceBox{T}"/> is good while it holds.</summary>
	internal int ResourceEpoch => Volatile.Read(ref _resourceEpoch);

	private SystemProfiler? _profiler;
	private int _profilerEpoch = -1;

	/// <summary>The SystemProfiler resource, looked up again only after a resource is added or removed (every system run asks).</summary>
	internal SystemProfiler? Profiler
	{
		get
		{
			var epoch = ResourceEpoch;
			if (_profilerEpoch != epoch)
			{
				_profiler = _appState.Resources.TryGetValue(typeof(SystemProfiler), out var boxed) ? ((ResourceBox<SystemProfiler>)boxed).Value : null;
				_profilerEpoch = epoch;
			}
			return _profiler;
		}
	}

	// ------------------------------------------------------------------
	// App-side Bevy state API
	//
	// These methods read/write the App's own AppState instance directly.
	// The World no longer carries any Bevy state slot — all resources,
	// events, and state machines live on the App.
	// ------------------------------------------------------------------

	/// <summary>
	/// Retrieve a previously-added resource of type <typeparamref name="T"/>.
	/// </summary>
	public T GetResource<T>() where T : notnull
	{
		// ConcurrentDictionary.TryGetValue is lock-free.
		if (!_appState.Resources.TryGetValue(typeof(T), out var boxed))
			throw NoResource<T>();

		return ((ResourceBox<T>)boxed).Value;
	}

	private static InvalidOperationException NoResource<T>()
		=> new($"Resource {SystemAmbiguity.Name(typeof(T))} not found. Did you forget to call AddResource, or to add the plugin that does?");

	/// <summary>
	/// Returns true if a resource of type <typeparamref name="T"/> has been registered.
	/// </summary>
	public bool HasResource<T>() where T : notnull
	{
		// ConcurrentDictionary.ContainsKey is lock-free.
		return _appState.Resources.ContainsKey(typeof(T));
	}

	/// <summary>
	/// Get a mutable reference to a resource of type <typeparamref name="T"/>.
	/// </summary>
	public ref T GetResourceRef<T>() where T : notnull
	{
		// ConcurrentDictionary.TryGetValue is lock-free.
		if (!_appState.Resources.TryGetValue(typeof(T), out var boxed))
			throw NoResource<T>();

		return ref ((ResourceBox<T>)boxed).Value;
	}

	/// <summary>
	/// Internal accessor used by App-aware system parameters to obtain the
	/// resource box directly from <see cref="_appState"/> without going through
	/// the world-extension shim.
	/// </summary>
	internal ResourceBox<T> GetResourceBoxInternal<T>() where T : notnull
	{
		// ConcurrentDictionary.TryGetValue is lock-free.
		if (!_appState.Resources.TryGetValue(typeof(T), out var boxed))
			throw NoResource<T>();

		return (ResourceBox<T>)boxed;
	}

	/// <summary>
	/// Remove a previously-added resource of type <typeparamref name="T"/>.
	/// </summary>
	public void RemoveResource<T>() where T : notnull
	{
		RemoveResourceCore(typeof(T));
	}

	/// <summary>
	/// Remove a resource by runtime type. Used by the deferred RemoveResource command
	/// where the type is only known as <see cref="Type"/>.
	/// </summary>
	internal void RemoveResourceByType(Type resourceType)
	{
		RemoveResourceCore(resourceType);
	}

	private bool RemoveResourceCore(Type type)
	{
		// ConcurrentDictionary.TryRemove is lock-free.
		var removed = _appState.Resources.TryRemove(type, out _);
		Interlocked.Increment(ref _resourceEpoch);
		return removed;
	}

	/// <summary>
	/// Enqueue an event of type <typeparamref name="T"/> onto its channel.
	/// </summary>
	public void SendEvent<T>(T evt) where T : notnull
	{
		GetOrCreateEventChannel<T>().Enqueue(evt);
	}

	/// <summary>
	/// Register a global observer that fires for every event of type <typeparamref name="T"/>.
	/// </summary>
	public void RegisterGlobalObserver<T>(Action<T> observer) where T : notnull
	{
		GetOrCreateEventChannel<T>().RegisterObserver(evt =>
		{
			try
			{
				observer(evt);
			}
			catch (Exception e)
			{
				if (!_world.HandleError("observer of " + typeof(T), e))
					throw;
			}
		});
	}

	/// <summary>
	/// Hands every exception of a system, a run condition or an observer to <paramref name="handler"/>,
	/// with the name of what threw, and goes on with the frame (bevy_ecs's fallback error handler).
	/// Without a handler, the default, the exception reaches the caller of <see cref="Update"/> and the
	/// rest of the frame does not run.
	/// <para>
	/// What threw stops where it threw: the commands of that run are dropped, its in-place writes and
	/// the (empty) entities it spawned stay, and a condition that throws counts as false. A system that
	/// throws every frame calls the handler every frame. Under a threaded executor the calls can come from several threads at once.
	/// </para>
	/// </summary>
	public App SetErrorHandler(Action<string, Exception>? handler)
	{
		_world.GetObserverState().ErrorHandler = handler;
		return this;
	}

	/// <summary>
	/// Reports an error that must not end the frame, as an exception of a system is: to the handler of
	/// <see cref="SetErrorHandler"/>, or to standard error when there is none.
	/// </summary>
	/// <param name="source">The name of what failed.</param>
	/// <param name="error">What went wrong.</param>
	public void ReportError(string source, Exception error)
	{
		if (!_world.HandleError(source, error))
			Console.Error.WriteLine($"{source}: {error}");
	}

	/// <summary>
	/// Lazily fetch (or create) the event channel for <typeparamref name="T"/>.
	/// Used by both App-level event send/observer registration and by App-aware
	/// system parameters (EventReader/EventWriter).
	/// </summary>
	internal EventChannel<T> GetOrCreateEventChannel<T>() where T : notnull
	{
		// ConcurrentDictionary.GetOrAdd is lock-free. Under heavy contention the factory
		// may run more than once (one unused instance becomes garbage), but the returned
		// reference is always the single canonical channel in the dictionary.
		if (_appState.EventChannels.TryGetValue(typeof(T), out var channelObj))
			return (EventChannel<T>)channelObj;
		channelObj = _appState.EventChannels.GetOrAdd(typeof(T),
			static (_, app) => new EventChannel<T> { ReadInSteps = app._readInSteps.Contains(typeof(EventChannel<T>)) }, this);
		(default(T) as IChannelOwner)?.Created(this, channelObj);
		return (EventChannel<T>)channelObj;
	}

	/// <summary>The event channel for <typeparamref name="T"/>; null when nobody has asked for it.</summary>
	internal EventChannel<T>? FindEventChannel<T>() where T : notnull => _appState.EventChannels.TryGetValue(typeof(T), out var channel) ? (EventChannel<T>)channel : null;

	/// <summary>
	/// Immediately set the current state of <typeparamref name="TState"/>.
	/// </summary>
	public void SetState<TState>(TState state) where TState : struct, Enum
	{
		lock (_appState.SyncRoot)
		{
			if (DerivedStateOf<TState>() is { } derived)
				derived.Set(state);
			else
				StoreState(state);
			UpdateDerivedStates();
		}
	}

	internal void StoreState<TState>(TState state) where TState : struct, Enum
	{
		var type = typeof(TState);
		// Lock kept: the (Previous, Current) pair must be updated atomically so
		// readers never observe a new Current with a stale Previous. The lock
		// also guards the PendingStateChanges Dictionary and the
		// StatesProcessedThisFrame HashSet (both non-concurrent collections).
		lock (_appState.SyncRoot)
		{
			// PreviousStates keeps the one that was entered last, whatever is set until the transitions run.
			_appState.States[type] = state;
			_appState.StatesSet.Add(type);
			_appState.PendingStateChanges.Remove(type);
			_appState.StatesProcessedThisFrame.Remove(type);
		}
	}

	/// <summary>
	/// Get the current value of state <typeparamref name="TState"/>.
	/// </summary>
	public TState GetState<TState>() where TState : struct, Enum
	{
		// ConcurrentDictionary.TryGetValue is lock-free.
		if (_appState.States.TryGetValue(typeof(TState), out var state))
		{
			return (TState)state;
		}
		throw new InvalidOperationException($"State {typeof(TState).Name} not found. Did you call AddState<T>()?");
	}

	/// <summary>
	/// Returns true if a state of type <typeparamref name="TState"/> has been registered.
	/// </summary>
	public bool HasState<TState>() where TState : struct, Enum
	{
		// ConcurrentDictionary.ContainsKey is lock-free.
		return _appState.States.ContainsKey(typeof(TState));
	}

	/// <summary>
	/// Queue a state transition that will be applied after the current frame.
	/// </summary>
	public void QueueState<TState>(TState next) where TState : struct, Enum
	{
		var type = typeof(TState);
		DerivedStateOf<TState>()?.ThrowIfComputed();
		// Lock kept: this is a multi-step operation that reads the current state and
		// conditionally writes to PendingStateChanges. It also guards the non-concurrent
		// PendingStateChanges Dictionary and StatesProcessedThisFrame HashSet.
		lock (_appState.SyncRoot)
		{
			if (_appState.States.TryGetValue(type, out var current) &&
				EqualityComparer<TState>.Default.Equals((TState)current, next))
			{
				_appState.PendingStateChanges.Remove(type);
				return;
			}

			_appState.PendingStateChanges[type] = new QueuedStateTransition<TState>(next);
			_appState.StatesProcessedThisFrame.Remove(type);
		}
	}

	/// <summary>
	/// Returns true if there is a pending state transition for <typeparamref name="TState"/>.
	/// </summary>
	internal bool HasQueuedState<TState>() where TState : struct, Enum
	{
		// Lock kept: PendingStateChanges is a non-concurrent Dictionary.
		lock (_appState.SyncRoot)
		{
			return _appState.PendingStateChanges.ContainsKey(typeof(TState));
		}
	}

	/// <summary>
	/// Clear any pending state transition for <typeparamref name="TState"/>.
	/// </summary>
	internal void ClearQueuedState<TState>() where TState : struct, Enum
	{
		// Lock kept: PendingStateChanges is a non-concurrent Dictionary.
		lock (_appState.SyncRoot)
		{
			_appState.PendingStateChanges.Remove(typeof(TState));
		}
	}

	/// <summary>
	/// Get the previously-recorded value of <typeparamref name="TState"/>, or null if none.
	/// </summary>
	internal TState? GetPreviousState<TState>() where TState : struct, Enum
	{
		// ConcurrentDictionary.TryGetValue is lock-free.
		if (_appState.PreviousStates.TryGetValue(typeof(TState), out var state))
		{
			return (TState)state;
		}
		return null;
	}

	/// <summary>
	/// Returns true if the current <typeparamref name="TState"/> differs from the previously recorded one.
	/// </summary>
	internal bool StateChanged<TState>() where TState : struct, Enum
	{
		// ConcurrentDictionary reads are lock-free. There's a small window where
		// Current and Previous could be observed mid-update relative to SetState,
		// but SetState's lock ensures readers in that path see a coherent pair —
		// here we only need the most recent committed values.
		var type = typeof(TState);
		if (!_appState.States.TryGetValue(type, out var current))
			return _appState.PreviousStates.ContainsKey(type);

		if (!_appState.PreviousStates.TryGetValue(type, out var previous))
			return true;

		return !current.Equals(previous);
	}

	/// <summary>
	/// Flush all event channels for this frame. Called by <see cref="RunFrame"/>.
	/// </summary>
	internal void ProcessEvents()
	{
		foreach (var channel in EventChannels())
			channel.Flush(_stepped);
	}

	// Channels are only ever added (at plugin-build time / first EventReader fetch),
	// never removed — so a count change is the only way the set can differ. Reading
	// .Values every frame allocated an array + ReadOnlyCollection + enumerator, which
	// measured as ~40% of the client's whole steady-state allocation.
	private IEventChannel[] EventChannels()
	{
		var registered = _appState.EventChannels;
		if (_eventChannelsCache.Length != registered.Count)
		{
			var snapshot = new IEventChannel[registered.Count];
			var i = 0;
			foreach (var pair in registered)
			{
				if (i == snapshot.Length) break;   // raced with another registration; next frame catches it
				snapshot[i++] = pair.Value;
			}
			_eventChannelsCache = snapshot;
		}
		return _eventChannelsCache;
	}

	private IEventChannel[] _eventChannelsCache = [];

	public App AddState<TState>(TState initialState) where TState : struct, Enum
	{
		if (DerivedStateOf<TState>() != null)
			throw new InvalidOperationException($"The app has {typeof(TState).Name} already, as a computed state or a sub-state.");
		SetState(initialState);

		if (!HasResource<State<TState>>())
		{
			AddResource(new State<TState>(this));
			if (_sortedStages is null)
				_stateDetectors.Add(RegisterStateChangeDetector<TState>);
			else
				RegisterStateChangeDetector<TState>();
		}

		if (!HasResource<NextState<TState>>())
		{
			AddResource(new NextState<TState>(this));
		}

		return this;
	}

	internal StageDescriptor GetOrCreateStageDescriptor(Stage stage)
	{
		if (_stageDescriptorByStage.TryGetValue(stage, out var existing))
			return existing;

		if (!_stageRuntimes.TryAdd(stage, new StageRuntime()))
			throw new InvalidOperationException($"{stage} is a schedule: it has no place among the stages of the frame.");

		var descriptor = new StageDescriptor(stage);
		_stageDescriptors.Add(descriptor);
		_stageDescriptorByStage[stage] = descriptor;
		return descriptor;
	}

	public StageConfigurator AddStage(Stage stage)
	{
		var descriptor = GetOrCreateStageDescriptor(stage);
		return new StageConfigurator(this, descriptor);
	}

	/// <summary>
	/// Adds a schedule: a stage that is not part of the frame and runs when <see cref="RunSchedule"/> asks
	/// (bevy_app's <c>Schedule</c>). Its systems are added with <c>InStage(schedule)</c>, and ordered,
	/// grouped in sets and conditioned like those of a stage. Add it before its systems; adding it again
	/// does nothing.
	/// </summary>
	public App AddSchedule(Stage schedule)
	{
		if (_stageDescriptorByStage.ContainsKey(schedule))
			throw new InvalidOperationException($"{schedule} is already a stage of the frame. Call AddSchedule before adding systems to it.");

		_stageRuntimes.TryAdd(schedule, new StageRuntime());
		return this;
	}

	/// <summary>
	/// Runs the systems of a schedule once, applies their commands and runs the observers these trigger
	/// (bevy_ecs's <c>run_schedule</c>). Call it between two updates of this app: from inside one of its own
	/// systems or observers it throws. From a system of another app it is fine.
	/// <para>
	/// State transitions queued in it, and the observers of the events it sends
	/// (<see cref="RegisterGlobalObserver{T}"/>), wait for the end of the next <see cref="Update"/>.
	/// </para>
	/// </summary>
	public void RunSchedule(Stage schedule)
	{
		if (IsRunning)
			throw new InvalidOperationException($"Schedule {schedule} cannot run from inside its own app's update, schedules or observers.");
		if (_stageDescriptorByStage.ContainsKey(schedule) || !_stageRuntimes.ContainsKey(schedule))
			throw new InvalidOperationException($"{schedule} is not a schedule. Did you call AddSchedule?");

		BuildExecutionOrder();

		var outerTick = BeginRun();
		try
		{
			RunStage(schedule);
		}
		finally
		{
			EndRun(outerTick);
		}
	}

	// Frames, schedules and systems on demand of this app being run.
	private int _runsInProgress;

	private bool IsRunning => _runsInProgress > 0 || _world.IsDeferred || _world.IsMerging;

	private uint BeginRun()
	{
		_runsInProgress++;
		return SystemTicks.BeginRun();
	}

	private void EndRun(uint outerTick)
	{
		SystemTicks.EndRun(outerTick);
		_runsInProgress--;
	}

	/// <summary>
	/// Builds a plugin into the app; one of a type that was added before is skipped. When its <c>Build</c> throws it
	/// does not count as added, so it can be added again. What it had added until then stays, other plugins included.
	/// </summary>
	public App AddPlugin(IPlugin plugin)
	{
		var pluginType = plugin.GetType();

		if (_installedPlugins.Contains(pluginType))
		{
			// Silently skip duplicate plugin installs to avoid library Console output.
			return this;
		}

		_installedPlugins.Add(pluginType);
		try
		{
			plugin.Build(this);
		}
		catch
		{
			_installedPlugins.Remove(pluginType);
			throw;
		}
		return this;
	}

	public App AddPlugin<T>() where T : IPlugin, new()
	{
		return AddPlugin(new T());
	}

	/// <summary>
	/// Returns true if a plugin of type <typeparamref name="T"/> has already been installed.
	/// </summary>
	public bool IsPluginAdded<T>() where T : IPlugin
	{
		return _installedPlugins.Contains(typeof(T));
	}

	/// <summary>
	/// Add a system with fluent configuration (must call .InStage() or state transition methods)
	/// </summary>
	public ISystemStageSelector AddSystem(ISystem system)
	{
		var (descriptor, previous) = Describe(system);
		return new SystemConfigurator(this, descriptor, previous);
	}

	/// <summary>
	/// Add a system directly to a stage (simpler API)
	/// </summary>
	public App AddSystem(Stage stage, ISystem system)
	{
		var (descriptor, _) = Describe(system);
		AddSystemToStage(stage, descriptor);
		return this;
	}

	/// <summary>
	/// Common path for both AddSystem overloads: wire ParameterizedSystem to this App,
	/// create a fresh descriptor, advance the _previousSystem chain (used by .Chain()),
	/// and return both the new descriptor and the prior one.
	/// </summary>
	private (SystemDescriptor Descriptor, SystemDescriptor? Previous) Describe(ISystem system)
	{
		// Wire ParameterizedSystem to this App so its params can fetch from AppState directly.
		if (system is ParameterizedSystem ps)
			ps.SetApp(this);

		var descriptor = new SystemDescriptor(system) { App = this };
		if (system is ApplyDeferred syncPoint)
		{
			descriptor.ThreadingMode = ThreadingMode.Single;
			syncPoint.App = this;
		}
		var previous = _previousSystem;
		_previousSystem = descriptor;
		return (descriptor, previous);
	}

	/// <summary>
	/// Register an observer. With <paramref name="runIf"/> (see <see cref="ConditionExtensions"/>'s
	/// <c>app.When</c>) it runs only for the triggers fired while the condition holds.
	/// </summary>
	public App AddObserver<T>(Action<T> observer, Func<TinyEcs.World, bool>? runIf = null)
		where T : ITrigger
	{
		// Auto-register component type if this is a component trigger
#if NET9_0_OR_GREATER
		T.Register(_world);
#else
		default(T).Register(_world);
#endif

		_world.RegisterObserver<T>((w, t) => observer(t), runIf);
		return this;
	}

	internal void AddSystemToStage(Stage stage, SystemDescriptor descriptor)
	{
		if (!_stageRuntimes.ContainsKey(stage))
		{
			AddStage(stage);
		}
		descriptor.Stage = stage; // Set the stage on the descriptor
		_stageRuntimes[stage].Systems.Add(descriptor);

		// Mark execution order as dirty if systems are added after initial build
		if (_sortedStages != null)
		{
			_executionOrderDirty = true;
		}
	}

	internal void RegisterLabel(string label, SystemDescriptor descriptor)
	{
		// "Last label wins": if this descriptor previously claimed another label,
		// remove that mapping so the old label no longer resolves to this system.
		if (!string.IsNullOrEmpty(descriptor.Label) && descriptor.Label != label)
		{
			if (_labeledSystems.TryGetValue(descriptor.Label!, out var existing) && existing == descriptor)
			{
				_labeledSystems.Remove(descriptor.Label!);
			}
		}

		_labeledSystems[label] = descriptor;
		descriptor.Label = label;
	}

	internal SystemDescriptor? GetSystemByLabel(string label)
	{
		return _labeledSystems.GetValueOrDefault(label);
	}

	internal void RegisterOnEnterSystem<TState>(TState state, SystemDescriptor descriptor) where TState : struct, Enum
	{
		// Use boxed enum directly as key - no ToString() allocation
		var key = (typeof(TState), (object)state);
		if (!_onEnterSystems.TryGetValue(key, out var list))
		{
			list = new List<SystemDescriptor>();
			_onEnterSystems[key] = list;
		}
		list.Add(descriptor);
		MarkExecutionOrderDirty();

		RegisterStateChangeDetector<TState>();
	}

	internal void RegisterOnExitSystem<TState>(TState state, SystemDescriptor descriptor) where TState : struct, Enum
	{
		// Use boxed enum directly as key - no ToString() allocation
		var key = (typeof(TState), (object)state);
		if (!_onExitSystems.TryGetValue(key, out var list))
		{
			list = new List<SystemDescriptor>();
			_onExitSystems[key] = list;
		}
		list.Add(descriptor);
		MarkExecutionOrderDirty();

		RegisterStateChangeDetector<TState>();
	}

	private void RegisterStateChangeDetector<TState>() where TState : struct, Enum
	{
		var type = typeof(TState);

		if (_registeredStateTypes.Contains(type))
			return;

		_registeredStateTypes.Add(type);

		var detector = new StateChangeDetector<TState>(this);

		lock (_appState.SyncRoot)
		{
			_appState.StateChangeDetectors.Add(detector);
		}
	}

	// Typed state change detector avoids the closure allocation that would otherwise
	// capture the App instance + per-state-type fields. Using Nullable<TState> locals
	// keeps the previous/current state values as value types instead of boxing them.
	private sealed class StateChangeDetector<TState> : IStateChangeDetector
		where TState : struct, Enum
	{
		private readonly App _app;
		private TState? _previous, _current;

		public StateChangeDetector(App app)
		{
			_app = app;
		}

		public void Detect()
		{
			var appState = _app._appState;
			var type = typeof(TState);
			_previous = _current = null;

			// Lock kept: StatesProcessedThisFrame is a non-concurrent HashSet whose
			// Contains/Add must be atomic so each state runs OnEnter/OnExit at most
			// once per frame. The States/PreviousStates reads inside are on
			// ConcurrentDictionary, so they're independently safe — the lock is only
			// here for the processed-set and to snapshot the (current, previous) pair
			// coherently relative to SetState.
			lock (appState.SyncRoot)
			{
				if (appState.StatesProcessedThisFrame.Contains(type))
					return;

				appState.States.TryGetValue(type, out var currentObj);
				appState.PreviousStates.TryGetValue(type, out var previousObj);
				if (Equals(currentObj, previousObj))
					return;

				appState.StatesProcessedThisFrame.Add(type);

				// Unbox while holding the lock. previousObj may be null when no prior state exists.
				// currentObj is null when a derived state is no longer there.
				_previous = (TState?)previousObj;
				_current = (TState?)currentObj;
			}
		}

		public void Exit()
		{
			if (_previous is not { } previous)
				return;
			if (_app._onExitSystems.TryGetValue((typeof(TState), previous), out var systems))
				RunTransitionBatch(_app, _app._world, systems);
			DespawnOnExit<TState>.Despawn(_app._world, previous);
			_app.RunAskedSystems();
		}

		public void Enter()
		{
			if (_current is { } current && _app._onEnterSystems.TryGetValue((typeof(TState), current), out var systems))
				RunTransitionBatch(_app, _app._world, systems);
		}

		public void Settle()
		{
			var appState = _app._appState;
			appState.StatesSet.Remove(typeof(TState));
			if (_current is { } entered)
				appState.PreviousStates[typeof(TState)] = entered;
			else if (_previous != null)
				appState.PreviousStates.TryRemove(typeof(TState), out _);
		}

		// One deferred scope per OnExit / OnEnter batch, flushed at its end (Bevy applies
		// a transition schedule's commands after the whole schedule). Without it every
		// system's Commands applied immediately, so an OnExit that snapshots windows
		// (gump persistence) saw them already despawned by an earlier teardown system.
		private static void RunTransitionBatch(App app, TinyEcs.World world, List<SystemDescriptor> systems)
		{
			app.StageRun++;
			world.BeginDeferred();
			try
			{
				foreach (var descriptor in systems)
				{
					if (descriptor.ShouldRun(world))
						descriptor.RunProfiled(world);
				}
			}
			finally
			{
				SystemTicks.Advance(world);
				world.EndDeferred();
			}
			app.RunAskedSystems();
		}
	}

	public void RunStartup()
	{
		// Build execution order once before first run
		BuildExecutionOrder();

		if (_startupHasRun)
			return;

		_startupHasRun = true;

		RunFrame(startup: true);
	}

	public void Run()
	{
		RunStartup();

		var profiler = GetResource<SystemProfiler>();
		if (!profiler.Enabled)
		{
			RunFrame(startup: false);
			return;
		}

		ProfFrameId++;
		// Not after the frame: schedules run between two of them, and frames run while the profiler is off.
		ProfDeferredTicks = ProfObserverTicks = ProfEventTicks = 0;
		var gc0 = GC.CollectionCount(0); var gc1 = GC.CollectionCount(1); var gc2 = GC.CollectionCount(2);
		var pause = GC.GetTotalPauseDuration();
		var t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
		RunFrame(startup: false);
		var ms = (global::System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / global::System.Diagnostics.Stopwatch.Frequency;
		RecordFrame(profiler, ms, GC.CollectionCount(0) - gc0, GC.CollectionCount(1) - gc1, GC.CollectionCount(2) - gc2, (GC.GetTotalPauseDuration() - pause).TotalMilliseconds);
	}

	internal long ProfFrameId;
	// Frame time spent OUTSIDE systems: deferred-command merge (EndDeferred), observer
	// flush, state/event processing. Reset before each profiled frame.
	internal long ProfDeferredTicks, ProfObserverTicks, ProfEventTicks;

	private void RecordFrame(SystemProfiler profiler, double ms, int gc0, int gc1, int gc2, double gcPauseMs)
	{
		if (profiler.FrameMs.Count < 1 << 20)
			profiler.FrameMs.Add(ms);
		if (ms > 16.7) profiler.FramesOver16++;
		if (ms > 33.4) profiler.FramesOver33++;
		if (ms > 100) profiler.FramesOver100++;

		var msPerTick = 1000.0 / global::System.Diagnostics.Stopwatch.Frequency;
		var deferredMs = ProfDeferredTicks * msPerTick;
		var observerMs = ProfObserverTicks * msPerTick;
		var eventMs = ProfEventTicks * msPerTick;

		if (profiler.SpikeThresholdMs <= 0 || ms <= profiler.SpikeThresholdMs)
			return;

		var rows = new List<(string name, string stage, double ms)>();
		double accounted = 0;
		foreach (var (stage, runtime) in _stageRuntimes)
		{
			foreach (var d in runtime.Systems)
			{
				if (d.ProfFrameId != ProfFrameId || d.ProfFrameTicks == 0)
					continue;
				var sms = d.ProfFrameTicks * msPerTick;
				accounted += sms;
				rows.Add((d.ProfName, stage.Name, sms));
			}
		}
		foreach (var asked in _profiledOnDemand)
		{
			var d = asked.Descriptor;
			if (d.ProfFrameId != ProfFrameId || d.ProfFrameTicks == 0)
				continue;
			var sms = d.ProfFrameTicks * msPerTick;
			accounted += sms;
			rows.Add((d.ProfName, "on demand", sms));
		}
		foreach (var list in _onEnterSystems.Values)
			foreach (var d in list)
				if (d.ProfFrameId == ProfFrameId && d.ProfFrameTicks != 0)
				{ var sms = d.ProfFrameTicks * msPerTick; accounted += sms; rows.Add((d.ProfName, "OnEnter", sms)); }
		foreach (var list in _onExitSystems.Values)
			foreach (var d in list)
				if (d.ProfFrameId == ProfFrameId && d.ProfFrameTicks != 0)
				{ var sms = d.ProfFrameTicks * msPerTick; accounted += sms; rows.Add((d.ProfName, "OnExit", sms)); }
		rows.Sort((a, b) => b.ms.CompareTo(a.ms));

		var sb = new System.Text.StringBuilder();
		sb.Append("[frame-spike] frame=").Append(ProfFrameId)
		  .Append(" wall=").Append(ms.ToString("0.0")).Append("ms")
		  .Append(" systems=").Append(accounted.ToString("0.0")).Append("ms")
		  .Append(" gc=").Append(gc0).Append('/').Append(gc1).Append('/').Append(gc2)
		  .Append(" gcPause=").Append(gcPauseMs.ToString("0.0")).Append("ms")
		  .Append(" merge=").Append(deferredMs.ToString("0.0"))
		  .Append(" observers=").Append(observerMs.ToString("0.0"))
		  .Append(" events=").Append(eventMs.ToString("0.0")).Append(" |");
		var shown = 0;
		foreach (var r in rows)
		{
			if (shown++ >= profiler.SpikeTopN) break;
			sb.Append(' ').Append(r.name).Append('[').Append(r.stage).Append("]=").Append(r.ms.ToString("0.0"));
		}
		var line = sb.ToString();
		if (HasResource<SystemProfileReport>())
			GetResource<SystemProfileReport>().Publish(line);
		else
			global::System.Console.WriteLine(line);
	}

	/// <summary>
	/// Shared frame execution helper used by both <see cref="RunStartup"/> and <see cref="Run"/>.
	/// Increments the world tick, executes the appropriate stages (with observer flushes between
	/// each), then processes pending state transitions and events.
	/// </summary>
	/// <param name="startup">
	/// When <c>true</c>, only <see cref="Stage.Startup"/> is executed. When <c>false</c>, every
	/// non-startup stage in <see cref="_sortedStages"/> is executed in order.
	/// </param>
	private void RunFrame(bool startup)
	{
		var outerTick = BeginRun();
		try
		{
			RunFrameStages(startup);
		}
		finally
		{
			_shown?.ShowHost();
			_shown = null;
			EndRun(outerTick);
		}
	}

	private void RunFrameStages(bool startup)
	{
		_stepped = false;

		// Increment world tick for change detection
		// This marks all modifications in this frame with the new tick
		_world.Update();

		if (startup)
		{
			ExecuteSystemsParallel(Stage.Startup);

			// Auto-flush observers after startup stage
			_world.FlushObservers();
			RunAskedSystems();
		}
		else
		{
			// Use cached sorted stages (already built in RunStartup)
			foreach (var stageDesc in _sortedStages!)
			{
				if (stageDesc.Stage == Stage.Startup)
					continue;

				if (stageDesc.Stage == Stage.Update)
					RunFixedSteps();

				RunStage(stageDesc.Stage);

				if (stageDesc.Stage == Stage.First)
					AdvanceClocks();
			}
		}

		var t1 = global::System.Diagnostics.Stopwatch.GetTimestamp();
		ProcessStateTransitions();
		ProcessEvents();
		ProfEventTicks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t1;

		// Per-system ticking moves the counter ~300x faster than per-frame did,
		// so the 32-bit wrap is hours away, not years: age out stale stored
		// ticks before they wrap into "newer than now". No-op (one subtraction)
		// on all but one frame every ChangeTick.CheckTickThreshold ticks.
		_world.CheckChangeTicks();

		if (!startup)
		{
			var profiler = Profiler;
			if (profiler is { Enabled: true })
				ReportSystemProfileIfDue(profiler);
		}
	}

	private void RunStage(Stage stage)
	{
		foreach (var channel in EventChannels())
			channel.Publish();
		ExecuteSystemsParallel(stage);

		// Auto-flush observers after each stage (like Bevy's apply_deferred)
		var t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
		_world.FlushObservers();
		ProfObserverTicks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
		RunAskedSystems();
	}

	private long _profNextReportTs;

	/// <summary>
	/// Every <see cref="SystemProfiler.ReportIntervalSeconds"/>, dumps a table of
	/// per-system CPU (total / avg / max ms, call count) sorted by total, then
	/// resets the counters for the next window. No-op until the interval elapses.
	/// </summary>
	private void ReportSystemProfileIfDue(SystemProfiler profiler)
	{
		var freq = global::System.Diagnostics.Stopwatch.Frequency;
		var now = global::System.Diagnostics.Stopwatch.GetTimestamp();
		if (_profNextReportTs == 0)
		{
			_profNextReportTs = now + (long)(profiler.ReportIntervalSeconds * freq);
			return;
		}
		if (now < _profNextReportTs)
			return;
		_profNextReportTs = now + (long)(profiler.ReportIntervalSeconds * freq);

		var msPerTick = 1000.0 / freq;
		var rows = new List<(string name, string stage, double total, double avg, double max, long calls)>();
		foreach (var (stage, runtime) in _stageRuntimes)
		{
			foreach (var d in runtime.Systems)
				AddRow(d, stage.Name);
		}
		// Those that did not run in this window leave the list, or one that is gone would stay in it for ever.
		_profiledOnDemand.RemoveAll(asked => !(asked.IsProfiled = AddRow(asked.Descriptor, "on demand")));

		bool AddRow(SystemDescriptor d, string stage)
		{
			if (d.ProfCalls == 0)
				return false;
			var total = d.ProfTicks * msPerTick;
			rows.Add((d.ProfName, stage, total, total / d.ProfCalls, d.ProfMaxTicks * msPerTick, d.ProfCalls));
			d.ProfTicks = 0;
			d.ProfCalls = 0;
			d.ProfMaxTicks = 0;
			return true;
		}
		rows.Sort((a, b) => b.total.CompareTo(a.total));

		var sb = new System.Text.StringBuilder();
		sb.Append("[system-profile] window=").Append(profiler.ReportIntervalSeconds.ToString("0.0"))
		  .Append("s  systems by total CPU (top ").Append(profiler.TopN == 0 ? rows.Count : profiler.TopN).Append("):\n");
		sb.Append("    total ms |   avg ms |   max ms |   calls | system\n");
		var shown = 0;
		foreach (var r in rows)
		{
			if (profiler.TopN > 0 && shown >= profiler.TopN)
				break;
			shown++;
			sb.Append(r.total.ToString("0.00").PadLeft(12)).Append(" | ")
			  .Append(r.avg.ToString("0.000").PadLeft(8)).Append(" | ")
			  .Append(r.max.ToString("0.000").PadLeft(8)).Append(" | ")
			  .Append(r.calls.ToString().PadLeft(7)).Append(" | ")
			  .Append(r.name).Append(" [").Append(r.stage).Append("]\n");
		}
		var fm = profiler.FrameMs;
		if (fm.Count > 0)
		{
			fm.Sort();
			double sum = 0;
			foreach (var f in fm) sum += f;
			static double Pct(List<double> l, double p) => l[Math.Min(l.Count - 1, (int)(l.Count * p))];
			sb.Append("  frames=").Append(fm.Count)
			  .Append(" avg=").Append((sum / fm.Count).ToString("0.00"))
			  .Append(" p50=").Append(Pct(fm, 0.5).ToString("0.00"))
			  .Append(" p95=").Append(Pct(fm, 0.95).ToString("0.00"))
			  .Append(" p99=").Append(Pct(fm, 0.99).ToString("0.00"))
			  .Append(" max=").Append(fm[^1].ToString("0.00"))
			  .Append("ms  >16.7=").Append(profiler.FramesOver16)
			  .Append(" >33=").Append(profiler.FramesOver33)
			  .Append(" >100=").Append(profiler.FramesOver100).Append('\n');
			fm.Clear();
			profiler.FramesOver16 = profiler.FramesOver33 = profiler.FramesOver100 = 0;
		}
		sb.Append("  layout: roots=").Append(profiler.LayoutRoots)
		  .Append(" replayed=").Append(profiler.LayoutReplayed)
		  .Append(" nodes=").Append(profiler.LayoutNodes)
		  .Append(" culled(Display.None)=").Append(profiler.LayoutCulled)
		  .Append(" skipped=").Append(profiler.LayoutSkipped)
		  .Append(" dirty=0x").Append(profiler.LayoutDirtyMask.ToString("X"))
		  .Append("  | walk=").Append((profiler.LayoutWalkTicks * msPerTick).ToString("0.000"))
		  .Append("ms solve=").Append((profiler.LayoutSolveTicks * msPerTick).ToString("0.000"))
		  .Append("ms | build=").Append((profiler.LayoutBuildTicks * msPerTick).ToString("0.000"))
		  .Append("ms config=").Append((profiler.LayoutConfigTicks * msPerTick).ToString("0.000")).Append("ms (last frame)\n");
		profiler.LayoutSkipped = 0;
		var table = sb.ToString();
		if (HasResource<SystemProfileReport>())
			GetResource<SystemProfileReport>().Publish(table);
		else
			global::System.Console.WriteLine(table);
	}

	/// <summary>
	/// Execute the stage's systems through the app's <see cref="SystemExecutor"/>.
	/// </summary>
	private void ExecuteSystemsParallel(Stage stage)
	{
		// Sorted/Batches are built together in BuildExecutionOrder; null means
		// the stage has no systems.
		if (!_stageRuntimes.TryGetValue(stage, out var runtime) || runtime.Sorted == null)
			return;

		var executor = stage == Stage.Startup ? StartupExecutor : _executor;

		StageRun++;
		_world.BeginDeferred();
		try
		{
			executor.ExecuteStage(runtime, _world);
		}
		finally
		{
			// A throwing system must not leak the deferred lock: with Locks stuck > 0
			// Merge() never runs again, so every later structural command boxes into
			// the deferred queues forever — the world silently stops applying changes
			// while the app keeps ticking.
			var t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
			// The flush is its own "system" (Bevy's apply_deferred), so it gets
			// its own tick: every write it applies — including the always-deferred
			// SetChanged marks — lands STRICTLY AFTER every system of this stage.
			// That is what makes a same-frame producer visible to later stages
			// while still being reported exactly once per consumer.
			SystemTicks.Advance(_world);
			_world.EndDeferred();
			ProfDeferredTicks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
		}
	}

	/// <summary>
	/// Build batches of systems that can run in parallel
	/// Systems in the same batch have no resource conflicts, and none of them is before one
	/// that it conflicts with and that comes first in <paramref name="systems"/>.
	/// Systems that run alone are placed in their own exclusive batch.
	/// </summary>
	private List<List<SystemDescriptor>> BuildParallelBatches(List<SystemDescriptor> systems)
	{
		var batches = new List<List<SystemDescriptor>>();
		var remaining = new List<SystemDescriptor>(systems);
		var evaluated = new HashSet<SetDescriptor>();

		while (remaining.Count > 0)
		{
			var batch = BuildOneBatch(remaining, evaluated);
			batches.Add(batch);
			foreach (var descriptor in batch)
				evaluated.UnionWith(descriptor.ConditionedSets);
		}

		return batches;
	}

	/// <summary>
	/// Pulls one batch of compatible systems out of <paramref name="remaining"/>.
	/// Removes the chosen systems from the list and returns the batch.
	/// </summary>
	/// <param name="evaluated">The sets whose conditions ran in the batches before: they count for no system any more.</param>
	private static List<SystemDescriptor> BuildOneBatch(List<SystemDescriptor> remaining, HashSet<SetDescriptor> evaluated)
	{
		var batch = new List<SystemDescriptor>();
		// Of those in the batch, and of those before that wait for a later one: whom they share data with waits too.
		var taken = new SystemParamAccess();
		// Not run before this batch: a system joins only once all its predecessors have.
		var pending = new HashSet<SystemDescriptor>(remaining);

		// Process systems in forward order to preserve topological sort order
		for (int i = 0; i < remaining.Count;)
		{
			var descriptor = remaining[i];
			if (descriptor.RunsAlone && batch.Count == 0)
			{
				remaining.RemoveAt(i);
				batch.Add(descriptor);
				break;
			}

			var access = descriptor.GetAccess();
			if (access == null)
			{
				// It may touch anything: nobody passes it.
				if (batch.Count > 0)
					break;
				remaining.RemoveAt(i);
				batch.Add(descriptor);
				break;
			}
			foreach (var set in descriptor.ConditionedSets)
			{
				if (!evaluated.Contains(set))
					access = RunCondition.With(access, set.RunConditions);
			}

			// A predecessor not yet run, even one with no direct edge to the batch (A→B→C: C
			// must not share A's batch while B waits).
			if (!descriptor.RunsAlone && !pending.Overlaps(descriptor.BeforeSystems) && !taken.ConflictsWith(access))
			{
				remaining.RemoveAt(i);
				batch.Add(descriptor);
			}
			else
				i++;
			taken.Add(access);
		}

		return batch;
	}

	private void ProcessStateTransitions()
	{
		using var transitions = new PooledList<IQueuedStateTransition>(_appState.PendingStateChanges.Count);
		using var detectors = new PooledList<IStateChangeDetector>(_appState.StateChangeDetectors.Count);
		lock (_appState.SyncRoot)
		{
			foreach (var state in _derivedStates)
				state.TakeQueued();
			foreach (var t in _appState.PendingStateChanges.Values)
			{
				transitions.Add(t);
			}
			_appState.PendingStateChanges.Clear();
			foreach (var d in _appState.StateChangeDetectors)
			{
				detectors.Add(d);
			}
			_appState.StatesProcessedThisFrame.Clear();
		}
		foreach (var transition in transitions.AsSpan)
		{
			transition.Apply(this);
		}
		if (_derivedStates.Count == 0)
		{
			foreach (var detector in detectors.AsSpan)
			{
				detector.Detect();
				detector.Exit();
				detector.Enter();
			}
		}
		else
		{
			// As Bevy: all is left before anything is entered, from the leaves to the root and then back.
			lock (_appState.SyncRoot)
				UpdateDerivedStates();
			foreach (var detector in detectors.AsSpan)
				detector.Detect();
			foreach (var state in _derivedStates)
				state.Detector.Detect();

			for (var i = _derivedStates.Count - 1; i >= 0; i--)
				_derivedStates[i].Detector.Exit();
			foreach (var detector in detectors.AsSpan)
				detector.Exit();
			foreach (var detector in detectors.AsSpan)
				detector.Enter();
			foreach (var state in _derivedStates)
				state.Detector.Enter();
		}

		// PreviousStates becomes what was entered, so StateChanged returns false next frame. What an OnEnter or
		// OnExit system set meanwhile differs from it, and has its transition then.
		lock (_appState.SyncRoot)
		{
			foreach (var detector in detectors.AsSpan)
				detector.Settle();
			foreach (var state in _derivedStates)
				state.Detector.Settle();
			foreach (var type in _appState.StatesSet)
			{
				_appState.PreviousStates[type] = _appState.States[type];
			}
			_appState.StatesSet.Clear();
		}
	}

	public void Update() => Run();

	public TinyEcs.World GetWorld() => _world;

	private List<StageDescriptor> TopologicalSortStages()
	{
		var count = _stageDescriptors.Count;
		var result = new List<StageDescriptor>(count);
		var visited = new HashSet<StageDescriptor>(count);
		var visiting = new HashSet<StageDescriptor>(count);

		void Visit(StageDescriptor node)
		{
			if (visited.Contains(node)) return;
			if (visiting.Contains(node))
				throw new InvalidOperationException("Circular dependency detected in stage ordering");

			visiting.Add(node);

			foreach (var before in node.BeforeStages)
			{
				if (_stageDescriptorByStage.TryGetValue(before, out var beforeDescriptor))
					Visit(beforeDescriptor);
			}

			visiting.Remove(node);
			visited.Add(node);
			result.Add(node);
		}

		foreach (var stage in _stageDescriptors)
			Visit(stage);

		return result;
	}

	private List<SystemDescriptor> TopologicalSortSystems(List<SystemDescriptor> systems)
	{
		var result = new List<SystemDescriptor>(systems.Count);
		var visited = new HashSet<SystemDescriptor>(systems.Count);
		var visiting = new HashSet<SystemDescriptor>(systems.Count);

		// O(1) declaration-order lookup, avoids O(n) IndexOf per BeforeSystems entry.
		var declarationIndex = new Dictionary<SystemDescriptor, int>(systems.Count);
		for (int i = 0; i < systems.Count; i++)
			declarationIndex[systems[i]] = i;

		void Visit(SystemDescriptor node)
		{
			if (visited.Contains(node)) return;
			if (visiting.Contains(node))
				throw new InvalidOperationException("Circular dependency detected in system ordering");

			visiting.Add(node);

			// Visit dependencies in their original declaration order. One of another stage is not ours
			// to run: the stages' own order decides.
			var orderedBefore = node.BeforeSystems
				.Where(declarationIndex.ContainsKey)
				.OrderBy(s => declarationIndex[s])
				.ToList();

			foreach (var before in orderedBefore)
				Visit(before);

			visiting.Remove(node);
			visited.Add(node);
			result.Add(node);
		}

		// Validate all systems have a stage before sorting
		foreach (var system in systems)
		{
			if (system.Stage == null)
			{
				throw new InvalidOperationException(
					"All systems must have a stage assigned. Use .InStage(Stage.X) when adding systems.");
			}
		}

		// Visit systems in their original declaration order
		// This ensures that when there are no explicit dependencies,
		// systems run in the order they were added
		foreach (var system in systems)
			Visit(system);

		return result;
	}
}

// ============================================================================
// Configurators Implementation
// ============================================================================

public class StageConfigurator
{
	private readonly App _app;
	private readonly StageDescriptor _descriptor;

	internal StageConfigurator(App app, StageDescriptor descriptor)
	{
		_app = app;
		_descriptor = descriptor;
	}

	public StageConfigurator Before(Stage stage)
	{
		var currentStage = _descriptor.Stage;
		if (currentStage == stage)
			return this;

		var targetDescriptor = _app.GetOrCreateStageDescriptor(stage);

		if (!targetDescriptor.BeforeStages.Contains(currentStage))
			targetDescriptor.BeforeStages.Add(currentStage);

		return this;
	}

	public StageConfigurator After(Stage stage)
	{
		var currentStage = _descriptor.Stage;
		if (currentStage == stage)
			return this;

		var targetDescriptor = _app.GetOrCreateStageDescriptor(stage);

		if (!_descriptor.BeforeStages.Contains(stage))
			_descriptor.BeforeStages.Add(stage);

		return this;
	}

	public App Build() => _app;
}

public class SystemConfigurator : ISystemStageSelector, ISystemConfigurator
{
	private readonly App _app;
	private readonly SystemDescriptor _descriptor;
	private readonly SystemDescriptor? _previousSystem;
	private bool _stageAssigned = false;

	internal SystemConfigurator(App app, SystemDescriptor descriptor, SystemDescriptor? previousSystem)
	{
		_app = app;
		_descriptor = descriptor;
		_previousSystem = previousSystem;
	}

	/// <summary>
	/// Owning <see cref="App"/> for this configurator. Internal helper used by the
	/// generated <see cref="SystemExtensions"/> <c>RunIf</c> overloads to obtain
	/// the App reference required by <see cref="ISystemParam.Initialize"/> and
	/// <see cref="ISystemParam.Fetch"/>.
	/// </summary>
	internal App App => _app;

	// ISystemStageSelector
	public ISystemConfigurator InStage(Stage stage)
	{
		if (_stageAssigned && _descriptor.Stage != null)
		{
			_app._stageRuntimes[_descriptor.Stage].Systems.Remove(_descriptor);
		}

		_descriptor.Stage = stage;
		_app.AddSystemToStage(stage, _descriptor);
		_stageAssigned = true;
		return this;
	}

	public ISystemConfigurator OnEnter<TState>(TState state) where TState : struct, Enum
	{
		_stageAssigned = true;
		_app.RegisterOnEnterSystem(state, _descriptor);
		return this;
	}

	public ISystemConfigurator OnExit<TState>(TState state) where TState : struct, Enum
	{
		_stageAssigned = true;
		_app.RegisterOnExitSystem(state, _descriptor);
		return this;
	}

	// ISystemConfigurator
	public ISystemConfigurator RunIf(Func<TinyEcs.World, bool> condition)
	{
		_descriptor.RunConditions.Add(condition);
		return this;
	}

	public ISystemConfigurator RunIfResourceExists<T>() where T : notnull
	{
		var app = _app;
		return RunIf(_ => app.HasResource<T>());
	}

	public ISystemConfigurator RunIfResourceEquals<T>(T value) where T : notnull, IEquatable<T>
	{
		var app = _app;
		return RunIf(new RunCondition(() =>
			app.HasResource<T>() && app.GetResource<T>().Equals(value), new Res<T>()).Holds);
	}

	public ISystemConfigurator RunIfState<TState>(TState state) where TState : struct, Enum
	{
		var app = _app;
		return RunIf(_ =>
		{
			if (!app.HasState<TState>()) return false;
			return app.GetState<TState>().Equals(state);
		});
	}

	public ISystemConfigurator SingleThreaded()
	{
		_descriptor.ThreadingMode = ThreadingMode.Single;
		return this;
	}

	public ISystemConfigurator WithThreadingMode(ThreadingMode mode)
	{
		_descriptor.ThreadingMode = mode;
		return this;
	}

	public ISystemConfigurator After(string label)
	{
		var target = _app.GetSystemByLabel(label);
		if (target == null)
		{
			throw new InvalidOperationException(
				$"Cannot add dependency .After(\"{label}\"): No system with label \"{label}\" has been registered. " +
				$"Make sure the system you're referencing is added before this one, or use explicit .Before()/.After() with system instances.");
		}

		if (target != _descriptor)
		{
			_descriptor.BeforeSystems.Add(target);
			target.AfterSystems.Add(_descriptor);
		}
		return this;
	}

	public ISystemConfigurator Before(string label)
	{
		var target = _app.GetSystemByLabel(label);
		if (target == null)
		{
			throw new InvalidOperationException(
				$"Cannot add dependency .Before(\"{label}\"): No system with label \"{label}\" has been registered. " +
				$"Make sure the system you're referencing is added before this one, or use explicit .Before()/.After() with system instances.");
		}

		if (target != _descriptor)
		{
			target.BeforeSystems.Add(_descriptor);
			_descriptor.AfterSystems.Add(target);
		}
		return this;
	}

	public ISystemConfigurator Label(string label)
	{
		_app.RegisterLabel(label, _descriptor);
		return this;
	}

	public ISystemConfigurator InSet(SystemSet set)
	{
		_descriptor.Sets.Add(set);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	public ISystemConfigurator After(SystemSet set)
	{
		_descriptor.AfterSets.Add(set);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	public ISystemConfigurator Before(SystemSet set)
	{
		_descriptor.BeforeSets.Add(set);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	public ISystemConfigurator Chain()
	{
		if (_previousSystem != null && _previousSystem != _descriptor)
		{
			_descriptor.BeforeSystems.Add(_previousSystem);
			_previousSystem.AfterSystems.Add(_descriptor);
		}
		return this;
	}

	public App Build()
	{
		if (!_stageAssigned)
		{
			throw new InvalidOperationException(
				"System must be assigned to a stage using .InStage(Stage.X) or .OnEnter()/.OnExit()");
		}
		return _app;
	}
}

// ============================================================================
// Extension Methods
// ============================================================================

public static class AppExtensions
{
	// Fluent API - must specify stage with .InStage()
	public static ISystemStageSelector AddSystem(this App app, Action<TinyEcs.World> systemFn)
	{
		return app.AddSystem(new FunctionalSystem(systemFn));
	}

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem(this App app, Action<TinyEcs.World> systemFn) => app.RegisterSystem(new FunctionalSystem(systemFn));

	public static ISystemStageSelector AddSystem(this App app, Action systemFn)
	{
		return app.AddSystem(new FunctionalSystem(_ => systemFn()));
	}

	/// <inheritdoc cref="App.RegisterSystem(ISystem)"/>
	public static SystemId RegisterSystem(this App app, Action systemFn) => app.RegisterSystem(new FunctionalSystem(_ => systemFn()));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce(this App app, Action<TinyEcs.World> systemFn) => app.RunSystemOnce(new FunctionalSystem(systemFn));

	/// <inheritdoc cref="App.RunSystemOnce(ISystem)"/>
	public static void RunSystemOnce(this App app, Action systemFn) => app.RunSystemOnce(new FunctionalSystem(_ => systemFn()));

	// Direct stage API - stage parameter first
	public static App AddSystem(this App app, Stage stage, Action<TinyEcs.World> systemFn)
	{
		return app.AddSystem(stage, new FunctionalSystem(systemFn));
	}

	public static App AddSystem(this App app, Stage stage, Action systemFn)
	{
		return app.AddSystem(stage, new FunctionalSystem(_ => systemFn()));
	}
}

