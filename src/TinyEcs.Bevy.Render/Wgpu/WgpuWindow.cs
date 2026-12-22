using TinyEcs.Bevy.Windowing;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>The window that a <see cref="WgpuDevice"/> draws to.</summary>
internal sealed unsafe class WgpuWindow(WgpuDevice device, WgpuFrame frame)
{
	private WGPUSurface _surface;
	private WindowHandle _handle;
	private WGPUSurfaceConfiguration _configuration;
	private TextureFormat _format;
	private PresentMode _presentMode;
	private WGPUPresentMode _withoutVsync;
	private WGPUTexture _texture;
	private WGPUTextureView _view;

	/// <summary>Whether it holds on to a native window.</summary>
	public bool HasSurface => _surface.IsNotNull;

	public bool Configure(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format)
	{
		if (window != _handle)
		{
			Release();
			_handle = window;
			_surface = device.CreateSurface(window);
			if (_surface.IsNotNull)
				Choose();
		}
		format = _format;
		if (_surface.IsNull || _format == TextureFormat.None)
			return false;

		if (_configuration.width == width && _configuration.height == height && _presentMode == mode)
			return true;

		_presentMode = mode;
		_configuration.presentMode = mode == PresentMode.AutoNoVsync ? _withoutVsync : WGPUPresentMode.Fifo;
		_configuration.width = (uint)width;
		_configuration.height = (uint)height;
		fixed (WGPUSurfaceConfiguration* configuration = &_configuration)
			wgpuSurfaceConfigure(_surface, configuration);
		return true;
	}

	/// <summary>
	/// The texture that the window shows next. Only when nothing can fail any more: one that is not shown is not given back by Vulkan,
	/// makes DirectX 12 wait, and asking a lost device for one ends the process.
	/// </summary>
	public bool Acquire(out TextureViewId view)
	{
		view = default;
		if (_surface.IsNull || _configuration.width == 0)
			return false;

		wgpuSurfaceGetCurrentTexture(_surface, out WGPUSurfaceTexture current);
		if (current.status is not (WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal or WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal))
		{
			if (current.texture.IsNotNull)
				wgpuTextureRelease(current.texture);
			if (current.status == WGPUSurfaceGetCurrentTextureStatus.Outdated)
				_configuration.width = 0; // configured again in the next frame
			else if (current.status == WGPUSurfaceGetCurrentTextureStatus.Lost)
				Release(); // made again in the next frame
			return false;
		}

		_texture = current.texture;
		_view = wgpuTextureCreateView(_texture, null);
		view = new(_view.Handle);
		return true;
	}

	/// <summary>After an <see cref="Acquire"/> that was true: shows the frame, or what the window's texture had before when it was not sent to the GPU.</summary>
	public void Present()
	{
		wgpuTextureViewRelease(_view);
		_view = default;
		if (!frame.IsLost())
		{
			// Also when the copy was wrong: Vulkan misses a texture that is only released, and DirectX 12 then ends the process.
			wgpuSurfacePresent(_surface);
			wgpuTextureRelease(_texture);
		}
		// Else the device was lost since Acquire, and the texture is let go: to release it then ends the process.
		// shortcut: that keeps the device open, next to which another one can crash an NVIDIA driver on Vulkan, until wgpu-native can drop such a texture.
		_texture = default;
	}

	public void Release()
	{
		if (_surface.IsNotNull)
			wgpuSurfaceRelease(_surface);
		_surface = default;
		_handle = default;
		_configuration = default;
		_format = default;
	}

	// The format and present modes from what the window can do.
	private void Choose()
	{
		wgpuSurfaceGetCapabilities(_surface, device.Adapter, out WGPUSurfaceCapabilities capabilities);
		var formats = new ReadOnlySpan<WGPUTextureFormat>(capabilities.formats, (int)capabilities.formatCount);
		var modes = new ReadOnlySpan<WGPUPresentMode>(capabilities.presentModes, (int)capabilities.presentModeCount);
		foreach (var offered in formats)
		{
			var format = offered switch
			{
				WGPUTextureFormat.BGRA8Unorm => TextureFormat.Bgra8Unorm,
				WGPUTextureFormat.RGBA8Unorm => TextureFormat.Rgba8Unorm,
				WGPUTextureFormat.BGRA8UnormSrgb => TextureFormat.Bgra8UnormSrgb,
				WGPUTextureFormat.RGBA8UnormSrgb => TextureFormat.Rgba8UnormSrgb,
				_ => TextureFormat.None,
			};
			if (_format == TextureFormat.None)
				_format = format;
			if (format is TextureFormat.Bgra8Unorm or TextureFormat.Rgba8Unorm)
			{
				_format = format;
				break;
			}
		}
		if (_format == TextureFormat.None)
			device.Errors.Add("window", $"the GPU cannot present to this {_handle.System} window");

		_configuration = new()
		{
			device = device.Device,
			format = WgpuDevice.Native(_format),
			usage = WGPUTextureUsage.RenderAttachment,
			alphaMode = WGPUCompositeAlphaMode.Auto,
		};

		_withoutVsync = modes.Contains(WGPUPresentMode.Immediate) ? WGPUPresentMode.Immediate
			: modes.Contains(WGPUPresentMode.Mailbox) ? WGPUPresentMode.Mailbox
			: WGPUPresentMode.Fifo;
		wgpuSurfaceCapabilitiesFreeMembers(capabilities);
	}
}
