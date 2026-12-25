using System.Runtime.CompilerServices;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// A device that needs no GPU and draws nothing. It keeps a table of what was made, and notes in <see cref="Mistakes"/> where its callers break
/// their promises to a <see cref="RenderDevice"/>, but for what that sees itself and adds to <see cref="RenderDevice.Errors"/>. It does not look at
/// sizes, the samples of targets and pipelines, shaders, whether a pass has the depth that its pipelines use, and what buffers and textures were made for, except textures
/// that are copied, or that a shader reads or writes, storage buffers, and buffers of indirect draws, whose size it knows too. It uses what every other project
/// can use too, so it is also the example for another implementation: see docs/render.md.
/// </summary>
public sealed class BlankDevice : RenderDevice
{
	/// <summary>What a number stands for. What was made with it holds it as well, so it lives on after its number is released.</summary>
	private sealed class Item(string label)
	{
		public readonly string Label = label;
		/// <summary>Of a texture, of a view, and of what a pipeline draws into.</summary>
		public TextureFormat Format;
		/// <summary>Of a texture.</summary>
		public TextureUsage Usage;
		/// <summary>The second one that a pipeline draws into.</summary>
		public TextureFormat SecondFormat;
		/// <summary>Of a texture.</summary>
		public int Layers, Samples, Levels;
		/// <summary>What a view shows of its texture; all when null.</summary>
		public int? Layer, Level;
		/// <summary>What a view or a sampler can be bound as.</summary>
		public BindingKind Kind;
		/// <summary>Of a layout, by their slots.</summary>
		public BindingLayout[] Bindings = [];
		/// <summary>Of a pipeline by their number, and the one of a bind group.</summary>
		public Item?[] Layouts = [];
		/// <summary>Of a bind group: those that shaders read, and those that they write.</summary>
		public Item[] Views = [], Written = [];
		/// <summary>Of a bind group: the buffers that shaders write.</summary>
		public Item[] WrittenBuffers = [];
		/// <summary>The vertex buffers of a pipeline.</summary>
		public int Buffers;
		/// <summary>The buffers and textures that the GPU reads or writes through it. None for a buffer or texture, which is that itself.</summary>
		public Item[] Memory = [];
		/// <summary>Of a buffer.</summary>
		public BufferUsage BufferUsage;
		/// <summary>Of a buffer, in bytes.</summary>
		public ulong Size;
		/// <summary>Of a buffer: whether the CPU wrote it, and no dispatch after that.</summary>
		public bool IsOfCpu;
		/// <summary>Of a buffer, while <see cref="KeepsData"/>: what was written, up to the last byte that ever was.</summary>
		public byte[]? Data;
	}

	private readonly Dictionary<nint, Item> _items = [];
	// Buffers and textures that a command of this frame uses.
	private readonly HashSet<Item> _used = [];
	// Buffers that a dispatch of this frame wrote.
	private readonly HashSet<Item> _dispatched = [];
	// The layers of depth textures that a pass of this frame drew, and whether the last one kept it.
	private readonly Dictionary<(Item Texture, int Layer), bool> _depths = [];
	private readonly Pass _pass;
	private readonly ComputePass _compute;
	private nint _last, _windowView;

	public BlankDevice() => (_pass, _compute) = (new(this), new(this));

	/// <summary>What callers did wrong.</summary>
	public readonly List<string> Mistakes = [];

	/// <summary>All that was asked of it, by the names of the methods it implements.</summary>
	public readonly List<string> Calls = [];

	/// <summary>For each time it was closed, how many objects were live.</summary>
	public readonly List<int> Disposals = [];

	/// <summary>The labels of the passes of the last frame.</summary>
	public readonly List<string> Passes = [];

	/// <summary>The labels of all passes since this was cleared: a program with several windows has a frame for each.</summary>
	public readonly HashSet<string> Labels = [];

	/// <summary>Those that draw, and what they need of compute: all but the culling, of which there is one before what draws meshes, or none by the CPU.</summary>
	public IEnumerable<string> PassesBut(bool cullsOnGpu)
	{
		Assert.InRange(Passes.Count(pass => pass == "mesh culling"), 0, cullsOnGpu ? 1 : 0);
		return Passes.Where(pass => pass != "mesh culling");
	}

	/// <summary>Those of them that went on with the depth of an earlier one.</summary>
	public readonly List<string> DepthLoads = [];

	/// <summary>The scissors set, in order.</summary>
	public readonly List<(int X, int Y, int Width, int Height)> Scissors = [];

	/// <summary>The labels of the pipelines that clamp depth.</summary>
	public readonly List<string> Clamping = [];

	/// <summary>What was defined for the shaders of its pipelines.</summary>
	public readonly HashSet<string> Defines = [];

	/// <summary>The finished shaders of its pipelines: those of the vertices, and those of the pixels.</summary>
	public readonly HashSet<string> Shaders = [];

