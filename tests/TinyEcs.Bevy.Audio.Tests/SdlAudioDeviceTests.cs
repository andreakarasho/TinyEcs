using TinyEcs.Bevy.Audio.Sdl;

namespace TinyEcs.Bevy.Audio.Tests;

/// <summary>The device on SDL_mixer, mixing into memory: nothing is heard, and no sound card is needed.</summary>
public sealed class SdlAudioDeviceTests : IDisposable
{
	private const int Rate = 48_000;

	private readonly SdlAudioDevice _device = SdlAudioDevice.InMemory(Rate);

	public void Dispose() => _device.Dispose();

	private static TimeSpan Frames(int count) => TimeSpan.FromSeconds((double)count / Rate);

	/// <summary>The next frames, as left and right.</summary>
	private float[] Next(int frames)
	{
		var stereo = new float[frames * 2];
		_device.Generate(stereo);
		return stereo;
	}

	private float[] NextLeft(int frames) => [.. Next(frames).Where((_, i) => i % 2 == 0)];

	private ClipId Constant(float value, int frames = 1000)
	{
		var samples = new float[frames];
		Array.Fill(samples, value);
		return _device.CreateClip(AudioSource.FromSamples(samples, 1, Rate));
	}

	private static float[] Counting(int first, int count) => [.. Enumerable.Range(first, count).Select(i => (i + 1) / 10_000f)];

	private ClipId Counter(int frames = 1000) => _device.CreateClip(AudioSource.FromSamples(Counting(0, frames), 1, Rate));

	private static void AssertClose(IReadOnlyList<float> expected, IReadOnlyList<float> actual, float tolerance = 1e-5f)
	{
		Assert.Equal(expected.Count, actual.Count);
		for (var i = 0; i < expected.Count; i++)
			Assert.True(MathF.Abs(expected[i] - actual[i]) <= tolerance, $"{i}: {expected[i]} expected, {actual[i]} found");
	}

	[Fact]
	public void DecodesTheUsualFormats()
	{
		foreach (var decoder in new[] { "WAV", "DRFLAC", "DRMP3", "VORBIS", "OPUS" })
			Assert.Contains(decoder, SdlAudioDevice.Decoders());
	}

	[Fact]
	public void GainAndEarsMultiply()
	{
		var clip = Constant(0.5f);
		var voice = _device.Start(clip, new() { Gain = 0.5f });
		AssertClose([0.25f, 0.25f], Next(1));
		_device.SetGain(voice, 1);
		AssertClose([0.5f, 0.5f], Next(1));
		_device.Release(voice);

		voice = _device.Start(clip, new() { Ears = new(1, 0.25f) });
		AssertClose([0.5f, 0.125f], Next(1));
		_device.SetEars(voice, new(0, 1));
		AssertClose([0, 0.5f], Next(1));
	}

	[Fact]
	public void VoicesAddUp()
	{
		var clip = Constant(0.25f);
		_device.Start(clip, new());
		_device.Start(clip, new());
		AssertClose([0.5f, 0.5f], Next(1));
	}

	[Fact]
	public void AStereoClipKeepsItsChannels()
	{
		var clip = _device.CreateClip(AudioSource.FromSamples([0.1f, 0.4f, 0.2f, 0.8f], 2, Rate));
		var plain = _device.Start(clip, new());
		AssertClose([0.1f, 0.4f, 0.2f, 0.8f], Next(2));
		_device.Release(plain);
		_device.Start(clip, new() { Ears = new(1, 0.5f) });
		AssertClose([0.1f, 0.2f, 0.2f, 0.4f], Next(2));
	}

	[Fact]
	public void PlaysOnlyThePartAskedFor()
	{
		var voice = _device.Start(Counter(), new() { Start = Frames(100), Duration = Frames(200) });
		AssertClose([.. Counting(100, 200), .. new float[50]], NextLeft(250));
		Assert.True(_device.HasEnded(voice));
	}

	[Fact]
	public void ADurationPastTheEndIsCut()
	{
		var voice = _device.Start(Counter(), new() { Start = Frames(900), Duration = TimeSpan.MaxValue });
		AssertClose([.. Counting(900, 100), .. new float[50]], NextLeft(150));
		Assert.True(_device.HasEnded(voice));
	}

	[Fact]
	public void RepeatsThePartWithoutAGap()
	{
		var voice = _device.Start(Counter(), new() { Loop = true, Start = Frames(100), Duration = Frames(200) });
		AssertClose([.. Counting(100, 200), .. Counting(100, 200), .. Counting(100, 200), .. Counting(100, 10)], NextLeft(610));
		Assert.False(_device.HasEnded(voice));

		_device.Release(voice);
		_device.Start(Counter(300), new() { Loop = true });
		AssertClose([.. Counting(0, 300), .. Counting(0, 300)], NextLeft(600));
	}

