namespace TinyEcs.Bevy.Render;

/// <summary>
/// Sprites: gives each <see cref="Sprite"/> what it needs, and its <see cref="Bounds2d"/> each frame. Adds
/// <see cref="CameraPlugin"/>. Install it before the first sprite is spawned.
/// </summary>
public struct SpritePlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new CameraPlugin());
		if (!app.HasResource<Assets<TextureAtlasLayout>>())
			app.AddResource(new Assets<TextureAtlasLayout>());

		app.RequireComponent<Sprite, Transform>(() => new Transform());
		app.RequireComponent<Sprite, Visibility>();
		app.RequireComponent<Sprite, Anchor>();
		app.RequireComponent<Sprite, Bounds2d>();

		app.AddSystem((
			Query<Data<Sprite, Anchor, Bounds2d>> sprites,
			Res<Assets<Image>> images,
			Res<Assets<TextureAtlasLayout>> layouts) => CalculateBounds(sprites, images.Value, layouts.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds)
			.After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}

	// Every sprite every frame: a write through .Ref, or to its image, leaves no tick to skip the others by.
	private static void CalculateBounds(Query<Data<Sprite, Anchor, Bounds2d>> sprites, Assets<Image> images, Assets<TextureAtlasLayout> layouts)
	{
		foreach (var (sprite, anchor, bounds) in sprites)
		{
			var size = SpriteSlices.Size(sprite.Ref, SpriteSlices.ImageSize(sprite.Ref, images), layouts);
			// One without a size draws nothing, so it does not matter whether it is seen.
			bounds.Ref = SpriteSlices.Bounds(size.GetValueOrDefault(), anchor.Ref.Value);
		}
	}
}
