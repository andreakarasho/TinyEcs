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
