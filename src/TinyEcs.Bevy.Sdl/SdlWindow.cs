using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Sdl;

/// <summary>The SDL windows of <see cref="SdlWindowPlugin"/>, a resource. Dispose it after the last <c>App.Update</c>, on the same thread.</summary>
public sealed unsafe class SdlWindow : IDisposable
{
	private const int KeyCount = 256; // KeyCode ends at 254

	private readonly App _app;
	private readonly World _world;
	private readonly bool _hidden, _touch;
	// Those that are down, with their windows.
	private readonly List<(ulong Id, ulong Window, Vector2 At)> _fingers = [];
	// By their entities. Null for one that SDL could not open: it is not tried again.
	private readonly List<(ulong Entity, SdlNativeWindow? Window)> _windows = [];
	// Those whose entity is gone, hidden until the next pump: what draws lets go of them in the frame between.
	private readonly List<SdlNativeWindow> _closing = [];
	private SdlNativeWindow? _primary;
	// The one that the mouse is in, or was last.
	private (ulong Entity, SdlNativeWindow Window)? _ofMouse;
	private bool _isDisposed;

	// Of all windows of the program: SDL has one cursor.
	private readonly SDL_Cursor*[] _cursors = new SDL_Cursor*[(int)SDL_SystemCursor.SDL_SYSTEM_CURSOR_COUNT];
	private SystemCursorIcon _cursor;
	private bool _cursorVisible = true;

	// Pressed this frame counts as down even when released in it: a touchpad tap is both at once.
	private readonly bool[] _keysDown = new bool[KeyCount], _keysPressed = new bool[KeyCount];
	private MouseButtons _buttonsDown, _buttonsPressed;
	private long _firstPump, _lastPump;

	internal SdlWindow(App app, Window window, bool hidden, bool touch)
	{
		if (touch)
			SDL_SetHint(SDL_HINT_TOUCH_MOUSE_EVENTS, "0"u8);
		if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
			throw new InvalidOperationException($"SDL could not start video: {SDL_GetError()}");
		try
		{
			_primary = new(window, hidden);
		}
		catch
		{
			SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
			throw;
		}
		_primary.WriteTo(ref window);
		(_app, _world, _hidden, _touch) = (app, app.GetWorld(), hidden, touch);
		_windows.Add((_world.Entity().Set(window).Set<PrimaryWindow>().ID, _primary));
	}

	/// <summary>That of the primary window; null when there is none.</summary>
	internal SDL_Window* Native => _primary is null ? null : _primary.Native;

	/// <summary>That of a window; null when there is none.</summary>
	internal SDL_Window* NativeOf(ulong entity)
	{
		foreach (var (known, window) in _windows)
		{
			if (known == entity && window is not null)
				return window.Native;
		}
		return null;
	}

	/// <summary>Null unless <see cref="SdlWindowPlugin.Gamepads"/> asked for them and SDL could start them.</summary>
	internal SdlGamepads? Gamepads { get; set; }

	/// <summary>Closes the windows and quits SDL video. What draws to them goes first.</summary>
	public void Dispose()
	{
		if (_isDisposed)
			return;
		_isDisposed = true;
		Gamepads?.Dispose();
		foreach (var (entity, window) in _windows)
		{
			if (_world.Exists(entity) && _world.Has<Window>(entity))
				_world.Get<Window>(entity).Handle = default; // nothing may present to it any more
			window?.Dispose();
		}
		foreach (var window in _closing)
			window.Dispose();
		_windows.Clear();
		_closing.Clear();
		_primary = null;
		foreach (var cursor in _cursors)
		{
			if (cursor != null)
				SDL_DestroyCursor(cursor);
		}
		if (_touch)
			SDL_ResetHint(SDL_HINT_TOUCH_MOUSE_EVENTS);
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
	}

