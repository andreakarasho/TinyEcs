using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using TinyEcs;

namespace TinyEcs.Bevy;

// ============================================================================
// System Parameters - Bevy-style automatic dependency injection
// ============================================================================

/// <summary>
/// Base interface for all system parameters that can be injected into systems.
/// Lifecycle: <see cref="Initialize"/> is called once when the system is first
/// run; <see cref="Fetch"/> is called before every system run. Both receive the
/// owning <see cref="App"/>, from which the parameter can obtain the World,
/// resources, event channels, or any other App-bound state.
/// </summary>
public interface ISystemParam
{
	void Initialize(App app);
	void Fetch(App app);

	/// <summary>
	/// Gets the access information for this parameter (for parallel execution analysis)
	/// </summary>
	SystemParamAccess GetAccess();
}

/// <summary>
/// Describes what resources a system parameter accesses
/// </summary>
public class SystemParamAccess
{
	public HashSet<Type> ReadResources { get; } = new();
	public HashSet<Type> WriteResources { get; } = new();

	internal void Add(SystemParamAccess other)
	{
		ReadResources.UnionWith(other.ReadResources);
		WriteResources.UnionWith(other.WriteResources);
	}

	public bool ConflictsWith(SystemParamAccess other)
	{
		// Conflict if either writes to a resource the other reads or writes
		foreach (var write in WriteResources)
		{
			if (other.ReadResources.Contains(write) || other.WriteResources.Contains(write))
				return true;
		}

		foreach (var write in other.WriteResources)
		{
			if (ReadResources.Contains(write) || WriteResources.Contains(write))
				return true;
		}

		return false;
	}
}

/// <summary>
/// Base class for composite system parameters that group multiple inner
/// <see cref="ISystemParam"/> instances. Derived classes register their inner
/// params in the constructor via <see cref="Add{T}(T)"/>; the base class then
/// forwards <see cref="Initialize"/>, <see cref="Fetch"/>, and
/// <see cref="GetAccess"/> to every registered param.
///
/// Example:
/// <code>
/// public class CombatParams : CompositeSystemParam
/// {
///     public readonly Query&lt;Data&lt;Health, Damage&gt;&gt; Targets;
///     public readonly Res&lt;DifficultyConfig&gt; Difficulty;
///     public readonly Commands Commands;
///
///     public CombatParams()
///     {
///         Targets    = Add(new Query&lt;Data&lt;Health, Damage&gt;&gt;());
///         Difficulty = Add(new Res&lt;DifficultyConfig&gt;());
///         Commands   = Add(new Commands());
///     }
/// }
/// </code>
///
/// Note: <see cref="GetAccess"/> caches the merged access set on first call.
/// If params are added after construction, the cache becomes stale — register
/// all params in the constructor only.
/// </summary>
public abstract class CompositeSystemParam : ISystemParam, IAddedParam
{
	private readonly List<ISystemParam> _params = new();
	// The inner params' Fetch as delegates: an interface call per param per frame went through the
	// runtime's interface dispatch resolver, a megamorphic call site.
	private Action<App>[]? _fetch;
	private SystemParamAccess? _cachedAccess;

	/// <summary>
	/// Register an inner system parameter. Returns the param so it can be
	/// assigned to a field on the same line: <c>Field = Add(new Param());</c>.
	/// </summary>
	protected T Add<T>(T param) where T : ISystemParam
	{
		_params.Add(param);
		return param;
	}

	void IAddedParam.OnAdded(App app)
	{
		foreach (var p in _params)
			(p as IAddedParam)?.OnAdded(app);
	}

	public virtual void Initialize(App app)
	{
		foreach (var p in _params)
			p.Initialize(app);
	}

	public virtual void Fetch(App app)
	{
		if (_fetch is null || _fetch.Length != _params.Count)
			_fetch = _params.ConvertAll(p => (Action<App>)p.Fetch).ToArray();
		foreach (var f in _fetch)
			f(app);
	}

	public virtual SystemParamAccess GetAccess()
	{
		if (_cachedAccess != null)
			return _cachedAccess;

		var combined = new SystemParamAccess();
		foreach (var p in _params)
		{
			var a = p.GetAccess();
			foreach (var r in a.ReadResources) combined.ReadResources.Add(r);
			foreach (var w in a.WriteResources) combined.WriteResources.Add(w);
		}
		_cachedAccess = combined;
		return combined;
	}
}

internal readonly struct DeferredEntityRef
{
	public readonly ulong EntityId;

	public DeferredEntityRef(ulong entityId)
	{
		EntityId = entityId;
	}
}

// ============================================================================
// Res<T> - Immutable resource access
// ============================================================================

/// <summary>
/// Immutable reference to a resource. Use for read-only access.
/// </summary>
public class Res<T> : ISystemParam where T : notnull
{
	private ResourceBox<T>? _box;
	private int _epoch;

	public void Initialize(App app)
	{
		_box = null;
	}

	// The box stays the same until a resource is added or removed: a lookup by Type every frame
	// for every param was a hashed ConcurrentDictionary probe.
	public void Fetch(App app)
	{
		var epoch = app.ResourceEpoch;
		if (_box is null || _epoch != epoch)
		{
			_box = app.GetResourceBoxInternal<T>();
			_epoch = epoch;
		}
	}

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.ReadResources.Add(typeof(T));
		return access;
	}

	public ref readonly T Value
	{
		get
		{
			if (_box is null)
				throw new InvalidOperationException("Res<T> has not been fetched. Ensure the system runs through the Bevy scheduler.");
			return ref _box.Value;
		}
	}
}

// ============================================================================
// ResMut<T> - Mutable resource access
// ============================================================================

/// <summary>
/// Mutable reference to a resource. Use when you need to modify it.
/// </summary>
public class ResMut<T> : ISystemParam where T : notnull
{
	private ResourceBox<T>? _box;
	private int _epoch;

	public void Initialize(App app)
	{
		_box = null;
	}

	public void Fetch(App app)
	{
		var epoch = app.ResourceEpoch;
		if (_box is null || _epoch != epoch)
		{
			_box = app.GetResourceBoxInternal<T>();
			_epoch = epoch;
		}
	}

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.WriteResources.Add(typeof(T));
		return access;
	}

	public ref T Value
	{
		get
		{
			if (_box is null)
				throw new InvalidOperationException("ResMut<T> has not been fetched. Ensure the system runs through the Bevy scheduler.");
			return ref _box.Value;
		}
	}
}

// ============================================================================
// Local<T> - Per-system local state
// ============================================================================

