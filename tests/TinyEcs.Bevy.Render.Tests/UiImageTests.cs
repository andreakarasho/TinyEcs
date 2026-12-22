using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.UI.Widgets;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.Render.Tests;

public class UiImageTests
{
	private static readonly Handle<Image> Handle = new(3, 1);
	private static readonly List<FitRects> Scratch = new();

	private static RenderCommand Command(object? data, BoundingBox box) => new()
	{
		CommandType = RenderCommandType.Image,
		BoundingBox = box,
		Image = new ImageRenderData { ImageData = data },
	};

	private static (UiPiece[] Quads, UiImageShape Shape) Paint(RenderCommand command, int width, int height, float scale = 1, float uiScale = 1)
	{
		var quads = new List<UiPiece>();
		var shape = UiImages.Add(command, width, height, new() { PixelsPerUnit = new(scale) }, uiScale, Scratch, quads);
		return (quads.ToArray(), shape);
	}

	private static Rect R(float left, float top, float right, float bottom) => new() { Min = new Vector2(left, top), Max = new Vector2(right, bottom) };

	private static ImageFit Fit(BackgroundSize size) => ImageFit.Stretch with { Size = size, X = new(50, 0), Y = new(50, 0) };

	[Fact]
	public void HandleIsReadFromBothForms()
	{
		Assert.Equal(Handle, UiImages.HandleOf(Handle));
		Assert.Equal(Handle, UiImages.HandleOf(new UiImageDraw { Image = Handle }));
		Assert.Equal(default, UiImages.HandleOf("another renderer's"));
		Assert.Equal(default, UiImages.HandleOf(null));
	}

	[Fact]
	public void ImageFillsItsBoxAndTints()
	{
		var command = Command(Handle, new BoundingBox(10, 20, 100, 50));
		var quad = Assert.Single(Paint(command, 64, 32, 1.5f).Quads);
		Assert.Equal(R(15, 30, 165, 105), quad.Rect);
		Assert.Equal(R(0, 0, 64, 32), quad.Texels);
		Assert.Equal(UiColor.White, quad.Color);

		command.Image.BackgroundColor = UiColor.Red;
		Assert.Equal(UiColor.Red, Assert.Single(Paint(command, 64, 32).Quads).Color);
	}

	[Fact]
	public void OpacityMultipliesTheTint()
	{
		var draw = new UiImageDraw { Image = Handle, Opacity = 0.5f };
		var command = Command(draw, new BoundingBox(0, 0, 10, 10));
		command.Image.BackgroundColor = new UiColor(255, 0, 0, 200);
		Assert.Equal(new UiColor(255, 0, 0, 100), Assert.Single(Paint(command, 4, 4).Quads).Color);
		draw.Opacity = 0;
		Assert.Empty(Paint(command, 4, 4).Quads);
	}

	[Fact]
	public void ShapeCarriesTheRotation()
	{
		var draw = new UiImageDraw { Image = Handle, Fit = ImageFit.Stretch with { Rotate = 1.2f } };
		var command = Command(draw, new BoundingBox(10, 20, 100, 50));
		var shape = Paint(command, 4, 4, 2).Shape;
		Assert.Equal((1.2f, new Vector2(120, 90), false), (shape.Rotate, shape.Pivot, shape.Repeat));

		// It turns around the image, not the box: here at the left.
		draw.Fit = new ImageFit { Width = Val.Px(10), Height = Val.Px(10), Rotate = 1 };
		Assert.Equal(new Vector2(15, 25), Paint(command, 4, 4).Shape.Pivot);
	}

	[Fact]
	public void FitContainLeavesBarsAndFitCoverFills()
	{
		var draw = new UiImageDraw { Image = Handle, Fit = Fit(BackgroundSize.Contain) };
		var command = Command(draw, new BoundingBox(10, 0, 100, 50));
		var contain = Assert.Single(Paint(command, 20, 20).Quads);
		Assert.Equal((R(35, 0, 85, 50), R(0, 0, 20, 20)), (contain.Rect, contain.Texels));

		draw.Fit = Fit(BackgroundSize.Cover);
		var cover = Assert.Single(Paint(command, 20, 20).Quads);
		Assert.Equal((R(10, 0, 110, 50), R(0, 5, 20, 15)), (cover.Rect, cover.Texels));
	}

