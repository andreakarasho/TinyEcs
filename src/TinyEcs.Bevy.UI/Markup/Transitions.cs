using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

// shortcut: only background, text and border colours animate (no opacity, box-shadow or lengths, whose values reach the descendants or the layout), and a child that inherits `color` jumps; add them if a page needs them.
// shortcut: `::before` / `::after` boxes jump; start theirs where the sync restyles them if a page animates one.

/// CSS `transition`: a colour that changes eases from what is on screen to its new value. A restyle starts them;
/// `Tick` paints the render commands of the animated elements, so a running transition costs neither a cascade nor
/// a layout per frame.
internal sealed class Transitions
{
	/// The alpha of a box that fades to or from nothing: drawn as nothing, but it keeps a render command for the fade
	/// to paint.
	public const float FadeFloor = 0.01f;

	private static readonly Prop[] Animated =
		{ Prop.BackgroundColor, Prop.Color, Prop.BorderTopColor, Prop.BorderRightColor, Prop.BorderBottomColor, Prop.BorderLeftColor };

	/// `cubic-bezier(x1, y1, x2, y2)`.
	internal readonly record struct Curve(float X1, float Y1, float X2, float Y2)
	{
		/// The y of the curve at x = `t`.
		public float At(float t)
		{
			static float Bezier(float a, float b, float s) => 3 * a * s * (1 - s) * (1 - s) + 3 * b * s * s * (1 - s) + s * s * s;
			float low = 0, high = 1;
			for (var i = 0; i < 16; i++)
			{
				var mid = (low + high) * 0.5f;
				if (Bezier(X1, X2, mid) < t) low = mid;
				else high = mid;
			}
			return Bezier(Y1, Y2, (low + high) * 0.5f);
		}

		public static Curve Parse(string v)
		{
			switch (v.Trim().ToLowerInvariant())
			{
				case "linear": return new(0, 0, 1, 1);
				case "ease-in": return new(0.42f, 0, 1, 1);
				case "ease-out": return new(0, 0, 0.58f, 1);
				case "ease-in-out": return new(0.42f, 0, 0.58f, 1);
				case "ease": return new(0.25f, 0.1f, 0.25f, 1);
			}
			if (CssValue.Function(v.Trim(), "cubic-bezier")?.Split(',') is { Length: 4 } n
				&& CssValue.Float(n[0].Trim(), out var a) && CssValue.Float(n[1].Trim(), out var b) && CssValue.Float(n[2].Trim(), out var c) && CssValue.Float(n[3].Trim(), out var d))
				return new(a, b, c, d);
			CssValue.WarnOnce($"unsupported transition timing `{v}` (using ease)");
			return new(0.25f, 0.1f, 0.25f, 1);
		}
	}

	internal readonly record struct Timing(float Duration, float Delay, Curve Curve);

	private readonly record struct Running(Element Element, Prop Prop, UiColor From, UiColor To, float Start, Timing Timing)
	{
		/// The colour at `now`, and whether it has arrived.
		public (UiColor, bool) At(float now)
		{
			var t = Math.Clamp((now - Start - Timing.Delay) / MathF.Max(Timing.Duration, 0.001f), 0, 1);
			if (t >= 1) return (To, true);
			if (t <= 0) return (From, false);
			var k = Timing.Curve.At(t);
			return (new UiColor(From.R + (To.R - From.R) * k, From.G + (To.G - From.G) * k, From.B + (To.B - From.B) * k, From.A + (To.A - From.A) * k), false);
		}
	}

	private enum Part : byte { Fill, Text, Border }

	private readonly List<Running> _running = new();
	private readonly Dictionary<(uint, Part), UiColor> _paints = new();

	public bool Idle => _running.Count == 0;

	/// How `prop` transitions under the style, null if it doesn't. The lists repeat, as in CSS.
	public static Timing? TimingOf(Style s, Prop prop)
	{
		if (s[Prop.TransitionDuration] == null)
			return null;
		List<string>? List(Prop p) => s[p] is { } v ? CssValue.Split(CssValue.Words(v)).ConvertAll(w => string.Join(' ', w)) : null;
		var names = List(Prop.TransitionProperty) ?? new() { "all" };
		var index = names.FindLastIndex(n => CssValue.Is(n, "all") || CssValue.Is(n, Props.Name(prop))
			|| CssValue.Is(n, "border-color") && prop is Prop.BorderTopColor or Prop.BorderRightColor or Prop.BorderBottomColor or Prop.BorderLeftColor);
		if (index < 0)
			return null;
		string? Nth(Prop p) => List(p) is { Count: > 0 } list ? list[index % list.Count] : null;
		float Ms(Prop p) => Nth(p) is { } v && CssValue.TimeMs(v, out var ms) ? ms : 0;
		var duration = Ms(Prop.TransitionDuration);
		return duration > 0 ? new Timing(duration, Ms(Prop.TransitionDelay), Curve.Parse(Nth(Prop.TransitionTimingFunction) ?? "ease")) : null;
	}

