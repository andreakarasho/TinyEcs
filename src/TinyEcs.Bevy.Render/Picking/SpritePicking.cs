using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Component of a 2D camera: with <see cref="SpritePickingSettings.RequireMarkers"/>, only cameras that have it are looked through.</summary>
public struct SpritePickingCamera;

/// <summary>Which parts of a sprite can be hit. That of <see cref="SpritePickingSettings"/> is <see cref="AlphaThreshold"/> with 0.1.</summary>
public struct SpritePickingMode
{
	// The most alpha that is not enough; below 0 for a box.
	internal float Cutoff;

	/// <summary>The whole rectangle.</summary>
	public static SpritePickingMode BoundingBox => new() { Cutoff = -1 };

	/// <summary>
	/// Where the alpha of the image is above a cutoff. The <see cref="Sprite.Color"/> does not count, but with <see cref="SpriteAlphaMode.Mask"/> what is not drawn is not hit either. An image whose
	/// <see cref="Image.Data"/> is gone, or which a camera draws, counts as opaque.
	/// </summary>
	public static SpritePickingMode AlphaThreshold(float cutoff) => new() { Cutoff = MathF.Max(cutoff, 0) };
}

/// <summary>Resource: how <see cref="SpritePickingPlugin"/> works.</summary>
public sealed class SpritePickingSettings
{
	/// <summary>Whether only entities with a <see cref="Pickable"/> can be hit, and only through cameras with a <see cref="SpritePickingCamera"/>. False by default.</summary>
	public bool RequireMarkers { get; set; }
	/// <summary>What of a sprite can be hit: where the alpha is above 0.1.</summary>
	public SpritePickingMode PickingMode { get; set; } = SpritePickingMode.AlphaThreshold(0.1f);
}

/// <summary>
/// Lets the pointer hit every <see cref="Sprite"/> and <see cref="Mesh2d"/> that a 2D camera of the window shows, where they are drawn: a mesh by its triangles, from both sides. Adds
/// <see cref="PickingPlugin"/>. Add it after <see cref="RenderPlugin"/>.
/// </summary>
public struct SpritePickingPlugin : IPlugin
{
	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddPlugin(new PickingPlugin());
		if (!app.HasResource<SpritePickingSettings>())
			app.AddResource(new SpritePickingSettings());

		app.AddSystem((
			Query<View<Sprite, Anchor, GlobalTransform, ViewVisibility, RenderLayers, Pickable>, Filter<Optional<RenderLayers>, Optional<Pickable>>> sprites,
			Query<View<Mesh2d, GlobalTransform, ViewVisibility, Bounds2d, RenderLayers, Pickable>, Filter<Optional<RenderLayers>, Optional<Pickable>>> meshes2d,
			Query<Empty, With<SpritePickingCamera>> cameras,
			Res<Assets<Image>> images, Res<Assets<TextureAtlasLayout>> layouts, Res<Assets<Mesh>> meshes,
			Res<PointerRays> rays, Res<SpritePickingSettings> settings, ResMut<PointerHits> hits, Local<SpritePicker> picker) =>
		{
			picker.Value.Begin(meshes.Value);
			foreach (ref readonly var ray in CollectionsMarshal.AsSpan(rays.Value.Entries))
			{
				if (ray.Is3d || settings.Value.RequireMarkers && !cameras.Contains(ray.Camera))
					continue;
				// At the same depth sprites are in front: they blend unless told otherwise, and what blends is drawn last.
				picker.Value.Meshes(meshes2d, ray, settings.Value, meshes.Value);
				picker.Value.Sprites(sprites, ray, settings.Value, images.Value, layouts.Value);
				picker.Value.AddTo(hits.Value, ray);
			}
		}).InStage(PickingPlugin.PickingStage).InSet(PickingSystems.Backend).Build();
	}
}

