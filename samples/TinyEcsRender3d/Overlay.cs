using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcsRender3d;

struct FrameTimeLabel;

/// <summary>A panel over the scene: how long a frame takes, and the keys.</summary>
sealed class OverlayPlugin : IPlugin
{
	private const float SecondsBetween = 0.5f;

	private struct Average
	{
		public float Seconds;
		public int Frames;
		public int Updates;
	}

	public void Build(App app)
	{
		app.AddSystem((Commands commands) =>
		{
			var panel = commands.Spawn()
				.Insert(new Node
				{
					PositionType = PositionType.Absolute,
					Left = Val.Px(16),
					Top = Val.Px(16),
					Width = Val.Px(230),
					FlexDirection = FlexDirection.Column,
					Padding = UiRect.All(12),
					Gap = Val.Px(4),
				})
				.Insert(new BackgroundColor(Color.Rgba(12, 16, 24, 200)))
				.Insert(BorderRadius.All(8));
			commands.AddChild(panel, Text(" ", 20).Insert(new FrameTimeLabel()));
			foreach (var line in (string[])["W A S D: fly", "Q E: down and up", "Shift: faster", "Right mouse button: look around"])
				commands.AddChild(panel, Text(line, 15));

			EntityCommands Text(string value, ushort size) => commands.Spawn()
				.Insert(new Node())
				.Insert(new Text(value))
				.Insert(new TextFont { Size = size })
				.Insert(new TextColor(Color.White));
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Text>, With<FrameTimeLabel>> labels, Res<Time> time, Local<Average> since) =>
		{
			// The second update hears how long the first frame took, in which the pipelines are made.
			if (++since.Value.Updates <= 2)
				return;
			since.Value.Seconds += time.Value.Frame;
			since.Value.Frames++;
			if (since.Value.Seconds < SecondsBetween)
				return;
			var seconds = since.Value.Seconds / since.Value.Frames;
			(since.Value.Seconds, since.Value.Frames) = (0, 0);
			foreach (var (label, text) in labels)
			{
				text.Ref.Value = $"{seconds * 1000:F1} ms, {1 / seconds:F0} per second";
				labels.SetChanged<Text>(label.Ref);
			}
		}).InStage(Stage.Update).Build();
	}
}
