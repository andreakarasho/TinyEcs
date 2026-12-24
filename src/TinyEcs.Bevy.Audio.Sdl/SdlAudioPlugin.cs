namespace TinyEcs.Bevy.Audio.Sdl;

/// <summary>
/// Plays sounds through SDL_mixer: opens the default output of the system, and adds <see cref="AudioPlugin"/> with it. It needs no window. Add it on the main
/// thread. <see cref="AudioOutput.Dispose"/> closes the output. In an app that has an <see cref="AudioPlugin"/> it opens none and does nothing.
/// <para>Without a sound card, sounds run silently and in time, and that is reported once with <see cref="App.ReportError"/>.</para>
/// </summary>
public struct SdlAudioPlugin : IPlugin
{
	/// <summary>As <see cref="AudioPlugin.GlobalVolume"/>.</summary>
	public Volume? GlobalVolume;

	/// <summary>As <see cref="AudioPlugin.DefaultSpatialScale"/>.</summary>
	public SpatialScale? DefaultSpatialScale;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		if (app.IsPluginAdded<AudioPlugin>())
			return;
		var device = SdlAudioDevice.Open(out var problem);
		app.AddPlugin(new AudioPlugin { Device = device, GlobalVolume = GlobalVolume, DefaultSpatialScale = DefaultSpatialScale });
		if (problem is not null)
			app.ReportError("Audio", new InvalidOperationException($"No sound is heard, because no output could be opened: {problem}"));
	}
}
