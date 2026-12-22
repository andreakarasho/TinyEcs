using System.Numerics;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>What cameras are composited into and the UI is painted over: the window's texture, or that of an image.</summary>
internal struct Output
{
	/// <summary>RGBA8, premultiplied alpha. It can be copied from and to, also in the middle of <see cref="FinishSets.Ui"/> between two passes.</summary>
	public WGPUTexture Texture;
	/// <summary>To draw into, or sample: blending in linear and in sRGB space.</summary>
	public WGPUTextureView Srgb, Unorm;
	/// <summary>Size in pixels.</summary>
	public int Width, Height;
	/// <summary>As <see cref="GpuImage.IsUi"/>.</summary>
	public bool IsUi;
}

/// <summary>Resource of the render app: the outputs. The first use of one in a frame clears it to <see cref="ClearColor"/>.</summary>
internal sealed unsafe class Outputs(RenderDevice device, GpuImages images, ExtractedViews views, RenderFrame frame) : IDisposable
{
	private readonly List<RenderTarget> _cleared = [];
	private Output _window;
	private bool _hasWindow;

	/// <summary>Starts a frame: the window's texture follows its size, and a new image that no camera draws to has the clear colour.</summary>
	public void Begin(ExtractedWindow window)
	{
		_cleared.Clear();
		_hasWindow = window.IsShown;
		if (_hasWindow && (_window.Width != window.Width || _window.Height != window.Height))
		{
			ReleaseWindow();
			var texture = device.CreateTexture("window", window.Width, window.Height, WGPUTextureFormat.RGBA8UnormSrgb,
				WGPUTextureUsage.RenderAttachment | WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopySrc | WGPUTextureUsage.CopyDst);
			if (texture.IsNotNull)
			{
				_window = new()
				{
					Texture = texture,
					Srgb = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8UnormSrgb),
					Unorm = RenderDevice.CreateView(texture, WGPUTextureFormat.RGBA8Unorm),
					Width = window.Width,
					Height = window.Height,
				};
			}
		}

		foreach (var image in images.NewTargets)
			TryGet(new() { Image = image }, out _);
	}

	/// <summary>False when the output is not there: the window has no size or handle, or the image is missing.</summary>
	public bool TryGetSize(RenderTarget target, out int width, out int height)
	{
		var found = Find(target, out var output);
		(width, height) = (output.Width, output.Height);
		return found;
	}

	/// <summary>The output, cleared when this is the first use in the frame. False as for <see cref="TryGetSize"/>.</summary>
	public bool TryGet(RenderTarget target, out Output output)
	{
		if (!Find(target, out output))
			return false;
		foreach (var cleared in _cleared)
		{
			if (cleared.Image == target.Image)
				return true;
		}
		_cleared.Add(target);
		End(frame.BeginPass(output.IsUi ? output.Unorm : output.Srgb, WGPULoadOp.Clear, output.IsUi ? views.ClearColorOfUi : views.ClearColor, label: "clear pass"));
		return true;
	}

	private bool Find(RenderTarget target, out Output output)
	{
		if (target.Image == default)
		{
			output = _window;
			return _hasWindow && _window.Texture.IsNotNull;
		}

		output = default;
		if (!images.TryGet(target.Image, out var image))
			return false;
		if (image.Srgb.IsNull)
		{
			device.Errors.Add(GpuImages.NameOf(target.Image), "it cannot be drawn to: its IsRenderTarget is false");
			return false;
		}
		output = new() { Texture = image.Texture, Srgb = image.Srgb, Unorm = image.Unorm, Width = image.Width, Height = image.Height, IsUi = image.IsUi };
		return true;
	}

	public void Dispose() => ReleaseWindow();

	private void ReleaseWindow()
	{
		if (_window.Texture.IsNotNull)
		{
			wgpuTextureViewRelease(_window.Srgb);
			wgpuTextureViewRelease(_window.Unorm);
			wgpuTextureRelease(_window.Texture);
		}
		_window = default;
	}

	private static void End(WGPURenderPassEncoder pass)
	{
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
	}
}

/// <summary>What a camera draws into, before it goes to its output.</summary>
internal sealed class CameraTexture : IDisposable
{
	/// <summary>Format of the colours.</summary>
	public const WGPUTextureFormat Format = WGPUTextureFormat.RGBA8UnormSrgb;

	public readonly int Width, Height, Samples;
	public bool Used;
	/// <summary>One sample per pixel, premultiplied alpha: what the passes after the main one read and write.</summary>
	public readonly WGPUTexture Texture;
	public readonly WGPUTextureView View;
	/// <summary>With <see cref="Samples"/>; the first is null when that is 1.</summary>
	public readonly WGPUTextureView Multisampled, Depth;
	private readonly WGPUTexture _multisampled, _depth;

	/// <summary>False when it is too large for the GPU, which was reported.</summary>
	public bool IsUsable => Texture.IsNotNull && _depth.IsNotNull && (Samples == 1 || _multisampled.IsNotNull);

	public CameraTexture(RenderDevice device, int width, int height, int samples)
	{
		(Width, Height, Samples) = (width, height, samples);
		Texture = device.CreateTexture("camera", width, height, Format,
			WGPUTextureUsage.RenderAttachment | WGPUTextureUsage.TextureBinding | WGPUTextureUsage.CopySrc | WGPUTextureUsage.CopyDst);
		if (Texture.IsNotNull)
			View = RenderDevice.CreateView(Texture, Format);
		if (samples > 1)
		{
			_multisampled = device.CreateTexture("camera samples", width, height, Format, WGPUTextureUsage.RenderAttachment, samples);
			if (_multisampled.IsNotNull)
				Multisampled = RenderDevice.CreateView(_multisampled, Format);
		}
		_depth = device.CreateTexture("camera depth", width, height, PipelineCache.DepthFormat, WGPUTextureUsage.RenderAttachment, samples);
		if (_depth.IsNotNull)
			Depth = RenderDevice.CreateView(_depth, PipelineCache.DepthFormat);
	}

	public void Dispose()
	{
		Release(Texture, View);
		Release(_multisampled, Multisampled);
		Release(_depth, Depth);
	}

	private static void Release(WGPUTexture texture, WGPUTextureView view)
	{
		if (texture.IsNull)
			return;
		wgpuTextureViewRelease(view);
		wgpuTextureRelease(texture);
	}
}

/// <summary>
/// Resource of the render app: the textures cameras draw into. Cameras of one size share one, as each is
/// composited before the next draws. One that no camera used in a frame is freed.
/// </summary>
internal sealed class CameraTextures(RenderDevice device) : IDisposable
{
	private readonly List<CameraTexture> _textures = [];

	/// <summary>The texture for a view.</summary>
	public CameraTexture Get(in ExtractedView view)
	{
		foreach (var texture in _textures)
		{
			if (texture.Width == view.Viewport.Width && texture.Height == view.Viewport.Height && texture.Samples == view.Samples)
			{
				texture.Used = true;
				return texture;
			}
		}
		var added = new CameraTexture(device, view.Viewport.Width, view.Viewport.Height, view.Samples) { Used = true };
		_textures.Add(added);
		return added;
	}

	public void FreeUnused()
	{
		for (var i = _textures.Count - 1; i >= 0; i--)
		{
			if (!_textures[i].Used)
			{
				_textures[i].Dispose();
				_textures.RemoveAt(i);
				continue;
			}
			_textures[i].Used = false;
		}
	}

	public void Dispose()
	{
		foreach (var texture in _textures)
			texture.Dispose();
		_textures.Clear();
	}
}
