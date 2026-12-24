using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes in the buffers that they share.</summary>
public sealed class MeshBufferTests
{
	private const int OneMegabyte = 1 << 20;
	// Bytes of a MeshVertex, a MeshSurface, an index and a MeshJoints.
	private const int Vertex = 36, Surface = 28, Index = 4, Joints = 20;
	private const int FirstRoom = OneMegabyte / Vertex;

	private static Assets<Mesh> MeshesOf(RenderHarness h) => h.App.GetResource<Assets<Mesh>>();

	private static GpuMeshes OnTheGpu(RenderHarness h) => h.Render.App.GetResource<GpuMeshes>();

	private static RenderHarness Blank3d(BlankDevice device) => new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);

	private static ulong[] Sizes(BlankDevice device, string label) => [.. device.Buffers.Where(buffer => buffer.Label == label).Select(buffer => buffer.Size)];

	/// <summary>Without indices, all in one place.</summary>
	private static Mesh OfSize(int vertices) => new() { Positions = new Vector3[vertices] };

	/// <summary>The same mesh, with joints and weights that differ from vertex to vertex.</summary>
	internal static Mesh WithJoints(Mesh mesh)
	{
		var count = mesh.Positions.Length;
		mesh.Joints = [.. Enumerable.Range(0, count).Select(i => new VertexJoints((ushort)i, (ushort)(i + 1), 2, 3))];
		mesh.JointWeights = [.. Enumerable.Range(0, count).Select(i => new Vector4(i % 7 + 1, i % 3, 1, 0))];
		return mesh;
	}

	private static void Frame(RenderHarness h, BlankDevice device)
	{
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	// The first place with room, found by a plain loop; -1 for none.
	private static int FirstGap(bool[] taken, int count)
	{
		var free = 0;
		for (var i = 0; i < taken.Length; i++)
		{
			free = taken[i] ? 0 : free + 1;
			if (free == count)
				return i + 1 - count;
		}
		return -1;
	}

	[Fact]
	public void PlacesNeverOverlap()
	{
		var random = new Random(1);
		var ranges = new FreeRanges(5000);
		var taken = new bool[5000];
		var places = new List<(int First, int Count)>();
		var refused = 0;
		for (var i = 0; i < 10_000; i++)
		{
			if (places.Count > 0 && random.Next(5) < 2)
			{
				var at = random.Next(places.Count);
				var (first, count) = places[at];
				places.RemoveAt(at);
				ranges.Give(first, count);
				taken.AsSpan(first, count).Clear();
			}
			else
			{
				var count = random.Next(1, 300);
				var expected = FirstGap(taken, count);
				Assert.Equal(expected >= 0, ranges.TryTake(count, out var first));
				if (expected < 0)
				{
					refused++;
					continue;
				}
				Assert.Equal(expected, first);
				taken.AsSpan(first, count).Fill(true);
				places.Add((first, count));
			}
			Assert.Equal(places.Count == 0, ranges.IsEmpty);
		}
		Assert.True(refused > 100);

		foreach (var (first, count) in places)
			ranges.Give(first, count);
		Assert.True(ranges.IsEmpty);
		Assert.True(ranges.TryTake(5000, out var all));
		Assert.Equal(0, all);
		Assert.False(ranges.IsEmpty || ranges.TryTake(1, out _));
	}

	[Fact]
	public void RangesGrow()
	{
		var ranges = new FreeRanges(0);
		Assert.True(ranges.IsEmpty);
		Assert.False(ranges.TryTake(1, out _));
		ranges.Grow(10);
		Assert.True(ranges.IsEmpty);
		Assert.True(ranges.TryTake(6, out var first));
		Assert.Equal(0, first);
		// The gap of four at the end and the new five are one.
		ranges.Grow(15);
		Assert.False(ranges.TryTake(10, out _));
		Assert.True(ranges.TryTake(9, out first));
		Assert.Equal(6, first);
		// With no gap at the end.
		ranges.Grow(17);
		Assert.True(ranges.TryTake(2, out first));
		Assert.Equal((15, false), (first, ranges.TryTake(1, out _)));

		var random = new Random(2);
		ranges = new(100);
		var taken = new bool[100];
		var places = new List<(int First, int Count)>();
		for (var i = 0; i < 2000; i++)
		{
			if (random.Next(20) == 0)
			{
				Array.Resize(ref taken, taken.Length + random.Next(1, 200));
				ranges.Grow(taken.Length);
			}
			else if (places.Count > 0 && random.Next(5) < 2)
			{
				var at = random.Next(places.Count);
				ranges.Give(places[at].First, places[at].Count);
				taken.AsSpan(places[at].First, places[at].Count).Clear();
				places.RemoveAt(at);
			}
			else
			{
				var count = random.Next(1, 100);
				var expected = FirstGap(taken, count);
				Assert.Equal(expected >= 0, ranges.TryTake(count, out first));
				if (expected >= 0)
				{
					Assert.Equal(expected, first);
					taken.AsSpan(first, count).Fill(true);
					places.Add((first, count));
				}
			}
			Assert.Equal((Array.LastIndexOf(taken, true) + 1, places.Count == 0), (ranges.End, ranges.IsEmpty));
		}
	}

	[Fact]
	public void FirstBufferHasOneMegabyte()
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		MeshesOf(h).Add(Mesh.Cuboid());
		Frame(h, device);
		Assert.Equal(
			[("mesh vertices", BufferUsage.Vertex, (ulong)FirstRoom * Vertex), ("mesh surfaces", BufferUsage.Vertex, (ulong)FirstRoom * Surface), ("mesh indices", BufferUsage.Index, OneMegabyte)],
			device.Buffers.Where(buffer => buffer.Label.StartsWith("mesh ")));
	}

	[Theory]
	[InlineData(256, 8)]
	[InlineData(4, 4)]
	public void NextBufferIsTwiceAsLarge(int largest, int last)
	{
		var device = new BlankDevice { LargestBuffer = (ulong)largest << 20 };
		using var h = Blank3d(device);
		// More than fits into 1, 2 and 4 MB together.
		var count = 0;
		for (; count < 7 * FirstRoom + 6000; count += 3000)
			MeshesOf(h).Add(OfSize(3000));
		Frame(h, device);
		Assert.Equal(new[] { 1, 2, 4, last }.Select(times => (ulong)(times * FirstRoom * Vertex)), Sizes(device, "mesh vertices"));
		Assert.Equal(new[] { 1, 2, 4, last }.Select(times => (ulong)(times * FirstRoom * Surface)), Sizes(device, "mesh surfaces"));
		Assert.True(largest > 4 || Sizes(device, "mesh vertices").Max() <= device.MaxBufferSize);
	}

	[Fact]
	public void LargeMeshGetsItsOwn()
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		var large = MeshesOf(h).Add(OfSize(90_000));
		var cube = MeshesOf(h).Add(Mesh.Cuboid());
		Frame(h, device);
		// It does not count for what the next one has: that is the first.
		Assert.Equal([90_000 * Vertex, (ulong)FirstRoom * Vertex], Sizes(device, "mesh vertices"));
		var meshes = OnTheGpu(h);
		Assert.NotEqual(meshes[large.Index].Vertices.Buffer, meshes[cube.Index].Vertices.Buffer);
	}

	[Fact]
	public void ChangedMeshKeepsItsPlace()
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		static Mesh Of(int vertices, int indices) => new() { Positions = new Vector3[vertices], Indices = new uint[indices] };
		var mesh = MeshesOf(h).Add(Of(600, 600));
		var behind = MeshesOf(h).Add(Of(3, 3));
		Frame(h, device);
		var meshes = OnTheGpu(h);
		var (before, list, draws) = (meshes[mesh.Index], meshes.ListVersion, meshes.DrawVersion);

		(GpuMesh Mesh, uint List, uint Draws) Change(Mesh to)
		{
			MeshesOf(h).GetMut(mesh) = to;
			Frame(h, device);
			var changed = (meshes[mesh.Index], meshes.ListVersion - list, Math.Min(meshes.DrawVersion - draws, 1));
			(list, draws) = (meshes.ListVersion, meshes.DrawVersion);
			return changed;
		}

		Assert.Equal((before, 0u, 0u), Change(Of(300, 600)));
		Assert.Equal((before with { IndexCount = 300 }, 0u, 1u), Change(Of(300, 300)));
		Assert.Equal((before, 0u, 1u), Change(Of(600, 600)));

		var (moved, inList, inDraws) = Change(Of(1200, 600));
		Assert.Equal((before.Vertices.Buffer, 1200, before.Indices), (moved.Vertices.Buffer, moved.Vertices.Count, moved.Indices));
		Assert.NotEqual(before.Vertices.First, moved.Vertices.First);
		Assert.Equal((0u, 1u), (inList, inDraws));

		// Into another buffer.
		(moved, inList, inDraws) = Change(Of(FirstRoom + 1, 600));
		Assert.NotEqual(before.Vertices.Buffer, moved.Vertices.Buffer);
		Assert.Equal((1u, 1u), (inList, inDraws));

		// Where it was at first is free again.
		var another = MeshesOf(h).Add(Of(600, 3));
		Frame(h, device);
		Assert.Equal((before.Vertices, list + 1), (meshes[another.Index].Vertices, meshes.ListVersion));
		MeshesOf(h).Remove(behind);
		Frame(h, device);
		Assert.Equal(list + 2, meshes.ListVersion);
		Frame(h, device);
		Assert.Equal(list + 2, meshes.ListVersion);
	}

	[Fact]
	public void EmptyBufferIsReleased()
	{
		var device = new BlankDevice();
		using (var h = Blank3d(device))
		{
			var meshes = MeshesOf(h);
			var first = Enumerable.Range(0, 9).Select(_ => meshes.Add(OfSize(3000))).ToArray();
			var second = Enumerable.Range(0, 9).Select(_ => meshes.Add(OfSize(3000))).ToArray();
			Frame(h, device);
			Assert.Equal(2, Sizes(device, "mesh vertices").Length);
			foreach (var mesh in first)
				meshes.Remove(mesh);
			Frame(h, device);
			Assert.Equal([(ulong)2 * FirstRoom * Vertex], Sizes(device, "mesh vertices"));
			Assert.Equal([(ulong)2 * FirstRoom * Surface], Sizes(device, "mesh surfaces"));
			foreach (var mesh in second)
				meshes.Remove(mesh);
			Frame(h, device);
			Assert.Single(Sizes(device, "mesh vertices"));

			// Of no use for this one, so it goes when there is another.
			meshes.Add(OfSize(300_000));
			Frame(h, device);
			Assert.Equal([300_000 * Vertex], Sizes(device, "mesh vertices"));
		}
		Assert.Empty(device.Live);
	}

	[Fact]
	public void EmptyBufferOfOneMeshIsReleased()
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		var large = MeshesOf(h).Add(OfSize(300_000));
		Frame(h, device);
		Assert.Equal((1, 1, 1), Live());
		MeshesOf(h).Remove(large);
		Frame(h, device);
		Assert.Equal((0, 0, 0), Live());
		// The usual one is kept.
		var small = MeshesOf(h).Add(OfSize(3));
		Frame(h, device);
		MeshesOf(h).Remove(small);
		Frame(h, device);
		Assert.Equal((1, 1, 1), Live());

		(int, int, int) Live() => (Sizes(device, "mesh vertices").Length, Sizes(device, "mesh surfaces").Length, Sizes(device, "mesh indices").Length);
	}

	/// <summary>No two vertices are the same, nor the same as in one with another <paramref name="seed"/>.</summary>
	private static Mesh Numbered(int vertices, int seed) => new()
	{
		Positions = [.. Enumerable.Range(0, vertices).Select(i => new Vector3(i, seed, 1))],
		Normals = [.. Enumerable.Range(0, vertices).Select(i => new Vector3(seed, 2, i))],
	};

	/// <summary>An app that draws one mesh in 3D, on a device that keeps what is written.</summary>
	private static (RenderHarness App, BlankDevice Device, Handle<Mesh> Mesh) Drawing(Mesh mesh, params int[] before)
	{
		var device = new BlankDevice { KeepsData = true };
		var h = Blank3d(device);
		foreach (var vertices in before)
			MeshesOf(h).Add(OfSize(vertices));
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var handle = MeshesOf(h).Add(mesh);
		Spawn(h, true, handle, new()).Set<NoFrustumCulling>(); // its vertices are anywhere
		return (h, device, handle);
	}

	/// <summary>The one draw of a mesh reads these positions and normals.</summary>
	private static void Draws(RenderHarness h, BlankDevice device, Handle<Mesh> handle, Mesh mesh)
	{
		var place = OnTheGpu(h)[handle.Index].Vertices;
		var drawn = Assert.Single(device.Drawn, draw => draw.Buffers.ContainsKey(2)).Buffers;
		var count = mesh.Positions.Length;
		Assert.Equal(mesh.Positions, MemoryMarshal.Cast<byte, MeshVertex>(drawn[0].AsSpan(place.First * Vertex, count * Vertex)).ToArray().Select(vertex => vertex.Position));
		Assert.Equal(mesh.Normals!, MemoryMarshal.Cast<byte, MeshSurface>(drawn[2].AsSpan(place.First * Surface, count * Surface)).ToArray().Select(surface => surface.Normal));
	}

	[Theory]
	[InlineData(999)]
	[InlineData(60_000)]
	public void MeshThatGrowsALittleSeldomMoves(int start)
	{
		var (h, device, handle) = Drawing(Numbered(start, 0));
		using var _ = h;
		Frame(h, device);
		var meshes = OnTheGpu(h);
		var (place, list, moves, made) = (meshes[handle.Index].Vertices, meshes.ListVersion, 0, 0);
		device.Refuses = label =>
		{
			made += label.StartsWith("mesh ") ? 1 : 0;
			return false;
		};
		Mesh mesh = null!;
		for (var frame = 1; frame <= 200; frame++)
		{
			MeshesOf(h).GetMut(handle) = mesh = Numbered(start + frame * 6, frame);
			Frame(h, device);
			moves += meshes[handle.Index].Vertices == place ? 0 : 1;
			place = meshes[handle.Index].Vertices;
		}
		var doublings = 0;
		for (var room = start; room < start + 200 * 6; room *= 2)
			doublings++;
		Assert.Equal(doublings, moves);
		// Only the large one leaves its buffer: for one with vertices and one with surfaces.
		var leaves = start > FirstRoom ? doublings : 0;
		Assert.Equal(((uint)leaves, leaves * 2), (meshes.ListVersion - list, made));
		Draws(h, device, handle, mesh);
	}

	public enum Lack { Gap, Memory, Size }

	[Theory]
	[InlineData(Lack.Gap)]
	[InlineData(Lack.Memory)]
	[InlineData(Lack.Size)]
	public void MeshThatGrowsGetsWhatThereIs(Lack lack)
	{
		// Beside the first one there is room for it, but not for twice as much.
		var start = lack == Lack.Gap ? 6000 : 60_000;
		var (h, device, handle) = Drawing(Numbered(start, 0), lack == Lack.Gap ? [21_000] : []);
		using var _ = h;
		if (lack == Lack.Size)
			device.LargestBuffer = 3 << 20;
		Frame(h, device);
		var buffers = Sizes(device, "mesh vertices").Length;
		var asked = 0;
		device.Refuses = label => lack == Lack.Memory && label == "mesh vertices" && asked++ == 0;
		var mesh = Numbered(start + 3, 1);
		MeshesOf(h).GetMut(handle) = mesh;
		Frame(h, device);
		Assert.Equal(lack == Lack.Memory ? 2 : 0, asked);
		Assert.Equal((start + 3, buffers), (OnTheGpu(h)[handle.Index].Vertices.Count, Sizes(device, "mesh vertices").Length));
		Draws(h, device, handle, mesh);
	}

	[Fact]
	public void DeviceWithSmallBuffers()
	{
		var device = new BlankDevice { LargestBuffer = 512 << 10 };
		using var h = Blank3d(device);
		var all = Enumerable.Range(0, 10).Select(_ => MeshesOf(h).Add(OfSize(3000))).ToArray();
		Frame(h, device);
		// 14,563 vertices: four of them.
		var room = (512 << 10) / Vertex;
		Assert.Equal(Enumerable.Repeat((ulong)room * Vertex, 3), Sizes(device, "mesh vertices"));
		Assert.Equal(Enumerable.Repeat((ulong)room * Surface, 3), Sizes(device, "mesh surfaces"));
		Assert.Equal([512 << 10], Sizes(device, "mesh indices"));
		// Twice what it had is more than any has.
		MeshesOf(h).GetMut(all[0]) = OfSize(9000);
		Frame(h, device);
		MeshesOf(h).GetMut(all[0]) = OfSize(9003);
		Frame(h, device);
		Assert.All(device.Buffers.Where(buffer => buffer.Label.StartsWith("mesh ")), buffer => Assert.True(buffer.Size <= device.MaxBufferSize));
	}

	[Fact]
	public void SurfacesStayAtThePlacesOfTheirVertices()
	{
		// Little room is left beside it, so it is in both buffers in turn.
		var (h, device, handle) = Drawing(Numbered(3, 0), 27_000);
		using var _ = h;
		var random = new Random(4);
		var buffers = new HashSet<int>();
		for (var frame = 1; frame <= 60; frame++)
		{
			var mesh = Numbered(random.Next(1, 20 * frame) * 3, frame);
			MeshesOf(h).GetMut(handle) = mesh;
			Frame(h, device);
			Draws(h, device, handle, mesh);
			buffers.Add(OnTheGpu(h)[handle.Index].Vertices.Buffer);
		}
		Assert.Equal(2, buffers.Count);
	}

	[Fact]
	public void MeshInThePlaceOfOneThatWentInTheSameFrame()
	{
		var (h, device, old) = Drawing(Numbered(300, 1));
		using var _ = h;
		var behind = MeshesOf(h).Add(OfSize(3));
		Frame(h, device);
		var meshes = OnTheGpu(h);
		var (place, other, list, draws) = (meshes[old.Index], meshes[behind.Index], meshes.ListVersion, meshes.DrawVersion);

		var mesh = Numbered(300, 2);
		MeshesOf(h).Remove(old);
		var handle = MeshesOf(h).Add(mesh);
		foreach (var (entity, drawn) in h.App.GetWorld().Query<Data<Mesh3d>>())
			drawn.Ref.Mesh = handle;
		Frame(h, device);
		Assert.Equal((false, true), (meshes.Contains(old), meshes.Contains(handle)));
		Assert.Equal((place.Vertices, place.Indices, other), (meshes[handle.Index].Vertices, meshes[handle.Index].Indices, meshes[behind.Index]));
		Assert.True(meshes.ListVersion > list && meshes.DrawVersion > draws);
		Draws(h, device, handle, mesh);
	}

	[Fact]
	public void TangentsThatComeAndGoAreAChangeOfTheList()
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		var cube = MeshesOf(h).Add(Mesh.Cuboid());
		Frame(h, device);
		var meshes = OnTheGpu(h);
		foreach (var (hasTangents, more) in new[] { (true, 1u), (true, 0u), (false, 1u), (false, 0u) })
		{
			var (list, draws) = (meshes.ListVersion, meshes.DrawVersion);
			var mesh = Mesh.Cuboid();
			if (hasTangents)
				mesh.GenerateTangents();
			MeshesOf(h).GetMut(cube) = mesh;
			Frame(h, device);
			Assert.Equal((hasTangents, more, 0u), (meshes[cube.Index].HasTangents, meshes.ListVersion - list, meshes.DrawVersion - draws));
		}
	}

	[Fact]
	public void MeshesWithJointsLieInBuffersOfTheirOwn()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = Blank3d(device);
		var plain = Enumerable.Range(0, 2).Select(i => MeshesOf(h).Add(Numbered(300, i))).ToArray();
		var jointed = Enumerable.Range(2, 2).Select(i => MeshesOf(h).Add(WithJoints(Numbered(300, i)))).ToArray();
		Frame(h, device);
		var meshes = OnTheGpu(h);
		Assert.Equal(meshes[plain[0].Index].Vertices.Buffer, meshes[plain[1].Index].Vertices.Buffer);
		Assert.Equal(meshes[jointed[0].Index].Vertices.Buffer, meshes[jointed[1].Index].Vertices.Buffer);
		Assert.All(plain, mesh => Assert.False(meshes[mesh.Index].HasJoints));
		Assert.All(jointed, mesh => Assert.True(meshes[mesh.Index].HasJoints));
		Assert.Equal([(ulong)FirstRoom * Vertex, (ulong)FirstRoom * Vertex], Sizes(device, "mesh vertices"));
		Assert.Equal([(ulong)FirstRoom * Surface, (ulong)FirstRoom * Surface], Sizes(device, "mesh surfaces"));
		Assert.Equal([(ulong)FirstRoom * Joints], Sizes(device, "mesh joints"));
		HasJointsOf(jointed[0], WithJoints(Numbered(300, 2)));
		HasJointsOf(jointed[1], WithJoints(Numbered(300, 3)));

		// The first one gets joints, and loses them again.
		var (place, list, draws) = (meshes[plain[0].Index].Vertices, meshes.ListVersion, meshes.DrawVersion);
		MeshesOf(h).GetMut(plain[0]) = WithJoints(Numbered(300, 4));
		Frame(h, device);
		Assert.Equal((true, meshes[jointed[0].Index].Vertices.Buffer), (meshes[plain[0].Index].HasJoints, meshes[plain[0].Index].Vertices.Buffer));
		Assert.True(meshes.ListVersion > list && meshes.DrawVersion > draws);
		HasJointsOf(plain[0], WithJoints(Numbered(300, 4)));
		var another = MeshesOf(h).Add(Numbered(300, 5));
		Frame(h, device);
		Assert.Equal(place, meshes[another.Index].Vertices);

		(place, list, draws) = (meshes[plain[0].Index].Vertices, meshes.ListVersion, meshes.DrawVersion);
		MeshesOf(h).GetMut(plain[0]) = Numbered(300, 6);
		Frame(h, device);
		Assert.Equal((false, meshes[another.Index].Vertices.Buffer), (meshes[plain[0].Index].HasJoints, meshes[plain[0].Index].Vertices.Buffer));
		Assert.True(meshes.ListVersion > list && meshes.DrawVersion > draws);
		another = MeshesOf(h).Add(WithJoints(Numbered(300, 7)));
		Frame(h, device);
		Assert.Equal(place, meshes[another.Index].Vertices);
		Assert.Equal((2, 1), (Sizes(device, "mesh vertices").Length, Sizes(device, "mesh joints").Length));

		void HasJointsOf(Handle<Mesh> handle, Mesh mesh)
		{
			List<MeshJoints> packed = [];
			MeshJoints.Pack(mesh, packed);
			var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(packed));
			Assert.Equal(300 * Joints, bytes.Length);
			Assert.Equal(bytes.ToArray(), Assert.Single(device.Data, data => data.Label == "mesh joints").Data.AsSpan(meshes[handle.Index].Vertices.First * Joints, bytes.Length).ToArray());
		}
	}

	/// <summary>The second one of each kind is twice as large, whatever there is of the other. An empty one is kept when it is the last of its kind.</summary>
	[Fact]
	public void BuffersWithJointsAreCountedAlone()
	{
		var device = new BlankDevice();
		using (var h = Blank3d(device))
		{
			for (var i = 0; i < 9; i++)
				MeshesOf(h).Add(OfSize(6000));
			var jointed = Enumerable.Range(0, 9).Select(_ => MeshesOf(h).Add(WithJoints(OfSize(6000)))).ToArray();
			Frame(h, device);
			Assert.Equal(new[] { 1, 1, 2, 2 }.Select(times => (ulong)(times * FirstRoom * Vertex)), Sizes(device, "mesh vertices").Order());
			Assert.Equal(new[] { 1, 2 }.Select(times => (ulong)(times * FirstRoom * Joints)), Sizes(device, "mesh joints").Order());

			foreach (var mesh in jointed)
				MeshesOf(h).Remove(mesh);
			Frame(h, device);
			Assert.Equal((3, 1), (Sizes(device, "mesh vertices").Length, Sizes(device, "mesh joints").Length));
		}
		Assert.Empty(device.Live);
	}

	/// <summary>In the formats and at the locations of <see cref="MeshJoints.Buffer"/>.</summary>
	[GpuFact]
	public void JointsReachTheShader()
	{
		RenderDevice device = RenderHarness.Device;
		var stage = new ShaderStage("test", null, """
			struct Out { @builtin(position) position: vec4f, @location(0) color: vec4f }
			@vertex fn vertex(@builtin(vertex_index) index: u32, @location(11) joints: vec4u, @location(12) weights: vec4f, @location(14) number: u32) -> Out {
				let is_right = all(joints == vec4u(1u, 300u, 65535u, 4u)) && all(abs(weights * 10.0 - vec4f(1.0, 2.0, 3.0, 4.0)) < vec4f(0.001)) && number == index;
				return Out(vec4f(f32(index % 2u) * 4.0 - 1.0, f32(index / 2u) * 4.0 - 1.0, 0.0, 1.0), select(vec4f(1.0, 0.0, 0.0, 1.0), vec4f(0.0, 1.0, 0.0, 1.0), is_right));
			}
			@fragment fn fragment(in: Out) -> @location(0) vec4f { return in.color; }
			""", []);
		List<MeshJoints> packed = [];
		MeshJoints.Pack(new()
		{
			Positions = new Vector3[3],
			Joints = [.. Enumerable.Repeat(new VertexJoints(1, 300, 65535, 4), 3)],
			JointWeights = [.. Enumerable.Repeat(new Vector4(1, 2, 3, 4), 3)],
		}, packed);
		var pipeline = device.CreatePipeline("test", new(stage, stage, [], [MeshJoints.Buffer], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		var texture = device.CreateTexture("test", new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
		var view = device.CreateView("test", texture, new(TextureFormat.Rgba8Unorm));
		var joints = device.CreateBuffer("test", BufferUsage.Vertex, 3 * Joints);
		device.WriteBuffer(joints, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(packed)));

		device.BeginFrame();
		var pass = device.BeginPass("test", new(view, LoadOp.Clear, Vector4.UnitW));
		pass.SetPipeline(pipeline);
		pass.SetVertexBuffer(0, joints);
		pass.Draw(3);
		pass.End();
		Assert.True(device.SubmitFrame());
		Assert.Equal([0, 255, 0, 255], device.ReadTexture(texture, 4, 4)![..4]);

		device.Release(joints);
		device.Release(view);
		device.Release(texture);
		device.Release(pipeline);
	}

	[GpuTheory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void MeshChangedEachFrameAllocatesNothing(bool withJoints, bool withTargets)
	{
		using var h = Both(64, 64);
		// The largest is the third; every second one has no indices.
		Mesh[] shapes = [.. new[] { 30, 300, 3000, 6, 900 }.Select((sides, i) =>
		{
			var mesh = Mesh.RegularPolygon(16, sides);
			mesh.Colors = [.. Enumerable.Repeat(Vector4.One, sides)];
			mesh = i % 2 == 0 ? mesh : Expanded(mesh);
			if (withTargets)
				mesh.MorphTargets = [.. Enumerable.Range(0, i % 3 + 1).Select(_ => new MorphTarget { Positions = new Vector3[mesh.Positions.Length] })];
			return withJoints ? WithJoints(mesh) : mesh;
		})];
		var handle = MeshesOf(h).Add(shapes[0]);
		Spawn(h, false, handle, Transform.FromXY(-10, 0));
		Spawn(h, true, handle, Transform.FromXY(10, 0));
		var before = 0L;
		for (var i = 0; i < 200; i++)
		{
			if (i == 100)
				before = GC.GetAllocatedBytesForCurrentThread();
			MeshesOf(h).GetMut(handle) = shapes[i % shapes.Length];
			h.App.Update();
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Empty(h.Errors);
	}

	[Theory]
	[InlineData("mesh vertices")]
	[InlineData("mesh surfaces")]
	[InlineData("mesh joints")]
	public void RefusedBuffer(string label)
	{
		var device = new BlankDevice();
		using var h = Blank3d(device);
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var material = h.App.GetResource<Assets<StandardMaterial>>().Add(new());
		Handle<Mesh> Add()
		{
			var mesh = MeshesOf(h).Add(label == "mesh joints" ? WithJoints(OfSize(21_000)) : OfSize(21_000));
			h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
			return mesh;
		}
		Add();
		Frame(h, device);
		Assert.Equal(2, device.Draws); // the mesh, and the picture over the target

		// Twice as large as the first is too much; as large as the mesh is not.
		var asked = 0;
		device.Refuses = of => of == label && asked++ == 0;
		Add();
		Frame(h, device);
		Assert.Equal((2, 3), (asked, device.Draws));
		Assert.Equal(21_000 * (ulong)(label switch { "mesh vertices" => Vertex, "mesh surfaces" => Surface, _ => Joints }), Sizes(device, label)[1]);

		device.Refuses = of => of == label;
		var refused = Add();
		for (var i = 0; i < 2; i++)
			h.Frame();
		Assert.Equal(GpuMeshes.NameOf(refused), Assert.Single(h.Errors).Source);
		Assert.Empty(device.Mistakes);
		Assert.Equal((3, 2, 2), (device.Draws, Sizes(device, "mesh vertices").Length, Sizes(device, "mesh surfaces").Length));
	}

	/// <summary>The same triangles without indices.</summary>
	private static Mesh Expanded(Mesh mesh)
	{
		T[] Of<T>(T[] values) => [.. mesh.Indices!.Select(index => values[index])];
		return new() { Positions = Of(mesh.Positions), Normals = Of(mesh.Normals!), Uvs = Of(mesh.Uvs!), Colors = Of(mesh.Colors!) };
	}

	/// <summary>An app with a 2D camera in which a pixel is a unit, and a 3D one that sees the same area and draws over that.</summary>
	private static RenderHarness Both(int width, int height)
	{
		var h = new RenderHarness(width, height, plugins: app => app.AddPlugin(new PbrPlugin()));
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 50)).Set(new Camera3d()).Set(Tonemapping.None)
			.Set(new Projection { Kind = ProjectionKind.Orthographic, Near = 0, Far = 100, ScalingMode = ScalingMode.Fixed(width, height) })
			.Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = h.Target } });
		return h;
	}

	private static EntityView Spawn(RenderHarness h, bool is3d, Handle<Mesh> mesh, Transform at)
	{
		var entity = h.App.GetWorld().Entity().Set(at);
		if (is3d)
			entity.Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { Unlit = true }) });
		else
			entity.Set(new Mesh2d { Mesh = mesh }).Set(new MeshMaterial2d<ColorMaterial> { Material = h.App.GetResource<Assets<ColorMaterial>>().Add(new()) });
		return entity;
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void MeshWithoutIndices(bool is3d)
	{
		byte[] Draw(Func<Mesh, Mesh> change)
		{
			using var h = Both(64, 64);
			MeshesOf(h).Add(Mesh.Cuboid()); // so that no place is the first
			var mesh = Mesh.Cuboid(30, 30, 30);
			mesh.Colors = [.. mesh.Positions.Select((_, i) => new Vector4(i % 3 / 2f, i % 5 / 4f, i % 7 / 6f, 1))];
			Spawn(h, is3d, MeshesOf(h).Add(change(mesh)), new() { Rotation = Quaternion.CreateFromYawPitchRoll(0.5f, 0.5f, 0) });
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.NotEqual((0, 0, 0, 255), h.Pixel(32, 32));
			return h.Render.ReadImage(h.Target);
		}
		Assert.Equal(Draw(mesh => mesh), Draw(Expanded));
	}

	[GpuFact]
	public void ManyMeshesOfTwoKinds()
	{
		// Cells of 10 pixels: 2D on the left, 3D on the right.
		using var h = Both(200, 100);
		static Color ColorOf(int i, bool is3d) => Color.Srgb(i % 10 / 9f, i / 10 / 9f, is3d ? 1 : 0.5f);
		foreach (var i in Enumerable.Range(0, 100))
		{
			foreach (var is3d in new[] { false, true })
			{
				var mesh = Mesh.RegularPolygon(4, 4 + i);
				mesh.Colors = [.. Enumerable.Repeat(ColorOf(i, is3d).ToLinear(), mesh.Positions.Length)];
				Spawn(h, is3d, MeshesOf(h).Add(i % 3 == 0 ? Expanded(mesh) : mesh), Transform.FromXYZ(i % 10 * 10 + (is3d ? 5 : -95), 45 - i / 10 * 10, 0));
			}
		}
		h.Frame();
		Assert.Empty(h.Errors);
		for (var i = 0; i < 200; i++)
		{
			var (cell, is3d) = (i % 100, i >= 100);
			var (x, y) = (cell % 10 * 10 + (is3d ? 100 : 0), cell / 10 * 10);
			var (r, g, b, _) = h.Pixel(x + 5, y + 5);
			var (red, green, blue) = (cell % 10 * 255 / 9f, cell / 10 * 255 / 9f, is3d ? 255 : 127.5f);
			Assert.True(MathF.Abs(r - red) <= 1 && MathF.Abs(g - green) <= 1 && MathF.Abs(b - blue) <= 1, $"cell {i}: {(r, g, b)}");
			Assert.Equal((0, 0, 0, 255), h.Pixel(x, y));
		}
	}

	[GpuFact]
	public void MeshChangedEachFrame()
	{
		var blank = new BlankDevice();
		using var h = new RenderHarness();
		using var counted = new RenderHarness(device: blank);
		var random = new Random(3);
		var changed = new List<(RenderHarness App, Handle<Mesh> Mesh)>();
		foreach (var app in new[] { h, counted })
		{
			void Still(float x)
			{
				var mesh = Mesh.Rectangle(8, 8);
				mesh.Colors = [.. Enumerable.Repeat(new Vector4(1, 0, 0, 1), 4)];
				Spawn(app, false, MeshesOf(app).Add(mesh), Transform.FromXY(x, 0));
			}
			Still(-26);
			// Little room is left beside it, so that the one that changes needs a second buffer now and then.
			MeshesOf(app).Add(OfSize(27_000));
			changed.Add((app, MeshesOf(app).Add(Mesh.RegularPolygon(16, 3))));
			Spawn(app, false, changed[^1].Mesh, new());
			Still(26);
		}

		ulong bytes = 0;
		for (var frame = 1; frame <= 300; frame++)
		{
			var (sides, green, blue) = (random.Next(3, 3001), random.Next(2), random.Next(2));
			foreach (var (app, handle) in changed)
			{
				var mesh = Mesh.RegularPolygon(16, sides);
				mesh.Colors = [.. Enumerable.Repeat(new Vector4(0, green, blue, 1), sides)];
				MeshesOf(app).GetMut(handle) = mesh;
				app.Frame();
				Assert.Empty(app.Errors);
			}
			Assert.Empty(blank.Mistakes);
			// Even a triangle has all within half of its radius.
			foreach (var (x, y) in new[] { (32, 32), (26, 32), (37, 32), (32, 26), (32, 37) })
				Assert.Equal((0, green * 255, blue * 255, 255), h.Pixel(x, y));
			Assert.Equal(((255, 0, 0, 255), (255, 0, 0, 255)), (h.Pixel(6, 32), h.Pixel(58, 32)));
			var now = blank.Buffers.Aggregate(0ul, (sum, buffer) => sum + buffer.Size);
			if (frame == 150)
				bytes = now;
			else if (frame == 300)
				Assert.Equal(bytes, now);
		}
	}

	[GpuFact]
	public void DrawIndexedWithAPart()
	{
		RenderDevice device = RenderHarness.Device;
		var stage = new ShaderStage("test", null, """
			@vertex fn vertex(@location(0) position: vec2f) -> @builtin(position) vec4f { return vec4f(position, 0.0, 1.0); }
			@fragment fn fragment() -> @location(0) vec4f { return vec4f(1.0); }
			""", []);
		var pipeline = device.CreatePipeline("test", new(stage, stage, [], [new(8, false, [new(VertexFormat.Float32x2, 0, 0)])], TextureFormat.Rgba8Unorm, 1, BlendMode.Replace, CullMode.None, false, 0));
		var texture = device.CreateTexture("test", new(4, 4, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.CopySource));
		var view = device.CreateView("test", texture, new(TextureFormat.Rgba8Unorm));
		// The lower left half is of the vertices 4 to 6. All others are in the upper right corner.
		Vector2 corner = new(1, 1);
		Vector2[] vertices = [corner, corner, corner, corner, new(-1, 1), new(-1, -1), new(1, -1), corner, corner];
		uint[] indices = [3, 3, 3, 3, 3, 3, 0, 1, 2, 3, 3, 3];
		var (ofVertices, ofIndices) = (device.CreateBuffer("test", BufferUsage.Vertex, 72), device.CreateBuffer("test", BufferUsage.Index, 48));
		device.WriteBuffer(ofVertices, 0, MemoryMarshal.AsBytes(vertices.AsSpan()));
		device.WriteBuffer(ofIndices, 0, MemoryMarshal.AsBytes(indices.AsSpan()));

		device.BeginFrame();
		var pass = device.BeginPass("test", new(view, LoadOp.Clear, Vector4.UnitW));
		pass.SetPipeline(pipeline);
		pass.SetVertexBuffer(0, ofVertices);
		pass.SetIndexBuffer(ofIndices);
		pass.DrawIndexed(3, 1, 0, 6, 4);
		pass.End();
		Assert.True(device.SubmitFrame());
		var pixels = device.ReadTexture(texture, 4, 4)!;
		// Below the diagonal, and above it.
		Assert.Equal((255, 0), (pixels[(3 * 4 + 0) * 4], pixels[(0 * 4 + 3) * 4]));

		device.Release(ofIndices);
		device.Release(ofVertices);
		device.Release(view);
		device.Release(texture);
		device.Release(pipeline);
	}

	[Theory]
	[InlineData(-1, 0)]
	[InlineData(0, -1)]
	public void NegativePartOfADraw(int firstIndex, int baseVertex)
	{
		var b = new BlankDeviceTests.Bench();
		b.Ready().DrawIndexed(3, firstIndex: firstIndex, baseVertex: baseVertex);
		var errors = new List<(string Source, Exception Error)>();
		b.Device.Errors.Drain(errors);
		var (source, error) = Assert.Single(errors);
		Assert.Equal(("pass", "it was given a draw with a negative number"), (source, error.Message));
		Assert.Equal(0, b.Device.Draws);
	}
}