/// <summary>
/// Per-system local state that persists between system runs.
/// Each system instance gets its own independent Local<T>.
/// </summary>
public class Local<T> : ISystemParam where T : new()
{
	private T? _value;

	public ref T Value => ref _value!;

	public void Initialize(App app)
	{
		// Local state is initialized once and persists
		_value = new T();
	}

	public void Fetch(App app)
	{
		// Local state doesn't need to fetch - it's already there
	}

	public SystemParamAccess GetAccess()
	{
		// Local state has no conflicts - it's per-system
		return new SystemParamAccess();
	}
}

// ============================================================================
// EventReader<T> - Read events of type T
// ============================================================================

/// <summary>
/// Reads the events of type T this reader has not read yet. An event is readable from the stage after
/// the one it is sent in, as what a system queues on <see cref="Commands"/>, to the end of the next
/// frame: a reader that does not run in between misses it. One in a fixed stage misses none: what it reads
/// lasts until a fixed step has run, also while the game is paused. In the run condition of a fixed system that holds only
/// once the condition has been asked for the first time.
/// <para>
/// A reader in a run condition reads too: in <c>RunIf</c>, put what else must hold in a <c>RunIf</c> of its
/// own before it, or an event seen while that does not hold is gone for the condition.
/// </para>
/// </summary>
public class EventReader<T> : ISystemParam, IAddedParam where T : notnull
{
	private EventChannel<T>? _channel;
	private readonly List<T> _events = new();
	private ulong _next;

	// Those are only sent while somebody listens, and this one does before its system has run.
	void IAddedParam.OnAdded(App app)
	{
		if (default(T) is IChannelOwner)
			app.GetOrCreateEventChannel<T>();
	}

	public void Initialize(App app)
	{
		_channel = app.GetOrCreateEventChannel<T>();
	}

	public void Fetch(App app)
	{
		_events.Clear();
		if (_channel is null)
			_channel = app.GetOrCreateEventChannel<T>();
		if (app.InFixedStep)
			_channel.ReadInSteps = true; // for one in a run condition, which the access of its system does not name
		_channel.CopyEvents(ref _next, _events);
	}

	/// <summary>
	/// Iterate over all events of type T that occurred since the last fetch.
	/// Allocates a heap enumerator on foreach — prefer <see cref="AsSpan"/> or
	/// <see cref="GetEnumerator"/> for hot paths.
	/// </summary>
	public IEnumerable<T> Read() => _events;

	/// <summary>
	/// Zero-allocation span view over current events. Lifetime: valid until next Fetch.
	/// </summary>
	public ReadOnlySpan<T> AsSpan() =>
		System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_events);

	/// <summary>
	/// Non-allocating enumerator. Use directly in foreach: <c>foreach (var e in reader)</c>.
	/// </summary>
	public List<T>.Enumerator GetEnumerator() => _events.GetEnumerator();

	/// <summary>
	/// Check if any events of this type were sent
	/// </summary>
	public bool HasEvents => _events.Count > 0;

	/// <summary>
	/// Get the number of events
	/// </summary>
	public int Count => _events.Count;

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.ReadResources.Add(typeof(EventChannel<T>));
		return access;
	}
}

// ============================================================================
// EventWriter<T> - Write events of type T
// ============================================================================

/// <summary>
/// Writes events of type T to the event queue.
/// </summary>
public class EventWriter<T> : ISystemParam where T : notnull
{
	private EventChannel<T>? _channel;

	public void Initialize(App app)
	{
		_channel = app.GetOrCreateEventChannel<T>();
	}

	public void Fetch(App app)
	{
		if (_channel is null)
			_channel = app.GetOrCreateEventChannel<T>();
	}

	/// <summary>
	/// Send an event: the later stages read it in this frame, this one and the earlier ones in the next.
	/// </summary>
	public void Send(T evt)
	{
		if (_channel == null)
			throw new InvalidOperationException("EventWriter has not been initialized.");

		_channel.Enqueue(evt);
	}

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		access.WriteResources.Add(typeof(EventChannel<T>));
		return access;
	}
}

// ============================================================================
// Commands - Deferred world operations
// ============================================================================

/// <summary>
/// Commands for deferred world operations (spawning entities, adding/removing components).
/// Operations are queued locally per-system and applied at the end of the system.
/// Thread-safe for parallel system execution.
/// </summary>
public class Commands : ISystemParam
{
	private App? _app;
	private List<IDeferredCommand> _localCommands = new();
	private List<IDeferredCommand>? _spareCommands;
	// Per-Commands pool of boxed command wrappers, keyed by wrapper concrete type.
	// Reuses wrapper class instances across frames to eliminate the per-command boxing
	// allocation that would otherwise occur when adding a struct command to a
	// List<IDeferredCommand>. Single-threaded by design: Commands has exclusive
	// access in GetAccess(), so concurrent boxing is impossible.
	private readonly Dictionary<Type, Stack<IPoolableBox>> _boxPool = new();

	internal App? App => _app;

	// One indirection per use — acceptable because these are user-driven calls,
	// not per-frame hot loops.
	private TinyEcs.World World => _app!.GetWorld();

	// Set while FindIn runs.
	[ThreadStatic] private static List<Commands>? _found;

	/// <summary>
	/// Initializes the parameters of a system or an observer, and returns all <see cref="Commands"/> that were among them: also
	/// those inside of other parameters, which nobody else could know of. Who runs it applies them afterwards.
	/// </summary>
	internal static Commands[] FindIn(Action initialize)
	{
		var outer = _found;
		var found = _found = [];
		try
		{
			initialize();
		}
		finally
		{
			_found = outer;
		}
		return found.ToArray();
	}

	public void Initialize(App app)
	{
		_app = app;
		if (_found is { } found && !found.Contains(this))
			found.Add(this);
	}

	public void Fetch(App app)
	{
		_app = app;
		_localCommands.Clear();
	}

	/// <summary>
	/// Rent a pooled boxed wrapper for the given command struct.
	/// </summary>
	internal BoxedCommand<T> RentBox<T>(in T cmd) where T : struct, IDeferredCommand
	{
		BoxedCommand<T> box;
		if (_boxPool.TryGetValue(typeof(BoxedCommand<T>), out var stack) && stack.Count > 0)
		{
			box = (BoxedCommand<T>)stack.Pop();
		}
		else
		{
			box = new BoxedCommand<T>();
		}
		box.Value = cmd;
		return box;
	}

