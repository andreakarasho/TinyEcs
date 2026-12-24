using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The <see cref="Aabb"/> of faces, against <see cref="MorphMath"/> and, with joints, <see cref="SkinMath"/> after it.</summary>
public sealed class MorphBoundsTests : BentScene
{
	private static EntityView Spawn(SkinScene scene, Mesh mesh, SkinnedMesh? skin, params float[] weights)
	{
		var face = scene.World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = scene.H.App.GetResource<Assets<Mesh>>().Add(mesh) }).Set(new MeshMaterial3d<StandardMaterial> { Material = scene.Material })
			.Set(new MorphWeights(weights)).Set(new MeshMorphWeights());
		if (skin is { } bends)
			face.Set(bends);
		return face;
	}

	private static void Frame(SkinScene scene)
	{
		scene.Frame();
		Assert.Empty(scene.H.Errors);
	}

	/// <summary>A cube of 1, whose targets move all of it.</summary>
	private static Mesh Cube(bool hasJoints, params Vector3[] moves)
	{
		var cube = Mesh.Cuboid();
		if (hasJoints)
			(cube.Joints, cube.JointWeights) = (new VertexJoints[cube.Positions.Length], [.. cube.Positions.Select(_ => Vector4.UnitX)]);
		cube.MorphTargets = [.. moves.Select(move => new MorphTarget { Positions = [.. cube.Positions.Select(_ => move)] })];
		return cube;
	}

	private static void IsBox(Vector3 min, Vector3 max, EntityView face)
	{
		var box = face.Get<Aabb>();
		Assert.True(Vector3.Distance(min, box.Center - box.HalfExtents) < 1e-5f && Vector3.Distance(max, box.Center + box.HalfExtents) < 1e-5f,
			$"expected {min} to {max}, got {box.Center - box.HalfExtents} to {box.Center + box.HalfExtents}");
	}

	[Fact]
	public void EveryVertexIsInTheBox()
	{
		using var scene = new SkinScene();
		var random = new Random(4);
		float Any(float most = 1) => (random.NextSingle() * 2 - 1) * most;
		Vector3 Point(float most = 1) => new(Any(most), Any(most), Any(most));
		// Scaled by 0.3 to 3 on each axis, and mirrored by any of them.
		Vector3 Scale() => Vector3.Exp(Point(1.1f)) * new Vector3(random.Next(2) * 2 - 1, random.Next(2) * 2 - 1, random.Next(2) * 2 - 1);
		Transform Place() => new() { Translation = Point(5), Rotation = Quaternion.Normalize(new(Any(), Any(), Any(), Any())), Scale = Scale() };

		List<(EntityView Face, Mesh Mesh, float[] Weights, SkinnedMesh? Skin)> faces = [];
		for (var i = 0; i < 500; i++)
		{
			var (count, targets, joints) = (random.Next(1, 9) * 3, random.Next(7), random.Next(5));
			var middle = Point(3);
			var mesh = new Mesh { Positions = [.. Enumerable.Range(0, count).Select(_ => middle + Point())] };
			// Some move all one way, and some have no positions.
			mesh.MorphTargets = [.. Enumerable.Range(0, targets).Select(_ => (Point(2), Way: Point(2))).Select(of => new MorphTarget { Positions = random.Next(8) == 0 ? null : [.. Enumerable.Range(0, count).Select(_ => of.Way + Point())] })];
			SkinnedMesh? skin = null;
			// One without either is no face, and is reported.
			if (targets == 0)
				joints++;
			if (joints > 0)
			{
				mesh.Joints = [.. Enumerable.Range(0, count).Select(_ => new VertexJoints((ushort)random.Next(joints), (ushort)random.Next(joints), (ushort)random.Next(joints), (ushort)random.Next(joints)))];
				mesh.JointWeights = [.. Enumerable.Range(0, count).Select(_ => new Vector4(random.NextSingle() + 0.01f, random.Next(2) * random.NextSingle(), random.Next(2) * random.NextSingle(), 0))];
				// Without a skin all of its joints are where the entity is.
				if (targets == 0 || random.Next(4) > 0)
				{
					skin = new()
					{
						InverseBindposes = [.. Enumerable.Range(0, joints).Select(_ => Place().ToMatrix())],
						Joints = [.. Enumerable.Range(0, joints).Select(_ => scene.World.Entity().Set(Place()).ID)],
					};
				}
			}
			float[] weights = [.. Enumerable.Range(0, targets).Select(_ => Any(2))];
			faces.Add((Spawn(scene, mesh, skin, weights).Set(Place()), mesh, weights, skin));
		}
		Frame(scene);

		Assert.All(faces.CountBy(face => (face.Mesh.Joints is null, face.Skin is null)), kind => Assert.True(kind.Value > 50));
		foreach (var (face, mesh, weights, skin) in faces)
		{
			var (box, moved) = (face.Get<Aabb>(), MorphMath.Moved(mesh, weights));
			Assert.False(box.IsEverywhere);
			var points = moved.Positions;
			if (skin is { } bends)
			{
				Assert.True(Matrix4x4.Invert(face.Get<GlobalTransform>().Value, out var fromWorld));
				points = [.. SkinMath.Bend(moved, bends, scene.Worlds(bends)).Select(point => Vector3.Transform(point, fromWorld))];
			}
			var spare = box.HalfExtents.Length() * 1e-4f;
			Assert.All(points, point =>
			{
				var beyond = Vector3.Abs(point - box.Center) - box.HalfExtents;
				Assert.True(MathF.Max(beyond.X, MathF.Max(beyond.Y, beyond.Z)) <= spare, $"{point} is not in {box.Center} +- {box.HalfExtents}");
			});
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TargetThatMovesAllOneWay(bool hasJoints)
	{
		using var scene = new SkinScene();
		var joint = scene.World.Entity().Set(new Transform());
		var face = Spawn(scene, Cube(hasJoints, new(5, 0, 0), new(0, -1, 2)), hasJoints ? new() { InverseBindposes = [Matrix4x4.Identity], Joints = [joint.ID] } : null, 1, 0);
		Vector3 half = new(0.5f);
		void Shows(float first, float second, Vector3 min, Vector3 max)
		{
			(face.Get<MorphWeights>()[0], face.Get<MorphWeights>()[1]) = (first, second);
			Frame(scene);
			IsBox(min - half, max + half, face);
		}
		// The resting mesh too.
		Shows(1, 0, default, new(5, 0, 0));
		Shows(-1, 0, new(-5, 0, 0), default);
		Shows(0.5f, 2, new(0, -2, 0), new(2.5f, 0, 4));
		Shows(-2, -0.5f, new(-10, 0, -1), new(0, 0.5f, 0));
		Shows(0, 0, default, default);
	}

	[Fact]
	public void RestingFaceHasTheBoxOfTheMesh()
	{
		using var scene = new SkinScene();
		var at = new Transform { Translation = new(1, 2, 3), Rotation = About(Vector3.UnitX, 40), Scale = new(2, -1, 0.3f) };
		var skin = scene.Skin(Root());
		scene.Joint(skin, 1).Rotation = About(Vector3.UnitZ, 70);
		foreach (var hasJoints in new[] { false, true })
		{
			Mesh Bar(bool hasTargets)
			{
				var bar = SkinScene.Face(SkinScene.Bar(), hasJoints);
				for (var i = 0; i < bar.Positions.Length; i++)
					bar.Positions[i] += new Vector3(0.1f, 1 / 3f, -7.7f);
				bar.MorphTargets = hasTargets ? bar.MorphTargets : null;
				return bar;
			}
			var gone = scene.World.Entity().Set(new MorphWeights(1, 1, 1));
			var plain = Spawn(scene, Bar(false), hasJoints ? skin : null).Set(at);
			plain.Unset<MeshMorphWeights>();
			EntityView[] faces =
			[
				Spawn(scene, Bar(true), hasJoints ? skin : null, 0, 0, 0), Spawn(scene, Bar(true), hasJoints ? skin : null),
				Spawn(scene, Bar(true), hasJoints ? skin : null, 1, 1, 1).Set(new MeshMorphWeights { Reference = gone.ID }),
				// Of which nothing says that it shows them.
				Spawn(scene, Bar(true), hasJoints ? skin : null, 1, 1, 1).Unset<MeshMorphWeights>(),
			];
			gone.Delete();
			foreach (var face in faces)
				face.Set(at);
			Frame(scene);
			var expected = plain.Get<Aabb>();
			Assert.False(expected.IsEverywhere);
			foreach (var box in faces.Select(face => face.Get<Aabb>()))
			{
				if (hasJoints)
					Assert.Equal((expected.Center, expected.HalfExtents), (box.Center, box.HalfExtents));
				else
					Assert.True((expected.Center - box.Center).Length() + (expected.HalfExtents - box.HalfExtents).Length() <= expected.HalfExtents.Length() * 1e-6f, $"{expected.Center} {expected.HalfExtents} {box.Center} {box.HalfExtents}");
			}
		}
	}

	// It rests outside of the picture, and its target reaches in.
	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void EdgeOfTheScreen(bool hasJoints, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		SkinnedMesh? skin = hasJoints ? new() { InverseBindposes = [Matrix4x4.Identity], Joints = [World.Entity().Set(At(5, 0, 0)).ID] } : null;
		var face = World.Entity(Spawn(Meshes.Add(Cube(hasJoints, new Vector3(-5, 0, 0))), Standard.Add(Unlit(Color.Red)), hasJoints ? null : At(5, 0, 0))).Set(new MorphWeights(0)).Set(new MeshMorphWeights());
		if (skin is { } bends)
			face.Set(bends);
		Frame();
		Assert.Equal((Black, false), (Pixel(), face.Get<ViewVisibility>().Value));
		face.Get<MorphWeights>()[0] = 1;
		Frame();
		Assert.Equal((Red, true), (Pixel(), face.Get<ViewVisibility>().Value));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FollowsInTheSameFrame(bool isOfAnother)
	{
		using var scene = new SkinScene();
		scene.H.App.AddPlugin(new AnimationPlugin());
		var face = Spawn(scene, Cube(false, Vector3.UnitY), null, 0);
		var shown = face.ID;
		if (isOfAnother)
		{
			shown = scene.World.Entity().Set(new MorphWeights(0)).ID;
			face.Set(new MeshMorphWeights { Reference = shown });
		}
		var weight = 0f;
		scene.H.App.AddSystem((Query<Data<MorphWeights>> all) =>
		{
			foreach (var (entity, weights) in all)
				weights.Ref[0] = entity.Ref == shown ? weight : 9;
		}).InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(VisibilitySystems.CalculateBounds).Build();
		foreach (var next in new[] { 1, 3, 0.5f })
		{
			weight = next;
			Frame(scene);
			IsBox(new(-0.5f), new(0.5f, 0.5f + next, 0.5f), face);
		}
		Assert.DoesNotContain(scene.H.App.FindAmbiguities(), ambiguity => ambiguity.ToString()!.Contains(nameof(Aabb)) || ambiguity.ToString()!.Contains(nameof(MorphWeights)));
	}

	// So that one who writes weights without an order is told.
	[Fact]
	public void SaysThatItReadsTheWeights()
	{
		using var scene = new SkinScene();
		bool IsFound() => scene.H.App.FindAmbiguities().Any(ambiguity => ambiguity.ToString()!.Contains(nameof(MorphWeights)));
		Assert.False(IsFound());
		scene.H.App.AddSystem((Query<Data<MorphWeights>> _) => { }).InStage(Stage.PostUpdate).After(MorphWeightsPlugin.Separated).Build();
		Assert.True(IsFound());
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WeightsOutOfReach(bool hasJoints)
	{
		using var scene = new SkinScene();
		var mesh = Cube(hasJoints, new(1, 0, 0), new(0, 2, 0));
		// Both ways, so that it is infinite on both sides.
		mesh.MorphTargets![1].Positions![0].Y = -2;
		var face = Spawn(scene, mesh, hasJoints ? new() { InverseBindposes = [Matrix4x4.Identity], Joints = [scene.World.Entity().Set(new Transform()).ID] } : null, 1, 0);
		foreach (var none in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
		{
			face.Get<MorphWeights>()[1] = none;
			Frame(scene);
			IsBox(new(-0.5f), new(1.5f, 0.5f, 0.5f), face);
		}
		foreach (var huge in new[] { 1e30f, -1e30f, 3e38f, -3e38f })
		{
			face.Get<MorphWeights>()[1] = huge;
			Frame(scene);
			Assert.True(face.Get<Aabb>().IsEverywhere, $"{huge}: {face.Get<Aabb>().Center} {face.Get<Aabb>().HalfExtents}");
		}
		face.Get<MorphWeights>()[1] = 0.5f;
		Frame(scene);
		IsBox(new(-0.5f, -1.5f, -0.5f), new(1.5f, 1.5f, 0.5f), face);
	}

	[Fact]
	public void ChangedTargets()
	{
		using var scene = new SkinScene();
		var meshes = scene.H.App.GetResource<Assets<Mesh>>();
		var face = Spawn(scene, Cube(false, Vector3.UnitX), null, 1);
		Frame(scene);
		IsBox(new(-0.5f), new(1.5f, 0.5f, 0.5f), face);
		var handle = face.Get<Mesh3d>().Mesh;
		// What is not finite counts as 0.
		meshes.GetMut(handle).MorphTargets = [new() { Positions = [.. Mesh.Cuboid().Positions.Select((_, i) => i == 3 ? new(float.NaN, float.NegativeInfinity, 7) : new Vector3(4, 0, 0))] }];
		Frame(scene);
		IsBox(new(-0.5f), new(4.5f, 0.5f, 7.5f), face);
		meshes.GetMut(handle) = Cube(false, default, new(0, 0, -3));
		Frame(scene);
		// It has one weight.
		IsBox(new(-0.5f), new(0.5f), face);
		face.Set(new MorphWeights(0, 1));
		Frame(scene);
		IsBox(new(-0.5f, -0.5f, -3.5f), new(0.5f), face);
		// Nothing says any more that it shows them.
		face.Unset<MeshMorphWeights>();
		Frame(scene);
		IsBox(new(-0.5f), new(0.5f), face);
		face.Set(new MeshMorphWeights());
		Frame(scene);
		IsBox(new(-0.5f, -0.5f, -3.5f), new(0.5f), face);
		// No face any more, and not drawn.
		meshes.GetMut(handle).MorphTargets = null;
		scene.Frame();
		Assert.True(face.Get<Aabb>().IsEverywhere);
		Assert.Single(scene.H.Errors);
	}
}
