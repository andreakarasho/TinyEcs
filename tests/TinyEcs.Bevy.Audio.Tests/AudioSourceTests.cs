using System.Numerics;

namespace TinyEcs.Bevy.Audio.Tests;

public class AudioSourceTests
{
	[Fact]
	public void PitchIsASineOfFullAmplitude()
	{
		var pitch = AudioSource.FromPitch(440, TimeSpan.FromMilliseconds(100));
		var samples = pitch.Samples.Span;

		Assert.Equal((4800, 1, 48_000), (samples.Length, pitch.Channels, pitch.SampleRate));
		Assert.True(pitch.Bytes.IsEmpty);
		Assert.Equal(0, samples[0]);
		float largest = 0;
		var rising = 0;
		for (var i = 1; i < samples.Length; i++)
		{
			largest = MathF.Max(largest, MathF.Abs(samples[i]));
			if (samples[i - 1] <= 0 && samples[i] > 0)
				rising++;
		}
		Assert.InRange(largest, 0.99f, 1);
		Assert.InRange(rising, 43, 45);
	}

	[Fact]
	public void RefusesWhatIsNoSound()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromPitch(440, TimeSpan.FromTicks(-1)));
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromPitch(440, TimeSpan.MaxValue));
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromPitch(float.NaN, TimeSpan.Zero));
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromPitch(float.PositiveInfinity, TimeSpan.Zero));
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromSamples([0], 0, 48_000));
		Assert.Throws<ArgumentOutOfRangeException>(() => AudioSource.FromSamples([0], 1, 0));
		Assert.Throws<ArgumentException>(() => AudioSource.FromSamples([0, 0, 0], 2, 48_000));
		Assert.Throws<ArgumentNullException>(() => AudioSource.FromBytes(null!));
	}

	[Fact]
	public void AFileIsKeptAsItIs()
	{
		var path = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(path, [1, 2, 3]);
			var source = AudioSource.FromFile(path);
			Assert.Equal([1, 2, 3], source.Bytes.ToArray());
			Assert.Equal(path, source.Name);
			Assert.True(source.Samples.IsEmpty);
		}
		finally
		{
			File.Delete(path);
		}
	}

	[Fact]
	public void SettingsHaveBevysDefaults()
	{
		foreach (var settings in new[] { new PlaybackSettings(), PlaybackSettings.Once })
		{
			Assert.Equal(PlaybackMode.Once, settings.Mode);
			Assert.Equal(Volume.Linear(1), settings.Volume);
			Assert.Equal(1, settings.Speed);
			Assert.False(settings.Paused || settings.Muted || settings.Spatial);
			Assert.Null(settings.SpatialScale);
			Assert.Null(settings.StartPosition);
			Assert.Null(settings.Duration);
		}
		Assert.Equal(PlaybackMode.Loop, PlaybackSettings.Loop.Mode);
		Assert.Equal(PlaybackMode.Despawn, PlaybackSettings.Despawn.Mode);
		Assert.Equal(PlaybackMode.Remove, PlaybackSettings.Remove.Mode);
		Assert.Equal(1, PlaybackSettings.Loop.Speed);
	}

	[Fact]
	public void ScalesOfPlaces()
	{
		Assert.Equal(new Vector3(2, 2, 2), SpatialScale.New(2).Value);
		Assert.Equal(new Vector3(2, 2, 0), SpatialScale.New2d(2).Value);
	}
}
