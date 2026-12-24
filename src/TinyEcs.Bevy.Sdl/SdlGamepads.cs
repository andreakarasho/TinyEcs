using System.Diagnostics;
using SDL;
using TinyEcs.Bevy.Input;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Sdl;

/// <summary>Feeds <see cref="GamepadInput"/> from the gamepad events of SDL, and turns the motors.</summary>
internal sealed unsafe class SdlGamepads : IDisposable
{
	// Said again and again while a motor turns, so that it stops soon when the game hangs.
	private const int RumbleMs = 1000, RumbleAgainMs = 500;

	private struct Pad
	{
		public SDL_Gamepad* Native;
		public SDL_JoystickID Id;
		/// <summary>Its number in <see cref="GamepadInput"/>.</summary>
		public int Input;
		public GamepadRumbleIntensity Rumble;
		public long RumbleSentAt;
	}

	private readonly App _app;
	private readonly List<Pad> _pads = [];

	private SdlGamepads(App app) => _app = app;

	/// <summary>Null when SDL cannot, which is reported.</summary>
	public static SdlGamepads? Start(App app)
	{
		// SDL would hold back what is pressed without the focus and send it as new once the focus is back: GamepadInput has to know.
		SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1"u8);
		if (SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD))
			return new(app);
		app.ReportError("gamepads", new InvalidOperationException($"SDL could not start gamepads: {SDL_GetError()}"));
		return null;
	}

	public void Handle(in SDL_Event e, GamepadInput input)
	{
		switch (e.Type)
		{
			// Comes for those that were there before the start, too.
			case SDL_EventType.SDL_EVENT_GAMEPAD_ADDED:
				Open(e.gdevice.which, input);
				break;
			case SDL_EventType.SDL_EVENT_GAMEPAD_REMOVED when IndexOf(e.gdevice.which) is >= 0 and var index:
				input.Disconnect(_pads[index].Input);
				SDL_CloseGamepad(_pads[index].Native);
				_pads.RemoveAt(index);
				break;
			case SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_DOWN or SDL_EventType.SDL_EVENT_GAMEPAD_BUTTON_UP when IndexOf(e.gbutton.which) is >= 0 and var index:
				if (ButtonOf((SDL_GamepadButton)e.gbutton.button) is { } button)
					input.Set(_pads[index].Input, button, e.gbutton.down ? 1 : 0);
				break;
			case SDL_EventType.SDL_EVENT_GAMEPAD_AXIS_MOTION when IndexOf(e.gaxis.which) is >= 0 and var index:
				Move(input, _pads[index].Input, (SDL_GamepadAxis)e.gaxis.axis, e.gaxis.value / 32767f);
				break;
		}
	}

	private int IndexOf(SDL_JoystickID id)
	{
		for (var i = 0; i < _pads.Count; i++)
			if (_pads[i].Id == id)
				return i;
		return -1;
	}

	private void Open(SDL_JoystickID id, GamepadInput input)
	{
		if (IndexOf(id) >= 0)
			return;
		var pad = SDL_OpenGamepad(id);
		if (pad == null)
		{
			_app.ReportError("gamepads", new InvalidOperationException($"SDL could not open a gamepad: {SDL_GetError()}"));
			return;
		}
		_pads.Add(new()
		{
			Native = pad,
			Id = id,
			Input = input.Connect(SDL_GetGamepadName(pad) ?? "", KindOf(SDL_GetGamepadType(pad)),
				SDL_GetGamepadVendor(pad), SDL_GetGamepadProduct(pad), SDL_GetGamepadSerial(pad)),
		});
	}

	private static void Move(GamepadInput input, int pad, SDL_GamepadAxis axis, float value)
	{
		switch (axis)
		{
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX:
				input.Set(pad, GamepadAxis.LeftStickX, value);
				break;
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY:
				input.Set(pad, GamepadAxis.LeftStickY, -value); // down is positive in SDL
				break;
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX:
				input.Set(pad, GamepadAxis.RightStickX, value);
				break;
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY:
				input.Set(pad, GamepadAxis.RightStickY, -value);
				break;
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER:
				input.Set(pad, GamepadButton.LeftTrigger2, value);
				break;
			case SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER:
				input.Set(pad, GamepadButton.RightTrigger2, value);
				break;
		}
	}

	private static GamepadButton? ButtonOf(SDL_GamepadButton button) => button switch
	{
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH => GamepadButton.South,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST => GamepadButton.East,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST => GamepadButton.West,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH => GamepadButton.North,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK => GamepadButton.Select,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE => GamepadButton.Mode,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START => GamepadButton.Start,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK => GamepadButton.LeftThumb,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK => GamepadButton.RightThumb,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER => GamepadButton.LeftTrigger,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER => GamepadButton.RightTrigger,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP => GamepadButton.DPadUp,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN => GamepadButton.DPadDown,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT => GamepadButton.DPadLeft,
		SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT => GamepadButton.DPadRight,
		_ => null, // paddles, a touchpad, a share button
	};

	private static GamepadKind KindOf(SDL_GamepadType type) => type switch
	{
		SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 or SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOXONE => GamepadKind.Xbox,
		SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => GamepadKind.PlayStation,
		SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT
			or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR
			or SDL_GamepadType.SDL_GAMEPAD_TYPE_GAMECUBE or SDL_GamepadType.SDL_GAMEPAD_TYPE_NES or SDL_GamepadType.SDL_GAMEPAD_TYPE_SNES
			or SDL_GamepadType.SDL_GAMEPAD_TYPE_N64 or SDL_GamepadType.SDL_GAMEPAD_TYPE_WII => GamepadKind.Nintendo,
		_ => GamepadKind.Unknown,
	};

	public void Rumble(GamepadInput input)
	{
		for (var i = 0; i < _pads.Count; i++)
		{
			var pad = _pads[i];
			var rumble = input.Rumble(pad.Input);
			if (rumble == pad.Rumble && (rumble == default || Stopwatch.GetElapsedTime(pad.RumbleSentAt).TotalMilliseconds < RumbleAgainMs))
				continue;
			pad.Rumble = rumble;
			pad.RumbleSentAt = Stopwatch.GetTimestamp();
			_pads[i] = pad;
			// False for a pad without motors, which is no error.
			SDL_RumbleGamepad(pad.Native, (ushort)(rumble.StrongMotor * ushort.MaxValue), (ushort)(rumble.WeakMotor * ushort.MaxValue), RumbleMs);
		}
	}

	/// <summary>Lets go of the pads, whose motors stop, and quits the gamepads of SDL.</summary>
	public void Dispose()
	{
		foreach (var pad in _pads)
			SDL_CloseGamepad(pad.Native);
		_pads.Clear();
		SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_GAMEPAD);
	}
}
