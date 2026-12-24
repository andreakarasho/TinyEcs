using System.Numerics;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.UI.Widgets;
using WebGPU;
using static WebGPU.WebGPU;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Images, from entities and pages to pixels.</summary>
public sealed class UiImagePaintTests : UiScene
{
	private static readonly UiColor Grey = new(200, 200, 200);

	// Of one colour for each letter, a letter a pixel.
	private Handle<Image> Picture(ImageFilter filter, params string[] rows)
	{
		var pixels = rows.SelectMany(row => row).SelectMany(c => c switch
		{
			'r' => new byte[] { 255, 0, 0, 255 },
			'g' => [0, 255, 0, 255],
			'b' => [0, 0, 255, 255],
			'w' => [255, 255, 255, 255],
			_ => [0, 0, 0, 0],
		}).ToArray();
		var image = Image.FromPixels(rows[0].Length, rows.Length, pixels);
		image.Filter = filter;
		return _h.Images.Add(image);
	}

	private Handle<Image> Plain(int width, int height, char c = 'w') => Picture(ImageFilter.Linear, Enumerable.Repeat(new string(c, width), height).ToArray());

	private EntityView Shown(EntityView node, Handle<Image> image, ImageFit? fit = null, bool repeat = false, float opacity = 1)
		=> node.Set(new UiImage { ImageData = new UiImageDraw { Image = image, Fit = fit ?? ImageFit.Stretch, Repeat = repeat, Opacity = opacity }, Tint = White });

	private static ImageFit Fit(BackgroundSize size) => ImageFit.Stretch with { Size = size, X = new(50, 0), Y = new(50, 0) };

	[GpuFact]
	public void ImageFillsItsBoxAndTints()
	{
		Start();
		var image = Picture(ImageFilter.Nearest, "rg", "bw");
		Node(10, 20, 40, 30).Set(new UiImage { ImageData = image });
		Node(60, 20, 20, 20).Set(new UiImage { ImageData = image, Tint = new UiColor(255, 128, 0) });
		Frames();
		Is(Red, (10, 20), (29, 34));
		Is(Green, (30, 20), (49, 34));
		Is(Blue, (10, 35), (29, 49));
		Is(White, (30, 35), (49, 49));
		Is(Black, (9, 30), (50, 30), (20, 19), (20, 50));
		Is(new(0, 128, 0), (75, 25));
		Is(new(255, 128, 0), (75, 35));
	}

	// Every value, alone and as grey.
	[GpuFact]
	public void OpaqueImageKeepsItsBytes()
	{
		Start(size: 256);
		var pixels = new byte[256 * 2 * 4];
		for (var i = 0; i < 256; i++)
		{
			new byte[] { (byte)i, (byte)i, (byte)i, 255 }.CopyTo(pixels, i * 4);
			new byte[] { (byte)i, (byte)(255 - i), (byte)(i ^ 85), 255 }.CopyTo(pixels, (256 + i) * 4);
		}
		Node(0, 10, 256, 2).Set(new UiImage { ImageData = _h.Images.Add(Image.FromPixels(256, 2, pixels)) });
		Frames();
		for (var i = 0; i < 256; i++)
		{
			Near(new(i, i, i, 255), At(i, 10));
			Near(new(i, 255 - i, i ^ 85, 255), At(i, 11));
		}
	}

	// Its colours are linear: as in a sprite they are not the bytes on the screen.
	[GpuFact]
	public void LinearImageIsEncoded()
	{
		Start();
		Node(0, 0, 10, 10).Set(new UiImage { ImageData = _h.Images.Add(Image.FromPixels(1, 1, [128, 0, 255, 255], ImageFormat.Rgba8Unorm)) });
		Frames();
		Near(new(188, 0, 255, 255), At(5, 5));
	}

