using System.Buffers.Binary;
using System.Text;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Pictures for tests of damaged files.</summary>
internal static class DamagedPictures
{
	/// <summary>Grey, 8x8. Its first segment has its length at byte 4, its frame header is at byte 89.</summary>
	public static byte[] Jpeg => Convert.FromBase64String(
		"/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDABALDA4MChAODQ4SERATGCgaGBYWGDEjJR0oOjM9PDkzODdASFxOQERXRTc4UG1RV19iZ2hnPk1xeXBkeFxlZ2P/" +
		"wAALCAAIAAgBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAAAP/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AP//Z");

	/// <summary>A copy of the PNG whose first chunk of the type states another length.</summary>
	public static byte[] WithLength(byte[] png, string chunk, uint length)
	{
		var copy = png.ToArray();
		BinaryPrimitives.WriteUInt32BigEndian(copy.AsSpan(copy.AsSpan().IndexOf(Encoding.ASCII.GetBytes(chunk)) - 4), length);
		return copy;
	}

	/// <summary>Fails when it takes more than ten seconds. The decoder cannot be stopped: its thread goes on until the tests end.</summary>
	public static void InTime(Action action)
	{
		Exception? thrown = null;
		var thread = new Thread(() =>
		{
			try
			{
				action();
			}
			catch (Exception e)
			{
				thrown = e;
			}
		}) { IsBackground = true };
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "It does not end.");
		if (thrown is not null)
			throw new InvalidOperationException(thrown.Message, thrown);
	}
}
