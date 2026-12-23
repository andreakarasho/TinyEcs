using System.Numerics;

namespace TinyEcs.Bevy.Audio;

/// <summary>
/// Component: the ears that hear sounds with <see cref="PlaybackSettings.Spatial"/>, on a camera or a player. It gets a <see cref="Transform"/> when it has none.
/// Without any, the ears are where those of a default one at the origin are.
/// </summary>
public struct SpatialListener
{
	/// <summary>Where the left ear is, seen from the entity.</summary>
	public Vector3 LeftEarOffset;
	/// <summary>Where the right ear is, seen from the entity.</summary>
	public Vector3 RightEarOffset;

	/// <summary>Ears that are 4 apart.</summary>
	public SpatialListener() : this(4)
	{
	}

	/// <summary>Ears on the x axis, as far apart as <paramref name="gap"/>.</summary>
	public SpatialListener(float gap)
	{
		LeftEarOffset = new(gap / -2, 0, 0);
		RightEarOffset = new(gap / 2, 0, 0);
	}
}

/// <summary>What the places of sounds and ears are multiplied by, to fit the units of your world: at a distance of up to 1 a sound is at full volume.</summary>
/// <param name="Value">For each axis.</param>
public readonly record struct SpatialScale(Vector3 Value)
{
	/// <summary>The same for all axes.</summary>
	public static SpatialScale New(float scale) => new(new Vector3(scale));

	/// <summary>For x and y; z does not count.</summary>
	public static SpatialScale New2d(float scale) => new(new Vector3(scale, scale, 0));
}

/// <summary>Resource: the scale of every sound that has none in its <see cref="PlaybackSettings.SpatialScale"/>.</summary>
/// <param name="scale">1 by default.</param>
public struct DefaultSpatialScale(SpatialScale scale)
{
	/// <summary>It counts at once, also for sounds that play.</summary>
	public SpatialScale Scale = scale;
}

internal static class Spatial
{
	/// <summary>What each ear gets of a sound: less with the square of the distance, and besides that down to half for the ear on the far side.</summary>
	public static EarGains Gains(Vector3 emitter, Vector3 left, Vector3 right)
	{
		var toLeft = Vector3.Distance(emitter, left);
		var toRight = Vector3.Distance(emitter, right);
		var gap = Vector3.Distance(left, right);
		return new(Gain(toLeft, toRight, gap), Gain(toRight, toLeft, gap));
	}

	private static float Gain(float distance, float other, float gap)
	{
		var side = gap == 0 ? 0 : (other - distance) / gap;
		var gain = MathF.Min(1, 1 / (distance * distance)) * MathF.Min(1, (side + 1) / 4 + 0.5f);
		return float.IsFinite(gain) ? Math.Clamp(gain, 0, 1) : 0;
	}
}
