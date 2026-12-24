using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A UI painted to an image, and what tests of its pixels need.</summary>
public abstract class UiScene : IDisposable
{
	protected static readonly UiColor Red = UiColor.Red, Green = UiColor.Green, Blue = UiColor.Blue, White = UiColor.White, Black = UiColor.Black;

	protected RenderHarness _h = null!;
	private int _z;

	// 100x100, one layout unit per pixel, black behind the UI.
	protected void Start(bool camera = true, Color? clear = null, int size = 100, int largestGlyphPage = 4096, Font? font = null)
	{
		_h = new(size, size, camera);
		_h.App.GetResource<ClearColor>().Value = clear ?? Color.Black;
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target }, DefaultFont = font ?? FontTests.Roboto, LargestGlyphPage = largestGlyphPage });
		_h.App.AddPlugin(new UiScrollbarPlugin());
	}

	public void Dispose() => _h?.Dispose();

	// Later ones over earlier ones.
	protected EntityView Node(float x, float y, float width, float height) => _h.App.GetWorld().Entity()
		.Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(width), Height = Val.Px(height) })
		.Set(new GlobalZIndex(++_z));

	protected EntityView Box(float x, float y, float width, float height, UiColor color) => Node(x, y, width, height).Set(new BackgroundColor(color));

	// In the flow of a parent, so that its clip applies.
	protected EntityView Child(EntityView parent, float width, float height, UiColor? color = null)
	{
		var child = _h.App.GetWorld().Entity().Set(UiNode.Default with { Width = Val.Px(width), Height = Val.Px(height), FlexShrink = 0 });
		if (color is { } c)
			child.Set(new BackgroundColor(c));
		_h.App.GetWorld().AddChild(parent.ID, child.ID);
		return child;
	}

	protected static void Clip(EntityView box) => box.Get<UiNode>().Overflow = Overflow.Clip;

	protected void Frames(int count = 2)
	{
		for (var i = 0; i < count; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
	}

	// For elements that must stay in the upper half: stripes under all of it, and what it looks like.
	protected Vector4[] Rest()
	{
		for (var i = 0; i < 10; i++)
			Box(i * 10, 0, 10, 100, i % 2 == 0 ? new UiColor(200, 100, 50) : new UiColor(20, 90, 160));
		Frames();
		return Lower();
	}

	private Vector4[] Lower() => Enumerable.Range(50 * 100, 50 * 100).Select(i => At(i % 100, i / 100)).ToArray();

	protected void IsUnchanged(Vector4[] rest)
	{
		Assert.Equal(rest, Lower());
		IsSound();
	}

	// What a GPU makes of a NaN, or of a box inside out, is up to its driver: the painter gives it none.
	protected void IsSound()
	{
		var render = _h.Render.App;
		var list = new UiPaintList(new(new FontTextMeasurer(_h.App.GetResource<UiFontRegistry>()), new GlyphAtlas(4096)), render.GetResource<GpuImages>());
		list.Build(render.GetResource<ExtractedUi>(), 100, 100);
		foreach (var quad in list.Quads)
		{
			Assert.All(MemoryMarshal.Cast<UiQuad, float>([quad]).ToArray(), value => Assert.True(float.IsFinite(value)));
			Assert.True(quad.Box.X < quad.Box.Z && quad.Box.Y < quad.Box.W, $"{quad.Kind}: {quad.Box}");
		}
	}

	protected Vector4 At(int x, int y)
	{
		var (r, g, b, a) = _h.Pixel(x, y);
		return new(r, g, b, a);
	}

	protected static void Near(Vector4 expected, Vector4 actual, float tolerance = 1)
		=> Assert.True(Vector4.Abs(expected - actual) is var d && MathF.Max(MathF.Max(d.X, d.Y), MathF.Max(d.Z, d.W)) <= tolerance, $"expected {expected}, was {actual}");

	protected static Vector4 Of(UiColor c) => new(c.R, c.G, c.B, c.A);

	protected void Is(UiColor expected, params (int X, int Y)[] points)
	{
		foreach (var (x, y) in points)
			Assert.True(At(x, y) == Of(expected), $"({x}, {y}): expected {Of(expected)}, was {At(x, y)}");
	}
}
