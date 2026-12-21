namespace TinyEcs.Bevy;

/// <summary>Components that bring others with them (bevy_ecs's required components).</summary>
public static class RequiredComponents
{
	/// <summary>
	/// Gives every entity that gets a <typeparamref name="T"/> a <typeparamref name="TRequired"/> too, when
	/// it has none (bevy_ecs's required components). Checked once the stage's commands are applied, so one
	/// inserted in the same stage, before or after, is kept. It sees only what is added after this call.
	/// </summary>
	/// <param name="make">
	/// Makes the value; without it, it is all zeros. A type with a parameterless constructor needs
	/// <c>() => new TRequired()</c>.
	/// </param>
	public static App RequireComponent<T, TRequired>(this App app, Func<TRequired>? make = null)
		where T : struct
		where TRequired : struct
	{
		var world = app.GetWorld();
		return app.AddObserver<OnAdd<T>>(added =>
		{
			// An observer before this one may have despawned it.
			if (world.Exists(added.EntityId) && !world.Has<TRequired>(added.EntityId))
				world.Set(added.EntityId, make is null ? default : make());
		});
	}
}
