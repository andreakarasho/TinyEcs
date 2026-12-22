using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>
/// System parameter: loads glTF models. It stands for a <see cref="ResMut{T}"/> of the images, the meshes and the materials, which
/// <see cref="PbrPlugin"/> adds.
/// </summary>
public sealed class GltfLoader : CompositeSystemParam
{
	private readonly ResMut<Assets<Image>> _images;
	private readonly ResMut<Assets<Mesh>> _meshes;
	private readonly ResMut<Assets<StandardMaterial>> _materials;

	/// <summary>For the scheduler.</summary>
	public GltfLoader()
	{
		_images = Add(new ResMut<Assets<Image>>());
		_meshes = Add(new ResMut<Assets<Mesh>>());
		_materials = Add(new ResMut<Assets<StandardMaterial>>());
	}

	/// <inheritdoc cref="Gltf.FromFile(string, Assets{Image}, Assets{Mesh}, Assets{StandardMaterial})"/>
	public Gltf Load(string path) => Gltf.FromFile(path, _images.Value, _meshes.Value, _materials.Value);

	/// <summary>Removes the assets of a model, as handles are not counted. What was spawned of it stays, and draws nothing.</summary>
	public void Unload(Gltf gltf) => gltf.Unload(_images.Value, _meshes.Value, _materials.Value);
}
