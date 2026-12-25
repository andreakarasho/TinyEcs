namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component of a camera, 2D or 3D: makes the finished picture sharper, most where it is soft, as after <see cref="Fxaa"/> or TAA. With or without <see cref="Hdr"/>, after the <see cref="Tonemapping"/> and
/// after what smooths edges.
/// </summary>
public record struct ContrastAdaptiveSharpening()
{
	/// <summary>Whether it does anything; true by default.</summary>
	public bool Enabled = true;
	/// <summary>How much, from 0 to 1. 0.6.</summary>
	public float SharpeningStrength = 0.6f;
	/// <summary>Sharpens less where single pixels stand out, so that grain does not get stronger.</summary>
	public bool Denoise;

	internal readonly float Strength => Enabled && SharpeningStrength > 0 ? MathF.Min(SharpeningStrength, 1) : 0;
}
