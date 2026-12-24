using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>How the blurred pictures of <see cref="Bloom"/> come together.</summary>
public enum BloomCompositeMode : byte
{
	/// <summary>Light is moved, not made: the picture stays as bright as it was.</summary>
	EnergyConserving,
	/// <summary>The glow is added to the picture. For a <see cref="BloomPrefilter"/>.</summary>
	Additive,
}

/// <summary>Leaves out of the glow what is not bright, as games of around 2000 did. Best with <see cref="BloomCompositeMode.Additive"/>.</summary>
public struct BloomPrefilter
{
	/// <summary>What is darker than this, by the strongest of red, green and blue in linear light, does not glow. 0 for no limit.</summary>
	public float Threshold;
	/// <summary>From 0, a sharp limit, to 1, a soft one.</summary>
	public float ThresholdSoftness;
}

/// <summary>
/// Component of a camera, 2D or 3D: what is very bright glows, as in a lens or an eye. It brings <see cref="Hdr"/>, without which there is no glow.
/// To make one thing glow more, make it brighter, as with <see cref="Color"/> or <c>StandardMaterial.Emissive</c> above 1. With a number that is not finite there is no glow.
/// </summary>
public struct Bloom
{
	/// <summary>How much of the light is scattered: 0 for no glow, at most 1 with <see cref="BloomCompositeMode.EnergyConserving"/>.</summary>
	public float Intensity;
	/// <summary>How much more of it is scattered far, 0 to 1.</summary>
	public float LowFrequencyBoost;
	/// <summary>How soon that begins: 0 evenly with the distance, 1 at once.</summary>
	public float LowFrequencyBoostCurvature;
	/// <summary>How far light is scattered: 0 not at all, 1 across the picture.</summary>
	public float HighPassFrequency;
	/// <summary>Leaves out what is not bright; by default nothing.</summary>
	public BloomPrefilter Prefilter;
	/// <summary>Whether the glow is added.</summary>
	public BloomCompositeMode CompositeMode;
	/// <summary>Height in pixels of the largest blurred picture, at least 8. More is finer and slower, and reaches as far.</summary>
	public int MaxMipDimension;
	/// <summary>How far the glow is stretched to the sides, and up and down. A large one may need a larger <see cref="MaxMipDimension"/>.</summary>
	public Vector2 Scale;

	/// <summary><see cref="Natural"/>.</summary>
	public Bloom()
	{
		(Intensity, LowFrequencyBoost, LowFrequencyBoostCurvature, HighPassFrequency) = (0.15f, 0.7f, 0.95f, 1);
		(MaxMipDimension, Scale) = (512, Vector2.One);
	}

	/// <summary>The default: a soft glow that makes no light.</summary>
	public static Bloom Natural => new();

	/// <summary>Stretched to the sides, as by the lenses of wide films.</summary>
	public static Bloom Anamorphic => new() { MaxMipDimension = 1024, Scale = new(4, 1) };

	/// <summary>Only what is bright glows, and the glow is added.</summary>
	public static Bloom OldSchool => new() { Intensity = 0.05f, Prefilter = new() { Threshold = 0.6f, ThresholdSoftness = 0.2f }, CompositeMode = BloomCompositeMode.Additive };

	/// <summary>Blurs the whole picture.</summary>
	public static Bloom ScreenBlur => new() { Intensity = 1, LowFrequencyBoost = 0, LowFrequencyBoostCurvature = 0, HighPassFrequency = 1 / 3f };
}
