using System.Numerics;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>An axis of `background-position`: a share of the room left and an offset.</summary>
public readonly record struct BackgroundOffset(float Percent, float Px);

public enum BackgroundSize : byte { Explicit, Cover, Contain }

/// <summary>Where an image lands in its box, and the part of it that shows.</summary>
public readonly record struct FitRects(Vector4 Dest, (int X, int Y, int Width, int Height) Source);

/// <summary>`background-size` / `background-position` of an image: the parsed values and the one place that turns
/// them into a draw (<see cref="Rects"/>), so every renderer places an image alike.</summary>
public readonly record struct ImageFit
{
	public BackgroundSize Size { get; init; }
	/// <summary>Explicit: Auto, Px or Percent of the box.</summary>
	public Val Width { get; init; }
	public Val Height { get; init; }
	public BackgroundOffset X { get; init; }
	public BackgroundOffset Y { get; init; }
	/// <summary>Radians around the image's centre (`-ui-image-rotate`).</summary>
	public float Rotate { get; init; }
	/// <summary>`-ui-image-slice`: the corner in source pixels (0: not sliced) and its zoom.</summary>
	public float Slice { get; init; }
	public float SliceScale { get; init; }

	/// <summary>The whole image stretched over the box.</summary>
	public static readonly ImageFit Stretch = new() { Width = Val.Percent(100), Height = Val.Percent(100), SliceScale = 1 };

	private static bool Keyword(string v, out BackgroundOffset o)
	{
		o = new(v switch { "left" or "top" => 0, "center" => 50, "right" or "bottom" => 100, _ => -1 }, 0);
		return o.Percent >= 0;
	}

	private static bool Vertical(string v) => v is "top" or "bottom";
	private static bool Horizontal(string v) => v is "left" or "right";

	private static bool Offset(string v, bool end, in LengthContext c, out BackgroundOffset o)
	{
		o = default;
		if (!CssValue.Length(v, c, out var l) || l.IsAuto)
			return false;
		var (percent, px) = l.Type == ValType.Percent ? (l.Value, 0f) : (0f, l.Value);
		o = end ? new(100 - percent, -px) : new(percent, px);
		return true;
	}

	internal static (BackgroundOffset X, BackgroundOffset Y)? Position(string v, in LengthContext c)
	{
		var w = v.Split(',')[0].ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		if (w.Length == 0)
			return null;
		if (w.Length >= 3)
		{
			// `bottom 0 right 0`: edges, each with an optional offset.
			BackgroundOffset x = new(50, 0), y = new(50, 0);
			for (var i = 0; i < w.Length; i++)
			{
				var edge = w[i];
				if (!Keyword(edge, out var at))
					return null;
				if (i + 1 < w.Length && !Keyword(w[i + 1], out _) && !Offset(w[++i], edge is "right" or "bottom", c, out at))
					return null;
				if (Vertical(edge)) y = at;
				else if (Horizontal(edge)) x = at;
			}
			return (x, y);
		}
		string a = w[0], b = w.Length > 1 ? w[1] : "center";
		if (Vertical(a) || Horizontal(b))
			(a, b) = (b, a);
		return (Keyword(a, out var ox) || Offset(a, false, c, out ox)) && (Keyword(b, out var oy) || Offset(b, false, c, out oy)) ? (ox, oy) : null;
	}

	internal static ImageFit Parse(Style s, in LengthContext c)
	{
		var fit = Stretch;
		if (s[Prop.BackgroundSize] is { } size)
		{
			var w = CssValue.Words(size.Split(',')[0]);
			if (w.Count == 1 && CssValue.Is(w[0], "cover")) fit = fit with { Size = BackgroundSize.Cover };
			else if (w.Count == 1 && CssValue.Is(w[0], "contain")) fit = fit with { Size = BackgroundSize.Contain };
			else if (w.Count > 0 && CssValue.Length(w[0], c, out var width))
			{
				var height = Val.Auto;
				if (w.Count == 1 || CssValue.Length(w[1], c, out height))
					fit = fit with { Width = width, Height = height };
			}
		}
		if (s[Prop.BackgroundPosition] is { } p && Position(p, c) is var (x, y))
			fit = fit with { X = x, Y = y };
		var (slice, scale) = ParseSlice(s[Prop.ImageSlice]);
		return fit with { Rotate = ParseRotation(s[Prop.ImageRotate]), Slice = slice, SliceScale = scale };
	}

	internal static (float, float) ParseSlice(string? v)
	{
		var w = (v ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
		static float? Num(string x) => CssValue.Float(x.EndsWith("px") ? x[..^2] : x, out var n) && n > 0 ? n : null;
		return w.Length > 0 && Num(w[0]) is { } s ? (s, w.Length > 1 ? Num(w[1]) ?? 1 : 1) : (0, 1);
	}

	internal static float ParseRotation(string? v)
		=> v != null && v.Trim() is var t && t.EndsWith("deg") && CssValue.Float(t[..^3].Trim(), out var d) ? d * MathF.PI / 180 : 0;

	/// <summary>The whole image in a box (x, y, width, height), what sticks out included; null when it has no size.
	/// `pxScale`: screen pixels per CSS px.</summary>
	public Vector4? Placed(float boxWidth, float boxHeight, int texWidth, int texHeight, float pxScale = 1)
	{
		float tw = texWidth, th = texHeight;
		if (tw <= 0 || th <= 0 || boxWidth <= 0 || boxHeight <= 0)
			return null;
		float iw, ih;
		if (Size != BackgroundSize.Explicit)
		{
			float sx = boxWidth / tw, sy = boxHeight / th, s = Size == BackgroundSize.Cover ? MathF.Max(sx, sy) : MathF.Min(sx, sy);
			(iw, ih) = (tw * s, th * s);
		}
		else
		{
			float? Resolve(Val l, float of) => l.Type switch { ValType.Px => l.Value * pxScale, ValType.Percent => of * l.Value / 100, _ => null };
			(iw, ih) = (Resolve(Width, boxWidth), Resolve(Height, boxHeight)) switch
			{
				({ } a, { } b) => (a, b),
				({ } a, null) => (a, a * th / tw),
				(null, { } b) => (b * tw / th, b),
				_ => (tw * pxScale, th * pxScale),
			};
		}
		if (iw <= 0 || ih <= 0)
			return null;
		return new Vector4(X.Percent / 100 * (boxWidth - iw) + X.Px * pxScale, Y.Percent / 100 * (boxHeight - ih) + Y.Px * pxScale, iw, ih);
	}

	/// <summary>The draw of a `tex` sized image in a box, null when nothing of it shows. `pxScale`: screen pixels
	/// per CSS px.</summary>
	public FitRects? Rects(float boxWidth, float boxHeight, int texWidth, int texHeight, float pxScale = 1)
	{
		if (Placed(boxWidth, boxHeight, texWidth, texHeight, pxScale) is not { } p)
			return null;
		static (float At, float Length, int From, int Count)? Axis(float at, float boxed, float image, float tex)
		{
			float a = MathF.Max(at, 0), b = MathF.Min(at + image, boxed);
			if (b <= a)
				return null;
			// Whole source pixels, at least one: a 1 px tall tile still draws.
			var s0 = Math.Min((int)MathF.Round((a - at) / image * tex, MidpointRounding.AwayFromZero), (int)tex - 1);
			var s1 = Math.Clamp((int)MathF.Round((b - at) / image * tex, MidpointRounding.AwayFromZero), s0 + 1, (int)tex);
			return (a, b - a, s0, s1 - s0);
		}
		return Axis(p.X, boxWidth, p.Z, texWidth) is { } x && Axis(p.Y, boxHeight, p.W, texHeight) is { } y
			? new FitRects(new Vector4(x.At, y.At, x.Length, y.Length), (x.From, y.From, x.Count, y.Count))
			: null;
	}

	/// <summary>The draws of a sliced image (corners kept, the rest stretched), added to <paramref name="to"/>; none
	/// when it isn't sliced.</summary>
	public void Nine(float boxWidth, float boxHeight, int texWidth, int texHeight, float pxScale, List<FitRects> to)
	{
		var s = Math.Min((int)Slice, Math.Min(texWidth / 2, texHeight / 2));
		if (s <= 0 || boxWidth <= 0 || boxHeight <= 0)
			return;
		var d = MathF.Min(s * SliceScale * pxScale, MathF.Min(boxWidth / 2, boxHeight / 2));
		// (dest start, dest length, source start, source length) of the three bands of an axis.
		(float, float, int, int) Band(int i, float boxed, int tex)
			=> i switch { 0 => (0, d, 0, s), 1 => (d, boxed - 2 * d, s, tex - 2 * s), _ => (boxed - d, d, tex - s, s) };
		for (var r = 0; r < 3; r++)
			for (var c = 0; c < 3; c++)
			{
				var (dy, dh, sy, sh) = Band(r, boxHeight, texHeight);
				var (dx, dw, sx, sw) = Band(c, boxWidth, texWidth);
				if (dw > 0 && dh > 0 && sw > 0 && sh > 0)
					to.Add(new FitRects(new Vector4(dx, dy, dw, dh), (sx, sy, sw, sh)));
			}
	}
}
