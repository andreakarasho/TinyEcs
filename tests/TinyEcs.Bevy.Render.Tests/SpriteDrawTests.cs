using System.Numerics;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Sprites on the GPU. The target is 64x64 with its centre at the origin; 1 unit is 1 pixel.</summary>
public class SpriteDrawTests : IDisposable
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), White = (255, 255, 255, 255),
		Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	// Red, green / blue, white.
	private Handle<Image> Four(float alpha = 1)
	{
		var a = (byte)MathF.Round(alpha * 255);
		return Add(2, 2, 255, 0, 0, a, 0, 255, 0, a, 0, 0, 255, a, 255, 255, 255, a);
	}

	private Handle<Image> Add(int width, int height, params byte[] pixels)
	{
		var image = Image.FromPixels(width, height, pixels);
		image.Filter = ImageFilter.Nearest;
		return _h.Images.Add(image);
	}

	private Handle<Image> One(byte r, byte g, byte b, byte a = 255) => Add(1, 1, r, g, b, a);

	private ulong Spawn(Sprite sprite, float x = 0, float y = 0, float z = 0) => _h.Spawn(sprite, Transform.FromXYZ(x, y, z));

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	// The middles of the quarters of a 16x16 sprite at the origin, from the top left, row by row.
	private void Shows((int, int, int, int) topLeft, (int, int, int, int) topRight, (int, int, int, int) bottomLeft, (int, int, int, int) bottomRight)
	{
		Frame();
		Assert.Equal((topLeft, topRight, bottomLeft, bottomRight), (_h.Pixel(28, 28), _h.Pixel(35, 28), _h.Pixel(28, 35), _h.Pixel(35, 35)));
	}

	private void IsFilled(int left, int top, int right, int bottom, (int, int, int, int) color)
	{
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
			Assert.Equal((x, y, x >= left && x < right && y >= top && y < bottom ? color : Black), (x, y, _h.Pixel(x, y)));
	}

	[GpuFact]
	public void RequiredBySprite()
	{
		var sprite = _h.Spawn(Sprite.FromColor(Color.Red, new(16, 16)));
		Frame();
		Assert.True(_h.App.GetWorld().Has<GlobalTransform>(sprite));
		Assert.True(_h.Get<ViewVisibility>(sprite).Value);
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void DrawsAtTheCentre()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16) });
		Shows(Red, Green, Blue, White);
		foreach (var (x, y) in new[] { (23, 32), (40, 32), (32, 23), (32, 40) })
			Assert.Equal(Black, _h.Pixel(x, y));
	}

	[GpuFact]
	public void SizeIsThatOfTheImage()
	{
		Spawn(new() { Image = Four() });
		Frame();
		Assert.Equal((Red, Green, Blue, White), (_h.Pixel(31, 31), _h.Pixel(32, 31), _h.Pixel(31, 32), _h.Pixel(32, 32)));
		Assert.Equal((Black, Black), (_h.Pixel(30, 31), _h.Pixel(32, 33)));
	}

	[GpuFact]
	public void YIsUp()
	{
		Spawn(Sprite.FromColor(Color.Red, new(16, 16)), 0, 16);
		Frame();
		IsFilled(24, 8, 40, 24, Red);
	}

	[GpuFact]
	public void TintMultiplies()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), Color = Color.Srgb(1, 0.5f, 0) });
		Frame();
		Assert.Equal((Red, Black), (_h.Pixel(28, 28), _h.Pixel(28, 35)));
		var white = _h.Pixel(35, 35);
		Assert.Equal((255, 0), (white.R, white.B));
		Assert.InRange(white.G, 126, 129); // the tint is in sRGB
	}

	[GpuFact]
	public void ColourOnlySprite()
	{
		Spawn(Sprite.FromColor(Color.Green, new(10, 20)));
		Frame();
		IsFilled(27, 22, 37, 42, Green);
	}

	[GpuFact]
	public void NoImageNoSizeDrawsNothing()
	{
		Spawn(new());
		Frame();
		IsFilled(0, 0, 0, 0, Black);
	}

	[GpuFact]
	public void FlipXSwapsColumns()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), FlipX = true });
		Shows(Green, Red, White, Blue);
	}

	[GpuFact]
	public void FlipYSwapsRows()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), FlipY = true });
		Shows(Blue, White, Red, Green);
	}

	[GpuFact]
	public void NegativeScaleMirrors()
	{
		var sprite = Spawn(new() { Image = Four(), CustomSize = new(16, 16) });
		_h.Get<Transform>(sprite).Scale = new(-1, 1, 1);
		Shows(Green, Red, White, Blue);
		_h.Get<Transform>(sprite).Scale = new(1, -1, 1);
		Shows(Blue, White, Red, Green);
	}

	[GpuFact]
	public void RotationTurnsCounterClockwise()
	{
		var sprite = Spawn(new() { Image = Four(), CustomSize = new(16, 16) });
		_h.Get<Transform>(sprite).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		Shows(Green, White, Red, Blue);
	}

	[GpuFact]
	public void ChildFollowsItsParent()
	{
		var world = _h.App.GetWorld();
		var parent = _h.Spawn(new Transform { Translation = new(16, 0, 0), Scale = new(2) });
		var child = Spawn(Sprite.FromColor(Color.Red, new(4, 4)), 4);
		world.AddChild(parent, child);
		Frame();
		IsFilled(52, 28, 60, 36, Red);
	}

	[GpuFact]
	public void RectShowsPart()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), Rect = new Rect { Min = new(1, 0), Max = new(2, 2) } });
		Shows(Green, Green, White, White);
	}

	private Handle<TextureAtlasLayout> Grid() => _h.App.GetResource<Assets<TextureAtlasLayout>>().Add(TextureAtlasLayout.FromGrid(new(1, 1), 2, 2));

	[GpuFact]
	public void AtlasIndexShowsTile()
	{
		var sprite = Spawn(new() { Image = Four(), CustomSize = new(16, 16), Atlas = new TextureAtlas { Layout = Grid(), Index = 2 } });
		Shows(Blue, Blue, Blue, Blue);
		_h.Get<Sprite>(sprite).Atlas = _h.Get<Sprite>(sprite).Atlas!.Value with { Index = 1 };
		Shows(Green, Green, Green, Green);
	}

	[GpuFact]
	public void OutOfRangeAtlasIndexDrawsNothing()
	{
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), Atlas = new TextureAtlas { Layout = Grid(), Index = 4 } });
		Frame();
		IsFilled(0, 0, 0, 0, Black);
	}

	[GpuFact]
	public void AnchorBottomLeft()
	{
		_h.App.GetWorld().Set(Spawn(Sprite.FromColor(Color.Red, new(16, 16))), Anchor.BottomLeft);
		Frame();
		IsFilled(32, 16, 48, 32, Red);
	}

	[GpuFact]
	public void HigherZIsInFront()
	{
		var red = Spawn(Sprite.FromColor(Color.Red, new(16, 16)), z: 1);
		Spawn(Sprite.FromColor(Color.Green, new(16, 16)));
		Frame();
		Assert.Equal(Red, _h.Pixel(32, 32));
		_h.Get<Transform>(red).Translation.Z = -1;
		Frame();
		Assert.Equal(Green, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void EqualZKeepsSpawnOrder()
	{
		// The images are added the other way round: their order must not count.
		var last = One(0, 0, 255);
		var first = One(255, 0, 0);
		Spawn(new() { Image = first, CustomSize = new(16, 16) });
		Spawn(Sprite.FromColor(Color.Green, new(16, 16)));
		Spawn(new() { Image = last, CustomSize = new(8, 8) });
		Frame();
		Assert.Equal(Blue, _h.Pixel(32, 32));
		Assert.Equal(Green, _h.Pixel(26, 32));
	}

	[GpuFact]
	public void HalfAlphaBlendsInLinearSpace()
	{
		Spawn(Sprite.FromColor(Color.Srgb(1, 1, 1, 0.5f), new(16, 16)));
		Frame();
		var (r, g, b, a) = _h.Pixel(32, 32);
		Assert.InRange(r, 186, 190);
		Assert.Equal((r, r, 255), (g, b, a));
	}

	[GpuFact]
	public void OpaqueIgnoresAlpha()
	{
		Spawn(new() { Image = Four(alpha: 0.2f), CustomSize = new(16, 16), Color = Color.Srgb(1, 1, 1, 0.5f), AlphaMode = SpriteAlphaMode.Opaque });
		Shows(Red, Green, Blue, White);
	}

	[GpuFact]
	public void MaskCuts()
	{
		var sprite = Spawn(new() { Image = One(255, 0, 0, 102), CustomSize = new(16, 16), AlphaMode = SpriteAlphaMode.Mask(0.5f) });
		Frame();
		IsFilled(0, 0, 0, 0, Black);

		// What is left is opaque, and the tint's alpha counts.
		_h.Get<Sprite>(sprite).AlphaMode = SpriteAlphaMode.Mask(0.3f);
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		_h.Get<Sprite>(sprite).Color.A = 0.5f;
		Frame();
		IsFilled(0, 0, 0, 0, Black);
	}

	// The left half of the image has a hole; each sprite has a threshold of its own.
	[GpuFact]
	public void MaskSpritesShareOneDraw()
	{
		var image = Add(2, 1, 255, 0, 0, 100, 0, 255, 0, 200);
		Spawn(new() { Image = image, CustomSize = new(16, 16), AlphaMode = SpriteAlphaMode.Mask(0.5f) }, -16);
		Spawn(new() { Image = image, CustomSize = new(16, 16), AlphaMode = SpriteAlphaMode.Mask(0.1f) }, 16);
		Frame();
		Assert.Equal((Black, Green), (_h.Pixel(12, 32), _h.Pixel(20, 32)));
		Assert.Equal((Red, Green), (_h.Pixel(44, 32), _h.Pixel(52, 32)));
		Assert.Equal(1, Batches);
	}

	// The three modes are drawn in passes of their own, but Z alone decides.
	[GpuFact]
	public void AlphaModesOverlapByZ()
	{
		Spawn(Sprite.FromColor(Color.Red, new(48, 48)) with { AlphaMode = SpriteAlphaMode.Opaque });
		var mask = Spawn(new() { Image = Add(2, 1, 0, 255, 0, 255, 0, 255, 0, 0), CustomSize = new(32, 32), AlphaMode = SpriteAlphaMode.Mask(0.5f) }, z: 1);
		var blend = Spawn(Sprite.FromColor(Color.Srgb(0, 0, 1, 0.5f), new(64, 8)), z: 2);

		// Blue over the background, over the opaque one, over the mask, and in its hole over the opaque one.
		Frame();
		var overNothing = _h.Pixel(4, 32);
		var overRed = _h.Pixel(12, 32);
		var overGreen = _h.Pixel(24, 32);
		Assert.InRange(overNothing.B, 186, 190);
		Assert.InRange(overRed.R, 186, 190);
		Assert.InRange(overRed.B, 186, 190);
		Assert.InRange(overGreen.G, 186, 190);
		Assert.Equal(0, overGreen.R);
		Assert.Equal(overRed, _h.Pixel(40, 32));
		Assert.Equal((Green, Red), (_h.Pixel(24, 20), _h.Pixel(40, 20)));

		// Between the two: hidden by the mask, but not in its hole.
		_h.Get<Transform>(blend).Translation.Z = 0.5f;
		Frame();
		Assert.Equal((Green, overRed, overNothing), (_h.Pixel(24, 32), _h.Pixel(40, 32), _h.Pixel(4, 32)));

		// Behind both: only seen beside them.
		_h.Get<Transform>(blend).Translation.Z = -1;
		Frame();
		Assert.Equal((Green, Red, overNothing), (_h.Pixel(24, 32), _h.Pixel(40, 32), _h.Pixel(4, 32)));

		// And the mask behind the opaque one.
		_h.Get<Transform>(mask).Translation.Z = -0.5f;
		Frame();
		Assert.Equal(Red, _h.Pixel(24, 20));
	}

	[GpuFact]
	public void RemovedImageDrawsNothing()
	{
		var image = Four();
		Spawn(new() { Image = image, CustomSize = new(16, 16) });
		Shows(Red, Green, Blue, White);
		_h.Images.Remove(image);
		Frame();
		IsFilled(0, 0, 0, 0, Black);

		// The next image gets its place: the handle, and what was bound for it, stay dead.
		var next = One(255, 0, 0);
		Assert.Equal(image.Index, next.Index);
		Frame();
		IsFilled(0, 0, 0, 0, Black);
		Spawn(new() { Image = next, CustomSize = new(16, 16) });
		Frame();
		IsFilled(24, 24, 40, 40, Red);
	}

	[GpuFact]
	public void ImageAddedLaterAppears()
	{
		// The handle the next image will get.
		var image = One(0, 0, 0);
		var later = image with { Index = image.Index + 1 };
		Spawn(new() { Image = later, CustomSize = new(16, 16) });
		Frame();
		IsFilled(0, 0, 0, 0, Black);
		Assert.Equal(later, One(255, 0, 0));
		Frame();
		IsFilled(24, 24, 40, 40, Red);
	}

	[GpuFact]
	public void ChangedImageShows()
	{
		var image = One(255, 0, 0);
		var sized = Spawn(new() { Image = image, CustomSize = new(16, 16) }, -16);
		Spawn(new() { Image = image }, 16);
		Frame();
		Assert.Equal(Red, _h.Pixel(16, 32));

		// The same texture with other pixels, then another one of another size.
		_h.Images.GetMut(image).Data = [0, 255, 0, 255];
		Frame();
		Assert.Equal(Green, _h.Pixel(16, 32));
		_h.Images.GetMut(image) = Image.FromPixels(4, 2, [.. Enumerable.Repeat((byte)255, 4 * 2 * 4)]);
		Frame();
		Assert.Equal((White, White, White), (_h.Pixel(16, 32), _h.Pixel(46, 31), _h.Pixel(49, 32)));
		Assert.Equal((Black, Black), (_h.Pixel(45, 31), _h.Pixel(50, 32)));

		_h.App.GetWorld().Delete(sized);
		Frame();
		IsFilled(46, 31, 50, 33, White);
	}

	private static unsafe (nuint Textures, nuint Views, nuint Groups, nuint Buffers, nuint Layouts, nuint Pipelines) OnTheGpu()
	{
		WGPUGlobalReport report;
		wgpuDevicePoll(RenderHarness.Device.Device, true, null);
		wgpuGenerateReport(RenderHarness.Device.Instance, &report);
		ref var hub = ref report.hub;
		return (hub.textures.numAllocated, hub.textureViews.numAllocated, hub.bindGroups.numAllocated, hub.buffers.numAllocated,
			hub.bindGroupLayouts.numAllocated, hub.renderPipelines.numAllocated);
	}

	// What is bound for an image keeps its texture alive, so it has to go with the image.
	[GpuFact]
	public void RemovedAndChangedImagesLeaveNothingBehind()
	{
		var image = One(255, 0, 0);
		var sprite = Spawn(new() { Image = image, CustomSize = new(16, 16) });
		Spawn(Sprite.FromColor(Color.Red, new(4, 4)));
		Frame();
		Frame();
		var drawn = OnTheGpu();
		for (var i = 0; i < 5; i++)
		{
			// Another size, while nothing draws it; then drawn again.
			_h.Get<Sprite>(sprite).Image = default;
			_h.Images.GetMut(image) = Image.FromPixels(2 + i, 1, new byte[(2 + i) * 4]);
			Frame();
			Frame();
			Assert.Equal(drawn with { Groups = drawn.Groups - 1 }, OnTheGpu());
			_h.Get<Sprite>(sprite).Image = image;
			Frame();
			Frame();
			Assert.Equal(drawn, OnTheGpu());
		}

		_h.Images.Remove(image);
		Frame();
		Frame();
		Assert.Equal(drawn with { Textures = drawn.Textures - 1, Views = drawn.Views - 1, Groups = drawn.Groups - 1 }, OnTheGpu());
	}

	[GpuFact]
	public void DisposeFreesWhatSpritesUsed()
	{
		var before = OnTheGpu();
		using (var other = new RenderHarness())
		{
			other.Spawn(Sprite.FromColor(Color.Red, new(4, 4)));
			other.Frame();
			Assert.NotEqual(before, OnTheGpu());
		}
		Assert.Equal(before, OnTheGpu());
	}

	[GpuFact]
	public void ImageThatCannotBeUploadedDrawsNothing()
	{
		var image = One(255, 0, 0);
		Spawn(new() { Image = image, CustomSize = new(16, 16) });
		_h.Images.GetMut(image).Data = new byte[3];
		_h.Frame();
		Assert.Single(_h.Errors); // the image's, and none of a draw
		Assert.Equal(Black, _h.Pixel(32, 32));

		_h.Images.GetMut(image).Data = [255, 0, 0, 255];
		_h.Frame();
		Assert.Single(_h.Errors);
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void RenderTargetAsTexture()
	{
		var world = _h.App.GetWorld();
		var picture = _h.Images.Add(Image.NewRenderTarget(16, 16));
		_h.Get<Camera>(_h.Camera).Order = 1;
		_h.SpawnCamera(0, ClearColorConfig.Custom(Color.Red), target: picture);
		// Only for the camera that shows it.
		world.Set(_h.Camera, RenderLayers.Layer(1));
		world.Set(Spawn(new() { Image = picture }), RenderLayers.Layer(1));
		Frame();
		IsFilled(24, 24, 40, 40, Red);
	}

	// What was drawn into an image is premultiplied; on a sprite it looks as if it was drawn there directly.
	[GpuFact]
	public void TranslucentRenderTargetIsNotDarkened()
	{
		var world = _h.App.GetWorld();
		var picture = _h.Images.Add(Image.NewRenderTarget(16, 16));
		_h.App.GetResource<ClearColor>().Value = Color.Transparent;
		world.Set(_h.SpawnCamera(-1, default, target: picture), RenderLayers.Layer(1));
		var half = Color.Srgb(1, 0.5f, 0, 0.5f);
		world.Set(Spawn(Sprite.FromColor(half, new(16, 16))), RenderLayers.Layer(1));

		var tint = Color.Srgb(1, 1, 1, 0.6f);
		Spawn(new() { Image = picture }, -20, 20);
		Spawn(Sprite.FromColor(half, new(16, 16)), 20, 20);
		Spawn(new() { Image = picture, Color = tint, CustomSize = new(20, 16), ImageMode = SpriteImageMode.Tiled(true, false, 1) }, -20, 0);
		Spawn(Sprite.FromColor(half with { A = 0.3f }, new(20, 16)), 20, 0);
		Spawn(new() { Image = picture, AlphaMode = SpriteAlphaMode.Mask(0.4f) }, -20, -20);
		Spawn(Sprite.FromColor(half with { A = 1 }, new(16, 16)), 20, -20);
		Frame();
		foreach (var y in new[] { 12, 32, 52 })
		{
			var ((r, g, b, a), (r2, g2, b2, a2)) = (_h.Pixel(12, y), _h.Pixel(52, y));
			Assert.True(Math.Abs(r - r2) <= 2 && Math.Abs(g - g2) <= 2 && b == b2 && a == a2, $"row {y}: {_h.Pixel(12, y)}, drawn there {_h.Pixel(52, y)}");
		}
	}

	[GpuFact]
	public void RenderTargetIsNotUpsideDown()
	{
		var world = _h.App.GetWorld();
		var picture = _h.Images.Add(Image.NewRenderTarget(16, 16));
		_h.Images.GetMut(picture).Filter = ImageFilter.Nearest;
		_h.SpawnCamera(-1, ClearColorConfig.Custom(Color.Black), target: picture);
		Spawn(new() { Image = Four(), CustomSize = new(16, 16) }, z: -1);
		world.Set(_h.Camera, RenderLayers.Layer(1));
		world.Set(Spawn(new() { Image = picture }), RenderLayers.Layer(1));
		Shows(Red, Green, Blue, White);
	}

	// Whether any camera sees a sprite is not enough to draw it for all of them.
	[GpuFact]
	public void EachCameraDrawsWhatItSees()
	{
		var world = _h.App.GetWorld();
		var small = new Viewport { Width = 16, Height = 16 };
		var second = _h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black), small);
		world.Set(second, new RenderLayers { Mask = 0b11 });
		world.Set(second, Transform.FromXY(100, 0));
		Spawn(Sprite.FromColor(Color.Red, new(4, 4)));
		Spawn(Sprite.FromColor(Color.Green, new(4, 4)), 100);
		world.Set(Spawn(Sprite.FromColor(Color.Blue, new(4, 4)), 4), RenderLayers.Layer(1));
		world.Set(Spawn(Sprite.FromColor(Color.Blue, new(4, 4)), 104), RenderLayers.Layer(1));
		Frame();
		Assert.Equal((Red, Black), (_h.Pixel(32, 32), _h.Pixel(36, 32)));
		Assert.Equal((Green, Blue), (_h.Pixel(8, 8), _h.Pixel(12, 8)));
		var phases = _h.Render.App.GetResource<RenderPhases>();
		Assert.Equal((1, 2), (phases[0].Transparent.Count, phases[1].Transparent.Count));
	}

	[GpuFact]
	public void HiddenIsNotDrawn()
	{
		_h.App.GetWorld().Set(Spawn(Sprite.FromColor(Color.Red, new(16, 16))), Visibility.Hidden);
		Frame();
		IsFilled(0, 0, 0, 0, Black);
	}

	[GpuFact]
	public void SlicesAndTilesDraw()
	{
		// 3x3: green corners, red sides, a blue centre.
		byte[] r = [255, 0, 0, 255], g = [0, 255, 0, 255], b = [0, 0, 255, 255];
		var frame = Add(3, 3, [.. g, .. r, .. g, .. r, .. b, .. r, .. g, .. r, .. g]);
		Spawn(new() { Image = frame, CustomSize = new(20, 10), ImageMode = SpriteImageMode.Sliced(new() { Border = BorderRect.All(1), MaxCornerScale = 2 }) }, 0, 16);
		Spawn(new() { Image = Four(), CustomSize = new(5, 4), ImageMode = SpriteImageMode.Tiled(true, true, 1), Color = Color.White }, 0.5f, -16);
		Frame();

		// The sliced one fills 22..42 x 11..21, its corners 2x2.
		Assert.Equal((Green, Red, Green), (_h.Pixel(23, 12), _h.Pixel(24, 12), _h.Pixel(40, 12)));
		Assert.Equal((Red, Blue, Blue, Red), (_h.Pixel(23, 13), _h.Pixel(24, 13), _h.Pixel(39, 18), _h.Pixel(40, 18)));
		Assert.Equal((Green, Green, Black), (_h.Pixel(22, 20), _h.Pixel(41, 20), _h.Pixel(42, 20)));

		// The tiled one fills 30..35 x 46..50: two tiles and a half.
		for (var y = 46; y < 50; y++)
		{
			var (left, right) = y % 2 == 0 ? (Red, Green) : (Blue, White);
			Assert.Equal((Black, left, right, left, right, left, Black),
				(_h.Pixel(29, y), _h.Pixel(30, y), _h.Pixel(31, y), _h.Pixel(32, y), _h.Pixel(33, y), _h.Pixel(34, y), _h.Pixel(35, y)));
		}
	}

	[GpuFact]
	public void TilesFlipAsOnePicture()
	{
		// 5x4 of a 2x2 image: the tile that is cut is at the left now, and all are turned over.
		Spawn(new() { Image = Four(), CustomSize = new(5, 4), ImageMode = SpriteImageMode.Tiled(true, true, 1), FlipX = true, FlipY = true }, 0.5f);
		Frame();
		for (var y = 30; y < 34; y++)
		{
			var (left, right) = y % 2 == 0 ? (Blue, White) : (Red, Green);
			Assert.Equal((Black, left, right, left, right, left, Black),
				(_h.Pixel(29, y), _h.Pixel(30, y), _h.Pixel(31, y), _h.Pixel(32, y), _h.Pixel(33, y), _h.Pixel(34, y), _h.Pixel(35, y)));
		}
	}

	// Texels of 4 pixels, and 5.25 rows of them: the tile that is cut, inside a texel, is at the top now.
	[GpuFact]
	public void CutTileIsAtTheTopWhenFlippedY()
	{
		var sprite = Spawn(new() { Image = Four(), CustomSize = new(4, 5.25f), ImageMode = SpriteImageMode.Tiled(true, true, 1), FlipY = true }, 0, 0.5f);
		_h.Get<Transform>(sprite).Scale = new(4);
		Frame();
		for (var fromBottom = 0; fromBottom < 21; fromBottom++)
		{
			var (left, right) = fromBottom / 4 % 2 == 0 ? (Red, Green) : (Blue, White);
			var y = 41 - fromBottom;
			Assert.Equal((y, Black, left, right, left, right, Black), (y, _h.Pixel(23, y), _h.Pixel(27, y), _h.Pixel(28, y), _h.Pixel(35, y), _h.Pixel(36, y), _h.Pixel(40, y)));
		}
		Assert.Equal((Black, Black), (_h.Pixel(30, 20), _h.Pixel(30, 42)));
	}

	// Slices with one tile each are the picture itself, so nothing may show where a tiled one meets another.
	[GpuTheory]
	[InlineData(false, 4)]
	[InlineData(true, 4)]
	[InlineData(false, 4.00002f)] // a hair more than one tile
	[InlineData(true, 4.00002f)]
	public void SmoothSlicesHaveNoSeam(bool flip, float size)
	{
		// None dark, where the 1/256 that a GPU weighs texels by is a large step.
		var pixels = new byte[4 * 4 * 4];
		for (var i = 0; i < pixels.Length; i++)
			pixels[i] = (byte)(i % 4 == 3 || i % 4 == i / 4 % 3 ? 255 : 120);
		var image = Add(4, 4, pixels);
		_h.Images.GetMut(image).Filter = ImageFilter.Linear;
		var plain = Spawn(new() { Image = image, CustomSize = new(size), FlipX = flip, FlipY = flip });
		_h.Get<Transform>(plain).Scale = new(16);
		Frame();
		var expected = _h.Render.ReadImage(_h.Target);

		_h.Get<Sprite>(plain).ImageMode = SpriteImageMode.Sliced(new() { Border = BorderRect.All(1), CenterScaleMode = SliceScaleMode.Tile(1), SidesScaleMode = SliceScaleMode.Tile(1) });
		Frame();
		Assert.Equal(9, Items);
		var drawn = _h.Render.ReadImage(_h.Target);
		var worst = expected.Zip(drawn, (a, b) => Math.Abs(a - b)).Max();
		Assert.True(worst <= 6, $"off by {worst}");
	}

	// Borders of no size are not drawn, so the centre has no neighbour whose picture it may go on with.
	[GpuFact]
	public void SmoothCentreWithoutItsBordersDoesNotShowThem()
	{
		var pixels = new byte[6 * 6 * 4];
		for (var i = 0; i < 36; i++)
			(pixels[i * 4 + (i % 6 is 0 or 5 || i / 6 is 0 or 5 ? 0 : 1)], pixels[i * 4 + 3]) = (255, 255);
		var image = Add(6, 6, pixels);
		_h.Images.GetMut(image).Filter = ImageFilter.Linear;
		Spawn(new()
		{
			Image = image, CustomSize = new(64, 64),
			ImageMode = SpriteImageMode.Sliced(new() { Border = BorderRect.All(1), MaxCornerScale = 0, CenterScaleMode = SliceScaleMode.Tile(8) }),
		});
		Frame();
		for (var i = 0; i < 64; i++)
			Assert.Equal((i, Green, Green), (i, _h.Pixel(i, 32), _h.Pixel(32, i)));
	}

	[GpuFact]
	public void TileLargerThanTheSpriteIsCut()
	{
		var sprite = Spawn(new() { Image = Four(), CustomSize = new(24, 16), ImageMode = SpriteImageMode.Tiled(true, true, 8) }, 4);
		Shows(Red, Green, Blue, White);
		Assert.Equal((Red, Blue), (_h.Pixel(44, 28), _h.Pixel(44, 35)));

		// 16 pixels of a tile of 32.
		_h.App.GetWorld().Delete(sprite);
		Spawn(new() { Image = Four(), CustomSize = new(16, 16), ImageMode = SpriteImageMode.Tiled(true, true, 16) });
		Shows(Red, Red, Red, Red);
	}

	// As many tiles as a large world or a small pattern has, in one instance.
	[GpuTheory]
	[InlineData(8208, 8208, 16)]
	[InlineData(1920, 1080, 2)]
	[InlineData(65536, 65536, 2)]
	public void ManyTilesShowThePattern(int width, int height, int tile)
	{
		var pixels = new byte[tile * tile * 4];
		for (var i = 0; i < tile * tile; i++)
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 3]) = ((byte)(i % tile < tile / 2 ? 255 : 0), (byte)(i / tile < tile / 2 ? 255 : 0), 255);
		Spawn(new() { Image = Add(tile, tile, pixels), CustomSize = new(width, height), ImageMode = SpriteImageMode.Tiled(true, true, 1) }, 100, 50);
		Frame();
		Assert.Equal(1, Items);
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			// From the top left of the sprite.
			var (column, row) = (x - 32 - 100 + width / 2, y - 32 + 50 + height / 2);
			Assert.Equal((x, y, column % tile < tile / 2 ? 255 : 0, row % tile < tile / 2 ? 255 : 0), (x, y, _h.Pixel(x, y).R, _h.Pixel(x, y).G));
		}
	}

	// A tile, red and blue, between green ones.
	private Handle<Image> Between(ImageFilter filter)
	{
		byte[] red = [255, 0, 0, 255], green = [0, 255, 0, 255], blue = [0, 0, 255, 255];
		byte[] line = [.. green, .. green, .. red, .. blue, .. green, .. green], other = [.. green, .. green, .. green, .. green, .. green, .. green];
		var image = Add(6, 4, [.. other, .. line, .. line, .. other]);
		_h.Images.GetMut(image).Filter = filter;
		return image;
	}

	[GpuTheory]
	[InlineData(ImageFilter.Nearest, 0)]
	[InlineData(ImageFilter.Linear, 0)]
	[InlineData(ImageFilter.Nearest, 0.3f)]
	[InlineData(ImageFilter.Linear, 0.3f)]
	public void TilesDoNotShowWhatIsBesideThem(ImageFilter filter, float turn)
	{
		var sprite = Spawn(new()
		{
			Image = Between(filter), Rect = new Rect { Min = new(2, 1), Max = new(4, 3) }, CustomSize = new(40, 40), ImageMode = SpriteImageMode.Tiled(true, true, 3.7f),
		});
		_h.Get<Transform>(sprite).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn);
		Frame();
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
			Assert.Equal((x, y, 0), (x, y, _h.Pixel(x, y).G));
		Assert.NotEqual(Black, _h.Pixel(32, 32));
	}

	// A cut without a border on that side has nothing but the next tile of the atlas past it.
	[GpuFact]
	public void SmoothSlicesDoNotShowWhatIsBesideThem()
	{
		Spawn(new()
		{
			Image = Between(ImageFilter.Linear), Rect = new Rect { Min = new(2, 1), Max = new(4, 3) }, CustomSize = new(60, 60),
			ImageMode = SpriteImageMode.Sliced(new() { CenterScaleMode = SliceScaleMode.Tile(7.3f) }),
		});
		Frame();
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
			Assert.Equal((x, y, 0), (x, y, _h.Pixel(x, y).G));
		Assert.NotEqual(Black, _h.Pixel(32, 32));
	}

	// Two tiles of 32 pixels, 16 to a texel: where they meet, blue goes over into red as red does into blue inside.
	// Not to the last bit: a GPU weighs neighbouring texels in steps of 1/256, which show in dark colours.
	[GpuFact]
	public void SmoothTilesHaveNoSeam()
	{
		var sprite = new Sprite
		{
			Image = Between(ImageFilter.Linear), Rect = new Rect { Min = new(2, 1), Max = new(4, 3) }, CustomSize = new(64, 64), ImageMode = SpriteImageMode.Tiled(true, true, 16),
		};
		Spawn(sprite);
		Frame();
		for (var y = 0; y < 64; y += 9)
		{
			Assert.Equal((Red, Red, Blue), (_h.Pixel(0, y), _h.Pixel(7, y), _h.Pixel(63, y)));
			for (var x = 0; x < 16; x++)
			{
				var inside = _h.Pixel(8 + x, y);
				var across = _h.Pixel(24 + x, y);
				Assert.InRange(across.B - inside.R, -6, 6);
				Assert.InRange(across.R - inside.B, -6, 6);
			}
		}
	}

	[GpuFact]
	public void HostileNumbersDoNotTouchTheOthers()
	{
		var image = Four();
		Spawn(Sprite.FromColor(Color.Red, new(8, 8)));
		foreach (var bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0, float.MaxValue, 1e30f })
		foreach (var mode in new[] { SpriteImageMode.Auto, SpriteImageMode.Scale(SpriteScalingMode.FitStart), SpriteImageMode.Tiled(true, true, bad), SpriteImageMode.Tiled(true, true, 1),
			SpriteImageMode.Sliced(new() { Border = BorderRect.All(bad), MaxCornerScale = bad, CenterScaleMode = SliceScaleMode.Tile(bad) }) })
		foreach (var alpha in new[] { SpriteAlphaMode.Blend, SpriteAlphaMode.Opaque, SpriteAlphaMode.Mask(bad) })
		{
			// Beside it, and behind it where they may grow over it.
			var beside = new Sprite { Image = image, ImageMode = mode, AlphaMode = alpha, CustomSize = new(4, 4) };
			_h.Spawn(beside, Transform.FromXYZ(20, 0, bad));
			_h.Spawn(beside with { CustomSize = new(bad, 4) }, Transform.FromXYZ(20, 0, -1));
			_h.Spawn(beside with { CustomSize = new(4, bad) }, Transform.FromXYZ(20, 0, -1));
			_h.Spawn(beside with { Rect = new Rect { Max = new(bad, 2) } }, Transform.FromXYZ(20, 0, -1));
			_h.Spawn(beside with { Rect = new Rect { Min = new(bad, bad), Max = new(2, 2) } }, Transform.FromXYZ(20, 0, -1));
			_h.Spawn(beside, Transform.FromXYZ(20, 0, -1) with { Scale = new(bad, 1, 1) });
			_h.Spawn(beside, Transform.FromXYZ(bad, bad, -1));
			_h.App.GetWorld().Set(_h.Spawn(beside, Transform.FromXYZ(20, 0, -1)), new Anchor { Value = new(bad, 0) });
		}
		Frame();
		for (var y = 28; y < 36; y++)
		for (var x = 28; x < 36; x++)
			Assert.Equal((x, y, Red), (x, y, _h.Pixel(x, y)));
	}

	// Where a pixel is partly covered, its middle may lie outside the sprite: what is beside the tile must not show.
	[GpuFact]
	public void EdgesDoNotShowTheNextTile()
	{
		var layout = _h.App.GetResource<Assets<TextureAtlasLayout>>().Add(TextureAtlasLayout.FromGrid(new(8, 8), 2, 1));
		var pixels = new byte[16 * 8 * 4];
		for (var i = 0; i < pixels.Length; i += 4)
			(pixels[i], pixels[i + 1], pixels[i + 3]) = i / 4 % 16 < 8 ? ((byte)255, (byte)0, (byte)255) : ((byte)0, (byte)255, (byte)255);
		var image = Add(16, 8, pixels);
		var sprite = Spawn(new() { Image = image, Atlas = new TextureAtlas { Layout = layout } });
		_h.Get<Transform>(sprite) = new() { Scale = new(4), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) };
		Frame();
		var partly = 0;
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
		{
			Assert.Equal(0, _h.Pixel(x, y).G);
			partly += _h.Pixel(x, y).R is > 0 and < 255 ? 1 : 0;
		}
		Assert.InRange(partly, 20, 1000);
	}

	[GpuFact]
	public void TenThousandShareOneDraw()
	{
		var image = Four();
		for (var i = 0; i < 10_000; i++)
			Spawn(new() { Image = image }, i % 100 - 50, i / 100 - 50);
		Frame();
		Assert.Equal(1, Batches);
		Assert.NotEqual(Black, _h.Pixel(0, 63));
		Assert.NotEqual(Black, _h.Pixel(63, 0));
	}

	[GpuFact]
	public void SpritesOfManyQuadsShareOneDraw()
	{
		var image = Add(3, 3, [.. Enumerable.Repeat((byte)255, 36)]);
		for (var i = 0; i < 4; i++)
		{
			Spawn(new() { Image = image, CustomSize = new(9, 9), ImageMode = SpriteImageMode.Tiled(true, true, 1) }, i * 16 - 24, 8);
			Spawn(new() { Image = image, CustomSize = new(9, 9), ImageMode = SpriteImageMode.Sliced(new() { Border = BorderRect.All(1) }) }, i * 16 - 24, -8);
		}
		Frame();
		Assert.Equal(1, Batches);
		Assert.Equal(4 + 4 * 9, Items); // a tiled area is one, however many tiles it has
		for (var i = 0; i < 4; i++)
			Assert.Equal((White, White), (_h.Pixel(i * 16 + 8, 24), _h.Pixel(i * 16 + 8, 40)));
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		var image = Four();
		_h.SpawnCamera(1, ClearColorConfig.None, new() { Width = 20, Height = 20 });
		for (var i = 0; i < 100; i++)
		{
			Spawn(new() { Image = image, AlphaMode = (i % 3) switch { 0 => SpriteAlphaMode.Blend, 1 => SpriteAlphaMode.Opaque, _ => SpriteAlphaMode.Mask(0.5f) } }, i % 50 - 25, z: i % 7);
			Spawn(new() { Image = image, CustomSize = new(9, 5), ImageMode = SpriteImageMode.Tiled(true, true, 1) });
			Spawn(Sprite.FromColor(Color.Red, new(3, 3)));
		}
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		Assert.Equal(0, AllocatedByFrames());
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void ShowingAChangedImageAllocatesNothing()
	{
		var changing = One(255, 0, 0);
		_h.Spawn(new Sprite { Image = changing });
		void Change() => _h.Images.GetMut(changing).Data![0]++;
		for (var i = 0; i < 60; i++)
		{
			Change();
			_h.App.Update();
		}
		Assert.Equal(0, AllocatedByFrames(Change));
		Assert.Empty(_h.Errors);
	}

	// The least of a few runs of 50: the runtime itself may allocate once in a while.
	private long AllocatedByFrames(Action? before = null)
	{
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var start = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 50; i++)
			{
				before?.Invoke();
				_h.App.Update();
			}
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - start);
		}
		return least;
	}

	private int Items => _h.Render.App.GetResource<RenderPhases>()[0].Transparent.Count;

	private int Batches => _h.Render.App.GetResource<RenderPhases>().Batches;
}
