using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcsRender3d;

struct FrameTimeLabel;

struct AnimationLabel;

struct EffectLabel
{
	/// <summary>0 for the first of <see cref="Effects"/>.</summary>
	public int Index;
}

/// <summary>A panel over the scene: how long a frame takes, the keys, and which effects are on.</summary>
sealed class OverlayPlugin : IPlugin
{
	private const float SecondsBetween = 0.5f;
	private static readonly string[] s_effects = ["Sky", "Light of the sky", "Fog", "Bloom", "FXAA", "Ambient occlusion", "TAA", "Motion blur", "Depth of field", "Atmosphere", "Shafts of light", "Rectangle light", "Light probes"];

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
			foreach (var line in (string[])["W A S D: fly", "Q E: down and up", "Shift, wheel: faster", "Right mouse button, M: look around", "G: boxes and axes", "L: edges of triangles", "F11: full screen", "F10: a second window"])
				commands.AddChild(panel, Text(line, 15));
			for (var i = 0; i < s_effects.Length; i++)
				commands.AddChild(panel, Text(" ", 15).Insert(new EffectLabel { Index = i }));
			commands.AddChild(panel, Text("5, 6 or 7 on: no MSAA", 15));
			if (app.HasResource<ModelAnimation>())
				commands.AddChild(panel, Text(" ", 15).Insert(new AnimationLabel()));

			EntityCommands Text(string value, ushort size) => commands.Spawn()
				.Insert(new Node())
				.Insert(new Text(value))
				.Insert(new TextFont { Size = size })
				.Insert(new TextColor(Color.White));
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Text, EffectLabel>> labels, Res<ActiveEffects> active, Local<Effects?> shown) =>
		{
			var on = active.Value.Value;
			if (shown.Value == on)
				return;
			shown.Value = on;
			foreach (var (label, text, effect) in labels)
			{
				var i = effect.Ref.Index;
				text.Ref.Value = $"{EffectKeysPlugin.Keys[i].Name}: {s_effects[i]} {(on.HasFlag((Effects)(1 << i)) ? "on" : "off")}";
				labels.SetChanged<Text>(label.Ref);
			}
		}).InStage(Stage.Update).Build();

		if (app.HasResource<ModelAnimation>())
		{
			app.AddSystem((Query<Data<Text>, With<AnimationLabel>> labels, Res<ModelAnimation> animation, Local<int> shown) =>
			{
				if (shown.Value == animation.Value.Index + 1)
					return;
				shown.Value = animation.Value.Index + 1;
				foreach (var (label, text) in labels)
				{
					text.Ref.Value = $"N: next animation ({animation.Value.Name})";
					labels.SetChanged<Text>(label.Ref);
				}
			}).InStage(Stage.Update).Build();
		}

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
