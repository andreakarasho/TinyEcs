using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// System parameter: loads glTF models. It stands for a <see cref="ResMut{T}"/> of the images, the meshes and the materials, which
/// <see cref="PbrPlugin"/> adds, and of the clips and the graphs, when an <see cref="AnimationPlugin"/> has added them: without, animations are left out.
/// </summary>
public sealed class GltfLoader : CompositeSystemParam
{
	private readonly ResMut<Assets<Image>> _images;
	private readonly ResMut<Assets<Mesh>> _meshes;
	private readonly ResMut<Assets<StandardMaterial>> _materials;
	private Assets<AnimationClip>? _clips;
	private Assets<AnimationGraph>? _graphs;

	/// <summary>For the scheduler.</summary>
	public GltfLoader()
	{
		_images = Add(new ResMut<Assets<Image>>());
		_meshes = Add(new ResMut<Assets<Mesh>>());
		_materials = Add(new ResMut<Assets<StandardMaterial>>());
	}

	/// <inheritdoc/>
	public override void Fetch(App app)
	{
		base.Fetch(app);
		_clips = app.HasResource<Assets<AnimationClip>>() ? app.GetResource<Assets<AnimationClip>>() : null;
		_graphs = app.HasResource<Assets<AnimationGraph>>() ? app.GetResource<Assets<AnimationGraph>>() : null;
	}

	/// <inheritdoc/>
	public override SystemParamAccess GetAccess()
	{
		var access = base.GetAccess();
		// Also when they are not there: the scheduler asks before the app is known here, and too little would be a race.
		access.WriteResources.Add(typeof(Assets<AnimationClip>));
		access.WriteResources.Add(typeof(Assets<AnimationGraph>));
		return access;
	}

	/// <inheritdoc cref="Gltf.FromFile(string, Assets{Image}, Assets{Mesh}, Assets{StandardMaterial}, Assets{AnimationClip}, Assets{AnimationGraph})"/>
	public Gltf Load(string path) => Gltf.From(GltfFile.Read(path), Path.GetFileName(path), _images.Value, _meshes.Value, _materials.Value,
		clips: _clips, graphs: _graphs, toAnimate: $"add {nameof(AnimationPlugin)}");

	/// <summary>Removes the assets of a model, as handles are not counted. What was spawned of it stays, and draws nothing.</summary>
	public void Unload(Gltf gltf) => gltf.Unload(_images.Value, _meshes.Value, _materials.Value, _clips, _graphs);
}
