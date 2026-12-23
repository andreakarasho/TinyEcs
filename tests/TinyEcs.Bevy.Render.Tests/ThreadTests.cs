using System.Numerics;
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
		using var executor = new ThreadedSystemExecutor(workers);
		var alone = VisibilityOf(null);
		var together = VisibilityOf(executor);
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
	private static List<(Handle<Mesh>, Handle<StandardMaterial>, Matrix4x4, Aabb, bool Culled, uint Layers, bool Seen, bool Casts, bool Receives)> ExtractedAlone(World world)
	{
		var all = new List<(Handle<Mesh>, Handle<StandardMaterial>, Matrix4x4, Aabb, bool, uint, bool, bool, bool)>();
		foreach (var isCulled in new[] { true, false })
		{
			foreach (var (entity, mesh, material, global, shown, seen, box) in world.Query<Data<Mesh3d, MeshMaterial3d<StandardMaterial>, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb>>())
			{
				var casts = shown.Ref.Value && !world.Has<NotShadowCaster>(entity.Ref);
				if (isCulled != world.Has<NoFrustumCulling>(entity.Ref) && (seen.Ref.Value || casts))
					all.Add((mesh.Ref.Mesh, material.Ref.Material, global.Ref.Value, box.Ref, isCulled, world.Has<RenderLayers>(entity.Ref) ? world.Get<RenderLayers>(entity.Ref).Mask : 1, seen.Ref.Value, casts, !world.Has<NotShadowReceiver>(entity.Ref)));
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
		using var executor = new ThreadedSystemExecutor(workers);
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice(), executor: executor);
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
		var extracted = h.Render.App.GetResource<ExtractedMeshes3d<StandardMaterial>>();
		void Check()
		{
			var before = entities.ToDictionary(entity => entity.Get<GlobalTransform>().Value.M43, entity => entity.Get<GlobalTransform>().Value);
			foreach (var entity in entities)
				entity.Get<Transform>().Translation.X += 0.25f;
			h.Frame();
			var expected = ExtractedAlone(world);
			var parts = Enumerable.Range(0, extracted.Parts).ToArray();
			Assert.Equal(workers == 0 ? 1 : 2 * (workers + 1), parts.Length);
			Assert.Equal(expected, parts.SelectMany(part => extracted.MeshesOf(part)).Select(mesh => (mesh.Mesh, mesh.Material, mesh.World, mesh.Box, mesh.Culled, mesh.Layers.Mask, mesh.Seen, mesh.Casts, mesh.Receives)));
			Assert.Equal(expected.Select(mesh => before[mesh.Item3.M43]), parts.SelectMany(part => extracted.PreviousOf(part)));
			Assert.Equal((expected.Count, expected.Count), (extracted.Count, extracted.PreviousCount));
			Assert.InRange(expected.Count, 2500, 4500);
			Assert.Empty(h.Errors);
		}
		Check();
		// Fewer, and in other rows.
		foreach (var entity in entities.Take(500))
			entity.Delete();
		entities.RemoveRange(0, 500);
		Check();
		// Without shadows only what is seen, and nothing is asked of the two tags.
		sun.Get<DirectionalLight>().ShadowMapsEnabled = false;
		h.Frame();
		var seen = Enumerable.Range(0, extracted.Parts).SelectMany(part => extracted.MeshesOf(part)).ToArray();
		Assert.Equal(ExtractedAlone(world).Where(mesh => mesh.Seen).Select(mesh => mesh.Item3), seen.Select(mesh => mesh.World));
		Assert.All(seen, mesh => Assert.Equal((true, false, true), (mesh.Seen, mesh.Casts, mesh.Receives)));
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
			// Of two materials.
			Assert.Equal(["3D meshes", "3D meshes", "3D meshes before", "3D meshes before"], expected.Select(buffer => buffer.Item1).Order());
			Assert.All(expected, buffer => Assert.True(buffer.Item2.Length > 48 * 100));
			Assert.Equal(expected, Instances(together));
		}
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4)]
	public void ReportsAreThoseOfOneThread(int workers)
	{
		using var executor = new ThreadedSystemExecutor(workers);
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice(), executor: executor);
		h.App.FewThings = 1;
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var bumps = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { NormalMapTexture = h.Images.Add(Image.FromPixels(1, 1, [128, 128, 255, 255])) });
		var meshes = Enumerable.Range(0, 4).Select(_ => h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid())).ToArray();
		for (var i = 0; i < 400; i++)
			h.Spawn(new Mesh3d { Mesh = meshes[3 - i / 100] }, new MeshMaterial3d<StandardMaterial> { Material = bumps });
		h.Frame();
		h.Frame();
		Assert.Equal(meshes.Reverse().Select(GpuMeshes.NameOf), h.Errors.Select(error => error.Source));
		Assert.All(h.Errors, error => Assert.StartsWith("It has no tangents", error.Error.Message));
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
		Assert.Equal(Picture(0), Picture(4));
	}
}
