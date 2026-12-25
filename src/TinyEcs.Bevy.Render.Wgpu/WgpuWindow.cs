using TinyEcs.Bevy.Windowing;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>A window that a <see cref="WgpuDevice"/> draws to.</summary>
internal sealed unsafe class WgpuWindow(WgpuDevice device, WindowHandle handle)
{
	private WGPUSurface _surface;
	private bool _isOpen;
	private WGPUSurfaceConfiguration _configuration;
	private TextureFormat _format;
	private PresentMode _presentMode;
	private WGPUPresentMode _withoutVsync;
	private WGPUTexture _texture;
	private WGPUTextureView _view;

	public WindowHandle Handle => handle;

	/// <summary>Whether it holds on to a native window.</summary>
	public bool HasSurface => _surface.IsNotNull;

	public bool Configure(int width, int height, PresentMode mode, out TextureFormat format)
	{
		// Once: a window that the GPU refused is not tried in each frame.
		if (!_isOpen)
		{
			_isOpen = true;
			_surface = device.CreateSurface(handle);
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
	/// So does Vulkan when Windows is busy and takes over a second for one, with the same message: a mistake of wgpu 29 (gfx-rs/wgpu#11000).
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
		// Also when the copy was wrong: Vulkan misses a texture that is only released, and DirectX 12 then ends the process.
		if (wgpuSurfacePresent(_surface) == WGPUStatus.Success)
			wgpuTextureRelease(_texture);
		else
			LetGo();
		_texture = default;
	}

	// The texture was not shown, and is not released: that ends the process then, whether the device is lost or not.
	// shortcut: that keeps the device open, next to which another one can crash an NVIDIA driver on Vulkan, until wgpu-native can drop such a texture.
	private void LetGo()
	{
		// Makes a lost device say so.
		var commands = WgpuFrame.Finish(device, wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null), "window");
		if (commands.IsNotNull)
		{
			wgpuCommandBufferRelease(commands);
			device.Errors.Add("window", "the GPU did not show the frame");
		}
		// Vulkan ends the process when the surface goes while the GPU still works for its texture. Not with the poll that waits: that one ends it
		// when the driver lost the device. A driver ends work that takes longer than 2 seconds.
		SpinWait.SpinUntil(IsIdle, 3000);
	}

	private bool IsIdle()
	{
		var isIdle = wgpuDevicePoll(device.Device, false, null);
		return *(byte*)&isIdle != 0; // wgpu-native gives one byte of the four, and leaves the others as they were
	}

	public void Release()
	{
		if (_surface.IsNotNull)
			wgpuSurfaceRelease(_surface);
		_surface = default;
		_isOpen = false;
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
			device.Errors.Add("window", $"the GPU cannot present to this {handle.System} window");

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
