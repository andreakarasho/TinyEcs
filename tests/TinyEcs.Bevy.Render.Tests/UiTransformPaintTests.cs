using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a <see cref="UiTransform"/> makes of the pixels.</summary>
public sealed class UiTransformPaintTests : UiScene
{
	private const float Quarter = MathF.PI / 2;

	private static readonly Gradient Fade = new() { Degrees = 30, Stops = [(0, Red), (1, Blue)] };

	// The part of a pixel that a turned box covers, by samples.
	private static float Covered(int x, int y, Matrix3x2 to, params (Matrix3x2 To, Vector4 Edges)[] boxes)
	{
		const int samples = 16;
		var count = 0;
		for (var i = 0; i < samples * samples; i++)
		{
			var at = new Vector2(x + (i % samples + 0.5f) / samples, y + (i / samples + 0.5f) / samples);
			if (boxes.All(box =>
			{
				Matrix3x2.Invert(box.To * to, out var back);
				var p = Vector2.Transform(at, back);
				return p.X >= box.Edges.X && p.Y >= box.Edges.Y && p.X < box.Edges.Z && p.Y < box.Edges.W;
			}))
				count++;
		}
		return count / (float)(samples * samples);
	}

	private void IsCovered(float tolerance, params (Matrix3x2 To, Vector4 Edges)[] boxes)
	{
		for (var y = 0; y < 100; y++)
		for (var x = 0; x < 100; x++)
		{
			var covered = Covered(x, y, Matrix3x2.Identity, boxes) * 255;
			Assert.True(MathF.Abs(covered - At(x, y).X) < tolerance, $"({x}, {y}): {covered}, was {At(x, y).X}");
		}
	}

	private Vector4[] Picture() => Enumerable.Range(0, 100 * 100).Select(i => At(i % 100, i / 100)).ToArray();

	[GpuFact]
	public void ATurnedBoxHasSmoothEdges()
	{
		Start();
		Box(20, 40, 60, 20, White).Set(UiTransform.FromRotation(0.5f));
		Frames();
		IsCovered(64, (Matrix3x2.CreateRotation(0.5f, new(50)), new(20, 40, 80, 60)));
	}

	[GpuFact]
	public void AScaledBoxHasSharpEdges()
	{
		Start();
		// To (10, 30) - (90, 70), and beside it one that is smaller.
		Box(30, 40, 40, 20, Red).Set(UiTransform.FromScale(new(2)));
		Box(0, 0, 40, 20, Green).Set(UiTransform.FromScale(new(0.5f)));
		Frames();
		Is(Red, (10, 30), (89, 69), (10, 69), (50, 50));
		Is(Black, (9, 50), (90, 50), (50, 29), (50, 70));
		Is(Green, (10, 5), (29, 14));
		Is(Black, (9, 10), (30, 10), (20, 4), (20, 15));
	}

	[GpuFact]
	public void WhatIsOnlyMovedIsAsIfItWereLaidOutThere()
	{
		Vector4[] Paint(bool moves)
		{
			Start();
			var box = Box(moves ? 10 : 25, 10, 60, 40, White).Set(BorderRadius.All(7));
			if (moves)
				box.Set(UiTransform.FromXY(Val.Percent(25), default));
			Child(box, 50, 20).Set(new Text("Ag")).Set(new TextFont { Size = 14 }).Set(new TextColor(Red));
			Frames();
			var picture = Picture();
			Assert.Empty(_h.Render.App.GetResource<UiPainter>().List.Places);
			_h.Dispose();
			return picture;
		}
		Assert.Equal(Paint(false), Paint(true));
	}

	// One of everything that is painted, in the middle.
	private EntityView Everything(Handle<Image> image)
	{
		var all = Node(10, 10, 80, 80);
		all.Get<UiNode>().FlexWrap = FlexWrap.Wrap;
		all.Set(new BackgroundColor(new(40, 60, 80)));
		Child(all, 30, 20).Set(new UiGradient([Fade])).Set(new BorderRadius { TopLeft = 8, BottomRight = 5 });
		Child(all, 20, 20).Set(new UiGradient([new() { Conic = true, Center = new(0.4f, 0.5f), Stops = Fade.Stops }]));
		Child(all, 20, 20).Set(new UiGradient([new() { Radial = true, Center = new(0.4f, 0.5f), Stops = Fade.Stops }]));
		var bordered = Child(all, 25, 20, Green).Set(new BorderColor(Red)).Set(BorderRadius.All(6)).Set(new BorderSideColors { Top = Red, Right = Blue, Bottom = White, Left = Black });
		bordered.Get<UiNode>().Border = new(Val.Px(2), Val.Px(3), Val.Px(4), Val.Px(1));
		Child(all, 20, 15).Set(new UiImage { ImageData = image, SourceSize = new(2, 2), Tint = White });
		Child(all, 30, 15).Set(new Text("Ag")).Set(new TextFont { Size = 13 }).Set(new TextColor(White)).Set(new TextShadow { Offset = new(1, 2), Color = Black });
		var clip = Child(all, 30, 20, Blue);
		Clip(clip);
		Child(clip, 60, 10, Red);
		Child(all, 20, 10, White).Set(new Outline { Color = Red, Width = 2, Offset = 1 }).Set(new BoxShadow { Color = Black, BlurRadius = 4, OffsetX = 2, OffsetY = 3 });
		var scrolls = Child(all, 20, 20, Black);
		scrolls.Get<UiNode>().Overflow = Overflow.Scroll;
		scrolls.Set(new ScrollPosition()).Set(new UiScrollbar());
		Child(scrolls, 10, 60, Green);
		return all;
	}

