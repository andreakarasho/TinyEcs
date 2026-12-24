using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes with morph targets, up to their differences on the GPU. Nothing is drawn with them here.</summary>
public sealed class MorphMeshTests
{
	private const string Label = "morph differences";
	// Bytes of a difference and of a MeshJoints.
	private const int Difference = 24, Joints = 20;
	private const string NoRoomMessage = "There is no room on the GPU for its morph targets, so it is drawn at rest.";

	private static Assets<Mesh> MeshesOf(RenderHarness h) => h.App.GetResource<Assets<Mesh>>();

	private static GpuMeshes OnTheGpu(RenderHarness h) => h.Render.App.GetResource<GpuMeshes>();

	private static RenderHarness Blank3d(BlankDevice device) => new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);

	private static void Frame(RenderHarness h, BlankDevice device)
	{
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	private static Vector3 Any(Random random) => new(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1);

	private static Vector3[] Any(Random random, int count) => [.. Enumerable.Range(0, count).Select(_ => Any(random))];

	/// <summary>Triangles anywhere, without indices, and targets that move all there is.</summary>
	private static Mesh Of(int vertices, int targets, int seed)
	{
		var random = new Random(seed);
		return new()
		{
			Positions = Any(random, vertices),
			Normals = Any(random, vertices),
			Tangents = [.. Any(random, vertices).Select(tangent => new Vector4(tangent, 1))],
			MorphTargets = [.. Enumerable.Range(0, targets).Select(_ => new MorphTarget { Positions = Any(random, vertices), Normals = Any(random, vertices), Tangents = Any(random, vertices) })],
		};
	}

	/// <summary>The buffer has the differences of a mesh where that says they are, by target and then by vertex.</summary>
	private static void HasDifferencesOf(RenderHarness h, BlankDevice device, Handle<Mesh> handle, Mesh mesh)
	{
		var (count, targets, of) = (mesh.Positions.Length, mesh.MorphTargets!, OnTheGpu(h)[handle.Index]);
		Assert.Equal((targets.Length, count, true), (of.Targets, of.VertexCount, of.HasJoints));
		var data = Assert.Single(device.Data, data => data.Label == Label).Data;
		for (var t = 0; t < targets.Length; t++)
		{
			for (var i = 0; i < count; i++)
			{
				var at = (of.FirstDifference + t * count + i) * Difference;
				var isRight = Is(at, 4, targets[t].Positions, i) && Is(at + 12, 2, targets[t].Normals, i) && Is(at + 18, 2, mesh.Tangents is null ? null : targets[t].Tangents, i);
				Assert.True(isRight, $"mesh {handle.Index}, target {t}, vertex {i}");
			}
		}

		bool Is(int at, int size, Vector3[]? all, int vertex)
		{
			var value = all is null ? default : all[vertex];
			for (var axis = 0; axis < 3; axis++)
			{
				var expected = float.IsFinite(value[axis]) ? value[axis] : 0;
				var isSame = size == 4 ? BitConverter.ToSingle(data, at + axis * 4) == expected
					: BitConverter.ToHalf(data, at + axis * 2) == (Half)Math.Clamp(expected, -65504, 65504);
				if (!isSame)
					return false;
			}
			return true;
		}
	}

	private static int Buffers(BlankDevice device) => device.Buffers.Count(buffer => buffer.Label == Label);

	public enum Shape { Sphere, Strip, NoIndices }

	private static Mesh Resting(Shape shape) => shape switch
	{
		Shape.Sphere => Mesh.Sphere(1),
		Shape.Strip => new()
		{
			Positions = [.. Enumerable.Range(0, 20).Select(i => new Vector3(i / 2, i % 2, 0))],
			Indices = [.. Enumerable.Range(0, 18).SelectMany(i => i % 2 == 0 ? new[] { i, i + 2, i + 1 } : [i, i + 1, i + 2]).Select(i => (uint)i)],
		},
		_ => new() { Positions = Any(new Random(1), 30) },
	};

	[Theory]
	[InlineData(Shape.Sphere)]
	[InlineData(Shape.Strip)]
	[InlineData(Shape.NoIndices)]
	public void ComputeMorphNormals(Shape shape)
	{
		var random = new Random(2);
		var mesh = Resting(shape);
		var (count, normals) = (mesh.Positions.Length, mesh.Normals);
		var own = Any(random, count);
		var far = Any(random, count);
		far[3].Y = float.NaN;
		mesh.MorphTargets = [new() { Positions = Any(random, count) }, new() { Positions = Any(random, count), Normals = own }, new(), new() { Positions = far }];
		mesh.ComputeMorphNormals();

		Assert.Same(normals, mesh.Normals);
		Assert.Same(own, mesh.MorphTargets[1].Normals);
		var resting = NormalsOf(mesh);
		foreach (var t in new[] { 0, 2, 3 })
		{
			var weights = new float[4];
			weights[t] = 1;
			var moved = NormalsOf(MorphMath.Moved(mesh, weights));
			Assert.Equal(moved.Select((normal, i) => normal - resting[i]), mesh.MorphTargets[t].Normals!);
		}
		Assert.Contains(mesh.MorphTargets[0].Normals!, normal => normal.Length() > 0.1f);

		static Vector3[] NormalsOf(Mesh mesh)
		{
			var alone = new Mesh { Positions = mesh.Positions, Indices = mesh.Indices };
			alone.ComputeNormals();
			return alone.Normals!;
		}
	}

	[Fact]
	public void ComputeMorphNormalsOfAMalformedMeshThrows()
	{
		static void Throws(Action<Mesh> damage)
		{
			var mesh = Mesh.Cuboid();
			mesh.MorphTargets = [new() { Positions = new Vector3[24] }, new() { Positions = new Vector3[24] }];
			damage(mesh);
			Assert.Throws<InvalidOperationException>(mesh.ComputeMorphNormals);
			Assert.Null(mesh.MorphTargets[0].Normals);
		}
		Throws(mesh => mesh.Positions = null!);
		Throws(mesh => mesh.Indices![^1] = 24);
		Throws(mesh => mesh.MorphTargets![1].Positions = new Vector3[23]);
		Mesh.Cuboid().ComputeMorphNormals();
	}

	/// <summary>The normals that it is drawn with, and the differences to them, give those of the moved mesh.</summary>
	[Fact]
	public void MeshHasNoNormals()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var mesh = Resting(Shape.NoIndices);
		mesh.MorphTargets = [new() { Positions = Any(new Random(3), 30) }];
		mesh.ComputeMorphNormals();
		Assert.Null(mesh.Normals);
		var handle = MeshesOf(h).Add(mesh);
		Frame(h, device);
		HasDifferencesOf(h, device, handle, mesh);

		var moved = new Mesh { Positions = MorphMath.Moved(mesh, [1]).Positions };
		moved.ComputeNormals();
		var surfaces = Assert.Single(device.Data, data => data.Label == "mesh surfaces").Data;
		var differences = Assert.Single(device.Data, data => data.Label == Label).Data;
		var of = OnTheGpu(h)[handle.Index];
		for (var i = 0; i < 30; i++)
		{
			for (var axis = 0; axis < 3; axis++)
			{
				var normal = BitConverter.ToSingle(surfaces, (of.Vertices.First + i) * 28 + axis * 4) + (float)BitConverter.ToHalf(differences, (of.FirstDifference + i) * Difference + 12 + axis * 2);
				// A half float below 2 is right to 1/2048.
				Assert.Equal(moved.Normals![i][axis], normal, 0.001f);
			}
		}
	}

	[Theory]
	[InlineData("positions")]
	[InlineData("normals")]
	[InlineData("tangents")]
	[InlineData(null)]
	public void WrongLengthIsReported(string? array)
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var handle = MeshesOf(h).Add(Of(6, 2, 1));
		h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = handle }).Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) }).Set<NoFrustumCulling>();
		Frame(h, device);
		Assert.Equal(2, device.Draws); // the mesh, and the picture over the target

		var target = MeshesOf(h).GetMut(handle).MorphTargets![1];
		var wrong = new Vector3[5];
		if (array == "positions")
			target.Positions = wrong;
		else if (array == "normals")
			target.Normals = wrong;
		else if (array == "tangents")
			target.Tangents = wrong;
		else
			MeshesOf(h).GetMut(handle).MorphTargets![1] = null!;
		for (var i = 0; i < 2; i++)
			h.Frame();
		var (source, error) = Assert.Single(h.Errors);
		Assert.Equal((GpuMeshes.NameOf(handle), array is null ? "The mesh has no morph target 1, counted from 0." : $"The mesh has 6 positions but its morph target 1, counted from 0, has 5 {array}."), (source, error.Message));
		Assert.Equal((1, false), (device.Draws, OnTheGpu(h).Contains(handle)));
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void DifferencesAreWhatTheFormulaSays()
	{
		var device = new BlankDevice { KeepsData = true };
		using (var h = Blank3d(device))
		{
			var damaged = Of(9, 3, 2);
			foreach (var all in new[] { damaged.MorphTargets![1].Positions!, damaged.MorphTargets[1].Normals!, damaged.MorphTargets[1].Tangents! })
				(all[0].X, all[1].Y, all[2].Z, all[3].X) = (float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f);
			var flat = Of(12, 2, 3);
			flat.Tangents = null;
			var sparse = Of(3, 4, 4);
			(sparse.MorphTargets![0].Positions, sparse.MorphTargets[1].Normals, sparse.MorphTargets[2].Tangents, sparse.MorphTargets[3]) = (null, null, null, new());
			Mesh[] meshes = [Of(300, 5, 1), damaged, flat, sparse];
			var handles = meshes.Select(MeshesOf(h).Add).ToArray();
			Frame(h, device);
			Assert.All(handles.Zip(meshes), pair => HasDifferencesOf(h, device, pair.First, pair.Second));
			Assert.Contains((Label, BufferUsage.Storage, (ulong)((1 << 20) / Difference * Difference)), device.Buffers);
		}
		Assert.Empty(device.Live);
	}

	/// <summary>And one without joints of its own hangs on the first joint.</summary>
	[Fact]
	public void VerticesKnowTheirNumber()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var jointed = MeshesOf(h).Add(MeshBufferTests.WithJoints(Of(60, 0, 1)));
		var face = MeshesOf(h).Add(Of(30, 2, 2));
		var both = MeshesOf(h).Add(MeshBufferTests.WithJoints(Of(90, 1, 3)));
		Frame(h, device);
		var meshes = OnTheGpu(h);
		var data = Assert.Single(device.Data, data => data.Label == "mesh joints").Data;
		foreach (var (mesh, count) in new[] { (jointed, 60), (face, 30), (both, 90) })
		{
			var place = meshes[mesh.Index].Vertices;
			Assert.Equal(meshes[jointed.Index].Vertices.Buffer, place.Buffer);
			for (var i = 0; i < count; i++)
			{
				var vertex = data.AsSpan((place.First + i) * Joints, Joints);
				Assert.Equal((uint)i, BitConverter.ToUInt32(vertex[16..]));
				if (mesh == face)
					Assert.Equal([0, 0, 0, 0, ushort.MaxValue, 0, 0, 0], Enumerable.Range(0, 8).Select(at => BitConverter.ToUInt16(data, (place.First + i) * Joints + at * 2)));
			}
		}
	}

	[Fact]
	public void GrowsAndKeepsWhatIsThere()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var gpu = OnTheGpu(h);
		List<(Handle<Mesh> Handle, Mesh Mesh)> all = [];
		var made = 0;
		var buffer = default(BufferId);
		for (var frame = 0; made < 4; frame++)
		{
			// Three in one frame, and one that changes in it: 18,000 differences, so that some frames make the buffer anew after a part of them was placed.
			for (var i = 0; i < 3; i++)
			{
				var mesh = Of(300, 20, all.Count);
				all.Add((MeshesOf(h).Add(mesh), mesh));
			}
			var (changed, changedMesh) = (frame % all.Count, Of(300, 20, 1000 + frame));
			MeshesOf(h).GetMut(all[changed].Handle) = changedMesh;
			all[changed] = (all[changed].Handle, changedMesh);

			var version = gpu.Differences.Version;
			device.Writes.Clear();
			Frame(h, device);
			Assert.Equal(1, Buffers(device));
			var writes = device.Writes.Where(write => write.Label == Label).ToArray();
			if (gpu.Differences.Buffer != buffer)
			{
				made++;
				Assert.True(gpu.Differences.Version > version);
				// All at once.
				Assert.Equal((Label, 0ul, all.Count * 6000 * Difference), Assert.Single(writes));
			}
			else
				Assert.Equal((version, changed < all.Count - 3 ? 4 : 3), (gpu.Differences.Version, writes.Length));
			buffer = gpu.Differences.Buffer;
			Assert.All(all, one => HasDifferencesOf(h, device, one.Handle, one.Mesh));
		}
		Assert.Equal((1 << 20) / Difference * 8 * Difference, (int)device.Buffers.Single(of => of.Label == Label).Size);
	}

	[Fact]
	public void ChangedMeshSendsItsPartAlone()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var meshes = Enumerable.Range(0, 10).Select(i => Of(30, 3, i)).ToArray();
		var handles = meshes.Select(MeshesOf(h).Add).ToArray();
		Frame(h, device);
		var gpu = OnTheGpu(h);
		var (places, version) = (handles.Select(handle => gpu[handle.Index].FirstDifference).ToArray(), gpu.Differences.Version);

		Change(4, Of(30, 3, 20));
		Assert.Equal(places, Places());

		// Another number of targets: behind all others, as no gap is large enough.
		Change(4, Of(30, 5, 21));
		Assert.Equal([.. places[..4], 10 * 90, .. places[5..]], Places());

		// The next one gets the place that it left, and one that has gone leaves its own.
		Add(Of(30, 3, 22), places[4]);
		MeshesOf(h).Remove(handles[7]);
		Add(Of(15, 6, 23), places[7]);

		// Without any, and with some again.
		var none = Of(30, 0, 24);
		MeshesOf(h).GetMut(handles[2]) = none;
		device.Writes.Clear();
		Frame(h, device);
		Assert.DoesNotContain(device.Writes, write => write.Label == Label);
		Assert.Equal((0, 0, 0, false), (gpu[handles[2].Index].Targets, gpu[handles[2].Index].FirstDifference, gpu[handles[2].Index].VertexCount, gpu[handles[2].Index].HasJoints));
		Change(2, Of(30, 1, 25));
		Assert.Equal(places[2], gpu[handles[2].Index].FirstDifference);

		// One that is not drawn any more leaves its own too.
		MeshesOf(h).GetMut(handles[3]) = new();
		Frame(h, device);
		Add(Of(30, 3, 26), places[2] + 30);
		Assert.Equal(version, gpu.Differences.Version);

		int[] Places() => [.. handles.Select(handle => gpu[handle.Index].FirstDifference)];

		void Change(int at, Mesh to)
		{
			MeshesOf(h).GetMut(handles[at]) = meshes[at] = to;
			device.Writes.Clear();
			Frame(h, device);
			WroteOnly(handles[at], to);
			for (var i = 0; i < handles.Length; i++)
			{
				if (MeshesOf(h).TryGet(handles[i], out var mesh) && mesh.MorphTargets is { Length: > 0 })
					HasDifferencesOf(h, device, handles[i], meshes[i]);
			}
		}

		void Add(Mesh mesh, int expected)
		{
			var handle = MeshesOf(h).Add(mesh);
			device.Writes.Clear();
			Frame(h, device);
			Assert.Equal(expected, gpu[handle.Index].FirstDifference);
			WroteOnly(handle, mesh);
			HasDifferencesOf(h, device, handle, mesh);
		}

		void WroteOnly(Handle<Mesh> handle, Mesh mesh)
			=> Assert.Equal((Label, (ulong)gpu[handle.Index].FirstDifference * Difference, mesh.Positions.Length * mesh.MorphTargets!.Length * Difference), Assert.Single(device.Writes, write => write.Label == Label));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NoRoom(bool isRefused)
	{
		// Room for 1,000 differences, of which 300 are taken; or for the usual 43,690, and no more for the GPU.
		var device = new BlankDevice { KeepsData = true, LargestBuffer = isRefused ? 256ul << 20 : 1000 * Difference };
		using var h = Blank3d(device);
		var first = Of(30, 10, 1);
		var firstHandle = MeshesOf(h).Add(first);
		Frame(h, device);
		var (gpu, buffer) = (OnTheGpu(h), OnTheGpu(h).Differences.Buffer);

		var asked = 0;
		device.Refuses = label => isRefused && label == Label && asked++ >= 0;
		var large = Of(30, isRefused ? 1450 : 30, 2);
		var refused = MeshesOf(h).Add(large);
		h.Frame();
		h.Frame();
		var (source, error) = Assert.Single(h.Errors);
		Assert.Equal((GpuMeshes.NameOf(refused), NoRoomMessage + (isRefused ? " The GPU says: refused by a test" : "")), (source, error.Message));
		// For twice the room, and for no more than is needed.
		Assert.Equal(isRefused ? 2 : 0, asked);
		// It is there to be drawn at rest.
		var at = gpu[refused.Index];
		Assert.Equal((true, 0, 0, 0, true), (gpu.Contains(refused), at.Targets, at.FirstDifference, at.VertexCount, at.HasJoints));
		Assert.Equal(buffer, gpu.Differences.Buffer);

		var small = Of(30, 9, 3);
		var smallHandle = MeshesOf(h).Add(small);
		h.Frame();
		HasDifferencesOf(h, device, firstHandle, first);
		HasDifferencesOf(h, device, smallHandle, small);

		// It gets smaller, and too large again.
		MeshesOf(h).GetMut(refused) = small;
		h.Frame();
		HasDifferencesOf(h, device, refused, small);
		var place = gpu[refused.Index].FirstDifference;
		MeshesOf(h).GetMut(refused) = large;
		h.Frame();
		Assert.Equal(0, gpu[refused.Index].Targets);
		var next = MeshesOf(h).Add(small);
		h.Frame();
		Assert.Equal(place, gpu[next.Index].FirstDifference);
		HasDifferencesOf(h, device, firstHandle, first);
		Assert.Empty(device.Mistakes);

		if (!isRefused)
			return;
		// The GPU has memory again.
		device.Refuses = null;
		MeshesOf(h).GetMut(refused) = large;
		h.Frame();
		HasDifferencesOf(h, device, refused, large);
		HasDifferencesOf(h, device, firstHandle, first);
		Assert.Single(h.Errors);
	}

	[Fact]
	public void JustWhatIsNeededWhenTwiceTheRoomIsRefused()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		// Of the usual 43,690.
		var (first, second) = (Of(30, 10, 1), Of(30, 1450, 2));
		var firstHandle = MeshesOf(h).Add(first);
		Frame(h, device);
		var asked = 0;
		device.Refuses = label => label == Label && asked++ == 0;
		var secondHandle = MeshesOf(h).Add(second);
		Frame(h, device);
		Assert.Equal((2, 1), (asked, Buffers(device)));
		Assert.Equal((300 + 43_500) * Difference, (int)device.Buffers.Single(of => of.Label == Label).Size);
		HasDifferencesOf(h, device, firstHandle, first);
		HasDifferencesOf(h, device, secondHandle, second);
	}

	[Fact]
	public void GrowsTwiceInOneFrame()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var meshes = new[] { Of(30, 10, 1), Of(450, 100, 2), Of(999, 100, 3) };
		List<Handle<Mesh>> handles = [MeshesOf(h).Add(meshes[0])];
		Frame(h, device);
		var version = OnTheGpu(h).Differences.Version;
		handles.AddRange(meshes[1..].Select(MeshesOf(h).Add));
		device.Writes.Clear();
		Frame(h, device);
		Assert.Equal((version + 2, 1), (OnTheGpu(h).Differences.Version, Buffers(device)));
		// Only the second buffer is filled.
		Assert.Equal((Label, 0ul, 145_200 * Difference), Assert.Single(device.Writes, write => write.Label == Label));
		for (var i = 0; i < meshes.Length; i++)
			HasDifferencesOf(h, device, handles[i], meshes[i]);
	}

	/// <summary>Nor for 2D, where nothing reads them.</summary>
	[Fact]
	public void NoneWithoutTargets()
	{
		var device = new BlankDevice { KeepsData = true };
		using (var h = Blank3d(device))
		{
			MeshesOf(h).Add(Mesh.Cuboid());
			MeshesOf(h).Add(MeshBufferTests.WithJoints(Mesh.Cuboid()));
			var none = MeshesOf(h).Add(Of(30, 0, 1));
			Frame(h, device);
			Assert.False(OnTheGpu(h)[none.Index].HasJoints);
		}
		using (var h = new RenderHarness(camera: false, device: device))
		{
			var flat = MeshesOf(h).Add(Of(30, 2, 1));
			Frame(h, device);
			Assert.Equal((0, false), (OnTheGpu(h)[flat.Index].Targets, OnTheGpu(h)[flat.Index].HasJoints));
		}
		Assert.DoesNotContain(device.Writes, write => write.Label == Label);
		Assert.Equal(0, Buffers(device));
	}
}
