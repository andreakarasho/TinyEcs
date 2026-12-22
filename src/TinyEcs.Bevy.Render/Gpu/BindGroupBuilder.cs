using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>Collects what a bind group holds. Texture and sampler come from an image; both stages of a shader see all of it.</summary>
public readonly ref struct BindGroupBuilder
{
	private readonly BindGroups _groups;

	internal BindGroupBuilder(BindGroups groups) => _groups = groups;

	/// <summary>
	/// A <c>var&lt;uniform&gt;</c>. The fields of <typeparamref name="T"/> must lie as WGSL lays them out: a
	/// <c>vec3f</c> or <c>vec4f</c> starts at a multiple of 16 bytes, a <c>vec2f</c> of 8.
	/// </summary>
	public void Uniform<T>(uint binding, in T value) where T : unmanaged
		=> _groups.AddUniform(binding, MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value)));

	/// <summary>A <c>texture_2d&lt;f32&gt;</c>.</summary>
	public void Texture(uint binding, Handle<Image> image) => _groups.Add(binding, BindingKind.Texture, image);

	/// <summary>A <c>sampler</c>, as the image asks to be sampled.</summary>
	public void Sampler(uint binding, Handle<Image> image) => _groups.Add(binding, BindingKind.Sampler, image);
}

internal enum BindingKind { Uniform, Texture, Sampler }

/// <summary>The layout of a kind of bind group: that of the first one that the GPU took.</summary>
/// <param name="name">Names it in errors.</param>
/// <param name="uiAsBytes">Its shader takes images with <see cref="GpuImage.IsUi"/> as they are, not converted to linear.</param>
internal sealed class BindGroupShape(string name, bool uiAsBytes = false) : IDisposable
{
	internal (uint Binding, BindingKind Kind)[]? Bindings;

	public string Name => name;

	public bool UiAsBytes => uiAsBytes;

	/// <summary>Null before the first bind group, and when the GPU refused its bindings, which was reported.</summary>
	public WGPUBindGroupLayout Layout { get; internal set; }

	public void Dispose()
	{
		if (Layout.IsNotNull)
			wgpuBindGroupLayoutRelease(Layout);
		Layout = default;
	}
}

/// <summary>A bind group with its uniforms, and the images it was made with.</summary>
internal sealed class BoundGroup : IDisposable
{
	internal UniformPage? Page;
	/// <summary>Where its uniforms begin in <see cref="Page"/>.</summary>
	internal int Offset;
	internal int UniformSize;
	internal readonly List<(Handle<Image> Image, uint Version)> Images = [];

	/// <summary>Null while an image of it is not there: what needs it is skipped.</summary>
	public WGPUBindGroup Group { get; internal set; }

	/// <summary>False when it has to be built again, as an image of it was uploaded, added or removed.</summary>
	public bool IsCurrent(GpuImages images)
	{
		foreach (var (handle, version) in Images)
		{
			if ((images.TryGet(handle, out var image) ? image.Version : 0) != version)
				return false;
		}
		return true;
	}

	public void Dispose()
	{
		ReleaseGroup();
		Page?.Free.Push(Offset);
		Page = null;
		UniformSize = 0;
	}

	internal void ReleaseGroup()
	{
		if (Group.IsNotNull)
			wgpuBindGroupRelease(Group);
		Group = default;
	}
}

/// <summary>A buffer that bind groups of one size have their uniforms in, and what is to be in it.</summary>
internal sealed class UniformPage(WGPUBuffer buffer, int size)
{
	public readonly WGPUBuffer Buffer = buffer;
	public readonly byte[] Bytes = new byte[size];
	/// <summary>Offsets that no bind group has.</summary>
	public readonly Stack<int> Free = new();
	/// <summary>What changed since the last <see cref="BindGroups.Upload"/>.</summary>
	public int From = size, To;

	public void Write(int offset, ReadOnlySpan<byte> bytes)
	{
		bytes.CopyTo(Bytes.AsSpan(offset));
		(From, To) = (Math.Min(From, offset), Math.Max(To, offset + bytes.Length));
	}
}

