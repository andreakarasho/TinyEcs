using System.Runtime.InteropServices;
using TinyEcs.Bevy.Windowing;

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
	/// <summary>Settles the views of the frame. See <see cref="ViewSets"/>.</summary>
	public static readonly Stage PrepareViews = Stage.Custom("PrepareViews");
	/// <summary>Adds an item to <see cref="RenderPhases"/> for each thing and each view that sees it.</summary>
	public static readonly Stage Queue = Stage.Custom("Queue");
	/// <summary>Sorts the phases.</summary>
	public static readonly Stage PhaseSort = Stage.Custom("PhaseSort");
	/// <summary>Copies instances and the like to the GPU.</summary>
	public static readonly Stage Prepare = Stage.Custom("Prepare");
	/// <summary>Schedule: draws one 2D camera (<see cref="CurrentView"/>). Runs once for each. See <see cref="Core2dSets"/>.</summary>
	public static readonly Stage Core2d = Stage.Custom("Core2d");
	/// <summary>Schedule: the same for a 3D camera. See <see cref="Core3dSets"/>.</summary>
	public static readonly Stage Core3d = Stage.Custom("Core3d");
	/// <summary>Schedule: what comes after the last camera. See <see cref="FinishSets"/>.</summary>
	public static readonly Stage Finish = Stage.Custom("Finish");
}

/// <summary>The sets of <see cref="RenderSteps.PrepareViews"/>, in this order.</summary>
internal static class ViewSets
{
	/// <summary>Settles the cameras, and what they draw into.</summary>
	public static readonly SystemSet Cameras = new("views:cameras");
	/// <summary>The first of <see cref="Cameras"/>: drops those whose target is not there.</summary>
	public static readonly SystemSet Kept = new("views:kept");
	/// <summary>For what fills <see cref="ExtraViews"/>, which is empty before.</summary>
	public static readonly SystemSet Extra = new("views:extra");
	/// <summary>Copies all views to the GPU, and gives each its phases.</summary>
	public static readonly SystemSet Upload = new("views:upload");
}

/// <summary>The sets of <see cref="RenderSteps.Prepare"/>.</summary>
public static class PrepareSets
{
	/// <summary>Calls <see cref="IDrawer.Prepare"/> for every run: a drawer uploads its instances after it.</summary>
	public static readonly SystemSet Phases = new("prepare:phases");
	/// <summary>Sends the uniforms of <see cref="BindGroups"/>, after all that binds: nothing is bound later in the frame.</summary>
	internal static readonly SystemSet Uniforms = new("prepare:uniforms");
}

/// <summary>
/// Draws what cameras see, to windows and to images, with a <see cref="RenderDevice"/>. The plugin of an implementation, such as
/// <c>WgpuPlugin</c> of <c>TinyEcs.Bevy.Render.Wgpu</c>, opens one and adds this. Adds <see cref="TransformPlugin"/>,
/// <see cref="CameraPlugin"/> and the asset resources. Add it after the plugin that opens the window, and before
/// anything with a <see cref="Transform"/> is spawned. Mistakes in what is drawn go to the handler of
/// <see cref="App.SetErrorHandler"/>, each once.
/// </summary>
public struct RenderPlugin : IPlugin
{
	/// <summary>The GPU to use. It stays the caller's to dispose, after the <see cref="RenderApp"/>, unless <see cref="OwnsDevice"/> is set.</summary>
	public RenderDevice? Device;
	/// <summary>
	/// Whether the plugin takes the <see cref="Device"/> over: <see cref="RenderApp.Dispose"/> disposes it last, and so does the plugin when it throws.
	/// An app that has this plugin already skips another one, whose device is then still the caller's: it is not that of <see cref="RenderApp.Device"/>.
	/// </summary>
	public bool OwnsDevice;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="Device"/>.</exception>
	public readonly void Build(App app)
	{
		if (Device is null)
			throw new InvalidOperationException("RenderPlugin needs a Device. Add WgpuPlugin of TinyEcs.Bevy.Render.Wgpu instead, which opens one.");
		var render = new RenderApp(app, Device, OwnsDevice);
		try
		{
			Build(app, render);
		}
		catch
		{
			render.Dispose();
			throw;
		}
	}

	private static void Build(App app, RenderApp render)
	{
		app.AddPlugin(new TransformPlugin());
		app.AddPlugin(new CameraPlugin());
		app.RegisterAssetLoader(Image.FromFile, "png", "jpg", "jpeg", "bmp", "tga", "hdr");
		app.RegisterAssetLoader(path => new Shader { Source = File.ReadAllText(path) }, "wgsl");
		app.RegisterAssetLoader(path => Font.FromFile(path), "ttf", "otf");
		AddAssets<Mesh>(app);
		AddAssets<TextureAtlasLayout>(app);

		app.AddResource(render);
		AddResources(render, app.GetResource<Assets<Shader>>());
		AddRenderSystems(render.App);
		AddExtraction(app);
		AutoExposureRender.Build(app, render.App);
		// What blends at one Z is drawn in this order, which picking knows.
		app.AddPlugin(new TilemapPlugin());
		app.AddPlugin(new SpritePlugin());
		app.AddPlugin(new Text2dPlugin());
		app.AddPlugin(new Mesh2dPlugin());
		app.AddPlugin(new GizmoPlugin());
	}

