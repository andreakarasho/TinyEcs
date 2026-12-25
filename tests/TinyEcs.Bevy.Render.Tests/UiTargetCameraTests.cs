using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>A UI that is painted where its camera draws. The target is 100 by 100.</summary>
public sealed class UiTargetCameraPaintTests : UiScene
{
	private static Viewport Part(int x, int y, int width, int height) => new() { X = x, Y = y, Width = width, Height = height };

	[GpuFact]
	public void EachPartOfAPictureHasItsOwn()
	{
		Start();
		var (left, right) = (_h.SpawnCamera(1, ClearColorConfig.None, Part(0, 0, 50, 100)), _h.SpawnCamera(2, ClearColorConfig.None, Part(50, 20, 50, 60)));
		Box(0, 90, 100, 10, White); // of all, over the whole target
		Box(10, 10, 100, 20, Red).Set(new UiTargetCamera(left)); // cut at the end of its camera
		var turned = Box(10, 10, 20, 10, Green).Set(new UiTargetCamera(right));
		turned.Set(new UiTransform { Rotation = MathF.PI / 2 }); // 15..25 by 5..25 there
		Node(0, 40, 50, 100).Set(new UiTargetCamera(right)).Set(new BackgroundColor(Blue)); // cut below
		Frames();
		Assert.Equal((255, 0, 0, 255), _h.Pixel(12, 12));
		Assert.Equal((255, 0, 0, 255), _h.Pixel(49, 29));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(51, 12));
		Assert.Equal((0, 255, 0, 255), _h.Pixel(50 + 16, 20 + 7));
		Assert.Equal((0, 255, 0, 255), _h.Pixel(50 + 23, 20 + 23));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(50 + 12, 20 + 15));
		Assert.Equal((0, 0, 255, 255), _h.Pixel(52, 61));
		Assert.Equal((0, 0, 255, 255), _h.Pixel(98, 79));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(98, 81));
		Assert.Equal((255, 255, 255, 255), _h.Pixel(98, 95));

		// The camera shows another part, and then nothing.
		_h.Get<Camera>(right).Viewport = Part(0, 40, 50, 60);
		Frames();
		Assert.Equal((0, 0, 255, 255), _h.Pixel(2, 85));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(52, 61));
		_h.Get<Camera>(right).IsActive = false;
		Frames();
		Assert.Equal((0, 0, 0, 255), _h.Pixel(2, 85));
		Assert.Equal((255, 0, 0, 255), _h.Pixel(12, 12));
	}

	[GpuFact]
	public void ACameraPaintsItsOwnIntoAnImageThatAnotherShows()
	{
		Start();
		var image = _h.Images.Add(Image.NewRenderTarget(40, 20));
		var camera = _h.SpawnCamera(-1, ClearColorConfig.Custom(Color.Black), target: image);
		Node(0, 0, 0, 0).Set(new UiTargetCamera(camera)).Set(new BackgroundColor(Green)).Get<UiNode>() = UiNode.Default with { Width = Val.Percent(50), Height = Val.Percent(100) };
		// The two are blurred each on its own.
		Box(10, 0, 10, 10, Red).Set(new UiTargetCamera(camera));
		Node(30, 0, 10, 20).Set(new BackdropBlur { Radius = 3 }).Set(new UiTargetCamera(camera));
		Node(60, 60, 40, 40).Set(new BackdropBlur { Radius = 3 });
		Node(10, 10, 40, 20).Set(new UiImage { ImageData = image });
		Frames(3);
		Assert.Equal((0, 255, 0, 255), _h.Pixel(12, 12));
		Assert.Equal((255, 0, 0, 255), _h.Pixel(22, 12));
		Assert.Equal((0, 255, 0, 255), _h.Pixel(22, 25));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(35, 20));
		Assert.Equal((0, 0, 0, 255), _h.Pixel(52, 12));
	}

	[GpuFact]
	public void APainterGetsTheUnitsOfItsCamera()
	{
		Start();
		_h.App.GetResource<UiZoom>().Value = 2;
		var camera = _h.SpawnCamera(1, ClearColorConfig.None, Part(50, 0, 50, 100));
		var painter = new Recorder();
		Node(5, 5, 10, 10).Set(new UiCustom { Data = painter }).Set(new UiTargetCamera(camera));
		Frames();
		Assert.Equal((60, 10, 20, 20), (painter.Box.X, painter.Box.Y, painter.Box.Width, painter.Box.Height));
		Assert.Equal(new(2), painter.PixelsPerUnit);
	}

	private sealed class Recorder : IUiPainter
	{
		public BoundingBox Box;
		public Vector2 PixelsPerUnit;
		public void Paint(ref UiPaintContext context) => (Box, PixelsPerUnit) = (context.Box, context.PixelsPerUnit);
	}
}

