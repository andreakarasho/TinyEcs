namespace TinyEcs.Bevy;

/// <summary>
/// Component: how much of each morph target of a mesh is shown, by the number of the target. Animations write it, and the renderer reads it.
/// One value may be given to many entities: each gets weights of its own when the observers of its insertion run, at the end of the stage, or
/// in <see cref="Stage.PostUpdate"/> when it was written in place: after that system has run they share it until the next frame. The first of them
/// keeps those behind the value, and others get a copy of them as they are then: for entities that are spawned later, make a new value. Make one
/// for each <see cref="App"/> too: entities of two of them that got the same value share it.
/// </summary>
/// <remarks>
/// Use <see cref="Data{T0}"/> in a query to change weights, and <see cref="View{T0}"/> only to look: they are behind a reference, so the
/// compiler lets a view change them too, and two systems with views may run at the same time.
/// </remarks>
public struct MorphWeights : IHasEntityState
{
	private sealed class WeightsState(float[] weights) : EntityState
	{
		public readonly float[] Weights = weights;

		public override EntityState Copy() => new WeightsState([.. Weights]);
	}

	private WeightsState? _state;

	/// <summary>Weights that begin as a copy of these. How many there are does not change.</summary>
	/// <param name="weights">0 is the resting mesh, 1 the whole target; below 0 and above 1 exaggerate. One that is not finite counts as 0 when it is drawn.</param>
	public MorphWeights(params ReadOnlySpan<float> weights) => _state = new(weights.ToArray());

	EntityState? IHasEntityState.State
	{
		readonly get => _state;
		set => _state = (WeightsState?)value;
	}

	/// <summary>All of them, to read and to write. The default has none.</summary>
	public readonly Span<float> Weights => _state?.Weights;

	/// <summary>That of one target.</summary>
	/// <exception cref="IndexOutOfRangeException">There are not so many.</exception>
	public readonly ref float this[int index] => ref Weights[index];
}

/// <summary>Gives each entity <see cref="MorphWeights"/> of its own. Added by what writes them and by what reads them, as either may be there alone.</summary>
internal struct MorphWeightsPlugin : IPlugin
{
	/// <summary>In <see cref="Stage.PostUpdate"/>: separates values that were written in place, which no observer sees.</summary>
	public static readonly SystemSet Separated = new("morph weights:separated");

	public readonly void Build(App app)
	{
		EntityStates.OwnWhenInserted<MorphWeights>(app);
		app.AddSystem((Query<Data<MorphWeights>> all) =>
		{
			foreach (var (entity, weights) in all)
				EntityStates.Own(app.GetWorld(), entity.Ref, ref weights.Ref);
		}).InStage(Stage.PostUpdate).InSet(Separated).Build();
	}
}
