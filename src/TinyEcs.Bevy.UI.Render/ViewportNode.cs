using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>
/// Component: a <see cref="Node"/> that shows what a camera draws to an image. The image gets the size of the node, in pixels of the output, and
/// the node a <see cref="UiImage"/> with it. A camera without an image as its <see cref="Camera.Target"/> is left alone. The camera sees another
/// size a frame after the node got it. The pointer over the node is not passed on to what the camera shows.
/// </summary>
public struct ViewportNode
{
	/// <summary>The entity of the camera.</summary>
	public ulong Camera;

	internal static void AddTo(App app, Func<int> maxSize)
		=> app.AddSystem((
			Query<View<ViewportNode, ComputedNode, UiImage>, Filter<Optional<ComputedNode>, Optional<UiImage>>> nodes,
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
				if (target == default || !images.Value.TryGet(target, out var image))
					continue;
				if (!shown.IsValid() || UiImages.HandleOf(shown.Ref.ImageData) != target)
					commands.Entity(entity.Ref).Insert(new UiImage { ImageData = target });

				// A node that shows nothing yet has none.
				if (!computed.IsValid())
					continue;
				var size = computed.Ref.Size * UiSpace.From(surface.Value.LogicalSize, surface.Value.PhysicalSize, scale.Value.Value).PixelsPerUnit;
				// Without a window to be shown in.
				if (!(size is { X: > 0 and < float.PositiveInfinity, Y: > 0 and < float.PositiveInfinity }))
					continue;
				var (width, height) = (Math.Max(1, (int)MathF.Round(size.X)), Math.Max(1, (int)MathF.Round(size.Y)));
				if ((image.Width, image.Height) == (width, height))
					continue;
				var most = maxSize();
				(width, height) = (Math.Min(width, most), Math.Min(height, most));
				if ((image.Width, image.Height) == (width, height))
					continue;
				var changed = images.Value.GetMut(target);
				(changed.Width, changed.Height) = (width, height);
			}
		}).InStage(UiPlugin.UiStage).After(UiPlugin.PostLayoutSet).Build();
}
