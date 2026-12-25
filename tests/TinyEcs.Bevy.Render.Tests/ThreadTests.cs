using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What the threads of the app compute together is what one computes alone.</summary>
public class ThreadTests
{
	private struct Extra { public int Value; }

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void VisibilityIsThatOfOneThread(int workers)
	{
		var alone = VisibilityOf(null);
		var together = VisibilityOf(new ThreadedSystemExecutor(workers));
		Assert.Equal(alone, together);
		foreach (var frame in alone)
		{
			Assert.InRange(frame.Count(seen => seen.Inherited), 1000, 3500);
			Assert.InRange(frame.Count(seen => seen.InView), 500, 3000);
			Assert.Contains((true, false), frame);
			Assert.DoesNotContain((false, true), frame);
		}
		Assert.NotEqual(alone[0], alone[1]);
	}

	private static (bool Inherited, bool InView)[][] VisibilityOf(SystemExecutor? executor)
	{
		using var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, device: device, executor: executor);
		if (executor != null)
			h.App.FewThings = 1;
		var world = h.App.GetWorld();
		var random = new Random(3);
		h.SpawnCamera(0, ClearColorConfig.Default);
		world.Entity(h.SpawnCamera(1, ClearColorConfig.Default)).Set(RenderLayers.Layer(1)).Set(Transform.FromXY(60, 0));
		world.Entity().Set(new Camera3d()).Set(new Camera { Order = 2, Target = new() { Image = h.Target } }).Set(new RenderLayers { Mask = 0b101 });

		var entities = new List<ulong>();
		for (var i = 0; i < 4000; i++)
		{
			var entity = world.Entity().Set((Visibility)(random.Next(10) switch { 0 => 1, 1 => 2, _ => 0 }));
			if (random.Next(10) > 0)
				entity.Set(Transform.FromXYZ(random.Next(-80, 80), random.Next(-80, 80), random.Next(-150, 50)));
			if (random.Next(3) == 0)
				entity.Set(RenderLayers.Layer(random.Next(4)));
			if (random.Next(5) == 0)
				entity.Set(new NoFrustumCulling());
			if (random.Next(3) > 0)
				entity.Set(new Bounds2d { Min = new(-5), Max = new(5) });
			if (random.Next(3) > 0)
				entity.Set(new Aabb { HalfExtents = new(5) });
			if (random.Next(4) == 0)
				entity.Set(new Extra());
			if (i % 4 != 0)
				world.AddChild(entities[random.Next(i)], entity.ID);
			entities.Add(entity.ID);
		}