	/// A property's colour under a style, null when it isn't a CSS colour (a host value).
	private static UiColor? Resolved(Style s, Prop prop)
	{
		if (!CssValue.Color(s[Prop.Color] ?? "#000", UiColor.Black, out var current))
			return null;
		if (prop == Prop.Color)
			return current;
		var v = prop == Prop.BackgroundColor ? s[prop] ?? "transparent" : s[prop] ?? s[Prop.BorderColor];
		return v == null ? current : CssValue.Color(v, current, out var c) ? c : null;
	}

	/// A restyle moved the element from `old` to `now`: starts or retargets what that animates.
	public void Start(Element e, Style old, Style next, float now)
	{
		if (_running.Count == 0 && next[Prop.TransitionDuration] == null)
			return;
		var shown = next.Keyword(Prop.Display) != "none";
		foreach (var prop in Animated)
		{
			var (a, b) = (Resolved(old, prop), Resolved(next, prop));
			if (a == b)
				continue;
			// From what is on screen: a hover that ends halfway eases back from there.
			var at = _running.FindIndex(r => r.Element == e && r.Prop == prop);
			if (at >= 0)
			{
				a = _running[at].At(now).Item1;
				_running.RemoveAt(at);
			}
			if (!shown || a is not { } was || b is not { } to || TimingOf(next, prop) is not { } timing)
				continue;
			// `transparent` is black only by name: a fade in or out keeps the visible colour.
			var (start, end) = (was.A <= 0 ? to with { A = 0 } : was, to.A <= 0 ? was with { A = 0 } : to);
			_running.Add(new Running(e, prop, start, end, now, timing));
		}
	}

	/// Writes each running transition's current colour into the render commands. The components already hold the
	/// target, so this frame's layout stays closed: a colour must not cost a solve per frame, and any relayout comes
	/// before this and gets painted over too.
	public void Tick(float now, UiLayoutContext layout, UiRenderCommands commands)
	{
		if (_running.Count == 0)
			return;
		_paints.Clear();
		_running.RemoveAll(r =>
		{
			var e = r.Element;
			if (!e.Alive || e.Style == null)
				return true;
			var (color, done) = r.At(now);
			color = e.Style.Hidden ? UiColor.Transparent : color with { A = color.A * e.Style.Opacity };
			if (r.Prop == Prop.BackgroundColor)
				_paints[(UiElementId.Of(e.Entity).Id, Part.Fill)] = color;
			else if (r.Prop != Prop.Color)
				// shortcut: a border's command has one colour, so sides of different colours fade as the last one's; give the command its sides if a page does that.
				_paints[(UiElementId.Of(e.Entity).Id, Part.Border)] = color;
			else
			{
				if (e.Kind == ElementKind.TextInput)
					_paints[(TextId(e.Part), Part.Text)] = color;
				foreach (var c in e.Dom.Children)
					if (c.Run is { } run)
						_paints[(TextId(run.Entity), Part.Text)] = color;
			}
			return done;
		});
		PaintCommands(commands.Buffer.AsSpan(0, commands.Count));
		// What the next publish copies, when a relayout came this frame.
		PaintCommands(layout.LastCommandsBuffer.AsSpan(0, layout.LastCommandsCount));
	}

	private static uint TextId(ulong entity) => Paint.ElementId.HashNumber(0, UiElementId.Of(entity).Id).Id;

	private void PaintCommands(Span<RenderCommand> commands)
	{
		foreach (ref var c in commands)
			switch (c.CommandType)
			{
				case RenderCommandType.Rectangle when _paints.TryGetValue((c.Id, Part.Fill), out var fill):
					c.Rectangle.BackgroundColor = fill;
					break;
				case RenderCommandType.Text when _paints.TryGetValue((c.Id, Part.Text), out var text):
					c.Text.TextColor = text;
					break;
				case RenderCommandType.Border when _paints.TryGetValue((c.Id, Part.Border), out var border):
					c.Border.Color = border;
					break;
			}
	}
}
