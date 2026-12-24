using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;
using static SDL.SDL3_mixer;

namespace TinyEcs.Bevy.Audio.Sdl;

/// <summary>
/// An <see cref="AudioDevice"/> on SDL_mixer 3. Plays WAV, MP3, OGG (Vorbis and Opus), FLAC and some rarer formats, decoded while they play.
/// </summary>
public sealed unsafe class SdlAudioDevice : AudioDevice
{
	/// <summary>
	/// In frames. SDL_mixer fills at least one frame of the output at a time, of up to 8 channels, and loops for ever when a round has fewer samples:
	/// it holds the lock that every other call waits for. What is shorter is played once.
	/// </summary>
	private const int ShortestLoop = 8;

	private readonly MIX_Mixer* _mixer;
	// Not heard: it tells whether a loop has enough in it.
	private readonly MIX_Mixer* _probe;
	private readonly SDL_PropertiesID _options;
	// The clip of every sound without a sample. SDL_mixer has none that is empty.
	private readonly MIX_Audio* _empty;
	private bool _disposed;

	private SdlAudioDevice(MIX_Mixer* mixer)
	{
		_mixer = mixer;
		var spec = new SDL_AudioSpec { format = SDL_AUDIO_F32, channels = 2, freq = 48_000 };
		_probe = MIX_CreateMixer(&spec);
		_options = SDL_CreateProperties();
		_empty = LoadSamples([0], spec with { channels = 1 });
		if (_probe == null || _options == 0 || _empty == null)
			throw new InvalidOperationException($"SDL_mixer could not start: {SDL_GetError()}");
	}

	/// <summary>
	/// Opens the default output of the system, and follows it when the user chooses another. When there is none, sounds run silently and in time.
	/// Call it on the main thread.
	/// </summary>
	/// <param name="problem">Why there is no output; null when there is one.</param>
	/// <exception cref="InvalidOperationException">SDL could not even do without an output.</exception>
	public static SdlAudioDevice Open(out string? problem)
	{
		if (TryOpen(out problem) is { } device)
			return device;

		var driver = SDL_GetHint(SDL_HINT_AUDIO_DRIVER);
		SDL_SetHintWithPriority(SDL_HINT_AUDIO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_OVERRIDE);
		try
		{
			return TryOpen(out var worse) ?? throw new InvalidOperationException($"SDL could not start audio: {problem}. Nor could it without an output: {worse}");
		}
		finally
		{
			SDL_ResetHint(SDL_HINT_AUDIO_DRIVER); // to that of the environment, if any
			if (driver is not null && SDL_GetHint(SDL_HINT_AUDIO_DRIVER) != driver)
				SDL_SetHint(SDL_HINT_AUDIO_DRIVER, driver);
		}
	}

	/// <summary>One that makes no sound: <see cref="Generate"/> gives what would be heard.</summary>
	internal static SdlAudioDevice InMemory(int sampleRate, int channels = 2)
		=> TryOpen(out var problem, sampleRate, channels) ?? throw new InvalidOperationException(problem);

	internal static IEnumerable<string?> Decoders()
	{
		for (var i = 0; i < MIX_GetNumAudioDecoders(); i++)
			yield return MIX_GetAudioDecoder(i);
	}

	/// <summary>Mixes the next samples of a device in memory.</summary>
	internal void Generate(Span<float> stereo)
	{
		fixed (float* samples = stereo)
			MIX_Generate(_mixer, (nint)samples, stereo.Length * sizeof(float));
	}

	/// <inheritdoc/>
	public override ClipId CreateClip(AudioSource source)
	{
		MIX_Audio* clip;
		if (source.Channels > 0)
		{
			clip = source.Samples.IsEmpty
				? _empty
				: LoadSamples(source.Samples.Span, new() { format = SDL_AUDIO_F32, channels = source.Channels, freq = source.SampleRate });
		}
		else if (source.Bytes.IsEmpty)
		{
			throw new InvalidOperationException("The file is empty.");
		}
		else
		{
			clip = LoadFile(source.Bytes.Span);
		}
		return clip != null ? new((nint)clip) : throw Failed();
	}

