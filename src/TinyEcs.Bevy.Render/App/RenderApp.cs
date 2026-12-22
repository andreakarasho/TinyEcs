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
	private readonly List<Action> _afterFrame = [];
	private bool _disposed, _lost;

	internal RenderApp(App game, RenderDevice device, bool ownsDevice)
	{
		_game = game;
		_ownsDevice = ownsDevice;
		Device = device;
		App = new(ThreadingMode.Single);
		App.SetErrorHandler(device.Errors.Add);
		App.AddResource(device);
		App.AddResource(_frame = new(Wgpu));
	}

	/// <summary>The app that draws. Its systems run on the thread that updates the game.</summary>
	public App App { get; }

	/// <summary>The GPU it draws with, also a resource of <see cref="App"/>.</summary>
	public RenderDevice Device { get; }

	// What records passes, shows them in the window and reads them back calls wgpu itself.
	internal WgpuDevice Wgpu => (WgpuDevice)Device;

	/// <summary>Adds a resource to <see cref="App"/> that is disposed with it, before those added earlier.</summary>
	internal T Own<T>(T resource) where T : class, IDisposable
	{
		App.AddResource(resource);
		_owned.Add(resource);
		return resource;
	}

	/// <summary>
	/// Adds what drops the changes of assets that were extracted. Not the next extraction: the game may stop between the
	/// two, and only what changed is extracted. Called as well when nothing is drawn any more, or they would pile up.
	/// </summary>
	internal void AfterFrame(Action drop) => _afterFrame.Add(drop);

	/// <summary>Draws the frame that was extracted. What goes wrong is reported to the game, never thrown.</summary>
	internal void Render()
	{
		if (!_disposed && !_lost)
			Draw();
		foreach (var drop in _afterFrame)
			drop();
	}

	private void Draw()
	{
		try
		{
			// A device lost since the last frame says so here.
			_frame.Begin();
			if (Device.Errors.Lost is null)
				RunSteps();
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

	private void RunSteps()
	{
		App.Update();
		var views = App.GetResource<ExtractedViews>().Views;
		var current = App.GetResource<CurrentView>();
		for (current.Index = 0; current.Index < views.Count; current.Index++)
			App.RunSchedule(views[current.Index].Is3d ? RenderSteps.Core3d : RenderSteps.Core2d);
		App.RunSchedule(RenderSteps.Finish);
	}

	/// <summary>The pixels of an image as they are on the GPU, RGBA8 rows from the top. Waits for the GPU.</summary>
	/// <exception cref="ArgumentException">The image is not on the GPU, or has another format than RGBA8.</exception>
	/// <exception cref="InvalidOperationException">The GPU did not give them.</exception>
	public byte[] ReadImage(Handle<Image> image)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (!App.GetResource<GpuImages>().TryGet(image, out var source))
			throw new ArgumentException("The image is not on the GPU: it was removed, or not drawn a frame since it was added.", nameof(image));
		if (source.Format == TextureFormat.R8Unorm)
			throw new ArgumentException("The image is not RGBA8.", nameof(image));

		// wgpu copies rows that start at multiples of 256 bytes.
		var row = source.Width * 4;
		var stride = (row + 255) / 256 * 256;
		var size = (nuint)stride * (nuint)source.Height;
		var buffer = Wgpu.MakeBuffer("image readback", WGPUBufferUsage.MapRead | WGPUBufferUsage.CopyDst, size);
		if (buffer.IsNull)
			throw new InvalidOperationException("The GPU has no room to give the pixels of the image.");
		try
		{
			var encoder = wgpuDeviceCreateCommandEncoder(Wgpu.Device, (WGPUCommandEncoderDescriptor*)null);
			WGPUTexelCopyTextureInfo from = new() { texture = WgpuDevice.Native(source.Texture), aspect = WGPUTextureAspect.All };
			WGPUTexelCopyBufferInfo to = new() { buffer = buffer, layout = new() { bytesPerRow = (uint)stride, rowsPerImage = (uint)source.Height } };
			WGPUExtent3D extent = new((uint)source.Width, (uint)source.Height, 1);
			wgpuCommandEncoderCopyTextureToBuffer(encoder, &from, &to, &extent);

			var mapped = false;
			var commands = RenderFrame.Finish(Wgpu, encoder, "image readback");
			if (commands.IsNotNull)
			{
				wgpuQueueSubmit(Wgpu.Queue, 1, &commands);
				wgpuCommandBufferRelease(commands);
				wgpuBufferMapAsync(buffer, WGPUMapMode.Read, 0, size, new WGPUBufferMapCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnMapped, userdata1 = &mapped });
				wgpuDevicePoll(Wgpu.Device, true, null);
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

	// Each message once, not every frame: those of the last thousand, as they may have numbers in them.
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
			if (_reported.Count == 1000)
				_reported.Clear();
			if (_reported.Add((source, error.Message)))
				_game.ReportError(source, error);
		}
	}

	[UnmanagedCallersOnly]
	private static void OnMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* mapped, void* _) => *(bool*)mapped = status == WGPUMapAsyncStatus.Success;
}

