using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>The textures the UI's quads show, as bind groups: the images, and the pages of the glyph atlas, which it
/// copies to the GPU.</summary>
internal sealed class UiTextures : IDisposable
{
	private const string Label = "ui texture";

	private struct Page
	{
		public TextureId Texture;
		public BindGroupId Group;
		public int Generation;
	}

	private readonly RenderDevice _device;
	private readonly GpuImages _images;
	private readonly List<Page> _pages = new();
	private readonly Dictionary<Handle<Image>, (BindGroupId Group, uint Version, int Frame)> _groups = new();
	private int _frame;

	public UiTextures(RenderDevice device, GpuImages images)
	{
		(_device, _images) = (device, images);
		Layout = device.CreateLayout(Label, [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
	}

	/// <summary>Null when the GPU refused it.</summary>
	public BindGroupLayoutId Layout { get; private set; }

	/// <summary>Lets go of the images that the last frame did not show.</summary>
	public void BeginFrame()
	{
		foreach (var (image, bound) in _groups)
		{
			if (bound.Frame == _frame)
				continue;
			_device.Release(bound.Group);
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
				changed = RectInt.FromSize(0, 0, source.Size, source.Size);
			}
			if (page.Group.IsNull || changed.IsEmpty)
				continue;

			var (left, top) = (changed.Min.X, changed.Min.Y);
			_device.WriteTexture(page.Texture, left, top, changed.Width, changed.Height,
				source.Coverage.AsSpan(top * source.Size + left, (changed.Height - 1) * source.Size + changed.Width), source.Size);
		}
	}

	/// <summary>The bind group of a texture; for quads without one any will do. Null when the GPU refused it.</summary>
	public BindGroupId Get(UiTexture? texture)
	{
		if (texture is not { } wanted || wanted.Image == default)
			return _pages[texture?.Page ?? 0].Group;

		// The painter asks only for images that are there.
		_images.TryGet(wanted.Image, out var image);
		ref var bound = ref CollectionsMarshal.GetValueRefOrAddDefault(_groups, wanted.Image, out _);
		if (bound.Group.IsNull || bound.Version != image.Version)
		{
			_device.Release(bound.Group);
			bound.Group = Bind(image.IsUi ? image.Unorm : image.View, image.Sampler);
			bound.Version = image.Version;
		}
		bound.Frame = _frame;
		return bound.Group;
	}

	public void Dispose()
	{
		foreach (var bound in _groups.Values)
			_device.Release(bound.Group);
		_groups.Clear();
		foreach (var page in _pages)
			Release(page);
		_pages.Clear();
		_device.Release(Layout);
		Layout = default;
	}

	private Page Create(GlyphPage source)
	{
		var page = new Page { Generation = source.Generation };
		page.Texture = _device.CreateTexture("ui glyphs", new(source.Size, source.Size, TextureFormat.R8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
		var view = _device.CreateView("ui glyphs view", page.Texture, new(TextureFormat.R8Unorm));
		if (view.IsNotNull && _images.Sampler(ImageFilter.Linear, ImageAddressMode.ClampToEdge) is { IsNotNull: true } sampler)
			page.Group = Bind(view, sampler);
		_device.Release(view);
		return page;
	}

	private BindGroupId Bind(TextureViewId view, SamplerId sampler) => _device.CreateBindGroup(Label, Layout, [new(0, view), new(1, sampler)]);

	private void Release(in Page page)
	{
		_device.Release(page.Group);
		_device.Release(page.Texture);
	}
}
