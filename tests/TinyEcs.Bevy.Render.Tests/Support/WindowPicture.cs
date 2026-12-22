using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What Windows has on the screen for a window, off its edge too.</summary>
internal static partial class WindowPicture
{
	/// <summary>The pixel in the middle, once the desktop had the time to show the last frame.</summary>
	/// <param name="awaited">What it becomes: this waits for it, up to 2 seconds. Without one, nothing should change.</param>
	public static (int R, int G, int B) Middle(nint window, int width, int height, (int, int, int)? awaited)
	{
		for (var tries = awaited is null ? 1 : 33; ; tries--)
		{
			Thread.Sleep(60);
			var pixel = Middle(window, width, height);
			if (pixel == awaited || tries <= 1)
				return pixel;
		}
	}

	private static (int R, int G, int B) Middle(nint window, int width, int height)
	{
		var screen = GetDC(0);
		var dc = CreateCompatibleDC(screen);
		var bitmap = CreateCompatibleBitmap(screen, width, height);
		var before = SelectObject(dc, bitmap);
		try
		{
			Assert.True(PrintWindow(window, dc, 3)); // its client area, also of what the GPU presented
			var pixel = GetPixel(dc, width / 2, height / 2);
			return ((int)(pixel & 255), (int)(pixel >> 8 & 255), (int)(pixel >> 16 & 255));
		}
		finally
		{
			SelectObject(dc, before);
			DeleteObject(bitmap);
			DeleteDC(dc);
			ReleaseDC(0, screen);
		}
	}

	[LibraryImport("user32")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool PrintWindow(nint window, nint dc, uint flags);
	[LibraryImport("user32")]
	private static partial nint GetDC(nint window);
	[LibraryImport("user32")]
	private static partial int ReleaseDC(nint window, nint dc);
	[LibraryImport("gdi32")]
	private static partial nint CreateCompatibleDC(nint dc);
	[LibraryImport("gdi32")]
	private static partial nint CreateCompatibleBitmap(nint dc, int width, int height);
	[LibraryImport("gdi32")]
	private static partial nint SelectObject(nint dc, nint what);
	[LibraryImport("gdi32")]
	private static partial uint GetPixel(nint dc, int x, int y);
	[LibraryImport("gdi32")]
	private static partial int DeleteObject(nint what);
	[LibraryImport("gdi32")]
	private static partial int DeleteDC(nint dc);
}
