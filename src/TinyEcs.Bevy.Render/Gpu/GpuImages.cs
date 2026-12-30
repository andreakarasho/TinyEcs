using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>An <see cref="Image"/> on the GPU.</summary>
public struct GpuImage
{
	/// <summary>The texture.</summary>
	public TextureId Texture;
	/// <summary>The view to sample.</summary>
	public TextureViewId View;
	/// <summary>How the image asks to be sampled. Shared by images that ask the same.</summary>
	public SamplerId Sampler;
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>Another number after each upload, never one used before: what was bound with another one is out of date.</summary>
	public uint Version;

	/// <summary>Views to draw into, blending in linear and in sRGB space; null when it is no render target.</summary>
	internal TextureViewId Srgb, Unorm;
	/// <summary>What was drawn into it are sRGB values times alpha, as the UI writes them, not linear ones times alpha.</summary>
	internal bool IsUi;
	internal TextureFormat Format;
	/// <summary>Those that <see cref="View"/> shows: 1 without mipmaps.</summary>
	internal int MipLevels;
	/// <summary>What <see cref="View"/> is: a picture, a cube or an array. <see cref="Width"/> and <see cref="Height"/> are those of one layer.</summary>
	internal ViewKind Kind;
	/// <summary>1 for a picture, and 6 for a cube.</summary>
	internal int Layers;

	internal readonly bool IsCube => Kind == ViewKind.Cube;

	/// <summary>Whether it is a picture of four bytes for each pixel, which <see cref="RenderDevice.ReadTexture"/> can read.</summary>
	internal readonly bool IsRgba8 => Kind == ViewKind.Single && Format is (TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb);
}

/// <summary>Resource of the render app: every image that is on the GPU.</summary>
public sealed class GpuImages : IDisposable
{
	// How often the mipmaps of an image are tried.
	private const int MipmapTries = 3;

	private readonly RenderDevice _device;
	private readonly Dictionary<Handle<Image>, GpuImage> _images = [];
	private readonly Dictionary<SamplerDescriptor, SamplerId> _samplers = [];
	// Images whose mipmaps did not get to the GPU yet, as a frame may be dropped, and how often in a row they were refused.
	private readonly Dictionary<Handle<Image>, int> _needMipmaps = [];
	// Those that were reported as asked for as what they are not, until they get another texture.
	private readonly HashSet<Handle<Image>> _misused = [];
	private uint _version;

	/// <summary>Render targets with a new texture, until a frame that cleared them was sent.</summary>
	internal readonly List<Handle<Image>> NewTargets = [];

	internal GpuImages(RenderDevice device) => _device = device;

	/// <summary>How many frames reached the GPU, for what is drawn once: it is there when this has changed since.</summary>
	internal uint FramesSent { get; private set; }

	/// <summary>Number of images on the GPU.</summary>
	public int Count => _images.Count;

	/// <summary>How many of the errors so far say that an image was asked for as what it is not.</summary>
	internal int Misuses { get; private set; }

	/// <summary>A picture. False when the image was removed, was not added yet, or could not be uploaded, and when it is a cube or an array, which is reported once.</summary>
	public bool TryGet(Handle<Image> handle, out GpuImage image) => TryGet(handle, ViewKind.Single, out image);

	/// <summary>A cube. False as for <see cref="TryGet(Handle{Image}, out GpuImage)"/>, and when it is no cube, which is reported once.</summary>
	internal bool TryGetCube(Handle<Image> handle, out GpuImage image) => TryGet(handle, ViewKind.Cube, out image);

	/// <summary>A picture, a cube or an array.</summary>
	internal bool TryGetAny(Handle<Image> handle, out GpuImage image) => _images.TryGetValue(handle, out image);

	/// <summary>One of a kind. False as for <see cref="TryGet(Handle{Image}, out GpuImage)"/>, and when it is of another, which is reported once.</summary>
	internal bool TryGet(Handle<Image> handle, ViewKind kind, out GpuImage image)
	{
		if (!_images.TryGetValue(handle, out image))
			return false;
		if (image.Kind == kind)
			return true;
		if (_misused.Add(handle))
		{
			_device.Errors.Add(NameOf(handle), $"it is {Name(image.Kind)}, where {Name(kind)} belongs: {(kind == ViewKind.Cube ? "it is left out" : "what shows it is not drawn")}");
			Misuses++;
		}
		image = default;
		return false;

		static string Name(ViewKind kind) => kind switch { ViewKind.Cube => "a cube", ViewKind.Array => "an array", _ => "a picture" };
	}

	/// <summary>With the generation, as each slot is used again and each message is reported once.</summary>
	internal static string NameOf(Handle<Image> handle) => $"image {handle.Index} (generation {handle.Generation})";

