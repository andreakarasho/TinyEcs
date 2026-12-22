using System.Numerics;
using System.Runtime.InteropServices;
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
	/// <summary>Those that <see cref="View"/> shows: 1 without mipmaps.</summary>
	internal int MipLevels;
}

/// <summary>Resource of the render app: every image that is on the GPU.</summary>
public sealed unsafe class GpuImages : IDisposable
{
	// How often the mipmaps of an image are tried.
	private const int MipmapTries = 3;

	private readonly RenderDevice _device;
	private readonly Dictionary<Handle<Image>, GpuImage> _images = [];
	private readonly Dictionary<(ImageFilter Filter, ImageAddressMode U, ImageAddressMode V, bool Mipmaps), WGPUSampler> _samplers = [];
	// Images whose mipmaps did not get to the GPU yet, as a frame may be dropped, and how often in a row they were refused.
	private readonly Dictionary<Handle<Image>, int> _needMipmaps = [];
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

	internal void Prepare(ExtractedAssets<Image> extracted)
	{
		NewTargets.Clear();
		foreach (var handle in extracted.Removed)
			Remove(handle);
		for (var i = 0; i < extracted.Changed.Count; i++)
			Upload(extracted.Changed[i], extracted.Values[i]);
	}

	/// <summary>Records the mipmaps of what was uploaded, after <see cref="Prepare"/>; again each frame until <see cref="Submitted"/>.</summary>
	internal void MakeMipmaps(Mipmaps mipmaps, RenderFrame frame)
	{
		foreach (var handle in _needMipmaps.Keys)
		{
			if (!_images.TryGetValue(handle, out var image))
			{
				_needMipmaps.Remove(handle);
				continue;
			}
			ref var refused = ref CollectionsMarshal.GetValueRefOrNullRef(_needMipmaps, handle);
			if (mipmaps.Make(frame, image))
			{
				refused = 0;
				continue;
			}

			_device.Errors.Add(NameOf(handle), $"its mipmaps could not be made: after {MipmapTries} tries it is drawn without them");
			if (++refused < MipmapTries)
				continue;
			_needMipmaps.Remove(handle);
			wgpuTextureViewRelease(image.View);
			image.View = RenderDevice.CreateView(image.Texture, image.Format, 0);
			image.MipLevels = 1; // so the next change makes a new texture, and tries again
			image.Version = ++_version;
			_images[handle] = image;
		}
	}

	/// <summary>The commands of the frame were sent to the GPU, those of <see cref="MakeMipmaps"/> with them.</summary>
	internal void Submitted()
	{
		foreach (var (handle, refused) in _needMipmaps)
		{
			if (refused == 0)
				_needMipmaps.Remove(handle);
		}
	}

	/// <summary>Releases every image and sampler.</summary>
	public void Dispose()
	{
		foreach (var image in _images.Values)
			Release(image);
		_images.Clear();
		foreach (var sampler in _samplers.Values)
			wgpuSamplerRelease(sampler);
		_samplers.Clear();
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

		if (source.IsRenderTarget && source.Mipmaps)
			_device.Errors.Add(NameOf(handle), "its Mipmaps are ignored: a render target has none");
		var levels = source.Mipmaps && !source.IsRenderTarget ? BitOperations.Log2((uint)Math.Max(source.Width, source.Height)) + 1 : 1;

		if (!_images.TryGetValue(handle, out var image) || image.Width != source.Width || image.Height != source.Height
			|| image.Format != format || image.MipLevels != levels || image.Srgb.IsNotNull != source.IsRenderTarget)
		{
			Remove(handle);
			var texture = _device.CreateTexture(NameOf(handle), source.Width, source.Height, format,
				WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopyDst | WGPUTextureUsage.CopySrc
				| (source.IsRenderTarget || levels > 1 ? WGPUTextureUsage.RenderAttachment : WGPUTextureUsage.None), mipLevels: levels);
			if (texture.IsNull)
				return;
			image = new() { Texture = texture, View = RenderDevice.CreateView(texture, format), Width = source.Width, Height = source.Height, Format = format, MipLevels = levels };
			if (source.IsRenderTarget)
			{
				image.Srgb = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8UnormSrgb);
				image.Unorm = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8Unorm);
				NewTargets.Add(handle);
			}
		}

		image.Sampler = Sampler(source.Filter, source.AddressMode, source.AddressModeV, levels > 1);
		image.Version = ++_version;
		_images[handle] = image;
		if (levels > 1)
			_needMipmaps.TryAdd(handle, 0);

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

	/// <summary>Of these there is one of each. It stays this object's.</summary>
	/// <param name="v">The same as <paramref name="u"/> when null.</param>
	internal WGPUSampler Sampler(ImageFilter filter, ImageAddressMode u, ImageAddressMode? v = null, bool mipmaps = false)
	{
		var key = (filter, u, v ?? u, mipmaps);
		if (!_samplers.TryGetValue(key, out var sampler))
			_samplers.Add(key, sampler = CreateSampler(_device, filter, u, v ?? u, mipmaps));
		return sampler;
	}

	internal static WGPUSampler CreateSampler(RenderDevice device, ImageFilter filter, ImageAddressMode u, ImageAddressMode v, bool mipmaps)
	{
		var sampling = filter == ImageFilter.Nearest ? WGPUFilterMode.Nearest : WGPUFilterMode.Linear;
		WGPUSamplerDescriptor descriptor = new()
		{
			addressModeU = Address(u),
			addressModeV = Address(v),
			addressModeW = WGPUAddressMode.ClampToEdge,
			magFilter = sampling,
			minFilter = sampling,
			mipmapFilter = mipmaps ? WGPUMipmapFilterMode.Linear : WGPUMipmapFilterMode.Nearest,
			lodMaxClamp = 32,
			maxAnisotropy = 1,
		};
		return wgpuDeviceCreateSampler(device.Device, &descriptor);

		static WGPUAddressMode Address(ImageAddressMode mode) => mode switch
		{
			ImageAddressMode.Repeat => WGPUAddressMode.Repeat,
			ImageAddressMode.MirrorRepeat => WGPUAddressMode.MirrorRepeat,
			_ => WGPUAddressMode.ClampToEdge,
		};
	}
}
