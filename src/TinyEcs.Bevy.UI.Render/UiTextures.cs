using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>The textures the UI's quads show, as bind groups: the images, and the pages of the glyph atlas.</summary>
internal sealed class UiTextures : IDisposable
{
	private const string Label = "ui texture";

	private readonly RenderDevice _device;
	private readonly GpuImages _images;
	private readonly GlyphTextures _glyphs;
	private readonly Dictionary<Handle<Image>, (BindGroupId Group, uint Version, int Frame)> _groups = new();
	private int _frame;

	public UiTextures(RenderDevice device, GpuImages images)
	{
		(_device, _images) = (device, images);
		Layout = device.CreateLayout(Label, [new(0, BindingKind.Texture, ShaderStages.Fragment), new(1, BindingKind.Sampler, ShaderStages.Fragment)]);
		_glyphs = new(device, images, Layout);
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

	/// <inheritdoc cref="GlyphTextures.Upload"/>
	public void Upload(GlyphAtlas atlas) => _glyphs.Upload(atlas);

	/// <summary>The bind group of a texture; for quads without one any will do. Null when the GPU refused it.</summary>
	public BindGroupId Get(UiTexture? texture)
	{
		if (texture is not { } wanted || wanted.Image == default)
			return _glyphs[texture?.Page ?? 0];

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
		_glyphs.Dispose();
		_device.Release(Layout);
		Layout = default;
	}

	private BindGroupId Bind(TextureViewId view, SamplerId sampler) => _device.CreateBindGroup(Label, Layout, [new(0, view), new(1, sampler)]);
}
