using System.Numerics;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a program with more than one window draws, without a GPU and without a window.</summary>
public sealed class SeveralWindowsTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly ulong _primary, _other;

	public SeveralWindowsTests()
	{
		_h = new(camera: false, device: _device);
		_primary = Window(1, 200, 100);
		World.Entity(_primary).Set<PrimaryWindow>();
		_other = Window(2, 80, 60);
	}

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Mistakes);
	}

	private World World => _h.App.GetWorld();
	private Outputs Outputs => _h.Render.App.GetResource<Outputs>();

	private static WindowHandle Handle(int number) => new(WindowSystem.Win32, number, 1);

	private ulong Window(int number, int width, int height)
		=> World.Entity().Set(new Window { LogicalSize = new(width, height), Handle = Handle(number) }).ID;

	private ulong Camera(ulong window) => _h.Spawn(new Camera2d(), new Camera { Target = new() { Window = window } });

	// What reached the windows in one more frame.
	private WindowHandle[] Shown()
	{
		_device.Presented.Clear();
		_h.Frame();
		return [.. _device.Presented];
	}

	[Fact]
	public void EachWindowIsShownInAFrameOfItsOwn()
	{
		Camera(0);
		var camera = Camera(_other);
		_device.Calls.Clear();
		Assert.Equal([Handle(1), Handle(2)], Shown());
		Assert.Equal(["StartFrame", "Submit", "Present", "StartFrame", "Submit", "Present"], _device.Calls.Where(call => call is "StartFrame" or "Submit" or "Present" or "Drop"));
		Assert.True(Outputs.TryGetSize(new() { Window = _other }, out var width, out var height));
		Assert.Equal((80, 60), (width, height));
		Assert.Equal(new Vector2(80, 60), _h.Get<Camera>(camera).LogicalViewportSize);
		Assert.Equal([Handle(1), Handle(2)], _device.Windows);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void OneWindowHasOneFrame()
	{
		World.Delete(_other);
		Camera(0);
		_h.Frame();
		_device.Calls.Clear();
		Assert.Equal([Handle(1)], Shown());
		Assert.Equal(["StartFrame", "Check", "Configure", "Acquire", "Submit", "Present"],
			_device.Calls.Where(call => call is "StartFrame" or "Check" or "Configure" or "Acquire" or "Submit" or "Present" or "Drop" or "FreeWindow"));
	}

	[Fact]
	public void AWindowThatIsGoneIsLetGoInItsFrame()
	{
		Camera(0);
		Camera(_other);
		_h.Frame();
		World.Delete(_other);
		Assert.Equal([Handle(1)], Shown());
		Assert.Equal([Handle(1)], _device.Windows);
		Assert.Equal([Handle(1)], Shown());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void ThePrimaryWindowThatIsGoneIsLetGoInItsFrame()
	{
		Camera(0);
		Camera(_other);
		_h.Frame();
		World.Delete(_primary);
		Assert.Equal([Handle(2)], Shown());
		Assert.Equal([Handle(2)], _device.Windows);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void AnotherWindowBecomesThePrimaryOne()
	{
		var camera = Camera(0);
		_h.Frame();
		World.Entity(_primary).Unset<PrimaryWindow>();
		World.Entity(_other).Set<PrimaryWindow>();
		Assert.Equal([Handle(2), Handle(1)], Shown());
		Assert.Equal([Handle(2), Handle(1)], Shown());
		Assert.Equal(new Vector2(80, 60), _h.Get<Camera>(camera).LogicalViewportSize);
		Assert.Empty(_h.Errors);
	}

	// Two names for the same: the second camera must not clear what the first drew.
	[Fact]
	public void ThePrimaryWindowHasTwoNames()
	{
		World.Delete(_other);
		Camera(0);
		Camera(_primary);
		_h.Frame();
		_h.Frame(); // in the first, the image of the harness is cleared too
		Assert.True(Outputs.TryGet(default, out var first));
		Assert.True(Outputs.TryGet(new() { Window = _primary }, out var second));
		Assert.Equal(first.Texture, second.Texture);
		Assert.Single(_device.Passes, "clear pass");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ACameraOfAWindowThatIsNotThereDrawsNothing(bool wasThere)
	{
		var window = wasThere ? _other : 12345u;
		var camera = Camera(window);
		_h.Frame();
		if (wasThere)
			World.Delete(_other);
		_h.Frame();
		Assert.False(Outputs.TryGet(new() { Window = window }, out _));
		Assert.Equal(0, _h.Get<Camera>(camera).LogicalViewportSize.X);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void AWindowWithoutASizeOrAHandleIsSkipped()
	{
		Camera(_other);
		_h.Frame();
		_h.Get<Window>(_other).LogicalSize = default;
		Assert.Equal([Handle(1)], Shown());
		_h.Get<Window>(_other) = new() { LogicalSize = new(80, 60) };
		Assert.Equal([Handle(1)], Shown());
		Assert.Equal(2, _device.Windows.Count); // its host may put it back
		Assert.Equal([Handle(1)], Shown());
		Assert.Equal([Handle(1)], _device.Windows);
		_h.Get<Window>(_other).Handle = Handle(2);
		Assert.Equal([Handle(1), Handle(2)], Shown());
	}

	[Fact]
	public void ADeviceForOneWindowShowsThePrimaryOneAndSaysSoOnce()
	{
		_device.HasWindows = false;
		Camera(0);
		Camera(_other);
		for (var i = 0; i < 3; i++)
			Assert.Equal([Handle(1)], Shown());
		Assert.Contains("CanDrawToWindows", Assert.Single(_h.Errors).Error.Message);
	}

	[Fact]
	public void ALostDeviceIsNotAskedForTheOtherWindows()
	{
		Camera(_other);
		_h.Frame();
		_device.Errors.Lost = "gone";
		Assert.Empty(Shown());
		Assert.Equal("gone", Assert.Single(_h.Errors).Error.Message);
	}
}

/// <summary>What is under a mouse that is in one window of two.</summary>
public sealed class PointerInWindowsTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly ulong _primary, _other;
	private float _now;

	public PointerInWindowsTests()
	{
		_primary = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 1, 1) }).Set<PrimaryWindow>().ID;
		_other = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 2, 1) }).ID;
	}

	private World World => _app.GetWorld();
	private MouseInput Mouse => _app.GetResource<MouseInput>();

	private void Move(float x, float y, ulong window, MouseButtons buttons = default, float wheel = 0)
	{
		Mouse.SetSnapshot(new(x, y), buttons, wheel, window: window);
		Mouse.Update(_now += 16);
		_app.Update();
	}

	private ulong[] Hovered => [.. _app.GetResource<HoverMap>().Hovered.ToArray().Select(hit => hit.Entity)];

	[Fact]
	public void SpritesAreUnderTheMouseOfTheirWindow()
	{
		_app.AddPlugin(new CameraPlugin());
		_app.AddResource(new Assets<Image>());
		SpritePlugin.AddBounds(_app);
		Mesh2dPlugin.AddBounds(_app);
		_app.AddPlugin(new SpritePickingPlugin());
		// The same place in both windows; each has a camera and a layer of its own.
		ulong Of(ulong window, int layer)
		{
			World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Window = window } }).Set(RenderLayers.Layer(layer));
			return World.Entity().Set(new Transform()).Set(Sprite.FromColor(Color.White, new(50, 50))).Set(RenderLayers.Layer(layer)).ID;
		}
		var (first, second) = (Of(0, 0), Of(_other, 1));
		foreach (var (window, expected) in new[] { (0ul, first), (_primary, first), (_other, second), (_primary, first) })
		{
			Move(100, 50, window);
			Assert.Equal([expected], Hovered);
		}
		// A window that no camera draws to.
		World.Delete(_other);
		Move(100, 50, _other);
		Assert.Empty(Hovered);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TheUiIsUnderTheMouseOfItsWindow(bool isInTheOther)
	{
		_app.AddPlugin(new CameraPlugin());
		_app.AddPlugin(new UiRenderPlugin { Target = new() { Window = isInTheOther ? _other : 0 } });
		var (here, away) = isInTheOther ? (_other, _primary) : (_primary, _other);
		var button = World.Entity().Set(UiNode.Default with { Width = Val.Px(100), Height = Val.Px(100) }).Set(new BackgroundColor(TinyEcs.Bevy.UI.Paint.Color.Red)).Set(new Interaction()).ID;
		ref Interaction State() => ref World.Get<Interaction>(button);
		Move(50, 50, here);
		Move(50, 50, here);
		Assert.Equal(Interaction.Hovered, State());

		Move(60, 60, away, wheel: 1);
		Assert.Equal(Interaction.None, State());
		Assert.Equal(default, _app.GetResource<UiLayoutContext>().ScrollDelta);
		Move(60, 60, away, MouseButtons.Left);
		Assert.Equal(Interaction.None, State());
		Assert.False(_app.GetResource<UiPointer>().Down);
		// A press from elsewhere is not one here.
		Move(60, 60, here, MouseButtons.Left);
		Assert.NotEqual(Interaction.Pressed, State());
		Move(60, 60, here);
		Move(60, 60, here, MouseButtons.Left);
		Assert.Equal(Interaction.Pressed, State());
	}
}

