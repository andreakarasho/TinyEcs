using static SDL.SDL3;

namespace TinyEcs.Bevy.Sdl;

/// <summary>Text on the OS clipboard. Needs an open <see cref="SdlWindow"/>, and the thread that calls <c>App.Update</c>.</summary>
public static class SdlClipboard
{
	/// <summary>The text, empty when there is none.</summary>
	public static string Get() => SDL_GetClipboardText() ?? "";

	/// <summary>Replaces the text; false when the OS refused.</summary>
	public static bool Set(string text) => SDL_SetClipboardText(text);
}
