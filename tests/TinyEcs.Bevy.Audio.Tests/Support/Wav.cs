namespace TinyEcs.Bevy.Audio.Tests;

public static class Wav
{
	/// <summary>A WAV file of 16 bits, with one channel.</summary>
	/// <param name="samples">From -1 to 1.</param>
	/// <param name="rate">Samples for each second.</param>
	public static byte[] Write(ReadOnlySpan<float> samples, int rate)
	{
		var bytes = samples.Length * 2;
		var file = new MemoryStream();
		var writer = new BinaryWriter(file);
		writer.Write("RIFF"u8);
		writer.Write(36 + bytes);
		writer.Write("WAVEfmt "u8);
		writer.Write(16);
		writer.Write((short)1);
		writer.Write((short)1);
		writer.Write(rate);
		writer.Write(rate * 2);
		writer.Write((short)2);
		writer.Write((short)16);
		writer.Write("data"u8);
		writer.Write(bytes);
		foreach (var sample in samples)
			writer.Write((short)MathF.Round(sample * 32767));
		return file.ToArray();
	}
}
