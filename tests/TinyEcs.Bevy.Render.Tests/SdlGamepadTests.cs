using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Sdl;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Render.Tests;

// With SDL's virtual joystick. A real pad may be plugged in: tests look for theirs by its name.
public sealed unsafe class SdlGamepadTests : IDisposable
{
	private const string Name = "TinyEcs test pad";

	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly List<(ulong Gamepad, bool Connected)> _events = [];
	private readonly List<string> _errors = [];
	private readonly List<nint> _joysticks = [];

	public SdlGamepadTests()
	{
		Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_OVERRIDE));
		_app.SetErrorHandler((source, error) => _errors.Add($"{source}: {error.Message}"));
		_app.AddPlugin(new SdlWindowPlugin { Gamepads = true });
		_app.AddSystem((EventReader<GamepadConnectionEvent> events) => { foreach (var e in events) _events.Add((e.Gamepad, e.Connected)); })
			.InStage(Stage.First).Build();
		_app.Update();
		_events.Clear();
	}

	public void Dispose()
	{
		foreach (var joystick in _joysticks)
			SDL_CloseJoystick((SDL_Joystick*)joystick);
		_app.GetResource<SdlWindow>().Dispose();
	}

	private (SDL_JoystickID Id, nint Joystick) Plug(ushort vendor = 0, ushort product = 0, SDL_JoystickType type = SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD, nint userdata = 0)
	{
		fixed (byte* name = "TinyEcs test pad"u8)
		{
			var desc = new SDL_VirtualJoystickDesc
			{
				version = (uint)sizeof(SDL_VirtualJoystickDesc),
				type = (ushort)type,
				vendor_id = vendor,
				product_id = product,
				naxes = (ushort)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_COUNT,
				nbuttons = (ushort)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT,
				name = name,
				userdata = userdata,
				Rumble = userdata == 0 ? null : &OnRumble,
			};
			var id = SDL_AttachVirtualJoystick(&desc);
			Assert.True(id != 0, SDL_GetError());
			var joystick = (nint)SDL_OpenJoystick(id);
			Assert.NotEqual(0, joystick);
			_joysticks.Add(joystick);
			return (id, joystick);
		}
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
	private static SDLBool OnRumble(nint userdata, ushort low, ushort high)
	{
		((List<(ushort, ushort)>)GCHandle.FromIntPtr(userdata).Target!).Add((low, high));
		return true;
	}

	private static void Press(nint joystick, SDL_GamepadButton button, bool down)
		=> Assert.True(SDL_SetJoystickVirtualButton((SDL_Joystick*)joystick, (int)button, down));

	private static void Move(nint joystick, SDL_GamepadAxis axis, short value)
		=> Assert.True(SDL_SetJoystickVirtualAxis((SDL_Joystick*)joystick, (int)axis, value));

	private static void PushWindow(SDL_EventType type)
	{
		var e = new SDL_Event { window = new() { type = type } };
		Assert.True(SDL_PushEvent(&e));
	}

	private List<(ulong Entity, Gamepad Pad)> Pads()
	{
		var pads = new List<(ulong, Gamepad)>();
		foreach (var (entity, pad) in _app.GetWorld().Query<Data<Gamepad>>())
			if (pad.Ref.Name == Name)
				pads.Add((entity.Ref, pad.Ref));
		return pads;
	}

	private Gamepad Pad => Assert.Single(Pads()).Pad;

	[Fact]
	public void APadIsPluggedInAndOut()
	{
		Assert.Empty(Pads());
		var (id, _) = Plug(0x054c, 0x0ce6);
		_app.Update();
		var (entity, pad) = Assert.Single(Pads());
		Assert.Equal((GamepadKind.PlayStation, 0x054c, 0x0ce6), (pad.Kind, pad.VendorId, pad.ProductId));
		Assert.Equal([(entity, true)], _events);
		for (var i = 0; i < 3; i++, _app.Update())
			Assert.Equal((Vector2.Zero, Vector2.Zero, 0f, 0f),
				(Pad.LeftStick, Pad.RightStick, Pad.Get(GamepadButton.LeftTrigger2), Pad.Get(GamepadButton.RightTrigger2)));

		Assert.True(SDL_DetachVirtualJoystick(id));
		_app.Update();
		_app.Update();
		Assert.Empty(Pads());
		Assert.Equal([(entity, true), (entity, false)], _events);

		Plug(0x054c, 0x0ce6);
		_app.Update();
		Assert.Equal(entity, Assert.Single(Pads()).Entity);
		Assert.Empty(_errors);
	}

	[Fact]
	public void AButtonStaysDownWhenTheFocusGoesToAnotherOfOurWindows()
	{
		var second = _app.GetWorld().Entity().Set(new Windowing.Window()).ID;
		var (_, joystick) = Plug();
		_app.Update();
		var sdl = _app.GetResource<SdlWindow>();
		void Focus(SDL_Window* window, bool gained)
		{
			var e = new SDL_Event { window = new() { type = gained ? SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED : SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST, windowID = SDL_GetWindowID(window) } };
			Assert.True(SDL_PushEvent(&e));
		}
		Focus(sdl.NativeOf(second), false);
		Focus(sdl.Native, true);
		_app.Update();
		_app.Update();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		_app.Update();
		Assert.True(Pad.JustPressed(GamepadButton.South));

		Focus(sdl.Native, false);
		Focus(sdl.NativeOf(second), true);
		_app.Update();
		Assert.True(Pad.Pressed(GamepadButton.South));

		// To another program and back is not the same.
		Focus(sdl.NativeOf(second), false);
		Focus(sdl.NativeOf(second), true);
		_app.Update();
		Assert.False(Pad.Pressed(GamepadButton.South));
	}

	[Fact]
	public void EveryButtonHasItsPlace()
	{
		var (_, joystick) = Plug();
		_app.Update();
		var expected = new (SDL_GamepadButton, GamepadButton)[]
		{
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, GamepadButton.South), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, GamepadButton.East),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, GamepadButton.West), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, GamepadButton.North),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, GamepadButton.Select), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, GamepadButton.Mode),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, GamepadButton.Start),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, GamepadButton.LeftThumb), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, GamepadButton.RightThumb),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, GamepadButton.LeftTrigger), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, GamepadButton.RightTrigger),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, GamepadButton.DPadUp), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, GamepadButton.DPadDown),
			(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, GamepadButton.DPadLeft), (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, GamepadButton.DPadRight),
		};
		foreach (var (native, button) in expected)
		{
			Press(joystick, native, true);
			_app.Update();
			Assert.Equal([button], Enum.GetValues<GamepadButton>().Where(b => Pad.JustPressed(b)));
			if (button == GamepadButton.Mode)
				Thread.Sleep(300); // SDL lets go of it 250 ms after the press at the earliest
			Press(joystick, native, false);
			_app.Update();
			Assert.Equal([button], Enum.GetValues<GamepadButton>().Where(b => Pad.JustReleased(b)));
		}
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_PADDLE1, true); // has no name here
		_app.Update();
		Assert.DoesNotContain(Enum.GetValues<GamepadButton>(), b => Pad.Pressed(b));
	}

	[Fact]
	public void SticksPointUpAndTriggersGoFromZeroToOne()
	{
		var (_, joystick) = Plug();
		_app.Update();
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX, short.MaxValue);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY, short.MinValue);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX, short.MinValue);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY, short.MaxValue);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER, short.MinValue);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER, short.MaxValue);
		_app.Update();
		Assert.Equal((new Vector2(1, 1), new Vector2(-1, -1)), (Pad.LeftStick, Pad.RightStick));
		Assert.Equal((0f, false), (Pad.Get(GamepadButton.LeftTrigger2), Pad.Pressed(GamepadButton.LeftTrigger2)));
		Assert.Equal((1f, true), (Pad.Get(GamepadButton.RightTrigger2), Pad.Pressed(GamepadButton.RightTrigger2)));
	}

	[Fact]
	public void WhatIsHeldAsThePadIsOpenedCounts()
	{
		var (_, joystick) = Plug();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY, short.MinValue);
		_app.Update();
		Assert.Equal((true, 1f), (Pad.Pressed(GamepadButton.South), Pad.LeftStick.Y));
	}

	[Fact]
	public void PluggedInAndOutBetweenTwoFramesIsNoError()
	{
		var (id, _) = Plug();
		Assert.True(SDL_DetachVirtualJoystick(id));
		_app.Update();
		Assert.Empty(Pads());
		Assert.Empty(_errors);
	}

	// SDL tells of them only once, at its first start in the process.
	[Fact]
	public void PadsThatSdlHadBeforeThePluginAreThere()
	{
		Plug();
		_app.Update();
		var second = new App(new World(), ThreadingMode.Single).AddPlugin(new SdlWindowPlugin { Gamepads = true });
		using var window = second.GetResource<SdlWindow>();
		second.Update();
		var names = new List<string>();
		foreach (var (_, pad) in second.GetWorld().Query<Data<Gamepad>>())
			names.Add(pad.Ref.Name);
		Assert.Single(names, Name);
	}

	[Theory]
	[InlineData(0x045e, 0x028e, GamepadKind.Xbox)]
	[InlineData(0x054c, 0x09cc, GamepadKind.PlayStation)]
	[InlineData(0x057e, 0x2009, GamepadKind.Nintendo)]
	[InlineData(0x1234, 0x5678, GamepadKind.Unknown)]
	public void KindIsThatOfTheMaker(ushort vendor, ushort product, GamepadKind kind)
	{
		Plug(vendor, product);
		_app.Update();
		Assert.Equal(kind, Pad.Kind);
	}

	[Fact]
	public void FocusLostAndBackBetweenTwoFramesReleasesAsForKeys()
	{
		var (_, joystick) = Plug();
		_app.Update();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		_app.Update();
		Assert.True(Pad.Pressed(GamepadButton.South));
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST);
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		_app.Update();
		_app.Update();
		Assert.False(Pad.Pressed(GamepadButton.South));
	}

	[Fact]
	public void ATapBetweenTwoFramesIsSeen()
	{
		var (_, joystick) = Plug();
		_app.Update();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		SDL_UpdateGamepads();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, false);
		_app.Update();
		Assert.True(Pad.JustPressed(GamepadButton.South) && Pad.JustReleased(GamepadButton.South) && !Pad.Pressed(GamepadButton.South));
	}

	[Fact]
	public void WithoutTheFocusNothingIsHeldAndAHeldButtonIsNoPressAfterwards()
	{
		var (_, joystick) = Plug();
		_app.Update();
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_LOST);
		SDL_SetKeyboardFocusOfNoWindow();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		_app.Update();
		Assert.False(Pad.Pressed(GamepadButton.South));
		PushWindow(SDL_EventType.SDL_EVENT_WINDOW_FOCUS_GAINED);
		_app.Update();
		_app.Update();
		Assert.False(Pad.Pressed(GamepadButton.South));
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, false);
		_app.Update();
		Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, true);
		_app.Update();
		Assert.True(Pad.JustPressed(GamepadButton.South));
	}

	// Hiding the only window takes SDL's own keyboard focus from it, which is when SDL would hold events back.
	private void SDL_SetKeyboardFocusOfNoWindow()
	{
		SDL_HideWindow(_app.GetResource<SdlWindow>().Native);
		Assert.True(SDL_GetKeyboardFocus() == null);
	}

	[Fact]
	public void AJoystickThatIsNoGamepadIsLeftAlone()
	{
		var (id, _) = Plug(type: SDL_JoystickType.SDL_JOYSTICK_TYPE_FLIGHT_STICK);
		Assert.False(SDL_IsGamepad(id));
		_app.Update();
		Assert.Empty(Pads());
		Assert.Empty(_events);
		Assert.Empty(_errors);
	}

	[Fact]
	public void MotorsTurnAndStop()
	{
		var sent = new List<(ushort Strong, ushort Weak)>();
		var handle = GCHandle.Alloc(sent);
		try
		{
			Plug(userdata: GCHandle.ToIntPtr(handle));
			_app.Update();
			var entity = Assert.Single(Pads()).Entity;
			_app.SendEvent(GamepadRumbleRequest.Add(entity, TimeSpan.FromMinutes(1), new(1, 0.5f)));
			_app.Update();
			_app.Update();
			Assert.Equal([(65535, 32767)], sent);

			_app.SendEvent(GamepadRumbleRequest.Stop(entity));
			_app.Update();
			Assert.Equal((0, 0), sent[^1]);

			_app.SendEvent(GamepadRumbleRequest.Add(entity, TimeSpan.FromMilliseconds(30), GamepadRumbleIntensity.WeakMax));
			_app.Update();
			Assert.Equal((0, 65535), sent[^1]);
			Thread.Sleep(40);
			_app.Update();
			Assert.Equal((0, 0), sent[^1]);

			// Longer than SDL is told at once.
			_app.SendEvent(GamepadRumbleRequest.Add(entity, TimeSpan.FromMinutes(1), GamepadRumbleIntensity.Max));
			for (var i = 0; i < 26; i++)
			{
				_app.Update();
				Thread.Sleep(50);
			}
			Assert.Equal((65535, 65535), sent[^1]);

			// The motors stop with the program.
			_app.GetResource<SdlWindow>().Dispose();
			Assert.Equal((0, 0), sent[^1]);
		}
		finally
		{
			Dispose();
			_joysticks.Clear();
			handle.Free();
		}
	}

	[Fact]
	public void PadsStartWithThePluginAndEndWithTheWindow()
	{
		Assert.True(SDL_WasInit(SDL_InitFlags.SDL_INIT_GAMEPAD) != 0);
		_app.GetResource<SdlWindow>().Dispose();
		Assert.False(SDL_WasInit(SDL_InitFlags.SDL_INIT_GAMEPAD) != 0);
		_app.Update();

		var plain = new App(new World(), ThreadingMode.Single).AddPlugin(new SdlWindowPlugin());
		using var window = plain.GetResource<SdlWindow>();
		plain.Update();
		Assert.False(SDL_WasInit(SDL_InitFlags.SDL_INIT_GAMEPAD) != 0);
	}

	[Fact]
	public void AMovingPadAllocatesNothing()
	{
		long before = 0, allocated = 0;
		_app.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); })
			.InStage(InputPlugin.FeedStage).Before(InputPlugin.FeedSet).Build();
		_app.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; })
			.InStage(Stage.First).Build();
		var (_, joystick) = Plug();
		_app.Update();
		var entity = Assert.Single(Pads()).Entity;
		var least = long.MaxValue;
		for (var run = 0; run < 6; run++)
		{
			allocated = 0;
			for (var i = 0; i < 100; i++)
			{
				Move(joystick, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX, (short)(i * 300));
				Press(joystick, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, i % 2 == 0);
				if (i % 10 == 0)
					_app.SendEvent(GamepadRumbleRequest.Add(entity, TimeSpan.FromMilliseconds(5), GamepadRumbleIntensity.Max));
				_app.Update();
			}
			least = Math.Min(least, allocated);
		}
		Assert.NotEqual(0, before);
		Assert.Equal(0, least);
	}
}
