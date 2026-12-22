using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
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

var app = new App();
app.AddPlugin(new SdlWindowPlugin
{
	Title = "TinyEcs",
	Size = size,
	PresentMode = count is null ? PresentMode.AutoVsync : PresentMode.AutoNoVsync,
});
app.AddPlugin(new RenderPlugin());

RenderTarget target = default;
if (screenshot is not null)
	target.Image = app.GetResource<Assets<Image>>().Add(Image.NewRenderTarget((int)(size.X * scale), (int)(size.Y * scale)));

SpriteStress? stress = null;
if (count is not null)
{
	stress = new() { Count = count.Value, Target = target, Size = size, Scale = scale };
	app.AddPlugin(stress);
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
return 0;

static string ContentFile(string name) => Path.Combine(AppContext.BaseDirectory, "Content", name);

sealed class OsClipboard : IClipboardBackend
{
	public string? Get() => SdlClipboard.Get();
	public bool Set(string text) => SdlClipboard.Set(text);
}
