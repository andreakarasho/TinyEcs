using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.UI.Widgets;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What is under the pointer in a window of 200 by 100, by the backends of sprites, meshes and the UI. Without a GPU.</summary>
public class PickingBackendTests
{
	private readonly App _app = new(new World(), ThreadingMode.Single);
	private float _now;

	public PickingBackendTests()
	{
		_app.AddPlugin(new CameraPlugin());
		_app.AddResource(new Assets<Image>());
		SpritePlugin.AddBounds(_app);
		TilemapPlugin.AddBounds(_app);
		Text2dPlugin.AddBounds(_app);
		Mesh2dPlugin.AddBounds(_app);
		Mesh3dBounds.AddTo(_app, new JointBoxes());
		_app.AddResource(new Assets<StandardMaterial>());
		MeshCaster.AddMaterial<StandardMaterial>(_app);
		World.Entity().Set(new Window { LogicalSize = new(200, 100), ScaleFactor = 1 }).Set<PrimaryWindow>();
		// Before the plugins that find what is behind it: the order does not count.
		_app.AddPlugin(new UiRenderPlugin());
		_app.AddPlugin(new SpritePickingPlugin());
		_app.AddPlugin(new MeshPickingPlugin());
	}

	private World World => _app.GetWorld();
	private Assets<Mesh> Meshes => _app.GetResource<Assets<Mesh>>();

	private ref T Of<T>(EntityView entity) where T : struct => ref World.Get<T>(entity.ID);

	private EntityView Sprite(Transform at, Vector2 size) => World.Entity().Set(at).Set(Render.Sprite.FromColor(Color.White, size));

	private EntityView Mesh3(Mesh mesh, Transform at) => World.Entity().Set(at).Set(new Mesh3d { Mesh = Meshes.Add(mesh) });

	private EntityView Camera2(Camera? camera = null) => World.Entity().Set(new Transform()).Set(new Camera2d()).Set(camera ?? new());

	private EntityView Camera3(Camera? camera = null) => World.Entity().Set(Transform.FromXYZ(0, 0, 10)).Set(new Camera3d()).Set(camera ?? new());

	/// <summary>In the window, from its top left.</summary>
	private (ulong Entity, HitData Hit)[] Under(float x, float y)
	{
		var mouse = _app.GetResource<MouseInput>();
		mouse.SetSnapshot(new(x, y), default, active: true);
		mouse.Update(_now += 16);
		_app.Update();
		return _app.GetResource<HoverMap>().Hovered.ToArray();
	}

	private ulong Front(float x, float y) => Under(x, y) is [var (entity, _), ..] ? entity : 0;

	private static void IsNear(Vector3 expected, Vector3? got, float by = 1e-3f) => Assert.True(Vector3.Distance(expected, got!.Value) <= by, $"{expected} is not {got}");

	[Fact]
	public void MeshesOutOfTheirRangeAreNotHit()
	{
		var camera = Camera3();
		var near = Mesh3(Mesh.Cuboid(), new());
		var far = Mesh3(Mesh.Cuboid(), Transform.FromXYZ(0, 0, 1));
		Assert.Equal(far.ID, Front(100, 50));
		near.Set(VisibilityRange.Abrupt(0, 11));
		far.Set(new VisibilityRange { StartMargin = new(10, 12), EndMargin = new(50, 60) });
		Assert.Equal(near.ID, Front(100, 50));
		// Some of it is there.
		Of<Transform>(camera).Translation.Z = 11.5f;
		Assert.Equal([far.ID], Under(100, 50).Select(hit => hit.Entity));
	}

	private Handle<Image> Picture(int width, int height, params byte[] alphas)
		=> _app.GetResource<Assets<Image>>().Add(Image.FromPixels(width, height, [.. alphas.SelectMany(alpha => new byte[] { 255, 255, 255, alpha })]));

	private EntityView Text(string value, Transform at)
		=> World.Entity().Set(at).Set(new Text2d(value) { Font = _app.GetResource<Assets<Font>>().Add(FontTests.Roboto) });

