namespace TinyEcs.Bevy.Render;

/// <summary>
/// Resource of the game's <see cref="App"/>: the second app, which draws. Its world has no entities; a plugin adds
/// resources and systems to it (<see cref="RenderSteps"/>), and systems of the game that fill them
/// (<see cref="RenderStages.Extract"/>, <see cref="RenderRes{T}"/>). Dispose it after the last
/// <c>App.Update</c>, before the window.
/// </summary>
public sealed class RenderApp : IDisposable
{
	private readonly App _game;
	private readonly bool _ownsDevice;
	private readonly List<IDisposable> _owned = [];
	private readonly List<(string Source, Exception Error)> _errors = [];
	private readonly HashSet<(string Source, string Message)> _reported = [];
	private readonly List<Action> _afterFrame = [];
	private bool _lost;

	internal RenderApp(App game, RenderDevice device, bool ownsDevice)
	{
		_game = game;
		_ownsDevice = ownsDevice;
		Device = device;
		App = new(ThreadingMode.Single);
		App.SetErrorHandler(device.Errors.Add);
		App.AddResource(device);
		App.AddResource(new PassState());
	}

	/// <summary>That of a game, for what is added to it after the renderer.</summary>
	/// <exception cref="InvalidOperationException">There is none yet.</exception>
	internal static RenderApp Of(App game) => game.HasResource<RenderApp>()
		? game.GetResource<RenderApp>()
		: throw new InvalidOperationException("There is no renderer yet. Add WgpuPlugin (or RenderPlugin with a device) before what draws with it.");

	/// <summary>The app that draws. Its systems run on the thread that updates the game.</summary>
	public App App { get; }

	/// <summary>The app of the game. Its threads do the work in parts of both: <see cref="App"/> has none.</summary>
	internal App Game => _game;

	/// <summary>The GPU it draws with, also a resource of <see cref="App"/>. After <see cref="Dispose"/>, make nothing with it.</summary>
	public RenderDevice Device { get; }

	/// <summary>Whether it draws no more: its device may be gone, so nothing is to be made with it.</summary>
	internal bool IsDisposed { get; private set; }

	/// <summary>Adds a resource to <see cref="App"/> that is disposed with it, before those added earlier.</summary>
	internal T Own<T>(T resource) where T : class, IDisposable
	{
		App.AddResource(resource);
		_owned.Add(resource);
		return resource;
	}

	/// <summary>
	/// Adds what drops the changes of assets that were extracted. Not the next extraction: the game may stop between the
	/// two, and only what changed is extracted. Called as well when nothing is drawn any more, or they would pile up.
	/// </summary>
	internal void AfterFrame(Action drop) => _afterFrame.Add(drop);

	/// <summary>Draws the frame that was extracted. What goes wrong is reported to the game, never thrown.</summary>
	internal void Render()
	{
		if (!IsDisposed && !_lost)
			Draw();
		foreach (var drop in _afterFrame)
			drop();
	}

	private void Draw()
	{
		try
		{
			// A device lost since the last frame says so here.
			Device.BeginFrame();
			if (Device.Errors.Lost is null)
				RunSteps();
		}
		catch (Exception e)
		{
			Device.Errors.Add("render app", e);
		}
		finally
		{
			Device.DropFrame();
		}
		Report();
	}

	private void RunSteps()
	{
		App.Update();
		var views = App.GetResource<ExtractedViews>().Views;
		var current = App.GetResource<CurrentView>();
		for (current.Index = 0; current.Index < views.Count; current.Index++)
			App.RunSchedule(views[current.Index].Is3d ? RenderSteps.Core3d : RenderSteps.Core2d);
		App.RunSchedule(RenderSteps.Finish);
	}

	/// <summary>The pixels of an image as they are on the GPU, RGBA8 rows from the top. Waits for the GPU.</summary>
	/// <exception cref="ArgumentException">The image is not on the GPU, is a cube or an array, or has another format than RGBA8.</exception>
	/// <exception cref="InvalidOperationException">The GPU did not give them.</exception>
	public byte[] ReadImage(Handle<Image> image)
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);
		if (!App.GetResource<GpuImages>().TryGetAny(image, out var source))
			throw new ArgumentException("The image is not on the GPU: it was removed, or not drawn a frame since it was added.", nameof(image));
		if (source.Kind != ViewKind.Single || source.Format is not (TextureFormat.Rgba8Unorm or TextureFormat.Rgba8UnormSrgb))
			throw new ArgumentException("The image is no RGBA8 picture.", nameof(image));

		return Device.ReadTexture(source.Texture, source.Width, source.Height) ?? throw new InvalidOperationException("The GPU did not give the pixels of the image.");
	}

	/// <summary>Frees everything on the GPU, then the device when it was given with <see cref="RenderPlugin.OwnsDevice"/>. Later updates of the game draw nothing.</summary>
	public void Dispose()
	{
		if (IsDisposed)
			return;
		IsDisposed = true;
		for (var i = _owned.Count - 1; i >= 0; i--)
			_owned[i].Dispose();
		if (_ownsDevice)
			Device.Dispose();
	}

	// Each message once, not every frame: those of the last thousand, as they may have numbers in them.
	private void Report()
	{
		_errors.Clear();
		Device.Errors.Drain(_errors);
		if (Device.Errors.Lost is { } lost)
		{
			// The others of this frame only follow from it.
			_lost = true;
			_game.ReportError("GPU", new InvalidOperationException(lost));
			return;
		}
		foreach (var (source, error) in _errors)
		{
			if (_reported.Count == 1000)
				_reported.Clear();
			if (_reported.Add((source, error.Message)))
				_game.ReportError(source, error);
		}
	}
}
