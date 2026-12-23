namespace TinyEcs.Bevy.Audio.Tests;

public class PlaybackTests
{
	private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

	[Fact]
	public void ASoundStartsInTheFrameItIsSpawned()
	{
		using var scene = new AudioScene();
		var source = scene.Add(1);
		var spawned = false;
		scene.App.AddSystem((Commands commands) =>
		{
			if (!spawned)
				commands.Spawn().Insert(new AudioPlayer(source));
			spawned = true;
		}).InStage(Stage.Update).Build();
		var sinks = 0;
		scene.App.AddSystem((Query<Data<AudioSink, PlaybackSettings>> playing) => sinks = playing.Count()).InStage(Stage.Update).Build();

		scene.App.Update();
		Assert.Single(scene.Fake.Live);
		scene.App.Update();
		Assert.Equal(1, sinks);
		Assert.Equal(1, scene.Fake.VoicesStarted);
	}

	[Fact]
	public void TheGlobalVolumeCountsAtTheStart()
	{
		using var scene = new AudioScene(globalVolume: Volume.Linear(0.5f));
		var settings = PlaybackSettings.Once with { Volume = Volume.Linear(0.5f) };
		var first = scene.Play(1, settings);
		scene.Frames(1);
		scene.App.GetResourceRef<GlobalVolume>().Volume = Volume.Linear(1);
		scene.Play(1, settings);
		scene.Frames(1);

		Assert.Equal([0.25f, 0.5f], scene.Fake.Live.Select(v => v.Gain));
		Assert.Equal(Volume.Linear(0.25f), scene.Sink(first).Volume);
	}

	// As one that is panned by hand: whatever the caller gives, the device gets what it may.
	[Fact]
	public void EarsOfASoundWithoutAPlaceAreTheOnesGiven()
	{
		using var scene = new AudioScene();
		scene.Play(1, PlaybackSettings.Once with { Ears = new(0.25f, 1) });
		scene.Play(1, PlaybackSettings.Once with { Ears = new(-1, float.NaN) });
		scene.Play(1);
		scene.Frames(2);

		Assert.Equal([new EarGains(0.25f, 1), new EarGains(0, 1), null], scene.Fake.Live.Select(v => v.Ears));
	}

	[Fact]
	public void OnceLeavesTheSink()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(0.1);
		scene.Frames(5);
		Assert.False(scene.Sink(entity).Empty);
		scene.Frames(15);