	[GpuFact]
	public void TransparentImageBlendsInSrgb()
	{
		Start();
		Box(0, 0, 10, 10, White);
		Node(0, 0, 10, 10).Set(new UiImage { ImageData = _h.Images.Add(Image.FromPixels(1, 1, [100, 0, 200, 128])) });
		Frames();
		Near(new(127 + 50, 127, 127 + 100, 255), At(5, 5));
	}

	[GpuFact]
	public void ImageRoundsItsCorners()
	{
		Start();
		Shown(Node(10, 10, 40, 40), Plain(4, 4)).Set(new BorderRadius { TopLeft = 20 });
		Frames();
		Is(Black, (10, 10), (14, 14));
		Is(White, (17, 17), (49, 10), (10, 49), (49, 49));
		Assert.Contains(Enumerable.Range(10, 20), x => At(x, 12).X is > 30 and < 225);
	}

	[GpuFact]
	public void FitContainLeavesBars()
	{
		Start();
		Shown(Box(10, 10, 60, 20, Blue), Plain(5, 5, 'r'), Fit(BackgroundSize.Contain));
		Frames();
		Is(Red, (30, 10), (49, 29));
		Is(Blue, (29, 20), (50, 20), (10, 10), (69, 29));
	}

	[GpuFact]
	public void FitCoverFills()
	{
		Start();
		Shown(Box(10, 10, 60, 20, Blue), Picture(ImageFilter.Nearest, "ggg", "rwr", "bbb"), Fit(BackgroundSize.Cover));
		Frames();
		Is(Red, (10, 10), (29, 29), (69, 10));
		Is(White, (30, 10), (49, 29));
	}

	// Pixels next to the part that shows are not mixed into its edge.
	[GpuFact]
	public void SmoothImageShowsNothingOfWhatIsCut()
	{
		Start();
		Shown(Node(10, 10, 60, 20), Picture(ImageFilter.Linear, "ggg", "rrr", "bbb"), Fit(BackgroundSize.Cover));
		Frames();
		Is(Red, (10, 10), (40, 10), (69, 29));
	}

	[GpuTheory]
	[InlineData(ImageAddressMode.ClampToEdge)]
	[InlineData(ImageAddressMode.Repeat)]
	public void RepeatTiles(ImageAddressMode mode)
	{
		Start();
		var image = Picture(ImageFilter.Linear, "rg", "bw");
		_h.Images.GetMut(image).AddressMode = mode;
		Shown(Node(10, 10, 21, 21), image, new ImageFit { Width = Val.Auto, Height = Val.Auto, X = new(0, 1) }, repeat: true);
		// Without it, the edges of the image are its own in either mode.
		Shown(Node(60, 60, 20, 20), image);
		Frames();
		for (var y = 0; y < 21; y++)
			for (var x = 0; x < 21; x++)
				Is((x % 2, y % 2) switch { (1, 0) => Red, (0, 0) => Green, (1, 1) => Blue, _ => White }, (10 + x, 10 + y));
		Is(Black, (9, 15), (31, 15), (15, 31));
		Is(Red, (60, 60));
		Is(White, (79, 79));
	}

	[GpuFact]
	public void SliceKeepsCorners()
	{
		Start();
		Shown(Node(10, 10, 50, 30), Picture(ImageFilter.Linear, "rggr", "bwwb", "bwwb", "rggr"), ImageFit.Stretch with { Slice = 1, SliceScale = 4 });
		Frames();
		Is(Red, (10, 10), (13, 13), (59, 10), (56, 36), (10, 39), (59, 39));
		Is(Green, (14, 10), (55, 13), (30, 36), (30, 39));
		Is(Blue, (10, 14), (13, 35), (56, 20), (59, 35));
		Is(White, (14, 14), (55, 35), (30, 20));
		Is(Black, (9, 20), (60, 20));
	}

