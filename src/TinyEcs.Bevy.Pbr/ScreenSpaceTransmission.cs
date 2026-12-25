using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>How finely what is behind rough glass is blurred.</summary>
public enum ScreenSpaceTransmissionQuality : byte
{
	/// <summary>It is looked up 4 times for each pixel, which shows.</summary>
	Low,
	/// <summary>8 times: the default.</summary>
	Medium,
	/// <summary>16 times.</summary>
	High,
	/// <summary>32 times.</summary>
	Ultra,
}

/// <summary>
/// Component of a 3D camera: how a <see cref="StandardMaterial"/> with a <see cref="StandardMaterial.SpecularTransmission"/> shows what is behind it. A camera without one does as with the
/// default. While nothing in view has such a material, it costs nothing.
/// </summary>
public struct ScreenSpaceTransmission
{
	/// <summary>
	/// How often the picture so far is copied for what comes next. With 1, the default, no glass is seen through another; with more the farther ones are drawn, a share of all in each
	/// step, before the nearer ones look. With 0 only the <see cref="GeneratedEnvironmentMapLight"/> is seen through it.
	/// </summary>
	public int Steps;
	/// <summary>For glass that is not smooth. <see cref="ScreenSpaceTransmissionQuality.Medium"/>. A camera with <see cref="TemporalAntiAliasing"/> needs less, as it looks elsewhere in each frame.</summary>
	public ScreenSpaceTransmissionQuality Quality;

	/// <summary>One step, of medium quality.</summary>
	public ScreenSpaceTransmission() => (Steps, Quality) = (1, ScreenSpaceTransmissionQuality.Medium);

	internal readonly uint Taps => 4u << Math.Min((int)Quality, (int)ScreenSpaceTransmissionQuality.Ultra);
}
