namespace TinyEcs.Bevy.Audio;

/// <summary>
/// An asset: a sound, as the bytes of a file or as samples. Which files can be played is up to the <see cref="AudioDevice"/> in use, which
/// decodes them; one it does not know is reported when it is first played.
/// </summary>
public sealed class AudioSource
{
	private const int PitchRate = 48_000;

	private AudioSource()
	{
	}

	/// <summary>What messages call it: the path of a file.</summary>
	public string? Name { get; private init; }

	/// <summary>The file, undecoded. Empty for a sound made of samples.</summary>
	public ReadOnlyMemory<byte> Bytes { get; private init; }

	/// <summary>The samples, from -1 to 1, those of one moment side by side. Empty for a file.</summary>
	public ReadOnlyMemory<float> Samples { get; private init; }

	/// <summary>Channels of <see cref="Samples"/>.</summary>
	public int Channels { get; private init; }

	/// <summary>How many of <see cref="Samples"/> each channel has for a second.</summary>
	public int SampleRate { get; private init; }

	/// <summary>Reads a file. It is decoded when it is played, not here.</summary>
	public static AudioSource FromFile(string path) => FromBytes(File.ReadAllBytes(path), path);

	/// <summary>A file in memory. The array is not copied: leave it as it is.</summary>
	public static AudioSource FromBytes(byte[] bytes, string? name = null)
	{
		ArgumentNullException.ThrowIfNull(bytes);
		return new() { Bytes = bytes, Name = name };
	}

	/// <summary>A sound that the program made. The array is not copied: leave it as it is.</summary>
	/// <param name="samples">From -1 to 1; with two channels left, right, left, right.</param>
	/// <param name="channels">1 or 2; what else can be played is up to the device.</param>
	/// <param name="sampleRate">Samples of a channel for each second.</param>
	/// <param name="name">What messages call it.</param>
	public static AudioSource FromSamples(float[] samples, int channels, int sampleRate, string? name = null)
	{
		ArgumentNullException.ThrowIfNull(samples);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
		if (samples.Length % channels != 0)
			throw new ArgumentException($"{samples.Length} samples do not divide into {channels} channels.", nameof(samples));
		return new() { Samples = samples, Channels = channels, SampleRate = sampleRate, Name = name };
	}

	/// <summary>A sine tone of full amplitude, made here and now: a second takes 192 kB.</summary>
	/// <param name="frequency">In hertz; 440 is the A that orchestras tune to.</param>
	/// <param name="duration">How long it is.</param>
	public static AudioSource FromPitch(float frequency, TimeSpan duration)
	{
		if (!float.IsFinite(frequency))
			throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "It is not a number of waves.");
		ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.Zero);
		var count = Math.Round(duration.TotalSeconds * PitchRate);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(count, Array.MaxLength, nameof(duration));
		var samples = new float[(int)count];
		for (var i = 0; i < samples.Length; i++)
			samples[i] = (float)Math.Sin(Math.Tau * ((double)frequency * i / PitchRate % 1));
		return FromSamples(samples, 1, PitchRate, $"pitch of {frequency} Hz");
	}
}
