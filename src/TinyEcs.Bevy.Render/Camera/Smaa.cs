namespace TinyEcs.Bevy.Render;

/// <summary>What <see cref="Smaa"/> looks for: how far it follows an edge, and which kinds it knows.</summary>
public enum SmaaPreset : byte
{
	/// <summary>Only strong edges, 8 pixels to each side.</summary>
	Low,
	/// <summary>16 pixels to each side.</summary>
	Medium,
	/// <summary>32 pixels to each side, diagonal lines, and corners stay corners. The default.</summary>
	High,
	/// <summary>Weak edges too, 64 pixels to each side.</summary>
	Ultra,
}

/// <summary>
/// Component of a camera, 2D or 3D: smooths edges of the finished picture by their shape, with or without <see cref="Hdr"/>: sharper than <see cref="Fxaa"/>, and three passes instead of one. It takes the
/// place of that where a camera has both. It does not turn <see cref="Msaa"/> off: set that to <see cref="Msaa.Off"/>.
/// </summary>
public record struct Smaa()
{
	/// <summary>How well, and how long it takes.</summary>
	public SmaaPreset Preset = SmaaPreset.High;
}
