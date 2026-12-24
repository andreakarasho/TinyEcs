using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class Mesh2dTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private World World => _app.GetWorld();
	private Assets<Mesh> Meshes => _app.GetResource<Assets<Mesh>>();

	public Mesh2dTests() => Mesh2dPlugin.AddBounds(_app);

	private EntityView Spawn(Handle<Mesh> mesh) => World.Entity().Set(new Mesh2d { Mesh = mesh });

	private (Vector2 Min, Vector2 Max) Bounds(EntityView entity)
	{
		var bounds = World.Get<Bounds2d>(entity.ID);
		return (bounds.Min, bounds.Max);
	}

	private void AddCamera()
	{
		World.Entity().Set(new Window { LogicalSize = new(800, 600) }).Set(new PrimaryWindow());
		World.Entity().Set(new Camera2d());
	}

	private bool Seen(Handle<Mesh> mesh, Transform transform)
	{
		var entity = Spawn(mesh).Set(transform);
		_app.Update();
		return World.Get<ViewVisibility>(entity.ID).Value;
	}

	[Fact]
	public void RequiredByMesh2d()
	{
		var mesh = Spawn(default).ID;
		_app.Update();
		Assert.Equal(Vector3.One, World.Get<Transform>(mesh).Scale);
		Assert.True(World.Has<GlobalTransform>(mesh));
		Assert.Equal(Visibility.Inherited, World.Get<Visibility>(mesh));
		Assert.True(World.Has<InheritedVisibility>(mesh));
		Assert.True(World.Has<ViewVisibility>(mesh));
		Assert.True(World.Has<Bounds2d>(mesh));
	}

	[Fact]
	public void RequiredComponentsKeepWhatWasGiven()
	{
		ulong mesh = 0;
		_app.AddSystem((Commands commands) =>
		{
			mesh = commands.Spawn().Insert(new Mesh2d()).Insert(Transform.FromXY(3, 4)).Insert(Visibility.Hidden).Id;
		}).InStage(Stage.Startup).Build();
		_app.Update();
		Assert.Equal(new Vector3(3, 4, 0), World.Get<Transform>(mesh).Translation);
		Assert.Equal(Visibility.Hidden, World.Get<Visibility>(mesh));
	}

	[Fact]
	public void PluginKeepsTheHostsMeshes()
	{
		var meshes = new Assets<Mesh>();
		var app = new App(new World(), ThreadingMode.Single).AddResource(meshes);
		Mesh2dPlugin.AddBounds(app);
		Assert.Same(meshes, app.GetResource<Assets<Mesh>>());
	}

	[Fact]
	public void AlphaModes()
	{
		Assert.Equal(AlphaMode2d.Opaque, default);
		Assert.Equal(AlphaMode2d.Mode.Opaque, AlphaMode2d.Opaque.Kind);
		Assert.Equal(AlphaMode2d.Mode.Blend, AlphaMode2d.Blend.Kind);
		Assert.Equal(AlphaMode2d.Mode.Mask, AlphaMode2d.Mask(0.25f).Kind);
		Assert.Equal(0.25f, AlphaMode2d.Mask(0.25f).Threshold);
	}

	[Fact]
	public void BoundsSurroundThePositions()
	{
		// Off the origin on purpose: the bounds must not reach back to it.
		var triangle = Spawn(Meshes.Add(Mesh.Triangle(new(10, 20), new(30, 25), new(15, 40))));
		var rectangle = Spawn(Meshes.Add(Mesh.Rectangle(100, 40)));
		_app.Update();
		Assert.Equal((new(10, 20), new(30, 40)), Bounds(triangle));
		Assert.Equal((new(-50, -20), new(50, 20)), Bounds(rectangle));
	}

	[Fact]
	public void ScaledMeshIsCulledByItsScaledBounds()
	{
		AddCamera();
		var mesh = Meshes.Add(Mesh.Rectangle(20, 20));
		Assert.False(Seen(mesh, Transform.FromXY(430, 0)));
		Assert.True(Seen(mesh, Transform.FromXY(430, 0) with { Scale = new(4, 1, 1) }));
		Assert.True(Seen(mesh, Transform.FromXY(430, 0) with { Scale = new(-4, 1, 1) }));
		Assert.False(Seen(mesh, Transform.FromXY(430, 0) with { Scale = new(1, 4, 1) }));
	}

	[Fact]
	public void RotatedMeshIsCulledByItsRotatedBounds()
	{
		AddCamera();
		var bar = Meshes.Add(Mesh.Rectangle(100, 2));
		var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4);
		Assert.False(Seen(bar, Transform.FromXY(0, -330)));
		Assert.True(Seen(bar, Transform.FromXY(0, -330) with { Rotation = turned }));
		Assert.False(Seen(bar, Transform.FromXY(440, 0) with { Rotation = turned }));
	}

	[Fact]
	public void ChangedMeshIsSeenInTheSameFrame()
	{
		AddCamera();
		var mesh = Meshes.Add(Mesh.Rectangle(20, 20));
		var entity = Spawn(mesh).Set(Transform.FromXY(430, 0));
		var grow = false;
		_app.AddSystem((ResMut<Assets<Mesh>> meshes) =>
		{
			if (!grow)
				return;
			// The arrays are written after GetMut has marked the mesh.
			var positions = meshes.Value.GetMut(mesh).Positions;
			for (var i = 0; i < positions.Length; i++)
				positions[i] *= 10;
		}).InStage(Stage.Update).Build();
		_app.Update();
		Assert.False(World.Get<ViewVisibility>(entity.ID).Value);

		grow = true;
		_app.Update();
		Assert.Equal((new(-100, -100), new(100, 100)), Bounds(entity));
		Assert.True(World.Get<ViewVisibility>(entity.ID).Value);

		// Nothing drains the changes here: a second one must count all the same.
		_app.Update();
		Assert.Equal((new(-1000, -1000), new(1000, 1000)), Bounds(entity));
	}

	[Fact]
	public void BoundsAreComputedOncePerVersion()
	{
		var mesh = Meshes.Add(Mesh.Rectangle(20, 20));
		Assert.True(Meshes.TryGet(mesh, out var asset));
		_app.Update();
		var first = Spawn(mesh);
		_app.Update();

		// Behind the store's back: only a computation could see it.
		asset.Positions[0].X = 500;
		var second = Spawn(mesh);
		_app.Update();
		Assert.Equal((new(-10, -10), new(10, 10)), Bounds(first));
		Assert.Equal((new(-10, -10), new(10, 10)), Bounds(second));

		Meshes.GetMut(mesh);
		_app.Update();
		Assert.Equal(new(500, 10), Bounds(first).Max);
		Assert.Equal(new(500, 10), Bounds(second).Max);
	}

	[Fact]
	public void AnotherMeshOnTheEntityGivesItsBounds()
	{
		var small = Meshes.Add(Mesh.Rectangle(20, 20));
		var large = Meshes.Add(Mesh.Rectangle(200, 200));
		var entity = Spawn(small);
		_app.Update();
		World.Get<Mesh2d>(entity.ID).Mesh = large;
		_app.Update();
		Assert.Equal((new(-100, -100), new(100, 100)), Bounds(entity));
	}

	[Fact]
	public void RemovedOrMissingMeshHasNoBounds()
	{
		var mesh = Meshes.Add(Mesh.Rectangle(20, 20));
		var removed = Spawn(mesh);
		var never = Spawn(default);
		var unknown = Spawn(new Handle<Mesh>(1000, 1));
		_app.Update();
		Assert.Equal((new(-10, -10), new(10, 10)), Bounds(removed));

		Meshes.Remove(mesh);
		_app.Update();
		Assert.Equal(default, Bounds(removed));
		Assert.Equal(default, Bounds(never));
		Assert.Equal(default, Bounds(unknown));

		// The next mesh takes the slot; the old handle does not name it.
		var next = Meshes.Add(Mesh.Rectangle(40, 40));
		Assert.Equal(mesh.Index, next.Index);
		var entity = Spawn(next);
		_app.Update();
		Assert.Equal(default, Bounds(removed));
		Assert.Equal((new(-20, -20), new(20, 20)), Bounds(entity));
	}

	[Fact]
	public void MeshWithoutPositionsHasNoBounds()
	{
		var empty = Spawn(Meshes.Add(new Mesh()));
		var none = Spawn(Meshes.Add(new Mesh { Positions = null! }));
		_app.Update();
		Assert.Equal(default, Bounds(empty));
		Assert.Equal(default, Bounds(none));
	}

	[Fact]
	public void BoundsLeaveOutBadPositions()
	{
		var some = Spawn(Meshes.Add(new() { Positions = [new(float.NaN, 0, 0), new(10, 20, 0), new(0, float.PositiveInfinity, 0), new(30, 40, 5), new(-90, 0, float.NaN), new(float.NegativeInfinity)] }));
		var none = Spawn(Meshes.Add(new() { Positions = [new(float.NaN), new(float.PositiveInfinity)] }));
		_app.Update();
		Assert.Equal((new(10, 20), new(30, 40)), Bounds(some));
		Assert.Equal(default, Bounds(none));
	}

	[Fact]
	public void BoundsAreOrdered() => Assert.Empty(_app.FindAmbiguities());

	[Fact]
	public void ReadersOfMeshesNeedNoOrder()
	{
		_app.AddSystem((Query<View<Mesh2d>> _) => { }).InStage(Stage.PostUpdate).Build();
		Assert.Empty(_app.FindAmbiguities());
	}

	private static Mesh Triangle() => new() { Positions = [new(1, 2, 3), new(4, 5, 6), new(7, 8, 9)] };

	[Fact]
	public void VertexLayout()
	{
		Assert.Equal(36, Unsafe.SizeOf<MeshVertex>());
		var floats = MemoryMarshal.Cast<MeshVertex, float>([new MeshVertex { Position = new(1, 2, 3), Uv = new(4, 5), Color = new(6, 7, 8, 9) }]);
		Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9], floats.ToArray());
	}

	[Fact]
	public void PacksEveryAttribute()
	{
		var mesh = Triangle();
		mesh.Uvs = [new(0, 1), new(1, 0), new(1, 1)];
		mesh.Colors = [new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 0.5f)];
		mesh.Indices = [2, 1, 0];
		List<MeshVertex> vertices = [default, default, default, default, default];
		Assert.Null(MeshVertex.Pack(mesh, vertices));
		Assert.Equal(3, vertices.Count);
		for (var i = 0; i < 3; i++)
			Assert.Equal((mesh.Positions[i], mesh.Uvs[i], mesh.Colors[i]), (vertices[i].Position, vertices[i].Uv, vertices[i].Color));
	}

	[Fact]
	public void MissingAttributesGetDefaults()
	{
		// What a former mesh left in the buffer must not show through.
		List<MeshVertex> vertices = [.. Enumerable.Repeat(new MeshVertex { Uv = new(9), Color = new(9) }, 3)];
		Assert.Null(MeshVertex.Pack(Triangle(), vertices));
		Assert.Equal(3, vertices.Count);
		Assert.Equal(new(7, 8, 9), vertices[2].Position);
		Assert.All(vertices, vertex => Assert.Equal((Vector2.Zero, Vector4.One), (vertex.Uv, vertex.Color)));
	}

	[Fact]
	public void EmptyMeshIsNoError()
	{
		List<MeshVertex> vertices = [default];
		Assert.Null(MeshVertex.Pack(new Mesh(), vertices));
		Assert.Empty(vertices);
		Assert.Null(MeshVertex.Pack(new Mesh { Uvs = [], Colors = [], Normals = [], Indices = [] }, vertices));
		Assert.Empty(vertices);
		Assert.Null(MeshVertex.Pack(new Mesh { Positions = null! }, vertices));
		Assert.Empty(vertices);
	}

	public static TheoryData<string, Action<Mesh>> Malformed => new()
	{
		{ "3 positions but 2 normals", mesh => mesh.Normals = new Vector3[2] },
		{ "3 positions but 2 UVs", mesh => mesh.Uvs = new Vector2[2] },
		{ "3 positions but 4 UVs", mesh => mesh.Uvs = new Vector2[4] },
		{ "3 positions but 0 colours", mesh => mesh.Colors = [] },
		{ "4 indices", mesh => mesh.Indices = [0, 1, 2, 0] },
		{ "index 3 ", mesh => mesh.Indices = [0, 1, 3] },
		{ "index 4294967295 ", mesh => mesh.Indices = [uint.MaxValue, 1, 2] },
		{ "4 positions", mesh => mesh.Positions = new Vector3[4] },
		{ "index 0 ", mesh => (mesh.Positions, mesh.Indices) = ([], [0, 1, 2]) },
		{ "0 positions but 3 UVs", mesh => (mesh.Positions, mesh.Uvs) = ([], new Vector2[3]) },
	};

	[Theory]
	[MemberData(nameof(Malformed))]
	public void MalformedMeshIsAnError(string expected, Action<Mesh> spoil)
	{
		var mesh = Triangle();
		spoil(mesh);
		List<MeshVertex> vertices = [default];
		Assert.Contains(expected, MeshVertex.Pack(mesh, vertices));
		Assert.Empty(vertices);

		// Bounds are computed before anything checks the mesh.
		Spawn(Meshes.Add(mesh));
		_app.Update();
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void MeshWithJointsWithoutSkinIsDrawnAsEver(bool with3d)
	{
		using var h = new RenderHarness(plugins: app =>
		{
			if (with3d)
				app.AddPlugin(new PbrPlugin());
		});
		var meshes = h.App.GetResource<Assets<Mesh>>();
		var material = h.App.GetResource<Assets<ColorMaterial>>().Add(new());
		// In front of it in the buffers, so that a wrong place would show.
		foreach (var (mesh, at) in new[] { (MeshBufferTests.WithJoints(Mesh.Circle(5)), -20), (Mesh.Circle(5), 20) })
			h.App.GetWorld().Entity().Set(Transform.FromXY(at, 0)).Set(new Mesh2d { Mesh = meshes.Add(mesh) }).Set(new MeshMaterial2d<ColorMaterial> { Material = material });

		static Mesh Coloured()
		{
			var mesh = Mesh.Triangle(new(-15, -15), new(15, -15), new(0, 15));
			mesh.Colors = [new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1)];
			return mesh;
		}
		var triangle = meshes.Add(Coloured());
		h.Spawn(new Mesh2d { Mesh = triangle }, new MeshMaterial2d<ColorMaterial> { Material = material });
		h.Frame();
		var expected = h.Render.ReadImage(h.Target);
		Assert.NotEqual((0, 0, 0, 255), h.Pixel(32, 32));

		meshes.GetMut(triangle) = MeshBufferTests.WithJoints(Coloured());
		h.Frame();
		Assert.Empty(h.Errors);
		// Nothing in 2D reads them, so without 3D they are not sent.
		Assert.Equal(with3d, h.Render.App.GetResource<GpuMeshes>()[triangle.Index].HasJoints);
		Assert.Equal(expected, h.Render.ReadImage(h.Target));
	}

	[Fact]
	public void IndexedMeshMayHaveAnyNumberOfVertices()
	{
		List<MeshVertex> vertices = [];
		Assert.Null(MeshVertex.Pack(Mesh.Rectangle(2, 2), vertices));
		Assert.Equal(4, vertices.Count);
	}

	[Fact]
	public void NoAllocationWhenWarm()
	{
		AddCamera();
		var changing = Meshes.Add(Mesh.Circle(10));
		Handle<Mesh>[] meshes = [changing, Meshes.Add(Mesh.Rectangle(20, 20)), default];
		for (var i = 0; i < 300; i++)
			Spawn(meshes[i % 3]).Set(Transform.FromXY(i * 4, 0));
		List<MeshVertex> vertices = [];

		void Frame()
		{
			MeshVertex.Pack(Meshes.GetMut(changing), vertices);
			_app.Update();
		}

		for (var i = 0; i < 50; i++)
			Frame();

		// The least of a few runs: the runtime itself may allocate once in a while.
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 100; i++)
				Frame();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
	}
}
