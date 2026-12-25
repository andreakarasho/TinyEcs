using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

public class UiPaintListTests
{
	private static readonly UiColor Red = UiColor.Red, Green = UiColor.Green, Blue = UiColor.Blue;

	private sealed class NoPainter : IUiPainter
	{
		public void Paint(ref UiPaintContext context) { }
	}

	private readonly List<RenderCommand> _commands = new();
	private readonly ExtractedUi _ui = new() { LogicalSize = new(100, 100) };
	private readonly UiPaintList _list = new(new(Measurer(), new(256)), new(null!));

	private static FontTextMeasurer Measurer()
	{
		var fonts = new UiFontRegistry();
		fonts.Register(0, FontTests.Roboto);
		return new(fonts);
	}

	private static RenderCommand Command(RenderCommandType type, float x, float y, float width, float height, uint id = 1)
		=> new() { CommandType = type, BoundingBox = new(x, y, width, height), Id = id };

	private void Rect(float x, float y, float width, float height, UiColor? color = null, CornerRadius radius = default)
		=> _commands.Add(Command(RenderCommandType.Rectangle, x, y, width, height) with
		{
			Rectangle = new() { BackgroundColor = color ?? Red, CornerRadius = radius },
		});

	private void Clip(float x, float y, float width, float height, uint id = 1, bool scrolls = false)
		=> _commands.Add(Command(RenderCommandType.ScissorStart, x, y, width, height, id) with { Scroll = new() { Vertical = scrolls } });

	private void EndClip(uint id = 1) => _commands.Add(Command(RenderCommandType.ScissorEnd, 0, 0, 0, 0, id));

	private void Build(int width = 100, int height = 100)
	{
		_ui.Commands = _commands.ToArray();
		_ui.Count = _commands.Count;
		_list.Build(_ui, width, height);
	}

	private UiQuad OnlyQuad()
	{
		Build();
		return Assert.Single(_list.Quads);
	}

	// Every quad in paint order, with the clip it is painted under.
	private List<(UiScissor Scissor, UiQuad Quad)> Painted()
	{
		var painted = new List<(UiScissor, UiQuad)>();
		foreach (var step in _list.Steps)
			if (step.Kind == UiStepKind.Quads)
				for (var i = 0; i < step.Count; i++)
					painted.Add((step.Scissor, _list.Quads[step.First + i]));
		Assert.Equal(_list.Quads, painted.Select(p => p.Item2));
		return painted;
	}

	private static Vector4 Straight(Vector4 premultiplied) => new(premultiplied.AsVector3() / premultiplied.W, premultiplied.W);

	[Fact]
	public void QuadLayoutFitsWgsl()
	{
		Assert.Equal(0, Marshal.SizeOf<UiQuad>() % 16);
		foreach (var vector in new[] { "Box", "Radii", "Color", "RightColor", "BottomColor", "LeftColor", "Widths", "Gradient" })
			Assert.Equal(0, (int)Marshal.OffsetOf<UiQuad>(vector) % 16);
		Assert.Equal(128, (int)Marshal.OffsetOf<UiQuad>("Kind"));
		Assert.Equal(140, (int)Marshal.OffsetOf<UiQuad>("StopCount"));
		Assert.Equal(32, Marshal.SizeOf<UiStop>());
	}

	[Fact]
	public void BoxesArePhysicalPixels()
	{
		Rect(10, 20, 30, 40, radius: new(1, 2, 3, 4));
		Build(200, 200);
		var quad = Assert.Single(_list.Quads);
		Assert.Equal(new Vector4(20, 40, 80, 120), quad.Box);
		// Top left, top right, bottom right, bottom left.
		Assert.Equal(new Vector4(2, 4, 8, 6), quad.Radii);
		Assert.Equal(new UiScissor(0, 0, 200, 200), Assert.Single(_list.Steps).Scissor);

		_ui.UiScale = 2;
		Build(200, 200);
		Assert.Equal(new Vector4(10, 20, 40, 60), _list.Quads[0].Box);
	}

	[Fact]
	public void NeighboursMeetOnAPixelAndThinLinesStay()
	{
		Rect(0, 0, 10.4f, 10);
		Rect(10.4f, 0, 10, 10);
		Rect(30.6f, 0, 0.3f, 10);
		Build();
		Assert.Equal(_list.Quads[0].Box.Z, _list.Quads[1].Box.X);
		Assert.Equal(1, _list.Quads[2].Box.Z - _list.Quads[2].Box.X);
	}

	[Fact]
	public void BoxWithoutSizePaintsNothing()
	{
		Rect(10, 10, 0, 10);
		Rect(10, 10, 10, -1);
		Build();
		Assert.Empty(_list.Steps);
		Build(0, 0);
		Assert.Empty(_list.Steps);
	}

	[Fact]
	public void ColoursArePremultiplied()
	{
		Rect(0, 0, 10, 10, new UiColor(255, 0, 51, 102));
		Assert.Equal(0, Vector4.Distance(new(0.4f, 0, 0.08f, 0.4f), OnlyQuad().Color), 1e-5f);
	}

