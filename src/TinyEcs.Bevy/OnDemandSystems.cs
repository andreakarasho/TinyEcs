namespace TinyEcs.Bevy;

/// <summary>
/// The first parameter of a system that is run with an input (Bevy's <c>In</c>):
/// <code>SystemId&lt;int&gt; heal = app.RegisterSystem((In&lt;int&gt; amount, Query&lt;Data&lt;Health&gt;&gt; all) => ...);</code>
/// </summary>
public sealed class In<T>
{
	/// <summary>What this run was given.</summary>
	public T Value { get; internal set; } = default!;
}

/// <summary>
/// A system of <see cref="App.RegisterSystem(ISystem)"/>, for <see cref="Commands.RunSystem"/> and
/// <see cref="App.RunSystem"/>. A small value: keep it in a component, a resource or a variable.
/// </summary>
public readonly record struct SystemId
{
	internal readonly OnDemandSystem? System;

	internal SystemId(OnDemandSystem system) => System = system;
}

/// <summary>A <see cref="SystemId"/> of a system with an input: see <see cref="In{T}"/>.</summary>
public readonly record struct SystemId<TIn>
{
	internal readonly OnDemandSystem<TIn>? System;

	internal SystemId(OnDemandSystem<TIn> system) => System = system;
}

internal class OnDemandSystem(App app, SystemDescriptor descriptor)
{
	/// <summary>Null once it is unregistered.</summary>
	public App? App = app;
	public readonly SystemDescriptor Descriptor = descriptor;
	/// <summary>Whether it is in the list that the profiler reports.</summary>
	public bool IsProfiled;

	/// <summary>Each time it is asked for, it takes the input that came with that.</summary>
	public virtual void TakeInput() { }

	public static InvalidOperationException NotRegistered()
		=> new("The system is not registered in this app. Its id comes from App.RegisterSystem, and is good until App.UnregisterSystem.");
}

internal sealed class OnDemandSystem<TIn>(App app, SystemDescriptor descriptor, In<TIn> input) : OnDemandSystem(app, descriptor)
{
	public readonly Queue<TIn> Inputs = new();

	public override void TakeInput() => input.Value = Inputs.Dequeue();
}

internal readonly struct RunSystemCommand(OnDemandSystem system) : IDeferredCommand
{
	public void Execute(World world, Commands commands) => commands.App!.AskFor(system);
}

internal readonly struct RunSystemWithCommand<TIn>(OnDemandSystem<TIn> system, TIn input) : IDeferredCommand
{
	public void Execute(World world, Commands commands)
	{
		system.Inputs.Enqueue(input);
		commands.App!.AskFor(system);
	}
}

public partial class App
{
	// Asked for by commands. No lock: systems with Commands never run at the same time.
	private readonly Queue<OnDemandSystem> _asked = new();
	// Those that ran while the profiler was on.
	private readonly List<OnDemandSystem> _profiledOnDemand = [];

	/// <summary>
	/// Registers a system that belongs to no stage and runs when it is asked to (bevy_ecs's <c>register_system</c>):
	/// from systems and observers with <see cref="Commands.RunSystem"/>, from outside with <see cref="RunSystem"/>. It keeps
	/// its <see cref="Local{T}"/>s and what it has seen of changes and events from run to run.
	/// </summary>
	public SystemId RegisterSystem(ISystem system) => new(new OnDemandSystem(this, DescribeOnDemand(system)));

	internal SystemId<TIn> RegisterSystem<TIn>(In<TIn> input, ISystem system, Delegate systemFn)
	{
		((ParameterizedSystem)system).Name = SystemName.Of(systemFn);
		return new(new OnDemandSystem<TIn>(this, DescribeOnDemand(system), input));
	}

	// Not Describe: Chain() goes by the last system that has a place in a stage.
	private SystemDescriptor DescribeOnDemand(ISystem system)
	{
		(system as ParameterizedSystem)?.SetApp(this);
		return new SystemDescriptor(system) { App = this };
	}

	/// <summary>Takes a system away: to run its id throws from now on. Runs already asked for do so too.</summary>
	public void UnregisterSystem(SystemId id) => Registered(id.System).App = null;

	/// <inheritdoc cref="UnregisterSystem(SystemId)"/>
	public void UnregisterSystem<TIn>(SystemId<TIn> id) => Registered(id.System).App = null;

	/// <summary>
	/// Runs a registered system now, applies its commands and runs the observers these trigger. Call it between two updates
	/// of this app: from inside one of its own systems or observers it throws, there <see cref="Commands.RunSystem"/> does it.
	/// </summary>
	public void RunSystem(SystemId id) => RunNow(Registered(id.System));

	/// <summary><see cref="RunSystem"/> with an input for the system.</summary>
	public void RunSystemWith<TIn>(SystemId<TIn> id, TIn input)
	{
		var system = Registered(id.System);
		ThrowIfRunning();
		system.Inputs.Enqueue(input);
		RunNow(system);
	}

	/// <summary>
	/// Runs a system once, without registering it, as <see cref="RunSystem"/> does (bevy_ecs's <c>run_system_once</c>). For
	/// tests and for setting up: it is made anew each time, so every component is new to it.
	/// </summary>
	public void RunSystemOnce(ISystem system) => RunNow(new OnDemandSystem(this, DescribeOnDemand(system)));

	private T Registered<T>(T? system) where T : OnDemandSystem
		=> system?.App == this ? system : throw OnDemandSystem.NotRegistered();

	private void ThrowIfRunning()
	{
		if (IsRunning)
			throw new InvalidOperationException("RunSystem cannot be called from inside its own app's update, schedules or observers. Commands.RunSystem can.");
	}

	private void RunNow(OnDemandSystem system)
	{
		ThrowIfRunning();
		var outerTick = BeginRun();
		try
		{
			AskFor(system);
			RunAskedSystems();
		}
		finally
		{
			EndRun(outerTick);
		}
	}

	internal void AskFor(OnDemandSystem system) => _asked.Enqueue(system);

	/// <summary>Where commands have just been applied: runs the systems they asked for, and those that these ask for.</summary>
	internal void RunAskedSystems()
	{
		if (_asked.Count == 0)
			return;

		_world.FlushObservers();
		while (_asked.TryDequeue(out var system))
		{
			system.TakeInput();
			if (system.App != this)
			{
				var error = OnDemandSystem.NotRegistered();
				if (!_world.HandleError(system.Descriptor.ProfName, error))
					throw error;
				continue;
			}
			if (!system.IsProfiled && Profiler is { Enabled: true })
			{
				system.IsProfiled = true;
				_profiledOnDemand.Add(system);
			}

			// What was sent before it was asked for, as at the start of a stage.
			foreach (var channel in EventChannels())
				channel.Publish();
			_world.BeginDeferred();
			try
			{
				system.Descriptor.RunProfiled(_world);
			}
			finally
			{
				SystemTicks.Advance(_world);
				_world.EndDeferred();
			}
			_world.FlushObservers();
		}
	}
}
