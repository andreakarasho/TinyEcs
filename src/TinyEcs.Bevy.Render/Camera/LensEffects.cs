using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component of a camera, 2D or 3D: pulls the colours of the picture apart, away from its middle, as a cheap lens does or as a hit in a game is shown. After the <see cref="Bloom"/> and before the
/// <see cref="Tonemapping"/>. It brings <see cref="Hdr"/>, without which it does nothing.
/// </summary>
public record struct ChromaticAberration()
{
	/// <summary>Which colours go how far: an image of one row, from what stays at its place to what goes farthest. Without one, or until it is there, they are red, green and blue.</summary>
	public Handle<Image> ColorLut;
	/// <summary>How far, as a share of the way to the middle: 0.02. With 0 nothing happens.</summary>
	public float Intensity = 0.02f;
	/// <summary>At how many places a pixel looks at most, which is what it costs: 8. Fewer show steps where the way is long.</summary>
	public int MaxSamples = 8;

	internal readonly bool IsOn => Intensity is > 1e-4f and < float.PositiveInfinity && MaxSamples > 0;
}

/// <summary>
/// Component of a camera, 2D or 3D: bends the picture as a wide lens does, or the other way. After the <see cref="Bloom"/> and before the <see cref="ChromaticAberration"/>. It brings <see cref="Hdr"/>,
/// without which it does nothing. What draws over the camera, as the UI does, stays straight.
/// </summary>
public record struct LensDistortion()
{
	/// <summary>How strong: above 0 straight lines bulge outwards, below 0 they bend inwards. 0.5. With 0 nothing happens.</summary>
	public float Intensity = 0.5f;
	/// <summary>How much larger the picture is drawn, above 0: more than 1 cuts off its border, which is stretched where the picture gets smaller. 1.</summary>
	public float Scale = 1;
	/// <summary>How much of it there is across and down: a 0 leaves that direction as it is. (1, 1).</summary>
	public Vector2 Multiplier = Vector2.One;
	/// <summary>What stays at its place: (0, 0) is the upper left corner and (1, 1) the lower right one. (0.5, 0.5).</summary>
	public Vector2 Center = new(0.5f);
	/// <summary>How much more, or less when below 0, it is far from the <see cref="Center"/>. 0.</summary>
	public float EdgeCurvature;

	internal readonly bool IsOn => MathF.Abs(Intensity) is > 1e-4f and < float.PositiveInfinity && Scale is > 0 and < float.PositiveInfinity
		&& float.IsFinite(Multiplier.X + Multiplier.Y + Center.X + Center.Y + EdgeCurvature);
}

/// <summary>
/// Component of a camera, 2D or 3D: darkens the picture towards its corners, or gives them a colour. After the <see cref="Bloom"/> and before the <see cref="Tonemapping"/>. It brings <see cref="Hdr"/>,
/// without which it does nothing. What is transparent in the picture stays so.
/// </summary>
public record struct Vignette()
{
	/// <summary>How much of the <see cref="Color"/> there is at its strongest, from 0 to 1. 1.</summary>
	public float Intensity = 1;
	/// <summary>How far from the middle it is at its strongest, 1 being the whole length of the shorter side. 0.75.</summary>
	public float Radius = 0.75f;
	/// <summary>How fast it comes: more begins nearer to the middle. 5.</summary>
	public float Smoothness = 5;
	/// <summary>1 is a circle, more is wider than high, less is higher than wide. 1.</summary>
	public float Roundness = 1;
	/// <summary>Where the middle is: (0, 0) is the upper left corner and (1, 1) the lower right one. (0.5, 0.5).</summary>
	public Vector2 Center = new(0.5f);
	/// <summary>How much it goes by the shape of the picture: with 1 it is as wide as that, with 0 it is round. 1.</summary>
	public float EdgeCompensation = 1;
	/// <summary>What the corners become. Black. Its alpha does not count.</summary>
	public Color Color = Color.Black;

	internal readonly bool IsOn => Intensity is > 0 and < float.PositiveInfinity && Radius is > 0 and < float.PositiveInfinity && Smoothness is > 0 and < float.PositiveInfinity
		&& Roundness is > 0 and < float.PositiveInfinity && float.IsFinite(Center.X + Center.Y + EdgeCompensation);
}
