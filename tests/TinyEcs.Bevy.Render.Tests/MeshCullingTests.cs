using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What the views see of a table, against the tests of <see cref="Frustum"/> and <see cref="Aabb"/>, and against a plain loop.</summary>
public class MeshCullingTests
{
	private const float Infinity = float.PositiveInfinity, NaN = float.NaN;

	private readonly Random _random = new(1);

	private float Between(float min, float max) => min + _random.NextSingle() * (max - min);

	private Vector3 Vector(float size) => new(Between(-size, size), Between(-size, size), Between(-size, size));

	private Quaternion Turn() => Quaternion.Normalize(new(Vector(1), Between(0.01f, 1)));

	/// <summary>A view as the renderer has it, and what it is made from.</summary>
	internal readonly record struct Eye(CullView View, Frustum Frustum, RenderLayers Layers, bool IsCamera, Vector3 Position, float? Range)
	{
		public static Eye Of(in ExtractedView camera) => new(CullView.Of(camera), camera.Frustum, camera.Layers, true, camera.WorldPosition, null);

		public static Eye Of(in ShadowView map) => new(CullView.Of(map), map.Frustum, map.Layers, false, map.Position, map.IsOfCube ? map.Range : null);
	}

	private Eye Camera(Matrix4x4 world, Projection projection, RenderLayers layers)
	{
		Assert.True(Matrix4x4.Invert(world, out var viewFromWorld));
		return Eye.Of(new ExtractedView { Is3d = true, Layers = layers, WorldPosition = world.Translation, Frustum = Frustum.From(viewFromWorld * projection.Matrix(new(1920, 1080)), world, projection.Far) });
	}