	[Fact]
	public void RadiiTooLargeShrinkTogether()
	{
		Rect(0, 0, 40, 20, radius: CornerRadius.All(100));
		Assert.Equal(new Vector4(10), OnlyQuad().Radii);
	}

	[Fact]
	public void UnequalRadiiShrinkInProportion()
	{
		Rect(0, 0, 40, 20, radius: new(100, 5, 5, 5));
		var fit = 20 / 105f;
		Assert.Equal(0, Vector4.Distance(new Vector4(100, 5, 5, 5) * fit, OnlyQuad().Radii), 1e-4f);
	}

	// Both corners are at 10.5, but for the error of a float.
	[Fact]
	public void RootCornerRoundsAsTheEdgeOfItsNeighbour()
	{
		var corner = MathF.BitDecrement(10.5f);
		Rect(0, 0, 10.5f, 10.5f);
		_commands.Add(Command(RenderCommandType.Rectangle, corner, corner, 10, 10) with
		{
			Rectangle = new() { BackgroundColor = Red }, Window = new(corner, corner),
		});
		Build();
		Assert.Equal((11f, 11f), (_list.Quads[0].Box.Z, _list.Quads[0].Box.W));
		Assert.Equal(new Vector4(11, 11, 21, 21), _list.Quads[1].Box);
	}

	[Fact]
	public void RunsFollowThePublishedOrder()
	{
		Rect(0, 0, 10, 10, Red);
		Rect(0, 0, 10, 10, Green);
		Rect(0, 0, 10, 10, Blue);
		Build();
		var step = Assert.Single(_list.Steps);
		Assert.Equal((UiStepKind.Quads, 0, 3), (step.Kind, step.First, step.Count));
		Assert.Equal([Vector4.UnitX + Vector4.UnitW, Vector4.UnitY + Vector4.UnitW, Vector4.UnitZ + Vector4.UnitW],
			_list.Quads.Select(q => q.Color));
	}

	[Fact]
	public void BorderHasWidthsAndColoursPerSide()
	{
		_commands.Add(Command(RenderCommandType.Border, 0, 0, 50, 50, id: 7) with
		{
			Border = new() { Color = Red, Width = new(left: 1, right: 2, top: 3, bottom: 0), CornerRadius = CornerRadius.All(5) },
		});
		var quad = OnlyQuad();
		Assert.Equal(UiQuadKind.Border, quad.Kind);
		Assert.Equal(new Vector4(3, 2, 0, 1), quad.Widths);
		Assert.Equal(new Vector4(5), quad.Radii);
		Assert.All([quad.Color, quad.RightColor, quad.BottomColor, quad.LeftColor], c => Assert.Equal(new Vector4(1, 0, 0, 1), c));

		_ui.BorderSides[7] = new() { Top = Red, Right = Green, Bottom = Blue, Left = UiColor.White };
		quad = OnlyQuad();
		Assert.Equal(new Vector4(1, 0, 0, 1), quad.Color);
		Assert.Equal(new Vector4(0, 1, 0, 1), quad.RightColor);
		Assert.Equal(new Vector4(0, 0, 1, 1), quad.BottomColor);
		Assert.Equal(Vector4.One, quad.LeftColor);
	}

	[Fact]
	public void BorderIsWholePixelsAndAtLeastOne()
	{
		_commands.Add(Command(RenderCommandType.Border, 0, 0, 50, 50) with { Border = new() { Color = Red, Width = new(1, 3, 0, 0) } });
		Build(40, 40);
		Assert.Equal(new Vector4(0, 1, 0, 1), Assert.Single(_list.Quads).Widths);
	}

	[Fact]
	public void BorderWithoutWidthPaintsNothing()
	{
		_commands.Add(Command(RenderCommandType.Border, 0, 0, 50, 50) with { Border = new() { Color = Red, Width = BorderWidth.Between(4) } });
		Build();
		Assert.Empty(_list.Steps);
	}

	public static TheoryData<Gradient> Gradients => new()
	{
		new Gradient { Degrees = 90, Stops = [(0, Red), (1, Blue)] },
		new Gradient { Degrees = 30, Stops = [(0.2f, Red), (0.5f, UiColor.Transparent), (0.5f, Green), (0.9f, new(10, 200, 30, 90))] },
		new Gradient { Radial = true, Center = new(0.25f, 0.5f), Stops = [(0, Red), (0.6f, UiColor.Transparent), (1, Blue)] },
		new Gradient { Radial = true, Circle = true, Center = new(0.5f, 1), Stops = [(0, Red), (1, Blue)] },
		new Gradient { Conic = true, Degrees = -100, Center = new(0.25f, 0.5f), Stops = [(0, Red), (0.6f, UiColor.Transparent), (1, Blue)] },
		new Gradient { Degrees = 90, Stops = [(0, Red), (1, Blue)], ColorSpace = InterpolationColorSpace.Oklaba },
		new Gradient { Degrees = 90, Stops = [(0, Red), (0.3f, UiColor.Transparent), (0.3f, Blue), (1, UiColor.White)], ColorSpace = InterpolationColorSpace.Oklcha },
		new Gradient { Degrees = 90, Stops = [(0.1f, Red), (0.9f, Red)], ColorSpace = InterpolationColorSpace.OklchaLong },
		new Gradient { Degrees = 90, Stops = [(0, UiColor.Black), (1, UiColor.White)], ColorSpace = InterpolationColorSpace.LinearRgba },
		new Gradient { Radial = true, Center = new(0.25f, 0.5f), Stops = [(0, Red), (1, Blue)], ColorSpace = InterpolationColorSpace.Hsla },
		new Gradient { Degrees = 90, Stops = [(0, Red), (1, Red)], ColorSpace = InterpolationColorSpace.HslaLong },
		new Gradient { Conic = true, Stops = [(0, Red), (0.5f, UiColor.White), (1, Blue)], ColorSpace = InterpolationColorSpace.Hsva },
		new Gradient { Degrees = 45, Stops = [(0, Red), (1, new(255, 255, 0, 40))], ColorSpace = InterpolationColorSpace.HsvaLong },
	};

