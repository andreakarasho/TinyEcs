using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Faces, against plain meshes that have the shape of <see cref="MorphMath"/> and, with joints, of <see cref="SkinMath"/> after it.</summary>
public sealed class MorphDrawTests : BentScene
{
	private static Mesh Face(bool hasJoints = true) => SkinScene.Face(Bar(), hasJoints);

	/// <summary>For a shape that both joints move alike.</summary>
	private static readonly SkinnedMesh s_two = new() { InverseBindposes = [Matrix4x4.Identity, Matrix4x4.Identity] };

	private EntityView Spawn<T>(Mesh mesh, Handle<T> material, float[] weights, SkinnedMesh? skin = null, Transform? at = null) where T : struct, IMaterial<T>
	{
		var face = World.Entity(Spawn(Meshes.Add(mesh), material, at)).Set(new MorphWeights(weights)).Set(new MeshMorphWeights());
		if (skin is { } bends)
			face.Set(bends);
		return face;
	}

	private Mesh Shape(Mesh mesh, ReadOnlySpan<float> weights, SkinnedMesh? skin)
	{
		var moved = MorphMath.Moved(mesh, weights);
		if (skin is not { } bends)
			return moved;
		var shape = SkinMath.Shape(moved, bends, Worlds(bends));
		// The triangles of a mirrored one are turned the other way, which is that of its front.
		if (Worlds(bends)[0].GetDeterminant() < 0)
			shape.Indices = [.. shape.Indices!.Chunk(3).SelectMany(corners => corners.Reverse())];
		return shape;
	}

	private byte[] PictureOf<T>(Handle<T> material, Transform? at, params Mesh[] shapes) where T : struct, IMaterial<T>
	{
		var plain = shapes.Select(shape => Spawn(Meshes.Add(shape), material, at)).ToArray();
		var picture = Picture();
		foreach (var entity in plain)
			World.Delete(entity);
		return picture;
	}

	/// <summary>Draws a face, then a plain mesh of its shape instead of it, and compares the pictures, which it gives.</summary>
	/// <param name="shown">The weights that it is to show.</param>
	private byte[] IsDrawnAs<T>(EntityView face, Mesh mesh, float[] shown, Handle<T> material, SkinnedMesh? skin = null, int steps = 2) where T : struct, IMaterial<T>
	{
		var got = Picture();
		face.Set(Visibility.Hidden);
		var nothing = Picture();
		var expected = PictureOf(material, skin is null ? face.Get<Transform>() : null, Shape(mesh, shown, skin));
		face.Set(Visibility.Inherited);
		Assert.InRange(Differing(expected, nothing), 100, 64 * 64);
		IsSame(expected, got, steps, string.Join(' ', shown));
		return got;
	}

	private Handle<Image> Bumps() => _h.Images.Add(Image.FromPixels(1, 1, [190, 90, 200, 255], ImageFormat.Rgba8Unorm));

	private static readonly float[][] s_mixes = [[0, 0, 0], [0.5f, 0, 0], [1, 0, 0], [0, -0.5f, 0], [0, 0, 1.7f], [0.5f, 1, 0], [-0.5f, 0.5f, 1]];

	public enum Body { Still, Bent, Mirrored, MirroredBent, Scaled, ScaledBent }