	/// <summary>
	/// Rent a pooled boxed wrapper for a component-related command struct.
	/// </summary>
	internal BoxedComponentCommand<T> RentComponentBox<T>(in T cmd) where T : struct, IComponentCommand
	{
		BoxedComponentCommand<T> box;
		if (_boxPool.TryGetValue(typeof(BoxedComponentCommand<T>), out var stack) && stack.Count > 0)
		{
			box = (BoxedComponentCommand<T>)stack.Pop();
		}
		else
		{
			box = new BoxedComponentCommand<T>();
		}
		box.Value = cmd;
		return box;
	}

	/// <summary>
	/// Return a boxed wrapper to the pool for reuse.
	/// </summary>
	internal void ReturnBox(IPoolableBox box)
	{
		var key = box.GetType();
		if (!_boxPool.TryGetValue(key, out var stack))
		{
			stack = new Stack<IPoolableBox>();
			_boxPool[key] = stack;
		}
		stack.Push(box);
	}

	public SystemParamAccess GetAccess()
	{
		var access = new SystemParamAccess();
		// Commands have exclusive world access (prevents parallel execution with other Commands users)
		access.WriteResources.Add(typeof(Commands));
		return access;
	}

	/// <summary>
	/// Apply all queued commands to the world. Called automatically after system execution.
	/// </summary>
	internal void Apply()
	{
		if (_localCommands.Count == 0)
			return;

		// Apply all commands in order. World writes are deferred — they apply when the
		// outer stage scope calls EndDeferred. Commands that need to read state set by
		// earlier commands in the same batch should rely on synchronously-updated
		// sources (e.g. RelationshipEntityMapper for parent lookups), not on archetype
		// component storage which lags until EndDeferred drains.
		var world = World;
		// A trigger emitted here can run the observer these commands belong to again: it queues into its own list.
		var running = _localCommands;
		_localCommands = _spareCommands ?? new();
		_spareCommands = null;
		foreach (var cmd in running)
		{
			cmd.Execute(world, this);
			// Return pooled wrappers so the next frame doesn't allocate fresh ones.
			if (cmd is IPoolableBox box)
				ReturnBox(box);
		}

		running.Clear();
		_spareCommands = running;
	}

	/// <summary>
	/// Spawn a new entity and return a builder for adding components.
	/// The entity is created immediately, but component insertions are still deferred.
	/// This allows the entity ID to be known immediately for tracking purposes.
	///
	/// Thread-safety: This method modifies world state directly. However, systems using Commands
	/// are prevented from running in parallel (Commands has exclusive resource access),
	/// so this is safe when used through the Bevy scheduler.
	/// </summary>
	public EntityCommands Spawn()
	{
		if (_app == null)
			throw new InvalidOperationException("Commands has not been initialized.");

		// Spawn the entity immediately to get the real ID
		// This is safe because systems with Commands never run in parallel
		var entity = World.Entity();
		ulong entityId = entity.ID;

		// Component insertions are still deferred for thread-safety
		return new EntityCommands(this, entityId);
	}

	/// <summary>
	/// Get entity commands for an existing entity.
	/// Does not validate if the entity exists - commands will silently fail if entity is invalid.
	/// Use TryEntity() for checked access.
	/// </summary>
	public EntityCommands Entity(ulong entityId)
	{
		return new EntityCommands(this, entityId);
	}

	/// <summary>
	/// Try to get entity commands for an existing entity.
	/// Returns true if the entity exists, false otherwise.
	/// Similar to Bevy's get_entity() which returns Option&lt;EntityCommands&gt;.
	/// Note: Since commands are deferred, the entity state may change before execution.
	/// </summary>
	public bool TryEntity(ulong entityId, out EntityCommands entityCommands)
	{
		if (_app == null)
			throw new InvalidOperationException("Commands has not been initialized.");

		if (World.Exists(entityId))
		{
			entityCommands = new EntityCommands(this, entityId);
			return true;
		}

		entityCommands = default;
		return false;
	}

	/// <summary>
	/// Check if an entity exists in the world (at the time this method is called).
	/// Note: Since commands are deferred, the entity state may change before execution.
	/// </summary>
	public bool Exists(ulong entityId)
	{
		if (_app == null)
			throw new InvalidOperationException("Commands has not been initialized.");

		return World.Exists(entityId);
	}

	/// <summary>
	/// Add a resource to the world
	/// </summary>
	public void InsertResource<T>(T resource) where T : notnull
	{
		_localCommands.Add(RentBox(new InsertResourceCommand<T>(resource)));
	}

	/// <summary>
	/// Remove a resource from the world
	/// </summary>
	public void RemoveResource<T>() where T : notnull
	{
		_localCommands.Add(RentBox(new RemoveResourceCommand(typeof(T))));
	}

	/// <summary>
	/// Check if a resource exists in the App (at the time this method is called).
	/// Note: Since commands are deferred, the resource state may change before execution.
	/// </summary>
	public bool HasResource<T>() where T : notnull
	{
		if (_app == null)
			throw new InvalidOperationException("Commands has not been wired to an App.");

		return _app.HasResource<T>();
	}

	/// <summary>
	/// Runs a system of <see cref="App.RegisterSystem(ISystem)"/> at the next point where commands apply: the end of this
	/// stage, or an <see cref="ApplyDeferred"/> in it. It sees everything that was queued until there, and the systems
	/// asked for run in that order, each with the commands of the one before applied.
	/// </summary>
	public void RunSystem(SystemId id)
		=> _localCommands.Add(RentBox(new RunSystemCommand(id.System ?? throw OnDemandSystem.NotRegistered())));

	/// <summary><see cref="RunSystem"/> with an input for the system.</summary>
	public void RunSystemWith<TIn>(SystemId<TIn> id, TIn input)
		=> _localCommands.Add(RentBox(new RunSystemWithCommand<TIn>(id.System ?? throw OnDemandSystem.NotRegistered(), input)));

	/// <summary>
	/// Trigger a custom observer event.
	/// </summary>
	public void EmitTrigger<TEvent>(TEvent evt) where TEvent : struct
	{
		_localCommands.Add(RentBox(new TriggerEventCommand<TEvent>(evt)));
		if (evt is IEntityTrigger trigger && trigger.EntityId != 0)
		{
			_localCommands.Add(RentBox(new EntityTriggerCommand<TEvent>(trigger.EntityId, evt, propagate: true)));
		}
	}

	public void AddChild(ulong parentId, ulong childId)
	{
		_localCommands.Add(RentBox(new AddChildCommand(
			new DeferredEntityRef(parentId),
			new DeferredEntityRef(childId))));
	}

