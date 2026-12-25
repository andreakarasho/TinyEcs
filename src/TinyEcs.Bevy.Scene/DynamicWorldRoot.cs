using System.Text.Json.Serialization;

namespace TinyEcs.Bevy.Scene;

/// <summary>
/// Component: spawns a <see cref="DynamicWorld"/> below its entity once that is loaded, in <see cref="WorldSerializationPlugin.SpawnScene"/>, and gives the entity a <see cref="WorldInstance"/>.
/// Another handle replaces what was spawned, and so does the same file when it was read again. Inserting the component again spawns it anew. Despawn the entity to be rid of it; when only this component is removed, all stays.
/// </summary>
public struct DynamicWorldRoot
{
	/// <summary>What to spawn: <c>server.Value.Load&lt;DynamicWorld&gt;("house.scn")</c>.</summary>
	public Handle<DynamicWorld> World;
}

/// <summary>Component: what a <see cref="DynamicWorldRoot"/> has spawned. An observer of <see cref="OnInsert{T}"/> for it runs when all of that is there.</summary>
public readonly struct WorldInstance
{
	internal WorldInstance(IReadOnlyDictionary<int, ulong> entities) => Entities = entities;

	/// <summary>The entities, by their ids in the file. Some may be gone since.</summary>
	public IReadOnlyDictionary<int, ulong> Entities { get; }
}

/// <summary>
/// Component: what a <see cref="DynamicWorldRoot"/> knows of itself. Not in <see cref="WorldInstance"/>, which a game can remove. In a file, as "WorldInstance", it has the entities that were saved with
/// the root, as no file brings them: they go when the root spawns another one.
/// </summary>
internal struct RootState
{
	/// <summary>The one that was spawned last, or could not be.</summary>
	[JsonIgnore] public Handle<DynamicWorld> Tried;
	/// <summary>What that was then: another one when its file was read again.</summary>
	[JsonIgnore] public DynamicWorld? Read;
	/// <summary>The one that <see cref="Entities"/> came from.</summary>
	[JsonIgnore] public Handle<DynamicWorld> World;
	/// <summary>Its file, if it has one. The server forgets it when that is unloaded.</summary>
	[JsonIgnore] public string? Path;
	/// <summary>Those of <see cref="Entities"/> that the file makes a root, with the file that each names there.</summary>
	[JsonIgnore] public Dictionary<ulong, string>? Roots;
	public ulong[]? Entities;
}

/// <summary>Loads files into <see cref="Assets{T}"/> of <see cref="DynamicWorld"/>, ".scn" and ".json", and spawns them where a <see cref="DynamicWorldRoot"/> is.</summary>
public struct WorldSerializationPlugin : IPlugin
{
	/// <summary>Between <see cref="Stage.Update"/> and <see cref="Stage.PostUpdate"/>: so what is spawned is placed and drawn in the same frame.</summary>
	public static readonly Stage SpawnScene = Stage.Custom("SpawnScene");

	/// <summary>How many instances may be in one another.</summary>
	private const int MaxNesting = 16;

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
		app.RequireComponent<DynamicWorldRoot, RootState>();
		// Those that are there already.
		List<ulong> early = [];
		foreach (var (entity, _) in app.GetWorld().Query<Data<DynamicWorldRoot>, Without<RootState>>())
			early.Add(entity.Ref);
		foreach (var root in early)
			app.GetWorld().Set(root, new RootState());
		app.AddObserver<OnInsert<DynamicWorldRoot>>(inserted => SpawnAnew(app.GetWorld(), inserted.EntityId));
		app.AddStage(SpawnScene).After(Stage.Update).Before(Stage.PostUpdate);
		// So a root that was despawned before in the stage is gone.
		app.AddSystem(new ApplyDeferred()).InStage(SpawnScene).Build();
		app.AddSystem((Query<Data<Read<DynamicWorldRoot>, RootState>> roots, Res<Assets<DynamicWorld>> worlds, Commands commands) => Spawn(app, roots, worlds.Value, commands))
			.InStage(SpawnScene).Chain().Build();
	}

	/// <summary>Lets a root replace what it has spawned, in the next <see cref="SpawnScene"/>, also by the same.</summary>
	internal static void SpawnAnew(World world, ulong root)
	{
		if (world.Exists(root) && world.Has<RootState>(root))
			world.Get<RootState>(root).Tried = default;
	}

	// Every root every frame: a write through .Ref leaves no mark, and there are few.
	private static void Spawn(App app, Query<Data<Read<DynamicWorldRoot>, RootState>> roots, Assets<DynamicWorld> worlds, Commands commands)
	{
		foreach (var (entity, root, statePtr) in roots)
		{
			var (id, handle) = (entity.Ref, root.Ref.Value.World);
			ref var state = ref statePtr.Ref;
			if (!worlds.TryGet(handle, out var world) || (state.Tried == handle && state.Read == world))
				continue;
			(state.Tried, state.Read) = (handle, world);
			try
			{
				CheckNesting(app.GetWorld(), id, handle);
				var entities = world.WriteToWorld(commands, id);
				commands.Entity(id).Insert(new WorldInstance(entities));
				// Last, as a file may name the root itself here.
				foreach (var old in state.Entities ?? [])
					commands.Entity(old).Despawn();
				state = new() { Tried = handle, Read = world, World = handle, Path = app.GetResource<TypeRegistry>().PathOf(handle), Entities = [.. entities.Values], Roots = world.RootsIn(entities) };
			}
			catch (InvalidDataException e)
			{
				var name = app.GetResource<AssetServer>().GetPath(handle) ?? $"The {nameof(DynamicWorld)}";
				app.ReportError(nameof(DynamicWorldRoot), new InvalidDataException($"{name} could not be spawned: {e.Message}", e));
			}
		}
	}

	// A file that names itself, or another one that names it, would never end.
	private static void CheckNesting(World world, ulong entity, Handle<DynamicWorld> handle)
	{
		var count = 0;
		for (var above = world.GetParent(entity); above != 0; above = world.GetParent(above))
		{
			if (!world.Has<RootState>(above))
				continue;
			if (world.Get<RootState>(above).World == handle)
				throw new InvalidDataException("It is not spawned inside of itself.");
			if (++count == MaxNesting)
				throw new InvalidDataException($"It is in {MaxNesting} others, one in the other, and more are not spawned.");
		}
	}
}
