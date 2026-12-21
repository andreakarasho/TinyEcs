namespace TinyEcs.Bevy.Render;

/// <summary>
/// System parameter: a resource of the render app, for a system of the game's <see cref="App"/> in
/// <see cref="RenderStages.Extract"/>, which copies there what is drawn. Counts as a write of <typeparamref name="T"/>.
/// </summary>
public sealed class RenderRes<T> : ISystemParam where T : notnull
{
	private readonly ResMut<T> _resource = new();
	private App? _render;

	/// <inheritdoc/>
	public void Initialize(App app)
	{
		_render = app.GetResource<RenderApp>().App;
		_resource.Initialize(_render);
	}

	/// <inheritdoc/>
	public void Fetch(App app) => _resource.Fetch(_render!);

	/// <inheritdoc/>
	public SystemParamAccess GetAccess() => _resource.GetAccess();

	/// <summary>The resource.</summary>
	public ref T Value => ref _resource.Value;
}
