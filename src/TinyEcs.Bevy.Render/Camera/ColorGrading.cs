using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component of a camera, 2D or 3D: changes the colours of the finished picture before its <see cref="Tonemapping"/>. It brings <see cref="Hdr"/>, without which it does nothing, as it does with
/// <see cref="Tonemapping.None"/> given on purpose and with a number that is not finite.
/// </summary>
public record struct ColorGrading()
{
	/// <summary>What changes all of the picture.</summary>
	public ColorGradingGlobal Global = new();
	/// <summary>What changes the dark parts alone.</summary>
	public ColorGradingSection Shadows = new();
	/// <summary>What changes the parts between: <see cref="ColorGradingGlobal.MidtonesRange"/> says which those are.</summary>
	public ColorGradingSection Midtones = new();
	/// <summary>What changes the bright parts alone.</summary>
	public ColorGradingSection Highlights = new();

	/// <summary>The same for the dark, the middle and the bright parts.</summary>
	/// <param name="global">What changes all of the picture.</param>
	/// <param name="section">What changes each part.</param>
	public static ColorGrading WithIdenticalSections(ColorGradingGlobal global, ColorGradingSection section)
		=> new() { Global = global, Shadows = section, Midtones = section, Highlights = section };

	internal readonly bool IsOn => this != new ColorGrading() && Global.IsFinite && Shadows.IsFinite && Midtones.IsFinite && Highlights.IsFinite;
}

/// <summary>The part of a <see cref="ColorGrading"/> that changes all of the picture.</summary>
public record struct ColorGradingGlobal()
{
	/// <summary>Stops: one more doubles the light. 0.</summary>
	public float Exposure;
	/// <summary>Above 0 warmer, below colder; one hundredth is seen well. 0.</summary>
	public float Temperature;
	/// <summary>Above 0 towards magenta, below towards green. 0.</summary>
	public float Tint;
	/// <summary>Turns all colours around the circle, in radians. 0.</summary>
	public float Hue;
	/// <summary>How strong colours are after the tone curve: 1 as they are, 0 grey.</summary>
	public float PostSaturation = 1;
	/// <summary>From where to where, as the mean of red, green and blue, a colour is between dark and bright: 0.2 to 0.7. The parts go over into each other 0.1 before and after.</summary>
	public Vector2 MidtonesRange = new(0.2f, 0.7f);

	internal readonly bool IsFinite => float.IsFinite(Exposure + Temperature + Tint + Hue + PostSaturation + MidtonesRange.X + MidtonesRange.Y);
}

/// <summary>What a <see cref="ColorGrading"/> does to the dark, the middle or the bright parts: <c>(colour * Gain + Lift) ^ (1 / Gamma)</c>, after saturation and contrast.</summary>
public record struct ColorGradingSection()
{
	/// <summary>How strong colours are: 1 as they are, 0 grey.</summary>
	public float Saturation = 1;
	/// <summary>How far apart dark and bright are: above 1 farther, below nearer. 1.</summary>
	public float Contrast = 1;
	/// <summary>Above 1 brighter in the middle, below darker. 1.</summary>
	public float Gamma = 1;
	/// <summary>What light is multiplied by. 1.</summary>
	public float Gain = 1;
	/// <summary>What is added to it. 0.</summary>
	public float Lift;

	internal readonly bool IsFinite => float.IsFinite(Saturation + Contrast + Gamma + Gain + Lift) && Gamma > 0;
}

/// <summary>
/// Component of a camera, 2D or 3D: spreads the steps of the 8 bits of a screen over neighbouring pixels, so that a smooth sky shows no bands. It brings <see cref="Hdr"/>, without which there is nothing
/// finer than those steps. With <see cref="Tonemapping.None"/> given on purpose it does nothing. No camera has it by itself, unlike a <see cref="Camera3d"/> in Bevy.
/// </summary>
public enum DebandDither : byte
{
	/// <summary>None.</summary>
	Disabled,
	/// <summary>Less than a step for each pixel, in a fixed pattern.</summary>
	Enabled,
}
