using System.Numerics;

namespace TinyEcs.Bevy.Windowing;

/// <summary>
/// A window: an entity that gets one opens it at the start of the next frame, and one that is despawned or loses it closes it. Write a field and the real window follows at the start of the next frame.
/// Its host keeps what the user can change too as the real window has it; what the system refuses is put back.
/// </summary>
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
	/// <summary>Whether the mouse cursor is held in the window.</summary>
	public CursorGrabMode CursorGrabMode;
	/// <summary>How the mouse cursor looks over the window.</summary>
	public SystemCursorIcon CursorIcon;
	/// <summary>Whether it fills the screen. Its <see cref="LogicalSize"/> is that of the screen then, and the one from before when it is a window again.</summary>
	public WindowMode Mode;
	/// <summary>Where it is on the desktop. The host keeps it as <see cref="WindowPosition.At"/>.</summary>
	public WindowPosition Position;
	/// <summary>Whether it takes all the room that the desktop has for a window. Only one that is <see cref="Resizable"/> can. Not told, and not changed, while <see cref="Mode"/> is full screen.</summary>
	public bool Maximized;
	/// <summary>Whether it has a title bar and a border.</summary>
	public bool Decorations;
	/// <summary>Whether the user can change its size. The game always can.</summary>
	public bool Resizable;
	/// <summary>How small and how large it can get.</summary>
	public WindowResizeConstraints ResizeConstraints;
	/// <summary>The picture in the title bar and the task bar. Null leaves the one it has. Another picture is another <see cref="WindowIcon"/>.</summary>
	public WindowIcon? Icon;
	/// <summary>Whether the window has the keyboard, filled in by the host.</summary>
	public bool Focused;
	/// <summary>
	/// The native window, filled in by the host that opens it. The host sets it to its default before it destroys the
	/// window: presenting to one that is gone can end the process. The second frame without one lets go of the window.
	/// </summary>
	public WindowHandle Handle;

	/// <summary>A 1280x720 window titled "App", with vertical sync, a visible cursor and a border, that the user can resize.</summary>
	public Window()
	{
		Title = "App";
		LogicalSize = new(1280, 720);
		ScaleFactor = 1;
		PresentMode = PresentMode.AutoVsync;
		CursorVisible = true;
		Decorations = true;
		Resizable = true;
		Focused = true;
		Handle = default;
	}

	/// <summary><see cref="LogicalSize"/> times <see cref="ScaleFactor"/>, rounded.</summary>
	public readonly (int Width, int Height) PhysicalSize => (
		(int)MathF.Round(LogicalSize.X * ScaleFactor, MidpointRounding.AwayFromZero),
		(int)MathF.Round(LogicalSize.Y * ScaleFactor, MidpointRounding.AwayFromZero));
}

/// <summary>Marks the main window, the only one that programs with one have: what names no window means this one.</summary>
public struct PrimaryWindow;

/// <summary>Whether a window fills the screen.</summary>
public enum WindowMode
{
	/// <summary>A part of the desktop.</summary>
	Windowed,
	/// <summary>All of the display that it is on, without a border. The display keeps its resolution.</summary>
	BorderlessFullscreen,
}

/// <summary>Whether the mouse cursor is held in the window. Without the focus it is free; it is held again when the focus is back.</summary>
public enum CursorGrabMode
{
	/// <summary>It is free.</summary>
	None,
	/// <summary>It cannot leave the window.</summary>
	Confined,
	/// <summary>It stands still and is hidden. How far the mouse moves is still told: in <c>MouseInput.PositionOffset</c>, not in <c>Position</c>.</summary>
	Locked,
}

