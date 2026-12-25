using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Who finds what each view sees of a <see cref="MeshTable"/>. What the GPU cannot do, or has no room for, the CPU does in each of them.</summary>
internal enum CullingMode
{
	/// <summary>The GPU, but for small tables.</summary>
	Auto,
	/// <summary>The CPU.</summary>
	Never,
	/// <summary>The GPU, also for small tables.</summary>
	Always,
}

/// <summary>Resource of the render app.</summary>
internal sealed class CullingSettings
{
	/// <summary>From the environment variable <c>TINYECS_GPU_CULLING</c>: 0 is <see cref="CullingMode.Never"/>, 1 is <see cref="CullingMode.Always"/>.</summary>
	public CullingMode Mode = Environment.GetEnvironmentVariable("TINYECS_GPU_CULLING") switch { "0" => CullingMode.Never, "1" => CullingMode.Always, _ => CullingMode.Auto };
	/// <summary>With <see cref="CullingMode.Auto"/> the CPU does a table with fewer. Measured with few meshes: the GPU wins from some 5,000 things on Vulkan and 10,000 on DX12; with many meshes earlier.</summary>
	public int FewThings = 5000;
	/// <summary>
	/// With <see cref="CullingMode.Auto"/> the CPU does a table with fewer things for each call that the GPU needs, one for each batch in each view: also where nothing of it is seen, which only
	/// the CPU can leave out. Of 20 to 40, over many scenes and both APIs, each loses about as little.
	/// </summary>
	public int ThingsPerCall = 25;
	/// <summary>Of one table, in bytes: more than that for <see cref="CullBuffers.Results"/> and <see cref="CullBuffers.Before"/> together, and the CPU does it.</summary>
	public ulong MostResults = 256 << 20;
}

/// <summary>Within <see cref="PbrSteps.Shadows"/>.</summary>
internal static class CullingSets
{
	/// <summary>The GPU finds what each view sees. What draws from it comes after.</summary>
	public static readonly SystemSet Cull = new("mesh culling");
}

/// <summary>A <see cref="MeshGroup"/> and where its mesh is in the buffers, as the shader takes it.</summary>
internal struct CullGroup
{
	/// <summary>As in <see cref="MeshGroup"/>.</summary>
	public int First, Count;
	/// <summary>As in <see cref="PassEncoder.DrawIndexed"/>.</summary>
	public int Indices, FirstIndex, BaseVertex;
}

/// <summary>
/// What the GPU keeps of one <see cref="MeshTable"/>, and what it finds in it. When <see cref="GpuCulling.TryBegin"/> says yes, all of the Upload methods are called in the same frame before its
/// first command; when no view is to get what is in <see cref="MeshTable.Before"/>, <see cref="UploadBefore"/> is not.
/// </summary>
/// <param name="device">Where they are.</param>
/// <param name="of">
/// For what <see cref="GpuCulling.TryHide"/> finds of the same table: these have the things and the groups. Then <see cref="UploadHidden"/> is all there is to call.
/// </param>
internal sealed unsafe class CullBuffers(RenderDevice device, CullBuffers? of = null) : IDisposable
{
	/// <summary>A buffer that grows.</summary>
	private sealed class Room(string label, int stride, BufferUsage usage = 0)
	{
		public string Label => label;
		public int Stride => stride;
		public BufferUsage Usage => usage | BufferUsage.Storage;
		public BufferId Buffer;
		/// <summary>How many items it has room for.</summary>
		public int Capacity;
		/// <summary>Whether nothing was written into it yet.</summary>
		public bool IsNew;
	}

	// Culling in the shader, before the views.
	[StructLayout(LayoutKind.Sequential, Size = 32)]
	private struct Counts
	{
		public int Things, Words, Blocks, Groups, Cameras;
	}

	/// <summary>Bytes of one of <see cref="Draws"/>.</summary>
	public const int DrawSize = 5 * sizeof(uint);

