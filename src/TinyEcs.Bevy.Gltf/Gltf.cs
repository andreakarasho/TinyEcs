using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Gltf;

/// <summary>Component: the name that a node has in its file. A node without one does not get it. Not unique.</summary>
public struct GltfName
{
	/// <summary>The name.</summary>
	public string Value;
}

/// <summary>A scene of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Nodes">Its roots, by their place in <see cref="Gltf.Nodes"/>.</param>
public sealed record GltfScene(string? Name, IReadOnlyList<int> Nodes);

/// <summary>A node of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Transform">Relative to its parent.</param>
/// <param name="Children">By their place in <see cref="Gltf.Nodes"/>.</param>
/// <param name="Mesh">Its place in <see cref="Gltf.Meshes"/>; null without one.</param>
public sealed record GltfNode(string? Name, Transform Transform, IReadOnlyList<int> Children, int? Mesh)
{
	/// <summary>What bends its mesh, by its place in <see cref="Gltf.Skins"/>; null without one.</summary>
	public int? Skin { get; init; }

	internal CameraData? Camera { get; init; }
	internal LightData? Light { get; init; }
}

/// <summary>A mesh of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Primitives">Its parts. None when the file has only lines and points in it.</param>
public sealed record GltfMesh(string? Name, IReadOnlyList<GltfPrimitive> Primitives);

/// <summary>The part of a mesh that has one material.</summary>
/// <param name="Mesh">Its triangles. Primitives that are alike have the same, and the arrays of others may be shared: replace one, do not write into it.</param>
/// <param name="Material">One of <see cref="Gltf.Materials"/>.</param>
public readonly record struct GltfPrimitive(Handle<Mesh> Mesh, Handle<StandardMaterial> Material)
{
	internal bool HasJoints { get; init; }
}

/// <summary>A material of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Material">The asset.</param>
public sealed record GltfMaterial(string? Name, Handle<StandardMaterial> Material);

/// <summary>An image of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Image">The asset.</param>
public sealed record GltfImage(string? Name, Handle<Image> Image);

/// <summary>A skin of a <see cref="Gltf"/>: the joints that bend a mesh.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Joints">The nodes that are the joints, by their place in <see cref="Gltf.Nodes"/>.</param>
/// <param name="InverseBindposes">One for each joint. All that is spawned shares the array: do not write into it.</param>
public sealed record GltfSkin(string? Name, IReadOnlyList<int> Joints, Matrix4x4[] InverseBindposes);

/// <summary>An animation of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Clip">The asset. It moves what <see cref="Gltf.Spawn"/> makes of the nodes.</param>
/// <param name="Node">Of <see cref="Gltf.AnimationGraph"/>, for an <see cref="AnimationPlayer"/>.</param>
public sealed record GltfAnimation(string? Name, Handle<AnimationClip> Clip, AnimationNodeIndex Node);

/// <summary>
/// A model from a glTF 2.0 file, .gltf or .glb. Its meshes, materials, images and animations are assets; <see cref="Spawn"/> makes entities of
/// it, as often as wanted. Systems load it with a <see cref="GltfLoader"/>.
/// </summary>
public sealed class Gltf
{
	/// <summary>
	/// The most bytes that the meshes and pictures of one model may take on the GPU, without mipmaps: 4 GB, which is 64 pictures of
	/// 4096 x 4096. The size of the file says nothing: a picture of one colour is a thousand times smaller in it.
	/// </summary>
	internal const long Room = 4L << 30;

	private bool _unloaded;
	/// <summary>For each node its name for the clips, when one of them moves it. Empty without animations.</summary>
	private AnimationTargetId?[] _targets = [];

