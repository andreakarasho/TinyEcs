// Plays a scale, a tone that goes round the listener, and the files of the command line; then it ends. No window.
// dotnet run -c Release -f net10.0 --project samples/TinyEcsAudio -- [--silent] [music.ogg ...]
using System.Numerics;
using SDL;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Audio;
using TinyEcs.Bevy.Audio.Sdl;

if (args.Contains("--silent"))
	SDL3.SDL_SetHint(SDL3.SDL_HINT_AUDIO_DRIVER, "dummy"u8);

var problems = 0;
var app = new App();
app.SetErrorHandler((source, error) =>
{
	problems++;
	Console.Error.WriteLine($"{source}: {error.Message}");
});
app.AddPlugin(new SdlAudioPlugin { GlobalVolume = Volume.Linear(0.4f) });
app.AddSystem((Query<Data<Transform, SpatialAudioSink>> circling) =>
{
	foreach (var (_, transform, sink) in circling)
	{
		// Once round in 6 seconds, from the right over the front.
		var (sin, cos) = MathF.SinCos((float)sink.Ref.Position.TotalSeconds / 6 * MathF.Tau);
		transform.Ref.Translation = new Vector3(cos, 0, -sin) * 1.5f;
	}
}).InStage(Stage.Update).Build();

Console.WriteLine("A scale of eight tones, in both ears.");
foreach (var frequency in new[] { 261.63f, 293.66f, 329.63f, 349.23f, 392, 440, 493.88f, 523.25f })
	PlayToTheEnd(AudioSource.FromPitch(frequency, WholeWaves(frequency, 0.25f)), PlaybackSettings.Despawn);

app.GetWorld().Entity().Set(new SpatialListener(gap: 1)).Set(new Transform());
PlayToTheEnd(AudioSource.FromPitch(330, TimeSpan.FromSeconds(6)), PlaybackSettings.Despawn with { Spatial = true },
	["A tone goes round: from the right,", "to the front, which is quieter,", "to the left,", "and behind you back to the right."]);

foreach (var file in args.Where(arg => !arg.StartsWith("--")))
{
	Console.WriteLine($"{file}, to its end.");
	PlayToTheEnd(AudioSource.FromFile(file), PlaybackSettings.Despawn);
}

app.GetResource<AudioOutput>().Dispose();
return problems == 0 ? 0 : 1;

void PlayToTheEnd(AudioSource sound, PlaybackSettings settings, string[]? quarters = null)
{
	var world = app.GetWorld();
	var source = app.GetResource<Assets<AudioSource>>().Add(sound);
	var entity = world.Entity().Set(new AudioPlayer(source)).Set(settings).Set(new Transform { Translation = new(1.5f, 0, 0) }).ID;
	var told = 0;
	var reported = problems;
	// Despawned at the end of the sound. One that cannot be played is never started, so it is never at its end.
	while (world.Exists(entity) && problems == reported)
	{
		app.Update();
		if (quarters is not null && told < quarters.Length && world.Exists(entity) && world.Has<SpatialAudioSink>(entity)
			&& world.Get<SpatialAudioSink>(entity).Position.TotalSeconds >= told * 1.5)
			Console.WriteLine($"  {quarters[told++]}");
		Thread.Sleep(5);
	}
	app.GetResource<Assets<AudioSource>>().Remove(source);
}

// A tone that is cut inside a wave ends with a click.
static TimeSpan WholeWaves(float frequency, float seconds) => TimeSpan.FromSeconds(MathF.Round(frequency * seconds) / frequency);
