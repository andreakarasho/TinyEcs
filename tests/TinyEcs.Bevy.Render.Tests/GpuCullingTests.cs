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
	private bool Cull(MeshTable table, List<CullView> views, int cameras, params (int First, int Count)[] changes) => Cull(table, views, cameras, [], changes);

	private bool Cull(MeshTable table, List<CullView> views, int cameras, List<Vector4> eyes, params (int First, int Count)[] changes)
	{
		if (!Culling.TryBegin(Buffers, table, views.Count, cameras))
			return false;
		Buffers.UploadWorlds(table, changes);
		Buffers.UploadBounds(table, changes);
		if (cameras > 0)
			Buffers.UploadBefore(table, changes);
		Buffers.UploadViews(views, GroupsOf(table));
		Assert.Equal(table.Ranges.Count > 0, Buffers.HasRanges);
		if (Buffers.HasRanges)
			Buffers.UploadRanges(CollectionsMarshal.AsSpan(table.Ranges), CollectionsMarshal.AsSpan(eyes));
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
	public void RangesAreThoseOfTheCpu()
	{
		Start();
		var make = new MeshCullingTests();
		var random = new Random(4);
		var app = new App(new World(), new SequentialSystemExecutor());
		var culling = new CpuCulling();
		var (instances, before) = (new GpuBuffer<MeshInstance>("instances", BufferUsage.Vertex), new GpuBuffer<MeshInstance>("before", BufferUsage.Vertex));
		var (some, none) = (0, 0);
		// In the same buffers: with ranges, without any, and with them again.
		foreach (var (count, groups, views) in new[] { (20_000, 300, 4), (500, 1, 2), (500, 3, 0), (500, 3, 3), (70, 40, 5) })
		{
			var table = make.Table(count, groups);
			List<MeshCullingTests.Eye> eyes = [.. Enumerable.Range(0, Math.Max(views, 1)).Select(_ => make.AnyEye())];
			List<CullView> all = [.. eyes.Select(eye => eye.View)];
			// One of them has none.
			List<Vector4> from = [.. eyes.Select((eye, i) => new Vector4(eye.Position, i == 1 ? 0 : 1))];
			for (var i = 0; i < groups && views > 0; i++)
			{
				var (start, end) = (random.NextSingle() * 40, random.Next(8) == 0 ? 1e18f : random.NextSingle() * 80);
				table.Ranges.Add(new(start, start + 1, end - 1, end));
			}
			for (var i = 0; i < count && views > 0; i++)
				table.Bounds[i].Group |= random.Next(3) switch { 0 => 0, 1 => CullBounds.Ranged, _ => CullBounds.Ranged | CullBounds.RangedByBox };
			Assert.True(Cull(table, all, 0, from, (0, count)));
			culling.Run(app, table, all, 0, instances, before, from);
			var results = Read<MeshInstance>(Buffers.Results, eyes.Count * count);
			var draws = Read<Draw>(Buffers.Draws, eyes.Count * groups);
			for (var view = 0; view < eyes.Count; view++)
			{
				List<MeshInstance> expected = [], found = [];
				for (var group = 0; group < groups; group++)
				{
					var (first, number) = culling.Drawn(view, group);
					var draw = draws[view * groups + group];
					Assert.Equal(number, draw.Instances);
					expected.AddRange(instances.Items.Slice(first, number));
					found.AddRange(results.AsSpan(draw.FirstInstance, draw.Instances));
				}
				Assert.True(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(expected)).SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(found))));
				some += expected.Count;
				// And against a plain formula.
				var at = 0;
				for (var i = 0; i < count; i++)
				{
					var (world, bounds) = (table.Worlds[i], table.Bounds[i]);
					var isSeen = eyes[view].View.Sees(world, bounds);
					if (isSeen && (bounds.Group & CullBounds.Ranged) != 0)
					{
						var range = table.Ranges[(int)(bounds.Group & CullBounds.Number)];
						var away = Vector3.Distance(eyes[view].Position, (bounds.Group & CullBounds.RangedByBox) != 0 ? world.Transform(bounds.Center) : world.Origin);
						isSeen = view != 1 && new VisibilityRange { StartMargin = new(range.X, range.Y), EndMargin = new(range.Z, range.W) }.IsVisibleAtAll(away);
						none += isSeen ? 0 : 1;
					}
					if (isSeen)
						Assert.True(AreSame(expected[at++], world));
				}
				Assert.Equal(expected.Count, at);
			}
		}
		Assert.InRange(some, 3000, int.MaxValue);
		Assert.InRange(none, 1000, int.MaxValue);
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
		Assert.Equal((5000, 25, 256ul << 20), (Settings.FewThings, Settings.ThingsPerCall, Settings.MostResults));
		void Expect(bool gpu, int things, int views = 1, int cameras = 0)
		{
			device.Passes.Clear();
			Assert.Equal(gpu, Cull(Some(things), [.. new CullView[views]], cameras));
			if (!gpu)
				Run();
			Assert.Equal(gpu ? ["mesh culling"] : [], device.Passes);
		}
		Expect(false, 4999);
		Expect(true, 5000);
		Settings.FewThings = 1000;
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
	[InlineData("culling ranges")]
	[InlineData("mesh culling group")]
	public void RefusedBuffer(string label)
	{
		var device = new BlankDevice();
		Start(device);
		var (table, other) = (Some(100), new CullBuffers(device));
		table.Ranges.AddRange(Enumerable.Repeat(new Vector4(0, 0, 9, 9), table.Groups.Count));
		Assert.True(Culling.TryBegin(other, table, 1, 0));
		device.Refuses = asked => asked == label;
		Assert.False(Culling.TryBegin(Buffers, table, 1, 0));
		device.Refuses = null;
		// Another that had begun goes on in this frame, and then not again. Nobody asks a second time.
		other.UploadWorlds(table, []);
		other.UploadBounds(table, []);
		other.UploadViews([default], GroupsOf(table));
		other.UploadRanges(CollectionsMarshal.AsSpan(table.Ranges), [default]);
		Run();
		Assert.Equal(["mesh culling"], device.Passes);
		for (var i = 0; i < 3; i++)
		{
			Assert.False(Culling.TryBegin(Buffers, table, 1, 0));
			Assert.False(Culling.TryBegin(other, table, 1, 0));
			_h!.Frame();
		}
		Assert.Equal([label, "mesh culling"], _h!.Errors.Select(error => error.Source));
		Assert.Equal("The GPU refused a buffer: the CPU culls from now on.", _h.Errors[1].Error.Message);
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

	private static Handle<Shader> ShaderOf(RenderHarness h, string name)
		=> Enumerable.Range(0, h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(handle => h.Shaders.TryGet(handle, out var shader) && shader.ImportName == name);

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
		_h!.Shaders.GetMut(ShaderOf(_h, name)).Source += "this is no WGSL";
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

	private static bool IsOnGpu(RenderHarness h) => h.Render.App.GetResource<Mesh3dDrawer<StandardMaterial>>().IsOnGpu;

	private static void Drop(RenderHarness h) => h.Render.Device.AddMistake("test", "dropped");

	/// <summary>
	/// Plays the same twice, once with the CPU culling and once in another way, and compares each picture byte by byte. A play calls what it is given for each frame, with whether that is dropped.
	/// Gives who culled in each frame the second time.
	/// </summary>
	private static List<bool> SameBothWays(Func<RenderHarness> create, Action<RenderHarness, Action<bool>> play, CullingMode mode = CullingMode.Always)
	{
		List<byte[]> pictures = [];
		List<bool> onGpu = [];
		foreach (var way in new[] { CullingMode.Never, mode })
		{
			using var h = create();
			var settings = h.Render.App.GetResource<CullingSettings>();
			(settings.Mode, settings.FewThings, settings.ThingsPerCall) = (way, 1000, 1);
			var isDropped = false;
			h.Render.App.AddSystem(() =>
			{
				if (isDropped)
					Drop(h);
			}).InStage(RenderSteps.Queue).Build();
			var frame = 0;
			play(h, drops =>
			{
				isDropped = drops;
				var sent = h.GpuImages.FramesSent;
				h.Frame();
				h.Errors.RemoveAll(error => drops && error.Source == "test");
				Assert.Empty(h.Errors);
				Assert.Equal(sent + (drops ? 0u : 1), h.GpuImages.FramesSent);
				if (h.Render.Device is BlankDevice device)
					Assert.Empty(device.Mistakes);
				var picture = h.Render.ReadImage(h.Target);
				if (way == CullingMode.Never)
				{
					Assert.False(IsOnGpu(h));
					pictures.Add(picture);
				}
				else
				{
					onGpu.Add(IsOnGpu(h));
					Assert.True(pictures[frame].AsSpan().SequenceEqual(picture), $"frame {frame}: {pictures[frame].Zip(picture).Count(pair => pair.First != pair.Second)} bytes are others");
				}
				frame++;
			});
			Assert.Equal(pictures.Count, frame);
		}
		return onGpu;
	}

	// Otherwise the comparison would say nothing.
	private static void AssertAll(bool isOnGpu, List<bool> frames) => Assert.DoesNotContain(!isOnGpu, frames);

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SamePictureBothWays(bool hasMore)
	{
		AssertAll(true, SameBothWays(() => WholeScene.Create(), (h, frame) =>
		{
			var world = h.App.GetWorld();
			EntityView Camera(int order, Vector3 at, Viewport viewport) => world.Entity().Set(new Transform { Translation = at }.LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new Camera3d())
				.Set(new Camera { Order = order, Viewport = viewport, ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
			EntityView? blurred = null;
			if (hasMore)
			{
				var mirrored = Camera(10, new(4, 2, 4), new() { X = 0, Y = 40, Width = 70, Height = 40 });
				mirrored.Get<Transform>().Scale = new(-1, 1, 1);
				blurred = Camera(11, new(-4, 3, 2), new() { X = 0, Y = 80, Width = 50, Height = 48 });
				Camera(12, new(0, 5, 5), new() { X = 50, Y = 80, Width = 78, Height = 48 }).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(6) });
			}
			// See Pile.
			List<ulong> cameras = [];
			foreach (var (camera, _) in world.Query<Data<Camera3d>>())
				cameras.Add(camera.Ref);
			foreach (var camera in cameras)
				world.Entity(camera).Set(Msaa.Off);
			for (var i = 0; i < 10; i++)
			{
				foreach (var (_, transform) in world.Query<Data<Transform>>())
					transform.Ref.Translation.X += i < 5 ? 0.15f : -0.1f;
				if (blurred is { } camera && i % 3 == 1)
					camera.Set(new MotionBlur());
				if (blurred is { } same && i % 3 == 0 && i > 0)
					same.Unset<MotionBlur>();
				frame(false);
			}
		}));
	}

	private struct AllFields : IMaterial<AllFields>
	{
		public float Unused;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Unused);
	}

	/// <summary>Some of each kind of mesh, and a camera with an effect in front of them.</summary>
	private static RenderHarness Pile(int count, RenderDevice? device = null)
	{
		var h = new RenderHarness(96, 96, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device, executor: new ThreadedSystemExecutor(2));
		h.App.FewThings = 1;
		h.App.AddPlugin(new MaterialPlugin<AllFields>
		{
			VertexShader = h.Shaders.Add(new() { ImportName = "test::all_fields", Source = """
				#import tinyecs::mesh3d
				@vertex fn vertex(in: VertexInput, @builtin(vertex_index) i: u32) -> VertexOutput {
					var out = mesh3d_vertex(in);
					let place = in.x_axis * 0.1 + in.y_axis * 0.3 + in.z_axis * 0.7 + in.origin;
					out.color = vec4f(fract(f32(i) * 0.37), fract(dot(place, vec3f(0.3, 0.7, 0.2)) + in.uv.x * 0.2 + in.uv.y * 0.1), fract(dot(in.normal, vec3f(0.1, 0.2, 0.3)) + dot(in.tangent, vec4f(0.3, 0.1, 0.2, 0.05)) + in.color.g * 0.3), 1);
				#ifdef PREPASS
					out.previous_world_position += vec4f((in.previous_origin - in.origin) * 2 + (in.previous_x_axis - in.x_axis) + (in.previous_y_axis - in.y_axis) + (in.previous_z_axis - in.z_axis) + vec3f(f32(i % 3) * 0.1), 0);
				#endif
					return out;
				}
				""" }),
			FragmentShader = h.Shaders.Add(new() { ImportName = "test::its_colour", Source = """
				#import tinyecs::mesh3d
				@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return apply_alpha_mode(in.color); }
				""" }),
		});
		// With several samples for a pixel two runs that are alike may differ on DX12, whoever culls: in a few pixels at an edge.
		h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 14)).Set(new Camera3d()).Set(Msaa.Off).Set(new MotionBlur { ShutterAngle = 1 })
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		for (var i = 0; i < count; i++)
			AddTo(h, i);
		return h;
	}

	// Meshes 0 to 3, and standard materials 0 to 4 as they are after the first call.
	private static EntityView AddTo(RenderHarness h, int i)
	{
		var (meshes, materials, all) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>(), h.App.GetResource<Assets<AllFields>>());
		if (all.Count == 0)
		{
			foreach (var mesh in new[] { Mesh.Cuboid(), Mesh.Sphere(0.6f, 2), Mesh.Torus(0.3f, 0.6f), Mesh.Cuboid(0.4f, 1.5f, 0.4f) })
			{
				mesh.GenerateTangents();
				meshes.Add(mesh);
			}
			foreach (var material in new StandardMaterial[] { Color.Srgb(1, 0.3f, 0.2f), Color.Srgb(0.2f, 1, 0.3f), new() { AlphaMode = AlphaMode.Mask(0.5f), Unlit = true }, new() { BaseColor = Color.Srgb(0.2f, 0.3f, 1, 0.5f), AlphaMode = AlphaMode.Blend }, new() { CullMode = CullMode.None, Unlit = true } })
				materials.Add(material);
			all.Add(new());
		}
		var random = new Random(i);
		float Any(float most) => (random.NextSingle() * 2 - 1) * most;
		var at = Transform.FromXYZ(Any(8), Any(8), Any(8));
		(at.Rotation, at.Scale) = (Quaternion.CreateFromYawPitchRoll(Any(3), Any(3), 0), i % 5 == 0 ? new(-0.5f, 0.5f, 0.5f) : new(0.5f + Any(0.3f)));
		var thing = h.App.GetWorld().Entity().Set(at).Set(new Mesh3d { Mesh = new((uint)(i % 4), 1) });
		if (i % 9 == 0)
			thing.Set(new MeshMaterial3d<AllFields> { Material = new(0, 1) });
		else
			thing.Set(new MeshMaterial3d<StandardMaterial> { Material = new((uint)(i % 5), 1) });
		if (i % 7 == 0)
			thing.Set<NotShadowReceiver>();
		if (i % 11 == 0)
			thing.Set<NotShadowCaster>();
		return thing;
	}

	[GpuFact]
	public void EveryFieldOfVertexInput()
	{
		HashSet<string> pictures = [];
		AssertAll(true, SameBothWays(() => Pile(2), (h, frame) =>
		{
			var world = h.App.GetWorld();
			// Beside the two that make the assets, and are in a list of each type.
			var things = Enumerable.Range(1, 40).Select(i =>
			{
				var thing = AddTo(h, i * 9);
				thing.Get<Mesh3d>().Mesh = new((uint)i % 4, 1);
				return thing;
			}).ToArray();
			for (var i = 0; i < 6; i++)
			{
				foreach (var thing in things)
				{
					ref var at = ref thing.Get<Transform>();
					at.Translation += new Vector3(0.3f, i % 2 * 0.2f, 0);
					at.Rotation *= Quaternion.CreateFromYawPitchRoll(0.1f, 0.05f, 0);
				}
				frame(false);
				pictures.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(h.Render.ReadImage(h.Target))));
			}
		}));
		Assert.Equal(6, pictures.Count);
	}

	[GpuTheory]
	[InlineData(1)]
	[InlineData(2)]
	public void ViewsComeAndGo(int seed)
	{
		var (mostViews, leastViews) = (0, int.MaxValue);
		AssertAll(true, SameBothWays(() => Pile(150), (h, frame) =>
		{
			var (random, world) = (new Random(seed), h.App.GetWorld());
			List<EntityView> cameras = [], lights = [];
			Vector3 Any(float most) => new((random.NextSingle() * 2 - 1) * most, (random.NextSingle() * 2 - 1) * most, (random.NextSingle() * 2 - 1) * most);
			var order = 1;
			for (var i = 0; i < 100; i++)
			{
				if (random.Next(3) == 0 && cameras.Count < 4)
				{
					var at = new Transform { Translation = Any(12) }.LookingAt(Vector3.Zero, Vector3.UnitY);
					if (random.Next(3) == 0)
						at.Scale.X = -1;
					var camera = world.Entity().Set(at).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera
					{
						Order = order++, ClearColor = ClearColorConfig.Custom(Color.Blue), Target = new() { Image = h.Target },
						Viewport = new() { X = random.Next(60), Y = random.Next(60), Width = 20 + random.Next(16), Height = 20 + random.Next(16) },
					});
					if (random.Next(2) == 0)
						camera.Set(new MotionBlur());
					cameras.Add(camera);
				}
				if (random.Next(3) == 0 && lights.Count < 4)
				{
					var light = world.Entity().Set(new Transform { Translation = Any(10) }.LookingAt(Vector3.Zero, Vector3.UnitY));
					switch (random.Next(3))
					{
						case 0: light.Set(new DirectionalLight { Illuminance = 3000, ShadowMapsEnabled = true }); break;
						case 1: light.Set(new PointLight { Intensity = 1_000_000, Range = 5 + random.Next(20), ShadowMapsEnabled = true }); break;
						default: light.Set(new SpotLight { Intensity = 2_000_000, ShadowMapsEnabled = true }); break;
					}
					lights.Add(light);
				}
				foreach (var all in new[] { cameras, lights })
				{
					if (all.Count > 0 && random.Next(4) == 0)
					{
						var gone = all[random.Next(all.Count)];
						all.Remove(gone);
						gone.Delete();
					}
				}
				foreach (var (_, transform, _) in world.Query<Data<Transform, Mesh3d>>())
				{
					if (random.Next(10) == 0)
						transform.Ref.Translation += Any(1);
				}
				frame(i > 0 && random.Next(15) == 0);
				var views = h.Render.App.GetResource<ExtractedViews>().Views.Count + h.Render.App.GetResource<ShadowMaps>().Views.Count;
				(mostViews, leastViews) = (Math.Max(mostViews, views), Math.Min(leastViews, views));
			}
		}));
		Assert.True(leastViews == 1 && mostViews > 20, $"{leastViews} to {mostViews} views");
	}

	/// <summary>The handle that the next asset gets which is added.</summary>
	private static Handle<T> Next<T>(Assets<T> assets, T value) where T : notnull
	{
		var old = assets.Add(value);
		assets.Remove(old);
		return old with { Generation = old.Generation + 1 };
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void NothingIsReady(bool isBlank)
	{
		// There is nothing to cull before all three are there. Then in each frame.
		var onGpu = SameBothWays(() => new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: isBlank ? new BlankDevice() : null), (h, frame) =>
		{
			var (world, meshes, materials) = (h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
			world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(Tonemapping.None).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
			// Its maps are views as well, for which nothing is there.
			world.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new DirectionalLight { ShadowMapsEnabled = true });
			var (mesh, material, image) = (Next(meshes, Mesh.Rectangle(1, 1)), Next(materials, new()), Next(h.Images, Image.FromPixels(1, 1, [1, 2, 3, 255])));
			void Expect(int left, int right)
			{
				for (var i = 0; i < 2; i++)
				{
					frame(false);
					if (!isBlank)
						Assert.Equal((left, right), (h.Pixel(16, 32).R, h.Pixel(48, 32).R));
				}
			}
			Expect(0, 0);
			foreach (var x in new[] { -1, 1 })
				world.Entity().Set(Transform.FromXYZ(x, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
			Expect(0, 0);
			Assert.Equal(mesh, meshes.Add(Mesh.Rectangle(1, 1)));
			Expect(0, 0);
			// The same with the material, whose image is missing.
			Assert.Equal(material, materials.Add(new() { Unlit = true, BaseColorTexture = image }));
			Expect(0, 0);
			Assert.Equal(image, h.Images.Add(Image.FromPixels(1, 1, [255, 255, 255, 255])));
			Expect(255, 255);
			// One of two materials.
			foreach (var (entity, transform, _) in world.Query<Data<Transform, Mesh3d>>())
			{
				if (transform.Ref.Translation.X > 0)
					world.Get<MeshMaterial3d<StandardMaterial>>(entity.Ref).Material = new(7, 1);
			}
			frame(false);
			h.Images.Remove(image);
			frame(false);
		});
		Assert.Equal([.. Enumerable.Repeat(false, 8), true, true, true, false], onGpu);
	}

	[GpuFact]
	public void ItChangesHands()
	{
		var frames = SameBothWays(() => Pile(1000), (h, frame) =>
		{
			// A ninth of them has the other material.
			var (random, world, meshes) = (new Random(3), h.App.GetWorld(), h.App.GetResource<Assets<Mesh>>());
			List<EntityView> things = [];
			foreach (var (entity, _) in world.Query<Data<MeshMaterial3d<StandardMaterial>>>())
				things.Add(world.Entity(entity.Ref));
			while (things.Count < 1000)
				things.Add(AddTo(h, things.Count * 9 + 1));
			world.Entity().Set(Transform.FromXYZ(3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
			var added = 10_000;
			for (var i = 0; i < 100; i++)
			{
				// Up and down by one to four, or as many as before.
				var wanted = i % 3 == 0 ? things.Count : 1000 + random.Next(9) - 4;
				while (things.Count > wanted)
				{
					var gone = things[random.Next(things.Count)];
					things.Remove(gone);
					gone.Delete();
				}
				while (things.Count < wanted)
					things.Add(AddTo(h, added++ * 9 + 1));
				for (var moved = 0; moved < 30; moved++)
				{
					var thing = things[random.Next(things.Count)];
					thing.Get<Transform>().Translation += new Vector3(random.Next(3) - 1, random.Next(3) - 1, 0);
					thing.Set(random.Next(4) == 0 ? Visibility.Hidden : Visibility.Inherited);
				}
				// Another size in the same buffers, larger and smaller; and one that goes and comes back as another.
				if (i % 7 == 6)
					meshes.GetMut(new(1, 1)) = Mesh.Sphere(0.6f, 1 + random.Next(4));
				if (i == 90)
					meshes.Remove(new(3, 1));
				frame(i > 0 && random.Next(12) == 0);
			}
		}, CullingMode.Auto);
		Assert.InRange(frames.Count(onGpu => onGpu), 30, 80);
		Assert.InRange(Enumerable.Range(1, 99).Count(i => frames[i] != frames[i - 1]), 20, 99);
	}

	/// <summary>Who culls what is drawn, and that all of it is drawn in that way.</summary>
	[Fact]
	public void DrawerAsksWhoCulls()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var settings = h.Render.App.GetResource<CullingSettings>();
		(settings.Mode, settings.FewThings) = (CullingMode.Auto, 1000);
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(Transform.FromXYZ(0, 0, 14)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var sun = world.Entity().Set(Transform.FromXYZ(3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		var (mesh, solid, glass) = (h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()), h.App.GetResource<Assets<StandardMaterial>>().Add(new()), h.App.GetResource<Assets<StandardMaterial>>().Add(new() { AlphaMode = AlphaMode.Blend }));
		var things = new List<EntityView>();
		void Have(int count)
		{
			for (; things.Count > count; things.RemoveAt(things.Count - 1))
				things[^1].Delete();
			while (things.Count < count)
				things.Add(world.Entity().Set(Transform.FromXYZ(things.Count % 10 - 5, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = solid }));
		}
		void Expect(bool gpu, int blended = 0)
		{
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.Empty(device.Mistakes);
			Assert.Equal((gpu, gpu ? 1 : 0), (IsOnGpu(h), device.Passes.Count(pass => pass == "mesh culling")));
			// Before all that draws from it.
			if (gpu)
				Assert.Equal("mesh culling", device.Passes[0]);
			var draws = device.Drawn.Where(draw => device.Passes[draw.Pass] is "camera pass" or "shadow pass" or "prepass" && draw.Buffers.ContainsKey(1)).ToArray();
			Assert.NotEmpty(draws);
			Assert.Equal(gpu ? draws.Length - blended : 0, draws.Count(draw => draw.Indirect is not null));
		}
		Have(999);
		Expect(false);
		Have(1000);
		Expect(true);
		Expect(true);
		Have(999);
		Expect(false);
		h.CullsOnGpu(true);
		Expect(true);
		h.CullsOnGpu(false);
		Expect(false);
		h.CullsOnGpu(true);
		// One camera and four maps; and with a prepass once more for the camera. Two of them stand for none.
		settings.MostResults = (5 * 999 + 1) * 48;
		Expect(true);
		settings.MostResults--;
		Expect(false);
		settings.MostResults = 6 * 999 * 48;
		camera.Set(new MotionBlur());
		Expect(true);
		settings.MostResults--;
		Expect(false);
		settings.MostResults = ulong.MaxValue;
		device.LargestBuffer = 5 * 999 * 48;
		Expect(true);
		device.LargestBuffer--;
		Expect(false);
		device.LargestBuffer = 256 << 20;

		// What blends is for maps alone, which is no work for the camera; and without maps for nobody.
		foreach (var thing in things)
			thing.Get<MeshMaterial3d<StandardMaterial>>().Material = glass;
		camera.Unset<MotionBlur>();
		settings.MostResults = (4 * 999 + 1) * 48;
		h.Frame();
		Assert.Contains("mesh culling", device.Passes);
		Assert.Equal([0, 4], new[] { "camera pass", "shadow pass" }.Select(pass => device.Drawn.Count(draw => device.Passes[draw.Pass] == pass && draw.Indirect is not null)));
		Assert.Equal(999, device.Drawn.Where(draw => device.Passes[draw.Pass] == "camera pass").Sum(draw => draw.Instances));
		sun.Delete();
		Expect(false);

		// Many materials: a call for each in each view, seen or not. At the edge of what is still worth it, a view more or less.
		settings.MostResults = ulong.MaxValue;
		(settings.Mode, settings.ThingsPerCall) = (CullingMode.Auto, 100);
		Have(1199);
		Handle<StandardMaterial>[] paints = [glass, .. Enumerable.Range(0, 11).Select(_ => h.App.GetResource<Assets<StandardMaterial>>().Add(new()))];
		for (var i = 0; i < things.Count; i++)
			things[i].Get<MeshMaterial3d<StandardMaterial>>().Material = paints[i % 12];
		var second = world.Entity().Set(Transform.FromXYZ(0, 0, 14)).Set(new Camera3d()).Set(new Camera { Order = 1, Target = new() { Image = h.Target } });
		Expect(false); // 22 calls: what blends is none of a camera
		second.Delete();
		Expect(true, blended: 1); // 11
		settings.ThingsPerCall = 110;
		Expect(false);
		h.CullsOnGpu(true);
		Expect(true, blended: 1);

		// A prepass is once more for the camera that has it, not for the other: 33 calls, not 44.
		world.Entity().Set(Transform.FromXYZ(0, 0, 14)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Order = 1, Target = new() { Image = h.Target } });
		(settings.Mode, settings.ThingsPerCall) = (CullingMode.Auto, 1199 / 33);
		Expect(true, blended: 2);
		settings.ThingsPerCall++;
		Expect(false);
	}

	// What a view costs that comes and goes, when it is the one too many: nothing is sent anew.
	[Fact]
	public void AtTheEdgeNothingIsSentAgain()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var settings = h.Render.App.GetResource<CullingSettings>();
		(settings.Mode, settings.FewThings, settings.ThingsPerCall) = (CullingMode.Auto, 100, 100);
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 14)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var sun = world.Entity().Set(Transform.FromXYZ(3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		var (mesh, material) = (h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()), h.App.GetResource<Assets<StandardMaterial>>().Add(new()));
		for (var i = 0; i < 300; i++)
			world.Entity().Set(Transform.FromXYZ(i % 10 - 5, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
		byte[][] Sent() => [.. device.Data.Where(buffer => buffer.Label is "culling worlds" or "culling bounds" or "culling groups").Select(buffer => buffer.Data)];
		sun.Get<DirectionalLight>().ShadowMapsEnabled = false;
		h.Frame();
		h.Frame();
		var sent = Sent();
		Assert.Equal(3, sent.Length);
		for (var i = 0; i < 6; i++)
		{
			sun.Get<DirectionalLight>().ShadowMapsEnabled = i % 2 == 0;
			h.Frame();
			// One call, or five of 100 things each.
			Assert.Equal(i % 2 != 0, IsOnGpu(h));
			// Each write makes another array.
			Assert.Equal(sent.Length, Sent().Zip(sent).Count(pair => ReferenceEquals(pair.First, pair.Second)));
		}
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[InlineData("shader tinyecs::mesh_culling_mark")]
	[InlineData("shader tinyecs::mesh_culling_draws")]
	[InlineData("culling worlds")]
	[InlineData("culling worlds before")]
	[InlineData("culled meshes")]
	[InlineData("culled meshes before")]
	[InlineData("culled draws")]
	[InlineData("mesh culling group")]
	public void RefusedPipelineOrBuffer(string label)
	{
		using var scene = new MeshScene(2, 300);
		scene.Culling.Mode = CullingMode.Always;
		scene.Refused = label;
		if (label.StartsWith("shader "))
			scene.H.Shaders.GetMut(ShaderOf(scene.H, label["shader ".Length..])).Source = "#import test::missing";
		for (var i = 0; i < 4; i++)
		{
			var sent = scene.H.GpuImages.FramesSent;
			scene.Frame();
			Assert.Equal(sent + 1, scene.H.GpuImages.FramesSent);
			Assert.Equal(scene.Expected(), scene.Actual());
			Assert.DoesNotContain("mesh culling", scene.Device.Passes);
			// A shader may come again, a buffer is not asked for again.
			Assert.Equal(label.StartsWith("shader ") ? [label] : [label, "mesh culling"], scene.H.Errors.Select(error => error.Source));
			// It is not asked again, also when it could now.
			if (i == 2)
				scene.Device.Refuses = null;
		}
		Assert.DoesNotContain(scene.Device.Live, live => live.StartsWith("cull") || live == "mesh culling group");
	}
}
