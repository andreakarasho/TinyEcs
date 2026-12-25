using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a box in the world, inside which other surroundings light and are mirrored than those of the camera: those of its <see cref="GeneratedEnvironmentMapLight"/> or
/// <see cref="EnvironmentMapLight"/>, or the light of its <see cref="IrradianceVolume"/>. The box is a cube of 1 around the origin, which its <see cref="Transform"/> moves, turns and scales.
/// Without one of these it does nothing. Each camera takes the nearest 8 of either kind that it sees.
/// </summary>
public struct LightProbe
{
	/// <summary>
	/// Over which part of the box, along each of its axes, it fades to nothing towards its sides: 0 for not at all, 0.5 for all the way from the middle. Where several overlap they are mixed by it, and
	/// where they add up to less than one the surroundings of the camera fill the rest.
	/// </summary>
	public Vector3 Falloff;
}

/// <summary>
/// Component of a <see cref="Camera3d"/>, or of a <see cref="LightProbe"/>: light from all directions, as <see cref="GeneratedEnvironmentMapLight"/>, with the diffuse part ready in an image of its own.
/// Beside a <see cref="GeneratedEnvironmentMapLight"/> it does nothing.
/// </summary>
public struct EnvironmentMapLight
{
	/// <summary>A cube: the light that a surface gets which faces a direction. <c>default</c> for what the GPU makes from <see cref="SpecularMap"/>.</summary>
	public Handle<Image> DiffuseMap;
	/// <summary>A cube: what a smooth surface mirrors. What rougher ones do the GPU makes from it: in Bevy it has to be in the smaller levels of the image.</summary>
	public Handle<Image> SpecularMap;
	/// <summary>As <see cref="GeneratedEnvironmentMapLight.Intensity"/>: 1000. In Bevy 0, of which nothing is seen.</summary>
	public float Intensity;
	/// <summary>As <see cref="GeneratedEnvironmentMapLight.Rotation"/>.</summary>
	public Quaternion Rotation;

	/// <summary>Light without images yet.</summary>
	public EnvironmentMapLight() => (Intensity, Rotation) = (1000, Quaternion.Identity);
}

/// <summary>How a <see cref="ParallaxCorrection"/> knows where the walls are.</summary>
public enum ParallaxCorrectionMode : byte
{
	/// <summary>They are the sides of the box of the <see cref="LightProbe"/>.</summary>
	Auto,
	/// <summary>There are none: everything is far away.</summary>
	None,
	/// <summary>They are at <see cref="ParallaxCorrection.Bounds"/>.</summary>
	Custom,
}

/// <summary>
/// Component of a <see cref="LightProbe"/> with an environment map: where the walls are that the map shows. A mirror in a room shows the wall that is there, not one that moves along with who looks. Without it, it is <see cref="Auto"/>.
/// </summary>
public struct ParallaxCorrection
{
	/// <summary>Where the walls are.</summary>
	public ParallaxCorrectionMode Mode;
	/// <summary>Of <see cref="ParallaxCorrectionMode.Custom"/>: how far the walls are from the middle, in the space of the box, where its own sides are at 0.5.</summary>
	public Vector3 Bounds;

	/// <summary>The walls are the sides of the box.</summary>
	public static ParallaxCorrection Auto => default;

	/// <summary>There are no walls: for a map of what is far away.</summary>
	public static ParallaxCorrection None => new() { Mode = ParallaxCorrectionMode.None };

	/// <summary>The walls are elsewhere than the sides of the box: for one that has to be larger than the room, so that it does not fade inside.</summary>
	/// <param name="bounds">How far they are from the middle, in the space of the box, where its own sides are at 0.5.</param>
	public static ParallaxCorrection Custom(Vector3 bounds) => new() { Mode = ParallaxCorrectionMode.Custom, Bounds = bounds };
}

/// <summary>
/// Component of a <see cref="LightProbe"/>, which it brings: the diffuse light in its box, baked beforehand at the points of a grid, from six directions at each. It takes the place of the diffuse light of
/// environment maps there. What moves through it is lit as the place is; what stands still is better off with a <see cref="Lightmap"/>.
/// </summary>
public struct IrradianceVolume
{
	/// <summary>
	/// The light, in the layout of Bevy, whose three-dimensional texture is here an <see cref="Image"/> with <see cref="Image.ArrayLayers"/>: for a grid of X by Y by Z points it is X wide, 2 Y high and has
	/// 3 Z layers. The layers are Z of light along the x axis, then Z along y and Z along z; in each, the upper Y rows are for what faces the positive way along that axis, and the lower ones for the negative.
	/// </summary>
	public Handle<Image> Voxels;
	/// <summary>How bright white is, in the unit of the lights: 1000. In Bevy 0, of which nothing is seen. Below 0, or not finite, there is no such light.</summary>
	public float Intensity;

	/// <summary>Light without an image yet.</summary>
	public IrradianceVolume() => Intensity = 1000;
}
