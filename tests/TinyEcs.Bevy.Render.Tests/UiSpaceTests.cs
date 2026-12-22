using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class UiSpaceTests
{
	private static readonly WindowHandle Open = new(WindowSystem.Win32, 1, 1);

	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly UiRenderPlugin _plugin = new() { DefaultFont = FontTests.Roboto };
	private ulong _window;
	private (Vector2 Position, MouseButtons Down, float Wheel, bool Active) _mouse = (default, default, 0, true);

	private UiSurface Surface => _app.GetResource<UiSurface>();
	private UiPointer Pointer => _app.GetResource<UiPointer>();

	private void Start(Window? window = null, int? seed = null)
	{
		_app.ShuffleSeed = seed;
		_app.AddPlugin(_plugin);
		// After the plugin: only the set may order the two.
		_app.AddSystem((ResMut<MouseInput> mouse) =>
		{
			mouse.Value.SetSnapshot(_mouse.Position, _mouse.Down, _mouse.Wheel, _mouse.Active);
			mouse.Value.Update(0);
		}).InStage(InputPlugin.FeedStage).InSet(InputPlugin.FeedSet).Build();
		if (window is { } value)
			_window = _app.GetWorld().Entity().Set(value).Set(new PrimaryWindow()).ID;
	}

	private void SetWindow(Vector2 logical, float scale = 1, WindowHandle? handle = null)
		=> _app.GetWorld().Set(_window, new Window { LogicalSize = logical, ScaleFactor = scale, Handle = handle ?? Open });

	[Theory]
	[InlineData(1, 2)]
	[InlineData(2, 1)]
	[InlineData(0.5f, 4)]
	public void LayoutFillsTheOutput(float uiScale, float expected)
		=> Assert.Equal(new Vector2(expected), UiSpace.From(new(640, 360), new(1280, 720), uiScale).PixelsPerUnit);

	[Fact]
	public void AxesScaleApart()
		=> Assert.Equal(new Vector2(2, 3), UiSpace.From(new(100, 100), new(200, 300), 1).PixelsPerUnit);

	[Fact]
	public void SurfaceFollowsTheWindow()
	{
		Start(new Window { LogicalSize = new(640, 360), ScaleFactor = 2, Handle = Open });
		_app.Update();
		Assert.Equal(new Vector2(640, 360), Surface.LogicalSize);
		Assert.Equal(new Vector2(1280, 720), Surface.PhysicalSize);

		SetWindow(new(800, 600), 1.25f);
		_app.Update();
		Assert.Equal(new Vector2(800, 600), Surface.LogicalSize);
		Assert.Equal(new Vector2(1000, 750), Surface.PhysicalSize);
	}

	[Fact]
	public void ZoomHalvesTheLogicalSize()
	{
		Start(new Window { LogicalSize = new(640, 360), ScaleFactor = 2, Handle = Open });
		_app.GetResource<UiZoom>().Value = 2;
		_mouse.Position = new(100, 50);
		_app.Update();
		Assert.Equal(new Vector2(320, 180), Surface.LogicalSize);
		Assert.Equal(new Vector2(1280, 720), Surface.PhysicalSize);
		// The same spot of the window, in the smaller layout.
		Assert.Equal(new Vector2(50, 25), Pointer.Position);
	}

	[Fact]
	public void PointerIsScaledByUiScale()
	{
		Start(new Window { Handle = Open });
		_app.GetResource<UiScale>().Value = 2;
		_mouse.Position = new(100, 50);
		_app.Update();
		Assert.Equal(new Vector2(200, 100), Pointer.Position);
	}

	[Theory]
	[InlineData(1, 1, 1)]
	[InlineData(2, 1, 2)]
	[InlineData(1, 2, 0.5f)]
	[InlineData(2, 2, 1)]
	public void GesturesGetThePointersFactor(float uiScale, float zoom, float expected)
	{
		Start(new Window { Handle = Open });
		_app.GetResource<UiScale>().Value = uiScale;
		_app.GetResource<UiZoom>().Value = zoom;
		_mouse.Position = new(100, 50);
		_app.Update();
		var factor = _app.GetResource<UiLayoutContext>().MouseToLayout;
		Assert.Equal(new Vector2(expected), factor);
		Assert.Equal(_mouse.Position * factor, Pointer.Position);
	}

	[Theory]
	[InlineData(1, 1)]
	[InlineData(1, 2)]
	[InlineData(2, 1)]
	[InlineData(1.5f, 1.25f)]
	[InlineData(0.5f, 2)]
	public void DraggedAndResizedWindowsFollowTheMouseOnTheOutput(float uiScale, float zoom)
	{
		Start(new Window { LogicalSize = new(640, 360), ScaleFactor = 2, Handle = Open });
		_app.AddPlugin(new UiWindowPlugin());
		_app.AddPlugin(new UiResizablePlugin());
		_app.GetResource<UiScale>().Value = uiScale;
		_app.GetResource<UiZoom>().Value = zoom;
		var window = _app.GetWorld().Entity()
			.Set(TinyEcs.Bevy.UI.Node.Default with { PositionType = PositionType.Absolute, Left = Val.Px(40), Top = Val.Px(40), Width = Val.Px(80), Height = Val.Px(80) })
			.Set(new BackgroundColor(UI.Paint.Color.White)).Set(new GlobalZIndex(1)).Set(new UiResizable()).Set<UiMovable>();
		for (var i = 0; i < 3; i++)
			_app.Update();

		// In logical px of the window, as the mouse is.
		(Vector2 At, Vector2 Size) Seen()
		{
			var toOutput = UiSpace.From(Surface.LogicalSize, Surface.PhysicalSize, uiScale).PixelsPerUnit / 2;
			var box = _app.GetWorld().Get<ComputedNode>(window.ID);
			return (Vector2.Round(box.Position * toOutput * 100) / 100, Vector2.Round(box.Size * toOutput * 100) / 100);
		}
		void Drag(Vector2 from, Vector2 by)
		{
			(_mouse.Position, _mouse.Down) = (from, MouseButtons.None);
			_app.Update();
			_mouse.Down = MouseButtons.Left;
			_app.Update();
			_mouse.Position += by;
			_app.Update();
			_mouse.Down = MouseButtons.None;
			_app.Update();
		}

		Assert.Equal((new Vector2(40 * zoom), new Vector2(80 * zoom)), Seen());
		Drag(new(60 * zoom), new(20, 10));
		Assert.Equal((new Vector2(40 * zoom + 20, 40 * zoom + 10), new Vector2(80 * zoom)), Seen());
		Drag(new Vector2(20, 10) + new Vector2(116 * zoom), new(20, 10));
		Assert.Equal((new Vector2(40 * zoom + 20, 40 * zoom + 10), new Vector2(80 * zoom + 20, 80 * zoom + 10)), Seen());
	}

	[Theory]
	[InlineData(2)]
	[InlineData(0)]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	public void AHeldWindowStaysUnderTheMouseWhenTheScaleChangesInFirst(float next)
	{
		Start(new Window { LogicalSize = new(640, 360), Handle = Open });
		_app.AddPlugin(new UiWindowPlugin());
		var change = false;
		_app.AddSystem((ResMut<UiScale> scale) => { if (change) scale.Value.Value = next; }).InStage(Stage.First).Build();
		var window = _app.GetWorld().Entity()
			.Set(TinyEcs.Bevy.UI.Node.Default with { PositionType = PositionType.Absolute, Left = Val.Px(40), Top = Val.Px(40), Width = Val.Px(80), Height = Val.Px(80) })
			.Set(new BackgroundColor(UI.Paint.Color.White)).Set(new GlobalZIndex(1)).Set<UiMovable>();
		_mouse.Position = new(60, 60);
		for (var i = 0; i < 3; i++)
			_app.Update();
		_mouse.Down = MouseButtons.Left;
		_app.Update();
		change = true;
		_mouse.Position = new(70, 65);
		for (var i = 0; i < 2; i++)
		{
			_app.Update();
			var toOutput = UiSpace.From(Surface.LogicalSize, Surface.PhysicalSize, next).PixelsPerUnit;
			Assert.Equal(new Vector2(50, 45), Vector2.Round(_app.GetWorld().Get<ComputedNode>(window.ID).Position * toOutput * 100) / 100);
		}
	}

	[Fact]
	public void WindowWithoutHandleKeepsTheLastSize()
	{
		Start(new Window { LogicalSize = new(640, 360), ScaleFactor = 2, Handle = Open });
		_app.Update();
		// What the game sees for one frame after it inserts a new Window.
		SetWindow(new(1000, 1000), 1, default(WindowHandle));
		_app.Update();
		Assert.Equal(new Vector2(640, 360), Surface.LogicalSize);
		Assert.Equal(new Vector2(1280, 720), Surface.PhysicalSize);
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(0, 300)]
	[InlineData(300, 0)]
	public void WindowWithoutSizeKeepsTheLastSize(float width, float height)
	{
		Start(new Window { LogicalSize = new(640, 360), Handle = Open });
		_app.Update();
		SetWindow(new(width, height));
		_app.Update();
		Assert.Equal(new Vector2(640, 360), Surface.LogicalSize);
		Assert.Equal(new Vector2(640, 360), Surface.PhysicalSize);

		SetWindow(new(500, 400));
		_app.Update();
		Assert.Equal(new Vector2(500, 400), Surface.LogicalSize);
	}

	[Fact]
	public void ImageTargetGivesItsSize()
	{
		var images = new Assets<Image>();
		_app.AddResource(images);
		var image = images.Add(Image.NewRenderTarget(200, 100));
		_plugin.Target = new RenderTarget { Image = image };
		Start(new Window { LogicalSize = new(640, 360), Handle = Open });
		_app.Update();
		Assert.Equal(new Vector2(200, 100), Surface.LogicalSize);
		Assert.Equal(new Vector2(200, 100), Surface.PhysicalSize);

		images.Remove(image);
		_app.Update();
		Assert.Equal(new Vector2(200, 100), Surface.LogicalSize);
	}

	[Fact]
	public void InputIsFedBeforeTheUiReadsIt()
	{
		for (var seed = 0; seed <= 20; seed++)
		{
			var test = new UiSpaceTests { _mouse = (new(30, 40), MouseButtons.Left | MouseButtons.Right, -2, true) };
			var seen = default((Vector2 Position, bool Down, bool RightDown, Vector2 Scroll, Vector2 Surface));
			test.Start(new Window { LogicalSize = new(640, 360), Handle = Open }, seed);
			test._app.AddSystem((Res<UiPointer> pointer, Res<UiLayoutContext> context, Res<UiSurface> surface) =>
			{
				seen = (pointer.Value.Position, pointer.Value.Down, pointer.Value.RightDown, context.Value.ScrollDelta, surface.Value.LogicalSize);
			}).InStage(Stage.First).Build();

			test._app.Update();

			Assert.Equal((new(30, 40), true, true, new(0, -2), new(640, 360)), seen);
		}
	}

	[Fact]
	public void ButtonIsDownUntilReleased()
	{
		Start(new Window { Handle = Open });
		foreach (var down in new[] { true, true, true, false, false, true })
		{
			_mouse.Down = down ? MouseButtons.Left : MouseButtons.None;
			_app.Update();
			Assert.Equal(down, Pointer.Down);
		}
	}

	// MouseInput's own rule: the click that raised the window is no press.
	[Fact]
	public void ClickThatFocusesTheWindowDoesNotPress()
	{
		Start(new Window { Handle = Open });
		_mouse.Active = false;
		_app.Update();
		_mouse.Active = true;
		_mouse.Down = MouseButtons.Left;
		for (var i = 0; i < 3; i++)
		{
			_app.Update();
			Assert.False(Pointer.Down);
		}
		_mouse.Down = MouseButtons.None;
		_app.Update();
		_mouse.Down = MouseButtons.Left;
		_app.Update();
		Assert.True(Pointer.Down);
	}

	[Fact]
	public void DefaultFontIsFontZeroAndMeasuresTheLayout()
	{
		Start();
		Assert.True(_app.GetResource<UiFontRegistry>().TryGet(0, out var font));
		Assert.Same(FontTests.Roboto, font);

		var measurer = Assert.IsType<FontTextMeasurer>(_app.GetResource<UiTextMeasure>().Measurer);
		Assert.True(measurer.MeasureText("Hello", 0, 20, 0).Width > 0);
	}

	[Fact]
	public void UiOfTheAppIsKept()
	{
		var own = new UI.Paint.SimpleTextMeasurer();
		_app.AddPlugin(new UiPlugin { TextMeasurer = own });
		var fonts = _app.GetResource<UiFontRegistry>();
		Start();
		Assert.Same(own, _app.GetResource<UiTextMeasure>().Measurer);
		Assert.Same(fonts, _app.GetResource<UiFontRegistry>());
		Assert.True(fonts.TryGet(0, out _));
	}

	[Theory]
	[InlineData(false, 1)]
	[InlineData(true, 0)]
	public void AUiThatCannotMeasureFontsIsReportedOnce(bool measuresFonts, int reports)
	{
		var errors = new List<string>();
		_app.SetErrorHandler((source, error) => errors.Add($"{source}: {error.Message}"));
		var fonts = new UiFontRegistry();
		_app.AddPlugin(new UiPlugin { TextMeasurer = measuresFonts ? new FontTextMeasurer(fonts) : null });
		var measurer = _app.GetResource<UiTextMeasure>().Measurer;
		if (measuresFonts)
			_app.AddResource(fonts);
		Start();
		_app.Update();
		_app.Update();
		Assert.Equal(reports, errors.Count(e => e.Contains(nameof(FontTextMeasurer))));
		Assert.Same(measurer, _app.GetResource<UiTextMeasure>().Measurer);
	}

	[Fact]
	public void FeedAllocatesNothing()
	{
		Start(new Window { Handle = Open });
		_mouse = (new(10, 10), MouseButtons.Left, 1, true);
		long before = 0, allocated = 0;
		_app.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); })
			.InStage(InputPlugin.FeedStage).Before(InputPlugin.FeedSet).Build();
		_app.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; })
			.InStage(Stage.First).Build();
		for (var i = 0; i < 100; i++)
			_app.Update();
		allocated = 0;
		for (var i = 0; i < 100; i++)
			_app.Update();
		Assert.Equal(0, allocated);
	}
}
