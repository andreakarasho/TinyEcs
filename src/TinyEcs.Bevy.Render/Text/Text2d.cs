using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: a text in the world of the 2D cameras. It gets a <see cref="Transform"/>, a <see cref="Visibility"/>, an
/// <see cref="Anchor"/>, <see cref="Bounds2d"/> and a <see cref="TextLayoutInfo"/> too; give it <see cref="TextBounds"/> to
/// wrap it, and children with a <see cref="Text2dSpan"/> to write parts of it otherwise. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c> is needed. Not for an entity with a
/// <see cref="Sprite"/> or a <see cref="Mesh2d"/>: those have bounds of their own, so make it a child.
/// </summary>
public struct Text2d
{
	/// <summary>The text. <c>\n</c> and <c>\r\n</c> begin a new line.</summary>
	public string Value;
	/// <summary>What it is written with. Nothing is drawn while there is none, or while it names a font that is not there.</summary>
	public Handle<Font> Font;
	/// <summary>Height of a line in world units, from the ascender of the <see cref="Font"/> to its descender; 20 by default.</summary>
	public float FontSize;
	/// <summary>White by default.</summary>
	public Color Color;
	/// <summary>Where lines lie that are shorter than the widest, or than the <see cref="TextBounds"/>.</summary>
	public Justify Justify;

	/// <summary>No text, white and 20 high. <c>default(Text2d)</c> is transparent and has no size instead.</summary>
	public Text2d() : this("") { }

	/// <summary>A white text, 20 high.</summary>
	public Text2d(string value) => (Value, FontSize, Color) = (value, 20, Color.White);
}

/// <summary>
/// Component: goes on with the text of its parent, a <see cref="Text2d"/> or another span, where that ends: after the spans of children before it. It has no place of its own, and needs none of the components
/// of a text. Write it in place, without <c>SetChanged</c>.
/// </summary>
public struct Text2dSpan
{
	/// <summary>The text. <c>\n</c> and <c>\r\n</c> begin a new line, and nothing comes between it and the text before it.</summary>
	public string Value;
	/// <summary>What it is written with; null for the font of its parent.</summary>
	public Handle<Font>? Font;
	/// <summary>As <see cref="Text2d.FontSize"/>; null for that of its parent. All letters of a line stand on one height.</summary>
	public float? FontSize;
	/// <summary>Null for the colour of its parent.</summary>
	public Color? Color;

	/// <summary>As its parent.</summary>
	public Text2dSpan(string value) => Value = value;
}

/// <summary>Where the lines of a <see cref="Text2d"/> lie in its width.</summary>
public enum Justify : byte
{
	/// <summary>They begin at the left.</summary>
	Left,
	/// <summary>In the middle.</summary>
	Center,
	/// <summary>They end at the right.</summary>
	Right,
	/// <summary>From the left to the right: the spaces of a line are widened. The last line of a paragraph, and one of a single word, is as with <see cref="Start"/>. Only text that wraps in <see cref="TextBounds"/> has others.</summary>
	Justified,
	/// <summary>Where the text begins: at the right for a paragraph whose first letter goes from right to left, as in Hebrew, else at the left.</summary>
	Start,
	/// <summary>Where the text ends: on the other side.</summary>
	End,
}

internal static class JustifyExtensions
{
	/// <summary>Where a line begins that leaves so much room in the width; below 0 it is wider.</summary>
	public static float Shift(this Justify justify, float room, bool isRightToLeft) => room * justify switch
	{
		Justify.Center => 0.5f,
		Justify.Right => 1,
		Justify.End => isRightToLeft ? 0 : 1,
		Justify.Start or Justify.Justified => isRightToLeft ? 1 : 0,
		_ => 0,
	};
}

