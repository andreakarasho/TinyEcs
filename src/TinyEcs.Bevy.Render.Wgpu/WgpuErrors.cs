using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using WebGPU;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>
/// Adds what wgpu finds wrong to the errors of a device. wgpu-native reports an error inside the call that made it, so
/// counting them tells whether a call failed. <see cref="RenderErrors.Count"/> does not: other threads add to it.
/// </summary>
internal sealed unsafe class WgpuErrors(RenderErrors errors)
{
	private const string Wgpu = "wgpu";

	// By number, not by a pointer: wgpu may call back after the device was disposed.
	private static readonly ConcurrentDictionary<nint, WgpuErrors> s_live = new();
	private static int s_last;

	private readonly RenderErrors _errors = errors;
	private readonly nint _id = Interlocked.Increment(ref s_last);
	private string _label = Wgpu;
	private int _count;

	/// <summary>What wgpu found wrong first; null when nothing was.</summary>
	public string? First { get; private set; }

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
		if (!s_live.TryGetValue((nint)id, out var live))
			return;
		live._count++;
		var text = message.ToString().Trim();
		live.First ??= text;
		live._errors.Add(live._label, text);
	}

	[UnmanagedCallersOnly]
	private static void OnLost(WGPUDevice* device, WGPUDeviceLostReason reason, WGPUStringView message, void* id, void* _)
	{
		if (s_live.TryGetValue((nint)id, out var live))
			live._errors.Lost = $"The GPU device was lost ({reason}): {message}. Nothing is drawn any more.";
	}
}
