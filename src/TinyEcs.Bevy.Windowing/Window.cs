using System.Numerics;

namespace TinyEcs.Bevy.Windowing;

/// <summary>A window, on the entity that also has <see cref="PrimaryWindow"/>.</summary>
public struct Window
{
	/// <summary>Title bar text.</summary>
	public string Title;
	/// <summary>Size in logical pixels.</summary>
	public Vector2 LogicalSize;
	/// <summary>Physical pixels per logical pixel.</summary>
	public float ScaleFactor;
	/// <summary>Vertical sync.</summary>
	public PresentMode PresentMode;
	/// <summary>Whether the mouse cursor shows over the window.</summary>
	public bool CursorVisible;
	/// <summary>Whether the window has the keyboard, filled in by the host.</summary>
	public bool Focused;
	/// <summary>
	/// The native window, filled in by the host that opens it. The host sets it to its default before it destroys the
	/// window: presenting to one that is gone can end the process. The second frame without one lets go of the window.
	/// </summary>
	public WindowHandle Handle;

	/// <summary>A 1280x720 window titled "App", with vertical sync and a visible cursor.</summary>
	public Window()
	{
		Title = "App";
		LogicalSize = new(1280, 720);
		ScaleFactor = 1;
		PresentMode = PresentMode.AutoVsync;
		CursorVisible = true;
		Focused = true;
		Handle = default;
	}

	/// <summary><see cref="LogicalSize"/> times <see cref="ScaleFactor"/>, rounded.</summary>
	public readonly (int Width, int Height) PhysicalSize => (
		(int)MathF.Round(LogicalSize.X * ScaleFactor, MidpointRounding.AwayFromZero),
		(int)MathF.Round(LogicalSize.Y * ScaleFactor, MidpointRounding.AwayFromZero));
}

/// <summary>Marks the main window.</summary>
public struct PrimaryWindow;

/// <summary>How frames are presented.</summary>
public enum PresentMode
{
	/// <summary>Vertical sync.</summary>
	AutoVsync,
	/// <summary>No vertical sync.</summary>
	AutoNoVsync,
}

/// <summary>Which windowing system a <see cref="WindowHandle"/> belongs to.</summary>
public enum WindowSystem
{
	/// <summary>No window.</summary>
	None,
	/// <summary><c>Window</c> is the HWND, <c>Display</c> the HINSTANCE.</summary>
	Win32,
	/// <summary>X11 window and display.</summary>
	Xlib,
	/// <summary>Wayland surface and display.</summary>
	Wayland,
	/// <summary><c>Window</c> is the CAMetalLayer.</summary>
	Metal,
	/// <summary>A window that only the app's own <c>RenderDevice</c> can draw to; the two handles are its own.</summary>
	Other,
}

/// <summary>The native handles of a window.</summary>
public readonly record struct WindowHandle(WindowSystem System, nint Window, nint Display);

/// <summary>What happened to the window.</summary>
public sealed class WindowEvents
{
	/// <summary>The user asked to close it.</summary>
	public bool CloseRequested;
	/// <summary>The last new logical size.</summary>
	public Vector2? Resized;
}
