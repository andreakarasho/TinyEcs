using SDL;
using TinyEcs.Bevy.Input;
using static SDL.SDL_Scancode;

namespace TinyEcs.Bevy.Sdl;

internal static class SdlKeyMap
{
	/// <summary>The key at that place of a US keyboard, <see cref="KeyCode.None"/> when there is none.</summary>
	public static KeyCode FromScancode(SDL_Scancode code) => code switch
	{
		>= SDL_SCANCODE_A and <= SDL_SCANCODE_Z => KeyCode.A + (code - SDL_SCANCODE_A),
		>= SDL_SCANCODE_1 and <= SDL_SCANCODE_9 => KeyCode.D1 + (code - SDL_SCANCODE_1),
		SDL_SCANCODE_0 => KeyCode.D0,
		>= SDL_SCANCODE_F1 and <= SDL_SCANCODE_F12 => KeyCode.F1 + (code - SDL_SCANCODE_F1),
		>= SDL_SCANCODE_F13 and <= SDL_SCANCODE_F24 => KeyCode.F13 + (code - SDL_SCANCODE_F13),
		>= SDL_SCANCODE_KP_1 and <= SDL_SCANCODE_KP_9 => KeyCode.NumPad1 + (code - SDL_SCANCODE_KP_1),
		SDL_SCANCODE_KP_0 => KeyCode.NumPad0,

		SDL_SCANCODE_RETURN or SDL_SCANCODE_KP_ENTER => KeyCode.Enter,
		SDL_SCANCODE_ESCAPE => KeyCode.Escape,
		SDL_SCANCODE_BACKSPACE => KeyCode.Back,
		SDL_SCANCODE_TAB => KeyCode.Tab,
		SDL_SCANCODE_SPACE => KeyCode.Space,
		SDL_SCANCODE_LEFT => KeyCode.Left,
		SDL_SCANCODE_UP => KeyCode.Up,
		SDL_SCANCODE_RIGHT => KeyCode.Right,
		SDL_SCANCODE_DOWN => KeyCode.Down,
		SDL_SCANCODE_INSERT => KeyCode.Insert,
		SDL_SCANCODE_DELETE => KeyCode.Delete,
		SDL_SCANCODE_HOME => KeyCode.Home,
		SDL_SCANCODE_END => KeyCode.End,
		SDL_SCANCODE_PAGEUP => KeyCode.PageUp,
		SDL_SCANCODE_PAGEDOWN => KeyCode.PageDown,

		SDL_SCANCODE_LSHIFT => KeyCode.LeftShift,
		SDL_SCANCODE_RSHIFT => KeyCode.RightShift,
		SDL_SCANCODE_LCTRL => KeyCode.LeftControl,
		SDL_SCANCODE_RCTRL => KeyCode.RightControl,
		SDL_SCANCODE_LALT => KeyCode.LeftAlt,
		SDL_SCANCODE_RALT => KeyCode.RightAlt,
		SDL_SCANCODE_LGUI => KeyCode.LeftWindows,
		SDL_SCANCODE_RGUI => KeyCode.RightWindows,
		SDL_SCANCODE_APPLICATION => KeyCode.Apps,

		SDL_SCANCODE_CAPSLOCK => KeyCode.CapsLock,
		SDL_SCANCODE_NUMLOCKCLEAR => KeyCode.NumLock,
		SDL_SCANCODE_SCROLLLOCK => KeyCode.Scroll,
		SDL_SCANCODE_PRINTSCREEN => KeyCode.PrintScreen,
		SDL_SCANCODE_PAUSE => KeyCode.Pause,

		SDL_SCANCODE_KP_DIVIDE => KeyCode.Divide,
		SDL_SCANCODE_KP_MULTIPLY => KeyCode.Multiply,
		SDL_SCANCODE_KP_MINUS => KeyCode.Subtract,
		SDL_SCANCODE_KP_PLUS => KeyCode.Add,
		SDL_SCANCODE_KP_PERIOD => KeyCode.Decimal,

		SDL_SCANCODE_MINUS => KeyCode.OemMinus,
		SDL_SCANCODE_EQUALS => KeyCode.OemPlus,
		SDL_SCANCODE_LEFTBRACKET => KeyCode.OemOpenBrackets,
		SDL_SCANCODE_RIGHTBRACKET => KeyCode.OemCloseBrackets,
		SDL_SCANCODE_BACKSLASH or SDL_SCANCODE_NONUSHASH => KeyCode.OemPipe,
		SDL_SCANCODE_NONUSBACKSLASH => KeyCode.OemBackslash,
		SDL_SCANCODE_SEMICOLON => KeyCode.OemSemicolon,
		SDL_SCANCODE_APOSTROPHE => KeyCode.OemQuotes,
		SDL_SCANCODE_GRAVE => KeyCode.OemTilde,
		SDL_SCANCODE_COMMA => KeyCode.OemComma,
		SDL_SCANCODE_PERIOD => KeyCode.OemPeriod,
		SDL_SCANCODE_SLASH => KeyCode.OemQuestion,

		SDL_SCANCODE_MUTE => KeyCode.VolumeMute,
		SDL_SCANCODE_VOLUMEDOWN => KeyCode.VolumeDown,
		SDL_SCANCODE_VOLUMEUP => KeyCode.VolumeUp,
		SDL_SCANCODE_MEDIA_NEXT_TRACK => KeyCode.MediaNextTrack,
		SDL_SCANCODE_MEDIA_PREVIOUS_TRACK => KeyCode.MediaPreviousTrack,
		SDL_SCANCODE_MEDIA_STOP => KeyCode.MediaStop,
		SDL_SCANCODE_MEDIA_PLAY_PAUSE => KeyCode.MediaPlayPause,
		SDL_SCANCODE_AC_BACK => KeyCode.BrowserBack,
		SDL_SCANCODE_AC_FORWARD => KeyCode.BrowserForward,
		_ => KeyCode.None,
	};
}
