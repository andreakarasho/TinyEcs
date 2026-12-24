using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Sdl;

/// <summary>The SDL window of <see cref="SdlWindowPlugin"/>, a resource. Dispose it after the last <c>App.Update</c>, on the same thread.</summary>
public sealed unsafe class SdlWindow : IDisposable
{
	private const int KeyCount = 256; // KeyCode ends at 254

	private readonly SdlNativeWindow _window;
	private readonly World _world;
	private readonly ulong _entity;

	// Of all windows of the program: SDL has one cursor.
	private readonly SDL_Cursor*[] _cursors = new SDL_Cursor*[(int)SDL_SystemCursor.SDL_SYSTEM_CURSOR_COUNT];
	private SystemCursorIcon _cursor;
	private bool _cursorVisible = true;

	// Pressed this frame counts as down even when released in it: a touchpad tap is both at once.
	private readonly bool[] _keysDown = new bool[KeyCount], _keysPressed = new bool[KeyCount];
	private MouseButtons _buttonsDown, _buttonsPressed;
	private long _firstPump, _lastPump;

	internal SdlWindow(World world, Window window, bool hidden)
	{
		if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
			throw new InvalidOperationException($"SDL could not start video: {SDL_GetError()}");
		try
		{
			_window = new(window, hidden);
		}
		catch
		{
			SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
			throw;
		}
		_window.WriteTo(ref window);
		_world = world;
		_entity = world.Entity().Set(window).Set<PrimaryWindow>().ID;
	}

	/// <summary>Null once disposed.</summary>
	internal SDL_Window* Native => _window.Native;

	/// <summary>Null unless <see cref="SdlWindowPlugin.Gamepads"/> asked for them and SDL could start them.</summary>
	internal SdlGamepads? Gamepads { get; set; }

	/// <summary>Closes the window and quits SDL video. What draws to the window goes first.</summary>
	public void Dispose()
	{
		if (Native == null)
			return;
		if (_world.Exists(_entity) && _world.Has<Window>(_entity))
			_world.Get<Window>(_entity).Handle = default; // nothing may present to it any more
		Gamepads?.Dispose();
		_window.Dispose();
		foreach (var cursor in _cursors)
		{
			if (cursor != null)
				SDL_DestroyCursor(cursor);
		}
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
	}

	internal void Pump(Query<Data<Window>> windows, ResMut<Time> time, ResMut<MouseInput> mouse, ResMut<KeyboardInput> keyboard,
		ResMut<GamepadInput> gamepads, EventWriter<CharInput> text, ResMut<WindowEvents> events)
	{
		if (Native == null)
			return;

		if (windows.TryGet(_entity, out var requested))
		{
			requested.Deconstruct(out var window);
			_window.Apply(in window.Ref);
			ShowCursor(in window.Ref);
		}

		var wheel = 0f;
		var lostFocus = false; // even when it is back by now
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
				case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
					_window.Moved(in e.motion);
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
					_window.Left();
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
					_window.IsFocused = true;
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
					_window.IsFocused = false;
					lostFocus = true;
					Array.Clear(_keysDown);
					Array.Clear(_keysPressed);
					_buttonsDown = _buttonsPressed = MouseButtons.None;
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED:
				case SDL_EventType.SDL_EVENT_QUIT:
					events.Value.CloseRequested = true;
					break;
				default:
					Gamepads?.Handle(in e, gamepads.Value);
					break;
			}
		}

		var oldSize = _window.LogicalSize;
		_window.Measure();
		if (_window.LogicalSize != oldSize)
			events.Value.Resized = _window.LogicalSize;
		if (windows.TryGet(_entity, out var current))
		{
			current.Deconstruct(out var window);
			if (_window.WriteTo(ref window.Ref))
				windows.SetChanged<Window>(_entity);
		}

		var now = Stopwatch.GetTimestamp();
		if (_firstPump == 0)
			_firstPump = _lastPump = now;
		time.Value.Frame = (float)Stopwatch.GetElapsedTime(_lastPump, now).TotalSeconds;
		time.Value.Total = (float)Stopwatch.GetElapsedTime(_firstPump, now).TotalMilliseconds;
		_lastPump = now;

		mouse.Value.SetSnapshot(_window.Mouse, _buttonsDown | _buttonsPressed, wheel, _window.IsFocused, _window.HasMouse, _window.TakeMotion());
		mouse.Value.Update(time.Value.Total);
		_buttonsPressed = MouseButtons.None;

		Span<KeyCode> pressed = stackalloc KeyCode[KeyCount];
		var count = 0;
		for (var i = 1; i < KeyCount; i++)
			if (_keysDown[i] || _keysPressed[i])
				pressed[count++] = (KeyCode)i;
		keyboard.Value.SetSnapshot(pressed[..count], _window.IsFocused);
		keyboard.Value.Update(time.Value.Total);
		Array.Clear(_keysPressed);

		Gamepads?.ReadFirstAxes(gamepads.Value);
		gamepads.Value.Update(time.Value.Total, _window.IsFocused && !lostFocus);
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
