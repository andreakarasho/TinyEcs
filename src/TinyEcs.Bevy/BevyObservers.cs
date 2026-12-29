using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using TinyEcs;

namespace TinyEcs.Bevy;

// ============================================================================
// Observer Triggers - Events that observers can react to
// ============================================================================

public interface ITrigger
{
#if NET9_0_OR_GREATER
	static abstract void Register(TinyEcs.World world);
#else
	void Register(TinyEcs.World world);
#endif
}

/// <summary>
/// Marker interface for triggers that have an EntityId field.
/// Used for reflection-free entity ID extraction.
/// </summary>
public interface IEntityTrigger
{
	ulong EntityId { get; }
}

/// <summary>
/// Marker interface for triggers that can propagate up the parent hierarchy.
/// </summary>
public interface IPropagatingTrigger
{
	bool ShouldPropagate { get; }

	/// <summary>
	/// Enable/Disable propagation to parent entities.
	/// This can be called by observers to prevent the trigger from bubbling further.
	/// </summary>
	void Propagate(bool propagate = true);
}

// The component triggers are not records: a record's ToString and equality are compiled once per component
// type, close to a megabyte in an AOT build with a few hundred of them.

/// <summary>
/// Trigger when a component is added to an entity
/// </summary>
public struct OnAdd<T>(ulong entityId, T component) : ITrigger, IEntityTrigger
	where T : struct
{
	public ulong EntityId { get; set; } = entityId;
	public T Component { get; set; } = component;

#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
		=> world.EnableObservers<T>();
}

/// <summary>
/// Trigger when a component is inserted/updated on an entity
/// </summary>
public struct OnInsert<T>(ulong entityId, T component) : ITrigger, IEntityTrigger
	where T : struct
{
	public ulong EntityId { get; set; } = entityId;
	public T Component { get; set; } = component;

#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
		=> world.EnableObservers<T>();
}

/// <summary>
/// Trigger when a component is removed from an entity
/// </summary>
public struct OnRemove<T>(ulong entityId, T component) : ITrigger, IEntityTrigger
	where T : struct
{
	public ulong EntityId { get; set; } = entityId;
	public T Component { get; set; } = component;

#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
		=> world.EnableObservers<T>();
}

/// <summary>
/// Trigger when a component's value is about to go: overwritten by another insert, removed, or lost
/// with its entity (bevy_ecs's <c>Replace</c>). Carries the OLD value, and comes before the
/// <see cref="OnInsert{T}"/> of the new one or the <see cref="OnRemove{T}"/>, so an index kept by
/// OnInsert + OnReplace never holds a stale key. An in-place <c>.Ref</c> write does not fire it. For an
/// overwrite it is delivered with the observer flush, when the entity may already be gone.
/// </summary>
public struct OnReplace<T>(ulong entityId, T component) : ITrigger, IEntityTrigger
	where T : struct
{
	public ulong EntityId { get; set; } = entityId;
	public T Component { get; set; } = component;

#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
		=> world.EnableReplace<T>();
}

/// <summary>
/// Trigger when an entity is spawned
/// </summary>
public record struct OnSpawn(ulong EntityId) : ITrigger, IEntityTrigger
{
#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
	{
	}
}

/// <summary>
/// Trigger when an entity is despawned
/// </summary>
public record struct OnDespawn(ulong EntityId) : ITrigger, IEntityTrigger
{
#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
	{
	}
}

/// <summary>
/// Trigger when a custom event is fired via Commands.Trigger.
/// Can be used for both global events (EntityId = 0) and entity-specific events.
/// </summary>
public unsafe struct On<TEvent> : ITrigger, IEntityTrigger, IPropagatingTrigger
	where TEvent : struct
{
	private bool* _propagate;

	internal On(ulong entity, TEvent ev, ref bool propagate)
	{
		EntityId = entity;
		Event = ev;
		_propagate = (bool*)Unsafe.AsPointer(ref propagate);
	}

	/// <summary>
	/// Create a global event (not tied to a specific entity)
	/// </summary>
	internal On(TEvent evt) : this(0, evt, ref Unsafe.NullRef<bool>()) { }

	public ulong EntityId { get; }
	public TEvent Event { get; }
	public readonly bool ShouldPropagate => _propagate != null && *_propagate;



#if NET9_0_OR_GREATER
	public static void Register(TinyEcs.World world)
#else
	public readonly void Register(TinyEcs.World world)
#endif
	{
		// Custom events don't require registration.
	}

	/// <summary>
	/// Whether the trigger goes on to the parent of the entity whose observers run now. There only the observers tied to
	/// that parent run: global ones ran once, for <see cref="EntityId"/>, before the first of them.
	/// </summary>
	public void Propagate(bool propagate = true)
	{
		if (_propagate != null)
			*_propagate = propagate;
	}
}