/// <summary>Resource of the render app: makes bind groups. One at a time, from <see cref="Begin"/> to <see cref="End"/>.</summary>
internal sealed class BindGroups(RenderDevice device, GpuImages images) : IDisposable
{
	// What every GPU takes as the offset of a uniform.
	private const int UniformAlignment = 256;
	private const int PageSize = 1 << 16;

	// By the size of what a bind group takes.
	private readonly Dictionary<int, List<UniformPage>> _pages = [];

	private readonly List<(uint Binding, BindingKind Kind, Handle<Image> Image, int Offset, int Size)> _bindings = [];
	private byte[] _uniforms = [];
	private int _uniformSize;

	/// <summary>Whether a uniform changed since the last <see cref="Upload"/>.</summary>
	internal bool HasUnsent
	{
		get
		{
			foreach (var pages in _pages.Values)
			{
				foreach (var page in pages)
				{
					if (page.From < page.To)
						return true;
				}
			}
			return false;
		}
	}

	public BindGroupBuilder Begin()
	{
		_bindings.Clear();
		_uniformSize = 0;
		return new(this);
	}

	/// <summary>
	/// Puts what was bound since <see cref="Begin"/> into <paramref name="group"/>, reusing what it has. False
	/// when an image is not there, or the GPU refused it, which was reported; its group is null then.
	/// </summary>
	/// <exception cref="InvalidOperationException">The bindings are others than those that made the shape.</exception>
	public bool End(BindGroupShape shape, BoundGroup group)
	{
		Match(shape);
		if (shape.Layout.IsNull)
			return false;

		if (_uniformSize != group.UniformSize)
		{
			group.Dispose();
			if (_uniformSize > 0)
			{
				if (PageFor(_uniformSize, shape.Name) is not { } page)
					return false;
				(group.Page, group.Offset) = (page, page.Free.Pop());
			}
			group.UniformSize = _uniformSize;
		}
		group.Page?.Write(group.Offset, _uniforms.AsSpan(0, _uniformSize));

		if (group.Group.IsNotNull && SameImages(group) && group.IsCurrent(images))
			return true;

		group.ReleaseGroup();
		group.Images.Clear();
		var ready = true;
		Span<WGPUBindGroupEntry> entries = stackalloc WGPUBindGroupEntry[_bindings.Count];
		for (var i = 0; i < _bindings.Count; i++)
		{
			var (binding, kind, handle, offset, size) = _bindings[i];
			ref var entry = ref entries[i];
			entry = new() { binding = binding };
			if (kind == BindingKind.Uniform)
			{
				entry.buffer = group.Page!.Buffer;
				entry.offset = (ulong)(group.Offset + offset);
				entry.size = (ulong)size;
				continue;
			}

			ready &= images.TryGet(handle, out var image);
			group.Images.Add((handle, image.Version));
			if (kind == BindingKind.Texture)
				entry.textureView = image.IsUi && shape.UiAsBytes ? image.Unorm : image.View;
			else
				entry.sampler = image.Sampler;
		}
		if (ready)
			group.Group = device.CreateBindGroup(shape.Name, shape.Layout, entries);
		return group.Group.IsNotNull;
	}

	/// <summary>
	/// Copies the uniforms of the frame to the GPU, before its passes. A page at a time: a write costs microseconds
	/// however small it is, six of them on DirectX 12. Releases the pages that no bind group is in, but for one of each size.
	/// </summary>
	public unsafe void Upload()
	{
		foreach (var (size, pages) in _pages)
		{
			var keptEmpty = false;
			for (var i = pages.Count - 1; i >= 0; i--)
			{
				var page = pages[i];
				if (page.Free.Count * size == page.Bytes.Length)
				{
					if (keptEmpty)
					{
						wgpuBufferRelease(page.Buffer);
						pages.RemoveAt(i);
						continue;
					}
					keptEmpty = true;
				}
				if (page.From >= page.To)
					continue;
				fixed (byte* bytes = page.Bytes)
					wgpuQueueWriteBuffer(device.Queue, page.Buffer, (ulong)page.From, bytes + page.From, (nuint)(page.To - page.From));
				(page.From, page.To) = (page.Bytes.Length, 0);
			}
		}
	}

