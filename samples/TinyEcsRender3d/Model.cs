using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>Resource: which animation of the model is played. Only there when it has one.</summary>
sealed class ModelAnimation
{
	public int Index;
	public string Name = "";
}

/// <summary>Component: the model itself.</summary>
struct ModelRoot;

/// <summary>A glTF model that stands in front of the shapes, 2 metres large, and plays its first animation. The key N goes to the next.</summary>
static class Model
{
	private const float Size = 2;
	private static readonly TimeSpan s_fade = TimeSpan.FromSeconds(0.3);

	/// <summary>False when it cannot be loaded, which is printed, as its warnings are.</summary>
	public static bool TryAdd(App app, string path, bool hasKeys)
	{
		var meshes = app.GetResource<Assets<Mesh>>();
		Gltf model;
		try
		{
			model = Gltf.FromFile(path, app.GetResource<Assets<Image>>(), meshes, app.GetResource<Assets<StandardMaterial>>(),
				app.GetResource<Assets<AnimationClip>>(), app.GetResource<Assets<AnimationGraph>>());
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
		app.AddSystem((Commands commands) =>
		{
			var root = model.Spawn(commands).Insert(place).Insert(new ModelRoot());
			if (model.Animations.Count == 0)
				return;
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, model.Animation(0), TimeSpan.Zero).Repeat();
			root.Insert(player).Insert(transitions);
		}).InStage(Stage.Startup).Build();
		if (model.Animations.Count == 0)
			return true;

		app.AddResource(new ModelAnimation { Name = NameOf(0) });
		if (hasKeys)
		{
			app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<ModelRoot>> models, ResMut<ModelAnimation> shown) =>
			{
				var next = shown.Value.Index = (shown.Value.Index + 1) % model.Animations.Count;
				shown.Value.Name = NameOf(next);
				foreach (var (player, transitions) in models)
					transitions.Ref.Play(ref player.Ref, model.Animation(next), s_fade).Repeat();
			}).InStage(Stage.Update).RunIf((Res<KeyboardInput> keyboard) => keyboard.Value.IsPressedOnce(KeyCode.N)).Build();
		}
		return true;

		string NameOf(int animation) => $"{animation + 1} of {model.Animations.Count}{(model.Animations[animation].Name is { } name ? $", {name}" : "")}";
	}

	/// <summary>The box around the default scene as it is at rest; none at the origin when it has no meshes. What is bent is where its joints are.</summary>
	private static (Vector3 Min, Vector3 Max) BoundsOf(Gltf model, Assets<Mesh> meshes)
	{
		var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
		// By node, for those of the scene.
		var worlds = new Dictionary<int, Matrix4x4>();
		var open = new Stack<(int Node, Matrix4x4 Parent)>();
		foreach (var root in model.Scenes[model.DefaultScene].Nodes)
			open.Push((root, Matrix4x4.Identity));
		while (open.TryPop(out var next))
		{
			var node = model.Nodes[next.Node];
			var world = worlds[next.Node] = node.Transform.ToMatrix() * next.Parent;
			foreach (var child in node.Children)
				open.Push((child, world));
		}
		foreach (var (place, world) in worlds)
		{
			var node = model.Nodes[place];
			// With a joint that is not in the scene it is drawn unbent.
			var skin = node.Skin is { } number && model.Skins[number].Joints.All(worlds.ContainsKey) ? model.Skins[number] : null;
			foreach (var primitive in node.Mesh is { } index ? model.Meshes[index].Primitives : [])
			{
				meshes.TryGet(primitive.Mesh, out var mesh);
				for (var i = 0; i < mesh.Positions.Length; i++)
				{
					if (skin is null || mesh.Joints is null)
					{
						Add(mesh.Positions[i], world);
						continue;
					}
					// It is between the places to which its joints would take it.
					var (joints, weights) = (mesh.Joints[i], mesh.JointWeights![i]);
					foreach (var (joint, weight) in (ReadOnlySpan<(ushort, float)>)[(joints.A, weights.X), (joints.B, weights.Y), (joints.C, weights.Z), (joints.D, weights.W)])
						if (weight > 0)
							Add(mesh.Positions[i], skin.InverseBindposes[joint] * worlds[skin.Joints[joint]]);
				}
			}
		}
		return min.X <= max.X ? (min, max) : default;

		void Add(Vector3 position, in Matrix4x4 world)
		{
			var corner = Vector3.Transform(position, world);
			(min, max) = (Vector3.Min(min, corner), Vector3.Max(max, corner));
		}
	}
}
