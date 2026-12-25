using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using TinyEcsMonogameSample;
using TinyEcsRender;

if (Options.Parse(args, out var wrong) is not { } options)
{
	Console.Error.WriteLine(wrong);
	Console.Error.WriteLine(Options.Usage);
	return 1;
}
var (maxFrames, count, screenshot, scale) = options;
var size = new Vector2(1280, 720);
if (screenshot is not null && !ScreenshotFile.TryWrite(screenshot, () => ScreenshotFile.CheckWritable(screenshot)))
	return 1;

var app = new App();
app.AddPlugin(new SdlWindowPlugin
{
	Title = "TinyEcs",
	Size = size,
	PresentMode = count is null ? PresentMode.AutoVsync : PresentMode.AutoNoVsync,
	Gamepads = count is null && screenshot is null,
});
app.AddPlugin(new WgpuPlugin());

RenderTarget target = default;
if (screenshot is not null)
	target.Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget((int)(size.X * scale), (int)(size.Y * scale)));

FrameTimes? times = null;
if (count is not null)
{
	app.AddPlugin(new SpriteStress { Count = count.Value, Target = target, Size = size, Scale = scale });
	times = new(app, $"{count} sprites", screenshot is null ? null : size * scale);
}
else
{
	app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile(ContentFile("fonts/Roboto-Regular.ttf")), Target = target });
	app.AddPlugin(new UiTextEditPlugin());
	app.GetResource<UiClipboard>().Backend = new OsClipboard();
	if (screenshot is not null)
		app.GetResource<UiZoom>().Value = scale;
	app.AddPlugin(new ScenePlugin { Target = target, Size = size, Scale = scale });
	app.AddPlugin(new UiDemoPlugin());
}

var events = app.GetResource<WindowEvents>();
var done = 0;
for (; done < maxFrames && !events.CloseRequested; done++)
{
	var start = Stopwatch.GetTimestamp();
	app.Update();
	times?.FrameDone(start);
}
times?.Print();

var render = app.GetResource<RenderApp>();
var complete = maxFrames == int.MaxValue || done == maxFrames;
if (!complete)
	Console.Error.WriteLine($"The window was closed after {done} of {maxFrames} frames{(screenshot is null ? "" : ", so there is no screenshot")}.");
else if (screenshot is not null)
{
	var pixels = render.ReadImage(target.Image);
	complete = ScreenshotFile.TryWrite(screenshot, () => Image.FromPixels((int)(size.X * scale), (int)(size.Y * scale), pixels).SavePng(screenshot));
}
render.Dispose();
app.GetResource<SdlWindow>().Dispose();
return complete ? 0 : 1;

static string ContentFile(string name) => Path.Combine(AppContext.BaseDirectory, "Content", name);

sealed class OsClipboard : IClipboardBackend
{
	public string? Get() => SdlClipboard.Get();
	public bool Set(string text) => SdlClipboard.Set(text);
}