/// <summary>The mouse and the fingers on the UI of cameras in two windows of 200 by 100.</summary>
public sealed class UiTargetCameraPointerTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly ulong _primary, _other;
	private float _now;

	public UiTargetCameraPointerTests()
	{
		_primary = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 1, 1) }).Set<PrimaryWindow>().ID;
		_other = World.Entity().Set(new Window { LogicalSize = new(200, 100), Handle = new(WindowSystem.Win32, 2, 1) }).ID;
		_app.AddPlugin(new CameraPlugin());
		_app.AddPlugin(new PickingPlugin());
		_app.AddPlugin(new UiRenderPlugin());
		_app.AddPlugin(new UiWindowPlugin());
	}

	private World World => _app.GetWorld();
	private UiLayoutContext Layout => _app.GetResource<UiLayoutContext>();
	private ulong[] Hovered => [.. _app.GetResource<HoverMap>().Hovered.ToArray().Select(hit => hit.Entity)];

	private ulong Camera(ulong window, int order = 0, Viewport? viewport = null)
		=> World.Entity().Set(new Camera2d()).Set(new Camera { Order = order, Viewport = viewport, Target = new() { Window = window } }).ID;

	private EntityView Button(float x, float y, ulong camera = 0)
	{
		var button = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(x), Top = Val.Px(y), Width = Val.Px(50), Height = Val.Px(50) })
			.Set(new BackgroundColor(UiColor.Red)).Set(new Interaction());
		return camera == 0 ? button : button.Set(new UiTargetCamera(camera));
	}

	private void Mouse(float x, float y, ulong window, MouseButtons buttons = default)
	{
		var mouse = _app.GetResource<MouseInput>();
		mouse.SetSnapshot(new(x, y), buttons, window: window);
		mouse.Update(_now += 16);
		_app.Update();
	}

	[Fact]
	public void TheMouseIsOnTheUiOfTheWindowThatItIsIn()
	{
		var (here, there) = (Button(0, 0), Button(0, 0, Camera(_other)));
		Mouse(20, 20, 0);
		Mouse(20, 20, 0);
		foreach (var (window, expected) in new[] { (0ul, here), (_other, there), (_primary, here), (_other, there) })
		{
			Mouse(20, 20, window);
			Assert.Equal(expected.ID, Layout.HoveredEntity);
			Assert.Equal([expected.ID], Hovered);
		}
		Mouse(80, 20, _other);
		Assert.Equal(0ul, Layout.HoveredEntity);
	}

	[Fact]
	public void OfTwoInOneWindowTheUpperOneWithSomethingThereHasIt()
	{
		var camera = Camera(0, 1, new() { X = 100, Width = 100, Height = 100 });
		var (below, beside, above) = (Button(100, 0), Button(100, 50), Button(0, 0, camera));
		Mouse(120, 20, 0);
		Mouse(120, 20, 0);
		Assert.Equal(above.ID, Layout.HoveredEntity);
		Mouse(120, 70, 0);
		Assert.Equal(beside.ID, Layout.HoveredEntity);
		Assert.Equal([beside.ID], Hovered);
		above.Delete();
		Mouse(120, 20, 0);
		Mouse(120, 20, 0);
		Assert.Equal(below.ID, Layout.HoveredEntity);
	}

	[Fact]
	public void AWindowIsDraggedOnItsOwnSurfaceUntilTheButtonIsUp()
	{
		var camera = Camera(0, 1, new() { X = 100, Width = 100, Height = 100 });
		var window = Button(10, 10, camera).Set(new UiMovable()).Set(new GlobalZIndex(1));
		Button(0, 0);
		Mouse(120, 20, 0);
		Mouse(120, 20, 0);
		Mouse(120, 20, 0, MouseButtons.Left);
		Mouse(130, 35, 0, MouseButtons.Left);
		Assert.Equal((20, 25), (window.Get<UiNode>().Left.Value, window.Get<UiNode>().Top.Value));
		// Over what is of all, and out of its own camera.
		Mouse(20, 20, 0, MouseButtons.Left);
		Assert.Equal((-90, 10), (window.Get<UiNode>().Left.Value, window.Get<UiNode>().Top.Value));
		Assert.Equal(camera, Layout.PointerCamera);
		Mouse(20, 20, 0);
		Mouse(20, 20, 0);
		Assert.Equal(0ul, Layout.PointerCamera);
	}

	[Fact]
	public void AFingerIsOnTheUiOfItsWindow()
	{
		var (here, there) = (Button(0, 0), Button(100, 0, Camera(_other)));
		var clicked = new List<ulong>();
		_app.AddObserver<On<UiClick>>(trigger => clicked.Add(trigger.EntityId));
		_app.Update();
		_app.Update();
		void Tap(float x, ulong window)
		{
			foreach (var phase in new[] { TouchPhase.Started, TouchPhase.Ended })
			{
				_app.GetResource<Touches>().Feed(new() { Phase = phase, Id = 1, Position = new(x, 20), Window = window });
				Mouse(0, 0, 0);
			}
			Mouse(0, 0, 0);
			Mouse(0, 0, 0);
		}
		Tap(120, _other);
		Assert.Equal([there.ID], clicked);
		Tap(120, 0);
		Assert.Equal([there.ID], clicked);
		Tap(20, 0);
		Assert.Equal([there.ID, here.ID], clicked);
	}
}