	[GpuFact]
	public void RotateTurns()
	{
		Start();
		// A quarter, clockwise: what was on the left is on top.
		Shown(Node(20, 30, 40, 20), Picture(ImageFilter.Nearest, "rg"), ImageFit.Stretch with { Rotate = MathF.PI / 2 });
		// An eighth: a diamond with smooth edges.
		Shown(Node(64, 64, 20, 20), Plain(3, 3), ImageFit.Stretch with { Rotate = MathF.PI / 4 });
		Frames();
		Is(Red, (31, 21), (48, 38));
		Is(Green, (31, 42), (48, 58));
		Is(Black, (28, 40), (51, 40), (40, 18), (40, 61), (64, 64), (83, 83));
		Is(White, (74, 74), (74, 62), (62, 74), (85, 74));
		var edge = Enumerable.Range(58, 32).SelectMany(y => Enumerable.Range(58, 32).Select(x => At(x, y).X)).ToArray();
		Assert.Equal(20 * 20 * 255, edge.Sum(), 20 * 20 * 255 * 0.02f);
		Assert.True(edge.Count(v => v is > 20 and < 235) > 30);
	}

	[GpuFact]
	public void SlicedImageTurnsWithoutSeams()
	{
		Start();
		Shown(Node(30, 30, 40, 40), Plain(9, 9), ImageFit.Stretch with { Slice = 3, SliceScale = 3, Rotate = 0.4f }).Set(BorderRadius.All(10));
		Frames();
		for (var y = 38; y < 62; y++)
			for (var x = 38; x < 62; x++)
				Is(White, (x, y));
		Is(Black, (30, 30));
	}

	[GpuFact]
	public void OpacityApplies()
	{
		Start();
		Shown(Node(10, 10, 20, 20), Plain(2, 2), opacity: 0.5f);
		Frames();
		Near(new(128, 128, 128, 255), At(20, 20));
	}

	[GpuFact]
	public void ImagesAndTextShareTheOrderOfTheCommands()
	{
		Start();
		var (red, green) = (Plain(2, 2, 'r'), Plain(2, 2, 'g'));
		for (var i = 0; i < 4; i++)
		{
			Shown(Node(i * 10, 0, 20, 20), i % 2 == 0 ? red : green);
			Box(i * 10 + 10, 0, 2, 20, Blue);
		}
		Frames();
		Is(Red, (5, 5), (25, 5));
		Is(Green, (15, 5), (45, 5));
		Is(Blue, (40, 5));
	}

	// ── images that come and go ─────────────────────────────────────────────

	[GpuFact]
	public void ImageThatIsNotThereIsSkipped()
	{
		Start();
		var image = Plain(4, 4, 'r');
		Shown(Box(10, 10, 20, 20, Blue), image);
		Node(40, 10, 20, 20).Set(new UiImage { ImageData = new Handle<Image>(99, 1) });
		Node(40, 40, 20, 20).Set(new UiImage { ImageData = "another renderer's" });
		Box(70, 10, 20, 20, Green);
		Frames();
		Is(Red, (20, 20));
		Is(Black, (50, 20), (50, 50));

		_h.Images.Remove(image);
		Frames();
		Is(Blue, (20, 20));
		Is(Green, (80, 20));
	}

	[GpuFact]
	public void ImageMayBeUploadedAgain()
	{
		Start();
		var image = Plain(4, 4, 'r');
		Shown(Node(10, 10, 20, 20), image);
		Frames();
		foreach (var size in new[] { 4, 7, 2 })
		{
			_h.Images.GetMut(image) = Image.FromPixels(size, size, Enumerable.Repeat(new byte[] { 0, 0, 255, 255 }, size * size).SelectMany(p => p).ToArray());
			Frames(1);
			Is(Blue, (10, 10), (29, 29));
			_h.Images.GetMut(image) = Image.FromPixels(4, 4, Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 16).SelectMany(p => p).ToArray());
			Frames(1);
			Is(Red, (10, 10), (29, 29));
		}