	[Fact]
	public void TextsByTheBoxOfTheirLines()
	{
		Camera2();
		var text = Text("wide\nI", Transform.FromXYZ(20, 10, 2)).Set(Anchor.TopLeft);
		var (entity, hit) = Assert.Single(Under(125, 45));
		Assert.Equal(text.ID, entity);
		IsNear(new(25, 5, 2), hit.Position);
		IsNear(Vector3.UnitZ, hit.Normal);
		// Also between the letters and beside a short line, and nowhere else.
		Assert.Equal(text.ID, Front(150, 75));
		Assert.Equal((0ul, 0ul, 0ul), (Front(118, 45), Front(125, 38), Front(125, 82)));
		// What reaches out of the bounds is hit too.
		text.Set(new TextBounds { Width = 0 });
		Assert.Equal(text.ID, Front(125, 45));
		text.Unset<TextBounds>();

		// A span is a part of it, and widens the box.
		Assert.Equal(0ul, Front(190, 65));
		var span = World.Entity().Set(new Text2dSpan(" and more")).ID;
		text.AddChild(span);
		Assert.Equal(text.ID, Front(190, 65));
		text.Get<Text2d>().Value = "";
		text.Get<Transform>().Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -MathF.PI / 2);
		Assert.Equal((text.ID, 0ul), (Front(110, 80), Front(150, 45)));

