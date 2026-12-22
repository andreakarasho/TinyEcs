using SDL;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Sdl;
using static SDL.SDL3;

// `--frames N` exits after N frames. `--resize-test` puts the window through a resize, a minimise and a restore at
// another size, then closes it, as a user would. What goes wrong while drawing is written to standard error.
var framesArg = Array.IndexOf(args, "--frames");
var maxFrames = framesArg >= 0 ? int.Parse(args[framesArg + 1]) : int.MaxValue;
var resizeTest = args.Contains("--resize-test");

var app = new App();
app.AddPlugin(new SdlWindowPlugin { Title = "TinyEcsRender", Size = new(1280, 720) });
app.AddPlugin(new RenderPlugin());

app.AddSystem((Commands commands) =>
{
	commands.Spawn().Insert(new Camera2d());
	commands.Spawn().Insert(new Camera2d()).Insert(new Camera
	{
		Order = 1,
		Viewport = new() { X = 20, Y = 20, Width = 200, Height = 120 },
		ClearColor = ClearColorConfig.Custom(Color.FromHex(0x4C8DFFFF)),
	});
}).InStage(Stage.Startup).Build();

var events = app.GetResource<WindowEvents>();
var frame = 0;
while (!events.CloseRequested && frame < maxFrames)
{
	if (resizeTest)
		ResizeTest(frame);
	app.Update();
	frame++;
}

app.GetResource<RenderApp>().Dispose();
app.GetResource<SdlWindow>().Dispose();
Console.WriteLine($"{frame} frames, last logical size {events.Resized}, closed {events.CloseRequested}");
return resizeTest && !events.CloseRequested ? 1 : 0;

static unsafe void ResizeTest(int frame)
{
	int count;
	var windows = SDL_GetWindows(&count);
	var window = windows[0];
	SDL_free(windows);
	switch (frame)
	{
		case 20:
			SDL_SetWindowSize(window, 900, 500);
			break;
		case 40:
			SDL_MinimizeWindow(window);
			break;
		case 70:
			SDL_RestoreWindow(window);
			SDL_SetWindowSize(window, 640, 480);
			break;
		case 110:
			SDL_Event close = new() { window = new() { type = SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED, windowID = SDL_GetWindowID(window) } };
			SDL_PushEvent(&close);
			break;
	}
}
