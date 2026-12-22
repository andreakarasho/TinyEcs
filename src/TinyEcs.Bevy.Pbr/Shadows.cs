using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="DirectionalLight"/>, which brings it: how the view of a camera is cut, by distance, into up to four parts, each
/// with a shadow map of its own, so that near shadows are finer than far ones. <see cref="CascadeShadowConfigBuilder"/> makes it.
/// </summary>
public struct CascadeShadowConfig
{
	/// <summary>Where each part ends, in metres from the camera, the nearest first. Past the last one there is no shadow. More than four do not count.</summary>
	public float[] Bounds;
	/// <summary>How much of each part the next one covers too, 0 to 1: there the one goes over into the other.</summary>
	public float OverlapProportion;
	/// <summary>Where the first part begins. What is nearer has no shadow of its own there.</summary>
	public float MinimumDistance;

	/// <summary>That of a <see cref="CascadeShadowConfigBuilder"/> with its defaults.</summary>
	public CascadeShadowConfig() => this = new CascadeShadowConfigBuilder().Build();
}

/// <summary>Makes a <see cref="CascadeShadowConfig"/>, each part so many times as long as the one before it.</summary>
public struct CascadeShadowConfigBuilder
{
	/// <summary>How many parts there are, 1 to 4: 4. Each is a shadow map to draw.</summary>
	public int NumCascades;
	/// <summary>Where shadows begin and end, in metres from the camera: 0.1 and 150.</summary>
	public float MinimumDistance, MaximumDistance;
	/// <summary>Where the first part ends, when there is another: 10.</summary>
	public float FirstCascadeFarBound;
	/// <summary>As <see cref="CascadeShadowConfig.OverlapProportion"/>: 0.2.</summary>
	public float OverlapProportion;

	/// <summary>The defaults of Bevy.</summary>
	public CascadeShadowConfigBuilder()
	{
		NumCascades = 4;
		MinimumDistance = 0.1f;
		MaximumDistance = 150;
		FirstCascadeFarBound = 10;
		OverlapProportion = 0.2f;
	}

	/// <summary>Makes the component.</summary>
	/// <exception cref="ArgumentOutOfRangeException">A value makes no sense, such as a distance that is not beyond the one before it.</exception>
	public readonly CascadeShadowConfig Build()
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(NumCascades, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(NumCascades, Cascade.Max);
		Check(MinimumDistance >= 0, MinimumDistance, nameof(MinimumDistance));
		Check(MaximumDistance > MinimumDistance && float.IsFinite(MaximumDistance), MaximumDistance, nameof(MaximumDistance));
		Check(NumCascades == 1 || FirstCascadeFarBound > MinimumDistance && FirstCascadeFarBound < MaximumDistance, FirstCascadeFarBound, nameof(FirstCascadeFarBound));
		Check(OverlapProportion is >= 0 and < 1, OverlapProportion, nameof(OverlapProportion));

		var bounds = new float[NumCascades];
		for (var i = 0; i < NumCascades - 1; i++)
			bounds[i] = FirstCascadeFarBound * MathF.Pow(MaximumDistance / FirstCascadeFarBound, i / (NumCascades - 1f));
		bounds[^1] = MaximumDistance;
		// Not `new()`: that calls this.
		return default(CascadeShadowConfig) with { Bounds = bounds, OverlapProportion = OverlapProportion, MinimumDistance = MinimumDistance };

		static void Check(bool isGood, float value, string name)
		{
			if (!isGood)
				throw new ArgumentOutOfRangeException(name, value, "It makes no cascades with the other values.");
		}
	}
}

/// <summary>Resource: how fine the shadow maps of directional lights are, and of spot lights too.</summary>
public sealed class DirectionalLightShadowMap
{
	/// <summary>
	/// Width and height of each map in pixels: 2048. A larger one has sharper shadows, and takes four bytes per pixel: a directional light has up
	/// to four maps, a spot light one. One that the GPU cannot have is reported, and these lights cast no shadows.
	/// </summary>
	public int Size = 2048;
}

/// <summary>Resource: how fine the shadow maps of point lights are.</summary>
public sealed class PointLightShadowMap
{
	/// <summary>
	/// Width and height of each map in pixels: 1024. A point light has six, one for each direction, which take 24 MB together. One that the GPU cannot have is
	/// reported, and point lights cast no shadows.
	/// </summary>
	public int Size = 1024;
}

/// <summary>Component: a <see cref="Mesh3d"/> with it casts no shadow.</summary>
public struct NotShadowCaster;

/// <summary>Component: no shadow falls on a <see cref="Mesh3d"/> with it.</summary>
public struct NotShadowReceiver;

/// <summary>Component of a <see cref="Camera3d"/>, which brings it: how it smooths the edges of shadows.</summary>
public enum ShadowFilteringMethod : byte
{
	/// <summary>Over a few pixels of the shadow map: soft edges.</summary>
	Gaussian,
	/// <summary>Over the nearest four, which costs less: edges that show those pixels.</summary>
	Hardware2x2,
}
