using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Wgpu;

/// <summary>
/// Draws with wgpu: opens a GPU that can present to the primary window, when there is one, and adds <see cref="RenderPlugin"/> with it.
/// Add it where that would be added: after the plugin that opens the window, and before anything with a <see cref="Transform"/> is spawned.
/// <see cref="RenderApp.Dispose"/> closes the GPU. In an app that has a <see cref="RenderPlugin"/> it opens none and does nothing.
/// </summary>
public struct WgpuPlugin : IPlugin
{
	/// <summary>Uses the software adapter.</summary>
	public bool ForceFallbackAdapter;

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no GPU adapter. Nothing was added then.</exception>
	public readonly void Build(App app)
	{
		if (app.IsPluginAdded<RenderPlugin>())
			return;
		// With OwnsDevice it also closes the GPU when it throws.
		app.AddPlugin(new RenderPlugin { Device = WgpuDevice.Create(ForceFallbackAdapter, PrimaryWindowOf(app)), OwnsDevice = true });
	}

	private static WindowHandle PrimaryWindowOf(App app)
	{
		foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
			return window.Ref.Handle;
		return default;
	}
}
