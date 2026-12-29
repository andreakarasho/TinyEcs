using System.Globalization;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>What relative lengths resolve against.</summary>
public readonly record struct LengthContext(float FontSize, float RootFontSize, float ViewportWidth, float ViewportHeight);

/// <summary>CSS component values: splitting, numbers, lengths, colours.</summary>
public static class CssValue
{
	private static readonly HashSet<string> Seen = new();

	/// <summary>Where the engine reports what it doesn't support (each message once). Null: the console.</summary>
	public static Action<string>? Warning;

	internal static void WarnOnce(string msg)
	{
		lock (Seen)
			if (!Seen.Add(msg))
				return;
		if (Warning != null) Warning(msg);
		else Console.WriteLine("markup: " + msg);
	}

	internal static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

	private static bool Space(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

	/// <summary>The index past the string, block, function or single character at <paramref name="i"/>.</summary>
	internal static int Skip(string s, int i)
	{
		switch (s[i])
		{
			case '"' or '\'':
				var quote = s[i++];
				while (i < s.Length && s[i] != quote)
					i += s[i] == '\\' ? 2 : 1;
				return Math.Min(i + 1, s.Length);
			case '(' or '[' or '{':
				var close = s[i] == '(' ? ')' : s[i] == '[' ? ']' : '}';
				// url(data:a;b) holds no nested tokens, but a quote in one still pairs.
				for (i++; i < s.Length && s[i] != close;)
					i = Skip(s, i);
				return Math.Min(i + 1, s.Length);
			case '\\':
				return Math.Min(i + 2, s.Length);
			default:
				return i + 1;
		}
	}

	/// <summary><paramref name="s"/> without its comments.</summary>
	internal static string StripComments(string s)
	{
		if (!s.Contains("/*"))
			return s;
		var sb = new System.Text.StringBuilder(s.Length);
		for (var i = 0; i < s.Length;)
		{
			if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*')
			{
				var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
				i = end < 0 ? s.Length : end + 2;
				sb.Append(' ');
				continue;
			}
			var next = s[i] is '"' or '\'' ? Skip(s, i) : i + 1;
			sb.Append(s, i, next - i);
			i = next;
		}
		return sb.ToString();
	}

	private static bool NumberStart(string s, int i)
	{
		if (char.IsAsciiDigit(s[i]))
			return true;
		if (s[i] is '+' or '-')
			return i + 1 < s.Length && (char.IsAsciiDigit(s[i + 1]) || s[i + 1] == '.' && i + 2 < s.Length && char.IsAsciiDigit(s[i + 2]));
		return s[i] == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1]);
	}

	private static bool Ident(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '\\' || c > 127;

	/// <summary>The top-level component values of a property value: functions stay whole, `/` and `,` are
	/// their own words.</summary>
	public static List<string> Words(string v)
	{
		var words = new List<string>();
		for (var i = 0; i < v.Length;)
		{
			if (Space(v[i]))
			{
				i++;
				continue;
			}
			var start = i;
			if (v[i] is '"' or '\'' or '(' or '[' or '{')
			{
				i = Skip(v, i);
			}
			else if (NumberStart(v, i))
			{
				i++;
				while (i < v.Length && char.IsAsciiDigit(v[i])) i++;
				if (i + 1 < v.Length && v[i] == '.' && char.IsAsciiDigit(v[i + 1]))
				{
					i++;
					while (i < v.Length && char.IsAsciiDigit(v[i])) i++;
				}
				if (i < v.Length && v[i] == '%') i++;
				else
					while (i < v.Length && Ident(v[i])) i++;
			}
			else if (Ident(v[i]) || v[i] is '#' or '@')
			{
				i++;
				while (i < v.Length && Ident(v[i])) i += v[i] == '\\' ? 2 : 1;
				i = Math.Min(i, v.Length);
				if (i < v.Length && v[i] == '(')
					i = Skip(v, i);
			}
			else
			{
				i++;
			}
			words.Add(v[start..i]);
		}
		return words;
	}

	/// <summary><paramref name="words"/> split at its commas.</summary>
	internal static List<List<string>> Split(List<string> words, string at = ",")
	{
		var all = new List<List<string>> { new() };
		foreach (var w in words)
			if (w == at) all.Add(new());
			else all[^1].Add(w);
		return all;
	}

	internal static bool Float(ReadOnlySpan<char> s, out float f)
		=> float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && !float.IsNaN(f);

	/// <summary>A number and its unit (`12px` is 12 and "px").</summary>
	public static bool SplitNumber(string? v, out float n, out string unit)
	{
		n = 0;
		unit = "";
		if (v == null)
			return false;
		v = v.Trim();
		var end = 0;
		while (end < v.Length && (char.IsAsciiDigit(v[end]) || v[end] == '.' || (end == 0 && v[end] is '-' or '+')))
			end++;
		if (!Float(v.AsSpan(0, end), out n))
			return false;
		unit = end == v.Length ? "" : v[end..].ToLowerInvariant();
		return true;
	}

	/// <summary>A length; percent and auto included.</summary>
	public static bool Length(string? v, in LengthContext c, out Val val)
	{
		val = Val.Auto;
		if (v == null)
			return false;
		if (Is(v.Trim(), "auto"))
			return true;
		if (!SplitNumber(v, out var n, out var unit))
			return false;
		if (unit == "%")
		{
			val = Val.Percent(n);
			return true;
		}
		if (unit.Length == 0 && n == 0)
		{
			val = Val.Px(0);
			return true;
		}
		if (!Absolute(n, unit, c, out var px))
			return false;
		val = Val.Px(px);
		return true;
	}

	/// <summary>A length in pixels (percentages and auto aren't).</summary>
	public static bool Px(string? v, in LengthContext c, out float px)
	{
		px = 0;
		if (!Length(v, c, out var val) || val.Type != ValType.Px)
			return false;
		px = val.Value;
		return true;
	}

	private static bool Absolute(float n, string unit, in LengthContext c, out float px)
	{
		px = unit switch
		{
			"px" => n,
			"em" => n * c.FontSize,
			"rem" => n * c.RootFontSize,
			"vw" => n * c.ViewportWidth / 100f,
			"vh" => n * c.ViewportHeight / 100f,
			"vmin" => n * MathF.Min(c.ViewportWidth, c.ViewportHeight) / 100f,
			"vmax" => n * MathF.Max(c.ViewportWidth, c.ViewportHeight) / 100f,
			"pt" => n * 4f / 3f,
			_ => float.NaN,
		};
		return !float.IsNaN(px);
	}

	/// <summary>A border width (`thin` / `medium` / `thick` or a length).</summary>
	internal static bool BorderWidth(string? v, in LengthContext c, out float px)
	{
		px = v?.ToLowerInvariant() switch { "thin" => 1, "medium" => 3, "thick" => 5, _ => -1 };
		return px >= 0 || Px(v, c, out px);
	}

	/// <summary>A computed `font-size` in px from its value and the parent's size.</summary>
	internal static bool FontSize(string v, float parent, float root, System.Numerics.Vector2 viewport, out float px)
	{
		px = v.ToLowerInvariant() switch
		{
			"xx-small" => 9,
			"x-small" => 10,
			"small" => 13,
			"medium" => 16,
			"large" => 18,
			"x-large" => 24,
			"xx-large" => 32,
			"smaller" => parent / 1.2f,
			"larger" => parent * 1.2f,
			_ => -1,
		};
		if (px >= 0)
			return true;
		if (!SplitNumber(v, out var n, out var unit))
			return false;
		if (unit == "%")
		{
			px = n * parent / 100f;
			return true;
		}
		return Absolute(n, unit, new LengthContext(parent, root, viewport.X, viewport.Y), out px);
	}

	/// <summary>`200ms` / `0.2s` in milliseconds.</summary>
	internal static bool TimeMs(string v, out float ms)
	{
		ms = 0;
		if (!SplitNumber(v, out var n, out var unit))
			return false;
		ms = unit == "s" ? n * 1000 : n;
		return unit is "s" or "ms";
	}

	/// <summary>The address of `url(...)`, quoted or not.</summary>
	public static string? Url(string? v)
	{
		v = v?.Trim();
		if (v == null || v.Length < 5 || !v.StartsWith("url(", StringComparison.OrdinalIgnoreCase) || v[^1] != ')')
			return null;
		return v[4..^1].Trim().Trim('"', '\'');
	}

	internal static bool IsGradient(string v) => v.EndsWith(')') && v.Contains("-gradient(", StringComparison.OrdinalIgnoreCase);

	/// <summary>The inside of `name(...)`, any case; null when it isn't one.</summary>
	internal static string? Function(string w, string name)
		=> w.Length > name.Length + 1 && w[name.Length] == '(' && w.StartsWith(name, StringComparison.OrdinalIgnoreCase)
			? w[(name.Length + 1)..].TrimEnd(')')
			: null;

	internal static string Unquote(string w)
	{
		if (w.Length < 2 || w[0] is not ('"' or '\''))
			return w;
		var s = w[^1] == w[0] ? w[1..^1] : w[1..];
		return s.Contains('\\') ? Unescape(s) : s;
	}

	/// <summary>CSS escapes: `\2014 ` and `\"`.</summary>
	internal static string Unescape(string s)
	{
		var sb = new System.Text.StringBuilder();
		for (var i = 0; i < s.Length; i++)
		{
			if (s[i] != '\\' || i + 1 >= s.Length)
			{
				sb.Append(s[i]);
				continue;
			}
			var end = i + 1;
			while (end < s.Length && end < i + 7 && char.IsAsciiHexDigit(s[end]))
				end++;
			if (end == i + 1)
			{
				i++;
				if (s[i] != '\n')
					sb.Append(s[i]);
				continue;
			}
			var code = int.Parse(s.AsSpan(i + 1, end - i - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			sb.Append(code is > 0 and < 0xD800 or > 0xDFFF and <= 0x10FFFF ? char.ConvertFromUtf32(code) : "\uFFFD");
			i = end < s.Length && Space(s[end]) ? end : end - 1;
		}
		return sb.ToString();
	}

	// ── colours ─────────────────────────────────────────────────────────────

	private static readonly Dictionary<string, UiColor?> Colors = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>A CSS colour; <paramref name="current"/> stands in for `currentcolor`.</summary>
	public static bool Color(string? v, UiColor current, out UiColor color)
	{
		color = default;
		if (string.IsNullOrWhiteSpace(v))
			return false;
		v = v.Trim();
		if (Is(v, "currentcolor"))
		{
			color = current;
			return true;
		}
		UiColor? c;
		lock (Colors)
			if (!Colors.TryGetValue(v, out c))
			{
				// Values come from style sheets and code: a cap keeps computed ones from piling up.
				if (Colors.Count > 4096)
					Colors.Clear();
				Colors[v] = c = ParseColor(v);
			}
		color = c ?? default;
		return c != null;
	}

	private static UiColor? ParseColor(string v)
	{
		if (v[0] == '#')
			return Hex(v.AsSpan(1));
		var open = v.IndexOf('(');
		if (open < 0)
			return Named(v);
		if (v[^1] != ')')
			return null;
		var name = v[..open].ToLowerInvariant();
		if (name is not ("rgb" or "rgba" or "hsl" or "hsla" or "hwb"))
		{
			if (name is "lab" or "lch" or "oklab" or "oklch" or "color" or "color-mix")
				WarnOnce($"unsupported color space in `{v}`");
			return null;
		}
		var parts = Words(v[(open + 1)..^1]).Where(w => w is not ("," or "/")).ToList();
		if (parts.Count is not (3 or 4))
			return null;
		var n = new float[4];
		var pct = new bool[4];
		for (var i = 0; i < parts.Count; i++)
		{
			if (Is(parts[i], "none"))
				continue;
			if (!SplitNumber(parts[i], out n[i], out var unit))
				return null;
			pct[i] = unit == "%";
			if (unit.Length == 0 || pct[i])
				continue;
			if (i != 0 || name.StartsWith("rgb"))
				return null;
			n[i] *= unit switch { "deg" => 1, "rad" => 180 / MathF.PI, "turn" => 360, "grad" => 0.9f, _ => float.NaN };
			if (float.IsNaN(n[i]))
				return null;
		}
		var a = parts.Count < 4 ? 1 : Math.Clamp(pct[3] ? n[3] / 100 : n[3], 0, 1);
		if (name.StartsWith("rgb"))
		{
			float C(int i) => MathF.Round(Math.Clamp(pct[i] ? n[i] * 2.55f : n[i], 0, 255), MidpointRounding.AwayFromZero);
			return new UiColor(C(0), C(1), C(2), a * 255);
		}
		var h = (n[0] % 360 + 360) % 360 / 360;
		float x = Math.Clamp(n[1] / 100, 0, 1), y = Math.Clamp(n[2] / 100, 0, 1);
		if (name == "hwb")
		{
			if (x + y >= 1)
			{
				var grey = x / (x + y) * 255;
				return new UiColor(grey, grey, grey, a * 255);
			}
			var (r, g, b) = Hsl(h, 1, 0.5f);
			float W(float c) => (c * (1 - x - y) + x) * 255;
			return new UiColor(W(r), W(g), W(b), a * 255);
		}
		var (r1, g1, b1) = Hsl(h, x, y);
		return new UiColor(r1 * 255, g1 * 255, b1 * 255, a * 255);
	}

	private static (float, float, float) Hsl(float h, float s, float l)
	{
		var m2 = l <= 0.5f ? l * (s + 1) : l + s - l * s;
		var m1 = l * 2 - m2;
		float Hue(float h3)
		{
			if (h3 < 0) h3 += 3;
			if (h3 > 3) h3 -= 3;
			return h3 * 2 < 1 ? m1 + (m2 - m1) * h3 * 2 : h3 * 2 < 3 ? m2 : h3 < 2 ? m1 + (m2 - m1) * (2 - h3) * 2 : m1;
		}
		return (Hue(h * 3 + 1), Hue(h * 3), Hue(h * 3 - 1));
	}

	private static UiColor? Hex(ReadOnlySpan<char> h)
	{
		if (h.Length is not (3 or 4 or 6 or 8) || !uint.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
			return null;
		return h.Length switch
		{
			3 => new UiColor((v >> 8) * 17, (v >> 4 & 15) * 17, (v & 15) * 17),
			4 => new UiColor((v >> 12) * 17, (v >> 8 & 15) * 17, (v >> 4 & 15) * 17, (v & 15) * 17),
			6 => new UiColor(v >> 16, v >> 8 & 255, v & 255),
			_ => new UiColor(v >> 24, v >> 16 & 255, v >> 8 & 255, v & 255),
		};
	}

	private static UiColor? Named(string v)
	{
		if (Is(v, "transparent"))
			return UiColor.Transparent;
		foreach (var c in v)
			if (!char.IsAsciiLetter(c))
				return null;
		var c1 = System.Drawing.Color.FromName(v.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
		return c1.IsKnownColor && !c1.IsSystemColor ? new UiColor(c1.R, c1.G, c1.B) : null;
	}
}
