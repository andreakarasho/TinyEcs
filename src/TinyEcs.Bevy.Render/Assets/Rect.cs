using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>An axis-aligned rectangle.</summary>
public record struct Rect
{
	/// <summary>Corners.</summary>
	public Vector2 Min, Max;

	/// <summary>Width and height.</summary>
	public readonly Vector2 Size => Max - Min;
}
