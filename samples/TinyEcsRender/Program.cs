using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using WebGPU;
using static SDL.SDL3;
using static WebGPU.WebGPU;

// Clears a window to a changing colour, to prove SDL and wgpu work together under NativeAOT.
// `--frames N` exits after N presented frames: 0, or 1 on a wgpu error or a failed surface.
unsafe
{
	var framesArg = Array.IndexOf(args, "--frames");
	var maxFrames = framesArg >= 0 ? int.Parse(args[framesArg + 1]) : int.MaxValue;

	if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
		return Fail($"SDL_Init: {SDL_GetError()}");
	var driver = SDL_GetCurrentVideoDriver();
	var window = SDL_CreateWindow("TinyEcsRender", 1280, 720,
		SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY
		| (driver == "cocoa" ? SDL_WindowFlags.SDL_WINDOW_METAL : 0));
	if (window == null)
		return Fail($"SDL_CreateWindow: {SDL_GetError()}");

	WGPUInstanceDescriptor instanceDesc = new();
	var instance = wgpuCreateInstance(&instanceDesc);
	var surface = CreateSurface(instance, window, driver);
	if (surface.IsNull)
		return Fail($"no surface for the video driver '{driver}'");

	WGPUAdapter adapter = default;
	WGPURequestAdapterOptions options = new() { powerPreference = WGPUPowerPreference.HighPerformance, compatibleSurface = surface };
	wgpuInstanceRequestAdapter(instance, &options, new WGPURequestAdapterCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &Callbacks.Adapter, userdata1 = &adapter });
	wgpuInstanceProcessEvents(instance);
	if (adapter.IsNull)
		return Fail("no GPU adapter");

	WGPUDevice device = default;
	WGPUDeviceDescriptor deviceDesc = new() { uncapturedErrorCallbackInfo = new() { callback = &Callbacks.Error } };
	wgpuAdapterRequestDevice(adapter, &deviceDesc, new WGPURequestDeviceCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &Callbacks.Device, userdata1 = &device });
	wgpuInstanceProcessEvents(instance);
	if (device.IsNull)
		return Fail("no GPU device");
	var queue = wgpuDeviceGetQueue(device);

	wgpuSurfaceGetCapabilities(surface, adapter, out WGPUSurfaceCapabilities capabilities);
	WGPUSurfaceConfiguration config = new()
	{
		device = device,
		format = capabilities.formats[0],
		usage = WGPUTextureUsage.RenderAttachment,
		alphaMode = WGPUCompositeAlphaMode.Auto,
		presentMode = WGPUPresentMode.Fifo,
	};
	wgpuSurfaceCapabilitiesFreeMembers(capabilities);

	wgpuAdapterGetInfo(adapter, out WGPUAdapterInfo info);
	Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, dynamic code {RuntimeFeature.IsDynamicCodeSupported}, SDL {driver}, {info.device} / {info.backendType}, {config.format}");

	var frame = 0;
	var running = true;
	while (running && frame < maxFrames)
	{
		SDL_Event e;
		while (SDL_PollEvent(&e))
			running &= e.Type != SDL_EventType.SDL_EVENT_QUIT;

		int width, height;
		SDL_GetWindowSizeInPixels(window, &width, &height);
		if (width == 0 || height == 0 || (SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_MINIMIZED) != 0)
		{
			SDL_Delay(10);
			continue;
		}
		if (config.width != width || config.height != height)
		{
			config.width = (uint)width;
			config.height = (uint)height;
			wgpuSurfaceConfigure(surface, &config);
		}

		wgpuSurfaceGetCurrentTexture(surface, out WGPUSurfaceTexture target);
		if (target.status == WGPUSurfaceGetCurrentTextureStatus.Outdated && framesArg < 0)
		{
			config.width = 0; // the window was minimised or resized since its size was read: configure again
			continue;
		}
		if (target.status is not (WGPUSurfaceGetCurrentTextureStatus.SuccessOptimal or WGPUSurfaceGetCurrentTextureStatus.SuccessSuboptimal))
			return Fail($"surface status {target.status} at frame {frame}");

		var view = wgpuTextureCreateView(target.texture, null);
		var encoder = wgpuDeviceCreateCommandEncoder(device, (WGPUCommandEncoderDescriptor*)null);
		WGPURenderPassColorAttachment color = new()
		{
			view = view,
			loadOp = WGPULoadOp.Clear,
			storeOp = WGPUStoreOp.Store,
			depthSlice = WGPU_DEPTH_SLICE_UNDEFINED,
			clearValue = new WGPUColor(0.5 + 0.5 * Math.Sin(frame * 0.02), 0.5 + 0.5 * Math.Sin(frame * 0.02 + 2), 0.5 + 0.5 * Math.Sin(frame * 0.02 + 4), 1),
		};
		WGPURenderPassDescriptor passDesc = new() { colorAttachmentCount = 1, colorAttachments = &color };
		var pass = wgpuCommandEncoderBeginRenderPass(encoder, &passDesc);
		wgpuRenderPassEncoderEnd(pass);
		wgpuRenderPassEncoderRelease(pass);
		var commands = wgpuCommandEncoderFinish(encoder, (WGPUCommandBufferDescriptor*)null);
		wgpuCommandEncoderRelease(encoder);
		wgpuQueueSubmit(queue, 1, &commands);
		wgpuCommandBufferRelease(commands);
		var presented = wgpuSurfacePresent(surface);
		wgpuTextureViewRelease(view);
		wgpuTextureRelease(target.texture);

		if (presented != WGPUStatus.Success)
			return Fail($"present failed at frame {frame}");
		if (Callbacks.Errors > 0)
			return Fail($"wgpu error at frame {frame}");
		frame++;
	}

	wgpuSurfaceUnconfigure(surface);
	wgpuSurfaceRelease(surface);
	wgpuQueueRelease(queue);
	wgpuDeviceRelease(device);
	wgpuAdapterRelease(adapter);
	wgpuInstanceRelease(instance);
	SDL_DestroyWindow(window);
	SDL_Quit();
	Console.WriteLine($"{frame} frames, {Callbacks.Errors} wgpu errors");
	return Callbacks.Errors == 0 ? 0 : 1;
}