	/// <summary>The same of its compute pipelines.</summary>
	public readonly HashSet<string> ComputeShaders = [];

	/// <summary>Whether it fills <see cref="Commands"/>.</summary>
	public bool KeepsCommands;

	/// <summary>Of the last frame, in order: each pass, and in it each pipeline, bind group, buffer, draw and dispatch, by their labels and numbers.</summary>
	public readonly List<string> Commands = [];

	/// <summary>What it says of <see cref="RenderDevice.CanClampDepth"/>.</summary>
	public bool HasDepthClamp = true;
	/// <summary>What it says of <see cref="RenderDevice.CanDrawLines"/>.</summary>
	public bool HasLines = true;

	/// <summary>What it says of <see cref="RenderDevice.CanReadCubeArrays"/>.</summary>
	public bool HasCubeArrays = true;

	/// <summary>What it says of <see cref="RenderDevice.CanPrepass"/>.</summary>
	public bool HasPrepass = true;

	/// <summary>What it says of <see cref="RenderDevice.CanCompute"/>.</summary>
	public bool HasCompute = true;

	/// <summary>What it says of <see cref="RenderDevice.CanDrawIndirect"/>.</summary>
	public bool HasIndirect = true;

	/// <summary>What <see cref="CanWriteInFragments"/> says.</summary>
	public bool HasFragmentWrites = true;

	/// <summary>What it says of <see cref="RenderDevice.CanDrawToWindows"/>.</summary>
	public bool HasWindows = true;

	/// <summary>The windows that it holds on to; the last one is drawn to.</summary>
	public readonly List<WindowHandle> Windows = [];

	/// <summary>Of each picture that it presented, the window.</summary>
	public readonly List<WindowHandle> Presented = [];

	/// <summary>What it says of <see cref="RenderDevice.MaxBufferSize"/>. It makes larger ones all the same.</summary>
	public ulong LargestBuffer = 256 << 20;

	/// <summary>The draws of the last frame. An indirect call is one, whatever its count is.</summary>
	public int Draws { get; private set; }

	/// <summary>Whether it fills <see cref="Drawn"/>, <see cref="Data"/> and <see cref="Writes"/>.</summary>
	public bool KeepsData;

	/// <summary>Each write into a buffer, by its label.</summary>
	public readonly List<(string Label, ulong Offset, int Bytes)> Writes = [];

	/// <summary>Where a call of <see cref="PassEncoder.DrawIndexedIndirect"/> has its numbers.</summary>
	public readonly record struct IndirectCall(BufferId Buffer, ulong Offset, int Count);

	/// <summary>
	/// A draw: its pass by the index in <see cref="Passes"/>, the instances, and what the vertex buffers of its pipeline hold, by their slots: of these what the CPU wrote, as no shader runs here.
	/// An indirect call is one, whatever its count is, with <paramref name="Indirect"/>, and 0 as its instances: nobody knows how many there are.
	/// </summary>
	public readonly record struct DrawCall(int Pass, int First, int Instances, IReadOnlyDictionary<int, byte[]> Buffers, IndirectCall? Indirect = null);

	/// <summary>The draws of the last frame, one by one.</summary>
	public readonly List<DrawCall> Drawn = [];

	/// <summary>Each buffer that lives.</summary>
	public IEnumerable<(string Label, BufferUsage Usage, ulong Size)> Buffers => _items.Values.Where(item => item.Size > 0).Select(item => (item.Label, item.BufferUsage, item.Size));

	/// <summary>What was written into each buffer that lives, with its label.</summary>
	public IEnumerable<(string Label, byte[] Data)> Data => _items.Values.Where(item => item.Data is not null).Select(item => (item.Label, item.Data!));

	/// <summary>The labels of what was made and not released.</summary>
	public IEnumerable<string> Live => _items.Values.Select(item => item.Label);

	/// <summary>For each bind group of this label that lives: whether what is in it lives too.</summary>
	public IEnumerable<bool> HoldsWhatLives(string label)
		=> _items.Values.Where(item => item.Label == label && item.Memory.Length > 0).Select(group => group.Memory.All(_items.Values.Contains));

	/// <summary>What was asked of it after it was closed.</summary>
	public IEnumerable<string> LateCalls => Calls.SkipWhile(call => call != nameof(Close)).Skip(1);

	public override string GraphicsApi => "unknown";

	public override int MaxTextureSize
	{
		get
		{
			Called();
			return 8192;
		}
	}

	public override ulong MaxBufferSize => LargestBuffer;

	public override bool CanClampDepth => HasDepthClamp;
	public override bool CanDrawLines => HasLines;

	public override bool CanReadCubeArrays => HasCubeArrays;

	public override bool CanPrepass => HasPrepass;

	public override bool CanCompute => HasCompute;

	public override bool CanDrawIndirect => HasIndirect;

