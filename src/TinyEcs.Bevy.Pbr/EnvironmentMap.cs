using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>, or of a <see cref="LightProbe"/>: light from all directions, as a picture of the surroundings has it. It lights every material that is lit, by its roughness, and metals mirror it.
/// It adds to the ambient light: with it <see cref="GlobalAmbientLight.Brightness"/> is best 0. It casts no shadows, but <see cref="StandardMaterial.OcclusionTexture"/> dims its diffuse part.
/// The GPU filters the image when it is first used and when it changes; cameras with the same image share the result, and it is freed when no active camera uses it.
/// </summary>
public struct GeneratedEnvironmentMapLight
{
	/// <summary>
	/// A cube, as <see cref="Image.PanoramaToCube"/> and <see cref="Image.HemisphericalGradient"/> make it: most often that of the <see cref="Skybox"/>. While it is missing there is no such
	/// light, and for an image that is no cube neither, which is reported.
	/// </summary>
	public Handle<Image> EnvironmentMap;
	/// <summary>How bright white is, in the unit of the lights: 1000, as <see cref="Skybox.Brightness"/>. Below 0, or not finite, there is no such light.</summary>
	public float Intensity;
	/// <summary>Turns the surroundings; none by default. The same as <see cref="Skybox.Rotation"/> turns both alike. One that is not finite, or of length 0, is none.</summary>
	public Quaternion Rotation;

	/// <summary>Light without an image yet.</summary>
	public GeneratedEnvironmentMapLight() => (Intensity, Rotation) = (1000, Quaternion.Identity);
}

/// <summary>An image that was filtered for light.</summary>
/// <param name="Diffuse">A cube: the light that a surface gets which faces a direction, the mean by the cosine.</param>
/// <param name="Specular">A cube: what a surface mirrors, in level 0 with a roughness of 0 and in the last one with 1.</param>
/// <param name="Levels">Of <paramref name="Specular"/>. 0 for no light at all: the shader looks nothing up.</param>
/// <param name="Version">Never one used before: what was bound with another one is out of date.</param>
internal readonly record struct EnvironmentMap(TextureViewId Diffuse, TextureViewId Specular, int Levels, uint Version);
