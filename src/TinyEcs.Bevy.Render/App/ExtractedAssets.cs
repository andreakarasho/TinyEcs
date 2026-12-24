namespace TinyEcs.Bevy.Render;

/// <summary>Resource of the render app: assets of one type added, changed or removed in the game since the last frame that got to be drawn.</summary>
internal sealed class ExtractedAssets<T> where T : notnull
{
	/// <summary>Of <see cref="RenderStages.Extract"/>: takes what changed.</summary>
	public static readonly SystemSet Extracted = new("extract:assets");

	public readonly List<Handle<T>> Changed = [], Removed = [];
	/// <summary>One for each of <see cref="Changed"/>.</summary>
	public readonly List<T> Values = [];

	/// <summary>Adds the resource, and the system of the game that fills it.</summary>
	public static void AddTo(App game)
	{
		var render = game.GetResource<RenderApp>();
		var extracted = new ExtractedAssets<T>();
		render.App.AddResource(extracted);
		render.AfterFrame(extracted.Clear);
		game.AddSystem((ResMut<Assets<T>> assets, RenderRes<ExtractedAssets<T>> to) => to.Value.Extract(assets.Value))
			.InStage(RenderStages.Extract).InSet(Extracted).Build();
	}

	private void Extract(Assets<T> assets)
	{
		Values.Clear();
		assets.DrainChanges(Changed, Removed);
		foreach (var handle in Changed)
		{
			assets.TryGet(handle, out var asset);
			Values.Add(asset);
		}
	}

	private void Clear()
	{
		Changed.Clear();
		Removed.Clear();
		Values.Clear();
	}
}