	internal void Pump(Query<Data<Window>> windows, ResMut<Time> time, ResMut<MouseInput> mouse, ResMut<KeyboardInput> keyboard,
		ResMut<GamepadInput> gamepads, Touches touches, EventWriter<CharInput> text, ResMut<WindowEvents> events, EventWriter<WindowCloseRequested> closeRequests)
	{
		if (_isDisposed)
			return;

		Follow(windows);
		for (var i = _fingers.Count - 1; i >= 0; i--)
		{
			if (!windows.Contains(_fingers[i].Window))
				Lose(i, touches);
		}

		var wheel = 0f;
		SdlNativeWindow? lostFocus = null; // even when it is back by now
		SDL_Event e;
		while (SDL_PollEvent(&e))
		{
			switch (e.Type)
			{
				case SDL_EventType.SDL_EVENT_KEY_DOWN:
					var key = SdlKeyMap.FromScancode(e.key.scancode);
					_keysDown[(int)key] = _keysPressed[(int)key] = true;
					if (key == KeyCode.Back)
						text.Send(new CharInput { Value = '\b' }); // the text editor deletes on the character, repeats included
					break;
				case SDL_EventType.SDL_EVENT_KEY_UP:
					_keysDown[(int)SdlKeyMap.FromScancode(e.key.scancode)] = false;
					break;
				case SDL_EventType.SDL_EVENT_TEXT_INPUT:
					SendText(e.text.text, text);
					break;
				// The environment may ask SDL for a mouse all the same.
				case SDL_EventType.SDL_EVENT_MOUSE_MOTION when _touch && e.motion.which == SDL_TOUCH_MOUSEID:
				case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP when _touch && e.button.which == SDL_TOUCH_MOUSEID:
					break;
				case SDL_EventType.SDL_EVENT_FINGER_DOWN or SDL_EventType.SDL_EVENT_FINGER_MOTION or SDL_EventType.SDL_EVENT_FINGER_UP or SDL_EventType.SDL_EVENT_FINGER_CANCELED:
					if (_touch && e.tfinger.touchID is not (SDL_MOUSE_TOUCHID or SDL_PEN_TOUCHID)) // a pen moves the mouse
						Touch(e.Type, in e.tfinger, touches);
					break;
				case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
					if (Find(e.motion.windowID) is { } under)
					{
						// Free while its window has no focus, but not to go anywhere in it.
						if (under.Window.IsLocked && !under.Window.IsFocused && _windows.Count > 1)
							break;
						under.Window.Moved(in e.motion);
						_ofMouse = under;
					}
					break;
				case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
					var button = ((MouseButton)e.button.button).ToFlag(); // SDL numbers them the same way
					_buttonsDown |= button;
					_buttonsPressed |= button;
					break;
				case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
					_buttonsDown &= ~((MouseButton)e.button.button).ToFlag();
					break;
				case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
					wheel += e.wheel.y;
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
					Find(e.window.windowID)?.Window.Left();
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
					if (Find(e.window.windowID) is { } gained)
					{
						gained.Window.IsFocused = true;
						if (lostFocus != gained.Window)
							lostFocus = null; // it went from one of ours to another
					}
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
					// Also when the window is closing: nobody tells of what is let go after.
					Array.Clear(_keysDown);
					Array.Clear(_keysPressed);
					_buttonsDown = _buttonsPressed = MouseButtons.None;
					if (Find(e.window.windowID) is not { } lost)
						break;
					for (var i = _fingers.Count - 1; i >= 0; i--)
					{
						if (_fingers[i].Window == lost.Entity)
							Lose(i, touches);
					}
					lost.Window.IsFocused = false;
					lostFocus = lost.Window;
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
					if (Find(e.window.windowID) is { } closed)
					{
						closeRequests.Send(new(closed.Entity));
						events.Value.CloseRequested |= closed.Window == _primary;
					}
					break;
				case SDL_EventType.SDL_EVENT_QUIT:
					events.Value.CloseRequested = true;
					break;
				default:
					Gamepads?.Handle(in e, gamepads.Value);
					break;
			}
		}

		var isFocused = false;
		foreach (var (entity, native) in _windows)
		{
			if (native is null)
				continue;
			var oldSize = native.LogicalSize;
			native.Measure();
			if (native == _primary && native.LogicalSize != oldSize)
				events.Value.Resized = native.LogicalSize;
			if (windows.TryGet(entity, out var current))
			{
				current.Deconstruct(out var window);
				if (native.WriteTo(ref window.Ref))
					windows.SetChanged<Window>(entity);
			}
			isFocused |= native.IsFocused;
			if (native.IsLocked && native.IsFocused)
				_ofMouse = (entity, native);
		}

		var now = Stopwatch.GetTimestamp();
		if (_firstPump == 0)
			_firstPump = _lastPump = now;
		time.Value.Frame = (float)Stopwatch.GetElapsedTime(_lastPump, now).TotalSeconds;
		time.Value.Total = (float)Stopwatch.GetElapsedTime(_firstPump, now).TotalMilliseconds;
		_lastPump = now;

		var (ofMouse, withMouse) = _ofMouse ?? default;
		mouse.Value.SetSnapshot(withMouse?.Mouse ?? mouse.Value.Position, _buttonsDown | _buttonsPressed, wheel, isFocused, withMouse is { HasMouse: true }, withMouse?.TakeMotion() ?? default, ofMouse);
		mouse.Value.Update(time.Value.Total);
		_buttonsPressed = MouseButtons.None;

		Span<KeyCode> pressed = stackalloc KeyCode[KeyCount];
		var count = 0;
		for (var i = 1; i < KeyCount; i++)
			if (_keysDown[i] || _keysPressed[i])
				pressed[count++] = (KeyCode)i;
		keyboard.Value.SetSnapshot(pressed[..count], isFocused);
		keyboard.Value.Update(time.Value.Total);
		Array.Clear(_keysPressed);

		Gamepads?.ReadFirstAxes(gamepads.Value);
		gamepads.Value.Update(time.Value.Total, isFocused && lostFocus is null);
	}

