using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of a <see cref="Camera3d"/>: smooths edges, and what is fine and would flicker, by mixing each picture with those before it. It needs <see cref="Msaa.Off"/>, and is left
/// out otherwise, which is reported.
/// </summary>
public struct TemporalAntiAliasing
{
	/// <summary>Forgets the pictures before this one, and is false again after that. Set it when the camera jumps to another place, as at a cut. True.</summary>
	public bool Reset;

	/// <summary>One that begins anew.</summary>
	public TemporalAntiAliasing() => Reset = true;
}
