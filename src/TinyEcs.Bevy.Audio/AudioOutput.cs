namespace TinyEcs.Bevy.Audio;

/// <summary>
/// Resource: the sounds that play, and the <see cref="AudioDevice"/> they play on. Dispose it at the end of the program, from the thread that updates the app.
/// </summary>
public sealed class AudioOutput : IDisposable
{
	/// <summary>One sound. It is in use while its entity has the sink that names it, also when it has ended.</summary>
	internal struct Slot
	{
		public ulong Entity;
		public VoiceId Voice; // none: free, or it has ended
		public uint Generation;
		public Volume Volume;
		public float Speed;
		public PlaybackMode Mode;
		public bool Used, Spatial, Paused, Muted;

		public readonly float Gain => !Muted && Volume.ToLinear() is var gain && float.IsFinite(gain) ? gain : 0;
	}

	private readonly App _app;
	private readonly Stack<int> _free = new();
	// None for a sound that cannot be played, until its asset changes.
	private readonly Dictionary<Handle<AudioSource>, ClipId> _clips = [];
	private readonly List<Handle<AudioSource>> _changed = [], _removed = [];
	private Slot[] _slots = [];
	private int _length;
	private bool _disposed;

	internal AudioOutput(App app, AudioDevice device) => (_app, Device) = (app, device);

	/// <summary>What makes the sounds audible.</summary>
	public AudioDevice Device { get; }

	internal int UsedSlots => _length - _free.Count;

	/// <summary>Ends all sounds, and closes the <see cref="Device"/>. The app can go on: it is silent then.</summary>
	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		Device.Dispose();
	}

	internal bool Names(int index, uint generation) => !_disposed && index < _length && _slots[index].Generation == generation;

	internal ref Slot this[int index] => ref _slots[index];

	/// <summary>Frees what is not needed any more, and does what the settings say about the end of a sound.</summary>
	internal void Finish(Assets<AudioSource> sources, Commands commands, Query<Data<AudioSink>> sinks, Query<Data<SpatialAudioSink>> spatialSinks)
	{
		if (_disposed)
			return;
		sources.DrainChanges(_changed, _removed);
		Forget(_changed);
		Forget(_removed);

		for (var i = 0; i < _length; i++)
		{
			ref var slot = ref _slots[i];
			if (!slot.Used)
				continue;
			var named = slot.Spatial
				? spatialSinks.TryGet(slot.Entity, out var spatial) && Take(spatial).Sink.Names(this, i, slot.Generation)
				: sinks.TryGet(slot.Entity, out var plain) && Take(plain).Names(this, i, slot.Generation);
			if (slot.Voice.IsNotNull && (!named || Device.HasEnded(slot.Voice)))
			{
				Device.Release(slot.Voice);
				slot.Voice = default;
			}
			if (named && (slot.Voice.IsNotNull || slot.Mode is PlaybackMode.Once or PlaybackMode.Loop))
				continue;

			if (named)
			{
				var entity = commands.Entity(slot.Entity);
				if (slot.Mode == PlaybackMode.Despawn)
					entity.Despawn();
				else if (slot.Spatial)
					entity.Remove<AudioPlayer>().Remove<PlaybackSettings>().Remove<SpatialAudioSink>();
				else
					entity.Remove<AudioPlayer>().Remove<PlaybackSettings>().Remove<AudioSink>();
			}
			slot = new() { Generation = slot.Generation + 1 };
			_free.Push(i);
		}
	}

	/// <summary>Starts a sound; false when it cannot be played, or not yet.</summary>
	internal bool TryStart(ulong entity, Handle<AudioSource> source, Assets<AudioSource> sources, in PlaybackSettings settings, Volume global, out AudioSink sink)
	{
		sink = default;
		if (_disposed || !TryGetClip(source, sources, out var clip))
			return false;

		var slot = new Slot
		{
			Entity = entity,
			Used = true,
			Spatial = settings.Spatial,
			Mode = settings.Mode,
			Volume = settings.Volume * global,
			Speed = UsableSpeed(settings.Speed),
			Paused = settings.Paused,
			Muted = settings.Muted,
		};
		try
		{
			slot.Voice = Device.Start(clip, new()
			{
				Loop = settings.Mode == PlaybackMode.Loop,
				Start = NotNegative(settings.StartPosition ?? default),
				Duration = settings.Duration is { } duration ? NotNegative(duration) : null,
				Gain = slot.Gain,
				Speed = slot.Speed,
				Paused = slot.Paused,
			});
		}
		catch (Exception error)
		{
			Device.ReleaseClip(clip);
			_clips[source] = default;
			ReportUnplayable(source, sources, error);
			return false;
		}

		if (!_free.TryPop(out var index))
		{
			if (_length == _slots.Length)
				Array.Resize(ref _slots, Math.Max(16, _length * 2));
			index = _length++;
		}
		slot.Generation = _slots[index].Generation;
		_slots[index] = slot;
		sink = new(this, index, slot.Generation);
		return true;
	}

	internal static float UsableSpeed(float speed) => float.IsNaN(speed) ? 1 : Math.Clamp(speed, 0.01f, 100);

	internal static TimeSpan NotNegative(TimeSpan time) => time < TimeSpan.Zero ? TimeSpan.Zero : time;

	private static T Take<T>(Data<T> data) where T : struct
	{
		data.Deconstruct(out Ptr<T> value);
		return value.Ref;
	}

	private bool TryGetClip(Handle<AudioSource> handle, Assets<AudioSource> sources, out ClipId clip)
	{
		if (_clips.TryGetValue(handle, out clip))
			return clip.IsNotNull;
		if (!sources.TryGet(handle, out var source))
			return false;
		try
		{
			clip = Device.CreateClip(source);
		}
		catch (Exception error)
		{
			ReportUnplayable(handle, sources, error);
		}
		_clips.Add(handle, clip);
		return clip.IsNotNull;
	}

	private void Forget(List<Handle<AudioSource>> handles)
	{
		foreach (var handle in handles)
			if (_clips.Remove(handle, out var clip) && clip.IsNotNull)
				Device.ReleaseClip(clip);
		handles.Clear();
	}

	private void ReportUnplayable(Handle<AudioSource> handle, Assets<AudioSource> sources, Exception error)
	{
		var name = sources.TryGet(handle, out var source) ? source.Name : null;
		Report(new InvalidOperationException($"{name ?? "A sound without a name"} cannot be played: {error.Message}", error));
	}

	private void Report(Exception error) => _app.ReportError("Audio", error);
}