	private void Touch(SDL_EventType type, in SDL_TouchFingerEvent e, Touches touches)
	{
		var id = (ulong)e.fingerID;
		var at = _fingers.Count - 1;
		while (at >= 0 && _fingers[at].Id != id)
			at--;
		if (type == SDL_EventType.SDL_EVENT_FINGER_DOWN)
		{
			if (at < 0 && Find(e.windowID) is { } under)
			{
				_fingers.Add((id, under.Entity, new Vector2(e.x, e.y) * under.Window.LogicalSize));
				touches.Feed(new() { Phase = TouchPhase.Started, Id = id, Window = under.Entity, Position = _fingers[^1].At, Force = e.pressure });
			}
			return;
		}
		if (at < 0)
			return; // lost before
		var (_, window, position) = _fingers[at];
		foreach (var (entity, native) in _windows)
		{
			if (entity == window && native is not null)
				position = new Vector2(e.x, e.y) * native.LogicalSize; // it stays with the window it began in
		}
		var phase = type switch
		{
			SDL_EventType.SDL_EVENT_FINGER_MOTION => TouchPhase.Moved,
			SDL_EventType.SDL_EVENT_FINGER_UP => TouchPhase.Ended,
			_ => TouchPhase.Canceled,
		};
		touches.Feed(new() { Phase = phase, Id = id, Window = window, Position = position, Force = e.pressure });
		if (phase == TouchPhase.Moved)
			_fingers[at] = (id, window, position);
		else
			_fingers.RemoveAt(at);
	}

	private void Lose(int finger, Touches touches)
	{
		var (id, window, position) = _fingers[finger];
		_fingers.RemoveAt(finger);
		touches.Feed(new() { Phase = TouchPhase.Canceled, Id = id, Window = window, Position = position });
	}

	// Opens, changes and closes windows as their entities say.
	private void Follow(Query<Data<Window>> windows)
	{
		foreach (var window in _closing)
			window.Dispose();
		_closing.Clear();
		for (var i = _windows.Count - 1; i >= 0; i--)
		{
			var (entity, window) = _windows[i];
			if (windows.Contains(entity))
				continue;
			_windows.RemoveAt(i);
			if (_ofMouse?.Entity == entity)
				_ofMouse = null;
			if (window is null)
				continue;
			SDL_HideWindow(window.Native);
			_closing.Add(window);
		}

		_primary = null;
		foreach (var (entity, window) in windows)
		{
			var native = Open(entity.Ref, in window.Ref);
			if (native is not null && _world.Has<PrimaryWindow>(entity.Ref))
				_primary ??= native;
		}
		// The cursor is that of the window it is in.
		var ofCursor = _ofMouse is { Window.HasMouse: true } withMouse ? withMouse.Window : _primary;
		foreach (var (entity, native) in _windows)
		{
			if (native == ofCursor && native is not null && windows.TryGet(entity, out var row))
			{
				row.Deconstruct(out var window);
				ShowCursor(in window.Ref);
			}
		}
	}

