using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// Lets an <see cref="AssetServer"/> load .gltf and .glb files, as <see cref="Assets{T}"/> of <see cref="Gltf"/>. It reads and decodes a file in the background, and adds the meshes, materials, pictures
/// and animations in one frame, or none when the file is damaged. <see cref="AssetServer.Unload"/> removes them too. Each of them can be loaded by itself: see <see cref="GltfAssetLabel"/>. It spawns
/// what a <see cref="GltfSceneRoot"/> names. The app needs a <see cref="PbrPlugin"/>, and an <see cref="AnimationPlugin"/> for the animations, both added before the first model is loaded. A
/// <see cref="GltfLoader"/> needs none of this.
/// </summary>
public struct GltfPlugin : IPlugin
{
	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddResource(new Assets<GltfScene>());
		app.RegisterLabeledAssetLoader<Gltf>(context =>
		{
			var add = Gltf.Prepare(GltfFile.Read(context.Path, context.AddLoaderDependency), Path.GetFileName(context.Path),
				app.HasResource<Assets<AnimationClip>>() && app.HasResource<Assets<AnimationGraph>>(), $"add {nameof(AnimationPlugin)}", context: context);
			return () =>
			{
				var gltf = add(app.GetResource<Assets<Image>>(), app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>(), Find<AnimationClip>(app), Find<AnimationGraph>(app));
				foreach (var scene in gltf.Scenes)
					context.AddLabeledAsset(GltfAssetLabel.Scene(scene.Place.Index).ToString(), scene);
				return gltf;
			};
		}, (gltf, isReplaced) =>
		{
			if (isReplaced)
				gltf.UnloadLater(Find<AnimationClip>(app), Find<AnimationGraph>(app));
			else
				gltf.Unload(app.GetResource<Assets<Image>>(), app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>(), Find<AnimationClip>(app), Find<AnimationGraph>(app));
		}, "gltf", "glb");

		app.RequireComponent<GltfSceneRoot, Transform>(() => new Transform());
		app.RequireComponent<GltfSceneRoot, Visibility>(() => Visibility.Inherited);
		app.RequireComponent<GltfSceneRoot, GltfSceneState>();
		// After the server has put in what is ready: that system was added before. And a root that was despawned before in the stage is gone.
		app.AddSystem(new ApplyDeferred()).InStage(Stage.PreUpdate).Build();
		app.AddSystem((Query<Data<Read<GltfSceneRoot>, GltfSceneState>> roots, Res<Assets<GltfScene>> scenes, Res<AssetServer> server, Commands commands) => GltfScenes.Spawn(app.GetWorld(), roots, scenes.Value, server.Value, commands))
			.InStage(Stage.PreUpdate).SingleThreaded().Build();
	}

	private static Assets<T>? Find<T>(App app) where T : notnull => app.HasResource<Assets<T>>() ? app.GetResource<Assets<T>>() : null;
}
