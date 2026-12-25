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
public sealed record GltfScene(string? Name, IReadOnlyList<int> Nodes)
{
	/// <summary>Whose it is, and its place in <see cref="Gltf.Scenes"/>.</summary>
	internal (Gltf Model, int Index) Place { get; init; }
}

/// <summary>A node of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Transform">Relative to its parent.</param>
/// <param name="Children">By their place in <see cref="Gltf.Nodes"/>.</param>
/// <param name="Mesh">Its place in <see cref="Gltf.Meshes"/>; null without one.</param>
public sealed record GltfNode(string? Name, Transform Transform, IReadOnlyList<int> Children, int? Mesh)
{
	/// <summary>What bends its mesh, by its place in <see cref="Gltf.Skins"/>; null without one.</summary>
	public int? Skin { get; init; }

	/// <summary>Those that it begins with; null when its mesh has no morph targets.</summary>
	internal float[]? Weights { get; init; }
	internal CameraData? Camera { get; init; }
	internal LightData? Light { get; init; }
}

/// <summary>A mesh of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Primitives">Its parts. None when the file has only lines and points in it.</param>
public sealed record GltfMesh(string? Name, IReadOnlyList<GltfPrimitive> Primitives)
{
	/// <summary>What the file calls the morph targets, in their order, which is that of <see cref="MorphWeights"/>. Empty when it gives no names.</summary>
	public IReadOnlyList<string> MorphTargetNames { get; init; } = [];
}