/// <summary>
/// Component: the size of the box that a <see cref="Text2d"/> is laid out in, in its own space. Its <see cref="Anchor"/> and
/// <see cref="Justify"/> refer to this box; on a side without a size it is as large as the text.
/// </summary>
public struct TextBounds
{
	/// <summary>Lines break at spaces to stay within it, and a longer word breaks between letters. Null: they end only at a line break.</summary>
	public float? Width;
	/// <summary>Lines that begin below it are not drawn; one that begins above it is drawn whole. Null: all are.</summary>
	public float? Height;
}

/// <summary>Component: how a <see cref="Text2d"/> was laid out in this frame. Computed in <see cref="VisibilitySystems.CalculateBounds"/>.</summary>
public struct TextLayoutInfo
{
	/// <summary>Of its box, in its own space, as for a plate behind it. 0 while its font is not there.</summary>
	public Vector2 Size { get; internal set; }

	/// <summary>Its lines in <see cref="TextLines"/>, as long as that has the same <see cref="Frame"/>.</summary>
	internal int First, Count;
	/// <summary>The same for its letters and runs, as all may be written again before it is drawn. Lines and runs count from its own first letter.</summary>
	internal int FirstLetter, Letters, FirstRun, Runs;
	/// <summary>The box of its lines, in its own space: they may fill only a part of <see cref="Size"/>, or reach out of it. Nothing without lines.</summary>
	internal Bounds2d Written;
	internal int Frame;
}

/// <summary>Resource: the lines of every <see cref="Text2d"/> of the frame.</summary>
internal sealed class TextLines
{
	public readonly List<TextLine> All = [];
	public readonly List<char> Letters = [];
	public readonly List<TextRun> Runs = [];
	/// <summary>Another one after each <see cref="LayOut"/>. A text that this did not reach, as it lost a component or got one back later, has an older one.</summary>
	public int Frame { get; private set; }
	private readonly List<TextLine> _own = [];
	private readonly BidiText _bidi = new();
	private bool _reported;
	// Of the text that is laid out: a font is not there.
	private bool _waits;

