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
public readonly record struct GltfPrimitive(Handle<Mesh> Mesh, Handle<StandardMaterial> Material);

/// <summary>A material of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Material">The asset.</param>
public sealed record GltfMaterial(string? Name, Handle<StandardMaterial> Material);

/// <summary>An image of a <see cref="Gltf"/>.</summary>
/// <param name="Name">Null when the file gives none.</param>
/// <param name="Image">The asset.</param>
public sealed record GltfImage(string? Name, Handle<Image> Image);

/// <summary>
/// A model from a glTF 2.0 file, .gltf or .glb. Its meshes, materials and images are assets; <see cref="Spawn"/> makes entities of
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

	private Gltf(GltfFile file)
	{
		Scenes = [.. file.Scenes.Select(s => new GltfScene(s.Name, s.Nodes))];
		DefaultScene = file.DefaultScene;
		Nodes = [.. file.Nodes.Select(n => new GltfNode(n.Name, new() { Translation = n.Translation, Rotation = n.Rotation, Scale = n.Scale }, n.Children, n.Mesh)
		{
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
	/// <exception cref="InvalidDataException">The file is damaged, or needs an extension that is not read; the message names file and place.</exception>
	/// <exception cref="IOException">The file, or one it names, is missing or cannot be read.</exception>
	public static Gltf FromFile(string path, Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
		=> From(GltfFile.Read(path), Path.GetFileName(path), images, meshes, materials);

	internal static Gltf From(GltfFile file, string name, Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials, long room = Room)
	{
		var shapes = new GltfMeshes(file, name, ref room);
		var paints = new GltfMaterials(file, ref room);
		if (file.Lights.Any(l => l is { Range: null, Type: not GltfLightType.Directional }))
			file.Warnings.Add($"lights without a range end at {new PointLight().Range} m here, which the file does not ask for");

		// Nothing below can fail.
		var gltf = new Gltf(file)
		{
			Images = paints.AddImages(images),
			Materials = paints.AddMaterials(materials, shapes.NeedDefaultMaterial),
		};
		gltf.Meshes = shapes.Add(meshes, gltf.Materials);
		return gltf;
	}

	/// <summary>
	/// Spawns the nodes of a scene below a new entity, and returns that one, for a <see cref="Transform"/> of your own. A node has a
	/// <see cref="Transform"/>, a <see cref="Visibility"/>, its <see cref="GltfName"/> and its light or camera; each primitive of its mesh is a child of it. The cameras
	/// are not active. The assets are shared by all that is spawned.
	/// </summary>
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
		// Not by recursion: a file can have a chain of any length.
		var open = new Stack<(ulong Parent, IReadOnlyList<int> Nodes)>();
		open.Push((root.Id, Scenes[index].Nodes));
		while (open.TryPop(out var next))
		{
			foreach (var node in next.Nodes)
			{
				var entity = SpawnNode(commands, Nodes[node]);
				commands.AddChild(next.Parent, entity);
				if (Nodes[node].Children.Count > 0)
					open.Push((entity, Nodes[node].Children));
			}
		}
		return root;
	}

	private ulong SpawnNode(Commands commands, GltfNode node)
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
				entity.AddChild(commands.Spawn()
					.Insert(new Mesh3d { Mesh = primitive.Mesh })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = primitive.Material }));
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
	public void Unload(Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
	{
		_unloaded = true;
		foreach (var image in Images)
			images.Remove(image.Image);
		foreach (var material in Materials)
			materials.Remove(material.Material);
		foreach (var mesh in Meshes)
			foreach (var primitive in mesh.Primitives)
				meshes.Remove(primitive.Mesh);
	}
}