	private Gltf(GltfFile file)
	{
		Scenes = [.. file.Scenes.Select(s => new GltfScene(s.Name, s.Nodes))];
		DefaultScene = file.DefaultScene;
		Nodes = [.. file.Nodes.Select(n => new GltfNode(n.Name, new() { Translation = n.Translation, Rotation = n.Rotation, Scale = n.Scale }, n.Children, n.Mesh)
		{
			Skin = n.Skin,
			Camera = n.Camera is { } camera ? file.Cameras[camera] : null,
			Light = n.Light is { } light ? file.Lights[light] : null,
		})];
		Warnings = file.Warnings;
	}

	/// <summary>The scenes of the file. One that has none gets one with all nodes.</summary>
	public IReadOnlyList<GltfScene> Scenes { get; }

	/// <summary>The place in <see cref="Scenes"/> of the one to show.</summary>
	public int DefaultScene { get; }

	/// <summary>The nodes of all scenes, in the order of the file.</summary>
	public IReadOnlyList<GltfNode> Nodes { get; }

	/// <summary>In the order of the file.</summary>
	public IReadOnlyList<GltfMesh> Meshes { get; private set; } = [];

	/// <summary>In the order of the file. After them, without a name, the default one of the format, when a primitive names none.</summary>
	public IReadOnlyList<GltfMaterial> Materials { get; private set; } = [];

	/// <summary>
	/// Those that a material shows, not in the order of the file. One that is used as colour and as data, or with two samplers, is here once
	/// for each.
	/// </summary>
	public IReadOnlyList<GltfImage> Images { get; private set; } = [];

	/// <summary>In the order of the file.</summary>
	public IReadOnlyList<GltfSkin> Skins { get; private set; } = [];

	/// <summary>In the order of the file. None when it was loaded without the assets for them, which is a warning.</summary>
	public IReadOnlyList<GltfAnimation> Animations { get; private set; } = [];

	/// <summary>Has a node for each of the <see cref="Animations"/>, below its root. Null when there are none.</summary>
	public Handle<AnimationGraph>? AnimationGraph { get; private set; }

	/// <summary>What the file asks for and is not shown, or not as asked.</summary>
	public IReadOnlyList<string> Warnings { get; }

	/// <summary>
	/// Loads a model, for code outside of systems: see <see cref="GltfLoader"/>. It reads and decodes everything before it returns. When it
	/// throws, nothing was added to the assets.
	/// </summary>
	/// <param name="path">A .gltf or .glb file. The files it names have to lie in its folder or below.</param>
	/// <param name="images">Gets its images.</param>
	/// <param name="meshes">Gets its meshes.</param>
	/// <param name="materials">Gets its materials.</param>
	/// <param name="clips">Gets its animations. Without it or <paramref name="graphs"/> they are left out, with a warning.</param>
	/// <param name="graphs">Gets the <see cref="AnimationGraph"/>.</param>
	/// <exception cref="InvalidDataException">The file is damaged, or needs an extension that is not read; the message names file and place.</exception>
	/// <exception cref="IOException">The file, or one it names, is missing or cannot be read.</exception>
	public static Gltf FromFile(string path, Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials,
		Assets<AnimationClip>? clips = null, Assets<AnimationGraph>? graphs = null)
		=> From(GltfFile.Read(path), Path.GetFileName(path), images, meshes, materials, clips: clips, graphs: graphs);

	internal static Gltf From(GltfFile file, string name, Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials, long room = Room,
		Assets<AnimationClip>? clips = null, Assets<AnimationGraph>? graphs = null, string toAnimate = "give FromFile the clips and the graphs")
	{
		var shapes = new GltfMeshes(file, name, ref room);
		var paints = new GltfMaterials(file, ref room);
		if (file.Lights.Any(l => l is { Range: null, Type: not GltfLightType.Directional }))
			file.Warnings.Add($"lights without a range end at {new PointLight().Range} m here, which the file does not ask for");
		var skins = GltfSkins.Read(file, name, shapes.JointsNeeded);
		var moves = file.Animations.Count > 0 && clips is not null && graphs is not null ? new GltfAnimations(file, name) : null;
		if (file.Animations.Count > 0 && moves is null)
			file.Warnings.Add($"animations are left out: {toAnimate}");

		// Nothing below can fail.
		var gltf = new Gltf(file)
		{
			Images = paints.AddImages(images),
			Materials = paints.AddMaterials(materials, shapes.NeedDefaultMaterial),
			Skins = skins,
		};
		gltf.Meshes = shapes.Add(meshes, gltf.Materials);
		if (moves is not null)
			(gltf.Animations, gltf.AnimationGraph, gltf._targets) = (moves.Add(clips!, graphs!, out var graph), graph, moves.Targets);
		return gltf;
	}

