using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Resource of the game's <see cref="App"/>: the second app, which draws. Its world has no entities; a plugin adds
/// resources and systems to it (<see cref="RenderSteps"/>), and systems of the game that fill them
/// (<see cref="RenderStages.Extract"/>, <see cref="RenderRes{T}"/>). Dispose it after the last
/// <c>App.Update</c>, before the window.
/// </summary>
public sealed unsafe class RenderApp : IDisposable
{
	private readonly App _game;
	private readonly bool _ownsDevice;
	private readonly RenderFrame _frame;
	private readonly List<IDisposable> _owned = [];
	private readonly List<(string Source, Exception Error)> _errors = [];
	private readonly HashSet<(string Source, string Message)> _reported = [];
	private bool _disposed, _lost;

	internal RenderApp(App game, RenderDevice device, bool ownsDevice)
	{
		_game = game;
		_ownsDevice = ownsDevice;
		Device = device;
		App = new(ThreadingMode.Single);
		App.SetErrorHandler(device.Errors.Add);
		App.AddResource(device);
		App.AddResource(_frame = new(device));
	}

	/// <summary>The app that draws. Its systems run on the thread that updates the game.</summary>
	public App App { get; }

	/// <summary>The GPU it draws with, also a resource of <see cref="App"/>.</summary>
	public RenderDevice Device { get; }

	/// <summary>Adds a resource to <see cref="App"/> that is disposed with it, before those added earlier.</summary>
	internal T Own<T>(T resource) where T : class, IDisposable
	{
		App.AddResource(resource);
		_owned.Add(resource);
		return resource;
	}

	/// <summary>Draws the frame that was extracted. What goes wrong is reported to the game, never thrown.</summary>
	internal void Render()
	{
		if (_disposed || _lost)
			return;

		try
		{
			_frame.Begin();
			App.Update();
			var views = App.GetResource<ExtractedViews>().Views;
			var current = App.GetResource<CurrentView>();
			for (current.Index = 0; current.Index < views.Count; current.Index++)
				App.RunSchedule(RenderSteps.Core2d);
			App.RunSchedule(RenderSteps.Finish);
		}
		catch (Exception e)
		{
			Device.Errors.Add("render app", e);
		}
		finally
		{
			_frame.Release();
		}
		Report();
	}

	/// <summary>The pixels of an image as they are on the GPU, RGBA8 rows from the top. Waits for the GPU.</summary>
	/// <exception cref="ArgumentException">The image is not on the GPU, or has another format than RGBA8.</exception>
	/// <exception cref="InvalidOperationException">The GPU did not give them.</exception>
	public byte[] ReadImage(Handle<Image> image)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (!App.GetResource<GpuImages>().TryGet(image, out var source))
			throw new ArgumentException("The image is not on the GPU: it was removed, or not drawn a frame since it was added.", nameof(image));
		if (source.Format == WGPUTextureFormat.R8Unorm)
			throw new ArgumentException("The image is not RGBA8.", nameof(image));

		// wgpu copies rows that start at multiples of 256 bytes.
		var row = source.Width * 4;
		var stride = (row + 255) / 256 * 256;
		var size = (nuint)stride * (nuint)source.Height;
		var buffer = Device.CreateBuffer("image readback", WGPUBufferUsage.MapRead | WGPUBufferUsage.CopyDst, size);
		try
		{
			var encoder = wgpuDeviceCreateCommandEncoder(Device.Device, (WGPUCommandEncoderDescriptor*)null);
			WGPUTexelCopyTextureInfo from = new() { texture = source.Texture, aspect = WGPUTextureAspect.All };
			WGPUTexelCopyBufferInfo to = new() { buffer = buffer, layout = new() { bytesPerRow = (uint)stride, rowsPerImage = (uint)source.Height } };
			WGPUExtent3D extent = new((uint)source.Width, (uint)source.Height, 1);
			wgpuCommandEncoderCopyTextureToBuffer(encoder, &from, &to, &extent);

			var mapped = false;
			if (RenderFrame.Submit(Device, encoder))
			{
				wgpuBufferMapAsync(buffer, WGPUMapMode.Read, 0, size, new WGPUBufferMapCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnMapped, userdata1 = &mapped });
				wgpuDevicePoll(Device.Device, true, null);
			}
			if (!mapped)
				throw new InvalidOperationException("The GPU did not give the pixels of the image.");

