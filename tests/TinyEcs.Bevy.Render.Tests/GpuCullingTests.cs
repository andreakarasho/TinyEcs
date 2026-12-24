using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The five steps on the GPU, against <see cref="CpuCulling"/>, and when the CPU does them.</summary>
public sealed class GpuCullingTests : IDisposable
{
	private const float NaN = float.NaN;

	private readonly record struct Draw(int Indices, int Instances, int FirstIndex, int BaseVertex, int FirstInstance);

	private RenderHarness? _h;
	private CullBuffers? _buffers;

	private RenderDevice Device => _h!.Render.Device;
	private GpuCulling Culling => _h!.Render.App.GetResource<GpuCulling>();
	private CullingSettings Settings => _h!.Render.App.GetResource<CullingSettings>();
	private CullBuffers Buffers => _buffers ??= new(Device);

	/// <summary>An app that has drawn a frame, so that its shaders are known.</summary>
	private void Start(RenderDevice? device = null, CullingMode mode = CullingMode.Always)
	{
		_h = new(plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		Settings.Mode = mode;
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	public void Dispose()
	{
		_buffers?.Dispose();
		_h?.Dispose();
	}

	/// <summary>With another mesh for each group.</summary>
	private static CullGroup[] GroupsOf(MeshTable table)
		=> [.. table.Groups.Select((group, i) => new CullGroup { First = group.First, Count = group.Count, Indices = 3 * i + 3, FirstIndex = 7 * i, BaseVertex = 1000 - i })];

	/// <summary>What a frame does with it. False when the CPU has to.</summary>
	private bool Cull(MeshTable table, List<CullView> views, int cameras, params (int First, int Count)[] changes)
	{
		if (!Culling.TryBegin(Buffers, table, views.Count, cameras))
			return false;
		Buffers.UploadWorlds(table, changes);
		Buffers.UploadBounds(table, changes);
		if (cameras > 0)
			Buffers.UploadBefore(table, changes);
		Buffers.UploadViews(views, GroupsOf(table));
		Run();
		return true;
	}

	private void Run()
	{
		Device.BeginFrame();
		Culling.Run();
		Assert.True(Device.SubmitFrame());
	}

	private T[] Read<T>(BufferId buffer, int count) where T : unmanaged => MemoryMarshal.Cast<byte, T>(BufferProbe.Read(Device, buffer, count * Unsafe.SizeOf<T>())).ToArray();

	private static bool AreSame(in MeshInstance a, in MeshInstance b) => MemoryMarshal.AsBytes(new ReadOnlySpan<MeshInstance>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<MeshInstance>(in b)));

	/// <summary>Whether a thing is outside of a view, but by less than what floats are good for at numbers of its size.</summary>
	private static bool IsAtAnEdge(in MeshCullingTests.Eye eye, in MeshCullingTests.Thing thing)
	{
		var world = thing.World;
		var size = 1e-4 * ((double)eye.Position.Length() + world.Translation.Length() + thing.Box.Center.Length() * 10 + thing.Box.HalfExtents.Length() * 10);
		var isOutside = false;
		foreach (var plane in eye.Frustum.Planes)
		{
			var (distance, reach) = MeshCullingTests.Distance(plane, thing.Box, world);
			if (distance + reach < -size)
				return false;
			isOutside |= distance + reach < 0;
		}
		if (eye.Range is not { } range)
			return isOutside;
		var beyond = Beyond(eye.Position, thing.Box, world) - range;
		return beyond <= size && (isOutside || beyond > 0);
	}

	/// <summary><see cref="Aabb.IsWithin"/> in doubles: how far the box around a box, that is not turned, is from a point.</summary>
	private static double Beyond(Vector3 point, in Aabb box, in Matrix4x4 m)
	{
		var sum = 0.0;
		for (var i = 0; i < 3; i++)
		{
			var center = (double)m[0, i] * box.Center.X + (double)m[1, i] * box.Center.Y + (double)m[2, i] * box.Center.Z + m[3, i];
			var half = Math.Abs((double)m[0, i] * box.HalfExtents.X) + Math.Abs((double)m[1, i] * box.HalfExtents.Y) + Math.Abs((double)m[2, i] * box.HalfExtents.Z);
			var beyond = Math.Max(Math.Abs(center - point[i]) - half, 0);
			sum += beyond * beyond;
		}
		return Math.Sqrt(sum);
	}

	/// <summary>Compares what is on the GPU with the formula in C#, which <see cref="MeshCullingTests"/> compares with a loop. Gives how many were seen, and how many by one of the two alone.</summary>
	private (int Seen, int Different) Check(MeshTable table, List<MeshCullingTests.Eye> eyes, Dictionary<int, MeshCullingTests.Thing> things, int cameras)
	{
		var results = Read<MeshInstance>(Buffers.Results, eyes.Count * table.Count);
		var before = cameras > 0 ? Read<MeshInstance>(Buffers.Before, cameras * table.Count) : [];
		var draws = Read<Draw>(Buffers.Draws, eyes.Count * table.Groups.Count);
		var groups = GroupsOf(table);
		var (seen, different) = (0, 0);
		for (var view = 0; view < eyes.Count; view++)
		{
			var at = view * table.Count;
			for (var group = 0; group < groups.Length; group++)
			{
				var first = at;
				for (var i = groups[group].First; i < groups[group].First + groups[group].Count; i++)
				{
					// No two things are in the same place: the next one is this, or this is missing.
					var isThere = at < (view + 1) * table.Count && at - first < draws[view * groups.Length + group].Instances && AreSame(results[at], table.Worlds[i]);
					if (isThere != eyes[view].View.Sees(table.Worlds[i], table.Bounds[i]))
					{
						different++;
						Assert.True(things.TryGetValue(i, out var thing) && IsAtAnEdge(eyes[view], thing), $"view {view}, thing {i}: {(isThere ? "one too many" : "it is missing")}");
					}
					if (!isThere)
						continue;
					if (view < cameras)
						Assert.True(AreSame(before[at], table.Before[i]), $"view {view}, thing {i}: it was elsewhere");
					at++;
					seen++;
				}
				Assert.Equal(new(groups[group].Indices, at - first, groups[group].FirstIndex, groups[group].BaseVertex, first), draws[view * groups.Length + group]);
			}
		}
		return (seen, different);
	}

	[GpuFact]
	public void ResultsAreThoseOfTheCpu()
	{
		Start();
		var make = new MeshCullingTests();
		var random = new Random(2);
		var (seen, different) = (0, 0);
		// The same buffers for all: what one table leaves behind must not show in the next. Those of MeshCullingTests.ResultsAreThoseOfALoop, and one that is larger than a block.
		foreach (var (count, groups, views) in new[] { (20_000, 3000, 5), (1, 1, 1), (31, 3, 60), (32, 1, 2), (33, 40, 4), (8192, 1, 3), (8193, 7, 2), (20_000, 1, 1), (8193, 3000, 60), (70_000, 65, 3) })
		{
			var table = make.Table(count, groups);
			List<MeshCullingTests.Eye> eyes = [.. Enumerable.Range(0, views).Select(_ => make.AnyEye())];
			List<CullView> all = [.. eyes.Select(eye => eye.View)];
			// Some that touch the planes and the range of a view, and some that are no numbers.
			Dictionary<int, MeshCullingTests.Thing> things = [];
			for (var i = 0; i < count; i++)
			{
				if (random.Next(3) == 0)
				{
					var thing = make.AnyThing(eyes[random.Next(views)]);
					if (random.Next(20) == 0)
						thing = thing with { World = Matrix4x4.CreateTranslation(NaN, float.PositiveInfinity, i) };
					else if (random.Next(3) == 0)
					{
						// Made far away from its origin and put where the others are: rounding takes metres of its place, and only its own slack makes up for that.
						var box = thing.Box;
						box.Center = Vector3.Normalize(new(random.NextSingle() + 0.1f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f)) * MathF.Pow(10, 6 + random.NextSingle() * 3);
						var world = thing.World;
						world.Translation -= Vector3.TransformNormal(box.Center, world);
						thing = thing with { Box = box, World = world };
					}
					else if (random.Next(20) == 0)
						thing = thing with { Box = new() { Center = new(3e38f), HalfExtents = new(i) } };
					things[i] = thing;
					table.Worlds[i] = new(thing.World);
					table.Bounds[i] = thing.Bounds((int)(table.Bounds[i].Group & (CullBounds.Blends - 1)));
				}
			}
			foreach (var cameras in new[] { 0, Math.Min(views, 2), views })
			{
				Assert.True(Cull(table, all, cameras, (0, count)));
				var (some, others) = Check(table, eyes, things, cameras);
				(seen, different) = (seen + some, different + others);
			}
			// No camera has a prepass.
			table.Before = [];
			Assert.True(Cull(table, all, 0));
			Check(table, eyes, things, 0);
		}
		// Else nothing was tested, or the two are not the same formula.
		Assert.InRange(seen, 100_000, int.MaxValue);
		Assert.InRange(different, 0, seen / 1000);
		_h!.Frame();
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void SeveralTablesInOnePass()
	{
		Start();
		var make = new MeshCullingTests();
		List<MeshCullingTests.Eye> eyes = [make.AnyEye(), make.AnyEye(), make.AnyEye()];
		List<CullView> views = [.. eyes.Select(eye => eye.View)];
		(MeshTable Table, CullBuffers Buffers)[] all = [.. new[] { 5000, 40, 9000 }.Select(count => (make.Table(count, 12), new CullBuffers(Device)))];
		foreach (var (table, buffers) in all)
		{
			Assert.True(Culling.TryBegin(buffers, table, 3, 1));
			buffers.UploadWorlds(table, []);
			buffers.UploadBounds(table, []);
			buffers.UploadBefore(table, []);
			buffers.UploadViews(views, GroupsOf(table));
		}
		Run();
		foreach (var (table, buffers) in all)
		{
			_buffers = buffers;
			Assert.NotEqual(0, Check(table, eyes, [], 1).Seen);
			buffers.Dispose();
		}
	}

	/// <summary>Some things in two groups, of which nothing is read.</summary>
	private static MeshTable Some(int count)
	{
		MeshTable table = new() { Count = count, Worlds = new MeshInstance[count], Before = new MeshInstance[count], Bounds = new CullBounds[count] };
		for (var i = 0; i < count; i++)
			(table.Worlds[i].Origin.X, table.Before[i].Origin.X, table.Bounds[i].Center.X) = (i, i + 0.5f, -i);
		if (count > 0)
			table.Groups.AddRange([new() { Count = 1 }, new() { First = 1, Count = count - 1 }]);
		return table;
	}

	[Fact]
	public void WhoCulls()
	{
		var device = new BlankDevice();
		Start(device, CullingMode.Auto);
		Assert.Equal((1000, 256ul << 20), (Settings.FewThings, Settings.MostResults));
		void Expect(bool gpu, int things, int views = 1, int cameras = 0)
		{
			device.Passes.Clear();
			Assert.Equal(gpu, Cull(Some(things), [.. new CullView[views]], cameras));
			if (!gpu)
				Run();
			Assert.Equal(gpu ? ["mesh culling"] : [], device.Passes);
		}
		Expect(false, 999);
		Expect(true, 1000);
		Settings.Mode = CullingMode.Never;
		Expect(false, 1000);
		Settings.Mode = CullingMode.Always;
		Expect(true, 1);
		// Nothing to find.
		Expect(false, 0);
		Expect(false, 1000, views: 0);

		// Three views of 1,000 things, 48 bytes each; for the first two also those of the last frame.
		Settings.MostResults = 5 * 48_000;
		Expect(true, 1000, views: 3, cameras: 2);
		Settings.MostResults--;
		Expect(false, 1000, views: 3, cameras: 2);
		Expect(true, 1000, views: 3, cameras: 1);
		Settings.MostResults = 3 * 48_000 - 1;
		Expect(false, 1000, views: 3);
		Settings.MostResults = ulong.MaxValue;
		device.LargestBuffer = 3 * 48_000;
		Expect(true, 1000, views: 3, cameras: 3);
		device.LargestBuffer--;
		Expect(false, 1000, views: 3);
		device.LargestBuffer = ulong.MaxValue;
		// More workgroups than a GPU takes at once.
		Expect(true, 1, views: 65_535);
		Expect(false, 1, views: 65_536);

		Assert.Empty(_h!.Errors);
		Assert.Empty(device.Mistakes);
		Assert.Equal(0, device.Errors.Count);
	}

	[Theory]
	[InlineData(false, true)]
	[InlineData(true, false)]
	public void WithoutIndirectDrawsTheCpuCulls(bool hasCompute, bool hasIndirect)
	{
		var device = new BlankDevice { HasCompute = hasCompute, HasIndirect = hasIndirect };
		Start(device);
		Assert.False(Cull(Some(5000), [default], 0));
		_h!.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(device.Mistakes);
		Assert.DoesNotContain(device.Live, label => label.StartsWith("mesh culling") || label.StartsWith("cull"));
	}

	[Theory]
	[InlineData("culling worlds")]
	[InlineData("culling worlds before")]
	[InlineData("culling bounds")]
	[InlineData("culling groups")]
	[InlineData("culling views")]
	[InlineData("culling bits")]
	[InlineData("culling ranks")]
	[InlineData("culling sums")]
	[InlineData("culled meshes")]
	[InlineData("culled meshes before")]
	[InlineData("culled draws")]
	[InlineData("mesh culling group")]
	public void RefusedBuffer(string label)
	{
		var device = new BlankDevice();
		Start(device);
		var (table, other) = (Some(100), new CullBuffers(device));
		Assert.True(Culling.TryBegin(other, table, 1, 0));
		device.Refuses = asked => asked == label;
		Assert.False(Culling.TryBegin(Buffers, table, 1, 0));
		device.Refuses = null;
		// Another that had begun goes on in this frame, and then not again. Nobody asks a second time.
		other.UploadWorlds(table, []);
		other.UploadBounds(table, []);
		other.UploadViews([default], GroupsOf(table));
		Run();
		Assert.Equal(["mesh culling"], device.Passes);
		for (var i = 0; i < 3; i++)
		{
			Assert.False(Culling.TryBegin(Buffers, table, 1, 0));
			Assert.False(Culling.TryBegin(other, table, 1, 0));
			_h!.Frame();
		}
		Assert.Equal(label, Assert.Single(_h!.Errors).Source);
		Assert.Empty(device.Mistakes);
		Assert.DoesNotContain(device.Live, live => live.StartsWith("cull") || live == "mesh culling group");
	}

	// More than it needs, for later: when the GPU has no room for that, it is no error.
	[Fact]
	public void RoomThatIsRefusedIsAskedForAgainWithoutMore()
	{
		var device = new BlankDevice();
		Start(device);
		Assert.True(Cull(Some(100), [default], 0));
		var asked = 0;
		device.Refuses = label => label == "culled meshes" && ++asked == 1;
		Assert.True(Cull(Some(101), [default], 0));
		Assert.Equal(2, asked);
		Assert.Equal(101ul * 48, device.Buffers.Single(buffer => buffer.Label == "culled meshes").Size);
		Assert.Equal(200ul * 48, device.Buffers.Single(buffer => buffer.Label == "culling worlds").Size);
		_h!.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(device.Mistakes);
	}

	// Buffers that grow by doubling, and never shrink, would take up to twice as much. At most 5,500 instances here, for both together.
	[Fact]
	public void ResultsStayWithinTheirLimit()
	{
		var device = new BlankDevice();
		Start(device);
		const int Most = 5500;
		Settings.MostResults = Most * 48;
		void Expect(int things, int views, int cameras, int results, int before)
		{
			Assert.True(Cull(Some(things), [.. new CullView[views]], cameras));
			int Room(string label) => (int)(device.Buffers.Single(buffer => buffer.Label == label).Size / 48);
			Assert.Equal((results, before), (Room("culled meshes"), Room("culled meshes before")));
			Assert.InRange(results + before, 0, Most);
		}
		// One stands for none.
		Expect(1000, 1, 0, 1000, 1);
		Expect(1001, 1, 1, 2000, 1001);
		// Twice as many as they had is more than their half.
		Expect(2700, 1, 1, 2750, 2700);
		Expect(2750, 1, 1, 2750, 2750);
		// What one has more than it needs is what the other needs.
		Expect(5499, 1, 0, 5499, 1);
		Expect(2000, 1, 1, 2000, 2000);
		// The same again: nothing is made anew.
		device.Calls.Clear();
		Expect(2000, 1, 1, 2000, 2000);
		Assert.DoesNotContain("MakeBuffer", device.Calls);
		Settings.MostResults--;
		Expect(2749, 1, 1, 2749, 2749);
		Assert.Empty(device.Mistakes);
	}

	// Room that one of the two takes is not there for the other: near the limit both would be made anew again and again.
	[Fact]
	public void GrowingTableSettles()
	{
		var device = new BlankDevice();
		Start(device);
		const int Things = 1000, Views = 5;
		Settings.MostResults = Things * (Views + 1) * 48;
		HashSet<BufferId> made = [];
		for (var things = 1; things <= Things; things++)
		{
			Assert.True(Cull(Some(things), [.. new CullView[Views]], 1));
			made.Add(Buffers.Results);
		}
		// The first, and one for each time that they had to double.
		Assert.InRange(made.Count, 1, 1 + (int)Math.Ceiling(Math.Log2(Things)));
		Assert.Empty(device.Mistakes);
	}

	[GpuTheory]
	[InlineData("mark")]
	[InlineData("rank")]
	[InlineData("sum")]
	[InlineData("write")]
	[InlineData("draws")]
	public void RefusedPipeline(string step)
	{
		Start();
		var name = "tinyecs::mesh_culling_" + step;
		var handle = Enumerable.Range(0, _h!.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(handle => _h.Shaders.TryGet(handle, out var shader) && shader.ImportName == name);
		_h.Shaders.GetMut(handle).Source += "this is no WGSL";
		_h.Frame();
		for (var i = 0; i < 3; i++)
		{
			Assert.False(Cull(Some(100), [default], 0));
			_h.Frame();
		}
		Assert.Contains(name, Assert.Single(_h.Errors).Source);
	}

	[Fact]
	public void OnlyWhatChangedIsSent()
	{
		var device = new BlankDevice { KeepsData = true };
		Start(device);
		void Expect(MeshTable table)
		{
			byte[] Sent(string label) => device.Data.Single(buffer => buffer.Label == label).Data;
			Assert.True(MemoryMarshal.AsBytes(table.Worlds.AsSpan()).SequenceEqual(Sent("culling worlds")));
			Assert.True(MemoryMarshal.AsBytes(table.Bounds.AsSpan()).SequenceEqual(Sent("culling bounds")));
			Assert.True(MemoryMarshal.AsBytes(table.Before.AsSpan()).SequenceEqual(Sent("culling worlds before")));
			Assert.True(MemoryMarshal.AsBytes(GroupsOf(table).AsSpan()).SequenceEqual(Sent("culling groups")));
		}
		int Writes() => device.Calls.Count(call => call == "Write");

		// All of it into new buffers, whatever is said to have changed.
		var table = Some(300);
		Assert.True(Cull(table, [default], 1, (5, 1)));
		Expect(table);

		foreach (var i in new[] { 0, 70, 71, 299 })
			(table.Worlds[i].XAxis.X, table.Before[i].YAxis.Y, table.Bounds[i].Layers) = (i + 1, i + 2, (uint)i + 3);
		device.Calls.Clear();
		Assert.True(Cull(table, [default], 1, (0, 1), (70, 2), (299, 1)));
		Expect(table);
		Assert.Equal(3 * 3 + 1, Writes());

		// At rest: the views alone. Then other groups.
		device.Calls.Clear();
		Assert.True(Cull(table, [default], 1));
		Assert.Equal(1, Writes());
		table.Groups[1] = new() { First = 1, Count = 200 };
		Assert.True(Cull(table, [default], 1));
		Assert.Equal(3, Writes());
		Expect(table);

		// They grew.
		table = Some(500);
		Assert.True(Cull(table, [default], 1));
		Expect(table);
		// The same again, into others.
		Buffers.Dispose();
		Assert.True(Cull(table, [default], 1));
		Expect(table);
		// Fewer groups than before, and then those that there were: the new buffer does not have them.
		MeshTable Of(int groups)
		{
			var table = Some(400);
			table.Groups.Clear();
			for (var i = 0; i < groups; i++)
				table.Groups.Add(new() { First = i * 100, Count = 100 });
			return table;
		}
		Assert.True(Cull(Of(4), [default], 1));
		Buffers.Dispose();
		for (var groups = 1; groups <= 4; groups++)
		{
			Assert.True(Cull(Of(groups), [default], 1));
			Expect(Of(groups));
		}
		Assert.Empty(device.Mistakes);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void WarmPassAllocatesNothing(bool isMoving)
	{
		Start();
		var make = new MeshCullingTests();
		var table = make.Table(5000, 50);
		List<CullView> views = [make.AnyEye().View, make.AnyEye().View];
		var groups = GroupsOf(table);
		void Frames(int count)
		{
			for (var i = 0; i < count; i++)
			{
				Culling.TryBegin(Buffers, table, 2, 1);
				ReadOnlySpan<(int, int)> changes = isMoving ? [(0, 64), (640, 128)] : [];
				Buffers.UploadWorlds(table, changes);
				Buffers.UploadBounds(table, changes);
				Buffers.UploadBefore(table, changes);
				Buffers.UploadViews(views, groups);
				Device.BeginFrame();
				Culling.Run();
				Device.SubmitFrame();
			}
		}
		Frames(50);
		var bytes = GC.GetAllocatedBytesForCurrentThread();
		Frames(100);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - bytes);
	}

	[Fact]
	public void EverythingIsReleased()
	{
		var device = new BlankDevice();
		Start(device);
		var before = device.Live.Where(label => !label.StartsWith("pipeline of")).Order().ToArray();
		Assert.True(Cull(Some(100), [default], 1));
		Assert.True(Cull(Some(5000), [default, default], 2));
		Buffers.Dispose();
		Assert.Equal(before, device.Live.Where(label => !label.StartsWith("pipeline of")).Order());
		_h!.Dispose();
		Assert.Empty(device.Live);
		Assert.Empty(device.Mistakes);
	}
}
