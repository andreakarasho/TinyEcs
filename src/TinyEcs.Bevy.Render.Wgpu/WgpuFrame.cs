using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>What the frame of a <see cref="WgpuDevice"/> records its commands into, sent to the GPU once at its end.</summary>
internal sealed unsafe class WgpuFrame(WgpuDevice device)
{
	// Null once finished, and what each gave. They stay open until Check or Submit: wgpu-native never frees commands that were finished and not
	// sent, a megabyte or more in each frame, but it does free an encoder that was not finished.
	private readonly List<(WGPUCommandEncoder Encoder, string Label)> _encoders = [];
	private readonly List<WGPUCommandBuffer> _commands = [];
	private readonly WgpuPass _pass = new();
	private readonly WgpuCompute _compute = new();
	private WGPUCommandEncoder _encoder;
	private string _label = "";
	// The last encoder that was wrong, by its place in the frame.
	private int _wrong = int.MaxValue;

	public void Begin() => Next("frame");

	/// <summary>
	/// Whether all commands so far are good and the device is there; else the frame is only good for <see cref="Drop"/>. What comes
	/// after it is sent with them.
	/// </summary>
	public bool Check()
	{
		var isGood = Finish();
		Next("window");
		return isGood && device.Errors.Lost is null;
	}

	/// <summary>Sends the commands to the GPU, all at once. False when one was wrong, which was reported: then none is sent.</summary>
	public bool Submit()
	{
		if (!Finish())
		{
			Drop();
			return false;
		}
		fixed (WGPUCommandBuffer* commands = CollectionsMarshal.AsSpan(_commands))
			wgpuQueueSubmit(device.Queue, (nuint)_commands.Count, commands);
		Release();
		return true;
	}

	/// <summary>Drops the commands, but not what was written.</summary>
	public void Drop()
	{
		Release();
		wgpuCommandEncoderRelease(wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null)); // makes a lost device say so
		// What was written waits for the next submit, and there is none while every frame is wrong.
		if (device.Errors.Lost is null)
			wgpuQueueSubmit(device.Queue, 0, null);
	}

	private void Release()
	{
		foreach (var (encoder, _) in _encoders)
		{
			if (encoder.IsNotNull)
				wgpuCommandEncoderRelease(encoder);
		}
		foreach (var commands in _commands)
		{
			if (commands.IsNotNull)
				wgpuCommandBufferRelease(commands);
		}
		_encoders.Clear();
		_commands.Clear();
	}

	// wgpu tells of a wrong command only when its encoder ends, and not in which pass it was: hence an encoder for each label.
	// Making one also makes a lost device say so.
	private void Next(string label)
	{
		_label = label;
		_encoder = wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null);
		_encoders.Add((_encoder, label));
		_commands.Add(default);
	}

	// Whether all encoders so far are good. First the one that was wrong the last time: when it is again, the others are not finished, and
	// what is wrong in them is reported once that one is good.
	// shortcut: a mistake after a Check that was true keeps what that finished, in each frame; only the pass that draws to the window comes there.
	private bool Finish()
	{
		if (_wrong < _encoders.Count && !Finish(_wrong))
			return false;
		var isGood = true;
		for (var i = 0; i < _encoders.Count; i++)
		{
			if (Finish(i))
				continue;
			isGood = false;
			_wrong = i;
		}
		return isGood;
	}

	private bool Finish(int index)
	{
		var (encoder, label) = _encoders[index];
		if (encoder.IsNull)
			return true;
		_encoders[index] = default;
		_commands[index] = Finish(device, encoder, label);
		return _commands[index].IsNotNull;
	}

	public PassEncoder BeginPass(string label, in PassDescriptor pass)
	{
		if (label != _label)
			Next(label);
		var name = stackalloc byte[WgpuDevice.LabelSize];
		var colors = stackalloc WGPURenderPassColorAttachment[2];
		colors[0] = new()
		{
			view = WgpuDevice.Native(pass.Target),
			resolveTarget = WgpuDevice.Native(pass.Resolve),
			loadOp = pass.Load == LoadOp.Clear ? WGPULoadOp.Clear : WGPULoadOp.Load,
			storeOp = pass.Resolve.IsNull || pass.KeepSamples ? WGPUStoreOp.Store : WGPUStoreOp.Discard,
			depthSlice = WGPU_DEPTH_SLICE_UNDEFINED,
			clearValue = new(pass.Clear.X, pass.Clear.Y, pass.Clear.Z, pass.Clear.W),
		};
		colors[1] = new() { view = WgpuDevice.Native(pass.Second), loadOp = WGPULoadOp.Clear, storeOp = WGPUStoreOp.Store, depthSlice = WGPU_DEPTH_SLICE_UNDEFINED };
		WGPURenderPassDepthStencilAttachment depthStencil = new()
		{
			view = WgpuDevice.Native(pass.Depth),
			depthLoadOp = pass.LoadDepth ? WGPULoadOp.Load : WGPULoadOp.Clear,
			depthStoreOp = pass.KeepDepth ? WGPUStoreOp.Store : WGPUStoreOp.Discard,
			depthClearValue = 0,
		};
		WGPURenderPassDescriptor descriptor = new()
		{
			label = WgpuDevice.Label(label, name),
			colorAttachmentCount = pass.Target.IsNull ? 0u : pass.Second.IsNull ? 1u : 2,
			colorAttachments = pass.Target.IsNull ? null : colors,
			depthStencilAttachment = pass.Depth.IsNull ? null : &depthStencil,
		};
		_pass.Start(wgpuCommandEncoderBeginRenderPass(_encoder, &descriptor));
		return _pass;
	}

	public ComputeEncoder BeginComputePass(string label)
	{
		if (label != _label)
			Next(label);
		var name = stackalloc byte[WgpuDevice.LabelSize];
		WGPUComputePassDescriptor descriptor = new() { label = WgpuDevice.Label(label, name) };
		_compute.Start(wgpuCommandEncoderBeginComputePass(_encoder, &descriptor));
		return _compute;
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
