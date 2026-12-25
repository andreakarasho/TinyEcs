using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What <see cref="Screenshot"/> takes, when it is there, and what it does when it is not.</summary>
public sealed class ScreenshotTests : IDisposable
{
	private readonly string _folder = Directory.CreateTempSubdirectory("screenshots").FullName;
	private readonly BlankDevice _device = new();
	private readonly List<(ulong Entity, Image Image)> _captured = [];
	private RenderHarness _h = null!;

	public void Dispose()
	{
		_h?.Dispose();
		Assert.Empty(_device.Mistakes);
		Assert.Empty(_device.Reads);
		Directory.Delete(_folder, true);
	}

	private World World => _h.App.GetWorld();

	private void Start(bool isBlank = true, SystemExecutor? executor = null) => _h = new(32, 16, device: isBlank ? _device : null, executor: executor);

	private ulong Take(Screenshot screenshot, Action<On<ScreenshotCaptured>>? more = null)
	{
		var taken = World.Entity().ID;
		_h.App.RunSystemOnce((Commands commands) =>
		{
			var entity = commands.Entity(taken).Insert(screenshot).Observe((On<ScreenshotCaptured> trigger) => _captured.Add((trigger.EntityId, trigger.Event.Image)));
			if (more is not null)
				entity.Observe(more);
		});
		return taken;
	}

	private void Frames(int count)
	{
		for (var i = 0; i < count; i++)
			_h.Frame();
	}

	private ulong Window(bool isPrimary, int width, int height, int handle)
	{
		var window = World.Entity().Set(new Window { LogicalSize = new(width, height), Handle = new(handle == 0 ? WindowSystem.None : WindowSystem.Win32, handle, 1) });
		return (isPrimary ? window.Set<PrimaryWindow>() : window).ID;
	}

	[GpuFact]
	public void HasThePixelsOfItsFrame()
	{
		Start(isBlank: false);
		var sprite = _h.Spawn(Transform.FromXYZ(-8, 4, 0), Sprite.FromColor(Color.Red, new(16, 8)));
		_h.Frame();
		var expected = _h.Render.ReadImage(_h.Target);
		Take(Screenshot.Image(_h.Target));
		_h.Frame();
		Assert.Empty(_captured); // nothing waits for it
		World.Entity(sprite).Set(Sprite.FromColor(Color.Blue, new(16, 8))); // later than the picture
		for (var i = 0; i < 1000 && _captured.Count == 0; i++)
			_h.Frame();
		var image = Assert.Single(_captured).Image;
		Assert.Equal((32, 16, ImageFormat.Rgba8UnormSrgb), (image.Width, image.Height, image.Format));
		Assert.Equal(expected, image.Data);
		Assert.Equal((255, 0, 0, 255), (image.Data![0], image.Data[1], image.Data[2], image.Data[3]));
		Assert.NotEqual(expected, _h.Render.ReadImage(_h.Target));
		Assert.Empty(_h.Errors);
	}

	// Rows are copied at multiples of 256 bytes: one that is more, and one that is less.
	[GpuTheory]
	[InlineData(65, 3)]
	[InlineData(1, 1)]
	[InlineData(64, 2)]
	public void ReadsRowsOfAnyLength(int width, int height)
	{
		Start(isBlank: false);
		var pixels = new byte[width * height * 4];
		new Random(1).NextBytes(pixels);
		Take(Screenshot.Image(_h.Images.Add(Image.FromPixels(width, height, pixels, ImageFormat.Rgba8Unorm))));
		for (var i = 0; i < 1000 && _captured.Count == 0; i++)
			_h.Frame();
		var image = Assert.Single(_captured).Image;
		Assert.Equal((width, height, ImageFormat.Rgba8Unorm), (image.Width, image.Height, image.Format));
		Assert.Equal(pixels, image.Data);
	}