	private static string ViewNameOf(Handle<Image> handle) => NameOf(handle) + " view";

	/// <summary>
	/// The view of a render target for passes of your own, which writes the bytes as they are: in <see cref="TextureFormat.Rgba8Unorm"/>, without samples or a depth. Everything that
	/// shows the image takes what is in it as sRGB values times alpha from then on, so let no camera draw to it. A new image has been cleared by
	/// <see cref="RenderSteps.Queue"/>, and has another view: ask for it in each frame, there or later. Release nothing of it.
	/// </summary>
	/// <returns>False when the image is not there, or its <see cref="Image.IsRenderTarget"/> is false.</returns>
	public bool TryGetTarget(Handle<Image> handle, out TextureViewId view)
	{
		SetIsUi(handle, true);
		view = _images.TryGetValue(handle, out var image) ? image.Unorm : default;
		return view.IsNotNull;
	}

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
		foreach (var handle in extracted.Removed)
			Remove(handle);
		for (var i = 0; i < extracted.Changed.Count; i++)
			Upload(extracted.Changed[i], extracted.Values[i]);
	}

	/// <summary>Records the mipmaps of what was uploaded, after <see cref="Prepare"/>; again each frame until <see cref="Submitted"/>.</summary>
	internal void MakeMipmaps(Mipmaps mipmaps)
	{
		foreach (var handle in _needMipmaps.Keys)
		{
			if (!_images.TryGetValue(handle, out var image))
			{
				_needMipmaps.Remove(handle);
				continue;
			}
			ref var refused = ref CollectionsMarshal.GetValueRefOrNullRef(_needMipmaps, handle);
			if (mipmaps.Make(image, Sampler(ImageFilter.Linear, ImageAddressMode.ClampToEdge)))
			{
				if (refused > 0)
				{
					image.Version = ++_version; // what was made from it in an earlier frame has none of them
					_images[handle] = image;
				}
				refused = 0;
				continue;
			}

			_device.Errors.Add(NameOf(handle), $"its mipmaps could not be made. That is tried {MipmapTries} times, one in each frame, and then it is drawn without them");
			if (++refused < MipmapTries)
				continue;
			_needMipmaps.Remove(handle);
			_device.Release(image.View);
			image.View = _device.CreateView(ViewNameOf(handle), image.Texture, new(image.Format, 0, image.Kind));
			image.MipLevels = 1; // so the next change makes a new texture, and tries again
			image.Version = ++_version;
			_images[handle] = image;
			if (image.View.IsNull)
				Remove(handle);
		}
	}

	/// <summary>The commands of the frame were sent to the GPU, those of <see cref="MakeMipmaps"/> and what clears <see cref="NewTargets"/> with them.</summary>
	internal void Submitted()
	{
		FramesSent++;
		NewTargets.Clear();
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
			_device.Release(sampler);
		_samplers.Clear();
	}

	private void Remove(Handle<Image> handle)
	{
		NewTargets.Remove(handle);
		_misused.Remove(handle);
		if (_images.Remove(handle, out var image))
			Release(image);
	}

	private void Release(in GpuImage image)
	{
		_device.Release(image.View);
		_device.Release(image.Srgb);
		_device.Release(image.Unorm);
		_device.Release(image.Texture);
	}

	private void Upload(Handle<Image> handle, Image source)
	{
		if (Problem(source) is { } problem)
		{
			_device.Errors.Add(NameOf(handle), problem);
			source.DropWrites(); // they would pile up
			Remove(handle);
			return;
		}

		var format = source.Format switch
		{
			ImageFormat.Rgba8UnormSrgb => TextureFormat.Rgba8UnormSrgb,
			ImageFormat.Rgba8Unorm => TextureFormat.Rgba8Unorm,
			ImageFormat.Rgba16Float => TextureFormat.Rgba16Float,
			_ => TextureFormat.R8Unorm,
		};
		var (kind, layers) = source.IsCube ? (ViewKind.Cube, 6) : source.ArrayLayers is { } count ? (ViewKind.Array, count) : (ViewKind.Single, 1);

		if (source.IsRenderTarget && source.Mipmaps)
			_device.Errors.Add(NameOf(handle), "its Mipmaps are ignored: a render target has none");
		var levels = (source.Mipmaps || source.IsCube) && !source.IsRenderTarget ? BitOperations.Log2((uint)Math.Max(source.Width, source.Height)) + 1 : 1;

		if (!_images.TryGetValue(handle, out var image) || image.Width != source.Width || image.Height != source.Height
			|| image.Format != format || image.MipLevels != levels || image.Kind != kind || image.Layers != layers || image.Srgb.IsNotNull != source.IsRenderTarget)
		{
			Remove(handle);
			var usage = TextureUsage.Sampled | TextureUsage.CopySource | TextureUsage.CopyTarget;
			if (source.IsRenderTarget || levels > 1)
				usage |= TextureUsage.Target;
			var texture = _device.CreateTexture(NameOf(handle), new(source.Width, source.Height, format, usage, levels, Layers: layers));
			if (texture.IsNull)
				return;
			var name = ViewNameOf(handle);
			image = new() { Texture = texture, Width = source.Width, Height = source.Height, Format = format, MipLevels = levels, Kind = kind, Layers = layers };
			image.View = _device.CreateView(name, texture, new(format, Kind: image.Kind));
			if (source.IsRenderTarget)
			{
				image.Srgb = _device.CreateView(name, texture, new(TextureFormat.Rgba8UnormSrgb));
				image.Unorm = _device.CreateView(name, texture, new(TextureFormat.Rgba8Unorm));
				NewTargets.Add(handle);
			}
		}

		image.Sampler = Sampler(source.Filter, source.AddressMode, source.AddressModeV, levels > 1);
		image.Version = ++_version;
		_images[handle] = image;
		if (image.View.IsNull || image.Sampler.IsNull || source.IsRenderTarget && (image.Srgb.IsNull || image.Unorm.IsNull))
		{
			// As if the texture had been refused.
			Remove(handle);
			return;
		}
		if (levels > 1)
			_needMipmaps.TryAdd(handle, 0);

		if (source.Data is not { } data)
		{
			// Those from before it got another size or format may not fit.
			foreach (var (region, pixels) in source.Writes)
			{
				var row = region.Width * Image.BytesPerPixel(source.Format);
				if (source.Holds(region) && pixels.Length >= row * region.Height)
					_device.WriteTexture(image.Texture, region.Min.X, region.Min.Y, region.Width, region.Height, pixels.AsSpan(0, row * region.Height), row);
			}
			source.DropWrites();
			return;
		}
		if (source is { IsCube: true, Format: ImageFormat.Rgba16Float })
			data = Image.WithoutInfinity(data);
		var length = data.Length / layers;
		for (var layer = 0; layer < layers; layer++)
			_device.WriteTexture(image.Texture, 0, 0, source.Width, source.Height, data.AsSpan(layer * length, length), length / source.Height, layer);
	}

	// Its fields are the user's to write, after the checks of its constructors too.
	private string? Problem(Image image)
	{
		if (image.Width <= 0 || image.Height <= 0 || image.Width > _device.MaxTextureSize || image.Height > _device.MaxTextureSize)
			return $"a {image.Width}x{image.Height} image cannot be uploaded: this GPU takes 1 to {_device.MaxTextureSize} pixels on a side";
		// Cameras and the UI write sRGB bytes.
		if (image.IsRenderTarget && image.Format != ImageFormat.Rgba8UnormSrgb)
			return $"a render target has the format Rgba8UnormSrgb, not {image.Format}";
		if (image.IsRenderTarget && image.IsCube)
			return "a render target is no cube";
		if (image.ArrayLayers is not null && (image.IsRenderTarget || image.IsCube))
			return $"a {(image.IsCube ? "cube" : "render target")} is no array";
		if (image.ArrayLayers < 1)
			return $"an array has at least one layer, not {image.ArrayLayers}";
		if (image.IsCube && image.Width != image.Height)
			return $"a cube has square faces, not {image.Width}x{image.Height}";
		var expected = (long)image.Width * image.Height * Image.BytesPerPixel(image.Format) * (image.IsCube ? 6 : image.ArrayLayers ?? 1);
		if (image.Data is { } data && data.Length != expected)
			return $"{(image.IsCube ? "a cube of" : image.ArrayLayers is { } layers ? $"an array of {layers}" : "a")} {image.Width}x{image.Height} {image.Format} {(image.IsCube ? "faces" : image.ArrayLayers is null ? "image" : "images")} takes {expected} bytes, not {data.Length}";
		return null;
	}

	/// <summary>Of these there is one of each. It stays this object's.</summary>
	/// <param name="v">The same as <paramref name="u"/> when null.</param>
	/// <returns>None when the GPU refused it, which was reported: the next call asks again.</returns>
	internal SamplerId Sampler(ImageFilter filter, ImageAddressMode u, ImageAddressMode? v = null, bool mipmaps = false)
	{
		SamplerDescriptor wanted = new(filter, u, v ?? u, mipmaps);
		if (!_samplers.TryGetValue(wanted, out var sampler) && (sampler = _device.CreateSampler("sampler", wanted)).IsNotNull)
			_samplers.Add(wanted, sampler);
		return sampler;
	}
}
