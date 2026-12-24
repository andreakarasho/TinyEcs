using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: a text in the world of the 2D cameras. It gets a <see cref="Transform"/>, a <see cref="Visibility"/>, an
/// <see cref="Anchor"/>, <see cref="Bounds2d"/> and a <see cref="TextLayoutInfo"/> too; give it <see cref="TextBounds"/> to
/// wrap it. Write it in place through a query's <c>.Ref</c>: no <c>SetChanged</c> is needed. Not for an entity with a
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

/// <summary>Where the lines of a <see cref="Text2d"/> lie in its width.</summary>
public enum Justify : byte
{
	/// <summary>They begin at the left.</summary>
	Left,
	/// <summary>In the middle.</summary>
	Center,
	/// <summary>They end at the right.</summary>
	Right,
}

internal static class JustifyExtensions
{
	/// <summary>Where a line begins that leaves so much room in the width; below 0 it is wider.</summary>
	public static float Shift(this Justify justify, float room) => room * justify switch { Justify.Center => 0.5f, Justify.Right => 1, _ => 0 };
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

	// What was laid out: all may be written again before it is drawn.
	internal Font? Font;
	internal string Text;
	internal float FontSize;
	/// <summary>Its lines in <see cref="TextLines"/>, as long as that has the same <see cref="Frame"/>.</summary>
	internal int First, Count;
	internal int Frame;
}

/// <summary>Resource: the lines of every <see cref="Text2d"/> of the frame.</summary>
internal sealed class TextLines
{
	public readonly List<TextLine> All = [];
	/// <summary>Another one after each <see cref="LayOut"/>. A text that this did not reach, as it lost a component or got one back later, has an older one.</summary>
	public int Frame { get; private set; }
	private readonly List<TextLine> _own = [];
	private bool _reported;

	// shortcut: every text is laid out and placed in every frame, 1.5 ms for 10,000 letters, keep what did not change when a game shows many more.
	public void LayOut(App app, Query<Data<Read<Text2d>, Read<Anchor>, Read<TextBounds>, TextLayoutInfo, Bounds2d>, Optional<TextBounds>> texts, Assets<Font> fonts)
	{
		All.Clear();
		Frame++;
		foreach (var (textPtr, anchor, bounds, info, box) in texts)
		{
			ref readonly var text = ref textPtr.Ref.Value;
			info.Ref = default;
			box.Ref = default;
			if (string.IsNullOrEmpty(text.Value) || !(text.FontSize > 0 && float.IsFinite(text.FontSize)))
				continue;
			if (!fonts.TryGet(text.Font, out var font))
			{
				if (text.Font == default && !_reported)
				{
					_reported = true;
					app.ReportError(nameof(Text2d), new InvalidOperationException("A Text2d has no Font, so it is not drawn: set it to a handle of Assets<Font>."));
				}
				continue;
			}

			var limits = bounds.IsValid() ? bounds.Ref.Value : default;
			var (width, height) = (Finite(limits.Width), Finite(limits.Height));
			// 0 or less would be no limit to the breaker.
			LineBreaker.Break(font, text.Value, text.FontSize, 0, width is { } limit ? MathF.Max(limit, float.Epsilon) : 0, _own);
			var lineHeight = font.LineHeight(text.FontSize);
			var count = _own.Count;
			while (count > 0 && (count - 1) * lineHeight >= height)
				count--;
			var lines = CollectionsMarshal.AsSpan(_own)[..count];
			var widest = 0f;
			foreach (ref readonly var line in lines)
				widest = MathF.Max(widest, line.Width);

			var size = Vector2.Max(new(width ?? widest, height ?? count * lineHeight), Vector2.Zero);
			info.Ref = new() { Size = size, Font = font, Text = text.Value, FontSize = text.FontSize, First = All.Count, Count = count, Frame = Frame };
			box.Ref = SpriteSlices.Bounds(size, anchor.Ref.Value.Value);
			var corner = new Vector2(box.Ref.Min.X, box.Ref.Max.Y);
			// And around what reaches out of its box, or that is gone while it is still in view.
			foreach (ref readonly var line in lines)
			{
				var left = text.Justify.Shift(size.X - line.Width);
				box.Ref.Min.X = MathF.Min(box.Ref.Min.X, corner.X + left);
				box.Ref.Max.X = MathF.Max(box.Ref.Max.X, corner.X + left + line.Width);
			}
			box.Ref.Min.Y = MathF.Min(box.Ref.Min.Y, corner.Y - count * lineHeight);
			All.AddRange(lines);
		}

		static float? Finite(float? size) => size is { } value && float.IsFinite(value) ? size : null;
	}
}