	[Theory]
	[MemberData(nameof(Gradients))]
	public void GradientInstanceGivesColorAt(Gradient gradient)
	{
		// One before it, so that its stops do not start at 0.
		_commands.Add(Command(RenderCommandType.Gradient, 0, 0, 10, 10) with { Gradient = new() { Gradient = new() { Stops = [(0, Red), (1, Red)] } } });
		_commands.Add(Command(RenderCommandType.Gradient, 20, 10, 60, 40) with { Gradient = new() { Gradient = gradient } });
		Build(200, 200);
		var quad = _list.Quads[1];
		Assert.Equal(gradient.Conic ? UiQuadKind.ConicGradient : gradient.Radial ? UiQuadKind.RadialGradient : UiQuadKind.LinearGradient, quad.Kind);
		Assert.Equal(2u, quad.FirstStop);
		if (gradient.ColorSpace == InterpolationColorSpace.Srgba)
			Assert.Equal((uint)gradient.Stops.Length, quad.StopCount);
		// Each pixel looks for its own.
		Assert.InRange(quad.StopCount, (uint)gradient.Stops.Length, 100u);

		foreach (var at in new Vector2[] { new(1, 1), new(30, 20), new(60, 41), new(90, 70), new(119, 79) })
		{
			var expected = gradient.ColorAt(at.X, at.Y, 120, 80);
			var painted = Shade(quad, at);
			Assert.Equal(expected.A, painted.W * 255, 1f);
			if (expected.A > 1)
			{
				var straight = Straight(painted) * 255;
				// Another space is come near to in what is painted, which has less of a colour the more it is seen through.
				var near = gradient.ColorSpace == InterpolationColorSpace.Srgba ? 1 : 1 + 255 / expected.A;
				Assert.Equal(expected.R, straight.X, near);
				Assert.Equal(expected.G, straight.Y, near);
				Assert.Equal(expected.B, straight.Z, near);
			}
		}
	}

	// What the shader does with a gradient, at a point from the box's top left.
	private Vector4 Shade(in UiQuad quad, Vector2 at)
	{
		var g = quad.Gradient;
		var t = quad.Kind == UiQuadKind.LinearGradient
			? Vector2.Dot(at, new(g.X, g.Y)) + g.Z
			: quad.Kind == UiQuadKind.ConicGradient
			? MathF.Atan2(at.X - g.X, g.Y - at.Y) / MathF.Tau - g.Z
			: ((at - new Vector2(g.X, g.Y)) * new Vector2(g.Z, g.W)).Length();
		if (quad.Kind == UiQuadKind.ConicGradient)
			t -= MathF.Floor(t);
		var last = _list.Stops[(int)quad.FirstStop];
		if (t < last.At)
			return last.Color;
		for (var i = 0; i < quad.StopCount; i++)
		{
			var stop = _list.Stops[(int)quad.FirstStop + i];
			if (t < stop.At)
				return Vector4.Lerp(last.Color, stop.Color, (t - last.At) / (stop.At - last.At));
			last = stop;
		}
		return last.Color;
	}

	[Fact]
	public void ShadowIsTheBoxMovedAndSpread()
	{
		// As TaffyLayout.Emit publishes a 20x20 box at (30, 30): grown by the spread, the blur and 1.
		const float offsetX = 5, offsetY = 6, blur = 8, spread = 2, grown = blur + spread + 1;
		_commands.Add(Command(RenderCommandType.Shadow, 30 + offsetX - grown, 30 + offsetY - grown, 20 + grown * 2, 20 + grown * 2) with
		{
			Shadow = new()
			{
				Color = UiColor.Black, OffsetX = offsetX, OffsetY = offsetY, BlurRadius = blur, SpreadRadius = spread,
				CornerRadius = new(4, 0, 0, 0),
			},
		});
		Build(200, 200);
		var quad = Assert.Single(_list.Quads);
		Assert.Equal(UiQuadKind.Shadow, quad.Kind);
		Assert.Equal(new Vector4(33, 34, 57, 58) * 2, quad.Box);
		Assert.Equal(new Vector4(12, 0, 0, 0), quad.Radii);
		// As in CSS, the deviation is half the blur radius.
		Assert.Equal(8, quad.Sigma);
	}

