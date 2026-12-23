using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What a point out of focus becomes with a <see cref="DepthOfField"/>.</summary>
public enum DepthOfFieldMode : byte
{
	/// <summary>A soft spot: the faster one.</summary>
	Gaussian,
	/// <summary>A hexagon with sharp edges, as the blades of a lens make it.</summary>
	Bokeh,
}

/// <summary>
/// Component of a <see cref="Camera3d"/> with a perspective: blurs what is nearer or farther away than <see cref="FocalDistance"/>, as a lens does. With a number that is not finite, or 0
/// or less, it does nothing; only <see cref="MaxDepth"/> may be infinite.
/// </summary>
public struct DepthOfField
{
	/// <summary>How the blur looks: <see cref="DepthOfFieldMode.Gaussian"/>.</summary>
	public DepthOfFieldMode Mode;
	/// <summary>How far away what is sharp is, in metres: 10.</summary>
	public float FocalDistance;
	/// <summary>Height of the film, in metres: 0.01866. With the field of view of the camera it says how long the lens is.</summary>
	public float SensorHeight;
	/// <summary>How far the lens is closed: 1. Less blurs more.</summary>
	public float ApertureFStops;
	/// <summary>The widest blur, in pixels: 64. A wider one takes longer.</summary>
	public float MaxCircleOfConfusionDiameter;
	/// <summary>What is farther away, in metres, is blurred as if it were here: infinite. It keeps a sky from being blurred as much as it would be.</summary>
	public float MaxDepth;

	/// <summary>The values of Bevy.</summary>
	public DepthOfField() => (FocalDistance, SensorHeight, ApertureFStops, MaxCircleOfConfusionDiameter, MaxDepth) = (10, 0.01866f, 1, 64, float.PositiveInfinity);

	internal readonly bool IsOn => FocalDistance is > 0 and < float.PositiveInfinity && SensorHeight is > 0 and < float.PositiveInfinity
		&& ApertureFStops is > 0 and < float.PositiveInfinity && MaxCircleOfConfusionDiameter is > 0 and < float.PositiveInfinity && MaxDepth > 0;
}
