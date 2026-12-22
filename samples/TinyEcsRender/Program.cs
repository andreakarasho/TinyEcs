using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcsMonogameSample;
using TinyEcsRender;

// --frames N         stops after N frames
// --stress N         N moving sprites instead of the scene, without vertical sync; prints how long the frames took
// --screenshot PATH  draws into an image instead of the window, and writes its last frame as PNG
// --scale S          with --screenshot: the picture as a window has it on a display scaled by S
var maxFrames = Option("--frames") is { } n ? int.Parse(n) : int.MaxValue;
var stress = Option("--stress") is { } count ? new SpriteStress { Count = int.Parse(count) } : null;
var screenshot = Option("--screenshot");
var scale = Option("--scale") is { } s ? float.Parse(s, CultureInfo.InvariantCulture) : 1;
var size = new Vector2(1280, 720);

var app = new App();
app.AddPlugin(new SdlWindowPlugin
{
	Title = "TinyEcs",
	Size = size,
	PresentMode = stress is null ? PresentMode.AutoVsync : PresentMode.AutoNoVsync,
});
app.AddPlugin(new RenderPlugin());

RenderTarget target = default;
if (screenshot is not null)
	target.Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget((int)(size.X * scale), (int)(size.Y * scale)));

if (stress is not null)
{
	stress.Target = target;
	app.AddPlugin(stress);
}
else
{
	app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile(ContentFile("fonts/Roboto-Regular.ttf")), Target = target });
	app.AddPlugin(new UiTextEditPlugin());
	app.GetResource<UiClipboard>().Backend = new OsClipboard();
	if (screenshot is not null)
		app.GetResource<UiZoom>().Value = scale;
	app.AddPlugin(new ScenePlugin { Target = target, Scale = scale });
	app.AddPlugin(new UiDemoPlugin());
}

var events = app.GetResource<WindowEvents>();
for (var frame = 0; frame < maxFrames && !events.CloseRequested; frame++)
{
	var start = Stopwatch.GetTimestamp();
	app.Update();
	stress?.FrameDone(start);
}
stress?.Print();

var render = app.GetResource<RenderApp>();
if (screenshot is not null)
	Png.Write(screenshot, render.ReadImage(target.Image), (int)(size.X * scale));
render.Dispose();
app.GetResource<SdlWindow>().Dispose();

string? Option(string name)
{
	var i = Array.IndexOf(args, name);
	return i < 0 ? null : args.ElementAtOrDefault(i + 1) ?? throw new ArgumentException($"{name} needs a value");
}

static string ContentFile(string name) => Path.Combine(AppContext.BaseDirectory, "Content", name);

sealed class OsClipboard : IClipboardBackend
{
	public string? Get() => SdlClipboard.Get();
	public bool Set(string text) => SdlClipboard.Set(text);
}
