using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.Windowing;
using TinyEcsRender;
using TinyEcsRender3d;

if (Options.Parse(args, out var wrong) is not { } options)
{
	Console.Error.WriteLine(wrong);
	Console.Error.WriteLine(Options.Usage);
	return 1;
}
var (maxFrames, screenshot, scale) = options;
var size = new Vector2(1280, 720);
if (screenshot is not null && !TryWrite(screenshot, () => Png.CheckWritable(screenshot)))
	return 1;

var app = new App();
app.AddPlugin(new SdlWindowPlugin { Title = "TinyEcs 3D", Size = size });
app.AddPlugin(new WgpuPlugin());
app.AddPlugin(new PbrPlugin());

RenderTarget target = default;
if (screenshot is not null)
	target.Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget((int)(size.X * scale), (int)(size.Y * scale)));
app.AddPlugin(new ScenePlugin { Target = target });

var events = app.GetResource<WindowEvents>();
var done = 0;
for (; done < maxFrames && !events.CloseRequested; done++)
	app.Update();

var render = app.GetResource<RenderApp>();
var complete = maxFrames == int.MaxValue || done == maxFrames;
if (!complete)
	Console.Error.WriteLine($"The window was closed after {done} of {maxFrames} frames{(screenshot is null ? "" : ", so there is no screenshot")}.");
else if (screenshot is not null)
{
	var pixels = render.ReadImage(target.Image);
	complete = TryWrite(screenshot, () => Png.Write(screenshot, pixels, (int)(size.X * scale)));
}
render.Dispose();
app.GetResource<SdlWindow>().Dispose();
return complete ? 0 : 1;

static bool TryWrite(string path, Action write)
{
	try
	{
		write();
		return true;
	}
	catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
	{
		Console.Error.WriteLine($"Cannot write the screenshot '{path}': {e.Message}");
		return false;
	}
}