/// <summary>How the mouse cursor looks. A system without one of them shows the nearest it has.</summary>
public enum SystemCursorIcon : byte
{
	/// <summary>The arrow.</summary>
	Default,
	/// <summary>There is a context menu.</summary>
	ContextMenu,
	/// <summary>There is help.</summary>
	Help,
	/// <summary>The hand over a link.</summary>
	Pointer,
	/// <summary>Busy, but it can be used.</summary>
	Progress,
	/// <summary>Busy.</summary>
	Wait,
	/// <summary>Cells can be selected.</summary>
	Cell,
	/// <summary>A cross.</summary>
	Crosshair,
	/// <summary>Text can be selected.</summary>
	Text,
	/// <summary>Vertical text can be selected.</summary>
	VerticalText,
	/// <summary>A shortcut will be made.</summary>
	Alias,
	/// <summary>Something will be copied.</summary>
	Copy,
	/// <summary>Something will be moved.</summary>
	Move,
	/// <summary>It cannot be dropped here.</summary>
	NoDrop,
	/// <summary>It cannot be done.</summary>
	NotAllowed,
	/// <summary>It can be grabbed.</summary>
	Grab,
	/// <summary>It is grabbed.</summary>
	Grabbing,
	/// <summary>The right edge moves.</summary>
	EResize,
	/// <summary>The upper edge moves.</summary>
	NResize,
	/// <summary>The upper right corner moves.</summary>
	NeResize,
	/// <summary>The upper left corner moves.</summary>
	NwResize,
	/// <summary>The lower edge moves.</summary>
	SResize,
	/// <summary>The lower right corner moves.</summary>
	SeResize,
	/// <summary>The lower left corner moves.</summary>
	SwResize,
	/// <summary>The left edge moves.</summary>
	WResize,
	/// <summary>To the left and the right.</summary>
	EwResize,
	/// <summary>Up and down.</summary>
	NsResize,
	/// <summary>To the upper right and the lower left.</summary>
	NeswResize,
	/// <summary>To the upper left and the lower right.</summary>
	NwseResize,
	/// <summary>A column gets wider.</summary>
	ColResize,
	/// <summary>A row gets higher.</summary>
	RowResize,
	/// <summary>It scrolls in any direction.</summary>
	AllScroll,
	/// <summary>It can be made larger.</summary>
	ZoomIn,
	/// <summary>It can be made smaller.</summary>
	ZoomOut,
}

/// <summary>Where a window is on the desktop.</summary>
public readonly record struct WindowPosition
{
	/// <summary>Where the system puts it, or where it is.</summary>
	public static WindowPosition Automatic => default;

	/// <summary>In the middle of the display that it is on.</summary>
	public static WindowPosition Centered => new() { IsCentered = true };

	/// <summary>Its top left corner, that of the title bar where it has one, in physical pixels from the top left of the first display.</summary>
	public static WindowPosition At(int x, int y) => new() { Corner = (x, y) };

	/// <summary>Whether it is <see cref="Centered"/>.</summary>
	public bool IsCentered { get; private init; }

	/// <summary>What <see cref="At"/> got; null for the others.</summary>
	public (int X, int Y)? Corner { get; private init; }
}

/// <summary>The least and the greatest size of a window, in logical pixels. 0, as unless set, is no limit. A greatest size below the least one is ignored.</summary>
public struct WindowResizeConstraints
{
	/// <summary>The least size.</summary>
	public float MinWidth, MinHeight;
	/// <summary>The greatest size.</summary>
	public float MaxWidth, MaxHeight;
}

/// <summary>A picture for <see cref="Window.Icon"/>.</summary>
public sealed class WindowIcon
{
	/// <summary>Size in pixels.</summary>
	public readonly int Width, Height;
	/// <summary>Four bytes for each pixel, red first, rows from the top; the alpha is not multiplied in. It is read when the window gets the icon.</summary>
	public readonly byte[] Rgba;

	/// <param name="width">In pixels.</param>
	/// <param name="height">In pixels.</param>
	/// <param name="rgba">As <see cref="Rgba"/>.</param>
	/// <exception cref="ArgumentException">The size is not that of the pixels, or is 0.</exception>
	public WindowIcon(int width, int height, byte[] rgba)
	{
		ArgumentNullException.ThrowIfNull(rgba);
		if (width <= 0 || height <= 0 || rgba.Length != (long)width * height * 4)
			throw new ArgumentException($"An icon of {width}x{height} pixels needs 4 bytes for each of them, and at least one pixel; it got {rgba.Length} bytes.", nameof(rgba));
		(Width, Height, Rgba) = (width, height, rgba);
	}
}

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

/// <summary>
/// Event: the user asked to close a window, the primary one too. It stays open until its entity is despawned.
/// </summary>
/// <param name="Window">The entity of the window.</param>
public readonly record struct WindowCloseRequested(ulong Window);

/// <summary>What happened to the primary window.</summary>
public sealed class WindowEvents
{
	/// <summary>The user asked to close it, or to end the program.</summary>
	public bool CloseRequested;
	/// <summary>The last new logical size.</summary>
	public Vector2? Resized;
}