	/// <inheritdoc/>
	public override void ReleaseClip(ClipId clip)
	{
		if ((MIX_Audio*)clip.Value != _empty)
			MIX_DestroyAudio((MIX_Audio*)clip.Value);
	}

	/// <inheritdoc/>
	public override VoiceId Start(ClipId clip, in VoiceSettings settings)
	{
		var audio = (MIX_Audio*)clip.Value;
		var rate = RateOf(audio);
		var start = ToFrames(settings.Start, rate);
		var end = settings.Duration is { } duration ? start + ToFrames(duration, rate) : long.MaxValue;
		// Negative when the format does not tell.
		var length = audio == _empty ? 0 : MIX_GetAudioDuration(audio);
		if (length >= 0)
			end = Math.Min(end, length);

		var track = MIX_CreateTrack(_mixer);
		if (track == null || !MIX_SetTrackAudio(track, audio))
			throw Failed(track);
		var voice = new VoiceId((nint)track);
		SetGain(voice, settings.Gain);
		SetSpeed(voice, settings.Speed);
		if (settings.Ears is { } ears)
			SetEars(voice, ears);
		if (start >= end)
			return voice; // not played: it has ended

		SetOption(MIX_PROP_PLAY_START_FRAME_NUMBER, start);
		SetOption(MIX_PROP_PLAY_LOOP_START_FRAME_NUMBER, start);
		SetOption(MIX_PROP_PLAY_MAX_FRAME_NUMBER, end == long.MaxValue ? -1 : end);
		SetOption(MIX_PROP_PLAY_LOOPS_NUMBER, 0);
		if (settings.Loop && end - start >= ShortestLoop && CanLoop(audio, start))
			SetOption(MIX_PROP_PLAY_LOOPS_NUMBER, -1);
		MIX_LockMixer(_mixer);
		var played = MIX_PlayTrack(track, _options);
		if (settings.Paused)
			MIX_PauseTrack(track);
		MIX_UnlockMixer(_mixer);
		if (played)
			return voice;
		if (InLastMoment(start, length, rate))
			return voice;
		throw Failed(track);
	}

	/// <inheritdoc/>
	public override void Release(VoiceId voice) => MIX_DestroyTrack(Track(voice));

	/// <inheritdoc/>
	public override void SetGain(VoiceId voice, float gain) => MIX_SetTrackGain(Track(voice), gain);

	/// <inheritdoc/>
	public override void SetEars(VoiceId voice, EarGains gains)
	{
		var stereo = new MIX_StereoGains { left = gains.Left, right = gains.Right };
		MIX_SetTrackStereo(Track(voice), &stereo);
	}

	/// <inheritdoc/>
	public override void SetSpeed(VoiceId voice, float speed) => MIX_SetTrackFrequencyRatio(Track(voice), speed);

	/// <inheritdoc/>
	public override void SetPaused(VoiceId voice, bool paused)
	{
		if (paused)
			MIX_PauseTrack(Track(voice));
		else
			MIX_ResumeTrack(Track(voice));
	}

	/// <inheritdoc/>
	public override bool TrySeek(VoiceId voice, TimeSpan position)
	{
		var audio = MIX_GetTrackAudio(Track(voice));
		var rate = RateOf(audio);
		var frame = ToFrames(position, rate);
		var length = MIX_GetAudioDuration(audio);
		if (length > 0)
			frame = Math.Min(frame, length - 1); // no format goes past its end
		return MIX_SetTrackPlaybackPosition(Track(voice), frame)
			|| InLastMoment(frame, length, rate) && MIX_SetTrackPlaybackPosition(Track(voice), Math.Max(0, length - rate / 10));
	}

	/// <inheritdoc/>
	public override TimeSpan GetPosition(VoiceId voice)
		=> TimeSpan.FromSeconds((double)Math.Max(0, MIX_GetTrackPlaybackPosition(Track(voice))) / RateOf(MIX_GetTrackAudio(Track(voice))));

	/// <inheritdoc/>
	public override bool HasEnded(VoiceId voice) => !MIX_TrackPlaying(Track(voice)) && !MIX_TrackPaused(Track(voice));

