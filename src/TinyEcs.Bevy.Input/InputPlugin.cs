namespace TinyEcs.Bevy.Input;

/// <summary>
/// Registers <see cref="MouseInput"/> and <see cref="KeyboardInput"/> as app
/// resources and adds <see cref="FeedStage"/>. The host backend owns the
/// per-frame feed: poll the OS/framework device, call <c>SetSnapshot</c> then
/// <c>Update</c> on each resource and send <see cref="CharInput"/>, in
/// <see cref="FeedStage"/> (<see cref="FeedSet"/>, usually single-threaded):
/// systems of <c>Stage.First</c> already read input, and an event is readable
/// one stage after it is sent.
/// </summary>
public readonly struct InputPlugin : IPlugin
{
	/// <summary>Runs before <see cref="Stage.First"/>: the host feeds the frame's input here.</summary>
	public static readonly Stage FeedStage = Stage.Custom("InputFeed");

	/// <summary>The systems of <see cref="FeedStage"/> that feed input; what derives from it runs after the set.</summary>
	public static readonly SystemSet FeedSet = new("input:feed");

	public void Build(App app)
	{
		app.AddStage(FeedStage).Before(Stage.First);
		// A host may have registered its own instances (fed by its backend) first.
		if (!app.HasResource<MouseInput>()) app.AddResource(new MouseInput());
		if (!app.HasResource<KeyboardInput>()) app.AddResource(new KeyboardInput());
	}
}
