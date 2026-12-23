using System.Runtime.CompilerServices;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>
/// A device that needs no GPU and draws nothing. It keeps a table of what was made, and notes in <see cref="Mistakes"/> where its callers break
/// their promises to a <see cref="RenderDevice"/>, but for what that sees itself and adds to <see cref="RenderDevice.Errors"/>. It does not look at
/// sizes, the samples of targets and pipelines, shaders, whether a pass has the depth that its pipelines use, and what buffers and textures were made for, except textures
/// that are copied or read. It uses what every other project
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
		public int Layers, Samples;
		/// <summary>What a view shows of its texture; all when null.</summary>
		public int? Layer, Level;
		/// <summary>What a view or a sampler can be bound as.</summary>
		public BindingKind Kind;
		/// <summary>Of a layout, by their slots.</summary>
		public BindingLayout[] Bindings = [];
		/// <summary>Of a pipeline by their number, and the one of a bind group.</summary>
		public Item?[] Layouts = [];
		/// <summary>Of a bind group.</summary>
		public Item[] Views = [];
		/// <summary>The vertex buffers of a pipeline.</summary>
		public int Buffers;
		/// <summary>The buffers and textures that the GPU reads or writes through it. None for a buffer or texture, which is that itself.</summary>
		public Item[] Memory = [];
	}

	private readonly Dictionary<nint, Item> _items = [];
	// Buffers and textures that a command of this frame uses.
	private readonly HashSet<Item> _used = [];
	// The layers of depth textures that a pass of this frame drew, and whether the last one kept it.
	private readonly Dictionary<(Item Texture, int Layer), bool> _depths = [];
	private readonly Pass _pass;
	private nint _last, _windowView;

	public BlankDevice() => _pass = new(this);

	/// <summary>What callers did wrong.</summary>
	public readonly List<string> Mistakes = [];

	/// <summary>All that was asked of it, by the names of the methods it implements.</summary>
	public readonly List<string> Calls = [];

	/// <summary>For each time it was closed, how many objects were live.</summary>
	public readonly List<int> Disposals = [];

	/// <summary>The labels of the passes of the last frame.</summary>
	public readonly List<string> Passes = [];

	/// <summary>Those of them that went on with the depth of an earlier one.</summary>
	public readonly List<string> DepthLoads = [];

	/// <summary>The labels of the pipelines that clamp depth.</summary>
	public readonly List<string> Clamping = [];

	/// <summary>What it says of <see cref="RenderDevice.CanClampDepth"/>.</summary>
	public bool HasDepthClamp = true;

	/// <summary>What it says of <see cref="RenderDevice.CanReadCubeArrays"/>.</summary>
	public bool HasCubeArrays = true;

	/// <summary>What it says of <see cref="RenderDevice.CanPrepass"/>.</summary>
	public bool HasPrepass = true;

	/// <summary>The draws of the last frame.</summary>
	public int Draws { get; private set; }

	/// <summary>The labels of what was made and not released.</summary>
	public IEnumerable<string> Live => _items.Values.Select(item => item.Label);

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

	public override bool CanClampDepth => HasDepthClamp;

	public override bool CanReadCubeArrays => HasCubeArrays;

	public override bool CanPrepass => HasPrepass;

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

	private void EndFrame()
	{
		_used.Clear();
		_depths.Clear();
	}

	protected override BufferId MakeBuffer(string label, BufferUsage usage, ulong size)
	{
		Called();
		return new(Add(new(label)));
	}

	protected override TextureId MakeTexture(string label, in TextureDescriptor texture)
	{
		Called();
		if (!HasPrepass && texture.Format is TextureFormat.Rg16Float or TextureFormat.Rgb10a2Unorm)
			Mistakes.Add($"{label}: a texture in {texture.Format}, without CanPrepass");
		return new(Add(new(label) { Format = texture.Format, Usage = texture.Usage, Layers = texture.Layers, Samples = texture.Samples }));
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
			ViewKind.Array => BindingKind.DepthTextureArray,
			ViewKind.CubeArray => BindingKind.DepthCubeArray,
			ViewKind.Cube => BindingKind.CubeTexture,
			_ when view.Format == TextureFormat.Depth32Float => of.Samples > 1 ? BindingKind.MultisampledDepthTexture : BindingKind.DepthTexture,
			_ => of.Samples > 1 ? BindingKind.MultisampledTexture : BindingKind.Texture,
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
		}
		return new(Add(new(label) { Bindings = [.. bindings.ToArray().OrderBy(binding => binding.Slot)] }));
	}

	protected override BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings)
	{
		Called();
		var isGood = true;
		var of = Find(layout.Value, $"{label}: a bind group with a layout");
		List<Item> memory = [], views = [];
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
			if (binding.Buffer.IsNull && of?.Bindings.First(wanted => wanted.Slot == slot) is { } wanted && wanted.Kind != item.Kind)
				Mistakes.Add($"{label}: a bind group with a {item.Kind} at binding {slot}, which is a {wanted.Kind}");
			if (binding.View.IsNotNull)
			{
				views.Add(item);
				if (!item.Memory[0].Usage.HasFlag(TextureUsage.Sampled))
					Mistakes.Add($"{label}: a bind group with a texture without Sampled at binding {slot}");
			}
			if (binding.Buffer.IsNotNull)
				memory.Add(item);
			else
				memory.AddRange(item.Memory); // of a sampler there is none
		}
		return of is not null && isGood ? new(Add(new(label) { Layouts = [of], Memory = [.. memory], Views = [.. views] })) : default;
	}

	protected override PipelineId MakePipeline(string label, in PipelineDescriptor pipeline)
	{
		Called();
		if (pipeline.ClampsDepth)
			Clamping.Add(label);
		var layouts = Array.ConvertAll(pipeline.Groups, group => Find(group.Value, $"{label}: a pipeline with a layout"));
		return layouts.Contains(null) ? default : new(Add(new(label) { Format = pipeline.Format, SecondFormat = pipeline.SecondFormat, Layouts = layouts, Buffers = pipeline.Buffers.Length }));
	}

	protected override void Free(BufferId buffer) => Free(buffer.Value, "a buffer");
	protected override void Free(TextureId texture) => Free(texture.Value, "a texture");
	protected override void Free(TextureViewId view) => Free(view.Value, "a view");
	protected override void Free(SamplerId sampler) => Free(sampler.Value, "a sampler");
	protected override void Free(BindGroupLayoutId layout) => Free(layout.Value, "a layout");
	protected override void Free(BindGroupId group) => Free(group.Value, "a bind group");
	protected override void Free(PipelineId pipeline) => Free(pipeline.Value, "a pipeline");

	private void Free(nint id, string what)
	{
		Called();
		if (Find(id, $"release of {what}") is not { } item)
			return;
		_items.Remove(id);
		if (_pass.Has(item))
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

	protected override void StartFrame()
	{
		Called();
		Passes.Clear();
		DepthLoads.Clear();
		Draws = 0;
	}

	protected override PassEncoder StartPass(string label, in PassDescriptor pass)
	{
		Called();
		Passes.Add(label);
		if (pass.LoadDepth)
			DepthLoads.Add(label);
		_pass.Start(label, pass);
		return _pass;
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
		_items.Remove(_windowView);
	}

	protected override void FreeWindow() => Called();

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
				if (target.Kind is BindingKind.DepthTextureArray or BindingKind.DepthCubeArray or BindingKind.CubeTexture)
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
			if (_pipeline is not null && _pipeline.Format != _format)
				Mistake($"a pipeline for {_pipeline.Format} in a pass over {_format}");
			if (_pipeline is not null && _pipeline.SecondFormat != _secondFormat)
				Mistake($"a pipeline for {_pipeline.SecondFormat} as the second format in a pass with {_secondFormat}");
		}

		protected override void RecordBindGroup(int index, BindGroupId group, uint? offset)
		{
			if (offset % 256 is > 0)
				Mistake($"a bind group with the offset {offset}, not a multiple of 256");
			if (Take(group.Value, "a bind group") is not { } item)
				return;
			_groups[index] = item;
			var hasOffset = item.Layouts[0]!.Bindings.Any(binding => binding.HasOffset);
			if (hasOffset && offset is null)
				Mistake("a bind group without the offset that its layout has");
			else if (!hasOffset && offset is not null)
				Mistake("a bind group with an offset that its layout does not have");
			foreach (var view in item.Views)
			{
				if (IsTarget(view))
					Mistake("a bind group with a texture that the pass draws into");
				else if (view.Format == TextureFormat.Depth32Float && !device.IsKept(view))
					Mistake("a bind group with a depth that no pass of the frame kept");
			}
		}

		protected override void RecordVertexBuffer(int slot, BufferId buffer, ulong offset, ulong? size)
		{
			if (Take(buffer.Value, "a vertex buffer") is { } item)
				_buffers[slot] = item;
		}

		protected override void RecordIndexBuffer(BufferId buffer, ulong offset, ulong? size) => _indices = Take(buffer.Value, "an index buffer");

		protected override void RecordViewport(float x, float y, float width, float height) { }
		protected override void RecordScissor(int x, int y, int width, int height) { }

		protected override void RecordDraw(int vertices, int instances, int firstInstance) => Draw();

		protected override void RecordDrawIndexed(int indices, int instances, int firstInstance)
		{
			if (_indices is null)
				Mistake("a draw without an index buffer");
			else
				device.Use(_indices);
			Draw();
		}

		private void Draw()
		{
			device.Draws++;
			if (_pipeline is null)
			{
				Mistake("a draw without a pipeline");
				return;
			}
			for (var i = 0; i < _pipeline.Layouts.Length; i++)
			{
				// One whose layout has other bindings is not the pipeline's.
				if (_groups.TryGetValue(i, out var group) && group.Layouts[0]!.Bindings.AsSpan().SequenceEqual(_pipeline.Layouts[i]!.Bindings))
					device.Use(group);
				else
					Mistake($"a draw without bind group {i} of its pipeline");
			}
			for (var i = 0; i < _pipeline.Buffers; i++)
			{
				if (_buffers.TryGetValue(i, out var buffer))
					device.Use(buffer);
				else
					Mistake($"a draw without vertex buffer {i} of its pipeline");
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
}
