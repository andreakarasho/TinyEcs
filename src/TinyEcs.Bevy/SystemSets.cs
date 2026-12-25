namespace TinyEcs.Bevy;

/// <summary>
/// A named group of systems (bevy_ecs's <c>SystemSet</c>). A system joins with
/// <see cref="ISystemConfigurator.InSet"/>; the set is ordered, nested and run-conditioned as
/// one through <see cref="App.ConfigureSets"/>. Identity is the instance: declare each set once,
/// as a <c>static readonly</c> field. The name is for diagnostics only.
/// </summary>
public sealed class SystemSet
{
	public string Name { get; }

	public SystemSet(string name) => Name = name;

	public override string ToString() => Name;
}

/// <summary>
/// A sync point (bevy_ecs's <c>ApplyDeferred</c>): applies the structural changes queued so far in
/// its stage and runs the observers they trigger, as the end of a stage does, so systems ordered
/// after it see them this stage. Always runs alone (single-threaded). Place it between the
/// systems that queue and those that must see the result:
/// <code>app.AddSystem(new ApplyDeferred()).InStage(stage).After(Producers).Before(Consumers).Build();</code>
/// TinyEcs inserts none on its own: even <c>Query.SetChanged</c> is deferred, so Bevy's automatic
/// insertion would flush at almost every ordering edge.
/// </summary>
public sealed class ApplyDeferred : ISystem
{
	internal App? App;

	public void Run(TinyEcs.World world)
	{
		// The executor advanced the tick for this run: the merge is stamped with it, after
		// every system before the sync point (the stage end does the same).
		try
		{
			world.EndDeferred();
			world.FlushObservers();
			App?.RunAskedSystems();
		}
		finally
		{
			world.BeginDeferred();
		}
	}
}

internal sealed class SetDescriptor
{
	public readonly SystemSet Set;
	public readonly List<Func<TinyEcs.World, bool>> RunConditions = new();
	public readonly HashSet<SystemSet> Parents = new();
	// Ordering against other sets: the sets this one runs after / before.
	public readonly HashSet<SystemSet> AfterSets = new();
	public readonly HashSet<SystemSet> BeforeSets = new();

	// The stage run the conditions were last evaluated in, and their result: a set's conditions
	// run at most once per stage run, so every system of the set sees the same answer.
	private long _evaluatedRun = -1;
	private bool _result;

	public SetDescriptor(SystemSet set) => Set = set;

	public bool Evaluate(TinyEcs.World world, long stageRun)
	{
		if (_evaluatedRun == stageRun)
			return _result;

		// Like a system's own conditions (SystemDescriptor.ShouldRun): a condition is a system
		// with its own change tick.
		SystemTicks.Advance(world);
		var result = true;
		try
		{
			for (var i = 0; i < RunConditions.Count; i++)
			{
				if (!RunConditions[i](world))
				{
					result = false;
					break;
				}
			}
		}
		catch (Exception e)
		{
			if (!world.HandleError(Set.Name, e))
				throw;
			result = false;
		}
		_result = result;
		_evaluatedRun = stageRun;
		return result;
	}
}

/// <summary>
/// Configures one or more <see cref="SystemSet"/>s. Every call applies to each set given to
/// <see cref="App.ConfigureSets"/>; <see cref="RunIf"/> therefore gives each set its own copy of the
/// condition (Bevy's <c>distributive_run_if</c>). For one evaluation shared by several sets, put
/// them in a parent set and condition the parent.
/// </summary>
public sealed class SetConfigurator
{
	private readonly App _app;
	private readonly SystemSet[] _sets;

	internal SetConfigurator(App app, SystemSet[] sets)
	{
		_app = app;
		_sets = sets;
	}

	/// <summary>Owning <see cref="App"/>, for the generated <c>RunIf</c> overloads.</summary>
	internal App App => _app;