		h.Frame(); // which gives them the components below
		var frames = new (bool, bool)[3][];
		for (var frame = 0; frame < frames.Length; frame++)
		{
			// What the frame before left is wrong.
			foreach (var entity in entities)
			{
				h.Get<Visibility>(entity) = (Visibility)(random.Next(10) switch { 0 => 1, 1 => 2, _ => 0 });
				h.Get<InheritedVisibility>(entity).Value ^= true;
				h.Get<ViewVisibility>(entity).Value ^= true;
			}
			h.Frame();
			Assert.Empty(h.Errors);
			frames[frame] = [.. entities.Select(e => (h.Get<InheritedVisibility>(e).Value, h.Get<ViewVisibility>(e).Value))];
		}
		return frames;
	}

	// Two queries, one after the other, each by its archetypes: as a query itself goes through them.
	private static List<(ulong Entity, Handle<Mesh>, Handle<StandardMaterial>, MeshInstance World, Aabb, bool Culled, uint Layers, bool Casts, bool Receives)> ExtractedAlone(World world, bool hasShadows)
	{
		var all = new List<(ulong, Handle<Mesh>, Handle<StandardMaterial>, MeshInstance, Aabb, bool, uint, bool, bool)>();
		foreach (var isCulled in new[] { true, false })
		{
			foreach (var (entity, mesh, material, global, shown, box) in world.Query<Data<Mesh3d, MeshMaterial3d<StandardMaterial>, GlobalTransform, InheritedVisibility, Aabb>>())
			{
				var layers = !shown.Ref.Value ? 0 : world.Has<RenderLayers>(entity.Ref) ? world.Get<RenderLayers>(entity.Ref).Mask : 1;
				if (isCulled != world.Has<NoFrustumCulling>(entity.Ref))
					all.Add((entity.Ref, mesh.Ref.Mesh, material.Ref.Material, new(global.Ref.Value), box.Ref, isCulled, layers, !world.Has<NotShadowCaster>(entity.Ref), !hasShadows || !world.Has<NotShadowReceiver>(entity.Ref)));
			}
		}
		return all;
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void ExtractionKeepsItsOrder(int workers)
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice(), executor: new ThreadedSystemExecutor(workers));
		h.App.FewThings = 1;
		var world = h.App.GetWorld();
		var random = new Random(4);
		world.Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } }).Set(new MotionBlur());
		var sun = world.Entity().Set(new DirectionalLight { ShadowMapsEnabled = true });
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		var materials = Enumerable.Range(0, 7).Select(_ => h.App.GetResource<Assets<StandardMaterial>>().Add(new())).ToArray();
		var entities = new List<EntityView>();
		for (var i = 0; i < 5000; i++)
		{
			var entity = world.Entity().Set(Transform.FromXYZ(random.Next(-80, 80), random.Next(-80, 80), i)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = materials[i % 7] });
			switch (random.Next(6))
			{
				case 0: entity.Set(new NoFrustumCulling()); break;
				case 1: entity.Set<NotShadowCaster>(); break;
				case 2: entity.Set<NotShadowReceiver>(); break;
				case 3: entity.Set(RenderLayers.Layer(random.Next(2))); break;
				case 4: entity.Set(new NoFrustumCulling()).Set<NotShadowCaster>(); break;
			}
			if (random.Next(5) == 0)
				entity.Set(Visibility.Hidden);
			entities.Add(entity);
		}
		h.Frame();
		h.Frame();
		var list = h.Render.App.GetResource<MeshList<StandardMaterial>>();
		void Check(bool hasShadows)
		{
			// A hidden one is taken to have been where it is.
			var before = entities.Where(entity => entity.Get<InheritedVisibility>().Value).ToDictionary(entity => (ulong)entity.ID, entity => new MeshInstance(entity.Get<GlobalTransform>().Value));
			foreach (var entity in entities)
				entity.Get<Transform>().Translation.X += 0.25f;
			h.Frame();
			var expected = ExtractedAlone(world, hasShadows);
			Assert.Equal((workers == 0 ? 1 : 2 * (workers + 1), entities.Count, entities.Count), (h.App.PartsFor(expected.Count), expected.Count, list.Table.Count));
			var rows = Enumerable.Range(0, expected.Count).Select(row => list[row]).ToArray();
			Assert.Equal(expected, rows.Select(row => (row.Entity, row.Mesh, row.Material, list.Table.Worlds[row.Place], row.Box, row.IsCulled, row.Layers.Mask, row.Casts, row.Receives)));
			Assert.Equal(expected.Select(mesh => (mesh.World, before.GetValueOrDefault(mesh.Entity, mesh.World))), rows.Select(row => (list.Table.Worlds[row.Place], list.Table.Before[row.Place])));
			Assert.Equal(expected.Count, rows.Select(row => row.Place).Distinct().Count());
			Assert.InRange(before.Count, 3500, 4500);
			Assert.Empty(h.Errors);
		}
		Check(true);
		// Fewer, and in other rows.
		foreach (var entity in entities.Take(500))
			entity.Delete();
		entities.RemoveRange(0, 500);
		Check(true);
		// Without shadows nothing is asked of NotShadowReceiver.
		sun.Get<DirectionalLight>().ShadowMapsEnabled = false;
		Check(false);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void InstancesAreThoseOfOneThread(int workers)
	{
		using var alone = new MeshScene(null, 2000);
		using var together = new MeshScene(workers, 2000);
		static (string, byte[])[] Instances(MeshScene scene) => [.. scene.Device.Data.Where(buffer => buffer.Label.StartsWith("3D meshes"))];
		for (var frame = 0; frame < 4; frame++)
		{
			alone.Frame();
			together.Frame();
			var expected = Instances(alone);
			// Of two materials. Nothing of the second blends.
			Assert.Equal(["3D meshes", "3D meshes", "3D meshes before", "3D meshes before", "3D meshes blended"], expected.Select(buffer => buffer.Item1).Order());
			Assert.All(expected, buffer => Assert.True(buffer.Item2.Length > 48 * 100));
			Assert.Equal(expected, Instances(together));
		}
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ReportsAreThoseOfOneThread(int workers)
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice(), executor: new ThreadedSystemExecutor(workers));
		h.App.FewThings = 1;
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var bumps = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { NormalMapTexture = h.Images.Add(Image.FromPixels(1, 1, [128, 128, 255, 255])) });
		var meshes = Enumerable.Range(0, 4).Select(_ => h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid())).ToArray();
		for (var i = 0; i < 400; i++)
			h.Spawn(new Mesh3d { Mesh = meshes[3 - i / 100] }, new MeshMaterial3d<StandardMaterial> { Material = bumps });
		h.Frame();
		h.Frame();
		Assert.Equal(meshes.Select(GpuMeshes.NameOf), h.Errors.Select(error => error.Source));
		Assert.All(h.Errors, error => Assert.StartsWith("It has no tangents", error.Error.Message));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(8)]
	public void AnimationIsThatOfOneThread(int workers)
	{
		var alone = Animated(new SequentialSystemExecutor());
		using var executor = new ThreadedSystemExecutor(workers);
		var together = Animated(executor);
		// To the bit.
		Assert.Equal(MemoryMarshal.AsBytes<Transform>(alone.Transforms).ToArray(), MemoryMarshal.AsBytes<Transform>(together.Transforms).ToArray());
		Assert.Equal(MemoryMarshal.AsBytes<float>(alone.Weights).ToArray(), MemoryMarshal.AsBytes<float>(together.Weights).ToArray());
		Assert.Equal(MemoryMarshal.AsBytes<Lamp>(alone.Lamps).ToArray(), MemoryMarshal.AsBytes<Lamp>(together.Lamps).ToArray());
		Assert.InRange(alone.Lamps.Select(lamp => lamp.Light).Distinct().Count(), 1950, 2100);
		// All in the first frame, and then too: each moves in each.
		Assert.Equal((5 * 2100, 5 * 2100), (alone.Changed, together.Changed));
		Assert.Equal(alone.Transforms.Length, alone.Transforms.Select(transform => transform.Translation).Distinct().Count());
		// Every second target has them, 1 to 5. Of so many numbers a few are the same by chance.
		Assert.Equal(300 * (1 + 3 + 5 + 2 + 4) * 2, alone.Weights.Length);
		Assert.InRange(alone.Weights.Distinct().Count(), 8900, 9000);
	}

	private struct Lamp
	{
		public float Light;
		public Color Color;
	}

	/// <summary>Where the 20 targets of each of 300 characters are, the weights of every second and the lamps of every third, after some frames of two clips and a fade, with a third added to all but some.</summary>
	private static (Transform[] Transforms, float[] Weights, Lamp[] Lamps, int Changed) Animated(SystemExecutor executor)
	{
		const int characters = 300, targets = 20;
		var app = new App(new World(), executor) { FewThings = 1 };
		app.AddPlugin(new AnimatedComponentPlugin<Lamp>());
		AnimatedField<Lamp, float> light = new((ref Lamp lamp) => ref lamp.Light);
		AnimatedField<Lamp, Color> color = new((ref Lamp lamp) => ref lamp.Color);
		var changed = 0;
		app.AddSystem((Query<Data<Lamp>, Changed<Lamp>> lamps) =>
		{
			foreach (var _ in lamps)
				changed++;
		}).InStage(Stage.Last).Build();
		var world = app.GetWorld();
		var (random, others) = (new Random(5), new Random(6));
		Vector3 Any() => new(random.NextSingle(), random.NextSingle(), random.NextSingle());
		var clips = Enumerable.Range(0, 3).Select(_ =>
		{
			var clip = new AnimationClip();
			for (var i = 0; i < targets; i++)
			{
				var id = AnimationTargetId.FromNames($"bone {i}");
				clip.AddCurve(id, AnimationCurve.Translation([0, 0.5f, 1.1f], [Any(), Any(), Any()]));
				clip.AddCurve(id, AnimationCurve.Rotation([0, 0.7f], [new(Any(), 1), new(Any(), -1)]));
				if (i % 3 == 0)
				{
					clip.AddCurve(id, AnimationCurve.Scale([0, 0.3f], [Any(), Any()]));
					clip.AddCurve(id, AnimationCurve.Field(light, [0, 1.1f], [others.NextSingle(), others.NextSingle()]));
					clip.AddCurve(id, AnimationCurve.Field(color, [0, 1.1f], [Color.Srgb(others.NextSingle(), 0, 1), Color.Red]));
				}
				if (i % 2 == 0)
					clip.AddCurve(id, AnimationCurve.Weights([0, 0.4f, 1.1f], [.. Enumerable.Range(0, 18).Select(_ => random.NextSingle())], 6));
			}
			return app.GetResource<Assets<AnimationClip>>().Add(clip);
		}).ToArray();
		var tree = new AnimationGraph();
		var both = tree.AddAdditiveBlend(1, tree.Root);
		var moves = tree.AddBlend(1, both);
		AnimationNodeIndex[] nodes = [tree.AddClip(clips[0], 1, moves), tree.AddClip(clips[1], 1, moves), tree.AddClip(clips[2], 0.5f, both)];
		for (var i = 0; i < targets; i += 3)
			tree.AddTargetToMaskGroup(AnimationTargetId.FromNames($"bone {i}"), i % 2);
		tree.SetMask(nodes[1], 0);
		tree.SetMask(nodes[2], 1);
		var graph = app.GetResource<Assets<AnimationGraph>>().Add(tree);

		var players = new ulong[characters];
		for (var i = 0; i < characters; i++)
		{
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, nodes[0], TimeSpan.Zero).Repeat().SeekTo(random.NextSingle());
			transitions.Play(ref player, nodes[1], TimeSpan.FromSeconds(1)).Repeat().SetSpeed(0.5f + random.NextSingle());
			player.Play(nodes[2]).Repeat().SeekTo(random.NextSingle());
			players[i] = world.Entity().Set(player).Set(transitions).Set(new AnimationGraphHandle { Graph = graph }).ID;
		}
		// Those of one character are far from each other.
		var entities = new List<EntityView>();
		for (var i = 0; i < targets; i++)
		{
			foreach (var player in players)
			{
				var entity = world.Entity().Set(new Transform()).Set(AnimationTargetId.FromNames($"bone {i}")).Set(new AnimatedBy { Player = player });
				if (random.Next(4) == 0)
					entity.Set(new Extra());
				if (i % 2 == 0)
					entity.Set(new MorphWeights(new float[1 + i % 5]));
				if (i % 3 == 0)
					entity.Set(new Lamp());
				entities.Add(entity);
			}
		}

		app.GetResource<Time>().Frame = 0.1f;
		for (var frame = 0; frame < 5; frame++)
			app.Update();
		return ([.. entities.Select(entity => entity.Get<Transform>())], [.. entities.Where(entity => entity.Has<MorphWeights>()).SelectMany(entity => entity.Get<MorphWeights>().Weights.ToArray())], [.. entities.Where(entity => entity.Has<Lamp>()).Select(entity => entity.Get<Lamp>())], changed);
	}

	[GpuFact]
	public void PictureIsThatOfOneThread()
	{
		static byte[] Picture(int workers)
		{
			using var h = WholeScene.Create(workers: workers);
			for (var frame = 0; frame < 10; frame++)
				h.Frame();
			Assert.Empty(h.Errors);
			return h.Render.ReadImage(h.Target);
		}
		var (alone, together) = (Picture(0), Picture(4));
		Assert.Equal(alone.Length, together.Length);
		// With multisampling DX12 gives now and then another picture from run to run, by one step of 255.
		Assert.InRange(alone.Zip(together, (a, b) => Math.Abs(a - b)).Max(), 0, 1);
	}
}
