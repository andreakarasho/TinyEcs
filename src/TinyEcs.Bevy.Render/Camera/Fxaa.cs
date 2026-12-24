namespace TinyEcs.Bevy.Render;

/// <summary>How small a difference <see cref="Fxaa"/> takes for an edge.</summary>
public enum Sensitivity : byte
{
	/// <summary>Only strong edges: the sharpest picture, and the fastest.</summary>
	Low,
	/// <summary>Between <see cref="Low"/> and <see cref="High"/>.</summary>
	Medium,
	/// <summary>The default.</summary>
	High,
	/// <summary>May smear what is fine, as small text.</summary>
	Ultra,
	/// <summary>As <see cref="Ultra"/>, even more so.</summary>
	Extreme,
}

/// <summary>
/// Component of a camera, 2D or 3D: smooths edges by a filter over the finished picture, after the <see cref="Tonemapping"/>, with or without <see cref="Hdr"/>.
/// It does not turn <see cref="Msaa"/> off: use one or the other, so set that to <see cref="Msaa.Off"/>. An edge is where the picture of this camera changes in brightness,
/// or in alpha where that is the clearer edge: what is dark in front of a transparent background is smooth over the camera below too.
/// </summary>
public struct Fxaa
{
	/// <summary>Whether it does anything; true by default.</summary>
	public bool Enabled;
	/// <summary>How strong an edge must be, compared to the brightness around it.</summary>
	public Sensitivity EdgeThreshold;
	/// <summary>How strong it must be at least, which counts where it is dark.</summary>
	public Sensitivity EdgeThresholdMin;

	/// <summary>Enabled, with <see cref="Sensitivity.High"/> for both.</summary>
	public Fxaa() => (Enabled, EdgeThreshold, EdgeThresholdMin) = (true, Sensitivity.High, Sensitivity.High);
}
