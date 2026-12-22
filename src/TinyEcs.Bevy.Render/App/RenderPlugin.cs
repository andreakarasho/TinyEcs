namespace TinyEcs.Bevy.Render;

/// <summary>The stages of rendering in the game's <see cref="App"/>, after <see cref="Stage.Last"/>.</summary>
public static class RenderStages
{
	/// <summary>Copies what is drawn from the game's world into resources of the render app (<see cref="RenderRes{T}"/>).</summary>
	public static readonly Stage Extract = Stage.Custom("Extract");
	/// <summary>Runs the render app.</summary>
	public static readonly Stage Render = Stage.Custom("Render");
}

/// <summary>The stages and schedules of <see cref="RenderApp.App"/>, in the order they run.</summary>
public static class RenderSteps
{
	/// <summary>Copies changed assets to the GPU.</summary>
	public static readonly Stage PrepareAssets = Stage.Custom("PrepareAssets");
	/// <summary>Settles the views of the frame.</summary>
	public static readonly Stage PrepareViews = Stage.Custom("PrepareViews");
	/// <summary>Adds an item to <see cref="RenderPhases"/> for each thing and each view that sees it.</summary>
	public static readonly Stage Queue = Stage.Custom("Queue");
	/// <summary>Sorts the phases.</summary>
	public static readonly Stage PhaseSort = Stage.Custom("PhaseSort");
	/// <summary>Copies instances and the like to the GPU.</summary>
	public static readonly Stage Prepare = Stage.Custom("Prepare");
	/// <summary>Schedule: draws one camera (<see cref="CurrentView"/>). Runs once for each. See <see cref="Core2dSets"/>.</summary>
	public static readonly Stage Core2d = Stage.Custom("Core2d");
	/// <summary>Schedule: what comes after the last camera. See <see cref="FinishSets"/>.</summary>
	public static readonly Stage Finish = Stage.Custom("Finish");
}

/// <summary>The set of <see cref="RenderSteps.Prepare"/>.</summary>
public static class PrepareSets
{
	/// <summary>Calls <see cref="IDrawer.Prepare"/> for every run: a drawer uploads its instances after it.</summary>
	public static readonly SystemSet Phases = new("prepare:phases");
}

/// <summary>
/// Draws what cameras see, with wgpu: to the primary window and to images. Adds <see cref="TransformPlugin"/>,
/// <see cref="CameraPlugin"/> and the asset resources. Add it after the plugin that opens the window, and before
/// anything with a <see cref="Transform"/> is spawned. Throws when there is no GPU; later mistakes go to the
/// handler of <see cref="App.SetErrorHandler"/>, each once.
/// </summary>
public struct RenderPlugin : IPlugin
{
	/// <summary>Uses the software adapter.</summary>
	public bool ForceFallbackAdapter;
	/// <summary>The GPU to use; one is opened when null. It stays the caller's to dispose.</summary>
	public RenderDevice? Device;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no GPU adapter.</exception>
	public readonly void Build(App app)
	{
		app.AddPlugin(new TransformPlugin());
		app.AddPlugin(new CameraPlugin());
		AddAssets<Shader>(app);
		AddAssets<Mesh>(app);
		AddAssets<TextureAtlasLayout>(app);

		var device = Device ?? RenderDevice.Create(ForceFallbackAdapter, PrimaryWindowOf(app));
		var render = new RenderApp(app, device, ownsDevice: Device is null);
		app.AddResource(render);
		AddResources(render, app.GetResource<Assets<Shader>>());
		AddRenderSystems(render.App);
		AddExtraction(app);
		app.AddPlugin(new SpritePlugin());
		app.AddPlugin(new Mesh2dPlugin());
	}

	private static void AddAssets<T>(App app) where T : notnull
	{
		if (!app.HasResource<Assets<T>>())
			app.AddResource(new Assets<T>());
	}

	private static WindowHandle PrimaryWindowOf(App app)
	{
		foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
			return window.Ref.Handle;
		return default;
	}

	private static void AddResources(RenderApp render, Assets<Shader> shaders)
	{
		var device = render.Device;
		var views = new ExtractedViews();
		var frame = render.App.GetResource<RenderFrame>();
		var extractedImages = new ExtractedImages();
		var extractedShaders = new ExtractedShaders();
		render.AfterFrame(extractedImages.Clear);
		render.AfterFrame(extractedShaders.Clear);
		render.App
			.AddResource(extractedImages)
			.AddResource(extractedShaders)
			.AddResource(new ExtractedWindow())
			.AddResource(views)
			.AddResource(new CurrentView())
			.AddResource(new RenderPhases());

		var images = render.Own(new GpuImages(device));
		var pipelines = render.Own(new PipelineCache(device));
		render.Own(new BindGroups(device, images));
		render.Own(new ViewUniforms(device));
		render.Own(new Outputs(device, images, views, frame));
		render.Own(new CameraTextures(device));
		render.Own(new WindowSurface(device));

		shaders.Add(new() { ImportName = "tinyecs::view", Source = ViewUniforms.ShaderSource });
		render.Own(new Blitter(device, pipelines, shaders.Add(new() { ImportName = "tinyecs::blit", Source = Blitter.ShaderSource })));
	}

