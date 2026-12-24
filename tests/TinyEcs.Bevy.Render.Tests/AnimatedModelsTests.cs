using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// Models of two glTF files that live for a while: they are spawned, fade, are paused, hidden, moved, mirrored and despawned, their files are unloaded while they are on screen and loaded again, and the
/// camera gets effects and loses them, all in an order made by chance. In each frame the joints, and the matrices that were sent, are what formulas say.
/// </summary>
public sealed class AnimatedModelsTests
{
	private const float Frame = 1f / 32, FadeSeconds = 0.25f;
	private static readonly Matrix4x4[] s_bind = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)];

	private sealed class Loaded
	{
		public Gltf.Gltf Gltf = null!;
		public bool IsUnloaded;
	}

	private sealed class Playing
	{
		public int Clip;
		public float Time, Weight = 1;
		public bool Fades;
	}

	/// <summary>What should be there of one model.</summary>
	private sealed class Model
	{
		public ulong Root;
		public ulong[] Shapes = [], Joints = [];
		public Loaded File = null!;
		public Transform At;
		public bool IsHidden, IsPaused, HasLostJoint;
		public readonly List<Playing> Plays = [];
		public Matrix4x4[] Worlds = [];
		/// <summary>Of the last frame, null when it was not drawn in it.</summary>
		public Matrix4x4[]? Before;
		private bool _wasShown;
		private Vector3 _hips;
		private Quaternion _spine = Quaternion.Identity;

		public bool IsShown => !IsHidden && !HasLostJoint && !File.IsUnloaded;

		public void Play(int clip)
		{
			Plays.RemoveAll(play => play.Clip == clip);
			// What is paused does not fade.
			if (IsPaused)
				Plays.RemoveAll(play => !play.Fades);
			foreach (var play in Plays)
				play.Fades = true;
			Plays.Add(new() { Clip = clip });
		}

		/// <summary>Goes on by a frame. With two clips, one fades at most.</summary>
		public void Advance()
		{
			(Before, _wasShown) = (_wasShown ? Worlds : null, IsShown);
			Plays.RemoveAll(play => play.Fades && (play.Weight -= Frame / FadeSeconds) <= 1e-6f);
			Plays.Find(play => !play.Fades)!.Weight = 1 - (Plays.Find(play => play.Fades)?.Weight ?? 0);
			// Without its file nothing moves it.
			if (!File.IsUnloaded)
				Pose();
			var root = Matrix4x4.CreateScale(At.Scale) * Matrix4x4.CreateFromQuaternion(At.Rotation) * Matrix4x4.CreateTranslation(At.Translation);
			var hips = Matrix4x4.CreateTranslation(_hips) * root;
			Worlds = [hips, Matrix4x4.CreateFromQuaternion(_spine) * Matrix4x4.CreateTranslation(0, 1, 0) * hips];
		}

		private void Pose()
		{
			foreach (var play in Plays)
				play.Time = IsPaused ? play.Time : (play.Time + Frame) % (play.Clip == 0 ? 2 : 1);
			// Those of Write.
			Playing? wave = Plays.Find(play => play.Clip == 0), nod = Plays.Find(play => play.Clip == 1);
			var waved = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f * (1 - MathF.Abs((wave?.Time ?? 0) - 1)));
			var nodded = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.5f + 1.2f * (nod?.Time ?? 0));
			_spine = nod is null ? waved : wave is null ? nodded : Quaternion.Slerp(waved, nodded, nod.Weight / (nod.Weight + wave.Weight));
			if (nod is not null)
				_hips = new(0.4f * nod.Time, 0, 0);
		}
	}

	/// <summary>A model of two bars with one skin. "Wave" turns the upper joint there and back in 2 seconds, "Nod" turns it about X and moves the lower one, in 1.</summary>
	private static string Write(GltfBuilder gltf)
	{
		var bar = SkinScene.Bar();
		var joints = gltf.Accessor([.. bar.Joints!.SelectMany(joint => new[] { joint.A, joint.B, joint.C, joint.D })], GltfBuilder.UShort, "VEC4", bar.Positions.Length);
		var primitive = $$"""{"attributes":{"POSITION":{{gltf.Floats(bar.Positions)}},"JOINTS_0":{{joints}},"WEIGHTS_0":{{gltf.Floats(bar.JointWeights!)}}},"indices":{{gltf.Indices([.. bar.Indices!.Select(index => (ushort)index)])}},"material":""";
		gltf.Materials.AddRange(["{}", """{"alphaMode":"BLEND"}"""]);
		gltf.Meshes.Add($$"""{"primitives":[{{primitive}}0},{{primitive}}1}]}""");
		gltf.Nodes.AddRange(["""{"name":"Hips","children":[1]}""", """{"name":"Spine","translation":[0,1,0]}""", """{"translation":[7,7,7],"mesh":0,"skin":0}"""]);
		gltf.Skins.Add($$"""{"joints":[0,1],"inverseBindMatrices":{{gltf.Floats(s_bind)}}}""");

		static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
		var turns = gltf.Floats(Quaternion.Identity, About(Vector3.UnitZ, 1.2f), Quaternion.Identity);
		gltf.Animations.Add($$$"""{"name":"Wave","samplers":[{"input":{{{gltf.Floats(0f, 1f, 2f)}}},"output":{{{turns}}}}],"channels":[{"sampler":0,"target":{"node":1,"path":"rotation"}}]}""");
		var times = gltf.Floats(0f, 1f);
		gltf.Animations.Add($$$"""
			{"name":"Nod","samplers":[{"input":{{{times}}},"output":{{{gltf.Floats(About(Vector3.UnitX, -0.5f), About(Vector3.UnitX, 0.7f))}}}},{"input":{{{times}}},"output":{{{gltf.Floats(Vector3.Zero, new(0.4f, 0, 0))}}}}],
			"channels":[{"sampler":0,"target":{"node":1,"path":"rotation"}},{"sampler":1,"target":{"node":0,"path":"translation"}}]}
			""");
		return gltf.WriteGlb();
	}

	[Theory]
	[BothWays(1)]
	[BothWays(2)]
	[BothWays(3)]
	public void StandsWhereTheFormulasSay(int seed, bool isOnGpu)
	{
		var random = new Random(seed);
		using GltfBuilder a = new(), b = new();
		var device = new BlankDevice { KeepsData = true };
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new AnimationPlugin()), device: device, executor: new ThreadedSystemExecutor(4));
		var (app, world) = (h.App, h.App.GetWorld());
		app.FewThings = 1;
		h.CullsOnGpu(isOnGpu);
		app.GetResource<Time>().Frame = Frame;
		var camera = world.Entity().Set(Transform.FromXYZ(1.5f, 4, 9).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = h.Target } });
		world.Entity().Set(Transform.FromXYZ(2, 5, 3).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		Queue<Action<Commands, GltfLoader>> todo = [];
		app.AddSystem((Commands commands, GltfLoader loader) =>
		{
			while (todo.TryDequeue(out var next))
				next(commands, loader);
		}).InStage(Stage.Update).Build();

		string[] paths = [Write(a), Write(b)];
		var files = new Loaded?[2];
		List<Model> models = [];
		HashSet<uint> usedIds = [];
		HashSet<string> done = [];
		var (hasEffects, hadEffects) = (false, false);

		string? Change()
		{
			if (models.Count == 0 || models.Count < 9 && random.Next(3) == 0)
			{
				var (file, first, count) = (random.Next(2), random.Next(2), random.Next(1, 4));
				todo.Enqueue((commands, loader) =>
				{
					var from = files[file] ??= new() { Gltf = loader.Load(paths[file]) };
					// One value for all of them.
					AnimationPlayer player = new();
					AnimationTransitions transitions = new();
					transitions.Play(ref player, from.Gltf.Animation(first), TimeSpan.Zero).Repeat();
					for (var i = 0; i < count; i++)
					{
						var spawned = new Model { File = from, At = Transform.FromXYZ(random.Next(-3, 4), 0, random.Next(-3, 3)) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, random.Next(6)) } };
						if (random.Next(3) == 0)
							spawned.At.Scale = new(-1, 1, 1);
						spawned.Root = from.Gltf.Spawn(commands).Insert(spawned.At).Insert(player).Insert(transitions).Id;
						spawned.Play(first);
						models.Add(spawned);
					}
				});
				return "spawn";
			}
			var model = models[random.Next(models.Count)];
			switch (random.Next(9))
			{
				case 0:
					models.Remove(model);
					todo.Enqueue((commands, _) => commands.Entity(model.Root).Despawn());
					return "despawn";
				case 1 or 2:
					model.IsHidden = !model.IsHidden;
					world.Entity(model.Root).Set(model.IsHidden ? Visibility.Hidden : Visibility.Inherited);
					return "hide";
				case 3 or 4 when !model.File.IsUnloaded:
					var clip = random.Next(2);
					model.Play(clip);
					world.Get<AnimationTransitions>(model.Root).Play(ref world.Get<AnimationPlayer>(model.Root), model.File.Gltf.Animation(clip), TimeSpan.FromSeconds(FadeSeconds)).Repeat();
					if (model.IsPaused)
						world.Get<AnimationPlayer>(model.Root).PauseAll();
					return "fade";
				case 5:
					model.IsPaused = !model.IsPaused;
					if (model.IsPaused)
						world.Get<AnimationPlayer>(model.Root).PauseAll();
					else
						world.Get<AnimationPlayer>(model.Root).ResumeAll();
					return "pause";
				case 6:
					hasEffects = !hasEffects;
					if (hasEffects)
						camera.Set(new TemporalAntiAliasing()).Set(new MotionBlur());
					else
						camera.Unset<TemporalAntiAliasing>().Unset<MotionBlur>();
					return "effects";
				case 7 when !model.File.IsUnloaded && random.Next(2) == 0:
					todo.Enqueue((_, loader) => loader.Unload(model.File.Gltf));
					model.File.IsUnloaded = true;
					files[Array.IndexOf(files, model.File)] = null;
					return "unload";
				case 8 when !model.HasLostJoint && random.Next(2) == 0:
					model.HasLostJoint = true;
					world.Delete(model.Joints[1]);
					return "lose a joint";
				default:
					return null;
			}
		}

		for (var frame = 0; frame < 200; frame++)
		{
			if (frame % 2 == 0 && Change() is { } what)
				done.Add(what);
			if (models.Count > 0)
			{
				var moved = models[random.Next(models.Count)];
				moved.At.Translation.X += random.Next(-1, 2) * 0.1f;
				world.Get<Transform>(moved.Root).Translation = moved.At.Translation;
			}

			h.Frame();

			Assert.Empty(device.Mistakes);
			Assert.Empty(h.Errors);
			var sent = MemoryMarshal.Cast<byte, MeshInstance>(device.Data.SingleOrDefault(buffer => buffer.Label == "joint matrices").Data);
			foreach (var model in models)
			{
				if (model.Shapes.Length == 0)
				{
					foreach (var (entity, skin) in world.Query<Data<SkinnedMesh>>())
					{
						if (world.Get<Parent>(skin.Ref.Joints[0]).Id == model.Root)
							(model.Shapes, model.Joints) = ([.. model.Shapes, entity.Ref], skin.Ref.Joints);
					}
					Assert.Equal(2, model.Shapes.Length);
					if (!model.Shapes.Append(model.Root).Concat(model.Joints).All(id => usedIds.Add((uint)id)))
						done.Add("take the place of another");
				}
				model.Advance();
				for (var joint = 0; joint < 2; joint++)
				{
					if (!model.HasLostJoint)
						IsNear(new(model.Worlds[joint]), new(world.Get<GlobalTransform>(model.Joints[joint]).Value), $"frame {frame}, joint {joint}");
					foreach (var shape in model.Shapes)
					{
						var place = world.Get<SkinPlace>(shape);
						Assert.Equal(model.IsShown, place.Fits);
						if (!place.Fits)
							continue;
						IsNear(new(s_bind[joint] * model.Worlds[joint]), sent[(int)place.First + joint], $"frame {frame}, matrix {joint}");
						// What was not drawn, or not for an effect that asks, has not moved.
						var before = hasEffects && hadEffects && model.Before is { } worlds ? worlds : model.Worlds;
						IsNear(new(s_bind[joint] * before[joint]), sent[(int)place.Before + joint], $"frame {frame}, matrix {joint} of the last frame");
					}
				}
			}
			hadEffects = hasEffects;
		}
		Assert.Equal(["despawn", "effects", "fade", "hide", "lose a joint", "pause", "spawn", "take the place of another", "unload"], done.Order());
	}

	private static void IsNear(MeshInstance expected, MeshInstance got, string what)
		=> Assert.True(Vector3.Distance(expected.XAxis, got.XAxis) + Vector3.Distance(expected.YAxis, got.YAxis) + Vector3.Distance(expected.ZAxis, got.ZAxis) + Vector3.Distance(expected.Origin, got.Origin) < 2e-3f,
			$"{what}: expected {expected.XAxis} {expected.YAxis} {expected.ZAxis} {expected.Origin}, got {got.XAxis} {got.YAxis} {got.ZAxis} {got.Origin}");
}
