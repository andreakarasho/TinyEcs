using System.Numerics;

namespace TinyEcs.Bevy.UI.Paint;

/// <summary>What the colours between two stops of a <see cref="Gradient"/> are mixed in. Hue goes the short way round, or in those named so the long one.</summary>
public enum InterpolationColorSpace : byte
{
	/// <summary>The values as they are, as in CSS. Bevy's default is <see cref="Oklaba"/>.</summary>
	Srgba,
	/// <summary>By how light a colour looks, without the grey that lies between two others in <see cref="Srgba"/>.</summary>
	Oklaba,
	/// <summary>As <see cref="Oklaba"/>, along the hues.</summary>
	Oklcha,
	/// <inheritdoc cref="Oklcha"/>
	OklchaLong,
	/// <summary>As light mixes.</summary>
	LinearRgba,
	/// <summary>By hue, saturation and lightness.</summary>
	Hsla,
	/// <inheritdoc cref="Hsla"/>
	HslaLong,
	/// <summary>By hue, saturation and value.</summary>
	Hsva,
	/// <inheritdoc cref="Hsva"/>
	HsvaLong,
}

/// <summary>Mixes colours as a <see cref="Gradient"/> does.</summary>
public static class ColorMixing
{
	/// <summary>
	/// This colour at 0, the other at 1. Premultiplied, as in CSS: what fades to transparent keeps its colour. A grey has no hue, and takes that of the other.
	/// What the screen cannot show is cut to 0..255.
	/// </summary>
	public static Color Mix(this Color from, Color to, float by, InterpolationColorSpace space = InterpolationColorSpace.Srgba)
	{
		var alpha = from.A + (to.A - from.A) * by;
		var (a, b) = (To(from, space), To(to, space));
		var mixed = alpha <= 0 ? a : (a * from.A + (b * to.A - a * from.A) * by) / alpha;
		if (space is not (InterpolationColorSpace.Srgba or InterpolationColorSpace.Oklaba or InterpolationColorSpace.LinearRgba))
		{
			// Z is the hue in turns, Y how far from grey.
			if (a.Y < Grey)
				a.Z = b.Z;
			else if (b.Y < Grey)
				b.Z = a.Z;
			var way = b.Z - a.Z;
			way -= MathF.Round(way);
			if (space is InterpolationColorSpace.OklchaLong or InterpolationColorSpace.HslaLong or InterpolationColorSpace.HsvaLong && a.Y >= Grey && b.Y >= Grey)
				way += way > 0 ? -1 : 1;
			mixed.Z = a.Z + way * by;
			mixed.Z -= MathF.Floor(mixed.Z);
		}
		return From(mixed, alpha, space);
	}

	// Less than one step of a byte.
	private const float Grey = 1e-3f;

	private static Vector3 To(in Color color, InterpolationColorSpace space)
	{
		var rgb = new Vector3(color.R, color.G, color.B);
		switch (space)
		{
			case InterpolationColorSpace.Srgba:
				return rgb;
			case InterpolationColorSpace.LinearRgba:
				return Linear(rgb / 255);
			case InterpolationColorSpace.Oklaba:
				return Oklab(rgb / 255);
			case InterpolationColorSpace.Oklcha or InterpolationColorSpace.OklchaLong:
				var lab = Oklab(rgb / 255);
				return new(lab.X, new Vector2(lab.Y, lab.Z).Length(), MathF.Atan2(lab.Z, lab.Y) / MathF.Tau);
			default:
				var (hue, saturation, value) = color.ToHsv();
				if (space is InterpolationColorSpace.Hsva or InterpolationColorSpace.HsvaLong)
					return new(value, saturation, hue / 360);
				var lightness = value * (1 - saturation / 2);
				var room = MathF.Min(lightness, 1 - lightness);
				return new(lightness, room > 0 ? (value - lightness) / room : 0, hue / 360);
		}
	}

	private static Color From(Vector3 c, float alpha, InterpolationColorSpace space)
	{
		switch (space)
		{
			case InterpolationColorSpace.Srgba:
				return new(c.X, c.Y, c.Z, alpha);
			case InterpolationColorSpace.LinearRgba:
				return Encoded(c);
			case InterpolationColorSpace.Oklaba:
				return FromOklab(c);
			case InterpolationColorSpace.Oklcha or InterpolationColorSpace.OklchaLong:
				var (sin, cos) = MathF.SinCos(c.Z * MathF.Tau);
				return FromOklab(new(c.X, c.Y * cos, c.Y * sin));
			case InterpolationColorSpace.Hsva or InterpolationColorSpace.HsvaLong:
				return Color.FromHsv(c.Z * 360, c.Y, c.X, alpha);
			default:
				var value = c.X + c.Y * MathF.Min(c.X, 1 - c.X);
				return Color.FromHsv(c.Z * 360, value > 0 ? 2 * (1 - c.X / value) : 0, value, alpha);
		}

		Color FromOklab(Vector3 lab)
		{
			var l = lab.X + 0.3963377774f * lab.Y + 0.2158037573f * lab.Z;
			var m = lab.X - 0.1055613458f * lab.Y - 0.0638541728f * lab.Z;
			var s = lab.X - 0.0894841775f * lab.Y - 1.2914855480f * lab.Z;
			(l, m, s) = (l * l * l, m * m * m, s * s * s);
			return Encoded(new(4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s, -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s, -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s));
		}

		Color Encoded(Vector3 linear)
		{
			return new(Encode(linear.X), Encode(linear.Y), Encode(linear.Z), alpha);

			static float Encode(float c) => 255 * (c <= 0.0031308f ? MathF.Max(0, c) * 12.92f : MathF.Min(1, 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f));
		}
	}

	private static Vector3 Linear(Vector3 rgb)
	{
		return new(Decode(rgb.X), Decode(rgb.Y), Decode(rgb.Z));

		static float Decode(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
	}

	// Björn Ottosson's formulas.
	private static Vector3 Oklab(Vector3 rgb)
	{
		var c = Linear(rgb);
		var l = MathF.Cbrt(0.4122214708f * c.X + 0.5363325363f * c.Y + 0.0514459929f * c.Z);
		var m = MathF.Cbrt(0.2119034982f * c.X + 0.6806995451f * c.Y + 0.1073969566f * c.Z);
		var s = MathF.Cbrt(0.0883024619f * c.X + 0.2817188376f * c.Y + 0.6299787005f * c.Z);
		return new(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s, 1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s, 0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
	}
}
