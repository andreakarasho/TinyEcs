using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>The primary window of the frame.</summary>
internal sealed class ExtractedWindow
{
	public WindowHandle Handle;
	public int Width, Height;
	public PresentMode PresentMode;

	/// <summary>
	/// Whether it can be drawn to. False for a frame when the game inserted a new <see cref="Window"/>, until its
	/// host puts the handle back.
	/// </summary>
	public bool IsShown => Handle.System != WindowSystem.None && Width > 0 && Height > 0;

	public void Extract(Query<View<Window>, With<PrimaryWindow>> windows)
	{
		Handle = default;
		foreach (var (_, window) in windows)
		{
			Handle = window.Ref.Handle;
			(Width, Height) = window.Ref.PhysicalSize;
			PresentMode = window.Ref.PresentMode;
			break;
		}
	}
}

/// <summary>Resource of the render app: shows the window's output in the window.</summary>
internal sealed unsafe class WindowSurface(RenderDevice device) : IDisposable
{
	private WGPUSurface _surface;
	private WindowHandle _handle;
	private WGPUSurfaceConfiguration _configuration;
	private PresentMode _presentMode;
	private WGPUPresentMode _withoutVsync;
	private WGPUTexture _texture;
	// Of the copy to it.
	private WGPURenderPipeline _pipeline;
	private WGPUBindGroup _group;
	private bool _hadNoHandle;

	/// <summary>Whether it holds on to a native window.</summary>
	public bool HasSurface => _surface.IsNotNull;

	/// <summary>Frames shown so far.</summary>
	public int Presented { get; private set; }

	/// <summary>
	/// Records the copy of the output to the window. False when this frame does not reach it: there is no window
	/// to show, it is being resized, or the commands of the frame are wrong.
	/// </summary>
	public bool Draw(ExtractedWindow window, Outputs outputs, Blitter blitter, RenderFrame frame)
	{
		// Not in the first frame without one: that may be a new Window, whose host puts the handle back.
		var hasNoHandle = window.Handle.System == WindowSystem.None;
		if (hasNoHandle && _hadNoHandle)
			Dispose();
		_hadNoHandle = hasNoHandle;

		// First what can fail. A texture that is not shown is not given back by Vulkan, makes DirectX 12 wait, and
		// asking a lost device for one ends the process.
		if (!outputs.TryGet(default, out var output) || !frame.Check() || !Configure(window))
			return false;
		// An sRGB window encodes what it gets, another one takes the bytes as they are.
		var source = _configuration.format is WGPUTextureFormat.BGRA8UnormSrgb or WGPUTextureFormat.RGBA8UnormSrgb ? output.Srgb : output.Unorm;
		if (!blitter.TryBind(source, _configuration.format, PipelineCache.Replace, out _pipeline, out _group))
			return false;

		wgpuSurfaceGetCurrentTexture(_surface, out WGPUSurfaceTexture current);
		if (current.status is not (WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal or WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal))
		{
			if (current.texture.IsNotNull)
				wgpuTextureRelease(current.texture);
			wgpuBindGroupRelease(_group);
			if (current.status == WGPUSurfaceGetCurrentTextureStatus.Outdated)
				_configuration.width = 0; // configured again in the next frame
			else if (current.status == WGPUSurfaceGetCurrentTextureStatus.Lost)
				Dispose(); // made again in the next frame
			return false;
		}

		_texture = current.texture;
		Copy(frame);
		return true;
	}

	private void Copy(RenderFrame frame)
	{
		var view = wgpuTextureCreateView(_texture, null);
		Blitter.Draw(frame, _pipeline, _group, view, WGPULoadOp.Clear, new() { Width = (int)_configuration.width, Height = (int)_configuration.height });
		wgpuTextureViewRelease(view);
	}

	/// <summary>After a <see cref="Draw"/> that was true: shows the frame, or the last one again when it was not sent to the GPU.</summary>
	public void Finish(bool submitted, RenderFrame frame)
	{
		if (!submitted && device.Errors.Lost is null)
		{
			// The output still has the last picture; the window's texture has an older one on DirectX 12.
			frame.Begin();
			Copy(frame);
			frame.Submit();
		}
		wgpuBindGroupRelease(_group);
		if (device.Errors.Lost is null)
		{
			// Also when the copy was wrong: Vulkan misses a texture that is only released, and DirectX 12 then ends the process.
			wgpuSurfacePresent(_surface);
			wgpuTextureRelease(_texture);
			if (submitted)
				Presented++;
		}
		// Else the device was lost since Draw, and the texture is let go: to release it then ends the process.
		// shortcut: that keeps the device open, next to which another one can crash an NVIDIA driver on Vulkan, until wgpu-native can drop such a texture.
		_texture = default;
	}

	public void Dispose()
	{
		if (_surface.IsNotNull)
			wgpuSurfaceRelease(_surface);
		_surface = default;
		_handle = default;
		_configuration = default;
	}

	private bool Configure(ExtractedWindow window)
	{
		if (window.Handle != _handle)
		{
			Dispose();
			_handle = window.Handle;
			_surface = device.CreateSurface(window.Handle);
			if (_surface.IsNotNull)
				Choose();
		}
		if (_surface.IsNull || _configuration.format == WGPUTextureFormat.Undefined)
			return false;

		if (_configuration.width == window.Width && _configuration.height == window.Height && _presentMode == window.PresentMode)
			return true;

		_presentMode = window.PresentMode;
		_configuration.presentMode = window.PresentMode == PresentMode.AutoNoVsync ? _withoutVsync : WGPUPresentMode.Fifo;
		_configuration.width = (uint)window.Width;
		_configuration.height = (uint)window.Height;
		fixed (WGPUSurfaceConfiguration* configuration = &_configuration)
			wgpuSurfaceConfigure(_surface, configuration);
		return true;
	}

	// The format and present modes from what the window can do.
	private void Choose()
	{
		wgpuSurfaceGetCapabilities(_surface, device.Adapter, out WGPUSurfaceCapabilities capabilities);
		var formats = new ReadOnlySpan<WGPUTextureFormat>(capabilities.formats, (int)capabilities.formatCount);
		var modes = new ReadOnlySpan<WGPUPresentMode>(capabilities.presentModes, (int)capabilities.presentModeCount);
		if (formats.IsEmpty)
			device.Errors.Add("window", $"the GPU cannot present to this {_handle.System} window");

		_configuration = new()
		{
			device = device.Device,
			format = formats.IsEmpty ? WGPUTextureFormat.Undefined : formats[0],
			usage = WGPUTextureUsage.RenderAttachment,
			alphaMode = WGPUCompositeAlphaMode.Auto,
		};
		foreach (var format in formats)
		{
			if (format is WGPUTextureFormat.BGRA8Unorm or WGPUTextureFormat.RGBA8Unorm)
			{
				_configuration.format = format;
				break;
			}
		}

		_withoutVsync = modes.Contains(WGPUPresentMode.Immediate) ? WGPUPresentMode.Immediate
			: modes.Contains(WGPUPresentMode.Mailbox) ? WGPUPresentMode.Mailbox
			: WGPUPresentMode.Fifo;
		wgpuSurfaceCapabilitiesFreeMembers(capabilities);
	}
}
