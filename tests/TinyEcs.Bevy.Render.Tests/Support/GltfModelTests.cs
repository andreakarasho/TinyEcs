using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>For tests that build a model of two joints and spawn it, without a GPU.</summary>
public abstract class GltfModelTests : IDisposable
{
	protected static readonly Matrix4x4[] Bindposes = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)];

	private protected readonly GltfBuilder _gltf = new();
	private protected readonly BlankDevice _device = new() { KeepsData = true };
	protected readonly RenderHarness _h;
	private Action<Commands>? _next;

	protected GltfModelTests()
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

	protected World World => _h.App.GetWorld();
	protected Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();
	protected Assets<StandardMaterial> Materials => _h.App.GetResource<Assets<StandardMaterial>>();
	protected Assets<AnimationClip> Clips => _h.App.GetResource<Assets<AnimationClip>>();
	protected Assets<AnimationGraph> Graphs => _h.App.GetResource<Assets<AnimationGraph>>();
	protected (int, int, int, int, int) Counts => (_h.Images.Count, Meshes.Count, Materials.Count, Clips.Count, Graphs.Count);

	protected Gltf Load() => Gltf.FromFile(_gltf.WriteGlb(), _h.Images, Meshes, Materials, Clips, Graphs);

	protected void Frame(float seconds)
	{
		_h.App.GetResource<Time>().Frame = seconds;
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(_device.Mistakes);
	}

	/// <summary>Runs a system once, in a frame that takes no time.</summary>
	protected void Run(Action<Commands> system)
	{
		_next = system;
		Frame(0);
	}

	protected ulong Spawn(Gltf gltf, int? scene = null)
	{
		var root = 0ul;
		Run(commands => root = gltf.Spawn(commands, scene).Id);
		return root;
	}

	protected ulong[] ChildrenOf(ulong entity)
	{
		List<ulong> children = [];
		if (World.Has<Children>(entity))
			foreach (var child in World.Get<Children>(entity))
				children.Add(child);
		return [.. children];
	}

	protected AnimationClip ClipOf(Gltf gltf, int animation) => Clips.TryGet(gltf.Animations[animation].Clip, out var clip) ? clip : throw new KeyNotFoundException();

	protected static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

	protected static void Close(Matrix4x4 expected, Matrix4x4 actual)
	{
		for (var row = 0; row < 4; row++)
			Assert.True(Vector4.Distance(expected.GetRow(row), actual.GetRow(row)) < 1e-5f, $"expected {expected}, got {actual}");
	}

	/// <summary>The bar of <see cref="SkinScene"/> as attributes, with joints and weights of these types.</summary>
	protected (string Attributes, string Indices) Bar(int joints = GltfBuilder.UByte, int weights = GltfBuilder.Float)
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

	protected void AddBones()
	{
		_gltf.Nodes.Add("""{"name":"Hips","children":[1]}""");
		_gltf.Nodes.Add("""{"name":"Spine","translation":[0,1,0]}""");
		_gltf.Nodes.Add("""{"name":"Body","translation":[7,7,7],"mesh":0,"skin":0}""");
	}

	protected void AddSkin(string more = "") => _gltf.Skins.Add($$"""{"name":"bones","joints":[0,1]{{more}}}""");

	protected string Bound(params Matrix4x4[] matrices) => $",\"inverseBindMatrices\":{_gltf.Floats(matrices)}";

	/// <summary>A bar of two joints, without animations.</summary>
	protected void AddBody(int joints = GltfBuilder.UByte, int weights = GltfBuilder.Float)
	{
		var (attributes, indices) = Bar(joints, weights);
		_gltf.Mesh(attributes, indices);
		AddBones();
		AddSkin(Bound(Bindposes));
	}

	/// <summary>What <see cref="Spawn"/> made of <see cref="AddBones"/>.</summary>
	protected (ulong Hips, ulong Spine, ulong[] Shapes) PartsOf(ulong root)
	{
		var nodes = ChildrenOf(root);
		return (nodes[0], ChildrenOf(nodes[0])[0], ChildrenOf(nodes[1]));
	}

	/// <summary>Where the vertices of a shape are, by the matrices that the GPU was sent.</summary>
	protected Vector3[] Shown(ulong shape)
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
}