// ============================================================================
// Observer System - React to entity/component changes
// ============================================================================

/// <summary>
/// Observer that reacts to triggers
/// </summary>
public interface IObserver
{
	void Execute(TinyEcs.World world, ITrigger trigger);
	Type TriggerType { get; }
}

/// <summary>
/// Typed observer for specific trigger.
/// For propagating triggers, receives trigger by reference so observers can stop propagation.
/// </summary>
public class Observer<TTrigger> : IObserver
	where TTrigger : ITrigger
{
	private readonly Action<World, TTrigger> _callback;
	private readonly Func<World, bool>? _runIf;

	public Type TriggerType => typeof(TTrigger);

	public Observer(Action<World, TTrigger> callback, Func<World, bool>? runIf = null)
	{
		_callback = callback;
		_runIf = runIf;
	}

	public void Execute(TinyEcs.World world, ITrigger trigger)
	{
		world.BeginDeferred();
		try
		{
			if (_runIf is null || _runIf(world))
				_callback(world, (TTrigger)trigger);
		}
		catch (Exception e)
		{
			if (!world.HandleError("observer of " + typeof(TTrigger), e))
				throw;
		}
		finally
		{
			world.EndDeferred();
		}
	}
}

// ============================================================================
// Component Handlers - Type-safe handlers for component changes (no reflection!)
// ============================================================================

/// <summary>
/// Handler for component change events
/// </summary>
internal interface IComponentHandler
{
	void HandleSet(TinyEcs.World world, ulong entityId);
	void HandleAdd(TinyEcs.World world, ulong entityId);
	void HandleUnset(TinyEcs.World world, ulong entityId);
	/// <summary>An <see cref="OnReplace{T}"/> observer exists: only then the old values are kept.</summary>
	bool WatchesReplace { get; set; }
	object ReadBoxed(TinyEcs.World world, ulong entityId);
	void HandleReplace(TinyEcs.World world, ulong entityId, object old);
}

/// <summary>
/// Typed component handler for specific component type
/// </summary>
internal class ComponentHandler<T> : IComponentHandler where T : struct
{
	// A zero-size tag has no column to read: its triggers carry default(T).
	// Bevy fires hooks / observers for ZST components too, so a marker can be
	// reacted to (OnAdd<AutoFocus>, OnRemove<Checked>) like any component.
	private readonly bool _isTag;

	public ComponentHandler(bool isTag) => _isTag = isTag;

	public bool WatchesReplace { get; set; }

	private T Read(TinyEcs.World world, ulong entityId)
		=> _isTag ? default : world.Get<T>(entityId);

	public void HandleSet(TinyEcs.World world, ulong entityId)
	{
		if (!world.Has<T>(entityId))
			return;

		world.EmitTriggerInner(new OnInsert<T>(entityId, Read(world, entityId)));
	}

	public void HandleAdd(TinyEcs.World world, ulong entityId)
	{
		if (!world.Has<T>(entityId))
			return;

		world.EmitTriggerInner(new OnAdd<T>(entityId, Read(world, entityId)));
	}

	public void HandleUnset(TinyEcs.World world, ulong entityId)
	{
		// A handler before this one may have deleted it.
		if (!world.Exists(entityId) || !world.Has<T>(entityId))
			return;

		var value = Read(world, entityId);
		if (WatchesReplace)
		{
			world.EmitTriggerInner(new OnReplace<T>(entityId, value));
			// An observer may have written it, or deleted the entity.
			if (world.Exists(entityId))
				value = Read(world, entityId);
		}
		world.EmitTriggerInner(new OnRemove<T>(entityId, value));
	}

	public object ReadBoxed(TinyEcs.World world, ulong entityId) => Read(world, entityId);

