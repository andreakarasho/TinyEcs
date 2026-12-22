namespace TinyEcs.Bevy.Audio.Tests;

public class AgnosticTests
{
	[Fact]
	public void AudioKnowsNoSoundLibrary()
		=> Assert.All(typeof(AudioDevice).Assembly.GetReferencedAssemblies(),
			a => Assert.True(a.Name is "TinyEcs" or "TinyEcs.Bevy" || a.Name!.StartsWith("System."), a.Name));
}