static int Fail(string what)
{
	Console.Error.WriteLine(what);
	return 1;
}

static unsafe WGPUSurface CreateSurface(WGPUInstance instance, SDL_Window* window, string? driver)
{
	var props = SDL_GetWindowProperties(window);
	WGPUSurfaceDescriptor desc = new();
	switch (driver)
	{
		case "windows":
			WGPUSurfaceSourceWindowsHWND win32 = new()
			{
				chain = new() { sType = WGPUSType.SurfaceSourceWindowsHWND },
				hinstance = (void*)SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER, 0),
				hwnd = (void*)SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0),
			};
			desc.nextInChain = &win32.chain;
			return wgpuInstanceCreateSurface(instance, &desc);
		case "x11":
			WGPUSurfaceSourceXlibWindow xlib = new()
			{
				chain = new() { sType = WGPUSType.SurfaceSourceXlibWindow },
				display = (void*)SDL_GetPointerProperty(props, SDL_PROP_WINDOW_X11_DISPLAY_POINTER, 0),
				window = (ulong)SDL_GetNumberProperty(props, SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0),
			};
			desc.nextInChain = &xlib.chain;
			return wgpuInstanceCreateSurface(instance, &desc);
		case "wayland":
			WGPUSurfaceSourceWaylandSurface wayland = new()
			{
				chain = new() { sType = WGPUSType.SurfaceSourceWaylandSurface },
				display = (void*)SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_DISPLAY_POINTER, 0),
				surface = (void*)SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER, 0),
			};
			desc.nextInChain = &wayland.chain;
			return wgpuInstanceCreateSurface(instance, &desc);
		case "cocoa":
			WGPUSurfaceSourceMetalLayer metal = new()
			{
				chain = new() { sType = WGPUSType.SurfaceSourceMetalLayer },
				layer = (void*)SDL_Metal_GetLayer(SDL_Metal_CreateView(window)),
			};
			desc.nextInChain = &metal.chain;
			return wgpuInstanceCreateSurface(instance, &desc);
		default:
			return default;
	}
}

static unsafe class Callbacks
{
	public static int Errors;

	[UnmanagedCallersOnly]
	public static void Adapter(WGPURequestAdapterStatus status, WGPUAdapter adapter, WGPUStringView message, void* result, void* _) => *(WGPUAdapter*)result = adapter;

	[UnmanagedCallersOnly]
	public static void Device(WGPURequestDeviceStatus status, WGPUDevice device, WGPUStringView message, void* result, void* _) => *(WGPUDevice*)result = device;

	[UnmanagedCallersOnly]
	public static void Error(WGPUDevice* device, WGPUErrorType type, WGPUStringView message, void* _, void* __)
	{
		Errors++;
		Console.Error.WriteLine($"wgpu error [{type}]: {message}");
	}
}
