using System.Runtime.InteropServices;
using System.Text.Unicode;
using TinyEcs.Bevy.Windowing;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>A GPU, through wgpu. The <c>WGPU_BACKEND</c> variable chooses <c>vulkan</c>, <c>dx12</c>, <c>metal</c> or <c>gl</c>.</summary>
public sealed unsafe class RenderDevice : IDisposable
{
	private const string BackendVariable = "WGPU_BACKEND";

	private static readonly Lazy<bool> s_available = new(() =>
	{
		var instance = CreateInstance(out _);
		var adapter = RequestAdapter(instance, false, default);
		if (adapter.IsNotNull)
			wgpuAdapterRelease(adapter);
		wgpuInstanceRelease(instance);
		return adapter.IsNotNull;
	});

	/// <summary>The wgpu device.</summary>
	public readonly WGPUDevice Device;
	/// <summary>Its queue.</summary>
	public readonly WGPUQueue Queue;

	internal readonly WGPUInstance Instance;
	internal readonly WGPUAdapter Adapter;
	internal readonly WGPUBackendType Backend;
	internal readonly RenderErrors Errors = new();
	/// <summary>The largest width or height of a texture.</summary>
	internal readonly int MaxTextureSize;

	/// <summary>For tests: whether the GPU is to refuse the texture, buffer or bind group with this label.</summary>
	internal Func<string, bool>? Refuses;

	private bool _disposed;

	/// <summary>The graphics API in use: "Vulkan", "DX12", "Metal" or "GL"; "unknown" for any other. The <c>WGPU_BACKEND</c> variable chooses it.</summary>
	public string GraphicsApi => Backend switch
	{
		WGPUBackendType.Vulkan => "Vulkan",
		WGPUBackendType.D3D12 => "DX12",
		WGPUBackendType.Metal => "Metal",
		WGPUBackendType.OpenGL or WGPUBackendType.OpenGLES => "GL",
		_ => "unknown",
	};

	/// <summary>Whether there is a GPU that <see cref="Create(bool)"/> can use.</summary>
	public static bool IsAvailable => s_available.Value;

	/// <summary>Opens the fastest GPU, or with <paramref name="fallback"/> the software one.</summary>
	/// <exception cref="InvalidOperationException">There is none.</exception>
	public static RenderDevice Create(bool fallback = false) => new(fallback, default);

	/// <summary>As <see cref="Create(bool)"/>, but a GPU that can present to a window.</summary>
	internal static RenderDevice Create(bool fallback, WindowHandle window) => new(fallback, window);

	private RenderDevice(bool fallback, WindowHandle window)
	{
		Instance = CreateInstance(out var unknown);
		if (unknown is not null)
			Errors.Add(BackendVariable, $"ignored: '{unknown}' is not vulkan, dx12, metal or gl");

		var surface = CreateSurface(window);
		Adapter = RequestAdapter(Instance, fallback, surface);
		if (surface.IsNotNull)
			wgpuSurfaceRelease(surface);
		if (Adapter.IsNull)
		{
			var backend = Environment.GetEnvironmentVariable(BackendVariable);
			wgpuInstanceRelease(Instance);
			throw new InvalidOperationException("No GPU adapter was found"
				+ (string.IsNullOrEmpty(backend) ? "." : $" ({BackendVariable} is '{backend}')."));
		}

		wgpuAdapterGetInfo(Adapter, out WGPUAdapterInfo info);
		Backend = info.backendType;
		wgpuAdapterInfoFreeMembers(info);

		// Without them a device has WebGPU's minimum, textures of 8192 pixels among them.
		wgpuAdapterGetLimits(Adapter, out WGPULimits limits);
		MaxTextureSize = (int)limits.maxTextureDimension2D;

		WGPUDeviceDescriptor descriptor = new() { requiredLimits = &limits };
		Errors.Attach(ref descriptor);
		WGPUDevice device = default;
		wgpuAdapterRequestDevice(Adapter, &descriptor, new WGPURequestDeviceCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnDevice, userdata1 = &device });
		wgpuInstanceProcessEvents(Instance);
		if (device.IsNull)
		{
			Errors.Detach();
			wgpuAdapterRelease(Adapter);
			wgpuInstanceRelease(Instance);
			throw new InvalidOperationException("The GPU adapter gave no device.");
		}

