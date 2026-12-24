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

	/// <summary>Adds the animations of another file to a model, before it is spawned.</summary>
	/// <remarks>This changes the model: a system that has it as a resource asks for <c>ResMut&lt;Gltf&gt;</c>, not for <c>Res</c>.</remarks>
	/// <param name="path">A .gltf or .glb file, as for <see cref="Load"/>.</param>
	/// <param name="into">Gets them, as <see cref="Gltf.AddAnimations"/> says.</param>
	/// <param name="name">What to call the animation, for a file with one; null for the names of the file.</param>
	/// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="name"/> is given, and the file has several animations.</exception>
	/// <exception cref="InvalidDataException">The file is damaged, needs an extension that is not read, or has no animations.</exception>
	/// <exception cref="InvalidOperationException">There is no <see cref="AnimationPlugin"/>, or the model was unloaded, or its graph removed.</exception>
	/// <exception cref="IOException">The file, or one it names, is missing or cannot be read.</exception>
	public void LoadAnimations(string path, Gltf into, string? name = null)
	{
		ArgumentNullException.ThrowIfNull(into);
		if (_clips is null || _graphs is null)
			throw new InvalidOperationException($"There is no place for animations: add {nameof(AnimationPlugin)}.");
		into.AddAnimations(path, _clips, _graphs, name);
	}

	/// <summary>Removes the assets of a model, as handles are not counted. What was spawned of it stays, and draws nothing.</summary>
	public void Unload(Gltf gltf) => gltf.Unload(_images.Value, _meshes.Value, _materials.Value, _clips, _graphs);
}
