using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Component of a <see cref="Camera3d"/>: smears what moves across the picture, as a film does. With a number that is not finite, or 0 or less, it does nothing.</summary>
public struct MotionBlur
{
	/// <summary>For how much of the time between two pictures the shutter is open: 0.5, as a film has it. 1 smears a thing over all of its way.</summary>
	public float ShutterAngle;
	/// <summary>Places that are read on each side of a pixel: 1. More make a long smear smoother.</summary>
	public int Samples;

	/// <summary>The values of Bevy.</summary>
	public MotionBlur() => (ShutterAngle, Samples) = (0.5f, 1);

	internal readonly bool IsOn => ShutterAngle is > 0 and < float.PositiveInfinity && Samples > 0;
}