			var pixels = new byte[row * source.Height];
			var data = (byte*)wgpuBufferGetConstMappedRange(buffer, 0, size);
			for (var y = 0; y < source.Height; y++)
				new ReadOnlySpan<byte>(data + (long)y * stride, row).CopyTo(pixels.AsSpan(y * row));
			wgpuBufferUnmap(buffer);
			return pixels;
		}
		finally
		{
			wgpuBufferRelease(buffer);
		}
	}

	/// <summary>Frees everything on the GPU, and the device when <see cref="RenderPlugin"/> made it. Later updates of the game draw nothing.</summary>
	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		for (var i = _owned.Count - 1; i >= 0; i--)
			_owned[i].Dispose();
		if (_ownsDevice)
			Device.Dispose();
	}

	// Each message once, not every frame.
	private void Report()
	{
		_errors.Clear();
		Device.Errors.Drain(_errors);
		if (Device.Errors.Lost is { } lost)
		{
			// The others of this frame only follow from it.
			_lost = true;
			_game.ReportError("GPU", new InvalidOperationException(lost));
			return;
		}
		foreach (var (source, error) in _errors)
		{
			if (_reported.Add((source, error.Message)))
				_game.ReportError(source, error);
		}
	}

	[UnmanagedCallersOnly]
	private static void OnMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* mapped, void* _) => *(bool*)mapped = status == WGPUMapAsyncStatus.Success;
}

/// <summary>Resource of the render app: what the frame records its commands into, sent to the GPU once at its end.</summary>
internal sealed unsafe class RenderFrame(RenderDevice device)
{
	/// <summary>Good from <see cref="RenderSteps.PrepareAssets"/> to before <see cref="FinishSets.Present"/>.</summary>
	public WGPUCommandEncoder Encoder { get; private set; }

	public void Begin() => Encoder = wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null);

	/// <summary>Sends the commands to the GPU. False when one was wrong, which was reported: then nothing of the frame is drawn.</summary>
	public bool Submit()
	{
		var encoder = Encoder;
		Encoder = default;
		return Submit(device, encoder);
	}

	/// <summary>Drops the commands, when they were not submitted.</summary>
	public void Release()
	{
		if (Encoder.IsNotNull)
			wgpuCommandEncoderRelease(Encoder);
		Encoder = default;
	}

	/// <summary>Begins a pass over one colour target; the caller ends and releases it.</summary>
	/// <param name="clear">Linear, premultiplied.</param>
	/// <param name="resolve">Gets the picture of a target with several samples.</param>
	/// <param name="depth">A depth buffer, cleared to the farthest.</param>
	public WGPURenderPassEncoder BeginPass(WGPUTextureView target, WGPULoadOp load, Vector4 clear, WGPUTextureView resolve = default, WGPUTextureView depth = default)
	{
		WGPURenderPassColorAttachment color = new()
		{
			view = target,
			resolveTarget = resolve,
			loadOp = load,
			storeOp = resolve.IsNull ? WGPUStoreOp.Store : WGPUStoreOp.Discard,
			depthSlice = WGPU_DEPTH_SLICE_UNDEFINED,
			clearValue = new(clear.X, clear.Y, clear.Z, clear.W),
		};
		WGPURenderPassDepthStencilAttachment depthStencil = new() { view = depth, depthLoadOp = WGPULoadOp.Clear, depthStoreOp = WGPUStoreOp.Discard, depthClearValue = 1 };
		WGPURenderPassDescriptor descriptor = new() { colorAttachmentCount = 1, colorAttachments = &color, depthStencilAttachment = depth.IsNull ? null : &depthStencil };
		return wgpuCommandEncoderBeginRenderPass(Encoder, &descriptor);
	}

	// wgpu-native ends the process when it is given commands that failed, or a lost device.
	internal static bool Submit(RenderDevice device, WGPUCommandEncoder encoder)
	{
		var errors = device.Errors.Count;
		var commands = wgpuCommandEncoderFinish(encoder, (WGPUCommandBufferDescriptor*)null);
		wgpuCommandEncoderRelease(encoder);
		wgpuDevicePoll(device.Device, false, null);
		var good = device.Errors.Count == errors && device.Errors.Lost is null;
		if (good)
			wgpuQueueSubmit(device.Queue, 1, &commands);
		wgpuCommandBufferRelease(commands);
		return good;
	}
}
