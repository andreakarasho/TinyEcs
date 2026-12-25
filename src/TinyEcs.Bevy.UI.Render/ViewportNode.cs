using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// Component: a <see cref="Node"/> that shows what a camera draws to an image. The image gets the size of the node, in pixels of the output, and
/// the node a <see cref="UiImage"/> with it. A camera without an image as its <see cref="Camera.Target"/> is left alone. The camera sees another
/// size a frame after the node got it. Of several nodes with one camera, the last whose size changed gives it. What the camera shows is under the pointer too, after the node: see <see cref="PickingPlugin"/>.
/// </summary>
public struct ViewportNode
{
	/// <summary>The entity of the camera.</summary>
	public ulong Camera;

	// What it asked for last: it asks again only when that is another size, or image.
	private (Handle<Image> Image, int Width, int Height) _asked;

	internal static void AddTo(App app, int maxSize, Handle<Image> uiTarget)
		=> app.AddSystem((
			Query<Data<ViewportNode, Read<ComputedNode>, Read<UiImage>>, Filter<Optional<ComputedNode>, Optional<UiImage>>> nodes,
			Query<View<Camera>> cameras,
			ResMut<Assets<Image>> images,
			Res<UiSurface> surface,
			Res<UiScale> scale,
			Commands commands) =>
		{
			foreach (var (entity, viewport, computed, shown) in nodes)
			{
				if (!cameras.TryGet(viewport.Ref.Camera, out var row))
					continue;
				row.Deconstruct(out PtrRO<Camera> camera);
				var target = camera.Ref.Target.Image;
				// One that draws where the UI is painted has the size of that, and cannot be shown in it.
				if (target == default || target == uiTarget || !images.Value.TryGet(target, out var image))
					continue;
				if (!shown.IsValid() || UiImages.HandleOf(shown.Ref.Value.ImageData) != target)
					commands.Entity(entity.Ref).Insert(new UiImage { ImageData = target });

				// A node that shows nothing yet has none.
				if (!computed.IsValid())
					continue;
				var shownOn = surface.Value.Of(computed.Ref.Value.Camera);
				var size = computed.Ref.Value.Size * UiSpace.From(shownOn.LogicalSize, shownOn.PhysicalSize, scale.Value.Value).PixelsPerUnit;
				// Without a window to be shown in.
				if (!(size is { X: > 0 and < float.PositiveInfinity, Y: > 0 and < float.PositiveInfinity }))
					continue;
				var (width, height) = ((int)Math.Clamp(MathF.Round(size.X), 1, maxSize), (int)Math.Clamp(MathF.Round(size.Y), 1, maxSize));
				if (viewport.Ref._asked == (target, width, height))
					continue;
				viewport.Ref._asked = (target, width, height);
				if ((image.Width, image.Height) == (width, height))
					continue;
				var changed = images.Value.GetMut(target);
				(changed.Width, changed.Height) = (width, height);
			}
		}).InStage(UiPlugin.UiStage).After(UiPlugin.PostLayoutSet).Build();
}
