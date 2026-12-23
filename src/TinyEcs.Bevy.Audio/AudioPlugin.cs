namespace TinyEcs.Bevy.Audio;

/// <summary>When sounds start and end.</summary>
public static class AudioPlaybackSystems
{
	/// <summary>
	/// Starts and ends sounds, and hears where they are, in <see cref="Stage.PostUpdate"/> after <see cref="TransformSystems.Propagate"/>.
	/// </summary>
	public static readonly SystemSet Set = new("audio:playback");
}

/// <summary>
/// Plays the sound of every entity with an <see cref="AudioPlayer"/>, on the <see cref="Device"/>. A plugin that opens one, as <c>SdlAudioPlugin</c>, adds this.
/// </summary>
public struct AudioPlugin : IPlugin
{
	/// <summary>What makes sounds audible. It is needed, and the <see cref="AudioOutput"/> disposes it.</summary>
	public AudioDevice? Device;

	/// <summary>The first <see cref="Audio.GlobalVolume"/>; 1 when there is none.</summary>
	public Volume? GlobalVolume;

	/// <summary>The first <see cref="Audio.DefaultSpatialScale"/>; 1 when there is none.</summary>
	public SpatialScale? DefaultSpatialScale;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		if (Device is null)
			throw new InvalidOperationException("AudioPlugin has no Device. Add the plugin that opens one in its place, as SdlAudioPlugin of TinyEcs.Bevy.Audio.Sdl.");

		app.AddPlugin(new TransformPlugin());
		if (!app.HasResource<Assets<AudioSource>>())
			app.AddResource(new Assets<AudioSource>());
		app.AddResource(new AudioOutput(app, Device));
		app.AddResource(new GlobalVolume(GlobalVolume ?? Volume.Linear(1)));
		app.AddResource(new DefaultSpatialScale(DefaultSpatialScale ?? SpatialScale.New(1)));
		app.RequireComponent<SpatialListener, Transform>(static () => new());
		app.RequireComponent<AudioPlayer, PlaybackSettings>(static () => new());

		// Alone: it may enlarge the table that sinks reach into.
		app.AddSystem((Commands commands, Res<AudioOutput> output, ResMut<Assets<AudioSource>> sources, Res<GlobalVolume> volume,
			Query<Data<AudioPlayer>, Filter<Without<AudioSink>, Without<SpatialAudioSink>>> waiting, Query<Data<PlaybackSettings>> settings,
			Query<Data<AudioSink>> sinks, Query<Data<SpatialAudioSink>> spatialSinks,
			Res<DefaultSpatialScale> scale, Query<Data<SpatialListener, GlobalTransform>> listeners, Query<Data<GlobalTransform>> places) =>
		{
			output.Value.Finish(sources.Value, commands, sinks, spatialSinks);
			output.Value.Hear(listeners, scale.Value.Scale, places);
			foreach (var (entity, player) in waiting)
			{
				var chosen = PlaybackSettings.Once;
				if (settings.TryGet(entity.Ref, out var given))
				{
					given.Deconstruct(out Ptr<PlaybackSettings> own);
					chosen = own.Ref;
				}
				if (!output.Value.TryStart(entity.Ref, player.Ref.Source, sources.Value, chosen, volume.Value.Volume, places, out var sink))
					continue;
				if (chosen.Spatial)
					commands.Entity(entity.Ref).Insert(new SpatialAudioSink(sink));
				else
					commands.Entity(entity.Ref).Insert(sink);
			}
		}).InStage(Stage.PostUpdate).InSet(AudioPlaybackSystems.Set).After(TransformSystems.Propagate).SingleThreaded().Build();
	}
}
