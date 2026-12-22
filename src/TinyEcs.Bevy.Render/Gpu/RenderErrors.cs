using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// What went wrong on a <see cref="RenderDevice"/>, until the render app hands it to the game. wgpu-native
/// reports an error inside the call that made it, so comparing <see cref="Count"/> tells whether a call failed.
/// </summary>
internal sealed unsafe class RenderErrors
{
	private const string Wgpu = "wgpu";

	// By number, not by a pointer: wgpu may call back after the device was disposed.
	private static readonly ConcurrentDictionary<nint, RenderErrors> s_live = new();
	private static int s_last;

	private readonly Lock _lock = new();
	private readonly List<(string Source, Exception Error)> _pending = [];
	private readonly nint _id = Interlocked.Increment(ref s_last);
	private string _label = Wgpu;
	private volatile int _count;
	private volatile string? _lost;

	/// <summary>Number of errors so far.</summary>
	public int Count => _count;

	/// <summary>Why the device was lost; null while it works.</summary>
	public string? Lost => _lost;

	/// <summary>Names the object about to be made in the errors of wgpu, until <see cref="End"/> gets the result.</summary>
	public int Begin(string label)
	{
		_label = label;
		return _count;
	}

	/// <summary>Whether nothing went wrong since <see cref="Begin"/>.</summary>
	public bool End(int began)
	{
		_label = Wgpu;
		return _count == began;
	}

	public void Add(string source, string message) => Add(source, new InvalidOperationException(message));

	public void Add(string source, Exception error)
	{
		lock (_lock)
		{
			_pending.Add((source, error));
			_count++;
		}
	}

	/// <summary>
	/// Drops every error added since <see cref="Count"/> was <paramref name="count"/>, whatever its source, before the next
	/// <see cref="Drain"/>. Only for right after a single call to wgpu on the render thread: wgpu reports inside the call and
	/// the render app runs on one thread, so there is no other error to lose. A lost device stays in <see cref="Lost"/>.
	/// </summary>
	public void Forget(int count)
	{
		lock (_lock)
		{
			_pending.RemoveRange(_pending.Count - (_count - count), _count - count);
			_count = count;
		}
	}

	/// <summary>Moves what was added since the last call.</summary>
	public void Drain(List<(string Source, Exception Error)> errors)
	{
		lock (_lock)
		{
			errors.AddRange(_pending);
			_pending.Clear();
		}
	}

	public void Attach(ref WGPUDeviceDescriptor device)
	{
		s_live[_id] = this;
		device.uncapturedErrorCallbackInfo = new() { callback = &OnError, userdata1 = (void*)_id };
		device.deviceLostCallbackInfo = new() { mode = WGPUCallbackMode.AllowSpontaneous, callback = &OnLost, userdata1 = (void*)_id };
	}

	public void Detach() => s_live.TryRemove(_id, out _);

	[UnmanagedCallersOnly]
	private static void OnError(WGPUDevice* device, WGPUErrorType type, WGPUStringView message, void* id, void* _)
	{
		if (s_live.TryGetValue((nint)id, out var errors))
			errors.Add(errors._label, message.ToString().Trim());
	}

	[UnmanagedCallersOnly]
	private static void OnLost(WGPUDevice* device, WGPUDeviceLostReason reason, WGPUStringView message, void* id, void* _)
	{
		if (s_live.TryGetValue((nint)id, out var errors))
			errors._lost = $"The GPU device was lost ({reason}): {message}. Nothing is drawn any more.";
	}
}
