using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>How gradients of borders, several shadows, clips with a margin and hidden nodes look.</summary>
public class UiNodeExtrasPaintTests : UiScene
{
	[GpuFact]
	public void AGradientOfABorderShowsInItsRing()
	{
		Start();
		Gradient fade = new() { Degrees = 90, Stops = [(0, Red), (1, Blue)] };
		var box = Box(10, 10, 80, 40, White).Set(new BorderGradient([fade]));
		box.Get<UiNode>().Border = new() { Left = Val.Px(10), Top = Val.Px(4), Right = Val.Px(10), Bottom = Val.Px(6) };
		Frames();
		Is(White, (20, 14), (79, 14), (50, 30), (20, 43));
		foreach (var (x, y) in new[] { (10, 10), (19, 30), (50, 13), (50, 44), (80, 30), (89, 49) })
			Near(Of(fade.ColorAt(x - 10 + 0.5f, 0, 80, 40)), At(x, y));
		Is(Black, (9, 30), (50, 9), (90, 30), (50, 50));

		// Round, and over a colour that shows through. The inner corner is round, too.
		box.Set(BorderRadius.All(20)).Set(new BorderColor(Green)).Set(new BorderGradient([new() { Stops = [(0, UiColor.Transparent), (1, Red)], Degrees = 90 }]));
		Frames();
		Is(Black, (11, 11));
		Near(Of(Green), At(10, 30), 4);
		Assert.InRange(At(88, 30).X, 245, 255);
		Is(White, (50, 30));
		// Without a border nothing.
		box.Get<UiNode>().Border = UiRect.Zero;
		box.SetChanged<UiNode>();
		Frames();
		Is(White, (50, 11), (11, 30));
	}

	[GpuFact]
	public void OfSeveralShadowsTheFirstIsOnTop()
	{
		Start();
		Box(20, 20, 20, 20, White).Set(new BoxShadow { Color = Red, OffsetX = 10, More = [new() { Color = Green, OffsetX = 20 }, new() { Color = Blue, OffsetX = 20, OffsetY = 20, SpreadRadius = 5 }] });
		Frames();
		Is(White, (39, 30));
		Is(Red, (40, 25), (49, 25));
		Is(Green, (50, 25), (59, 38));
		Is(Blue, (36, 42), (60, 38), (64, 64));
		Is(Black, (66, 64), (30, 45));
	}

	[GpuFact]
	public void AClipShowsWhatIsInItsMargin()
	{
		Start();
		var box = Box(20, 20, 40, 40, White);
		Clip(box);
		box.Get<UiNode>().OverflowClipMargin = OverflowClipMargin.PaddingBox.WithMargin(5);
		var child = Child(box, 200, 10, Red);
		Frames();
		Is(Red, (20, 25), (64, 25));
		Is(Black, (65, 25));
		// Turned, the shader cuts.
		box.Set(UiTransform.FromRotation(MathF.PI / 2));
		child.Get<UiNode>().Height = Val.Px(20);
		Frames();
		Is(Red, (50, 25), (50, 64));
		Is(Black, (50, 66));
	}

	[GpuFact]
	public void AHiddenNodeIsNotPaintedButForItsVisibleChildren()
	{
		Start();
		var box = Box(10, 10, 80, 80, White).Set(Visibility.Hidden).Set(new BoxShadow { Color = Red, SpreadRadius = 5 }).Set(new Outline { Color = Red, Width = 2 }).Set(new BorderColor(Green))
			.Set(new BackdropBlur { Radius = 3 }).Set(new Text("hidden")).Set(new TextColor(Red)).Set(new BorderGradient([new() { Stops = [(0, Red)] }]));
		box.Get<UiNode>().Border = UiRect.All(3);
		Box(0, 95, 100, 5, Blue);
		Frames();
		Is(Black, (5, 5), (8, 30), (11, 11), (50, 50));
		Is(Blue, (50, 97));
		Assert.All(Enumerable.Range(0, 90 * 100), i => Assert.Equal(new Vector4(0, 0, 0, 255), At(i % 100, i / 100)));
		box.Unset<Text>();
		Child(box, 10, 10, Green).Set(Visibility.Visible);
		Frames();
		Is(Green, (12, 12));
		Is(Black, (30, 12));
	}
}
