namespace TinyEcs.Bevy;

/// <summary>A state whose being there depends on others: computed, or a sub-state.</summary>
internal abstract class DerivedState
{
	/// <summary>Runs its OnEnter and OnExit systems. Not among those of the other states, as the order matters here.</summary>
	public required IStateChangeDetector Detector { get; init; }

	/// <summary>Takes what <see cref="NextState{TState}"/> asked for in this frame. It counts in the next <see cref="Update"/>, if at all.</summary>
	public abstract void TakeQueued();

	/// <summary>Works it out anew from the states it goes by.</summary>
	public abstract void Update();
}

/// <param name="states">Of the app.</param>
/// <param name="compute">Its value, or its first one when it is free.</param>
/// <param name="free">Whether it is a sub-state.</param>
internal sealed class DerivedState<TState>(AppState states, Func<TState?> compute, bool free) : DerivedState where TState : struct, Enum
{
	private TState? _queued;

	public override void TakeQueued()
		=> _queued = states.PendingStateChanges.Remove(typeof(TState), out var next) ? ((QueuedStateTransition<TState>)next).Next : null;

	public override void Update()
	{
		var value = compute();
		if (free && value != null)
			value = _queued ?? Current ?? value;
		_queued = null;
		Store(value);
	}

	public void Set(TState value)
	{
		ThrowIfComputed();
		if (Current == null)
			throw new InvalidOperationException($"{typeof(TState).Name} is a sub-state, and is not there now: the states it depends on say when it is.");
		states.PendingStateChanges.Remove(typeof(TState));
		Store(value);
	}

	public void ThrowIfComputed()
	{
		if (!free)
			throw new InvalidOperationException($"{typeof(TState).Name} is a computed state: it changes only with the states it is computed from.");
	}

	private TState? Current => states.States.TryGetValue(typeof(TState), out var value) ? (TState)value : null;

	// PreviousStates has the value of the last frame's end, and is left alone until this one's.
	private void Store(TState? value)
	{
		if (Nullable.Equals(value, Current))
			return;
		if (value is { } state)
			states.States[typeof(TState)] = state;
		else
			states.States.TryRemove(typeof(TState), out _);
		states.StatesSet.Add(typeof(TState));
	}
}

public partial class App
{
	// In the order they were added: each after what it goes by.
	private readonly List<DerivedState> _derivedStates = [];

	/// <summary>
	/// Adds a state that is computed from another one (bevy_state's <c>ComputedStates</c>), so that systems ask one question
	/// where they would ask several:
	/// <code>app.AddComputedState&lt;InGame, Screen&gt;(screen => screen is Screen.Playing or Screen.Paused ? InGame.Yes : null);</code>
	/// With null it is not there: <see cref="HasState{TState}"/> is false. It has OnEnter and OnExit systems as others have, and
	/// nobody can set it.
	/// </summary>
	/// <param name="compute">Null for a source that is itself not there. It goes by its arguments alone.</param>
	/// <exception cref="InvalidOperationException">The app has the state already, or not yet the one it is computed from.</exception>
	public App AddComputedState<TState, TSource>(Func<TSource?, TState?> compute)
		where TState : struct, Enum where TSource : struct, Enum
		=> AddDerivedState<TState>(() => compute(Source<TSource, TState>()), false);

	/// <inheritdoc cref="AddComputedState{TState, TSource}"/>
	public App AddComputedState<TState, TSource1, TSource2>(Func<TSource1?, TSource2?, TState?> compute)
		where TState : struct, Enum where TSource1 : struct, Enum where TSource2 : struct, Enum
		=> AddDerivedState<TState>(() => compute(Source<TSource1, TState>(), Source<TSource2, TState>()), false);

	/// <inheritdoc cref="AddComputedState{TState, TSource}"/>
	public App AddComputedState<TState, TSource1, TSource2, TSource3>(Func<TSource1?, TSource2?, TSource3?, TState?> compute)
		where TState : struct, Enum where TSource1 : struct, Enum where TSource2 : struct, Enum where TSource3 : struct, Enum
		=> AddDerivedState<TState>(() => compute(Source<TSource1, TState>(), Source<TSource2, TState>(), Source<TSource3, TState>()), false);

	/// <summary>
	/// Adds a state that is there only while another one says so, and can be changed as any other meanwhile (bevy_state's
	/// <c>SubStates</c>):
	/// <code>app.AddSubState&lt;Phase, Screen&gt;(screen => screen == Screen.Playing ? Phase.Setup : null);</code>
	/// </summary>
	/// <param name="shouldExist">
	/// Null when it is not to be there, else the value it begins with; that is ignored while it is there already.
	/// Its argument is null for a source that is itself not there. It goes by its arguments alone.
	/// </param>
	/// <exception cref="InvalidOperationException">The app has the state already, or not yet the one it depends on.</exception>
	public App AddSubState<TState, TSource>(Func<TSource?, TState?> shouldExist)
		where TState : struct, Enum where TSource : struct, Enum
		=> AddDerivedState<TState>(() => shouldExist(Source<TSource, TState>()), true);

	/// <inheritdoc cref="AddSubState{TState, TSource}"/>
	public App AddSubState<TState, TSource1, TSource2>(Func<TSource1?, TSource2?, TState?> shouldExist)
		where TState : struct, Enum where TSource1 : struct, Enum where TSource2 : struct, Enum
		=> AddDerivedState<TState>(() => shouldExist(Source<TSource1, TState>(), Source<TSource2, TState>()), true);

	/// <inheritdoc cref="AddSubState{TState, TSource}"/>
	public App AddSubState<TState, TSource1, TSource2, TSource3>(Func<TSource1?, TSource2?, TSource3?, TState?> shouldExist)
		where TState : struct, Enum where TSource1 : struct, Enum where TSource2 : struct, Enum where TSource3 : struct, Enum
		=> AddDerivedState<TState>(() => shouldExist(Source<TSource1, TState>(), Source<TSource2, TState>(), Source<TSource3, TState>()), true);

	private TSource? Source<TSource, TState>() where TSource : struct, Enum where TState : struct, Enum
	{
		if (_appState.States.TryGetValue(typeof(TSource), out var state))
			return (TSource)state;
		return HasResource<State<TSource>>() ? null
			: throw new InvalidOperationException($"{typeof(TState).Name} goes by the state {typeof(TSource).Name}, which the app does not have. Add that one first.");
	}

	private App AddDerivedState<TState>(Func<TState?> compute, bool free) where TState : struct, Enum
	{
		var type = typeof(TState);
		if (HasResource<State<TState>>())
			throw new InvalidOperationException($"The app has the state {type.Name} already.");

		var state = new DerivedState<TState>(_appState, compute, free) { Detector = new StateChangeDetector<TState>(this) };
		lock (_appState.SyncRoot)
		{
			state.Update();
			_derivedStates.Add(state);
			// An OnEnter or OnExit system may have named it before.
			_registeredStateTypes.Add(type);
			_appState.StateChangeDetectors.RemoveAll(d => d is StateChangeDetector<TState>);
		}
		AddResource(new State<TState>(this));
		if (free)
			AddResource(new NextState<TState>(this));
		return this;
	}

	private DerivedState<TState>? DerivedStateOf<TState>() where TState : struct, Enum
	{
		foreach (var state in _derivedStates)
		{
			if (state is DerivedState<TState> found)
				return found;
		}
		return null;
	}

	private void UpdateDerivedStates()
	{
		foreach (var state in _derivedStates)
			state.Update();
	}
}
