using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>The pages of a <see cref="GlyphAtlas"/> on the GPU, each with a bind group.</summary>
/// <param name="layout">Of the bind groups: the page at 0, its sampler at 1. It stays the caller's.</param>
internal sealed class GlyphTextures(RenderDevice device, GpuImages images, BindGroupLayoutId layout) : IDisposable
{
	private struct Page
	{
		public TextureId Texture;
		public BindGroupId Group;
		public int Generation;
	}

	private readonly List<Page> _pages = new();

	/// <summary>The bind group of a page, after <see cref="Upload"/>. Null when the GPU refused it.</summary>
	public BindGroupId this[int page] => _pages[page].Group;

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
			device.WriteTexture(page.Texture, left, top, changed.Width, changed.Height,
				source.Coverage.AsSpan(top * source.Size + left, (changed.Height - 1) * source.Size + changed.Width), source.Size);
		}
	}

	public void Dispose()
	{
		foreach (var page in _pages)
			Release(page);
		_pages.Clear();
	}

	private Page Create(GlyphPage source)
	{
		var page = new Page { Generation = source.Generation };
		page.Texture = device.CreateTexture("glyphs", new(source.Size, source.Size, TextureFormat.R8Unorm, TextureUsage.Sampled | TextureUsage.CopyTarget));
		var view = device.CreateView("glyphs view", page.Texture, new(TextureFormat.R8Unorm));
		if (view.IsNotNull && images.Sampler(ImageFilter.Linear, ImageAddressMode.ClampToEdge) is { IsNotNull: true } sampler)
			page.Group = device.CreateBindGroup("glyphs", layout, [new(0, view), new(1, sampler)]);
		device.Release(view);
		return page;
	}

	private void Release(in Page page)
	{
		device.Release(page.Group);
		device.Release(page.Texture);
	}
}