	public void HandleReplace(TinyEcs.World world, ulong entityId, object old)
		=> world.EmitTriggerInner(new OnReplace<T>(entityId, (T)old));
}

// ============================================================================
// Observer Extensions
// ============================================================================

public static class ObserverExtensions
{
	// Lazy<T> ensures the state (and its one-time world-hook registration) is
	// created exactly once per world even under concurrent access. Weak-keyed: a
	// dropped, never-disposed World (every short-lived App in a test suite) must not
	// stay pinned here with all its observers — that held a suite at 11 GB.
	private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TinyEcs.World, Lazy<ObserverState>> _observerStates = new();

	/// <summary>
	/// Test hook: true if an observer state is currently registered for the world.
	/// Used to verify cleanup on world disposal.
	/// </summary>
	internal static bool HasObserverState(this TinyEcs.World world)
		=> _observerStates.TryGetValue(world, out _);

	internal static ObserverState GetObserverState(this TinyEcs.World world)
	{
		return _observerStates.GetValue(world, static w => new Lazy<ObserverState>(() =>
		{
			var state = new ObserverState();
			state.MaxComponentEntityId = w.MaxComponentId;
			RegisterWorldHooks(w, state);
			return state;
		})).Value;
	}

	/// <summary>Hands <paramref name="e"/> to the handler of <see cref="App.SetErrorHandler"/>; false when there is none, and the caller rethrows.</summary>
	internal static bool HandleError(this TinyEcs.World world, string source, Exception e)
	{
		var handler = world.GetObserverState().ErrorHandler;
		handler?.Invoke(source, e);
		return handler != null;
	}

	private static void RegisterWorldHooks(TinyEcs.World world, ObserverState state)
	{
		// Evict eagerly on dispose rather than waiting for the world to be collected.
		world.OnDisposed += static w => _observerStates.Remove(w);

		// Hook into entity creation - automatically emit OnSpawn
		world.OnEntityCreated += (w, entityId) =>
		{
			if (!state.HooksEnabled) return;

			// Skip component type entities
			if (IsComponentEntity(state, entityId)) return;

			if (!state.KeepsSpawned)
				w.EmitTriggerInner(new OnSpawn(entityId));
			else if (state.Observers.ContainsKey(typeof(OnSpawn)))
				state.Spawned.Enqueue(entityId);
		};

		// Hook into entity deletion - automatically emit OnDespawn.
		world.OnEntityDeleted += (w, entityId) =>
		{
			if (!state.HooksEnabled) return;

			// Skip component type entities
			if (IsComponentEntity(state, entityId)) return;

			w.EmitTriggerInner(new OnDespawn(entityId));
		};

		// Not earlier: the entity's own observers are told of its components (OnRemove) after OnDespawn.
		world.OnEntityRemoved += (_, entityId) => state.EntityObservers.Remove(entityId);

		// Hook into component set - queue for deferred processing
		// (OnComponentSet fires BEFORE the value is written, for both add and update)
		world.OnComponentSet += (w, entityId, componentInfo) =>
		{
			if (!state.HooksEnabled) return;

			// Skip component type entities
			if (IsComponentEntity(state, entityId)) return;

			if (state.ComponentHandlers.TryGetValue(componentInfo.ID, out var handler))
			{
				// Queue for processing after Set() completes - this fires OnInsert
				state.PendingComponentActions.Enqueue((entityId, handler, PendingComponentActionType.Set, null));
			}
		};

		// Hook into component added (first time only) - queue for deferred processing
		// (OnComponentAdded fires BEFORE the value is written, only on first add)
		world.OnComponentAdded += (w, entityId, componentInfo) =>
		{
			if (!state.HooksEnabled) return;

			// Skip component type entities
			if (IsComponentEntity(state, entityId)) return;

			if (state.ComponentHandlers.TryGetValue(componentInfo.ID, out var handler))
			{
				// Queue for processing after Set() completes - this fires OnAdd
				state.PendingComponentActions.Enqueue((entityId, handler, PendingComponentActionType.Add, null));
			}
		};

		// Hook into component unset - emit OnRemove synchronously while the
		// component value is still readable. Deferring would lose the value
		// (the archetype move that follows OnComponentUnset removes the row).
		world.OnComponentUnset += (w, entityId, componentInfo) =>
		{
			if (!state.HooksEnabled) return;

			// Skip component type entities
			if (IsComponentEntity(state, entityId)) return;

			if (state.ComponentHandlers.TryGetValue(componentInfo.ID, out var handler))
			{
				handler.HandleUnset(w, entityId);
			}
		};
	}