	/// <inheritdoc/>
	public override void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		MIX_DestroyMixer(_mixer);
		MIX_DestroyMixer(_probe);
		MIX_DestroyAudio(_empty);
		SDL_DestroyProperties(_options);
		MIX_Quit();
	}

	private static MIX_Track* Track(VoiceId voice) => (MIX_Track*)voice.Value;

	private static SdlAudioDevice? TryOpen(out string? problem, int inMemoryRate = 0, int channels = 2)
	{
		problem = null;
		// SDL first: on Linux SDL_mixer asks for libSDL3.so.0, which is found only when SDL is loaded, as its file is called libSDL3.so.
		_ = SDL_GetVersion();
		if (MIX_Init())
		{
			var spec = new SDL_AudioSpec { format = SDL_AUDIO_F32, channels = channels, freq = inMemoryRate };
			var mixer = inMemoryRate > 0 ? MIX_CreateMixer(&spec) : MIX_CreateMixerDevice(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, null);
			if (mixer != null)
				return new(mixer);
			problem = SDL_GetError();
			MIX_Quit();
			return null;
		}
		problem = SDL_GetError();
		return null;
	}

	private MIX_Audio* LoadSamples(ReadOnlySpan<float> samples, SDL_AudioSpec spec)
	{
		fixed (float* data = samples)
			return MIX_LoadRawAudio(_mixer, (nint)data, (nuint)samples.Length * sizeof(float), &spec);
	}

	private MIX_Audio* LoadFile(ReadOnlySpan<byte> bytes)
	{
		var options = SDL_CreateProperties();
		fixed (byte* data = bytes)
		{
			SDL_SetPointerProperty(options, MIX_PROP_AUDIO_LOAD_IOSTREAM_POINTER, (nint)SDL_IOFromConstMem((nint)data, (nuint)bytes.Length));
			SDL_SetBooleanProperty(options, MIX_PROP_AUDIO_LOAD_CLOSEIO_BOOLEAN, true);
			SDL_SetPointerProperty(options, MIX_PROP_AUDIO_LOAD_PREFERRED_MIXER_POINTER, (nint)_mixer);
			// Loops that the file itself asks for: PlaybackMode says what is repeated.
			SDL_SetBooleanProperty(options, MIX_PROP_AUDIO_LOAD_IGNORE_LOOPS_BOOLEAN, true);
			// The other FLAC decoder of SDL_mixer, which it prefers, leaves out the last block: up to a tenth of a second.
			if (bytes.StartsWith("fLaC"u8))
				SDL_SetStringProperty(options, MIX_PROP_AUDIO_DECODER_STRING, "DRFLAC"u8);
			var audio = MIX_LoadAudioWithProperties(options);
			SDL_DestroyProperties(options);
			return audio;
		}
	}

	/// <summary>
	/// Whether there is enough for a loop from a place on; the options say which. It is tried, as what a file says about its length may be wrong.
	/// </summary>
	private bool CanLoop(MIX_Audio* audio, long start)
	{
		var track = MIX_CreateTrack(_probe);
		var samples = stackalloc float[128];
		var found = false;
		if (track != null && MIX_SetTrackAudio(track, audio) && MIX_PlayTrack(track, _options))
			while (!found && MIX_TrackPlaying(track) && MIX_Generate(_probe, (nint)samples, 128 * sizeof(float)) >= 0)
				found = MIX_GetTrackPlaybackPosition(track) >= start + ShortestLoop;
		MIX_DestroyTrack(track);
		return found;
	}

	// Not with the overload for text, which allocates.
	private void SetOption(ReadOnlySpan<byte> name, long value)
	{
		fixed (byte* text = name)
			SDL_SetNumberProperty(_options, text, value);
	}

	// An MP3 cannot be entered in its last two blocks, which are less than a tenth of a second.
	private static bool InLastMoment(long frame, long length, int rate) => length > 0 && frame > length - rate / 10;

	private static int RateOf(MIX_Audio* audio)
	{
		SDL_AudioSpec spec;
		return MIX_GetAudioFormat(audio, &spec) ? spec.freq : 1;
	}

	private static long ToFrames(TimeSpan time, int rate) => (long)Math.Round(time.TotalSeconds * rate);

	private static InvalidOperationException Failed(MIX_Track* track = null)
	{
		var error = new InvalidOperationException(SDL_GetError());
		if (track != null)
			MIX_DestroyTrack(track);
		return error;
	}
}