	[GpuFact]
	public void EverythingTurnsWithItsNode()
	{
		Vector4[] Paint(UiTransform transform)
		{
			Start();
			Everything(_h.Images.Add(Image.FromPixels(2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]))).Set(transform);
			Frames();
			var picture = Picture();
			_h.Dispose();
			return picture;
		}

		var upright = Paint(UiTransform.Identity);
		Assert.True(upright.Distinct().Count() > 50);
		var turned = Paint(UiTransform.FromRotation(Quarter));
		var mirrored = Paint(UiTransform.FromScale(new(-1, 1)));
		for (var y = 0; y < 100; y++)
		for (var x = 0; x < 100; x++)
		{
			// The top left goes to the top right.
			Assert.True(Vector4.Distance(upright[y * 100 + x], turned[x * 100 + 99 - y]) < 8, $"({x}, {y}): {upright[y * 100 + x]}, turned {turned[x * 100 + 99 - y]}");
			Assert.True(Vector4.Distance(upright[y * 100 + x], mirrored[y * 100 + 99 - x]) < 8, $"({x}, {y}): {upright[y * 100 + x]}, mirrored {mirrored[y * 100 + 99 - x]}");
		}
	}

	[GpuFact]
	public void TurnedClipsCutWhatIsInThem()
	{
		Start();
		var outer = Node(20, 30, 60, 40).Set(UiTransform.FromRotation(0.4f));
		Clip(outer);
		var inner = Child(outer, 60, 40).Set(UiTransform.FromRotation(0.8f));
		Clip(inner);
		var child = Child(inner, 200, 200, White);
		// Back upright, but still under both.
		child.Set(UiTransform.FromRotation(-1.2f));
		child.Get<UiNode>().RelativeInsets = true;
		(child.Get<UiNode>().Left, child.Get<UiNode>().Top) = (Val.Px(-70), Val.Px(-80));
		Frames();
		var middle = new Vector2(50);
		IsCovered(70, (Matrix3x2.CreateRotation(0.4f, middle), new(20, 30, 80, 70)), (Matrix3x2.CreateRotation(1.2f, middle), new(20, 30, 80, 70)));
		Is(White, (50, 50));
	}

	[GpuFact]
	public void AClipThatIsOnlyScaledIsAScissor()
	{
		Start();
		var clip = Node(40, 40, 20, 20).Set(UiTransform.FromScale(new(2)));
		Clip(clip);
		Child(clip, 100, 100, Red);
		Frames();
		Is(Red, (30, 30), (69, 69));
		Is(Black, (70, 50), (50, 70), (29, 50));
	}

	[GpuFact]
	public void NothingShowsOfWhatHasNoSizeLeft()
	{
		Start();
		var flat = Box(10, 10, 80, 80, Red).Set(UiTransform.FromScale(new(0, 1)));
		Clip(flat);
		Child(flat, 50, 50, Green);
		Box(0, 0, 10, 10, Blue);
		Box(10, 10, 80, 80, Red).Set(new UiTransform { Scale = new(float.NaN), Rotation = float.PositiveInfinity, Translation = Val2.Px(float.NaN, 1e30f) });
		Frames();
		Is(Black, (50, 50), (10, 10));
		Is(Blue, (5, 5));
		IsSound();
	}

	private sealed class Fills : IUiPainter
	{
		public BoundingBox Box;
		public void Paint(ref UiPaintContext context) => Box = context.Box;
	}

	[GpuFact]
	public void APainterGetsTheUprightBox()
	{
		Start();
		var painter = new Fills();
		Node(20, 40, 60, 20).Set(new UiCustom { Data = painter }).Set(UiTransform.FromRotation(Quarter));
		Frames();
		Assert.Equal(new BoundingBox(40, 20, 20, 60), painter.Box);
	}

	[GpuFact]
	public void ABlurIsCutToTheTurnedBox()
	{
		Start();
		Box(0, 0, 100, 50, White);
		Node(20, 40, 60, 20).Set(new BackdropBlur { Radius = 6 }).Set(UiTransform.FromRotation(Quarter));
		Frames();
		Is(White, (38, 49), (62, 49));
		Is(Black, (38, 50), (62, 50));
		Assert.InRange(At(50, 49).X, 100, 200);
		Assert.InRange(At(50, 50).X, 60, 160);
	}
}