/// <summary>Which window the keys are for, when a field of the UI has the <see cref="InputFocus"/>.</summary>
public sealed class KeyboardInWindowsTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly ulong _primary, _other;
	private ulong _field, _button;
	private readonly List<KeyCode> _onButton = [];
	private float _now;

	public KeyboardInWindowsTests()
	{
		_primary = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 1, 1) }).Set<PrimaryWindow>().ID;
		_other = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 2, 1), Focused = false }).ID;
	}

	private World World => _app.GetWorld();
	private ulong Focus => _app.GetResource<InputFocus>().Entity;
	private string Text => World.Get<Text>(_field).Value;

	private void Ui(RenderTarget target = default)
	{
		_app.AddPlugin(new CameraPlugin());
		_app.AddPlugin(new UiRenderPlugin { Target = target });
		_app.AddPlugin(new UiTextEditPlugin());
		_field = World.Entity().Set(UiNode.Default with { Width = Val.Px(100), Height = Val.Px(20) }).Set(new BackgroundColor(TinyEcs.Bevy.UI.Paint.Color.Red))
			.Set(new Text("")).Set(new TextFont { Size = 14 }).Set(new TextInput()).Set(new EditableText()).Set(new Interaction()).Set(new TabIndex(0)).ID;
		_button = World.Entity().Set(UiNode.Default with { Width = Val.Px(100), Height = Val.Px(20) }).Set(new TabIndex(1)).Set(new UiKeyCapture(UiKeys.Activate)).ID;
		_app.AddObserver<On<FocusedKey>>(key => { if (key.EntityId == _button) _onButton.Add(key.Event.Key); });
		_app.GetResource<InputFocus>().Entity = _field;
		Frame();
		Frame();
	}

	// The keyboard goes to a window, or with 0 to another program.
	private void Give(ulong window)
	{
		if (World.Exists(_primary))
			World.Get<Window>(_primary).Focused = window == _primary;
		World.Get<Window>(_other).Focused = window == _other;
		Frame(isActive: window != 0);
	}

	private void Frame(bool isActive = true, char text = '\0', params KeyCode[] keys)
	{
		var (mouse, keyboard) = (_app.GetResource<MouseInput>(), _app.GetResource<KeyboardInput>());
		mouse.SetSnapshot(mouse.Position, default, active: isActive, window: mouse.Window);
		mouse.Update(_now += 16);
		keyboard.SetSnapshot(keys, isActive);
		keyboard.Update(_now);
		if (text != '\0')
			_app.SendEvent(new CharInput { Value = text });
		_app.Update();
	}

	private void Press(float x, float y, ulong window)
	{
		var mouse = _app.GetResource<MouseInput>();
		foreach (var buttons in new[] { default, MouseButtons.Left, default })
		{
			mouse.SetSnapshot(new(x, y), buttons, window: window);
			mouse.Update(_now += 16);
			_app.Update();
		}
	}

	private void Type(char text)
	{
		Frame(text: text);
		Frame();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFieldGetsWhatIsTypedInItsWindow(bool isInTheOther)
	{
		Ui(new() { Window = isInTheOther ? _other : 0 });
		var (here, away) = isInTheOther ? (_other, _primary) : (_primary, _other);
		Give(here);
		Type('a');
		Assert.Equal("a", Text);

		Give(away);
		Type('b');
		Frame(true, '\0', KeyCode.LeftControl, KeyCode.A);
		Frame(true, '\b');
		Frame(true, '\0', KeyCode.Tab);
		Frame();
		Assert.Equal(("a", _field), (Text, Focus));
		var caret = _app.GetResource<ActiveTextEdit>().State;
		Assert.Equal(caret.SelectStart, caret.SelectEnd); // Ctrl+A was not for it

		// Nothing of it is kept for later.
		Give(here);
		Assert.Equal("a", Text);
		Type('c');
		Assert.Equal("ac", Text);
	}

	[Fact]
	public void KeysOfAnotherWindowAreLeftToTheGame()
	{
		Ui();
		_app.GetResource<InputFocus>().Entity = _button;
		Frame(true, '\0', KeyCode.Enter);
		Assert.Equal([KeyCode.Enter], _onButton);
		Assert.True(_app.GetResource<KeyboardInput>().IsConsumed(KeyCode.Enter));
		Give(_other);
		Frame(true, '\0', KeyCode.Space);
		Assert.Equal([KeyCode.Enter], _onButton);
		Assert.True(_app.GetResource<KeyboardInput>().IsPressedOnce(KeyCode.Space));
	}

	[Fact]
	public void APressInAnotherWindowBlursAField()
	{
		Ui();
		Press(150, 10, _primary); // the roots lie beside each other
		Assert.Equal(_field, Focus);
		Give(_other);
		Press(150, 10, _other);
		Assert.Equal(0ul, Focus);
	}

	// A field that is focused by code just after a press takes the caret from there.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void APressInAnotherWindowIsNotKeptForTheCaret(bool isInTheOther)
	{
		Ui();
		World.Unset<Interaction>(_field); // so that the press itself does not focus it
		_app.GetResource<InputFocus>().Entity = 0;
		Frame();
		var at = World.Get<ComputedNode>(_field).Position;
		Press(at.X + 1, at.Y + 5, isInTheOther ? _other : _primary);
		Assert.Equal(!isInTheOther, !_app.GetResource<ActiveTextEdit>().LastPressConsumed);
	}

	[Fact]
	public void AFieldKeepsItsFocusWhileAnotherProgramHasTheKeyboard()
	{
		Ui();
		Give(0);
		Frame(isActive: false);
		Assert.Equal(_field, Focus);
		Give(_primary);
		Type('a');
		Assert.Equal((_field, "a"), (Focus, Text));
	}

	// Nobody knows which window shows the image.
	[Fact]
	public void AUiInAnImageIsTypedInWhateverWindowHasTheFocus()
	{
		_app.AddResource(new Assets<Image>());
		Ui(new() { Image = _app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(200, 100)) });
		Type('a');
		Assert.Equal("a", Text);
		Give(_other);
		Press(150, 10, _other);
		Type('b');
		Assert.Equal(("ab", _field), (Text, Focus));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AHostWithoutAWindowTypes(bool toAnImage)
	{
		World.Delete(_primary);
		World.Delete(_other);
		_app.AddResource(new Assets<Image>());
		Ui(toAnImage ? new() { Image = _app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(200, 100)) } : default);
		Type('a');
		Assert.Equal("a", Text);
	}

	[Fact]
	public void AUiWhoseWindowIsGoneIsNotTypedIn()
	{
		Ui();
		World.Delete(_primary);
		Give(_other);
		Type('a');
		Assert.Equal("", Text);
	}
}

