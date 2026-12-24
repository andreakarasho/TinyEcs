using System.Numerics;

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
		public SpatialScale? Scale;
		public EarGains Ears;
		public bool Used, Spatial, Paused, Muted;

		public readonly float Gain => !Muted && Volume.ToLinear() is var gain && float.IsFinite(gain) ? gain : 0;
	}

	/// <summary>
	/// Held by each call of a sink: systems that run at the same time may have copies of one, and what one stops the other must not use. The system of
	/// <see cref="AudioPlugin"/> runs alone, and does without.
	/// </summary>
	internal readonly Lock Gate = new();

	private readonly App _app;
	private readonly Stack<int> _free = new();
	// None for a sound that cannot be played, until its asset changes.
	private readonly Dictionary<Handle<AudioSource>, ClipId> _clips = [];
	// Those whose start was refused, and reported, until the asset changes.
	private readonly HashSet<Handle<AudioSource>> _refused = [];
	private readonly List<Handle<AudioSource>> _changed = [], _removed = [];
	private Slot[] _slots = [];
	private int _length;
	private bool _disposed, _reportedListeners, _reportedPlace;
	private Vector3 _leftEar, _rightEar;
	private SpatialScale _scale;

	internal AudioOutput(App app, AudioDevice device) => (_app, Device) = (app, device);

	/// <summary>What makes the sounds audible.</summary>
	public AudioDevice Device { get; }

	internal int UsedSlots => _length - _free.Count;

	/// <summary>Ends all sounds, and closes the <see cref="Device"/>. The app can go on: it is silent then.</summary>
	public void Dispose()
	{
		lock (Gate)
		{
			if (_disposed)
				return;
			_disposed = true;
			foreach (var clip in _clips.Values)
				if (clip.IsNotNull)
					Device.ReleaseClip(clip);
			Device.Dispose();
		}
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

	/// <summary>Finds the ears, and gives each sound that plays what they get of it.</summary>
	internal void Hear(Query<Data<SpatialListener, GlobalTransform>> listeners, SpatialScale scale, Query<Data<GlobalTransform>> places)
	{
		if (_disposed)
			return;
		var listener = new SpatialListener();
		(_leftEar, _rightEar, _scale) = (listener.LeftEarOffset, listener.RightEarOffset, scale);
		var count = 0;
		foreach (var (_, ears, place) in listeners)
		{
			if (count++ > 0)
				continue;
			_leftEar = Vector3.Transform(ears.Ref.LeftEarOffset, place.Ref.Value);
			_rightEar = Vector3.Transform(ears.Ref.RightEarOffset, place.Ref.Value);
		}
		if (count > 1)
			ReportOnce(ref _reportedListeners, $"There are {count} entities with a SpatialListener, and only one of them is heard with.");

		for (var i = 0; i < _length; i++)
		{
			ref var slot = ref _slots[i];
			if (!slot.Spatial || slot.Voice.IsNull)
				continue;
			var gains = EarsAt(slot.Entity, slot.Scale, places);
			if (gains == slot.Ears)
				continue;
			slot.Ears = gains;
			Device.SetEars(slot.Voice, gains);
		}
	}

	/// <summary>Starts a sound; false when it cannot be played, or not yet.</summary>
	internal bool TryStart(ulong entity, Handle<AudioSource> source, Assets<AudioSource> sources, in PlaybackSettings settings, Volume global,
		Query<Data<GlobalTransform>> places, out AudioSink sink)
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
			Scale = settings.SpatialScale,
			Ears = settings.Spatial ? EarsAt(entity, settings.SpatialScale, places) : default,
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
				Ears = slot.Spatial ? slot.Ears : settings.Ears is { } ears ? new(UsableEar(ears.Left), UsableEar(ears.Right)) : null,
				Speed = slot.Speed,
				Paused = slot.Paused,
			});
		}
		catch (Exception error)
		{
			// It has ended, then: another start of the same sound may be good.
			if (_refused.Add(source))
				ReportUnplayable(source, sources, $"played from {settings.StartPosition ?? default}", error);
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

	private static float UsableEar(float gain) => float.IsNaN(gain) ? 1 : Math.Clamp(gain, 0, 1);

	internal static float UsableSpeed(float speed) => float.IsNaN(speed) ? 1 : Math.Clamp(speed, 0.01f, 100);

	internal static TimeSpan NotNegative(TimeSpan time) => time < TimeSpan.Zero ? TimeSpan.Zero : time;

	private EarGains EarsAt(ulong entity, SpatialScale? own, Query<Data<GlobalTransform>> places)
	{
		var at = Vector3.Zero;
		if (places.TryGet(entity, out var place))
			at = Take(place).Translation;
		else
			ReportOnce(ref _reportedPlace, $"Entity {entity} has a sound with PlaybackSettings.Spatial, but no Transform: it is heard from the origin.");
		var scale = (own ?? _scale).Value;
		return Spatial.Gains(at * scale, _leftEar * scale, _rightEar * scale);
	}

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
			ReportUnplayable(handle, sources, "played", error);
		}
		_clips.Add(handle, clip);
		return clip.IsNotNull;
	}

	private void Forget(List<Handle<AudioSource>> handles)
	{
		foreach (var handle in handles)
		{
			_refused.Remove(handle);
			if (_clips.Remove(handle, out var clip) && clip.IsNotNull)
				Device.ReleaseClip(clip);
		}
		handles.Clear();
	}

	private void ReportUnplayable(Handle<AudioSource> handle, Assets<AudioSource> sources, string what, Exception error)
	{
		var name = sources.TryGet(handle, out var source) ? source.Name : null;
		Report(new InvalidOperationException($"{name ?? "A sound without a name"} cannot be {what}: {error.Message}", error));
	}

	private void ReportOnce(ref bool reported, string message)
	{
		if (reported)
			return;
		reported = true;
		Report(new InvalidOperationException(message));
	}

	private void Report(Exception error) => _app.ReportError("Audio", error);
}
