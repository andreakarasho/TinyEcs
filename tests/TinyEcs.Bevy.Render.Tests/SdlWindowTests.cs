using System.Numerics;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Render.Tests;

public sealed unsafe class SdlWindowTests : IDisposable
{
	// Through SDL: on Unix, SDL does not see Environment.SetEnvironmentVariable.
	public SdlWindowTests() => UseDriver("dummy"u8);

	private static void UseDriver(ReadOnlySpan<byte> name)
		=> Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, name, SDL_HintPriority.SDL_HINT_OVERRIDE));

	[Fact]
	public void SdlBringsNoRenderer()
		=> Assert.DoesNotContain(typeof(SdlWindowPlugin).Assembly.GetReferencedAssemblies(), a => a.Name!.Contains("Render"));

	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<char> _chars = [];
	private readonly List<ulong> _changed = [];

	private void Open(SdlWindowPlugin plugin = default)
	{
		_app.AddPlugin(plugin);
		_app.AddSystem((EventReader<CharInput> chars) => { foreach (var c in chars) _chars.Add(c.Value); })
			.InStage(Stage.First).Build();
		_app.AddSystem((Query<Data<Window>, Changed<Window>> windows) => { foreach (var (entity, _) in windows) _changed.Add(entity.Ref); })
			.InStage(Stage.First).Build();
		_app.Update();
		_changed.Clear();
	}

	public void Dispose()
	{
		if (_app.HasResource<SdlWindow>())
			_app.GetResource<SdlWindow>().Dispose();
	}

	private SDL_Window* Native => _app.GetResource<SdlWindow>().Native;
	private KeyboardInput Keyboard => _app.GetResource<KeyboardInput>();
	private MouseInput Mouse => _app.GetResource<MouseInput>();
	private WindowEvents Events => _app.GetResource<WindowEvents>();

	private (ulong Entity, Window Window) Primary()
	{
		foreach (var (entity, window) in _app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
			return (entity.Ref, window.Ref);
		throw new InvalidOperationException("no primary window");
	}

	// Through Commands, as a game does it.
	private void Change(Window window)
	{
		var (entity, _) = Primary();
		var done = false;
		_app.AddSystem((Commands commands) => commands.Entity(entity).Insert(window))
			.InStage(Stage.Update).RunIf(_ => !done && (done = true)).Build();
		_app.Update();
		_app.Update();
	}

	private static void Push(SDL_Event e) => Assert.True(SDL_PushEvent(&e));

	private static void PushKey(SDL_Scancode scancode, bool down) => Push(new()
	{
		key = new() { type = down ? SDL_EventType.SDL_EVENT_KEY_DOWN : SDL_EventType.SDL_EVENT_KEY_UP, scancode = scancode, down = down },
	});

	private static void PushButton(SDLButton button, bool down) => Push(new()
	{
		button = new() { type = down ? SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN : SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP, button = (byte)button, down = down },
	});

	private static void PushText(ReadOnlySpan<byte> literal)
	{
		fixed (byte* text = literal)
			Push(new() { text = new() { type = SDL_EventType.SDL_EVENT_TEXT_INPUT, text = text } });
	}

	private static void PushWindow(SDL_EventType type) => Push(new() { window = new() { type = type } });

	[Fact]
	public void WindowExistsBeforeTheFirstUpdate()
	{
		_app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new(640, 360), PresentMode = PresentMode.AutoNoVsync });

		var window = Primary().Window;
		Assert.Equal("Game", window.Title);
		Assert.Equal("Game", SDL_GetWindowTitle(Native));
		Assert.Equal(new Vector2(640, 360), window.LogicalSize);
		Assert.Equal(PresentMode.AutoNoVsync, window.PresentMode);
		int width, height;
		SDL_GetWindowSizeInPixels(Native, &width, &height);
		Assert.Equal((width, height), window.PhysicalSize);
		Assert.True(SDL_TextInputActive(Native));
		Assert.True((SDL_GetWindowFlags(Native) & SDL_WindowFlags.SDL_WINDOW_RESIZABLE) != 0);
	}

	[Fact]
	public void UnsetPluginFieldsAreTheWindowDefaults()
	{
		Open();
		var window = Primary().Window;
		var defaults = new Window();
		Assert.Equal((defaults.Title, defaults.LogicalSize, defaults.PresentMode, defaults.CursorVisible),
			(window.Title, window.LogicalSize, window.PresentMode, window.CursorVisible));
	}

	[Fact]
	public void NoWindowThrowsWithTheReasonOfSdl()
	{
		UseDriver("none such"u8);
		var error = Assert.Throws<InvalidOperationException>(() => _app.AddPlugin(new SdlWindowPlugin()));
		Assert.Contains("none such", error.Message);
	}

	[Fact]
	public void ResourcesOfTheAppAreKept()
	{
		var time = new Time();
		var events = new WindowEvents();
		_app.AddResource(time).AddResource(events);
		Open();
		Assert.Same(time, _app.GetResource<Time>());
		Assert.Same(events, Events);
	}

	[Fact]
	public void KeyEventReachesKeyboardInput()
	{
		Open();
		(bool Once, bool Held) first = default;
		_app.AddSystem((Res<KeyboardInput> keyboard) => first = (keyboard.Value.IsPressedOnce(KeyCode.A), keyboard.Value.IsPressed(KeyCode.A)))
			.InStage(Stage.First).Build();

		PushKey(SDL_Scancode.SDL_SCANCODE_A, true);
		_app.Update();
		Assert.Equal((true, false), first);
		_app.Update();
		Assert.Equal((false, true), first);

		PushKey(SDL_Scancode.SDL_SCANCODE_A, false);
		_app.Update();
		Assert.True(Keyboard.IsReleased(KeyCode.A));
	}

	[Fact]
	public void TapWithinOneFrameIsSeen()
	{
		Open();
		PushKey(SDL_Scancode.SDL_SCANCODE_A, true);
		PushKey(SDL_Scancode.SDL_SCANCODE_A, false);
		PushButton(SDLButton.SDL_BUTTON_LEFT, true);
		PushButton(SDLButton.SDL_BUTTON_LEFT, false);
		_app.Update();
		Assert.True(Keyboard.IsPressedOnce(KeyCode.A));
		Assert.True(Mouse.IsPressedOnce(MouseButton.Left));
		_app.Update();
		Assert.True(Keyboard.IsReleased(KeyCode.A));
		Assert.True(Mouse.IsReleased(MouseButton.Left));
	}

	[Fact]
	public void TextEventReachesCharInput()
	{
		Open();
		PushText("é😀"u8);
		PushKey(SDL_Scancode.SDL_SCANCODE_BACKSPACE, true);
		PushKey(SDL_Scancode.SDL_SCANCODE_RETURN, true);
		_app.Update();
		Assert.Equal("é😀\b", string.Concat(_chars));
	}

	[Fact]
	public void MouseEventsReachMouseInput()
	{
		Open();
		Push(new() { motion = new() { type = SDL_EventType.SDL_EVENT_MOUSE_MOTION, x = 30, y = 40 } });
		PushButton(SDLButton.SDL_BUTTON_RIGHT, true);
		Push(new() { wheel = new() { type = SDL_EventType.SDL_EVENT_MOUSE_WHEEL, y = 1 } });
		Push(new() { wheel = new() { type = SDL_EventType.SDL_EVENT_MOUSE_WHEEL, y = 0.5f } });
		_app.Update();
		Assert.Equal(new Vector2(30, 40), Mouse.Position);
		Assert.True(Mouse.IsPressedOnce(MouseButton.Right));
		Assert.Equal(1.5f, Mouse.Wheel);
		_app.Update();
		Assert.Equal(0, Mouse.Wheel);
	}

	private Touches Touches => _app.GetResource<Touches>();

	// In shares of the window.
	private static void PushFinger(SDL_EventType type, ulong id, float x, float y, SDL_WindowID window = 0, SDL_TouchID device = (SDL_TouchID)5) => Push(new()
	{
		tfinger = new() { type = type, touchID = device, fingerID = (SDL_FingerID)id, x = x, y = y, pressure = 0.25f, windowID = window },
	});

	[Fact]
	public void FingersReachTouches()
	{
		Open(new() { Size = new(400, 200), Touch = true });
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 3, 0.5f, 0.25f);
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 4, 0, 1);
		_app.Update();
		Assert.Equal([(3ul, new Vector2(200, 50)), (4, new(0, 200))], Touches.Iter().ToArray().Select(touch => (touch.Id, touch.Position)));
		Assert.Equal((Primary().Entity, 0.25f), (Touches.GetPressed(3)!.Value.Window, Touches.GetPressed(3)!.Value.Force));
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_MOTION, 3, 0.75f, 0.25f);
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_CANCELED, 4, 0, 1);
		_app.Update();
		Assert.Equal(new Vector2(100, 0), Touches.GetPressed(3)!.Value.Delta);
		Assert.True(Touches.JustCanceled(4));
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_UP, 3, 0.75f, 0.25f);
		_app.Update();
		Assert.True(Touches.JustReleased(3));
		Assert.True(Touches.Iter().IsEmpty);
		// None of it is the mouse, which was not touched.
		Assert.Equal((Vector2.Zero, false), (Mouse.Position, Mouse.IsPressed(MouseButton.Left)));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void AFingerIsOneThingAndNotTwo(bool touch)
	{
		Open(new() { Size = new(400, 200), Touch = touch });
		Assert.Equal(!touch, (bool)SDL_GetHintBoolean(SDL_HINT_TOUCH_MOUSE_EVENTS, true));
		// Of a finger SDL makes these three.
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 3, 0.5f, 0.25f);
		Push(new() { motion = new() { type = SDL_EventType.SDL_EVENT_MOUSE_MOTION, x = 200, y = 50, which = SDL_TOUCH_MOUSEID } });
		Push(new() { button = new() { type = SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, button = (byte)SDLButton.SDL_BUTTON_LEFT, down = true, which = SDL_TOUCH_MOUSEID } });
		// And of a mouse, where it is asked to, and of a pen, these.
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 9, 0, 0, device: SDL_MOUSE_TOUCHID);
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 10, 0, 0, device: SDL_PEN_TOUCHID);
		_app.Update();
		Assert.Equal((touch ? 1 : 0, !touch), (Touches.Iter().Length, Mouse.IsPressedOnce(MouseButton.Left)));
		Assert.Equal(touch ? Vector2.Zero : new(200, 50), Mouse.Position);
	}

	[Fact]
	public void FingersAreLostWithTheFocusAndWithTheirWindow()
	{
		Open(new() { Touch = true });
		var other = _app.GetWorld().Entity().Set(new Window { LogicalSize = new(100, 100) }).ID;
		_app.Update();
		var id = SDL_GetWindowID(_app.GetResource<SdlWindow>().NativeOf(other));
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 1, 0, 0);
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_DOWN, 2, 0.5f, 0.5f, id);
		_app.Update();
		Assert.Equal((other, new Vector2(50, 50)), (Touches.GetPressed(2)!.Value.Window, Touches.GetPressed(2)!.Value.Position));
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST);
		_app.Update();
		Assert.True(Touches.JustCanceled(1) && !Touches.JustCanceled(2));
		// What SDL says of it after that counts no more.
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_MOTION, 1, 0.5f, 0);
		PushFinger(SDL_EventType.SDL_EVENT_FINGER_UP, 1, 0.5f, 0);
		_app.GetWorld().Delete(other);
		_app.Update();
		Assert.True(Touches.JustCanceled(2) && !Touches.AnyJustReleased() && Touches.Iter().IsEmpty);
	}

	[Fact]
	public void FocusLostReleasesKeys()
	{
		Open();
		PushKey(SDL_Scancode.SDL_SCANCODE_A, true);
		PushButton(SDLButton.SDL_BUTTON_LEFT, true);
		_app.Update();
		_app.Update();
		Assert.True(Keyboard.IsPressed(KeyCode.A));

		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST);
		_app.Update();
		Assert.False(Keyboard.IsPressed(KeyCode.A));
		Assert.False(Keyboard.IsReleased(KeyCode.A));

		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		_app.Update();
		Assert.True(Keyboard.PressedKeys.IsEmpty);
		PushKey(SDL_Scancode.SDL_SCANCODE_A, true);
		PushButton(SDLButton.SDL_BUTTON_LEFT, true);
		_app.Update();
		Assert.True(Keyboard.IsPressedOnce(KeyCode.A));
		Assert.True(Mouse.IsPressedOnce(MouseButton.Left));
	}

	[Theory]
	[InlineData(SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED)]
	[InlineData(SDL_EventType.SDL_EVENT_QUIT)]
	public void CloseEventSetsCloseRequested(SDL_EventType type)
	{
		Open();
		Assert.False(Events.CloseRequested);
		PushWindow(type);
		_app.Update();
		_app.Update();
		Assert.True(Events.CloseRequested);
	}

	[Fact]
	public void ResizeUpdatesWindowAndWindowEvents()
	{
		Open();
		Assert.Null(Events.Resized);

		SDL_SetWindowSize(Native, 800, 600);
		_app.Update();
		Assert.Equal(new Vector2(800, 600), Events.Resized);
		Assert.Equal(new Vector2(800, 600), Primary().Window.LogicalSize);
		Assert.Equal([Primary().Entity], _changed);

		_app.Update();
		Assert.Equal(new Vector2(800, 600), Events.Resized);
		Assert.Single(_changed);
	}

	[Fact]
	public void TitleChangeReachesSdl()
	{
		Open();
		Change(new Window { Title = "Ünïcode", ScaleFactor = 3 });
		Assert.Equal("Ünïcode", SDL_GetWindowTitle(Native));
		Assert.Equal(1, Primary().Window.ScaleFactor); // the scale is the real window's, not the inserted one
	}

	// The dummy driver has no native handle to lose.
	[WindowsGpuFact]
	public void NewWindowGetsTheNativeHandleBack()
	{
		UseDriver("windows"u8);
		_app.SetErrorHandler((source, error) => Assert.Fail($"{source}: {error.Message}"));
		using var device = WgpuDevice.Create();
		_app.AddPlugin(new SdlWindowPlugin { Hidden = true });
		_app.AddPlugin(new RenderPlugin { Device = device });
		using var render = _app.GetResource<RenderApp>();
		var surface = render.App.GetResource<WindowSurfaces>().Primary;
		_app.Update();
		var handle = Primary().Window.Handle;
		Assert.Equal((WindowSystem.Win32, 1), (handle.System, surface.Presented));

		Change(new Window { Title = "another" });
		Assert.Equal(handle, Primary().Window.Handle);
		Assert.Equal("another", SDL_GetWindowTitle(Native));
		// The frame in which it had none is not shown, and the next one is.
		Assert.Equal(2, surface.Presented);
	}

	[Fact]
	public void SizeAndCursorChangesReachSdl()
	{
		Open();
		Change(Primary().Window with { LogicalSize = new(500, 400), CursorVisible = false });
		int width, height;
		SDL_GetWindowSize(Native, &width, &height);
		Assert.Equal((500, 400), (width, height));
		Assert.False(SDL_CursorVisible());
		Assert.Equal(new Vector2(500, 400), Events.Resized);

		// The size SDL reports next is kept, not put back.
		SDL_SetWindowSize(Native, 700, 300);
		for (var i = 0; i < 3; i++)
			_app.Update();
		SDL_GetWindowSize(Native, &width, &height);
		Assert.Equal((700, 300), (width, height));
		Assert.Equal(new Vector2(700, 300), Primary().Window.LogicalSize);
	}

	[Fact]
	public void SizeTheWindowRefusesIsPutBack()
	{
		Open();
		Change(default);
		Assert.Equal(new Vector2(1280, 720), Primary().Window.LogicalSize);
		Assert.Equal(1, Primary().Window.ScaleFactor);
	}

	private ref Window Window => ref _app.GetWorld().Get<Window>(Primary().Entity);

	private SDL_WindowFlags Flags => SDL_GetWindowFlags(Native);

	[Fact]
	public void PluginOpensTheWindowAsAsked()
	{
		var icon = new WindowIcon(2, 1, new byte[8]);
		Open(new() { Title = "Game", Window = new Window { Title = "not this", LogicalSize = new(300, 200), Mode = WindowMode.BorderlessFullscreen, Position = WindowPosition.At(30, 40), CursorIcon = SystemCursorIcon.Text, Icon = icon } });
		var window = Primary().Window;
		Assert.Equal(("Game", WindowMode.BorderlessFullscreen, SystemCursorIcon.Text, icon), (window.Title, window.Mode, window.CursorIcon, window.Icon));
		Assert.True((Flags & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0);
		Window.Mode = WindowMode.Windowed;
		_app.Update();
		Assert.Equal((new Vector2(300, 200), WindowPosition.At(30, 40)), (Window.LogicalSize, Window.Position));
	}

	[Fact]
	public void FullScreenAndBackToTheSizeFromBefore()
	{
		Open(new() { Size = new(640, 360) });
		Assert.Equal(WindowMode.Windowed, Window.Mode);
		Window.Mode = WindowMode.BorderlessFullscreen;
		_app.Update();
		Assert.Equal(WindowMode.BorderlessFullscreen, Window.Mode);
		Assert.True((Flags & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0);
		SDL_Rect display;
		SDL_GetDisplayBounds(SDL_GetDisplayForWindow(Native), &display);
		Assert.Equal(new Vector2(display.w, display.h), Window.LogicalSize);
		Assert.Equal(Window.LogicalSize, Events.Resized);
		_app.Update();

		Window.Mode = WindowMode.Windowed;
		_app.Update();
		Assert.Equal((WindowMode.Windowed, new Vector2(640, 360)), (Window.Mode, Window.LogicalSize));
		Assert.False((Flags & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0);
	}

	[Fact]
	public void WindowedWithANewSize()
	{
		Open(new() { Size = new(640, 360) });
		Window.Mode = WindowMode.BorderlessFullscreen;
		_app.Update();
		(Window.Mode, Window.LogicalSize) = (WindowMode.Windowed, new(500, 400));
		_app.Update();
		Assert.Equal((WindowMode.Windowed, new Vector2(500, 400)), (Window.Mode, Window.LogicalSize));
	}

	// A hidden window is maximized when it is shown, and the dummy driver cannot: what SDL would do here is seen by hand.
	[Fact]
	public void MaximizedThatIsRefusedIsPutBack()
	{
		Open();
		Window.Resizable = false;
		Window.Maximized = true;
		_app.Update();
		Assert.False(Window.Maximized);
		Assert.Equal(new Vector2(1280, 720), Window.LogicalSize);
	}

	[Fact]
	public void PositionGoesBothWays()
	{
		Open();
		Window.Position = WindowPosition.At(50, 60);
		_app.Update();
		int x, y;
		SDL_GetWindowPosition(Native, &x, &y);
		Assert.Equal((50, 60), (x, y));
		Assert.Equal(WindowPosition.At(50, 60), Window.Position);

		SDL_SetWindowPosition(Native, 70, 80);
		_app.Update();
		Assert.Equal((70, 80), Window.Position.Corner);

		// No request: it stays, and is told again.
		Window.Position = WindowPosition.Automatic;
		_app.Update();
		Assert.Equal((70, 80), Window.Position.Corner);

		Window.Position = WindowPosition.Centered;
		_app.Update();
		SDL_Rect display;
		SDL_GetDisplayBounds(SDL_GetDisplayForWindow(Native), &display);
		Assert.Equal((display.x + (display.w - 1280) / 2, display.y + (display.h - 720) / 2), Window.Position.Corner);
		_changed.Clear();
		_app.Update();
		Assert.Empty(_changed);
	}

	[Fact]
	public void LimitsOfTheSize()
	{
		Open(new() { Size = new(400, 300) });
		Window.ResizeConstraints = new() { MinWidth = 500, MinHeight = 100, MaxWidth = 600, MaxHeight = float.PositiveInfinity };
		_app.Update();
		int width, height;
		SDL_GetWindowMinimumSize(Native, &width, &height);
		Assert.Equal((500, 100), (width, height));
		SDL_GetWindowMaximumSize(Native, &width, &height);
		Assert.Equal((600, 0), (width, height));
		Assert.Equal(new Vector2(500, 300), Window.LogicalSize);

		Window.LogicalSize = new(1000, 1000);
		_app.Update();
		Assert.Equal(new Vector2(600, 1000), Window.LogicalSize);

		// Both above what they were.
		Window.ResizeConstraints = new() { MinWidth = 700, MaxWidth = 800 };
		_app.Update();
		SDL_GetWindowMinimumSize(Native, &width, &height);
		Assert.Equal((700, 0), (width, height));
		Assert.Equal(700, Window.LogicalSize.X);

		Window.ResizeConstraints = new() { MinWidth = float.NaN, MaxWidth = -5 };
		_app.Update();
		SDL_GetWindowMinimumSize(Native, &width, &height);
		Assert.Equal((0, 0), (width, height));
		SDL_GetWindowMaximumSize(Native, &width, &height);
		Assert.Equal((0, 0), (width, height));
	}

	[Theory]
	[InlineData(0, 1, 0)]
	[InlineData(2, 2, 15)]
	[InlineData(-1, -1, 4)]
	public void IconOfTheWrongSizeThrows(int width, int height, int bytes)
		=> Assert.Throws<ArgumentException>(() => new WindowIcon(width, height, new byte[bytes]));

	// The dummy driver has no cursors.
	[WindowsGpuFact]
	public void CursorIconReachesSdl()
	{
		UseDriver("windows"u8);
		Open(new() { Hidden = true });
		var arrow = (nint)SDL_GetCursor();
		Window.CursorIcon = SystemCursorIcon.Text;
		_app.Update();
		var text = (nint)SDL_GetCursor();
		Assert.NotEqual(arrow, text);
		Window.CursorIcon = SystemCursorIcon.Crosshair;
		_app.Update();
		Window.CursorIcon = SystemCursorIcon.Text;
		_app.Update();
		Assert.Equal(text, (nint)SDL_GetCursor()); // made once
	}

	[Fact]
	public void EveryCursorIconHasOneOfSdl()
	{
		var plain = Enum.GetValues<SystemCursorIcon>().Where(icon => SdlWindow.Nearest(icon) == SDL_SystemCursor.SDL_SYSTEM_CURSOR_DEFAULT);
		Assert.Equal([SystemCursorIcon.Default, SystemCursorIcon.ContextMenu, SystemCursorIcon.Help, SystemCursorIcon.Alias, SystemCursorIcon.Copy, SystemCursorIcon.ZoomIn, SystemCursorIcon.ZoomOut], plain);
	}

	private static void PushMotion(float x, float y, float byX = 0, float byY = 0)
		=> Push(new() { motion = new() { type = SDL_EventType.SDL_EVENT_MOUSE_MOTION, x = x, y = y, xrel = byX, yrel = byY } });

	[Fact]
	public void LockedMouseStandsStillAndStillMoves()
	{
		Open();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		PushMotion(30, 40);
		_app.Update();
		Window.CursorGrabMode = CursorGrabMode.Locked;
		_app.Update();
		PushMotion(35, 41, 5, 1);
		PushMotion(38, 41, 3, 0);
		_app.Update();
		Assert.True(SDL_GetWindowRelativeMouseMode(Native));
		Assert.Equal(CursorGrabMode.Locked, Window.CursorGrabMode);
		Assert.Equal((new Vector2(30, 40), new Vector2(8, 1)), (Mouse.Position, Mouse.PositionOffset));
		_app.Update();
		Assert.Equal((new Vector2(30, 40), Vector2.Zero), (Mouse.Position, Mouse.PositionOffset));

		Window.CursorGrabMode = CursorGrabMode.None;
		_app.Update();
		Assert.False(SDL_GetWindowRelativeMouseMode(Native));
		Assert.Equal((new Vector2(30, 40), Vector2.Zero), (Mouse.Position, Mouse.PositionOffset));
		PushMotion(31, 40, 1, 0);
		_app.Update();
		Assert.Equal((new Vector2(31, 40), new Vector2(1, 0)), (Mouse.Position, Mouse.PositionOffset));
	}

	[Fact]
	public void MouseThatWasNowhereIsLockedInTheMiddle()
	{
		Open(new() { Size = new(400, 300) });
		Assert.False(Mouse.IsInside);
		Window.CursorGrabMode = CursorGrabMode.Locked;
		_app.Update();
		Assert.Equal((new Vector2(200, 150), true), (Mouse.Position, Mouse.IsInside));
	}

	// To the middle, but nobody moved it.
	[Fact]
	public void MouseThatLeftIsLockedInTheMiddleWithoutALeap()
	{
		Open(new() { Size = new(400, 300) });
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		PushMotion(2, 3);
		_app.Update();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE);
		_app.Update();
		Window.CursorGrabMode = CursorGrabMode.Locked;
		_app.Update();
		Assert.Equal((new Vector2(200, 150), Vector2.Zero), (Mouse.Position, Mouse.PositionOffset));
		PushMotion(0, 0, 4, 5);
		_app.Update();
		Assert.Equal((new Vector2(200, 150), new Vector2(4, 5)), (Mouse.Position, Mouse.PositionOffset));
	}

	[Fact]
	public void ConfinedMouse()
	{
		Open();
		Window.CursorGrabMode = CursorGrabMode.Confined;
		_app.Update();
		Assert.True(SDL_GetWindowMouseGrab(Native));
		Assert.False(SDL_GetWindowRelativeMouseMode(Native));
		Window.CursorGrabMode = CursorGrabMode.Locked;
		_app.Update();
		Assert.False(SDL_GetWindowMouseGrab(Native));
		Assert.True(SDL_GetWindowRelativeMouseMode(Native));
		Window.CursorGrabMode = CursorGrabMode.None;
		_app.Update();
		Assert.False(SDL_GetWindowMouseGrab(Native) || SDL_GetWindowRelativeMouseMode(Native));
	}

	[Fact]
	public void MouseLeavesAndComesBack()
	{
		Open();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		PushMotion(0, 40);
		_app.Update();
		Assert.True(Mouse.IsInside);
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE);
		_app.Update();
		Assert.Equal((false, new Vector2(0, 40)), (Mouse.IsInside, Mouse.Position));
		PushMotion(5, 40);
		_app.Update();
		Assert.True(Mouse.IsInside);
	}

	// The dummy driver knows no borders. Never shown: SDL keeps what a hidden window is to be for later.
	[WindowsGpuFact]
	public void BordersOfAHiddenWindow()
	{
		UseDriver("windows"u8);
		Open(new() { Hidden = true, Size = new(400, 300) });
		var size = Window.LogicalSize;
		Window.Position = WindowPosition.At(100, 100);
		_app.Update();
		Assert.Equal((100, 100), Window.Position.Corner);
		int x, y;
		SDL_GetWindowPosition(Native, &x, &y);
		Assert.True(x >= 100 && y > 110, $"{x}, {y}"); // the title bar is above

		(Window.Decorations, Window.Resizable) = (false, false);
		_app.Update();
		Assert.True((Flags & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) != 0);
		Assert.False((Flags & SDL_WindowFlags.SDL_WINDOW_RESIZABLE) != 0);
		SDL_GetWindowPosition(Native, &x, &y);
		Assert.Equal((x, y), Window.Position.Corner);
		Assert.Equal(size, Window.LogicalSize);
		(Window.Decorations, Window.Resizable) = (true, true);
		_app.Update();
		Assert.False((Flags & SDL_WindowFlags.SDL_WINDOW_BORDERLESS) != 0);
		Assert.True((Flags & SDL_WindowFlags.SDL_WINDOW_RESIZABLE) != 0);

		Window.Icon = new(16, 16, new byte[1024]);
		_app.Update();
		Assert.True((Flags & SDL_WindowFlags.SDL_WINDOW_HIDDEN) != 0);
	}

	[Fact]
	public void TimeIsTheWallTimeBetweenPumps()
	{
		Open();
		var time = _app.GetResource<Time>();
		Assert.Equal((0f, 0f), (time.Frame, time.Total));
		Thread.Sleep(20);
		_app.Update();
		Assert.InRange(time.Frame, 0.015f, 5f);
		Assert.Equal(time.Frame * 1000, time.Total, 0.1f);
	}

	[Fact]
	public void ClipboardKeepsText()
	{
		Open();
		Assert.True(SdlClipboard.Set("è\n😀"));
		Assert.Equal("è\n😀", SdlClipboard.Get());
	}

	[Fact]
	public void DisposeTwiceThenUpdate()
	{
		Open();
		var window = _app.GetResource<SdlWindow>();
		// The dummy driver has no native window.
		_app.GetWorld().Get<Window>(Primary().Entity).Handle = new(WindowSystem.Win32, 1, 2);
		window.Dispose();
		window.Dispose();
		Assert.Equal(default, Primary().Window.Handle);
		Assert.False(SDL_WasInit(SDL_InitFlags.SDL_INIT_VIDEO) != 0);
		_app.Update();
		Assert.Equal("", SdlClipboard.Get());
	}

	// Measured around the pump: an empty App allocates 64 bytes a frame of its own.
	[Fact]
	public void PumpAllocatesNothing()
	{
		long before = 0, allocated = 0;
		_app.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); })
			.InStage(InputPlugin.FeedStage).Before(InputPlugin.FeedSet).Build();
		_app.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; })
			.InStage(InputPlugin.FeedStage).After(InputPlugin.FeedSet).Build();
		Open();
		for (var i = 0; i < 100; i++)
			_app.Update();
		Assert.NotEqual(0, before);
		// The least of a few runs: the runtime itself can add some KB to the counter, once.
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			allocated = 0;
			for (var i = 0; i < 100; i++)
				_app.Update();
			least = Math.Min(least, allocated);
		}
		Assert.Equal(0, least);
	}
}
