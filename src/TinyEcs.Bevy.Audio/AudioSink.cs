namespace TinyEcs.Bevy.Audio;

/// <summary>Controls a sound that plays. When the sound is gone, setting something does nothing.</summary>
public interface IAudioSinkPlayback
{
	/// <summary>
	/// The volume, also while muted. It starts as that of the settings times the <see cref="GlobalVolume"/>, which does not count when it is set here.
	/// </summary>
	Volume Volume { get; set; }

	/// <summary>How fast it plays, and with that its pitch: from 0.01 to 100, 1 is as recorded.</summary>
	float Speed { get; set; }

	/// <summary>Whether it is paused.</summary>
	bool IsPaused { get; }

	/// <summary>Whether it is muted.</summary>
	bool IsMuted { get; }

	/// <summary>Whether there is nothing left to play: it came to its end, was stopped, or is gone.</summary>
	bool Empty { get; }

	/// <summary>The place in the recording that is played; zero when <see cref="Empty"/>.</summary>
	TimeSpan Position { get; }

	/// <summary>Lets it go on after <see cref="Pause"/>.</summary>
	void Play();

	/// <summary>Holds it where it is.</summary>
	void Pause();

	/// <summary>Pauses it, or lets it go on.</summary>
	void TogglePlayback();

	/// <summary>Ends it for good. What the <see cref="PlaybackMode"/> says about the end follows.</summary>
	void Stop();

	/// <summary>Makes it silent. It plays on, and keeps its <see cref="Volume"/>.</summary>
	void Mute();

	/// <summary>Makes it audible again.</summary>
	void Unmute();

	/// <summary>Mutes or unmutes it.</summary>
	void ToggleMute();

	/// <summary>Goes to a place in the recording. False when it is <see cref="Empty"/>, or its format does not allow it.</summary>
	bool TrySeek(TimeSpan position);
}

/// <summary>
/// Component: controls the sound of an <see cref="AudioPlayer"/>. It is there from the frame after the one the sound started in. A copy controls the same
/// sound. Remove it to start the sound anew.
/// </summary>
public readonly struct AudioSink : IAudioSinkPlayback
{
	private readonly AudioOutput? _output;
	private readonly int _index;
	private readonly uint _generation;

	internal AudioSink(AudioOutput output, int index, uint generation) => (_output, _index, _generation) = (output, index, generation);

	private bool Exists => _output is not null && _output.Names(_index, _generation);

	private bool Plays => Exists && _output![_index].Voice.IsNotNull;

	/// <inheritdoc/>
	public Volume Volume
	{
		get
		{
			using var held = Hold();
			return Exists ? _output![_index].Volume : Volume.Silent;
		}
		set
		{
			using var held = Hold();
			if (!Exists)
				return;
			_output![_index].Volume = value;
			ApplyGain();
		}
	}

	/// <inheritdoc/>
	public float Speed
	{
		get
		{
			using var held = Hold();
			return Exists ? _output![_index].Speed : 1;
		}
		set
		{
			using var held = Hold();
			if (!Exists)
				return;
			ref var slot = ref _output![_index];
			slot.Speed = AudioOutput.UsableSpeed(value);
			if (slot.Voice.IsNotNull)
				_output.Device.SetSpeed(slot.Voice, slot.Speed);
		}
	}

	/// <inheritdoc/>
	public bool IsPaused
	{
		get
		{
			using var held = Hold();
			return Exists && _output![_index].Paused;
		}
	}

	/// <inheritdoc/>
	public bool IsMuted
	{
		get
		{
			using var held = Hold();
			return Exists && _output![_index].Muted;
		}
	}

	/// <inheritdoc/>
	public bool Empty
	{
		get
		{
			using var held = Hold();
			return !Plays || _output!.Device.HasEnded(_output[_index].Voice);
		}
	}

	/// <inheritdoc/>
	public TimeSpan Position
	{
		get
		{
			using var held = Hold();
			return Empty ? TimeSpan.Zero : _output!.Device.GetPosition(_output[_index].Voice);
		}
	}

	/// <inheritdoc/>
	public void Play() => SetPaused(false);

	/// <inheritdoc/>
	public void Pause() => SetPaused(true);

	/// <inheritdoc/>
	public void TogglePlayback()
	{
		using var held = Hold();
		SetPaused(!IsPaused);
	}

	/// <inheritdoc/>
	public void Stop()
	{
		using var held = Hold();
		if (!Plays)
			return;
		ref var slot = ref _output![_index];
		_output.Device.Release(slot.Voice);
		slot.Voice = default;
	}

	/// <inheritdoc/>
	public void Mute() => SetMuted(true);

	/// <inheritdoc/>
	public void Unmute() => SetMuted(false);

	/// <inheritdoc/>
	public void ToggleMute()
	{
		using var held = Hold();
		SetMuted(!IsMuted);
	}

	/// <inheritdoc/>
	public bool TrySeek(TimeSpan position)
	{
		using var held = Hold();
		return !Empty && _output!.Device.TrySeek(_output[_index].Voice, AudioOutput.NotNegative(position));
	}

	internal bool Names(AudioOutput output, int index, uint generation) => _output == output && _index == index && _generation == generation;

	private Lock.Scope Hold() => _output is null ? default : _output.Gate.EnterScope();

	private void SetPaused(bool paused)
	{
		using var held = Hold();
		if (!Exists)
			return;
		ref var slot = ref _output![_index];
		slot.Paused = paused;
		if (slot.Voice.IsNotNull)
			_output.Device.SetPaused(slot.Voice, paused);
	}

	private void SetMuted(bool muted)
	{
		using var held = Hold();
		if (!Exists)
			return;
		_output![_index].Muted = muted;
		ApplyGain();
	}

	private void ApplyGain()
	{
		if (Plays)
			_output!.Device.SetGain(_output[_index].Voice, _output[_index].Gain);
	}
}

/// <summary>Component: as <see cref="AudioSink"/>, for a sound with <see cref="PlaybackSettings.Spatial"/>. Where it comes from follows its entity.</summary>
public readonly struct SpatialAudioSink : IAudioSinkPlayback
{
	internal readonly AudioSink Sink;

	internal SpatialAudioSink(AudioSink sink) => Sink = sink;

	/// <inheritdoc/>
	public Volume Volume { get => Sink.Volume; set => Sink.Volume = value; }

	/// <inheritdoc/>
	public float Speed { get => Sink.Speed; set => Sink.Speed = value; }

	/// <inheritdoc/>
	public bool IsPaused => Sink.IsPaused;

	/// <inheritdoc/>
	public bool IsMuted => Sink.IsMuted;

	/// <inheritdoc/>
	public bool Empty => Sink.Empty;

	/// <inheritdoc/>
	public TimeSpan Position => Sink.Position;

	/// <inheritdoc/>
	public void Play() => Sink.Play();

	/// <inheritdoc/>
	public void Pause() => Sink.Pause();

	/// <inheritdoc/>
	public void TogglePlayback() => Sink.TogglePlayback();

	/// <inheritdoc/>
	public void Stop() => Sink.Stop();

	/// <inheritdoc/>
	public void Mute() => Sink.Mute();

	/// <inheritdoc/>
	public void Unmute() => Sink.Unmute();

	/// <inheritdoc/>
	public void ToggleMute() => Sink.ToggleMute();

	/// <inheritdoc/>
	public bool TrySeek(TimeSpan position) => Sink.TrySeek(position);
}