	[Fact]
	public void TwiceTheSpeedTakesHalfTheTime()
	{
		var voice = _device.Start(Constant(0.5f, 10_000), new() { Speed = 2 });
		Assert.InRange(NextLeft(6000).Count(sample => sample > 0.25f), 5000 - 64, 5000 + 64);
		Assert.True(_device.HasEnded(voice));

		voice = _device.Start(Constant(0.5f, 10_000), new());
		_device.SetSpeed(voice, 0.5f);
		Assert.InRange(NextLeft(21_000).Count(sample => sample > 0.25f), 20_000 - 64, 20_000 + 64);
	}

	[Fact]
	public void APausedVoiceWaits()
	{
		var voice = _device.Start(Counter(), new() { Paused = true });
		Assert.All(Next(2000), sample => Assert.Equal(0, sample));
		Assert.False(_device.HasEnded(voice));
		Assert.Equal(TimeSpan.Zero, _device.GetPosition(voice));

		_device.SetPaused(voice, false);
		AssertClose(Counting(0, 100), NextLeft(100));
		_device.SetPaused(voice, true);
		NextLeft(2000);
		Assert.False(_device.HasEnded(voice));
	}

	[Fact]
	public void SeeksInTheRecording()
	{
		var voice = _device.Start(Counter(), new());
		NextLeft(10);
		Assert.True(_device.TrySeek(voice, Frames(500)));
		Assert.Equal(Frames(500).TotalMilliseconds, _device.GetPosition(voice).TotalMilliseconds, 1.0);
		Assert.Contains(501 / 10_000f, NextLeft(400));
		Assert.True(_device.TrySeek(voice, TimeSpan.FromDays(1)));
		NextLeft(1000);
		Assert.True(_device.HasEnded(voice));
	}

	[Fact]
	public void ReleaseIsSilence()
	{
		var clip = Constant(0.5f);
		var voice = _device.Start(clip, new());
		NextLeft(10);
		_device.Release(voice);
		Assert.All(Next(100), sample => Assert.Equal(0, sample));
	}

	[Fact]
	public void AReleasedClipIsPlayedToItsEnd()
	{
		var clip = Counter();
		var voice = _device.Start(clip, new());
		var start = NextLeft(10);
		_device.ReleaseClip(clip);
		AssertClose(Counting(0, 1000), [.. start, .. NextLeft(990)]);
		NextLeft(1);
		Assert.True(_device.HasEnded(voice));
	}

	[Theory]
	[InlineData("wav", 0.5)]
	[InlineData("mp3", 0.5)]
	[InlineData("flac", 0.5)]
	[InlineData("ogg", 0.595)]
	public void PlaysFiles(string format, double seconds)
	{
		var source = format == "wav" ? AudioSource.FromBytes(ToneWav()) : AudioSource.FromFile(TestFile(format));
		var clip = _device.CreateClip(source);
		var voice = _device.Start(clip, new());
		var samples = NextLeft(Rate);
		Assert.True(_device.HasEnded(voice));
		_device.Release(voice);

		var last = Array.FindLastIndex(samples, sample => MathF.Abs(sample) > 1e-3f);
		Assert.InRange((double)last / Rate, seconds - 0.06, seconds + 0.06);
		if (format == "ogg")
			return;
		if (format == "flac")
			Assert.InRange((double)last / Rate, 0.499, 0.501);
		Assert.InRange(samples.Max(), 0.8f, 1.1f);
		Assert.InRange(samples[4800..14_400].Zip(samples[4801..14_401]).Count(pair => pair.First <= 0 && pair.Second > 0), 87, 89);
	}

	[Theory]
	[InlineData("wav")]
	[InlineData("mp3")]
	[InlineData("flac")]
	[InlineData("ogg")]
	public void EveryFormatCanSeekAndRepeat(string format)
	{
		var clip = _device.CreateClip(format == "wav" ? AudioSource.FromBytes(ToneWav()) : AudioSource.FromFile(TestFile(format)));
		var voice = _device.Start(clip, new() { Loop = true, Start = TimeSpan.FromSeconds(0.3), Duration = TimeSpan.FromSeconds(0.1) });
		for (var i = 0; i < 10; i++)
		{
			Assert.Contains(NextLeft(Rate / 10), sample => MathF.Abs(sample) > 0.01f);
			Assert.InRange(_device.GetPosition(voice).TotalSeconds, 0.3, 0.401);
		}
		Assert.False(_device.HasEnded(voice));

		Assert.True(_device.TrySeek(voice, TimeSpan.FromSeconds(0.35)));
		Assert.Equal(0.35, _device.GetPosition(voice).TotalSeconds, 0.001);
		Assert.True(_device.TrySeek(voice, TimeSpan.FromMinutes(1)));
		_device.Release(voice);
		voice = _device.Start(clip, new());
		Assert.True(_device.TrySeek(voice, TimeSpan.FromMinutes(1)));
		NextLeft(Rate / 10 + 100);
		Assert.True(_device.HasEnded(voice));
	}

