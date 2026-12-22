using SDL;
using TinyEcs.Bevy.Audio.Sdl;

namespace TinyEcs.Bevy.Audio.Tests;

/// <summary>What happens without a sound card. SDL is told to use a driver that there is none of, so nothing is heard.</summary>
public class SdlFallbackTests
{
	[Fact]
	public void WithoutASoundCardSoundsRunSilently()
	{
		var before = SDL3.SDL_GetHint(SDL3.SDL_HINT_AUDIO_DRIVER);
		try
		{
			SDL3.SDL_SetHint(SDL3.SDL_HINT_AUDIO_DRIVER, "none of them"u8);
			var reports = new List<string>();
			var app = new App(new World(), ThreadingMode.Single);
			app.SetErrorHandler((source, error) => reports.Add($"{source}: {error.Message}"));
			app.AddPlugin(new SdlAudioPlugin { GlobalVolume = Volume.Linear(0.5f) });
			using var output = app.GetResource<AudioOutput>();

			Assert.StartsWith("Audio: ", Assert.Single(reports));
			Assert.Equal("none of them", SDL3.SDL_GetHint(SDL3.SDL_HINT_AUDIO_DRIVER));
			Assert.Equal("dummy", SDL3.SDL_GetCurrentAudioDriver());
			Assert.Equal(Volume.Linear(0.5f), app.GetResource<GlobalVolume>().Volume);

			var sound = app.GetResource<Assets<AudioSource>>().Add(AudioSource.FromPitch(440, TimeSpan.FromSeconds(0.1)));
			var entity = app.GetWorld().Entity().Set(new AudioPlayer(sound)).Set(PlaybackSettings.Despawn).ID;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			while (app.GetWorld().Exists(entity) && clock.Elapsed < TimeSpan.FromSeconds(2))
			{
				app.Update();
				Thread.Sleep(5);
			}
			Assert.False(app.GetWorld().Exists(entity));
			Assert.True(clock.Elapsed > TimeSpan.FromSeconds(0.05), $"it ended after {clock.Elapsed}");
			Assert.Single(reports);
		}
		finally
		{
			SDL3.SDL_ResetHint(SDL3.SDL_HINT_AUDIO_DRIVER);
			if (before is not null && SDL3.SDL_GetHint(SDL3.SDL_HINT_AUDIO_DRIVER) != before)
				SDL3.SDL_SetHint(SDL3.SDL_HINT_AUDIO_DRIVER, before);
		}
	}

	[Fact]
	public void AnAppWithAudioKeepsItsDevice()
	{
		using var scene = new AudioScene();
		scene.App.AddPlugin(new SdlAudioPlugin()); // it would open the sound card
		Assert.Same(scene.Fake, scene.App.GetResource<AudioOutput>().Device);
	}
}
