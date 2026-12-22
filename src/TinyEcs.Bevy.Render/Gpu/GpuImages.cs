using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>An <see cref="Image"/> on the GPU.</summary>
public struct GpuImage
{
	/// <summary>The texture.</summary>
	public WGPUTexture Texture;
	/// <summary>The view to sample.</summary>
	public WGPUTextureView View;
	/// <summary>How the image asks to be sampled. Shared by images that ask the same.</summary>
	public WGPUSampler Sampler;
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>Another number after each upload, never one used before: what was bound with another one is out of date.</summary>
	public uint Version;

	/// <summary>Views to draw into, blending in linear and in sRGB space; null when it is no render target.</summary>
	internal WGPUTextureView Srgb, Unorm;
	/// <summary>What was drawn into it are sRGB values times alpha, as the UI writes them, not linear ones times alpha.</summary>
	internal bool IsUi;
	internal WGPUTextureFormat Format;
}

/// <summary>Images added, changed or removed in the game since the last frame that got to be drawn.</summary>
internal sealed class ExtractedImages
{
	public readonly List<Handle<Image>> Changed = [], Removed = [];
	/// <summary>One for each of <see cref="Changed"/>.</summary>
	public readonly List<Image> Images = [];

	public void Extract(Assets<Image> images)
	{
		Images.Clear();
		images.DrainChanges(Changed, Removed);
		foreach (var handle in Changed)
		{
			images.TryGet(handle, out var image);
			Images.Add(image);
		}
	}

	public void Clear()
	{
		Changed.Clear();
		Removed.Clear();
		Images.Clear();
	}
}

/// <summary>Resource of the render app: every image that is on the GPU.</summary>
public sealed unsafe class GpuImages : IDisposable
{
	private readonly RenderDevice _device;
	private readonly Dictionary<Handle<Image>, GpuImage> _images = [];
	private readonly WGPUSampler[] _samplers = new WGPUSampler[4];
	private uint _version;

	/// <summary>Render targets whose texture was made this frame.</summary>
	internal readonly List<Handle<Image>> NewTargets = [];

	internal GpuImages(RenderDevice device) => _device = device;

	/// <summary>Number of images on the GPU.</summary>
	public int Count => _images.Count;

	/// <summary>False when the image was removed, was not added yet, or could not be uploaded.</summary>
	public bool TryGet(Handle<Image> handle, out GpuImage image) => _images.TryGetValue(handle, out image);

	/// <summary>With the generation, as each slot is used again and each message is reported once.</summary>
	internal static string NameOf(Handle<Image> handle) => $"image {handle.Index} (generation {handle.Generation})";

	/// <summary>Sets <see cref="GpuImage.IsUi"/>, after <see cref="Prepare"/>, as a new texture does not have it.</summary>
	internal void SetIsUi(Handle<Image> handle, bool isUi)
	{
		if (!_images.TryGetValue(handle, out var image) || image.IsUi == isUi || image.Srgb.IsNull)
			return;
		image.IsUi = isUi;
		image.Version = ++_version; // it is bound with another view
		_images[handle] = image;
	}

	internal void Prepare(ExtractedImages extracted)
	{
		NewTargets.Clear();
		foreach (var handle in extracted.Removed)
			Remove(handle);
		for (var i = 0; i < extracted.Changed.Count; i++)
			Upload(extracted.Changed[i], extracted.Images[i]);
	}

	/// <summary>Releases every image and sampler.</summary>
	public void Dispose()
	{
		foreach (var image in _images.Values)
			Release(image);
		_images.Clear();
		foreach (ref var sampler in _samplers.AsSpan())
		{
			if (sampler.IsNotNull)
				wgpuSamplerRelease(sampler);
			sampler = default;
		}
	}

	private void Remove(Handle<Image> handle)
	{
		if (_images.Remove(handle, out var image))
			Release(image);
	}

	// Never wgpuTextureDestroy: a bind group that still holds the texture would then end the process at the next submit.
	private static void Release(in GpuImage image)
	{
		wgpuTextureViewRelease(image.View);
		if (image.Srgb.IsNotNull)
			wgpuTextureViewRelease(image.Srgb);
		if (image.Unorm.IsNotNull)
			wgpuTextureViewRelease(image.Unorm);
		wgpuTextureRelease(image.Texture);
	}

