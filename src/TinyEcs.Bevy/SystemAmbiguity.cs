namespace TinyEcs.Bevy;

/// <summary>
/// Two systems of one schedule (a stage, or an OnEnter / OnExit batch) that touch the same data, one of
/// them writing, with no order between them. See <see cref="App.FindAmbiguities"/>.
/// </summary>
/// <param name="Conflicts">The components and resources at stake; only the <see cref="TinyEcs.World"/>
/// when one of the two can touch anything.</param>
public sealed record SystemAmbiguity(string Schedule, string First, string Second, IReadOnlyList<Type> Conflicts)
{
	public override string ToString()
		=> $"{Schedule}: {First} and {Second}, on {string.Join(", ", Conflicts.Select(Name))}";

	/// <summary>For messages: <c>Assets&lt;Image&gt;</c>, not <c>Assets`1</c>.</summary>
	internal static string Name(Type type) => type.IsGenericType
		? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
		: type.Name;
}

public partial class App
{
	/// <summary>
	/// The pairs of systems whose order is an accident of the declaration order (bevy_ecs's ambiguity
	/// detection), each in the order it runs today. For tests and diagnostics: call it once everything is
	/// added. An <c>After</c>, <c>Before</c>, <c>Chain</c> or set order, even through other systems,
	/// settles a pair; so does reading with <see cref="View{T0}"/> what both only read.
	/// <para>
	/// Not reported: two systems that only share <see cref="Commands"/> or an event (a reader reads the
	/// events of the stages before, whatever the order), and what a run condition reads.
	/// Reported though harmless: two queries on the same component that no entity can both match.
	/// </para>
	/// </summary>
	public IReadOnlyList<SystemAmbiguity> FindAmbiguities()
	{
		BuildExecutionOrder();

		var found = new List<SystemAmbiguity>();
		foreach (var (stage, runtime) in _stageRuntimes)
		{
			if (runtime.Sorted is { } sorted)
				FindAmbiguities(stage.Name, sorted, found);
		}
		foreach (var ((_, state), systems) in _onEnterSystems)
			FindAmbiguities($"OnEnter({state})", systems, found);
		foreach (var ((_, state), systems) in _onExitSystems)
			FindAmbiguities($"OnExit({state})", systems, found);
		return found;
	}

	private static void FindAmbiguities(string schedule, List<SystemDescriptor> sorted, List<SystemAmbiguity> found)
	{
		var index = new Dictionary<SystemDescriptor, int>();
		// Every system that runs before the key by order, directly or not. The list is sorted, so the
		// predecessors' own sets are complete when a system asks for them.
		var ancestors = new HashSet<int>[sorted.Count];
		for (var i = 0; i < sorted.Count; i++)
		{
			index[sorted[i]] = i;
			ancestors[i] = new HashSet<int>();
			foreach (var before in sorted[i].BeforeSystems)
			{
				if (!index.TryGetValue(before, out var b))
					continue;
				ancestors[i].Add(b);
				ancestors[i].UnionWith(ancestors[b]);
			}

			for (var j = 0; j < i; j++)
			{
				if (ancestors[i].Contains(j) || sorted[i].System is ApplyDeferred || sorted[j].System is ApplyDeferred)
					continue;
				var conflicts = Conflicts(sorted[j], sorted[i]);
				if (conflicts.Count > 0)
					found.Add(new SystemAmbiguity(schedule, sorted[j].ProfName, sorted[i].ProfName, conflicts));
			}
		}
	}

	private static List<Type> Conflicts(SystemDescriptor a, SystemDescriptor b)
	{
		if (a.System is not ParameterizedSystem first || b.System is not ParameterizedSystem second)
			return [typeof(TinyEcs.World)];

		SystemParamAccess x = first.GetAccess(), y = second.GetAccess();
		var conflicts = new HashSet<Type>(x.WriteResources);
		conflicts.IntersectWith(y.ReadResources.Union(y.WriteResources));
		conflicts.UnionWith(y.WriteResources.Intersect(x.ReadResources));
		conflicts.Remove(typeof(Commands));
		conflicts.RemoveWhere(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(EventChannel<>));
		return conflicts.ToList();
	}
}