	[GpuFact]
	public void OneThatIsGivenUpHarmsNothing()
	{
		Start(isBlank: false);
		var given = Take(Screenshot.Image(_h.Target));
		_h.Frame();
		World.Delete(given);
		Frames(5);
		Assert.Empty(_captured);
		Take(Screenshot.Image(_h.Target));
		_h.Frame(); // one is on its way when the renderer ends
		_h.Render.Dispose();
		_h.Frame();
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void ComesWhenTheGpuHasIt()
	{
		Start(executor: new ThreadedSystemExecutor(4));
		_device.ReadsEnd = false;
		var entity = Take(Screenshot.Image(_h.Target));
		Frames(5);
		Assert.Empty(_captured);
		Assert.Single(_device.Reads); // not one for each frame
		_device.ReadsEnd = true;
		_h.Frame();
		Assert.Equal(entity, Assert.Single(_captured).Entity);
		Assert.False(World.Exists(entity));
		Frames(3);
		Assert.Single(_captured);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void OfEachWindow()
	{
		Start();
		var primary = Window(true, 200, 100, 1);
		var second = Window(false, 80, 60, 2);
		Take(Screenshot.PrimaryWindow());
		Take(Screenshot.Window(primary)); // the same picture for both
		Take(Screenshot.Window(second));
		Frames(2);
		Assert.Equal([(200, 100), (200, 100), (80, 60)], _captured.Select(captured => (captured.Image.Width, captured.Image.Height)));
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void WaitsForWhatIsNotThere()
	{
		Start();
		var window = Window(true, 200, 100, 0); // has no handle yet
		var image = _h.Images.Add(Image.FromPixels(2, 2, new byte[16]));
		_h.Images.Remove(image);
		Take(Screenshot.PrimaryWindow());
		var never = Take(Screenshot.Image(image));
		Frames(5);
		Assert.Empty(_captured);
		World.Get<Window>(window).Handle = new(WindowSystem.Win32, 1, 1);
		Frames(2);
		Assert.Equal(200, Assert.Single(_captured).Image.Width);
		Assert.True(World.Exists(never));
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void GivesUpWithItsEntity()
	{
		Start();
		_device.ReadsEnd = false;
		var gone = Take(Screenshot.Image(_h.Target));
		var unset = Take(Screenshot.Image(_h.Target));
		_h.Frame();
		Assert.Equal(2, _device.Reads.Count);
		World.Delete(gone);
		World.Entity(unset).Unset<Screenshot>();
		_h.Frame();
		Assert.Empty(_device.Reads);
		_device.ReadsEnd = true;
		Frames(2);
		Assert.Empty(_captured);
		Assert.True(World.Exists(unset));
	}

	[Fact]
	public void TellsWhatItCannotTake()
	{
		Start();
		var entity = Take(Screenshot.Image(_h.Images.Add(new Image { Width = 2, Height = 2, Data = new byte[32], Format = ImageFormat.Rgba16Float })));
		Frames(3);
		Assert.Contains(_h.Errors, error => error.Error.Message.Contains("no RGBA8 picture"));
		Assert.Empty(_captured);
		Assert.False(World.Exists(entity));
	}

	[Fact]
	public void IsWrittenAsAFile()
	{
		Start();
		var path = Path.Combine(_folder, "Shot.PNG");
		Take(Screenshot.Image(_h.Target), Screenshot.SaveToDisk(path));
		Frames(2);
		var image = Image.FromFile(path);
		Assert.Equal((32, 16), (image.Width, image.Height));
		// The blank device gives zeros: the file has no alpha, and what others get keeps its own.
		Assert.All(Enumerable.Range(0, 32 * 16), i => Assert.Equal((0, 255), (image.Data![i * 4], image.Data[i * 4 + 3])));
		Assert.Equal(0, Assert.Single(_captured).Image.Data![3]);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void AFileThatCannotBeWrittenIsReported()
	{
		Start();
		foreach (var wrong in (string[])["shot.jpg", "shot", "", "png"])
			Assert.Throws<ArgumentException>(() => Screenshot.SaveToDisk(wrong));
		Take(Screenshot.Image(_h.Target), Screenshot.SaveToDisk(Path.Combine(_folder, "missing", "shot.png")));
		Frames(2);
		Assert.IsType<DirectoryNotFoundException>(Assert.Single(_h.Errors).Error);
		Assert.Single(_captured);
		Take(Screenshot.Image(_h.Target));
		Frames(2);
		Assert.Equal(2, _captured.Count);
	}

	[Fact]
	public void AFileThatCannotBeWrittenDoesNotEndAGameWithoutAHandler()
	{
		Start();
		_h.App.SetErrorHandler(null);
		var entity = Take(Screenshot.Image(_h.Target), Screenshot.SaveToDisk(Path.Combine(_folder, "missing", "shot.png")));
		Frames(4);
		Assert.Single(_captured);
		Assert.False(World.Exists(entity));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AnObserverThatThrowsEndsNoOtherScreenshot(bool hasHandler)
	{
		Start();
		if (!hasHandler)
			_h.App.SetErrorHandler(null);
		var bad = Take(Screenshot.Image(_h.Target), _ => throw new NotSupportedException());
		var good = Take(Screenshot.Image(_h.Target));
		var thrown = 0;
		for (var i = 0; i < 6; i++)
		{
			try
			{
				_h.Frame();
			}
			catch (NotSupportedException)
			{
				thrown++;
			}
		}
		Assert.Equal(1, hasHandler ? _h.Errors.Count : thrown);
		Assert.Equal([bad, good], _captured.Select(captured => captured.Entity));
		Assert.False(World.Exists(bad) || World.Exists(good));
	}

	[Fact]
	public void ANewTargetCountsWhileItWaits()
	{
		Start();
		var never = _h.Images.Add(Image.FromPixels(2, 2, new byte[16]));
		_h.Images.Remove(never);
		var entity = Take(Screenshot.Image(never));
		Frames(3);
		World.Get<Screenshot>(entity).Target.Image = _h.Target;
		Frames(2);
		Assert.Equal(32, Assert.Single(_captured).Image.Width);
	}

	private Image Captured()
	{
		for (var i = 0; i < 1000 && _captured.Count == 0; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
		return Assert.Single(_captured).Image;
	}

	private static void IsNear((int R, int G, int B, int A) expected, Image image, int x, int y)
	{
		var at = (y * image.Width + x) * 4;
		var got = image.Data.AsSpan(at, 4).ToArray();
		Assert.True(Math.Abs(expected.R - got[0]) < 3 && Math.Abs(expected.G - got[1]) < 3 && Math.Abs(expected.B - got[2]) < 3 && Math.Abs(expected.A - got[3]) < 2, $"expected {expected}, got {string.Join(' ', got)}");
	}

	[GpuFact]
	public void WhatIsTransparentHasItsOwnColour()
	{
		Start(isBlank: false);
		_h.Get<Camera>(_h.Camera).ClearColor = ClearColorConfig.Custom(Color.Transparent);
		_h.App.GetResource<ClearColor>().Value = Color.Transparent;
		_h.Spawn(Transform.FromXYZ(-8, 0, 0), Sprite.FromColor(Color.Srgb(0.8f, 0.4f, 0.2f, 0.5f), new(16, 16)));
		var path = Path.Combine(_folder, "over black.png");
		Take(Screenshot.Image(_h.Target), Screenshot.SaveToDisk(path));
		var image = Captured();
		IsNear((204, 102, 51, 128), image, 4, 8);
		IsNear((0, 0, 0, 0), image, 28, 8);
		// The file has no alpha: it is as over black.
		var file = Image.FromFile(path);
		IsNear((150, 73, 33, 255), file, 4, 8);
		IsNear((0, 0, 0, 255), file, 28, 8);
	}

	[GpuFact]
	public void OfAUiInAnImageToo()
	{
		Start(isBlank: false);
		var page = _h.Images.Add(Image.NewRenderTarget(32, 16));
		_h.App.GetResource<ClearColor>().Value = Color.Transparent;
		_h.App.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = new() { Image = page } });
		World.Entity().Set(new Node { Width = Val.Px(16), Height = Val.Px(16) }).Set(new BackgroundColor(UI.Paint.Color.Rgba(200, 100, 50, 128)));
		_h.Frame();
		Take(Screenshot.Image(page));
		var image = Captured();
		IsNear((200, 100, 50, 128), image, 4, 8);
		IsNear((0, 0, 0, 0), image, 28, 8);
	}

	[Fact]
	public void AKeyTakesOne()
	{
		Start();
		_h.App.AddPlugin(new EasyScreenshotPlugin { Trigger = KeyCode.F12 });
		var keyboard = _h.App.GetResource<KeyboardInput>();
		int Asked(params KeyCode[] keys)
		{
			keyboard.SetSnapshot(keys, true);
			keyboard.Update(0);
			_h.Frame();
			var count = 0;
			foreach (var _ in World.Query<Data<Screenshot>>())
				count++;
			return count;
		}
		Assert.Equal(0, Asked(KeyCode.F12)); // no window
		Window(true, 20, 10, 0); // without a handle, so that nothing is written
		Assert.Equal(0, Asked());
		Assert.Equal(1, Asked(KeyCode.F12));
		Assert.Equal(1, Asked(KeyCode.F12)); // held
		Assert.Equal(KeyCode.PrintScreen, new EasyScreenshotPlugin().Trigger);
		Assert.Equal("a_b_ c-5.png", EasyScreenshotPlugin.FileName("a/b\\ c", 5));
		Assert.Equal("-5.png", EasyScreenshotPlugin.FileName(null, 5));
	}
}
