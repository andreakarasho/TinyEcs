namespace TinyEcs.Bevy.Audio;

/// <summary>What happens when a sound ends.</summary>
public enum PlaybackMode : byte
{
	/// <summary>Nothing. To hear it again, remove the sink from the entity.</summary>
	Once,
	/// <summary>It starts again, for ever.</summary>
	Loop,
	/// <summary>The entity is despawned, with its children.</summary>
	Despawn,
	/// <summary><see cref="AudioPlayer"/>, <see cref="PlaybackSettings"/> and the sink are removed from the entity.</summary>
	Remove,
}

/// <summary>
/// Component: how the sound of an <see cref="AudioPlayer"/> starts. An entity without it gets <see cref="Once"/>. What is changed
/// here later does not count for a sound that plays: use its <see cref="AudioSink"/> or <see cref="SpatialAudioSink"/>.
/// </summary>
public struct PlaybackSettings
{
	/// <summary>What happens at the end. <see cref="PlaybackMode.Once"/> by default.</summary>
	public PlaybackMode Mode;
	/// <summary>1 by default. It is multiplied by the <see cref="GlobalVolume"/>.</summary>
	public Volume Volume;
	/// <summary>1 by default; 2 is twice as fast, and an octave higher.</summary>
	public float Speed;
	/// <summary>Starts paused, to be heard later.</summary>
	public bool Paused;
	/// <summary>Starts muted, with the <see cref="Volume"/> it has when unmuted.</summary>
	public bool Muted;
	/// <summary>
	/// The sound comes from where the entity is, for the ears of the <see cref="SpatialListener"/>. It is louder on the side it comes from, and quieter
	/// with the distance; there is no more to it.
	/// </summary>
	public bool Spatial;
	/// <summary>What each ear gets of a sound without a place, as for one that you place yourself; none for its channels as they are. <see cref="Spatial"/> ones find their own.</summary>
	public EarGains? Ears;
	/// <summary>What places are multiplied by for this sound, in place of the <see cref="DefaultSpatialScale"/>.</summary>
	public SpatialScale? SpatialScale;
	/// <summary>Where in the recording it starts, and each round of a loop too.</summary>
	public TimeSpan? StartPosition;
	/// <summary>How much of the recording is played, at most, and in each round of a loop.</summary>
	public TimeSpan? Duration;

	/// <summary>The defaults, as <see cref="Once"/>.</summary>
	public PlaybackSettings()
	{
		Volume = Volume.Linear(1);
		Speed = 1;
	}

	/// <summary>Plays it once.</summary>
	public static PlaybackSettings Once => new();
	/// <summary>Plays it again and again.</summary>
	public static PlaybackSettings Loop => new() { Mode = PlaybackMode.Loop };
	/// <summary>Plays it once, then despawns the entity.</summary>
	public static PlaybackSettings Despawn => new() { Mode = PlaybackMode.Despawn };
	/// <summary>Plays it once, then removes the components of audio from the entity.</summary>
	public static PlaybackSettings Remove => new() { Mode = PlaybackMode.Remove };
}

/// <summary>
/// Component: plays a sound, as soon as its asset is there. The entity then gets an <see cref="AudioSink"/>, or a <see cref="SpatialAudioSink"/>, to
/// control it with. <see cref="PlaybackSettings"/> say how it starts and what happens at its end.
/// </summary>
/// <param name="source">What to play.</param>
public struct AudioPlayer(Handle<AudioSource> source)
{
	/// <summary>What to play. Another one put here is played after the sink was removed.</summary>
	public Handle<AudioSource> Source = source;
}