	private void Upload(Handle<Image> handle, Image source)
	{
		if (Problem(source) is { } problem)
		{
			_device.Errors.Add(NameOf(handle), problem);
			Remove(handle);
			return;
		}

		var (format, pixel) = source.Format switch
		{
			ImageFormat.Rgba8UnormSrgb => (WGPUTextureFormat.RGBA8UnormSrgb, 4),
			ImageFormat.Rgba8Unorm => (WGPUTextureFormat.RGBA8Unorm, 4),
			_ => (WGPUTextureFormat.R8Unorm, 1),
		};

		if (!_images.TryGetValue(handle, out var image) || image.Width != source.Width || image.Height != source.Height
			|| image.Format != format || image.Srgb.IsNotNull != source.IsRenderTarget)
		{
			Remove(handle);
			var texture = _device.CreateTexture(NameOf(handle), source.Width, source.Height, format,
				WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopyDst | WGPUTextureUsage.CopySrc
				| (source.IsRenderTarget ? WGPUTextureUsage.RenderAttachment : WGPUTextureUsage.None));
			if (texture.IsNull)
				return;
			image = new() { Texture = texture, View = RenderDevice.CreateView(texture, format), Width = source.Width, Height = source.Height, Format = format };
			if (source.IsRenderTarget)
			{
				image.Srgb = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8UnormSrgb);
				image.Unorm = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8Unorm);
				NewTargets.Add(handle);
			}
		}

		image.Sampler = Sampler(source.Filter, source.AddressMode);
		image.Version = ++_version;
		_images[handle] = image;

		if (source.Data is not { } data)
			return;
		WGPUTexelCopyTextureInfo target = new() { texture = image.Texture, aspect = WGPUTextureAspect.All };
		WGPUTexelCopyBufferLayout layout = new() { bytesPerRow = (uint)(source.Width * pixel), rowsPerImage = (uint)source.Height };
		WGPUExtent3D size = new((uint)source.Width, (uint)source.Height, 1);
		fixed (byte* pixels = data)
			wgpuQueueWriteTexture(_device.Queue, &target, pixels, (nuint)data.Length, &layout, &size);
	}

	// Its fields are the user's to write, after the checks of its constructors too.
	private string? Problem(Image image)
	{
		if (image.Width <= 0 || image.Height <= 0 || image.Width > _device.MaxTextureSize || image.Height > _device.MaxTextureSize)
			return $"a {image.Width}x{image.Height} image cannot be uploaded: this GPU takes 1 to {_device.MaxTextureSize} pixels on a side";
		// Cameras and the UI write sRGB bytes.
		if (image.IsRenderTarget && image.Format != ImageFormat.Rgba8UnormSrgb)
			return $"a render target has the format Rgba8UnormSrgb, not {image.Format}";
		var expected = (long)image.Width * image.Height * (image.Format == ImageFormat.R8Unorm ? 1 : 4);
		if (image.Data is { } data && data.Length != expected)
			return $"a {image.Width}x{image.Height} {image.Format} image takes {expected} bytes, not {data.Length}";
		return null;
	}

	private WGPUSampler Sampler(ImageFilter filter, ImageAddressMode mode)
	{
		ref var sampler = ref _samplers[(filter == ImageFilter.Nearest ? 1 : 0) + (mode == ImageAddressMode.Repeat ? 2 : 0)];
		if (sampler.IsNull)
		{
			var address = mode == ImageAddressMode.Repeat ? WGPUAddressMode.Repeat : WGPUAddressMode.ClampToEdge;
			var sampling = filter == ImageFilter.Nearest ? WGPUFilterMode.Nearest : WGPUFilterMode.Linear;
			WGPUSamplerDescriptor descriptor = new()
			{
				addressModeU = address,
				addressModeV = address,
				addressModeW = address,
				magFilter = sampling,
				minFilter = sampling,
				mipmapFilter = WGPUMipmapFilterMode.Nearest,
				lodMaxClamp = 32,
				maxAnisotropy = 1,
			};
			sampler = wgpuDeviceCreateSampler(_device.Device, &descriptor);
		}
		return sampler;
	}
}