	[Fact]
	public void WhatIsNoSoundIsRefused()
	{
		var noise = new byte[5000];
		new Random(1).NextBytes(noise);
		Assert.NotEmpty(Assert.Throws<InvalidOperationException>(() => _device.CreateClip(AudioSource.FromBytes(noise))).Message);
		var whole = ToneWav();
		foreach (var bytes in new[] { [], whole[..(whole.Length / 2)], Wav.Write([], Rate) })
			Assert.NotEmpty(Assert.Throws<InvalidOperationException>(() => _device.CreateClip(AudioSource.FromBytes(bytes))).Message);
	}

	// SDL_mixer would look for the next sample of such a loop for ever, with the lock that every other call waits for.
	[Theory]
	[InlineData("at the end")]
	[InlineData("past the end")]
	[InlineData("no duration")]
	[InlineData("less than a sample")]
	[InlineData("one sample at the end")]
	[InlineData("one sample long")]
	[InlineData("a clip of one sample")]
	[InlineData("a clip of a low rate")]
	[InlineData("no samples")]
	[InlineData("a file that does not say how long it is")]
	[InlineData("a file that has less than it says")]
	public void ALoopOverNothingEnds(string kind)
	{
		var source = kind switch
		{
			"a clip of one sample" => AudioSource.FromSamples([0], 1, Rate),
			"a clip of a low rate" => AudioSource.FromSamples([0], 1, 100),
			"no samples" => AudioSource.FromSamples([], 1, Rate),
			"a file that does not say how long it is" => AudioSource.FromBytes(FlacOfUnknownLength()),
			"a file that has less than it says" => AudioSource.FromBytes(AuThatSays(100_000)),
			"one sample at the end" or "one sample long" => AudioSource.FromSamples(new float[1000], 1, Rate),
			_ => AudioSource.FromSamples(Counting(0, 1000), 1, Rate),
		};
		var settings = kind switch
		{
			"at the end" => new VoiceSettings { Start = Frames(1000) },
			"one sample at the end" => new() { Start = Frames(999) },
			"one sample long" => new() { Start = Frames(10), Duration = Frames(1) },
			"past the end" => new() { Start = TimeSpan.MaxValue },
			"no duration" => new() { Duration = TimeSpan.Zero },
			"less than a sample" => new() { Start = Frames(5), Duration = TimeSpan.FromTicks(1) },
			"a file that does not say how long it is" or "a file that has less than it says" => new() { Start = TimeSpan.FromSeconds(1) },
			_ => new(),
		};
		foreach (var loop in new[] { true, false })
		{
			var voice = default(VoiceId);
			var sound = new float[10_000];
			var thread = new Thread(() =>
			{
				try
				{
					voice = _device.Start(_device.CreateClip(source), settings with { Loop = loop });
				}
				catch (InvalidOperationException) when (kind.StartsWith("a file"))
				{
					return; // refused, which is as good
				}
				_device.Generate(sound);
			}) { IsBackground = true };
			thread.Start();
			if (!thread.Join(TimeSpan.FromSeconds(5)))
				Environment.FailFast($"The mixer hangs: {kind}."); // the lock is never given back, so nothing else can run either
			if (voice.IsNull)
				continue;
			if (!kind.StartsWith("a file")) // where such a file goes on is up to its decoder
				Assert.All(sound, sample => Assert.Equal(0, sample));
			else if (loop)
				continue;
			else
				NextLeft(Rate);
			Assert.True(_device.HasEnded(voice));
			_device.Release(voice);
		}
	}

	// With fewer samples than its output has channels, SDL_mixer never fills a frame: see SdlAudioDevice.ShortestLoop.
	[Theory]
	[InlineData(7, false)]
	[InlineData(8, true)]
	public void AVeryShortLoopIsPlayedOnce(int samples, bool repeated)
	{
		using var surround = SdlAudioDevice.InMemory(Rate, channels: 8);
		var ended = false;
		var thread = new Thread(() =>
		{
			var voice = surround.Start(surround.CreateClip(AudioSource.FromSamples(new float[samples], 1, Rate)), new() { Loop = true });
			surround.Generate(new float[8000]);
			ended = surround.HasEnded(voice);
		}) { IsBackground = true };
		thread.Start();
		if (!thread.Join(TimeSpan.FromSeconds(5)))
			Environment.FailFast($"The mixer hangs: a loop of {samples} samples.");
		Assert.Equal(!repeated, ended);
	}