	private readonly Room _worlds = of?._worlds ?? new("culling worlds", sizeof(MeshInstance)), _before = of?._before ?? new("culling worlds before", sizeof(MeshInstance)),
		_bounds = of?._bounds ?? new("culling bounds", sizeof(CullBounds)), _groups = of?._groups ?? new("culling groups", sizeof(CullGroup)), _views = new("culling views", 1), _bits = new("culling bits", sizeof(uint)), _ranks = new("culling ranks", sizeof(uint)),
		_sums = new("culling sums", sizeof(uint)), _results = new("culled meshes", sizeof(MeshInstance), BufferUsage.Vertex), _resultsBefore = new("culled meshes before", sizeof(MeshInstance), BufferUsage.Vertex),
		_draws = new("culled draws", DrawSize, BufferUsage.Indirect), _ranges = new("culling ranges", sizeof(Vector4));
	// By step, none until they are made for the buffers that are there.
	private readonly BindGroupId[] _bindGroups = new BindGroupId[GpuCulling.Steps];
	private byte[] _viewBytes = [];
	// What was written.
	private CullGroup[] _sentGroups = [];
	private Vector4[] _sentRanges = [];
	private Counts _counts;
	private int _viewCount;
	// How often a bind group went, and for those with others how often it had in these when their own were made.
	private int _releases, _releasesOfOthers;
	private readonly GpuBuffer<HiddenView> _hidden = new("occlusion culling views", BufferUsage.Uniform);
	private BindGroupId _hiddenGroup;
	// What it was made with. Not its buffer: the device may give the number of one that was released to the next.
	private DepthPyramid? _pyramid;

	/// <summary>Whether something of the table has a <see cref="VisibilityRange"/>: then step 1 is another shader.</summary>
	public bool HasRanges { get; private set; }

	/// <summary>What each view sees, as instances in the order of the table. Those of a view begin at its number times <see cref="MeshTable.Count"/>.</summary>
	public BufferId Results => _results.Buffer;

	/// <summary>What <see cref="MeshTable.Before"/> has of these, at the same places: for the first views, as many as <see cref="GpuCulling.TryBegin"/> was given as cameras.</summary>
	public BufferId Before => _resultsBefore.Buffer;

	/// <summary>For <see cref="PassEncoder.DrawIndexedIndirect"/>: a draw for each view and group. Those of a view begin at its number times the number of groups.</summary>
	public BufferId Draws => _draws.Buffer;

	// What a step reads and then what it writes, by @binding.
	private Room[] BoundBy(int step) => step switch
	{
		0 => HasRanges ? [_views, _worlds, _bounds, _bits, _ranges] : [_views, _worlds, _bounds, _bits],
		1 => [_views, _bits, _ranks, _sums],
		2 => [_views, _sums],
		3 => [_views, _worlds, _before, _bits, _ranks, _sums, _results, _resultsBefore],
		_ => [_views, _groups, _bits, _ranks, _sums, _draws],
	};

	/// <summary>Makes room for all of it. False when the GPU refused something, which was reported.</summary>
	/// <param name="most">The bytes that <see cref="Results"/> and <see cref="Before"/> have together at most. They need no more.</param>
	/// <param name="layouts">By step.</param>
	/// <param name="withRanges">Of step 1 for a table with ranges.</param>
	public bool TryReserve(MeshTable table, int views, int cameras, ulong most, BindGroupLayoutId[] layouts, BindGroupLayoutId withRanges)
	{
		if (HasRanges != (of is null && table.Ranges.Count > 0))
		{
			HasRanges = !HasRanges;
			ReleaseBindGroups();
			if (!HasRanges)
				Release(_ranges);
		}
		if (of is not null && _releasesOfOthers != of._releases)
		{
			_releasesOfOthers = of._releases;
			ReleaseBindGroups();
		}
		var words = (table.Count + CpuCulling.WordSize - 1) / CpuCulling.WordSize;
		var blocks = (words + CpuCulling.BlockSize - 1) / CpuCulling.BlockSize;
		_counts = new() { Things = table.Count, Words = words, Blocks = blocks, Groups = table.Groups.Count, Cameras = cameras };
		_viewCount = views;
		// The two of the last frame are bound without such cameras too: one item stands for none.
		var (results, before) = (views * table.Count, Math.Max(cameras * table.Count, 1));
		// One may have more than it needs, which the other needs now. What was in them is made anew in each frame.
		if (BytesOf(_results, results) + BytesOf(_resultsBefore, before) > most)
		{
			ReleaseBindGroups();
			Release(_results);
			Release(_resultsBefore);
		}
		return Reserve(_worlds, table.Count) && Reserve(_before, cameras > 0 ? table.Count : 1) && Reserve(_bounds, table.Count) && Reserve(_groups, table.Groups.Count)
			&& Reserve(_views, sizeof(Counts) + views * sizeof(CullView)) && Reserve(_bits, views * words) && Reserve(_ranks, views * words) && Reserve(_sums, views * (blocks + 1))
			&& Reserve(_results, results, Math.Min(ShareOf(results), most - BytesOf(_resultsBefore, before))) && Reserve(_resultsBefore, before, Math.Min(ShareOf(before), most - BytesOf(_results, results))) && Reserve(_draws, views * table.Groups.Count)
			&& (!HasRanges || Reserve(_ranges, table.Groups.Count + views)) && TryBind(layouts, withRanges);

		// For later each takes only as much of the limit as it needs of both now: else the other had no room to grow, and both would be made anew with each thing more.
		ulong ShareOf(int count) => (ulong)((double)most / ((long)results + before) * count);
	}

