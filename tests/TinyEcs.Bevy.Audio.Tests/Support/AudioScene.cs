namespace TinyEcs.Bevy.Audio.Tests;

/// <summary>An app with sound, on a <see cref="FakeAudioDevice"/>. At its end that device must have found no mistake.</summary>
public sealed class AudioScene : IDisposable
{
	public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(10);

	public readonly App App = new(new World(), ThreadingMode.Single);
	public readonly FakeAudioDevice Fake = new();
	public readonly List<string> Reports = [];
	private readonly Action<TimeSpan> _advance;

	public AudioScene(Volume? globalVolume = null, SpatialScale? scale = null, AudioDevice? device = null, Action<TimeSpan>? advance = null)
	{
		_advance = advance ?? Fake.Advance;
		App.SetErrorHandler((source, error) => Reports.Add($"{source}: {error.Message}"));
		App.AddPlugin(new AudioPlugin { Device = device ?? Fake, GlobalVolume = globalVolume, DefaultSpatialScale = scale });
	}

	public World World => App.GetWorld();

	public Assets<AudioSource> Sources => App.GetResource<Assets<AudioSource>>();

	/// <summary>A silent sound of this length.</summary>
	public static AudioSource Silence(double seconds) => AudioSource.FromSamples(new float[(int)Math.Round(seconds * 1000)], 1, 1000);

	public Handle<AudioSource> Add(double seconds) => Sources.Add(Silence(seconds));

	/// <summary>An entity with a sound of this length.</summary>
	public ulong Play(double seconds, PlaybackSettings? settings = null) => Play(Add(seconds), settings);

	public ulong Play(Handle<AudioSource> source, PlaybackSettings? settings = null)
	{
		var entity = World.Entity().Set(new AudioPlayer(source));
		if (settings is { } given)
			entity.Set(given);
		return entity.ID;
	}

	/// <summary>Updates the app, then lets the time of a frame pass, this many times.</summary>
	public void Frames(int count, TimeSpan? tick = null)
	{
		for (var i = 0; i < count; i++)
		{
			App.Update();
			_advance(tick ?? Tick);
		}
	}

	public ref AudioSink Sink(ulong entity) => ref World.Get<AudioSink>(entity);

	public bool IsHeard(ulong entity) => World.Exists(entity) && World.Has<AudioSink>(entity) && !Sink(entity).Empty;

	public void Dispose()
	{
		Assert.Empty(Fake.Mistakes);
		App.GetResource<AudioOutput>().Dispose();
	}
}