/// <summary>Windows of SDL that open and close with their entities, on its driver without a screen.</summary>
public sealed unsafe class SdlWindowsTests : IDisposable
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<ulong> _closeRequests = [];
	private readonly List<string> _errors = [];

	private void Open(ReadOnlySpan<byte> driver)
	{
		Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, driver, SDL_HintPriority.SDL_HINT_OVERRIDE));
		_app.SetErrorHandler((source, error) => _errors.Add(error.Message));
		_app.AddPlugin(new SdlWindowPlugin { Title = "first", Hidden = driver[0] == 'w' });
		_app.AddSystem((EventReader<WindowCloseRequested> events) => { foreach (var e in events) _closeRequests.Add(e.Window); }).InStage(Stage.First).Build();
		_app.Update();
	}

	public void Dispose()
	{
		if (_app.HasResource<SdlWindow>())
			_app.GetResource<SdlWindow>().Dispose();
	}

	private World World => _app.GetWorld();
	private SdlWindow Sdl => _app.GetResource<SdlWindow>();
	private MouseInput Mouse => _app.GetResource<MouseInput>();

	private ulong Primary
	{
		get
		{
			foreach (var (entity, _) in World.Query<Data<Window>, With<PrimaryWindow>>())
				return entity.Ref;
			return 0;
		}
	}

	private ulong Second()
	{
		var entity = World.Entity().Set(new Window { Title = "second", LogicalSize = new(300, 200) }).ID;
		_app.Update();
		return entity;
	}

	private SDL_WindowID IdOf(ulong entity) => SDL_GetWindowID(Sdl.NativeOf(entity));

	private static void Push(SDL_Event e) => Assert.True(SDL_PushEvent(&e));

	private void PushWindow(SDL_EventType type, ulong entity) => Push(new() { window = new() { type = type, windowID = IdOf(entity) } });

	private void PushMotion(ulong entity, float x, float y) => Push(new() { motion = new() { type = SDL_EventType.SDL_EVENT_MOUSE_MOTION, windowID = IdOf(entity), x = x, y = y } });

	private static int Count()
	{
		int count;
		SDL_free(SDL_GetWindows(&count));
		return count;
	}

	[Fact]
	public void AnEntityWithAWindowOpensOneAndDespawningItClosesIt()
	{
		Open("dummy"u8);
		var before = Count();
		var second = Second();
		Assert.Equal(before + 1, Count());
		Assert.Equal("second", SDL_GetWindowTitle(Sdl.NativeOf(second)));
		Assert.Equal("first", SDL_GetWindowTitle(Sdl.Native));
		int width, height;
		SDL_GetWindowSize(Sdl.NativeOf(second), &width, &height);
		Assert.Equal((300, 200), (width, height));

		World.Get<Window>(second).Title = "changed";
		_app.Update();
		Assert.Equal("changed", SDL_GetWindowTitle(Sdl.NativeOf(second)));

		World.Delete(second);
		_app.Update();
		Assert.True(Sdl.NativeOf(second) == null);
		Assert.Equal(before + 1, Count()); // what draws to it lets go of it in this frame
		_app.Update();
		Assert.Equal(before, Count());
		Assert.Empty(_errors);
	}

	[Fact]
	public void AWindowComponentThatIsRemovedClosesItsWindowAndANewOneOpensAnother()
	{
		Open("dummy"u8);
		var before = Count();
		var second = Second();
		World.Entity(second).Unset<Window>();
		_app.Update();
		World.Entity(second).Set(new Window { Title = "again" });
		_app.Update();
		Assert.Equal(before + 1, Count());
		Assert.Equal("again", SDL_GetWindowTitle(Sdl.NativeOf(second)));
	}

	[Fact]
	public void ThePrimaryWindowClosesTooAndTheOtherGoesOn()
	{
		Open("dummy"u8);
		var second = Second();
		World.Delete(Primary);
		_app.Update();
		_app.Update();
		Assert.Equal(1, Count());
		Assert.True(Sdl.Native == null);
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED, second);
		PushMotion(second, 5, 6);
		_app.Update();
		Assert.Equal((new Vector2(5, 6), second), (Mouse.Position, Mouse.Window));

		World.Entity(second).Set<PrimaryWindow>();
		_app.Update();
		Assert.True(Sdl.Native == Sdl.NativeOf(second));
	}

	[Fact]
	public void CloseRequestsNameTheirWindow()
	{
		Open("dummy"u8);
		var second = Second();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED, second);
		_app.Update();
		_app.Update();
		Assert.Equal([second], _closeRequests);
		Assert.False(_app.GetResource<WindowEvents>().CloseRequested);
		Assert.True(Sdl.NativeOf(second) != null); // the game decides

		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED, Primary);
		_app.Update();
		_app.Update();
		Assert.Equal([second, Primary], _closeRequests);
		Assert.True(_app.GetResource<WindowEvents>().CloseRequested);
	}

	[Fact]
	public void TheMouseIsInTheWindowItMovesIn()
	{
		Open("dummy"u8);
		var second = Second();
		PushMotion(Primary, 100, 100);
		_app.Update();
		Assert.Equal(Primary, Mouse.Window);

		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE, Primary);
		PushMotion(second, 10, 20);
		_app.Update();
		Assert.Equal((new Vector2(10, 20), second, true), (Mouse.Position, Mouse.Window, Mouse.IsInside));
		Assert.Equal(Vector2.Zero, Mouse.PositionOffset); // there is no way between two windows

		PushMotion(second, 13, 20);
		_app.Update();
		Assert.Equal(new Vector2(3, 0), Mouse.PositionOffset);

		World.Delete(second);
		_app.Update();
		Assert.False(Mouse.IsInside);
	}

	[Fact]
	public void OnlyThePrimaryWindowTellsWindowEventsOfItsSize()
	{
		Open("dummy"u8);
		var second = Second();
		SDL_SetWindowSize(Sdl.NativeOf(second), 400, 300);
		_app.Update();
		Assert.Null(_app.GetResource<WindowEvents>().Resized);
		Assert.Equal(new Vector2(400, 300), World.Get<Window>(second).LogicalSize);
	}

	[Fact]
	public void TheKeyboardIsOursWhileAnyWindowHasIt()
	{
		Open("dummy"u8);
		var second = Second();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, Primary);
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED, second);
		Push(new() { key = new() { type = SDL_EventType.SDL_EVENT_KEY_DOWN, scancode = SDL_Scancode.SDL_SCANCODE_A, down = true, windowID = IdOf(second) } });
		_app.Update();
		Assert.Equal((false, true), (World.Get<Window>(Primary).Focused, World.Get<Window>(second).Focused));
		Assert.True(_app.GetResource<KeyboardInput>().IsPressedOnce(KeyCode.A));

		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, second);
		_app.Update();
		Assert.False(_app.GetResource<KeyboardInput>().IsPressed(KeyCode.A));
	}

	[Fact]
	public void AButtonIsLetGoWhenItsWindowIsGone()
	{
		Open("dummy"u8);
		var second = Second();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, Primary);
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED, second);
		PushMotion(second, 5, 5);
		Push(new() { button = new() { type = SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, windowID = IdOf(second), button = (byte)SDLButton.SDL_BUTTON_LEFT, down = true } });
		_app.Update();
		_app.Update();
		Assert.True(Mouse.IsPressed(MouseButton.Left));

		// The system takes the focus from a window that is no longer known.
		var id = IdOf(second);
		World.Delete(second);
		_app.Update();
		Push(new() { window = new() { type = SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, windowID = id } });
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED, Primary);
		_app.Update();
		_app.Update();
		_app.Update();
		Assert.False(Mouse.IsPressed(MouseButton.Left));
	}

	[Fact]
	public void TheCursorIsThatOfTheWindowItIsIn()
	{
		Open("dummy"u8);
		var second = World.Entity().Set(new Window { CursorVisible = false }).ID;
		_app.Update();
		Assert.True(SDL_CursorVisible());
		PushMotion(second, 1, 1);
		_app.Update();
		_app.Update();
		Assert.False(SDL_CursorVisible());
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE, second);
		PushMotion(Primary, 1, 1);
		_app.Update();
		_app.Update();
		Assert.True(SDL_CursorVisible());
	}

	[Fact]
	public void AWindowThatDoesNotOpenIsReportedOnce()
	{
		Open("dummy"u8);
		// SDL starts anew for the next window, and cannot.
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
		Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "none such"u8, SDL_HintPriority.SDL_HINT_OVERRIDE));
		World.Entity().Set(new Window());
		for (var i = 0; i < 3; i++)
			_app.Update();
		Assert.Contains("SDL could not open a window", Assert.Single(_errors));
	}

	[Fact]
	public void ClosedByDisposeNoHandleIsLeft()
	{
		if (!OperatingSystem.IsWindows())
			return;
		Open("windows"u8);
		var second = Second();
		Assert.NotEqual(default, World.Get<Window>(second).Handle);
		Sdl.Dispose();
		Assert.Equal(default, World.Get<Window>(second).Handle);
		Assert.Equal(default, World.Get<Window>(Primary).Handle);
		Sdl.Dispose();
	}

	/// <summary>The real thing: two hidden windows, a GPU, windows that come and go.</summary>
	[WindowsGpuFact]
	public void TwoWindowsHaveTheirOwnPictures()
	{
		Open("windows"u8);
		using var device = WgpuDevice.Create();
		_app.AddPlugin(new RenderPlugin { Device = device });
		using var render = _app.GetResource<RenderApp>();
		var surfaces = render.App.GetResource<WindowSurfaces>();
		_app.GetResource<ClearColor>().Value = Color.Red;
		World.Entity().Set(new Camera2d());
		for (var round = 0; round < 3; round++)
		{
			var second = World.Entity().Set(new Window { Title = "second", LogicalSize = new(300, 200), PresentMode = PresentMode.AutoNoVsync }).ID;
			var camera = World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Window = second }, ClearColor = ClearColorConfig.Custom(Color.Blue) }).ID;
			for (var i = 0; i < 5; i++)
				_app.Update();
			var (first, other) = (surfaces.Primary.Presented, surfaces.Find(second)!.Presented);
			for (var i = 0; i < 10; i++)
				_app.Update();
			Assert.InRange(surfaces.Primary.Presented - first, 9, 10);
			Assert.InRange(surfaces.Find(second)!.Presented - other, 9, 10);

			(byte, byte, byte) Corner(ulong window)
			{
				Assert.True(render.App.GetResource<Outputs>().TryGet(new() { Window = window }, out var output));
				var pixels = device.ReadTexture(output.Texture, output.Width, output.Height)!;
				return (pixels[0], pixels[1], pixels[2]);
			}
			Assert.Equal((255, 0, 0), Corner(Primary));
			Assert.Equal((0, 0, 255), Corner(second));

			World.Delete(second);
			World.Delete(camera);
			for (var i = 0; i < 3; i++)
				_app.Update();
			Assert.Null(surfaces.Find(second));
		}
		Assert.Empty(_errors);
	}

	[WindowsGpuFact]
	public void TheUiIsPaintedInTheWindowItNames()
	{
		Open("windows"u8);
		using var device = WgpuDevice.Create();
		var second = Second();
		_app.AddPlugin(new RenderPlugin { Device = device });
		_app.AddPlugin(new UiRenderPlugin { Target = new() { Window = second } });
		using var render = _app.GetResource<RenderApp>();
		World.Entity().Set(UiNode.Default with { Width = Val.Percent(100), Height = Val.Percent(100) }).Set(new BackgroundColor(TinyEcs.Bevy.UI.Paint.Color.Red));
		for (var i = 0; i < 3; i++)
			_app.Update();
		(byte, byte, byte) Last(ulong window)
		{
			Assert.True(render.App.GetResource<Outputs>().TryGet(new() { Window = window }, out var output));
			var pixels = device.ReadTexture(output.Texture, output.Width, output.Height)!;
			return (pixels[^4], pixels[^3], pixels[^2]);
		}
		Assert.Equal((255, 0, 0), Last(second));
		Assert.NotEqual((255, 0, 0), Last(Primary));
		Assert.Empty(_errors);
	}

	[WindowsGpuFact]
	public void AWarmFrameWithTwoWindowsAllocatesNothing()
	{
		Open("windows"u8);
		using var device = WgpuDevice.Create();
		_app.AddPlugin(new RenderPlugin { Device = device });
		using var render = _app.GetResource<RenderApp>();
		World.Get<Window>(Primary).PresentMode = PresentMode.AutoNoVsync;
		var second = World.Entity().Set(new Window { LogicalSize = new(300, 200), PresentMode = PresentMode.AutoNoVsync }).ID;
		World.Entity().Set(new Camera2d());
		World.Entity().Set(new Camera2d()).Set(new Camera { Target = new() { Window = second } });
		for (var i = 0; i < 200; i++)
			_app.Update();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			_app.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
		Assert.Empty(_errors);
	}
}
