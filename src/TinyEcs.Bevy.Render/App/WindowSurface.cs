using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>The primary window of the frame.</summary>
internal sealed class ExtractedWindow
{
	public WindowHandle Handle;
	public int Width, Height;
	public PresentMode PresentMode;

	/// <summary>
	/// Whether it can be drawn to. False for a frame when the game inserted a new <see cref="Window"/>, until its
	/// host puts the handle back.
	/// </summary>
	public bool IsShown => Handle.System != WindowSystem.None && Width > 0 && Height > 0;

	public void Extract(Query<View<Window>, With<PrimaryWindow>> windows)
	{
		Handle = default;
		foreach (var (_, window) in windows)
		{
			Handle = window.Ref.Handle;
			(Width, Height) = window.Ref.PhysicalSize;
			PresentMode = window.Ref.PresentMode;
			break;
		}
	}
}

/// <summary>Resource of the render app: shows the window's output in the window.</summary>
internal sealed class WindowSurface(RenderDevice device) : IDisposable
{
	private bool _hadNoHandle;
	// Whether the window of the device may be this one's: another app can draw to its own with the same device.
	private bool _isConfigured;

	/// <summary>Frames shown so far.</summary>
	public int Presented { get; private set; }

	/// <summary>
	/// Records the copy of the output to the window. False when this frame does not reach it: there is no window
	/// to show, it is being resized, or the commands of the frame are wrong.
	/// </summary>
	public bool Draw(ExtractedWindow window, Outputs outputs, Blitter blitter)
	{
		// Not in the first frame without one: that may be a new Window, whose host puts the handle back.
		var hasNoHandle = window.Handle.System == WindowSystem.None;
		if (hasNoHandle && _hadNoHandle)
			Dispose();
		_hadNoHandle = hasNoHandle;

		// First what can fail: a texture of the window that is not shown costs a wait or more.
		if (!outputs.TryGet(default, out var output) || !device.CheckFrame())
			return false;
		_isConfigured = true;
		if (!device.ConfigureWindow(window.Handle, window.Width, window.Height, window.PresentMode, out var format))
			return false;
		// An sRGB window encodes what it gets, another one takes the bytes as they are.
		var source = format is TextureFormat.Bgra8UnormSrgb or TextureFormat.Rgba8UnormSrgb ? output.Srgb : output.Unorm;
		if (!blitter.TryBind(source, format, BlendMode.Replace, out var pipeline, out var group))
			return false;

		var isThere = device.AcquireWindow(out var view);
		if (isThere)
			blitter.Draw(pipeline, group, view, LoadOp.Clear, new() { Width = output.Width, Height = output.Height });
		device.Release(group);
		return isThere;
	}

	/// <summary>After a <see cref="Draw"/> that was true: shows the frame, or what the window's texture had before when it was not sent to the GPU.</summary>
	public void Finish(bool submitted)
	{
		device.PresentWindow(); // makes a lost device say so
		if (submitted && device.Errors.Lost is null)
			Presented++;
	}

	/// <summary>Lets go of the window. The next <see cref="Draw"/> takes it again.</summary>
	public void Dispose()
	{
		if (_isConfigured)
			device.ReleaseWindow();
		_isConfigured = false;
	}
}
