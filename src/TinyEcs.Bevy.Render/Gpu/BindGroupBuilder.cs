using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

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

	/// <summary>A <c>texture_2d&lt;f32&gt;</c>. A cube or an array is none: it is reported, and what it is for is not drawn.</summary>
	public void Texture(uint binding, Handle<Image> image) => _groups.Add(binding, BindingKind.Texture, image);

	/// <summary>A <c>texture_2d_array&lt;f32&gt;</c>: an image with <see cref="Image.ArrayLayers"/>. Another one is reported, and what it is for is not drawn.</summary>
	public void TextureArray(uint binding, Handle<Image> image) => _groups.Add(binding, BindingKind.TextureArray, image);

	/// <summary>A <c>sampler</c>, as the image asks to be sampled.</summary>
	public void Sampler(uint binding, Handle<Image> image) => _groups.Add(binding, BindingKind.Sampler, image);
}

/// <summary>The layout of a kind of bind group: that of the first one that the GPU took.</summary>
/// <param name="name">Names it in errors.</param>
/// <param name="uiAsBytes">Its shader takes images with <see cref="GpuImage.IsUi"/> as they are, not converted to linear.</param>
internal sealed class BindGroupShape(string name, bool uiAsBytes = false) : IDisposable
{
	internal (uint Binding, BindingKind Kind)[]? Bindings;
	/// <summary>Has the layout.</summary>
	internal RenderDevice? Device;

	public string Name => name;

	public bool UiAsBytes => uiAsBytes;

	/// <summary>Null before the first bind group, and when the GPU refused its bindings, which was reported.</summary>
	public BindGroupLayoutId Layout { get; internal set; }

	public void Dispose()
	{
		Device?.Release(Layout);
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
	/// <summary>Has the group.</summary>
	internal RenderDevice? Device;

	/// <summary>Null while an image of it is not there: what needs it is skipped.</summary>
	public BindGroupId Group { get; internal set; }

	/// <summary>False when it has to be built again, as an image of it was uploaded, added or removed.</summary>
	public bool IsCurrent(GpuImages images)
	{
		foreach (var (handle, version) in Images)
		{
			if ((images.TryGetAny(handle, out var image) ? image.Version : 0) != version)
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
		Device?.Release(Group);
		Group = default;
	}
}

/// <summary>For a drawer: a bind group with one image and its sampler, for each image that it draws.</summary>
/// <param name="kind">Of the image.</param>
internal sealed class ImageGroups(BindGroups groups, BindGroupShape shape, BindingKind kind = BindingKind.Texture) : IDisposable
{
	// By index: a handle that was removed is not extracted, so no two of one index meet.
	private readonly Dictionary<uint, BoundGroup> _groups = [];

	/// <summary>By the index of the handle, after <see cref="Bind"/>. Null when it cannot be drawn.</summary>
	public BindGroupId this[uint image] => _groups[image].Group;

	/// <summary>In each frame: what is bound for an image keeps its texture alive, also when nothing shows it any more.</summary>
	public void Forget(ExtractedAssets<Image> images)
	{
		foreach (var image in images.Removed)
		{
			if (_groups.Remove(image.Index, out var group))
				group.Dispose();
		}
		foreach (var image in images.Changed)
		{
			if (_groups.TryGetValue(image.Index, out var group))
				group.Dispose();
		}
	}

	/// <summary>False while the image is not there: what shows it is skipped.</summary>
	public bool Bind(Handle<Image> image)
	{
		if (!_groups.TryGetValue(image.Index, out var group))
			_groups.Add(image.Index, group = new());
		var builder = groups.Begin();
		if (kind == BindingKind.TextureArray)
			builder.TextureArray(0, image);
		else
			builder.Texture(0, image);
		builder.Sampler(1, image);
		if (groups.End(shape, group))
			return true;
		group.Dispose();
		return false;
	}

	public void Dispose()
	{
		foreach (var group in _groups.Values)
			group.Dispose();
		_groups.Clear();
		shape.Dispose();
	}
}

/// <summary>A buffer that bind groups of one size have their uniforms in, and what is to be in it.</summary>
internal sealed class UniformPage(BufferId buffer, int size)
{
	public readonly BufferId Buffer = buffer;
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
		Span<Binding> entries = stackalloc Binding[_bindings.Count];
		for (var i = 0; i < _bindings.Count; i++)
		{
			var (binding, kind, handle, offset, size) = _bindings[i];
			if (kind == BindingKind.Uniform)
			{
				entries[i] = new(binding, group.Page!.Buffer, (ulong)(group.Offset + offset), (ulong)size);
				continue;
			}

			var isThere = images.TryGetAny(handle, out var image);
			group.Images.Add((handle, image.Version));
			ready &= isThere && (kind == BindingKind.Sampler || images.TryGet(handle, kind == BindingKind.TextureArray ? ViewKind.Array : ViewKind.Single, out image));
			entries[i] = kind == BindingKind.Sampler ? new(binding, image.Sampler) : new(binding, image.IsUi && shape.UiAsBytes ? image.Unorm : image.View);
		}
		group.Device = device;
		if (ready)
			group.Group = device.CreateBindGroup(shape.Name, shape.Layout, entries);
		return group.Group.IsNotNull;
	}

	/// <summary>
	/// Copies the uniforms of the frame to the GPU, before its passes. A page at a time: a write costs microseconds
	/// however small it is, six of them on DirectX 12. Releases the pages that no bind group is in, but for one of each size.
	/// </summary>
	public void Upload()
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
						device.Release(page.Buffer);
						pages.RemoveAt(i);
						continue;
					}
					keptEmpty = true;
				}
				if (page.From >= page.To)
					continue;
				device.WriteBuffer(page.Buffer, (ulong)page.From, page.Bytes.AsSpan(page.From, page.To - page.From));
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
				device.Release(page.Buffer);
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
		var buffer = device.CreateBuffer(name, BufferUsage.Uniform, (ulong)length);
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

		// With the size of each uniform: a shader that wants more then fails by name when its pipeline is made, not the whole frame at the draw.
		Span<BindingLayout> entries = stackalloc BindingLayout[_bindings.Count];
		for (var i = 0; i < entries.Length; i++)
			entries[i] = new(_bindings[i].Binding, _bindings[i].Kind, ShaderStages.Vertex | ShaderStages.Fragment, _bindings[i].Size);
		shape.Device = device;
		shape.Layout = device.CreateLayout(shape.Name, entries);
		// A refused one is not the shape: the next bind group may be right.
		if (shape.Layout.IsNotNull)
			shape.Bindings = _bindings.ConvertAll(b => (b.Binding, b.Kind)).ToArray();
	}
}
