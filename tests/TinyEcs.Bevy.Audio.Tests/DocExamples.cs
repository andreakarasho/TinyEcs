using TinyEcs.Bevy.Input;

namespace TinyEcs.Bevy.Audio.Tests;

/// <summary>The examples of docs/audio.md, run on the device of the tests. Change them there too.</summary>
public class DocExamples
{
	private struct Music;
	private struct FadeOut { public Volume From; public float Elapsed; }

	private static AudioSource MusicFile() => AudioSource.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "guitar.ogg"));

	private static ulong Only<T>(AudioScene scene) where T : struct
	{
		var found = 0ul;
		foreach (var (entity, _) in scene.World.Query<Data<AudioPlayer>, With<T>>())
		{
			Assert.Equal(0ul, found);
			found = entity.Ref;
		}
		Assert.NotEqual(0ul, found);
		return found;
	}

	[Fact]
	public void QuickStart()
	{
		using var scene = new AudioScene();
		var app = scene.App;
		app.AddSystem((Commands commands, ResMut<Assets<AudioSource>> sounds) =>
		{
			var music = sounds.Value.Add(MusicFile());
			commands.Spawn()
				.Insert(new AudioPlayer(music))
				.Insert(PlaybackSettings.Loop with { Volume = Volume.Linear(0.5f) })
				.Insert(new Music());

			var beep = sounds.Value.Add(AudioSource.FromPitch(440, TimeSpan.FromMilliseconds(200)));
			commands.Spawn().Insert(new AudioPlayer(beep)).Insert(PlaybackSettings.Despawn);
		}).InStage(Stage.Startup).Build();

		scene.Frames(1);
		Assert.Equal([0.5f, 1], scene.Fake.Live.Select(voice => voice.Gain).Order());
		scene.Frames(25);
		Assert.True(Assert.Single(scene.Fake.Live).Settings.Loop);
		Assert.True(scene.IsHeard(Only<Music>(scene)));
	}

	[Fact]
	public void PartOfARecording()
	{
		using var scene = new AudioScene();
		var voices = scene.Add(20);
		scene.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new AudioPlayer(voices)).Insert(PlaybackSettings.Despawn with
			{
				StartPosition = TimeSpan.FromSeconds(12.5),
				Duration = TimeSpan.FromSeconds(2),
				Volume = Volume.Decibels(-6),
			});
		}).InStage(Stage.Startup).Build();
		scene.Frames(1);

		var voice = Assert.Single(scene.Fake.Live);
		Assert.Equal((12.5, 14.5), (voice.Settings.Start.TotalSeconds, voice.End.TotalSeconds));
		Assert.Equal(0.501f, voice.Gain, 0.001f);
	}

	[Fact]
	public void AKeyPausesTheMusic()
	{
		using var scene = new AudioScene();
		var app = scene.App;
		app.AddResource(new KeyboardInput());
		app.AddSystem((Query<Data<AudioSink>, With<Music>> music) =>
		{
			foreach (var (_, sink) in music)
				sink.Ref.TogglePlayback();
		}).InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.P)).Build();
		var entity = scene.Play(1, PlaybackSettings.Loop);
		scene.World.Set(entity, new Music());
		scene.Frames(2);
		Assert.False(scene.Sink(entity).IsPaused);

		app.GetResource<KeyboardInput>().SetSnapshot([KeyCode.P]);
		app.GetResource<KeyboardInput>().Update(16);
		scene.Frames(1);
		Assert.True(scene.Sink(entity).IsPaused);
	}

	[Fact]
	public void Fade()
	{
		using var scene = new AudioScene();
		var app = scene.App;
		app.AddResource(new Time { Frame = 0.5f });
		app.AddSystem((Commands commands, Query<Data<AudioSink, FadeOut>> fading, Res<Time> time) =>
		{
			foreach (var (entity, sink, fade) in fading)
			{
				fade.Ref.Elapsed += time.Value.Frame;
				sink.Ref.Volume = fade.Ref.From.FadeTowards(Volume.Silent, fade.Ref.Elapsed / 2);
				if (fade.Ref.Elapsed >= 2)
					commands.Entity(entity.Ref).Despawn();
			}
		}).InStage(Stage.Update).Build();
		var entity = scene.Play(1, PlaybackSettings.Loop);
		scene.World.Set(entity, new FadeOut { From = Volume.Linear(0.8f) });

		scene.Frames(3);
		Assert.Equal(0.4f, scene.Fake.Live[0].Gain, 1e-5f);
		scene.Frames(3);
		Assert.False(scene.World.Exists(entity));
		Assert.Empty(scene.Fake.Live);
	}

	[Fact]
	public void SoundsWithAPlace()
	{
		using var scene = new AudioScene();
		var engine = scene.Add(1);
		scene.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new SpatialListener()).Insert(new Transform());   // or on your camera

			commands.Spawn()
				.Insert(new AudioPlayer(engine))
				.Insert(PlaybackSettings.Loop with { Spatial = true, SpatialScale = SpatialScale.New(0.1f) })
				.Insert(new Transform { Translation = new(20, 0, 0) });
		}).InStage(Stage.Startup).Build();
		scene.Frames(1);

		var ears = Assert.Single(scene.Fake.Live).Ears!.Value;
		Assert.True(ears.Right > 0.2f && ears.Right > ears.Left && ears.Left > 0.05f, ears.ToString());
		Assert.Empty(scene.Reports);
	}

	[Fact]
	public void ADeviceOfYourOwn()
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new AudioPlugin { Device = new FakeAudioDevice() });
		Assert.IsType<FakeAudioDevice>(app.GetResource<AudioOutput>().Device);
	}

	[Fact]
	public void DefaultSettingsAreSilent()
		=> Assert.Equal(Volume.Silent, default(PlaybackSettings).Volume);
}