		Assert.True(scene.Sink(entity).Empty);
		Assert.Empty(scene.Fake.Live);
		Assert.Equal(1, scene.Fake.VoicesStarted);
	}

	[Fact]
	public void ALoopGoesOn()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(0.1, PlaybackSettings.Loop);
		scene.Frames(105);

		Assert.False(scene.Sink(entity).Empty);
		Assert.Equal(1, scene.Fake.VoicesStarted);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void DespawnTakesTheEntityAndItsChildren(bool stopped)
	{
		using var scene = new AudioScene();
		var entity = scene.Play(0.1, PlaybackSettings.Despawn);
		var child = scene.World.Entity();
		scene.World.Entity(entity).AddChild(child);
		scene.Frames(5);
		Assert.True(scene.World.Exists(entity));
		if (stopped)
			scene.Sink(entity).Stop();
		scene.Frames(stopped ? 1 : 10);

		Assert.False(scene.World.Exists(entity));
		Assert.False(scene.World.Exists(child));
		scene.Frames(1);
		Assert.Equal(0, scene.App.GetResource<AudioOutput>().UsedSlots);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RemoveLeavesTheBareEntity(bool stopped)
	{
		using var scene = new AudioScene();
		var entity = scene.Play(0.1, PlaybackSettings.Remove);
		scene.Frames(5);
		if (stopped)
			scene.Sink(entity).Stop();
		scene.Frames(stopped ? 1 : 10);

		Assert.True(scene.World.Exists(entity));
		Assert.False(scene.World.Has<AudioPlayer>(entity) || scene.World.Has<PlaybackSettings>(entity) || scene.World.Has<AudioSink>(entity));
		scene.Frames(3);
		Assert.Equal(1, scene.Fake.VoicesStarted);
		Assert.Equal(0, scene.App.GetResource<AudioOutput>().UsedSlots);
	}

	[Theory]
	[InlineData(PlaybackMode.Once)]
	[InlineData(PlaybackMode.Loop)]
	public void AStoppedSoundStaysStopped(PlaybackMode mode)
	{
		using var scene = new AudioScene();
		var entity = scene.Play(1, new PlaybackSettings { Mode = mode });
		scene.Frames(3);
		scene.Sink(entity).Stop();

		Assert.True(scene.Sink(entity).Empty);
		Assert.Equal(TimeSpan.Zero, scene.Sink(entity).Position);
		Assert.Empty(scene.Fake.Live);
		scene.Frames(3);
		Assert.Equal(1, scene.Fake.VoicesStarted);
	}

	[Fact]
	public void PlaysAPartOfTheRecording()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(1, PlaybackSettings.Once with { StartPosition = 0.2 * Second, Duration = 0.3 * Second, Speed = 2 });
		scene.Frames(1);
		Assert.Equal((0.2 * Second, 0.3 * Second), (scene.Fake.Live[0].Settings.Start, scene.Fake.Live[0].Settings.Duration!.Value));

		scene.Frames(13);
		Assert.False(scene.Sink(entity).Empty);
		scene.Frames(1);
		Assert.True(scene.Sink(entity).Empty);
	}

	[Theory]
	[InlineData(PlaybackMode.Once)]
	[InlineData(PlaybackMode.Loop)]
	public void NothingToPlayEndsAtOnce(PlaybackMode mode)
	{
		using var scene = new AudioScene();
		var late = scene.Play(1, new PlaybackSettings { Mode = mode, StartPosition = 5 * Second });
		var none = scene.Play(1, new PlaybackSettings { Mode = mode, Duration = TimeSpan.Zero });
		var negative = scene.Play(1, new PlaybackSettings { Mode = mode, StartPosition = -Second, Duration = -Second });
		var empty = scene.Play(0, new PlaybackSettings { Mode = mode });
		scene.Frames(2);

		Assert.All(new[] { late, none, negative, empty }, entity => Assert.True(scene.Sink(entity).Empty));
		Assert.Empty(scene.Reports);
	}

	[Fact]
	public void WaitsForItsAsset()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(default(Handle<AudioSource>));
		scene.Frames(3);
		Assert.False(scene.World.Has<AudioSink>(entity));
		Assert.Empty(scene.Reports);

		scene.World.Get<AudioPlayer>(entity).Source = scene.Add(1);
		scene.Frames(1);
		Assert.Single(scene.Fake.Live);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WhatPlaysOutlivesItsAsset(bool removed)
	{
		using var scene = new AudioScene();
		var source = scene.Add(1);
		var entity = scene.Play(source);
		scene.Frames(2);
		Assert.Single(scene.Fake.Clips);

		if (removed)
			scene.Sources.Remove(source);
		else
			scene.Sources.GetMut(source) = AudioScene.Silence(3);
		scene.Frames(3);
		Assert.True(scene.IsHeard(entity));
		Assert.Empty(scene.Fake.Clips);
		scene.Play(source);
		scene.Frames(2);

		// The changed one is made again for the new player; the removed one is not there.
		Assert.Equal(removed ? 1 : 2, scene.Fake.ClipsMade);
		Assert.Equal(removed ? 1 : 2, scene.Fake.Live.Count);
	}

	[Fact]
	public void AnAssetRemovedAtOnceIsNotPlayed()
	{
		using var scene = new AudioScene();
		var source = scene.Add(1);
		scene.Play(source);
		scene.Sources.Remove(source);
		scene.Frames(3);

		Assert.Equal((0, 0), (scene.Fake.ClipsMade, scene.Fake.VoicesStarted));
		Assert.Empty(scene.Reports);
	}

	[Fact]
	public void ABrokenFileIsReportedOnce()
	{
		using var scene = new AudioScene();
		var source = scene.Sources.Add(AudioSource.FromBytes([1, 2, 3], "broken"));
		var entities = new[] { scene.Play(source), scene.Play(source), scene.Play(source) };
		scene.Frames(10);

		Assert.Equal("Audio: broken cannot be played: no sound in it", Assert.Single(scene.Reports));
		Assert.All(entities, entity => Assert.False(scene.World.Has<AudioSink>(entity)));

		scene.Sources.GetMut(source) = AudioScene.Silence(1);
		scene.Frames(2);
		Assert.All(entities, entity => Assert.True(scene.IsHeard(entity)));
		Assert.Single(scene.Reports);
	}

	[Fact]
	public void AStartThatIsRefusedIsAnEnd()
	{
		using var scene = new AudioScene();
		var source = scene.Sources.Add(AudioSource.FromBytes(new byte[1000], "no start"));
		var late = PlaybackSettings.Once with { StartPosition = 0.5 * Second };
		var once = scene.Play(source, late);
		var despawned = scene.Play(source, late with { Mode = PlaybackMode.Despawn });
		scene.Frames(3);

		Assert.Equal("Audio: no start cannot be played from 00:00:00.5000000: no way to go there", Assert.Single(scene.Reports));
		Assert.True(scene.Sink(once).Empty);
		Assert.False(scene.World.Exists(despawned));

		// The sound itself is good.
		var normal = scene.Play(source);
		scene.Frames(2);
		Assert.True(scene.IsHeard(normal));
		Assert.Equal(1, scene.Fake.ClipsMade);
		Assert.Single(scene.Reports);
	}

	[Fact]
	public void RemovingTheSinkStartsAnew()
	{
		using var scene = new AudioScene();
		var entity = scene.Play(1);
		scene.Frames(50);
		var old = scene.Sink(entity);
		scene.World.Unset<AudioSink>(entity);
		scene.Frames(1);

		Assert.Equal(2, scene.Fake.VoicesStarted);
		Assert.Equal(AudioScene.Tick, Assert.Single(scene.Fake.Live).Position);
		Assert.True(old.Empty);
		Assert.False(scene.Sink(entity).Empty);
	}

	[Fact]
	public void AVoiceGoesWithItsSink()
	{
		using var scene = new AudioScene();
		var despawned = scene.Play(1, PlaybackSettings.Loop);
		var bare = scene.Play(1, PlaybackSettings.Loop);
		var replaced = scene.Play(1, PlaybackSettings.Loop);
		var other = scene.Play(1, PlaybackSettings.Loop);
		scene.Frames(2);
		Assert.Equal(4, scene.Fake.Live.Count);

		scene.World.Delete(despawned);
		scene.World.Unset<AudioPlayer>(bare);
		scene.World.Unset<AudioSink>(bare);
		scene.World.Set(replaced, scene.Sink(other));
		scene.Frames(1);

		Assert.Single(scene.Fake.Live);
		Assert.True(scene.IsHeard(other) && scene.IsHeard(replaced)); // both name the one that is left
		scene.World.Delete(other);
		scene.Frames(1);
		Assert.Empty(scene.Fake.Live);
		Assert.True(scene.Sink(replaced).Empty);
		Assert.Equal(0, scene.App.GetResource<AudioOutput>().UsedSlots);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ALoopDespawnedInTheFrameItStartsIsSilent(bool before)
	{
		using var scene = new AudioScene();
		var entity = scene.Play(1, PlaybackSettings.Loop);
		var system = scene.App.AddSystem((Commands commands) =>
		{
			if (entity != 0)
				commands.Entity(entity).Despawn();
			entity = 0;
		}).InStage(Stage.PostUpdate);
		(before ? system.Before(AudioPlaybackSystems.Set) : system.After(AudioPlaybackSystems.Set)).Build();

		scene.Frames(2);
		Assert.Empty(scene.Fake.Live);
		Assert.Equal(0, scene.App.GetResource<AudioOutput>().UsedSlots);
	}

	[Fact]
	public void AnOldSinkNeverControlsANewSound()
	{
		using var scene = new AudioScene();
		var first = Enumerable.Range(0, 300).Select(_ => scene.Play(0.02)).ToArray();
		scene.Frames(1);
		var old = first.Select(entity => scene.Sink(entity)).ToArray();
		scene.Frames(5);
		Assert.All(old, sink => Assert.True(sink.Empty));
		foreach (var entity in first)
			scene.World.Delete(entity);
		scene.Frames(1);
		for (var i = 0; i < 300; i++)
			scene.Play(1);
		scene.Frames(1);
		Assert.Equal(300, scene.App.GetResource<AudioOutput>().UsedSlots);

		foreach (var sink in old)
			Use(sink);
		Assert.Equal(300, scene.Fake.Live.Count);
		Assert.All(scene.Fake.Live, voice => Assert.Equal((1, 1, false), (voice.Gain, voice.Speed, voice.Paused)));
	}

	[Fact]
	public void NoVoiceIsLeftBehind()
	{
		using var scene = new AudioScene();
		var random = new Random(1);
		var alive = new List<ulong>();
		var sources = new[] { scene.Add(0.03), scene.Add(1), scene.Sources.Add(AudioSource.FromBytes([], "broken")) };
		for (var round = 0; round < 2000; round++)
		{
			alive.RemoveAll(entity => !scene.World.Exists(entity));
			var at = alive.Count == 0 ? 0 : random.Next(alive.Count);
			switch (random.Next(alive.Count == 0 ? 1 : 8))
			{
				case 0 or 1:
					alive.Add(scene.Play(sources[random.Next(3)], new PlaybackSettings { Mode = (PlaybackMode)random.Next(4) }));
					break;
				case 2:
					scene.World.Delete(alive[at]);
					break;
				case 3 when scene.World.Has<AudioSink>(alive[at]):
					scene.World.Unset<AudioSink>(alive[at]);
					break;
				case 4 when scene.World.Has<AudioPlayer>(alive[at]):
					scene.World.Unset<AudioPlayer>(alive[at]);
					break;
				case 5 when scene.World.Has<AudioSink>(alive[at]):
					scene.World.Set(alive[random.Next(alive.Count)], scene.Sink(alive[at]));
					break;
				case 6 when scene.World.Has<AudioSink>(alive[at]):
					scene.Sink(alive[at]).Stop();
					break;
				case 7:
					scene.Frames(1);
					break;
			}
		}

		Assert.True(scene.Fake.VoicesStarted > 200);
		foreach (var entity in alive)
			if (scene.World.Exists(entity))
				scene.World.Delete(entity);
		scene.Frames(2);
		Assert.Empty(scene.Fake.Live);
		Assert.Equal(0, scene.App.GetResource<AudioOutput>().UsedSlots);
	}

	[Fact]
	public void NothingHappensAfterDispose()
	{
		using var scene = new AudioScene();
		var entities = new[] { scene.Play(1), scene.Play(1, PlaybackSettings.Loop), scene.Play(1) };
		scene.Frames(2);
		var output = scene.App.GetResource<AudioOutput>();
		output.Dispose();
		output.Dispose();
		Assert.Equal((1, 0), (scene.Fake.Disposals, scene.Fake.ClipsLeftAtDisposal));

		scene.Play(1);
		scene.Frames(3);
		foreach (var entity in entities)
			Use(scene.Sink(entity));
		Assert.Empty(scene.Fake.Live);
		Assert.Empty(scene.Reports);
	}

	[Fact]
	public void NeedsADevice()
	{
		var thrown = Assert.Throws<InvalidOperationException>(() => new App(new World(), ThreadingMode.Single).AddPlugin(new AudioPlugin()));
		Assert.Contains("SdlAudioPlugin", thrown.Message);
	}

	private static void Use(AudioSink sink)
	{
		Assert.True(sink.Empty);
		sink.Volume = Volume.Linear(0.1f);
		sink.Speed = 3;
		sink.Pause();
		sink.Play();
		sink.TogglePlayback();
		sink.Mute();
		sink.Unmute();
		sink.ToggleMute();
		sink.Stop();
		Assert.False(sink.TrySeek(TimeSpan.Zero));
		Assert.Equal((TimeSpan.Zero, Volume.Silent, false, false), (sink.Position, sink.Volume, sink.IsPaused, sink.IsMuted));
	}
}
