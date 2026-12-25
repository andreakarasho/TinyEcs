namespace TinyEcsRender;

/// <summary>The file of <c>--screenshot</c>.</summary>
static class ScreenshotFile
{
	/// <summary>False when <paramref name="write"/> cannot write the screenshot, which is printed.</summary>
	public static bool TryWrite(string path, Action write)
	{
		try
		{
			write();
			return true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
		{
			Console.Error.WriteLine($"Cannot write the screenshot '{path}': {e.Message}");
			return false;
		}
	}

	/// <summary>Throws when the file could not be written. What it holds stays, and a new one is not left behind.</summary>
	public static void CheckWritable(string path)
	{
		var exists = File.Exists(path);
		File.OpenHandle(path, exists ? FileMode.Open : FileMode.CreateNew, FileAccess.Write, FileShare.None,
			exists ? FileOptions.None : FileOptions.DeleteOnClose).Dispose();
	}
}