	private static void AddAssets<T>(App app) where T : notnull
	{
		if (!app.HasResource<Assets<T>>())
			app.AddResource(new Assets<T>());
	}

	private static void AddResources(RenderApp render, Assets<Shader> shaders)
	{
		var device = render.Device;
		var views = new ExtractedViews();
		render.App
			.AddResource(new ExtractedWindows())
			.AddResource(views)
			.AddResource(new ExtraViews())
			.AddResource(new CurrentView())
			.AddResource(new RenderPhases());

		var images = render.Own(new GpuImages(device));
		var pipelines = render.Own(new PipelineCache(device));
		render.Own(new BindGroups(device, images));
		var table = render.Own(new ToneTable(device));
		render.Own(new ViewUniforms(device, table));
		var outputs = render.Own(new Outputs(device, images, views));
		render.Own(new Screenshots(device, outputs, images));
		render.Own(new CameraTextures(device));
		render.Own(new WindowSurfaces(device));

		shaders.Add(new() { ImportName = "tinyecs::view", Source = ViewUniforms.ShaderSource });
		shaders.Add(new() { ImportName = "tinyecs::tonemapping", Source = FinalPass.TonemappingSource });
		shaders.Add(new() { ImportName = "tinyecs::final_effects", Source = FinalEffectsShader.Source });
		shaders.Add(new() { ImportName = "tinyecs::color_at", Source = BloomRender.ColorSource });
		shaders.Add(new() { ImportName = "tinyecs::bloom_light", Source = BloomRender.LightSource });
		var blit = shaders.Add(new() { ImportName = "tinyecs::blit", Source = Blitter.ShaderSource });
		var blitter = render.Own(new Blitter(device, pipelines, blit));
		render.Own(new FinalPass(device, pipelines, blitter, table, images, blit, shaders.Add(new() { ImportName = "tinyecs::final_pass", Source = FinalPass.ShaderSource }),
			shaders.Add(new() { ImportName = "tinyecs::fxaa", Source = FinalPass.FxaaSource }), shaders.Add(new() { ImportName = "tinyecs::smaa", Source = SmaaShader.Source }),
			shaders.Add(new() { ImportName = "tinyecs::contrast_adaptive_sharpening", Source = SharpeningShader.Source })));
		render.Own(new BloomRender(device, pipelines, table.Sampler, blit, shaders.Add(new() { ImportName = "tinyecs::bloom", Source = BloomRender.ShaderSource })));
		render.Own(new AutoExposureRender(device, pipelines, images, shaders.Add(new() { ImportName = "tinyecs::auto_exposure", Source = AutoExposureRender.ShaderSource })));
		render.Own(new Mipmaps(device, pipelines, shaders.Add(new() { ImportName = "tinyecs::mipmap", Source = Mipmaps.ShaderSource })));
	}

