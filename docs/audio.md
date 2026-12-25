# Audio

Sounds that entities play: files, samples and tones, with volume, speed, pause and a place in the world.
Names and defaults follow Bevy 0.20; [where it differs](#differences-from-bevy) is listed below. `samples/TinyEcsAudio` is a small program that uses it.

## Project requirements

| Project | Holds | Targets |
|---|---|---|
| `TinyEcs.Bevy.Audio` | Components, sinks, `AudioDevice`; no sound library | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Audio.Sdl` | Plays it through SDL_mixer 3 | .NET 10.0 / 11.0 |

Neither needs a window or the renderer. Heard on Windows only so far; on Linux the tests pass, which make no sound. NativeAOT works.

## Quick start

Reference `TinyEcs.Bevy.Audio.Sdl`.

```csharp
using TinyEcs.Bevy;
using TinyEcs.Bevy.Audio;
using TinyEcs.Bevy.Audio.Sdl;

struct Music;

var app = new App();
app.AddPlugin(new SdlAudioPlugin());

app.AddSystem((Commands commands, ResMut<Assets<AudioSource>> sounds) =>
{
    var music = sounds.Value.Add(AudioSource.FromFile("Content/music.ogg"));
    commands.Spawn()
        .Insert(new AudioPlayer(music))
        .Insert(PlaybackSettings.Loop with { Volume = Volume.Linear(0.5f) })
        .Insert(new Music());

    var beep = sounds.Value.Add(AudioSource.FromPitch(440, TimeSpan.FromMilliseconds(200)));
    commands.Spawn().Insert(new AudioPlayer(beep)).Insert(PlaybackSettings.Despawn);
}).InStage(Stage.Startup).Build();

// ... run the app, then at the end:
app.GetResource<AudioOutput>().Dispose();
```

An entity with an `AudioPlayer` starts to play in `Stage.PostUpdate` of the frame it is spawned in. Load a sound once and keep its handle: every player can use it, also at the same time.

## Settings

`PlaybackSettings` say how a sound starts and what happens at its end. They count when it starts; after that use [its sink](#sinks).

| Field | Default | |
|---|---|---|
| `Mode` | `Once` | see below |
| `Volume` | `Volume.Linear(1)` | multiplied by the `GlobalVolume` |
| `Speed` | 1 | from 0.01 to 100; 2 is twice as fast, and an octave higher |
| `Paused`, `Muted` | false | starts so |
| `Spatial`, `SpatialScale` | false, none | [a place in the world](#sounds-with-a-place) |
| `Ears` | none | what each ear gets, from 0 to 1, of a sound without a place: `new EarGains(1, 0.5f)` is more to the left |
| `StartPosition`, `Duration` | none | the part of the recording that is played, and repeated in a loop |

| `Mode` | At the end |
|---|---|
| `Once` | Nothing: the sink stays, and is `Empty` |
| `Loop` | Starts again |
| `Despawn` | The entity is despawned, with its children. For effects that nobody looks after |
| `Remove` | `AudioPlayer`, `PlaybackSettings` and the sink are removed from the entity |

```csharp
commands.Spawn().Insert(new AudioPlayer(voices)).Insert(PlaybackSettings.Despawn with
{
    StartPosition = TimeSpan.FromSeconds(12.5),
    Duration = TimeSpan.FromSeconds(2),
    Volume = Volume.Decibels(-6),
});
```

Something with no sound in it, as a start past the end, ends at once, also in a loop. A loop of fewer than 8 samples is played once, and an MP3 that starts in its last tenth of a second has ended.
Starting a loop costs more than starting a sound: half a millisecond or more for an OGG.

## Sinks

From the frame after its start the entity has an `AudioSink`, or a `SpatialAudioSink` for a sound with a place. Both have the same members, those of `IAudioSinkPlayback`:

```csharp
app.AddSystem((Query<Data<AudioSink>, With<Music>> music) =>
{
    foreach (var (_, sink) in music)
        sink.Ref.TogglePlayback();
}).InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.P)).Build();
```

- `Volume`, `Speed`, `Play()`, `Pause()`, `TogglePlayback()`, `IsPaused`, `Mute()`, `Unmute()`, `ToggleMute()`, `IsMuted`.
- `Stop()` ends it for good, and what `Mode` says about the end follows.
- `Position` is the place in the recording, and `TrySeek(position)` goes there. Past the end is the end. For an MP3 that is up to a tenth of a second before it.
- `Empty`: it has ended, was stopped, or is gone. Setting something does nothing then.

A sink is a small value: copy it, keep it in a component of your own, use it from any system, also from several that run at the same time. A sound lasts as long as its entity has the sink. Remove the sink and the sound starts anew;
to end it, call `Stop()` or despawn the entity.

A fade is a system of yours. `FadeOut` has the volume it starts `From`, and the seconds `Elapsed`:

```csharp
app.AddSystem((Commands commands, Query<Data<AudioSink, FadeOut>> fading, Res<Time> time) =>
{
    foreach (var (entity, sink, fade) in fading)
    {
        fade.Ref.Elapsed += time.Value.Frame;
        sink.Ref.Volume = fade.Ref.From.FadeTowards(Volume.Silent, fade.Ref.Elapsed / 2);
        if (fade.Ref.Elapsed >= 2)
            commands.Entity(entity.Ref).Despawn();
    }
}).InStage(Stage.Update).Build();
```

## Volume

`Volume.Linear(0.5f)` is a factor, `Volume.Decibels(-6)` nearly the same in decibels. `*` puts one on top of another, and `ToLinear()` and `ToDecibels()` convert.
`IncreaseByPercentage`, `DecreaseByPercentage`, `ScaleToFactor` and `FadeTowards` give a changed one. `default(Volume)` is silent.

The resource `GlobalVolume` is multiplied into the volume of each sound when it starts. Changing it does not change what plays already: for a slider in the options go over the sinks too.

## Sounds with a place

```csharp
commands.Spawn().Insert(new SpatialListener()).Insert(new Transform());   // or on your camera

