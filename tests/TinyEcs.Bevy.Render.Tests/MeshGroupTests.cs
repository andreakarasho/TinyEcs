using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>One draw for all that is alike, and the draws and instances in the order that sorting gives.</summary>
public class MeshGroupTests
{
	private readonly Random _random = new(1);

	// The calls of each part, as (view, group).
	private static void Check(MeshGroups groups, int views, (int View, ulong Group)[][] calls)
	{
		groups.Begin(views, calls.Length);
		// Parts run at the same time: here their calls take turns.
		for (var i = 0; i < calls.Max(part => part.Length); i++)
		{
			for (var part = 0; part < calls.Length; part++)
			{
				if (i < calls[part].Length)
					groups.Add(part, calls[part][i].View, calls[part][i].Group);
			}
		}
		groups.Settle();

		var sorted = calls.SelectMany((part, number) => part.Select((call, i) => (call.View, call.Group, Part: number, Call: i))).OrderBy(call => call.View).ThenBy(call => call.Group).ToArray();
		Assert.Equal(sorted.Length, groups.Total);
		for (var part = calls.Length - 1; part >= 0; part--)
		{
			for (var i = 0; i < calls[part].Length; i++)
				Assert.Equal((calls[part][i].View, calls[part][i].Group, part, i), sorted[groups.Place(part)]);
		}
		for (var view = 0; view < views; view++)
		{
			var expected = sorted.Select((call, place) => (call.View, call.Group, Place: place)).Where(call => call.View == view).GroupBy(call => call.Group);
			Assert.Equal(expected.Select(group => (group.Key, group.First().Place, group.Count())), groups.Of(view).ToArray());
		}
	}

	private (int, ulong)[][] Calls(int views, int parts, int most, ulong[] groups)
		=> [.. Enumerable.Range(0, parts).Select(_ => Enumerable.Range(0, _random.Next(most)).Select(_ => (_random.Next(views), groups[_random.Next(groups.Length)])).ToArray())];

	[Fact]
	public void PlacesAreThoseOfAStableSort()
	{
		var groups = new MeshGroups();
		ulong[] all = [0, ulong.MaxValue, 1, 1ul << 32, 1ul << 32 | 1, 2ul << 32 | 2, .. Enumerable.Range(0, 60).Select(_ => (ulong)_random.NextInt64())];
		for (var frame = 0; frame < 200; frame++)
		{
			var views = 1 + _random.Next(6);
			Check(groups, views, Calls(views, 1 + _random.Next(10), 80, [.. all.Where(_ => _random.Next(3) > 0)]));
		}
	}

	[Fact]
	public void EmptyViewsAndNoMeshes()
	{
		var groups = new MeshGroups();
		Check(groups, 3, [[]]);
		Check(groups, 0, [[], []]);
		Check(groups, 5, [[], [(3, 8), (1, 8), (3, 2)], []]);
		Check(groups, 5, [[], []]);
		Check(groups, 5, [[(4, 2)]]);
	}

	[Fact]
	public void GroupsComeAndGo()
	{
		var groups = new MeshGroups();
		(int, ulong)[][] calls = [new (int, ulong)[200], new (int, ulong)[200], new (int, ulong)[200]];
		var next = 0ul;
		void Fill()
		{
			// Half of them are new in each frame, and stay for two.
			foreach (var part in calls)
			{
				for (var i = 0; i < part.Length; i++)
					part[i] = (i % 2, next + (ulong)(i * 7 % 100));
			}
			next += 50;
		}
		for (var frame = 0; frame < 50; frame++)
		{
			Fill();
			Check(groups, 2, calls);
		}
		// What is gone is forgotten: otherwise it would grow.
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var frame = 0; frame < 5000; frame++)
		{
			Fill();
			Count(groups, 2, calls);
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	private static int Count(MeshGroups groups, int views, (int View, ulong Group)[][] calls)
	{
		groups.Begin(views, calls.Length);
		for (var part = 0; part < calls.Length; part++)
		{
			foreach (var (view, group) in calls[part])
				groups.Add(part, view, group);
		}
		groups.Settle();
		var sum = 0;
		for (var part = 0; part < calls.Length; part++)
		{
			for (var i = 0; i < calls[part].Length; i++)
				sum += groups.Place(part);
		}
		return sum + groups.Of(0).Length;
	}

	[Fact]
	public void WarmCountingAllocatesNothing()
	{
		var groups = new MeshGroups();
		var calls = Calls(4, 6, 2000, [.. Enumerable.Range(0, 300).Select(i => (ulong)i << 20)]);
		for (var i = 0; i < 3; i++)
			Count(groups, 4, calls);
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			Count(groups, 4, calls);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	private static RenderHarness Cubes(BlankDevice device, int count, int materials, out Handle<Mesh>[] meshes, out Handle<StandardMaterial>[] paint)
	{
		var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 40)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		meshes = [.. Enumerable.Range(0, 2).Select(_ => h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()))];
		paint = [.. Enumerable.Range(0, materials).Select(_ => h.App.GetResource<Assets<StandardMaterial>>().Add(new()))];
		for (var i = 0; i < count; i++)
			world.Entity().Set(Transform.FromXYZ(i % 10 - 5, i / 10 % 10 - 5, i / 100)).Set(new Mesh3d { Mesh = meshes[0] }).Set(new MeshMaterial3d<StandardMaterial> { Material = paint[i % materials] });
		return h;
	}