		// One of an impossible size is reported by the core, and not drawn.
		_h.Images.GetMut(image) = new Image { Width = 0, Height = 3 };
		_h.Frame();
		_h.Frame();
		Assert.StartsWith("image", Assert.Single(_h.Errors).Source);
		Is(Black, (20, 20));
	}

	[GpuFact]
	public void UiShowsWhatACameraDrewInThisFrame()
	{
		Start(clear: Color.Transparent);
		var target = _h.Images.Add(Image.NewRenderTarget(16, 16));
		var camera = _h.SpawnCamera(-1, ClearColorConfig.Custom(Color.Srgb(1, 0, 0, 0.5f)), target: target);
		Shown(Node(10, 10, 20, 20), target);
		Frames();
		Near(new(128, 0, 0, 255), At(20, 20), 2);
		_h.Get<Camera>(camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0, 0.5f, 1));
		Frames(1);
		Near(new(0, 128, 255, 255), At(20, 20));
	}

	// The bytes of a pass go to the window as they are, translucent and scaled too, also in the frame the image is new in.
	[GpuFact]
	public void UiShowsWhatAPassOfYourOwnDrewAsItIs()
	{
		Start();
		var picture = _h.Images.Add(Image.NewRenderTarget(16, 16));
		var color = new Vector4(0.2f, 0.1f, 0.05f, 0.5f);
		_h.Render.App.AddSystem((Res<GpuImages> images, Res<RenderDevice> device) =>
		{
			if (images.Value.TryGetTarget(picture, out var view))
				device.Value.BeginPass("own", new(view, LoadOp.Clear, color)).End();
		}).InStage(RenderSteps.Queue).Build();
		Shown(Node(10, 10, 30, 30), picture);
		Box(50, 10, 20, 20, White);
		Shown(Node(50, 10, 20, 20), picture);
		Frames(1);
		Near(new(51, 26, 13, 255), At(20, 20));
		Near(new(179, 153, 140, 255), At(60, 20)); // half of the white is left

		_h.Images.GetMut(picture) = Image.NewRenderTarget(8, 8);
		color = new(0.8f, 0.4f, 0, 1);
		Frames(1);
		Near(new(204, 102, 0, 255), At(20, 20));
		Assert.False(_h.Render.App.GetResource<GpuImages>().TryGetTarget(Plain(1, 1), out _));
	}

	// The panel of a machine in the world, say. After the last camera of the image, as that may be opaque.
	[GpuTheory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(2)]
	public void UiInAnImageShowsOnASpriteInThisFrame(int cameras)
	{
		Start(camera: false);
		var screen = _h.Images.Add(Image.NewRenderTarget(100, 100));
		_h.SpawnCamera(5, ClearColorConfig.Custom(Color.Black), target: screen);
		_h.Spawn(new Sprite { Image = _h.Target });
		for (var i = 0; i < cameras; i++)
			_h.App.GetWorld().Set(_h.SpawnCamera(i, ClearColorConfig.Custom(Color.Green)), RenderLayers.Layer(1));
		var box = Box(10, 10, 20, 20, Red);

		Vector4 OnScreen(int x, int y)
		{
			var pixels = _h.Render.ReadImage(screen);
			var i = (y * 100 + x) * 4;
			return new(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
		}
		var behind = Of(cameras == 0 ? Black : Green);
		foreach (var color in new[] { Red, Blue, White })
		{
			box.Set(new BackgroundColor(color));
			Frames(1);
			Assert.Equal((Of(color), behind), (At(20, 20), At(50, 50)));
			Assert.Equal((Of(color), behind), (OnScreen(20, 20), OnScreen(50, 50)));
		}

		// Painted once a frame, over what was cleared.
		box.Set(new BackgroundColor(new(255, 0, 0, 128)));
		Frames(1);
		Near(cameras == 0 ? new(128, 0, 0, 255) : new(128, 127, 0, 255), OnScreen(20, 20), 2);
	}

	// The UI multiplies sRGB bytes by alpha, a camera linear light: on a sprite each looks as if it was drawn there.
	[GpuFact]
	public void TranslucentUiInAnImageIsNotDarkenedOnASprite()
	{
		var (white, orange, clear) = (new UiColor(255, 255, 255, 128), new UiColor(200, 100, 50, 128), Color.Srgb(0.2f, 0.5f, 0.8f, 0.5f));
		Start(camera: false, clear: Color.Transparent, size: 40);
		Box(0, 0, 10, 40, white);
		Box(10, 0, 10, 40, orange);
		var screen = _h.Images.Add(Image.NewRenderTarget(40, 80));
		var world = _h.App.GetWorld();
		void ForScreen(ulong entity) => world.Set(entity, RenderLayers.Layer(1));
		ForScreen(_h.SpawnCamera(5, ClearColorConfig.Custom(Color.White), target: screen));
		ForScreen(_h.Spawn(new Sprite { Image = _h.Target }, Transform.FromXY(0, 20)));
		static Color Srgb(UiColor c) => Color.Srgb(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
		ForScreen(_h.Spawn(Sprite.FromColor(Srgb(white), new(10, 40)), Transform.FromXY(-15, -20)));
		ForScreen(_h.Spawn(Sprite.FromColor(Srgb(orange), new(10, 40)), Transform.FromXY(-5, -20)));
		var third = _h.Spawn(Sprite.FromColor(Color.Transparent, new(20, 40)), Transform.FromXY(10, -20));
		ForScreen(third);

		void Same(params int[] columns)
		{
			Frames();
			var pixels = _h.Render.ReadImage(screen);
			Vector4 On(int x, int y) => new(pixels[(y * 40 + x) * 4], pixels[(y * 40 + x) * 4 + 1], pixels[(y * 40 + x) * 4 + 2], pixels[(y * 40 + x) * 4 + 3]);
			foreach (var x in columns)
				Near(On(x, 60), On(x, 20), 2);
		}
		Same(5, 15, 30);

		// The clear colour too, whoever clears; and when a camera comes and goes.
		_h.App.GetResource<ClearColor>().Value = clear;
		_h.Get<Sprite>(third).Color = clear;
		Same(30);
		var camera = _h.SpawnCamera(0, ClearColorConfig.None);
		Same(30);
		_h.App.GetResource<ClearColor>().Value = Color.Transparent;
		_h.Get<Sprite>(third).Color = Color.Transparent;
		_h.Get<Camera>(camera).IsActive = false;
		Same(5, 15, 30);
	}

	[GpuFact]
	public void ImageTheUiCannotPaintToStillShowsOnASprite()
	{
		Start(camera: false);
		var screen = _h.Images.Add(Image.NewRenderTarget(100, 100));
		_h.SpawnCamera(5, ClearColorConfig.Custom(Color.Black), target: screen);
		_h.Spawn(new Sprite { Image = _h.Target, CustomSize = new(10, 10) });
		_h.Images.GetMut(_h.Target) = Image.FromPixels(1, 1, [255, 0, 0, 255]);
		_h.Frame();
		_h.Frame();
		Assert.Contains("IsRenderTarget", Assert.Single(_h.Errors).Error.Message);
		Assert.Equal(255, _h.Render.ReadImage(screen)[(50 * 100 + 50) * 4]);
	}

	// Enlarged, between an opaque element and nothing: a sprite over its own colour does not show.
	[GpuFact]
	public void EdgeOfUiInAnImageKeepsItsColourOnASprite()
	{
		Start(camera: false, clear: Color.Transparent, size: 40);
		Box(0, 0, 20, 40, new UiColor(128, 60, 200));
		var screen = _h.Images.Add(Image.NewRenderTarget(320, 320));
		_h.SpawnCamera(5, ClearColorConfig.Custom(Color.Srgb(128 / 255f, 60 / 255f, 200 / 255f)), target: screen);
		_h.Spawn(new Sprite { Image = _h.Target, CustomSize = new(320, 320) });
		Frames();
		var pixels = _h.Render.ReadImage(screen);
		for (var x = 0; x < 320; x++)
			Near(new(128, 60, 200, 255), new(pixels[x * 4], pixels[x * 4 + 1], pixels[x * 4 + 2], pixels[x * 4 + 3]), 2);
	}

	// wgpu would drop the frame, cameras included.
	[GpuFact]
	public void ImageTheUiIsPaintedToIsLeftOutAndReportedOnce()
	{
		Start();
		Shown(Node(10, 10, 20, 20), _h.Target);
		Box(40, 10, 20, 20, Red);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Is(Black, (20, 20));
		Is(Red, (50, 20));
		Assert.Contains("painted to", Assert.Single(_h.Errors).Error.Message);
	}

	[GpuFact]
	public void HostileImagesLeaveTheRest()
	{
		Start();
		var rest = Rest();
		var image = Picture(ImageFilter.Linear, "rg", "bw");
		foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 3e38f, 1e-30f, -1 })
			foreach (var repeat in new[] { false, true })
			{
				Shown(Node(10, 10, 20, 20), image, ImageFit.Stretch with { Rotate = bad, Slice = bad, SliceScale = bad }, repeat, bad);
				Shown(Node(10, 10, 20, 20), image, new ImageFit { Width = Val.Px(bad), Height = Val.Px(3), X = new(bad, bad) }, repeat);
				Shown(Node(10, 10, bad, 20), image, Fit(BackgroundSize.Cover), repeat);
				Shown(Node(bad, 10, 20, 20), image, Fit(BackgroundSize.Contain), repeat).Set(BorderRadius.All(bad));
			}
		Frames(3);
		IsUnchanged(rest);
	}

	[GpuFact]
	public void ImageThatCannotBeTurnedLiesStraight()
	{
		Start();
		Shown(Node(10, 10, 20, 20), Plain(2, 2, 'r'), ImageFit.Stretch with { Rotate = float.NaN });
		Frames();
		Is(Red, (10, 10), (29, 29));
		Is(Black, (9, 9), (30, 30));
	}

	// ── markup ──────────────────────────────────────────────────────────────

	// A page in a folder of its own, with a grey 64x64 image beside it.
	private void Page(string body, Action<MarkupDocuments>? set = null)
	{
		var folder = Directory.CreateTempSubdirectory("tinyecs-ui-").FullName;
		try
		{
			// An uncompressed 32-bit TGA.
			var tga = new byte[18 + 64 * 64 * 4];
			(tga[2], tga[12], tga[14], tga[16], tga[17]) = (2, 64, 64, 32, 8);
			for (var i = 18; i < tga.Length; i++)
				tga[i] = i % 4 == 1 ? (byte)255 : (byte)200;
			File.WriteAllBytes(Path.Combine(folder, "dot.tga"), tga);
			File.WriteAllText(Path.Combine(folder, "page.html"), $"<body style=\"margin: 0\">{body}</body>");

			_h.App.AddPlugin(new UiWidgetsPlugin());
			_h.App.AddPlugin(new MarkupPlugin());
			var pages = _h.App.GetResource<MarkupDocuments>();
			set?.Invoke(pages);
			pages.Open(_h.App.GetWorld().Entity().ID, Path.Combine(folder, "page.html"));
			for (var i = 0; i < 4; i++)
				_h.Frame();
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[GpuFact]
	public void MarkupImgLoadsItsFile()
	{
		Start();
		Page("<img src=\"dot.tga\">");
		Assert.Empty(_h.Errors);
		var box = Assert.Single(_h.App.GetResource<UiRenderCommands>().Span.ToArray(), c => c.CommandType == RenderCommandType.Image).BoundingBox;
		Assert.Equal((64f, 64f), (box.Width, box.Height));
		Is(Grey, ((int)box.X, (int)box.Y), ((int)box.X + 63, (int)box.Y + 63));
		Is(Black, ((int)box.X + 64, 5), (5, (int)box.Y + 64));
	}

	[GpuFact]
	public void HostHookIsNotReplaced()
	{
		Start();
		var asked = 0;
		Func<Commands, ulong, ImageRequest, Vector2?> own = (_, _, _) => { asked++; return new(10, 10); };
		Page("<img src=\"dot.tga\">", pages => pages.Hooks.Image = own);
		Assert.True(asked > 0);
		Assert.Same(own, _h.App.GetResource<MarkupDocuments>().Hooks.Image);
		Assert.NotNull(_h.App.GetResource<MarkupDocuments>().Hooks.ClearImage);
		Is(Black, (5, 5));
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void MissingFileIsReportedOnce()
	{
		Start();
		Page("<img src=\"gone.png\"><img src=\"gone.png\"><img src=\"dot.tga\">");
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal("markup image", source);
		Assert.Contains("gone.png", error.Message);
		Is(Grey, (10, 10));
	}

	// ── a warm frame ────────────────────────────────────────────────────────

	// Text on several pages of the atlas, images and a focused field with a selection; a wrapped field.
	private void Everything()
	{
		_h.App.AddPlugin(new UiTextEditPlugin());
		var edit = _h.App.GetResource<ActiveTextEdit>();
		edit.CaretBlinkHold = true;
		var world = _h.App.GetWorld();
		Node(0, 0, 100, 60).Set(new Text(new string(Enumerable.Range('!', 90).Select(c => (char)c).ToArray()))).Set(new TextFont { Size = 14 })
			.Set(new TextSpans { Spans = [new() { Start = 3, Length = 9, Color = Red }] });
		var image = Picture(ImageFilter.Linear, "rgb", "wrg", "bwr");
		Shown(Node(0, 60, 20, 20), image, ImageFit.Stretch with { Slice = 1 });
		Shown(Node(20, 60, 20, 20), image, ImageFit.Stretch with { Rotate = 1 }, repeat: true).Set(BorderRadius.All(4));
		Node(40, 60, 20, 20).Set(new UiImage { ImageData = Plain(3, 3) });
		var field = Box(0, 80, 60, 20, Blue).Set(new Text("field")).Set(new TextFont { Size = 16 }).Set(new TextInput()).Set(new EditableText()).Set(new Interaction()).ID;
		world.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Left = Val.Px(60), Top = Val.Px(60), Width = Val.Px(40), Height = Val.Px(40) })
			.Set(new MultilineText(40, "some lines") { SelStart = 1, SelEnd = 7 }).Set(new TextFont { Size = 14 }).Set(new TextColor(Green));
		_h.App.GetResource<InputFocus>().Entity = field;
		Frames(3);
		(edit.State.SelectStart, edit.State.SelectEnd, edit.State.Cursor) = (1, 4, 4);
		Frames(3);
		Assert.True(_h.App.GetResource<SelfEditOverlay>() is { CaretOn: true, SelOn: true });
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		Start(largestGlyphPage: 128);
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
			return $"textures {hub.textures.numAllocated}, views {hub.textureViews.numAllocated}, groups {hub.bindGroups.numAllocated}, "
				+ $"layouts {hub.bindGroupLayouts.numAllocated}/{hub.pipelineLayouts.numAllocated}, samplers {hub.samplers.numAllocated}, buffers {hub.buffers.numAllocated}";
		}

		var before = Kept();
		Start(largestGlyphPage: 128);
		Everything();
		var warm = Kept();
		// An image more, and gone again.
		var image = Plain(8, 8);
		var node = Shown(Node(0, 0, 10, 10), image);
		Frames();
		Assert.NotEqual(warm, Kept());
		_h.App.GetWorld().Delete(node.ID);
		_h.Images.Remove(image);
		Frames(3);
		Assert.Equal(warm, Kept());
		_h.Dispose();
		Assert.Equal(before, Kept());
	}
}
