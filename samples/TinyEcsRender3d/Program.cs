using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using TinyEcsRender;
using TinyEcsRender3d;

if (Options.Parse(args, out var wrong) is not { } options)
{
	Console.Error.WriteLine(wrong);
	Console.Error.WriteLine(Options.Usage);
	return 1;
}
var (maxFrames, count, screenshot, scale, model, tonemapping, skyPath, effects, size, lights, range, still, shapes, paints, characters, faces, gizmos, city, occlusion, detail, sun) = options;
if (screenshot is not null && !ScreenshotFile.TryWrite(screenshot, () => ScreenshotFile.CheckWritable(screenshot)))
	return 1;
Image? sky = null;
if (skyPath is not null)
{
	try
	{
		sky = Image.FromFile(skyPath).PanoramaToCube();
	}
	catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException)
	{
		Console.Error.WriteLine($"Cannot load the sky '{skyPath}': {e.Message}");
		return 1;
	}
}

var app = new App();
app.AddPlugin(new SdlWindowPlugin
{
	Title = "TinyEcs 3D",
	Size = size,
	PresentMode = count is null ? PresentMode.AutoVsync : PresentMode.AutoNoVsync,
});
app.AddPlugin(new WgpuPlugin());
app.AddPlugin(new PbrPlugin());
app.AddPlugin(new AnimationPlugin());
app.AddPlugin(new EffectsPlugin { On = effects, Sky = sky, Visibility = count is null ? 150 : 400 });
app.AddPlugin(new DebugLinesPlugin { On = gizmos });

RenderTarget target = default;
if (screenshot is not null)
{
	target.Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget((int)(size.X * scale), (int)(size.Y * scale)));
	// A clock of its own, 60 frames a second: the picture of a frame does not depend on how long the others took.
	var frame = 0;
	app.AddSystem((ResMut<Time> time) => (time.Value.Frame, time.Value.Total) = (1 / 60f, frame++ * 1000 / 60f))
		.InStage(InputPlugin.FeedStage).After(InputPlugin.FeedSet).Build();
}

// Before the overlay, which has a line for its animations.
if (model is not null && !Model.TryAdd(app, model, hasKeys: screenshot is null))
{
	Close();
	return 1;
}

FrameTimes? times = null;
if (count is not null)
{
	app.AddPlugin(new CubeStress { Count = count.Value, Meshes = shapes, Materials = paints, Detail = detail, Target = target, Tonemapping = tonemapping, Lights = lights, Range = range, Still = still, Characters = characters, Faces = faces, City = city, Hides = occlusion });
	times = new(app, characters == 0 ? $"{count} {(city ? "houses" : "cubes")}" : $"{count} {(city ? "houses" : "cubes")} and {characters} characters{(faces ? " with faces" : "")}", screenshot is null ? null : size * scale);
	times.AddSteps(app);
	// Which way a list went in the end is not public: this says what decides it.
	var device = app.GetResource<RenderApp>().Device;
	var asked = Environment.GetEnvironmentVariable("TINYECS_GPU_CULLING");
	Console.WriteLine(!(device.CanCompute && device.CanDrawIndirect) || asked == "0" ? "Culling: by the CPU."
		: asked == "1" || occlusion ? "Culling: by the GPU."
		: "Culling: by the GPU for a list of 5,000 things or more, and 25 for each indirect call it would need; else by the CPU. TINYECS_GPU_CULLING=0 or 1 settles it.");
}
else
{
	app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "fonts", "Roboto-Regular.ttf")), Target = target });
	app.GetResource<UiZoom>().Value = scale;
	app.AddPlugin(new OverlayPlugin());
	app.AddPlugin(new ScenePlugin { Target = target, Sun = sun });
	// Whoever is at the keyboard does not change the picture.
	if (screenshot is null)
	{
		app.AddPlugin(new FreeCameraPlugin());
		app.AddPlugin(new WindowKeysPlugin());
		app.AddPlugin(new EffectKeysPlugin());
		app.AddPlugin(new HighlightPlugin());
	}
}

var events = app.GetResource<WindowEvents>();
var done = 0;
for (; done < maxFrames && !events.CloseRequested; done++)
{
	var start = Stopwatch.GetTimestamp();
	app.Update();
	times?.FrameDone(start);
	// Into an image nothing else waits for the GPU, so how far it is behind is seen only here.
	if (screenshot is not null)
		times?.WaitForGpu();
}
times?.Print();

var complete = maxFrames == int.MaxValue || done == maxFrames;
if (!complete)
	Console.Error.WriteLine($"The window was closed after {done} of {maxFrames} frames{(screenshot is null ? "" : ", so there is no screenshot")}.");
else if (screenshot is not null)
{
	var pixels = app.GetResource<RenderApp>().ReadImage(target.Image);
	complete = ScreenshotFile.TryWrite(screenshot, () => Image.FromPixels((int)(size.X * scale), (int)(size.Y * scale), pixels).SavePng(screenshot));
}
Close();
return complete ? 0 : 1;

void Close()
{
	app.GetResource<RenderApp>().Dispose();
	app.GetResource<SdlWindow>().Dispose();
}
