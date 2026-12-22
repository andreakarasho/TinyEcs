using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>What the frame of a <see cref="WgpuDevice"/> records its commands into, sent to the GPU once at its end.</summary>
internal sealed unsafe class WgpuFrame(WgpuDevice device)
{
	private readonly List<WGPUCommandBuffer> _commands = [];
	private readonly WgpuPass _pass = new();
	private WGPUCommandEncoder _encoder;
	private string _label = "";
	private bool _good;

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

	/// <summary>
	/// Whether the device is lost, also when it has not said so yet. Outside of a frame. An encoder makes it say so, which is ended
	/// as well: else Vulkan ends the process when the device goes. The next frame sends it: wgpu-native never frees commands that were not sent.
	/// </summary>
	public bool IsLost()
	{
		Next("window");
		End();
		return device.Errors.Lost is not null;
	}

	/// <summary>Drops the commands, when they were not submitted.</summary>
	public void Release()
	{
		foreach (var commands in _commands)
			wgpuCommandBufferRelease(commands);
		_commands.Clear();
		if (_encoder.IsNotNull)
			wgpuCommandEncoderRelease(_encoder);
		_encoder = default;
	}

	// wgpu tells of a wrong command only when its encoder ends, and not in which pass it was: hence an encoder for each label.
	// Making one also makes a lost device say so.
	private void Next(string label)
	{
		End();
		_label = label;
		_encoder = wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null);
	}

	private void End()
	{
		if (_encoder.IsNull)
			return;
		var commands = Finish(device, _encoder, _label);
		_encoder = default;
		if (commands.IsNotNull)
			_commands.Add(commands);
		else
			_good = false;
	}

	public PassEncoder BeginPass(string label, in PassDescriptor pass)
	{
		if (label != _label)
			Next(label);
		var name = stackalloc byte[WgpuDevice.LabelSize];
		WGPURenderPassColorAttachment color = new()
		{
			view = WgpuDevice.Native(pass.Target),
			resolveTarget = WgpuDevice.Native(pass.Resolve),
			loadOp = pass.Load == LoadOp.Clear ? WGPULoadOp.Clear : WGPULoadOp.Load,
			storeOp = pass.Resolve.IsNull ? WGPUStoreOp.Store : WGPUStoreOp.Discard,
			depthSlice = WGPU_DEPTH_SLICE_UNDEFINED,
			clearValue = new(pass.Clear.X, pass.Clear.Y, pass.Clear.Z, pass.Clear.W),
		};
		WGPURenderPassDepthStencilAttachment depthStencil = new() { view = WgpuDevice.Native(pass.Depth), depthLoadOp = WGPULoadOp.Clear, depthStoreOp = WGPUStoreOp.Discard, depthClearValue = 0 };
		WGPURenderPassDescriptor descriptor = new()
		{
			label = WgpuDevice.Label(label, name),
			colorAttachmentCount = 1,
			colorAttachments = &color,
			depthStencilAttachment = pass.Depth.IsNull ? null : &depthStencil,
		};
		_pass.Start(wgpuCommandEncoderBeginRenderPass(_encoder, &descriptor));
		return _pass;
	}

	/// <summary>Records a copy. What is wrong with it is reported under the label of the pass before it.</summary>
	public void Copy(TextureId from, int x, int y, TextureId to, int width, int height)
	{
		WGPUTexelCopyTextureInfo source = new() { texture = WgpuDevice.Native(from), origin = new((uint)x, (uint)y, 0), aspect = WGPUTextureAspect.All };
		WGPUTexelCopyTextureInfo target = new() { texture = WgpuDevice.Native(to), aspect = WGPUTextureAspect.All };
		WGPUExtent3D size = new((uint)width, (uint)height, 1);
		wgpuCommandEncoderCopyTextureToTexture(_encoder, &source, &target, &size);
	}

	/// <summary>Ends an encoder. Null when a command was wrong or the device is lost: wgpu-native ends the process when that is submitted.</summary>
	public static WGPUCommandBuffer Finish(WgpuDevice device, WGPUCommandEncoder encoder, string label)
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
