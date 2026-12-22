using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Sdl;
using static SDL.SDL_Scancode;

namespace TinyEcs.Bevy.Render.Tests;

public class SdlKeyMapTests
{
	[Fact]
	public void Letters()
	{
		for (var i = 0; i < 26; i++)
			Assert.Equal(KeyCode.A + i, SdlKeyMap.FromScancode(SDL_SCANCODE_A + i));
	}

	[Fact]
	public void Digits()
	{
		Assert.Equal(KeyCode.D0, SdlKeyMap.FromScancode(SDL_SCANCODE_0));
		Assert.Equal(KeyCode.NumPad0, SdlKeyMap.FromScancode(SDL_SCANCODE_KP_0));
		for (var i = 0; i < 9; i++)
		{
			Assert.Equal(KeyCode.D1 + i, SdlKeyMap.FromScancode(SDL_SCANCODE_1 + i));
			Assert.Equal(KeyCode.NumPad1 + i, SdlKeyMap.FromScancode(SDL_SCANCODE_KP_1 + i));
		}
	}

	[Fact]
	public void FunctionKeys()
	{
		for (var i = 0; i < 12; i++)
		{
			Assert.Equal(KeyCode.F1 + i, SdlKeyMap.FromScancode(SDL_SCANCODE_F1 + i));
			Assert.Equal(KeyCode.F13 + i, SdlKeyMap.FromScancode(SDL_SCANCODE_F13 + i));
		}
	}

	[Theory]
	[InlineData(SDL_SCANCODE_LEFT, KeyCode.Left)]
	[InlineData(SDL_SCANCODE_RIGHT, KeyCode.Right)]
	[InlineData(SDL_SCANCODE_UP, KeyCode.Up)]
	[InlineData(SDL_SCANCODE_DOWN, KeyCode.Down)]
	[InlineData(SDL_SCANCODE_RETURN, KeyCode.Enter)]
	[InlineData(SDL_SCANCODE_KP_ENTER, KeyCode.Enter)]
	[InlineData(SDL_SCANCODE_ESCAPE, KeyCode.Escape)]
	[InlineData(SDL_SCANCODE_BACKSPACE, KeyCode.Back)]
	[InlineData(SDL_SCANCODE_LCTRL, KeyCode.LeftControl)]
	[InlineData(SDL_SCANCODE_RCTRL, KeyCode.RightControl)]
	[InlineData(SDL_SCANCODE_LSHIFT, KeyCode.LeftShift)]
	[InlineData(SDL_SCANCODE_RSHIFT, KeyCode.RightShift)]
	[InlineData(SDL_SCANCODE_LALT, KeyCode.LeftAlt)]
	[InlineData(SDL_SCANCODE_RALT, KeyCode.RightAlt)]
	[InlineData(SDL_SCANCODE_LGUI, KeyCode.LeftWindows)]
	[InlineData(SDL_SCANCODE_RGUI, KeyCode.RightWindows)]
	[InlineData(SDL_SCANCODE_LEFTBRACKET, KeyCode.OemOpenBrackets)]
	[InlineData(SDL_SCANCODE_RIGHTBRACKET, KeyCode.OemCloseBrackets)]
	[InlineData(SDL_SCANCODE_UNKNOWN, KeyCode.None)]
	[InlineData(SDL_SCANCODE_KP_HEXADECIMAL, KeyCode.None)]
	public void NamedKeys(SDL_Scancode scancode, KeyCode expected) => Assert.Equal(expected, SdlKeyMap.FromScancode(scancode));
}
