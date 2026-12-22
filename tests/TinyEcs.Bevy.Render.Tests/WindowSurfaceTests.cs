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
			var before = Resource<WindowSurface>().Presented;
			for (var i = 0; i < count; i++)
			{
				SDL_PumpEvents();
				App.Update();
			}
			return Resource<WindowSurface>().Presented - before;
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

	// A frame later, as a game that inserts a new Window has none for one.
	[WindowsGpuFact]
	public void SurfaceIsFreedInTheSecondFrameWithoutAHandle()
	{
		using var p = new Presenter();
		var surface = p.Device.Window;
		p.Frames();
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

	// The frame is not sent then, which is another way to the same end.
	[WindowsGpuFact]
	public void DeviceLostAfterAMistakeWhileTheWindowsTextureIsHeld() => ChildProcess.Run(nameof(LostInPresentOfAWrongFrameChild));

	/// <summary>What the Present system does, with the loss in the middle of it.</summary>
	[ChildFact]
	public void LostInPresentChild() => LostInPresent(_ => { });

	/// <summary>The same, after a pass was given something that is none.</summary>
	[ChildFact]
	public void LostInPresentOfAWrongFrameChild() => LostInPresent(device => device.BeginPass("test", default).End());

	private static void LostInPresent(Action<RenderDevice> before)
	{
		using (var p = new Presenter())
		{
			p.Frames();
			Present(p, () =>
			{
				before(p.Device);
				wgpuDeviceDestroy(p.Device.Device);
			});
			Assert.Equal(0, p.Frames());
			Assert.Contains("lost", Assert.Single(p.Errors));
		}
		File.WriteAllText(ChildProcess.Result!, "done");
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
		var surface = p.Resource<WindowSurface>();
		p.Device.BeginFrame();
		p.Resource<Outputs>().Begin(p.Resource<ExtractedWindow>());
		Assert.True(surface.Draw(p.Resource<ExtractedWindow>(), p.Resource<Outputs>(), p.Resource<Blitter>()));
		between();
		var submitted = p.Device.SubmitFrame();
		Assert.False(submitted);
		surface.Finish(submitted);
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