	/// <summary>The node of <see cref="AnimationGraph"/> that plays an animation, the first one of that name.</summary>
	/// <exception cref="KeyNotFoundException">There is none; the message lists the names.</exception>
	public AnimationNodeIndex Animation(string name)
	{
		// By index: a system may ask in each frame.
		for (var i = 0; i < Animations.Count; i++)
		{
			if (Animations[i].Name == name)
				return Animations[i].Node;
		}
		throw new KeyNotFoundException($"The model has no animation '{name}'. " + (Animations.Count == 0 ? $"It has none: see {nameof(Warnings)}."
			: $"It has: {string.Join(", ", Animations.Select(a => a.Name is { } other ? $"'{other}'" : "one without a name"))}."));
	}

	/// <summary>The node of <see cref="AnimationGraph"/> that plays an animation, by its place in <see cref="Animations"/>.</summary>
	/// <exception cref="ArgumentOutOfRangeException">There is no such animation.</exception>
	public AnimationNodeIndex Animation(int index)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(index);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Animations.Count);
		return Animations[index].Node;
	}

	/// <summary>
	/// Spawns the nodes of a scene below a new entity, and returns that one, for a <see cref="Transform"/> of your own. A node has a
	/// <see cref="Transform"/>, a <see cref="Visibility"/>, its <see cref="GltfName"/> and its light or camera; each primitive of its mesh is a child of it. The cameras
	/// are not active. The assets are shared by all that is spawned.
	/// </summary>
	/// <remarks>
	/// When there are <see cref="Animations"/> the returned entity has an <see cref="AnimationPlayer"/> of its own, which plays nothing yet, and the <see cref="AnimationGraphHandle"/>:
	/// insert another player to replace it. The primitives of a node with a skin have a <see cref="SkinnedMesh"/>, unless a joint is not in the scene.
	/// </remarks>
	/// <param name="commands">Of the system.</param>
	/// <param name="scene">The place in <see cref="Scenes"/>; null for the <see cref="DefaultScene"/>.</param>
	/// <exception cref="ArgumentOutOfRangeException">There is no such scene.</exception>
	/// <exception cref="InvalidOperationException">The model was unloaded.</exception>
	public EntityCommands Spawn(Commands commands, int? scene = null)
	{
		if (_unloaded)
			throw new InvalidOperationException("The model was unloaded.");
		var index = scene ?? DefaultScene;
		ArgumentOutOfRangeException.ThrowIfNegative(index, nameof(scene));
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Scenes.Count, nameof(scene));

		var root = commands.Spawn().Insert(new Transform()).Insert(Visibility.Inherited);
		if (AnimationGraph is { } graph)
			root.Insert(new AnimationPlayer()).Insert(new AnimationGraphHandle { Graph = graph });
		// Of the nodes; and what is to be bent, when the joints are there.
		var entities = Skins.Count > 0 ? new ulong[Nodes.Count] : [];
		List<(ulong Shape, int Skin)> skinned = [];
		// Not by recursion: a file can have a chain of any length.
		var open = new Stack<(ulong Parent, IReadOnlyList<int> Nodes)>();
		open.Push((root.Id, Scenes[index].Nodes));
		while (open.TryPop(out var next))
		{
			foreach (var node in next.Nodes)
			{
				var entity = SpawnNode(commands, Nodes[node], skinned);
				if (_targets.Length > 0 && _targets[node] is { } target)
					commands.Entity(entity).Insert(target).Insert(new AnimatedBy { Player = root.Id });
				if (entities.Length > 0)
					entities[node] = entity;
				commands.AddChild(next.Parent, entity);
				if (Nodes[node].Children.Count > 0)
					open.Push((entity, Nodes[node].Children));
			}
		}
		GltfSkins.Insert(commands, Skins, skinned, entities);
		return root;
	}

	private ulong SpawnNode(Commands commands, GltfNode node, List<(ulong Shape, int Skin)> skinned)
	{
		var entity = commands.Spawn().Insert(node.Transform).Insert(Visibility.Inherited);
		if (node.Name is { } name)
			entity.Insert(new GltfName { Value = name });
		if (node.Camera is { } camera)
			entity.Insert(new Camera { IsActive = false }).Insert(ProjectionOf(camera)).Insert(new Camera3d());
		if (node.Light is { } light)
			InsertLight(entity, light);
		if (node.Mesh is { } mesh)
		{
			foreach (var primitive in Meshes[mesh].Primitives)
			{
				var shape = commands.Spawn()
					.Insert(new Mesh3d { Mesh = primitive.Mesh })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = primitive.Material });
				entity.AddChild(shape);
				if (primitive.HasJoints && node.Skin is { } skin)
					skinned.Add((shape.Id, skin));
			}
		}
		return entity.Id;
	}

	// The aspect ratio is that of the viewport, and without an end a perspective gets that of Bevy, 1000.
	private static Projection ProjectionOf(CameraData camera)
	{
		if (camera.Orthographic)
			return new() { Near = camera.ZNear, Far = camera.ZFar!.Value, ScalingMode = ScalingMode.FixedVertical(MathF.Abs(camera.YMag) * 2) };
		var projection = Projection.Perspective(camera.YFov, camera.ZNear);
		projection.Far = camera.ZFar ?? projection.Far;
		return projection;
	}

	private static void InsertLight(EntityCommands entity, LightData light)
	{
		var color = GltfMaterials.FromLinear(new(light.Color, 1));
		// Candela are lumens for each part of the sphere, which has 4 pi of them. Bevy takes the whole sphere for a spot light too.
		var lumens = light.Intensity * 4 * MathF.PI;
		switch (light.Type)
		{
			case GltfLightType.Directional:
				entity.Insert(new DirectionalLight { Color = color, Illuminance = light.Intensity });
				break;
			case GltfLightType.Point:
				var point = new PointLight { Color = color, Intensity = lumens };
				point.Range = light.Range ?? point.Range;
				entity.Insert(point);
				break;
			default:
				var spot = new SpotLight { Color = color, Intensity = lumens, InnerAngle = light.InnerConeAngle, OuterAngle = light.OuterConeAngle };
				spot.Range = light.Range ?? spot.Range;
				entity.Insert(spot);
				break;
		}
	}

	/// <summary>Removes its assets. What was spawned stays, and draws nothing. The second time it does nothing.</summary>
	/// <param name="images">Those it was loaded into.</param>
	/// <param name="meshes">Those it was loaded into.</param>
	/// <param name="materials">Those it was loaded into.</param>
	/// <param name="clips">Those it was loaded into.</param>
	/// <param name="graphs">Those it was loaded into.</param>
	public void Unload(Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials, Assets<AnimationClip>? clips = null, Assets<AnimationGraph>? graphs = null)
	{
		_unloaded = true;
		foreach (var image in Images)
			images.Remove(image.Image);
		foreach (var material in Materials)
			materials.Remove(material.Material);
		foreach (var mesh in Meshes)
			foreach (var primitive in mesh.Primitives)
				meshes.Remove(primitive.Mesh);
		foreach (var animation in Animations)
			clips?.Remove(animation.Clip);
		if (AnimationGraph is { } graph)
			graphs?.Remove(graph);
	}
}