	// That it has, or will have at least.
	private static ulong BytesOf(Room room, int count) => (ulong)Math.Max(room.Capacity, count) * (ulong)room.Stride;

	// It gets no more than `most` bytes for later. What it needs it gets.
	private bool Reserve(Room room, int count, ulong most = ulong.MaxValue)
	{
		if (count <= room.Capacity)
			return true;
		var capacity = (int)Math.Max(count, Math.Min(room.Capacity * 2L, (long)Math.Min(Math.Min(device.MaxBufferSize, most) / (ulong)room.Stride, int.MaxValue)));
		ReleaseBindGroups();
		device.Release(room.Buffer);
		room.Buffer = device.CreateBuffer(room.Label, room.Usage, room.Stride, count, ref capacity);
		(room.Capacity, room.IsNew) = (room.Buffer.IsNull ? 0 : capacity, true);
		return room.Buffer.IsNotNull;
	}

	private bool TryBind(BindGroupLayoutId[] layouts, BindGroupLayoutId withRanges)
	{
		for (var step = 0; step < _bindGroups.Length; step++)
		{
			// Those with others have none for step 1.
			if (_bindGroups[step].IsNotNull || step == 0 && of is not null)
				continue;
			var rooms = BoundBy(step);
			var bindings = new Binding[rooms.Length];
			for (var i = 0; i < rooms.Length; i++)
				bindings[i] = new((uint)i, rooms[i].Buffer);
			_bindGroups[step] = device.CreateBindGroup("mesh culling group", step == 0 && HasRanges ? withRanges : layouts[step], bindings);
			if (_bindGroups[step].IsNull)
				return false;
		}
		return true;
	}

	/// <summary>Writes what changed of <see cref="MeshTable.Worlds"/>, or all of it into a new buffer.</summary>
	/// <param name="table">That of <see cref="GpuCulling.TryBegin"/>; the same for all of these.</param>
	/// <param name="changes">The places that changed since the last call.</param>
	public void UploadWorlds(MeshTable table, ReadOnlySpan<(int First, int Count)> changes) => Upload(_worlds, table.Worlds, changes);

	/// <summary>The same of <see cref="MeshTable.Before"/>.</summary>
	public void UploadBefore(MeshTable table, ReadOnlySpan<(int First, int Count)> changes) => Upload(_before, table.Before, changes);

	/// <summary>The same of <see cref="MeshTable.Bounds"/>.</summary>
	public void UploadBounds(MeshTable table, ReadOnlySpan<(int First, int Count)> changes) => Upload(_bounds, table.Bounds, changes);

	private void Upload<T>(Room room, T[] items, ReadOnlySpan<(int First, int Count)> changes) where T : unmanaged
	{
		if (room.IsNew)
			Write(room, items.AsSpan(0, _counts.Things), 0);
		else
		{
			foreach (var (first, count) in changes)
				Write(room, items.AsSpan(first, count), first);
		}
		room.IsNew = false;
	}

	private void Write<T>(Room room, Span<T> items, int first) where T : unmanaged => device.WriteBuffer(room.Buffer, (ulong)first * (ulong)sizeof(T), MemoryMarshal.AsBytes(items));

	/// <summary>Writes the views, and the groups when they are others than the last time.</summary>
	/// <param name="views">As many as <see cref="GpuCulling.TryBegin"/> was told.</param>
	/// <param name="groups">Those of the table.</param>
	public void UploadViews(List<CullView> views, ReadOnlySpan<CullGroup> groups)
	{
		var size = sizeof(Counts) + _viewCount * sizeof(CullView);
		if (_viewBytes.Length < size)
			_viewBytes = new byte[Math.Max(size, _viewBytes.Length * 2)];
		MemoryMarshal.Write(_viewBytes, in _counts);
		MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(views)[.._viewCount]).CopyTo(_viewBytes.AsSpan(sizeof(Counts)));
		device.WriteBuffer(_views.Buffer, 0, _viewBytes.AsSpan(0, size));

