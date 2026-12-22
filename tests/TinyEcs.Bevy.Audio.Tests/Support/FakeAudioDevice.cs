namespace TinyEcs.Bevy.Audio.Tests;

/// <summary>
/// A device that makes no sound. Its time passes only in <see cref="Advance"/>, and it notes in <see cref="Mistakes"/> where its callers break
/// their promises to an <see cref="AudioDevice"/>. It decodes nothing: a source of bytes is as many milliseconds long as it has bytes, and one named
/// "broken" is refused; one named "no start" cannot be started from later than its beginning. It uses what every other project can use too, so it is also the example for another implementation: see docs/audio.md.
/// </summary>
public sealed class FakeAudioDevice : AudioDevice
{
	public sealed class Clip
	{
		public required AudioSource Source;
		public TimeSpan Length;
	}

	public sealed class Voice
	{
		public required Clip Clip;
		public VoiceSettings Settings;
		public TimeSpan Position;
		public float Gain, Speed;
		public EarGains? Ears;
		public bool Paused, Ended;

		public TimeSpan End
			=> Settings.Duration is { } duration && Settings.Start + duration < Clip.Length ? Settings.Start + duration : Clip.Length;
	}

	private readonly Dictionary<nint, Clip> _clips = [];
	private readonly Dictionary<nint, Voice> _voices = [];
	private readonly int _thread = Environment.CurrentManagedThreadId;
	private nint _last;

	/// <summary>What callers did wrong.</summary>
	public readonly List<string> Mistakes = [];

	/// <summary>Clips that were made and not released.</summary>
	public IReadOnlyCollection<Clip> Clips => _clips.Values;

	/// <summary>Voices that were started and not released, in this order.</summary>
	public IReadOnlyList<Voice> Live => [.. _voices.OrderBy(v => v.Key).Select(v => v.Value)];

	public int ClipsMade, VoicesStarted, EarsSet, Disposals, ClipsLeftAtDisposal;

	/// <summary>Called inside each call about a voice, with its name.</summary>
	public Action<string>? During;

	/// <summary>Lets time pass for the voices.</summary>
	public void Advance(TimeSpan time)
	{
		foreach (var voice in _voices.Values)
		{
			if (voice.Paused || voice.Ended)
				continue;
			voice.Position += time * voice.Speed;
			if (voice.Position < voice.End)
				continue;
			if (voice.Settings.Loop && voice.End > voice.Settings.Start)
				voice.Position = voice.Settings.Start + new TimeSpan((voice.Position - voice.Settings.Start).Ticks % (voice.End - voice.Settings.Start).Ticks);
			else
				(voice.Position, voice.Ended) = (voice.End, true);
		}
	}

	public override ClipId CreateClip(AudioSource source)
	{
		MainThread(nameof(CreateClip));
		if (source.Name == "broken")
			throw new InvalidDataException("no sound in it");
		ClipsMade++;
		_clips.Add(++_last, new Clip
		{
			Source = source,
			Length = source.Channels == 0
				? TimeSpan.FromMilliseconds(source.Bytes.Length)
				: TimeSpan.FromSeconds((double)source.Samples.Length / source.Channels / source.SampleRate),
		});
		return new(_last);
	}

	public override void ReleaseClip(ClipId clip)
	{
		MainThread(nameof(ReleaseClip));
		if (!_clips.Remove(clip.Value))
			Mistakes.Add($"{nameof(ReleaseClip)} of {clip}");
	}

	public override VoiceId Start(ClipId clip, in VoiceSettings settings)
	{
		MainThread(nameof(Start));
		if (!_clips.TryGetValue(clip.Value, out var played))
			throw new InvalidOperationException($"{nameof(Start)} of {clip}");
		if (played.Source.Name == "no start" && settings.Start > TimeSpan.Zero)
			throw new NotSupportedException("no way to go there");
		CheckGain(settings.Gain);
		CheckSpeed(settings.Speed);
		CheckEars(settings.Ears ?? default);
		if (settings.Start < TimeSpan.Zero || settings.Duration < TimeSpan.Zero)
			Mistakes.Add("a negative time");
		VoicesStarted++;
		var voice = new Voice
		{
			Clip = played, Settings = settings, Position = settings.Start, Gain = settings.Gain, Speed = settings.Speed, Ears = settings.Ears, Paused = settings.Paused,
		};
		voice.Ended = voice.Settings.Start >= voice.End;
		_voices.Add(++_last, voice);
		return new(_last);
	}

	public override void Release(VoiceId voice)
	{
		if (!_voices.Remove(voice.Value))
			Mistakes.Add($"{nameof(Release)} of {voice}");
	}

	public override void SetGain(VoiceId voice, float gain)
	{
		CheckGain(gain);
		Find(voice, nameof(SetGain)).Gain = gain;
	}

	public override void SetEars(VoiceId voice, EarGains gains)
	{
		CheckEars(gains);
		EarsSet++;
		var found = Find(voice, nameof(SetEars));
		if (found.Ears is null)
			Mistakes.Add("ears for a voice without a place");
		found.Ears = gains;
	}

	public override void SetSpeed(VoiceId voice, float speed)
	{
		CheckSpeed(speed);
		Find(voice, nameof(SetSpeed)).Speed = speed;
	}

	public override void SetPaused(VoiceId voice, bool paused) => Find(voice, nameof(SetPaused)).Paused = paused;

	public override bool TrySeek(VoiceId voice, TimeSpan position)
	{
		if (position < TimeSpan.Zero)
			Mistakes.Add("a negative time");
		var found = Find(voice, nameof(TrySeek));
		found.Position = position < found.Clip.Length ? position : found.Clip.Length;
		return true;
	}

	public override TimeSpan GetPosition(VoiceId voice) => Find(voice, nameof(GetPosition)).Position;

	public override bool HasEnded(VoiceId voice) => Find(voice, nameof(HasEnded)).Ended;

	public override void Dispose()
	{
		MainThread(nameof(Dispose));
		Disposals++;
		ClipsLeftAtDisposal += _clips.Count;
		_voices.Clear();
		_clips.Clear();
	}

	private Voice Find(VoiceId voice, string call)
	{
		During?.Invoke(call);
		if (_voices.TryGetValue(voice.Value, out var found))
			return found;
		Mistakes.Add($"{call} of {voice}");
		return new() { Clip = new() { Source = AudioSource.FromBytes([]) } };
	}

	private void MainThread(string call)
	{
		if (Environment.CurrentManagedThreadId != _thread)
			Mistakes.Add($"{call} from another thread");
	}

	private void CheckGain(float gain)
	{
		if (!float.IsFinite(gain) || gain < 0)
			Mistakes.Add($"a gain of {gain}");
	}

	private void CheckSpeed(float speed)
	{
		if (!(speed is >= 0.01f and <= 100))
			Mistakes.Add($"a speed of {speed}");
	}

	private void CheckEars(EarGains gains)
	{
		if (!(gains.Left is >= 0 and <= 1 && gains.Right is >= 0 and <= 1))
			Mistakes.Add($"ears of {gains}");
	}
}
