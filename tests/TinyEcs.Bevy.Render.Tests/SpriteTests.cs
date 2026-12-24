using System.Numerics;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class SpriteTests
{
	// The half of SpritePlugin that needs no GPU.
	private struct SpritesWithoutGpu : IPlugin
	{
		public readonly void Build(App app) => SpritePlugin.AddBounds(app);
	}

	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new SpritesWithoutGpu());
	private World World => _app.GetWorld();
	private Assets<Image> Images => _app.GetResource<Assets<Image>>();

	public SpriteTests()
	{
		World.Entity().Set(new Window { LogicalSize = new(800, 600) }).Set(new PrimaryWindow());
		World.Entity().Set(new Camera2d());
	}

	private Handle<Image> AddImage(int width, int height) => Images.Add(Image.NewRenderTarget(width, height));

	private EntityView Spawn(Sprite sprite, float x = 0, float y = 0) => World.Entity().Set(sprite).Set(Transform.FromXY(x, y));

	private Bounds2d Bounds(EntityView entity)
	{
		_app.Update();
		return World.Get<Bounds2d>(entity.ID);
	}

	private bool Seen(EntityView entity)
	{
		_app.Update();
		return World.Get<ViewVisibility>(entity.ID).Value;
	}

	private static Bounds2d B(float left, float bottom, float right, float top) => new() { Min = new(left, bottom), Max = new(right, top) };

	[Fact]
	public void RequiredBySprite()
	{
		var sprite = World.Entity().Set(new Sprite()).ID;
		_app.Update();
		Assert.Equal(Vector3.One, World.Get<Transform>(sprite).Scale);
		Assert.Equal(Matrix4x4.Identity, World.Get<GlobalTransform>(sprite).Value);
		Assert.Equal(Visibility.Inherited, World.Get<Visibility>(sprite));
		Assert.True(World.Has<InheritedVisibility>(sprite));
		Assert.True(World.Has<ViewVisibility>(sprite));
		Assert.Equal(Anchor.Center, World.Get<Anchor>(sprite));
		Assert.True(World.Has<Bounds2d>(sprite));
	}

	[Fact]
	public void Defaults()
	{
		var sprite = new Sprite();
		Assert.Equal(Color.White, sprite.Color);
		Assert.Equal(default, sprite.Image);
		Assert.Null(sprite.CustomSize);
		Assert.Equal(1, new TextureSlicer().MaxCornerScale);

		var red = Sprite.FromColor(Color.Red, new(3, 4));
		Assert.Equal(Color.Red, red.Color);
		Assert.Equal(new Vector2(3, 4), red.CustomSize);
	}

	[Fact]
	public void BoundsAreTheSize()
	{
		var image = AddImage(20, 10);
		Assert.Equal(B(-10, -5, 10, 5), Bounds(Spawn(new() { Image = image })));
		Assert.Equal(B(-20, -30, 20, 30), Bounds(Spawn(new() { Image = image, CustomSize = new(40, 60) })));
		Assert.Equal(B(-20, -30, 20, 30), Bounds(Spawn(new() { Image = image, CustomSize = new(-40, 60) })));
		Assert.Equal(B(-2, -1, 2, 1), Bounds(Spawn(new() { Image = image, Rect = new Rect { Min = new(1, 1), Max = new(5, 3) } })));
	}

	[Fact]
	public void BoundsOfAnAtlasTile()
	{
		var layout = _app.GetResource<Assets<TextureAtlasLayout>>().Add(TextureAtlasLayout.FromGrid(new(8, 6), 2, 1));
		var sprite = Spawn(new() { Image = AddImage(16, 6), Atlas = new TextureAtlas { Layout = layout, Index = 1 } });
		Assert.Equal(B(-4, -3, 4, 3), Bounds(sprite));
	}

	[Fact]
	public void BoundsFollowTheAnchor()
	{
		var sprite = Spawn(new() { Image = AddImage(20, 10) }).Set(Anchor.BottomLeft);
		Assert.Equal(B(0, 0, 20, 10), Bounds(sprite));

		// In place: nothing waits for a change tick.
		World.Get<Anchor>(sprite.ID) = Anchor.TopRight;
		Assert.Equal(B(-20, -10, 0, 0), Bounds(sprite));
		World.Get<Sprite>(sprite.ID).CustomSize = new(2, 2);
		Assert.Equal(B(-2, -2, 0, 0), Bounds(sprite));
	}

	[Fact]
	public void BoundsFollowTheImage()
	{
		var image = AddImage(20, 10);
		var sprite = Spawn(new() { Image = image });
		Assert.Equal(B(-10, -5, 10, 5), Bounds(sprite));

		Images.GetMut(image) = Image.NewRenderTarget(40, 10);
		Assert.Equal(B(-20, -5, 20, 5), Bounds(sprite));

		Images.Remove(image);
		Assert.Equal(default, Bounds(sprite));
		World.Get<Sprite>(sprite.ID).CustomSize = new(4, 4);
		Assert.Equal(B(-2, -2, 2, 2), Bounds(sprite));
	}

	[Fact]
	public void OffScreenIsCulled()
	{
		var image = AddImage(20, 20);
		Assert.True(Seen(Spawn(new() { Image = image }, 405)));
		Assert.False(Seen(Spawn(new() { Image = image }, 420)));
		Assert.True(Seen(Spawn(new() { Image = image }, 420).Set(Anchor.CenterRight)));
		Assert.False(Seen(Spawn(new() { Image = image }, 405).Set(Anchor.CenterLeft)));
		Assert.True(Seen(Spawn(new() { Image = image }, 420).Set(new NoFrustumCulling())));
	}

	[Fact]
	public void MirroredAndTurnedAreCulledWhereTheyAre()
	{
		var image = AddImage(100, 2);
		var mirrored = Spawn(new() { Image = image }).Set(Anchor.CenterLeft);
		Assert.True(Seen(mirrored.Set(Transform.FromXY(450, 0) with { Scale = new(-1, 1, 1) })));
		Assert.False(Seen(mirrored.Set(Transform.FromXY(-450, 0) with { Scale = new(-1, 1, 1) })));

		var turned = Spawn(new() { Image = image }, 0, 330);
		Assert.False(Seen(turned));
		World.Get<Transform>(turned.ID).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		Assert.True(Seen(turned));
	}

	[Fact]
	public void PluginKeepsTheHostsResources()
	{
		var layouts = new Assets<TextureAtlasLayout>();
		var app = new App(new World(), ThreadingMode.Single).AddResource(layouts).AddPlugin(new SpritesWithoutGpu());
		Assert.Same(layouts, app.GetResource<Assets<TextureAtlasLayout>>());
	}

	[Fact]
	public void SystemsAreOrdered() => Assert.Empty(_app.FindAmbiguities());

	[Fact]
	public void ReadersOfSpritesNeedNoOrder()
	{
		_app.AddSystem((Query<View<Sprite, Anchor>> _) => { }).InStage(Stage.PostUpdate).Build();
		Assert.Empty(_app.FindAmbiguities());
	}

	[Fact]
	public void NoAllocationWhenWarm()
	{
		var layout = _app.GetResource<Assets<TextureAtlasLayout>>().Add(TextureAtlasLayout.FromGrid(new(8, 8), 2, 2));
		var image = AddImage(16, 16);
		for (var i = 0; i < 500; i++)
		{
			Spawn(new() { Image = image }, i);
			Spawn(new() { Image = image, Atlas = new TextureAtlas { Layout = layout, Index = i % 5 } }, i);
			Spawn(Sprite.FromColor(Color.Red, new(4, 4)), i);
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
