namespace TinyEcs.Bevy.Audio.Tests;

public class SinkTests
{
	private static void OnBoth(Action<AudioScene, ulong, IAudioSinkPlayback> test, PlaybackSettings? settings = null)
	{
		foreach (var spatial in new[] { false, true })
		{
			using var scene = new AudioScene();
			var entity = scene.Play(1, (settings ?? PlaybackSettings.Once) with { Spatial = spatial });
			scene.World.Set(entity, new Transform());
			scene.Frames(1);
			test(scene, entity, spatial ? scene.World.Get<SpatialAudioSink>(entity) : scene.World.Get<AudioSink>(entity));
		}
	}

	// Bevy's test_audio_sink_playback, line by line.
	[Fact]
	public void ControlsWhatPlays() => OnBoth((scene, _, sink) =>
	{
		Assert.Equal(Volume.Linear(1), sink.Volume);
		sink.Volume = Volume.Linear(0.5f);
		Assert.Equal(Volume.Linear(0.5f), sink.Volume);
		sink.Volume = Volume.Linear(1);
		Assert.Equal(Volume.Linear(1), sink.Volume);

		Assert.Equal(1, sink.Speed);
		sink.Speed = 0.5f;
		Assert.Equal(0.5f, sink.Speed);
		Assert.Equal(0.5f, scene.Fake.Live[0].Speed);
		sink.Speed = 1;
		Assert.Equal(1, sink.Speed);

		Assert.False(sink.IsPaused);
		sink.Pause();
		Assert.True(sink.IsPaused);
		Assert.True(scene.Fake.Live[0].Paused);
		sink.Play();
		Assert.False(sink.IsPaused);

		sink.Pause();
		sink.TogglePlayback();
		Assert.False(sink.IsPaused);
		sink.TogglePlayback();
		Assert.True(sink.IsPaused);

		Assert.False(sink.IsMuted);
		sink.Mute();
		Assert.True(sink.IsMuted);
		sink.Unmute();
		Assert.False(sink.IsMuted);

		sink.Volume = Volume.Linear(0.5f);
		sink.Mute();
		Assert.Equal(0, scene.Fake.Live[0].Gain);
		Assert.Equal(Volume.Linear(0.5f), sink.Volume);
		sink.Unmute();
		Assert.Equal(0.5f, scene.Fake.Live[0].Gain);
		Assert.Equal(Volume.Linear(0.5f), sink.Volume);

		sink.ToggleMute();
		Assert.True(sink.IsMuted);
		sink.Volume = Volume.Linear(0.25f);
		Assert.Equal(0, scene.Fake.Live[0].Gain);
		sink.ToggleMute();
		Assert.False(sink.IsMuted);
		Assert.Equal(0.25f, scene.Fake.Live[0].Gain);
	});

	[Fact]
	public void StartsPausedAndMuted() => OnBoth((scene, _, sink) =>
	{
		Assert.True(sink.IsPaused && sink.IsMuted);
		Assert.True(scene.Fake.Live[0].Settings.Paused);
		Assert.Equal(0, scene.Fake.Live[0].Settings.Gain);
		Assert.Equal(Volume.Decibels(-6), sink.Volume);
		scene.Frames(200);
		Assert.False(sink.Empty);
		Assert.Equal(TimeSpan.Zero, sink.Position);
	}, PlaybackSettings.Once with { Paused = true, Muted = true, Volume = Volume.Decibels(-6) });

	[Theory]
	[InlineData(float.NaN, 0)]
	[InlineData(float.PositiveInfinity, 0)]
	[InlineData(-0.5f, 0.5f)]
	public void ADeviceGetsAUsableGain(float volume, float gain) => OnBoth((scene, _, sink) =>
	{
		sink.Volume = Volume.Linear(volume);
		Assert.Equal(gain, scene.Fake.Live[0].Gain);
	});

	[Theory]
	[InlineData(0, 0.01f)]
	[InlineData(-1, 0.01f)]
	[InlineData(float.NaN, 1)]
	[InlineData(1000, 100)]
	[InlineData(float.PositiveInfinity, 100)]
	public void ADeviceGetsAUsableSpeed(float speed, float used)
	{
		OnBoth((scene, _, sink) =>
		{
			sink.Speed = speed;
			Assert.Equal((used, used), (scene.Fake.Live[0].Speed, sink.Speed));
		});
		OnBoth((scene, _, sink) => Assert.Equal((used, used), (scene.Fake.Live[0].Settings.Speed, sink.Speed)), PlaybackSettings.Once with { Speed = speed });
	}

	[Fact]
	public void SeeksInTheRecording() => OnBoth((scene, _, sink) =>
	{
		sink.Speed = 2;
		scene.Frames(10);
		var position = sink.Position;
		Assert.Equal(TimeSpan.FromMilliseconds(210), position);
		Assert.True(sink.TrySeek(sink.Position));
		Assert.Equal(position, sink.Position);
		Assert.True(sink.TrySeek(TimeSpan.FromSeconds(-1)));
		Assert.Equal(TimeSpan.Zero, sink.Position);
		Assert.True(sink.TrySeek(TimeSpan.FromSeconds(9)));
		scene.Frames(2);
		Assert.True(sink.Empty);
		Assert.Equal(TimeSpan.Zero, sink.Position);
	});

	[Fact]
	public void ACopyControlsTheSameSound()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(1);
		scene.Frames(1);
		var copy = scene.Sink(entity);
		copy.Mute();
		copy.Volume = Volume.Linear(0.5f);

		Assert.True(scene.Sink(entity).IsMuted);
		Assert.Equal(Volume.Linear(0.5f), scene.Sink(entity).Volume);
	}

	/// <summary>Two systems may run at the same time, each with a copy of a sink. A device must not get a voice that the other one just gave back.</summary>
	[Fact]
	public void AVoiceIsNotReleasedWhileItIsUsed()
	{
		foreach (var use in new Action<AudioSink>[]
		{
			sink => sink.Volume = Volume.Linear(0.5f), sink => sink.Mute(), sink => sink.Speed = 2, sink => sink.Pause(), sink => sink.TogglePlayback(),
			sink => sink.TrySeek(TimeSpan.Zero), sink => _ = sink.Position, sink => _ = sink.Empty,
		})
		{
			using var scene = new AudioScene();
			var entity = scene.Play(1);
			scene.Frames(1);
			var sink = scene.Sink(entity);
			Thread? other = null;
			var calls = 0;
			scene.Fake.During = _ =>
			{
				if (other is null)
				{
					other = new Thread(sink.Stop);
					other.Start();
					other.Join(50);
				}
				calls++;
				Assert.Single(scene.Fake.Live);
			};
			use(sink);
			other!.Join();
			Assert.True(calls > 0);
			Assert.Empty(scene.Fake.Live);
		}
	}

	[Fact]
	public void TheEmptySinkDoesNothing()
	{
		var sink = default(AudioSink);
		sink.Pause();
		sink.Stop();
		Assert.True(sink.Empty);
		Assert.True(default(SpatialAudioSink).Empty);
	}
}
