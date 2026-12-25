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