	[Fact]
	public void NestedClipsIntersectAndTheEndRestoresTheOuter()
	{
		Rect(0, 0, 100, 100);
		Clip(10, 10, 50, 50, id: 1);
		Rect(0, 0, 100, 100);
		Clip(40, 0, 50, 30, id: 2);
		Rect(0, 0, 100, 100);
		EndClip(2);
		Rect(0, 0, 100, 100);
		EndClip(1);
		Rect(0, 0, 100, 100);
		Build();
		Assert.Equal(
			[new(0, 0, 100, 100), new(10, 10, 50, 50), new(40, 10, 20, 20), new(10, 10, 50, 50), new(0, 0, 100, 100)],
			_list.Steps.Select(s => s.Scissor));
	}

	[Fact]
	public void ClipIsCutToTheOutput()
	{
		Clip(-1e9f, -5, 2e9f, 50);
		Rect(0, 0, 100, 100);
		Build();
		Assert.Equal(new UiScissor(0, 0, 100, 45), Assert.Single(_list.Steps).Scissor);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	public void TextUnderAnEmptyClipMakesNoGlyphs(float width)
	{
		var atlas = new GlyphAtlas(256);
		atlas.Pages[0].TakeChanged();
		var list = new UiPaintList(new(Measurer(), atlas), new(null!));
		Clip(10, 10, width, 20);
		_commands.Add(Command(RenderCommandType.Text, 0, 0, 100, 40) with { Text = new() { Text = "words that wrap", FontSize = 16, TextColor = Red } });
		_ui.Multiline[2] = (new() { Value = "a field" }, new() { Size = 16 }, Red);
		_commands.Add(Command(RenderCommandType.Custom, 0, 0, 100, 40, id: 2));
		EndClip();
		(_ui.Commands, _ui.Count) = (_commands.ToArray(), _commands.Count);
		list.Build(_ui, 100, 100);
		Assert.Equal(width == 0, atlas.Pages[0].TakeChanged().IsEmpty);
	}

	[Theory]
	[InlineData(20, 20, 0, 40)]
	[InlineData(20, 20, 40, 0)]
	[InlineData(60, 60, 20, 20)]
	[InlineData(-50, 0, 20, 20)]
	public void EmptyClipHidesAllInsideIt(float x, float y, float width, float height)
	{
		Clip(0, 0, 50, 50, id: 1);
		Clip(x, y, width, height, id: 2);
		Rect(0, 0, 100, 100);
		_commands.Add(Command(RenderCommandType.Custom, 0, 0, 10, 10) with { Custom = new() { CustomData = new NoPainter() } });
		_commands.Add(Command(RenderCommandType.Backdrop, 0, 0, 10, 10) with { Backdrop = new() { BlurRadius = 4 } });
		Clip(0, 0, 100, 100, id: 3);
		Rect(0, 0, 100, 100);
		EndClip(3);
		EndClip(2);
		Rect(0, 0, 100, 100, Green);
		EndClip(1);
		Build();
		Assert.Equal(new UiScissor(0, 0, 50, 50), Assert.Single(_list.Steps).Scissor);
		Assert.Equal(new Vector4(0, 1, 0, 1), Assert.Single(_list.Quads).Color);
	}

	[Fact]
	public void BackdropAndCustomSplitTheRunInOrder()
	{
		var painter = new NoPainter();
		Rect(0, 0, 10, 10, Red);
		_commands.Add(Command(RenderCommandType.Backdrop, 10, 10, 20, 20) with { Backdrop = new() { BlurRadius = 3, CornerRadius = CornerRadius.All(4) } });
		Rect(0, 0, 10, 10, Green);
		_commands.Add(Command(RenderCommandType.Custom, 5, 5, 10, 10));
		_commands.Add(Command(RenderCommandType.Custom, 5, 5, 10, 10) with { Custom = new() { CustomData = "not a painter" } });
		Rect(0, 0, 10, 10, Green);
		_commands.Add(Command(RenderCommandType.Custom, 5, 5, 10, 10) with { Custom = new() { CustomData = painter } });
		Rect(0, 0, 10, 10, Blue);
		Build(200, 200);

		// The custom commands without a painter are skipped.
		Assert.Equal([UiStepKind.Quads, UiStepKind.Backdrop, UiStepKind.Quads, UiStepKind.Custom, UiStepKind.Quads], _list.Steps.Select(s => s.Kind));
		Assert.Equal([(0, 1), (1, 2), (3, 1)], _list.Steps.Where(s => s.Kind == UiStepKind.Quads).Select(s => (s.First, s.Count)));
		var backdrop = _list.Steps[1];
		Assert.Equal((new Vector4(20, 20, 60, 60), new Vector4(8), 6f), (backdrop.Box, backdrop.Radii, backdrop.Sigma));
		var custom = _list.Steps[3];
		Assert.Same(painter, custom.Custom);
		Assert.Equal(new Vector4(10, 10, 30, 30), custom.Box);
	}

	[Theory]
	[InlineData(float.PositiveInfinity, 200)]
	[InlineData(3e38f, 200)]
	[InlineData(float.NaN, 0)]
	[InlineData(-5, 0)]
	public void BlurIsNeverWiderThanTheOutput(float blur, float sigma)
	{
		_commands.Add(Command(RenderCommandType.Backdrop, 0, 0, 20, 20) with { Backdrop = new() { BlurRadius = blur } });
		if (float.IsFinite(blur) && blur < 0)
			// Published with the blur taken off its box.
			_commands.Add(Command(RenderCommandType.Shadow, 14, 14, 12, 12) with { Shadow = new() { Color = Red, BlurRadius = blur } });
		Build(100, 200);
		Assert.Equal(sigma, _list.Steps[0].Sigma);
		Assert.All(_list.Quads, q => Assert.Equal((0f, new Vector4(10, 20, 30, 60)), (q.Sigma, q.Box)));
	}

	[Theory]
	[InlineData(float.NaN, 0, 10, 10)]
	[InlineData(0, 0, float.NaN, 10)]
	[InlineData(0, float.NegativeInfinity, 10, float.PositiveInfinity)]
	[InlineData(float.PositiveInfinity, 0, 10, 10)]
	[InlineData(50, 50, -20, -20)]
	public void ClipWithoutAPlaceIsEmpty(float x, float y, float width, float height)
	{
		Clip(x, y, width, height);
		Clip(0, 0, 20, 20);
		Rect(0, 0, 50, 50);
		EndClip();
		EndClip();
		Rect(x, y, width, height);
		Rect(0, 0, 50, 50, Blue);
		Build();
		var (scissor, quad) = Assert.Single(Painted());
		Assert.Equal((new UiScissor(0, 0, 100, 100), new Vector4(0, 0, 1, 1)), (scissor, quad.Color));
	}

	[Theory]
	[InlineData(50, float.PositiveInfinity)]
	[InlineData(50, 3e38f)]
	[InlineData(50, 1e9f)]
	public void EndlessBoxReachesTheEdge(float x, float width)
	{
		Clip(x, 10, width, width);
		Clip(x, 0, 200, 200);
		Rect(x, 0, width, width);
		Build();
		var (scissor, quad) = Assert.Single(Painted());
		Assert.Equal(new UiScissor(50, 10, 50, 90), scissor);
		Assert.Equal((50f, 0f), (quad.Box.X, quad.Box.Y));
		Assert.InRange(quad.Box.Z, 100, 1e8f);
		Assert.InRange(quad.Box.W, 100, 1e8f);
	}

	public static TheoryData<CornerRadius, Vector4> HostileRadii => new()
	{
		{ CornerRadius.All(float.PositiveInfinity), new(10) },
		{ CornerRadius.All(3e38f), new(10) },
		{ new(float.PositiveInfinity, 0, 0, 0), new(20, 0, 0, 0) },
		{ new(-20, 10, 0, 0), new(0, 10, 0, 0) },
		{ new(float.NaN, 5, 5, 5), new(0, 5, 5, 5) },
	};

	[Theory]
	[MemberData(nameof(HostileRadii))]
	public void RadiiFitWhateverTheyAre(CornerRadius radius, Vector4 expected)
	{
		Rect(0, 0, 40, 20, radius: radius);
		Assert.Equal(expected, OnlyQuad().Radii);
	}

	[Fact]
	public void SurfaceWithoutASizePaintsNothing()
	{
		Rect(0, 0, 10, 10);
		foreach (var size in new[] { Vector2.Zero, new(float.NaN), new(-10) })
		{
			_ui.LogicalSize = size;
			Build();
			Assert.Empty(_list.Steps);
		}
	}

	private static ScrollbarBar Bar(bool horizontal = false) => horizontal
		? new() { Horizontal = true, TrackX = 0, TrackY = 42, TrackWidth = 50, TrackHeight = 8, ThumbTop = 10, ThumbHeight = 20 }
		: new() { TrackX = 42, TrackY = 0, TrackWidth = 8, TrackHeight = 50, ThumbTop = 10, ThumbHeight = 20 };

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ScrollbarFollowsItsContentUnderTheOuterClip(bool horizontal)
	{
		(horizontal ? _ui.HorizontalScrollbars : _ui.Scrollbars)[5] = Bar(horizontal);
		Clip(0, 0, 50, 50, id: 5, scrolls: true);
		Rect(0, 0, 50, 200, Red);
		EndClip(5);
		Rect(0, 0, 90, 90, Blue);
		Build();

		var painted = Painted();
		Assert.Equal(4, painted.Count);
		Assert.Equal(new UiScissor(0, 0, 50, 50), painted[0].Scissor);
		Assert.All(painted[1..], p => Assert.Equal(new UiScissor(0, 0, 100, 100), p.Scissor));
		Assert.Equal(horizontal ? new Vector4(0, 42, 50, 50) : new Vector4(42, 0, 50, 50), painted[1].Quad.Box);
		Assert.Equal(horizontal ? new Vector4(10, 42, 30, 50) : new Vector4(42, 10, 50, 30), painted[2].Quad.Box);
		Assert.Equal(new Vector4(4), painted[2].Quad.Radii);
		Assert.Equal(new Vector4(0, 0, 1, 1), painted[3].Quad.Color);
	}

	[Fact]
	public void ScrollbarOfAClippedPopupIsPaintedOnce()
	{
		// An absolute element cut by its parent's clip gets a scissor of its own, with the element's id.
		_ui.Scrollbars[5] = Bar();
		Clip(0, 0, 80, 80, id: 5);
		Clip(0, 0, 50, 50, id: 5, scrolls: true);
		EndClip(5);
		EndClip(5);
		Build();
		Assert.Equal(new UiScissor(0, 0, 80, 80), Assert.Single(_list.Steps).Scissor);
		Assert.Equal(2, _list.Quads.Count);
	}

	[Fact]
	public void ScrollbarHasItsColours()
	{
		_ui.Scrollbars[5] = Bar() with { Colors = new UiScrollbarColors { Thumb = Red, Track = Green } };
		Clip(0, 0, 50, 50, id: 5, scrolls: true);
		EndClip(5);
		Build();
		Assert.Equal([new Vector4(0, 1, 0, 1), new Vector4(1, 0, 0, 1)], _list.Quads.Select(q => q.Color));

		_ui.Scrollbars[5] = Bar() with { Colors = new UiScrollbarColors { Thumb = new(255, 0, 0, 51), Track = Green }, ThumbHovered = true };
		Build();
		Assert.Equal(new Vector4(0.4f, 0, 0, 0.4f), _list.Quads[1].Color); // premultiplied

		// Only a thumb.
		_ui.Scrollbars[5] = Bar() with { ThumbArt = 3 };
		Build();
		var idle = Assert.Single(_list.Quads);
		Assert.Equal(new Vector4(42, 10, 50, 30), idle.Box);

		_ui.Scrollbars[5] = Bar() with { ThumbArt = 3, ThumbHovered = true };
		Build();
		Assert.NotEqual(idle.Color, Assert.Single(_list.Quads).Color);
	}

	// From entities to the paint list: what the layout publishes is what the copies above stand for.
	private static App Game(ExtractedUi ui)
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto });
		app.AddPlugin(new UiScrollbarPlugin());
		app.AddSystem((Res<UiRenderCommands> commands, Res<UiSurface> surface, Res<UiScale> scale, Res<ScrollbarOverlays> bars,
				Res<SelfEditOverlay> edit, Query<Data<BorderSideColors>> sides,
				Query<Data<TextSpans>> spans, Query<View<TextShadow>> shadows, TextDecorations decorations, Query<View<Text>, With<TextInput>> edited, Query<Data<MultilineText, TextFont, TextColor>, Filter<Optional<TextColor>>> fields, Query<View<Camera>> cameras) =>
				ui.Copy(commands.Value, surface.Value, scale.Value, bars.Value, edit.Value, sides, spans, shadows, decorations, edited, fields, cameras))
			.InStage(Stage.Last).Build();
		app.GetWorld().Entity().Set(new PrimaryWindow())
			.Set(new Window { LogicalSize = new(200, 200), Handle = new(WindowSystem.Win32, 1, 1) });

		var world = app.GetWorld();
		EntityView Box(float x, float y, float width, float height, int z, UiColor color) => world.Entity()
			.Set(UiNode.Default with
			{
				PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(width), Height = Val.Px(height),
				FlexDirection = FlexDirection.Column,
			})
			.Set(new GlobalZIndex(z)).Set(new BackgroundColor(color));

		var list = Box(10, 10, 100, 100, 1, UiColor.White);
		ref var node = ref list.Get<UiNode>();
		node.OverflowX = node.OverflowY = Overflow.Scroll;
		list.Set(new ScrollPosition()).Set(new UiScrollbar { Style = UiScrollbarStyle.Flat });
		list.Set(new BorderColor(Red)).Set(new BorderSideColors { Top = Red, Right = Green, Bottom = Blue, Left = Red });
		list.Get<UiNode>().Border = UiRect.All(2);
		var content = world.Entity().Set(UiNode.Default with { Width = Val.Px(300), Height = Val.Px(300), FlexShrink = 0 }).Set(new BackgroundColor(Red));
		world.AddChild(list.ID, content.ID);
		Box(50, 50, 100, 100, 2, Blue);
		return app;
	}

	[Fact]
	public void ScrollbarsOfALaidOutListAreUnderALaterWindow()
	{
		var app = Game(_ui);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Equal(new Vector2(200, 200), _ui.LogicalSize);
		_list.Build(_ui, 400, 400);

		var painted = Painted();
		var kinds = painted.Select(p => p.Quad).ToList();
		var content = kinds.FindIndex(q => q.Color == new Vector4(1, 0, 0, 1) && q.Kind == UiQuadKind.Rectangle);
		var border = kinds.FindIndex(q => q.Kind == UiQuadKind.Border);
		var window = kinds.FindIndex(q => q.Color == new Vector4(0, 0, 1, 1) && q.Kind == UiQuadKind.Rectangle);
		// Two bars of a track and a thumb, between the content and the border.
		Assert.Equal((content + 5, content + 6), (border, window));
		Assert.Equal(new Vector4(0, 1, 0, 1), kinds[border].RightColor);
		Assert.True(painted[content].Scissor.Width < 400);
		Assert.Equal(new UiScissor(0, 0, 400, 400), painted[content + 1].Scissor);
		Assert.Contains(painted[(content + 1)..border], p => p.Quad.Box.Z - p.Quad.Box.X > 100);
		Assert.Contains(painted[(content + 1)..border], p => p.Quad.Box.W - p.Quad.Box.Y > 100);
	}

	[Theory]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	[InlineData(2.25f)]
	public void NeighboursInARowShareTheirEdges(float scale)
	{
		foreach (var count in new[] { 3, 7, 9, 12 })
		{
			var app = new App(new World(), ThreadingMode.Single);
			app.AddPlugin(new UiPlugin { LogicalSize = new(1000, 1000) });
			var world = app.GetWorld();
			for (var width = 50; width < 400; width++)
			{
				var row = world.Entity().Set(UiNode.Default with
				{
					PositionType = PositionType.Absolute, Left = Val.Px(10), Top = Val.Px(width * 2), Width = Val.Px(width), Height = Val.Px(1),
				});
				for (var i = 0; i < count; i++)
					world.AddChild(row.ID, world.Entity().Set(UiNode.Default with { FlexGrow = 1, FlexBasis = Val.Px(0), Height = Val.Px(1) }).Set(new BackgroundColor(Red)).ID);
			}
			app.Update();
			_ui.Commands = app.GetResource<UiRenderCommands>().Span.ToArray();
			_ui.Count = _ui.Commands.Length;
			_ui.LogicalSize = new(1000, 1000);
			_list.Build(_ui, (int)(1000 * scale), (int)(1000 * scale));
			Assert.Equal(350 * count, _list.Quads.Count);
			for (var i = 0; i < _list.Quads.Count; i++)
				if (i % count > 0)
					Assert.Equal(_list.Quads[i - 1].Box.Z, _list.Quads[i].Box.X);
		}
	}

	[Theory]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	public void WindowKeepsItsPictureWhereverItIs(float scale)
	{
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto });
		app.AddPlugin(new UiScrollbarPlugin());
		app.AddSystem((Res<UiRenderCommands> commands, Res<UiSurface> surface, Res<UiScale> uiScale, Res<ScrollbarOverlays> bars,
				Res<SelfEditOverlay> edit, Query<Data<BorderSideColors>> sides,
				Query<Data<TextSpans>> spans, Query<View<TextShadow>> shadows, TextDecorations decorations, Query<View<Text>, With<TextInput>> edited, Query<Data<MultilineText, TextFont, TextColor>, Filter<Optional<TextColor>>> fields, Query<View<Camera>> cameras) =>
				_ui.Copy(commands.Value, surface.Value, uiScale.Value, bars.Value, edit.Value, sides, spans, shadows, decorations, edited, fields, cameras))
			.InStage(Stage.Last).Build();
		var world = app.GetWorld();
		world.Entity().Set(new PrimaryWindow()).Set(new Window { LogicalSize = new(400, 400), Handle = new(WindowSystem.Win32, 1, 1) });
		var node = UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(101), Height = Val.Px(91) };
		var window = world.Entity().Set(node).Set(new BackgroundColor(UiColor.White)).Set(new BoxShadow { Color = Red, BlurRadius = 3, OffsetX = 1 });
		for (var i = 0; i < 4; i++)
			world.AddChild(window.ID, world.Entity().Set(UiNode.Default with { Width = Val.Px(5), Height = Val.Px(5), Margin = UiRect.All(1) })
				.Set(new BackgroundColor(Red)).Set(new BackdropBlur { Radius = 1 }).Set(new UiCustom { Data = new NoPainter() }).ID);
		var list = world.Entity().Set(UiNode.Default with { Width = Val.Px(41), Height = Val.Px(41), OverflowY = Overflow.Scroll })
			.Set(new ScrollPosition()).Set(new UiScrollbar { Style = UiScrollbarStyle.Flat });
		world.AddChild(window.ID, list.ID);
		world.AddChild(window.ID, world.Entity().Set(UiNode.Default).Set(new Text("a text")).Set(new TextFont { Size = 13 }).Set(new TextColor(Red)).ID);
		world.AddChild(list.ID, world.Entity().Set(UiNode.Default with { Width = Val.Px(23), Height = Val.Px(203), FlexShrink = 0 }).Set(new BackgroundColor(Blue)).ID);

		string? first = null;
		for (var at = 8; at < 16; at++)
		{
			world.Set(window.ID, node with { Left = Val.Px(at), Top = Val.Px(at * 3) });
			for (var i = 0; i < 3; i++)
				app.Update();
			_list.Build(_ui, (int)(400 * scale), (int)(400 * scale));
			var corner = _list.Quads.First(q => q.Color == Vector4.One).Box;
			var origin = new Vector4(corner.X, corner.Y, corner.X, corner.Y);
			Assert.Contains(_list.Steps, s => s.Scissor.Width < 100);
			var picture = string.Join("\n", _list.Quads.Select(q => $"{q.Kind} {q.Box - origin}"))
				+ string.Join("\n", _list.Steps.Select(s => $"{s.Kind} {s.Box - (s.Kind == UiStepKind.Quads ? default : origin)} "
					+ (s.Scissor.Width < 100 ? s.Scissor with { X = s.Scissor.X - (int)corner.X, Y = s.Scissor.Y - (int)corner.Y } : default)));
			Assert.Equal(first ??= picture, picture);
		}
	}

	[Fact]
	public void CopyDropsWhatIsGone()
	{
		var app = Game(_ui);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.NotEmpty(_ui.Scrollbars);
		Assert.NotEmpty(_ui.HorizontalScrollbars);
		Assert.NotEmpty(_ui.BorderSides);
		var count = _ui.Count;

		app.AddSystem((Commands commands, Query<Data<UiScrollbar>> lists) =>
		{
			foreach (var (entity, _) in lists)
				commands.Entity(entity.Ref).Despawn();
		}).InStage(Stage.Update).Build();
		app.Update();
		app.Update();
		Assert.True(_ui.Count < count);
		// Nothing keeps their texts and painters alive.
		Assert.All(_ui.Commands[_ui.Count..], c => Assert.Equal(0u, c.Id));
		Assert.Empty(_ui.Scrollbars);
		Assert.Empty(_ui.HorizontalScrollbars);
		Assert.Empty(_ui.BorderSides);
	}

	[Fact]
	public void SelectionAndCaretAreCopied()
	{
		var app = Game(_ui);
		app.Update();
		Assert.False(_ui.Edit.Active);

		var edit = app.GetResource<SelfEditOverlay>();
		edit.Active = edit.CaretOn = true;
		(edit.CaretPaintId, edit.SelPaintId) = (8, 9);
		(edit.CaretX, edit.CaretY, edit.CaretW, edit.CaretH, edit.CaretColor) = (1, 2, 3, 4, Red);
		for (var i = 0; i < 10; i++)
			edit.AddSelRect(i, 0, 5, 6);
		app.Update();
		var copy = _ui.Edit;
		Assert.Equal((8u, 1, 2, 3, 4, Red), (copy.CaretPaintId, copy.CaretX, copy.CaretY, copy.CaretW, copy.CaretH, copy.CaretColor));
		Assert.Equal((true, true, true, 9u, 10), (copy.Active, copy.CaretOn, copy.SelOn, copy.SelPaintId, copy.SelRectCount));
		Assert.Equal(9, copy.SelRects[9].X);

		edit.Active = false;
		app.Update();
		Assert.False(_ui.Edit.Active);
	}

	[Fact]
	public void WarmFrameAllocatesNothing()
	{
		var app = Game(_ui);
		app.AddSystem((Commands commands) => commands.Spawn().Insert(UiNode.Default with { Width = Val.Px(20), Height = Val.Px(20) })
				.Insert(new BoxShadow { Color = UiColor.Black, BlurRadius = 4 })
				.Insert(new UiGradient([new Gradient { Stops = [(0, Red), (1, Blue)] }]))
				.Insert(new BackdropBlur { Radius = 4 })
				.Insert(new UiCustom { Data = new NoPainter() })
				.Insert(new Text("text")).Insert(new TextSpans { Spans = [new() { Start = 1, Length = 1, Color = Red }] }))
			.InStage(Stage.Startup).Build();
		long before = 0, allocated = 0;
		app.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); })
			.InStage(Stage.Last).Label("before").Build();
		app.AddSystem((Res<UiRenderCommands> commands, Res<UiSurface> surface, Res<UiScale> scale, Res<ScrollbarOverlays> bars,
			Res<SelfEditOverlay> edit, Query<Data<BorderSideColors>> sides,
			Query<Data<TextSpans>> spans, Query<View<TextShadow>> shadows, TextDecorations decorations, Query<View<Text>, With<TextInput>> edited, Query<Data<MultilineText, TextFont, TextColor>, Filter<Optional<TextColor>>> fields, Query<View<Camera>> cameras) =>
		{
			_ui.Copy(commands.Value, surface.Value, scale.Value, bars.Value, edit.Value, sides, spans, shadows, decorations, edited, fields, cameras);
			_list.Build(_ui, 400, 400);
			allocated += GC.GetAllocatedBytesForCurrentThread() - before;
		}).InStage(Stage.Last).After("before").Build();

		for (var i = 0; i < 50; i++)
			app.Update();
		Assert.Contains(_list.Quads, q => q.Kind == UiQuadKind.Shadow);
		Assert.Contains(_list.Quads, q => q.Kind == UiQuadKind.LinearGradient);
		Assert.Contains(_list.Quads, q => q.Kind == UiQuadKind.Glyph);
		Assert.Contains(_list.Steps, s => s.Kind == UiStepKind.Backdrop);
		Assert.Contains(_list.Steps, s => s.Kind == UiStepKind.Custom);
		allocated = 0;
		for (var i = 0; i < 100; i++)
			app.Update();
		Assert.Equal(0, allocated);
	}
}
