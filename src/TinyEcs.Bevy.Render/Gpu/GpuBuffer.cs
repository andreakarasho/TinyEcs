using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Values collected each frame, then copied to the GPU at once. It grows and never shrinks.</summary>
internal sealed class GpuBuffer<T>(string label, BufferUsage usage) : IDisposable where T : unmanaged
{
	private T[] _items = [];
	private int _capacity;
	private RenderDevice? _device;

	/// <summary>Null until the first <see cref="Upload"/> of anything, and when it is too large, which was reported: draw nothing then, as no pass may get a null buffer. Another one after it grew: it goes into no bind group kept longer.</summary>
	public BufferId Buffer { get; private set; }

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

	/// <summary>Adds room for some values, all of which are to be written: they may be those of an earlier frame. Good until something else is added.</summary>
	public Span<T> AddRange(int count)
	{
		if (Count + count > _items.Length)
			Array.Resize(ref _items, Math.Max(Count + count, _items.Length * 2));
		Count += count;
		return _items.AsSpan(Count - count, count);
	}

	/// <summary>All of them, to write where <see cref="AddRange"/> made room, on any thread. Good until something else is added.</summary>
	public Span<T> Items => _items.AsSpan(0, Count);

	public unsafe void Upload(RenderDevice device)
	{
		if (Count == 0)
			return;
		_device = device;
		if (!device.CanWrite(Count, sizeof(T)))
		{
			device.Errors.Add(label, RenderDevice.TooLarge);
			Dispose();
			return;
		}
		if (_capacity < Count)
		{
			_capacity = _items.Length;
			var old = Buffer;
			Buffer = device.CreateBuffer(label, usage, (ulong)_capacity * (ulong)sizeof(T));
			device.Release(old);
			if (Buffer.IsNull)
			{
				_capacity = 0;
				return;
			}
		}
		device.WriteBuffer(Buffer, 0, MemoryMarshal.AsBytes(_items.AsSpan(0, Count)));
	}

	public void Dispose()
	{
		_device?.Release(Buffer);
		Buffer = default;
		_capacity = 0;
	}
}
