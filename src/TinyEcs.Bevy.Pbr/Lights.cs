using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component: shines from its place in every direction, as a bulb does. It gets a <see cref="Transform"/> and a
/// <see cref="Visibility"/> when it has none; a hidden light is dark. It lights what the cameras see that share a
/// <see cref="RenderLayers"/> layer with it. All point and spot lights that reach into the view of a camera light its picture: with a short
/// <see cref="Range"/>, many of them are cheap.
/// </summary>
public struct PointLight
{
	/// <summary>White.</summary>
	public Color Color;
	/// <summary>In lumens, in all directions together: 1,000,000. A bulb of a home has about 1,000, which is much too dark for the <see cref="Exposure"/> that a camera has by default.</summary>
	public float Intensity;
	/// <summary>How far it reaches, in metres: 20. Its light fades with the distance and ends there.</summary>
	public float Range;
	/// <summary>Of the ball that shines: a larger one has larger highlights. 0, a point.</summary>
	public float Radius;
	/// <summary>Whether what it shines on casts a shadow, for the 8 such lights nearest to a camera. It takes six maps, more than any other light. False.</summary>
	public bool ShadowMapsEnabled;
	/// <summary>Moves shadows away from the light, against stripes on what is lit. 0.08.</summary>
	public float ShadowDepthBias;
	/// <summary>The same along the normal of what is lit, in pixels of the shadow map. 0.6.</summary>
	public float ShadowNormalBias;
	/// <summary>What is nearer to the light than this casts no shadow. 0.1.</summary>
	public float ShadowMapNearZ;

	/// <summary>A strong white light without shadows.</summary>
	public PointLight()
	{
		Color = Color.White;
		Intensity = 1_000_000;
		Range = 20;
		ShadowDepthBias = 0.08f;
		ShadowNormalBias = 0.6f;
		ShadowMapNearZ = 0.1f;
	}
}

/// <summary>
/// Component: shines along its -Z in a cone, as a torch does. For the rest see <see cref="PointLight"/>.
/// </summary>
public struct SpotLight
{
	/// <summary>White.</summary>
	public Color Color;
	/// <summary>In lumens: 1,000,000. As a point light of this strength, but for the cone: a narrower one is not brighter.</summary>
	public float Intensity;
	/// <summary>How far it reaches, in metres: 20.</summary>
	public float Range;
	/// <summary>Of the ball that shines: a larger one has larger highlights. 0, a point.</summary>
	public float Radius;
	/// <summary>From the middle of the cone to its edge, in radians: 45 degrees. More than 90 counts as 90.</summary>
	public float OuterAngle;
	/// <summary>From the middle to where the light begins to fade towards the edge, in radians, at most <see cref="OuterAngle"/>. 0.</summary>
	public float InnerAngle;
	/// <summary>Whether what it shines on casts a shadow, for the 8 such lights nearest to a camera. One is coarse when the cone is very wide. False.</summary>
	public bool ShadowMapsEnabled;
	/// <summary>Moves shadows away from the light, against stripes on what is lit. 0.02.</summary>
	public float ShadowDepthBias;
	/// <summary>The same along the normal of what is lit, in pixels of the shadow map. 1.8.</summary>
	public float ShadowNormalBias;
	/// <summary>What is nearer to the light than this casts no shadow. 0.1.</summary>
	public float ShadowMapNearZ;

	/// <summary>A strong white light in a wide cone, without shadows.</summary>
	public SpotLight()
	{
		Color = Color.White;
		Intensity = 1_000_000;
		Range = 20;
		OuterAngle = MathF.PI / 4;
		ShadowDepthBias = 0.02f;
		ShadowNormalBias = 1.8f;
		ShadowMapNearZ = 0.1f;
	}
}

/// <summary>
/// Component: shines along its -Z from far away, as the sun does: everywhere the same, wherever it is itself. It gets a
/// <see cref="Transform"/> and a <see cref="Visibility"/> when it has none; a hidden light is dark. It lights what the cameras see that share a
/// <see cref="RenderLayers"/> layer with it, 4 of them at most for each camera.
/// </summary>
public struct DirectionalLight
{
	/// <summary>White.</summary>
	public Color Color;
	/// <summary>In lux: 10,000, daylight without direct sun. Direct sun is 100,000, for a camera with an <see cref="Exposure.Ev100"/> of 15.</summary>
	public float Illuminance;
	/// <summary>Whether what it shines on casts a shadow, as far as its <see cref="CascadeShadowConfig"/> says. False.</summary>
	public bool ShadowMapsEnabled;
	/// <summary>Moves shadows away from the light, against stripes on what is lit. 0.02.</summary>
	public float ShadowDepthBias;
	/// <summary>The same along the normal of what is lit, in pixels of the shadow map. 1.8.</summary>
	public float ShadowNormalBias;

	/// <summary>White daylight without shadows.</summary>
	public DirectionalLight()
	{
		Color = Color.White;
		Illuminance = 10_000;
		ShadowDepthBias = 0.02f;
		ShadowNormalBias = 1.8f;
	}
}

/// <summary>Resource: light that comes from everywhere, for cameras without an <see cref="AmbientLight"/>. <see cref="PbrPlugin"/> adds it.</summary>
public sealed class GlobalAmbientLight
{
	/// <summary>White.</summary>
	public Color Color = Color.White;
	/// <summary>In candela per square metre: 80. 0 for none.</summary>
	public float Brightness = 80;
}

/// <summary>Component of a camera: the light from everywhere in its picture, in place of <see cref="GlobalAmbientLight"/>.</summary>
public struct AmbientLight
{
	/// <summary>White.</summary>
	public Color Color;
	/// <summary>In candela per square metre: 80. 0 for none.</summary>
	public float Brightness;

	/// <summary>White, 80.</summary>
	public AmbientLight() => (Color, Brightness) = (Color.White, 80);
}
