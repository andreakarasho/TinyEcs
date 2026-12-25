using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>Copies a texture into a buffer and maps that. It sends commands of its own at once.</summary>
internal sealed unsafe class WgpuRead : TextureRead
{
	private enum State { Waits, Mapped, Failed }

	private readonly WgpuDevice _device;
	private readonly int _row, _stride, _height;
	private WGPUBuffer _buffer;
	private State _state = State.Failed;

	public WgpuRead(WgpuDevice device, TextureId texture, int width, int height)
	{
		_device = device;
		_height = height;
		// wgpu copies rows that start at multiples of 256 bytes.
		_row = width * 4;
		_stride = (_row + 255) / 256 * 256;
		_buffer = device.MakeBuffer("image readback", WGPUBufferUsage.MapRead | WGPUBufferUsage.CopyDst, Size);
		if (_buffer.IsNull)
			return;

		var encoder = wgpuDeviceCreateCommandEncoder(device.Device, (WGPUCommandEncoderDescriptor*)null);
		WGPUTexelCopyTextureInfo from = new() { texture = WgpuDevice.Native(texture), aspect = WGPUTextureAspect.All };
		WGPUTexelCopyBufferInfo to = new() { buffer = _buffer, layout = new() { bytesPerRow = (uint)_stride, rowsPerImage = (uint)height } };
		WGPUExtent3D extent = new((uint)width, (uint)height, 1);
		wgpuCommandEncoderCopyTextureToBuffer(encoder, &from, &to, &extent);
		var commands = WgpuFrame.Finish(device, encoder, "image readback");
		if (commands.IsNull)
			return;
		wgpuQueueSubmit(device.Queue, 1, &commands);
		wgpuCommandBufferRelease(commands);
		_state = State.Waits;
		wgpuBufferMapAsync(_buffer, WGPUMapMode.Read, 0, Size,
			new WGPUBufferMapCallbackInfo { mode = WGPUCallbackMode.AllowProcessEvents, callback = &OnMapped, userdata1 = (void*)GCHandle.ToIntPtr(GCHandle.Alloc(this)) });
	}

	private nuint Size => (nuint)_stride * (nuint)_height;

	/// <inheritdoc/>
	public override bool IsDone(out byte[]? pixels)
	{
		pixels = null;
		if (_buffer.IsNull || _device.Errors.Lost is not null)
			return true;
		if (_state == State.Waits)
			wgpuDevicePoll(_device.Device, false, null);
		if (_state != State.Mapped)
			return _state == State.Failed;

		pixels = new byte[_row * _height];
		var data = (byte*)wgpuBufferGetConstMappedRange(_buffer, 0, Size);
		for (var y = 0; y < _height; y++)
			new ReadOnlySpan<byte>(data + (long)y * _stride, _row).CopyTo(pixels.AsSpan(y * _row));
		return true;
	}

	/// <inheritdoc/>
	public override void Dispose()
	{
		if (_buffer.IsNotNull)
			wgpuBufferRelease(_buffer);
		_buffer = default;
	}

	// Comes once for each map, also for one that was given up: until then the handle keeps what it writes to.
	[UnmanagedCallersOnly]
	private static void OnMapped(WGPUMapAsyncStatus status, WGPUStringView message, void* read, void* _)
	{
		var handle = GCHandle.FromIntPtr((nint)read);
		((WgpuRead)handle.Target!)._state = status == WGPUMapAsyncStatus.Success ? State.Mapped : State.Failed;
		handle.Free();
	}
}
