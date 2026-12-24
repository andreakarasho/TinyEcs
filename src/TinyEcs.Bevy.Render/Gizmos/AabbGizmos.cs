using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Group of gizmos: the boxes by which entities are culled, of those that some camera sees: an <see cref="Aabb"/> in 3D cameras, <see cref="Bounds2d"/> in 2D ones.
/// Off by default. Turn it on with <c>store.Group&lt;AabbGizmoConfigGroup&gt;().DrawAll = true</c> of a <see cref="GizmoConfigStore"/>.
/// </summary>
public struct AabbGizmoConfigGroup
{
	/// <summary>Whether they are drawn.</summary>
	public bool DrawAll;
	/// <summary>Null gives each entity one of its own.</summary>
	public Color? DefaultColor;

	internal static void Draw(Query<View<Aabb, GlobalTransform, ViewVisibility>> boxes, Query<View<Bounds2d, GlobalTransform, ViewVisibility>> rectangles,
		Gizmos<AabbGizmoConfigGroup> gizmos, Gizmos<AabbGizmoConfigGroup> gizmos2d, GizmoConfigStore store)
	{
		var group = store.Group<AabbGizmoConfigGroup>();
		if (!group.DrawAll)
			return;
		gizmos.Lines.Cameras = GizmoCameras.Only3d;
		foreach (var (entity, box, global, seen) in boxes)
		{
			if (seen.Ref.Value && !box.Ref.IsEverywhere)
				gizmos.Cuboid(Matrix4x4.CreateScale(box.Ref.HalfExtents * 2) * Matrix4x4.CreateTranslation(box.Ref.Center) * global.Ref.Value, group.DefaultColor ?? ColorOf(entity.Ref));
		}
		gizmos2d.Lines.Cameras = GizmoCameras.Only2d;
		foreach (var (entity, bounds, global, seen) in rectangles)
		{
			if (!seen.Ref.Value)
				continue;
			var (min, max) = (bounds.Ref.Min, bounds.Ref.Max);
			var color = group.DefaultColor ?? ColorOf(entity.Ref);
			Span<Vector3> corners = [new(min, 0), new(max.X, min.Y, 0), new(max, 0), new(min.X, max.Y, 0)];
			foreach (ref var corner in corners)
				corner = Vector3.Transform(corner, global.Ref.Value);
			for (var i = 0; i < 4; i++)
				gizmos2d.Line(corners[i], corners[(i + 1) % 4], color);
		}
	}

	// Hues far apart for ids that follow each other.
	private static Color ColorOf(ulong entity)
	{
		var hue = (uint)entity * 2654435769 / (float)uint.MaxValue * 6;
		return Color.Srgb(Math.Clamp(MathF.Abs(hue - 3) - 1, 0, 1), Math.Clamp(2 - MathF.Abs(hue - 2), 0, 1), Math.Clamp(2 - MathF.Abs(hue - 4), 0, 1));
	}
}
