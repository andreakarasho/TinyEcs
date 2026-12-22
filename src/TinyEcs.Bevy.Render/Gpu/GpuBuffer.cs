using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>Values collected each frame, then copied to the GPU at once. It grows and never shrinks.</summary>
internal sealed class GpuBuffer<T>(string label, WGPUBufferUsage usage) : IDisposable where T : unmanaged
{
	private T[] _items = [];
	private int _capacity;

	/// <summary>Null until the first <see cref="Upload"/> of anything, and when the GPU refused its size, which was reported: draw nothing then, as wgpu-native ends the process when a pass gets a null buffer. Another one after it grew: it goes into no bind group kept longer.</summary>
	public WGPUBuffer Buffer { get; private set; }

	public int Count { get; private set; }

	public void Clear() => Count = 0;

	/// <summary>Adds a value and returns its index.</summary>
	public int Add(in T value)
	{
		if (Count == _items.Length)
			Array.Resize(ref _items, Math.Max(16, Count * 2));
		_items[Count] = value;
		return Count++;
	}

	public unsafe void Upload(RenderDevice device)
	{
		if (Count == 0)
			return;
		if (_capacity < Count)
		{
			_capacity = _items.Length;
			var old = Buffer;
			Buffer = device.CreateBuffer(label, usage | WGPUBufferUsage.CopyDst, (ulong)_capacity * (ulong)sizeof(T));
			Release(old);
			if (Buffer.IsNull)
			{
				_capacity = 0;
				return;
			}
		}
		fixed (T* data = _items)
			wgpuQueueWriteBuffer(device.Queue, Buffer, 0, data, (nuint)Count * (nuint)sizeof(T));
	}

	public void Dispose()
	{
		Release(Buffer);
		Buffer = default;
		_capacity = 0;
	}

	private static void Release(WGPUBuffer buffer)
	{
		if (buffer.IsNotNull)
			wgpuBufferRelease(buffer);
	}
}
