using System.Diagnostics;
using System.Numerics;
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

	private SDL_Window* _window;
	private readonly nint _metalView;
	private readonly WindowHandle _handle;
	private readonly World _world;
	private readonly ulong _entity;

	// What the real window has: a Window component that differs is a request.
	private string _title;
	private bool _cursorVisible = true;
	private Vector2 _size;
	private float _scale;
	// Window coordinates per logical pixel: the scale on Windows and X11, 1 where SDL counts in points (macOS, Wayland).
	private float _coordinates;

	private bool _focused;
	// Pressed this frame counts as down even when released in it: a touchpad tap is both at once.
	private readonly bool[] _keysDown = new bool[KeyCount], _keysPressed = new bool[KeyCount];
	private MouseButtons _buttonsDown, _buttonsPressed;
	private Vector2 _mouse;
	private long _firstPump, _lastPump;

	internal SdlWindow(World world, Window window, bool hidden)
	{
		if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO))
			throw new InvalidOperationException($"SDL could not start video: {SDL_GetError()}");

		var driver = SDL_GetCurrentVideoDriver();
		_title = window.Title;
		_coordinates = OrOne(SDL_GetDisplayContentScale(SDL_GetPrimaryDisplay()));
		var (width, height) = ToCoordinates(window.LogicalSize);
		_window = SDL_CreateWindow(_title, width, height,
			SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY
			| (driver == "cocoa" ? SDL_WindowFlags.SDL_WINDOW_METAL : 0) | (hidden ? SDL_WindowFlags.SDL_WINDOW_HIDDEN : 0));
		if (_window == null)
			throw Failed("SDL could not open a window");

		var props = SDL_GetWindowProperties(_window);
		switch (driver)
		{
			case "windows":
				_handle = new(WindowSystem.Win32, SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER, 0));
				break;
			case "x11":
				_handle = new(WindowSystem.Xlib, (nint)SDL_GetNumberProperty(props, SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_X11_DISPLAY_POINTER, 0));
				break;
			case "wayland":
				_handle = new(WindowSystem.Wayland, SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER, 0),
					SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WAYLAND_DISPLAY_POINTER, 0));
				break;
			case "cocoa":
				_metalView = SDL_Metal_CreateView(_window);
				if (_metalView == 0)
					throw Failed("SDL could not create a Metal view");
				_handle = new(WindowSystem.Metal, SDL_Metal_GetLayer(_metalView), 0);
				break;
		}

		SDL_StartTextInput(_window);
		_focused = (SDL_GetWindowFlags(_window) & SDL_WindowFlags.SDL_WINDOW_INPUT_FOCUS) != 0;
		Measure();
		_world = world;
		_entity = world.Entity().Set(window with { LogicalSize = _size, ScaleFactor = _scale, Focused = _focused, Handle = _handle }).Set<PrimaryWindow>().ID;
	}

	// Undoes what the constructor opened.
	private InvalidOperationException Failed(string what)
	{
		var message = $"{what}: {SDL_GetError()}";
		if (_window != null)
			SDL_DestroyWindow(_window);
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
		return new(message);
	}

	/// <summary>Null once disposed.</summary>
	internal SDL_Window* Native => _window;

	/// <summary>Null unless <see cref="SdlWindowPlugin.Gamepads"/> asked for them and SDL could start them.</summary>
	internal SdlGamepads? Gamepads { get; set; }

	/// <summary>Closes the window and quits SDL video. What draws to the window goes first.</summary>
	public void Dispose()
	{
		if (_window == null)
			return;
		if (_world.Exists(_entity) && _world.Has<Window>(_entity))
			_world.Get<Window>(_entity).Handle = default; // nothing may present to it any more
		if (_metalView != 0)
			SDL_Metal_DestroyView(_metalView);
		Gamepads?.Dispose();
		SDL_DestroyWindow(_window);
		_window = null;
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
	}

	internal void Pump(Query<Data<Window>> windows, ResMut<Time> time, ResMut<MouseInput> mouse, ResMut<KeyboardInput> keyboard,
		ResMut<GamepadInput> gamepads, EventWriter<CharInput> text, ResMut<WindowEvents> events)
	{
		if (_window == null)
			return;

		if (windows.TryGet(_entity, out var requested))
		{
			requested.Deconstruct(out var window);
			Apply(in window.Ref);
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
					_mouse = new(e.motion.x, e.motion.y);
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
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED:
					_focused = true;
					break;
				case SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST:
					_focused = false;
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

		var oldSize = _size;
		Measure();
		if (_size != oldSize)
			events.Value.Resized = _size;
		if (windows.TryGet(_entity, out var current))
		{
			current.Deconstruct(out var window);
			ref var w = ref window.Ref;
			// Also puts back what a whole new Window, inserted over the old one, has lost.
			if (w.LogicalSize != _size || w.ScaleFactor != _scale || w.Focused != _focused || w.Handle != _handle)
			{
				w.LogicalSize = _size;
				w.ScaleFactor = _scale;
				w.Focused = _focused;
				w.Handle = _handle;
				windows.SetChanged<Window>(_entity);
			}
		}

		var now = Stopwatch.GetTimestamp();
		if (_firstPump == 0)
			_firstPump = _lastPump = now;
		time.Value.Frame = (float)Stopwatch.GetElapsedTime(_lastPump, now).TotalSeconds;
		time.Value.Total = (float)Stopwatch.GetElapsedTime(_firstPump, now).TotalMilliseconds;
		_lastPump = now;

		mouse.Value.SetSnapshot(_mouse / _coordinates, _buttonsDown | _buttonsPressed, wheel, _focused);
		mouse.Value.Update(time.Value.Total);
		_buttonsPressed = MouseButtons.None;

		Span<KeyCode> pressed = stackalloc KeyCode[KeyCount];
		var count = 0;
		for (var i = 1; i < KeyCount; i++)
			if (_keysDown[i] || _keysPressed[i])
				pressed[count++] = (KeyCode)i;
		keyboard.Value.SetSnapshot(pressed[..count], _focused);
		keyboard.Value.Update(time.Value.Total);
		Array.Clear(_keysPressed);

		Gamepads?.ReadFirstAxes(gamepads.Value);
		gamepads.Value.Update(time.Value.Total, _focused && !lostFocus);
	}

	private void Apply(in Window window)
	{
		if (window.Title != _title)
		{
			_title = window.Title;
			SDL_SetWindowTitle(_window, _title ?? "");
		}
		if (window.CursorVisible != _cursorVisible)
		{
			_cursorVisible = window.CursorVisible;
			if (_cursorVisible)
				SDL_ShowCursor();
			else
				SDL_HideCursor();
		}
		if (window.LogicalSize != _size)
		{
			var (width, height) = ToCoordinates(window.LogicalSize);
			SDL_SetWindowSize(_window, width, height);
			SDL_SyncWindow(_window); // X11 and Wayland resize later: measuring before that would undo the request
		}
	}

	// From the pixels, so that LogicalSize * ScaleFactor rounds back to them.
	private void Measure()
	{
		int width, height;
		SDL_GetWindowSizeInPixels(_window, &width, &height);
		_scale = OrOne(SDL_GetWindowDisplayScale(_window));
		_coordinates = _scale / OrOne(SDL_GetWindowPixelDensity(_window));
		_size = new Vector2(width, height) / _scale;
	}

	private (int Width, int Height) ToCoordinates(Vector2 logical)
		=> ((int)MathF.Round(logical.X * _coordinates), (int)MathF.Round(logical.Y * _coordinates));

	// SDL answers 0 when it does not know a scale.
	private static float OrOne(float scale) => scale > 0 ? scale : 1;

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