	public void AddChild(EntityCommands parent, EntityCommands child)
	{
		_localCommands.Add(RentBox(new AddChildCommand(parent.ToDeferredRef(), child.ToDeferredRef())));
	}

	public void AddChild(EntityCommands parent, ulong childId)
	{
		_localCommands.Add(RentBox(new AddChildCommand(parent.ToDeferredRef(), new DeferredEntityRef(childId))));
	}

	public void AddChild(ulong parentId, EntityCommands child)
	{
		_localCommands.Add(RentBox(new AddChildCommand(new DeferredEntityRef(parentId), child.ToDeferredRef())));
	}

	public void AddChildren(EntityCommands parent, ReadOnlySpan<ulong> childIds)
	{
		if (childIds.IsEmpty) return;
		foreach (var childId in childIds)
			AddChild(parent, childId);
	}

	public void AddChildren(ulong parentId, ReadOnlySpan<ulong> childIds)
	{
		if (childIds.IsEmpty) return;
		foreach (var childId in childIds)
			AddChild(parentId, childId);
	}

	/// <summary>
	/// Attach an existing child at a specific index under a parent.
	/// </summary>
	public void AddChild(ulong parentId, ulong childId, int index)
	{
		_localCommands.Add(new AddChildAtCommand(
			new DeferredEntityRef(parentId),
			new DeferredEntityRef(childId),
			index));
	}

	/// <summary>
	/// Detach a child from its current parent (uses relationship mapper).
	/// </summary>
	public void RemoveChild(ulong childId)
	{
		_localCommands.Add(new RemoveChildCommand(new DeferredEntityRef(childId)));
	}

	/// <summary>
	/// Attach a child under a parent in the <typeparamref name="TKind"/> relationship.
	/// </summary>
	public void AddChild<TKind>(ulong parentId, ulong childId) where TKind : struct
	{
		_localCommands.Add(RentBox(new AddTypedChildCommand<TKind>(parentId, childId)));
	}

	/// <summary>
	/// Detach a child from its parent in the <typeparamref name="TKind"/> relationship.
	/// </summary>
	public void RemoveChild<TKind>(ulong childId) where TKind : struct
	{
		_localCommands.Add(RentBox(new RemoveTypedChildCommand<TKind>(childId)));
	}

	internal ulong ResolveEntityId(in DeferredEntityRef entityRef)
	{
		return entityRef.EntityId;
	}

	/// <summary>
	/// Internal method to queue a non-component deferred command. The struct is
	/// wrapped in a pooled <see cref="BoxedCommand{T}"/> so the per-frame
	/// allocation amortizes to zero after warmup.
	/// </summary>
	internal void QueueCommand<T>(in T command) where T : struct, IDeferredCommand
	{
		_localCommands.Add(RentBox(command));
	}

	/// <summary>
	/// Internal method to queue a component-related deferred command. Uses a
	/// dedicated <see cref="BoxedComponentCommand{T}"/> so observer-ordering
	/// logic can identify component commands via the
	/// <see cref="IBoxedComponentCommand"/> marker without reflection.
	/// </summary>
	internal void QueueComponentCommand<T>(in T command) where T : struct, IComponentCommand
	{
		_localCommands.Add(RentComponentBox(command));
	}

	/// <summary>
	/// Reflection-free check if a queued entry wraps a component insertion or removal command.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool IsComponentCommand(IDeferredCommand command)
	{
		// BoxedComponentCommand<T> implements IBoxedComponentCommand;
		// BoxedCommand<T> does not. No reflection involved — direct interface check.
		return command is IBoxedComponentCommand;
	}

	/// <summary>
	/// Internal method to insert an observer command at the right position.
	/// Insert before the first pending component command so the observer is
	/// attached before any subsequent Insert/Remove command executes.
	/// </summary>
	internal void InsertObserverCommand<T>(in T command) where T : struct, IDeferredCommand
	{
		var boxed = RentBox(command);

		// Find the first component command from the end and insert before it
		int insertIndex = -1;
		for (int i = _localCommands.Count - 1; i >= 0; i--)
		{
			var cmd = _localCommands[i];
			if (IsComponentCommand(cmd))
			{
				insertIndex = i;
				break;
			}
		}

		// If no component commands, insert at current end
		if (insertIndex == -1)
			insertIndex = _localCommands.Count;

		_localCommands.Insert(insertIndex, boxed);
	}
}



