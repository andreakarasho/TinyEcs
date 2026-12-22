using System.Numerics;

namespace TinyEcs.Bevy.Audio;

/// <summary>What the places of sounds and ears are multiplied by, to fit the units of your world: at a distance of up to 1 a sound is at full volume.</summary>
/// <param name="Value">For each axis.</param>
public readonly record struct SpatialScale(Vector3 Value)
{
	/// <summary>The same for all axes.</summary>
	public static SpatialScale New(float scale) => new(new Vector3(scale));

	/// <summary>For x and y; z does not count.</summary>
	public static SpatialScale New2d(float scale) => new(new Vector3(scale, scale, 0));
}
