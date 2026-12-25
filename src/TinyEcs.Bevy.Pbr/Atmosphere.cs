using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component: the air around a planet. Cameras with <see cref="AtmosphereSettings"/> see it as the sky, and what is far away through it; and it takes from the light of each <see cref="DirectionalLight"/>, so that a low sun is
/// red. The middle of the planet is where the <see cref="Transform"/> is, whose scale says how many units a metre has; without one the origin of the world is on the ground. There is one in a world.
/// </summary>
public struct Atmosphere
{
	/// <summary>Of the planet, in metres: 6,360,000.</summary>
	public float InnerRadius;
	/// <summary>To where the air ends, in metres: 6,460,000.</summary>
	public float OuterRadius;
	/// <summary>How much of red, green and blue the ground sends back, which lights the air too and is seen where nothing else is: 0.3.</summary>
	public Vector3 GroundAlbedo;
	/// <summary>What is in the air. None: that of <see cref="ScatteringMedium.Earth"/>.</summary>
	public Handle<ScatteringMedium> Medium;

	/// <summary>That of the earth.</summary>
	public Atmosphere() => (InnerRadius, OuterRadius, GroundAlbedo) = (6_360_000, 6_460_000, new(0.3f));

	/// <summary>As large as that of the earth.</summary>
	public static Atmosphere Earth(Handle<ScatteringMedium> medium = default) => new() { Medium = medium };

	/// <summary>As large as that of Mars.</summary>
	public static Atmosphere Mars(Handle<ScatteringMedium> medium) => new() { InnerRadius = 3_389_500, OuterRadius = 3_509_500, GroundAlbedo = new(0.1f), Medium = medium };
}

/// <summary>Component of a <see cref="Camera3d"/> with a perspective: it sees the <see cref="Atmosphere"/>. Best with <see cref="Hdr"/>, a <see cref="Bloom"/> and an <see cref="Exposure"/> of about 13 for a day.</summary>
public struct AtmosphereSettings
{
	/// <summary>How often the light is looked up on the way to the end of the air: 16, at most 256.</summary>
	public int SkyViewLutSamples;
	/// <summary>The same between the camera and what it sees: 10, at most 256.</summary>
	public int AerialViewLutSamples;
	/// <summary>How far away, in metres, the light between is known: 32,000. What is farther away has no more of it.</summary>
	public float AerialViewLutMaxDistance;

	/// <summary>The values of Bevy.</summary>
	public AtmosphereSettings() => (SkyViewLutSamples, AerialViewLutSamples, AerialViewLutMaxDistance) = (16, 10, 32_000);

	internal readonly bool IsOn => SkyViewLutSamples > 0 && AerialViewLutSamples > 0 && AerialViewLutMaxDistance is > 0 and < float.PositiveInfinity;
}

/// <summary>
/// Component of a <see cref="Camera3d"/> or a <see cref="LightProbe"/>: the light of the <see cref="Atmosphere"/> from all around, as a <see cref="GeneratedEnvironmentMapLight"/> has that of a picture. It is made anew when a sun has moved
/// by a quarter of a degree. All of them have the light at the place of one of the cameras.
/// </summary>
public struct AtmosphereEnvironmentMapLight
{
	/// <summary>1: as bright as the sky is.</summary>
	public float Intensity;

	/// <summary>As bright as the sky is.</summary>
	public AtmosphereEnvironmentMapLight() => Intensity = 1;
}

/// <summary>Component of a <see cref="DirectionalLight"/>: how it looks in the sky of an <see cref="Atmosphere"/>. Without one a light looks as <see cref="Earth"/>.</summary>
public struct SunDisk
{
	/// <summary>From edge to edge, in radians: 0.0093.</summary>
	public float AngularSize;
	/// <summary>1: as bright as it has to be for the light it gives. 0 for none.</summary>
	public float Intensity;

	/// <summary>The sun as the earth sees it.</summary>
	public SunDisk() => (AngularSize, Intensity) = (0.00930842f, 1);

	/// <summary>The sun as the earth sees it.</summary>
	public static SunDisk Earth => new();
	/// <summary>The sun as Mars sees it.</summary>
	public static SunDisk Mars => new() { AngularSize = 0.00615f };
	/// <summary>None.</summary>
	public static SunDisk Off => default;
}

