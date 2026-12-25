using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcsRender3d;

struct FrameTimeLabel;

struct AnimationLabel;

struct EffectLabel
{
	/// <summary>0 for the name of the group, 1 for its first effect.</summary>
	public int Line;
}

/// <summary>A panel over the scene: how long a frame takes, the keys, and which effects of one group are on.</summary>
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
			foreach (var line in (string[])["W A S D: fly", "Q E: down and up", "Shift, wheel: faster", "Right mouse button, M: look around", "G: boxes and axes", "L: edges of triangles", "F11: full screen", "F10: a second window", "Up, Down: choose an effect", "Enter: turn it on or off"])
				commands.AddChild(panel, Text(line, 15));
			// As many lines as the longest group has, so that the panel keeps its height, and one for MSAA.
			for (var i = 0; i < EffectGroups.All.Max(group => group.Effects.Length) + 2; i++)
				commands.AddChild(panel, Text(" ", 15).Insert(new EffectLabel { Line = i }));
			if (app.HasResource<ModelAnimation>())
				commands.AddChild(panel, Text(" ", 15).Insert(new AnimationLabel()));

			EntityCommands Text(string value, ushort size) => commands.Spawn()
				.Insert(new Node())
				.Insert(new Text(value))
				.Insert(new TextFont { Size = size })
				.Insert(new TextColor(Color.White));
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Text, EffectLabel>> labels, Res<ActiveEffects> active, Local<(Effects, Effects)?> shown) =>
		{
			var (on, chosen) = (active.Value.Value, active.Value.Chosen);
			if (shown.Value == (on, chosen))
				return;
			shown.Value = (on, chosen);
			var number = Array.FindIndex(EffectGroups.All, group => group.Effects.Any(one => one.Effect == chosen));
			var (name, effects) = EffectGroups.All[number];
			foreach (var (label, text, line) in labels)
			{
				var i = line.Ref.Line;
				text.Ref.Value = i == 0 ? $"{name}, {number + 1} of {EffectGroups.All.Length}:" : i <= effects.Length ? LineOf(effects[i - 1].Effect, effects[i - 1].Name)
					: i == effects.Length + 1 ? (on & EffectsPlugin.WithoutMsaa) == 0 ? "MSAA is on" : "MSAA is off, for one of them" : " ";
				labels.SetChanged<Text>(label.Ref);
			}

			string LineOf(Effects effect, string its)
			{
				var key = BitOperations.TrailingZeroCount((uint)effect);
				return $"{(effect == chosen ? "> " : "   ")}{its} {(on.HasFlag(effect) ? "on" : "off")}{(key < EffectKeysPlugin.Keys.Length ? $" ({EffectKeysPlugin.Keys[key].Name})" : "")}";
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
