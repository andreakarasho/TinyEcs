using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary><see cref="MeshRayCast"/> and what is below it. Without a GPU.</summary>
public sealed class RayCastTests : IDisposable
{
	private readonly RenderHarness _h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
	private readonly ulong _camera;
	private readonly List<(ulong Entity, RayMeshHit Hit)> _hits = [];
	private Ray3d _ray;
	private MeshRayCastSettings _settings;

	public RayCastTests()
	{
		_camera = World.Entity().Set(Transform.FromXYZ(0, 0, 10)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target } }).ID;
		_h.App.AddSystem((MeshRayCast cast) =>
		{
			_hits.Clear();
			_hits.AddRange(cast.CastRay(_ray, _settings));
		}).InStage(Stage.Last).Build();
	}

	public void Dispose() => _h.Dispose();

	private World World => _h.App.GetWorld();
	private Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();

	private EntityView Spawn(Mesh mesh, Transform at, CullMode cull = CullMode.Back) => Spawn(Meshes.Add(mesh), at, cull);

	private EntityView Spawn(Handle<Mesh> mesh, Transform at, CullMode cull = CullMode.Back) => World.Entity().Set(at).Set(new Mesh3d { Mesh = mesh })
		.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { CullMode = cull }) });

	private static Ray3d Ray(Vector3 origin, Vector3 direction) => new() { Origin = origin, Direction = Vector3.Normalize(direction) };

	private static Ray3d Down(float x, float y, float from = 5) => Ray(new(x, y, from), -Vector3.UnitZ);

	private (ulong Entity, RayMeshHit Hit)[] Cast(Ray3d ray, MeshRayCastSettings settings = default)
	{
		(_ray, _settings) = (ray, settings);
		_h.Frame();
		Assert.Empty(_h.Errors);
		return [.. _hits];
	}

	private static void IsNear(Vector3 expected, Vector3 got, float by = 1e-4f) => Assert.True(Vector3.Distance(expected, got) <= by, $"{expected} is not {got}");

	/// <summary>In doubles, triangle by triangle, where they are in the world.</summary>
	private static (double Distance, int Triangle) Slowly(Vector3[] positions, uint[] indices, Matrix4x4 at, Ray3d ray, CullMode cull)
	{
		static (double X, double Y, double Z) Sub((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.X - b.X, a.Y - b.Y, a.Z - b.Z);
		static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
		static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
		(double X, double Y, double Z) Place(Vector3 p) => ((double)p.X * at.M11 + (double)p.Y * at.M21 + (double)p.Z * at.M31 + at.M41, (double)p.X * at.M12 + (double)p.Y * at.M22 + (double)p.Z * at.M32 + at.M42,
			(double)p.X * at.M13 + (double)p.Y * at.M23 + (double)p.Z * at.M33 + at.M43);

		(double X, double Y, double Z) o = (ray.Origin.X, ray.Origin.Y, ray.Origin.Z), d = (ray.Direction.X, ray.Direction.Y, ray.Direction.Z);
		var mirrored = new MeshInstance(at).IsMirrored;
		var (nearest, which) = (double.PositiveInfinity, -1);
		for (var i = 0; i < indices.Length / 3; i++)
		{
			var (a, b, c) = (Place(positions[indices[i * 3]]), Place(positions[indices[i * 3 + 1]]), Place(positions[indices[i * 3 + 2]]));
			var normal = Cross(Sub(b, a), Sub(c, a));
			var facing = -Dot(normal, d) * (mirrored ? -1 : 1);
			if (facing == 0 || cull == CullMode.Back && facing < 0 || cull == CullMode.Front && facing > 0)
				continue;
			var t = Dot(Sub(a, o), normal) / Dot(d, normal);
			(double X, double Y, double Z) p = (o.X + d.X * t, o.Y + d.Y * t, o.Z + d.Z * t);
			var (x, y, z) = (Dot(Cross(Sub(b, a), Sub(p, a)), normal), Dot(Cross(Sub(c, b), Sub(p, b)), normal), Dot(Cross(Sub(a, c), Sub(p, c)), normal));
			if (t >= 0 && x >= 0 && y >= 0 && z >= 0 && t < nearest)
				(nearest, which) = (t, i);
		}
		return (nearest, which);
	}

	[Theory]
	[InlineData(CullMode.None)]
	[InlineData(CullMode.Back)]
	[InlineData(CullMode.Front)]
	public void HitsWhatEachTriangleByItselfSays(CullMode cull)
	{
		var random = new Random(7);
		float Number(float reach) => (random.NextSingle() * 2 - 1) * reach;
		Vector3 Point(float reach) => new(Number(reach), Number(reach), Number(reach));
		List<Vector3> moved = [];
		var hits = 0;
		for (var round = 0; round < 60; round++)
		{
			// More than one box of triangles.
			var positions = Enumerable.Range(0, 900).Select(i => i % 3 == 0 ? Point(1) : default).ToArray();
			for (var i = 0; i < positions.Length; i++)
			{
				if (i % 3 != 0)
					positions[i] = positions[i / 3 * 3] + Point(0.3f);
			}
			uint[] indices = [.. Enumerable.Range(0, 900).Select(i => (uint)i)];
			var scale = (round % 6) switch
			{
				0 => Vector3.One, 1 => new(-1, 1, 1), 2 => new(3, 0.2f, 1), 3 => new(1, 0, 1), 4 => new(-1, 2, 0), _ => new Vector3(0.05f, -0.05f, 0.05f),
			};
			var at = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromYawPitchRoll(Number(3), Number(3), Number(3)) * Matrix4x4.CreateTranslation(Point(20));
			RayMesh mesh = new(new() { Positions = positions, Indices = round % 2 == 0 ? indices : null });
			for (var i = 0; i < 40; i++)
			{
				var target = Vector3.Transform(Point(0.8f), at);
				var from = target + Vector3.Normalize(Point(1)) * 7;
				var ray = Ray(from, target - from);
				var (distance, triangle) = Slowly(positions, indices, at, ray, cull);
				var isHit = RayMath.TryHit(mesh, at, ray, cull, float.PositiveInfinity, moved, out var hit);
				Assert.Equal(triangle >= 0, isHit);
				if (!isHit)
					continue;
				hits++;
				Assert.Equal(distance, hit.Distance, 1e-3);
				// In a flat one several are in the same place.
				if (scale.Y != 0 && scale.Z != 0)
					Assert.Equal(triangle, hit.TriangleIndex);
				IsNear(ray.At(hit.Distance), hit.Point);
				Assert.Equal(1, hit.Normal.Length(), 1e-3);
				var facing = -Vector3.Dot(hit.Normal, ray.Direction);
				Assert.True(cull == CullMode.None || (cull == CullMode.Back ? facing > -1e-3 : facing < 1e-3), $"{facing} in round {round}");
			}
		}
		Assert.InRange(hits, 500, 2400);
	}

	[Fact]
	public void NoRayFallsBetweenTwoTriangles()
	{
		RayMesh mesh = new(Mesh.Plane3d(1, 1, 8));
		List<Vector3> moved = [];
		var at = Matrix4x4.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f) * Matrix4x4.CreateTranslation(3, 1, 2);
		var random = new Random(3);
		// At the corners and the edges, where two or six meet.
		for (var i = 0; i < 20_000; i++)
		{
			var x = random.Next(1, 9) / 9f - 0.5f;
			var z = i % 2 == 0 ? random.Next(1, 9) / 9f - 0.5f : random.NextSingle() * 0.8f - 0.4f;
			var target = Vector3.Transform(new Vector3(x, 0, z), at);
			var from = target + Vector3.TransformNormal(new(random.NextSingle() - 0.5f, 1, random.NextSingle() - 0.5f), at) * 5;
			Assert.True(RayMath.TryHit(mesh, at, Ray(from, target - from), CullMode.Back, float.PositiveInfinity, moved, out _), $"{x} {z}");
		}
	}

	[Fact]
	public void NearestAloneOrAllInOrder()
	{
		var far = Spawn(Mesh.Cuboid(), Transform.FromXYZ(0, 0, -3)).ID;
		var near = Spawn(Mesh.Cuboid(), Transform.FromXYZ(0, 0, 2)).ID;
		var middle = Spawn(Mesh.Cuboid(), Transform.FromXYZ(0.2f, 0, 0)).ID;
		Spawn(Mesh.Cuboid(), Transform.FromXYZ(4, 0, 0));

		var (entity, hit) = Assert.Single(Cast(Down(0.1f, 0.2f)));
		Assert.Equal((near, 2.5f), (entity, hit.Distance));
		IsNear(new(0.1f, 0.2f, 2.5f), hit.Point);
		IsNear(Vector3.UnitZ, hit.Normal);

		var all = Cast(Down(0.1f, 0.2f), new() { EarlyExitTest = _ => false });
		Assert.Equal([near, middle, far], all.Select(hit => hit.Entity));
		Assert.Equal([2.5f, 4.5f, 7.5f], all.Select(hit => hit.Hit.Distance));
		// It goes through all but the middle one.
		Assert.Equal([near, middle], Cast(Down(0.1f, 0.2f), new() { EarlyExitTest = entity => entity == middle }).Select(hit => hit.Entity));
		Assert.Equal([middle], Cast(Down(0.1f, 0.2f), new() { Filter = entity => entity != near }).Select(hit => hit.Entity));
		Assert.Empty(Cast(Down(2, 0)));
	}

	[Fact]
	public void OnlyTheSideThatTheMaterialShows()
	{
		var plane = Mesh.Rectangle(2, 2);
		foreach (var (cull, front, back) in new[] { (CullMode.Back, true, false), (CullMode.Front, false, true), (CullMode.None, true, true) })
		{
			foreach (var mirror in new[] { 1, -1 })
			{
				var entity = Spawn(plane, new() { Scale = new(mirror, 1, 1) }, cull);
				var hits = (Cast(Down(0.3f, 0.2f)), Cast(Ray(new(0.3f, 0.2f, -5), Vector3.UnitZ)));
				Assert.Equal((front, back), (hits.Item1.Length == 1, hits.Item2.Length == 1));
				// To the front, from whichever side it is hit.
				foreach (var (_, hit) in hits.Item1.Concat(hits.Item2))
					IsNear(Vector3.UnitZ, hit.Normal);
				entity.Delete();
			}
		}

		// Without a material it is hit as a StandardMaterial shows it. And a material that changes counts at once.
		var bare = World.Entity().Set(new Mesh3d { Mesh = Meshes.Add(plane) });
		Assert.Single(Cast(Down(0, 0.1f)));
		Assert.Empty(Cast(Ray(new(0, 0.1f, -5), Vector3.UnitZ)));
		var materials = _h.App.GetResource<Assets<StandardMaterial>>();
		var material = materials.Add(new());
		bare.Set(new MeshMaterial3d<StandardMaterial> { Material = material });
		Assert.Empty(Cast(Ray(new(0, 0.1f, -5), Vector3.UnitZ)));
		materials.GetMut(material).CullMode = CullMode.None;
		Assert.Single(Cast(Ray(new(0, 0.1f, -5), Vector3.UnitZ)));
	}

	[Fact]
	public void HiddenAndOutOfView()
	{
		var entity = Spawn(Mesh.Cuboid(), new());
		var outside = Spawn(Mesh.Cuboid(), Transform.FromXYZ(100, 0, 0)).ID;
		Assert.Single(Cast(Down(0, 0.1f)));
		Assert.Empty(Cast(Down(100, 0.1f)));
		Assert.Equal(outside, Assert.Single(Cast(Down(100, 0.1f), new() { Visibility = RayCastVisibility.Visible })).Entity);

		entity.Set(Visibility.Hidden);
		Assert.Empty(Cast(Down(0, 0.1f)));
		Assert.Empty(Cast(Down(0, 0.1f), new() { Visibility = RayCastVisibility.Visible }));
		Assert.Single(Cast(Down(0, 0.1f), new() { Visibility = RayCastVisibility.Any }));
	}

	[Fact]
	public void MeshesThatChangeOrAreGoneOrWrong()
	{
		var mesh = Meshes.Add(Mesh.Cuboid());
		var entity = Spawn(mesh, new());
		Assert.Equal(4.5f, Assert.Single(Cast(Down(0, 0.1f))).Hit.Distance);
		Meshes.GetMut(mesh) = Mesh.Cuboid(1, 1, 3);
		Assert.Equal(3.5f, Assert.Single(Cast(Down(0, 0.1f))).Hit.Distance);
		// Three positions for each triangle, no indices, normals or UVs.
		var cube = Mesh.Cuboid();
		Meshes.GetMut(mesh) = new() { Positions = [.. cube.Indices!.Select(i => cube.Positions[i])] };
		var hit = Assert.Single(Cast(Down(0.1f, 0.2f))).Hit;
		Assert.Equal((4.5f, null), (hit.Distance, hit.Uv));
		IsNear(Vector3.UnitZ, hit.Normal);
		Meshes.Remove(mesh);
		Assert.Empty(Cast(Down(0, 0.1f)));

		// Once it is on the GPU a game may free its data, or write into it without saying so.
		mesh = Meshes.Add(Mesh.Cuboid());
		entity.Set(new Mesh3d { Mesh = mesh });
		Assert.Single(Cast(Down(0, 0.1f)));
		Assert.True(Meshes.TryGet(mesh, out var own));
		Array.Fill(own.Indices!, 1000u);
		Assert.Empty(Cast(Down(0, 0.1f)));
		(own.Positions, own.Indices, own.Normals, own.Uvs) = ([], null, null, null);
		Assert.Empty(Cast(Down(0, 0.1f)));
	}

	[Fact]
	public void PositionsThatAreNoNumbersAndRaysThatAreNone()
	{
		var mesh = Mesh.Rectangle(2, 2);
		mesh.Positions[1] = new(float.NaN);
		Spawn(mesh, new());
		// The other triangle.
		Assert.Empty(Cast(Down(-0.5f, 0.5f)));
		Array.Fill(mesh.Positions, new(float.NaN));
		Assert.Empty(Cast(Down(-0.5f, 0.5f)));

		Spawn(Mesh.Cuboid(), new());
		Assert.Single(Cast(Down(0, 0.1f)));
		foreach (var ray in new Ray3d[] { default, new() { Origin = new(0, 0, 5) }, new() { Origin = new(float.NaN), Direction = -Vector3.UnitZ }, new() { Direction = new(float.PositiveInfinity) } })
			Assert.Empty(Cast(ray));
		// Of another length it is as good.
		Assert.Equal(4.5f, Assert.Single(Cast(new() { Origin = new(0, 0.1f, 5), Direction = new(0, 0, -20) })).Hit.Distance);
	}

	[Fact]
	public void UvAndCorners()
	{
		Spawn(Mesh.Rectangle(2, 2), new() { Scale = new(2, 1, 1), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) });
		var point = Vector3.Transform(new Vector3(1.2f, 0.5f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f));
		var hit = Assert.Single(Cast(Down(point.X, point.Y))).Hit;
		// (0.6, 0.5) of -1 to 1, V down.
		IsNear(new(0.8f, 0.25f, 0), new(hit.Uv!.Value, 0));
		Assert.Equal(1, hit.BarycentricCoords.X + hit.BarycentricCoords.Y + hit.BarycentricCoords.Z, 1e-5);
	}

	private static Quaternion Turn(float x, float y, float z) => Quaternion.CreateFromYawPitchRoll(y, x, z);

	/// <summary>A bent entity is hit where a plain mesh of its shape is, by the formulas of the tests.</summary>
	[Theory]
	[InlineData(false, 1, 1)]
	[InlineData(true, 1, 1)]
	[InlineData(true, -1, 1)]
	[InlineData(true, 1, 0)]
	[InlineData(false, -1, 1)]
	public void BentByJointsAndWithAFace(bool hasFace, float x, float z)
	{
		var bar = hasFace ? SkinScene.Face(SkinScene.Bar()) : SkinScene.Bar();
		bar.ComputeNormals();
		var skin = SkinScene.Skin(World, new() { Translation = new(0.4f, -1, 0.2f), Rotation = Turn(0.2f, 0.7f, 0.1f), Scale = new(x, 1, z) });
		_h.Get<Transform>(skin.Joints[1]).Rotation = Turn(0, 0.2f, 1.1f);
		// Its own place does not count.
		var entity = Spawn(bar, Transform.FromXYZ(3, 2, 1)).Set(skin);
		float[] weights = [0.8f, -0.4f, 0.9f];
		if (hasFace)
			entity.Set(new MorphWeights(weights)).Set(new MeshMorphWeights());
		Cast(default);

		var joints = skin.Joints.Select(joint => _h.Get<GlobalTransform>(joint).Value).ToArray();
		var moved = hasFace ? MorphMath.Moved(bar, weights) : bar;
		var shape = new Mesh { Positions = SkinMath.Bend(moved, skin, joints), Indices = bar.Indices };
		if (joints[0].GetDeterminant() < 0)
			shape.Indices = [.. shape.Indices!.Chunk(3).SelectMany(corners => corners.Reverse())];
		if (z != 0)
			shape.Normals = SkinMath.Shape(moved, skin, joints).Normals;
		RayMesh plain = new(shape);

		var (random, hits, scratch) = (new Random(5), 0, new List<Vector3>());
		for (var i = 0; i < 200; i++)
		{
			var ray = Down(random.NextSingle() * 3 - 1.5f, random.NextSingle() * 3 - 1.5f);
			var isHit = RayMath.TryHit(plain, Matrix4x4.Identity, ray, CullMode.Back, float.PositiveInfinity, scratch, out var expected);
			var got = Cast(ray);
			Assert.Equal(isHit, got.Length == 1);
			if (!isHit)
				continue;
			hits++;
			Assert.Equal((entity.ID, expected.TriangleIndex), (got[0].Entity, z == 0 ? expected.TriangleIndex : got[0].Hit.TriangleIndex));
			Assert.Equal(expected.Distance, got[0].Hit.Distance, 1e-3);
			if (z != 0)
				IsNear(expected.Normal, got[0].Hit.Normal, 0.01f);
		}
		Assert.InRange(hits, z == 0 ? 5 : 20, 150);
	}

	[Fact]
	public void AFaceWithoutASkin()
	{
		// Its joints have nothing that moves them.
		var mesh = SkinScene.Face(SkinScene.Bar());
		var entity = Spawn(mesh, new() { Scale = new(1, 1, -2) }).Set(new MeshMorphWeights()).Set(new MorphWeights(0, 0, 0));
		Assert.Equal(4.5f, Assert.Single(Cast(Down(0.1f, 1.2f))).Hit.Distance, 1e-4);
		Assert.Empty(Cast(Down(0.4f, 1.2f)));
		// Wider by 1.2 times its place.
		entity.Set(new MorphWeights(1, 0, 0));
		Assert.Single(Cast(Down(0.4f, 1.2f)));
		// Of another entity, which then goes.
		var other = World.Entity().Set(new MorphWeights(0, 0, 0));
		entity.Set(new MeshMorphWeights { Reference = other.ID });
		Assert.Empty(Cast(Down(0.4f, 1.2f)));
		other.Set(new MorphWeights(1));
		Assert.Single(Cast(Down(0.4f, 1.2f)));
		other.Delete();
		Assert.Empty(Cast(Down(0.4f, 1.2f)));
		Assert.Single(Cast(Down(0.1f, 1.2f)));
	}

	[Fact]
	public void ACharacterThatIsNotDrawnIsNotHit()
	{
		var skin = SkinScene.Skin(World, Transform.FromXYZ(0, -1, 0));
		var entity = Spawn(SkinScene.Bar(), new()).Set(skin);
		Assert.Single(Cast(Down(0.1f, 0.6f)));
		World.Delete(skin.Joints[1]);
		Assert.Empty(Cast(Down(0.1f, 0.6f)));
		Assert.Empty(Cast(Down(0.1f, -0.6f)));

		(_ray, _settings) = (Down(0.1f, 0.6f), new() { Visibility = RayCastVisibility.Any });
		foreach (var wrong in new SkinnedMesh[] { default, new() { Joints = skin.Joints, InverseBindposes = [Matrix4x4.Identity] }, new() { Joints = [skin.Joints[0]], InverseBindposes = [Matrix4x4.Identity] } })
		{
			entity.Set(wrong);
			_h.Frame();
			Assert.Empty(_hits);
		}
	}
}