	[Fact]
	public void NaturalSizeIsInCssPixels()
	{
		var command = Command(new UiImageDraw { Image = Handle, Fit = new ImageFit { Width = Val.Auto, Height = Val.Auto } }, new BoundingBox(0, 0, 100, 100));
		Assert.Equal(R(0, 0, 20, 20), Assert.Single(Paint(command, 20, 20).Quads).Rect);
		Assert.Equal(R(0, 0, 60, 60), Assert.Single(Paint(command, 20, 20, 1.5f, 2).Quads).Rect);
	}

	[Fact]
	public void RepeatTiles()
	{
		var draw = new UiImageDraw { Image = Handle, Repeat = true, Fit = new ImageFit { Width = Val.Auto, Height = Val.Auto, X = new(0, 5) } };
		var command = Command(draw, new BoundingBox(10, 10, 100, 50));
		var (quads, shape) = Paint(command, 20, 10);
		Assert.True(shape.Repeat);
		// Tiles start 5 to the right, and go left of there too.
		Assert.Equal((R(10, 10, 110, 60), R(-5, 0, 95, 50)), (quads[0].Rect, quads[0].Texels));
		Assert.Single(quads);

		draw.OneRow = true;
		var row = Assert.Single(Paint(command, 20, 10).Quads);
		Assert.Equal((R(10, 10, 110, 20), R(-5, 0, 95, 10)), (row.Rect, row.Texels));

		(draw.OneRow, draw.OneColumn) = (false, true);
		var column = Assert.Single(Paint(command, 20, 10).Quads);
		Assert.Equal((R(15, 10, 35, 60), R(0, 0, 20, 50)), (column.Rect, column.Texels));

		// Moved out of the box: nothing.
		draw.Fit = draw.Fit with { X = new(0, 500) };
		Assert.Empty(Paint(command, 20, 10).Quads);
	}

	[Fact]
	public void SliceKeepsCorners()
	{
		var draw = new UiImageDraw { Image = Handle, Fit = ImageFit.Stretch with { Slice = 4 } };
		var (quads, _) = Paint(Command(draw, new BoundingBox(10, 10, 100, 50)), 16, 16, 2);
		Assert.Equal(9, quads.Length);
		Assert.Equal((R(20, 20, 28, 28), R(0, 0, 4, 4)), (quads[0].Rect, quads[0].Texels));
		Assert.Equal((R(28, 28, 212, 112), R(4, 4, 12, 12)), (quads[4].Rect, quads[4].Texels));
		Assert.Equal((R(212, 112, 220, 120), R(12, 12, 16, 16)), (quads[8].Rect, quads[8].Texels));

		// Too small to have corners: stretched.
		Assert.Equal(R(10, 10, 110, 60), Assert.Single(Paint(Command(draw, new BoundingBox(10, 10, 100, 50)), 1, 1).Quads).Rect);
	}

	[Fact]
	public void NothingThrowsOnOddSizes()
	{
		var fits = new[]
		{
			default, ImageFit.Stretch, Fit(BackgroundSize.Cover), ImageFit.Stretch with { Slice = 4 }, ImageFit.Stretch with { Slice = -1 },
			new ImageFit { Width = Val.Px(0), Height = Val.Px(0) }, new ImageFit { Width = Val.Px(1e-30f), Height = Val.Px(float.MaxValue) },
		};
		foreach (var fit in fits)
			foreach (var repeat in new[] { false, true })
				foreach (var size in new[] { 0, 1, 64 })
					foreach (var box in new[] { 0f, -5f, 0.001f, 50f })
					{
						var quads = Paint(Command(new UiImageDraw { Fit = fit, Repeat = repeat, OneRow = repeat }, new BoundingBox(0, 0, box, box)), size, size).Quads;
						if (size == 0 || box <= 0)
							Assert.Empty(quads);
					}
	}

