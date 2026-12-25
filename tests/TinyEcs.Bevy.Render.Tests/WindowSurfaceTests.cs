using SDL;
using TinyEcs.Bevy.UI.Render;
using WebGPU;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Presents to a hidden window. Each test has its own device, as some lose it.</summary>
public sealed unsafe class WindowSurfaceTests
{
	internal sealed class Presenter : IDisposable
	{
		private readonly SDL_Window* _window;
		private readonly ulong _entity;

		public readonly WindowHandle Handle;
		public readonly WgpuDevice Device = WgpuDevice.Create();
		public readonly App App = new(ThreadingMode.Single);
		public readonly List<string> Errors = [];

		/// <param name="shown">Not hidden, which has no picture, but off the screen, and without taking the focus.</param>
		public Presenter(bool shown = false)
		{
			// SdlWindowTests chooses the dummy driver.
			Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "windows"u8, SDL_HintPriority.SDL_HINT_OVERRIDE));
			Assert.True(SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO));
			_window = SDL_CreateWindow("test", 320, 200, SDL_WindowFlags.SDL_WINDOW_HIDDEN
				| (shown ? SDL_WindowFlags.SDL_WINDOW_NOT_FOCUSABLE | SDL_WindowFlags.SDL_WINDOW_UTILITY | SDL_WindowFlags.SDL_WINDOW_BORDERLESS : SDL_WindowFlags.SDL_WINDOW_RESIZABLE));
			if (shown)
			{
				SDL_SetHint("SDL_WINDOW_ACTIVATE_WHEN_SHOWN"u8, "0"u8);
				SDL_SetWindowPosition(_window, -5000, -5000);
				SDL_ShowWindow(_window);
			}
			var props = SDL_GetWindowProperties(_window);
			Handle = new(WindowSystem.Win32, SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_HWND_POINTER, 0),
				SDL_GetPointerProperty(props, SDL_PROP_WINDOW_WIN32_INSTANCE_POINTER, 0));

			App.SetErrorHandler((source, error) => Errors.Add($"{source}: {error.Message}"));
			_entity = App.GetWorld().Entity().Set(new Window { LogicalSize = new(320, 200), Handle = Handle }).Set<PrimaryWindow>().ID;
			App.AddPlugin(new RenderPlugin { Device = Device });
			App.GetWorld().Entity().Set(new Camera2d());
		}

		public ref Window Window => ref App.GetWorld().Get<Window>(_entity);
		public RenderApp Render => App.GetResource<RenderApp>();
		public T Resource<T>() where T : notnull => Render.App.GetResource<T>();

		public void Resize(int width, int height)
		{
			SDL_SetWindowSize(_window, width, height);
			Window.LogicalSize = new(width, height);
		}

		/// <summary>Runs frames, and returns how many of them reached the window.</summary>
		public int Frames(int count = 6)
		{
			var before = Resource<WindowSurfaces>().Primary.Presented;
			for (var i = 0; i < count; i++)
			{
				SDL_PumpEvents();
				App.Update();
			}
			return Resource<WindowSurfaces>().Primary.Presented - before;
		}

		public void Dispose()
		{
			Render.Dispose();
			Device.Dispose();
			SDL_DestroyWindow(_window);
			SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO);
		}
	}

	[WindowsGpuFact]
	public void PresentsAtEverySize()
	{
		using var p = new Presenter();
		Assert.Equal(6, p.Frames());
		foreach (var (width, height) in new[] { (500, 300), (150, 80), (640, 480) })
		{
			p.Resize(width, height);
			Assert.InRange(p.Frames(), 5, 6); // one may find the surface outdated
			Assert.True(p.Resource<Outputs>().TryGetSize(default, out var w, out var h));
			Assert.Equal((width, height), (w, h));
		}
		Assert.Empty(p.Errors);
	}

	[WindowsGpuFact]
	public void ZeroSizeAndNoHandleSkipPresentingUntilTheyAreBack()
	{
		using var p = new Presenter();
		p.Frames();
		p.Window.LogicalSize = default;
		Assert.Equal(0, p.Frames());
		p.Resize(400, 300);
		Assert.InRange(p.Frames(), 5, 6);

		p.Window.Handle = default;
		Assert.Equal(0, p.Frames());
		p.Window.Handle = p.Handle;
		Assert.Equal(6, p.Frames());
		Assert.Empty(p.Errors);
	}

	[WindowsGpuFact]
	public void AScreenshotShowsWhatTheWindowDoes()
	{
		using var p = new Presenter();
		p.App.GetResource<ClearColor>().Value = Color.Green;
		Image? taken = null;
		p.App.RunSystemOnce((Commands commands) => commands.Spawn().Insert(Screenshot.PrimaryWindow()).Observe((On<ScreenshotCaptured> trigger) => taken = trigger.Event.Image));
		for (var i = 0; i < 100 && taken is null; i++)
			p.Frames(1);
		Assert.Equal((320, 200), (taken!.Width, taken.Height));
		Assert.All(taken.Data!.Chunk(4), pixel => Assert.Equal([0, 255, 0, 255], pixel));
		Assert.Empty(p.Errors);
	}

	// A frame later, as a game that inserts a new Window has none for one.
	[WindowsGpuFact]
	public void SurfaceIsFreedInTheSecondFrameWithoutAHandle()
	{
		using var p = new Presenter();
		p.Frames();
		var surface = p.Device.Window!;
		p.Window = new() { LogicalSize = new(320, 200) };
		p.Frames(1);
		Assert.True(surface.HasSurface);
		p.Window.Handle = p.Handle;
		Assert.Equal(1, p.Frames(1));

		p.Window.Handle = default;
		p.Frames(1);
		Assert.True(surface.HasSurface);
		p.Frames(1);
		Assert.False(surface.HasSurface);
		p.Window.Handle = p.Handle;
		Assert.Equal(6, p.Frames());
		Assert.Empty(p.Errors);
	}

	[WindowsGpuFact]
	public void AnotherWindowAndBack()
	{
		using var p = new Presenter();
		using var other = new Presenter();
		foreach (var handle in new[] { p.Handle, other.Handle, p.Handle })
		{
			p.Window.Handle = handle;
			Assert.InRange(p.Frames(), 5, 6);
		}
		Assert.Empty(p.Errors);
	}

	[WindowsGpuFact]
	public void PresentModeChanges()
	{
		using var p = new Presenter();
		foreach (var mode in new[] { PresentMode.AutoNoVsync, PresentMode.AutoVsync, PresentMode.AutoNoVsync })
		{
			p.Window.PresentMode = mode;
			Assert.InRange(p.Frames(), 5, 6);
		}
		Assert.Empty(p.Errors);
	}

	private sealed class Asks(Action painted) : IUiPainter
	{
		public void Paint(ref UiPaintContext context) => painted();
	}

	[WindowsGpuFact]
	public void UiOfTheWindowIsPaintedAfterEveryCamera()
	{
		using var p = new Presenter();
		var image = p.App.GetResource<Assets<Image>>().Add(Image.NewRenderTarget(8, 8));
		p.App.GetWorld().Entity().Set(new Camera2d()).Set(new Camera { Order = 1, Target = new() { Image = image } });
		p.App.AddPlugin(new UiRenderPlugin());
		var steps = new List<string>();
		p.Render.App.AddSystem(() => { steps.Add("camera"); }).InStage(RenderSteps.Core2d).InSet(Core2dSets.MainPass).Build();
		p.App.GetWorld().Entity().Set(UI.Node.Default with { Width = UI.Val.Px(20), Height = UI.Val.Px(20) })
			.Set(new UI.UiCustom { Data = new Asks(() => steps.Add("ui")) });
		p.Frames(1);
		steps.Clear();
		p.Frames(2);
		Assert.Equal(["camera", "camera", "ui", "camera", "camera", "ui"], steps);
		Assert.Empty(p.Errors);
	}

	private sealed class NoIndicesDrawer : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.DrawIndexed(3);
	}

	[WindowsGpuFact]
	public void DroppedFramesDoNotStopTheNextOnes()
	{
		using var p = new Presenter();
		var bad = false;
		var drawer = p.Resource<RenderPhases>().AddDrawer(new NoIndicesDrawer());
		p.Render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			if (bad)
				phases.Value[0].Transparent.Add(new() { Drawer = drawer });
		}).InStage(RenderSteps.Queue).Build();
		p.Frames();

		bad = true;
		var began = System.Diagnostics.Stopwatch.GetTimestamp();
		Assert.Equal(0, p.Frames());
		Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds < 1); // DirectX 12 waited a second for each
		bad = false;
		Assert.InRange(p.Frames(), 5, 6);
		Assert.StartsWith("camera pass", Assert.Single(p.Errors));
	}

	[WindowsGpuFact]
	public void LostDeviceIsReportedOnceAndTheGameGoesOn()
	{
		using var p = new Presenter();
		p.Frames();
		wgpuDeviceDestroy(p.Device.Device);
		Assert.Equal(0, p.Frames());
		Assert.Contains("lost", Assert.Single(p.Errors));
	}

	private sealed class Loses(WgpuDevice device) : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
		{
			wgpuDeviceDestroy(device.Device);
			pass.Encoder.Draw(3);
		}
	}

	[WindowsGpuTheory]
	[InlineData("before the images")]
	[InlineData("before the buffers")]
	[InlineData("in a pass")]
	[InlineData("before the window")]
	public void DeviceLostInTheMiddleOfAFrame(string when)
	{
		using var p = new Presenter();
		p.App.AddPlugin(new UiRenderPlugin());
		var white = p.App.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		p.Frames();
		p.App.GetWorld().Entity().Set(new Sprite { Image = white }).Set(new Transform());
		p.App.GetWorld().Entity().Set(UI.Node.Default with { Width = UI.Val.Px(20), Height = UI.Val.Px(20) }).Set(new UI.BackgroundColor(UI.Paint.Color.Red));

		var render = p.Render.App;
		if (when == "in a pass")
		{
			var drawer = p.Resource<RenderPhases>().AddDrawer(new Loses(p.Device));
			render.AddSystem((ResMut<RenderPhases> phases) => phases.Value[0].Transparent.Add(new() { Drawer = drawer, Z = -1 })).InStage(RenderSteps.Queue).Build();
		}
		else
		{
			var loses = render.AddSystem(() => wgpuDeviceDestroy(p.Device.Device));
			(when switch
			{
				"before the images" => loses.InStage(Stage.First),
				"before the buffers" => loses.InStage(RenderSteps.Queue),
				_ => loses.InStage(RenderSteps.Finish).InSet(FinishSets.Ui),
			}).Build();
		}
		var updates = 0;
		p.App.AddSystem(() => { updates++; }).InStage(Stage.Update).Build();
		Assert.Equal(0, p.Frames());
		Assert.Equal(6, updates);
		Assert.Contains("lost", Assert.Single(p.Errors));
		Assert.Throws<InvalidOperationException>(() => p.Render.ReadImage(white));
	}

	// In its own process: the lost device cannot be freed, and next to it another one can crash an NVIDIA driver on Vulkan.
	[WindowsGpuFact]
	public void DeviceLostWhileTheWindowsTextureIsHeld() => ChildProcess.Run(nameof(LostInPresentChild));

	// The loss is not known when the texture is given back, but where the frame is dropped before.
	[WindowsGpuTheory]
	[InlineData("submitted after a mistake")]
	[InlineData("submitted before the loss")]
	[InlineData("dropped")]
	[InlineData("presented in its frame")]
	[InlineData("the window released")]
	[InlineData("the next frame begun")]
	[InlineData("the device disposed")]
	public void DeviceLostBeforeTheWindowsTextureIsGivenBack(string then) => ChildProcess.Run(nameof(LostWhileHeldChild), @case: then);

	/// <summary>What the Present system does, with the loss in the middle of it.</summary>
	[ChildFact]
	public void LostInPresentChild()
	{
		using (var p = new Presenter())
		{
			p.Frames();
			Present(p, () => wgpuDeviceDestroy(p.Device.Device));
			Assert.Equal(0, p.Frames());
			Assert.Contains("lost", Assert.Single(p.Errors));
		}
		File.WriteAllText(ChildProcess.Result!, "done");
	}

	/// <summary>Loses the device while the window's texture is held, and gives that back as <see cref="ChildProcess.Case"/> says.</summary>
	[ChildFact]
	public void LostWhileHeldChild()
	{
		var p = new Presenter();
		p.Frames();
		var surface = p.Resource<WindowSurfaces>().Primary;
		var before = surface.Presented;
		// The loss finds the GPU at work, for a tenth of a second: Vulkan ends the process for what it has not finished.
		TextureDescriptor large = new(4096, 4096, TextureFormat.Rgba8Unorm, TextureUsage.CopySource | TextureUsage.CopyTarget);
		var (from, to) = (p.Device.CreateTexture("from", large), p.Device.CreateTexture("to", large));
		p.Device.BeginFrame();
		for (var i = 0; i < 40; i++)
			p.Device.CopyTexture(from, 0, 0, to, 4096, 4096);
		Assert.True(p.Device.SubmitFrame());
		DrawToTheWindow(p);
		if (ChildProcess.Case == "submitted after a mistake")
			p.Device.BeginPass("test", default).End();
		else if (ChildProcess.Case == "submitted before the loss")
			Assert.True(p.Device.SubmitFrame());
		wgpuDeviceDestroy(p.Device.Device);
		switch (ChildProcess.Case)
		{
			case "submitted after a mistake":
				Assert.False(p.Device.SubmitFrame());
				surface.Finish(false);
				break;
			case "submitted before the loss":
				surface.Finish(true);
				break;
			case "dropped":
				p.Device.DropFrame();
				p.Device.PresentWindow();
				break;
			case "presented in its frame":
				p.Device.PresentWindow();
				Assert.False(p.Device.SubmitFrame());
				break;
			case "the window released":
				p.Device.ReleaseWindow();
				break;
			case "the next frame begun":
				p.Device.BeginFrame();
				Assert.False(p.Device.CheckFrame());
				break;
			case "the device disposed":
				p.Device.Dispose();
				File.WriteAllText(ChildProcess.Result!, "done");
				return;
			default:
				Assert.Fail($"No case {ChildProcess.Case}");
				break;
		}
		Assert.Equal(before, surface.Presented);
		Assert.Equal(0, p.Frames());
		Assert.Contains("lost", Assert.Single(p.Errors));
		p.Dispose();
		File.WriteAllText(ChildProcess.Result!, "done");
	}

	// The texture goes with its view, and wgpu ends the process when the frame that draws to it is sent.
	[WindowsGpuTheory]
	[InlineData("present")]
	[InlineData("present in a pass")]
	[InlineData("acquire")]
	[InlineData("configure")]
	[InlineData("release")]
	public void ViewOfTheWindowGivenBackInItsFrame(string how)
	{
		using var p = new Presenter();
		p.Frames();
		var pass = AcquireAndBeginPass(p);
		if (how != "present in a pass")
			pass.End();
		switch (how)
		{
			case "acquire":
				Assert.False(p.Device.AcquireWindow(out var view));
				Assert.True(view.IsNull);
				break;
			case "configure": Assert.False(p.Device.ConfigureWindow(p.Handle, 300, 200, PresentMode.AutoVsync, out _)); break;
			case "release": p.Device.ReleaseWindow(); break;
			default: p.Device.PresentWindow(); break;
		}
		if (how == "present in a pass")
			pass.End();
		Assert.False(p.Device.SubmitFrame());
		p.Device.PresentWindow();
		Assert.InRange(p.Frames(), 5, 6);
		var source = how == "present in a pass" ? "to the window" : "window";
		Assert.Equal($"{source}: the view of the window was given back before the frame was submitted or dropped", Assert.Single(p.Errors));
	}

	[WindowsGpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void ViewOfTheWindowThatWasNotGivenBackIsBeforeTheNextFrame(bool submitted)
	{
		using var p = new Presenter();
		p.Frames();
		for (var i = 0; i < 8; i++) // more than a window has textures
		{
			AcquireAndBeginPass(p).End();
			if (submitted)
				Assert.True(p.Device.SubmitFrame());
			else
				p.Device.DropFrame();
		}
		Assert.InRange(p.Frames(), 5, 6);
		Assert.Empty(p.Errors);
	}

	// wgpu-native never frees commands that were not sent, so this counts those of the frames as well.
	[WindowsGpuFact]
	public void NothingIsLeftOfADisposedDevice()
	{
		WGPUInstance instance;
		using (var p = new Presenter())
		{
			Assert.InRange(p.Frames(), 5, 6);
			instance = p.Device.Instance;
			wgpuInstanceAddRef(instance);
		}
		WGPUGlobalReport report;
		wgpuGenerateReport(instance, &report);
		wgpuInstanceRelease(instance);
		Assert.Equal(0u, report.hub.commandBuffers.numAllocated);
		Assert.Equal(0u, report.hub.devices.numAllocated);
	}

	private sealed class GivesNoneDrawer : IDrawer
	{
		public void Prepare(int view, Span<PhaseItem> run) { }
		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch) => pass.Encoder.SetPipeline(default);
	}

	// What it keeps of a frame that was finished and not sent is megabytes; of a command that was wrong, a few bytes.
	[WindowsGpuTheory]
	[InlineData(true, 1)]
	[InlineData(false, 0)]
	public void MistakeInEveryFrameKeepsNoCommands(bool wgpuFindsIt, int kept)
	{
		using var p = new Presenter();
		var bad = false;
		var drawer = p.Resource<RenderPhases>().AddDrawer(wgpuFindsIt ? new NoIndicesDrawer() : new GivesNoneDrawer());
		p.Render.App.AddSystem((ResMut<RenderPhases> phases) =>
		{
			if (bad)
				phases.Value[0].Transparent.Add(new() { Drawer = drawer });
		}).InStage(RenderSteps.Queue).Build();
		nuint Commands()
		{
			WGPUGlobalReport report;
			wgpuGenerateReport(p.Device.Instance, &report);
			return report.hub.commandBuffers.numAllocated;
		}
		void Wrong(int count)
		{
			bad = true;
			Assert.Equal(0, p.Frames(count));
			bad = false;
		}
		p.Frames();
		Wrong(1); // which one is wrong is not known yet
		var before = Commands();
		Wrong(10);
		Assert.InRange(p.Frames(), 5, 6);
		Wrong(10); // it is known still
		Assert.Equal((nuint)(20 * kept), Commands() - before);
		Assert.InRange(p.Frames(), 5, 6);
		Assert.StartsWith("camera pass", Assert.Single(p.Errors));
	}

	private static PassEncoder AcquireAndBeginPass(Presenter p)
	{
		p.Device.BeginFrame();
		Assert.True(p.Device.CheckFrame());
		Assert.True(p.Device.ConfigureWindow(p.Handle, 320, 200, PresentMode.AutoVsync, out _));
		Assert.True(p.Device.AcquireWindow(out var view));
		return p.Device.BeginPass("to the window", new(view, LoadOp.Clear));
	}

	[WindowsGpuFact]
	public void CopyToTheWindowThatFailsDoesNotStopTheNextFrames()
	{
		using var p = new Presenter();
		p.Frames();
		for (var i = 0; i < 8; i++) // more than a window has textures
		{
			Present(p, () =>
			{
				var pass = p.Device.BeginPass("bad copy", new(p.Resource<Outputs>().TryGet(default, out var output) ? output.Srgb : default, LoadOp.Load));
				pass.Draw(3);
				pass.End();
			});
		}
		Assert.InRange(p.Frames(), 5, 6);
		Assert.StartsWith("bad copy", Assert.Single(p.Errors));
	}

	// Refused before the window is asked for a texture: DirectX 12 has older frames in those it gives.
	[WindowsGpuFact]
	public void WindowKeepsItsPictureWhenTheCopyIsRefused()
	{
		using var p = new Presenter(shown: true);
		(int, int, int) Shown((int, int, int)? awaited = null) => WindowPicture.Middle(p.Handle.Window, 320, 200, awaited);
		void Good(Color color)
		{
			p.App.GetResource<ClearColor>().Value = color;
			Assert.Equal(1, p.Frames(1));
		}
		foreach (var color in new[] { Color.Red, Color.Blue, Color.Red, Color.Green })
			Good(color);
		Assert.Equal((0, 255, 0), Shown((0, 255, 0)));

		p.App.GetResource<ClearColor>().Value = Color.Blue;
		p.Device.Refuses = label => label == "blit";
		Assert.Equal(0, p.Frames(4));
		p.Device.Refuses = null;
		Assert.Equal((0, 255, 0), Shown());
		Assert.StartsWith("blit", Assert.Single(p.Errors));
		Good(Color.Blue);
		Assert.Equal((0, 0, 255), Shown((0, 0, 255)));
	}

	// The steps of the Present system, with something between the acquire and the submit.
	private static void Present(Presenter p, Action between)
	{
		DrawToTheWindow(p);
		between();
		var submitted = p.Device.SubmitFrame();
		Assert.False(submitted);
		p.Resource<WindowSurfaces>().Primary.Finish(submitted);
	}

	private static void DrawToTheWindow(Presenter p)
	{
		p.Device.BeginFrame();
		p.Resource<Outputs>().Begin(p.Resource<ExtractedWindows>());
		Assert.True(p.Resource<WindowSurfaces>().Primary.Draw(p.Resource<ExtractedWindows>().List[0], p.Resource<Outputs>(), p.Resource<Blitter>()));
	}

	[WindowsGpuFact]
	public void WarmFrameAllocatesNothing()
	{
		using var p = new Presenter();
		p.Window.PresentMode = PresentMode.AutoNoVsync;
		long before = 0, allocated = 0;
		Stage first = Stage.Custom("BeforeExtract"), last = Stage.Custom("AfterRender");
		p.App.AddStage(first).After(Stage.Last).Before(RenderStages.Extract);
		p.App.AddStage(last).After(RenderStages.Render);
		p.App.AddSystem(() => { before = GC.GetAllocatedBytesForCurrentThread(); }).InStage(first).Build();
		p.App.AddSystem(() => { allocated += GC.GetAllocatedBytesForCurrentThread() - before; }).InStage(last).Build();
		p.Frames(60);
		allocated = 0;
		Assert.InRange(p.Frames(100), 90, 100);
		Assert.Equal(0, allocated);
		Assert.Empty(p.Errors);
	}
}