	/// <summary>Releases the uniforms of every bind group.</summary>
	public void Dispose()
	{
		foreach (var pages in _pages.Values)
		{
			foreach (var page in pages)
				wgpuBufferRelease(page.Buffer);
		}
		_pages.Clear();
	}

	// One with a free place; null when the GPU refused another, which was reported.
	private UniformPage? PageFor(int uniformSize, string name)
	{
		var size = (uniformSize + UniformAlignment - 1) / UniformAlignment * UniformAlignment;
		if (!_pages.TryGetValue(size, out var pages))
			_pages.Add(size, pages = []);
		for (var i = pages.Count - 1; i >= 0; i--)
		{
			if (pages[i].Free.Count > 0)
				return pages[i];
		}

		var length = Math.Max(PageSize / size, 1) * size;
		var buffer = device.CreateBuffer(name, WGPUBufferUsage.Uniform | WGPUBufferUsage.CopyDst, (ulong)length);
		if (buffer.IsNull)
			return null;
		var page = new UniformPage(buffer, length);
		for (var offset = length - size; offset >= 0; offset -= size)
			page.Free.Push(offset);
		pages.Add(page);
		return page;
	}

	internal void AddUniform(uint binding, ReadOnlySpan<byte> value)
	{
		var offset = (_uniformSize + UniformAlignment - 1) / UniformAlignment * UniformAlignment;
		// A WGSL struct with a vector ends at a multiple of 16.
		var size = (value.Length + 15) / 16 * 16;
		_uniformSize = offset + size;
		if (_uniforms.Length < _uniformSize)
			Array.Resize(ref _uniforms, Math.Max(_uniformSize, _uniforms.Length * 2));
		var place = _uniforms.AsSpan(offset, size);
		place.Clear();
		value.CopyTo(place);
		_bindings.Add((binding, BindingKind.Uniform, default, offset, size));
	}

	internal void Add(uint binding, BindingKind kind, Handle<Image> image) => _bindings.Add((binding, kind, image, 0, 0));

	private bool SameImages(BoundGroup group)
	{
		var next = 0;
		foreach (var binding in _bindings)
		{
			if (binding.Kind != BindingKind.Uniform && group.Images[next++].Image != binding.Image)
				return false;
		}
		return true;
	}

	private void Match(BindGroupShape shape)
	{
		if (shape.Bindings is { } bindings)
		{
			var same = bindings.Length == _bindings.Count;
			for (var i = 0; same && i < bindings.Length; i++)
				same = bindings[i] == (_bindings[i].Binding, _bindings[i].Kind);
			if (!same)
				throw new InvalidOperationException($"{shape.Name} binds other bindings than the first time. Their numbers, kinds and order have to stay the same.");
			return;
		}

		Span<WGPUBindGroupLayoutEntry> entries = stackalloc WGPUBindGroupLayoutEntry[_bindings.Count];
		for (var i = 0; i < entries.Length; i++)
		{
			ref var entry = ref entries[i];
			entry = new() { binding = _bindings[i].Binding, visibility = WGPUShaderStage.Vertex | WGPUShaderStage.Fragment };
			switch (_bindings[i].Kind)
			{
				case BindingKind.Uniform:
					// A shader that wants more then fails by name when its pipeline is made, not the whole frame at the draw.
					entry.buffer = new() { type = WGPUBufferBindingType.Uniform, minBindingSize = (ulong)_bindings[i].Size };
					break;
				case BindingKind.Texture: entry.texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D }; break;
				default: entry.sampler = new() { type = WGPUSamplerBindingType.Filtering }; break;
			}
		}
		shape.Layout = device.CreateLayout(shape.Name, entries);
		// A refused one is not the shape: the next bind group may be right.
		if (shape.Layout.IsNotNull)
			shape.Bindings = _bindings.ConvertAll(b => (b.Binding, b.Kind)).ToArray();
	}
}
