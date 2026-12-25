using System.Runtime.InteropServices;
using System.Text;
using System.Text.Unicode;
using TinyEcs.Bevy.Windowing;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>
/// A GPU, through wgpu. The <c>WGPU_BACKEND</c> variable chooses <c>vulkan</c>, <c>dx12</c>, <c>metal</c> or <c>gl</c>, which does not work at present: wgpu
/// refuses every image there. For code that calls wgpu itself it gives the native device and queue, and the handles of what was made with it.
/// </summary>
public sealed unsafe class WgpuDevice : RenderDevice
{
	private const string BackendVariable = "WGPU_BACKEND";

	private static readonly Lazy<bool> s_available = new(() =>
	{
		var instance = CreateInstance(null, out _);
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
	/// <summary>Names what is being made in <see cref="RenderDevice.Errors"/>.</summary>
	internal readonly WgpuErrors Calls;

	/// <summary>What it draws to a window with.</summary>
	private readonly List<WgpuWindow> _windows = [];
	/// <summary>The one that was configured last.</summary>
	internal WgpuWindow? Window { get; private set; }

	private readonly WgpuFrame _frame;

	/// <summary>The graphics API in use: "Vulkan", "DX12", "Metal" or "GL", which does not work at present; "unknown" for any other. The <c>WGPU_BACKEND</c> variable chooses it.</summary>
	public override string GraphicsApi => Backend switch
	{
		WGPUBackendType.Vulkan => "Vulkan",
		WGPUBackendType.D3D12 => "DX12",
		WGPUBackendType.Metal => "Metal",
		WGPUBackendType.OpenGL or WGPUBackendType.OpenGLES => "GL",
		_ => "unknown",
	};

	/// <inheritdoc/>
	public override int MaxTextureSize { get; }

	/// <inheritdoc/>
	public override ulong MaxBufferSize { get; }

	/// <inheritdoc/>
	public override bool CanClampDepth { get; }

	/// <inheritdoc/>
	public override bool CanReadCubeArrays { get; }

	/// <inheritdoc/>
	public override bool CanPrepass => true;

	/// <inheritdoc/>
	public override bool CanCompute { get; }

	/// <inheritdoc/>
	public override bool CanDrawIndirect { get; }

	/// <summary>Whether DXC compiles the shaders. Only on DirectX 12; there FXC, which is part of Windows, does it otherwise.</summary>
	internal bool HasDxc { get; }

	/// <summary>Whether there is a GPU that <see cref="Create(bool, WindowHandle)"/> can use.</summary>
	public static bool IsAvailable => s_available.Value;

	/// <summary>
	/// Opens the fastest GPU, or with <paramref name="fallback"/> the software one. When <c>dxcompiler.dll</c> lies beside the program, DirectX 12 compiles
	/// shaders with it, which is faster. One that does not work is not used, and is reported.
	/// </summary>
	/// <param name="fallback">Whether to take the software one.</param>
	/// <param name="window">A window that it has to be able to present to, when there is one.</param>
	/// <exception cref="InvalidOperationException">There is none.</exception>
	public static WgpuDevice Create(bool fallback = false, WindowHandle window = default) => Create(fallback, window, Path.Combine(AppContext.BaseDirectory, "dxcompiler.dll"));

	/// <summary>As the public one, with a compiler that may lie elsewhere.</summary>
	/// <param name="fallback">Whether to take the software one.</param>
	/// <param name="window">A window that it has to be able to present to, when there is one.</param>
	/// <param name="dxc">The full path of the shader compiler DXC, which DirectX 12 uses when the file is there and works.</param>
	internal static WgpuDevice Create(bool fallback, WindowHandle window, string? dxc)
	{
		if (!File.Exists(dxc))
			return new(fallback, window, null);

		// A device of its own, so that nothing of a failed try is left: not its errors, nor what wgpu calls back later.
		WgpuDevice? tried = null;
		string? reason;
		try
		{
			tried = new(fallback, window, dxc);
			if (tried.IsGoodWithDxc())
				return tried;
			reason = tried.Calls.First ?? tried.Errors.Lost;
		}
		catch (InvalidOperationException e)
		{
			// With a file that it cannot use wgpu has no DirectX 12.
			reason = e.Message;
		}
		tried?.Dispose();

		WgpuDevice device = new(fallback, window, null);
		if (device.Backend == WGPUBackendType.D3D12)
			device.Errors.Add("shader compiler", $"'{dxc}' cannot be used: FXC compiles the shaders{(reason is null ? "" : $". With it: {reason}")}");
		return device;
	}

	private bool IsGoodWithDxc()
	{
		if (!HasDxc)
			return true;
		// A module alone is not compiled yet.
		var pipeline = MakeComputePipeline("shader compiler", new(new("shader compiler", null, "@compute @workgroup_size(1) fn compute() {}", []), []));
		Release(pipeline);
		return pipeline.IsNotNull && Errors.Lost is null;
	}

	private WgpuDevice(bool fallback, WindowHandle window, string? dxc)
	{
		Calls = new(Errors);
		_frame = new(this);
		Instance = CreateInstance(dxc, out var unknown);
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
		HasDxc = dxc is not null && Backend == WGPUBackendType.D3D12;
		wgpuAdapterInfoFreeMembers(info);

		// Without them a device has WebGPU's minimum, textures of 8192 pixels among them.
		wgpuAdapterGetLimits(Adapter, out WGPULimits limits);
		MaxTextureSize = (int)limits.maxTextureDimension2D;
		MaxBufferSize = Math.Min(limits.maxBufferSize, limits.maxStorageBufferBindingSize);
		CanCompute = limits is { maxComputeWorkgroupsPerDimension: > 0, maxStorageTexturesPerShaderStage: >= 4 }; // all of compute is 0 for a GPU without

		CanClampDepth = wgpuAdapterHasFeature(Adapter, WGPUFeatureName.DepthClipControl);
		// Many draws in one call need no feature: where the GPU has none, wgpu makes them one by one.
		CanDrawIndirect = CanCompute && limits.maxStorageBuffersPerShaderStage >= 8 && Backend is not (WGPUBackendType.OpenGL or WGPUBackendType.OpenGLES)
			&& wgpuAdapterHasFeature(Adapter, WGPUFeatureName.IndirectFirstInstance);
		var features = stackalloc WGPUFeatureName[2];
		var featureCount = 0u;
		if (CanClampDepth)
			features[featureCount++] = WGPUFeatureName.DepthClipControl;
		if (CanDrawIndirect)
			features[featureCount++] = WGPUFeatureName.IndirectFirstInstance;
		WGPUDeviceDescriptor descriptor = new() { requiredLimits = &limits, requiredFeatures = features, requiredFeatureCount = featureCount };
		Calls.Attach(ref descriptor);
		WGPUDevice device = default;
		wgpuAdapterRequestDevice(Adapter, &descriptor, new WGPURequestDeviceCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnDevice, userdata1 = &device });
		wgpuInstanceProcessEvents(Instance);
		if (device.IsNull)
		{
			Calls.Detach();
			wgpuAdapterRelease(Adapter);
			wgpuInstanceRelease(Instance);
			throw new InvalidOperationException("The GPU adapter gave no device.");
		}

		Device = device;
		Queue = wgpuDeviceGetQueue(device);
		CanReadCubeArrays = Compiles("@group(0) @binding(0) var cubes: texture_depth_cube_array;"u8);
	}

	// wgpu-native does not tell what a GPU lacks of WebGPU, but it refuses a shader with that.
	private bool Compiles(ReadOnlySpan<byte> source)
	{
		wgpuDevicePushErrorScope(Device, WGPUErrorFilter.Validation);
		fixed (byte* first = source)
		{
			WGPUShaderSourceWGSL wgsl = new() { chain = new() { sType = WGPUSType.ShaderSourceWGSL }, code = new(first, source.Length) };
			WGPUShaderModuleDescriptor descriptor = new() { nextInChain = &wgsl.chain };
			wgpuShaderModuleRelease(wgpuDeviceCreateShaderModule(Device, &descriptor));
		}
		var isGood = false;
		wgpuDevicePopErrorScope(Device, new WGPUPopErrorScopeCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnScope, userdata1 = &isGood });
		wgpuInstanceProcessEvents(Instance);
		return isGood;
	}