	private SdlNativeWindow? Open(ulong entity, in Window window)
	{
		foreach (var (known, native) in _windows)
		{
			if (known != entity)
				continue;
			native?.Apply(in window);
			return native;
		}
		SdlNativeWindow? opened = null;
		try
		{
			opened = new(window, _hidden);
		}
		catch (InvalidOperationException error)
		{
			_app.ReportError(nameof(SdlWindowPlugin), error);
		}
		_windows.Add((entity, opened));
		return opened;
	}

	// Whose an event is: the primary one's when it names none. None for a window that is closing, or that is not ours.
	private (ulong Entity, SdlNativeWindow Window)? Find(SDL_WindowID id)
	{
		foreach (var (entity, window) in _windows)
		{
			if (window is not null && (id == 0 ? window == _primary : window.Id == id))
				return (entity, window);
		}
		return null;
	}

	private void ShowCursor(in Window window)
	{
		if (window.CursorIcon != _cursor)
		{
			_cursor = window.CursorIcon;
			var kind = Nearest(_cursor);
			ref var cursor = ref _cursors[(int)kind];
			if (cursor == null)
				cursor = SDL_CreateSystemCursor(kind);
			SDL_SetCursor(cursor);
		}
		if (window.CursorVisible != _cursorVisible)
		{
			_cursorVisible = window.CursorVisible;
			if (_cursorVisible)
				SDL_ShowCursor();
			else
				SDL_HideCursor();
		}
	}

	// SDL has only these.
	internal static SDL_SystemCursor Nearest(SystemCursorIcon icon) => icon switch
	{
		SystemCursorIcon.Pointer => SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER,
		SystemCursorIcon.Progress => SDL_SystemCursor.SDL_SYSTEM_CURSOR_PROGRESS,
		SystemCursorIcon.Wait => SDL_SystemCursor.SDL_SYSTEM_CURSOR_WAIT,
		SystemCursorIcon.Crosshair or SystemCursorIcon.Cell => SDL_SystemCursor.SDL_SYSTEM_CURSOR_CROSSHAIR,
		SystemCursorIcon.Text or SystemCursorIcon.VerticalText => SDL_SystemCursor.SDL_SYSTEM_CURSOR_TEXT,
		SystemCursorIcon.Move or SystemCursorIcon.Grab or SystemCursorIcon.Grabbing or SystemCursorIcon.AllScroll => SDL_SystemCursor.SDL_SYSTEM_CURSOR_MOVE,
		SystemCursorIcon.NoDrop or SystemCursorIcon.NotAllowed => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NOT_ALLOWED,
		SystemCursorIcon.EResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_E_RESIZE,
		SystemCursorIcon.NResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_N_RESIZE,
		SystemCursorIcon.NeResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NE_RESIZE,
		SystemCursorIcon.NwResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NW_RESIZE,
		SystemCursorIcon.SResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_S_RESIZE,
		SystemCursorIcon.SeResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_SE_RESIZE,
		SystemCursorIcon.SwResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_SW_RESIZE,
		SystemCursorIcon.WResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_W_RESIZE,
		SystemCursorIcon.EwResize or SystemCursorIcon.ColResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_EW_RESIZE,
		SystemCursorIcon.NsResize or SystemCursorIcon.RowResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NS_RESIZE,
		SystemCursorIcon.NeswResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NESW_RESIZE,
		SystemCursorIcon.NwseResize => SDL_SystemCursor.SDL_SYSTEM_CURSOR_NWSE_RESIZE,
		_ => SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT,
	};

	private static void SendText(byte* text, EventWriter<CharInput> writer)
	{
		var utf8 = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text);
		Span<char> utf16 = stackalloc char[2];
		while (!utf8.IsEmpty)
		{
			Rune.DecodeFromUtf8(utf8, out var rune, out var read);
			utf8 = utf8[read..];
			foreach (var c in utf16[..rune.EncodeToUtf16(utf16)])
				writer.Send(new CharInput { Value = c });
		}
	}
}