/// <summary>The part of a mesh that has one material.</summary>
/// <param name="Mesh">Its triangles. Primitives that are alike have the same, and the arrays of others may be shared: replace one, do not write into it.</param>
/// <param name="Material">One of <see cref="Gltf.Materials"/>.</param>
public readonly record struct GltfPrimitive(Handle<Mesh> Mesh, Handle<StandardMaterial> Material)
{
	internal bool HasJoints { get; init; }
	internal bool HasTargets { get; init; }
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
	private const string GraphLabel = "AnimationGraph";

	private bool _unloaded;
	/// <summary>Of the <see cref="AssetServer"/> that loads it, if one does.</summary>
	private LoadContext? _context;
	/// <summary>The clips, and perhaps the graph, that were added when it was loaded already.</summary>
	private readonly List<Handle<AnimationClip>> _laterClips = [];
	private Handle<AnimationGraph>? _laterGraph;
	/// <summary>For each node its name for the clips.</summary>
	private readonly AnimationTargetId[] _ids;
	/// <summary>The same, when one of the clips moves it. Empty without animations.</summary>
	private AnimationTargetId?[] _targets = [];

	private Gltf(GltfFile file, AnimationTargetId[] ids)
	{
		_ids = ids;
		Scenes = [.. file.Scenes.Select((s, i) => new GltfScene(s.Name, s.Nodes) { Place = (this, i) })];
		DefaultScene = file.DefaultScene;
		Nodes = [.. file.Nodes.Select(n => new GltfNode(n.Name, new() { Translation = n.Translation, Rotation = n.Rotation, Scale = n.Scale }, n.Children, n.Mesh)
		{
			Skin = n.Skin,
			Weights = n.Mesh is { } mesh && file.Meshes[mesh].Weights is { Length: > 0 } weights ? n.Weights ?? weights : null,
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

	/// <summary>
	/// In the order of the file, and then those of <see cref="AddAnimations"/>. None of its own when it was loaded without the assets for them, which is a
	/// warning.
	/// </summary>
	public IReadOnlyList<GltfAnimation> Animations { get; private set; } = [];

	/// <summary>Has a node for each of the <see cref="Animations"/>, below its root. Null when there are none.</summary>
	public Handle<AnimationGraph>? AnimationGraph { get; private set; }

	/// <summary>What the file asks for and is not shown, or not as asked. After it what is wrong with the files of <see cref="AddAnimations"/>, by their names.</summary>
	public IReadOnlyList<string> Warnings { get; private set; }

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
		=> Prepare(file, name, clips is not null && graphs is not null, toAnimate, room)(images, meshes, materials, clips, graphs);

	/// <summary>Does all that can fail, and most of the work, on any thread. What it returns adds the model to the assets.</summary>
	internal static Func<Assets<Image>, Assets<Mesh>, Assets<StandardMaterial>, Assets<AnimationClip>?, Assets<AnimationGraph>?, Gltf> Prepare(GltfFile file, string name, bool hasAnimations, string toAnimate, long room = Room, LoadContext? context = null)
	{
		var shapes = new GltfMeshes(file, name, ref room);
		var paints = new GltfMaterials(file, ref room);
		if (file.Lights.Any(l => l is { Range: null, Type: not GltfLightType.Directional }))
			file.Warnings.Add($"lights without a range end at {new PointLight().Range} m here, which the file does not ask for");
		var skins = GltfSkins.Read(file, name, shapes.JointsNeeded);
		var ids = GltfAnimations.IdsOf(file, out _);
		var moves = file.Animations.Count > 0 && hasAnimations ? new GltfAnimations(file, name, ids) : null;
		if (file.Animations.Count > 0 && moves is null)
			file.Warnings.Add($"animations are left out: {toAnimate}");

		// Nothing below can fail.
		return (images, meshes, materials, clips, graphs) =>
		{
			var gltf = new Gltf(file, ids)
			{
				Images = paints.AddImages(images, context),
				Materials = paints.AddMaterials(materials, shapes.NeedDefaultMaterial, context),
				Skins = skins,
				_context = context,
			};
			gltf.Meshes = shapes.Add(meshes, gltf.Materials, context);
			if (moves is not null)
			{
				var graph = new AnimationGraph();
				(gltf.Animations, gltf.AnimationGraph, gltf._targets) = (moves.Add(clips!, graph, context), graphs!.Add(context, GraphLabel, graph), moves.Targets);
			}
			return gltf;
		};
	}

	/// <summary>
	/// Adds the animations of another file to <see cref="Animations"/> and to the <see cref="AnimationGraph"/>, for code outside of systems: see
	/// <see cref="GltfLoader.LoadAnimations"/>. Nothing else of the file is added. When it throws, nothing has changed.
	/// </summary>
	/// <remarks>
	/// They move the nodes that have the same names in both files, from the top of the file on; <see cref="Warnings"/> tells of those that the model does not
	/// have, and of weights that are not as many as the morph targets there. Do it before <see cref="Spawn"/>: what was spawned already is not moved by them where no
	/// animation did before. <see cref="Unload"/> removes them too.
	/// This changes the model: a system that has it as a resource asks for <c>ResMut&lt;Gltf&gt;</c>, not for <c>Res</c>.
	/// Call it in the function that <see cref="AssetServer.Load{T}(string, Action{T}, AssetGroup)"/> takes, and they are there again, under the same handles, when one of the files is read again.
	/// </remarks>
	/// <param name="path">A .gltf or .glb file. The files it names have to lie in its folder or below.</param>
	/// <param name="clips">Those the model was loaded into.</param>
	/// <param name="graphs">Those the model was loaded into.</param>
	/// <param name="name">What to call the animation, for a file with one; null for the names of the file.</param>
	/// <exception cref="ArgumentException"><paramref name="name"/> is given, and the file has several animations.</exception>
	/// <exception cref="InvalidDataException">The file is damaged, needs an extension that is not read, or has no animations.</exception>
	/// <exception cref="InvalidOperationException">The model was unloaded, or its graph is not in <paramref name="graphs"/>.</exception>
	/// <exception cref="IOException">The file, or one it names, is missing or cannot be read.</exception>
	public void AddAnimations(string path, Assets<AnimationClip> clips, Assets<AnimationGraph> graphs, string? name = null)
	{
		ArgumentNullException.ThrowIfNull(clips);
		ArgumentNullException.ThrowIfNull(graphs);
		if (_unloaded)
			throw new InvalidOperationException("The model was unloaded.");
		if (AnimationGraph is { } own && !graphs.TryGet(own, out _))
			throw new InvalidOperationException("The animation graph of the model was removed, or is in other assets.");
		if (_context is { CanAddAssets: false })
			_context = null;
		_context?.AddLoaderDependency(path);
		var (file, from) = (GltfFile.Read(path, _context is { } context ? context.AddLoaderDependency : null), Path.GetFileName(path));
		if (file.Animations.Count == 0)
			throw new InvalidDataException($"{from}: has no animations");
		if (name is not null && file.Animations.Count > 1)
			throw new ArgumentException($"{from} has {file.Animations.Count} animations, and a name is for a file with one.", nameof(name));
		var moves = new GltfAnimations(file, from, GltfAnimations.IdsOf(file, out var ways));
		List<string> warnings = [.. Warnings, .. file.AnimationWarnings.Select(warning => $"{from}: {warning}")];
		if (moves.MissingFrom([.. _ids], ways) is { } missing)
			warnings.Add(missing);
		if (moves.WeightsThatDiffer(_ids, Nodes) is { } differ)
			warnings.Add(differ);

		// Nothing below can fail.
		Warnings = warnings;
		if (AnimationGraph is null)
		{
			AnimationGraph = graphs.Add(_context, GraphLabel, new());
			_laterGraph = _context is null ? AnimationGraph : null;
		}
		var added = moves.Add(clips, graphs.GetMut(AnimationGraph.Value), _context, Animations.Count, name);
		if (_context is null)
			_laterClips.AddRange(added.Select(animation => animation.Clip));
		Animations = [.. Animations, .. added];
		// Not one node for each id: when the hashes of two are the same, a clip means both.
		var moved = moves.Targets.ToHashSet();
		if (_targets.Length == 0)
			_targets = new AnimationTargetId?[_ids.Length];
		for (var node = 0; node < _ids.Length; node++)
		{
			if (moved.Contains(_ids[node]))
				_targets[node] = _ids[node];
		}
	}

	/// <summary>The node of <see cref="AnimationGraph"/> that plays an animation, the first one of that name.</summary>
	/// <exception cref="KeyNotFoundException">There is none; the message lists the names.</exception>
	public AnimationNodeIndex Animation(string name) => Find(name).Node;

	/// <summary>The node of <see cref="AnimationGraph"/> that plays an animation, by its place in <see cref="Animations"/>.</summary>
	/// <exception cref="ArgumentOutOfRangeException">There is no such animation.</exception>
	public AnimationNodeIndex Animation(int index) => Find(index).Node;

	/// <summary>The clip of an animation, the first one of that name.</summary>
	/// <exception cref="KeyNotFoundException">There is none; the message lists the names.</exception>
	public Handle<AnimationClip> Clip(string name) => Find(name).Clip;

	/// <summary>The clip of an animation, by its place in <see cref="Animations"/>.</summary>
	/// <exception cref="ArgumentOutOfRangeException">There is no such animation.</exception>
	public Handle<AnimationClip> Clip(int index) => Find(index).Clip;

	private GltfAnimation Find(string name)
	{
		// By index: a system may ask in each frame.
		for (var i = 0; i < Animations.Count; i++)
		{
			if (Animations[i].Name == name)
				return Animations[i];
		}
		throw new KeyNotFoundException($"The model has no animation '{name}'. " + (Animations.Count == 0 ? $"It has none: see {nameof(Warnings)}."
			: $"It has: {string.Join(", ", Animations.Select(a => a.Name is { } other ? $"'{other}'" : "one without a name"))}."));
	}

	private GltfAnimation Find(int index)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(index);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Animations.Count);
		return Animations[index];
	}

	/// <summary>
	/// The number of a morph target, for the <see cref="MorphWeights"/> that <see cref="Spawn"/> gives the node: the first target of that name, of the first node of that name whose mesh has
	/// targets.
	/// </summary>
	/// <param name="node">The <see cref="GltfNode.Name"/> of the node with the mesh.</param>
	/// <param name="target">One of the <see cref="GltfMesh.MorphTargetNames"/> of that mesh.</param>
	/// <exception cref="KeyNotFoundException">There is none; the message lists the names that are there.</exception>
	public int MorphTarget(string node, string target)
	{
		var hasNode = false;
		for (var i = 0; i < Nodes.Count; i++)
		{
			if (Nodes[i].Name != node)
				continue;
			hasNode = true;
			if (Nodes[i].Weights is null)
				continue;
			var names = Meshes[Nodes[i].Mesh!.Value].MorphTargetNames;
			// By index: a system may ask in each frame.
			for (var j = 0; j < names.Count; j++)
			{
				if (names[j] == target)
					return j;
			}
			throw new KeyNotFoundException($"The mesh of the node '{node}' has no morph target '{target}'. "
				+ (names.Count == 0 ? "The file gives no names for those that it has." : $"It has: {string.Join(", ", names.Select(name => $"'{name}'"))}."));
		}
		var faces = Nodes.Where(other => other.Weights is not null).Select(other => other.Name is { } name ? $"'{name}'" : "one without a name").ToArray();
		throw new KeyNotFoundException((hasNode ? $"The node '{node}' has no morph targets. " : $"The model has no node '{node}'. ")
			+ (faces.Length == 0 ? "No node has any." : $"Nodes with morph targets: {string.Join(", ", faces)}."));
	}

	/// <summary>
	/// The ids by which clips know the nodes, whether one moves them or not: of all, or of the first node with a name and of all below it. It makes a new
	/// array: ask while loading, not in each frame.
	/// </summary>
	/// <param name="below">The <see cref="GltfNode.Name"/> of a node; null for all.</param>
	/// <exception cref="KeyNotFoundException">No node has that name.</exception>
	public AnimationTargetId[] Targets(string? below = null)
	{
		if (below is null)
			return [.. _ids];
		var top = 0;
		while (top < Nodes.Count && Nodes[top].Name != below)
			top++;
		if (top == Nodes.Count)
			throw new KeyNotFoundException($"The model has no node '{below}'.");
		List<AnimationTargetId> ids = [];
		var open = new Stack<int>([top]);
		while (open.TryPop(out var node))
		{
			ids.Add(_ids[node]);
			foreach (var child in Nodes[node].Children)
				open.Push(child);
		}
		return [.. ids];
	}

	/// <summary>
	/// Spawns the nodes of a scene below a new entity, and returns that one, for a <see cref="Transform"/> of your own. A node has a
	/// <see cref="Transform"/>, a <see cref="Visibility"/>, its <see cref="GltfName"/> and its light or camera; each primitive of its mesh is a child of it. The cameras
	/// are not active. The assets are shared by all that is spawned.
	/// </summary>
	/// <remarks>
	/// When there are <see cref="Animations"/> the returned entity has an <see cref="AnimationPlayer"/> of its own, which plays nothing yet, and the <see cref="AnimationGraphHandle"/>:
	/// insert another player to replace it. The primitives of a node with a skin have a <see cref="SkinnedMesh"/>, unless a joint is not in the scene. A node whose mesh has morph targets
	/// has the <see cref="MorphWeights"/>, which begin as the file says, and those of its primitives that have targets a <see cref="MeshMorphWeights"/> that names it.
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
		SpawnBelow(commands, root, index);
		return root;
	}

	/// <summary>Spawns the nodes of a scene below an entity.</summary>
	/// <returns>All that was spawned.</returns>
	internal ulong[] SpawnBelow(Commands commands, EntityCommands root, int index)
	{
		List<ulong> spawned = [];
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
				var entity = SpawnNode(commands, Nodes[node], skinned, spawned);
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
		return [.. spawned];
	}

	private ulong SpawnNode(Commands commands, GltfNode node, List<(ulong Shape, int Skin)> skinned, List<ulong> spawned)
	{
		var entity = commands.Spawn().Insert(node.Transform).Insert(Visibility.Inherited);
		spawned.Add(entity.Id);
		if (node.Name is { } name)
			entity.Insert(new GltfName { Value = name });
		if (node.Camera is { } camera)
			entity.Insert(new Camera { IsActive = false }).Insert(ProjectionOf(camera)).Insert(new Camera3d());
		if (node.Light is { } light)
			InsertLight(entity, light);
		if (node.Weights is { } weights)
			entity.Insert(new MorphWeights(weights));
		if (node.Mesh is { } mesh)
		{
			foreach (var primitive in Meshes[mesh].Primitives)
			{
				var shape = commands.Spawn()
					.Insert(new Mesh3d { Mesh = primitive.Mesh })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = primitive.Material });
				entity.AddChild(shape);
				spawned.Add(shape.Id);
				if (primitive.HasTargets)
					shape.Insert(new MeshMorphWeights { Reference = entity.Id });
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

	/// <summary>Removes what the server does not know of, when the model was read again.</summary>
	internal void UnloadLater(Assets<AnimationClip>? clips, Assets<AnimationGraph>? graphs)
	{
		foreach (var clip in _laterClips)
			clips?.Remove(clip);
		if (_laterGraph is { } graph)
			graphs?.Remove(graph);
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
