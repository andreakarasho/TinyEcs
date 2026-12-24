using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The matrices of joints as they are sent, and the boxes around what they bend. Nothing is looked at on the GPU here.</summary>
public sealed class SkinTests
{
	private const float Quarter = MathF.PI / 2;
	private const int MatrixSize = 48;

	private static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);

	private static MeshInstance[] Of(SkinScene scene, uint first, int count = 2) => scene.Sent.AsSpan((int)first, count).ToArray();

	private static ulong SizeOfBuffer(SkinScene scene) => Assert.Single(scene.Device.Buffers, buffer => buffer.Label == "joint matrices" && buffer.Usage == BufferUsage.Storage).Size;

	[Fact]
	public void MatricesAreThoseOfTheJoints()
	{
		using var scene = new SkinScene();
		scene.Frame();
		Assert.Equal((true, 0), (scene.Matrices.Buffer.IsNull, scene.Matrices.Version));

		var skin = scene.Skin(new() { Translation = new(1, 2, 3), Rotation = About(Vector3.UnitX, 1), Scale = new(1, 2, 0.5f) });
		var other = scene.Skin(Transform.FromXYZ(-3, 0, 0));
		scene.Joint(skin, 1).Rotation = About(Vector3.UnitZ, 0.5f);
		// It does not count.
		var bar = scene.Spawn(skin).Set(Transform.FromXYZ(7, 7, 7));
		var second = scene.Spawn(other);
		for (var frame = 0; frame < 3; frame++)
		{
			scene.Frame();
			Assert.Empty(scene.H.Errors);
			foreach (var (entity, of) in new[] { (bar, skin), (second, other) })
			{
				var place = entity.Get<SkinPlace>();
				Assert.Equal((true, false, place.First), (place.Fits, place.IsMirrored, place.Before));
				Assert.Equal(scene.Expected(of), Of(scene, place.First));
			}
			// By hand, not by what the world says: the second joint is turned, then goes the way of the first.
			var point = new Vector3(0.25f, 2, 0.25f);
			var world = Matrix4x4.CreateFromAxisAngle(Vector3.UnitZ, 0.5f + frame) * Matrix4x4.CreateTranslation(0, 1, 0)
				* Matrix4x4.CreateScale(1, 2, 0.5f) * Matrix4x4.CreateRotationX(1) * Matrix4x4.CreateTranslation(1, 2, 3);
			Assert.True(Vector3.Distance(Vector3.Transform(point - Vector3.UnitY, world), Of(scene, bar.Get<SkinPlace>().First)[1].Transform(point)) < 1e-5f);
			scene.Joint(skin, 1).Rotation = About(Vector3.UnitZ, 1.5f + frame);
		}
		Assert.Equal((4ul * MatrixSize, 1), (SizeOfBuffer(scene), scene.Matrices.Version));
	}

	[Fact]
	public void SameArraysShareAPlace()
	{
		using var scene = new SkinScene();
		var skin = scene.Skin();
		var copy = new SkinnedMesh { InverseBindposes = [.. skin.InverseBindposes], Joints = [.. skin.Joints] };
		EntityView[] bars = [
			scene.Spawn(skin), scene.Spawn(skin, scene.H.App.GetResource<Assets<Mesh>>().Add(SkinScene.Bar())), scene.Spawn(copy),
			scene.Spawn(new() { InverseBindposes = skin.InverseBindposes, Joints = copy.Joints }), scene.Spawn(new() { InverseBindposes = copy.InverseBindposes, Joints = skin.Joints })];
		uint[] Places() => [.. bars.Select(bar => bar.Get<SkinPlace>().First)];
		scene.Frame();
		var places = Places();
		Assert.Equal(places[0], places[1]);
		Assert.Equal(new uint[] { 0, 2, 4, 6 }, places[1..].Order());
		Assert.Equal(8, scene.Sent.Length);

		// They stay while the skins do. One of two that share is hidden: the other is drawn.
		bars[0].Set(Visibility.Hidden);
		bars[2].Set(Visibility.Hidden);
		scene.Joint(skin, 0).Translation.X = 1;
		scene.Frame();
		Assert.Equal(places, Places());
		Assert.Equal([true, true, false, true, true], bars.Select(bar => bar.Get<SkinPlace>().Fits));
		Assert.Equal(scene.Expected(skin), Of(scene, places[1]));
		Assert.NotEqual(scene.Expected(skin), Of(scene, places[2]));
		// The other way round.
		bars[0].Set(Visibility.Inherited);
		bars[1].Set(Visibility.Hidden);
		scene.Joint(skin, 0).Translation.X = 2;
		scene.Frame();
		Assert.True(bars[0].Get<SkinPlace>().Fits);
		Assert.Equal(scene.Expected(skin), Of(scene, places[0]));

		// Those that are left move together, and each has its own again.
		bars[0].Delete();
		bars[1].Delete();
		bars = bars[2..];
		bars[0].Set(Visibility.Inherited);
		scene.Spawn(scene.Skin(Transform.FromXYZ(5, 5, 5)));
		scene.Frame();
		scene.Frame();
		Assert.Equal(3, Places().Distinct().Count());
		Assert.All(Places(), place => Assert.InRange(place, 0u, 6u));
		Assert.All(Places(), place => Assert.Equal(scene.Expected(skin), Of(scene, place)));
		Assert.Empty(scene.H.Errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LastFrameLiesBehind(bool hasPrepass)
	{
		using var scene = new SkinScene(hasPrepass);
		SkinnedMesh[] skins = [scene.Skin(), scene.Skin(Transform.FromXYZ(2, 0, 0)), scene.Skin(Transform.FromXYZ(4, 0, 0))];
		var bars = skins.Select(skin => scene.Spawn(skin)).ToArray();
		scene.Frame();
		Assert.Equal((hasPrepass ? 12ul : 6) * MatrixSize, SizeOfBuffer(scene));
		void Check(int count, params int[] which)
		{
			var before = skins.Select(scene.Expected).ToArray();
			for (var i = 0; i < skins.Length; i++)
			{
				scene.Joint(skins[i], 0).Translation.Y += i + 1;
				scene.Joint(skins[i], 1).Rotation *= About(Vector3.UnitZ, 0.25f);
			}
			scene.Frame();
			Assert.Empty(scene.H.Errors);
			foreach (var i in which)
			{
				var place = bars[i].Get<SkinPlace>();
				Assert.Equal(place.First + (hasPrepass ? (uint)count : 0), place.Before);
				Assert.Equal(scene.Expected(skins[i]), Of(scene, place.First));
				Assert.NotEqual(before[i], scene.Expected(skins[i]));
				Assert.Equal(hasPrepass ? before[i] : scene.Expected(skins[i]), Of(scene, place.Before));
			}
		}
		Check(6, 0, 1, 2);
		Check(6, 0, 1, 2);
		// Others come and go: the last frame had these elsewhere.
		bars[0].Delete();
		scene.Spawn(scene.Skin());
		Check(8, 1, 2);
		Check(6, 1, 2);
		Assert.Equal(0u, bars[1].Get<SkinPlace>().First);
	}

	[Theory]
	[InlineData("new")]
	[InlineData("shown again")]
	[InlineData("switched on")]
	[InlineData("dropped")]
	[InlineData("other arrays")]
	[InlineData("joint was nowhere")]
	public void NoMotionWhereNothingIsKnown(string what)
	{
		using var scene = new SkinScene(hasPrepass: what != "switched on");
		var skin = scene.Skin();
		var bar = what == "new" ? default : scene.Spawn(skin);
		// It is there all the time.
		var still = scene.Spawn(scene.Skin());
		void Frame()
		{
			scene.Joint(skin, 0).Translation.X += 1;
			scene.Frame();
			Assert.Empty(scene.H.Errors);
		}
		Frame();
		Frame();
		switch (what)
		{
			case "new":
				bar = scene.Spawn(skin);
				break;
			case "shown again":
				bar.Set(Visibility.Hidden);
				Frame();
				Assert.False(bar.Get<SkinPlace>().Fits);
				bar.Set(Visibility.Inherited);
				break;
			case "switched on":
				Assert.Equal(bar.Get<SkinPlace>().First, bar.Get<SkinPlace>().Before);
				scene.Camera.Set(new MotionBlur());
				break;
			case "dropped":
				scene.Drops = true;
				Frame();
				scene.Drops = false;
				break;
			case "other arrays":
				skin = new() { InverseBindposes = skin.InverseBindposes, Joints = [.. skin.Joints] };
				bar.Set(skin);
				break;
			case "joint was nowhere":
				var joint = scene.World.Entity(skin.Joints[1]);
				joint.Unset<GlobalTransform>();
				Frame();
				Assert.False(bar.Get<SkinPlace>().Fits);
				joint.Set(new GlobalTransform());
				break;
		}
		Frame();
		var place = bar.Get<SkinPlace>();
		Assert.Equal((true, place.First), (place.Fits, place.Before));
		Assert.Equal(scene.Expected(skin), Of(scene, place.First));
		if (what is not ("switched on" or "dropped"))
			Assert.NotEqual(still.Get<SkinPlace>().First, still.Get<SkinPlace>().Before);

		var before = scene.Expected(skin);
		Frame();
		place = bar.Get<SkinPlace>();
		Assert.NotEqual(place.First, place.Before);
		Assert.Equal(before, Of(scene, place.Before));
	}

	[Fact]
	public void JointWithoutNumbersIsForgotten()
	{
		using var scene = new SkinScene(hasPrepass: true);
		var skin = scene.Skin();
		var bar = scene.Spawn(skin);
		var other = scene.Skin(Transform.FromXYZ(1, 0, 0));
		var beside = scene.Spawn(other);
		scene.Joint(skin, 1).Translation.X = float.NaN;
		scene.Frame();
		Assert.True(bar.Get<SkinPlace>().Fits);
		Assert.True(float.IsNaN(Of(scene, bar.Get<SkinPlace>().First)[1].Origin.X));
		Assert.Equal(scene.Expected(other), Of(scene, beside.Get<SkinPlace>().First));

		scene.Joint(skin, 1).Translation.X = 0;
		var first = scene.Expected(skin)[0];
		scene.Joint(skin, 0).Translation.X = 1;
		scene.Frame();
		var place = bar.Get<SkinPlace>();
		Assert.NotEqual(place.First, place.Before);
		Assert.Equal([first, scene.Expected(skin)[1]], Of(scene, place.Before));
		Assert.Empty(scene.H.Errors);
	}

	[Theory]
	[InlineData("gone")]
	[InlineData("another entity")]
	[InlineData("nowhere")]
	[InlineData("never there")]
	public void DespawnedJointIsNotDrawn(string what)
	{
		using var scene = new SkinScene(hasPrepass: true);
		var skin = scene.Skin();
		var bar = scene.Spawn(skin);
		var other = scene.Skin(Transform.FromXYZ(3, 0, 0));
		var beside = scene.Spawn(other);
		scene.Frame();
		Assert.True(bar.Get<SkinPlace>().Fits);

		if (what == "never there")
			bar.Set(new SkinnedMesh { InverseBindposes = skin.InverseBindposes, Joints = [skin.Joints[0], 0] });
		else if (what == "nowhere")
			scene.World.Entity(skin.Joints[1]).Unset<GlobalTransform>();
		else
			scene.World.Entity(skin.Joints[1]).Delete();
		if (what == "another entity")
		{
			var next = scene.World.Entity().Set(Transform.FromXYZ(9, 9, 9));
			Assert.Equal((uint)skin.Joints[1], (uint)next.ID);
			Assert.NotEqual(skin.Joints[1], next.ID);
		}
		for (var i = 0; i < 3; i++)
		{
			scene.Joint(other, 1).Translation.X += 1;
			scene.Frame();
			Assert.False(bar.Get<SkinPlace>().Fits);
			Assert.True(beside.Get<SkinPlace>().Fits);
			Assert.Equal(scene.Expected(other), Of(scene, beside.Get<SkinPlace>().First));
		}
		// The mesh goes too, and what gets its id is not bent.
		bar.Delete();
		var plain = scene.World.Entity().Set(new Mesh3d { Mesh = scene.Mesh });
		scene.Frame();
		Assert.False(plain.Has<SkinPlace>());
		Assert.Empty(scene.H.Errors);
	}

	[Theory]
	[InlineData("no joints in the mesh", "no Mesh.Joints")]
	[InlineData("joint that is not there", "needs the joint 1, counted from 0, but its SkinnedMesh has 1 Joints")]
	[InlineData("no arrays", "no Joints")]
	[InlineData("no bindposes", "no InverseBindposes")]
	[InlineData("lengths", "2 InverseBindposes but 3 Joints")]
	public void WrongSkinIsReportedOnce(string what, string expected)
	{
		using var scene = new SkinScene();
		var skin = scene.Skin();
		var good = scene.Spawn(skin);
		var mesh = scene.H.App.GetResource<Assets<Mesh>>().Add(what == "no joints in the mesh" ? Mesh.Cuboid() : SkinScene.Bar());
		var wrong = what switch
		{
			"joint that is not there" => new() { InverseBindposes = [skin.InverseBindposes[0]], Joints = [skin.Joints[0]] },
			"no arrays" => default,
			"no bindposes" => skin with { InverseBindposes = null! },
			"lengths" => skin with { Joints = [.. skin.Joints, skin.Joints[0]] },
			_ => skin,
		};
		EntityView[] bars = [scene.Spawn(wrong, mesh), scene.Spawn(wrong, mesh)];
		for (var i = 0; i < 3; i++)
		{
			scene.Frame();
			Assert.All(bars, bar => Assert.False(bar.Get<SkinPlace>().Fits));
			Assert.True(good.Get<SkinPlace>().Fits);
		}
		var (source, error) = Assert.Single(scene.H.Errors);
		Assert.Equal(GpuMeshes.NameOf(mesh), source);
		Assert.Contains(expected, error.Message);

		// Put right.
		if (what != "no joints in the mesh")
		{
			bars[0].Set(skin);
			scene.Frame();
			Assert.True(bars[0].Get<SkinPlace>().Fits);
		}
	}

	[Fact]
	public void MeshThatIsNotThereIsNoError()
	{
		using var scene = new SkinScene();
		var meshes = scene.H.App.GetResource<Assets<Mesh>>();
		var broken = SkinScene.Bar();
		broken.JointWeights = null;
		EntityView[] bars = [scene.Spawn(scene.Skin()), scene.Spawn(scene.Skin(), default(Handle<Mesh>)), scene.Spawn(scene.Skin(), meshes.Add(broken)), scene.Spawn(scene.Skin(), meshes.Add(new() { Joints = [], JointWeights = [] }))];
		meshes.Remove(scene.Mesh);
		scene.Frame();
		scene.Frame();
		Assert.All(bars[..3], bar => Assert.False(bar.Get<SkinPlace>().Fits));
		// That of the mesh itself.
		Assert.Contains("joint weights", Assert.Single(scene.H.Errors).Error.Message);
	}

	[Fact]
	public void BoxFollowsTheJoints()
	{
		using var scene = new SkinScene();
		var skin = scene.Skin(new() { Translation = new(1, -1, 0), Rotation = About(Vector3.UnitY, 0.5f), Scale = new(1, 1, 2) });
		var mesh = SkinScene.Bar();
		Transform own = new() { Translation = new(3, 2, 1), Rotation = About(Vector3.UnitY, 0.5f), Scale = new(2, -1, 0.5f) };
		var bar = scene.Spawn(skin).Set(own);
		void Check()
		{
			scene.Frame();
			Assert.Empty(scene.H.Errors);
			var bent = SkinMath.Bend(mesh, skin, scene.Worlds(skin));
			var box = bar.Get<Aabb>();
			Assert.True(Matrix4x4.Invert(own.ToMatrix(), out var fromWorld));
			Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
			foreach (var point in bent.Select(point => Vector3.Transform(point, fromWorld)))
			{
				(min, max) = (Vector3.Min(min, point), Vector3.Max(max, point));
				for (var axis = 0; axis < 3; axis++)
					Assert.InRange(MathF.Abs(point[axis] - box.Center[axis]), 0, box.HalfExtents[axis] + 1e-4f);
			}
			// Along the axes of the entity: a box that is turned with it is no longer in the world.
			for (var axis = 0; axis < 3; axis++)
				Assert.InRange(box.HalfExtents[axis] * 2, 0, (max[axis] - min[axis]) * 1.5f);
		}
		Check();
		scene.Joint(skin, 1).Rotation = About(Vector3.UnitZ, Quarter);
		Check();
		scene.Joint(skin, 0).Translation = new(-20, 0, 5);
		Check();

		// Another mesh in its place.
		mesh = SkinScene.Bar();
		for (var i = 0; i < mesh.Positions.Length; i++)
			mesh.Positions[i] *= new Vector3(3, 1, 3);
		scene.H.App.GetResource<Assets<Mesh>>().GetMut(scene.Mesh) = mesh;
		Check();

		// Without a skin it is that of the mesh at rest.
		bar.Unset<SkinnedMesh>();
		scene.Frame();
		Assert.Equal((new Vector3(0, 1, 0), new Vector3(0.75f, 1, 0.75f)), (bar.Get<Aabb>().Center, bar.Get<Aabb>().HalfExtents));
	}

	[Fact]
	public void BoxesAreThoseOfWhatAJointMoves()
	{
		var meshes = new Assets<Mesh>();
		var boxes = new JointBoxes();
		var mesh = meshes.Add(new()
		{
			Positions = [new(1, 2, 3), new(-1, 0, 0), new(5, 5, 5), new(float.NaN, 0, 0), new(-3e38f, 0, 0), new(3e38f, 0, 0)],
			// Without any weight the first one moves it, a weight below 0 is none, and the last joint moves only what is nowhere.
			Joints = [new(1, 3, 0, 0), new(1, 3, 0, 0), new(3, 1, 0, 0), new(6, 0, 0, 0), new(5, 0, 0, 0), new(5, 0, 0, 0)],
			JointWeights = [new(1, 1, 0, 0), new(2, 0, 0, 0), new(0, -1, 0, 0), new(1, 0, 0, 0), new(1, 0, 0, 0), new(1, 0, 0, 0)],
		});
		var of = boxes.Of(mesh, meshes)!;
		Assert.Equal(7, of.Length);
		Assert.Equal([1, 3, 5], Enumerable.Range(0, 7).Where(joint => of[joint].HalfExtents.X >= 0));
		Assert.Equal((new Vector3(0, 1, 1.5f), new Vector3(1, 1, 1.5f)), (of[1].Center, of[1].HalfExtents));
		Assert.Equal((new Vector3(3, 3.5f, 4), new Vector3(2, 1.5f, 1)), (of[3].Center, of[3].HalfExtents));
		Assert.Equal((Vector3.Zero, new Vector3(3e38f, 0, 0)), (of[5].Center, of[5].HalfExtents));
		Assert.Same(of, boxes.Of(mesh, meshes));
		meshes.GetMut(mesh).Joints = null;
		Assert.Null(boxes.Of(mesh, meshes));
	}

	[Theory]
	[InlineData("scale of 0")]
	[InlineData("entity without numbers")]
	[InlineData("joint without numbers")]
	[InlineData("first joint without numbers")]
	[InlineData("joint at the end of the numbers")]
	public void BoxOfNoInverse(string what)
	{
		using var scene = new SkinScene();
		var skin = scene.Skin();
		// Behind the camera, while the joints are before it.
		var bar = scene.Spawn(skin).Set(Transform.FromXYZ(0, 0, 100));
		scene.Frame();
		Assert.True(bar.Get<ViewVisibility>().Value);
		switch (what)
		{
			case "scale of 0": bar.Get<Transform>().Scale = Vector3.Zero; break;
			case "entity without numbers": bar.Get<Transform>().Translation.X = float.NaN; break;
			case "joint without numbers": scene.Joint(skin, 1).Rotation.X = float.NaN; break;
			case "first joint without numbers":
				// The other one is no child of it.
				bar.Set(new SkinnedMesh { InverseBindposes = skin.InverseBindposes, Joints = [skin.Joints[0], scene.World.Entity().Set(Transform.FromXYZ(0, 1, 0)).ID] });
				scene.Joint(skin, 0).Rotation.X = float.NaN;
				break;
			default: scene.Joint(skin, 1).Translation.X = 3e38f; break;
		}
		for (var i = 0; i < 2; i++)
		{
			scene.Frame();
			Assert.Equal((true, true), (bar.Get<ViewVisibility>().Value, bar.Get<SkinPlace>().Fits));
			// What the lists of meshes make of it.
			var bounds = CullBounds.Of(new(bar.Get<GlobalTransform>().Value), bar.Get<Aabb>(), true, true, false, new() { Mask = 5 }, 7);
			Assert.Equal((5u, CullBounds.Casts | 7u), (bounds.Layers, bounds.Group));
		}
		Assert.Empty(scene.H.Errors);

		// With numbers again it is culled again.
		scene.H.Get<Transform>(bar.ID) = Transform.FromXYZ(0, 0, 100);
		scene.Joint(bar.Get<SkinnedMesh>(), 0) = scene.Joint(bar.Get<SkinnedMesh>(), 1) = Transform.FromXYZ(0, 0, 100);
		scene.Frame();
		Assert.False(bar.Get<ViewVisibility>().Value);
	}

	/// <summary>How far a point is outside of a box in the world, as the planes of a frustum find it: along each of some directions.</summary>
	private static float Outside(in Aabb box, in Matrix4x4 world, Vector3 point)
	{
		var most = 0f;
		for (var i = 0; i < 26; i++)
		{
			var number = i < 13 ? i : i + 1; // all but (0, 0, 0)
			var way = Vector3.Normalize(new(number % 3 - 1, number / 3 % 3 - 1, number / 9 - 1));
			var reach = MathF.Abs(Vector3.Dot(way, new(world.M11, world.M12, world.M13))) * box.HalfExtents.X + MathF.Abs(Vector3.Dot(way, new(world.M21, world.M22, world.M23))) * box.HalfExtents.Y
				+ MathF.Abs(Vector3.Dot(way, new(world.M31, world.M32, world.M33))) * box.HalfExtents.Z;
			most = MathF.Max(most, Vector3.Dot(way, point - Vector3.Transform(box.Center, world)) - reach);
		}
		return most;
	}

	// The bar and its joints are below a parent that is flat, and all are turned: rounding then leaves a matrix that is not quite flat.
	[Theory]
	[InlineData(0)]
	[InlineData(1e-9f)]
	[InlineData(1e-7f)]
	[InlineData(1e-6f)]
	[InlineData(1e-5f)]
	[InlineData(1e-4f)]
	[InlineData(1e-2f)]
	public void BoxBelowAFlatParent(float height)
	{
		using var scene = new SkinScene();
		var random = new Random(7);
		float Any() => random.NextSingle() * 2 - 1;
		Quaternion Turn() => Quaternion.Normalize(new(Any(), Any(), Any(), Any()));
		List<(EntityView Bar, SkinnedMesh Skin)> bars = [];
		for (var i = 0; i < 500; i++)
		{
			var parent = scene.World.Entity().Set(new Transform { Translation = new Vector3(Any(), Any(), Any()) * 100, Rotation = Turn(), Scale = new(1, height, 1) });
			var skin = scene.Skin(new() { Translation = new(Any(), Any(), Any()), Rotation = Turn() });
			scene.Joint(skin, 1).Rotation = Turn();
			var bar = scene.Spawn(skin).Set(new Transform { Translation = new(Any(), Any(), Any()), Rotation = Turn() });
			parent.AddChild(skin.Joints[0]);
			parent.AddChild(bar.ID);
			bars.Add((bar, skin));
		}
		scene.Frame();
		var mesh = SkinScene.Bar();
		var known = bars.Where(bar => !bar.Bar.Get<Aabb>().IsEverywhere).ToArray();
		var missed = known.Select(bar => SkinMath.Bend(mesh, bar.Skin, scene.Worlds(bar.Skin)).Max(point => Outside(bar.Bar.Get<Aabb>(), bar.Bar.Get<GlobalTransform>().Value, point))).Append(0).ToArray();
		Assert.True(missed.Max() < 0.005f, $"{missed.Count(by => by >= 0.005f)} of {known.Length} boxes miss a vertex, by {missed.Max()} at most");
		// Where it can be known it is.
		if (height is 0 or 1e-2f)
			Assert.Equal(height == 0 ? 0 : bars.Count, known.Length);
	}

	// A scale of its own is no reason to know nothing, nor is one whose volume is more or less than a float holds.
	[Theory]
	[InlineData(1e-9f, 1, 1)]
	[InlineData(1, 1e-9f, 1e-9f)]
	[InlineData(1e-13f, 1e-13f, 1e-13f)]
	[InlineData(1e13f, 1e13f, 1e13f)]
	public void BoxOfAnEntityWithAScaleOfItsOwn(float x, float y, float z)
	{
		using var scene = new SkinScene();
		var skin = scene.Skin(new() { Rotation = About(Vector3.UnitX, 0.4f) });
		var bar = scene.Spawn(skin).Set(new Transform { Translation = new(1, 2, 3), Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3), Scale = new(x, y, z) });
		scene.Frame();
		var (box, world) = (bar.Get<Aabb>(), bar.Get<GlobalTransform>().Value);
		Assert.False(box.IsEverywhere);
		Assert.All(SkinMath.Bend(SkinScene.Bar(), skin, scene.Worlds(skin)), point => Assert.InRange(Outside(box, world, point), 0, 1e-4f));
		// Nor does it hold all there is.
		Assert.True(Outside(box, world, new(20, 0, 0)) > 5);
	}

	[Fact]
	public void Mirrored()
	{
		using var scene = new SkinScene();
		var skin = scene.Skin();
		// Its own scale does not count, nor does that of the second joint alone.
		var bar = scene.Spawn(skin).Set(new Transform { Scale = new(-1, 1, 1) });
		scene.Joint(skin, 1).Scale.X = -1;
		scene.Frame();
		Assert.False(bar.Get<SkinPlace>().IsMirrored);
		scene.Joint(skin, 0).Scale.X = -1;
		scene.Frame();
		Assert.True(bar.Get<SkinPlace>().IsMirrored);
		// Not by the joint alone: it was bound mirrored.
		var bound = skin with { InverseBindposes = [Matrix4x4.CreateScale(-1, 1, 1), skin.InverseBindposes[1]] };
		var other = scene.Spawn(bound);
		scene.Frame();
		Assert.False(other.Get<SkinPlace>().IsMirrored);
		// Hiding is no reason to sort it anew.
		bar.Set(Visibility.Hidden);
		scene.Frame();
		Assert.Equal((false, true), (bar.Get<SkinPlace>().Fits, bar.Get<SkinPlace>().IsMirrored));
	}

	[Fact]
	public void BufferGrowsAndIsReleased()
	{
		var scene = new SkinScene(hasPrepass: true);
		scene.Spawn(scene.Skin());
		scene.Frame();
		var (buffer, version) = (scene.Matrices.Buffer, scene.Matrices.Version);
		scene.Frame();
		Assert.Equal((buffer, version), (scene.Matrices.Buffer, scene.Matrices.Version));
		SkinnedMesh[] skins = [.. Enumerable.Range(0, 50).Select(i => scene.Skin(Transform.FromXYZ(i, 0, 0)))];
		var bars = skins.Select(skin => scene.Spawn(skin)).ToArray();
		scene.Frame();
		Assert.Equal(version + 1, scene.Matrices.Version);
		Assert.NotEqual(buffer, scene.Matrices.Buffer);
		for (var i = 0; i < bars.Length; i++)
			Assert.Equal(scene.Expected(skins[i]), Of(scene, bars[i].Get<SkinPlace>().First));
		SizeOfBuffer(scene);
		scene.Dispose();
		Assert.DoesNotContain("joint matrices", scene.Device.Live);
		Assert.Empty(scene.H.Errors);
		// The game goes on.
		scene.H.Frame();
	}

	[Fact]
	public void RefusedBufferIsReportedOnce()
	{
		using var scene = new SkinScene(hasPrepass: true);
		var skin = scene.Skin();
		var bar = scene.Spawn(skin);
		scene.Frame();
		var version = scene.Matrices.Version;
		Assert.True(scene.Matrices.Buffer.IsNotNull);

		// More than it has room for.
		scene.Device.Refuses = label => label == "joint matrices";
		for (var i = 0; i < 50; i++)
			scene.Spawn(scene.Skin());
		for (var i = 0; i < 3; i++)
		{
			scene.Joint(skin, 0).Translation.X += 1;
			scene.Frame();
			Assert.Equal((true, version + 1), (scene.Matrices.Buffer.IsNull, scene.Matrices.Version));
			Assert.DoesNotContain("joint matrices", scene.Device.Live);
		}
		Assert.Equal("joint matrices", Assert.Single(scene.H.Errors).Source);

		scene.Device.Refuses = null;
		scene.Frame();
		Assert.Equal((true, version + 2), (scene.Matrices.Buffer.IsNotNull, scene.Matrices.Version));
		Assert.Equal(scene.Expected(skin), Of(scene, bar.Get<SkinPlace>().First));
		Assert.Single(scene.H.Errors);
	}

	private static List<string> Play(int? workers)
	{
		using var scene = new SkinScene(hasPrepass: true, workers);
		var random = new Random(6);
		List<string> frames = [];
		List<(SkinnedMesh Skin, EntityView Bar)> bars = [];
		Transform Any() => new() { Translation = new(random.Next(-9, 9), random.Next(-9, 9), random.Next(-9, 9)), Rotation = About(Vector3.UnitX, random.NextSingle()), Scale = new(random.Next(2) * 2 - 1, 1, 1) };
		for (var frame = 0; frame < 4; frame++)
		{
			for (var i = 0; i < (frame == 0 ? 200 : 10); i++)
			{
				var skin = i % 7 == 6 ? bars[^3].Skin : scene.Skin(Any());
				bars.Add((skin, scene.Spawn(skin).Set(Any()).Set(random.Next(6) == 0 ? Visibility.Hidden : Visibility.Inherited)));
				// Several archetypes.
				if (i % 5 == 0)
					bars[^1].Bar.Set(new NoFrustumCulling());
			}
			if (frame == 2)
			{
				for (var i = 0; i < 9; i++)
					scene.World.Entity(bars[i * 8].Skin.Joints[1]).Delete();
			}
			foreach (var (skin, _) in bars)
				scene.Joint(skin, 0) = Any();
			scene.Frame();
			Assert.Empty(scene.H.Errors);
			frames.Add(Convert.ToHexString(MemoryMarshal.AsBytes(scene.Sent.AsSpan())));
			frames.Add(string.Join('\n', bars.Select(bar => (bar.Bar.Get<SkinPlace>(), bar.Bar.Get<Aabb>())).Select(bar
				=> $"{bar.Item1.First} {bar.Item1.Before} {bar.Item1.Fits} {bar.Item1.IsMirrored} {bar.Item2.Center:R} {bar.Item2.HalfExtents:R}")));
		}
		return frames;
	}

	[Theory]
	[InlineData(1)]
	[InlineData(2)]
	[InlineData(8)]
	public void ThreadsGiveTheSame(int workers)
	{
		var alone = Play(null);
		Assert.Equal(alone, Play(workers));
		Assert.Equal(alone.Count, alone.Distinct().Count());
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), executor: new ThreadedSystemExecutor(4));
		h.App.FewThings = 1;
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 20)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(SkinScene.Bar());
		var material = h.App.GetResource<Assets<StandardMaterial>>().Add(new());
		List<ulong> joints = [];
		for (var i = 0; i < 100; i++)
		{
			SkinnedMesh skin = new() { InverseBindposes = [Matrix4x4.Identity, Matrix4x4.Identity], Joints = [world.Entity().Set(new Transform()).ID, world.Entity().Set(new Transform()).ID] };
			joints.AddRange(skin.Joints);
			// One of each ten does not fit.
			world.Entity().Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material }).Set(i % 10 == 0 ? skin with { InverseBindposes = [] } : skin);
		}
		h.App.AddSystem((Query<Data<Transform>, Without<Camera3d>> transforms) =>
		{
			foreach (var (_, transform) in transforms)
				transform.Ref.Translation.X += 0.01f;
		}).InStage(Stage.Update).Build();
		Assert.Equal(0, WorkerBytes.OfWarmFrames(h.App));
		Assert.Single(h.Errors);
		Assert.All(joints, joint => Assert.True(h.Get<Transform>(joint).Translation.X > 1));
	}

	[Fact]
	public void SystemsAreOrdered()
	{
		using var scene = new SkinScene();
		Assert.DoesNotContain(scene.H.App.FindAmbiguities(), ambiguity => ambiguity.ToString()!.Contains("Skin") || ambiguity.ToString()!.Contains(nameof(Aabb)));
	}

	[Fact]
	public void SystemsAreOrderedInTheWholeScene()
	{
		using var h = WholeScene.Create(new BlankDevice());
		// A name does not say whose system it is, but what the two share does: nothing of the skins or of the animation touches these.
		Assert.Empty(h.App.FindAmbiguities().Where(found => found.Conflicts.Except([typeof(Assets<Image>), typeof(UI.UiLayoutContext)]).Any()).Select(found => found.ToString()));
	}
}