	// One side of a point light, as ShadowMaps has it.
	private Eye Side(Vector3 at, Quaternion turn, float range, RenderLayers layers)
	{
		var world = Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
		Assert.True(Matrix4x4.Invert(world, out var viewFromWorld));
		var clipFromWorld = viewFromWorld * new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, -1, 0, 0, 0.1f, 0);
		return Eye.Of(new ShadowView { Frustum = Frustum.From(clipFromWorld, world, range), Layers = layers, IsOfCube = true, Position = at, Range = range });
	}

	private RenderLayers Layers() => new() { Mask = _random.Next(4) == 0 ? (uint)_random.Next(8) : 1 };

	internal Eye AnyEye()
	{
		var at = Vector(_random.Next(8) == 0 ? 10_000 : 30);
		// Mirrored and stretched in some.
		var scale = _random.Next(4) == 0 ? new Vector3(-1, Between(0.5f, 2), 1) : Vector3.One;
		var world = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(_random.Next(4) == 0 ? Quaternion.Identity : Turn()) * Matrix4x4.CreateTranslation(at);
		switch (_random.Next(5))
		{
			case 0: return Camera(world, Projection.Perspective(Between(0.3f, 2)), Layers());
			case 1: return Camera(world, Projection.Perspective(far: Infinity), Layers());
			case 2: return Camera(world, new() { ScalingMode = ScalingMode.FixedVertical(Between(5, 60)), Near = Between(-5, 5), Far = 100 }, Layers());
			case 3: return Side(at, Turn(), _random.Next(8) == 0 ? Infinity : Between(5, 60), Layers());
			default:
				// A cascade, that has nothing in front of its near plane.
				Assert.True(Matrix4x4.Invert(world, out var viewFromWorld));
				var clip = new Projection { ScalingMode = ScalingMode.FixedVertical(Between(5, 60)), Near = 0, Far = 80 }.Matrix(new(100, 100));
				return Eye.Of(new ShadowView { Frustum = Frustum.From(viewFromWorld * clip, world, 80, hasNear: false), Layers = Layers(), Position = at });
		}
	}

	internal readonly record struct Thing(Matrix4x4 World, Aabb Box, bool Culled, bool Casts, bool Blends, RenderLayers Layers)
	{
		public CullBounds Bounds(int group = 0) => CullBounds.Of(new(World), Box, Culled, Casts, Blends, Layers, group);
	}

	internal Thing AnyThing(in Eye eye)
	{
		float Scale() => _random.Next(10) switch { 0 => 0, < 4 => Between(-3, 0), _ => Between(0.1f, 3) };
		var world = Matrix4x4.CreateScale(Scale(), Scale(), Scale()) * Matrix4x4.CreateFromQuaternion(Turn());
		// Turned after it was stretched: axes that are not at right angles.
		if (_random.Next(4) == 0)
			world = world * Matrix4x4.CreateScale(1, 2, 1) * Matrix4x4.CreateFromQuaternion(Turn());
		var size = _random.Next(6) switch { 0 => 1e-3f, 1 => 100, _ => 5 };
		Aabb box = new() { Center = Vector(5), HalfExtents = Vector3.Abs(Vector(size)) };
		world.Translation = eye.Position + Vector(40);
		// Of a mesh that was made far away from its origin, and is put where the others are.
		if (_random.Next(8) == 0)
		{
			box.Center += Vector(1e4f);
			world.Translation -= Vector3.TransformNormal(box.Center, world);
		}
		if (_random.Next(3) == 0)
		{
			// Moved until it touches a plane from outside.
			var plane = eye.Frustum.Planes[_random.Next(6)];
			var normal = plane.AsVector3();
			if (normal.Length() > 1e-6f && float.IsFinite(plane.W) && MathF.Abs(plane.W) < 1e10f)
			{
				var (distance, reach) = Distance(plane, box, world);
				world.Translation -= normal / normal.Length() * (float)(distance + reach);
			}
		}
		else if (eye.Range is { } range && float.IsFinite(range) && _random.Next(2) == 0)
		{
			// Moved until the nearest point of the box around it that is not turned is as far from the lamp as that shines, and in front of this side.
			var ahead = Vector3.Normalize((eye.Frustum.Planes[0] + eye.Frustum.Planes[1]).AsVector3());
			var nearest = Vector3.Normalize(ahead + Vector(0.3f)) * range;
			world.Translation = Vector3.Zero;
			var half = Vector3.Abs(new Vector3(world.M11, world.M12, world.M13) * box.HalfExtents.X) + Vector3.Abs(new Vector3(world.M21, world.M22, world.M23) * box.HalfExtents.Y)
				+ Vector3.Abs(new Vector3(world.M31, world.M32, world.M33) * box.HalfExtents.Z);
			world.Translation = eye.Position + nearest + Vector3.CopySign(half, nearest) - Vector3.Transform(box.Center, world);
		}
		return new(world, box, _random.Next(8) > 0, _random.Next(4) > 0, _random.Next(4) == 0, Layers());
	}

	// How far the middle of a box is on the inner side of a plane, and how far the box reaches, in metres.
	internal static (double Distance, double Reach) Distance(Vector4 plane, in Aabb box, in Matrix4x4 m)
	{
		double x = plane.X, y = plane.Y, z = plane.Z, length = Math.Sqrt(x * x + y * y + z * z);
		double Along(double a, double b, double c) => x * a + y * b + z * c;
		double alongX = Along(m.M11, m.M12, m.M13), alongY = Along(m.M21, m.M22, m.M23), alongZ = Along(m.M31, m.M32, m.M33);
		var distance = alongX * box.Center.X + alongY * box.Center.Y + alongZ * box.Center.Z + Along(m.M41, m.M42, m.M43) + plane.W;
		var reach = Math.Abs(alongX * box.HalfExtents.X) + Math.Abs(alongY * box.HalfExtents.Y) + Math.Abs(alongZ * box.HalfExtents.Z);
		return length == 0 ? (plane.W, 0) : (distance / length, reach / length);
	}

	[Fact]
	public void SeesWhatTheOldTestsSaw()
	{
		var (seen, touching, more) = (0, 0, 0);
		const int Pairs = 100_000;
		for (var i = 0; i < Pairs; i++)
		{
			var eye = AnyEye();
			var thing = AnyThing(eye);
			var isInside = !thing.Culled || eye.Frustum.Intersects(thing.Box, thing.World) && (eye.Range is not { } range || thing.Box.IsWithin(thing.World, eye.Position, range));
			var isAsked = eye.Layers.Intersects(thing.Layers) && (thing.Casts || eye.IsCamera) && !(eye.IsCamera && thing.Blends);
			var sees = eye.View.Sees(new(thing.World), thing.Bounds());
			seen += sees ? 1 : 0;
			if (sees == (isAsked && isInside))
				continue;
			more++;
			Assert.True(sees && isAsked, $"pair {i}: a thing is missing, or it is of another kind");

			// Outside, but by less than what floats are good for at numbers of this size.
			var size = (double)eye.Position.Length() + new Vector3(thing.World.M41, thing.World.M42, thing.World.M43).Length() + thing.Box.Center.Length() * 10 + thing.Box.HalfExtents.Length() * 10;
			foreach (var plane in eye.Frustum.Planes)
			{
				var (distance, reach) = Distance(plane, thing.Box, thing.World);
				Assert.True(distance + reach >= -1e-4 * size, $"pair {i}: outside by {-distance - reach}, of {size}");
				touching += Math.Abs(distance + reach) < 1e-4 * size ? 1 : 0;
			}
			if (eye.Range is { } reaches)
				Assert.True(thing.Box.IsWithin(thing.World, eye.Position, reaches + (float)(1e-4 * size)), $"pair {i}: out of range");
		}
		Assert.InRange(seen, Pairs / 10, Pairs * 9 / 10);
		// Else no pair was at an edge, and the test shows nothing about them.
		Assert.InRange(more, 10, Pairs / 10);
		Assert.True(touching >= 10);
	}

	private static void AssertFinite<T>(in T value, params int[] numbers) where T : unmanaged
	{
		var all = MemoryMarshal.Cast<T, float>(MemoryMarshal.CreateReadOnlySpan(in value, 1));
		for (var i = 0; i < all.Length; i++)
			Assert.True(numbers.Contains(i) || float.IsFinite(all[i]), $"number {i} is {all[i]}");
	}

	private static void AssertFinite(in CullBounds bounds) => AssertFinite(bounds, 3, 7);

	private static void AssertFinite(in CullView view) => AssertFinite(view, 28, 29, 30, 31);

	[Fact]
	public void NumbersThatAreNotFinite()
	{
		Assert.Equal((32, 128, 48), (Marshal.SizeOf<CullBounds>(), Marshal.SizeOf<CullView>(), Marshal.SizeOf<MeshInstance>()));
		var eye = Camera(Matrix4x4.Identity, Projection.Perspective(), new());
		Aabb box = new() { Center = new(1, 2, 3), HalfExtents = new(1) };
		var ahead = Matrix4x4.CreateTranslation(0, 0, -10);

		// A matrix or a box that is no number: outside of everything, unless it is not to be culled.
		foreach (var bad in new[] { NaN, Infinity, -Infinity })
		{
			for (var number = 0; number < 12; number++)
			{
				var world = ahead;
				world[number / 3, number % 3] = bad;
				Check(world, box, isSeen: false);
			}
		}
		for (var number = 0; number < 3; number++)
		{
			var (center, half) = (box.Center, box.HalfExtents);
			center[number] = NaN;
			half[number] = NaN;
			Check(ahead, box with { Center = center }, isSeen: false);
			Check(ahead, box with { HalfExtents = half }, isSeen: false);
		}

		// Too large to be computed with: seen by all, also from behind.
		foreach (var huge in new[] { 1e16f, 1e38f, Infinity, -Infinity })
		{
			for (var number = 0; number < 3; number++)
			{
				var (center, half) = (box.Center, box.HalfExtents);
				center[number] = huge;
				half[number] = huge;
				Check(ahead, box with { HalfExtents = half }, isSeen: true);
				Check(ahead, box with { Center = center }, isSeen: true);
				if (float.IsInfinity(huge))
					continue;
				var world = ahead;
				world[number, number] = huge;
				Check(world, box, isSeen: true);
				world = ahead;
				world[3, number] = huge;
				Check(world, box, isSeen: true);
			}
		}
		// Two are more than a float holds when they are added, but each is a number.
		foreach (var two in new[] { new Vector3(2e38f, 2e38f, 0), new Vector3(0, -2e38f, -2e38f) })
		{
			Check(Matrix4x4.CreateTranslation(two), box, isSeen: true);
			Check(new Matrix4x4(two.X, two.Y, two.Z, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, -10, 1), box, isSeen: true);
			Check(ahead, box with { Center = two }, isSeen: true);
			Check(ahead, box with { HalfExtents = two }, isSeen: true);
		}
		// Each is fine, but not what they give together.
		Check(Matrix4x4.CreateScale(1e10f), new() { Center = new(1e10f), HalfExtents = new(1) }, isSeen: true);

		// The limit of what is computed with: nothing on the way to the answer overflows, and it is right.
		foreach (var sign in new[] { 1, -1 })
		{
			Thing far = new(Matrix4x4.CreateTranslation(0, 0, sign * 1e14f), box, true, true, false, new());
			AssertFinite(far.Bounds());
			Assert.NotEqual(0u, far.Bounds().Group & CullBounds.Culled);
			var endless = Camera(Matrix4x4.Identity, Projection.Perspective(far: Infinity), new());
			var lamp = Side(default, Quaternion.Identity, Infinity, new());
			AssertFinite(endless.View);
			AssertFinite(lamp.View);
			Assert.Equal(sign < 0, endless.View.Sees(new(far.World), far.Bounds()));
			Assert.Equal(sign < 0, lamp.View.Sees(new(far.World), far.Bounds()));
		}

		// Views that are no numbers see nothing of what is culled, and all else.
		foreach (var bad in new[] { NaN, Infinity, -Infinity })
		{
			var frustum = Frustum.From(new Matrix4x4(bad, 0, 0, 0, 0, bad, 0, 0, 0, 0, bad, -1, 0, 0, bad, 0), Matrix4x4.CreateTranslation(bad, 0, 0), bad);
			var camera = CullView.Of(new ExtractedView { Frustum = frustum, Layers = new() });
			var map = CullView.Of(new ShadowView { Frustum = frustum, Layers = new(), IsOfCube = true, Position = new(bad), Range = bad });
			AssertFinite(camera);
			AssertFinite(map);
			Thing thing = new(ahead, box, true, true, false, new());
			Assert.False(camera.Sees(new(ahead), thing.Bounds()));
			Assert.False(map.Sees(new(ahead), thing.Bounds()));
			Assert.True(camera.Sees(new(ahead), (thing with { Culled = false }).Bounds()));
			Assert.True(map.Sees(new(ahead), (thing with { Culled = false }).Bounds()));
		}

		void Check(Matrix4x4 world, Aabb bad, bool isSeen)
		{
			Thing thing = new(world, bad, true, true, false, new() { Mask = 5 });
			var bounds = thing.Bounds(7);
			AssertFinite(bounds);
			Assert.Equal(isSeen ? 5u : 0, bounds.Layers);
			Assert.Equal(CullBounds.Casts | 7u, bounds.Group & ~(isSeen ? 0 : CullBounds.Culled));
			Assert.Equal(isSeen, eye.View.Sees(new(world), bounds));

			var unculled = (thing with { Culled = false }).Bounds(7);
			AssertFinite(unculled);
			Assert.Equal((5u, CullBounds.Casts | 7u), (unculled.Layers, unculled.Group));
			Assert.True(eye.View.Sees(new(world), unculled));
		}
	}

	// Each has one number that is infinite, or becomes that on the way.
	[Theory]
	[InlineData("camera with a far plane at minus infinity")]
	[InlineData("lamp with a range of minus infinity")]
	[InlineData("camera at the end of the numbers")]
	public void ViewsWithOneBadNumber(string kind)
	{
		var view = kind switch
		{
			"camera with a far plane at minus infinity" => Camera(Matrix4x4.Identity, Projection.Perspective(far: -Infinity), new()).View,
			"lamp with a range of minus infinity" => Side(default, Quaternion.Identity, -Infinity, new()).View,
			_ => Camera(Matrix4x4.CreateFromYawPitchRoll(0.5f, 0, 0) * Matrix4x4.CreateTranslation(3e38f, 0, 0), Projection.Perspective(), new()).View,
		};
		AssertFinite(view);
		var world = Matrix4x4.CreateTranslation(0, 0, -10);
		Assert.False(view.Sees(new(world), new Thing(world, new() { HalfExtents = new(1) }, true, true, false, new()).Bounds()));
	}

	// Things in groups that follow each other, some of them without anything.
	internal MeshTable Table(int things, int groups)
	{
		MeshTable table = new() { Count = things, Worlds = new MeshInstance[things + 3], Before = new MeshInstance[things + 3], Bounds = new CullBounds[things + 3] };
		int[] ends = [.. Enumerable.Range(1, groups).Select(i => i == groups ? things : _random.Next(things + 1)).Order()];
		for (var group = 0; group < groups; group++)
		{
			var first = group == 0 ? 0 : ends[group - 1];
			table.Groups.Add(new() { Key = (ulong)group, First = first, Count = ends[group] - first });
			for (var i = first; i < ends[group]; i++)
			{
				var world = Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Vector(40));
				table.Worlds[i] = new(world);
				table.Before[i] = new(world * Matrix4x4.CreateTranslation(1, 0, 0));
				table.Bounds[i] = CullBounds.Of(new(world), new() { HalfExtents = new(1) }, _random.Next(8) > 0, _random.Next(4) > 0, _random.Next(4) == 0, Layers(), group);
			}
		}
		return table;
	}

	private static void Check(CpuCulling culling, App app, MeshTable table, List<CullView> views, int cameras, GpuBuffer<MeshInstance> instances, GpuBuffer<MeshInstance> before)
	{
		culling.Run(app, table, views, cameras, instances, before);
		List<MeshInstance> expected = [], expectedBefore = [];
		for (var view = 0; view < views.Count; view++)
		{
			for (var group = 0; group < table.Groups.Count; group++)
			{
				var first = expected.Count;
				for (var i = table.Groups[group].First; i < table.Groups[group].First + table.Groups[group].Count; i++)
				{
					if (!views[view].Sees(table.Worlds[i], table.Bounds[i]))
						continue;
					expected.Add(table.Worlds[i]);
					if (view < cameras)
						expectedBefore.Add(table.Before[i]);
				}
				Assert.Equal((first, expected.Count - first), culling.Drawn(view, group));
			}
		}
		Assert.True(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(expected)).SequenceEqual(MemoryMarshal.AsBytes(instances.Items)));
		Assert.True(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(expectedBefore)).SequenceEqual(MemoryMarshal.AsBytes(before.Items)));
	}

	private static App AppWith(int workers) => new(new World(), new ThreadedSystemExecutor(workers)) { FewThings = 1 };

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void ResultsAreThoseOfALoop(int workers)
	{
		var app = AppWith(workers);
		using var executor = (ThreadedSystemExecutor)app._executor;
		// The same for all: what one table leaves behind must not show in the next.
		var culling = new CpuCulling();
		GpuBuffer<MeshInstance> instances = new("instances", BufferUsage.Vertex), before = new("before", BufferUsage.Vertex);
		foreach (var (things, groups, views) in new[] { (20_000, 3000, 5), (0, 0, 3), (0, 2, 2), (1, 1, 1), (31, 3, 60), (32, 1, 2), (33, 40, 4), (8192, 1, 3), (8193, 7, 2), (20_000, 1, 1), (500, 20, 0), (8193, 3000, 60) })
		{
			var table = Table(things, groups);
			List<CullView> all = [.. Enumerable.Range(0, views).Select(_ => AnyEye().View)];
			foreach (var cameras in new[] { 0, Math.Min(views, 2), views })
				Check(culling, app, table, all, cameras, instances, before);
			// No camera has a prepass.
			table.Before = [];
			Check(culling, app, table, all, 0, instances, before);
		}
	}

	[Fact]
	public void GroupsNobodySees()
	{
		var app = new App(new World(), new SequentialSystemExecutor());
		MeshTable table = new() { Count = 100, Worlds = new MeshInstance[100], Bounds = new CullBounds[100] };
		// Ten groups of ten, and every other one is behind the camera.
		for (var i = 0; i < 100; i++)
		{
			var world = Matrix4x4.CreateTranslation(0, 0, i / 10 % 2 == 0 ? 10 : -10);
			(table.Worlds[i], table.Bounds[i]) = (new(world), CullBounds.Of(new(world), new() { HalfExtents = new(1) }, true, true, false, new(), i / 10));
			if (i % 10 == 0)
				table.Groups.Add(new() { First = i, Count = 10 });
		}
		var culling = new CpuCulling();
		var instances = new GpuBuffer<MeshInstance>("instances", BufferUsage.Vertex);
		var camera = Camera(Matrix4x4.Identity, Projection.Perspective(), new()).View;
		culling.Run(app, table, [camera, camera], 0, instances, new("before", BufferUsage.Vertex));
		Assert.Equal(100, instances.Count);
		for (var view = 0; view < 2; view++)
		{
			for (var group = 0; group < 10; group++)
				Assert.Equal((view * 50 + group / 2 * 10, group % 2 * 10), culling.Drawn(view, group));
		}
	}

	[Fact]
	public void WarmRunAllocatesNothing()
	{
		var app = AppWith(4);
		using var executor = (ThreadedSystemExecutor)app._executor;
		var culling = new CpuCulling();
		var table = Table(20_000, 3000);
		List<CullView> views = [.. Enumerable.Range(0, 7).Select(_ => AnyEye().View)];
		GpuBuffer<MeshInstance> instances = new("instances", BufferUsage.Vertex), before = new("before", BufferUsage.Vertex);
		void Run(int times)
		{
			for (var i = 0; i < times; i++)
				culling.Run(app, table, views, 3, instances, before);
		}
		Run(10);
		// The least of some rounds: see WorkerBytes.OfWarmFrames.
		var least = long.MaxValue;
		for (var round = 0; round < 5 && least > 0; round++)
		{
			var bytes = WorkerBytes.Of(app);
			Run(60);
			least = Math.Min(least, WorkerBytes.Of(app) - bytes);
		}
		Assert.Equal(0, least);
	}
}