/// <summary>Finds what a ray of a 2D camera hits.</summary>
internal sealed class SpritePicker
{
	private readonly RayMeshes _rayMeshes = new();
	private readonly List<SpriteQuad> _quads = [];
	private readonly List<Vector3> _moved = [];
	private readonly List<(ulong Entity, HitData Hit, double Depth)> _hits = [];

	public void Begin(Assets<Mesh> meshes) => _rayMeshes.Trim(meshes);

	// Of two at the same depth the later one is drawn over the other, so it has to come first.
	public void AddTo(PointerHits hits, in PointerRays.Entry through)
	{
		for (var i = _hits.Count - 1; i >= 0; i--)
			hits.Add(_hits[i].Entity, _hits[i].Hit, through.Order, through.Turn, _hits[i].Depth);
		_hits.Clear();
	}

	// Of what lies flat at a Z. In doubles, as the near plane is 1000 away: a float loses differences by which things are drawn in order.
	private static double DepthOf(float z, in Ray3d ray) => ((double)z - ray.Origin.Z) / ray.Direction.Z;

	// Whether to look at an entity at all: not at one that neither hears nor hides anything.
	private static bool IsPicked(PtrRO<Pickable> pickable, bool isRequired) => pickable.IsValid() ? pickable.Ref.IsHoverable || pickable.Ref.ShouldBlockLower : !isRequired;

	public void Sprites(
		Query<View<Sprite, Anchor, GlobalTransform, ViewVisibility, RenderLayers, Pickable>, Filter<Optional<RenderLayers>, Optional<Pickable>>> sprites,
		in PointerRays.Entry through, SpritePickingSettings settings, Assets<Image> images, Assets<TextureAtlasLayout> layouts)
	{
		var (ray, cutoff) = (through.Ray, settings.PickingMode.Cutoff);
		foreach (var (entity, spritePtr, anchor, global, seen, layers, pickable) in sprites)
		{
			if (!seen.Ref.Value || !IsPicked(pickable, settings.RequireMarkers) || !through.Layers.Intersects(layers.IsValid() ? layers.Ref : new()))
				continue;
			ref readonly var world = ref global.Ref.Value;
			// It lies flat at its Z, whatever turns it.
			var depth = DepthOf(world.M43, ray);
			var distance = (float)depth;
			if (!(distance >= 0 && distance <= through.Length))
				continue;
			var point = ray.At(distance);
			var (x, y) = (point.X - world.M41, point.Y - world.M42);
			var area = world.M11 * world.M22 - world.M12 * world.M21;
			var at = new Vector2(x * world.M22 - y * world.M21, y * world.M11 - x * world.M12) / area;
			// Without an area there is nothing to see of it.
			if (!float.IsFinite(at.X + at.Y))
				continue;

			ref readonly var sprite = ref spritePtr.Ref;
			var imageSize = SpriteSlices.ImageSize(sprite, images);
			if (SpriteSlices.Size(sprite, imageSize, layouts) is not { } size || !Contains(SpriteSlices.Bounds(size, anchor.Ref.Value), at))
				continue;
			_quads.Clear();
			SpriteSlices.AppendQuads(sprite, anchor.Ref.Value, imageSize, layouts, _quads);
			if (_quads.Count == 0 || cutoff >= 0 && !IsDrawnAt(sprite, at, images, cutoff))
				continue;
			_hits.Add((entity.Ref, new() { Camera = through.Camera, Depth = distance, Position = point, Normal = new(0, 0, ray.Direction.Z > 0 ? -1 : 1) }, depth));
		}
	}

	private static bool Contains(in Bounds2d bounds, Vector2 at) => at.X >= bounds.Min.X && at.Y >= bounds.Min.Y && at.X <= bounds.Max.X && at.Y <= bounds.Max.Y;

