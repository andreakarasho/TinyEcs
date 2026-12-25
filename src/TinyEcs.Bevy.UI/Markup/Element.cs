using System.Numerics;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

internal enum ElementKind : byte
{
	Plain, Br, Img,
	/// `Part` is its glyph.
	TextInput,
	/// `Part` is its thumb.
	Range,
}

/// What a text run last got.
internal sealed class TextRunBox
{
	public ulong Entity;
	public string Text = "";
	public bool Styled, PointerNone, Ellipsis;
	public TextFont Font;
	public UiColor Color;
	public TextWrapKind Wrap;
	public Paint.TextAlignment Justify;
	public TextSpacing? Spacing;
}

/// A live element: the DOM node's entity, its style and what the world last got of both, so a restyle writes
/// only what moved.
internal sealed class Element
{
	public readonly DomNode Dom;
	public readonly Page Page;
	public readonly ulong Handle;
	/// 0 until its page's next sync; always 0 for `html` (styled for inheritance, not spawned).
	public ulong Entity;
	public bool Built;
	public Element? Parent;
	public List<Decl>? Inline;
	public ElementKind Kind;
	public ulong Part;
	/// Put there by a template clone or by generated markup.
	public bool Clone;
	/// A `::before` / `::after` box: no handle, no edit reaches it; its DOM node is its element's.
	public bool Generated;
	public List<DomNode> GeneratedRuns = NoRuns;
	private static readonly List<DomNode> NoRuns = new();
	public Element?[]? Pseudos;

	public Style? Style;
	public float RootFont = 16;

	// What the next sync has to do.
	public bool Stale = true, Apply = true, Boxes = true, Restyled;

	/// Holds inline content: laid out as a wrapping row.
	public bool InlineContent;
	public bool HasText;

	// Widget state: what code or the user last made it, and what the entity has.
	public bool Checked, Selected, Disabled, HasChecked, HasSelected, HasDisabled;
	public ElementState NextState, MovedState;
	public string? Value;
	public bool ValueDirty, LimitDirty;
	/// A masked field shown as typed, or the other way round, at the next sync.
	public bool? Mask;
	public float Number;
	public bool RangeDirty;
	public List<(Action<EntityCommands> Edit, bool FocusTarget)>? Ops;

	public OverlayBox? Overlay;
	public UiScrollbarLane? Lane;
	public Node CssNode;

	/// The entities under this one that the page put there, in order.
	public readonly List<ulong> Kids = new();

	// What the entity has (null: no such component).
	public Node? Node;
	public bool Interactive, RadioGroup, Imaged, ClipToParent, PointerNone, Scrolls;
	public UiColor? Background, Border;
	public BorderSideColors? Sides;
	public BorderRadius? Radius;
	public BoxShadow? Shadow;
	public BackdropBlur? Backdrop;
	public int? ZIndex;
	public bool Gradient;
	public GridTemplate? Template;
	public Style? TemplateStyle;
	public GridPlacement? Placement;
	public GridPlacementNames? PlacementNames;
	public (float Width, UiScrollbarStyle Style)? Bar;
	public UiScrollbarColors? BarColors;
	public TextFont FieldFont;
	public UiColor FieldColor;

	/// The label's control.
	public Element? LabelTarget;
	/// What its AccessibleLabel says.
	public string? Name;

	public Element(Page page, DomNode dom, ulong handle)
	{
		Page = page;
		Dom = dom;
		Handle = handle;
	}

	public bool Alive => Generated || Dom.Element == this && Page.Alive;
	public IEnumerable<Element> Children
	{
		get
		{
			foreach (var c in Dom.Children)
				if (c.Element is { } e)
					yield return e;
		}
	}
	/// What takes the focus: a text field's glyph.
	public ulong FocusTarget => Kind == ElementKind.TextInput ? Part : Entity;
}

/// A loaded page.
internal sealed class Page
{
	/// 0: not attached yet.
	public ulong Root;
	/// The document's handle: its body's, kept across reloads.
	public ulong Handle;
	public DomNode Dom = null!;
	public Element Html = null!, Body = null!;
	public StyleRules Rules = null!;
	/// What a `var()` in an inline style resolves against.
	public Dictionary<string, string> Vars = new();
	public string Base = "";
	public readonly Dictionary<string, Element> Ids = new();
	public Dictionary<string, DomNode> Templates = new();
	/// The files it was read from: itself, its sheets and fonts.
	public List<string> Sources = new();
	public bool Alive = true;

	/// Its elements, a parent before its children.
	public readonly List<Element> Order = new();
	public bool OrderDirty = true;
	/// Something to do at the next sync.
	public bool Dirty = true;
	/// Every element's style may have changed.
	public bool Full = true;
	/// An interaction state moved.
	public bool StatesMoved = true;
	/// Labels and radio groups may have changed.
	public bool LinksDirty = true;
	/// What controls and pictures are called may have changed.
	public bool NamesDirty = true;
	public readonly List<ulong> Dead = new();

	/// The file it reloads from.
	public string? File;
	public string[] Required = [];
	public List<(string Path, long Stamp)> Stamps = new();
	public float NextPoll;

	public Page(ulong root) => Root = root;
}
