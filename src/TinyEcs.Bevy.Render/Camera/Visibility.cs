using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: whether an entity is drawn. It gets an <see cref="InheritedVisibility"/> and a
/// <see cref="ViewVisibility"/> too. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c>
/// is needed.
/// </summary>
public enum Visibility : byte
{
	/// <summary>As its parent; shown when it has none, or one without a <see cref="Visibility"/>.</summary>
	Inherited,
	/// <summary>Not drawn, nor are its children, but for those that are <see cref="Visible"/>.</summary>
	Hidden,
	/// <summary>Drawn, even under a hidden parent.</summary>
	Visible,
}

/// <summary>Whether an entity is shown by its own <see cref="Visibility"/> and its parents'. Computed each frame.</summary>
public struct InheritedVisibility
{
	/// <summary>True when shown.</summary>
	public bool Value;
}

/// <summary>Whether any camera sees the entity this frame. Computed each frame.</summary>
public struct ViewVisibility
{
	/// <summary>True when seen.</summary>
	public bool Value;
}

/// <summary>Keeps an entity drawn when its <see cref="Bounds2d"/> or <see cref="Aabb"/> are out of view.</summary>
public struct NoFrustumCulling;

/// <summary>
/// The rectangle an entity fills, in its own space, for 2D cameras. Out of a camera's view, it is not drawn; an entity
/// with neither this nor an <see cref="Aabb"/> always is.
/// </summary>
public struct Bounds2d
{
	/// <summary>Corners.</summary>
	public Vector2 Min, Max;
}

/// <summary>
/// The sets of <see cref="CameraPlugin"/>, in <see cref="Stage.PostUpdate"/> after
/// <see cref="TransformSystems.Propagate"/>, in this order.
/// </summary>
public static class VisibilitySystems
{
	/// <summary>Computes the matrices and size of every <see cref="Camera"/>.</summary>
	public static readonly SystemSet UpdateCameras = new("visibility:update-cameras");
	/// <summary>For what writes <see cref="Bounds2d"/> or <see cref="Aabb"/>.</summary>
	public static readonly SystemSet CalculateBounds = new("visibility:calculate-bounds");
	/// <summary>Computes every <see cref="InheritedVisibility"/>.</summary>
	public static readonly SystemSet Propagate = new("visibility:propagate");
	/// <summary>Computes every <see cref="ViewVisibility"/>.</summary>
	public static readonly SystemSet Check = new("visibility:check");

	/// <summary>Whether a 2D camera sees an entity that is not hidden.</summary>
	/// <param name="area">The camera's <see cref="Camera.WorldArea"/>.</param>
	/// <param name="cameraLayers">The camera's layers.</param>
	/// <param name="layers">The entity's layers.</param>
	/// <param name="bounds">The entity's bounds; null when it is not to be culled.</param>
	/// <param name="world">The entity's <see cref="GlobalTransform"/>, for the bounds.</param>
	internal static bool Sees(in Rect area, RenderLayers cameraLayers, RenderLayers layers, Bounds2d? bounds, in Matrix4x4 world)
	{
		if (!cameraLayers.Intersects(layers))
			return false;
		if (bounds is not { } local)
			return true;

		var rect = WorldRect(local.Min, local.Max, world);
		return rect.Min.X <= area.Max.X && rect.Max.X >= area.Min.X
			&& rect.Min.Y <= area.Max.Y && rect.Max.Y >= area.Min.Y;
	}

	/// <summary>The rectangle of the world around the corners of a local one.</summary>
	internal static Rect WorldRect(Vector2 min, Vector2 max, in Matrix4x4 world)
	{
		var center = Vector2.Transform((min + max) / 2, world);
		var half = (max - min) / 2;
		var reach = Vector2.Abs(new Vector2(world.M11, world.M12) * half.X) + Vector2.Abs(new Vector2(world.M21, world.M22) * half.Y);
		return new() { Min = center - reach, Max = center + reach };
	}
}
