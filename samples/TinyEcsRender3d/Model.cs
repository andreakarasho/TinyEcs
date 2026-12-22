using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>A glTF model that stands in the middle of the floor, before the balls, 2 metres large.</summary>
static class Model
{
	private const float Size = 2;

	/// <summary>False when it cannot be loaded, which is printed, as its warnings are.</summary>
	public static bool TryAdd(App app, string path)
	{
		var meshes = app.GetResource<Assets<Mesh>>();
		Gltf model;
		try
		{
			model = Gltf.FromFile(path, app.GetResource<Assets<Image>>(), meshes, app.GetResource<Assets<StandardMaterial>>());
		}
		catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
		{
			Console.Error.WriteLine($"Cannot load the model '{path}': {e.Message}");
			return false;
		}
		foreach (var warning in model.Warnings)
			Console.WriteLine($"{Path.GetFileName(path)}: {warning}");

		var (min, max) = BoundsOf(model, meshes);
		var size = max - min;
		var scale = Size / MathF.Max(size.X, MathF.Max(size.Y, size.Z));
		// Of nothing, a point or no numbers.
		if (!float.IsFinite(scale))
			scale = 1;
		var foot = new Vector3((min.X + max.X) / 2, min.Y, (min.Z + max.Z) / 2);
		var place = new Transform { Translation = new Vector3(0, 0, 2) - foot * scale, Scale = new(scale) };
		app.AddSystem((Commands commands) => { model.Spawn(commands).Insert(place); }).InStage(Stage.Startup).Build();
		return true;
	}

	/// <summary>The box around the default scene; none at the origin when it has no meshes.</summary>
	private static (Vector3 Min, Vector3 Max) BoundsOf(Gltf model, Assets<Mesh> meshes)
	{
		var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
		var open = new Stack<(int Node, Matrix4x4 Parent)>();
		foreach (var root in model.Scenes[model.DefaultScene].Nodes)
			open.Push((root, Matrix4x4.Identity));
		while (open.TryPop(out var next))
		{
			var node = model.Nodes[next.Node];
			var world = node.Transform.ToMatrix() * next.Parent;
			foreach (var child in node.Children)
				open.Push((child, world));
			if (node.Mesh is not { } index)
				continue;
			foreach (var primitive in model.Meshes[index].Primitives)
			{
				meshes.TryGet(primitive.Mesh, out var mesh);
				foreach (var position in mesh.Positions)
				{
					var corner = Vector3.Transform(position, world);
					(min, max) = (Vector3.Min(min, corner), Vector3.Max(max, corner));
				}
			}
		}
		return min.X <= max.X ? (min, max) : default;
	}
}