/// <summary>Resource of the render app: what the frame records its commands into, sent to the GPU once at its end.</summary>
internal sealed unsafe class RenderFrame(WgpuDevice device)
{
	private readonly List<WGPUCommandBuffer> _commands = [];
	private string _label = "";
	private bool _good;

	/// <summary>Of the camera's pass that is being recorded.</summary>
	public readonly PassState Pass = new();

	/// <summary>
	/// Good from <see cref="RenderSteps.PrepareAssets"/> to before <see cref="FinishSets.Present"/>. Another one after
	/// each <see cref="BeginPass"/>: read it where it is used.
	/// </summary>
	public WGPUCommandEncoder Encoder { get; private set; }

	public void Begin()
	{
		_good = true;
		Next("frame");
	}

	/// <summary>
	/// Whether all commands so far are good and the device is there; else nothing of the frame is drawn. What comes
	/// after it is sent with them.
	/// </summary>
	public bool Check()
	{
		Next("window");
		return _good &= device.Errors.Lost is null;
	}

	/// <summary>Sends the commands to the GPU, all at once. False when one was wrong, which was reported: then none is sent.</summary>
	public bool Submit()
	{
		End();
		if (_good)
		{
			fixed (WGPUCommandBuffer* commands = CollectionsMarshal.AsSpan(_commands))
				wgpuQueueSubmit(device.Queue, (nuint)_commands.Count, commands);
		}
		else
			Next(""); // makes a lost device say so, which tells the caller why it failed
		Release();
		return _good;
	}

	/// <summary>Drops the commands, when they were not submitted.</summary>
	public void Release()
	{
		foreach (var commands in _commands)
			wgpuCommandBufferRelease(commands);
		_commands.Clear();
		if (Encoder.IsNotNull)
			wgpuCommandEncoderRelease(Encoder);
		Encoder = default;
	}

	// wgpu tells of a wrong command only when its encoder ends, and not in which pass it was: hence an encoder for each label.
	// Making one also makes a lost device say so.
	private void Next(string label)
	{
		End();
		_label = label;
		Encoder = wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null);
	}

	private void End()
	{
		if (Encoder.IsNull)
			return;
		var commands = Finish(device, Encoder, _label);
		Encoder = default;
		if (commands.IsNotNull)
			_commands.Add(commands);
		else
			_good = false;
	}

	/// <summary>Begins a pass over one colour target; the caller ends and releases it.</summary>
	/// <param name="clear">Linear, premultiplied.</param>
	/// <param name="resolve">Gets the picture of a target with several samples.</param>
	/// <param name="depth">A depth buffer, cleared to the farthest.</param>
	/// <param name="label">The source of the errors in the pass.</param>
	public WGPURenderPassEncoder BeginPass(TextureViewId target, WGPULoadOp load, Vector4 clear, TextureViewId resolve = default, TextureViewId depth = default, string label = "pass")
	{
		if (label != _label)
			Next(label);
		var name = stackalloc byte[WgpuDevice.LabelSize];
		WGPURenderPassColorAttachment color = new()
		{
			view = WgpuDevice.Native(target),
			resolveTarget = WgpuDevice.Native(resolve),
			loadOp = load,
			storeOp = resolve.IsNull ? WGPUStoreOp.Store : WGPUStoreOp.Discard,
			depthSlice = WGPU_DEPTH_SLICE_UNDEFINED,
			clearValue = new(clear.X, clear.Y, clear.Z, clear.W),
		};
		WGPURenderPassDepthStencilAttachment depthStencil = new() { view = WgpuDevice.Native(depth), depthLoadOp = WGPULoadOp.Clear, depthStoreOp = WGPUStoreOp.Discard, depthClearValue = 0 };
		WGPURenderPassDescriptor descriptor = new()
		{
			label = WgpuDevice.Label(label, name),
			colorAttachmentCount = 1,
			colorAttachments = &color,
			depthStencilAttachment = depth.IsNull ? null : &depthStencil,
		};
		return wgpuCommandEncoderBeginRenderPass(Encoder, &descriptor);
	}

	/// <summary>Ends an encoder. Null when a command was wrong or the device is lost: wgpu-native ends the process when that is submitted.</summary>
	internal static WGPUCommandBuffer Finish(WgpuDevice device, WGPUCommandEncoder encoder, string label)
	{
		var began = device.Calls.Begin(label);
		var commands = wgpuCommandEncoderFinish(encoder, (WGPUCommandBufferDescriptor*)null);
		wgpuCommandEncoderRelease(encoder);
		wgpuDevicePoll(device.Device, false, null);
		if (device.Calls.End(began) && device.Errors.Lost is null)
			return commands;
		wgpuCommandBufferRelease(commands);
		return default;
	}
}