		if (_sentGroups.Length < groups.Length)
			Array.Resize(ref _sentGroups, Math.Max(groups.Length, _sentGroups.Length * 2));
		var sent = _sentGroups.AsSpan(0, groups.Length);
		if (!_groups.IsNew && MemoryMarshal.AsBytes(sent).SequenceEqual(MemoryMarshal.AsBytes(groups)))
			return;
		groups.CopyTo(sent);
		Write(_groups, sent, 0);
		_groups.IsNew = false;
	}

	/// <summary>Writes the ranges of the groups when they are others than the last time, and where the views are. For a table that has ranges.</summary>
	/// <param name="ranges"><see cref="MeshTable.Ranges"/>.</param>
	/// <param name="eyes">One for each view, as <see cref="CullView.IsInRange"/> has them.</param>
	public void UploadRanges(ReadOnlySpan<Vector4> ranges, ReadOnlySpan<Vector4> eyes)
	{
		var isSent = !_ranges.IsNew && _sentRanges.AsSpan().SequenceEqual(ranges);
		if (!isSent)
			Write(_ranges, (_sentRanges = ranges.ToArray()).AsSpan(), 0);
		_ranges.IsNew = false;
		device.WriteBuffer(_ranges.Buffer, (ulong)ranges.Length * (ulong)sizeof(Vector4), MemoryMarshal.AsBytes(eyes));
	}

	/// <summary>For <see cref="GpuCulling.TryHide"/>, after <see cref="TryReserve"/>. False when the GPU refused something.</summary>
	/// <param name="others">Those that these are for.</param>
	/// <param name="layout">Of the shader.</param>
	/// <param name="number">The number of the camera among the views of the others.</param>
	/// <param name="pyramid">Of the camera.</param>
	public bool TryBindHidden(CullBuffers others, BindGroupLayoutId layout, int number, DepthPyramid pyramid)
	{
		HiddenView view = new()
		{
			ClipFromWorld = pyramid.Before, Things = _counts.Things, Words = _counts.Words, FirstWord = number * _counts.Words, Levels = pyramid.LevelCount, Size = new(pyramid.Size.Width, pyramid.Size.Height, 0, 0), Rows = pyramid.RowsOf(),
		};
		_hidden.Clear();
		_hidden.Add(view);
		_hidden.Add(view with { ClipFromWorld = pyramid.Now });
		var uniform = _hidden.Buffer;
		_hidden.Upload(device);
		if (_hiddenGroup.IsNotNull && uniform == _hidden.Buffer && _pyramid == pyramid)
			return true;
		device.Release(_hiddenGroup);
		_pyramid = pyramid;
		_hiddenGroup = _hidden.Buffer.IsNull ? default : device.CreateBindGroup("occlusion culling group", layout,
			[new(0, _hidden.Buffer, size: HiddenView.UsedSize), new(1, _worlds.Buffer), new(2, _bounds.Buffer), new(3, others._bits.Buffer), new(4, _bits.Buffer), new(5, pyramid.Buffer)]);
		return _hiddenGroup.IsNotNull;
	}

	/// <summary>Writes what the steps need beside what the others have.</summary>
	public void UploadHidden() => device.WriteBuffer(_views.Buffer, 0, MemoryMarshal.AsBytes(new ReadOnlySpan<Counts>(in _counts)));

	/// <summary>Records what takes out the things that are hidden, whose pipeline is set.</summary>
	public void DispatchHidden(ComputeEncoder pass, bool isLate)
	{
		pass.SetBindGroup(0, _hiddenGroup, isLate ? (uint)sizeof(HiddenView) : 0);
		pass.Dispatch(GpuCulling.WorkgroupsOf(_counts.Words), 1);
	}

	/// <summary>Records a step, whose pipeline is set.</summary>
	public void Dispatch(ComputeEncoder pass, int step)
	{
		var x = step switch { 1 => _counts.Blocks, 2 => 1, 4 => GpuCulling.WorkgroupsOf(_counts.Groups), _ => GpuCulling.WorkgroupsOf(_counts.Words) };
		pass.SetBindGroup(0, _bindGroups[step]);
		pass.Dispatch(x, _viewCount);
	}

	/// <summary>Lets go of all. It can be used again.</summary>
	public void Dispose()
	{
		ReleaseBindGroups();
		foreach (var room in (ReadOnlySpan<Room>)[_views, _bits, _ranks, _sums, _results, _resultsBefore, _draws, _ranges])
			Release(room);
		foreach (var room in of is null ? (ReadOnlySpan<Room>)[_worlds, _before, _bounds, _groups] : [])
			Release(room);
		_hidden.Dispose();
		(_sentGroups, _sentRanges) = ([], []);
	}

	/// <summary>Lets go of what is only for cameras with a prepass. Not between <see cref="GpuCulling.TryBegin"/> and <see cref="GpuCulling.Run"/>.</summary>
	public void ReleaseBefore()
	{
		// Room for one stays: something has to be bound.
		if (_before.Capacity <= 1 && _resultsBefore.Capacity <= 1)
			return;
		ReleaseBindGroups();
		Release(_before);
		Release(_resultsBefore);
	}

	private void Release(Room room)
	{
		device.Release(room.Buffer);
		(room.Buffer, room.Capacity) = (default, 0);
	}

	private void ReleaseBindGroups()
	{
		foreach (ref var group in _bindGroups.AsSpan())
		{
			device.Release(group);
			group = default;
		}
		device.Release(_hiddenGroup);
		(_hiddenGroup, _pyramid) = (default, null);
		_releases++;
	}
}

