namespace TinyEcs.Bevy.Input;

/// <summary>
/// Registers <see cref="MouseInput"/>, <see cref="KeyboardInput"/>, <see cref="Touches"/> and
/// <see cref="GamepadInput"/> as app resources and adds <see cref="FeedStage"/>. The host backend owns the
/// per-frame feed: poll the OS/framework device, call <c>SetSnapshot</c> then
/// <c>Update</c> on each resource and send <see cref="CharInput"/>, in
/// <see cref="FeedStage"/> (<see cref="FeedSet"/>, usually single-threaded):
/// systems of <c>Stage.First</c> already read input, and an event is readable
/// one stage after it is sent. <see cref="GamepadInput"/> says how to feed gamepads, <see cref="Touches"/> how to feed fingers.
/// </summary>
public readonly struct InputPlugin : IPlugin
{
	/// <summary>Runs before <see cref="Stage.First"/>: the host feeds the frame's input here.</summary>
	public static readonly Stage FeedStage = Stage.Custom("InputFeed");

	/// <summary>The systems of <see cref="FeedStage"/> that feed input; what derives from it runs after the set.</summary>
	public static readonly SystemSet FeedSet = new("input:feed");

	/// <summary>In <see cref="FeedStage"/> after <see cref="FeedSet"/>: turns what <see cref="GamepadInput"/> was fed into <see cref="Gamepad"/>s.</summary>
	public static readonly SystemSet GamepadSet = new("input:gamepads");

	/// <summary>In <see cref="FeedStage"/> after <see cref="FeedSet"/>: turns what <see cref="Touches"/> was fed into fingers that are down, and sends the <see cref="TouchInput"/>s and the gestures of two fingers, as <see cref="PinchGesture"/>.</summary>
	public static readonly SystemSet TouchSet = new("input:touches");

	public void Build(App app)
	{
		app.AddStage(FeedStage).Before(Stage.First);
		// A host may have registered its own instances (fed by its backend) first.
		if (!app.HasResource<MouseInput>()) app.AddResource(new MouseInput());
		if (!app.HasResource<KeyboardInput>()) app.AddResource(new KeyboardInput());
		if (!app.HasResource<GamepadInput>()) app.AddResource(new GamepadInput());
		if (!app.HasResource<Touches>()) app.AddResource(new Touches());

		app.ConfigureSets(FeedSet, GamepadSet).Chain();
		app.ConfigureSets(FeedSet, TouchSet).Chain();
		app.AddSystem((ResMut<Touches> touches, EventWriter<TouchInput> events, EventWriter<PinchGesture> pinches, EventWriter<RotationGesture> rotations, EventWriter<PanGesture> pans) =>
		{
			touches.Value.Update(events);
			Gestures.Send(touches.Value, pinches, rotations, pans);
		}).InStage(FeedStage).InSet(TouchSet).Build();
		app.AddSystem((ResMut<GamepadInput> input, Commands commands, Query<Data<Gamepad>> gamepads, Query<View<GamepadSettings>> settings,
				EventWriter<GamepadConnectionEvent> connections, EventReader<GamepadRumbleRequest> requests)
				=> input.Value.Apply(commands, gamepads, settings, connections, requests))
			.InStage(FeedStage).InSet(GamepadSet).Build();
	}
}