	[Fact]
	public void ImagesAllocateNothingOnceWarm()
	{
		var quads = new List<UiPiece>();
		var commands = new[]
		{
			Command(Handle, new BoundingBox(0, 0, 50, 50)),
			Command(new UiImageDraw { Fit = ImageFit.Stretch with { Slice = 4 } }, new BoundingBox(0, 0, 50, 50)),
			Command(new UiImageDraw { Repeat = true, Fit = Fit(BackgroundSize.Contain) }, new BoundingBox(0, 0, 50, 90)),
		};
		var before = 0L;
		for (var frame = 0; frame < 110; frame++)
		{
			if (frame == 10)
				before = GC.GetAllocatedBytesForCurrentThread();
			quads.Clear();
			foreach (ref readonly var command in commands.AsSpan())
			{
				UiImages.HandleOf(command.Image.ImageData);
				UiImages.Add(command, 16, 16, new() { PixelsPerUnit = Vector2.One }, 1, Scratch, quads);
			}
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	// ── markup ──────────────────────────────────────────────────────────────

	/// A page in a folder of its own, with a 64x64 image beside it.
	private sealed class Site : IDisposable
	{
		public readonly string Folder = Directory.CreateTempSubdirectory("tinyecs-ui-").FullName;
		public readonly App App = new(ThreadingMode.Single);
		public readonly MarkupDocuments Pages = new();
		public readonly Assets<Image> Images = new();
		public readonly List<string> Errors = new();
		private ulong _page;

		public Site(int largest = 16384)
		{
			// An uncompressed 32-bit TGA.
			var tga = new byte[18 + 64 * 64 * 4];
			(tga[2], tga[12], tga[14], tga[16], tga[17]) = (2, 64, 64, 32, 8);
			tga.AsSpan(18).Fill(200);
			File.WriteAllBytes(Path.Combine(Folder, "dot.tga"), tga);

			App.AddResource(new MouseInput()).AddResource(new KeyboardInput()).AddResource(Pages);
			App.AddPlugin(new UiPlugin { LogicalSize = new Vector2(400, 300) });
			App.AddPlugin(new UiWidgetsPlugin());
			App.AddPlugin(new MarkupPlugin());
			new MarkupImages(Pages, Images, largest, (_, e) => Errors.Add(e.Message)).SetHooks();
			App.Update();
		}

		public void Open(string body)
		{
			var file = Path.Combine(Folder, "page.html");
			File.WriteAllText(file, $"<body>{body}</body>");
			_page = Pages.Open(App.GetWorld().Entity().ID, file);
			App.Update();
			App.Update();
		}

		public ulong Element(string id) => Pages.ElementById(_page, id);
		public RenderCommand[] Drawn => App.GetResource<UiRenderCommands>().Span.ToArray().Where(c => c.CommandType == RenderCommandType.Image).ToArray();
		public void Dispose() => Directory.Delete(Folder, true);
	}

	[Fact]
	public void MarkupImgLoadsItsFile()
	{
		using var site = new Site();
		site.Open("""
			<img id="a" src="dot.tga"><img src="./dot.tga" style="opacity: 0.5">
			<div style="width: 90px; height: 90px; background-color: red; background-image: url(dot.tga); background-repeat: repeat-x"></div>
			""");

		Assert.Empty(site.Errors);
		// One file, one asset.
		Assert.Equal(1, site.Images.Count);
		var drawn = site.Drawn;
		Assert.Equal(3, drawn.Length);
		Assert.Equal((64f, 64f), (drawn[0].BoundingBox.Width, drawn[0].BoundingBox.Height));
		foreach (var command in drawn)
		{
			Assert.True(site.Images.TryGet(UiImages.HandleOf(command.Image.ImageData), out var image));
			Assert.Equal((64, 64), (image.Width, image.Height));
			// Not the background colour.
			Assert.Equal(UiColor.White, command.Image.BackgroundColor);
		}
		Assert.Equal(0.5f, ((UiImageDraw)drawn[1].Image.ImageData!).Opacity);
		Assert.True(drawn[2].Image.ImageData is UiImageDraw { Repeat: true, OneRow: true, OneColumn: false });
	}

	[Fact]
	public void MissingFileIsReportedOnce()
	{
		using var site = new Site();
		File.WriteAllText(Path.Combine(site.Folder, "bad.png"), "no image");
		site.Open("""<img id="a" src="gone.png"><img src="gone.png"><img src="bad.png"><img src="\\server\share\far.png"><img src="http://example.invalid/x.png">""");
		site.App.Update();

		Assert.Empty(site.Drawn);
		Assert.Equal(0, site.Images.Count);
		Assert.Equal(4, site.Errors.Count);
		Assert.Contains(site.Errors, e => e.Contains("gone.png"));
		Assert.Contains(site.Errors, e => e.Contains("bad.png"));
	}

	[Fact]
	public void CutJpegIsReported() => DamagedPictures.InTime(() =>
	{
		using var site = new Site();
		File.WriteAllBytes(Path.Combine(site.Folder, "cut.jpg"), DamagedPictures.Jpeg[..15]);
		site.Open("""<img src="cut.jpg"><img src="dot.tga">""");
		Assert.Contains("cut.jpg", Assert.Single(site.Errors));
		Assert.Single(site.Drawn);
	});

	// 18 bytes that claim up to 17 GB: the page stays, whether the size or the decoder refuses them.
	[Theory]
	[InlineData(16384, 20000)]
	[InlineData(int.MaxValue, 65535)]
	public void HugeFileIsReportedAndCostsNothingElse(int largest, int claimed)
	{
		using var site = new Site(largest);
		var tga = new byte[18];
		(tga[2], tga[16], tga[17]) = (2, 32, 8);
		(tga[12], tga[13], tga[14], tga[15]) = ((byte)claimed, (byte)(claimed >> 8), (byte)claimed, (byte)(claimed >> 8));
		File.WriteAllBytes(Path.Combine(site.Folder, "huge.tga"), tga);
		var before = GC.GetTotalAllocatedBytes();
		site.Open("""<img src="huge.tga"><img src="huge.tga"><img src="dot.tga">""");

		Assert.Contains("huge.tga", Assert.Single(site.Errors));
		if (claimed > largest)
			Assert.Contains("20000x20000", site.Errors[0]);
		Assert.Single(site.Drawn);
		Assert.InRange(GC.GetTotalAllocatedBytes() - before, 0, 100_000_000);
	}

	// The picture of the address it had before does not stay.
	[Fact]
	public void ImageGoesWhenItsAddressDoes()
	{
		using var site = new Site();
		site.Open("""<img id="a" src="dot.tga">""");
		Assert.Single(site.Drawn);
		site.Pages.SetAttr(site.Element("a"), "src", "gone.png");
		site.App.Update();
		site.App.Update();
		Assert.Empty(site.Drawn);
		site.Pages.SetAttr(site.Element("a"), "src", "dot.tga");
		site.App.Update();
		site.App.Update();
		Assert.Single(site.Drawn);
		site.Pages.RemoveAttr(site.Element("a"), "src");
		site.App.Update();
		site.App.Update();
		Assert.Empty(site.Drawn);
	}

	[Fact]
	public void HostHookIsNotReplaced()
	{
		var pages = new MarkupDocuments();
		Func<Commands, ulong, ImageRequest, Vector2?> own = (_, _, _) => null;
		pages.Hooks.Image = own;
		new MarkupImages(pages, new Assets<Image>(), 16384, (_, _) => { }).SetHooks();
		Assert.Same(own, pages.Hooks.Image);
		Assert.NotNull(pages.Hooks.ClearImage);
	}
}
