using System.Numerics;
using SDL;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Sdl;

/// <summary>One window of SDL, and what its <see cref="Window"/> says.</summary>
internal sealed unsafe class SdlNativeWindow : IDisposable
{
	private readonly nint _metalView;
	// What the real window has: a Window component that differs is a request.
	private Window _has = new();
	// The limits of its size as they were asked for, in window coordinates.
	private (int, int, int, int) _limits;
	// Window coordinates per logical pixel: the scale on Windows and X11, 1 where SDL counts in points (macOS, Wayland).
	private float _coordinates;
	// In window coordinates. It stands still while the mouse is locked, and that is where the cursor comes back.
	private Vector2 _mouse, _motion;
	private bool _isInside;

	/// <exception cref="InvalidOperationException">SDL could not open it.</exception>
	public SdlNativeWindow(in Window window, bool hidden)
	{
		var driver = SDL_GetCurrentVideoDriver();
		_has.Title = window.Title;
		_coordinates = OrOne(SDL_GetDisplayContentScale(SDL_GetPrimaryDisplay()));
		var (width, height) = ToCoordinates(window.LogicalSize);
		// Shown at the end, when it is as it was asked for.
		Native = SDL_CreateWindow(_has.Title, width, height, SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY | SDL_WindowFlags.SDL_WINDOW_HIDDEN
			| (driver == "cocoa" ? SDL_WindowFlags.SDL_WINDOW_METAL : 0));
		if (Native == null)
			throw Failed("SDL could not open a window");
		Id = SDL_GetWindowID(Native);

		var props = SDL_GetWindowProperties(Native);
		switch (driver)
		{
			case "windows":
				_has.Handle = new(WindowSystem.Win32, SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER, 0));
				break;
			case "x11":
				_has.Handle = new(WindowSystem.Xlib, (nint)SDL_GetNumberProperty(props, SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_X11_DISPLAY_POINTER, 0));
				break;
			case "wayland":
				_has.Handle = new(WindowSystem.Wayland, SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_DISPLAY_POINTER, 0));
				break;
			case "cocoa":
				_metalView = SDL_Metal_CreateView(Native);
				if (_metalView == 0)
					throw Failed("SDL could not create a Metal view");
				_has.Handle = new(WindowSystem.Metal, SDL_Metal_GetLayer(_metalView), 0);
				break;
		}

		Measure();
		Apply(window with { LogicalSize = _has.LogicalSize });
		if (!hidden)
			SDL_ShowWindow(Native);
		SDL_StartTextInput(Native);
		IsFocused = (SDL_GetWindowFlags(Native) & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0;
		Measure();
	}

	/// <summary>What events call it.</summary>
	public SDL_WindowID Id { get; }

	/// <summary>Null once disposed.</summary>
	public SDL_Window* Native { get; private set; }

	/// <summary>As last measured.</summary>
	public Vector2 LogicalSize => _has.LogicalSize;

	/// <summary>Whether it has the keyboard, by the events there were.</summary>
	public bool IsFocused { get => _has.Focused; set => _has.Focused = value; }

	/// <summary>Where the mouse is, in logical pixels.</summary>
	public Vector2 Mouse => _mouse / _coordinates;

	/// <summary>Whether the mouse is over it, or locked to it.</summary>
	public bool HasMouse => _isInside || IsLocked;

	/// <summary>Whether the mouse is locked to it, or will be when it has the focus.</summary>
	public bool IsLocked => _has.CursorGrabMode == CursorGrabMode.Locked;

	/// <summary>How far the mouse moved while it was locked, in logical pixels, since this was last asked.</summary>
	public Vector2 TakeMotion()
	{
		var motion = _motion / _coordinates;
		_motion = default;
		return motion;
	}

	private InvalidOperationException Failed(string what)
	{
		var message = $"{what}: {SDL_GetError()}";
		Dispose();
		return new(message);
	}

	public void Dispose()
	{
		if (_metalView != 0 && Native != null)
			SDL_Metal_DestroyView(_metalView);
		if (Native != null)
			SDL_DestroyWindow(Native);
		Native = null;
	}

	/// <summary>Makes the window what the game wrote.</summary>
	public void Apply(in Window window)
	{
		if (window.Title != _has.Title)
			SDL_SetWindowTitle(Native, (_has.Title = window.Title) ?? "");
		if (window.Icon is { } icon && icon != _has.Icon)
			SetIcon(_has.Icon = icon);
		_has.PresentMode = window.PresentMode;

		// Asked before anything changes: a window that leaves full screen gets its size and place back by itself.
		var isWindowed = window.Mode == WindowMode.Windowed;
		var (resizes, moves) = (window.LogicalSize != _has.LogicalSize, window.Position != _has.Position && window.Position != WindowPosition.Automatic);
		var changesMode = window.Mode != _has.Mode;
		var changesMaximized = isWindowed && window.Maximized != _has.Maximized;

		if (changesMode && isWindowed)
		{
			SDL_SetWindowFullscreen(Native, false);
			SDL_SyncWindow(Native);
		}
		if (changesMaximized && !window.Maximized)
		{
			SDL_RestoreWindow(Native);
			SDL_SyncWindow(Native);
		}
		if (window.Decorations != _has.Decorations)
			SDL_SetWindowBordered(Native, _has.Decorations = window.Decorations);
		if (window.Resizable != _has.Resizable)
			SDL_SetWindowResizable(Native, _has.Resizable = window.Resizable);
		SetLimits(window.ResizeConstraints);
		if (resizes)
		{
			var (width, height) = ToCoordinates(window.LogicalSize);
			SDL_SetWindowSize(Native, width, height);
		}
		if (moves)
			Move(window.Position);
		if (changesMaximized && window.Maximized)
			SDL_MaximizeWindow(Native);
		if (changesMode && !isWindowed)
			SDL_SetWindowFullscreen(Native, true);
		if (resizes || moves || changesMode || changesMaximized)
			SDL_SyncWindow(Native); // X11 and Wayland do it later: measuring before that would undo the request

		if (window.CursorGrabMode != _has.CursorGrabMode)
			Grab(window.CursorGrabMode);
	}

	private void SetIcon(WindowIcon icon)
	{
		fixed (byte* pixels = icon.Rgba)
		{
			var surface = SDL_CreateSurfaceFrom(icon.Width, icon.Height, SDL_PIXELFORMAT_RGBA32, (nint)pixels, icon.Width * 4);
			SDL_SetWindowIcon(Native, surface); // takes a copy
			SDL_DestroySurface(surface);
		}
	}

	// Each frame, as they are in logical pixels and the scale can change.
	private void SetLimits(in WindowResizeConstraints of)
	{
		var (minWidth, minHeight, maxWidth, maxHeight) = (Limit(of.MinWidth), Limit(of.MinHeight), Limit(of.MaxWidth), Limit(of.MaxHeight));
		if (_limits == (minWidth, minHeight, maxWidth, maxHeight))
			return;
		_limits = (minWidth, minHeight, maxWidth, maxHeight);
		// SDL refuses a least size above the greatest one it knows.
		SDL_SetWindowMaximumSize(Native, 0, 0);
		SDL_SetWindowMinimumSize(Native, minWidth, minHeight);
		SDL_SetWindowMaximumSize(Native, maxWidth, maxHeight);

		// Infinite, not a number or below 0: none, which SDL calls 0.
		int Limit(float logical) => logical * _coordinates is > 0 and < int.MaxValue and var size ? (int)MathF.Round(size) : 0;
	}

	// SDL places what is inside of the border.
	private void Move(WindowPosition position)
	{
		if (position.Corner is not var (x, y))
		{
			var center = (int)SDL_WINDOWPOS_CENTERED_DISPLAY(SDL_GetDisplayForWindow(Native));
			SDL_SetWindowPosition(Native, center, center);
			return;
		}
		int top, left;
		SDL_GetWindowBordersSize(Native, &top, &left, null, null);
		var density = OrOne(SDL_GetWindowPixelDensity(Native));
		SDL_SetWindowPosition(Native, (int)MathF.Round(x / density) + left, (int)MathF.Round(y / density) + top);
	}

	private void Grab(CursorGrabMode mode)
	{
		var wasLocked = _has.CursorGrabMode == CursorGrabMode.Locked;
		var isLocked = mode == CursorGrabMode.Locked;
		// SDL lets go of the mouse while the window has no focus, and takes it again after.
		SDL_SetWindowMouseGrab(Native, mode == CursorGrabMode.Confined);
		if (wasLocked != isLocked && !SDL_SetWindowRelativeMouseMode(Native, isLocked))
		{
			// Put back by WriteTo. One that was confined is not any more.
			if (isLocked)
				_has.CursorGrabMode = CursorGrabMode.None;
			return;
		}
		_has.CursorGrabMode = mode;
		if (isLocked && !_isInside)
		{
			// It was nowhere. Nobody moved it there: no PositionOffset.
			var middle = _has.LogicalSize * _coordinates / 2;
			_motion += _mouse - middle;
			_mouse = middle;
		}
		else if (wasLocked && _has.Focused)
			SDL_WarpMouseInWindow(Native, _mouse.X, _mouse.Y);
	}

	/// <summary>The mouse moved over it.</summary>
	public void Moved(in SDL_MouseMotionEvent e)
	{
		if (IsLocked)
		{
			_motion += new Vector2(e.xrel, e.yrel);
			return;
		}
		_mouse = new(e.x, e.y);
		_isInside = true;
	}

	/// <summary>The mouse left it.</summary>
	public void Left() => _isInside = false;

	/// <summary>Reads what the real window is like now.</summary>
	public void Measure()
	{
		int width, height;
		SDL_GetWindowSizeInPixels(Native, &width, &height);
		_has.ScaleFactor = OrOne(SDL_GetWindowDisplayScale(Native));
		var density = OrOne(SDL_GetWindowPixelDensity(Native));
		_coordinates = _has.ScaleFactor / density;
		// From the pixels, so that LogicalSize * ScaleFactor rounds back to them.
		_has.LogicalSize = new Vector2(width, height) / _has.ScaleFactor;

		int x, y, top = 0, left = 0;
		SDL_GetWindowPosition(Native, &x, &y);
		SDL_GetWindowBordersSize(Native, &top, &left, null, null);
		_has.Position = WindowPosition.At((int)MathF.Round((x - left) * density), (int)MathF.Round((y - top) * density));

		var flags = SDL_GetWindowFlags(Native);
		_has.Mode = (flags & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0 ? WindowMode.BorderlessFullscreen : WindowMode.Windowed;
		// In full screen SDL may say either.
		if (_has.Mode == WindowMode.Windowed)
			_has.Maximized = (flags & SDL_WindowFlags.SDL_WINDOW_MAXIMIZED) != 0;
	}

	/// <summary>Writes what the real window has. False when that is there already.</summary>
	public bool WriteTo(ref Window window)
	{
		// Also puts back what a whole new Window, inserted over the old one, has lost.
		if (window.LogicalSize == _has.LogicalSize && window.ScaleFactor == _has.ScaleFactor && window.Focused == _has.Focused && window.Handle == _has.Handle
			&& window.Position == _has.Position && window.Mode == _has.Mode && window.Maximized == _has.Maximized && window.CursorGrabMode == _has.CursorGrabMode)
			return false;
		(window.LogicalSize, window.ScaleFactor, window.Focused, window.Handle) = (_has.LogicalSize, _has.ScaleFactor, _has.Focused, _has.Handle);
		(window.Position, window.Mode, window.Maximized, window.CursorGrabMode) = (_has.Position, _has.Mode, _has.Maximized, _has.CursorGrabMode);
		return true;
	}

	private (int Width, int Height) ToCoordinates(Vector2 logical)
		=> ((int)MathF.Round(logical.X * _coordinates), (int)MathF.Round(logical.Y * _coordinates));

	// SDL answers 0 when it does not know a scale.
	private static float OrOne(float scale) => scale > 0 ? scale : 1;
}