	/// <summary>Every set given runs after <paramref name="other"/> (within each stage they share).</summary>
	public SetConfigurator After(SystemSet other)
	{
		foreach (var set in _sets)
			_app.GetSetDescriptor(set).AfterSets.Add(other);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	/// <summary>Every set given runs before <paramref name="other"/> (within each stage they share).</summary>
	public SetConfigurator Before(SystemSet other)
	{
		foreach (var set in _sets)
			_app.GetSetDescriptor(set).BeforeSets.Add(other);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	/// <summary>The sets given run in the order given.</summary>
	public SetConfigurator Chain()
	{
		for (var i = 1; i < _sets.Length; i++)
			_app.GetSetDescriptor(_sets[i]).AfterSets.Add(_sets[i - 1]);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	/// <summary>Nests every set given in <paramref name="parent"/>: they take its ordering and conditions.</summary>
	public SetConfigurator InSet(SystemSet parent)
	{
		foreach (var set in _sets)
			_app.GetSetDescriptor(set).Parents.Add(parent);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	/// <summary>
	/// A system of a set runs only when the condition holds. Evaluated at most once per stage run,
	/// before the set's first system, in the set's own copy (see the class summary).
	/// </summary>
	public SetConfigurator RunIf(Func<TinyEcs.World, bool> condition)
	{
		foreach (var set in _sets)
			_app.GetSetDescriptor(set).RunConditions.Add(condition);
		_app.MarkExecutionOrderDirty();
		return this;
	}

	public App Build() => _app;
}

public partial class App
{
	private readonly Dictionary<SystemSet, SetDescriptor> _sets = new();

	// Bumped before every stage run (and every OnEnter / OnExit batch): a set's conditions are
	// evaluated once per value.
	internal long StageRun;

	/// <summary>Configure ordering, nesting and run conditions of <paramref name="sets"/>.</summary>
	public SetConfigurator ConfigureSets(params SystemSet[] sets)
	{
		foreach (var set in sets)
			GetSetDescriptor(set);
		return new SetConfigurator(this, sets);
	}

	internal SetDescriptor GetSetDescriptor(SystemSet set)
	{
		if (!_sets.TryGetValue(set, out var descriptor))
			_sets[set] = descriptor = new SetDescriptor(set);
		return descriptor;
	}

	internal void MarkExecutionOrderDirty()
	{
		if (_sortedStages != null)
			_executionOrderDirty = true;
	}

	/// <summary>
	/// Resolves set membership for every system: the conditioned sets it must pass (outermost first)
	/// and, per stage, the ordering edges its sets imply. Runs before the per-stage topological sort.
	/// </summary>
	private void ResolveSets()
	{
		foreach (var (_, runtime) in _stageRuntimes)
		{
			foreach (var system in runtime.Systems)
				ResolveConditionedSets(system);
			AddSetOrderingEdges(runtime.Systems);
		}
		foreach (var systems in _onEnterSystems.Values)
			ResolveTransitionBatch(systems);
		foreach (var systems in _onExitSystems.Values)
			ResolveTransitionBatch(systems);
	}

	// An OnEnter / OnExit batch is ordered like a stage: its sets' edges, then a topological sort,
	// in place (re-sorting a sorted batch keeps it as is). Edges to systems outside it are ignored.
	private void ResolveTransitionBatch(List<SystemDescriptor> systems)
	{
		foreach (var system in systems)
			ResolveConditionedSets(system);
		AddSetOrderingEdges(systems);

		var visited = new HashSet<SystemDescriptor>();
		var visiting = new HashSet<SystemDescriptor>();
		var sorted = new List<SystemDescriptor>(systems.Count);

		void Visit(SystemDescriptor node)
		{
			if (visited.Contains(node))
				return;
			if (!visiting.Add(node))
				throw new InvalidOperationException("Circular dependency detected in system ordering");
			foreach (var before in systems)
			{
				if (node.BeforeSystems.Contains(before))
					Visit(before);
			}
			visiting.Remove(node);
			visited.Add(node);
			sorted.Add(node);
		}

		foreach (var system in systems)
			Visit(system);
		systems.Clear();
		systems.AddRange(sorted);
	}

	// Every set the system is in, its own and their ancestors, outermost first.
	private List<SystemSet> SetClosure(SystemDescriptor system)
	{
		var result = new List<SystemSet>();
		var visiting = new HashSet<SystemSet>();

		void Visit(SystemSet set)
		{
			if (result.Contains(set))
				return;
			if (!visiting.Add(set))
				throw new InvalidOperationException($"System set \"{set}\" is nested in itself.");
			if (_sets.TryGetValue(set, out var descriptor))
			{
				foreach (var parent in descriptor.Parents)
					Visit(parent);
			}
			visiting.Remove(set);
			result.Add(set);
		}

		foreach (var set in system.Sets)
			Visit(set);
		return result;
	}

	private void ResolveConditionedSets(SystemDescriptor system)
	{
		if (system.Sets.Count == 0)
		{
			system.ConditionedSets = [];
			return;
		}

		var conditioned = new List<SetDescriptor>();
		foreach (var set in SetClosure(system))
		{
			if (_sets.TryGetValue(set, out var descriptor) && descriptor.RunConditions.Count > 0)
				conditioned.Add(descriptor);
		}
		system.ConditionedSets = conditioned.ToArray();
	}

	// Turns set-level ordering (set ↔ set, system ↔ set) into system edges between the systems of
	// one stage. Sets have no systems of their own: an ordering whose other side has no system in
	// this stage adds nothing here.
	private void AddSetOrderingEdges(List<SystemDescriptor> systems)
	{
		var members = new Dictionary<SystemSet, List<SystemDescriptor>>();
		foreach (var system in systems)
		{
			if (system.Sets.Count == 0)
				continue;
			foreach (var set in SetClosure(system))
			{
				if (!members.TryGetValue(set, out var list))
					members[set] = list = new List<SystemDescriptor>();
				list.Add(system);
			}
		}

		List<SystemDescriptor> Members(SystemSet set) =>
			members.TryGetValue(set, out var list) ? list : [];

		static void Edge(SystemDescriptor first, SystemDescriptor then)
		{
			if (first == then)
				return;
			then.BeforeSystems.Add(first);
			first.AfterSystems.Add(then);
		}

		foreach (var (set, setMembers) in members)
		{
			if (!_sets.TryGetValue(set, out var descriptor))
				continue;
			foreach (var after in descriptor.AfterSets)
				foreach (var first in Members(after))
					foreach (var then in setMembers)
						Edge(first, then);
			foreach (var before in descriptor.BeforeSets)
				foreach (var then in Members(before))
					foreach (var first in setMembers)
						Edge(first, then);
		}

		foreach (var system in systems)
		{
			foreach (var after in system.AfterSets)
				foreach (var first in Members(after))
					Edge(first, system);
			foreach (var before in system.BeforeSets)
				foreach (var then in Members(before))
					Edge(system, then);
		}
	}
}
