using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// Lets an <see cref="AssetServer"/> load .gltf and .glb files, as <see cref="Assets{T}"/> of <see cref="Gltf"/>. It reads and decodes a file in the background, and adds the meshes, materials, pictures
/// and animations in one frame, or none when the file is damaged. <see cref="AssetServer.Unload"/> removes them too. The app needs a <see cref="PbrPlugin"/>, and an
/// <see cref="AnimationPlugin"/> for the animations, both added before the first model is loaded. A <see cref="GltfLoader"/> needs none of this.
/// </summary>
public struct GltfPlugin : IPlugin
{
	/// <inheritdoc/>
	public readonly void Build(App app) => app.RegisterAssetLoader<Gltf>(path =>
	{
		var add = Gltf.Prepare(GltfFile.Read(path), Path.GetFileName(path), app.HasResource<Assets<AnimationClip>>() && app.HasResource<Assets<AnimationGraph>>(), $"add {nameof(AnimationPlugin)}");
		return () => add(app.GetResource<Assets<Image>>(), app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>(), Find<AnimationClip>(app), Find<AnimationGraph>(app));
	}, gltf => gltf.Unload(app.GetResource<Assets<Image>>(), app.GetResource<Assets<Mesh>>(), app.GetResource<Assets<StandardMaterial>>(), Find<AnimationClip>(app), Find<AnimationGraph>(app)), "gltf", "glb");

	private static Assets<T>? Find<T>(App app) where T : notnull => app.HasResource<Assets<T>>() ? app.GetResource<Assets<T>>() : null;
}
