using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>Skins and animations of models, without a GPU.</summary>
public sealed class GltfAnimationTests : IDisposable
{
	private static readonly Matrix4x4[] Bindposes = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)];
	private static readonly Quaternion Turned = About(MathF.PI / 2);

	private readonly GltfBuilder _gltf = new();
	private readonly BlankDevice _device = new() { KeepsData = true };
	private readonly RenderHarness _h;
	private Action<Commands>? _next;

	public GltfAnimationTests()
	{
		_h = new(camera: false, plugins: app =>
		{
			app.AddPlugin(new PbrPlugin());
			app.AddPlugin(new AnimationPlugin());
		}, device: _device);
		_h.App.AddSystem((Commands commands) =>
		{
			_next?.Invoke(commands);
			_next = null;
		}).InStage(Stage.Update).Build();
	}

	public void Dispose()
	{
		_h.Dispose();
		_gltf.Dispose();
	}

	private World World => _h.App.GetWorld();
	private Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();
	private Assets<StandardMaterial> Materials => _h.App.GetResource<Assets<StandardMaterial>>();
	private Assets<AnimationClip> Clips => _h.App.GetResource<Assets<AnimationClip>>();
	private Assets<AnimationGraph> Graphs => _h.App.GetResource<Assets<AnimationGraph>>();
	private (int, int, int, int, int) Counts => (_h.Images.Count, Meshes.Count, Materials.Count, Clips.Count, Graphs.Count);

	private Gltf Load() => Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Materials, Clips, Graphs);

	private static Quaternion About(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);

	private void Frame(float seconds)
	{
		_h.App.GetResource<Time>().Frame = seconds;
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(_device.Mistakes);
	}

	/// <summary>Runs a system once, in a frame that takes no time.</summary>
	private void Run(Action<Commands> system)
	{
		_next = system;
		Frame(0);
	}

	private ulong Spawn(Gltf gltf, int? scene = null)
	{
		var root = 0ul;
		Run(commands => root = gltf.Spawn(commands, scene).Id);
		return root;
	}

	private ulong[] ChildrenOf(ulong entity)
	{
		List<ulong> children = [];
		if (World.Has<Children>(entity))
			foreach (var child in World.Get<Children>(entity))
				children.Add(child);
		return [.. children];
	}

	private AnimationClip ClipOf(Gltf gltf, int animation) => Clips.TryGet(gltf.Animations[animation].Clip, out var clip) ? clip : throw new KeyNotFoundException();

	private Mesh MeshOf(GltfPrimitive primitive) => Meshes.TryGet(primitive.Mesh, out var mesh) ? mesh : throw new KeyNotFoundException();

	private static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

	private static void Close(Matrix4x4 expected, Matrix4x4 actual)
	{
		for (var row = 0; row < 4; row++)
			Assert.True(Vector4.Distance(expected.GetRow(row), actual.GetRow(row)) < 1e-5f, $"expected {expected}, got {actual}");
	}

	/// <summary>Adds an animation of one channel for each of <paramref name="moves"/>, from <paramref name="from"/> to <paramref name="to"/> in 1 second, along X.</summary>
	private void AddMoves(string name, params (int Node, float From, float To)[] moves)
	{
		var times = _gltf.Floats(0f, 1f);
		var samplers = moves.Select(m => $"{{\"input\":{times},\"output\":{_gltf.Floats<Vector3>(new(m.From, 0, 0), new(m.To, 0, 0))}}}").ToArray();
		var channels = moves.Select((m, i) => $$$"""{"sampler":{{{i}}},"target":{"node":{{{m.Node}}},"path":"translation"}}""");
		_gltf.Animations.Add($$"""{"name":"{{name}}","samplers":[{{string.Join(',', samplers)}}],"channels":[{{string.Join(',', channels)}}]}""");
	}

	/// <summary>The bar of <see cref="SkinScene"/> as attributes, with joints and weights of these types.</summary>
	private (string Attributes, string Indices) Bar(int joints = GltfBuilder.UByte, int weights = GltfBuilder.Float)
	{
		var bar = SkinScene.Bar();
		var count = bar.Positions.Length;
		var places = bar.Joints!.SelectMany(j => new[] { j.A, j.B, j.C, j.D }).ToArray();
		var parts = bar.JointWeights!.SelectMany(w => new[] { w.X, w.Y, w.Z, w.W }).ToArray();
		var jointsAt = joints == GltfBuilder.UByte ? _gltf.Accessor([.. places.Select(p => (byte)p)], joints, "VEC4", count) : _gltf.Accessor(places, joints, "VEC4", count);
		const string Normalized = ",\"normalized\":true";
		var weightsAt = weights switch
		{
			GltfBuilder.UByte => _gltf.Accessor([.. parts.Select(p => (byte)(p * 255))], weights, "VEC4", count, Normalized),
			GltfBuilder.UShort => _gltf.Accessor([.. parts.Select(p => (ushort)(p * 65535))], weights, "VEC4", count, Normalized),
			_ => _gltf.Accessor(parts, weights, "VEC4", count),
		};
		return ($"\"POSITION\":{_gltf.Floats(bar.Positions)},\"JOINTS_0\":{jointsAt},\"WEIGHTS_0\":{weightsAt}", $",\"indices\":{_gltf.Indices([.. bar.Indices!.Select(i => (ushort)i)])}");
	}

	private void AddBones()
	{
		_gltf.Nodes.Add("""{"name":"Hips","children":[1]}""");
		_gltf.Nodes.Add("""{"name":"Spine","translation":[0,1,0]}""");
		_gltf.Nodes.Add("""{"name":"Body","translation":[7,7,7],"mesh":0,"skin":0}""");
	}

	private void AddSkin(string more = "") => _gltf.Skins.Add($$"""{"name":"bones","joints":[0,1]{{more}}}""");

	private string Bound(params Matrix4x4[] matrices) => $",\"inverseBindMatrices\":{_gltf.Floats(matrices)}";

	/// <summary>"Wave" turns the second joint by a quarter in 2 seconds, "Slide" moves the first one by a spline in 1.</summary>
	private void AddClips()
	{
		_gltf.Animations.Add($$"""
			{"name":"Wave","samplers":[{"input":{{_gltf.Floats(0f, 2f)}},"output":{{_gltf.Floats(Quaternion.Identity, Turned)}}}],
			"channels":[{"sampler":0,"target":{"node":1,"path":"rotation"} }]}
			""");
		_gltf.Animations.Add($$"""
			{"name":"Slide","samplers":[{"input":{{_gltf.Floats(0f, 1f)}},"interpolation":"CUBICSPLINE","output":{{_gltf.Floats<Vector3>(default, default, new(3, 0, 0), new(0, 3, 0), new(1, 0, 0), default)}}}],
			"channels":[{"sampler":0,"target":{"node":0,"path":"translation"} }]}
			""");
	}

	// The spline of the format at t, from 0 with the tangent 3 X, to X with the tangent 3 Y.
	private static Vector3 Slid(float t) => (t * t * t - 2 * t * t + t) * new Vector3(3, 0, 0) + (3 * t * t - 2 * t * t * t) * Vector3.UnitX + (t * t * t - t * t) * new Vector3(0, 3, 0);

	/// <summary>A bar of two joints that has two animations.</summary>
	private void AddCharacter(int joints = GltfBuilder.UByte, int weights = GltfBuilder.Float)
	{
		var (attributes, indices) = Bar(joints, weights);
		_gltf.Mesh(attributes, indices);
		AddBones();
		AddSkin(Bound(Bindposes));
		AddClips();
	}

	/// <summary>What <see cref="Spawn"/> made of <see cref="AddBones"/>.</summary>
	private (ulong Hips, ulong Spine, ulong[] Shapes) PartsOf(ulong root)
	{
		var nodes = ChildrenOf(root);
		return (nodes[0], ChildrenOf(nodes[0])[0], ChildrenOf(nodes[1]));
	}

	/// <summary>Where the vertices of a shape are, by the matrices that the GPU was sent.</summary>
	private Vector3[] Shown(ulong shape)
	{
		var sent = MemoryMarshal.Cast<byte, MeshInstance>(_device.Data.Single(buffer => buffer.Label == "joint matrices").Data);
		Meshes.TryGet(World.Get<Mesh3d>(shape).Mesh, out var mesh);
		var place = World.Get<SkinPlace>(shape);
		Assert.True(place.Fits);
		var bent = new Vector3[mesh.Positions.Length];
		for (var i = 0; i < bent.Length; i++)
		{
			var by = MeshJoints.Of(mesh.Joints![i], mesh.JointWeights![i]);
			foreach (var (joint, weight) in new[] { (by.Joints.A, by.WeightA), (by.Joints.B, by.WeightB), (by.Joints.C, by.WeightC), (by.Joints.D, by.WeightD) })
				bent[i] += sent[(int)place.First + joint].Transform(mesh.Positions[i]) * (weight / 65535f);
		}
		return bent;
	}

	[Fact]
	public void ReadsClips()
	{
		AddCharacter();
		var gltf = Load();

		Assert.Empty(gltf.Warnings);
		Assert.Equal(["Wave", "Slide"], gltf.Animations.Select(a => a.Name));
		Assert.Equal((2f, 1f), (ClipOf(gltf, 0).Duration, ClipOf(gltf, 1).Duration));
		Assert.True(ClipOf(gltf, 0).TryGetCurves(AnimationTargetId.FromNames("Hips", "Spine"), out var spine));
		Assert.Equal((null, null), (spine.Translation, spine.Scale));
		var turned = About(MathF.PI / 8);
		Assert.True(Vector4.Distance(new(turned.X, turned.Y, turned.Z, turned.W), spine.Rotation!.Sample(.5f)) < 1e-6f);
		Assert.True(ClipOf(gltf, 1).TryGetCurves(AnimationTargetId.FromNames("Hips"), out var hips));
		Close(Slid(.25f), hips.Translation!.Sample(.25f).AsVector3());

		Assert.Equal((gltf.Animations[0].Node, gltf.Animations[1].Node), (gltf.Animation("Wave"), gltf.Animation(1)));
		Assert.True(Graphs.TryGet(gltf.AnimationGraph!.Value, out var graph));
		Assert.Equal(gltf.Animations.Select(a => a.Clip), gltf.Animations.Select(a => graph.Nodes[a.Node.Value].Clip!.Value));
		var missing = Assert.Throws<KeyNotFoundException>(() => gltf.Animation("Walk")).Message;
		Assert.All(["'Walk'", "'Wave'", "'Slide'"], name => Assert.Contains(name, missing));
		Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Animation(2));
		Assert.Throws<ArgumentOutOfRangeException>(() => gltf.Animation(-1));
	}

	[Fact]
	public void ScalesAreRead()
	{
		_gltf.Nodes.Add("{}");
		_gltf.Animations.Add($$"""
			{"samplers":[{"input":{{_gltf.Floats(0f, 1f)}},"interpolation":"STEP","output":{{_gltf.Floats<Vector3>(new(2), new(3))}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"scale"} }]}
			""");
		var gltf = Load();
		Assert.Null(gltf.Animations[0].Name);
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation(0));
		Frame(.75f);
		Assert.Equal(new(2), World.Get<Transform>(ChildrenOf(root)[0]).Scale);
	}

	[Theory]
	[InlineData(GltfBuilder.Byte)]
	[InlineData(GltfBuilder.Short)]
	public void RotationsAreReadFromWholeNumbers(int type)
	{
		_gltf.Nodes.Add("""{"name":"box"}""");
		// None, and a quarter about Z.
		const string Normalized = ",\"normalized\":true";
		var values = type == GltfBuilder.Byte ? _gltf.Accessor<sbyte>([0, 0, 0, 127, 0, 0, -90, -90], type, "VEC4", 2, Normalized)
			: _gltf.Accessor<short>([0, 0, 0, 32767, 0, 0, -23170, -23170], type, "VEC4", 2, Normalized);
		_gltf.Animations.Add($$"""{"samplers":[{"input":{{_gltf.Floats(0f, 1f)}},"output":{{values}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"rotation"} }]}""");
		Assert.True(ClipOf(Load(), 0).TryGetCurves(AnimationTargetId.FromNames("box"), out var curves));
		foreach (var time in new[] { 0, .5f, 1 })
			Close(Matrix4x4.CreateRotationZ(time * MathF.PI / 2), Matrix4x4.CreateFromQuaternion(curves.Rotation!.Sample(time).AsQuaternion()));
	}

	[Fact]
	public void SparseValuesAreRead()
	{
		_gltf.Nodes.Add("""{"name":"box"}""");
		var (at, values) = (_gltf.View([1]), _gltf.View(MemoryMarshal.AsBytes<Vector3>([new(1, 2, 3)])));
		var output = _gltf.AccessorOf($$$""" "componentType":5126,"type":"VEC3","count":3,"sparse":{"count":1,"indices":{"bufferView":{{{at}}},"componentType":5121},"values":{"bufferView":{{{values}}}}}""");
		_gltf.Animations.Add($$"""{"samplers":[{"input":{{_gltf.Floats(0f, 1f, 2f)}},"output":{{output}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"translation"} }]}""");
		Assert.True(ClipOf(Load(), 0).TryGetCurves(AnimationTargetId.FromNames("box"), out var curves));
		Assert.Equal([default, new(.5f, 1, 1.5f), new(1, 2, 3), default], new[] { 0, .5f, 1, 2 }.Select(t => curves.Translation!.Sample(t).AsVector3()));
	}

	// The format forbids it, but files have it.
	[Fact]
	public void NodeWithAMatrixMoves()
	{
		_gltf.Nodes.Add("""{"matrix":[2,0,0,0,0,2,0,0,0,0,2,0,0,3,0,1]}""");
		_gltf.Animations.Add($$"""{"samplers":[{"input":{{_gltf.Floats(0f, 1f)}},"output":{{_gltf.Floats(Quaternion.Identity, Turned)}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"rotation"} }]}""");
		var gltf = Load();
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation(0));
		Frame(.5f);
		// What no channel moves is that of the matrix.
		Close(Matrix4x4.CreateScale(2) * Matrix4x4.CreateRotationZ(MathF.PI / 4) * Matrix4x4.CreateTranslation(0, 3, 0), World.Get<GlobalTransform>(ChildrenOf(root)[0]).Value);
	}

	[Fact]
	public void SpawnedModelMoves()
	{
		AddCharacter();
		var gltf = Load();
		var root = Spawn(gltf);
		var (hips, spine, _) = PartsOf(root);
		Close(Matrix4x4.CreateTranslation(0, 1, 0), World.Get<GlobalTransform>(spine).Value);

		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Wave"));
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Slide"));
		Frame(.5f);
		var wanted = Matrix4x4.CreateRotationZ(MathF.PI / 8) * Matrix4x4.CreateTranslation(new Vector3(0, 1, 0) + Slid(.5f));
		Close(wanted, World.Get<GlobalTransform>(spine).Value);
		Close(Slid(.5f), World.Get<GlobalTransform>(hips).Translation);
		// The node of the mesh is not moved, and does not get what it does not need.
		Assert.False(World.Has<AnimatedBy>(ChildrenOf(root)[1]) || World.Has<AnimationTargetId>(ChildrenOf(root)[1]));
	}

	[Fact]
	public void TwoOfOneModel()
	{
		AddCharacter();
		var gltf = Load();
		var (first, second) = (Spawn(gltf), Spawn(gltf));
		World.Get<AnimationPlayer>(first).Play(gltf.Animation("Slide"));
		Frame(.5f);
		Close(Slid(.5f), World.Get<Transform>(PartsOf(first).Hips).Translation);
		Close(default, World.Get<Transform>(PartsOf(second).Hips).Translation);
		World.Get<AnimationPlayer>(second).Play(gltf.Animation("Slide"));
		Frame(.25f);
		Close(Slid(.75f), World.Get<Transform>(PartsOf(first).Hips).Translation);
		Close(Slid(.25f), World.Get<Transform>(PartsOf(second).Hips).Translation);

		SkinnedMesh[] skins = [.. new[] { first, second }.Select(root => World.Get<SkinnedMesh>(PartsOf(root).Shapes[0]))];
		Assert.Same(skins[0].InverseBindposes, skins[1].InverseBindposes);
		Assert.Equal([PartsOf(first).Hips, PartsOf(first).Spine], skins[0].Joints);
		Assert.Equal([PartsOf(second).Hips, PartsOf(second).Spine], skins[1].Joints);
	}

	[Fact]
	public void InsertAfterSpawnReplacesThePlayer()
	{
		AddCharacter();
		var gltf = Load();
		var root = 0ul;
		Run(commands =>
		{
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, gltf.Animation("Wave"), TimeSpan.Zero).Repeat();
			root = gltf.Spawn(commands).Insert(player).Insert(transitions).Id;
		});
		Frame(1);
		var (hips, spine, _) = PartsOf(root);
		Close(Matrix4x4.CreateRotationZ(MathF.PI / 4), Matrix4x4.CreateFromQuaternion(World.Get<Transform>(spine).Rotation));

		World.Get<AnimationTransitions>(root).Play(ref World.Get<AnimationPlayer>(root), gltf.Animation("Slide"), TimeSpan.FromSeconds(.25)).Repeat();
		Frame(.125f);
		var player = World.Get<AnimationPlayer>(root);
		Assert.Equal((.5f, .5f), (player.Animation(gltf.Animation("Wave"))!.Weight, player.Animation(gltf.Animation("Slide"))!.Weight));
		// Each property has one clip alone, which gets it whole.
		Close(Slid(.125f), World.Get<Transform>(hips).Translation);
		Frame(.125f);
		Assert.Equal((false, true), (player.IsPlaying(gltf.Animation("Wave")), player.IsPlaying(gltf.Animation("Slide"))));
		Close(Slid(.25f), World.Get<Transform>(hips).Translation);
	}

	[Theory]
	[InlineData(GltfBuilder.UByte, GltfBuilder.Float)]
	[InlineData(GltfBuilder.UShort, GltfBuilder.UByte)]
	[InlineData(GltfBuilder.UByte, GltfBuilder.UShort)]
	public void SkinIsRead(int joints, int weights)
	{
		AddCharacter(joints, weights);
		var gltf = Load();
		var bones = Assert.Single(gltf.Skins);
		Assert.Equal("bones", bones.Name);
		Assert.Equal([0, 1], bones.Joints);
		Assert.Equal(Bindposes, bones.InverseBindposes);
		Assert.Equal([null, null, 0], gltf.Nodes.Select(n => n.Skin));

		var root = Spawn(gltf);
		var (hips, spine, shapes) = PartsOf(root);
		var skin = World.Get<SkinnedMesh>(Assert.Single(shapes));
		Assert.Same(bones.InverseBindposes, skin.InverseBindposes);
		Assert.Equal([hips, spine], skin.Joints);

		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Wave"));
		World.Get<Transform>(root).Translation = new(0, 0, 5);
		Frame(1);
		// By hand, and with the bar as it is made, not as it was read. The normals are flat, so each corner has a vertex of its own.
		var bar = SkinScene.Bar();
		var toWorld = Matrix4x4.CreateTranslation(0, 0, 5);
		var wanted = SkinMath.Bend(bar, new() { InverseBindposes = Bindposes }, [toWorld, Matrix4x4.CreateRotationZ(MathF.PI / 4) * Matrix4x4.CreateTranslation(0, 1, 0) * toWorld]);
		var shown = Shown(shapes[0]);
		Assert.Equal(bar.Indices!.Length, shown.Length);
		for (var i = 0; i < shown.Length; i++)
			// Bytes hold a half as 127 of 254.
			Assert.True(Vector3.Distance(wanted[bar.Indices[i]], shown[i]) < 1e-4f, $"{i}: expected {wanted[bar.Indices[i]]}, got {shown[i]}");
	}

	// The same bar, on the GPU: as a plain mesh that has the shape of the formula.
	[GpuTheory]
	[BothWays]
	public void SkinIsPictured(bool isOnGpu)
	{
		AddCharacter();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new AnimationPlugin()));
		h.CullsOnGpu(isOnGpu);
		var (world, meshes, materials) = (h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		world.Entity().Set(Transform.FromXYZ(1.5f, 2, 5).LookingAt(new(0, 1, 0), Vector3.UnitY)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		world.Entity().Set(Transform.FromXYZ(1, 2, 3).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { Illuminance = 3000 });
		var gltf = Gltf.FromFile(_gltf.WriteGlb(), h.Images, meshes, materials, h.App.GetResource<Assets<AnimationClip>>(), h.App.GetResource<Assets<AnimationGraph>>());
		var root = 0ul;
		h.App.AddSystem((Commands commands) =>
		{
			AnimationPlayer player = new();
			player.Play(gltf.Animation("Wave"));
			root = gltf.Spawn(commands).Insert(player).Id;
		}).InStage(Stage.Startup).Build();
		byte[] Picture(float seconds)
		{
			h.App.GetResource<Time>().Frame = seconds;
			h.Frame();
			Assert.Empty(h.Errors);
			return h.Render.ReadImage(h.Target);
		}
		var straight = Picture(0);
		// Half of the quarter turn, about where the second joint is.
		var bent = Picture(1);
		world.Delete(root);
		var nothing = Picture(0);

		// The file has no normals, so each triangle is flat.
		Matrix4x4[] joints = [Matrix4x4.Identity, Matrix4x4.CreateRotationZ(MathF.PI / 4) * Matrix4x4.CreateTranslation(0, 1, 0)];
		var bar = SkinScene.Bar();
		bar = new()
		{
			Positions = [.. bar.Indices!.Select(i => bar.Positions[i])],
			Joints = [.. bar.Indices!.Select(i => bar.Joints![i])],
			JointWeights = [.. bar.Indices!.Select(i => bar.JointWeights![i])],
		};
		bar.ComputeNormals();
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = meshes.Add(SkinMath.Shape(bar, new() { InverseBindposes = Bindposes }, joints)) }).Set(new MeshMaterial3d<StandardMaterial> { Material = gltf.Materials[0].Material });
		var expected = Picture(0);
		int Differing(byte[] a, byte[] b, int steps) => Enumerable.Range(0, a.Length / 4).Count(i => Enumerable.Range(i * 4, 4).Any(at => Math.Abs(a[at] - b[at]) > steps));
		Assert.InRange(Differing(expected, nothing, 0), 150, 64 * 64);
		Assert.InRange(Differing(expected, straight, 2), 100, 64 * 64);
		Assert.Equal(0, Differing(expected, bent, 2));
	}

	[Fact]
	public void SkinWithoutMatricesHasNone()
	{
		var (attributes, indices) = Bar();
		_gltf.Mesh(attributes, indices);
		AddBones();
		AddSkin();
		var gltf = Load();
		Assert.Equal([Matrix4x4.Identity, Matrix4x4.Identity], gltf.Skins[0].InverseBindposes);
		Frame(0);
		var shape = PartsOf(Spawn(gltf)).Shapes[0];
		Assert.Contains(Shown(shape), p => p.Y == 3); // 2 of the bar, and 1 of the joint
	}

	[Fact]
	public void MatricesThatNoJointHasAreLeftOut()
	{
		var (attributes, indices) = Bar();
		_gltf.Mesh(attributes, indices);
		AddBones();
		AddSkin(Bound([.. Bindposes, Matrix4x4.CreateScale(9)]));
		var gltf = Load();
		Assert.Equal(Bindposes, gltf.Skins[0].InverseBindposes);
		Assert.True(World.Get<SkinPlace>(PartsOf(Spawn(gltf)).Shapes[0]).Fits);
	}

	[Fact]
	public void PrimitivesShareTheSkinAndOneWithoutJointsHasNone()
	{
		var (attributes, indices) = Bar();
		var plain = _gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));
		_gltf.Materials.Add("{}");
		_gltf.Meshes.Add($$"""{"primitives":[{"attributes":{ {{attributes}} }{{indices}}},{"attributes":{"POSITION":{{plain}} } },{"attributes":{ {{attributes}} }{{indices}},"material":0}]}""");
		AddBones();
		AddSkin(Bound(Bindposes));
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		var shapes = PartsOf(Spawn(gltf)).Shapes;
		Assert.Equal([true, false, true], shapes.Select(s => World.Has<SkinnedMesh>(s)));
		Assert.Same(World.Get<SkinnedMesh>(shapes[0]).Joints, World.Get<SkinnedMesh>(shapes[2]).Joints);
	}

	[Fact]
	public void NodesOfOneSkinShareItsJoints()
	{
		AddCharacter();
		_gltf.Nodes.Add("""{"mesh":0,"skin":0}""");
		var nodes = ChildrenOf(Spawn(Load()));
		SkinnedMesh[] skins = [.. nodes[1..].Select(node => World.Get<SkinnedMesh>(Assert.Single(ChildrenOf(node))))];
		Assert.Equal(2, skins.Length);
		Assert.Same(skins[0].Joints, skins[1].Joints);
		Assert.Same(skins[0].InverseBindposes, skins[1].InverseBindposes);
	}

	[Fact]
	public void PrimitivesThatDifferInTheirPositionsAloneTakeNoTimeForEachOther()
	{
		var file = new GltfFile();
		var mesh = new MeshData();
		for (var i = 0; i < 80_000; i++)
			mesh.Primitives.Add(new() { Positions = new Vector3[3] });
		file.Meshes.Add(mesh);
		var room = Gltf.Room;
		var time = Stopwatch.StartNew();
		_ = new GltfMeshes(file, "model.glb", ref room);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(5), $"{time.Elapsed}");
	}

	[Fact]
	public void PrimitivesAreOneMeshOnlyWithTheSameJoints()
	{
		var positions = _gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(5, 5, 5), new(6, 6, 6), new(7, 7, 7));
		var normals = _gltf.Floats([.. Enumerable.Repeat(Vector3.UnitZ, 6)]);
		int Joints(byte first) => _gltf.Accessor([.. Enumerable.Range(0, 6).SelectMany(i => new byte[] { (byte)(first + i), 0, 0, 0 })], GltfBuilder.UByte, "VEC4", 6);
		int Weights(float first) => _gltf.Floats([.. Enumerable.Range(0, 6).Select(i => new Vector4(first + i, 0, 0, 0))]);
		var (a, b, one, two) = (Joints(0), Joints(10), Weights(1), Weights(2));
		var indices = _gltf.Indices(2, 0, 1);
		foreach (var skin in new[] { "", $",\"JOINTS_0\":{a},\"WEIGHTS_0\":{one}", $",\"JOINTS_0\":{b},\"WEIGHTS_0\":{one}", $",\"JOINTS_0\":{a},\"WEIGHTS_0\":{two}", $",\"JOINTS_0\":{a},\"WEIGHTS_0\":{one}" })
			_gltf.Mesh($"\"POSITION\":{positions},\"NORMAL\":{normals}{skin}", $",\"indices\":{indices}");
		var gltf = Load();
		var made = gltf.Meshes.Select(m => m.Primitives[0]).ToArray();
		Assert.Equal(4, Meshes.Count);
		Assert.Equal(made[1], made[4]);
		Assert.Equal((null, null), (MeshOf(made[0]).Joints, MeshOf(made[0]).JointWeights));
		// The vertices that no triangle has are gone, with their joints and weights. What is left is in the order of the triangles.
		Assert.Equal([new(12, 0, 0, 0), new(10, 0, 0, 0), new(11, 0, 0, 0)], MeshOf(made[2]).Joints!);
		Assert.Equal([new(4, 0, 0, 0), new(2, 0, 0, 0), new(3, 0, 0, 0)], MeshOf(made[3]).JointWeights!);
	}

	[Fact]
	public void JointsTakeRoom()
	{
		var (attributes, _) = Bar();
		_gltf.Mesh(attributes, $",\"indices\":{_gltf.Indices(0, 1, 2)}");
		// Three corners and their indices, as MeshesTogetherHaveALimit has them, and 16 bytes for the joints of each.
		const int Needed = 3 * 4 + 3 * (64 + 16);
		Gltf Load(long room) => Gltf.From(GltfFile.Read(_gltf.WriteGlb()), "model.glb", _h.Images, Meshes, Materials, room);
		Assert.Contains("too much memory", Assert.Throws<InvalidDataException>(() => Load(Needed - 1)).Message);
		Assert.Single(Load(Needed).Meshes);
	}

	[Fact]
	public void NodesWithoutNamesAndTwins()
	{
		// The roots are sisters too. In the order of the children: "Arm", the second "Arm" at 4, and one that is called "Arm 4".
		_gltf.Nodes.AddRange(["""{"children":[2,4,3]}""", "{}", """{"name":"Arm"}""", """{"name":"Arm 4"}""", """{"name":"Arm"}""", """{"name":"node 0"}"""]);
		AddMoves("all", [.. Enumerable.Range(0, 6).Select(node => (node, 0f, node + 1f))]);
		var gltf = Load();
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation(0));
		Frame(.5f);

		var roots = ChildrenOf(root);
		var arms = ChildrenOf(roots[0]);
		ulong[] entities = [roots[0], roots[1], arms[0], arms[2], arms[1], roots[2]];
		Assert.Equal([.5f, 1, 1.5f, 2, 2.5f, 3], entities.Select(e => World.Get<Transform>(e).Translation.X));
		Assert.Equal(
			[
				AnimationTargetId.FromNames("node 0"), AnimationTargetId.FromNames("node 1"), AnimationTargetId.FromNames("node 0", "Arm"),
				AnimationTargetId.FromNames("node 0", "Arm 4 3"), AnimationTargetId.FromNames("node 0", "Arm 4"), AnimationTargetId.FromNames("node 0 5"),
			],
			entities.Select(e => World.Get<AnimationTargetId>(e)));
		// What it is called stays.
		Assert.Equal(["Arm", "Arm", "Arm 4"], arms.Select(arm => World.Get<GltfName>(arm).Value));
	}

	[Fact]
	public void NodeOfTwoScenesMovesInBoth()
	{
		_gltf.Nodes.AddRange(["""{"name":"only"}""", """{"name":"both"}""", """{"name":"still"}"""]);
		_gltf.Scenes.AddRange(["""{"nodes":[0,1]}""", """{"nodes":[1]}""", """{"nodes":[2]}"""]);
		AddMoves("go", (0, 0, 1), (1, 0, 2));
		var gltf = Load();
		var (first, second, third) = (Spawn(gltf, 0), Spawn(gltf, 1), Spawn(gltf, 2));
		foreach (var root in new[] { first, second, third })
		{
			// Also where nothing moves.
			Assert.Equal(gltf.AnimationGraph, World.Get<AnimationGraphHandle>(root).Graph);
			World.Get<AnimationPlayer>(root).Play(gltf.Animation("go"));
		}
		Frame(.5f);
		Assert.Equal([.5f, 1], ChildrenOf(first).Select(e => World.Get<Transform>(e).Translation.X));
		Assert.Equal([1f], ChildrenOf(second).Select(e => World.Get<Transform>(e).Translation.X));
	}

	[Fact]
	public void SkinOutsideOfTheScene()
	{
		var (attributes, indices) = Bar();
		_gltf.Mesh(attributes, indices);
		// The mesh is in both scenes, one of its joints in the first alone.
		_gltf.Nodes.AddRange(["""{"name":"Hips"}""", """{"name":"Spine"}""", """{"mesh":0,"skin":0}"""]);
		AddSkin(Bound(Bindposes));
		_gltf.Scenes.AddRange(["""{"nodes":[0,1,2]}""", """{"nodes":[0,2]}""", """{"nodes":[0,2]}""", """{"nodes":[0,1]}"""]);
		var gltf = Load();
		var warning = Assert.Single(gltf.Warnings);
		Assert.Contains("skins[0]", warning);
		Assert.Contains("scenes[1]", warning);
		ulong Shape(int scene) => ChildrenOf(ChildrenOf(Spawn(gltf, scene))[^1])[0];
		Assert.True(World.Has<SkinnedMesh>(Shape(0)));
		var unbent = Shape(1);
		Assert.True(World.Has<Mesh3d>(unbent));
		Assert.False(World.Has<SkinnedMesh>(unbent));
	}

	[Fact]
	public void WithoutPlugin()
	{
		AddCharacter();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var path = _gltf.WriteGlb();
		Gltf? gltf = null;
		var root = 0ul;
		h.App.AddSystem((Commands commands, GltfLoader loader) =>
		{
			if (gltf is null)
				root = (gltf = loader.Load(path)).Spawn(commands).Id;
			else
				loader.Unload(gltf);
		}).InStage(Stage.Update).Build();
		h.Frame();
		CheckWithoutAnimations(gltf!, "animations are left out: add AnimationPlugin");
		var world = h.App.GetWorld();
		Assert.False(world.Has<AnimationPlayer>(root) || world.Has<AnimationGraphHandle>(root));
		var skins = 0;
		foreach (var _ in world.Query<Data<SkinnedMesh>>())
			skins++;
		Assert.Equal(1, skins);
		h.Frame();
		Assert.Equal(0, h.App.GetResource<Assets<Mesh>>().Count);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void WithoutTheParameters()
	{
		AddCharacter();
		var path = _gltf.WriteGlb();
		const string Warning = "animations are left out: give FromFile the clips and the graphs";
		CheckWithoutAnimations(Gltf.FromFile(path, _h.Images, Meshes, Materials), Warning);
		CheckWithoutAnimations(Gltf.FromFile(path, _h.Images, Meshes, Materials, Clips), Warning);
		var gltf = Gltf.FromFile(path, _h.Images, Meshes, Materials, graphs: Graphs);
		CheckWithoutAnimations(gltf, Warning);
		Assert.Equal((0, 0), (Clips.Count, Graphs.Count));
		var root = Spawn(gltf);
		Assert.False(World.Has<AnimationPlayer>(root) || World.Has<AnimatedBy>(PartsOf(root).Hips));
	}

	private static void CheckWithoutAnimations(Gltf gltf, string warning)
	{
		Assert.Equal(warning, Assert.Single(gltf.Warnings));
		Assert.Empty(gltf.Animations);
		Assert.Null(gltf.AnimationGraph);
		Assert.Single(gltf.Skins);
		Assert.Contains("'Wave'", Assert.Throws<KeyNotFoundException>(() => gltf.Animation("Wave")).Message);
	}

	[Fact]
	public void LoaderLoadsAndUnloadsAnimations()
	{
		AddCharacter();
		var (path, before) = (_gltf.WriteGlb(), Counts);
		Gltf? gltf = null;
		_h.App.AddSystem((GltfLoader loader) =>
		{
			if (gltf is null)
				gltf = loader.Load(path);
			else
				loader.Unload(gltf);
		}).InStage(Stage.PreUpdate).Build();
		Frame(0);
		Assert.Empty(gltf!.Warnings);
		Assert.Equal((2, 1), (Clips.Count, Graphs.Count));
		Frame(0);
		Assert.Equal(before, Counts);
	}

	[Fact]
	public void FileWithoutThemHasNothingNew()
	{
		_gltf.Mesh($"\"POSITION\":{_gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))}");
		_gltf.Nodes.Add("""{"mesh":0}""");
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		Assert.Empty(gltf.Skins);
		Assert.Empty(gltf.Animations);
		Assert.Null(gltf.AnimationGraph);
		Assert.Equal((0, 0), (Clips.Count, Graphs.Count));
		var root = Spawn(gltf);
		var node = ChildrenOf(root)[0];
		Assert.False(World.Has<AnimationPlayer>(root) || World.Has<AnimationGraphHandle>(root) || World.Has<AnimatedBy>(node) || World.Has<SkinnedMesh>(ChildrenOf(node)[0]));
	}

	[Fact]
	public void Joints1()
	{
		var (attributes, indices) = Bar();
		_gltf.Mesh($"{attributes},{attributes.Replace("_0", "_1").Replace("POSITION", "IGNORED")}", indices);
		AddBones();
		AddSkin(Bound(Bindposes));
		var gltf = Load();
		Assert.Equal("JOINTS_1 is not read, only JOINTS_0", Assert.Single(gltf.Warnings));
		Assert.True(World.Get<SkinPlace>(PartsOf(Spawn(gltf)).Shapes[0]).Fits);
	}

	[Fact]
	public void MorphWeights()
	{
		AddBones();
		_gltf.Nodes[2] = "{}";
		var (times, weights) = (_gltf.Floats(0f, 1f), _gltf.Floats(0f, 1f, 0f, 1f));
		var channel = """{"sampler":0,"target":{"node":2,"path":"weights"}}""";
		_gltf.Animations.Add($$"""{"name":"Smile","samplers":[{"input":{{times}},"output":{{weights}}}],"channels":[{{channel}},{{channel}}]}""");
		AddClips();
		var gltf = Load();
		Assert.Equal("morph targets are not read", Assert.Single(gltf.Warnings));
		Assert.Equal(["Smile", "Wave", "Slide"], gltf.Animations.Select(a => a.Name));
		Assert.Equal(0, ClipOf(gltf, 0).Duration);
		var root = Spawn(gltf);
		World.Get<AnimationPlayer>(root).Play(gltf.Animation("Smile")).Repeat();
		Frame(.5f);
		Assert.False(World.Has<AnimatedBy>(ChildrenOf(root)[1]));
	}

	[Fact]
	public void ChannelWithoutANodeIsLeftOut()
	{
		_gltf.Nodes.Add("""{"name":"box"}""");
		AddMoves("go", (0, 0, 1));
		// What an extension points at has no node, and paths of its own.
		_gltf.Animations[0] = _gltf.Animations[0].Replace("\"channels\":[", """  "channels":[{"sampler":0,"target":{"path":"translation"}},{"sampler":0,"target":{"path":"pointer"}},""");
		var gltf = Load();
		Assert.Empty(gltf.Warnings);
		Assert.True(ClipOf(gltf, 0).TryGetCurves(AnimationTargetId.FromNames("box"), out var curves));
		Assert.Equal(1, curves.Translation!.End);
	}

	[Fact]
	public void OneCurveForEachSamplerAndProperty()
	{
		_gltf.Nodes.AddRange(["{}", "{}"]);
		var (times, values) = (_gltf.Floats(0f, 1f), _gltf.Floats(Vector3.One, Vector3.One));
		string Channel(int node, string path) => $$$"""{"sampler":0,"target":{"node":{{{node}}},"path":"{{{path}}}"}}""";
		_gltf.Animations.Add($$"""{"samplers":[{"input":{{times}},"output":{{values}}}],"channels":[{{Channel(0, "scale")}},{{Channel(1, "translation")}},{{Channel(1, "scale")}}]}""");
		var channels = GltfFile.Read(_gltf.WriteGlb()).Animations[0].Channels;
		Assert.Equal([0, 1, 1], channels.Select(c => c.Node));
		Assert.Same(channels[0].Curve, channels[2].Curve);
		Assert.Equal((AnimatedProperty.Scale, AnimatedProperty.Translation), (channels[0].Curve.Property, channels[1].Curve.Property));
	}

	[Fact]
	public void UnloadRemovesClipsAndGraph()
	{
		var before = Counts;
		AddCharacter();
		var gltf = Load();
		Assert.Equal((2, 1), (Clips.Count, Graphs.Count));
		gltf.Unload(_h.Images, Meshes, Materials, Clips, Graphs);
		Assert.Equal(before, Counts);
		// Its places are taken by others, which a second call leaves alone.
		var other = Load();
		gltf.Unload(_h.Images, Meshes, Materials, Clips, Graphs);
		Assert.Equal((2, 1), (Clips.Count, Graphs.Count));
		Assert.Equal(1, ClipOf(other, 1).Duration);
	}

	[Theory]
	[InlineData("\"node\":1", "\"node\":3", "animations[0].channels[0].target.node")]
	[InlineData("\"joints\":[0,1]", "\"joints\":[0]", "nodes[2]")]
	public void NothingIsAddedWhenItThrows(string good, string bad, string place)
	{
		var before = Counts;
		AddCharacter();
		foreach (var list in new[] { _gltf.Animations, _gltf.Skins })
			for (var i = 0; i < list.Count; i++)
				list[i] = list[i].Replace(good, bad);
		var error = Assert.Throws<InvalidDataException>(() => Load()).Message;
		Assert.StartsWith("model.glb: ", error);
		Assert.Contains(place, error);
		Assert.Equal(before, Counts);
	}

	// A call for each node would need several megabytes.
	[Fact]
	public void DeepChainIsAnimated()
	{
		const int Depth = 100_000;
		for (var i = 0; i < Depth; i++)
			_gltf.Nodes.Add(i == Depth - 1 ? """{"name":"end"}""" : $$"""{"name":"a","children":[{{i + 1}}]}""");
		AddMoves("go", (Depth - 1, 0, 1));
		var path = AnimationTargetId.FromNames([.. Enumerable.Repeat("a", Depth - 1), "end"]);
		Exception? error = null;
		var thread = new Thread(() => error = Record.Exception(() => Assert.True(ClipOf(Load(), 0).TryGetCurves(path, out _))), 512 * 1024);
		thread.Start();
		thread.Join();
		Assert.Null(error);
	}

	[Fact]
	public void ManyUsersOfOneSkinTakeNoTimeForEach()
	{
		// Each node has a mesh of many primitives, and the primitives have one set of many vertices.
		const int Users = 20_000, Vertices = 30_000;
		var positions = _gltf.Floats(new Vector3[Vertices]);
		var (joints, weights) = (_gltf.Accessor(new byte[Vertices * 4], GltfBuilder.UByte, "VEC4", Vertices), _gltf.Floats(new Vector4[Vertices]));
		var primitive = $$$"""{"attributes":{"POSITION":{{{positions}}},"JOINTS_0":{{{joints}}},"WEIGHTS_0":{{{weights}}}}}""";
		_gltf.Meshes.Add($$"""{"primitives":[{{string.Join(',', Enumerable.Repeat(primitive, Users))}}]}""");
		_gltf.Nodes.AddRange(["{}", "{}", .. Enumerable.Range(0, Users).Select(i => $$"""{"mesh":0,"skin":{{i}}}""")]);
		_gltf.Skins.AddRange(Enumerable.Repeat("""{"joints":[0,1]}""", Users));
		_gltf.Scenes.AddRange(Enumerable.Repeat("""{"nodes":[0,1]}""", Users));
		var path = _gltf.WriteGlb();
		var time = Stopwatch.StartNew();
		Assert.Equal(Users, Gltf.FromFile(path, _h.Images, Meshes, Materials, Clips, Graphs).Skins.Count);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
	}

	[Fact]
	public void ManyScenesOfManySkinsEndTheSearch()
	{
		// One tree with a mesh for each skin, whose joints are in two other trees; all of it is in each scene.
		const int Many = 60_000;
		var (attributes, indices) = Bar();
		_gltf.Mesh(attributes, indices);
		_gltf.Nodes.AddRange(["{}", "{}", $$"""{"children":[{{string.Join(',', Enumerable.Range(3, Many))}}]}"""]);
		_gltf.Nodes.AddRange(Enumerable.Range(0, Many).Select(i => $$"""{"mesh":0,"skin":{{i}}}"""));
		_gltf.Skins.AddRange(Enumerable.Repeat("""{"joints":[0,1]}""", Many));
		_gltf.Scenes.AddRange(Enumerable.Repeat("""{"nodes":[0,1,2]}""", Many));
		var path = _gltf.WriteGlb();
		var time = Stopwatch.StartNew();
		Assert.Empty(Gltf.FromFile(path, _h.Images, Meshes, Materials, Clips, Graphs).Warnings);
		Assert.True(time.Elapsed < TimeSpan.FromSeconds(10), $"{time.Elapsed}");
	}
}