	[Theory]
	[InlineData(0.40)]
	[InlineData(0.43)]
	public void AnMp3FromItsLastMomentHasEnded(double start)
	{
		var clip = _device.CreateClip(AudioSource.FromFile(TestFile("mp3")));
		foreach (var loop in new[] { false, true })
		{
			var voice = _device.Start(clip, new() { Start = TimeSpan.FromSeconds(start), Loop = loop });
			NextLeft(Rate / 10);
			Assert.True(_device.HasEnded(voice));
		}
	}

	[Fact]
	public void SilenceAfterDispose()
	{
		var clip = Constant(0.5f);
		_device.Start(clip, new() { Loop = true });
		_device.Start(clip, new());
		_device.Dispose();
		_device.Dispose();
	}

	[Fact]
	public void AWarmDeviceAllocatesNothing()
	{
		var clip = Constant(0.5f);
		var buffer = new float[200];
		void Use()
		{
			var voice = _device.Start(clip, new() { Loop = true, Ears = new(1, 1), Duration = Frames(500) });
			_device.SetGain(voice, 0.5f);
			_device.SetEars(voice, new(0.5f, 1));
			_device.SetSpeed(voice, 2);
			_device.SetPaused(voice, true);
			_device.SetPaused(voice, false);
			_device.TrySeek(voice, Frames(50));
			_device.Generate(buffer);
			Assert.False(_device.HasEnded(voice));
			_device.GetPosition(voice);
			_device.Release(voice);
		}

		for (var i = 0; i < 100; i++)
			Use();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 1000; i++)
			Use();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[Theory]
	[InlineData(PlaybackMode.Once)]
	[InlineData(PlaybackMode.Loop)]
	[InlineData(PlaybackMode.Despawn)]
	[InlineData(PlaybackMode.Remove)]
	public void AnAppPlaysOnIt(PlaybackMode mode)
	{
		using var scene = new AudioScene(device: _device, advance: time => Next((int)(time.TotalSeconds * Rate)));
		var entity = scene.Play(AudioSource0(scene), new PlaybackSettings { Mode = mode });
		scene.Frames(5);
		Assert.True(scene.IsHeard(entity));
		Assert.Equal(0.05, scene.Sink(entity).Position.TotalSeconds, 0.011);
		scene.Frames(10);

		Assert.Equal(mode != PlaybackMode.Despawn, scene.World.Exists(entity));
		Assert.Equal(mode == PlaybackMode.Loop, scene.IsHeard(entity));
		Assert.Equal(mode is PlaybackMode.Once or PlaybackMode.Loop, scene.World.Exists(entity) && scene.World.Has<AudioPlayer>(entity));
		if (mode == PlaybackMode.Loop)
		{
			scene.World.Delete(entity);
			scene.App.Update();
			Assert.All(Next(1000), sample => Assert.Equal(0, sample));
		}
		Assert.Empty(scene.Reports);
	}

	private static Handle<AudioSource> AudioSource0(AudioScene scene) => scene.Sources.Add(AudioSource.FromPitch(440, TimeSpan.FromSeconds(0.1)));

	private static string TestFile(string format)
		=> Path.Combine(AppContext.BaseDirectory, "Content", format == "ogg" ? "guitar.ogg" : $"tone.{format}");

	private static byte[] FlacOfUnknownLength()
	{
		var bytes = File.ReadAllBytes(TestFile("flac"));
		bytes.AsSpan(22, 4).Clear();
		return bytes;
	}

	/// <summary>A file with fewer samples than its header says.</summary>
	private static byte[] AuThatSays(int samples)
	{
		var bytes = new byte[24 + 2000];
		".snd"u8.CopyTo(bytes);
		ReadOnlySpan<int> header = [24, samples * 2, 3, Rate, 1];
		for (var i = 0; i < header.Length; i++)
			System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4 + i * 4), header[i]);
		bytes.AsSpan(24).Fill(0x10);
		return bytes;
	}

	private static byte[] ToneWav()
	{
		var samples = new float[22_050];
		for (var i = 0; i < samples.Length; i++)
			samples[i] = MathF.Sin(MathF.Tau * 440 * i / 44_100);
		return Wav.Write(samples, 44_100);
	}
}