	public override bool CanWriteInFragments => HasFragmentWrites;

	public override bool CanDrawToWindows => HasWindows;

	protected override void Close()
	{
		Called();
		Disposals.Add(_items.Count);
	}

	private void Called([CallerMemberName] string call = "") => Calls.Add(call);

	private nint Add(Item item)
	{
		_items.Add(++_last, item);
		return _last;
	}

	private Item? Find(nint id, string use)
	{
		if (_items.TryGetValue(id, out var item))
			return item;
		Mistakes.Add($"{use} that is unknown or released");
		return null;
	}

	private void Use(Item item)
	{
		if (item.Memory.Length == 0)
			_used.Add(item);
		else
			_used.UnionWith(item.Memory);
	}

	// Of a view of all layers it is enough that none is lost: a shader need not read those that nothing drew.
	private bool IsKept(Item view) => view.Layer is { } layer
		? _depths.GetValueOrDefault((view.Memory[0], layer))
		: !_depths.Any(depth => depth.Key.Texture == view.Memory[0] && !depth.Value);

	// Whether a bind group is set with an offset when it needs one.
	private void CheckGroup(string label, Item group, uint? offset)
	{
		if (offset % 256 is > 0)
			Mistakes.Add($"{label}: a bind group with the offset {offset}, not a multiple of 256");
		var hasOffset = group.Layouts[0]!.Bindings.Any(binding => binding.HasOffset);
		if (hasOffset && offset is null)
			Mistakes.Add($"{label}: a bind group without the offset that its layout has");
		else if (!hasOffset && offset is not null)
			Mistakes.Add($"{label}: a bind group with an offset that its layout does not have");
	}

	// Whether what is in a buffer is known to be there: a dispatch of an earlier frame may have been dropped with it.
	private bool IsWritten(Item buffer) => buffer.IsOfCpu || _dispatched.Contains(buffer);

	private bool IsLostDepth(Item view) => view.Format == TextureFormat.Depth32Float && !IsKept(view);

	/// <summary>Uses those that the pipeline has, and gives them.</summary>
	private List<Item> UseGroups(string label, string what, Item pipeline, Dictionary<int, Item> groups)
	{
		List<Item> used = [];
		for (var i = 0; i < pipeline.Layouts.Length; i++)
		{
			// One whose layout has other bindings is not the pipeline's.
			if (groups.TryGetValue(i, out var group) && group.Layouts[0]!.Bindings.AsSpan().SequenceEqual(pipeline.Layouts[i]!.Bindings))
			{
				Use(group);
				used.Add(group);
			}
			else
				Mistakes.Add($"{label}: a {what} without bind group {i} of its pipeline");
		}
		return used;
	}

	private void EndFrame()
	{
		_used.Clear();
		_dispatched.Clear();
		_depths.Clear();
	}

	protected override BufferId MakeBuffer(string label, BufferUsage usage, ulong size)
	{
		Called();
		if (usage.HasFlag(BufferUsage.Indirect) && !(HasCompute && HasIndirect))
			Mistakes.Add($"{label}: a buffer for {usage}, without CanDrawIndirect");
		return new(Add(new(label) { BufferUsage = usage, Size = size }));
	}

	protected override TextureId MakeTexture(string label, in TextureDescriptor texture)
	{
		Called();
		if (!HasPrepass && texture.Format is TextureFormat.Rg16Float or TextureFormat.Rgb10a2Unorm)
			Mistakes.Add($"{label}: a texture in {texture.Format}, without CanPrepass");
		if (!HasCompute && (texture.Format is TextureFormat.R32Float or TextureFormat.R32Uint || texture.Usage.HasFlag(TextureUsage.Storage)))
			Mistakes.Add($"{label}: a texture in {texture.Format} for {texture.Usage}, without CanCompute");
		return new(Add(new(label) { Format = texture.Format, Usage = texture.Usage, Layers = texture.Layers, Samples = texture.Samples, Levels = texture.MipLevels }));
	}