/// <summary>The mouse over a <see cref="ViewportNode"/> of 100 by 50 at (40, 20), whose camera sees 200 by 100, as the window has two pixels in a unit.</summary>
public sealed class ViewportNodePointerTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private readonly ulong _camera;
	private readonly EntityView _node, _behind;
	private float _now;

	public ViewportNodePointerTests()
	{
		World.Entity().Set(new Window { LogicalSize = new(200, 100), ScaleFactor = 2, Handle = new(WindowSystem.Win32, 1, 1) }).Set<PrimaryWindow>();
		_app.AddPlugin(new CameraPlugin());
		_app.AddResource(new Assets<Image>());
		SpritePlugin.AddBounds(_app);
		Mesh2dPlugin.AddBounds(_app);
		Mesh3dBounds.AddTo(_app, new JointBoxes());
		_app.AddResource(new Assets<StandardMaterial>());
		MeshCaster.AddMaterial<StandardMaterial>(_app);
		_app.AddPlugin(new SpritePickingPlugin());
		_app.AddPlugin(new MeshPickingPlugin());
		_app.AddPlugin(new UiRenderPlugin());
		var image = _app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(1, 1));
		// What the main camera sees is hidden by the node.
		World.Entity().Set(new Camera2d());
		World.Entity().Set(new Transform()).Set(Sprite.FromColor(Color.White, new(1000)));
		_camera = World.Entity().Set(new Camera2d()).Set(new Camera { Order = -1, Target = new() { Image = image } }).Set(RenderLayers.Layer(1)).ID;
		_behind = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(200), Height = Val.Px(100) }).Set(new BackgroundColor(UiColor.Red));
		_node = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(40), Top = Val.Px(20), Width = Val.Px(100), Height = Val.Px(50) })
			.Set(new GlobalZIndex(1)).Set(new BackgroundColor(UiColor.Blue)).Set(new ViewportNode { Camera = _camera });
	}

	private World World => _app.GetWorld();

	private ulong Sprite_(float x, float y, float z = 0)
		=> World.Entity().Set(Transform.FromXYZ(x, y, z)).Set(Sprite.FromColor(Color.White, new(20))).Set(RenderLayers.Layer(1)).ID;

	private ulong[] Move(float x, float y, MouseButtons buttons = default)
	{
		for (var i = _now == 0 ? 4 : 1; i > 0; i--)
		{
			var mouse = _app.GetResource<MouseInput>();
			mouse.SetSnapshot(new(x, y), buttons);
			mouse.Update(_now += 16);
			_app.Update();
		}
		return [.. _app.GetResource<HoverMap>().Hovered.ToArray().Select(hit => hit.Entity)];
	}

	[Fact]
	public void WhatTheCameraShowsIsUnderThePointerWithTheNode()
	{
		// 60 to the right of the middle and 20 up, in pixels: 30 and 10 of the window.
		var (sprite, below) = (Sprite_(60, 20, 1), Sprite_(70, 20));
		Move(0, 0);
		Assert.True(_app.GetResource<Assets<Image>>().TryGet(World.Get<Camera>(_camera).Target.Image, out var image));
		Assert.Equal((200, 100), (image.Width, image.Height));
		Assert.Equal([_node.ID, sprite], Move(90 + 30, 45 - 10));
		Assert.True(_app.GetResource<HoverMap>().TryGet(sprite, out var hit));
		Assert.Equal(_camera, hit.Camera);
		Assert.Equal(60, hit.Position!.Value.X, 0.001f);
		Assert.Equal(20, hit.Position!.Value.Y, 0.001f);
		Assert.Equal([_node.ID, below], Move(90 + 37, 45 - 10));
		// Nothing there, and nothing of what is behind the node.
		Assert.Equal([_node.ID], Move(90, 45));
		Assert.Equal([_behind.ID], Move(10, 10));

		// One that is not to be there itself, and that shows what is behind it where its camera shows nothing.
		_node.Set(Pickable.Ignore);
		Assert.Equal([sprite], Move(90 + 30, 45 - 10));
		Assert.Equal([_behind.ID], Move(90, 45));
		// Turned: what was to the right is below.
		_node.Unset<Pickable>();
		_node.Set(new UiTransform { Rotation = MathF.PI / 2 });
		Move(0, 0);
		Assert.Equal([_node.ID, sprite], Move(90 + 10, 45 + 30));
	}

	[Fact]
	public void ItIsClicked()
	{
		var sprite = Sprite_(0, 0);
		var clicked = new List<ulong>();
		_app.AddObserver<On<PointerClick>>(trigger => clicked.Add(trigger.EntityId));
		Move(90, 45);
		Move(90, 45, MouseButtons.Left);
		Move(90, 45);
		Assert.Equal([_node.ID, sprite], clicked);
	}

	[Fact]
	public void TheUiOfTheCameraIsInFrontOfWhatItShows()
	{
		var sprite = Sprite_(0, 0);
		var node = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(80), Top = Val.Px(40), Width = Val.Px(20), Height = Val.Px(20) })
			.Set(new BackgroundColor(UiColor.Red)).Set(new UiTargetCamera(_camera));
		var pressed = 0;
		_app.AddObserver<On<PointerPress>>(trigger => pressed += trigger.EntityId == node.ID ? 1 : 0);
		Assert.Equal([_node.ID, node.ID], Move(88, 43));
		Move(88, 43, MouseButtons.Left);
		Assert.Equal(1, pressed);
		Assert.Equal([_node.ID, sprite], Move(92, 47));
	}

	[Fact]
	public void TheUiOfTheCameraIsHitWhereAScaleOfTheUiShowsIt()
	{
		var node = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(40), Top = Val.Px(20), Width = Val.Px(10), Height = Val.Px(10) })
			.Set(new BackgroundColor(UiColor.Red)).Set(new UiTargetCamera(_camera));
		_app.GetResource<UiScale>().Value = 2;
		// All is where it was, laid out in units half as large. The image has 200 pixels in the 100 of the node.
		Move(0, 0);
		Assert.Equal([_node.ID, node.ID], Move(61, 31));
		Assert.Equal([_node.ID, node.ID], Move(64, 34));
		Assert.Equal([_node.ID], Move(59, 29));
		Assert.Equal([_node.ID], Move(66, 36));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void WhatIsPressedWhenItsCameraGoesIsCanceled(bool isUi)
	{
		var pressed = isUi
			? World.Entity().Set(UiNode.Default with { Width = Val.Px(200), Height = Val.Px(100) }).Set(new BackgroundColor(UiColor.Red)).Set(new UiTargetCamera(_camera)).ID
			: Sprite_(0, 0);
		var heard = new List<string>();
		_app.AddObserver<On<PointerPress>>(t => Hear(t.EntityId, "press"));
		_app.AddObserver<On<PointerRelease>>(t => Hear(t.EntityId, "release"));
		_app.AddObserver<On<PointerDragStart>>(t => Hear(t.EntityId, "start"));
		_app.AddObserver<On<PointerDragEnd>>(t => Hear(t.EntityId, "end"));
		_app.AddObserver<On<PointerCancel>>(t => Hear(t.EntityId, "cancel"));
		_app.AddObserver<On<PointerOut>>(t => Hear(t.EntityId, "out"));
		Move(90, 45);
		Move(90, 45, MouseButtons.Left);
		Move(91, 45, MouseButtons.Left);
		World.Delete(_camera);
		Move(91, 45, MouseButtons.Left);
		Move(91, 45);
		Assert.Equal(["press", "start", "cancel", "end", "out"], heard);

		void Hear(ulong entity, string what)
		{
			if (entity == pressed)
				heard.Add(what);
		}
	}

	[Fact]
	public void AMeshBehindASpriteOfTheSameImage()
	{
		var target = World.Get<Camera>(_camera).Target;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.None;
		World.Entity().Set(Transform.FromXYZ(0, 0, 10)).Set(new Camera3d()).Set(new Camera { Order = -2, Target = target }).Set(RenderLayers.Layer(1));
		var mesh = World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = _app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(4, 4, 1)) }).Set(RenderLayers.Layer(1)).ID;
		var sprite = Sprite_(0, 0);
		Assert.Equal([_node.ID, sprite], Move(90, 45));
		World.Set(sprite, new Pickable { ShouldBlockLower = false });
		Assert.Equal([_node.ID, sprite, mesh], Move(90, 45));
		Assert.Equal([_node.ID, mesh], Move(97, 45));
	}

	// As every node that has no background: programs of today click through it.
	[Fact]
	public void ANodeThatIsNoSurfaceForThePointerPassesNothingOn()
	{
		var sprite = Sprite_(0, 0);
		_node.Unset<BackgroundColor>();
		Assert.Equal([_behind.ID], Move(90, 45));
		_node.Set(new UiContainsByBounds());
		Move(90, 45);
		Assert.Equal([_node.ID, sprite], Move(90, 45));
	}

	[Fact]
	public void WarmFramesAllocateNothing()
	{
		Sprite_(0, 0);
		World.Entity().Set(UiNode.Default with { Width = Val.Px(50), Height = Val.Px(50) }).Set(new BackgroundColor(UiColor.Red)).Set(new UiTargetCamera(_camera));
		// At rest: each event of one that moves is made anew.
		Move(90, 45);
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_app));
		Assert.Equal(2, _app.GetResource<HoverMap>().Hovered.Length);
	}

	// A node on the UI of the very camera that it shows.
	[Fact]
	public void ANodeThatShowsItselfEnds()
	{
		var inner = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Percent(100), Height = Val.Percent(100) })
			.Set(new BackgroundColor(UiColor.Red)).Set(new ViewportNode { Camera = _camera }).Set(new UiTargetCamera(_camera));
		_node.Set(new UiTargetCamera(_camera));
		Assert.Equal([_behind.ID], Move(90, 45));
		_node.Unset<UiTargetCamera>();
		Move(90, 45);
		Assert.Equal([_node.ID, inner.ID], Move(90, 45));
	}

	[Fact]
	public void ACameraThatIsGoneShowsNothing()
	{
		Sprite_(0, 0);
		Move(90, 45);
		World.Delete(_camera);
		Assert.Equal([_node.ID], Move(90, 45));
	}
}
