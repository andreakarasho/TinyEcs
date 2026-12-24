using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class Mesh3dTests : Scene3d
{
	/// <summary>Shows a direction as a colour: the normal, or the bitangent. It says nothing of culling, so its back is culled.</summary>
	private struct DirectionMaterial : IMaterial<DirectionMaterial>
	{
		public float Bitangent;

		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Bitangent);

		public static void AddTo(RenderHarness h) => h.App.AddPlugin(new MaterialPlugin<DirectionMaterial>
		{
			FragmentShader = h.Shaders.Add(new() { ImportName = "test::direction", Source = """
				#import tinyecs::mesh3d
				@group(2) @binding(0) var<uniform> bitangent: f32;
				@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
					let b = in.world_tangent.w * cross(in.world_normal, in.world_tangent.xyz);
					return vec4f(select(in.world_normal, b, bitangent > 0.0) * 0.5 + 0.5, 1);
				}
				""" }),
		});
	}

	private static readonly (Vector3 Normal, Color Color)[] Sides =
	[
		(Vector3.UnitX, Color.Red), (-Vector3.UnitX, Color.Green), (Vector3.UnitY, Color.Blue),
		(-Vector3.UnitY, Color.Srgb(1, 1, 0)), (Vector3.UnitZ, Color.Srgb(0, 1, 1)), (-Vector3.UnitZ, Color.Srgb(1, 0, 1)),
	];

	private static Mesh ColouredCube()
	{
		var mesh = Mesh.Cuboid();
		mesh.Colors = Array.ConvertAll(mesh.Normals!, normal => Sides.Single(side => side.Normal == normal).Color.ToLinear());
		return mesh;
	}

	private void Shows(Color color)
	{
		var linear = color.ToLinear();
		ShowsLinear(linear.X, linear.Y, linear.Z);
	}

	private Vector3 Direction()
	{
		var (r, g, b, _) = Pixel();
		var linear = Color.Srgb(r / 255f, g / 255f, b / 255f).ToLinear();
		return new Vector3(linear.X, linear.Y, linear.Z) * 2 - Vector3.One;
	}

	private void PointsAlong(Vector3 expected)
	{
		Frame();
		Assert.True(Vector3.Distance(Vector3.Normalize(expected), Direction()) < 0.02f, $"expected {Vector3.Normalize(expected)}, got {Direction()}");
	}

	[GpuFact]
	public void Requires()
	{
		var entity = World.Entity().Set(new Mesh3d()).ID;
		Frame();
		Assert.Equal(Vector3.One, World.Get<Transform>(entity).Scale);
		Assert.True(World.Has<Visibility>(entity) && World.Has<Aabb>(entity) && World.Has<GlobalTransform>(entity));
	}

	[GpuFact]
	public void UnlitCubeShowsItsColour()
	{
		Cube(Unlit(Color.FromHex(0xC86432FF)));
		Frame();
		var (r, g, b, a) = Pixel();
		Assert.InRange(r, 199, 201);
		Assert.InRange(g, 99, 101);
		Assert.InRange(b, 49, 51);
		Assert.Equal(255, a);
		// Its front is 17 pixels wide.
		Assert.Equal((Black, Black, Black), (Pixel(0, 0), Pixel(22, 32), Pixel(32, 42)));
		Assert.Equal((Pixel(), Pixel()), (Pixel(25, 32), Pixel(32, 39)));
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void NearerCoversFarther(bool nearerFirst)
	{
		Action[] spawn = [() => Cube(Unlit(Color.Green), Transform.FromXYZ(0, 0, 1)), () => Cube(Unlit(Color.Red), new Transform { Scale = new(2, 2, 1) })];
		spawn[nearerFirst ? 0 : 1]();
		spawn[nearerFirst ? 1 : 0]();
		Frame();
		Assert.Equal((Green, Red), (Pixel(), Pixel(32, 18)));
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void NearerCoversFartherAtADistance(bool nearerFirst)
	{
		var quad = Meshes.Add(Mesh.Rectangle(100, 100));
		void Add(Color color, float z) => Spawn(quad, Unlit(color), Transform.FromXYZ(0, 0, z));
		if (nearerFirst)
			Add(Color.Green, -495);
		Add(Color.Red, -495.05f);
		if (!nearerFirst)
			Add(Color.Green, -495);
		Frame();
		for (var i = 28; i < 36; i++)
			Assert.Equal((Green, Green), (Pixel(i, 32), Pixel(32, i)));
	}

	[GpuFact]
	public void FaceTowardsTheCameraShows()
	{
		var cube = Spawn(Meshes.Add(ColouredCube()), Unlit(Color.White));
		var seen = new HashSet<(int, int, int, int)>();
		foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY })
		{
			for (var turn = 0; turn < 4; turn++)
			{
				var rotation = Quaternion.CreateFromAxisAngle(axis, turn * MathF.PI / 2);
				World.Get<Transform>(cube).Rotation = rotation;
				Frame();
				Shows(Sides.Single(side => Vector3.Transform(side.Normal, rotation).Z > 0.9f).Color);
				seen.Add(Pixel());
			}
		}
		Assert.Equal(6, seen.Count);
	}

	[GpuTheory]
	[InlineData(CullMode.Back, true, false)]
	[InlineData(CullMode.None, true, true)]
	[InlineData(CullMode.Front, false, true)]
	public void BackFacesAreCulled(CullMode cull, bool above, bool below)
	{
		Spawn(Meshes.Add(Mesh.Plane3d()), Unlit(Color.Red) with { CullMode = cull });
		foreach (var (y, shown) in new[] { (5, above), (-5, below) })
		{
			World.Get<Transform>(_camera) = LookingFrom(0, y, 0);
			Frame();
			Assert.Equal((y, shown ? Red : Black), (y, Pixel()));
		}
	}

	[GpuFact]
	public void MirroredIsNotInsideOut()
	{
		var cube = Spawn(Meshes.Add(ColouredCube()), Unlit(Color.White));
		var parent = World.Entity().Set(new Transform()).ID;
		World.AddChild(parent, cube);
		Vector3 mirrored = new(-1, 1, 1), stretched = new(1, -2, 1), turned = new(-1, -1, 1);
		foreach (var (own, parents) in new[] { (mirrored, Vector3.One), (Vector3.One, mirrored), (stretched, Vector3.One), (mirrored, stretched), (turned, Vector3.One) })
		{
			World.Get<Transform>(cube).Scale = own;
			World.Get<Transform>(parent).Scale = parents;
			Frame();
			Shows(Sides[4].Color);
		}
	}

	[GpuTheory]
	[InlineData(false, false)]
	[InlineData(false, true)]
	[InlineData(true, false)]
	[InlineData(true, true)]
	public void MirroredCameraDoesNotTurnObjectsInsideOut(bool byParent, bool mirroredObject)
	{
		DirectionMaterial.AddTo(_h);
		Vector3 mirrored = new(-1, 1, 1);
		var parent = World.Entity().Set(new Transform()).ID;
		World.AddChild(parent, _camera);
		World.Get<Transform>(byParent ? parent : _camera).Scale = mirrored;

		var own = new Transform { Scale = mirroredObject ? mirrored : Vector3.One };
		var cube = Spawn(Meshes.Add(ColouredCube()), Unlit(Color.White) with { CullMode = CullMode.Back }, own);
		Frame();
		Shows(Sides[4].Color);

		// Normals and tangents are of the world, whoever looks.
		World.Get<Visibility>(cube) = Visibility.Hidden;
		var normal = Vector3.Normalize(new(0.6f, 0.2f, 0.8f));
		var mesh = Mesh.Rectangle(2, 2);
		mesh.Normals = [normal, normal, normal, normal];
		var tilted = Spawn(Meshes.Add(mesh), new DirectionMaterial(), own);
		PointsAlong(normal * own.Scale);
		World.Get<Visibility>(tilted) = Visibility.Hidden;
		mesh = Mesh.Rectangle(2, 2);
		mesh.Tangents = [new(1, 0, 0, 1), new(1, 0, 0, 1), new(1, 0, 0, 1), new(1, 0, 0, 1)];
		Spawn(Meshes.Add(mesh), new DirectionMaterial { Bitangent = 1 }, own);
		PointsAlong(Vector3.UnitY);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void MirroredCameraBesideAnother(bool mirroredFirst)
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		World.Get<Transform>(mirroredFirst ? _camera : other).Scale = new(-1, 1, 1);
		Spawn(Meshes.Add(ColouredCube()), Unlit(Color.White) with { CullMode = CullMode.Back });
		Frame();
		var near = Sides[4].Color.ToLinear();
		ShowsLinear(near.X, near.Y, near.Z, 16);
		ShowsLinear(near.X, near.Y, near.Z, 48);
	}

	// Not both at once: see Mesh3dDrawer.IsMirrored.
	[GpuFact]
	public void FlatPlaneAndMirroredPlaneShow()
	{
		var plane = Spawn(Meshes.Add(Mesh.Plane3d()), Unlit(Color.Red), new Transform { Scale = new(1, 0, 1) });
		World.Get<Transform>(_camera) = LookingFrom(0, 5, 0);
		Frame();
		Assert.Equal(Red, Pixel());
		World.Get<Transform>(plane).Scale = new(-1, 1, 1);
		Frame();
		Assert.Equal(Red, Pixel());
	}

	// The normal and the bitangent of a stretched and mirrored object, by itself and in a turned parent.
	[GpuFact]
	public void NormalsAndTangentsFollowTheObject()
	{
		DirectionMaterial.AddTo(_h);
		var normal = Vector3.Normalize(new(0.6f, 0.2f, 0.8f));
		var mesh = Mesh.Rectangle(2, 2);
		mesh.Normals = [normal, normal, normal, normal];
		var tilted = Spawn(Meshes.Add(mesh), new DirectionMaterial());
		mesh = Mesh.Rectangle(2, 2);
		mesh.Tangents = [new(1, 0, 0, 1), new(1, 0, 0, 1), new(1, 0, 0, 1), new(1, 0, 0, 1)];
		var upright = Spawn(Meshes.Add(mesh), new DirectionMaterial { Bitangent = 1 });
		var parent = World.Entity().ID;
		World.AddChild(parent, tilted);
		World.AddChild(parent, upright);
		Frame();

		Vector3[] scales = [Vector3.One, new(4, 1, 1), new(-1, 1, 1), new(-3, -2, 1), new(1, -2, 5), new(0.01f)];
		Transform[] parents = [new(), new() { Rotation = Quaternion.CreateFromYawPitchRoll(0.4f, -0.3f, 0.5f), Scale = new(-1, 2, 1) }];
		foreach (var scale in scales)
		{
			// Near enough that the small one covers the centre.
			World.Get<Transform>(_camera) = LookingFrom(0, 0, scale.X == 0.01f ? 0.15f : 5);
			foreach (var outer in parents)
			{
				World.Entity(parent).Set(outer);
				World.Get<Transform>(tilted).Scale = World.Get<Transform>(upright).Scale = scale;
				var world = new Transform { Scale = scale }.ToMatrix() * outer.ToMatrix();
				Matrix4x4.Invert(world, out var inverse);

				(World.Get<Visibility>(tilted), World.Get<Visibility>(upright)) = (Visibility.Visible, Visibility.Hidden);
				PointsAlong(Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse)));
				(World.Get<Visibility>(tilted), World.Get<Visibility>(upright)) = (Visibility.Hidden, Visibility.Visible);
				PointsAlong(Vector3.TransformNormal(Vector3.UnitY, world));
			}
		}
	}

	// The tip of a cone has no normal. Not a number there would spoil every triangle at it.
	[GpuFact]
	public void ZeroNormalStaysZero()
	{
		DirectionMaterial.AddTo(_h);
		Spawn(Meshes.Add(Mesh.Cone(1, 2)), new DirectionMaterial(), new Transform { Scale = new(1, 1.2f, 1) });
		Frame();
		Assert.InRange(Direction().Z, 0.3f, 0.7f); // half way to the tip, so half as long
	}

	[GpuFact]
	public void MeshWithoutNormalsDraws()
	{
		DirectionMaterial.AddTo(_h);
		var mesh = Mesh.Cuboid();
		mesh.Normals = null;
		var handle = Meshes.Add(mesh);
		var cube = Spawn(handle, Unlit(Color.Red));
		Frame();
		Assert.Equal(Red, Pixel());
		Assert.True(Meshes.TryGet(handle, out var kept));
		Assert.Null(kept.Normals);

		World.Get<Visibility>(cube) = Visibility.Hidden;
		Spawn(handle, new DirectionMaterial());
		PointsAlong(Vector3.UnitZ);
	}

	[GpuFact]
	public void AabbFollowsTheMesh()
	{
		var mesh = Mesh.Cuboid(1, 2, 3);
		for (var i = 0; i < mesh.Positions.Length; i++)
			mesh.Positions[i].X += 0.25f;
		var handle = Meshes.Add(mesh);
		var entity = Spawn(handle, Unlit(Color.Red));
		Frame();
		Assert.Equal((new Vector3(0.25f, 0, 0), new Vector3(0.5f, 1, 1.5f)), (World.Get<Aabb>(entity).Center, World.Get<Aabb>(entity).HalfExtents));
		Assert.Equal(Red, Pixel());

		foreach (ref var position in Meshes.GetMut(handle).Positions.AsSpan())
			position *= 2;
		Frame();
		Assert.Equal((new Vector3(0.5f, 0, 0), new Vector3(1, 2, 3)), (World.Get<Aabb>(entity).Center, World.Get<Aabb>(entity).HalfExtents));

		Meshes.GetMut(handle) = new();
		Frame();
		Assert.Equal(default, World.Get<Aabb>(entity));
		Assert.Equal((Black, 0), (Pixel(), Phases.Batches));
	}

	[GpuFact]
	public void OutOfViewIsNotQueued()
	{
		// The GPU finds that later: all is queued then.
		_h.CullsOnGpu(false);
		// A material for each: those that share one are one item.
		Handle<StandardMaterial> Paint() => Standard.Add(Unlit(Color.Red));
		var cube = Meshes.Add(Mesh.Cuboid());
		Spawn(cube, Paint());
		var beside = Spawn(cube, Paint(), Transform.FromXYZ(10, 0, 0));
		Spawn(cube, Paint(), Transform.FromXYZ(0, 0, 8));
		World.Entity(Spawn(cube, Paint())).Set(RenderLayers.Layer(1));
		Frame();
		Assert.Single(Phases[0].Opaque);
		// One that another camera sees is not drawn by this one.
		SpawnCamera(Transform.FromXYZ(10, 0, 5), 1, new() { Width = 8, Height = 8 });
		Frame();
		Assert.Equal((1, 1), (Phases[0].Opaque.Count, Phases[1].Opaque.Count));
		World.Entity(beside).Set(new NoFrustumCulling());
		Frame();
		Assert.Equal((2, 1), (Phases[0].Opaque.Count, Phases[1].Opaque.Count));
	}

	[GpuFact]
	public void Mesh3dIsNotDrawnBy2dCameras()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		_h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black), new() { X = 32, Width = 32, Height = 64 });
		var red = Standard.Add(Unlit(Color.Red));
		World.Entity(Spawn(Meshes.Add(Mesh.Cuboid(40, 40, 1)), red)).Set(new NoFrustumCulling());
		World.Entity().Set(new Mesh2d { Mesh = Meshes.Add(Mesh.Rectangle(10, 10)) }).Set(new MeshMaterial2d<ColorMaterial> { Material = Materials<ColorMaterial>().Add(new() { Color = Color.Green }) });
		Frame();
		Assert.Equal((Red, Black, Green), (Pixel(16, 32), Pixel(60, 32), Pixel(48, 32)));
		Assert.Equal((1, 1), (Phases[0].Opaque.Count, Phases[1].Opaque.Count));
	}

	[GpuFact]
	public void Mesh3dWithoutPluginsMaterialDrawsNothing()
	{
		var cube = Meshes.Add(Mesh.Cuboid());
		World.Entity().Set(new Mesh3d { Mesh = cube }).Set(new MeshMaterial3d<DirectionMaterial>());
		World.Entity().Set(new Mesh3d { Mesh = cube });
		Frame();
		Assert.Equal((Black, 0), (Pixel(), Phases.Batches));
	}

	[GpuFact]
	public void OneDrawPerMeshAndMaterial()
	{
		var cube = Meshes.Add(Mesh.Cuboid(0.2f, 0.2f, 0.2f));
		Handle<StandardMaterial>[] materials = [Standard.Add(Unlit(Color.Red)), Standard.Add(Unlit(Color.Green))];
		for (var i = 0; i < 100; i++)
			Spawn(cube, materials[i % 2], Transform.FromXYZ(i % 10 * 0.3f - 1.35f, i / 10 * 0.3f - 1.35f, 0));
		Frame();
		Assert.Equal(2, Phases.Batches);
		Assert.Equal((Red, Green), (Pixel(11, 53), Pixel(16, 53)));

		foreach (var material in materials)
			for (var i = 0; i < 5; i++)
				Spawn(cube, material, new Transform { Translation = new(0, 0, i * 0.3f), Scale = new(-1, 1, 1) });
		Frame();
		Assert.Equal(4, Phases.Batches);
	}

	[GpuFact]
	public void TwoDimensionalUploadsUnchanged()
	{
		var surfaces = 0;
		try
		{
			RenderHarness.Device.Refuses = label =>
			{
				surfaces += label.Contains("surfaces") ? 1 : 0;
				return false;
			};
			using (var flat = new RenderHarness())
			{
				var mesh = flat.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(9, 9));
				flat.Spawn(new Mesh2d { Mesh = mesh }, new MeshMaterial2d<ColorMaterial> { Material = flat.App.GetResource<Assets<ColorMaterial>>().Add(new()) });
				flat.Frame();
				Assert.Equal(White, flat.Pixel(32, 32));
				Assert.False(flat.Render.App.GetResource<GpuMeshes>().HasSurfaces);
			}
			Assert.Equal(0, surfaces);

			Cube(Unlit(Color.Red));
			Frame();
			Assert.Equal(1, surfaces);
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}

	[GpuFact]
	public void RefusedSurfacesDrawNothing()
	{
		try
		{
			RenderHarness.Device.Refuses = label => label.Contains("surfaces");
			var mesh = Meshes.Add(Mesh.Cuboid());
			Spawn(mesh, Unlit(Color.Red));
			_h.Frame();
			Assert.Contains($"mesh {mesh.Index} ", Assert.Single(_h.Errors).Source);
			Assert.Equal(Black, Pixel());
		}
		finally
		{
			RenderHarness.Device.Refuses = null;
		}
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void MeshWithTooFewNormalsOrTangentsIsReportedOnce(bool tangents)
	{
		var mesh = Mesh.Cuboid();
		var handle = Meshes.Add(mesh);
		Spawn(handle, Unlit(Color.Red));
		(mesh.Normals, mesh.Tangents) = tangents ? (mesh.Normals, new Vector4[3]) : (new Vector3[3], null);
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Meshes.GetMut(handle);
		}
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Contains($"mesh {handle.Index} ", source);
		Assert.Contains(tangents ? "3 tangents" : "3 normals", error.Message);
		Assert.Equal(Black, Pixel());

		Meshes.GetMut(handle) = Mesh.Cuboid();
		_h.Frame();
		Assert.Equal(Red, Pixel());
		Assert.Single(_h.Errors);
	}

	[GpuTheory]
	[BothWays]
	public void MeshWithJointsWithoutSkinIsDrawnAsEver(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		// The three have one material, and the first two go on lying in different buffers.
		var white = Standard.Add(Unlit(Color.White));
		Spawn(Meshes.Add(MeshBufferTests.WithJoints(Mesh.Sphere(0.3f))), white, Transform.FromXYZ(-1.2f, 0, 0));
		Spawn(Meshes.Add(Mesh.Sphere(0.3f)), white, Transform.FromXYZ(1.2f, 0, 0));
		var turned = new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(0.6f, 0.5f, 0) };
		var cube = Meshes.Add(ColouredCube());
		Spawn(cube, white, turned);
		Spawn(cube, Unlit(Color.White with { A = 0.5f }) with { AlphaMode = AlphaMode.Blend }, turned with { Translation = new(0, 1.2f, 0) });
		Frame();
		var expected = _h.Render.ReadImage(_h.Target);
		Assert.DoesNotContain(Black, new[] { Pixel(), Pixel(14, 32), Pixel(50, 32), Pixel(32, 14) });

		Meshes.GetMut(cube) = MeshBufferTests.WithJoints(ColouredCube());
		Frame();
		Assert.True(_h.Render.App.GetResource<GpuMeshes>()[cube.Index].HasJoints);
		Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
	}

	[GpuFact]
	public void PluginAfterTheFirstMeshThrows()
	{
		using var late = new RenderHarness();
		late.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		late.Frame();
		Assert.Contains(nameof(PbrPlugin), Assert.Throws<InvalidOperationException>(() => late.App.AddPlugin(new PbrPlugin())).Message);
	}

	[GpuFact]
	public void HostileTransformsDoNotStopTheOthers()
	{
		var cube = Meshes.Add(Mesh.Cuboid());
		foreach (var mode in new[] { AlphaMode.Opaque, AlphaMode.Mask(0.5f), AlphaMode.Blend })
		{
			var green = Standard.Add(Unlit(Color.Green) with { AlphaMode = mode });
			foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
			{
				foreach (var transform in new[] { Transform.FromXYZ(value, 0, 0), new Transform { Scale = new(value) }, new Transform { Rotation = new(value, 0, 0, 1) } })
				{
					Spawn(cube, green, transform);
					World.Entity(Spawn(cube, green, transform)).Set(new NoFrustumCulling());
				}
			}
			Spawn(cube, green, new Transform { Scale = Vector3.Zero });
		}
		Spawn(cube, Unlit(Color.Red), Transform.FromXYZ(0, 0, 4));
		Frame();
		Assert.Equal(Red, Pixel());
	}

	[GpuFact]
	public void BoxesAreOrdered()
		=> Assert.DoesNotContain(_h.App.FindAmbiguities(), a => a.ToString()!.Contains(nameof(Aabb)));

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		DirectionMaterial.AddTo(_h);
		SpawnCamera(LookingFrom(5, 1, 0) with { Scale = new(-1, 1, 1) }, 1, new() { Width = 20, Height = 20 });
		var cube = Meshes.Add(Mesh.Cuboid());
		var bare = Mesh.Sphere(0.5f, 2);
		(bare.Normals, bare.Tangents) = (null, null);
		var changing = Meshes.Add(bare);
		var standard = Standard.Add(Unlit(Color.Red));
		var blend = Standard.Add(Unlit(Color.Srgb(0, 1, 0, 0.5f)) with { AlphaMode = AlphaMode.Blend, BaseColorTexture = Picture(1, 1, 255, 0, 0, 255) });
		var direction = Materials<DirectionMaterial>().Add(new());
		for (var i = 0; i < 100; i++)
		{
			var at = new Vector3(i % 10 * 0.2f - 1, i / 10 * 0.2f - 1, i % 7 * 0.2f);
			Spawn(cube, standard, new Transform { Translation = at, Scale = new(i % 2 == 0 ? 1 : -1, 1, 1) });
			Spawn(changing, blend, new Transform { Translation = at });
			World.Entity(Spawn(cube, direction, new Transform { Translation = at })).Set(new NoFrustumCulling());
		}

		void Update()
		{
			Standard.GetMut(standard).BaseColor.R *= 0.99f;
			Materials<DirectionMaterial>().GetMut(direction).Bitangent += 0.01f;
			Meshes.GetMut(changing).Positions[0].Y += 0.001f;
			_h.App.Update();
		}

		for (var i = 0; i < 60; i++)
			Update();
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 50; i++)
				Update();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
		Assert.Empty(_h.Errors);
	}
}