	/// <inheritdoc/>
	protected override void Close()
	{
		Calls.Detach();
		wgpuQueueRelease(Queue);
		wgpuDeviceRelease(Device);
		wgpuAdapterRelease(Adapter);
		wgpuInstanceRelease(Instance);
	}

	/// <summary>What wgpu may choose from.</summary>
	/// <param name="name">The value of <c>WGPU_BACKEND</c>.</param>
	/// <param name="unknown">The name, when it is none of ours.</param>
	internal static WGPUInstanceBackend BackendsOf(string? name, out string? unknown)
	{
		unknown = null;
		switch (name?.ToLowerInvariant())
		{
			case "vulkan": return WGPUInstanceBackend.Vulkan;
			case "dx12": return WGPUInstanceBackend.DX12;
			case "metal": return WGPUInstanceBackend.Metal;
			case "gl": return WGPUInstanceBackend.GL;
			case null or "": break;
			case var other: unknown = other; break;
		}
		// Not OpenGL: wgpu would take it where there is no other, and draw nothing.
		return WGPUInstanceBackend.Primary;
	}

	private static WGPUInstance CreateInstance(string? dxc, out string? unknown)
	{
		WGPUInstanceExtras extras = new()
		{
			chain = new() { sType = (WGPUSType)WGPUNativeSType.InstanceExtras },
			backends = BackendsOf(Environment.GetEnvironmentVariable(BackendVariable), out unknown),
			// With its check of indirect draws, though it takes time for each: without it @builtin(vertex_index) is wrong in them on DirectX 12.
			flags = WGPUInstanceFlag.Default,
		};
		var path = Encoding.UTF8.GetBytes(dxc ?? "");
		fixed (byte* first = path)
		{
			if (dxc is not null)
			{
				extras.dx12ShaderCompiler = WGPUDx12Compiler.Dxc;
				extras.dxcPath = new(first, path.Length);
				extras.dxcMaxShaderModel = WGPUDxcMaxShaderModel.V65;
			}
			WGPUInstanceDescriptor descriptor = new() { nextInChain = &extras.chain };
			return wgpuCreateInstance(&descriptor);
		}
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

	/// <summary>The buffer as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUBuffer Native(BufferId buffer) => new(buffer.Value);

	/// <summary>The texture as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUTexture Native(TextureId texture) => new(texture.Value);

	/// <summary>The view as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUTextureView Native(TextureViewId view) => new(view.Value);

	/// <summary>The sampler as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUSampler Native(SamplerId sampler) => new(sampler.Value);

	/// <summary>The layout as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUBindGroupLayout Native(BindGroupLayoutId layout) => new(layout.Value);

	/// <summary>The bind group as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUBindGroup Native(BindGroupId group) => new(group.Value);

	/// <summary>The pipeline as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPURenderPipeline Native(PipelineId pipeline) => new(pipeline.Value);

	/// <summary>The pipeline as wgpu knows it. It stays the id's: release it there.</summary>
	public static WGPUComputePipeline Native(ComputePipelineId pipeline) => new(pipeline.Value);

	/// <summary>The encoder of a pass as wgpu knows it, to record what <see cref="PassEncoder"/> does not have. Null when the pass has ended or could not begin. Do not end or release it.</summary>
	public static WGPURenderPassEncoder Native(PassEncoder pass) => pass is WgpuPass own ? own.Encoder : default;

	/// <inheritdoc/>
	protected override BufferId MakeBuffer(string label, BufferUsage usage, ulong size)
	{
		var native = WGPUBufferUsage.CopyDst;
		if (usage.HasFlag(BufferUsage.Vertex))
			native |= WGPUBufferUsage.Vertex;
		if (usage.HasFlag(BufferUsage.Index))
			native |= WGPUBufferUsage.Index;
		if (usage.HasFlag(BufferUsage.Uniform))
			native |= WGPUBufferUsage.Uniform;
		if (usage.HasFlag(BufferUsage.Storage))
			native |= WGPUBufferUsage.Storage;
		if (usage.HasFlag(BufferUsage.Indirect))
			native |= WGPUBufferUsage.Indirect;
		return new(MakeBuffer(label, native, size).Handle);
	}

	private WGPUBuffer MakeBuffer(string label, WGPUBufferUsage usage, ulong size)
	{
		var name = stackalloc byte[LabelSize];
		WGPUBufferDescriptor descriptor = new() { label = Label(label, name), usage = usage, size = size };
		var began = Calls.Begin(label);
		var buffer = wgpuDeviceCreateBuffer(Device, &descriptor);
		if (Calls.End(began))
			return buffer;
		wgpuBufferRelease(buffer);
		return default;
	}

	/// <inheritdoc/>
	protected override TextureId MakeTexture(string label, in TextureDescriptor texture)
	{
		var usage = WGPUTextureUsage.None;
		if (texture.Usage.HasFlag(TextureUsage.Sampled))
			usage |= WGPUTextureUsage.TextureBinding;
		if (texture.Usage.HasFlag(TextureUsage.Target))
			usage |= WGPUTextureUsage.RenderAttachment;
		if (texture.Usage.HasFlag(TextureUsage.CopySource))
			usage |= WGPUTextureUsage.CopySrc;
		if (texture.Usage.HasFlag(TextureUsage.CopyTarget))
			usage |= WGPUTextureUsage.CopyDst;
		if (texture.Usage.HasFlag(TextureUsage.Storage))
			usage |= WGPUTextureUsage.StorageBinding;

		var formats = stackalloc[] { WGPUTextureFormat.RGBA8Unorm, WGPUTextureFormat.RGBA8UnormSrgb };
		var isColor = texture.Format is TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb;
		var name = stackalloc byte[LabelSize];
		WGPUTextureDescriptor descriptor = new()
		{
			label = Label(label, name),
			usage = usage,
			dimension = WGPUTextureDimension._2D,
			size = new WGPUExtent3D((uint)texture.Width, (uint)texture.Height, (uint)texture.Layers),
			format = Native(texture.Format),
			mipLevelCount = (uint)texture.MipLevels,
			sampleCount = (uint)texture.Samples,
			viewFormatCount = isColor ? 2u : 0,
			viewFormats = isColor ? formats : null,
		};
		var began = Calls.Begin(label);
		var made = wgpuDeviceCreateTexture(Device, &descriptor);
		if (Calls.End(began))
			return new(made.Handle);
		wgpuTextureRelease(made);
		return default;
	}

	/// <inheritdoc/>
	protected override TextureViewId MakeView(string label, TextureId texture, in ViewDescriptor view)
	{
		// Without its label, which wgpu would quote in what it says of others.
		WGPUTextureViewDescriptor descriptor = new()
		{
			format = Native(view.Format),
			dimension = view.Kind switch
			{
				ViewKind.Array => WGPUTextureViewDimension._2DArray,
				ViewKind.CubeArray => WGPUTextureViewDimension.CubeArray,
				ViewKind.Cube => WGPUTextureViewDimension.Cube,
				_ => WGPUTextureViewDimension._2D,
			},
			baseMipLevel = (uint)(view.Level ?? 0),
			mipLevelCount = view.Level is null ? WGPU_MIP_LEVEL_COUNT_UNDEFINED : 1,
			baseArrayLayer = view.Kind == ViewKind.Single ? (uint)view.Layer : 0,
			arrayLayerCount = view.Kind == ViewKind.Single ? 1 : WGPU_ARRAY_LAYER_COUNT_UNDEFINED,
			aspect = WGPUTextureAspect.All,
		};
		var began = Calls.Begin(label);
		var made = wgpuTextureCreateView(Native(texture), &descriptor);
		if (Calls.End(began))
			return new(made.Handle);
		wgpuTextureViewRelease(made);
		return default;
	}

	/// <inheritdoc/>
	protected override SamplerId MakeSampler(string label, in SamplerDescriptor sampler)
	{
		var filter = sampler.Filter == ImageFilter.Nearest ? WGPUFilterMode.Nearest : WGPUFilterMode.Linear;
		WGPUSamplerDescriptor descriptor = new()
		{
			addressModeU = Address(sampler.U),
			addressModeV = Address(sampler.V),
			addressModeW = WGPUAddressMode.ClampToEdge,
			magFilter = filter,
			minFilter = filter,
			mipmapFilter = sampler.Mipmaps ? WGPUMipmapFilterMode.Linear : WGPUMipmapFilterMode.Nearest,
			lodMaxClamp = 32,
			// More than 1 needs three linear filters. The GPU takes fewer when it cannot do 16.
			maxAnisotropy = (ushort)(filter == WGPUFilterMode.Linear && sampler.Mipmaps ? 16 : 1),
			compare = sampler.Compares ? WGPUCompareFunction.GreaterEqual : WGPUCompareFunction.Undefined,
		};
		var began = Calls.Begin(label);
		var made = wgpuDeviceCreateSampler(Device, &descriptor);
		if (Calls.End(began))
			return new(made.Handle);
		wgpuSamplerRelease(made);
		return default;

		static WGPUAddressMode Address(ImageAddressMode mode) => mode switch
		{
			ImageAddressMode.Repeat => WGPUAddressMode.Repeat,
			ImageAddressMode.MirrorRepeat => WGPUAddressMode.MirrorRepeat,
			_ => WGPUAddressMode.ClampToEdge,
		};
	}

	/// <inheritdoc/>
	protected override BindGroupLayoutId MakeLayout(string label, ReadOnlySpan<BindingLayout> bindings)
	{
		var entries = stackalloc WGPUBindGroupLayoutEntry[bindings.Length];
		for (var i = 0; i < bindings.Length; i++)
		{
			ref readonly var binding = ref bindings[i];
			ref var entry = ref entries[i];
			entry = new() { binding = binding.Slot };
			if (binding.Stages.HasFlag(ShaderStages.Vertex))
				entry.visibility |= WGPUShaderStage.Vertex;
			if (binding.Stages.HasFlag(ShaderStages.Fragment))
				entry.visibility |= WGPUShaderStage.Fragment;
			if (binding.Stages.HasFlag(ShaderStages.Compute))
				entry.visibility |= WGPUShaderStage.Compute;
			switch (binding.Kind)
			{
				case BindingKind.Uniform:
				case BindingKind.Storage:
				case BindingKind.StorageWrite:
					entry.buffer = new()
					{
						type = binding.Kind switch
						{
							BindingKind.Uniform => WGPUBufferBindingType.Uniform,
							BindingKind.Storage => WGPUBufferBindingType.ReadOnlyStorage,
							_ => WGPUBufferBindingType.Storage,
						},
						hasDynamicOffset = binding.HasOffset,
						minBindingSize = (ulong)binding.Size,
					};
					break;
				case BindingKind.Texture: entry.texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2D }; break;
				case BindingKind.TextureArray: entry.texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension._2DArray }; break;
				case BindingKind.DepthTextureArray: entry.texture = new() { sampleType = WGPUTextureSampleType.Depth, viewDimension = WGPUTextureViewDimension._2DArray }; break;
				case BindingKind.DepthCubeArray: entry.texture = new() { sampleType = WGPUTextureSampleType.Depth, viewDimension = WGPUTextureViewDimension.CubeArray }; break;
				case BindingKind.CubeTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.Float, viewDimension = WGPUTextureViewDimension.Cube }; break;
				case BindingKind.DepthTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.Depth, viewDimension = WGPUTextureViewDimension._2D }; break;
				case BindingKind.MultisampledDepthTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.Depth, viewDimension = WGPUTextureViewDimension._2D, multisampled = true }; break;
				case BindingKind.MultisampledTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.UnfilterableFloat, viewDimension = WGPUTextureViewDimension._2D, multisampled = true }; break;
				case BindingKind.StorageTexture: entry.storageTexture = new() { access = WGPUStorageTextureAccess.WriteOnly, format = Native(binding.Format), viewDimension = WGPUTextureViewDimension._2D }; break;
				case BindingKind.UnfilteredTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.UnfilterableFloat, viewDimension = WGPUTextureViewDimension._2D }; break;
				case BindingKind.UintTexture: entry.texture = new() { sampleType = WGPUTextureSampleType.Uint, viewDimension = WGPUTextureViewDimension._2D }; break;
				case BindingKind.ComparisonSampler: entry.sampler = new() { type = WGPUSamplerBindingType.Comparison }; break;
				default: entry.sampler = new() { type = WGPUSamplerBindingType.Filtering }; break;
			}
		}

		var name = stackalloc byte[LabelSize];
		WGPUBindGroupLayoutDescriptor descriptor = new() { label = Label(label, name), entryCount = (nuint)bindings.Length, entries = entries };
		var began = Calls.Begin(label);
		var layout = wgpuDeviceCreateBindGroupLayout(Device, &descriptor);
		if (Calls.End(began))
			return new(layout.Handle);
		wgpuBindGroupLayoutRelease(layout);
		return default;
	}

	/// <inheritdoc/>
	protected override BindGroupId MakeBindGroup(string label, BindGroupLayoutId layout, ReadOnlySpan<Binding> bindings)
	{
		var entries = stackalloc WGPUBindGroupEntry[bindings.Length];
		for (var i = 0; i < bindings.Length; i++)
		{
			ref readonly var binding = ref bindings[i];
			entries[i] = new() { binding = binding.Slot, buffer = Native(binding.Buffer), textureView = Native(binding.View), sampler = Native(binding.Sampler) };
			if (binding.Buffer.IsNotNull)
				(entries[i].offset, entries[i].size) = (binding.Offset, binding.Size ?? WGPU_WHOLE_SIZE);
		}

		var name = stackalloc byte[LabelSize];
		WGPUBindGroupDescriptor descriptor = new() { label = Label(label, name), layout = Native(layout), entryCount = (nuint)bindings.Length, entries = entries };
		var began = Calls.Begin(label);
		var group = wgpuDeviceCreateBindGroup(Device, &descriptor);
		if (Calls.End(began))
			return new(group.Handle);
		wgpuBindGroupRelease(group);
		return default;
	}

	/// <inheritdoc/>
	protected override PipelineId MakePipeline(string label, in PipelineDescriptor pipeline) => new(WgpuPipelines.Make(this, label, pipeline).Handle);

	/// <inheritdoc/>
	protected override ComputePipelineId MakeComputePipeline(string label, in ComputePipelineDescriptor pipeline) => new(WgpuPipelines.Make(this, label, pipeline).Handle);

	/// <inheritdoc/>
	protected override void Write(BufferId buffer, ulong offset, ReadOnlySpan<byte> data)
	{
		fixed (byte* first = data)
			wgpuQueueWriteBuffer(Queue, Native(buffer), offset, first, (nuint)data.Length);
	}

	/// <inheritdoc/>
	protected override void Write(TextureId texture, int x, int y, int width, int height, ReadOnlySpan<byte> data, int bytesPerRow, int layer)
	{
		WGPUTexelCopyTextureInfo to = new() { texture = Native(texture), aspect = WGPUTextureAspect.All, origin = new((uint)x, (uint)y, (uint)layer) };
		WGPUTexelCopyBufferLayout layout = new() { bytesPerRow = (uint)bytesPerRow, rowsPerImage = (uint)height };
		WGPUExtent3D size = new((uint)width, (uint)height, 1);
		fixed (byte* first = data)
			wgpuQueueWriteTexture(Queue, &to, first, (nuint)data.Length, &layout, &size);
	}

	/// <inheritdoc/>
	protected override byte[]? Read(TextureId texture, int width, int height)
	{
		// wgpu copies rows that start at multiples of 256 bytes.
		var row = width * 4;
		var stride = (row + 255) / 256 * 256;
		var size = (nuint)stride * (nuint)height;
		var buffer = MakeBuffer("image readback", WGPUBufferUsage.MapRead | WGPUBufferUsage.CopyDst, size);
		if (buffer.IsNull)
			return null;
		try
		{
			var encoder = wgpuDeviceCreateCommandEncoder(Device, (WGPUCommandEncoderDescriptor*)null);
			WGPUTexelCopyTextureInfo from = new() { texture = Native(texture), aspect = WGPUTextureAspect.All };
			WGPUTexelCopyBufferInfo to = new() { buffer = buffer, layout = new() { bytesPerRow = (uint)stride, rowsPerImage = (uint)height } };
			WGPUExtent3D extent = new((uint)width, (uint)height, 1);
			wgpuCommandEncoderCopyTextureToBuffer(encoder, &from, &to, &extent);

			var mapped = false;
			var commands = WgpuFrame.Finish(this, encoder, "image readback");
			if (commands.IsNotNull)
			{
				wgpuQueueSubmit(Queue, 1, &commands);
				wgpuCommandBufferRelease(commands);
				wgpuBufferMapAsync(buffer, WGPUMapMode.Read, 0, size, new WGPUBufferMapCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnMapped, userdata1 = &mapped });
				wgpuDevicePoll(Device, true, null);
			}
			if (!mapped)
				return null;

			var pixels = new byte[row * height];
			var data = (byte*)wgpuBufferGetConstMappedRange(buffer, 0, size);
			for (var y = 0; y < height; y++)
				new ReadOnlySpan<byte>(data + (long)y * stride, row).CopyTo(pixels.AsSpan(y * row));
			wgpuBufferUnmap(buffer);
			return pixels;
		}
		finally
		{
			wgpuBufferRelease(buffer);
		}
	}

	/// <inheritdoc/>
	protected override void StartFrame() => _frame.Begin();

	/// <inheritdoc/>
	protected override PassEncoder StartPass(string label, in PassDescriptor pass) => _frame.BeginPass(label, pass);

	/// <inheritdoc/>
	protected override ComputeEncoder StartComputePass(string label) => _frame.BeginComputePass(label);

	/// <inheritdoc/>
	protected override void Copy(TextureId from, int x, int y, TextureId to, int width, int height) => _frame.Copy(from, x, y, to, width, height);

	/// <inheritdoc/>
	protected override bool Check() => _frame.Check();

	/// <inheritdoc/>
	protected override bool Submit() => _frame.Submit();

	/// <inheritdoc/>
	protected override void Drop() => _frame.Drop();

	/// <inheritdoc/>
	protected override bool Configure(WindowHandle window, int width, int height, PresentMode mode, out TextureFormat format)
	{
		Window = null;
		foreach (var known in _windows)
		{
			if (known.Handle == window)
				Window = known;
		}
		if (Window is null)
			_windows.Add(Window = new(this, window));
		return Window.Configure(width, height, mode, out format);
	}

	/// <inheritdoc/>
	protected override bool Acquire(out TextureViewId view)
	{
		view = default;
		return Window is { } window && window.Acquire(out view);
	}

	/// <inheritdoc/>
	protected override void Present() => Window?.Present();

	/// <inheritdoc/>
	protected override void FreeWindow()
	{
		foreach (var window in _windows)
			window.Release();
		_windows.Clear();
		Window = null;
	}

	/// <inheritdoc/>
	public override bool CanDrawToWindows => true;

	/// <inheritdoc/>
	protected override void FreeWindow(WindowHandle window)
	{
		for (var i = _windows.Count - 1; i >= 0; i--)
		{
			if (_windows[i].Handle != window)
				continue;
			if (Window == _windows[i])
				Window = null;
			_windows[i].Release();
			_windows.RemoveAt(i);
		}
	}

	/// <inheritdoc/>
	protected override void Free(BufferId buffer) => wgpuBufferRelease(Native(buffer));

	/// <inheritdoc/>
	// Never wgpuTextureDestroy: a bind group that still holds the texture would then end the process at the next submit.
	protected override void Free(TextureId texture) => wgpuTextureRelease(Native(texture));

	/// <inheritdoc/>
	protected override void Free(TextureViewId view) => wgpuTextureViewRelease(Native(view));

	/// <inheritdoc/>
	protected override void Free(SamplerId sampler) => wgpuSamplerRelease(Native(sampler));

	/// <inheritdoc/>
	protected override void Free(BindGroupLayoutId layout) => wgpuBindGroupLayoutRelease(Native(layout));

	/// <inheritdoc/>
	protected override void Free(BindGroupId group) => wgpuBindGroupRelease(Native(group));

	/// <inheritdoc/>
	protected override void Free(PipelineId pipeline) => wgpuRenderPipelineRelease(Native(pipeline));

	/// <inheritdoc/>
	protected override void Free(ComputePipelineId pipeline) => wgpuComputePipelineRelease(Native(pipeline));

	/// <summary>The format as wgpu names it, as for a pipeline of your own that draws into a <see cref="RenderPass"/> of that format.</summary>
	public static WGPUTextureFormat Native(TextureFormat format) => format switch
	{
		TextureFormat.R8Unorm => WGPUTextureFormat.R8Unorm,
		TextureFormat.Rgba8Unorm => WGPUTextureFormat.RGBA8Unorm,
		TextureFormat.Rgba8UnormSrgb => WGPUTextureFormat.RGBA8UnormSrgb,
		TextureFormat.Bgra8Unorm => WGPUTextureFormat.BGRA8Unorm,
		TextureFormat.Bgra8UnormSrgb => WGPUTextureFormat.BGRA8UnormSrgb,
		TextureFormat.Depth32Float => WGPUTextureFormat.Depth32Float,
		TextureFormat.Rgba16Float => WGPUTextureFormat.RGBA16Float,
		TextureFormat.Rg16Float => WGPUTextureFormat.RG16Float,
		TextureFormat.Rgb10a2Unorm => WGPUTextureFormat.RGB10A2Unorm,
		TextureFormat.R32Float => WGPUTextureFormat.R32Float,
		TextureFormat.R32Uint => WGPUTextureFormat.R32Uint,
		_ => WGPUTextureFormat.Undefined,
	};

	[UnmanagedCallersOnly]
	private static void OnScope(WGPUPopErrorScopeStatus status, WGPUErrorType type, WGPUStringView message, void* isGood, void* _)
		=> *(bool*)isGood = status == WGPUPopErrorScopeStatus.Success && type == WGPUErrorType.NoError;

	[UnmanagedCallersOnly]
	private static void OnMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* mapped, void* _) => *(bool*)mapped = status == WGPUMapAsyncStatus.Success;

	[UnmanagedCallersOnly]
	private static void OnAdapter(WGPURequestAdapterStatus status, WGPUAdapter adapter, WGPUStringView message, void* result, void* _) => *(WGPUAdapter*)result = adapter;

	[UnmanagedCallersOnly]
	private static void OnDevice(WGPURequestDeviceStatus status, WGPUDevice device, WGPUStringView message, void* result, void* _) => *(WGPUDevice*)result = device;
}