	protected override TextureViewId MakeView(string label, TextureId texture, in ViewDescriptor view)
	{
		Called();
		if (Find(texture.Value, $"{label}: a view of a texture") is not { } of)
			return default;
		if (view.Kind == ViewKind.Single && view.Layer >= of.Layers)
			Mistakes.Add($"{label}: a view of layer {view.Layer} of a texture that has {of.Layers}");
		if (view.Kind == ViewKind.CubeArray && of.Layers % 6 != 0)
			Mistakes.Add($"{label}: a view of cubes of a texture that has {of.Layers} layers, not six for each");
		if (view.Kind == ViewKind.Cube && of.Layers != 6)
			Mistakes.Add($"{label}: a view of a cube of a texture that has {of.Layers} layers, not six");
		var kind = view.Kind switch
		{
			ViewKind.Array => view.Format == TextureFormat.Depth32Float ? BindingKind.DepthTextureArray : BindingKind.TextureArray,
			ViewKind.CubeArray => view.Format == TextureFormat.Depth32Float ? BindingKind.DepthCubeArray : BindingKind.CubeTextureArray,
			ViewKind.Cube => BindingKind.CubeTexture,
			_ when view.Format == TextureFormat.Depth32Float => of.Samples > 1 ? BindingKind.MultisampledDepthTexture : BindingKind.DepthTexture,
			_ when of.Samples > 1 => BindingKind.MultisampledTexture,
			_ when view.Format == TextureFormat.R32Float => BindingKind.UnfilteredTexture,
			_ when view.Format == TextureFormat.R32Uint => BindingKind.UintTexture,
			_ => BindingKind.Texture,
		};
		return new(Add(new(label) { Format = view.Format, Memory = [of], Kind = kind, Layer = view.Kind == ViewKind.Single ? view.Layer : null, Level = view.Level }));
	}

	protected override SamplerId MakeSampler(string label, in SamplerDescriptor sampler)
	{
		Called();
		return new(Add(new(label) { Kind = sampler.Compares ? BindingKind.ComparisonSampler : BindingKind.Sampler }));
	}

	protected override BindGroupLayoutId MakeLayout(string label, ReadOnlySpan<BindingLayout> bindings)
	{
		Called();
		foreach (ref readonly var binding in bindings)
		{
			if (!HasPrepass && binding.Kind is BindingKind.DepthTexture or BindingKind.MultisampledDepthTexture or BindingKind.MultisampledTexture)
				Mistakes.Add($"{label}: a layout with a {binding.Kind}, without CanPrepass");
			var isStorage = binding.Kind == BindingKind.StorageTexture;
			if (!HasCompute && (isStorage || binding.Kind is BindingKind.UnfilteredTexture or BindingKind.UintTexture || binding.Stages.HasFlag(ShaderStages.Compute)))
				Mistakes.Add($"{label}: a layout with a {binding.Kind} for {binding.Stages}, without CanCompute");
			else if (isStorage && (binding.Stages != ShaderStages.Compute || binding.Format is not (TextureFormat.R32Float or TextureFormat.R32Uint)))
				Mistakes.Add($"{label}: a layout with a {binding.Kind} in {binding.Format} for {binding.Stages}, which CanCompute does not promise");
			else if (binding.Kind == BindingKind.StorageWrite && binding.Stages == ShaderStages.Fragment)
			{
				if (!HasFragmentWrites)
					Mistakes.Add($"{label}: a layout with a {binding.Kind} for {binding.Stages}, without CanWriteInFragments");
			}
			else if (binding.Kind == BindingKind.StorageWrite && !HasIndirect)
				Mistakes.Add($"{label}: a layout with a {binding.Kind} for {binding.Stages}, without CanDrawIndirect");
			else if (binding.Kind == BindingKind.StorageWrite && binding.Stages != ShaderStages.Compute)
				Mistakes.Add($"{label}: a layout with a {binding.Kind} for {binding.Stages}, which CanDrawIndirect does not promise");
		}
		return new(Add(new(label) { Bindings = [.. bindings.ToArray().OrderBy(binding => binding.Slot)] }));
	}

