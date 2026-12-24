using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Bars of two joints, on a <see cref="BlankDevice"/> that keeps its data, before one camera.</summary>
internal sealed class SkinScene : IDisposable
{
	public readonly BlankDevice Device = new() { KeepsData = true };
	public readonly RenderHarness H;
	public readonly EntityView Camera;
	/// <summary>Of <see cref="Bar"/>.</summary>
	public readonly Handle<Mesh> Mesh;
	public readonly Handle<StandardMaterial> Material;
	/// <summary>Whether the frames that follow do not reach the GPU.</summary>
	public bool Drops;

	/// <param name="hasPrepass">Whether the camera has an effect that needs one.</param>
	/// <param name="workers">Threads beside the caller, which get all that can be done in parts; null for an app without any.</param>
	public SkinScene(bool hasPrepass = false, int? workers = null)
	{
		H = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: Device, executor: workers is { } count ? new ThreadedSystemExecutor(count) : null);
		if (workers is not null)
			H.App.FewThings = 1;
		H.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (Drops)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Queue).Build();
		Camera = World.Entity().Set(Transform.FromXYZ(0, 1, 8)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = H.Target } });
		if (hasPrepass)
			Camera.Set(new MotionBlur());
		Mesh = H.App.GetResource<Assets<Mesh>>().Add(Bar());
		Material = H.App.GetResource<Assets<StandardMaterial>>().Add(new());
	}

	public World World => H.App.GetWorld();

	public SkinMatrices Matrices => H.Render.App.GetResource<SkinMatrices>();

	/// <summary>What was sent to the GPU, also in frames before.</summary>
	public MeshInstance[] Sent => MemoryMarshal.Cast<byte, MeshInstance>(Device.Data.SingleOrDefault(buffer => buffer.Label == "joint matrices").Data).ToArray();

	/// <summary>A bar from 0 to 2 along Y, 0.5 thick. Below 1 the first joint moves it, above the second one, and both at 1.</summary>
	public static Mesh Bar()
	{
		const float Half = 0.25f;
		List<Vector3> positions = [];
		List<VertexJoints> joints = [];
		List<Vector4> weights = [];
		List<uint> indices = [];
		void Quad(uint a, uint b, uint c, uint d) => indices.AddRange([a, b, c, a, c, d]);
		for (var ring = 0u; ring < 5; ring++)
		{
			positions.AddRange([new(-Half, ring / 2f, -Half), new(-Half, ring / 2f, Half), new(Half, ring / 2f, Half), new(Half, ring / 2f, -Half)]);
			for (var corner = 0u; corner < 4; corner++)
			{
				joints.Add(new(0, 1, 0, 0));
				weights.Add(ring switch { < 2 => new(1, 0, 0, 0), 2 => new(0.5f, 0.5f, 0, 0), _ => new(0, 1, 0, 0) });
				var next = (corner + 1) % 4;
				if (ring > 0)
					Quad(ring * 4 - 4 + corner, ring * 4 - 4 + next, ring * 4 + next, ring * 4 + corner);
			}
		}
		Quad(3, 2, 1, 0);
		Quad(16, 17, 18, 19);
		return new() { Positions = [.. positions], Joints = [.. joints], JointWeights = [.. weights], Indices = [.. indices] };
	}

	/// <summary>Gives a bar three targets that move positions, normals and tangents, each in its own way.</summary>
	public static Mesh Face(Mesh mesh, bool hasJoints = true)
	{
		if (!hasJoints)
			(mesh.Joints, mesh.JointWeights) = (null, null);
		Vector3[] Each(Func<Vector3, Vector3> difference) => [.. mesh.Positions.Select(difference)];
		mesh.MorphTargets =
		[
			new() { Name = "wide", Positions = Each(at => new(at.X * 1.2f, 0, 0)), Normals = Each(at => new(-at.X, at.Y * 0.2f, 0.1f)) },
			new() { Positions = Each(at => new(0.1f, at.Y * 0.2f, at.Z * 0.5f)), Normals = Each(at => new(0.2f, at.X, -at.Z)), Tangents = Each(at => new(0, 0.5f, at.X)) },
			new() { Positions = Each(at => new Vector3(-at.Z, 0, at.X) * at.Y * 0.5f), Tangents = Each(at => new(0, -0.3f, 0.4f)) },
		];
		return mesh;
	}

	public SkinnedMesh Skin(Transform at) => Skin(World, at);

	/// <summary>Two joints for a <see cref="Bar"/>, the second one a child of the first, 1 above it.</summary>
	public static SkinnedMesh Skin(World world, Transform at)
	{
		var first = world.Entity().Set(at);
		var second = world.Entity().Set(Transform.FromXYZ(0, 1, 0));
		first.AddChild(second.ID);
		return new() { InverseBindposes = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)], Joints = [first.ID, second.ID] };
	}

	public SkinnedMesh Skin() => Skin(new Transform());

	/// <summary>An entity with a skin and a mesh, that of the scene when none is given.</summary>
	public EntityView Spawn(SkinnedMesh skin, Handle<Mesh>? mesh = null)
		=> World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = mesh ?? Mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = Material }).Set(skin);

	public ref Transform Joint(in SkinnedMesh skin, int joint) => ref H.Get<Transform>(skin.Joints[joint]);

	public Matrix4x4[] Worlds(in SkinnedMesh skin) => [.. skin.Joints.Select(joint => H.Get<GlobalTransform>(joint).Value)];

	/// <summary>What the matrices of a skin are to be now.</summary>
	public MeshInstance[] Expected(SkinnedMesh skin) => [.. Worlds(skin).Zip(skin.InverseBindposes, (world, bindpose) => new MeshInstance(bindpose * world))];

	public void Frame()
	{
		H.Frame();
		if (Drops)
			H.Errors.RemoveAll(error => error.Source == "test");
		Assert.Empty(Device.Mistakes);
	}

	public void Dispose() => H.Dispose();
}