	/// <summary>
	/// Check if an entity ID represents a component type entity (not a game entity)
	/// </summary>
	private static bool IsComponentEntity(ObserverState state, ulong entityId)
	{
		// Component entities have IDs from 1 to World.MaxComponentId (configurable, default 256)
		// Regular game entities have IDs starting from MaxComponentId + 1
		return entityId <= state.MaxComponentEntityId;
	}

	/// <summary>
	/// Enable automatic observer triggers for a component type.
	/// Call this once per component type you want to observe.
	/// </summary>
	public static void EnableObservers<T>(this TinyEcs.World world) where T : struct
		=> EnsureHandler<T>(world);

	private static IComponentHandler EnsureHandler<T>(TinyEcs.World world) where T : struct
	{
		var state = world.GetObserverState();

		// Resolve the component id for THIS world. Component ids are per-world,
		// so the handler must be keyed by the id this world assigned to T.
		// Temporarily disable hooks to prevent spurious events during registration.
		var wasEnabled = state.HooksEnabled;
		state.HooksEnabled = false;

		var componentId = world.Entity<T>().ID;

		state.HooksEnabled = wasEnabled;

		if (!state.ComponentHandlers.TryGetValue(componentId, out var handler))
			state.ComponentHandlers[componentId] = handler = new ComponentHandler<T>(world.IsTag<T>());
		return handler;
	}

	/// <summary>Keeps <typeparamref name="T"/>'s old values for <see cref="OnReplace{T}"/>.</summary>
	internal static void EnableReplace<T>(this TinyEcs.World world) where T : struct
	{
		var state = world.GetObserverState();
		EnsureHandler<T>(world).WatchesReplace = true;

		if (state.ReplaceHooked)
			return;
		state.ReplaceHooked = true;

		// Queued like the insert that follows it, so the two arrive in order; the value is read now,
		// the insert overwrites it.
		world.OnComponentReplaced += (w, entityId, componentInfo) =>
		{
			if (!state.HooksEnabled || IsComponentEntity(state, entityId)) return;

			// A handler before this one may have deleted it or removed the component.
			if (state.ComponentHandlers.TryGetValue(componentInfo.ID, out var handler) && handler.WatchesReplace
				&& w.Exists(entityId) && w.Has(entityId, componentInfo.ID))
				state.PendingComponentActions.Enqueue((entityId, handler, PendingComponentActionType.Replace, handler.ReadBoxed(w, entityId)));
		};
	}

	/// <summary>
	/// Register an observer for a specific trigger
	/// </summary>
	public static void RegisterObserver<TTrigger>(this TinyEcs.World world, Action<World, TTrigger> callback, Func<World, bool>? runIf = null)
		where TTrigger : ITrigger
	{
		var state = world.GetObserverState();
		var triggerType = typeof(TTrigger);

		if (!state.Observers.TryGetValue(triggerType, out var observers))
		{
			observers = new List<IObserver>();
			state.Observers[triggerType] = observers;
		}

		observers.Add(new Observer<TTrigger>(callback, runIf));
	}

	public static void EmitTrigger<T>(this TinyEcs.World world, ulong entityId, T ev)
		where T : struct
	{
		var propagate = true;
		var trigger = new On<T>(entityId, ev, ref propagate);
		world.EmitTriggerInner(trigger);
	}