commands.Spawn()
    .Insert(new AudioPlayer(engine))
    .Insert(PlaybackSettings.Loop with { Spatial = true, SpatialScale = SpatialScale.New(0.1f) })
    .Insert(new Transform { Translation = new(20, 0, 0) });
```

Such a sound follows its entity, and is heard by the ears of the `SpatialListener`: 4 units apart, unless `new SpatialListener(gap)` says otherwise. It gets quieter with the square of the distance,
and besides that down to half as loud for the ear on the far side. There is no echo, no Doppler effect, and behind sounds as in front. Use files with one channel; with two, each ear hears its own.

- Up to a distance of 1 the volume is full. That is little when your units are metres or pixels: `SpatialScale` multiplies all places, those of the ears too. `SpatialScale.New2d` leaves z out.
  `DefaultSpatialScale`, a resource, is for all sounds without their own.
- Without a listener the ears are at (-2, 0, 0) and (2, 0, 0). Of several, one is used, and that is reported. A sound without a `Transform` is at the origin, which is reported too.

## Assets and formats

| | |
|---|---|
| `AudioSource.FromFile(path)`, `FromBytes(bytes, name)` | a file; it is decoded while it plays, so music takes little memory |
| `AudioSource.FromSamples(samples, channels, sampleRate)` | what your program computed, from -1 to 1 |
| `AudioSource.FromPitch(frequency, duration)` | a sine tone |

WAV, MP3, OGG (Vorbis and Opus) and FLAC play through SDL. A file is looked at when it is first played: one that cannot be decoded is reported once with `App.ReportError`, and its entities get no sink.
They play once the asset is replaced with a good one through `GetMut`.

An [`AssetServer`](bevy.md#loading-files--assetserver) reads a file in the background: `new AudioPlayer(server.Value.Load<AudioSource>("music.ogg"))` starts from the beginning once it is there. When the file is [read again](bevy.md#files-that-change), what plays goes on with the old sound, and the next one that starts has the new.

Handles are not counted: `Assets<AudioSource>.Remove` frees a sound. What plays it goes on.

## Without a sound card

`SdlAudioPlugin` reports it once. Sounds then run silently and in time, so that they end and their entities are despawned. A card that is plugged in later is used after a restart;
when the user chooses another output while the game runs, SDL follows. To want no sound, as in a test, set the environment variable `SDL_AUDIO_DRIVER` to `dummy`.
A server adds no audio plugin: `AudioPlayer` is a component like any other then.

## I hear nothing

1. *Is a plugin there?* Without one `AudioPlayer` does nothing. *Silent.*
2. *Is it reported?* No output, or a broken file: `App.SetErrorHandler`, or standard error.
3. *Has the entity a sink?* If not, its handle names no asset. *Silent.*
4. *Is it too far away?* At a distance of 10 a sound with a place has less than a hundredth of its volume: give it a `SpatialScale`.
5. `Paused`, `Muted`, `GlobalVolume`, and `default(PlaybackSettings)`, which is silent: write `new()`, or `PlaybackSettings.Once`.

## Differences from Bevy

1. *Left and right.* The library under Bevy 0.20 has them swapped in one factor, so that far sounds are louder on the wrong side. It was corrected there later; here it is right.
2. *No sound card.* In Bevy sounds then never start, and entities with `Despawn` stay for ever. Here they run silently.
3. *A broken file* ends a Bevy game with a panic. Here it is reported.
4. *One kind of source.* `Pitch` is `AudioSource.FromPitch`, and there is no `Decodable`: use `FromSamples`.
5. *`Position`* is the place in the recording, whatever the speed. Bevy divides it by the speed.
6. *`SpatialAudioSink`* has no setters for places: move the entity.
7. *A file with two channels* and a place keeps both, each with the volume of its ear. Bevy mixes them first.

## Another implementation

`TinyEcs.Bevy.Audio` knows no sound library. All it asks for is in the abstract class `AudioDevice`: clips, voices, and their gain, ears, speed, pause and position.
Volumes, muting, places, playback modes, assets and errors are done on top of it, once for all. To use another library, derive from it and add the plugin yourself:

```csharp
app.AddPlugin(new AudioPlugin { Device = new MyAudioDevice() });
```

- What you promise, and what you are promised, is in the comment of `AudioDevice`. Ids are yours: an index or a pointer, but not 0.
- `FakeAudioDevice` in `tests/TinyEcs.Bevy.Audio.Tests/Support` is a whole one in 200 lines, without sound. It also finds what a caller does wrong. `SdlAudioDevice` is the one that is heard.
- Take care of a loop with nothing in it. Some libraries never return from one, and SDL_mixer is one of them, also when there are only a few samples.
- Check it with the tests of `SdlAudioDeviceTests`: they are about samples, not about SDL.

## What is in the DLL

`SDL3_mixer.dll` comes with the package `ppy.SDL3_mixer-CS` (MIT). SDL_mixer has the zlib licence. This build also contains the decoders of rarer formats, among them game-music-emu, which is LGPL-2.1.
As it is in a DLL of its own that a user can replace, that is usually fine, but check it for your game. One without it needs a build of its own.
