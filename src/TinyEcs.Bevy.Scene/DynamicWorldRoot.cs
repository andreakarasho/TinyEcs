namespace TinyEcs.Bevy.Scene;

/// <summary>
/// Component: spawns a <see cref="DynamicWorld"/> below its entity once that is loaded, in <see cref="WorldSerializationPlugin.SpawnScene"/>, and gives the entity a <see cref="WorldInstance"/>.
/// Another handle replaces what was spawned. Despawn the entity to be rid of it; when only this component is removed, all stays.
/// </summary>
public struct DynamicWorldRoot
{
	/// <summary>What to spawn: <c>server.Value.Load&lt;DynamicWorld&gt;("house.scn")</c>.</summary>
	public Handle<DynamicWorld> World;
}

/// <summary>Component: what a <see cref="DynamicWorldRoot"/> has spawned. An observer of <see cref="OnInsert{T}"/> for it runs when all of that is there.</summary>
public readonly struct WorldInstance
{
	internal readonly Handle<DynamicWorld> World;

	internal WorldInstance(Handle<DynamicWorld> world, IReadOnlyDictionary<int, ulong> entities) => (World, Entities) = (world, entities);

	/// <summary>The entities, by their ids in the file. Some may be gone since.</summary>
	public IReadOnlyDictionary<int, ulong> Entities { get; }
}

/// <summary>Loads files into <see cref="Assets{T}"/> of <see cref="DynamicWorld"/>, ".scn" and ".json", and spawns them where a <see cref="DynamicWorldRoot"/> is.</summary>
public struct WorldSerializationPlugin : IPlugin
{
	/// <summary>Between <see cref="Stage.Update"/> and <see cref="Stage.PostUpdate"/>: so what is spawned is placed and drawn in the same frame.</summary>
	public static readonly Stage SpawnScene = Stage.Custom("SpawnScene");

	/// <summary>The most bytes that a file or a text may have; null for 64 MiB.</summary>
	public int? MaxFileSize;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		if (MaxFileSize is { } most)
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most, nameof(MaxFileSize));
		var registry = TypeRegistry.Of(app);
		registry.MaxFileSize = MaxFileSize ?? TypeRegistry.DefaultMaxFileSize;
		app.RegisterAssetLoader(path => DynamicWorld.FromFile(path, registry), "scn", "json");
		app.RequireComponent<DynamicWorldRoot, Transform>(() => new Transform());
		app.AddStage(SpawnScene).After(Stage.Update).Before(Stage.PostUpdate);
		app.AddSystem((
			Query<Data<Read<DynamicWorldRoot>, Read<WorldInstance>>, Optional<WorldInstance>> roots,
			Res<Assets<DynamicWorld>> worlds,
			Commands commands,
			Local<Dictionary<ulong, Handle<DynamicWorld>>> failed) => Spawn(app, roots, worlds.Value, commands, failed.Value))
			.InStage(SpawnScene).Build();
	}

	// Every root every frame: a write through .Ref leaves no mark, and there are few.
	private static void Spawn(App app, Query<Data<Read<DynamicWorldRoot>, Read<WorldInstance>>, Optional<WorldInstance>> roots, Assets<DynamicWorld> worlds, Commands commands,
		Dictionary<ulong, Handle<DynamicWorld>> failed)
	{
		foreach (var (entity, root, instance) in roots)
		{
			var (id, handle) = (entity.Ref, root.Ref.Value.World);
			if (instance.IsValid() && instance.Ref.Value.World == handle || !worlds.TryGet(handle, out var world) || failed.TryGetValue(id, out var bad) && bad == handle)
				continue;
			try
			{
				if (IsBelow(app.GetWorld(), id, handle))
					throw new InvalidDataException("It is not spawned inside of itself.");
				var entities = world.WriteToWorld(commands, id);
				if (instance.IsValid())
				{
					foreach (var old in instance.Ref.Value.Entities.Values)
						commands.Entity(old).Despawn();
				}
				commands.Entity(id).Insert(new WorldInstance(handle, entities));
				failed.Remove(id);
			}
			catch (InvalidDataException e)
			{
				failed[id] = handle;
				var name = app.GetResource<AssetServer>().GetPath(handle) ?? $"The {nameof(DynamicWorld)}";
				app.ReportError(nameof(DynamicWorldRoot), new InvalidDataException($"{name} could not be spawned: {e.Message}", e));
			}
		}
	}

	// A file that names itself, or another one that names it, would never end.
	private static bool IsBelow(World world, ulong entity, Handle<DynamicWorld> handle)
	{
		for (var above = world.GetParent(entity); above != 0; above = world.GetParent(above))
		{
			if (world.Has<DynamicWorldRoot>(above) && world.Get<DynamicWorldRoot>(above).World == handle)
				return true;
		}
		return false;
	}
}