	protected override BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings)
	{
		Called();
		var isGood = true;
		var of = Find(layout.Value, $"{label}: a bind group with a layout");
		List<Item> memory = [], views = [], written = [], writtenBuffers = [];
		foreach (ref readonly var binding in bindings)
		{
			if (binding.Offset % 256 != 0)
				Mistakes.Add($"{label}: a bind group with a buffer from {binding.Offset} on, not from a multiple of 256");
			var id = binding.Buffer.IsNotNull ? binding.Buffer.Value : binding.View.IsNotNull ? binding.View.Value : binding.Sampler.Value;
			if (Find(id, $"{label}: a bind group with something at binding {binding.Slot}") is not { } item)
			{
				isGood = false;
				continue;
			}
			var slot = binding.Slot;
			var wanted = of?.Bindings.First(wanted => wanted.Slot == slot) ?? default;
			// Any view of one layer can be one, if its texture is for that.
			var isWritten = wanted.Kind == BindingKind.StorageTexture && item.Layer is not null;
			if (isWritten && wanted.Format != item.Format)
				Mistakes.Add($"{label}: a bind group with a storage texture in {item.Format} at binding {slot}, which is in {wanted.Format}");
			if (isWritten && item.Level is null && item.Memory[0].Levels > 1)
				Mistakes.Add($"{label}: a bind group with a storage texture of several levels at binding {slot}");
			if (binding.Buffer.IsNull && of is not null && !isWritten && wanted.Kind != item.Kind)
				Mistakes.Add($"{label}: a bind group with a {item.Kind} at binding {slot}, which is a {wanted.Kind}");
			if (binding.View.IsNotNull)
			{
				(isWritten ? written : views).Add(item);
				var usage = isWritten ? TextureUsage.Storage : TextureUsage.Sampled;
				if (!item.Memory[0].Usage.HasFlag(usage))
					Mistakes.Add($"{label}: a bind group with a texture without {usage} at binding {slot}");
			}
			if (wanted.Kind is BindingKind.Storage or BindingKind.StorageWrite && binding.Buffer.IsNotNull)
			{
				if (!item.BufferUsage.HasFlag(BufferUsage.Storage))
					Mistakes.Add($"{label}: a bind group with a buffer without Storage at binding {slot}");
				if ((binding.Size ?? item.Size - binding.Offset) is var bytes && bytes % 4 != 0)
					Mistakes.Add($"{label}: a bind group with {bytes} bytes of a storage buffer at binding {slot}, not a multiple of 4");
				if (wanted.Kind == BindingKind.StorageWrite)
					writtenBuffers.Add(item);
			}
			if (binding.Buffer.IsNotNull)
				memory.Add(item);
			else
				memory.AddRange(item.Memory); // of a sampler there is none
		}
		return of is not null && isGood ? new(Add(new(label) { Layouts = [of], Memory = [.. memory], Views = [.. views], Written = [.. written], WrittenBuffers = [.. writtenBuffers] })) : default;
	}

	protected override PipelineId MakePipeline(string label, in PipelineDescriptor pipeline)
	{
		Called();
		if (pipeline.ClampsDepth)
			Clamping.Add(label);
		Defines.UnionWith(pipeline.Vertex.Defines);
		// One that draws depth alone may have no fragment shader.
		Defines.UnionWith(pipeline.Fragment.Defines ?? []);
		Shaders.Add(pipeline.Vertex.Source);
		Shaders.Add(pipeline.Fragment.Source ?? "");
		var layouts = Array.ConvertAll(pipeline.Groups, group => Find(group.Value, $"{label}: a pipeline with a layout"));
		return layouts.Contains(null) ? default : new(Add(new(label) { Format = pipeline.Format, SecondFormat = pipeline.SecondFormat, Layouts = layouts, Buffers = pipeline.Buffers.Length }));
	}

	protected override ComputePipelineId MakeComputePipeline(string label, in ComputePipelineDescriptor pipeline)
	{
		Called();
		ComputeShaders.Add(pipeline.Shader.Source);
		var layouts = Array.ConvertAll(pipeline.Groups, group => Find(group.Value, $"{label}: a compute pipeline with a layout"));
		if (layouts.Sum(layout => layout?.Bindings.Count(binding => binding.Kind == BindingKind.StorageTexture) ?? 0) is > 4 and var count)
			Mistakes.Add($"{label}: a compute pipeline that writes {count} textures at once, which CanCompute does not promise");
		if (layouts.Sum(layout => layout?.Bindings.Count(binding => binding.Kind is BindingKind.Storage or BindingKind.StorageWrite && binding.Stages.HasFlag(ShaderStages.Compute)) ?? 0) is > 8 and var buffers)
			Mistakes.Add($"{label}: a compute pipeline with {buffers} storage buffers, which CanDrawIndirect does not promise");
		return layouts.Contains(null) ? default : new(Add(new(label) { Layouts = layouts }));
	}

	protected override void Free(BufferId buffer) => Free(buffer.Value, "a buffer");
	protected override void Free(TextureId texture) => Free(texture.Value, "a texture");
	protected override void Free(TextureViewId view) => Free(view.Value, "a view");
	protected override void Free(SamplerId sampler) => Free(sampler.Value, "a sampler");
	protected override void Free(BindGroupLayoutId layout) => Free(layout.Value, "a layout");
	protected override void Free(BindGroupId group) => Free(group.Value, "a bind group");
	protected override void Free(PipelineId pipeline) => Free(pipeline.Value, "a pipeline");
	protected override void Free(ComputePipelineId pipeline) => Free(pipeline.Value, "a compute pipeline");

	private void Free(nint id, string what)
	{
		Called();
		if (Find(id, $"release of {what}") is not { } item)
			return;
		_items.Remove(id);
		if (_pass.Has(item) || _compute.Has(item))
			Mistakes.Add($"{item.Label}: {what} was released in the pass that uses it");
	}

	protected override void Write(BufferId buffer, ulong offset, ReadOnlySpan<byte> data)
	{
		if (Write(buffer.Value, "a buffer") is not { } item)
			return;
		if (offset % 4 != 0)
			Mistakes.Add($"{item.Label}: a buffer was written at {offset}, not at a multiple of 4");
		if (data.Length % 4 != 0)
			Mistakes.Add($"{item.Label}: a buffer was written with {data.Length} bytes, not a multiple of 4");
		item.IsOfCpu = true;
		if (KeepsData)
		{
			Writes.Add((item.Label, offset, data.Length));
			// A new one, as draws of the last frame may be looked at that had the old.
			var all = new byte[Math.Max(item.Data?.Length ?? 0, (int)offset + data.Length)];
			item.Data?.CopyTo(all, 0);
			data.CopyTo(all.AsSpan((int)offset));
			item.Data = all;
		}
	}

	protected override void Write(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow, int layer)
	{
		if (Write(texture.Value, "a texture") is { } item && layer >= item.Layers)
			Mistakes.Add($"{item.Label}: a texture was written in layer {layer}, and has {item.Layers}");
	}

	private Item? Write(nint id, string what)
	{
		Called();
		var item = Find(id, $"write into {what}");
		if (item is not null && _used.Contains(item))
			Mistakes.Add($"{item.Label}: {what} was written after a command of the frame used it");
		return item;
	}

	protected override byte[]? Read(TextureId texture, int width, int height)
	{
		Called();
		return Find(texture.Value, "read of a texture") is null ? null : new byte[width * height * 4];
	}

	/// <summary>Those that were begun and not disposed.</summary>
	public readonly List<TextureRead> Reads = [];

	/// <summary>Whether reads end that were begun. While it is false, the pixels are on their way.</summary>
	public bool ReadsEnd = true;

	private sealed class BlankRead(BlankDevice device, byte[]? pixels) : TextureRead
	{
		public override bool IsDone(out byte[]? result)
		{
			result = device.ReadsEnd ? pixels : null;
			return device.ReadsEnd;
		}

		public override void Dispose() => Assert.True(device.Reads.Remove(this));
	}

	protected override TextureRead BeginRead(TextureId texture, int width, int height)
	{
		BlankRead read = new(this, Read(texture, width, height));
		Reads.Add(read);
		return read;
	}

	protected override void StartFrame()
	{
		Called();
		Passes.Clear();
		DepthLoads.Clear();
		Commands.Clear();
		Drawn.Clear();
		Draws = 0;
	}

	protected override PassEncoder StartPass(string label, in PassDescriptor pass)
	{
		Called();
		Passes.Add(label);
		Labels.Add(label);
		if (pass.LoadDepth)
			DepthLoads.Add(label);
		if (KeepsCommands)
			Commands.Add($"{label}: {pass.Load} depth {pass.LoadDepth} {pass.KeepDepth}");
		_pass.Start(label, pass);
		return _pass;
	}

	protected override ComputeEncoder StartComputePass(string label)
	{
		Called();
		Passes.Add(label);
		Labels.Add(label);
		if (KeepsCommands)
			Commands.Add(label);
		_compute.Start(label);
		return _compute;
	}

	protected override void Copy(TextureId from, int x, int y, TextureId to, int width, int height)
	{
		Called();
		var source = Find(from.Value, "copy from a texture");
		var target = Find(to.Value, "copy to a texture");
		if (source is null || target is null)
			return;
		Use(source);
		Use(target);
		if (source == target)
			Mistakes.Add($"{source.Label}: a copy of a texture onto itself");
		if (!source.Usage.HasFlag(TextureUsage.CopySource))
			Mistakes.Add($"{source.Label}: a copy from a texture without CopySource");
		if (!target.Usage.HasFlag(TextureUsage.CopyTarget))
			Mistakes.Add($"{target.Label}: a copy to a texture without CopyTarget");
		if (Bytes(source.Format) != Bytes(target.Format))
			Mistakes.Add($"copy of {source.Format} into {target.Format}");

		// The two of RGBA8 count as one.
		static TextureFormat Bytes(TextureFormat format) => format == TextureFormat.Rgba8UnormSrgb ? TextureFormat.Rgba8Unorm : format;
	}

	protected override bool Check()
	{
		Called();
		return Errors.Lost is null;
	}

	protected override bool Submit()
	{
		Called();
		EndFrame();
		return Errors.Lost is null;
	}

	protected override void Drop()
	{
		Called();
		EndFrame();
	}

	// Every window is there and good.
	protected override bool Configure(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format)
	{
		Called();
		if (HasWindows)
			Windows.Remove(window);
		else
			Windows.Clear();
		Windows.Add(window);
		format = TextureFormat.Bgra8Unorm;
		return true;
	}

	protected override bool Acquire(out TextureViewId view)
	{
		Called();
		view = new(_windowView = Add(new("window view") { Format = TextureFormat.Bgra8Unorm, Memory = [new("window")] }));
		return true;
	}

	protected override void Present()
	{
		Called();
		if (_items.Remove(_windowView))
			Presented.Add(Windows[^1]);
	}

	protected override void FreeWindow()
	{
		Called();
		Windows.Clear();
	}

	protected override void FreeWindow(WindowHandle window)
	{
		Called();
		Windows.Remove(window);
	}

	/// <summary>One object for all passes, as one is open at a time.</summary>
	private sealed class Pass(BlankDevice device) : PassEncoder
	{
		// All that the pass was given.
		private readonly HashSet<Item> _given = [];
		// The views that it draws into.
		private readonly List<Item> _targets = [];
		private readonly Dictionary<int, Item> _groups = [], _buffers = [];
		private Item? _pipeline, _indices;
		private TextureFormat _format, _secondFormat;
		private string _label = "";

		public bool Has(Item item) => _given.Contains(item);

		public void Start(string label, in PassDescriptor pass)
		{
			_label = label;
			_format = pass.Target.IsNull ? TextureFormat.None : Take(pass.Target.Value, "a target")?.Format ?? TextureFormat.None;
			_secondFormat = pass.Second.IsNull ? TextureFormat.None : Take(pass.Second.Value, "a second target")?.Format ?? TextureFormat.None;
			if (pass.Resolve.IsNotNull)
				Take(pass.Resolve.Value, "a target to resolve to");
			if (pass.Depth.IsNotNull && Take(pass.Depth.Value, "a depth buffer") is { } depth)
			{
				if (pass.LoadDepth && !device.IsKept(depth))
					Mistake("it goes on with a depth that no pass of the frame kept");
				device._depths[(depth.Memory[0], depth.Layer ?? 0)] = pass.KeepDepth;
			}
			if (!device.HasPrepass && pass.LoadDepth)
				Mistake("it goes on with a depth, without CanPrepass");
			if (!device.HasPrepass && pass.KeepDepth && pass.Target.IsNotNull)
				Mistake("it keeps the depth of a pass with colours, without CanPrepass");
			_targets.AddRange(_given);
			foreach (var target in _targets)
			{
				device.Use(target);
				if (target.Kind is BindingKind.DepthTextureArray or BindingKind.TextureArray or BindingKind.DepthCubeArray or BindingKind.CubeTextureArray or BindingKind.CubeTexture)
					Mistake("it draws into all layers of a texture at once");
			}
		}

		private Item? Take(nint id, string what)
		{
			var item = device.Find(id, $"{_label}: {what}");
			if (item is not null)
				_given.Add(item);
			return item;
		}

		// Another level or layer of the texture may be read.
		private bool IsTarget(Item view) => _targets.Any(target => target.Memory[0] == view.Memory[0]
			&& (target.Layer is null || view.Layer is null || target.Layer == view.Layer) && (target.Level is null || view.Level is null || target.Level == view.Level));

		private void Mistake(string mistake) => device.Mistakes.Add($"{_label}: {mistake}");

		protected override void RecordPipeline(PipelineId pipeline)
		{
			_pipeline = Take(pipeline.Value, "a pipeline");
			if (device.KeepsCommands)
				device.Commands.Add($"pipeline {_pipeline?.Label}");
			if (_pipeline is not null && _pipeline.Format != _format)
				Mistake($"a pipeline for {_pipeline.Format} in a pass over {_format}");
			if (_pipeline is not null && _pipeline.SecondFormat != _secondFormat)
				Mistake($"a pipeline for {_pipeline.SecondFormat} as the second format in a pass with {_secondFormat}");
		}

		protected override void RecordBindGroup(int index, BindGroupId group, uint? offset)
		{
			if (Take(group.Value, "a bind group") is not { } item)
				return;
			_groups[index] = item;
			if (device.KeepsCommands)
				device.Commands.Add($"group {index} {item.Label} {offset}");
			device.CheckGroup(_label, item, offset);
			foreach (var view in item.Views)
			{
				if (IsTarget(view))
					Mistake("a bind group with a texture that the pass draws into");
				else if (device.IsLostDepth(view))
					Mistake("a bind group with a depth that no pass of the frame kept");
			}
		}

		protected override void RecordVertexBuffer(int slot, BufferId buffer, ulong offset, ulong? size)
		{
			if (Take(buffer.Value, "a vertex buffer") is { } item)
			{
				_buffers[slot] = item;
				if (device.KeepsCommands)
					device.Commands.Add($"buffer {slot} {item.Label} {offset} {size}");
			}
		}

		protected override void RecordIndexBuffer(BufferId buffer, ulong offset, ulong? size) => _indices = Take(buffer.Value, "an index buffer");

		protected override void RecordViewport(float x, float y, float width, float height) { }
		protected override void RecordScissor(int x, int y, int width, int height) => device.Scissors.Add((x, y, width, height));

		protected override void RecordDraw(int vertices, int instances, int firstInstance) => Draw(instances, firstInstance);

		protected override void RecordDrawIndexed(int indices, int instances, int firstInstance, int firstIndex, int baseVertex)
		{
			UseIndices();
			if (device.KeepsCommands)
				device.Commands.Add($"indices {indices} {firstIndex} {baseVertex}");
			Draw(instances, firstInstance);
		}

		protected override void RecordDrawIndexedIndirect(BufferId draws, ulong offset, int count)
		{
			UseIndices();
			if (Take(draws.Value, "a buffer of draws") is { } item)
			{
				device.Use(item);
				var bytes = (ulong)count * 20;
				if (!item.BufferUsage.HasFlag(BufferUsage.Indirect))
					Mistake("an indirect draw from a buffer without Indirect");
				else if (bytes > item.Size || offset > item.Size - bytes)
					Mistake("an indirect draw beyond the end of its buffer");
				else if (!device.IsWritten(item))
					Mistake("an indirect draw with numbers that neither the CPU nor a dispatch of the frame wrote");
			}
			Draw(0, 0, new(draws, offset, count));
		}

		private void UseIndices()
		{
			if (_indices is null)
				Mistake("a draw without an index buffer");
			else
				device.Use(_indices);
		}

		private void Draw(int instances, int firstInstance, IndirectCall? indirect = null)
		{
			device.Draws++;
			if (device.KeepsCommands)
				device.Commands.Add($"draw {instances} {firstInstance} {indirect?.Offset} {indirect?.Count}");
			if (_pipeline is null)
			{
				Mistake("a draw without a pipeline");
				return;
			}
			if (device.KeepsData)
				device.Drawn.Add(new(device.Passes.Count - 1, firstInstance, instances, _buffers.Where(buffer => buffer.Key < _pipeline.Buffers).ToDictionary(buffer => buffer.Key, buffer => buffer.Value.Data ?? []), indirect));
			device.UseGroups(_label, "draw", _pipeline, _groups);
			for (var i = 0; i < _pipeline.Buffers; i++)
			{
				if (!_buffers.TryGetValue(i, out var buffer))
				{
					Mistake($"a draw without vertex buffer {i} of its pipeline");
					continue;
				}
				device.Use(buffer);
				if (indirect is not null && !device.IsWritten(buffer))
					Mistake($"an indirect draw with a vertex buffer {i} that neither the CPU nor a dispatch of the frame wrote");
			}
		}

		protected override void RecordEnd()
		{
			_given.Clear();
			_targets.Clear();
			_groups.Clear();
			_buffers.Clear();
			(_pipeline, _indices) = (null, null);
		}
	}

	/// <summary>The same for compute passes.</summary>
	private sealed class ComputePass(BlankDevice device) : ComputeEncoder
	{
		private readonly HashSet<Item> _given = [];
		private readonly Dictionary<int, Item> _groups = [];
		private Item? _pipeline;
		private string _label = "";

		public bool Has(Item item) => _given.Contains(item);

		public void Start(string label) => _label = label;

		private Item? Take(nint id, string what)
		{
			var item = device.Find(id, $"{_label}: {what}");
			if (item is not null)
				_given.Add(item);
			return item;
		}

		private void Mistake(string mistake) => device.Mistakes.Add($"{_label}: {mistake}");

		protected override void RecordPipeline(ComputePipelineId pipeline)
		{
			_pipeline = Take(pipeline.Value, "a pipeline");
			if (device.KeepsCommands)
				device.Commands.Add($"pipeline {_pipeline?.Label}");
		}

		protected override void RecordBindGroup(int index, BindGroupId group, uint? offset)
		{
			if (Take(group.Value, "a bind group") is not { } item)
				return;
			_groups[index] = item;
			if (device.KeepsCommands)
				device.Commands.Add($"group {index} {item.Label} {offset}");
			device.CheckGroup(_label, item, offset);
			if (item.Views.Any(device.IsLostDepth))
				Mistake("a bind group with a depth that no pass of the frame kept");
		}

		protected override void RecordDispatch(int x, int y, int z)
		{
			if (device.KeepsCommands)
				device.Commands.Add($"dispatch {x} {y} {z}");
			if (_pipeline is null)
			{
				Mistake("a dispatch without a pipeline");
				return;
			}
			var groups = device.UseGroups(_label, "dispatch", _pipeline, _groups);
			Item[] written = [.. groups.SelectMany(group => group.Written)];
			if (groups.SelectMany(group => group.Views).Any(read => written.Any(view => view.Memory[0] == read.Memory[0])))
				Mistake("a dispatch that reads a texture that it writes");
			if (written.DistinctBy(view => (view.Memory[0], view.Layer, view.Level ?? 0)).Count() < written.Length)
				Mistake("a dispatch that writes the same level of a texture twice");
			foreach (var buffer in groups.SelectMany(group => group.WrittenBuffers).Distinct())
			{
				if (groups.SelectMany(group => group.Memory).Count(bound => bound == buffer) > 1)
					Mistake("a dispatch that has a buffer that it writes at two bindings");
				buffer.IsOfCpu = false;
				device._dispatched.Add(buffer);
			}
		}

		protected override void RecordEnd()
		{
			_given.Clear();
			_groups.Clear();
			_pipeline = null;
		}
	}
}