		Device = device;
		Queue = wgpuDeviceGetQueue(device);
	}

	/// <summary>Releases the device. What was made with it goes first.</summary>
	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		Errors.Detach();
		wgpuQueueRelease(Queue);
		wgpuDeviceRelease(Device);
		wgpuAdapterRelease(Adapter);
		wgpuInstanceRelease(Instance);
	}

	private static WGPUInstance CreateInstance(out string? unknown)
	{
		unknown = null;
		var backends = WGPUInstanceBackend.All;
		switch (Environment.GetEnvironmentVariable(BackendVariable)?.ToLowerInvariant())
		{
			case null or "": break;
			case "vulkan": backends = WGPUInstanceBackend.Vulkan; break;
			case "dx12": backends = WGPUInstanceBackend.DX12; break;
			case "metal": backends = WGPUInstanceBackend.Metal; break;
			case "gl": backends = WGPUInstanceBackend.GL; break;
			case var other: unknown = other; break;
		}

		WGPUInstanceExtras extras = new()
		{
			chain = new() { sType = (WGPUSType)WGPUNativeSType.InstanceExtras },
			backends = backends,
			flags = WGPUInstanceFlag.Default,
		};
		WGPUInstanceDescriptor descriptor = new() { nextInChain = &extras.chain };
		return wgpuCreateInstance(&descriptor);
	}

	private static WGPUAdapter RequestAdapter(WGPUInstance instance, bool fallback, WGPUSurface surface)
	{
		WGPUAdapter adapter = default;
		WGPURequestAdapterOptions options = new()
		{
			powerPreference = WGPUPowerPreference.HighPerformance,
			forceFallbackAdapter = fallback,
			compatibleSurface = surface,
		};
		wgpuInstanceRequestAdapter(instance, &options, new WGPURequestAdapterCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnAdapter, userdata1 = &adapter });
		wgpuInstanceProcessEvents(instance);
		return adapter;
	}

	/// <summary>The surface of a window; null when there is no window.</summary>
	internal WGPUSurface CreateSurface(WindowHandle window)
	{
		WGPUSurfaceDescriptor descriptor = new();
		switch (window.System)
		{
			case WindowSystem.Win32:
				WGPUSurfaceSourceWindowsHWND win32 = new()
				{
					chain = new() { sType = WGPUSType.SurfaceSourceWindowsHWND },
					hinstance = (void*)window.Display,
					hwnd = (void*)window.Window,
				};
				descriptor.nextInChain = &win32.chain;
				return wgpuInstanceCreateSurface(Instance, &descriptor);
			case WindowSystem.Xlib:
				WGPUSurfaceSourceXlibWindow xlib = new()
				{
					chain = new() { sType = WGPUSType.SurfaceSourceXlibWindow },
					display = (void*)window.Display,
					window = (ulong)window.Window,
				};
				descriptor.nextInChain = &xlib.chain;
				return wgpuInstanceCreateSurface(Instance, &descriptor);
			case WindowSystem.Wayland:
				WGPUSurfaceSourceWaylandSurface wayland = new()
				{
					chain = new() { sType = WGPUSType.SurfaceSourceWaylandSurface },
					display = (void*)window.Display,
					surface = (void*)window.Window,
				};
				descriptor.nextInChain = &wayland.chain;
				return wgpuInstanceCreateSurface(Instance, &descriptor);
			case WindowSystem.Metal:
				WGPUSurfaceSourceMetalLayer metal = new()
				{
					chain = new() { sType = WGPUSType.SurfaceSourceMetalLayer },
					layer = (void*)window.Window,
				};
				descriptor.nextInChain = &metal.chain;
				return wgpuInstanceCreateSurface(Instance, &descriptor);
			default:
				return default;
		}
	}

	/// <summary>Bytes that <see cref="Label"/> writes at most.</summary>
	internal const int LabelSize = 128;

	/// <summary>A label for wgpu, written to <paramref name="utf8"/> and cut to its size. It allocates nothing.</summary>
	internal static WGPUStringView Label(string label, byte* utf8)
	{
		Utf8.FromUtf16(label, new(utf8, LabelSize), out _, out var length);
		return new(utf8, length);
	}

	/// <summary>A 2D texture. RGBA8 ones can be viewed as sRGB and not. Null when the GPU refused it, as for all that is made here: that was reported under its label.</summary>
	internal WGPUTexture CreateTexture(string label, int width, int height, WGPUTextureFormat format, WGPUTextureUsage usage, int samples = 1, int mipLevels = 1)
	{
		if (IsRefused(label))
			return default;
		var formats = stackalloc[] { WGPUTextureFormat.RGBA8Unorm, WGPUTextureFormat.RGBA8UnormSrgb };
		var isColor = format is WGPUTextureFormat.RGBA8Unorm or WGPUTextureFormat.RGBA8UnormSrgb;
		var name = stackalloc byte[LabelSize];
		WGPUTextureDescriptor descriptor = new()
		{
			label = Label(label, name),
			usage = usage,
			dimension = WGPUTextureDimension._2D,
			size = new WGPUExtent3D((uint)width, (uint)height, 1),
			format = format,
			mipLevelCount = (uint)mipLevels,
			sampleCount = (uint)samples,
			viewFormatCount = isColor ? 2u : 0,
			viewFormats = isColor ? formats : null,
		};
		var began = Errors.Begin(label);
		var texture = wgpuDeviceCreateTexture(Device, &descriptor);
		if (Errors.End(began))
			return texture;
		wgpuTextureRelease(texture);
		return default;
	}

	/// <summary>A view of one mip level, or of all when <paramref name="level"/> is null.</summary>
	internal static WGPUTextureView CreateView(WGPUTexture texture, WGPUTextureFormat format, int? level = null)
	{
		WGPUTextureViewDescriptor descriptor = new()
		{
			format = format,
			dimension = WGPUTextureViewDimension._2D,
			baseMipLevel = (uint)(level ?? 0),
			mipLevelCount = level is null ? WGPU_MIP_LEVEL_COUNT_UNDEFINED : 1,
			arrayLayerCount = 1,
			aspect = WGPUTextureAspect.All,
		};
		return wgpuTextureCreateView(texture, &descriptor);
	}

	private bool IsRefused(string label)
	{
		if (Refuses is null || !Refuses(label))
			return false;
		Errors.Add(label, "refused by a test");
		return true;
	}

	internal WGPUBuffer CreateBuffer(string label, WGPUBufferUsage usage, ulong size)
	{
		if (IsRefused(label))
			return default;
		var name = stackalloc byte[LabelSize];
		WGPUBufferDescriptor descriptor = new() { label = Label(label, name), usage = usage, size = size };
		var began = Errors.Begin(label);
		var buffer = wgpuDeviceCreateBuffer(Device, &descriptor);
		if (Errors.End(began))
			return buffer;
		wgpuBufferRelease(buffer);
		return default;
	}

	/// <summary>A buffer for <paramref name="count"/> items, or for <paramref name="needed"/> when the GPU refuses that: only a refusal of those is reported.</summary>
	/// <param name="count">Gets how many there is room for.</param>
	internal WGPUBuffer CreateBuffer(string label, WGPUBufferUsage usage, int stride, int needed, ref int count)
	{
		var began = Errors.Count;
		var buffer = CreateBuffer(label, usage, (ulong)count * (ulong)stride);
		if (buffer.IsNotNull || count == needed)
			return buffer;
		Errors.Forget(began);
		count = needed;
		return CreateBuffer(label, usage, (ulong)count * (ulong)stride);
	}

	internal WGPUBindGroupLayout CreateLayout(string label, ReadOnlySpan<WGPUBindGroupLayoutEntry> entries)
	{
		var name = stackalloc byte[LabelSize];
		fixed (WGPUBindGroupLayoutEntry* first = entries)
		{
			WGPUBindGroupLayoutDescriptor descriptor = new() { label = Label(label, name), entryCount = (nuint)entries.Length, entries = first };
			var began = Errors.Begin(label);
			var layout = wgpuDeviceCreateBindGroupLayout(Device, &descriptor);
			if (Errors.End(began))
				return layout;
			wgpuBindGroupLayoutRelease(layout);
			return default;
		}
	}

	internal WGPUBindGroup CreateBindGroup(string label, WGPUBindGroupLayout layout, ReadOnlySpan<WGPUBindGroupEntry> entries)
	{
		if (IsRefused(label))
			return default;
		// wgpu-native ends the process on these.
		if (layout.IsNull)
		{
			Errors.Add(label, "its bind group has no layout");
			return default;
		}
		foreach (ref readonly var entry in entries)
		{
			if (entry.buffer.IsNull && entry.textureView.IsNull && entry.sampler.IsNull)
			{
				Errors.Add(label, $"its bind group has nothing at binding {entry.binding}");
				return default;
			}
		}

		var name = stackalloc byte[LabelSize];
		fixed (WGPUBindGroupEntry* first = entries)
		{
			WGPUBindGroupDescriptor descriptor = new() { label = Label(label, name), layout = layout, entryCount = (nuint)entries.Length, entries = first };
			var began = Errors.Begin(label);
			var group = wgpuDeviceCreateBindGroup(Device, &descriptor);
			if (Errors.End(began))
				return group;
			wgpuBindGroupRelease(group);
			return default;
		}
	}

	[UnmanagedCallersOnly]
	private static void OnAdapter(WGPURequestAdapterStatus status, WGPUAdapter adapter, WGPUStringView message, void* result, void* _) => *(WGPUAdapter*)result = adapter;

	[UnmanagedCallersOnly]
	private static void OnDevice(WGPURequestDeviceStatus status, WGPUDevice device, WGPUStringView message, void* result, void* _) => *(WGPUDevice*)result = device;
}
