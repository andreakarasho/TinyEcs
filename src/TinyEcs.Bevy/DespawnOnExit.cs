namespace TinyEcs.Bevy;

/// <summary>
/// Despawns its entity, with its children, when <typeparamref name="TState"/> leaves
/// <see cref="State"/> (bevy_state's <c>DespawnOnExit</c>). It happens after the state's OnExit
/// systems, which still see the entity, and before the next state's OnEnter ones.
/// </summary>
public struct DespawnOnExit<TState> where TState : struct, Enum
{
	public TState State;

	public DespawnOnExit(TState state) => State = state;

	internal static void Despawn(TinyEcs.World world, TState exited)
	{
		world.BeginDeferred();
		try
		{
			foreach (var (entity, scope) in world.Query<Data<DespawnOnExit<TState>>>())
			{
				if (EqualityComparer<TState>.Default.Equals(scope.Ref.State, exited))
					world.Delete(entity.Ref);
			}
		}
		finally
		{
			SystemTicks.Advance(world);
			world.EndDeferred();
		}
	}
}
