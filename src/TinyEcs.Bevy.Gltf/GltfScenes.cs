using System.Text.Json.Serialization;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Scene;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// Names a part of a model for an <see cref="AssetServer"/>: <c>server.Load&lt;Mesh&gt;(GltfAssetLabel.Primitive(0, 0).FromAsset("tree.glb"))</c>, which is "tree.glb#Mesh0/Primitive0".
/// </summary>
public readonly struct GltfAssetLabel
{
	private readonly string _label;

	private GltfAssetLabel(string label) => _label = label;

	/// <summary>A <see cref="GltfScene"/>, for a <see cref="GltfSceneRoot"/>.</summary>
	public static GltfAssetLabel Scene(int index) => new($"Scene{index}");
	/// <summary>A <see cref="Render.Mesh"/>.</summary>
	public static GltfAssetLabel Primitive(int mesh, int primitive) => new($"Mesh{mesh}/Primitive{primitive}");
	/// <summary>A <see cref="StandardMaterial"/>.</summary>
	public static GltfAssetLabel Material(int index) => new($"Material{index}");
	/// <summary>The <see cref="StandardMaterial"/> of what names none. A file in which all name one does not have it.</summary>
	public static GltfAssetLabel DefaultMaterial => new("DefaultMaterial");
	/// <summary>An <see cref="Image"/>. Only when a material of the file shows it. One that is used as colour and as data is what it was used as first.</summary>
	public static GltfAssetLabel Texture(int index) => new($"Texture{index}");
	/// <summary>An <see cref="AnimationClip"/>.</summary>
	public static GltfAssetLabel Animation(int index) => new($"Animation{index}");

	/// <summary>The path of the part, for <see cref="AssetServer.Load{T}(string, AssetGroup)"/>.</summary>
	/// <param name="path">Of the file.</param>
	public string FromAsset(string path) => $"{path}#{_label}";

	/// <summary>The label, without '#'.</summary>
	public override string ToString() => _label;
}

/// <summary>
/// Component: spawns a scene of a model below its entity once that is loaded: <c>server.Load&lt;GltfScene&gt;("tree.glb#Scene0")</c>. Another scene replaces what was spawned, and so does the same one when
/// its file was read again. Despawn the entity to be rid of it; when only this component is removed, all stays. It needs a <see cref="GltfPlugin"/>, added before.
/// </summary>
/// <remarks>
/// For a model with animations the entity gets the <see cref="AnimationGraphHandle"/> and an <see cref="AnimationPlayer"/>, but keeps those that you gave it. The player goes on when the file was read again.
/// </remarks>
public struct GltfSceneRoot
{
	/// <summary>What to spawn.</summary>
	public Handle<GltfScene> Scene;
}

/// <summary>Lets a <see cref="DynamicWorld"/> have the components of models.</summary>
public static class GltfTypes
{
	/// <summary>
	/// Registers what <see cref="PbrTypes.RegisterPbrTypes"/> does, and the <see cref="GltfSceneRoot"/>. What that has spawned is not saved with it, as its file brings it again. To load such a scene
	/// the app needs a <see cref="GltfPlugin"/>.
	/// </summary>
	public static App RegisterGltfTypes(this App app)
	{
		app.RegisterPbrTypes().RegisterAssetType<GltfScene>().RegisterType(nameof(GltfSceneRoot), GltfSceneJson.Default.GltfSceneRoot);
		app.RegisterType("GltfSceneInstance", GltfSceneJson.Default.GltfSceneState, (state, map) =>
		{
			state.Entities = [.. (state.Entities ?? []).Select(map)];
			return state;
		});
		var (world, registry) = (app.GetWorld(), app.GetResource<TypeRegistry>());
		registry.AddRoot<GltfSceneRoot, GltfSceneState>(nameof(GltfSceneRoot.Scene), entity => world.Get<GltfSceneState>(entity) is { Entities: { } entities } state
			? new(entities, state.Path, world.Has<GltfSceneRoot>(entity) && world.Get<GltfSceneRoot>(entity).Scene == state.Scene && registry.PathOf(state.Scene) is not null)
			: null, entities => new() { Entities = entities });
		return app;
	}
}

[JsonSerializable(typeof(GltfSceneRoot))]
[JsonSerializable(typeof(GltfSceneState))]
internal sealed partial class GltfSceneJson : JsonSerializerContext;

/// <summary>Component: what a <see cref="GltfSceneRoot"/> has spawned. In a file, as "GltfSceneInstance", it has the nodes that were saved with the root, as no file brings them.</summary>
internal struct GltfSceneState
{
	[JsonIgnore] public GltfScene? Spawned;
	/// <summary>What named that, and its path, if it had one. The server forgets that when the file is unloaded.</summary>
	[JsonIgnore] public Handle<GltfScene> Scene;
	[JsonIgnore] public string? Path;
	/// <summary>The one it has given to the entity, if any.</summary>
	[JsonIgnore] public Handle<AnimationGraph>? Graph;
	public ulong[]? Entities;
}

internal static class GltfScenes
{
	/// <summary>Adds an asset, as a part of a file when a server loads that.</summary>
	public static Handle<T> Add<T>(this Assets<T> assets, LoadContext? context, string label, T asset) where T : notnull
		=> context is null ? assets.Add(asset) : context.AddLabeledAsset(label, asset);

	/// <summary>Every root every frame: a write through .Ref leaves no mark, and there are few.</summary>
	public static void Spawn(World world, Query<Data<Read<GltfSceneRoot>, GltfSceneState>> roots, Assets<GltfScene> scenes, AssetServer server, Commands commands)
	{
		// Made when something is replaced.
		List<ulong>? replaced = null;
		foreach (var (entity, root, state) in roots)
		{
			if (!scenes.TryGet(root.Ref.Value.Scene, out var scene) || ReferenceEquals(scene, state.Ref.Spawned))
				continue;
			(state.Ref.Spawned, state.Ref.Scene, state.Ref.Path) = (scene, root.Ref.Value.Scene, server.GetPath(root.Ref.Value.Scene));
			(replaced ??= []).AddRange(state.Ref.Entities ?? []);
			var (model, index) = scene.Place;
			var below = commands.Entity(entity.Ref);
			if (model.AnimationGraph is { } graph)
			{
				// One that the game has given stays; that of the model before goes, and its player with it.
				var hasGraph = world.Has<AnimationGraphHandle>(entity.Ref);
				var isOther = hasGraph && state.Ref.Graph != graph && world.Get<AnimationGraphHandle>(entity.Ref).Graph == state.Ref.Graph;
				if (!hasGraph || isOther)
				{
					below.Insert(new AnimationGraphHandle { Graph = graph });
					state.Ref.Graph = graph;
				}
				if (!world.Has<AnimationPlayer>(entity.Ref) || isOther)
					below.Insert(new AnimationPlayer());
			}
			state.Ref.Entities = model.SpawnBelow(commands, below, index);
		}
		// Last, so that what a root below one of them has spawned just now goes with it.
		if (replaced is null)
			return;
		foreach (var old in replaced)
			commands.Entity(old).Despawn();
	}
}
