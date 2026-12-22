namespace TinyEcs.Bevy.Audio;

/// <summary>Names a clip of an <see cref="AudioDevice"/>. The default value is none.</summary>
/// <param name="Value">What it is to the device.</param>
public readonly record struct ClipId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it names one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>Names a voice of an <see cref="AudioDevice"/>. The default value is none.</summary>
/// <param name="Value">What it is to the device.</param>
public readonly record struct VoiceId(nint Value)
{
	/// <summary>Whether it is none.</summary>
	public bool IsNull => Value == 0;
	/// <summary>Whether it names one.</summary>
	public bool IsNotNull => Value != 0;
}

/// <summary>What the sound is multiplied by on its way to each ear, on top of the gain.</summary>
/// <param name="Left">From 0 to 1.</param>
/// <param name="Right">From 0 to 1.</param>
public readonly record struct EarGains(float Left, float Right);

/// <summary>How a voice starts. Times are places in the recording, never negative.</summary>
public readonly record struct VoiceSettings()
{
	/// <summary>Repeats the part from <see cref="Start"/> on, of the length of <see cref="Duration"/>, until released.</summary>
	public bool Loop { get; init; }
	/// <summary>Where it starts.</summary>
	public TimeSpan Start { get; init; }
	/// <summary>How much of the recording is played at most; none for all.</summary>
	public TimeSpan? Duration { get; init; }
	/// <summary>As in <see cref="AudioDevice.SetGain"/>.</summary>
	public float Gain { get; init; } = 1;
	/// <summary>As in <see cref="AudioDevice.SetEars"/>; none for a sound without a place, whose channels go out as they are.</summary>
	public EarGains? Ears { get; init; }
	/// <summary>As in <see cref="AudioDevice.SetSpeed"/>.</summary>
	public float Speed { get; init; } = 1;
	/// <summary>It makes no sound, and stays at <see cref="Start"/>, until <see cref="AudioDevice.SetPaused"/>.</summary>
	public bool Paused { get; init; }
}

/// <summary>
/// What makes sounds audible: the interface between this project, which knows no sound library, and one that does. All that components, sinks and
/// the systems of <see cref="AudioPlugin"/> do is written on top of it.
/// <para><b>An implementation promises:</b></para>
/// <list type="bullet">
/// <item>Gain, ears and speed count from the first sample of a voice, and one that starts paused makes no sound.</item>
/// <item>A part of a clip with nothing in it ends at once, also in a loop: a start at or past the end, a <see cref="VoiceSettings.Duration"/> of zero, an empty clip.</item>
/// <item><see cref="Release(VoiceId)"/>, the setters and the getters may be called from any thread; one call at a time.</item>
/// <item>Without a sound card, and when it goes away, voices run all the same, silently and in time, so that they end. Whoever opens the device tells the user, once.</item>
/// <item>Nothing but <see cref="CreateClip"/> allocates managed memory once warm.</item>
/// </list>
/// <para><b>The caller promises:</b></para>
/// <list type="bullet">
/// <item>No call has an id that is none or was released, and none comes after <see cref="IDisposable.Dispose"/>, before which all clips are released.</item>
/// <item>Gains are finite and not negative, speeds are from 0.01 to 100, times are not negative.</item>
/// <item><see cref="SetEars"/> is only for a voice that started with <see cref="VoiceSettings.Ears"/>.</item>
/// <item><see cref="CreateClip"/>, <see cref="ReleaseClip"/>, <see cref="Start"/> and <see cref="IDisposable.Dispose"/> come from the thread that updates the app.</item>
/// </list>
/// </summary>
public abstract class AudioDevice : IDisposable
{
	/// <summary>Takes a sound over, to be played any number of times. Long ones are better decoded while they play.</summary>
	/// <exception cref="Exception">It cannot be played; the message says why. Which file formats can be is up to the implementation.</exception>
	public abstract ClipId CreateClip(AudioSource source);

	/// <summary>Frees a clip. Voices that play it go on.</summary>
	public abstract void ReleaseClip(ClipId clip);

	/// <summary>Starts a voice.</summary>
	/// <exception cref="Exception">
	/// It cannot be started so, or there are too many voices; the message says why. For the entity the sound has ended then. The clip is kept, and used again.
	/// </exception>
	public abstract VoiceId Start(ClipId clip, in VoiceSettings settings);

	/// <summary>Ends a voice, when it has not ended by itself, and frees it.</summary>
	public abstract void Release(VoiceId voice);

	/// <summary>Sets the factor for the samples: 1 leaves them as they are.</summary>
	public abstract void SetGain(VoiceId voice, float gain);

	/// <summary>Sets the factors for each ear.</summary>
	public abstract void SetEars(VoiceId voice, EarGains gains);

	/// <summary>Sets how fast it plays, and with that its pitch: 1 is as recorded.</summary>
	public abstract void SetSpeed(VoiceId voice, float speed);

	/// <summary>Holds a voice where it is, or lets it go on.</summary>
	public abstract void SetPaused(VoiceId voice, bool paused);

	/// <summary>Goes to a place in the recording, or to its end when that is before. False when the format does not allow it. Past the end of
	/// <see cref="VoiceSettings.Duration"/> is an end too: a loop goes on from its start.</summary>
	public abstract bool TrySeek(VoiceId voice, TimeSpan position);

	/// <summary>The place in the recording that is played. It is not asked for a voice that has ended.</summary>
	public abstract TimeSpan GetPosition(VoiceId voice);

	/// <summary>Whether a voice came to its end by itself. A paused one has not.</summary>
	public abstract bool HasEnded(VoiceId voice);

	/// <summary>Ends all voices, and closes the output.</summary>
	public abstract void Dispose();
}