	private static BlankDevice.DrawCall[] InCamera(BlankDevice device) => [.. device.Drawn.Where(draw => device.Passes[draw.Pass] == "camera pass")];

	[Fact]
	public void OneItemPerGroup()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Cubes(device, 1000, 10, out _, out _);
		h.Frame();
		var draws = InCamera(device);
		Assert.Equal(10, h.Render.App.GetResource<RenderPhases>()[0].Opaque.Count);
		Assert.Equal(10, draws.Length);
		Assert.All(draws, draw => Assert.Equal(100, draw.Instances));
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[InlineData(null)]
	[InlineData(0)]
	[InlineData(4)]
	public void DrawsAreThoseOfToday(int? workers)
	{
		using var scene = new MeshScene(workers, 600);
		for (var frame = 0; frame < 5; frame++)
		{
			scene.Frame();
			if (frame < 2)
				continue; // in which the meshes get a component that says where they were
			var (expected, actual) = (scene.Expected(), scene.Actual());
			Assert.Equal(expected.Select(pass => pass.Pass), actual.Select(pass => pass.Pass));
			for (var pass = 0; pass < expected.Count; pass++)
			{
				Assert.Equal(expected[pass].Draws.Select(draw => draw.Length), actual[pass].Draws.Select(draw => draw.Length));
				for (var draw = 0; draw < expected[pass].Draws.Length; draw++)
					Assert.True(expected[pass].Draws[draw].SequenceEqual(actual[pass].Draws[draw]), $"{expected[pass].Pass} {pass}, draw {draw}");
			}
			Assert.Equal(expected.Sum(pass => pass.Draws.Length), scene.Phases.Batches);

			// All kinds are there, else it would show nothing.
			Assert.Equal((1, 3 * 4 + 1 + 6), (expected.Count(pass => pass.Pass == "prepass"), expected.Count(pass => pass.Pass == "shadow pass")));
			Assert.All(expected.Where((pass, i) => pass.Pass != "camera pass" || i == expected.Count - 1), pass => Assert.Contains(pass.Draws, draw => draw.Length > 2));
			Assert.All(new[] { 0, 1, 3 }, view => Assert.True(scene.Phases[view] is { Opaque.Count: > 10, AlphaMask.Count: > 3, Transparent.Count: > 5 }));
		}
	}

	[Fact]
	public void MaterialOrMeshIsRemoved()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Cubes(device, 100, 4, out var meshes, out var paint);
		int[] Drawn()
		{
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.Empty(device.Mistakes);
			return [.. InCamera(device).Select(draw => draw.Instances)];
		}
		var world = h.App.GetWorld();
		var other = h.Spawn(new Mesh3d { Mesh = meshes[1] }, new MeshMaterial3d<StandardMaterial> { Material = paint[2] });
		Assert.Equal([25, 25, 25, 1, 25], Drawn());
		h.App.GetResource<Assets<StandardMaterial>>().Remove(paint[1]);
		Assert.Equal([25, 25, 1, 25], Drawn());
		h.App.GetResource<Assets<Mesh>>().Remove(meshes[1]);
		Assert.Equal([25, 25, 25], Drawn());
		// Another one in its place is not that.
		h.App.GetResource<Assets<StandardMaterial>>().Add(new());
		Assert.Equal([25, 25, 25], Drawn());
		h.App.GetResource<Assets<Mesh>>().Remove(meshes[0]);
		Assert.Empty(Drawn());
	}

	[Fact]
	public void NothingInView()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Cubes(device, 100, 4, out _, out _);
		foreach (var (_, transform, _) in h.App.GetWorld().Query<Data<Transform, Mesh3d>>())
			transform.Ref.Translation.Z += 100;
		h.Frame();
		h.Frame();
		Assert.True(h.Render.App.GetResource<RenderPhases>()[0] is { Opaque.Count: 0, AlphaMask.Count: 0, Transparent.Count: 0 });
		Assert.Empty(InCamera(device));
		Assert.DoesNotContain("3D meshes", device.Live);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}
}