/// <summary>
/// Builder for entity operations in Commands
/// </summary>
public ref struct EntityCommands
{
	private readonly Commands _commands;
	private readonly ulong _entityId;

	internal EntityCommands(Commands commands, ulong entityId)
	{
		_commands = commands;
		_entityId = entityId;
	}

	/// <summary>
	/// The entity ID
	/// </summary>
	public ulong Id => _entityId;

	/// <summary>
	/// The owning App associated with this entity's Commands. May be null if Commands
	/// has not been wired to an App (e.g. used outside the Bevy scheduler).
	/// </summary>
	internal readonly App? OwningApp => _commands.App;

	/// <summary>
	/// Add a component to the entity
	/// </summary>
	public readonly EntityCommands Insert<T>(T component) where T : struct
	{
		_commands.QueueComponentCommand(new InsertComponentCommand<T>(ToDeferredRef(), component));
		return this;
	}

	/// <summary>
	/// Add a tag component (zero-sized) to the entity
	/// </summary>
	public readonly EntityCommands Insert<T>() where T : struct
	{
		_commands.QueueComponentCommand(new InsertComponentCommand<T>(ToDeferredRef(), default));
		return this;
	}

	/// <summary>
	/// Remove a component from the entity
	/// </summary>
	public readonly EntityCommands Remove<T>() where T : struct
	{
		_commands.QueueComponentCommand(new RemoveComponentCommand<T>(ToDeferredRef()));
		return this;
	}

	/// <summary>
	/// Attach an existing entity as a child.
	/// </summary>
	public readonly EntityCommands AddChild(ulong childId)
	{
		_commands.AddChild(this, childId);
		return this;
	}

	/// <summary>
	/// Attach another entity builder as a child.
	/// </summary>
	public readonly EntityCommands AddChild(EntityCommands child)
	{
		_commands.AddChild(this, child);
		return this;
	}

	/// <summary>
	/// Attach multiple existing entities as children.
	/// </summary>
	public readonly EntityCommands AddChildren(ReadOnlySpan<ulong> childIds)
	{
		if (childIds.IsEmpty) return this;
		_commands.AddChildren(this, childIds);
		return this;
	}

	/// <summary>
	/// Attach multiple deferred children.
	/// </summary>
	internal readonly DeferredEntityRef ToDeferredRef() => new DeferredEntityRef(_entityId);

	/// <summary>
	/// Despawn the entity
	/// </summary>
	public readonly void Despawn()
	{
		_commands.QueueCommand(new DespawnEntityCommand(ToDeferredRef()));
	}

	/// <summary>
	/// Register an observer that reacts to triggers on this specific entity.
	/// The observer is kept with the entity and goes with it when it is despawned.
	/// NOTE: The observer is attached immediately before subsequent Insert/Remove commands to ensure it sees those events.
	/// </summary>
	public readonly EntityCommands Observe<TTrigger>(Action<TTrigger> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
	{
		// Insert the observer command at the front of the queue (right after Spawn if this is a spawned entity)
		// This ensures the observer is attached BEFORE any subsequent Insert/Remove commands
		_commands.InsertObserverCommand(new AttachObserverCommand<TTrigger>(ToDeferredRef(), callback, runIf));
		return this;
	}

	/// <summary>
	/// Internal method for system parameter support. Use the Observe overloads with system parameters instead.
	/// </summary>
	internal readonly EntityCommands ObserveWithWorld<TTrigger>(Action<World, TTrigger> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
	{
		_commands.InsertObserverCommand(new AttachObserverWithWorldCommand<TTrigger>(ToDeferredRef(), callback, runIf));
		return this;
	}

	/// <summary>
	/// Emit a trigger for this specific entity.
	/// The entity ID is automatically injected - just provide the event data.
	/// Set <paramref name="propagate"/> to <c>true</c> to enable bubble walk up
	/// the parent hierarchy. Default is <c>false</c> (target-only) to match
	/// Bevy's opt-in propagation semantics.
	/// </summary>
	public readonly void EmitTrigger<TEvent>(TEvent evt, bool propagate = false)
		where TEvent : struct
	{
		// Automatically wrap the event with On<TEvent> and inject the entity ID
		_commands.QueueCommand(new EntityTriggerCommand<TEvent>(_entityId, evt, propagate));
	}

}

// ============================================================================
// Deferred Command Types - Commands queued for later execution
// ============================================================================

/// <summary>
/// Base interface for deferred commands
/// </summary>
internal interface IDeferredCommand
{
	void Execute(TinyEcs.World world, Commands commands);
}

/// <summary>
/// Marker interface for component-related commands (Insert/Remove).
/// Used to identify component commands without reflection.
/// </summary>
internal interface IComponentCommand : IDeferredCommand
{
}

/// <summary>
/// Marker for boxed wrappers that can be returned to a <see cref="Commands"/> pool.
/// </summary>
internal interface IPoolableBox
{
}

/// <summary>
/// Marker for boxed wrappers around component commands (Insert/Remove). Used by
/// observer-ordering logic to identify component commands in O(1) without
/// reflection or pattern-matching on every concrete generic type.
/// </summary>
internal interface IBoxedComponentCommand
{
}

/// <summary>
/// Sealed class wrapper that holds a struct command by value. Pooled per-Commands
/// instance so the per-frame "box a struct on List&lt;IDeferredCommand&gt;.Add" path
/// allocates once per concrete generic type and then reuses the wrapper across
/// frames. Mutable Value field lets the same wrapper carry different payloads
/// over its lifetime.
/// </summary>
internal sealed class BoxedCommand<T> : IDeferredCommand, IPoolableBox where T : struct, IDeferredCommand
{
	public T Value;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Execute(TinyEcs.World world, Commands commands) => Value.Execute(world, commands);
}

/// <summary>
/// Like <see cref="BoxedCommand{T}"/> but also marks the wrapper as a component
/// command (Insert/Remove) so observer ordering can identify it cheaply.
/// </summary>
internal sealed class BoxedComponentCommand<T> : IDeferredCommand, IPoolableBox, IBoxedComponentCommand
	where T : struct, IComponentCommand
{
	public T Value;

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void Execute(TinyEcs.World world, Commands commands) => Value.Execute(world, commands);
}

/// <summary>
/// Command to insert a component on an entity
/// </summary>
internal readonly struct InsertComponentCommand<T> : IComponentCommand where T : struct
{
	private readonly DeferredEntityRef _entityRef;
	private readonly T _component;

	public InsertComponentCommand(DeferredEntityRef entityRef, T component)
	{
		_entityRef = entityRef;
		_component = component;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var entityId = commands.ResolveEntityId(_entityRef);
		world.Set(entityId, _component);
	}
}

/// <summary>
/// Command to remove a component from an entity
/// </summary>
internal readonly struct RemoveComponentCommand<T> : IComponentCommand where T : struct
{
	private readonly DeferredEntityRef _entityRef;

	public RemoveComponentCommand(DeferredEntityRef entityRef)
	{
		_entityRef = entityRef;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var entityId = commands.ResolveEntityId(_entityRef);
		world.Unset<T>(entityId);
	}
}

/// <summary>
/// Command to despawn an entity
/// </summary>
internal readonly struct DespawnEntityCommand : IDeferredCommand
{
	private readonly DeferredEntityRef _entityRef;

	public DespawnEntityCommand(DeferredEntityRef entityRef)
	{
		_entityRef = entityRef;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var entityId = commands.ResolveEntityId(_entityRef);
		if (world.Exists(entityId))
			world.Delete(entityId);
	}
}

/// <summary>
/// Command to insert a resource
/// </summary>
internal readonly struct InsertResourceCommand<T> : IDeferredCommand where T : notnull
{
	private readonly T _resource;

	public InsertResourceCommand(T resource)
	{
		_resource = resource;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var app = commands.App
			?? throw new InvalidOperationException("Commands.InsertResource requires Commands to be wired to an App.");
		app.AddResource(_resource);
	}
}

/// <summary>
/// Command to attach a child entity to a parent.
/// </summary>
internal readonly struct AddChildCommand : IDeferredCommand
{
	private readonly DeferredEntityRef _parent;
	private readonly DeferredEntityRef _child;

	public AddChildCommand(DeferredEntityRef parent, DeferredEntityRef child)
	{
		_parent = parent;
		_child = child;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var parentId = commands.ResolveEntityId(_parent);
		var childId = commands.ResolveEntityId(_child);
		world.AddChild(parentId, childId);
	}
}

/// <summary>
/// Command to attach a child at a given index.
/// </summary>
internal readonly struct AddChildAtCommand : IDeferredCommand
{
	private readonly DeferredEntityRef _parent;
	private readonly DeferredEntityRef _child;
	private readonly int _index;

	public AddChildAtCommand(DeferredEntityRef parent, DeferredEntityRef child, int index)
	{
		_parent = parent;
		_child = child;
		_index = index;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var parentId = commands.ResolveEntityId(_parent);
		var childId = commands.ResolveEntityId(_child);
		world.AddChild(parentId, childId, _index);
	}
}

/// <summary>
/// Command to detach a child from its current parent using the relationship mapper.
/// </summary>
internal readonly struct RemoveChildCommand : IDeferredCommand
{
	private readonly DeferredEntityRef _child;

	public RemoveChildCommand(DeferredEntityRef child)
	{
		_child = child;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var childId = commands.ResolveEntityId(_child);
		if (childId != 0 && world.Exists(childId))
		{
			world.RemoveChild(childId);
		}
	}
}

internal readonly struct AddTypedChildCommand<TKind>(ulong parent, ulong child) : IDeferredCommand where TKind : struct
{
	public void Execute(TinyEcs.World world, Commands commands) => world.AddChild<TKind>(parent, child);
}

internal readonly struct RemoveTypedChildCommand<TKind>(ulong child) : IDeferredCommand where TKind : struct
{
	public void Execute(TinyEcs.World world, Commands commands) => world.RemoveChild<TKind>(child);
}

/// <summary>
/// Command to trigger a custom observer event
/// </summary>
internal struct TriggerEventCommand<TEvent> : IDeferredCommand where TEvent : struct
{
	private TEvent _event;

	public TriggerEventCommand(TEvent evt)
	{
		_event = evt;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		world.EmitTriggerInner(new On<TEvent>(_event));
	}
}

/// <summary>
/// Command to trigger an entity-specific observer event.
/// Automatically wraps the event with On&lt;TEvent&gt; and injects the entity ID.
/// </summary>
internal readonly struct EntityTriggerCommand<TEvent> : IDeferredCommand
	where TEvent : struct
{
	private readonly ulong _entityId;
	private readonly TEvent _event;
	private readonly bool _propagate;

	public EntityTriggerCommand(ulong entityId, TEvent evt, bool propagate)
	{
		_entityId = entityId;
		_event = evt;
		_propagate = propagate;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var propagate = _propagate;
		// Wrap the event with On<TEvent> and inject the entity ID
		world.EmitTriggerInner(new On<TEvent>(_entityId, _event, ref propagate));
	}
}

/// <summary>
/// Command to remove a resource
/// </summary>
internal readonly struct RemoveResourceCommand : IDeferredCommand
{
	private readonly Type _resourceType;

	public RemoveResourceCommand(Type resourceType)
	{
		_resourceType = resourceType;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var app = commands.App
			?? throw new InvalidOperationException("Commands.RemoveResource requires Commands to be wired to an App.");
		app.RemoveResourceByType(_resourceType);
	}
}

/// <summary>
/// Command to attach an entity-specific observer to an entity.
/// They are kept beside the world, by entity: no component of it.
/// </summary>
internal readonly struct AttachObserverCommand<TTrigger> : IDeferredCommand
	where TTrigger : ITrigger
{
	private readonly DeferredEntityRef _entityRef;
	private readonly Action<TTrigger> _callback;
	private readonly Func<World, bool>? _runIf;

	public AttachObserverCommand(DeferredEntityRef entityRef, Action<TTrigger> callback, Func<World, bool>? runIf)
	{
		_entityRef = entityRef;
		_callback = callback;
		_runIf = runIf;
	}

	public void Execute(TinyEcs.World world, Commands commands)
	{
		var entityId = commands.ResolveEntityId(_entityRef);

		// Auto-register component types
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var state = world.GetObserverState();

		if (!state.EntityObservers.TryGetValue(entityId, out var observers))
		{
			observers = new List<IObserver>();
			state.EntityObservers[entityId] = observers;
		}

		// Add the callback to this entity's typed list for TTrigger.
		// Wrap to ignore the World parameter to match the typed list signature.
		var callback = _callback;
		// Wrap callback to ignore World parameter
		observers.Add(new Observer<TTrigger>((w, trigger) => callback(trigger), _runIf));
	}
}

/// <summary>
/// Command to attach an entity-specific observer with World access.
/// Used internally for system parameter support in entity observers.
/// </summary>
internal readonly struct AttachObserverWithWorldCommand<TTrigger> : IDeferredCommand
	where TTrigger : ITrigger
{
	private readonly DeferredEntityRef _entityRef;
	private readonly Action<World, TTrigger> _callback;
	private readonly Func<World, bool>? _runIf;

	public AttachObserverWithWorldCommand(DeferredEntityRef entityRef, Action<World, TTrigger> callback, Func<World, bool>? runIf)
	{
		_entityRef = entityRef;
		_callback = callback;
		_runIf = runIf;
	}

	public void Execute(World world, Commands commands)
	{
		var entityId = commands.ResolveEntityId(_entityRef);

		// Auto-register component types
#if NET9_0_OR_GREATER
		TTrigger.Register(world);
#else
		default(TTrigger).Register(world);
#endif

		var state = world.GetObserverState();

		if (!state.EntityObservers.TryGetValue(entityId, out var observers))
		{
			observers = new List<IObserver>();
			state.EntityObservers[entityId] = observers;
		}

		// Directly use the callback with World parameter
		observers.Add(new Observer<TTrigger>(_callback, _runIf));
	}
}

// ============================================================================
// Query Parameter - Typed ECS queries (standalone implementation)
// ============================================================================

/// <summary>
/// Typed query parameter for iterating entities with specific components.
/// Standalone Bevy-style query that directly uses the low-level TinyEcs.Query infrastructure.
/// </summary>
public class Query<TQueryData> : Query<TQueryData, Empty>
	where TQueryData : struct, IData<TQueryData>, IQueryComponentAccess, allows ref struct
{
	public Query() : base() { }
}

/// <summary>
/// Typed query parameter with filtering for iterating entities with specific components.
/// Standalone implementation that bypasses the Bevy.cs Query wrapper.
/// </summary>
public class Query<TQueryData, TQueryFilter> : ISystemParam
	where TQueryData : struct, IData<TQueryData>, IQueryComponentAccess, allows ref struct
	where TQueryFilter : struct, IFilter<TQueryFilter>, IQueryFilterAccess, allows ref struct
{
	private TinyEcs.Query? _lowLevelQuery;
	private TinyEcs.World? _world;
	// Per-system change-detection window (lastRun, thisRun], bevy_ecs
	// semantics. Advanced once per system run in Fetch (which only fires when
	// the system actually runs), so the window spans every tick elapsed since
	// THIS query last observed the world.
	private uint _lastRun;
	private uint _thisRun;
	private static readonly SystemParamAccess _access = BuildAccess();

	private static SystemParamAccess BuildAccess()
	{
		var access = new SystemParamAccess();

		// Add read/write access from data components
		foreach (var component in TQueryData.ReadComponents)
			access.ReadResources.Add(component);
		foreach (var component in TQueryData.WriteComponents)
			access.WriteResources.Add(component);

		// Add read/write access from filter components
		foreach (var component in TQueryFilter.ReadComponents)
			access.ReadResources.Add(component);
		foreach (var component in TQueryFilter.WriteComponents)
			access.WriteResources.Add(component);

		return access;
	}

	public void Initialize(App app)
	{
		// Initialization handled in Fetch
	}

	public void Fetch(App app)
	{
		var world = app.GetWorld();
		_world = world;
		if (_lowLevelQuery == null)
		{
			// Build query directly using QueryBuilder (no Bevy.cs dependency)
			var builder = world.QueryBuilder();
			TQueryData.Build(builder);
			TQueryFilter.Build(builder);
			_lowLevelQuery = builder.Build();
		}

		// Advance the change-detection window to (previous run, this run].
		// RunIf-skipped frames don't Fetch, so _lastRun stays put and the next
		// real run spans the gap — the system can't miss a change that landed
		// while it was gated out.
		//
		// thisRun comes from the scheduler's per-run capture, NOT from
		// world.CurrentTick: siblings in the same parallel batch bump the
		// counter concurrently, and every param of one system must share one
		// window. See SystemTicks.
		_lastRun = _thisRun;
		var thisRun = SystemTicks.Current;

		// Defensive: SystemTicks.Current is a thread-static published by the
		// enclosing run. If it reads OLDER than our own _lastRun — a stale value
		// left on this worker by whoever ran last — an EMPTY window is the safe
		// answer: letting thisRun go backwards inverts the wrapping compare in
		// ChangeTick.InWindow, which then reports every row as changed.
		// Both ages are measured from the world's authoritative tick (neither
		// value can be ahead of it), which is what separates "handed a stale
		// tick" from the legitimate "our _lastRun has simply aged out" case the
		// ClampAge below handles.
		if (ChangeTick.Age(thisRun, world.CurrentTick) > ChangeTick.Age(_lastRun, world.CurrentTick))
			thisRun = _lastRun;
		_thisRun = thisRun;

		// Wrap-around safety: a long-idle system's stored _lastRun can age past
		// MaxChangeAge, at which point the wrapping comparison flips and every
		// row reads as changed. Bevy clamps SystemMeta.last_run the same way.
		_lastRun = ChangeTick.ClampAge(_lastRun, _thisRun);
	}

	/// <summary>
	/// Access to the underlying low-level query
	/// </summary>
	public TinyEcs.Query Inner => _lowLevelQuery!;

	// ============================================================================
	// Query Methods (standalone implementation)
	// ============================================================================

	/// <summary>
	/// Returns the number of entities matching this query
	/// </summary>
	public int Count() => _lowLevelQuery!.Count();

	/// <summary>
	/// Bevy-style <c>set_if_neq</c> companion: after writing through
	/// <c>.Ref</c>, call this when the value actually changed so
	/// <c>Changed&lt;T&gt;</c> consumers (the UI relayout gate) see it. Plain
	/// <c>.Ref</c> writes never bump ticks.
	/// <para>
	/// Called from inside a system the world is deferred, so the mark is queued
	/// and applied at the stage's command flush with a FRESH tick — one greater
	/// than every system that ran in that stage. Consequences: systems in later
	/// stages see it the SAME frame, and every system (the author included) sees
	/// it exactly once, on its next run.
	/// </para>
	/// </summary>
	public void SetChanged<T>(ulong entityId) where T : struct
		=> _world!.SetChanged<T>(entityId);

	/// <summary>
	/// Checks if an entity with the given ID matches this query
	/// </summary>
	public bool Contains(ulong id)
	{
		// 0 is not an entity — it is the caller's "nothing here" sentinel (no
		// selection, no UI hit). GetIter overloads id 0 as "no id, iterate the
		// whole query", so without this guard the raw iterator reports the
		// query's FIRST row as a match and the caller acts on an entity nobody
		// picked.
		if (id == 0)
			return false;

		// No filter to ask about the row: the archetype answers.
		if (typeof(TQueryFilter) == typeof(Empty))
			return _lowLevelQuery!.Matches(id);

		var iter = GetIter(id);
		return iter.MoveNext();
	}

	/// <summary>
	/// Gets the query data for a specific entity ID
	/// </summary>
	public TQueryData Get(ulong id)
	{
		if (id == 0)
			return default;

		var iter = GetIter(id);
		var success = iter.MoveNext();
		return success ? iter.Current : default;
	}

	/// <summary>
	/// Combined Contains + Get in one lookup: true when the entity matches
	/// this query, with the row data in <paramref name="data"/>.
	/// </summary>
	public bool TryGet(ulong id, out TQueryData data)
	{
		if (id == 0)
		{
			data = default;
			return false;
		}

		var iter = GetIter(id);
		if (iter.MoveNext())
		{
			data = iter.Current;
			return true;
		}

		data = default;
		return false;
	}

	/// <summary>
	/// Gets a single entity matching this query (throws if not exactly one match)
	/// </summary>
	public TQueryData Single()
	{
		if (!TrySingle(out var value))
			throw new InvalidOperationException("'Single' is not matching any entity.");

		return value;
	}

	/// <summary>
	/// Attempts to get a single entity matching this query.
	/// </summary>
	public bool TrySingle(out TQueryData value)
	{
		var iter = GetEnumerator();

		if (!iter.MoveNext())
		{
			value = default;
			return false;
		}

		value = iter.Current;

		if (iter.MoveNext())
			throw new InvalidOperationException("'Single' matched more than one entity.");

		return true;
	}

	/// <summary>
	/// Gets an enumerator for iterating over all matching entities
	/// </summary>
	public BevyQueryIter<TQueryData, TQueryFilter> GetEnumerator() => GetIter();

	private BevyQueryIter<TQueryData, TQueryFilter> GetIter(ulong id = 0)
	{
		// Window captured in Fetch (per-system last_run .. this_run). All
		// enumerations / Contains / Get within one system run share it, so a
		// query iterated more than once per frame stays consistent.
		var rawIter = id == 0 ? _lowLevelQuery!.Iter() : _lowLevelQuery!.Iter(id);
		return new BevyQueryIter<TQueryData, TQueryFilter>(_lastRun, _thisRun, rawIter);
	}

	/// <summary>
	/// Gets the access pattern for this query (used for parallel execution scheduling)
	/// </summary>
	public SystemParamAccess GetAccess() => _access;
}

public class Single<TQueryData, TQueryFilter> : Query<TQueryData, TQueryFilter>
	where TQueryData : struct, IData<TQueryData>, IQueryComponentAccess, allows ref struct
	where TQueryFilter : struct, IFilter<TQueryFilter>, IQueryFilterAccess, allows ref struct
{
	public Single() : base() { }

	public bool TryGet(out TQueryData result)
	{
		if (base.TrySingle(out result))
		{
			return true;
		}

		return false;
	}

	public TQueryData Get() => base.Single();
}

public sealed class Single<TQueryData> : Single<TQueryData, Empty>
	where TQueryData : struct, IData<TQueryData>, IQueryComponentAccess, allows ref struct
{
}

// ============================================================================
// Query Iterator - Standalone iterator for Bevy queries
// ============================================================================

/// <summary>
/// Iterator for Bevy-style queries. Wraps QueryIterator and provides typed iteration.
/// </summary>
public ref struct BevyQueryIter<TQueryData, TQueryFilter>
	where TQueryData : struct, IData<TQueryData>, allows ref struct
	where TQueryFilter : struct, IFilter<TQueryFilter>, allows ref struct
{
	private TinyEcs.QueryIterator _iterator;
	private TQueryData _row;
	private TQueryFilter _filterIterator;

	internal BevyQueryIter(uint lastTick, uint currentTick, TinyEcs.QueryIterator iterator)
	{
		_iterator = iterator;
		_row = default;
		_filterIterator = TQueryFilter.CreateIterator(iterator);
		_filterIterator.SetTicks(lastTick, currentTick);
	}

	[UnscopedRef]
	public ref TQueryData Current
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => ref _row;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private bool MoveNextData()
	{
		if (TQueryData.TryAdvance(ref _row))
			return true;
		while (_iterator.Next())
		{
			// JIT constant per specialization, as in MoveNext.
			if (typeof(TQueryFilter) == typeof(Empty) || _filterIterator.EnterChunk(_iterator))
			{
				TQueryData.LoadChunk(ref _row, _iterator);
				return true;
			}
			_filterIterator.SkipChunk();
		}
		return false;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool MoveNext()
	{
		// JIT constant per specialization — dead-code-eliminates the filter call when no filter is used.
		if (typeof(TQueryFilter) == typeof(Empty))
			return MoveNextData();

		while (true)
		{
			if (!MoveNextData())
				return false;

			if (!_filterIterator.MoveNext())
				continue;

			return true;
		}
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly BevyQueryIter<TQueryData, TQueryFilter> GetEnumerator() => this;
}

// ============================================================================
// Parameterized System - Supports dependency injection
// ============================================================================

public class ParameterizedSystem : ISystem
{
	/// <summary>Readable "Type.Method" label of the wrapped user delegate, stamped by the adapter. Used by <see cref="SystemProfiler"/>.</summary>
	public string? Name;

	private readonly Action<TinyEcs.World> _systemFn;
	private readonly ISystemParam[] _parameters;
	// Fetch as delegates and the Commands to apply, made once: an interface call per param per frame
	// went through the runtime's interface dispatch resolver, a megamorphic call site.
	private Action<App>[] _fetch = [];
	private Commands[] _commands = [];
	private bool _initialized = false;
	private SystemParamAccess? _cachedAccess;
	private App? _app;

	public ParameterizedSystem(Action<TinyEcs.World> systemFn, params ISystemParam[] parameters)
	{
		_systemFn = systemFn;
		_parameters = parameters;
	}

	/// <summary>
	/// Attach the owning <see cref="App"/> to this system. The app reference is
	/// passed to each parameter on <see cref="ISystemParam.Initialize"/> and
	/// <see cref="ISystemParam.Fetch"/>. Safe to call once during system
	/// registration; subsequent calls overwrite the previous app.
	/// </summary>
	internal void SetApp(App app)
	{
		_app = app;
		foreach (var param in _parameters)
			(param as IAddedParam)?.OnAdded(app);
	}

	public void Run(TinyEcs.World world)
	{
		if (_app is null)
			throw new InvalidOperationException("ParameterizedSystem has not been wired to an App. Use App.AddSystem to register it.");

		if (!_initialized)
		{
			// Initialize all parameters once
			_commands = Commands.FindIn(() =>
			{
				foreach (var param in _parameters)
					param.Initialize(_app!);
			});
			_fetch = Array.ConvertAll(_parameters, p => (Action<App>)p.Fetch);
			_initialized = true;
		}

		// Fetch latest data for all parameters
		foreach (var fetch in _fetch)
		{
			fetch(_app);
		}

		// Run the system
		_systemFn(world);

		if (KeepsCommands)
			_hasKept = _commands.Length > 0;
		else
			ApplyCommands();
	}

	/// <summary>
	/// Set while it runs beside others: applying commands runs observers, which may touch what the others do.
	/// <see cref="ApplyKept"/> does it after them.
	/// </summary>
	internal bool KeepsCommands;
	private bool _hasKept; // not after a run that threw

	internal void ApplyKept(TinyEcs.World world)
	{
		KeepsCommands = false;
		if (!_hasKept)
			return;
		_hasKept = false;
		SystemTicks.Advance(world);
		ApplyCommands();
	}

	private void ApplyCommands()
	{
		foreach (var commands in _commands)
			commands.Apply();
	}

	/// <summary>
	/// Get the combined access pattern of all parameters
	/// </summary>
	public SystemParamAccess GetAccess()
	{
		if (_cachedAccess != null)
			return _cachedAccess;

		var combinedAccess = new SystemParamAccess();
		foreach (var param in _parameters)
			combinedAccess.Add(param.GetAccess());

		_cachedAccess = combinedAccess;
		return _cachedAccess;
	}
}

// ============================================================================
// System Function Adapters - Convert functions with params to ISystem
// ============================================================================