	private static void AddRenderSystems(App render)
	{
		render.AddStage(RenderSteps.PrepareAssets).After(Stage.Last);
		render.AddStage(RenderSteps.PrepareViews).After(RenderSteps.PrepareAssets);
		render.AddStage(RenderSteps.Queue).After(RenderSteps.PrepareViews);
		render.AddStage(RenderSteps.PhaseSort).After(RenderSteps.Queue);
		render.AddStage(RenderSteps.Prepare).After(RenderSteps.PhaseSort);
		render.AddSchedule(RenderSteps.Core2d);
		render.AddSchedule(RenderSteps.Core3d);
		render.AddSchedule(RenderSteps.Finish);

		render.AddSystem((Res<ExtractedAssets<Image>> extracted, Res<GpuImages> images) => images.Value.Prepare(extracted.Value))
			.InStage(RenderSteps.PrepareAssets).Build();
		render.AddSystem((Res<ExtractedAssets<Shader>> extracted, Res<PipelineCache> pipelines) => pipelines.Value.Prepare(extracted.Value))
			.InStage(RenderSteps.PrepareAssets).Chain().Build();
		render.AddSystem((Res<GpuImages> images, Res<Mipmaps> mipmaps) => images.Value.MakeMipmaps(mipmaps.Value))
			.InStage(RenderSteps.PrepareAssets).Chain().Build();
		render.ConfigureSets(ViewSets.Cameras, ViewSets.Extra, ViewSets.Upload).Chain();
		// A chain does not reach across a set without systems, as Extra may be.
		render.ConfigureSets(ViewSets.Cameras).Before(ViewSets.Upload);
		render.AddSystem((Res<ExtractedWindows> windows, Res<ExtractedViews> views, Res<ExtraViews> extra, Res<Outputs> outputs, Res<ToneTable> table)
				=> PrepareCameras(windows.Value, views.Value.Views, extra.Value.Views, outputs.Value, table.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Cameras).InSet(ViewSets.Kept).Build();
		render.AddSystem((Res<ExtractedViews> views, Res<ExtraViews> extra, Res<ViewUniforms> uniforms, Res<RenderPhases> phases)
				=> UploadViews(views.Value.Views, extra.Value.Views, uniforms.Value, phases.Value))
			.InStage(RenderSteps.PrepareViews).InSet(ViewSets.Upload).Build();
		render.AddSystem((Res<RenderPhases> phases) => phases.Value.Sort())
			.InStage(RenderSteps.PhaseSort).Build();
		render.AddSystem((Res<RenderPhases> phases, Res<RenderDevice> device) => phases.Value.Prepare(device.Value.Errors))
			.InStage(RenderSteps.Prepare).InSet(PrepareSets.Phases).Build();
		render.AddSystem((Res<BindGroups> groups) => groups.Value.Upload())
			.InStage(RenderSteps.Prepare).InSet(PrepareSets.Uniforms).After(PrepareSets.Phases).Build();

		Render.Core2d.Build(render);
		Render.Core3d.Build(render);
		BloomRender.Build(render);

		render.AddSystem((Res<ExtractedWindows> windows, Res<WindowSurfaces> surfaces, Res<Outputs> outputs, Res<Blitter> blitter, Res<CameraTextures> textures, Res<GpuImages> images, Res<Screenshots> screenshots)
				=> Present(windows.Value, surfaces.Value, outputs.Value, blitter.Value, textures.Value, images.Value, screenshots.Value))
			.InStage(RenderSteps.Finish).InSet(FinishSets.Present).Build();
	}

	private static void PrepareCameras(ExtractedWindows windows, List<ExtractedView> views, List<ExtraView> extra, Outputs outputs, ToneTable table)
	{
		outputs.Begin(windows);
		extra.Clear();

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
		table.Prepare(CollectionsMarshal.AsSpan(views));
	}

	private static void UploadViews(List<ExtractedView> views, List<ExtraView> extra, ViewUniforms uniforms, RenderPhases phases)
	{
		if (!uniforms.Upload(views, extra))
		{
			views.Clear();
			extra.Clear();
		}
		phases.Begin(views.Count + extra.Count);
	}

	private static void Present(ExtractedWindows windows, WindowSurfaces surfaces, Outputs outputs, Blitter blitter, CameraTextures textures, GpuImages images, Screenshots screenshots)
	{
		var isSent = surfaces.ShowPrimary(windows, outputs, blitter);
		if (isSent)
			images.Submitted();
		surfaces.ShowOthers(windows, outputs, blitter, isSent);
		if (isSent)
			screenshots.Take();
		textures.FreeUnused();
	}

	private static void AddExtraction(App app)
	{
		var spawned = 0;
		app.RequireComponent<Camera, CameraSpawned>(() => new() { Number = ++spawned });

		app.AddStage(RenderStages.Extract).After(Stage.Last);
		app.AddStage(RenderStages.Render).After(RenderStages.Extract);

		// Before the list of images is emptied: when nothing is drawn any more, what was written to them would pile up.
		var render = app.GetResource<RenderApp>();
		render.AfterFrame(() =>
		{
			if (render.IsDisposed || render.Device.Errors.Lost is not null)
				foreach (var image in render.App.GetResource<ExtractedAssets<Image>>().Values)
					image.DropWrites();
		});
		ExtractedAssets<Image>.AddTo(app);
		ExtractedAssets<Shader>.AddTo(app);
		app.AddSystem((Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary, RenderRes<ExtractedWindows> extracted) => extracted.Value.Extract(windows, primary))
			.InStage(RenderStages.Extract).Build();
		app.AddSystem((
				Query<View<Camera, GlobalTransform, CameraSpawned, RenderLayers, Msaa, Exposure, Tonemapping, Bloom, Fxaa, Smaa, ContrastAdaptiveSharpening>,
					Filter<Optional<CameraSpawned>, Optional<RenderLayers>, Optional<Msaa>, Optional<Exposure>, Optional<Tonemapping>, Optional<Bloom>, Optional<Fxaa>, Optional<Smaa>, Optional<ContrastAdaptiveSharpening>>> cameras,
				Query<View<ColorGrading, DebandDither, AutoExposure, ChromaticAberration, Vignette, LensDistortion>,
					Filter<With<Hdr>, Optional<ColorGrading>, Optional<DebandDither>, Optional<AutoExposure>, Optional<ChromaticAberration>, Optional<Vignette>, Optional<LensDistortion>>> hdr, Res<ClearColor> clearColor, RenderRes<ExtractedViews> extracted) => extracted.Value.Extract(cameras, hdr, clearColor.Value))
			.InStage(RenderStages.Extract).Build();

		Screenshots.Build(app);
		app.AddSystem((Res<RenderApp> render) => render.Value.Render())
			.InStage(RenderStages.Render).SingleThreaded().Build();
	}
}
