using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>A colour in sRGB, each channel in 0..1.</summary>
public record struct Color : IAnimatable
{
	/// <summary>Channels; alpha is linear.</summary>
	public float R, G, B, A;

	/// <summary>Opaque white, as Bevy's default. <c>default</c> is <see cref="Transparent"/>.</summary>
	public Color() => R = G = B = A = 1;

	/// <summary>A colour from sRGB channels.</summary>
	public static Color Srgb(float r, float g, float b, float a = 1) => new() { R = r, G = g, B = b, A = a };

	/// <summary>A colour from <c>0xRRGGBBAA</c>.</summary>
	public static Color FromHex(uint rrggbbaa)
		=> Srgb((rrggbbaa >> 24) / 255f, ((rrggbbaa >> 16) & 0xFF) / 255f, ((rrggbbaa >> 8) & 0xFF) / 255f, (rrggbbaa & 0xFF) / 255f);

	/// <summary>The colour in linear space, as the GPU takes it.</summary>
	public readonly Vector4 ToLinear() => new(Linear(R), Linear(G), Linear(B), A);

	private static float Linear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

	/// <summary>Opaque white.</summary>
	public static Color White => Srgb(1, 1, 1);
	/// <summary>Opaque black.</summary>
	public static Color Black => Srgb(0, 0, 0);
	/// <summary>Fully transparent black.</summary>
	public static Color Transparent => default;
	/// <summary>Opaque red.</summary>
	public static Color Red => Srgb(1, 0, 0);
	/// <summary>Opaque green.</summary>
	public static Color Green => Srgb(0, 1, 0);
	/// <summary>Opaque blue.</summary>
	public static Color Blue => Srgb(0, 0, 1);
}
