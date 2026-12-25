using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>A window of the frame.</summary>
internal struct ExtractedWindow
{
	/// <summary>0 when there is no primary window.</summary>
	public ulong Entity;
	public WindowHandle Handle;
	public int Width, Height;
	public PresentMode PresentMode;

	/// <summary>
	/// Whether it can be drawn to. False for a frame when the game inserted a new <see cref="Window"/>, until its
	/// host puts the handle back.
	/// </summary>
	public readonly bool IsShown => Handle.System != WindowSystem.None && Width > 0 && Height > 0;
}

/// <summary>Resource of the render app: the windows of the frame.</summary>
internal sealed class ExtractedWindows
{
	/// <summary>The first is the primary one, also when there is none.</summary>
	public readonly List<ExtractedWindow> List = [default];

	public void Extract(Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary)
	{
		List.Clear();
		List.Add(default);
		foreach (var (entity, window) in primary)
		{
			List[0] = Of(entity.Ref, window.Ref);
			break;
		}
		foreach (var (entity, window) in windows)
		{
			if (entity.Ref != List[0].Entity)
				List.Add(Of(entity.Ref, window.Ref));
		}

		static ExtractedWindow Of(ulong entity, in Window window)
		{
			var (width, height) = window.PhysicalSize;
			return new() { Entity = entity, Handle = window.Handle, Width = width, Height = height, PresentMode = window.PresentMode };
		}
	}

	/// <summary>Whether there is a window of that entity.</summary>
	public bool Has(ulong entity)
	{
		foreach (ref readonly var window in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(List))
		{
			if (window.Entity == entity)
				return true;
		}
		return false;
	}
}

/// <summary>Shows the output of a window in it.</summary>
internal sealed class WindowSurface(RenderDevice device) : IDisposable
{
	private bool _hadNoHandle;
	// What the device may hold on to for it: another app can draw to its own windows with the same device.
	private WindowHandle _configured;

	/// <summary>The window, for all but the primary one.</summary>
	public ulong Entity { get; init; }

	/// <summary>Frames shown so far.</summary>
	public int Presented { get; private set; }

	/// <summary>
	/// Records the copy of the output to the window. False when this frame does not reach it: there is no window
	/// to show, it is being resized, or the commands of the frame are wrong.
	/// </summary>
	public bool Draw(in ExtractedWindow window, Outputs outputs, Blitter blitter)
	{
		// First what can fail: a texture of the window that is not shown costs a wait or more.
		if (!outputs.TryGet(new() { Window = Entity }, out var output) || !device.CheckFrame())
			return false;
		_configured = window.Handle;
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

	/// <summary>Before <see cref="Draw"/>, in each frame: lets go of a window that is gone, or that is another one now.</summary>
	public void Follow(in ExtractedWindow window)
	{
		// Not in the first frame without a handle: that may be a new Window, whose host puts it back. Without an entity the host closes the window next.
		var hasNoHandle = window.Handle.System == WindowSystem.None;
		if (hasNoHandle ? _hadNoHandle || window.Entity == 0 : device.CanDrawToWindows && window.Handle != _configured)
			Dispose();
		_hadNoHandle = hasNoHandle;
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
		if (_configured != default)
			device.ReleaseWindow(_configured);
		_configured = default;
	}
}

/// <summary>Resource of the render app: the surfaces of all windows.</summary>
internal sealed class WindowSurfaces(RenderDevice device) : IDisposable
{
	private readonly List<WindowSurface> _others = [];
	private bool _isRefused;

	public readonly WindowSurface Primary = new(device);

	/// <summary>Of another window that was drawn to.</summary>
	public WindowSurface? Find(ulong entity) => _others.Find(surface => surface.Entity == entity);

	/// <summary>Lets go of the windows that are gone, sends the frame, and shows it in the primary window. Whether it was good.</summary>
	public bool ShowPrimary(ExtractedWindows windows, Outputs outputs, Blitter blitter)
	{
		for (var i = _others.Count - 1; i >= 0; i--)
		{
			// The first of the list may be one that was not the primary window before.
			if (windows.Has(_others[i].Entity) && _others[i].Entity != windows.List[0].Entity)
				continue;
			_others[i].Dispose();
			_others.RemoveAt(i);
		}
		var window = windows.List[0];
		Primary.Follow(window);
		var isShown = Primary.Draw(window, outputs, blitter);
		var isSent = device.SubmitFrame();
		if (isShown)
			Primary.Finish(isSent);
		return isSent;
	}

	/// <summary>Shows what the last frame drew for the other windows. A frame for each, so that a program with one window has what it had, and no two of their textures are held at once.</summary>
	public void ShowOthers(ExtractedWindows windows, Outputs outputs, Blitter blitter, bool isSent)
	{
		if (windows.List.Count == 1)
			return;
		if (!device.CanDrawToWindows)
		{
			if (!_isRefused)
				device.Errors.Add("window", "this RenderDevice draws to the primary window alone: its CanDrawToWindows is false");
			_isRefused = true;
			return;
		}

		for (var i = 1; i < windows.List.Count; i++)
		{
			var window = windows.List[i];
			WindowSurface? surface = null;
			foreach (var other in _others)
			{
				if (other.Entity == window.Entity)
					surface = other;
			}
			if (surface is null)
				_others.Add(surface = new(device) { Entity = window.Entity });
			surface.Follow(window);
			if (!isSent || !window.IsShown)
				continue;
			device.BeginFrame(); // makes a lost device say so
			if (device.Errors.Lost is not null)
				return;
			var isShown = surface.Draw(window, outputs, blitter);
			var isGood = isShown && device.SubmitFrame();
			device.DropFrame();
			if (isShown)
				surface.Finish(isGood);
		}
	}

	public void Dispose()
	{
		Primary.Dispose();
		foreach (var surface in _others)
			surface.Dispose();
	}
}
