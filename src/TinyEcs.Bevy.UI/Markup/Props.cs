namespace TinyEcs.Bevy.UI.Markup;

/// <summary>Every longhand the cascade knows; anything else is reported once and dropped.</summary>
public enum Prop : byte
{
	Display,
	Position,
	Top,
	Right,
	Bottom,
	Left,
	Width,
	Height,
	MinWidth,
	MinHeight,
	MaxWidth,
	MaxHeight,
	MarginTop,
	MarginRight,
	MarginBottom,
	MarginLeft,
	PaddingTop,
	PaddingRight,
	PaddingBottom,
	PaddingLeft,
	BorderTopWidth,
	BorderRightWidth,
	BorderBottomWidth,
	BorderLeftWidth,
	BorderTopStyle,
	BorderRightStyle,
	BorderBottomStyle,
	BorderLeftStyle,
	BorderColor,
	BorderTopColor,
	BorderRightColor,
	BorderBottomColor,
	BorderLeftColor,
	BorderTopLeftRadius,
	BorderTopRightRadius,
	BorderBottomRightRadius,
	BorderBottomLeftRadius,
	BackgroundColor,
	BackgroundImage,
	BackgroundRepeat,
	BackgroundSize,
	BackgroundPosition,
	Opacity,
	ScrollbarWidth,
	ScrollbarColor,
	Color,
	FontSize,
	FontFamily,
	FontWeight,
	FontStyle,
	LineHeight,
	LetterSpacing,
	TextAlign,
	WhiteSpace,
	Visibility,
	RowGap,
	ColumnGap,
	FlexDirection,
	FlexWrap,
	FlexGrow,
	FlexShrink,
	FlexBasis,
	JustifyContent,
	AlignItems,
	AlignSelf,
	Overflow,
	ZIndex,
	BoxShadow,
	BoxSizing,
	AspectRatio,
	GridTemplateColumns,
	GridTemplateRows,
	GridColumn,
	GridRow,
	GridColumnEnd,
	GridRowEnd,
	GridAutoRows,
	GridAutoColumns,
	GridAutoFlow,
	GridTemplateAreas,
	OverflowX,
	OverflowY,
	AlignContent,
	JustifyItems,
	JustifySelf,
	ScrollbarGutter,
	BorderLayout,
	ImageRotate,
	ImageSlice,
	Float,
	Clear,
	Direction,
	Content,
	TransitionProperty,
	TransitionDuration,
	TransitionTimingFunction,
	TransitionDelay,
	PointerEvents,
	TextOverflow,
	TextTransform,
	BackdropFilter,
}

public static class Props
{
	/// <summary>In <see cref="Prop"/> order.</summary>
	internal static readonly string[] Names =
	{
		"display", "position", "top", "right", "bottom", "left", "width", "height", "min-width", "min-height", "max-width", "max-height", "margin-top",
		"margin-right", "margin-bottom", "margin-left", "padding-top", "padding-right", "padding-bottom", "padding-left", "border-top-width",
		"border-right-width", "border-bottom-width", "border-left-width", "border-top-style", "border-right-style", "border-bottom-style",
		"border-left-style", "border-color", "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
		"border-top-left-radius", "border-top-right-radius", "border-bottom-right-radius", "border-bottom-left-radius", "background-color",
		"background-image", "background-repeat", "background-size", "background-position", "opacity", "scrollbar-width", "scrollbar-color", "color",
		"font-size", "font-family", "font-weight", "font-style", "line-height", "letter-spacing", "text-align", "white-space", "visibility", "row-gap",
		"column-gap", "flex-direction", "flex-wrap", "flex-grow", "flex-shrink", "flex-basis", "justify-content", "align-items", "align-self", "overflow",
		"z-index", "box-shadow", "box-sizing", "aspect-ratio", "grid-template-columns", "grid-template-rows", "grid-column", "grid-row", "grid-column-end",
		"grid-row-end", "grid-auto-rows", "grid-auto-columns", "grid-auto-flow", "grid-template-areas", "overflow-x", "overflow-y", "align-content",
		"justify-items", "justify-self", "scrollbar-gutter", "-ui-border-layout", "-ui-image-rotate", "-ui-image-slice", "float", "clear", "direction",
		"content", "transition-property", "transition-duration", "transition-timing-function", "transition-delay", "pointer-events", "text-overflow",
		"text-transform", "backdrop-filter",
	};

	internal static readonly int Count = Names.Length;

	private static readonly Dictionary<string, Prop> ByName = Index();

	private static Dictionary<string, Prop> Index()
	{
		var d = new Dictionary<string, Prop>();
		for (var i = 0; i < Names.Length; i++)
			d[Names[i]] = (Prop)i;
		return d;
	}

	/// <summary>Makes <paramref name="name"/> (a host's vendor prefix) another name of <paramref name="prop"/>.</summary>
	public static void Alias(string name, Prop prop) => ByName[name] = prop;

	internal static string Name(Prop p) => Names[(int)p];

	internal static bool TryGet(string name, out Prop prop) => ByName.TryGetValue(name, out prop);

	internal static bool Inherited(Prop p) => p is Prop.Color or Prop.FontSize or Prop.FontFamily or Prop.FontWeight or Prop.FontStyle or Prop.LineHeight or Prop.TextAlign or Prop.LetterSpacing or Prop.WhiteSpace or Prop.Visibility or Prop.Direction or Prop.PointerEvents or Prop.TextTransform;
}