	public static IEnumerable<object[]> Bodies => from body in Enum.GetValues<Body>() from isOnGpu in new[] { false, true } select (object[])[body, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Bodies))]
	public void MovedAsTheFormula(Body body, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		var at = Root() with { Scale = body switch { Body.Mirrored or Body.MirroredBent => new(-1, 1, 1), Body.Scaled or Body.ScaledBent => new(1, 2, 0.5f), _ => Vector3.One } };
		SkinnedMesh? skin = body is Body.Bent or Body.MirroredBent or Body.ScaledBent ? Skin(at, 40, Vector3.Normalize(new(0.3f, 0, 1))) : null;
		var mesh = Face(skin is not null);
		var material = Standard.Add(new() { NormalMapTexture = Bumps() });
		var face = Spawn(mesh, material, new float[3], skin, skin is null ? at : null);
		HashSet<string> pictures = [];
		foreach (var weights in s_mixes)
		{
			weights.CopyTo(face.Get<MorphWeights>().Weights);
			// The differences of normals are half floats, which shows where the light grazes it.
			pictures.Add(Convert.ToHexString(IsDrawnAs(face, mesh, weights, material, skin, steps: 3)));
		}
		Assert.Equal(s_mixes.Length, pictures.Count);
	}

	public enum Kind { Opaque, Mask, Blend, Add, Lifted }

	public static IEnumerable<object[]> Kinds => from kind in Enum.GetValues<Kind>() from hasPrepass in new[] { false, true } from isOnGpu in new[] { false, true } select (object[])[kind, hasPrepass, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Kinds))]
	public void EachKindOfMaterial(Kind kind, bool hasPrepass, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		if (hasPrepass)
			// Ambient occlusion is of the prepass, and moves nothing in the picture.
			World.Entity(_camera).Set(new ScreenSpaceAmbientOcclusion());
		Ambient.Brightness = 500;
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), new StandardMaterial { BaseColor = Color.Srgb(0.4f, 0.5f, 0.7f) }, At(0, 0, -1));
		var mesh = Face();
		void Check<T>(Handle<T> material) where T : struct, IMaterial<T>
		{
			// One on a skeleton, and one without.
			foreach (var skin in new SkinnedMesh?[] { Skin(Root(), 45), null })
			{
				var face = Spawn(mesh, material, [0.7f, 0, 1], skin, skin is null ? Root() : null);
				IsDrawnAs(face, mesh, [0.7f, 0, 1], material, skin);
				face.Delete();
			}
		}
		if (kind == Kind.Lifted)
		{
			Check(Use(Lifted.Fragment, Lifted.Vertex, new Lifted { Color = Vector4.One }));
			return;
		}
		var holes = Picture(4, 4, [.. Enumerable.Range(0, 16).SelectMany(i => (byte[])[255, (byte)(i * 16), 50, (byte)(i % 3 * 100)])]);
		Check(Standard.Add(kind switch
		{
			Kind.Mask => new() { BaseColorTexture = holes, AlphaMode = AlphaMode.Mask(0.5f), CullMode = CullMode.None },
			Kind.Blend => new() { BaseColor = Color.Red with { A = 0.5f }, AlphaMode = AlphaMode.Blend },
			Kind.Add => new() { BaseColor = Color.Red with { A = 0.5f }, AlphaMode = AlphaMode.Add },
			_ => new(),
		}));
	}

	[GpuTheory]
	[BothWays("sun")]
	[BothWays("spot")]
	[BothWays("point")]
	public void Shadows(string light, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Wall(new() { PerceptualRoughness = 1 });
		var at = Towards(-3, 1, 4);
		_ = light switch
		{
			"sun" => Light(new DirectionalLight { Illuminance = 2500, ShadowMapsEnabled = true }, at),
			"spot" => Light(new SpotLight { Intensity = 300_000, ShadowMapsEnabled = true }, at),
			_ => Light(new PointLight { Intensity = 300_000, ShadowMapsEnabled = true }, at),
		};
		var (mesh, material) = (Face(), Standard.Add(new()));
		foreach (var skin in new SkinnedMesh?[] { Skin(Root(-0.3f, 0.8f), 60), null })
		{
			var face = Spawn(mesh, material, [1.5f, 0, 0], skin, skin is null ? Root(-0.3f, 0.8f) : null);
			// Its box is that of the mesh at rest, and one side of a point light sees only what the face moves out of that.
			face.Set<NoFrustumCulling>();
			var with = IsDrawnAs(face, mesh, [1.5f, 0, 0], material, skin);
			// The shadow is there.
			face.Set<NotShadowCaster>();
			Assert.InRange(Differing(with, Picture()), 50, 64 * 64);
			face.Delete();
		}
	}

	private static Vector2 OnScreen(Vector3 world) => new Vector2(world.X, -world.Y) / ((Eye.Z - world.Z) * MathF.Tan(MathF.PI / 8) * 2);

	/// <summary>A square of 2 that the first target makes wider, each point by its X, and the second moves up.</summary>
	private static Mesh Square(int more = 0)
	{
		var square = Mesh.Rectangle(2, 2);
		square.MorphTargets = [new() { Positions = [.. square.Positions.Select(at => at with { Y = 0 })] }, new() { Positions = [.. square.Positions.Select(_ => Vector3.UnitY)] },
			.. Enumerable.Range(0, more).Select(_ => new MorphTarget())];
		return square;
	}

	[GpuTheory]
	[BothWays(false, false)]
	[BothWays(false, true)]
	[BothWays(true, false)]
	[BothWays(true, true)]
	public void Motion(bool hasTaa, bool hasJoints, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var probe = new PrepassProbe(_h);
		var square = Square();
		if (hasJoints)
			(square.Joints, square.JointWeights) = ([.. square.Positions.Select(at => new VertexJoints(0, 1, 0, 0))], [.. square.Positions.Select(at => at.Y > 0 ? Vector4.UnitY : Vector4.UnitX)]);
		var face = Spawn(square, Standard.Add(new()), [0, 0], hasJoints ? Skin(new()) : null);
		// Where the second joint is bound.
		var (wide, up) = (0f, 0f);
		void Go(float wider = 0.1f, float higher = 0.02f)
		{
			(wide, up) = (wide + wider, up + higher);
			(face.Get<MorphWeights>()[0], face.Get<MorphWeights>()[1]) = (wide, up);
			Frame();
		}
		// The jitter of TAA is half a pixel at most, and a point next to it moves a little differently.
		var error = hasTaa ? 0.004f : 0.001f;
		void Moved(float wider = 0.1f, float higher = 0.02f)
		{
			for (var y = 24; y < 40; y += 3)
			{
				for (var x = 24; x < 40; x += 3)
				{
					var ray = RayOf(x, y);
					var now = Eye + ray * (Eye.Z / -ray.Z);
					var before = now with { X = now.X / (1 + wide) * (1 + wide - wider), Y = now.Y - higher };
					var (expected, got) = (OnScreen(now) - OnScreen(before), probe.Motion(x, y));
					Assert.True(probe.IsDrawn(x, y));
					Assert.True((expected - got).Length() < error, $"({x}, {y}): expected {expected}, got {got}");
				}
			}
		}
		void Rests()
		{
			for (var i = 0; i < 64 * 64; i++)
				Assert.Equal(Vector2.Zero, probe.Motion(i % 64, i / 64));
		}

		Go();
		// The first frame with an effect: it moves already.
		if (hasTaa)
			World.Entity(_camera).Set(new TemporalAntiAliasing());
		else
			World.Entity(_camera).Set(new MotionBlur());
		Go();
		Rests();
		for (var i = 0; i < 3; i++)
		{
			Go();
			Moved();
		}
		// A target that goes off, and comes on again.
		Go(-wide);
		Moved(-0.5f);
		Go(0.3f);
		Moved(0.3f);
		// Shown again after it was hidden.
		face.Set(Visibility.Hidden);
		Go();
		Assert.False(probe.IsDrawn());
		face.Set(Visibility.Inherited);
		Go();
		Rests();
		Go();
		Moved();
		// Another number of targets.
		var more = Square(more: 1);
		(more.Joints, more.JointWeights) = (square.Joints, square.JointWeights);
		Meshes.GetMut(face.Get<Mesh3d>().Mesh) = more;
		Go();
		Rests();
		Go();
		Moved();
		Go(0, 0);
		Rests();
	}

	[GpuTheory]
	[BothWays]
	public void TwoFacesOneDraw(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		var (mesh, material) = (Face(hasJoints: false), Standard.Add(new()));
		var handle = Meshes.Add(mesh);
		var faces = new[] { (Root(-0.7f), new float[] { 1, 0 }), (Root(0.7f), [0, 1]) };
		var drawn = faces.Select(face => World.Entity(Spawn(handle, material, face.Item1)).Set(new MorphWeights(face.Item2)).Set(new MeshMorphWeights())).ToArray();
		var got = Picture();
		Assert.Single(Phases[0].Opaque);
		Assert.Equal(2, Assert.Single(_h.Render.App.GetResource<BentMeshes<StandardMaterial>>().List.Table.Groups).Count);
		foreach (var face in drawn)
			face.Delete();
		foreach (var (at, weights) in faces)
			Spawn(Meshes.Add(MorphMath.Moved(mesh, weights)), material, at);
		IsSame(Picture(), got, 2);
	}

	[GpuTheory]
	[BothWays]
	public void PreviousAxesOfAUser(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var material = Use(Lifted.Fragment.Replace("vec4f(in.uv, 1, 1)", "1"), Axes.Vertex, new Axes { Color = new(1, 0, 0, 1) });
		var probe = new PrepassProbe(_h);
		World.Entity(_camera).Set(new MotionBlur());
		Spawn(Face(hasJoints: false), material, [1], at: Root(0.8f));
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), material, At(-0.8f, 0, 0));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal((Red, Red), (Pixel(42), Pixel(20)));
		Assert.Equal((false, true), (probe.IsDrawn(42), probe.IsDrawn(20)));
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains(_h.Errors, error => error.Source.Contains("test::Axes_vertex") && error.Error.Message.Contains("previous_origin"));
		Assert.Contains(_h.Errors, error => error.Source == nameof(Axes) && error.Error.Message.Contains("prepass"));
	}

	[GpuTheory]
	[BothWays]
	public void EntityMovesIt(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		// Its joints do not bend it: there is no skin.
		var (mesh, material) = (Face(), Standard.Add(Unlit(Color.Red)));
		var parent = World.Entity().Set(At(0.3f, 0, 0));
		var face = Spawn(mesh, material, [0.5f, 0.5f], at: Root());
		IsDrawnAs(face, mesh, [0.5f, 0.5f], material, steps: 1);
		foreach (var at in new[] { Root(-0.5f, 0.2f, 70), Root(0.4f) with { Scale = new(1.5f, 0.5f, 1) } })
		{
			face.Set(at);
			IsDrawnAs(face, mesh, [0.5f, 0.5f], material, steps: 1);
		}
		parent.AddChild(face);
		var got = Picture();
		face.Delete();
		IsSame(PictureOf(material, null, SkinMath.Shape(MorphMath.Moved(mesh, [0.5f, 0.5f]), s_two,
			[(Root(0.4f) with { Scale = new(1.5f, 0.5f, 1) }).ToMatrix() * Matrix4x4.CreateTranslation(0.3f, 0, 0), (Root(0.4f) with { Scale = new(1.5f, 0.5f, 1) }).ToMatrix() * Matrix4x4.CreateTranslation(0.3f, 0, 0)])), got, 1);
	}

	[GpuTheory]
	[BothWays]
	public void JointsMoveIt(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var (mesh, material, skin) = (Face(), Standard.Add(Unlit(Color.Red)), Skin(Root(), 45));
		var face = Spawn(mesh, material, [0.5f, 0.5f], skin);
		var expected = IsDrawnAs(face, mesh, [0.5f, 0.5f], material, skin, steps: 1);
		foreach (var at in new Transform[] { At(10, 0, 0), new() { Scale = new(-1, 1, 1) }, new() { Scale = Vector3.Zero }, At(float.NaN, 0, 0) })
		{
			face.Set(at);
			Assert.Equal(expected, Picture());
		}
		_h.Get<Transform>(skin.Joints[1]).Rotation = About(Vector3.UnitZ, -30);
		Assert.NotEqual(expected, IsDrawnAs(face, mesh, [0.5f, 0.5f], material, skin, steps: 1));
	}

	public enum Case { FewerWeights, MoreWeights, NoWeights, NoComponent, NoTargets, NoTargetsButJoints, NoSkin, NoSkinWithoutTargets, SkinOnAMeshWithoutJoints, SkinWithTooFewJoints }

	public static IEnumerable<object[]> Cases => from of in Enum.GetValues<Case>() from isOnGpu in new[] { false, true } select (object[])[of, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Cases))]
	public void EachCaseOfTheTable(Case of, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var material = Standard.Add(Unlit(Color.Red));
		var (mesh, skin) = (Face(), Skin(Root(), 45));
		string? report = null;
		switch (of)
		{
			case Case.FewerWeights: IsDrawnAs(Spawn(mesh, material, [1], skin), mesh, [1, 0, 0], material, skin, 1); break;
			case Case.MoreWeights: IsDrawnAs(Spawn(mesh, material, [0, 0, 1, 5, 5], skin), mesh, [0, 0, 1], material, skin, 1); break;
			case Case.NoWeights:
				var face = Spawn(mesh, material, [1, 1, 1], skin);
				face.Unset<MorphWeights>();
				IsDrawnAs(face, mesh, [], material, skin, 1);
				break;
			case Case.NoComponent:
				face = Spawn(mesh, material, [1, 1, 1], skin);
				face.Unset<MeshMorphWeights>();
				IsDrawnAs(face, mesh, [], material, skin, 1);
				face.Unset<SkinnedMesh>();
				face.Set(Root());
				IsDrawnAs(face, mesh, [], material, steps: 1);
				break;
			case Case.NoTargets: mesh.MorphTargets = null; skin = Skin(Root(), 45); IsDrawnAs(Spawn(mesh, material, [1, 1, 1], skin), mesh, [], material, skin, 1); break;
			case Case.NoTargetsButJoints:
				mesh.MorphTargets = [];
				Spawn(mesh, material, [1, 1, 1]);
				report = "it has a MeshMorphWeights, but no Mesh.MorphTargets";
				break;
			case Case.NoSkin: IsDrawnAs(Spawn(mesh, material, [0.5f, 0, 1], at: Root()), mesh, [0.5f, 0, 1], material, steps: 1); break;
			case Case.NoSkinWithoutTargets:
				Spawn(Mesh.Cuboid(), material, [1]);
				report = "it has a MeshMorphWeights, but no Mesh.MorphTargets";
				break;
			case Case.SkinOnAMeshWithoutJoints:
				Spawn(Face(hasJoints: false), material, [1], skin);
				report = "it has a SkinnedMesh, but no Mesh.Joints";
				break;
			case Case.SkinWithTooFewJoints:
				Spawn(mesh, material, [1], new() { InverseBindposes = skin.InverseBindposes[..1], Joints = skin.Joints[..1] });
				report = "needs the joint 1, counted from 0, but its SkinnedMesh has 1 Joints";
				break;
		}
		if (report is null)
			return;
		// It is alone, and not drawn.
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.All(_h.Render.ReadImage(_h.Target).Chunk(4), pixel => Assert.Equal((0, 0, 0), (pixel[0], pixel[1], pixel[2])));
		}
		Assert.Contains(report, Assert.Single(_h.Errors).Error.Message);
	}

	[GpuTheory]
	[BothWays]
	public void WeightsOfAnother(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var (mesh, material) = (Face(hasJoints: false), Standard.Add(Unlit(Color.Red)));
		var face = Spawn(mesh, material, [0, 0, 1], at: Root());
		void Shows(params float[] weights) => IsDrawnAs(face, mesh, weights, material, steps: 1);
		var head = World.Entity().Set(new MorphWeights(1));
		face.Set(new MeshMorphWeights { Reference = head.ID });
		// Not its own.
		Shows(1);
		head.Get<MorphWeights>()[0] = -0.5f;
		Shows(-0.5f);
		head.Unset<MorphWeights>();
		Shows();
		head.Set(new MorphWeights(0, 1));
		Shows(0, 1);
		head.Delete();
		Shows();
		// It has the id again, but for the generation.
		var next = World.Entity().Set(new MorphWeights(0, 0, 1));
		Assert.Equal((uint)head.ID, (uint)next.ID);
		Shows();
		face.Set(new MeshMorphWeights { Reference = next.ID });
		Shows(0, 0, 1);
	}

	[GpuTheory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	[InlineData(float.NegativeInfinity)]
	public void WeightThatIsNoNumber(float weight)
	{
		World.Entity(_camera).Set(new MotionBlur());
		var probe = new PrepassProbe(_h);
		var (mesh, material) = (Face(hasJoints: false), Standard.Add(new()));
		Ambient.Brightness = 500;
		var face = Spawn(mesh, material, [0.5f, 0, 0], at: Root());
		var expected = Picture();
		face.Get<MorphWeights>()[1] = weight;
		for (var i = 0; i < 2; i++)
		{
			Assert.Equal(expected, Picture());
			for (var pixel = 0; pixel < 64 * 64; pixel++)
				Assert.Equal(Vector2.Zero, probe.Motion(pixel % 64, pixel / 64));
		}
	}

	private static Mesh With(Mesh mesh, int targets)
	{
		var all = mesh.MorphTargets!;
		mesh.MorphTargets = [.. Enumerable.Range(0, targets).Select(i => all[i % all.Length])];
		return mesh;
	}

	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void ChangesWhileShown(bool hasPrepass, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		if (hasPrepass)
			World.Entity(_camera).Set(new MotionBlur { ShutterAngle = 0.001f });
		var (material, skin) = (Standard.Add(Unlit(Color.Red)), Skin(Root(), 45));
		// Another whose targets lie where those of the face were.
		var beside = Face(hasJoints: false);
		var stranger = Spawn(beside, material, [-1, 2], at: Root(9));
		var weights = Enumerable.Range(0, 300).Select(i => i is 0 or 299 ? 0.5f : 0).ToArray();
		var face = Spawn(Face(), material, weights, skin);
		var handle = face.Get<Mesh3d>().Mesh;
		var isFirst = true;
		foreach (var targets in new[] { 3, 0, 300, 3, 300, 2 })
		{
			var mesh = With(Face(), targets);
			if (!isFirst)
				Meshes.GetMut(handle) = mesh;
			isFirst = false;
			Meshes.GetMut(stranger.Get<Mesh3d>().Mesh) = With(Face(hasJoints: false), targets % 7 + 1);
			IsDrawnAs(face, mesh, weights, material, skin, 1);
		}
		var other = With(Face(), 1);
		face.Get<Mesh3d>().Mesh = Meshes.Add(other);
		IsDrawnAs(face, other, weights, material, skin, 1);
		Meshes.Remove(face.Get<Mesh3d>().Mesh);
		Frame();
		Assert.Equal(Black, Pixel(32, 40));
		face.Get<Mesh3d>().Mesh = Meshes.Add(With(Face(), 2));
		IsDrawnAs(face, With(Face(), 2), weights, material, skin, 1);
	}

	// Each of 6,000 differences, of which the first buffer has room for 43,690: it is made anew three times.
	[GpuTheory]
	[BothWays]
	public void BufferGrowsWhileShown(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var (mesh, material) = (Face(hasJoints: false), Standard.Add(Unlit(Color.Red)));
		var plain = Spawn(Meshes.Add(MorphMath.Moved(mesh, [0.5f, 1, -0.5f])), material, Root(-0.5f));
		var first = Picture();
		var next = Spawn(Meshes.Add(MorphMath.Moved(mesh, [1])), material, Root(0.8f));
		var both = Picture();
		World.Delete(plain);
		World.Delete(next);
		Assert.InRange(Differing(first, both), 50, 64 * 64);
		Spawn(mesh, material, [0.5f, 1, -0.5f], at: Root(-0.5f));
		IsSame(first, Picture(), 1);
		var gpu = _h.Render.App.GetResource<GpuMeshes>();
		HashSet<int> versions = [];
		for (var i = 0; i < 40; i++)
		{
			var face = Spawn(With(Face(hasJoints: false), 300), material, [1], at: Root(0.8f));
			IsSame(both, Picture(), 1, $"{i}");
			versions.Add(gpu.Differences.Version);
			face.Set(Root(20 + i));
			IsSame(first, Picture(), 1, $"{i}");
		}
		Assert.Equal(4, versions.Count);
	}

	// What each case says when the mesh of a face has no room for its targets: it rests, and the one beside it does not.
	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void WithoutRoomItRests(bool isFirst, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var (mesh, material) = (Face(hasJoints: false), Standard.Add(Unlit(Color.Red)));
		if (!isFirst)
			Spawn(mesh, material, [1], at: Root(-0.8f));
		Frame();
		var device = _h.Render.Device;
		try
		{
			device.Refuses = label => label == "morph differences";
			// More than there is room for already.
			var large = With(Face(hasJoints: false), 3000);
			Spawn(large, material, [1], at: Root(0.8f));
			_h.Frame();
			var got = _h.Render.ReadImage(_h.Target);
			Assert.Contains("There is no room on the GPU for its morph targets", Assert.Single(_h.Errors).Error.Message);
			_h.Errors.Clear();
			foreach (var (entity, _) in World.Query<Data<MeshMorphWeights>>())
				World.Entity(entity.Ref).Set(Visibility.Hidden);
			if (!isFirst)
				Spawn(Meshes.Add(MorphMath.Moved(mesh, [1])), material, Root(-0.8f));
			Spawn(Meshes.Add(MorphMath.Moved(mesh, [])), material, Root(0.8f));
			IsSame(Picture(), got, 1);
		}
		finally
		{
			device.Refuses = null;
		}
	}

	/// <summary>The built-in place, and the number that the GPU counts.</summary>
	private struct Counted : IMaterial<Counted>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput, @builtin(vertex_index) index: u32) -> VertexOutput {
				var out = mesh3d_vertex(in);
				out.uv = vec2f(1, 1) * min(f32(index) + 1, 1);
				return out;
			}
			""";
	}

	[GpuTheory]
	[BothWays]
	public void UserAsksForVertexIndex(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		World.Entity(_camera).Set(new MotionBlur { ShutterAngle = 0.001f });
		var material = Use(Lifted.Fragment, Counted.Vertex, new Counted { Color = Vector4.One });
		var (mesh, skin) = (Face(), Skin(Root(), 45));
		// So that the GPU counts from elsewhere.
		Spawn(Meshes.Add(Bar()), material, Root(9));
		var face = Spawn(mesh, material, [0.5f, 0.5f, 0.5f], skin);
		IsDrawnAs(face, mesh, [0.5f, 0.5f, 0.5f], material, skin, 1);
		face.Delete();
		var plain = Bent(skin, material);
		IsDrawnAs(plain, Bar(), [], material, skin, 1);
	}

	public static IEnumerable<object[]> Orders => from order in new[] { "MWS", "MSW", "WMS", "WSM", "SMW", "SWM" } from hasPrepass in new[] { false, true } select (object[])[order, hasPrepass];

	[GpuTheory]
	[MemberData(nameof(Orders))]
	public void OrderOfInsertion(string order, bool hasPrepass)
	{
		if (hasPrepass)
			World.Entity(_camera).Set(new MotionBlur { ShutterAngle = 0.001f });
		var (mesh, material, skin) = (Face(), Standard.Add(Unlit(Color.Red)), Skin(Root(-0.5f), 45));
		float[] weights = [1, 0, 0.5f];
		// Another whose list lies where that of the first was.
		Spawn(mesh, material, [0, 1, 1], at: Root(9));
		var face = World.Entity(Spawn(Meshes.Add(mesh), material, Root(0.5f)));
		var there = "";
		// All in, then all out, in the same order.
		foreach (var one in order + order)
		{
			var isIn = !there.Contains(one);
			there = isIn ? there + one : there.Replace($"{one}", "");
			switch (one)
			{
				case 'M': Put(new MeshMorphWeights()); break;
				case 'W': Put(new MorphWeights(weights)); break;
				case 'S': Put(skin); break;
			}
			void Put<T>(T component) where T : struct
			{
				if (isIn)
					face.Set(component);
				else
					face.Unset<T>();
			}
			IsDrawnAs(face, mesh, there.Contains('M') && there.Contains('W') ? weights : [], material, there.Contains('S') ? skin : null, 1);
		}
	}

	/// <summary>What the shader finds in the buffer of lists.</summary>
	private static (uint First, uint Vertices, uint On, uint Before, (uint Target, float Weight)[] Targets) List(SkinScene scene, uint list)
	{
		var all = MemoryMarshal.Cast<byte, uint>(Assert.Single(scene.Device.Data, buffer => buffer.Label == "morph lists").Data)[(int)(list * 2)..];
		var targets = new (uint, float)[all[2]];
		for (var i = 0; i < targets.Length; i++)
			targets[i] = (all[4 + i * 2], BitConverter.UInt32BitsToSingle(all[5 + i * 2]));
		return (all[0], all[1], all[2], all[3], targets);
	}

	private static EntityView Spawn(SkinScene scene, Mesh mesh, params float[] weights) => scene.World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = scene.H.App.GetResource<Assets<Mesh>>().Add(mesh) })
		.Set(new MeshMaterial3d<StandardMaterial> { Material = scene.Material }).Set(new MorphWeights(weights)).Set(new MeshMorphWeights());

	[Theory]
	[InlineData("new")]
	[InlineData("shown again")]
	[InlineData("switched on")]
	[InlineData("dropped")]
	[InlineData("another number of targets")]
	public void NoMotionWhereNothingIsKnown(string what)
	{
		using var scene = new SkinScene(hasPrepass: what != "switched on");
		var value = 0f;
		var face = what == "new" ? default : Spawn(scene, Face(), 0, 0);
		// It is there all the time, and does not lie first.
		var still = Spawn(scene, Face(), 0, 2);
		void Frame()
		{
			value += 0.25f;
			if (face.ID != 0)
				face.Get<MorphWeights>()[0] = value;
			scene.Frame();
			Assert.Empty(scene.H.Errors);
		}
		Frame();
		Frame();
		switch (what)
		{
			case "new": face = Spawn(scene, Face(), 0, 0); break;
			case "shown again":
				face.Set(Visibility.Hidden);
				Frame();
				face.Set(Visibility.Inherited);
				break;
			case "switched on": scene.Camera.Set(new MotionBlur()); break;
			case "dropped":
				scene.Drops = true;
				Frame();
				scene.Drops = false;
				break;
			default: scene.H.App.GetResource<Assets<Mesh>>().GetMut(face.Get<Mesh3d>().Mesh) = With(Face(), 5); break;
		}
		Frame();
		var place = face.Get<SkinPlace>().List;
		var gpu = scene.H.Render.App.GetResource<GpuMeshes>()[face.Get<Mesh3d>().Mesh.Index];
		(uint, float)[] shown = [(0, value)];
		var list = List(scene, place);
		Assert.Equal((gpu.FirstDifference, gpu.VertexCount, place), ((int)list.First, (int)list.Vertices, list.Before));
		Assert.Equal(shown, list.Targets);
		var other = List(scene, still.Get<SkinPlace>().List);
		Assert.Equal(what is not ("switched on" or "dropped"), other.Before != still.Get<SkinPlace>().List);
		Assert.Equal([(1, 2)], other.Targets);

		Frame();
		list = List(scene, face.Get<SkinPlace>().List);
		var before = List(scene, list.Before);
		Assert.NotEqual(face.Get<SkinPlace>().List, list.Before);
		Assert.Equal([(0, value)], list.Targets);
		Assert.Equal(shown, before.Targets);
		Assert.Equal((list.First, list.Vertices), (before.First, before.Vertices));
	}

	// What was on in the last frame is read from where the differences are now.
	[Fact]
	public void ListOfTheLastFrameIsOfTheMeshOfThisOne()
	{
		using var scene = new SkinScene(hasPrepass: true);
		var face = Spawn(scene, Face(), 0.5f);
		scene.Frame();
		scene.Frame();
		var mesh = face.Get<Mesh3d>().Mesh;
		var gpu = scene.H.Render.App.GetResource<GpuMeshes>();
		var was = gpu[mesh.Index].VertexCount;
		scene.H.App.GetResource<Assets<Mesh>>().GetMut(mesh) = SkinScene.Face(Mesh.Sphere());
		scene.Frame();
		Assert.NotEqual(was, gpu[mesh.Index].VertexCount);
		var list = List(scene, face.Get<SkinPlace>().List);
		var before = List(scene, list.Before);
		Assert.NotEqual(face.Get<SkinPlace>().List, list.Before);
		Assert.Equal((gpu[mesh.Index].FirstDifference, gpu[mesh.Index].VertexCount), ((int)before.First, (int)before.Vertices));
		Assert.Equal([(0, 0.5f)], before.Targets);
		Assert.Empty(scene.H.Errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ListsStayWhereTheyAre(bool hasPrepass)
	{
		using var scene = new SkinScene(hasPrepass);
		scene.H.CullsOnGpu(true);
		var mesh = scene.H.App.GetResource<Assets<Mesh>>().Add(With(Face(), 52));
		var faces = Enumerable.Range(0, 1000).Select(i => Spawn(scene, Face(), new float[52]).Set(new Mesh3d { Mesh = mesh })).ToArray();
		for (var i = 0; i < 3; i++)
			scene.Frame();
		Assert.Contains(scene.Device.Writes, write => write.Label == "culling worlds before");
		var list = scene.H.Render.App.GetResource<BentMeshes<StandardMaterial>>().List;
		var remakes = list.Remakes;
		for (var i = 0; i < 5; i++)
		{
			faces[500].Get<MorphWeights>()[i * 10] = 1;
			// One that is hidden keeps its place. With a prepass its own row says that its matrix has no last frame.
			if (!hasPrepass)
				faces[i].Set(Visibility.Hidden);
			scene.Device.Writes.Clear();
			scene.Frame();
			Assert.DoesNotContain(scene.Device.Writes, write => write.Label is "culling worlds" or "culling worlds before");
			Assert.Single(scene.Device.Writes, write => write.Label == "morph lists");
			Assert.Equal(i + 1, List(scene, faces[500].Get<SkinPlace>().List).Targets.Length);
		}
		Assert.Equal(remakes, list.Remakes);
		Assert.Empty(scene.H.Errors);
	}

	// Without a face there is one list, of nothing, and without anything bent none.
	[Fact]
	public void CharactersWithoutAFace()
	{
		using var scene = new SkinScene(hasPrepass: true);
		scene.Frame();
		Assert.DoesNotContain(scene.Device.Buffers, buffer => buffer.Label.Contains("morph"));
		var bar = scene.Spawn(scene.Skin());
		for (var i = 0; i < 2; i++)
			scene.Frame();
		Assert.Equal(["morph lists", "no morph differences"], scene.Device.Buffers.Where(buffer => buffer.Label.Contains("morph")).Select(buffer => buffer.Label).Order());
		// Of this frame and of the last.
		Assert.Equal(2 * 16, scene.Device.Data.Single(data => data.Label == "morph lists").Data.Length);
		Assert.Equal(0u, bar.Get<SkinPlace>().List);
		var list = List(scene, 0);
		Assert.Equal((0u, 0u), (list.On, list.Before));
		Assert.Empty(scene.H.Errors);
	}

	// What the GPU refuses is reported, what is not bent is drawn all the same, and the face when the GPU takes it.
	[Theory]
	[BothWays("morph lists")]
	[BothWays("no morph differences")]
	public void Refused(string label, bool isOnGpu)
	{
		using var scene = new SkinScene();
		scene.H.CullsOnGpu(isOnGpu);
		scene.World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = scene.H.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }).Set(new MeshMaterial3d<StandardMaterial> { Material = scene.Material });
		scene.Spawn(scene.Skin());
		scene.Device.Refuses = asked => asked == label;
		(int, int) Draws()
		{
			var draws = scene.Device.Drawn.Where(draw => scene.Device.Passes[draw.Pass] == "camera pass").ToArray();
			return (draws.Count(draw => !draw.Buffers.ContainsKey(4)), draws.Count(draw => draw.Buffers.ContainsKey(4)));
		}
		for (var i = 0; i < 3; i++)
		{
			scene.Frame();
			Assert.Equal((1, 0), Draws());
		}
		Assert.Equal(label, Assert.Single(scene.H.Errors).Source);
		scene.Device.Refuses = null;
		Spawn(scene, Face(), 1);
		scene.Frame();
		Assert.Equal(1, Draws().Item1);
		Assert.InRange(Draws().Item2, 1, 2);
		Assert.Single(scene.H.Errors);
	}

	[Fact]
	public void SystemsAreOrdered()
	{
		using var scene = new SkinScene();
		Assert.DoesNotContain(scene.H.App.FindAmbiguities(), ambiguity => ambiguity.ToString()!.Contains("Morph"));
	}

	[Fact]
	public void ListsAreThoseOfOneThread()
	{
		static byte[][] Lists(int workers)
		{
			using var scene = new SkinScene(hasPrepass: true, workers);
			var faces = Enumerable.Range(0, 60).Select(i =>
			{
				var face = Spawn(scene, With(Face(), 1 + i % 9), [.. Enumerable.Range(0, i % 11).Select(target => (target + i) % 3 * 0.5f)]);
				if (i % 4 == 0)
					face.Set(scene.Skin());
				if (i % 5 == 0)
					face.Set(Visibility.Hidden);
				return face;
			}).ToArray();
			for (var i = 7; i < 60; i += 7)
				faces[i].Set(new MeshMorphWeights { Reference = faces[i - 3].ID });
			return [.. Enumerable.Range(0, 4).Select(frame =>
			{
				for (var i = frame; i < 60; i += 3)
				{
					foreach (ref var weight in faces[i].Get<MorphWeights>().Weights)
						weight = weight == 0 ? 0.25f * frame : 0;
				}
				scene.Frame();
				Assert.Empty(scene.H.Errors);
				return Assert.Single(scene.Device.Data, buffer => buffer.Label == "morph lists").Data.ToArray();
			})];
		}
		var (alone, together) = (Lists(0), Lists(4));
		Assert.Equal(alone, together);
		// They change from frame to frame.
		Assert.Equal(4, alone.Select(Convert.ToHexString).Distinct().Count());
	}
}
