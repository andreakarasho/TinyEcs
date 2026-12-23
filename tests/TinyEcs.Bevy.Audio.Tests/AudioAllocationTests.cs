namespace TinyEcs.Bevy.Audio.Tests;

public class AudioAllocationTests
{
	[Fact]
	public void WarmFrameAllocatesNothing()
	{
		using var scene = new AudioScene();
		for (var i = 0; i < 100; i++)
		{
			var entity = scene.Play(1, PlaybackSettings.Loop with { Spatial = i % 2 == 0 });
			if (i % 2 == 0)
				scene.World.Set(entity, Transform.FromXY(i, 0));
		}
		var frame = 0;
		scene.App.AddSystem((Query<Data<AudioSink>> sinks, Query<Data<SpatialAudioSink, Transform>> spatial) =>
		{
			frame++;
			foreach (var (_, sink) in sinks)
			{
				sink.Ref.Volume = Volume.Linear(frame % 10 / 10f);
				sink.Ref.Speed = 1 + frame % 10 / 10f;
				sink.Ref.ToggleMute();
			}
			foreach (var (_, sink, transform) in spatial)
			{
				sink.Ref.Volume = Volume.Decibels(-frame % 10);
				transform.Ref.Translation.X += 0.1f;
			}
		}).InStage(Stage.Update).Build();
		scene.Frames(200);
		Assert.Equal(100, scene.Fake.Live.Count);

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			scene.App.Update();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