/// <summary>Resource of the render app: what <see cref="CpuCulling"/> does, done by the GPU, in one compute pass for all tables of the frame. See there for the steps.</summary>
internal sealed partial class GpuCulling : IDisposable
{
	/// <summary>How many steps there are.</summary>
	public const int Steps = 5;

	// Of the shaders of the steps that have more than one thread, and the most that every GPU takes along an axis.
	private const int WorkgroupSize = 64, MostWorkgroups = 65535;

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly CullingSettings _settings;
	private readonly ComputeKey[] _keys = new ComputeKey[Steps];
	private readonly BindGroupLayoutId[] _layouts = new BindGroupLayoutId[Steps];
	private readonly ComputePipelineId[] _ready = new ComputePipelineId[Steps];
	// Step 1 for tables with ranges. Made for the first of them.
	private BindGroupLayoutId _rangesLayout;
	private ComputeKey _rangesKey;
	private ComputePipelineId _rangesReady;
	private readonly List<CullBuffers> _begun = [];
	// Whether the GPU refused a buffer: then it is not asked again.
	private bool _isRefused;

	private GpuCulling(RenderApp render, Assets<Shader> shaders)
	{
		(_device, _pipelines, _settings) = (render.Device, render.App.GetResource<PipelineCache>(), render.App.GetResource<CullingSettings>());
		shaders.Add(new() { ImportName = "tinyecs::mesh_culling", Source = CpuCulling.Import });
		// Nothing is made with the device of a disposed one, and nothing drawn.
		if (render.IsDisposed || !_device.DrawsIndirectly)
			return;
		Add(0, "mark", CpuCulling.MarkShader, reads: 3, writes: 1);
		Add(1, "rank", CpuCulling.RankShader, reads: 2, writes: 2);
		Add(2, "sum", CpuCulling.SumShader, reads: 1, writes: 1);
		Add(3, "write", CpuCulling.WriteShader, reads: 6, writes: 2);
		Add(4, "draws", CpuCulling.DrawsShader, reads: 5, writes: 1);
		AddHiding(shaders);

		void Add(int step, string name, string source, int reads, int writes)
		{
			var bindings = new BindingLayout[reads + writes];
			for (var i = 0; i < bindings.Length; i++)
				bindings[i] = new((uint)i, i < reads ? BindingKind.Storage : BindingKind.StorageWrite, ShaderStages.Compute);
			_layouts[step] = _device.CreateLayout($"mesh culling {name}", bindings);
			_keys[step] = new(shaders.Add(new() { ImportName = $"tinyecs::mesh_culling_{name}", Source = source }), 0, _pipelines.AddLayout([_layouts[step]]));
		}
	}

	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.App.AddResource(new CullingSettings());
		render.Own(new GpuCulling(render, app.GetResource<Assets<Shader>>()));
		render.App.AddSystem((Res<GpuCulling> culling) => culling.Value.Run()).InStage(PbrSteps.Shadows).InSet(CullingSets.Cull).Build();
	}

	/// <summary>
	/// Whether the GPU finds in this frame what the views see of a table; else the CPU has to. In <see cref="RenderSteps.Queue"/>, once a frame for each table: nobody can go back once draws are
	/// recorded that read what it finds.
	/// </summary>
	/// <param name="buffers">Those of the table.</param>
	/// <param name="table">The table.</param>
	/// <param name="views">How many views there are.</param>
	/// <param name="cameras">As for <see cref="CpuCulling.Run"/>.</param>
	/// <param name="calls">How many indirect draws the views take together.</param>
	/// <param name="hides">Whether one of them is a camera with <see cref="OcclusionCulling"/>, for which no table is too small.</param>
	public bool TryBegin(CullBuffers buffers, MeshTable table, int views, int cameras, long calls = 0, bool hides = false)
	{
		if (_isRefused)
		{
			// They may be what the GPU has no memory for.
			buffers.Dispose();
			return false;
		}
		if (_settings.Mode == CullingMode.Never || _settings.Mode == CullingMode.Auto && !hides && table.Count < Math.Max(_settings.FewThings, calls * _settings.ThingsPerCall) || !_device.DrawsIndirectly || !HasRoom(table, views, cameras))
			return false;
		for (var step = 0; step < Steps; step++)
		{
			// One that failed is reported once, and tried again only with another shader.
			if (!_pipelines.TryGet(_keys[step], out _ready[step]))
				return false;
		}
		if (table.Ranges.Count > 0 && !HasRangesReady())
			return false;
		if (!buffers.TryReserve(table, views, cameras, _settings.MostResults, _layouts, _rangesLayout))
		{
			_isRefused = true;
			_device.Errors.Add("mesh culling", "The GPU refused a buffer: the CPU culls from now on.");
			buffers.Dispose();
			return false;
		}
		_begun.Add(buffers);
		return true;
	}

	private bool HasRangesReady()
	{
		if (_rangesLayout.IsNull)
		{
			_rangesLayout = _device.CreateLayout("mesh culling mark with ranges", [new(0, BindingKind.Storage, ShaderStages.Compute), new(1, BindingKind.Storage, ShaderStages.Compute),
				new(2, BindingKind.Storage, ShaderStages.Compute), new(3, BindingKind.StorageWrite, ShaderStages.Compute), new(4, BindingKind.Storage, ShaderStages.Compute)]);
			_rangesKey = _keys[0] with { Defines = _pipelines.AddDefines(["RANGES"]), Layout = _pipelines.AddLayout([_rangesLayout]) };
		}
		return _pipelines.TryGet(_rangesKey, out _rangesReady);
	}

	// Also false when there is nothing to find.
	private unsafe bool HasRoom(MeshTable table, int views, int cameras)
	{
		var results = (ulong)views * (ulong)table.Count * (ulong)sizeof(MeshInstance);
		// As in CullBuffers: one stands for none.
		var before = Math.Max((ulong)cameras * (ulong)table.Count, 1) * (ulong)sizeof(MeshInstance);
		var draws = (ulong)views * (ulong)table.Groups.Count * CullBuffers.DrawSize;
		// All other buffers are smaller than one of these, or than what every GPU takes.
		return draws > 0 && results > 0 && results + before <= _settings.MostResults && Math.Max(results, draws) <= _device.MaxBufferSize
			// 134 million things, or 4 million groups.
			&& views <= MostWorkgroups && WorkgroupsOf(table.Count / CpuCulling.WordSize + 1) <= MostWorkgroups && WorkgroupsOf(table.Groups.Count) <= MostWorkgroups;
	}

	/// <summary>How many workgroups it takes for that many words or groups.</summary>
	public static int WorkgroupsOf(int count) => (count + WorkgroupSize - 1) / WorkgroupSize;

	/// <summary>Records the compute pass for all that began in this frame; none when nothing did. After it their results are there.</summary>
	public void Run()
	{
		if (_begun.Count == 0)
			return;
		var pass = _device.BeginComputePass("mesh culling");
		// Step by step: the GPU does the same step of all tables at once.
		for (var step = 0; step < Steps; step++)
		{
			ComputePipelineId set = default;
			foreach (var buffers in _begun)
			{
				var pipeline = step == 0 && buffers.HasRanges ? _rangesReady : _ready[step];
				if (pipeline != set)
					pass.SetPipeline(set = pipeline);
				buffers.Dispatch(pass, step);
			}
			if (step == 0)
				HideEarly(pass);
		}
		pass.End();
		_begun.Clear();
	}

	public void Dispose()
	{
		foreach (ref var layout in _layouts.AsSpan())
		{
			_device.Release(layout);
			layout = default;
		}
		_device.Release(_rangesLayout);
		_rangesLayout = default;
		ReleaseHiding();
	}
}
