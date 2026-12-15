using System.Numerics;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// <summary>What the host resolves that the UI can't know. A hook may put components on the entity it is given
/// (its commands apply before the layout); it must not edit the markup.</summary>
public sealed class MarkupHooks
{
	/// <summary>Draws an image on the entity and returns its natural size (null: the box keeps its CSS size, e.g. the
	/// pixels aren't in yet). Called at each restyle of an `img` (its src) or of an element with a
	/// `background-image`. Absent: images are empty boxes.</summary>
	public Func<Commands, ulong, ImageRequest, Vector2?>? Image;
	/// <summary>Removes what <see cref="Image"/> put on the entity.</summary>
	public Action<Commands, ulong>? ClearImage;
	/// <summary>The font id of a request. Absent: 0.</summary>
	public Func<FontRequest, ushort>? Font;
	/// <summary>True for a font whose lines and letters sit where its file has them: `line-height` and
	/// `letter-spacing` do nothing on it.</summary>
	public Func<ushort, bool>? FixedSpacing;
	/// <summary>Registers a sheet's `@font-face` (`src` relative to the 2nd argument, the sheet's folder); returns the
	/// font file, which the page then watches like its sheets.</summary>
	public Func<CssAtRule, string, string?>? FontFace;
	/// <summary>A `color` the CSS parser doesn't know.</summary>
	public Func<string, UiColor?>? Color;
	/// <summary>Runs after every apply of an element's style: the host maps what CSS can't say in the UI's own
	/// components (its tooltip, its widget components).</summary>
	public Action<Commands, StyledElement>? Apply;
	/// <summary>Builds a text field in its frame; returns the glyph entity holding its value (<see cref="Text"/>,
	/// <see cref="MaskedText"/> or <see cref="MultilineText"/>), 0 for the UI's own <see cref="UiTextField"/>.</summary>
	public Func<Commands, TextFieldRequest, ulong>? TextField;
	/// <summary>True for an element whose text, when code writes it, isn't the page's but the host's own format: its
	/// whitespace isn't collapsed.</summary>
	public Func<DomNode, bool>? KeepSpaces;
	/// <summary>A scroll box's pixels per wheel notch; 0: the UI's own (<see cref="UiWheelRoutingPlugin"/>).</summary>
	public float WheelStep;
}

/// <summary>An image to draw.</summary>
public readonly struct ImageRequest
{
	/// <summary>The `src` or the `url(...)` address.</summary>
	public required string Src { get; init; }
	/// <summary>What a relative address resolves against (a folder).</summary>
	public required string Base { get; init; }
	/// <summary>`background-repeat: repeat`: tile the box instead of drawing the image once.</summary>
	public bool Repeat { get; init; }
	/// <summary>With <see cref="Repeat"/>: `repeat-x` / `repeat-y`, one row or column of tiles.</summary>
	public bool OneRow { get; init; }
	public bool OneColumn { get; init; }
	/// <summary>The element's effective `opacity` (its ancestors' included).</summary>
	public float Opacity { get; init; }
	public ImageFit Fit { get; init; }
}

public readonly record struct FontRequest(string Family, float Size, bool Bold, bool Italic);

/// <summary>A text field to build.</summary>
public sealed class TextFieldRequest
{
	/// <summary>The `input` / `textarea` element: the field's frame.</summary>
	public ulong Frame;
	public TextFont Font;
	public UiColor Color;
	/// <summary>The raw CSS `color` (a host value included).</summary>
	public string? ColorValue;
	public string Initial = "";
	/// <summary>`type=password`.</summary>
	public bool Masked;
	/// <summary>`textarea`.</summary>
	public bool Multiline;
	/// <summary>The padding: where the text starts in the frame.</summary>
	public Vector2 ContentOffset;
	/// <summary>Multiline: the content box's width in px (0: unknown).</summary>
	public int WrapWidth;
	/// <summary>Single line: `data-clip-width`, the glyph row's fixed width in px; 0: none.</summary>
	public int ClipWidth;
}

/// <summary>A box code places every frame without a restyle (it follows the world or the cursor): its position,
/// width and visibility win over the CSS, the rest stays the CSS's.</summary>
public readonly record struct OverlayBox(Vector2? Position = null, Val? Width = null, bool Hidden = false);

/// <summary>An element whose style was just applied.</summary>
public readonly struct StyledElement
{
	private readonly Element _e;
	private readonly StyleRules _rules;

	internal StyledElement(Element e, StyleRules rules, TextFont font, UiColor color)
	{
		_e = e;
		_rules = rules;
		Font = font;
		Color = color;
	}

	public ulong Entity => _e.Entity;
	public ulong Handle => _e.Handle;
	public string Tag => _e.Dom.Tag;
	/// <summary>The text runs' font and colour.</summary>
	public TextFont Font { get; }
	public UiColor Color { get; }
	public Style Style => _e.Style!;
	/// <summary>A text field's glyph, else 0.</summary>
	public ulong Field => _e.Kind == ElementKind.TextInput ? _e.Part : 0;
	/// <summary>The entities of its text runs.</summary>
	public IEnumerable<ulong> Texts
	{
		get
		{
			foreach (var c in _e.Generated ? _e.GeneratedRuns : _e.Dom.Children)
				if (c.Run is { Entity: not 0 } r)
					yield return r.Entity;
		}
	}

	public string? Attr(string name) => _e.Dom.Attr(name);

	/// <summary>A computed property (longhand) as written.</summary>
	public string? Property(string name) => _e.Style!.Get(name);

	/// <summary>A computed property of the element in other states: Hover | Active is its pressed look, None its plain
	/// look (its ancestors keep their states).</summary>
	public string? PropertyWhen(ElementState states, string name)
		=> _rules.Compute(_e.Dom, _e.Inline, _e.Parent?.Style, _e.RootFont, new MatchContext(_e.Dom, states))!.Get(name);
}
