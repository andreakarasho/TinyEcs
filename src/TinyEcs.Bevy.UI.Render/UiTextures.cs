using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>The textures the UI's quads show, as bind groups: the images, and the pages of the glyph atlas, which it
/// copies to the GPU.</summary>
internal sealed unsafe class UiTextures : IDisposable
{
	private const string Label = "ui texture";

	private struct Page
	{
		public WGPUTexture Texture;
		public WGPUBindGroup Group;
		public int Generation;
	}

	private readonly RenderDevice _device;
	private readonly GpuImages _images;
	private readonly List<Page> _pages = new();
	private readonly Dictionary<Handle<Image>, (WGPUBindGroup Group, uint Version, int Frame)> _groups = new();
	private WGPUSampler _sampler;
	private int _frame;

	public UiTextures(RenderDevice device, GpuImages images)
	{
		(_device, _images) = (device, images);
		Layout = device.CreateLayout(Label,
		[
			new() { binding = 0, visibility = WGPUShaderStage.Fragment, texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D } },
			new() { binding = 1, visibility = WGPUShaderStage.Fragment, sampler = new() { type = WGPUSamplerBindingType.Filtering } },
		]);
		WGPUSamplerDescriptor sampler = new()
		{
			addressModeU = WGPUAddressMode.ClampToEdge,
			addressModeV = WGPUAddressMode.ClampToEdge,
			addressModeW = WGPUAddressMode.ClampToEdge,
			magFilter = WGPUFilterMode.Linear,
			minFilter = WGPUFilterMode.Linear,
			mipmapFilter = WGPUMipmapFilterMode.Nearest,
			lodMaxClamp = 32,
			maxAnisotropy = 1,
		};
		_sampler = wgpuDeviceCreateSampler(device.Device, &sampler);
	}

	/// <summary>Null when the GPU refused it.</summary>
	public WGPUBindGroupLayout Layout { get; private set; }

	/// <summary>Lets go of the images that the last frame did not show.</summary>
	public void BeginFrame()
	{
		foreach (var (image, bound) in _groups)
		{
			if (bound.Frame == _frame)
				continue;
			Release(bound.Group);
			_groups.Remove(image);
		}
		_frame++;
	}

	/// <summary>Copies what changed in the atlas. Call when all text of the frame is in it.</summary>
	public void Upload(GlyphAtlas atlas)
	{
		while (_pages.Count > atlas.Pages.Count)
		{
			Release(_pages[^1]);
			_pages.RemoveAt(_pages.Count - 1);
		}
		for (var i = 0; i < atlas.Pages.Count; i++)
		{
			if (i == _pages.Count)
				_pages.Add(default);
			ref var page = ref CollectionsMarshal.AsSpan(_pages)[i];
			var source = atlas.Pages[i];
			var changed = source.TakeChanged();
			if (page.Group.IsNull || page.Generation != source.Generation)
			{
				Release(page);
				page = Create(source);
				changed = new(0, 0, source.Size, source.Size);
			}
			if (page.Group.IsNull || changed.IsEmpty)
				continue;

			WGPUTexelCopyTextureInfo to = new() { texture = page.Texture, aspect = WGPUTextureAspect.All, origin = new() { x = (uint)changed.Left, y = (uint)changed.Top } };
			WGPUTexelCopyBufferLayout layout = new() { bytesPerRow = (uint)source.Size, rowsPerImage = (uint)source.Size };
			var (width, height) = (changed.Right - changed.Left, changed.Bottom - changed.Top);
			WGPUExtent3D size = new((uint)width, (uint)height, 1);
			fixed (byte* first = &source.Coverage[changed.Top * source.Size + changed.Left])
				wgpuQueueWriteTexture(_device.Queue, &to, first, (nuint)((height - 1) * source.Size + width), &layout, &size);
		}
	}

	/// <summary>The bind group of a texture; for quads without one any will do. Null when the GPU refused it.</summary>
	public WGPUBindGroup Get(UiTexture? texture)
	{
		if (texture is not { } wanted || wanted.Image == default)
			return _pages[texture?.Page ?? 0].Group;

		// The painter asks only for images that are there.
		_images.TryGet(wanted.Image, out var image);
		ref var bound = ref CollectionsMarshal.GetValueRefOrAddDefault(_groups, wanted.Image, out _);
		if (bound.Group.IsNull || bound.Version != image.Version)
		{
			Release(bound.Group);
			bound.Group = Bind(image.View, image.Sampler);
			bound.Version = image.Version;
		}
		bound.Frame = _frame;
		return bound.Group;
	}

	public void Dispose()
	{
		foreach (var bound in _groups.Values)
			Release(bound.Group);
		_groups.Clear();
		foreach (var page in _pages)
			Release(page);
		_pages.Clear();
		if (_sampler.IsNotNull)
			wgpuSamplerRelease(_sampler);
		if (Layout.IsNotNull)
			wgpuBindGroupLayoutRelease(Layout);
		(_sampler, Layout) = (default, default);
	}

	private Page Create(GlyphPage source)
	{
		var page = new Page { Generation = source.Generation };
		page.Texture = _device.CreateTexture("ui glyphs", source.Size, source.Size, WGPUTextureFormat.R8Unorm, WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopyDst);
		if (page.Texture.IsNull)
			return page;
		var view = RenderDevice.CreateView(page.Texture, WGPUTextureFormat.R8Unorm);
		page.Group = Bind(view, _sampler);
		wgpuTextureViewRelease(view);
		return page;
	}

	private WGPUBindGroup Bind(WGPUTextureView view, WGPUSampler sampler)
		=> _device.CreateBindGroup(Label, Layout, [new() { binding = 0, textureView = view }, new() { binding = 1, sampler = sampler }]);

	private static void Release(in Page page)
	{
		Release(page.Group);
		if (page.Texture.IsNotNull)
			wgpuTextureRelease(page.Texture);
	}

	private static void Release(WGPUBindGroup group)
	{
		if (group.IsNotNull)
			wgpuBindGroupRelease(group);
	}
}
