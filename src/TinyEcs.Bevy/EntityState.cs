namespace TinyEcs.Bevy;

/// <summary>What is behind a component that was perhaps given to several entities: each gets one of its own.</summary>
internal abstract class EntityState
{
	/// <summary>Whose it is; 0 until an entity has it.</summary>
	public ulong Entity;

	public abstract EntityState Copy();
}

/// <summary>A component with an <see cref="EntityState"/>.</summary>
internal interface IHasEntityState
{
	EntityState? State { get; set; }
}

internal static class EntityStates
{
	/// <summary>Gives each entity its own when the component is inserted, so that a system that sees it for the first time changes that of one entity only.</summary>
	public static void OwnWhenInserted<T>(App app) where T : struct, IHasEntityState
	{
		var world = app.GetWorld();
		void OnInserted(ulong entity)
		{
			// An observer before this one may have taken it away.
			if (world.Exists(entity) && world.Has<T>(entity))
				Own(world, entity, ref world.Get<T>(entity));
		}
		// OnAdd comes first, and the game may have an observer of it. A value that replaces another has only OnInsert.
		app.AddObserver<OnAdd<T>>(trigger => OnInserted(trigger.EntityId));
		app.AddObserver<OnInsert<T>>(trigger => OnInserted(trigger.EntityId));
	}

	/// <summary>The first entity that has a state keeps it, others get a copy. When that one is gone or has another, the next takes it over.</summary>
	public static void Own<T>(World world, ulong entity, ref T component) where T : struct, IHasEntityState
	{
		if (component.State is not { } state || state.Entity == entity)
			return;
		if (world.TryGetRow(state.Entity, out var archetype, out var row) && QueryRows.Column<T>(archetype) is { IsEmpty: false } column && column[row].State == state)
			component.State = state = state.Copy();
		state.Entity = entity;
	}
}
