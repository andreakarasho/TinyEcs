using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: fog, which hides more of a thing the farther away it is. It is for every <see cref="StandardMaterial"/> with
/// <see cref="StandardMaterial.FogEnabled"/>, unlit ones too, and for materials of your own that fill in where they are. The <see cref="Skybox"/> and the clear colour have none: give
/// them the colour of the fog, or one that goes with it. The camera's <see cref="Tonemapping"/> changes the fog as it changes the scene.
/// </summary>
public struct DistanceFog
{
	/// <summary>White. With less alpha there is less of the fog at every distance.</summary>
	public Color Color;
	/// <summary>
	/// What each <see cref="DirectionalLight"/> adds to the colour where the camera looks towards it, times its alpha: transparent, which is nothing. What is in the shadow of that light
	/// gets none of it, and that is also the side of a thing that faces away from it.
	/// </summary>
	public Color DirectionalLightColor;
	/// <summary>How narrow the glow around such a light is: 8. The higher, the narrower. Below 0, or not finite, there is no glow.</summary>
	public float DirectionalLightExponent;
	/// <summary>How the fog grows with the distance: <see cref="FogFalloff.Linear"/> from 0 to 100 metres.</summary>
	public FogFalloff Falloff;

	/// <summary>White fog that hides everything from 100 metres on.</summary>
	public DistanceFog() => (Color, DirectionalLightExponent, Falloff) = (Color.White, 8, FogFalloff.Linear(0, 100));
}

internal enum FogFalloffKind : byte { Linear, Exponential, ExponentialSquared, Atmospheric }

/// <summary>How a <see cref="DistanceFog"/> grows with the distance from the camera. With a density below 0, or a number that is not finite, there is no fog.</summary>
public struct FogFalloff
{
	internal FogFalloffKind Kind;
	/// <summary>Start and end, or the density three times, or the extinction; then the inscattering.</summary>
	internal Vector3 A, B;

	/// <summary>None up to a distance, and all from another one on, in metres.</summary>
	public static FogFalloff Linear(float start, float end) => new() { A = new(start, end, 0) };

	/// <summary>As thick everywhere: each metre hides the same share of what is left to see.</summary>
	/// <param name="density">Per metre: at a distance of 1 / density about 63% is hidden.</param>
	public static FogFalloff Exponential(float density) => new() { Kind = FogFalloffKind.Exponential, A = new(density) };

	/// <summary>As <see cref="Exponential"/>, with less of it near the camera and more of it far away.</summary>
	/// <param name="density">Per metre: at a distance of 1 / density about 63% is hidden.</param>
	public static FogFalloff ExponentialSquared(float density) => new() { Kind = FogFalloffKind.ExponentialSquared, A = new(density) };

	/// <summary>As air: red, green and blue each by themselves, and what is hidden apart from what the fog adds.</summary>
	/// <param name="extinction">Per metre, how much of a thing's own light is lost.</param>
	/// <param name="inscattering">Per metre, how much of the fog's colour is added.</param>
	public static FogFalloff Atmospheric(Vector3 extinction, Vector3 inscattering) => new() { Kind = FogFalloffKind.Atmospheric, A = extinction, B = inscattering };

	/// <summary>An <see cref="Exponential"/> fog that one can see so far in.</summary>
	/// <param name="visibility">In metres, above 0.</param>
	/// <param name="contrast">What is still to be seen of a thing at that distance.</param>
	public static FogFalloff FromVisibility(float visibility, float contrast = 0.05f) => Exponential(Koschmieder(visibility, contrast));

	/// <summary>An <see cref="ExponentialSquared"/> fog that one can see so far in.</summary>
	/// <inheritdoc cref="FromVisibility"/>
	public static FogFalloff FromVisibilitySquared(float visibility, float contrast = 0.05f) => ExponentialSquared(MathF.Sqrt(Koschmieder(visibility, contrast) / visibility));

	/// <summary>An <see cref="Atmospheric"/> fog that one can see so far in, of one colour: what is far away keeps it, and gets it.</summary>
	/// <inheritdoc cref="FromVisibilityColors"/>
	public static FogFalloff FromVisibilityColor(float visibility, Color color, float contrast = 0.05f) => FromVisibilityColors(visibility, color, color, contrast);

	/// <summary>An <see cref="Atmospheric"/> fog that one can see so far in.</summary>
	/// <param name="visibility">In metres, above 0.</param>
	/// <param name="extinction">The colour that things keep when they are far away. White or transparent hides nothing.</param>
	/// <param name="inscattering">The colour that is added. Black or transparent adds nothing.</param>
	/// <param name="contrast">What is still to be seen of a thing at that distance.</param>
	public static FogFalloff FromVisibilityColors(float visibility, Color extinction, Color inscattering, float contrast = 0.05f)
	{
		var density = Koschmieder(visibility, contrast);
		var (taken, given) = (extinction.ToLinear(), inscattering.ToLinear());
		return Atmospheric(Power(Vector3.One - taken.AsVector3()) * (density * MathF.Pow(taken.W, MathF.E)), Power(given.AsVector3()) * (density * MathF.Pow(given.W, MathF.E)));

		// As Bevy bends them, so that the colours look as they are given.
		static Vector3 Power(Vector3 v) => new(MathF.Pow(v.X, MathF.E), MathF.Pow(v.Y, MathF.E), MathF.Pow(v.Z, MathF.E));
	}

	// How thick fog is that leaves so much contrast at a distance.
	private static float Koschmieder(float visibility, float contrast) => -MathF.Log(contrast) / visibility;
}

/// <summary>A <see cref="DistanceFog"/> as the shader has it, in <c>Lights</c>.</summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal struct FogUniform
{
	public Vector4 Color;
	public Vector3 SunColor;
	public float SunExponent;
	public Vector3 Extinction;
	/// <summary>0: there is no fog.</summary>
	public uint Mode;
	public Vector3 Inscattering;

	public static FogUniform Of(in DistanceFog fog)
	{
		var (kind, a, b) = (fog.Falloff.Kind, fog.Falloff.A, fog.Falloff.B);
		var (color, sun) = (fog.Color.ToLinear(), fog.DirectionalLightColor.ToLinear());
		var sunColor = sun.AsVector3() * MathF.Max(sun.W, 0);
		var isLinear = kind == FogFalloffKind.Linear;
		if (!ExtractedLight.IsFinite(a + b) || !float.IsFinite(Vector4.Dot(color, Vector4.One)) || !isLinear && !Vector3.GreaterThanOrEqualAll(Vector3.Min(a, b), Vector3.Zero))
			return default;
		color.W = Math.Clamp(color.W, 0, 1);
		// The start, and one over the length. Where that is 0 the fog is a wall: none before it, all behind.
		if (isLinear)
			a = new(a.X, Math.Clamp(1 / (a.Y - a.X), -1e30f, 1e30f), 0);
		return new()
		{
			Color = color,
			SunColor = fog.DirectionalLightExponent is >= 0 and < float.PositiveInfinity && ExtractedLight.IsFinite(sunColor) ? sunColor : default,
			SunExponent = fog.DirectionalLightExponent,
			Extinction = a,
			Mode = kind switch { FogFalloffKind.Linear => 1u, FogFalloffKind.ExponentialSquared => 3, _ => 2 },
			Inscattering = kind == FogFalloffKind.Atmospheric ? b : a,
		};
	}
}