	/// <summary>
	/// Emit a trigger to all observers (both global and entity-specific).
	/// For propagating triggers, observers are executed synchronously so they can stop propagation mid-chain.
	/// </summary>
	public static void EmitTriggerInner<TTrigger>(this TinyEcs.World world, TTrigger trigger)
		where TTrigger : ITrigger
	{
		// No SystemTicks.Advance here, by design: a trigger fires synchronously
		// inside an enclosing scope that already took a tick (the emitting
		// system's run, or the stage's command/observer flush). Observers
		// therefore INHERIT that tick, which is what makes an OnInsert handler's
		// writes land in the same change window as the insert that caused them.
		var state = world.GetObserverState();
		var triggerType = typeof(TTrigger);

		// Fire global observers
		if (state.Observers.TryGetValue(triggerType, out var observers))
		{
			// Not foreach, here and below: one may add another, which gets the next trigger.
			var count = observers.Count;
			for (var i = 0; i < count; i++)
			{
				observers[i].Execute(world, trigger!);
			}
		}

		// Fire entity-specific observers if this trigger has an entity ID
		if (trigger is IEntityTrigger entityTrigger)
		{
			var currentEntityId = entityTrigger.EntityId;

			// Process entity hierarchy (current entity + parents if propagating)
			while (currentEntityId != 0)
			{
				// Skip if entity is dead (can happen with deferred commands)
				if (!world.Exists(currentEntityId))
					break;

				if (state.EntityObservers.TryGetValue(currentEntityId, out var entityObserversList))
				{
					var count = entityObserversList.Count;
					for (var i = 0; i < count; i++)
					{
						if (entityObserversList[i].TriggerType == triggerType)
						{
							entityObserversList[i].Execute(world, trigger);
						}
					}
				}

				// Check if propagation was stopped by any observer
				if (trigger is not IPropagatingTrigger propTrigger || !propTrigger.ShouldPropagate)
				{
					break;
				}

				// Move to parent entity, unless an observer deleted this one
				if (world.Exists(currentEntityId) && world.Has<Parent>(currentEntityId))
				{
					ref var parent = ref world.Get<Parent>(currentEntityId);
					currentEntityId = parent.Id;
				}
				else
				{
					break;
				}
			}
		}
	}

	/// <summary>Ends <see cref="ObserverState.KeepsSpawned"/>, and tells what was spawned meanwhile.</summary>
	internal static void TellSpawned(this TinyEcs.World world)
	{
		var state = world.GetObserverState();
		state.KeepsSpawned = false;
		if (state.Spawned.Count == 0)
			return;

		SystemTicks.Advance(world);
		while (state.Spawned.TryDequeue(out var entity))
			world.EmitTriggerInner(new OnSpawn(entity));
	}

	/// <summary>
	/// Process pending component set triggers. Call this after modifying components.
	/// </summary>
	public static void FlushObservers(this TinyEcs.World world)
	{
		var state = world.GetObserverState();
		if (state.PendingComponentActions.Count == 0)
			return;

		// The flush is its own scheduling unit (like the deferred-command
		// merge): give it a fresh tick so writes made by observer handlers land
		// after every system of the stage, and publish it so system params used
		// by the handlers get a coherent window.
		SystemTicks.Advance(world);

		while (state.PendingComponentActions.TryDequeue(out var pending))
		{
			var (entityId, handler, action, old) = pending;

			// Of a deleted entity too: its old value is still gone from any index.
			if (action == PendingComponentActionType.Replace)
			{
				handler.HandleReplace(world, entityId, old!);
				continue;
			}

			if (!world.Exists(entityId))
			{
				// Entity was deleted between enqueue and flush - skip
				continue;
			}

			switch (action)
			{
				case PendingComponentActionType.Set:
					handler.HandleSet(world, entityId);
					break;
				case PendingComponentActionType.Add:
					handler.HandleAdd(world, entityId);
					break;
			}

		}
	}
}

internal enum PendingComponentActionType
{
	Set,
	Add,
	Replace
}

internal class ObserverState
{
	public Dictionary<Type, List<IObserver>> Observers { get; } = new();
	public Dictionary<ulong, List<IObserver>> EntityObservers { get; } = new();
	public Dictionary<ulong, IComponentHandler> ComponentHandlers { get; } = new();
	public Queue<(ulong EntityId, IComponentHandler Handler, PendingComponentActionType Action, object? Old)> PendingComponentActions { get; } = new();
	/// <summary>Systems run beside each other: an <see cref="OnSpawn"/> observer may touch what one of them does, and waits until they ended.</summary>
	public bool KeepsSpawned { get; set; }
	public Queue<ulong> Spawned { get; } = new();
	public bool HooksEnabled { get; set; } = true;
	public Action<string, Exception>? ErrorHandler { get; set; }
	public bool ReplaceHooked { get; set; }
	public ulong MaxComponentEntityId { get; set; } // Component entities have IDs <= this value
}