/// <summary>Asset: what the air of an <see cref="Atmosphere"/> is made of. Another one is needed for a change of its terms.</summary>
/// <param name="Terms">At most 8. They add up.</param>
public sealed record ScatteringMedium(params ScatteringTerm[] Terms)
{
	/// <summary>That of the earth: small molecules, which make the sky blue, dust and drops, which glow around the sun, and ozone.</summary>
	/// <remarks>The numbers are those of "A Scalable and Production Ready Sky and Atmosphere Rendering Technique" by Hillaire, as in Bevy.</remarks>
	public static ScatteringMedium Earth => new(
		new ScatteringTerm { Scattering = new(5.802e-6f, 13.558e-6f, 33.1e-6f), Falloff = Falloff.Exponential(8 / 60f), Phase = PhaseFunction.Rayleigh },
		new ScatteringTerm { Absorption = new(3.996e-6f), Scattering = new(0.444e-6f), Falloff = Falloff.Exponential(1.2f / 60), Phase = PhaseFunction.Mie(0.8f) },
		new ScatteringTerm { Absorption = new(0.65e-6f, 1.881e-6f, 0.085e-6f), Falloff = Falloff.Tent(0.75f, 0.3f) });

	/// <summary>The same with so many times as much of all.</summary>
	public ScatteringMedium WithDensityMultiplier(float multiplier)
		=> new([.. Terms.Select(term => term with { Absorption = term.Absorption * multiplier, Scattering = term.Scattering * multiplier })]);
}

/// <summary>One thing that is in the air.</summary>
public struct ScatteringTerm
{
	/// <summary>How much of red, green and blue it swallows, per metre, where it is thickest.</summary>
	public Vector3 Absorption;
	/// <summary>How much it sends elsewhere, per metre, where it is thickest.</summary>
	public Vector3 Scattering;
	/// <summary>How thick it is at which height: <see cref="Pbr.Falloff.Linear"/>.</summary>
	public Falloff Falloff;
	/// <summary>Where it sends the light: to all sides alike.</summary>
	public PhaseFunction Phase;

	/// <summary>Whether the shader makes numbers of it, in air of a thickness.</summary>
	internal readonly bool IsRight(float thickness)
	{
		// Of more than that nothing is left after a few steps, and the formulas have no digits left.
		var most = 1e6f / thickness;
		return IsWithin(Absorption, most) && IsWithin(Scattering, most) && Falloff.IsRight && Phase.IsRight;
	}

	internal static bool IsWithin(Vector3 value, float most) => value.X >= 0 && value.Y >= 0 && value.Z >= 0 && value.X <= most && value.Y <= most && value.Z <= most;
}

/// <summary>How thick something in the air is, from 1 on the ground to where the air ends.</summary>
public readonly record struct Falloff
{
	internal enum Mode : byte { Linear, Exponential, Tent }

	internal Mode Kind { get; init; }
	internal float A { get; init; }
	internal float B { get; init; }
	internal bool IsRight => Kind switch { Mode.Exponential => A is >= 1e-4f and <= 1000, Mode.Tent => float.IsFinite(A) && B is >= 1e-4f and < float.PositiveInfinity, _ => true };

	/// <summary>Straight down to none.</summary>
	public static Falloff Linear => default;
	/// <summary>Each step up leaves the same share, and at the end there is none.</summary>
	/// <param name="scale">How far up, of all the air, a third of it is left: 0.0001 to 1000.</param>
	public static Falloff Exponential(float scale) => new() { Kind = Mode.Exponential, A = scale };
	/// <summary>Thickest at one height.</summary>
	/// <param name="center">Which one: 0 the end of the air and 1 the ground, as in Bevy.</param>
	/// <param name="width">Of all of it: 0.0001 or more.</param>
	public static Falloff Tent(float center, float width) => new() { Kind = Mode.Tent, A = center, B = width };
}

/// <summary>To which side something in the air sends the light that meets it.</summary>
public readonly record struct PhaseFunction
{
	internal enum Mode : byte { Isotropic, Rayleigh, Mie }

	internal Mode Kind { get; init; }
	internal float Asymmetry { get; init; }
	internal bool IsRight => Kind != Mode.Mie || Asymmetry is >= -0.999f and <= 0.999f;

	/// <summary>To all sides alike.</summary>
	public static PhaseFunction Isotropic => default;
	/// <summary>As much ahead as back, and less to the side: what is much smaller than a wave of light.</summary>
	public static PhaseFunction Rayleigh => new() { Kind = Mode.Rayleigh };
	/// <summary>Most of it ahead: dust and drops.</summary>
	/// <param name="asymmetry">From -0.999, nearly all back, to 0.999, nearly all ahead.</param>
	public static PhaseFunction Mie(float asymmetry) => new() { Kind = Mode.Mie, Asymmetry = asymmetry };
}