		World.Get<Text2dSpan>(span).Value = "";
		Assert.Empty(Under(120, 40));
	}

	// Of large bounds only where the lines are, and all of a line that reaches out of small ones.
	[Fact]
	public void EmptyBoundsOfATextAreNotHit()
	{
		Camera2();
		var text = Text("I\nI", new()).Set(new TextBounds { Width = 180, Height = 90 });
		// The box goes from 10 to 190 and from 5 to 95, and two lines are 40 high.
		foreach (var (justify, x) in new[] { (Justify.Left, 12), (Justify.Center, 100), (Justify.Right, 188), (Justify.Justified, 12) })
		{
			text.Get<Text2d>().Justify = justify;
			foreach (var at in new[] { 12, 100, 188 })
				Assert.Equal((justify, at, at == x ? text.ID : 0), (justify, at, Front(at, 40)));
			Assert.Equal(0ul, Front(x, 50));
		}
		text.Get<TextBounds>() = new() { Height = 5 };
		Assert.Equal(text.ID, Front(100, 60));
		// A line that is widened reaches both sides.
		text.Get<Text2d>().Value = "I I " + new string('I', 40);
		text.Get<TextBounds>() = new() { Width = 180, Height = 90 };
		Assert.Equal(text.ID, Front(188, 10));
	}

	[Fact]
	public void TextsAmongSprites()
	{
		Camera2();
		var text = Text("wide", Transform.FromXYZ(0, 0, 1)).ID;
		var sprite = Sprite(Transform.FromXYZ(0, 0, 1), new(100, 100));
		// At the same Z it is on it, as a name on a card.
		Assert.Equal(text, Front(100, 50));
		sprite.Get<Transform>().Translation.Z = 2;
		Assert.Equal(sprite.ID, Front(100, 50));
		sprite.Get<Transform>().Translation.Z = 0;
		World.Set(text, Pickable.Ignore);
		Assert.Equal(sprite.ID, Front(100, 50));
		World.Set(text, new Pickable());
		World.Set(text, RenderLayers.Layer(1));
		Assert.Equal(sprite.ID, Front(100, 50));
		World.Set(text, RenderLayers.Layer(0));
		Assert.Equal(text, Front(100, 50));
		World.Set(text, Visibility.Hidden);
		Assert.Equal(sprite.ID, Front(100, 50));
	}

	// Three by two tiles of 20 a side, whose corner at the bottom left is in the middle of the window.
	private EntityView Chunk(AlphaMode2d alpha, params TileData[] tiles)
	{
		// Layer 0 is opaque; of layer 1 only the top left pixel is; layer 2 is half there.
		byte[] alphas = [255, 255, 255, 255, 255, 0, 0, 0, 128, 128, 128, 128];
		var tileset = _app.GetResource<Assets<Image>>().Add(new Image { Width = 2, Height = 2, ArrayLayers = 3, Data = [.. alphas.SelectMany(a => new byte[] { 255, 255, 255, a })] });
		return World.Entity().Set(Transform.FromXYZ(30, 20, 1)).Set(new TilemapChunk { ChunkSize = new(3, 2), TileDisplaySize = new(20), Tileset = tileset, AlphaMode = alpha })
			.Set(new TilemapChunkTileData { Tiles = tiles });
	}

	[Fact]
	public void ChunksWhereTheyHaveATile()
	{
		Camera2();
		var chunk = Chunk(AlphaMode2d.Blend, new(0), new(1), default, new(1) { Orientation = TileOrientation.Rotate90 }, new(3), new(0) { Visible = false }).ID;
		var (entity, hit) = Assert.Single(Under(105, 45));
		Assert.Equal(chunk, entity);
		IsNear(new(5, 5, 1), hit.Position);
		IsNear(Vector3.UnitZ, hit.Normal);
		// The second: its top left quarter alone.
		Assert.Equal((chunk, 0ul, 0ul), (Front(125, 35), Front(135, 35), Front(125, 45)));
		// Turned to the left, what was there is at the bottom left.
		Assert.Equal((0ul, chunk), (Front(105, 15), Front(105, 25)));
		// Empty, not in the set, not visible, and beside the chunk.
		Assert.Equal((0ul, 0ul, 0ul, 0ul), (Front(150, 45), Front(130, 15), Front(150, 15), Front(95, 45)));

		_app.GetResource<SpritePickingSettings>().PickingMode = SpritePickingMode.BoundingBox;
		Assert.Equal((chunk, 0ul, 0ul), (Front(135, 35), Front(150, 45), Front(130, 15)));
		World.Get<Visibility>(chunk) = Visibility.Hidden;
		Assert.Empty(Under(105, 45));
	}

	[Fact]
	public void ChunksByTheirAlpha()
	{
		Camera2();
		var chunk = Chunk(AlphaMode2d.Mask(0.4f), new(2), new(2) { Color = Color.White with { A = 0.5f } }, new(1), new(2), new(2), new(2));
		Assert.Equal((chunk.ID, 0ul), (Front(105, 45), Front(130, 45)));
		// Opaque, all is covered that has any alpha.
		chunk.Get<TilemapChunk>().AlphaMode = AlphaMode2d.Opaque;
		_app.GetResource<SpritePickingSettings>().PickingMode = SpritePickingMode.AlphaThreshold(0.9f);
		Assert.Equal((chunk.ID, 0ul), (Front(130, 45), Front(155, 45)));
		// But for what its colour hides: that is not drawn either.
		chunk.Get<TilemapChunkTileData>().Tiles[1].Color = Color.White with { A = 0 };
		Assert.Equal(0ul, Front(130, 45));
		// Wrong, or without a set, nothing is drawn, and nothing hit.
		var tiles = chunk.Get<TilemapChunkTileData>().Tiles;
		chunk.Get<TilemapChunkTileData>().Tiles = tiles[..5];
		Assert.Equal(0ul, Front(105, 45));
		chunk.Get<TilemapChunkTileData>().Tiles = null!;
		Assert.Equal(0ul, Front(105, 45));
		chunk.Get<TilemapChunkTileData>().Tiles = tiles;
		Assert.Equal(chunk.ID, Front(105, 45));
		_app.GetResource<Assets<Image>>().Remove(chunk.Get<TilemapChunk>().Tileset);
		Assert.Equal(0ul, Front(105, 45));
	}

	/// <summary>The mouse goes away, and leaves its place as it was.</summary>
	private int CountWithoutTheMouse(float x, float y)
	{
		var mouse = _app.GetResource<MouseInput>();
		mouse.SetSnapshot(new(x, y), default, inside: false);
		mouse.Update(_now += 16);
		_app.Update();
		return _app.GetResource<HoverMap>().Hovered.Length;
	}

	[Fact]
	public void NothingIsUnderAMouseThatLeft()
	{
		Camera2();
		var sprite = Sprite(Transform.FromXY(90, 0), new(20, 20));
		var outs = 0;
		_app.AddObserver<On<PointerOut>>(_ => outs++);
		Assert.Equal(sprite.ID, Front(199, 50));
		Assert.Equal((0, 1), (CountWithoutTheMouse(199, 50), outs));
		Assert.Equal((0, 1), (CountWithoutTheMouse(199, 50), outs));
		Assert.Equal(sprite.ID, Front(199, 50));
	}

	[Fact]
	public void HoverOfTheUiEndsWhenTheMouseLeaves()
	{
		var button = World.Entity().Set(UI.Node.Default with { Width = Val.Px(200), Height = Val.Px(100) }).Set(new BackgroundColor(UI.Paint.Color.Red)).Set(new Interaction());
		var log = new List<string>();
		_app.AddObserver<On<UiOver>>(_ => log.Add("over"));
		_app.AddObserver<On<UiOut>>(_ => log.Add("out"));
		Front(199, 50);
		Assert.Equal(button.ID, Front(199, 50));
		Assert.Equal(Interaction.Hovered, Of<Interaction>(button));
		Assert.Equal(0, CountWithoutTheMouse(199, 50));
		Assert.Equal(Interaction.None, Of<Interaction>(button));
		Assert.Equal(["over", "out"], log);
		Front(199, 50);
		Assert.Equal(["over", "out", "over"], log);
	}

	[Fact]
	public void SpritesWhereTheyAre()
	{
		var camera = Camera2();
		var back = Sprite(Transform.FromXYZ(10, 20, 1), new(40, 20));
		var front = Sprite(Transform.FromXYZ(10, 20, 3), new(10, 10));
		// The middle of the window is 0, and Y goes up.
		var (entity, hit) = Assert.Single(Under(110, 30));
		Assert.Equal((front.ID, camera.ID), (entity, hit.Camera));
		IsNear(new(10, 20, 3), hit.Position);
		IsNear(Vector3.UnitZ, hit.Normal);
		Assert.Equal(back.ID, Front(125, 30));
		Assert.Equal(0ul, Front(135, 30));
		front.Set(new Pickable { ShouldBlockLower = false });
		var both = Under(110, 30);
		Assert.Equal([front.ID, back.ID], both.Select(hit => hit.Entity));
		Assert.Equal(2, both[1].Hit.Depth - both[0].Hit.Depth, 1e-3);

		front.Set(Visibility.Hidden);
		Assert.Equal([back.ID], Under(110, 30).Select(hit => hit.Entity));
		// Turned, off centre and mirrored.
		back.Set(new Transform { Translation = new(0, 0, 1), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), Scale = new(-1, 1, 1) }).Set(Anchor.CenterLeft);
		// Its right was to the left, which now is down.
		Assert.Equal(back.ID, Front(100, 85));
		Assert.Equal(0ul, Front(100, 15));
		Assert.Equal(0ul, Front(115, 85));
		back.Set(new Transform { Scale = new(0, 1, 1) });
		Assert.Equal(0ul, Front(100, 50));
	}

	[Fact]
	public void TheLaterOneOfTheSameDepthIsInFront()
	{
		Camera2();
		Sprite(new(), new(20, 20));
		var later = Sprite(new(), new(20, 20));
		Assert.Equal(later.ID, Front(100, 50));
		// A sprite before a mesh, wherever the pointer is on the two, and of two meshes the later one.
		Sprite(new(), new(300, 300)).Set(Pickable.Ignore);
		var circle = World.Entity().Set(new Transform()).Set(new Mesh2d { Mesh = Meshes.Add(Mesh.Circle(45)) });
		var ring = World.Entity().Set(new Transform()).Set(new Mesh2d { Mesh = Meshes.Add(Mesh.RegularPolygon(40, 7)) });
		for (var x = 70; x < 130; x++)
			Assert.Equal(Math.Abs(x - 100) < 10 ? later.ID : ring.ID, Front(x, 50 + 0.3f));
		Assert.Equal(circle.ID, Front(142, 50));
	}

	[Fact]
	public void ATinyDifferenceOfZCounts()
	{
		Camera2();
		var front = Sprite(Transform.FromXYZ(0, 0, 2e-5f), new(20, 20));
		Sprite(Transform.FromXYZ(0, 0, 1e-5f), new(20, 20));
		Assert.Equal(front.ID, Front(100, 50));
	}

	[Fact]
	public void OfTwoCamerasOfOneOrderTheLaterDrawsOver()
	{
		Camera2();
		Sprite(Transform.FromXYZ(0, 0, 5), new(20, 20));
		Camera2(new Camera { ClearColor = ClearColorConfig.None }).Set(RenderLayers.Layer(1));
		var over = Sprite(new(), new(20, 20)).Set(RenderLayers.Layer(1));
		Assert.Equal(over.ID, Front(100, 50));
	}

	[Fact]
	public void PixelsThatAreSeenThrough()
	{
		Camera2();
		// Seen on the left and at the bottom right.
		var image = Picture(2, 2, 255, 0, 255, 40);
		var sprite = World.Entity().Set(new Transform()).Set(new Sprite { Image = image, CustomSize = new(40, 40) });
		bool[] Corners() => [Front(90, 40) != 0, Front(110, 40) != 0, Front(90, 60) != 0, Front(110, 60) != 0];

		Assert.Equal([true, false, true, true], Corners());
		Of<Sprite>(sprite).FlipX = true;
		Assert.Equal([false, true, true, true], Corners());
		Of<Sprite>(sprite).FlipY = true;
		Assert.Equal([true, true, false, true], Corners());
		sprite.Set(new Sprite { Image = image, CustomSize = new(40, 40), AlphaMode = SpriteAlphaMode.Mask(0.5f) });
		Assert.Equal([true, false, true, false], Corners());
		Of<Sprite>(sprite).AlphaMode = SpriteAlphaMode.Opaque;
		Assert.Equal([true, true, true, true], Corners());
		Of<Sprite>(sprite).AlphaMode = default;

		var settings = _app.GetResource<SpritePickingSettings>();
		settings.PickingMode = SpritePickingMode.AlphaThreshold(0.5f);
		Assert.Equal([true, false, true, false], Corners());
		settings.PickingMode = SpritePickingMode.BoundingBox;
		Assert.Equal([true, true, true, true], Corners());
		settings.PickingMode = SpritePickingMode.AlphaThreshold(0.1f);

		// 2 by 2 tiles of 20, each with its hole at the top right.
		Of<Sprite>(sprite).ImageMode = SpriteImageMode.Tiled(true, true, 10);
		Assert.Equal([true, false, true, false], [Front(85, 35) != 0, Front(95, 35) != 0, Front(105, 55) != 0, Front(115, 55) != 0]);
		// A part of the image: the hole alone.
		sprite.Set(new Sprite { Image = image, CustomSize = new(40, 40), Rect = new Rect { Min = new(1, 0), Max = new(2, 1) } });
		Assert.Equal([false, false, false, false], Corners());

		// Without its data nobody knows. And one that is gone is not drawn.
		Assert.True(_app.GetResource<Assets<Image>>().TryGet(image, out var picture));
		picture.Data = null;
		Assert.Equal([true, true, true, true], Corners());
		_app.GetResource<Assets<Image>>().Remove(image);
		Assert.Equal([false, false, false, false], Corners());
	}

	[Fact]
	public void Meshes2dByTheirTriangles()
	{
		var camera = Camera2();
		var circle = World.Entity().Set(Transform.FromXYZ(0, 0, 2)).Set(new Mesh2d { Mesh = Meshes.Add(Mesh.Circle(20)) });
		var (entity, hit) = Assert.Single(Under(110, 50));
		Assert.Equal((circle.ID, camera.ID), (entity, hit.Camera));
		IsNear(new(10, 0, 2), hit.Position);
		IsNear(Vector3.UnitZ, hit.Normal);
		// In its box alone.
		Assert.Equal(0ul, Front(118, 32));
		// From behind, too.
		circle.Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) });
		Assert.Equal(circle.ID, Front(110, 50));
		// Tilted, a box shows a side that its rectangle knows nothing of.
		circle.Set(new Mesh2d { Mesh = Meshes.Add(Mesh.Cuboid(10, 10, 60)) }).Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2) });
		Assert.Equal(circle.ID, Front(100, 75));
	}

	[Fact]
	public void Meshes3dWithTheirPoint()
	{
		var camera = Camera3();
		var cube = Mesh3(Mesh.Cuboid(2, 2, 2), new());
		var ball = Mesh3(Mesh.UvSphere(1), Transform.FromXYZ(0, 0, -4));
		var (entity, hit) = Assert.Single(Under(100, 50));
		Assert.Equal((cube.ID, camera.ID), (entity, hit.Camera));
		// From the near plane.
		Assert.Equal(8.9f, hit.Depth, 1e-3);
		IsNear(new(0, 0, 1), hit.Position);
		IsNear(Vector3.UnitZ, hit.Normal);

		cube.Set(new Pickable { ShouldBlockLower = false });
		Assert.Equal([cube.ID, ball.ID], Under(100, 50).Select(hit => hit.Entity));
		cube.Set(Pickable.Ignore);
		Assert.Equal([ball.ID], Under(100, 50).Select(hit => hit.Entity));
		cube.Set(new Pickable { IsHoverable = false });
		Assert.Empty(Under(100, 50));

		// It moves under a mouse that rests.
		cube.Set(Transform.FromXYZ(5, 0, 0));
		Assert.Equal(ball.ID, Front(100, 50));
	}

	[Fact]
	public void OnlyWhatIsMarked()
	{
		_app.GetResource<MeshPickingSettings>().RequireMarkers = true;
		_app.GetResource<SpritePickingSettings>().RequireMarkers = true;
		var (camera2, camera3) = (Camera2(new Camera { Order = 1, ClearColor = ClearColorConfig.None }), Camera3());
		var cube = Mesh3(Mesh.Cuboid(2, 2, 2), new());
		var sprite = Sprite(new(), new(10, 10));
		Assert.Empty(Under(100, 50));
		camera2.Set(new SpritePickingCamera());
		camera3.Set(new MeshPickingCamera());
		Assert.Empty(Under(100, 50));
		cube.Set(new Pickable());
		Assert.Equal(cube.ID, Front(100, 50));
		sprite.Set(new Pickable());
		Assert.Equal(sprite.ID, Front(100, 50));
		camera2.Unset<SpritePickingCamera>();
		Assert.Equal(cube.ID, Front(100, 50));
	}

	[Fact]
	public void CamerasByOrderViewportLayersAndClearColor()
	{
		var world = Camera3();
		var cube = Mesh3(Mesh.Cuboid(2, 2, 2), new());
		// A second view at the top left, of what is on layer 1, that leaves the picture behind it.
		var map = Camera2(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Viewport = new Viewport { Width = 40, Height = 40 } }).Set(RenderLayers.Layer(1));
		var mark = Sprite(new(), new(10, 10)).Set(RenderLayers.Layer(1)).Set(new Pickable { ShouldBlockLower = false });
		cube.Set(new Transform { Scale = new(20, 20, 1) });
		var hits = Under(20, 20);
		Assert.Equal([(mark.ID, map.ID), (cube.ID, world.ID)], hits.Select(hit => (hit.Entity, hit.Hit.Camera)));
		Assert.Equal([cube.ID], Under(35, 35).Select(hit => hit.Entity));
		// Outside of it the mark is not shown, though it is there in the world.
		Assert.Equal([cube.ID], Under(100, 50).Select(hit => hit.Entity));

		// One that clears its viewport hides what was drawn before it.
		Of<Camera>(map).ClearColor = ClearColorConfig.Custom(Color.Black);
		Assert.Empty(Under(35, 35));
		Assert.Equal([mark.ID], Under(20, 20).Select(hit => hit.Entity));
		Of<Camera>(map).ClearColor = ClearColorConfig.Custom(Color.Srgb(0, 0, 0, 0.5f));
		Assert.Equal([cube.ID], Under(35, 35).Select(hit => hit.Entity));
		// The other way round it is below.
		Of<Camera>(map).Order = -1;
		Assert.Equal([cube.ID], Under(20, 20).Select(hit => hit.Entity));
		Of<Camera>(map).Order = 1;
		Of<Camera>(map).IsActive = false;
		Assert.Equal([cube.ID], Under(20, 20).Select(hit => hit.Entity));
		// What draws into an image is not in the window.
		Of<Camera>(world).Target = new() { Image = _app.GetResource<Assets<Image>>().Add(new Image { Width = 200, Height = 100, IsRenderTarget = true }) };
		Assert.Empty(Under(100, 50));
	}

	private EntityView Node(float left, float top, float width, float height, EntityView? parent = null)
	{
		var node = World.Entity().Set(new Node { PositionType = PositionType.Absolute, Left = Val.Px(left), Top = Val.Px(top), Width = Val.Px(width), Height = Val.Px(height) })
			.Set(new BackgroundColor(new(255, 0, 0, 255)));
		parent?.AddChild(node.ID);
		return node;
	}

	[Fact]
	public void TheUiIsInFrontOfTheWorld()
	{
		Camera3();
		var cube = Mesh3(Mesh.Cuboid(20, 20, 2), new());
		var panel = Node(50, 20, 100, 60);
		var button = Node(10, 10, 20, 20, panel);
		Under(0, 0);

		var (entity, hit) = Assert.Single(Under(70, 40));
		Assert.Equal((button.ID, 0ul, null, null), (entity, hit.Camera, hit.Position, hit.Normal));
		Assert.Equal(panel.ID, Front(120, 50));
		Assert.Equal(cube.ID, Front(30, 50));

		// Unless it says so.
		button.Set(new Pickable { ShouldBlockLower = false });
		Assert.Equal([button.ID, panel.ID], Under(70, 40).Select(hit => hit.Entity));
		panel.Set(Pickable.Ignore);
		Assert.Equal([button.ID, cube.ID], Under(70, 40).Select(hit => hit.Entity));
		Assert.Equal([cube.ID], Under(120, 50).Select(hit => hit.Entity));
		panel.Unset<Pickable>();
		panel.Set(new UiPointerEventsNone());
		Assert.Equal([cube.ID], Under(120, 50).Select(hit => hit.Entity));
		// One that paints nothing is not there.
		panel.Unset<UiPointerEventsNone>();
		panel.Unset<BackgroundColor>();
		Assert.Equal([cube.ID], Under(120, 50).Select(hit => hit.Entity));
	}

	[Fact]
	public void AModalKeepsThePointerFromAllElse()
	{
		Camera3();
		Mesh3(Mesh.Cuboid(20, 20, 2), new());
		var dialog = Node(50, 20, 40, 40).Set(new UiModal()).Set(new Pickable { ShouldBlockLower = false });
		Under(0, 0);
		Under(0, 0);
		Assert.Equal([dialog.ID], Under(70, 40).Select(hit => hit.Entity));
		Assert.Empty(Under(150, 50));
	}

	[Fact]
	public void AClickOnAPartOfAModelIsHeardByTheModel()
	{
		Camera3();
		var model = World.Entity().Set(Transform.FromXYZ(1, 0, 0)).Set(Visibility.Inherited);
		var part = Mesh3(Mesh.Cuboid(2, 2, 2), Transform.FromXYZ(-1, 0, 0));
		model.AddChild(part.ID);
		List<(ulong, PointerClick)> heard = [];
		var id = model.ID;
		_app.AddSystem((Commands commands) => { commands.Entity(id).Observe<On<PointerClick>>(trigger => heard.Add((trigger.EntityId, trigger.Event))); }).InStage(Stage.Startup).Build();
		Under(100, 50);
		var mouse = _app.GetResource<MouseInput>();
		foreach (var down in new[] { MouseButtons.Left, MouseButtons.None })
		{
			mouse.SetSnapshot(new(100, 50), down, active: true);
			mouse.Update(_now += 16);
			_app.Update();
		}
		var (hit, click) = Assert.Single(heard);
		Assert.Equal((part.ID, PointerButton.Primary, 1, new Vector2(100, 50)), (hit, click.Button, click.Count, click.Position));
		IsNear(new(0, 0, 1), click.Hit.Position);
	}

	[Fact]
	public void FingersHitTheUiAndTheWorldEachForItself()
	{
		Camera2();
		var sprite = Sprite(new(), new(200, 100)).ID;
		var node = Node(50, 20, 100, 60).ID;
		var other = World.Entity().Set(new Window { LogicalSize = new(200, 100) }).ID;
		var touches = _app.GetResource<Touches>();
		touches.Feed(new() { Phase = TouchPhase.Started, Id = 1, Position = new(60, 30) });
		touches.Feed(new() { Phase = TouchPhase.Started, Id = 2, Position = new(10, 10) });
		touches.Feed(new() { Phase = TouchPhase.Started, Id = 3, Position = new(60, 30), Window = other });
		_app.GetResource<MouseInput>().SetSnapshot(new(190, 90), MouseButtons.None);
		_app.GetResource<MouseInput>().Update(_now += 16);
		_app.Update();
		touches.Feed(new() { Phase = TouchPhase.Moved, Id = 2, Position = new(10, 11) });
		_app.Update();
		var map = _app.GetResource<HoverMap>();
		ulong[] Under(PointerId pointer) => [.. map.Of(pointer).ToArray().Select(hit => hit.Entity)];
		Assert.Equal([node], Under(PointerId.Touch(1)));
		Assert.Equal([sprite], Under(PointerId.Touch(2)));
		Assert.Empty(Under(PointerId.Touch(3)));
		Assert.Equal([sprite], Under(PointerId.Mouse));
	}

	/// <summary>Recorded before there was more than one pointer: what the UI and the world hear of a mouse, all of it in order. Anew since a row
	/// that is scrolled away is not hit where it was last.</summary>
	[Fact]
	public void AMouseAloneIsHeardAsItAlwaysWas()
	{
		_app.AddPlugin(new UiWindowPlugin());
		_app.AddPlugin(new UiWheelRoutingPlugin());
		_app.AddPlugin(new UiScrollbarPlugin());
		_app.AddPlugin(new UiTextEditPlugin());
		_app.AddPlugin(new UiWidgetsPlugin());
		Camera2();
		Dictionary<ulong, string> names = [];
		void Name(string name, EntityView entity) => names[entity.ID] = name;
		Name("sprite", Sprite(new(), new(150, 80)));
		var window = Node(20, 10, 90, 80).Set(new UiMovable()).Set(new GlobalZIndex(1)).Set(new Interaction());
		Name("window", window);
		var button = Node(5, 5, 30, 20).Set(new Interaction()).Set(new Button()).Set(new Focusable()).Set(new UiNoWindowDrag());
		Name("button", button);
		window.AddChild(button.ID);
		var list = Node(5, 30, 60, 30).Set(new Interaction()).Set(new ScrollPosition()).Set(new UiScrollbar());
		(Of<Node>(list).Overflow, Of<Node>(list).FlexDirection) = (Overflow.Scroll, FlexDirection.Column);
		Name("list", list);
		window.AddChild(list.ID);
		for (var i = 0; i < 4; i++)
		{
			var row = World.Entity().Set(new Node { Width = Val.Px(50), Height = Val.Px(20), FlexShrink = 0 }).Set(new BackgroundColor(new(1, 1, 1, 1))).Set(new Interaction());
			Name($"row{i}", row);
			list.AddChild(row.ID);
		}
		var field = Node(130, 40, 50, 20).Set(new Interaction()).Set(new Text("some text")).Set(new TextInput()).Set(new EditableText());
		Name("field", field);

		var heard = new StringBuilder();
		var events = 0;
		void Log<T>() where T : struct => _app.AddObserver<On<T>>(trigger =>
		{
			events++;
			heard.Append(names.GetValueOrDefault(trigger.EntityId, "?")).Append(' ').Append(typeof(T).Name).Append(';');
		});
		Log<UiOver>();
		Log<UiOut>();
		Log<UiPointerDown>();
		Log<UiPointerUp>();
		Log<UiClick>();
		Log<UiDoubleClick>();
		Log<UiMove>();
		Log<UiScroll>();
		Log<UiRightClick>();
		Log<Activate>();
		Log<FocusGained>();
		Log<FocusLost>();
		Log<PointerOver>();
		Log<PointerOut>();
		Log<PointerEnter>();
		Log<PointerLeave>();
		Log<PointerMove>();
		Log<PointerPress>();
		Log<PointerRelease>();
		Log<PointerClick>();
		Log<PointerDragStart>();
		Log<PointerDrag>();
		Log<PointerDragEnd>();

		var random = new Random(6);
		var mouse = _app.GetResource<MouseInput>();
		var (at, down) = (new Vector2(100, 50), MouseButtons.None);
		for (var frame = 0; frame < 3000; frame++)
		{
			if (random.Next(20) == 0)
				at = new(random.Next(200), random.Next(100));
			else if (random.Next(2) == 0)
				at += new Vector2(random.Next(-4, 5), random.Next(-4, 5));
			if (random.Next(5) == 0)
				down ^= MouseButtons.Left;
			mouse.SetSnapshot(at, down, random.Next(20) == 0 ? random.Next(-1, 2) : 0, inside: at.X is >= 0 and < 200 && at.Y is >= 0 and < 100);
			mouse.Update(_now += 16);
			_app.GetResource<Time>().Total = _now;
			_app.Update();
			ref var place = ref Of<Node>(window);
			heard.Append(CultureInfo.InvariantCulture, $"{place.Left.Value:F2} {place.Top.Value:F2} {Of<ScrollPosition>(list).OffsetY:F2}\n");
			// Back where it can be hit.
			if (frame % 100 == 0)
			{
				(place.Left, place.Top) = (Val.Px(20), Val.Px(10));
				_app.GetResource<UiLayoutContext>().MarkLayoutDirty();
			}
		}
		Assert.Equal((4450, "7A83CF963F355C5C"), (events, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(heard.ToString())))[..16]));
	}

	[Fact]
	public void SystemsAreOrdered()
	{
		Under(0, 0);
		// Which backend adds first does not count: what they hit is sorted.
		Assert.Empty(_app.FindAmbiguities().Where(found => found.Schedule.Contains(PickingPlugin.PickingStage.Name) && found.Conflicts.Except([typeof(PointerHits)]).Any()).Select(found => found.ToString()));
	}

	[Fact]
	public void NothingIsAllocated()
	{
		Camera3();
		Camera2(new Camera { Order = 1, ClearColor = ClearColorConfig.None });
		var see = new Pickable { ShouldBlockLower = false };
		Mesh3(Mesh.UvSphere(3), new()).Set(see);
		Mesh3(Mesh.Cuboid(2, 2, 0), new() { Scale = new(1, 1, 0) }).Set(see);
		var skin = SkinScene.Skin(World, new());
		Mesh3(SkinScene.Face(SkinScene.Bar()), new()).Set(skin).Set(new MorphWeights(1, 1, 1)).Set(new MeshMorphWeights()).Set(see);
		World.Entity().Set(new Transform()).Set(new Sprite { Image = Picture(1, 1, 255), CustomSize = new(30, 30), ImageMode = SpriteImageMode.Tiled(true, true, 1) }).Set(see);
		World.Entity().Set(new Transform()).Set(new Mesh2d { Mesh = Meshes.Add(Mesh.Circle(20)) }).Set(see);
		Node(0, 0, 200, 100).Set(see);
		for (var i = 0; i < 4; i++)
			Under(100, 50);
		Assert.Equal(6, Under(100, 50).Length);
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_app));
	}
}
