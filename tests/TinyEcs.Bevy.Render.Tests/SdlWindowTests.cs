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
		using var device = RenderDevice.Create();
		_app.AddPlugin(new SdlWindowPlugin { Hidden = true });
		_app.AddPlugin(new RenderPlugin { Device = device });
		using var render = _app.GetResource<RenderApp>();
		var surface = render.App.GetResource<WindowSurface>();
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
