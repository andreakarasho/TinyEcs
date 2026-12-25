using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Sdl;

/// <summary>
/// Opens the primary window with SDL, and one for each further entity with a <see cref="Windowing.Window"/>, and feeds input, <see cref="Time"/> and <see cref="WindowEvents"/> from it, in
/// <see cref="InputPlugin.FeedStage"/>. A field left unset has the default of <see cref="Window"/>.
/// Add it on the thread that calls <c>App.Update</c>; throws when SDL cannot open a window.
/// </summary>
public struct SdlWindowPlugin : IPlugin
{
	/// <summary>What the window is like from the start, as when it is to open in full screen. The three below go over it when they are set.</summary>
	public Window? Window;
	/// <summary>Title bar text.</summary>
	public string Title;
	/// <summary>Size in logical pixels.</summary>
	public Vector2 Size;
	/// <summary>Vertical sync.</summary>
	public PresentMode PresentMode;
	/// <summary>
	/// Also feeds the gamepads that are plugged in, <see cref="Gamepad"/>. Off unless asked for: starting them takes SDL
	/// about 0.1 seconds. When it cannot, <c>App.ReportError</c> says so and the game runs without them.
	/// </summary>
	public bool Gamepads;
	/// <summary>
	/// Also feeds the fingers on a touch screen, <see cref="Touches"/>. Off unless asked for: SDL then moves the mouse with the first finger, and <see cref="MouseInput"/> is all there is.
	/// With it fingers move no mouse.
	/// </summary>
	public bool Touch;
	/// <summary>For tests: the window never shows.</summary>
	internal bool Hidden;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		var window = Window ?? new Window();
		if (PresentMode != default)
			window.PresentMode = PresentMode;
		if (Title is not null)
			window.Title = Title;
		if (Size != default)
			window.LogicalSize = Size;
		var sdl = new SdlWindow(app, window, Hidden, Touch);

		app.AddPlugin(new InputPlugin());
		if (Gamepads)
			sdl.Gamepads = SdlGamepads.Start(app);
		app.AddPlugin(new TimePlugin());
		if (!app.HasResource<WindowEvents>())
			app.AddResource(new WindowEvents());
		app.AddResource(sdl);
		app.AddSystem((Query<Data<Window>> windows, ResMut<Time> time, ResMut<MouseInput> mouse, ResMut<KeyboardInput> keyboard,
				ResMut<GamepadInput> gamepads, ResMut<Touches> touches, EventWriter<CharInput> text, ResMut<WindowEvents> events, EventWriter<WindowCloseRequested> closeRequests)
				=> sdl.Pump(windows, time, mouse, keyboard, gamepads, touches.Value, text, events, closeRequests))
			.InStage(InputPlugin.FeedStage).InSet(InputPlugin.FeedSet).SingleThreaded().Build();
		if (sdl.Gamepads is { } pads)
			app.AddSystem((Res<GamepadInput> input) => pads.Rumble(input.Value))
				.InStage(InputPlugin.FeedStage).After(InputPlugin.GamepadSet).SingleThreaded().Build();
	}
}
