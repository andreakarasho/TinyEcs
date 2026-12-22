using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

public class VisibilityTests
{
	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new CameraPlugin());
	private readonly ulong _window;
	private World World => _app.GetWorld();

	public VisibilityTests()
		=> _window = World.Entity().Set(new Window { LogicalSize = new(800, 600) }).Set(new PrimaryWindow()).ID;

	private EntityView Camera(Camera? camera = null)
		=> World.Entity().Set(camera ?? new Camera()).Set(new Camera2d());

	private EntityView Spawn(Transform transform, float halfWidth = 10, float halfHeight = 10)
		=> World.Entity().Set(transform).Set(Visibility.Inherited)
			.Set(new Bounds2d { Min = new(-halfWidth, -halfHeight), Max = new(halfWidth, halfHeight) });

	private EntityView Spawn(float x, float y = 0) => Spawn(Transform.FromXY(x, y));

	private EntityView Child(EntityView parent, Visibility visibility)
	{
		var child = World.Entity().Set(visibility);
		World.AddChild(parent.ID, child.ID);
		return child;
	}

	private bool Inherited(EntityView entity) => World.Get<InheritedVisibility>(entity.ID).Value;

	private bool Seen(EntityView entity)
	{
		_app.Update();
		return World.Get<ViewVisibility>(entity.ID).Value;
	}

	[Fact]
	public void HiddenParentHidesChildren()
	{
		Camera();
		var root = World.Entity().Set(Visibility.Hidden);
		var child = Child(root, Visibility.Inherited);
		var grandchild = Child(child, Visibility.Inherited);
		Assert.False(Seen(grandchild));
		Assert.False(Inherited(root));
		Assert.False(Inherited(child));
		Assert.False(Inherited(grandchild));

		// In place: nothing waits for a change tick.
		World.Get<Visibility>(root.ID) = Visibility.Inherited;
		Assert.True(Seen(grandchild));
	}

	[Fact]
	public void VisibleChildOfHiddenParentShows()
	{
		Camera();
		var child = Child(World.Entity().Set(Visibility.Hidden), Visibility.Visible);
		var grandchild = Child(child, Visibility.Inherited);
		Assert.True(Seen(child));
		Assert.True(Seen(grandchild));
	}

	private struct Extra { public int Value; }

	// The columns are taken by number: they must not follow the order the components were registered in.
	[Fact]
	public void HierarchyIgnoresComponentOrder()
	{
		var world = new World();
		world.AddChild(world.Entity().ID, world.Entity().ID); // Parent and Children first
		world.Entity().Set(new InheritedVisibility());
		world.Entity().Set(new Extra());
		var app = new App(world, ThreadingMode.Single).AddPlugin(new CameraPlugin());
		var (root, child, grandchild, shown) = (world.Entity().Set(Visibility.Hidden), world.Entity().Set(Visibility.Inherited),
			world.Entity().Set(Visibility.Inherited), world.Entity().Set(Visibility.Visible));
		world.AddChild(root.ID, child.ID);
		world.AddChild(child.ID, grandchild.ID);
		world.AddChild(child.ID, shown.ID);
		child.Set(new Extra { Value = 1 });
		foreach (var hidden in new[] { true, false })
		{
			root.Set(hidden ? Visibility.Hidden : Visibility.Inherited);
			app.Update();
			Assert.Equal((!hidden, !hidden, !hidden, true), (Shown(root), Shown(child), Shown(grandchild), Shown(shown)));
		}

		bool Shown(EntityView entity) => world.Get<InheritedVisibility>(entity.ID).Value;
	}

	[Fact]
	public void InheritedRootIsVisible()
	{
		var root = World.Entity().Set(Visibility.Inherited);
		_app.Update();
		Assert.True(Inherited(root));
	}

	[Fact]
	public void ChildOfParentWithoutVisibilityIsRoot()
	{
		var hidden = World.Entity().Set(Visibility.Hidden);
		var plain = World.Entity();
		World.AddChild(hidden.ID, plain.ID);
		var child = Child(plain, Visibility.Inherited);
		_app.Update();
		Assert.True(Inherited(child));
	}

	[Fact]
	public void OffScreenIsCulled()
	{
		Camera();
		var outside = Spawn(420);
		var partly = Spawn(405);
		var above = Spawn(0, 320);
		Assert.False(Seen(outside));
		Assert.True(Seen(partly));
		Assert.False(Seen(above));

		World.Get<Transform>(partly.ID).Translation.X = -420;
		Assert.False(Seen(partly));
	}

	[Fact]
	public void NegativeScaleIsNotCulled()
	{
		Camera();
		Assert.True(Seen(Spawn(Transform.FromXY(405, 0) with { Scale = new(-1, 1, 1) })));
		Assert.False(Seen(Spawn(Transform.FromXY(420, 0) with { Scale = new(-1, 1, 1) })));
	}

	[Fact]
	public void RotatedBoundsUseTheirCorners()
	{
		Camera();
		// A 100x2 bar at 45° reaches 36 to each side, up and down included.
		var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4);
		Assert.True(Seen(Spawn(Transform.FromXY(430, 0) with { Rotation = turned }, 50, 1)));
		Assert.False(Seen(Spawn(Transform.FromXY(440, 0) with { Rotation = turned }, 50, 1)));
		Assert.False(Seen(Spawn(Transform.FromXY(0, -330), 50, 1)));
		Assert.True(Seen(Spawn(Transform.FromXY(0, -330) with { Rotation = turned }, 50, 1)));
	}

	[Fact]
	public void RotatedCameraSeesItsCorners()
	{
		Camera().Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) });
		Assert.True(Seen(Spawn(0, 380)));
		Assert.False(Seen(Spawn(380)));
	}

	[Fact]
	public void MovedCameraSeesWhereItIs()
	{
		Camera().Set(Transform.FromXY(1000, 0));
		Assert.True(Seen(Spawn(1390)));
		Assert.False(Seen(Spawn(0)));
	}

	[Fact]
	public void NoFrustumCullingShows()
	{
		Camera();
		var entity = Spawn(5000).Set(new NoFrustumCulling());
		Assert.True(Seen(entity));
		entity.Set(RenderLayers.Layer(1));
		Assert.False(Seen(entity));
		entity.Set(RenderLayers.Layer(0)).Set(Visibility.Hidden);
		Assert.False(Seen(entity));
	}

	[Fact]
	public void WithoutBoundsIsNotCulled()
	{
		Camera();
		Assert.True(Seen(World.Entity().Set(Transform.FromXY(5000, 0)).Set(Visibility.Inherited)));
	}

	[Fact]
	public void LayersSeparate()
	{
		var camera = Camera();
		var sprite = Spawn(0).Set(RenderLayers.Layer(1));
		Assert.False(Seen(sprite));

		camera.Set(new RenderLayers { Mask = 0b11 });
		Assert.True(Seen(sprite));
		Assert.True(Seen(Spawn(0)));
	}

	[Fact]
	public void LayersIntersect()
	{
		Assert.True(new RenderLayers().Intersects(RenderLayers.Layer(0)));
		Assert.False(RenderLayers.Layer(31).Intersects(RenderLayers.Layer(0)));
		Assert.Throws<ArgumentOutOfRangeException>(() => RenderLayers.Layer(32));
	}

	[Fact]
	public void InactiveCameraSeesNothing()
	{
		var camera = Camera(new Camera { IsActive = false });
		var sprite = Spawn(0);
		Assert.False(Seen(sprite));

		World.Get<Camera>(camera.ID).IsActive = true;
		Assert.True(Seen(sprite));
	}

	[Fact]
	public void AnyCameraIsEnough()
	{
		Camera();
		Camera().Set(Transform.FromXY(5000, 0));
		Assert.True(Seen(Spawn(5000)));
		Assert.True(Seen(Spawn(0)));
		Assert.False(Seen(Spawn(2500)));
	}

	[Fact]
	public void WithoutAWindowTheCameraSeesNothing()
	{
		var camera = Camera();
		var sprite = Spawn(0);
		Assert.True(Seen(sprite));

		World.Delete(_window);
		Assert.False(Seen(sprite));
		Assert.Equal(Vector2.Zero, World.Get<Camera>(camera.ID).LogicalViewportSize);
		Assert.True(World.Get<Camera>(camera.ID).IsActive);
	}

	[Fact]
	public void MinimisedWindowSeesNothing()
	{
		Camera();
		var sprite = Spawn(0);
		World.Get<Window>(_window).LogicalSize = default;
		Assert.False(Seen(sprite));
		World.Get<Window>(_window).LogicalSize = new(800, 600);
		Assert.True(Seen(sprite));
	}

	// Scale 0 has no inverse: no NaN may reach the culling.
	[Theory]
	[InlineData(0, 1)]
	[InlineData(1, 0)]
	public void CameraOfNoSizeSeesNothing(float transformScale, float projectionScale)
	{
		var camera = Camera().Set(new Transform { Scale = new(transformScale) }).Set(new Projection { Scale = projectionScale });
		Assert.False(Seen(Spawn(0)));
		Assert.Equal(Vector2.Zero, World.Get<Camera>(camera.ID).LogicalViewportSize);
	}

	[Fact]
	public void ImageTargetGivesTheSize()
	{
		var images = _app.GetResource<Assets<Image>>();
		var image = images.Add(Image.NewRenderTarget(100, 50));
		var camera = Camera(new Camera { Target = new() { Image = image } });
		Assert.True(Seen(Spawn(55)));
		Assert.False(Seen(Spawn(65)));
		Assert.Equal(new Vector2(100, 50), World.Get<Camera>(camera.ID).LogicalViewportSize);

		images.Remove(image);
		Assert.False(Seen(Spawn(0)));
	}

	[Fact]
	public void ViewportIsInPhysicalPixels()
	{
		World.Get<Window>(_window).ScaleFactor = 2;
		var whole = Camera();
		var part = Camera(new Camera { Viewport = new Viewport { X = 10, Y = 10, Width = 400, Height = 200 } });
		_app.Update();
		Assert.Equal(new Vector2(800, 600), World.Get<Camera>(whole.ID).LogicalViewportSize);
		Assert.Equal(new Vector2(200, 100), World.Get<Camera>(part.ID).LogicalViewportSize);
		Assert.Equal(new Viewport { Width = 1600, Height = 1200 }, World.Get<Camera>(whole.ID).PhysicalViewport);
		Assert.Equal(new Viewport { X = 10, Y = 10, Width = 400, Height = 200 }, World.Get<Camera>(part.ID).PhysicalViewport);
	}

	// The window is 800x600; what is left of the viewport is what the camera shows.
	[Theory]
	[InlineData(700, 500, 400, 200, 700, 500, 100, 100)]
	[InlineData(-50, -20, 150, 100, 0, 0, 100, 80)]
	[InlineData(0, 0, 2000, 1000, 0, 0, 800, 600)]
	[InlineData(100, 0, int.MaxValue, 600, 100, 0, 700, 600)]
	public void ViewportIsClampedToTheTarget(int x, int y, int width, int height, int left, int top, int shownWidth, int shownHeight)
	{
		var given = new Viewport { X = x, Y = y, Width = width, Height = height };
		var entity = Camera(new Camera { Viewport = given });
		Assert.True(Seen(Spawn(shownWidth / 2 + 5)));
		Assert.False(Seen(Spawn(shownWidth / 2 + 15)));

		var camera = World.Get<Camera>(entity.ID);
		Assert.Equal(given, camera.Viewport);
		Assert.Equal(new Viewport { X = left, Y = top, Width = shownWidth, Height = shownHeight }, camera.PhysicalViewport);
		Assert.Equal(new Vector2(shownWidth, shownHeight), camera.LogicalViewportSize);
		var center = camera.WorldToViewport(new GlobalTransform(), Vector3.Zero)!.Value;
		Assert.True(Vector2.Distance(new Vector2(left, top) + camera.LogicalViewportSize / 2, center) < 1e-2f);
	}

	[Theory]
	[InlineData(800, 0, 100, 100)]
	[InlineData(0, -100, 100, 100)]
	[InlineData(0, 0, 0, 100)]
	[InlineData(10, 10, 100, -5)]
	public void ViewportOffTheTargetSeesNothing(int x, int y, int width, int height)
	{
		var camera = Camera(new Camera { Viewport = new Viewport { X = x, Y = y, Width = width, Height = height } });
		Assert.False(Seen(Spawn(0)));
		Assert.False(World.Get<Camera>(camera.ID).Draws);

		World.Get<Camera>(camera.ID).Viewport = null;
		Assert.True(Seen(Spawn(0)));
	}

	[Fact]
	public void RequiredByCamera2d()
	{
		var camera = World.Entity().Set(new Camera2d()).ID;
		_app.Update();
		Assert.True(World.Get<Camera>(camera).IsActive);
		Assert.Equal(1000, World.Get<Projection>(camera).Far);
		Assert.Equal(Msaa.Sample4, World.Get<Msaa>(camera));
		Assert.Equal(Vector3.One, World.Get<Transform>(camera).Scale);
		Assert.Equal(Matrix4x4.Identity, World.Get<GlobalTransform>(camera).Value);
	}

	[Fact]
	public void PluginKeepsTheHostsResources()
	{
		Assert.Equal(Color.FromHex(0x2B2C2FFF), _app.GetResource<ClearColor>().Value);

		var images = new Assets<Image>();
		var app = new App(new World(), ThreadingMode.Single)
			.AddResource(images).AddResource(new ClearColor { Value = Color.Red }).AddPlugin(new CameraPlugin());
		Assert.Same(images, app.GetResource<Assets<Image>>());
		Assert.Equal(Color.Red, app.GetResource<ClearColor>().Value);
	}

	// CalculateBounds is empty here, and an empty set passes no order on.
	[Fact]
	public void SystemsAreOrdered()
	{
		Assert.Empty(_app.FindAmbiguities());

		var bounds = 0;
		_app.AddSystem((Query<Data<Camera, InheritedVisibility, ViewVisibility, GlobalTransform>> _) => { bounds++; })
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).Build();
		Assert.Empty(_app.FindAmbiguities());
		_app.Update();
		Assert.Equal(1, bounds);
	}

	[Fact]
	public void ReadersOfProjectionNeedNoOrder()
	{
		_app.AddSystem((Query<View<Projection>> _) => { }).InStage(Stage.PostUpdate).Build();
		Assert.Empty(_app.FindAmbiguities());
	}

	[Fact]
	public void ReadersOfWhatIsOnlyReadNeedNoOrder()
	{
		_app.AddSystem((Query<View<GlobalTransform, Bounds2d, RenderLayers, Visibility, Parent, Children>> _) => { })
			.InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();
		Assert.Empty(_app.FindAmbiguities());
	}

	[Fact]
	public void ReadersOfWhatIsComputedNeedAnOrder()
	{
		_app.AddSystem((Query<View<InheritedVisibility, ViewVisibility>> _) => { }).InStage(Stage.PostUpdate).Build();
		var found = _app.FindAmbiguities().Select(a => a.ToString()!).ToArray();
		Assert.Equal(2, found.Length);
		Assert.Contains(found, a => a.Contains(nameof(InheritedVisibility)));
		Assert.Contains(found, a => a.Contains(nameof(ViewVisibility)));
	}

	[Fact]
	public void NoAllocationWhenWarm()
	{
		Camera();
		Camera().Set(RenderLayers.Layer(1));
		for (var i = 0; i < 250; i++)
		{
			var root = Spawn(i * 4);
			Child(Child(root, Visibility.Inherited), Visibility.Visible);
			Spawn(i).Set(RenderLayers.Layer(1));
			Spawn(i).Set(new NoFrustumCulling());
		}
		for (var i = 0; i < 50; i++)
			_app.Update();

		// The least of a few runs: the runtime itself may allocate once in a while.
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 100; i++)
				_app.Update();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
	}
}