	// shortcut: every text is laid out and placed in every frame, 1.5 ms for 10,000 letters, keep what did not change when a game shows many more.
	public void LayOut(
		App app, Query<Data<Read<Text2d>, Read<Anchor>, Read<TextBounds>, Read<Children>, TextLayoutInfo, Bounds2d>, Filter<Optional<TextBounds>, Optional<Children>>> texts,
		Query<View<Text2dSpan, Children>, Filter<Optional<Children>, Without<Text2d>>> spans, Assets<Font> fonts)
	{
		All.Clear();
		Letters.Clear();
		Runs.Clear();
		Frame++;
		foreach (var (textPtr, anchor, bounds, children, info, box) in texts)
		{
			ref readonly var text = ref textPtr.Ref.Value;
			info.Ref = default;
			box.Ref = default;
			var (firstLetter, firstRun) = (Letters.Count, Runs.Count);
			_waits = false;
			Add(app, firstLetter, text.Value, text.Font, text.FontSize, null, fonts);
			if (children.IsValid())
				AddSpans(app, firstLetter, children.Ref.Value, text.Font, text.FontSize, null, spans, fonts);
			if (_waits || Runs.Count == firstRun)
			{
				CollectionsMarshal.SetCount(Letters, firstLetter);
				CollectionsMarshal.SetCount(Runs, firstRun);
				continue;
			}
			var letters = CollectionsMarshal.AsSpan(Letters)[firstLetter..];
			var runs = CollectionsMarshal.AsSpan(Runs)[firstRun..];

			var limits = bounds.IsValid() ? bounds.Ref.Value : default;
			var (width, height) = (Finite(limits.Width), Finite(limits.Height));
			// 0 or less would be no limit to the breaker.
			LineBreaker.Break(runs, letters, 0, width is { } limit ? MathF.Max(limit, float.Epsilon) : 0, _own);
			var lines = CollectionsMarshal.AsSpan(_own);
			LineBreaker.Measure(runs, lines);
			var (count, widest, high) = (0, 0f, 0f);
			// Less a little, as sums are rounded: a line that begins where the box ends is not in it.
			for (; count < lines.Length && !(high >= height - 1e-3f * lines[count].Height); count++)
			{
				widest = MathF.Max(widest, lines[count].Width);
				high += lines[count].Height;
			}
			lines = lines[..count];
			if (_bidi.Resolve(letters))
				foreach (ref var line in lines)
					line.IsRightToLeft = line.Length > 0 && _bidi.IsRightToLeft(line.Start);

			var size = Vector2.Max(new(width ?? widest, height ?? high), Vector2.Zero);
			var corner = new Vector2(-0.5f, 0.5f) * size - anchor.Ref.Value.Value * size;
			Bounds2d written = new() { Min = new(float.PositiveInfinity, corner.Y - high), Max = new(float.NegativeInfinity, corner.Y) };
			foreach (ref readonly var line in lines)
			{
				var isWide = text.Justify == Justify.Justified && line.IsWrapped;
				var left = corner.X + text.Justify.Shift(size.X - line.Width, line.IsRightToLeft);
				written.Min.X = MathF.Min(written.Min.X, isWide ? MathF.Min(corner.X, left) : left);
				written.Max.X = MathF.Max(written.Max.X, isWide ? MathF.Max(corner.X + size.X, left + line.Width) : left + line.Width);
			}
			info.Ref = new()
			{
				Written = written,
				Size = size, First = All.Count, Count = count, FirstLetter = firstLetter, Letters = letters.Length, FirstRun = firstRun, Runs = runs.Length, Frame = Frame,
			};
			box.Ref = SpriteSlices.Bounds(size, anchor.Ref.Value.Value);
			// And around what reaches out of its box, or that is gone while it is still in view.
			box.Ref = new() { Min = Vector2.Min(box.Ref.Min, written.Min), Max = Vector2.Max(box.Ref.Max, written.Max) };
			All.AddRange(lines);
		}

		static float? Finite(float? size) => size is { } value && float.IsFinite(value) ? size : null;
	}

	/// <summary>Adds the spans of an entity, each before those in it. It ends: nothing is the child of two, and what has no <see cref="Text2dSpan"/> or is a text itself is passed over.</summary>
	private void AddSpans(
		App app, int firstLetter, in Children children, Handle<Font> font, float fontSize, Color? color,
		Query<View<Text2dSpan, Children>, Filter<Optional<Children>, Without<Text2d>>> spans, Assets<Font> fonts)
	{
		foreach (var child in children)
		{
			if (!spans.TryGet(child, out var row))
				continue;
			var (_, span, below) = row;
			var (ownFont, ownSize, ownColor) = (span.Ref.Font ?? font, span.Ref.FontSize ?? fontSize, span.Ref.Color ?? color);
			Add(app, firstLetter, span.Ref.Value, ownFont, ownSize, ownColor, fonts);
			if (below.IsValid())
				AddSpans(app, firstLetter, below.Ref, ownFont, ownSize, ownColor, spans, fonts);
		}
	}

	private void Add(App app, int firstLetter, string? value, Handle<Font> handle, float fontSize, Color? color, Assets<Font> fonts)
	{
		if (string.IsNullOrEmpty(value) || !(fontSize > 0 && float.IsFinite(fontSize)))
			return;
		if (!fonts.TryGet(handle, out var font))
		{
			_waits = true;
			if (handle == default && !_reported)
			{
				_reported = true;
				app.ReportError(nameof(Text2d), new InvalidOperationException("A Text2d has no Font, so it is not drawn: set it to a handle of Assets<Font>."));
			}
			return;
		}
		Letters.AddRange(value.AsSpan());
		Runs.Add(new() { End = Letters.Count - firstLetter, Font = font, FontSize = fontSize, Handle = handle, Color = color });
	}
}
