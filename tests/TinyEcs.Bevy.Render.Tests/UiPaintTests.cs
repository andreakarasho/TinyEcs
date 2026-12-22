using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using WebGPU;
using static WebGPU.WebGPU;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The UI from entities to pixels.</summary>
public sealed class UiPaintTests : IDisposable
{
	private static readonly UiColor Red = UiColor.Red, Green = UiColor.Green, Blue = UiColor.Blue, White = UiColor.White, Black = UiColor.Black;

	private RenderHarness _h = null!;
	private int _z;

	// 100x100, one layout unit per pixel, black behind the UI.
	private void Start(bool camera = true, Color? clear = null, int size = 100)
	{
		_h = new(size, size, camera);
		_h.App.GetResource<ClearColor>().Value = clear ?? Color.Black;
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target } });
		_h.App.AddPlugin(new UiScrollbarPlugin());
	}

	public void Dispose() => _h?.Dispose();

	// Later ones over earlier ones.
	private EntityView Node(float x, float y, float width, float height) => _h.App.GetWorld().Entity()
		.Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(width), Height = Val.Px(height) })
		.Set(new GlobalZIndex(++_z));

	private EntityView Box(float x, float y, float width, float height, UiColor color) => Node(x, y, width, height).Set(new BackgroundColor(color));

	// In the flow of a parent, so that its clip applies.
	private EntityView Child(EntityView parent, float width, float height, UiColor? color = null)
	{
		var child = _h.App.GetWorld().Entity().Set(UiNode.Default with { Width = Val.Px(width), Height = Val.Px(height), FlexShrink = 0 });
		if (color is { } c)
			child.Set(new BackgroundColor(c));
		_h.App.GetWorld().AddChild(parent.ID, child.ID);
		return child;
	}

	private static void Clip(EntityView box) => box.Get<UiNode>().Overflow = Overflow.Clip;

	private void Frames(int count = 2)
	{
		for (var i = 0; i < count; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private Vector4 At(int x, int y)
	{
		var (r, g, b, a) = _h.Pixel(x, y);
		return new(r, g, b, a);
	}

	private static void Near(Vector4 expected, Vector4 actual, float tolerance = 1)
		=> Assert.True(Vector4.Abs(expected - actual) is var d && MathF.Max(MathF.Max(d.X, d.Y), MathF.Max(d.Z, d.W)) <= tolerance, $"expected {expected}, was {actual}");

	private static Vector4 Of(UiColor c) => new(c.R, c.G, c.B, c.A);

	private void Is(UiColor expected, params (int X, int Y)[] points)
	{
		foreach (var (x, y) in points)
			Assert.True(At(x, y) == Of(expected), $"({x}, {y}): expected {Of(expected)}, was {At(x, y)}");
	}

	// The part of a pixel for which `inside` holds, by samples.
	private static float Covered(int x, int y, Func<Vector2, bool> inside)
	{
		const int samples = 16;
		var count = 0;
		for (var i = 0; i < samples * samples; i++)
			if (inside(new Vector2(x + (i % samples + 0.5f) / samples, y + (i / samples + 0.5f) / samples)))
				count++;
		return count / (float)(samples * samples);
	}

	// Radii: top left, top right, bottom right, bottom left; x and y.
	private static bool InRounded(Vector2 p, float width, float height, params Vector2[] radii)
	{
		if (p.X < 0 || p.Y < 0 || p.X > width || p.Y > height)
			return false;
		Vector2[] fromCorner = [p, new(width - p.X, p.Y), new(width - p.X, height - p.Y), new(p.X, height - p.Y)];
		for (var i = 0; i < 4; i++)
			if (fromCorner[i].X < radii[i].X && fromCorner[i].Y < radii[i].Y && ((radii[i] - fromCorner[i]) / radii[i]).Length() > 1)
				return false;
		return true;
	}

	[GpuFact]
	public void RectFillsItsBox()
	{
		Start();
		Box(10, 20, 30, 40, Red);
		Frames();
		Is(Red, (10, 20), (39, 20), (10, 59), (39, 59), (25, 40));
		Is(Black, (9, 20), (40, 20), (10, 19), (10, 60));
	}

	[GpuFact]
	public void UiBlendsInSrgb()
	{
		Start();
		Box(10, 10, 20, 20, new UiColor(255, 255, 255, 128));
		Frames();
		Near(new(128, 128, 128, 255), At(20, 20));
	}

	[GpuFact]
	public void LaterCommandIsOnTop()
	{
		Start();
		Box(10, 10, 30, 30, Red);
		Box(20, 10, 30, 30, Green);
		Frames();
		Is(Red, (19, 20));
		Is(Green, (20, 20), (49, 20));
	}

	[GpuFact]
	public void LayoutUnitsArePixelsOfTheOutput()
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = 2;
		Box(10, 20, 30, 25, Red);
		Frames();
		Is(Red, (20, 40), (79, 89));
		Is(Black, (19, 40), (80, 40), (20, 90));
	}

	[GpuFact]
	public void RoundedCornerIsCut()
	{
		Start();
		Box(10, 10, 40, 40, Red).Set(BorderRadius.All(20));
		Frames();
		Is(Black, (10, 10), (49, 10), (10, 49), (49, 49));
		Is(Red, (30, 30), (30, 11), (11, 30));
		// Its edge is smooth.
		Assert.Contains(Enumerable.Range(10, 40), x => _h.Pixel(x, 14).R is > 30 and < 225);
	}

	[GpuFact]
	public void EachCornerHasItsRadius()
	{
		Start();
		// Two reach past the middle of the box.
		Box(10, 10, 40, 40, White).Set(new BorderRadius { TopLeft = 32, TopRight = 8, BottomRight = 30, BottomLeft = 0 });
		Frames();
		for (var y = 0; y < 40; y++)
		for (var x = 0; x < 40; x++)
		{
			var covered = Covered(x, y, p => InRounded(p, 40, 40, new(32), new(8), new(30), new(0)));
			Assert.True(MathF.Abs(covered * 255 - At(10 + x, 10 + y).X) < 25, $"({x}, {y}): {covered * 255}, was {At(10 + x, 10 + y).X}");
		}
	}

	private EntityView Bordered(float x, float y, float width, float height, UiRect border, UiColor color)
	{
		var box = Box(x, y, width, height, Blue).Set(new BorderColor(color));
		box.Get<UiNode>().Border = border;
		return box;
	}

	[GpuFact]
	public void BorderIsInside()
	{
		Start();
		Bordered(10, 10, 40, 40, UiRect.All(4), Red);
		Frames();
		Is(Black, (9, 30), (30, 9), (50, 30), (30, 50));
		Is(Red, (12, 30), (30, 12), (47, 30), (30, 47), (13, 13), (10, 10));
		Is(Blue, (14, 14), (18, 30), (45, 45));
	}

	[GpuFact]
	public void SidesHaveTheirOwnWidth()
	{
		Start();
		Bordered(10, 10, 60, 60, new UiRect { Left = Val.Px(2), Top = Val.Px(4), Right = Val.Px(8), Bottom = Val.Px(0) }, Red);
		Frames();
		Is(Red, (11, 40), (40, 13), (62, 40), (69, 40));
		Is(Blue, (12, 40), (40, 14), (61, 40), (40, 69));
	}

	[GpuFact]
	public void BorderSideColorsApply()
	{
		Start();
		Bordered(10, 10, 40, 40, UiRect.All(6), White).Set(new BorderSideColors { Top = Red, Right = Green, Bottom = White, Left = new UiColor(255, 255, 0) });
		Frames();
		Is(Red, (30, 12), (14, 11), (45, 11));
		Is(Green, (47, 30), (48, 14), (48, 45));
		Is(White, (30, 47), (14, 48));
		Is(new UiColor(255, 255, 0), (12, 30), (11, 14));
	}

	[GpuFact]
	public void SidesMeetOnTheLineBetweenTheirCorners()
	{
		Start();
		Bordered(10, 10, 60, 60, new UiRect { Left = Val.Px(3), Top = Val.Px(12), Right = Val.Px(0), Bottom = Val.Px(0) }, White)
			.Set(new BorderSideColors { Top = Red, Right = White, Bottom = White, Left = Green });
		Frames();
		Is(Red, (11, 12), (12, 18));
		Is(Green, (11, 18), (10, 13), (12, 23));
	}

	[GpuFact]
	public void RoundedBorderFollowsItsCorner()
	{
		Start();
		var box = Node(10, 10, 60, 50).Set(new BorderColor(White)).Set(BorderRadius.All(20));
		box.Get<UiNode>().Border = new UiRect { Left = Val.Px(4), Top = Val.Px(10), Right = Val.Px(10), Bottom = Val.Px(0) };
		Frames();
		for (var y = 0; y < 50; y++)
		for (var x = 0; x < 60; x++)
		{
			var covered = Covered(x, y, p => InRounded(p, 60, 50, new(20), new(20), new(20), new(20))
				&& !InRounded(p - new Vector2(4, 10), 46, 40, new(16, 10), new(10, 10), new(10, 20), new(16, 20)));
			Assert.True(MathF.Abs(covered * 255 - At(10 + x, 10 + y).X) < 30, $"({x}, {y}): {covered * 255}, was {At(10 + x, 10 + y).X}");
		}
	}

	public static TheoryData<Gradient> Gradients => new()
	{
		new Gradient { Degrees = 90, Stops = [(0, Red), (1, Blue)] },
		new Gradient { Degrees = 37, Stops = [(0.2f, Red), (0.5f, Green), (0.5f, Blue), (0.9f, White)] },
		new Gradient { Radial = true, Center = new(0.25f, 0.5f), Stops = [(0, Red), (0.6f, White), (1, Blue)] },
		new Gradient { Radial = true, Circle = true, Center = new(0.5f, 1), Stops = [(0, Red), (1, Blue)] },
		new Gradient { Degrees = 90, Stops = Enumerable.Range(0, 300).Select(i => (i / 299f, new UiColor(i * 37 % 256, i % 256, 255 - i % 256))).ToArray() },
	};

	[GpuTheory]
	[MemberData(nameof(Gradients))]
	public void GradientMatchesColorAt(Gradient gradient)
	{
		Start();
		// One before it, so that its stops are not the first.
		Node(0, 0, 5, 5).Set(new UiGradient([new Gradient { Stops = [(0, Green), (1, Green)] }]));
		Node(10, 20, 80, 60).Set(new UiGradient([gradient]));
		Frames();
		foreach (var (x, y) in new[] { (0, 0), (20, 11), (40, 30), (55, 48), (79, 59) })
			Near(Of(gradient.ColorAt(x + 0.5f, y + 0.5f, 80, 60)), At(10 + x, 20 + y), 2);
	}

	[GpuFact]
	public void GradientToTransparentIsPremultiplied()
	{
		Start(camera: false, clear: Color.White);
		Node(0, 0, 100, 100).Set(new UiGradient([new Gradient { Degrees = 90, Stops = [(0, Red), (1, UiColor.Transparent)] }]));
		Frames();
		// Red over white: no grey of the transparent stop's black.
		foreach (var x in new[] { 10, 50, 90 })
		{
			var white = (x + 0.5f) / 100 * 255;
			Near(new(255, white, white, 255), At(x, 50), 2);
		}
	}

	[GpuFact]
	public void ShadowFadesOut()
	{
		Start();
		Node(40, 40, 20, 20).Set(new BoxShadow { Color = White, BlurRadius = 6 });
		Frames();
		Assert.True(At(50, 50).X > 250);
		var row = Enumerable.Range(0, 100).Select(x => At(x, 50).X).ToArray();
		Assert.InRange(row[61], 1, 127);
		Assert.Equal(0, row[60 + 18]);
		// Half at the edge, and only falling.
		Assert.InRange((row[59] + row[60]) / 2, 125, 131);
		for (var x = 50; x < 99; x++)
			Assert.True(row[x] >= row[x + 1]);
	}

	[GpuFact]
	public void OffsetAndSpreadApply()
	{
		Start();
		Node(20, 20, 20, 20).Set(new BoxShadow { Color = White, OffsetX = 10, OffsetY = 5, SpreadRadius = 3 });
		Frames();
		// Without a blur it is the box, moved and grown.
		Is(White, (27, 22), (52, 22), (27, 47), (52, 47));
		Is(Black, (26, 30), (53, 30), (40, 21), (40, 48));
	}

	[GpuFact]
	public void ShadowOfARoundBoxIsRound()
	{
		Start();
		Node(30, 30, 40, 40).Set(new BoxShadow { Color = White, BlurRadius = 4 }).Set(new BorderRadius { TopLeft = 20, TopRight = 20, BottomRight = 20 });
		Frames();
		var reference = new Vector4[100 * 100];
		for (var y = 0; y < 100; y++)
		for (var x = 0; x < 100; x++)
			reference[y * 100 + x] = new(Covered(x - 30, y - 30, p => InRounded(p, 40, 40, new(20), new(20), new(20), new(0))) * 255);
		Blur(reference, 0, 0, 100, 100, 2);
		for (var y = 20; y < 80; y++)
		for (var x = 20; x < 80; x++)
			Assert.True(MathF.Abs(reference[y * 100 + x].X - At(x, y).X) < 4, $"({x}, {y}): {reference[y * 100 + x].X}, was {At(x, y).X}");
	}

	[GpuFact]
	public void NestedScissorsIntersect()
	{
		Start();
		var outer = Node(10, 10, 40, 40);
		Clip(outer);
		var inner = Child(outer, 80, 20);
		Clip(inner);
		Child(inner, 90, 90, Red);
		Frames();
		Is(Red, (10, 10), (49, 29));
		Is(Black, (50, 10), (10, 30), (9, 10));
	}

	[GpuFact]
	public void ScissorEndRestoresTheOuterClip()
	{
		Start();
		var outer = Node(10, 10, 40, 40);
		Clip(outer);
		outer.Get<UiNode>().FlexDirection = FlexDirection.Column;
		var inner = Child(outer, 10, 10);
		Clip(inner);
		Child(inner, 90, 90, Red);
		Child(outer, 90, 90, Green);
		Box(60, 0, 40, 5, Blue);
		Frames();
		Is(Red, (19, 19));
		Is(Black, (20, 19), (50, 30), (30, 50));
		Is(Green, (10, 20), (49, 49));
		Is(Blue, (99, 0));
	}

	[GpuFact]
	public void EmptyScissorPaintsNothing()
	{
		Start();
		var clip = Node(10, 10, 0, 40);
		Clip(clip);
		var called = 0;
		Child(clip, 50, 50, Red).Set(new BackdropBlur { Radius = 3 }).Set(new UiCustom { Data = new Painter(_ => called++) });
		// Its clip is off the output.
		var outside = Node(100, 10, 50, 50);
		Clip(outside);
		Child(outside, 50, 50, Red);
		Box(80, 80, 10, 10, Green);
		Frames();
		for (var x = 0; x < 100; x++)
			Is(Black, (x, 30));
		Is(Green, (85, 85));
		Assert.Equal(0, called);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void ScrollbarPaintsOverItsContentAndUnderALaterWindow(bool horizontal)
	{
		Start();
		var list = Box(10, 10, 60, 60, White);
		ref var node = ref list.Get<UiNode>();
		node.OverflowX = horizontal ? Overflow.Scroll : Overflow.Clip;
		node.OverflowY = horizontal ? Overflow.Clip : Overflow.Scroll;
		list.Set(new ScrollPosition()).Set(new UiScrollbar { Style = UiScrollbarStyle.Flat }).Set(new UiScrollbarColors { Thumb = Green, Track = Blue });
		Child(list, 200, 200, Red);
		// Over the first half of the bar.
		if (horizontal)
			Box(5, 60, 10, 20, White);
		else
			Box(60, 5, 20, 10, White);
		Frames(4);

		(int X, int Y) Bar(int along) => horizontal ? (along, 66) : (66, along);
		Is(Red, (30, 30));
		Is(Green, Bar(20));
		Is(Blue, Bar(60));
		Is(White, Bar(12));
	}

	// A picture with something in every part: what the blur gets.
	private void Pattern()
	{
		Box(0, 0, 50, 100, White);
		Box(20, 30, 45, 12, Red);
		Box(70, 0, 7, 100, Green);
		Box(0, 80, 100, 5, new UiColor(40, 90, 200));
	}

	private Vector4[] Picture()
	{
		var picture = new Vector4[100 * 100];
		for (var i = 0; i < picture.Length; i++)
			picture[i] = At(i % 100, i / 100);
		return picture;
	}

	// A Gaussian blur of the pixels of a box, which sees none outside it.
	private static void Blur(Vector4[] picture, int left, int top, int right, int bottom, float sigma)
	{
		var reach = (int)MathF.Ceiling(sigma * 3);
		foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
		{
			var source = (Vector4[])picture.Clone();
			for (var y = top; y < bottom; y++)
			for (var x = left; x < right; x++)
			{
				var (sum, total) = (Vector4.Zero, 0f);
				for (var i = -reach; i <= reach; i++)
				{
					var weight = MathF.Exp(-i * i / (2 * sigma * sigma));
					sum += weight * source[Math.Clamp(y + dy * i, top, bottom - 1) * 100 + Math.Clamp(x + dx * i, left, right - 1)];
					total += weight;
				}
				picture[y * 100 + x] = sum / total;
			}
		}
	}

	private void Matches(Vector4[] expected, float tolerance = 2)
	{
		for (var i = 0; i < expected.Length; i++)
			Assert.True(Vector4.Distance(expected[i], At(i % 100, i / 100)) <= tolerance * 2, $"({i % 100}, {i / 100}): expected {expected[i]}, was {At(i % 100, i / 100)}");
	}

	[GpuFact]
	public void BackdropBlursOnlyInsideItsBox()
	{
		Start();
		Box(0, 0, 50, 100, White);
		Node(30, 30, 40, 40).Set(new BackdropBlur { Radius = 4 });
		Frames();
		// Sharp above, below and beside it.
		Is(White, (49, 29), (49, 70), (29, 50));
		Is(Black, (50, 29), (50, 70), (70, 50));
		Assert.InRange(At(49, 50).X, 128, 150);
		Assert.InRange(At(50, 50).X, 105, 127);
		Near(new(255), At(31, 50), 2);
	}

	[GpuFact]
	public void OverlappingBackdropsBlurWhatIsPaintedSoFar()
	{
		Start();
		Pattern();
		Frames();
		Is(White, (5, 50));
		var expected = Picture();

		Node(10, 20, 50, 50).Set(new BackdropBlur { Radius = 3 });
		Node(40, 10, 40, 80).Set(new BackdropBlur { Radius = 6 });
		Node(5, 5, 20, 10).Set(new BackdropBlur { Radius = 1 });
		Blur(expected, 10, 20, 60, 70, 3);
		Blur(expected, 40, 10, 80, 90, 6);
		Blur(expected, 5, 5, 25, 15, 1);
		Frames();
		Matches(expected);

		// Painted after the last blur, so sharp, and blurred by the next.
		Box(60, 60, 10, 10, Red);
		Node(55, 55, 12, 30).Set(new BackdropBlur { Radius = 2 });
		for (var i = 0; i < expected.Length; i++)
			if (i % 100 is >= 60 and < 70 && i / 100 is >= 60 and < 70)
				expected[i] = Of(Red);
		Blur(expected, 55, 55, 67, 85, 2);
		Frames();
		Matches(expected);
	}

	[GpuFact]
	public void BackdropPastTheOutputBlursWhatIsOnIt()
	{
		Start();
		Pattern();
		Frames();
		Is(White, (5, 50));
		var expected = Picture();
		Node(-20, -30, 60, 60).Set(new BackdropBlur { Radius = 4 });
		Node(60, 70, 500, 500).Set(new BackdropBlur { Radius = 5 });
		Blur(expected, 0, 0, 40, 30, 4);
		Blur(expected, 60, 70, 100, 100, 5);
		Frames();
		Matches(expected);
	}

	[GpuFact]
	public void BackdropIsCutByItsClip()
	{
		Start();
		Pattern();
		Frames();
		Is(White, (5, 50));
		var expected = Picture();
		var blurred = (Vector4[])expected.Clone();
		// Scrolled out: nothing of it shows.
		var empty = Node(80, 20, 10, 10);
		Clip(empty);
		Child(empty, 10, 10);
		Child(empty, 10, 10).Set(new BackdropBlur { Radius = 2 });
		var clip = Node(20, 20, 40, 40);
		Clip(clip);
		Child(clip, 70, 50).Set(new BackdropBlur { Radius = 4 });
		Blur(blurred, 20, 20, 90, 70, 4);
		for (var i = 0; i < expected.Length; i++)
			if (i % 100 is >= 20 and < 60 && i / 100 is >= 20 and < 60)
				expected[i] = blurred[i];
		Frames();
		Matches(expected);
	}

	[GpuFact]
	public void BackdropIsRoundedAndUnderItsOwnColour()
	{
		Start();
		Box(0, 0, 50, 100, White);
		Box(0, 0, 100, 32, Green);
		Node(30, 30, 40, 40).Set(new BackdropBlur { Radius = 6 }).Set(BorderRadius.All(20)).Set(new BackgroundColor(new UiColor(255, 0, 0, 128)));
		Frames();
		// Sharp in what the corners leave out.
		Is(Green, (30, 31), (69, 31));
		Is(White, (30, 32), (30, 69));
		Is(Black, (69, 32), (69, 69));
		var (r, g, _, _) = _h.Pixel(50, 50);
		Assert.InRange(g, 50, 64);
		Assert.InRange(r - g, 127, 129);
	}

	[GpuFact]
	public void BackdropOverNothingStaysTransparent()
	{
		Start(camera: false, clear: Color.Transparent);
		Box(20, 0, 30, 100, new UiColor(255, 255, 255, 128));
		Frames();
		var expected = Picture();
		Assert.Equal(Vector4.Zero, expected[0]);
		Near(new(128), expected[30]);
		Node(10, 10, 60, 60).Set(new BackdropBlur { Radius = 4 });
		Blur(expected, 10, 10, 70, 70, 4);
		Frames();
		Matches(expected);
	}

	[GpuFact]
	public void WideBlurIsSmooth()
	{
		Start(size: 400);
		// Lines of one pixel, one in two: grey under any blur of more than that.
		for (var x = 0; x < 400; x += 2)
			Box(x, 0, 1, 400, White);
		Node(0, 0, 400, 400).Set(new BackdropBlur { Radius = 60 });
		Frames();
		// Away from the edges, where the outermost pixel counts for all beyond it.
		for (var x = 185; x < 215; x++)
			Assert.InRange(At(x, 200).X, 122, 133);
	}

	private sealed class WrongPainter : IUiPainter
	{
		public bool Wrong = true;

		public void Paint(ref UiPaintContext context)
		{
			if (Wrong)
				wgpuRenderPassEncoderDraw(context.Pass, 3, 1, 0, 0); // without a pipeline
		}
	}

	// Gives the test what it was called with, and fills its box with green when it has a pipeline.
	private sealed unsafe class Painter(Action<BoundingBox> called) : IUiPainter
	{
		private readonly App? _render;
		private readonly Handle<Shader> _shader;
		private int _layout = -1;

		public Vector2 PixelsPerUnit;

		public Painter(RenderHarness h, Action<BoundingBox> called) : this(called)
		{
			_render = h.Render.App;
			_shader = h.Shaders.Add(new Shader
			{
				Source = """
					@vertex fn vertex(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
						return vec4f(f32(i & 1u) * 4.0 - 1.0, f32(i >> 1u) * 4.0 - 1.0, 0, 1);
					}
					@fragment fn fragment() -> @location(0) vec4f { return vec4f(0, 1, 0, 1); }
					""",
			});
		}

		public void Paint(ref UiPaintContext context)
		{
			PixelsPerUnit = context.PixelsPerUnit;
			called(context.Box);
			if (_render is null)
				return;
			var pipelines = _render.GetResource<PipelineCache>();
			if (_layout < 0)
				_layout = pipelines.AddLayout([]);
			Assert.True(pipelines.TryGet(new(_shader, _shader, 0, _layout, WGPUTextureFormat.RGBA8Unorm, 1, PipelineCache.Blend), out var pipeline));
			wgpuRenderPassEncoderSetPipeline(context.Pass, pipeline);
			wgpuRenderPassEncoderDraw(context.Pass, 3, 1, 0, 0);
			// The next thing the UI paints is not to notice.
			wgpuRenderPassEncoderSetScissorRect(context.Pass, 0, 0, 1, 1);
		}
	}

	[GpuFact]
	public void CustomNullIsSkipped()
	{
		Start();
		Box(10, 10, 40, 40, Red);
		Node(10, 10, 40, 40).Set(new UiCustom());
		Node(10, 10, 40, 40).Set(new UiCustom { Data = "not a painter" });
		Box(30, 10, 40, 40, Blue);
		Frames();
		Is(Red, (15, 15));
		Is(Blue, (40, 20));
	}

	[GpuFact]
	public void CustomPainterIsCalledInOrder()
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = 0.5f;
		var called = new List<BoundingBox>();
		Box(20, 20, 80, 80, Red);
		var painter = new Painter(_h, called.Add);
		Node(40, 40, 100, 40).Set(new UiCustom { Data = painter });
		Box(100, 20, 60, 80, Blue);
		Frames(1);
		Assert.Equal([new BoundingBox(20, 20, 50, 20)], called);
		Assert.Equal(new Vector2(0.5f), painter.PixelsPerUnit);
		Is(Red, (19, 30), (30, 19), (30, 40));
		Is(Green, (20, 20), (49, 39));
		Is(Blue, (50, 30), (79, 10), (79, 49));
	}

	[GpuFact]
	public void CustomPainterIsCutByItsClipAndSkippedOutsideIt()
	{
		Start();
		var called = new List<BoundingBox>();
		var clip = Node(80, 80, 40, 40);
		Clip(clip);
		clip.Get<UiNode>().FlexDirection = FlexDirection.Column;
		Child(clip, 300, 10).Set(new UiCustom { Data = new Painter(_h, called.Add) });
		Child(clip, 10, 20, Red);
		// Right beside its clip.
		clip = Node(50, 50, 10, 10);
		Clip(clip);
		Child(clip, 10, 10);
		Child(clip, 10, 10).Set(new UiCustom { Data = new Painter(_ => Assert.Fail("called")) });
		Frames(1);
		Assert.Equal([new BoundingBox(80, 80, 300, 10)], called);
		Is(Green, (80, 80), (99, 89));
		Is(Red, (80, 90));
		Is(Black, (79, 80), (99, 90));
	}

	[GpuFact]
	public void PainterThatThrowsIsReportedOnceAndTheUiGoesOn()
	{
		Start();
		Box(10, 10, 40, 40, Red);
		Node(10, 10, 40, 40).Set(new UiCustom { Data = new Painter(_ => throw new InvalidOperationException("boom")) });
		Box(30, 10, 40, 40, Blue);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Is(Red, (15, 15));
		Is(Blue, (40, 20));
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal((nameof(Painter), "boom"), (source, error.Message));
	}

	[GpuFact]
	public void WrongDrawOfAPainterIsNamedAndTheNextFramesGoOn()
	{
		Start();
		Box(10, 10, 40, 40, Red);
		var painter = new WrongPainter();
		Node(10, 10, 40, 40).Set(new UiCustom { Data = painter });
		Box(30, 10, 40, 40, Blue);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal("ui painter", Assert.Single(_h.Errors).Source);
		painter.Wrong = false;
		_h.Frame();
		Is(Red, (15, 15));
		Is(Blue, (40, 20));
	}

	[GpuFact]
	public void BackdropTheGpuHasNoRoomForIsSkipped()
	{
		Start();
		var device = RenderHarness.Device;
		using var backdrop = new UiBackdrop(device, _h.Render.App.GetResource<PipelineCache>(), _h.Shaders, default);
		backdrop.Fit(device.MaxTextureSize + 1, 10);
		Assert.False(backdrop.Begin(_h.Render.App.GetResource<RenderFrame>(), default, new(0, 0, 10, 10), default, 0));
		_h.Frame();
		Assert.StartsWith("ui backdrop", _h.Errors[0].Source);
	}

	[GpuFact]
	public void PainterOfABoxTooLargeForTheGpuIsReported()
	{
		Start();
		Node(10, 10, 40, RenderHarness.Device.MaxTextureSize + 100).Set(new UiCustom { Data = new Painter(_ => Assert.Fail("called")) });
		Box(30, 10, 40, 40, Blue);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Is(Blue, (40, 20));
		Assert.Equal(nameof(Painter), Assert.Single(_h.Errors).Source);
	}

	[GpuFact]
	public void PainterOfAGrowingBoxIsReportedOnce()
	{
		Start();
		var node = Node(10, 10, 40, 0).Set(new UiCustom { Data = new Painter(_ => Assert.Fail("called")) });
		for (var i = 0; i < 3; i++)
		{
			var grown = node.Get<UiNode>() with { Height = Val.Px(RenderHarness.Device.MaxTextureSize + 100 + i) };
			_h.App.GetWorld().Set(node.ID, grown);
			_h.Frame();
		}
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void NodesWithHostileNumbersLeaveTheRest()
	{
		Start();
		var endless = Box(50, 10, float.PositiveInfinity, 20, Red);
		Clip(endless);
		var nowhere = Box(float.NaN, 40, 20, 20, White);
		Clip(nowhere);
		var inner = Child(nowhere, 10, 10, White);
		Clip(inner);
		Child(inner, 10, 10, White);
		Box(10, 70, 40, 20, Green).Set(BorderRadius.All(float.PositiveInfinity));
		Frames();
		Is(Red, (50, 10), (99, 29));
		Is(Black, (49, 20), (10, 70), (49, 89));
		Is(Green, (30, 80), (11, 80));
	}

	[GpuTheory]
	[InlineData(float.PositiveInfinity)]
	[InlineData(3e38f)]
	[InlineData(float.NaN)]
	[InlineData(-1)]
	public void HostileBlurIsPaintedWithoutAnError(float radius)
	{
		Start();
		Box(0, 0, 100, 100, Red);
		Node(10, 10, 40, 40).Set(new BackdropBlur { Radius = radius });
		Node(60, 60, 20, 20).Set(new BoxShadow { Color = Green, BlurRadius = radius });
		Box(90, 90, 10, 10, Blue);
		Frames();
		Near(Of(Red), At(30, 30));
		Is(Blue, (95, 95));
	}

	[GpuFact]
	public void UiCoversEveryCamera()
	{
		Start();
		_h.SpawnCamera(5, ClearColorConfig.Custom(Color.Red));
		_h.SpawnCamera(-5, ClearColorConfig.Custom(Color.Green));
		Box(10, 10, 20, 20, Blue);
		Frames();
		Is(Blue, (20, 20));
		Is(Red, (50, 50));
	}

	[GpuFact]
	public void UiWithoutACameraIsPaintedAndClearedAgain()
	{
		Start(camera: false);
		var box = Box(10, 10, 20, 20, Blue);
		Frames();
		Is(Blue, (20, 20));
		Is(Black, (50, 50));

		_h.App.GetWorld().Delete(box.ID);
		Box(40, 40, 20, 20, Red);
		Frames();
		Is(Black, (20, 20));
		Is(Red, (50, 50));

		_h.App.AddSystem((Commands commands, Query<Data<UiNode>> nodes) =>
		{
			foreach (var (entity, _) in nodes)
				commands.Entity(entity.Ref).Despawn();
		}).InStage(Stage.Update).Build();
		Frames();
		Is(Black, (50, 50));
	}

	[GpuFact]
	public void OutputThatIsNotThereIsSkipped()
	{
		Start(camera: false);
		Box(10, 10, 20, 20, Blue);
		Frames();
		_h.Images.Remove(_h.Target);
		Frames();

		// The primary window, when there is none.
		using var h = new RenderHarness();
		h.App.AddPlugin(new UiRenderPlugin());
		h.App.GetWorld().Entity().Set(UiNode.Default with { Width = Val.Px(20), Height = Val.Px(20) }).Set(new BackgroundColor(Red));
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((0, 0, 0, 255), h.Pixel(5, 5));
	}

	[GpuFact]
	public void OutputMayChangeItsSize()
	{
		Start(camera: false);
		Box(10, 10, 20, 20, Blue).Set(new BackdropBlur { Radius = 2 });
		Frames();
		foreach (var size in new[] { 40, 300, 100 })
		{
			var target = _h.Images.GetMut(_h.Target);
			(target.Width, target.Height) = (size, size);
			Frames();
			if (size == 100)
				Is(Blue, (10, 10), (29, 29));
		}
	}

	[GpuFact]
	public void PluginBeforeTheRenderPluginIsReported()
	{
		var app = new App(ThreadingMode.Single);
		var errors = new List<string>();
		app.SetErrorHandler((source, error) => errors.Add($"{source}: {error.Message}"));
		app.AddPlugin(new UiRenderPlugin());
		app.AddPlugin(new RenderPlugin { Device = RenderHarness.Device });
		app.Update();
		app.Update();
		app.GetResource<RenderApp>().Dispose();
		Assert.Contains("RenderPlugin", Assert.Single(errors));
	}

	// One of everything that is painted.
	private void Everything()
	{
		Pattern();
		Bordered(5, 5, 50, 50, UiRect.All(3), Red).Set(BorderRadius.All(9)).Set(new BoxShadow { Color = Black, BlurRadius = 6 });
		Node(20, 20, 50, 50).Set(new BackdropBlur { Radius = 4 }).Set(new UiGradient([new Gradient { Stops = [(0, Red), (1, UiColor.Transparent)] }]));
		Node(30, 30, 50, 50).Set(new BackdropBlur { Radius = 2 }).Set(new UiCustom { Data = new Painter(_h, _ => { }) });
		var clip = Node(40, 40, 30, 30);
		Clip(clip);
		Child(clip, 50, 50, Green);
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		Start();
		Everything();
		Stage begin = Stage.Custom("Begin"), end = Stage.Custom("End");
		long before = 0, allocated = 0;
		_h.App.AddStage(begin).After(Stage.Last).Before(RenderStages.Extract);
		_h.App.AddStage(end).After(RenderStages.Render);
		_h.App.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); }).InStage(begin).Build();
		_h.App.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; }).InStage(end).Build();
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		allocated = 0;
		for (var i = 0; i < 100; i++)
			_h.App.Update();
		Assert.Equal(0, allocated);
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public unsafe void EveryGpuObjectIsReleased()
	{
		static string Kept()
		{
			WGPUGlobalReport report;
			wgpuDevicePoll(RenderHarness.Device.Device, true, null);
			wgpuGenerateReport(RenderHarness.Device.Instance, &report);
			ref var hub = ref report.hub;
			return $"textures {hub.textures.numAllocated}, views {hub.textureViews.numAllocated}, buffers {hub.buffers.numAllocated}, groups {hub.bindGroups.numAllocated}, "
				+ $"layouts {hub.bindGroupLayouts.numAllocated}/{hub.pipelineLayouts.numAllocated}, samplers {hub.samplers.numAllocated}, "
				+ $"shaders {hub.shaderModules.numAllocated}, pipelines {hub.renderPipelines.numAllocated}, commands {hub.commandBuffers.numAllocated}";
		}

		var before = Kept();
		Start();
		Everything();
		Frames();
		var warm = Kept();
		// Larger backdrops for a while, and back.
		var large = Node(0, 0, 100, 100).Set(new BackdropBlur { Radius = 4 });
		Frames();
		_h.App.GetWorld().Delete(large.ID);
		Frames(10);
		Assert.Equal(warm, Kept());
		_h.Dispose();
		Assert.Equal(before, Kept());
	}
}
