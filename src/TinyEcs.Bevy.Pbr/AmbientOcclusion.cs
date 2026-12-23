using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: dims ambient light, and that of a <see cref="GeneratedEnvironmentMapLight"/>, where things are close to each other, as in corners and under
/// what stands on the ground. Lamps and suns are not dimmed. It needs <see cref="Msaa.Off"/>, and is left out otherwise, which is reported. With a number that is not finite, or
/// 0 or less, it does nothing.
/// </summary>
public struct ScreenSpaceAmbientOcclusion
{
	/// <summary>How much work it is: <see cref="ScreenSpaceAmbientOcclusionQualityLevel.High"/>.</summary>
	public ScreenSpaceAmbientOcclusionQualityLevel QualityLevel;
	/// <summary>How far away something may be to dim a place, in metres: 0.7285.</summary>
	public float Radius;
	/// <summary>How thick things are taken to be, in metres, as only their fronts are known: 0.25. Too much makes dark rims around thin things.</summary>
	public float ConstantObjectThickness;

	/// <summary>The values of Bevy.</summary>
	public ScreenSpaceAmbientOcclusion() => (Radius, ConstantObjectThickness) = (0.5f * 1.457f, 0.25f);

	internal readonly bool IsOn => QualityLevel is { Slices: > 0, Samples: > 0 } && Radius is > 0 and < float.PositiveInfinity && ConstantObjectThickness is > 0 and < float.PositiveInfinity;
}

/// <summary>How many places around a pixel <see cref="ScreenSpaceAmbientOcclusion"/> looks at. The default is <see cref="High"/>.</summary>
public struct ScreenSpaceAmbientOcclusionQualityLevel
{
	private readonly bool _isGiven;
	private readonly int _slices, _samples;

	private ScreenSpaceAmbientOcclusionQualityLevel(int slices, int samples) => (_isGiven, _slices, _samples) = (true, slices, samples);

	/// <summary>1 slice, 2 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Low => new(1, 2);

	/// <summary>2 slices, 2 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Medium => new(2, 2);

	/// <summary>3 slices, 3 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel High => default;

	/// <summary>9 slices, 3 samples on each side.</summary>
	public static ScreenSpaceAmbientOcclusionQualityLevel Ultra => new(9, 3);

	/// <summary>One of your own.</summary>
	/// <param name="sliceCount">Directions through the pixel: 1 to 32. More counts as 32, and with less there is no occlusion.</param>
	/// <param name="samplesPerSliceSide">Places along each, on both sides: 1 to 16, likewise.</param>
	public static ScreenSpaceAmbientOcclusionQualityLevel Custom(int sliceCount, int samplesPerSliceSide) => new(Math.Min(sliceCount, 32), Math.Min(samplesPerSliceSide, 16));

	internal readonly int Slices => _isGiven ? _slices : 3;
	internal readonly int Samples => _isGiven ? _samples : 3;
}
