using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>Distances from a camera, in metres.</summary>
/// <param name="Start">The nearest one.</param>
/// <param name="End">The first that is not in it any more.</param>
public readonly record struct DistanceRange(float Start, float End);

/// <summary>
/// Component of a <c>Mesh3d</c>: how far away a camera may be for it to be drawn. Of several meshes in one place, each with a range where that of the one before ends, the camera sees a coarser one the
/// farther away it is. It goes for the entity alone, not for its children. Sprites and meshes of 2D have none.
/// </summary>
/// <remarks>
/// The default is nowhere to be seen. The two margins may not overlap: <see cref="StartMargin"/> ends before <see cref="EndMargin"/> starts, or where it does.
/// </remarks>
public record struct VisibilityRange
{
	/// <summary>Where it appears: from <see cref="DistanceRange.Start"/> on some of its pixels are drawn, from <see cref="DistanceRange.End"/> on all.</summary>
	public DistanceRange StartMargin;
	/// <summary>Where it goes: from <see cref="DistanceRange.Start"/> on some of its pixels are left out, from <see cref="DistanceRange.End"/> on all. When the next mesh has this as its
	/// <see cref="StartMargin"/>, each pixel is of one of the two.</summary>
	public DistanceRange EndMargin;
	/// <summary>Whether the distance is that of the middle of its <see cref="Aabb"/>, not that of its origin. The pixels of a margin go by the origin all the same.</summary>
	public bool UseAabb;

	/// <summary>One that appears and goes all at once.</summary>
	public static VisibilityRange Abrupt(float start, float end) => new() { StartMargin = new(start, start), EndMargin = new(end, end) };

	/// <summary>Whether it appears and goes all at once.</summary>
	public readonly bool IsAbrupt => StartMargin.Start == StartMargin.End && EndMargin.Start == EndMargin.End;

	/// <summary>Whether something of it is drawn at a distance.</summary>
	public readonly bool IsVisibleAtAll(float distance) => distance >= StartMargin.Start && distance < EndMargin.End;

	/// <summary>Whether nothing of it is.</summary>
	public readonly bool IsCulled(float distance) => !IsVisibleAtAll(distance);

	/// <summary>Whether a camera at a point is as far away as it has to be.</summary>
	/// <param name="eye">Where the camera is.</param>
	/// <param name="world">Where the entity is.</param>
	/// <param name="box">default without one.</param>
	internal readonly bool IsVisibleFrom(Vector3 eye, in Matrix4x4 world, in Aabb box)
		=> IsVisibleAtAll(Vector3.Distance(eye, UseAabb ? Vector3.Transform(box.Center, world) : world.Translation));
}