	private bool IsDrawnAt(in Sprite sprite, Vector2 at, Assets<Image> images, float cutoff)
	{
		foreach (ref readonly var quad in CollectionsMarshal.AsSpan(_quads))
		{
			if (!Contains(new() { Min = quad.Area.Min, Max = quad.Area.Max }, at))
				continue;
			if (sprite.AlphaMode.Mode == SpriteAlphaMode.Kind.Opaque || !images.TryGet(sprite.Image, out var image))
				return true;
			var share = (at - quad.Area.Min) / quad.Area.Size;
			// The image has Y down.
			var alpha = AlphaOf(image, Along(share.X, quad.Uv.Min.X, quad.Uv.Max.X, quad.Tiles.X), Along(1 - share.Y, quad.Uv.Min.Y, quad.Uv.Max.Y, quad.Tiles.Y));
			return alpha > cutoff && (sprite.AlphaMode.Mode != SpriteAlphaMode.Kind.Mask || alpha * sprite.Color.A >= sprite.AlphaMode.Threshold);
		}
		return false;
	}

	// The texture coordinate at a share of a quad from its left or top.
	private static float Along(float share, float from, float to, float tiles)
	{
		if (tiles > 0)
		{
			// Counted from the end with the smaller one.
			if (from > to)
				(share, from, to) = (1 - share, to, from);
			share *= tiles;
			share -= MathF.Floor(share);
		}
		return from + (to - from) * share;
	}

	private static float AlphaOf(Image image, float u, float v)
	{
		var (x, y) = (Math.Clamp((int)(u * image.Width), 0, image.Width - 1), Math.Clamp((int)(v * image.Height), 0, image.Height - 1));
		var pixel = (long)y * image.Width + x;
		var data = image.Data;
		return image.Format switch
		{
			ImageFormat.Rgba8UnormSrgb or ImageFormat.Rgba8Unorm when pixel * 4 + 3 < data?.Length => data[pixel * 4 + 3] / 255f,
			ImageFormat.Rgba16Float when pixel * 8 + 7 < data?.Length => (float)BitConverter.ToHalf(data, (int)(pixel * 8 + 6)),
			_ => 1,
		};
	}

	public void Meshes(
		Query<View<Mesh2d, GlobalTransform, ViewVisibility, Bounds2d, RenderLayers, Pickable>, Filter<Optional<RenderLayers>, Optional<Pickable>>> entities,
		in PointerRays.Entry through, SpritePickingSettings settings, Assets<Mesh> meshes)
	{
		var ray = through.Ray;
		var isStraight = ray.Direction is { X: 0, Y: 0 };
		foreach (var (entity, mesh, global, seen, bounds, layers, pickable) in entities)
		{
			if (!seen.Ref.Value || !IsPicked(pickable, settings.RequireMarkers) || !through.Layers.Intersects(layers.IsValid() ? layers.Ref : new()))
				continue;
			ref readonly var world = ref global.Ref.Value;
			// The rectangle says nothing of the depth of a mesh, which shows when it is tilted.
			if (isStraight && world is { M31: 0, M32: 0 })
			{
				var rect = VisibilitySystems.WorldRect(bounds.Ref.Min, bounds.Ref.Max, world);
				if (!Contains(new() { Min = rect.Min, Max = rect.Max }, new(ray.Origin.X, ray.Origin.Y)))
					continue;
			}
			if (_rayMeshes.Of(mesh.Ref.Mesh, meshes) is { } triangles && RayMath.TryHit(triangles, world, ray, CullMode.None, through.Length, _moved, out var hit))
			{
				// A flat one is as deep everywhere, whatever rounding makes of each point: else two at the same Z would take turns under a pointer that moves.
				var depth = MathF.Abs(hit.Point.Z - world.M43) <= hit.Distance * 1e-6f ? DepthOf(world.M43, ray) : hit.Distance;
				_hits.Add((entity.Ref, new() { Camera = through.Camera, Depth = (float)depth, Position = hit.Point, Normal = hit.Normal }, depth));
			}
		}
	}
}