	private static void AddRenderSystems(App render)
	{
		render.AddStage(RenderSteps.PrepareAssets).After(Stage.Last);
		render.AddStage(RenderSteps.PrepareViews).After(RenderSteps.PrepareAssets);
		render.AddStage(RenderSteps.Queue).After(RenderSteps.PrepareViews);
		render.AddStage(RenderSteps.PhaseSort).After(RenderSteps.Queue);
		render.AddStage(RenderSteps.Prepare).After(RenderSteps.PhaseSort);
		render.AddSchedule(RenderSteps.Core2d);
		render.AddSchedule(RenderSteps.Finish);

		render.AddSystem((Res<ExtractedImages> extracted, Res<GpuImages> images) => images.Value.Prepare(extracted.Value))
			.InStage(RenderSteps.PrepareAssets).Build();
		render.AddSystem((Res<ExtractedShaders> extracted, Res<PipelineCache> pipelines) => pipelines.Value.Prepare(extracted.Value))
			.InStage(RenderSteps.PrepareAssets).Build();
		render.AddSystem((Res<ExtractedWindow> window, Res<ExtractedViews> views, Res<Outputs> outputs, Res<ViewUniforms> uniforms, Res<RenderPhases> phases)
				=> PrepareViews(window.Value, views.Value.Views, outputs.Value, uniforms.Value, phases.Value))
			.InStage(RenderSteps.PrepareViews).Build();
		render.AddSystem((Res<RenderPhases> phases) => phases.Value.Sort())
			.InStage(RenderSteps.PhaseSort).Build();
		render.AddSystem((Res<RenderPhases> phases, Res<RenderDevice> device) => phases.Value.Prepare(device.Value.Errors))
			.InStage(RenderSteps.Prepare).InSet(PrepareSets.Phases).Build();

		Render.Core2d.Build(render);

		render.AddSystem((Res<ExtractedWindow> window, Res<WindowSurface> surface, Res<Outputs> outputs, Res<Blitter> blitter, Res<RenderFrame> frame, Res<CameraTextures> textures, Res<BindGroups> groups)
				=> Present(window.Value, surface.Value, outputs.Value, blitter.Value, frame.Value, textures.Value, groups.Value))
			.InStage(RenderSteps.Finish).InSet(FinishSets.Present).Build();
	}

	private static void PrepareViews(ExtractedWindow window, List<ExtractedView> views, Outputs outputs, ViewUniforms uniforms, RenderPhases phases)
	{
		outputs.Begin(window);

		// A target may have been removed or made smaller after the cameras were updated.
		var kept = 0;
		for (var i = 0; i < views.Count; i++)
		{
			var view = views[i];
			if (outputs.TryGetSize(view.Target, out var width, out var height)
				&& view.Viewport.X + view.Viewport.Width <= width && view.Viewport.Y + view.Viewport.Height <= height)
				views[kept++] = view;
		}
		views.RemoveRange(kept, views.Count - kept);

		if (!uniforms.Upload(views))
			views.Clear();
		phases.Begin(views.Count);
	}

	private static void Present(ExtractedWindow window, WindowSurface surface, Outputs outputs, Blitter blitter, RenderFrame frame, CameraTextures textures, BindGroups groups)
	{
		groups.Upload();
		var shown = surface.Draw(window, outputs, blitter, frame);
		var submitted = frame.Submit();
		if (shown)
			surface.Finish(submitted);
		textures.FreeUnused();
	}

	private static void AddExtraction(App app)
	{
		var spawned = 0;
		app.RequireComponent<Camera, CameraSpawned>(() => new() { Number = ++spawned });

		app.AddStage(RenderStages.Extract).After(Stage.Last);
		app.AddStage(RenderStages.Render).After(RenderStages.Extract);

		app.AddSystem((ResMut<Assets<Image>> images, RenderRes<ExtractedImages> extracted) => extracted.Value.Extract(images.Value))
			.InStage(RenderStages.Extract).Build();
		app.AddSystem((ResMut<Assets<Shader>> shaders, RenderRes<ExtractedShaders> extracted) => extracted.Value.Extract(shaders.Value))
			.InStage(RenderStages.Extract).Build();
		app.AddSystem((Query<View<Window>, With<PrimaryWindow>> windows, RenderRes<ExtractedWindow> extracted) => extracted.Value.Extract(windows))
			.InStage(RenderStages.Extract).Build();
		app.AddSystem((
				Query<Data<Camera, CameraSpawned, RenderLayers, Msaa>, Filter<With<Camera2d>, Optional<CameraSpawned>, Optional<RenderLayers>, Optional<Msaa>>> cameras,
				Res<ClearColor> clearColor, RenderRes<ExtractedViews> extracted) => extracted.Value.Extract(cameras, clearColor.Value))
			.InStage(RenderStages.Extract).Build();

		app.AddSystem((Res<RenderApp> render) => render.Value.Render())
			.InStage(RenderStages.Render).SingleThreaded().Build();
	}
}
