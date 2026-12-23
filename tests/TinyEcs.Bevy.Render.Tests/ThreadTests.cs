using System.Numerics;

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
}
