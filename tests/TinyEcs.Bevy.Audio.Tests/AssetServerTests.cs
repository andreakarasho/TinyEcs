namespace TinyEcs.Bevy.Audio.Tests;

public sealed class AssetServerTests
{
	[Fact]
	public void AnEntityWaitsForItsSoundAndPlaysItFromTheStart()
	{
		using var scene = new AudioScene();
		scene.App.AddPlugin(new AssetPlugin { FilePath = Path.GetFullPath("Content"), MaxPerFrame = 1 });
		var server = scene.App.GetResource<AssetServer>();
		// Comes in the first frame, and the other in the next.
		server.Load<AudioSource>("tone.flac");
		var sound = server.Load<AudioSource>("guitar.ogg");
		var entity = scene.Play(sound);
		var other = scene.Play(sound, PlaybackSettings.Despawn);
		scene.Frames(1);
		Assert.False(scene.World.Has<AudioSink>(entity));
		Assert.True(scene.World.Exists(other));
		Assert.Empty(scene.Reports);

		scene.Frames(1);
		Assert.True(scene.World.Has<AudioSink>(entity));
		Assert.True(scene.World.Has<AudioSink>(other));
		Assert.Empty(scene.Reports);
	}

	// The file gives its length.
	[Fact]
	public void ASoundThatPlaysGoesOnWithTheOldAndTheNextIsTheNew()
	{
		var folder = Directory.CreateTempSubdirectory("tinyecs-assets-").FullName;
		var file = Path.Combine(folder, "a.length");
		using var scene = new AudioScene();
		try
		{
			scene.App.AddPlugin(new AssetPlugin { FilePath = folder });
			scene.App.RegisterAssetLoader(path => AudioScene.Silence(double.Parse(File.ReadAllText(path))), "length");
			var server = scene.App.GetResource<AssetServer>();
			File.WriteAllText(file, "3");
			var sound = server.Load<AudioSource>("a.length");
			var before = scene.Play(sound);
			scene.Frames(2);
			File.WriteAllText(file, "5");
			server.Reload("a.length");
			scene.Frames(2);
			var after = scene.Play(sound);
			scene.Frames(1);
			Assert.Equal((true, true), (scene.IsHeard(before), scene.IsHeard(after)));
			Assert.Equal([3, 5], scene.Fake.Live.Select(voice => voice.Clip.Length.TotalSeconds).Order());
			// The old one was given back.
			Assert.Single(scene.Fake.Clips);
			Assert.Empty(scene.Reports);
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public void ASoundThatIsMissingIsReportedOnce()
	{
		using var scene = new AudioScene();
		var server = scene.App.GetResource<AssetServer>();
		var entity = scene.Play(server.Load<AudioSource>("missing.wav"));
		scene.Frames(5);
		Assert.False(scene.World.Has<AudioSink>(entity));
		Assert.StartsWith("AssetServer: missing.wav could not be loaded", Assert.Single(scene.Reports));
	}
}
