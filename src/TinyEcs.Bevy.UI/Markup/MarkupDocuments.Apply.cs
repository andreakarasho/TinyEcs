using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Widgets;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Markup;

/// The field values a sync writes in place.
internal sealed class FieldQueries : CompositeSystemParam
{
	public readonly Query<Data<MaskedText>> Masked;
	public readonly Query<Data<MultilineText>> Multiline;

	public FieldQueries()
	{
		Masked = Add(new Query<Data<MaskedText>>());
		Multiline = Add(new Query<Data<MultilineText>>());
	}
}

/// <summary>A text field's `placeholder` run, shown while the field is empty.</summary>
public struct MarkupPlaceholder { public ulong Field; }

// An element's components: its widget, once, and what its computed style says, when that changed.
public sealed partial class MarkupDocuments
{
	private void Construct(Commands commands, Element e, ITextMeasurer measurer)
	{
		e.Built = true;
		_byEntity[e.Entity] = e;
		var c = commands.Entity(e.Entity);
		c.Insert(new MarkupElement { Handle = e.Handle, Document = e.Page.Handle });
		var dom = e.Dom;
		if (dom.Id is { } id)
			c.Insert(new UiName(id));
		if (dom.Tag == "button")
			Control(c.Insert(new Button()), e);
		else if (e.Kind == ElementKind.Range)
		{
			WriteRange(c, e);
			Control(c.Insert(new Slider()).Insert(new SelfUpdate()), e);
			e.Part = commands.Spawn().Insert(Node.Default with { PositionType = PositionType.Absolute }).Insert(new SliderThumb()).InsertBundle(new UiControl()).Id;
			_byEntity[e.Part] = e;
		}
		else if (e.Kind == ElementKind.TextInput)
			Field(commands, e, measurer);
		else if (dom.Tag == "input" && InputType(dom) == "checkbox")
			Control(c.Insert(new Checkbox()).Insert(new SelfUpdate()), e);
		else if (dom.Tag == "input" && InputType(dom) == "radio")
			Control(c.Insert(new RadioButton()), e);
		var focus = commands.Entity(e.FocusTarget);
		// A control takes the keyboard by a press and by Tab; `tabindex` makes one of any element.
		var indexed = int.TryParse(dom.Attr("tabindex"), out var tab);
		if (indexed || e.Interactive)
			focus.Insert(new TabIndex(tab));
		if (e.Kind != ElementKind.TextInput && (indexed || e.Interactive))
			focus.Insert(new Focusable());
		if (dom.Attr("autofocus") != null)
			focus.Insert(new AutoFocus());
	}

	private static bool Vertical(DomNode d) => CssValue.Is(d.Attr("orient"), "vertical");

	private static void Control(EntityCommands c, Element e)
	{
		c.InsertBundle(new UiControl());
		e.Interactive = true;
	}

	private static void Pickable(EntityCommands c, Element e)
	{
		if (e.Interactive)
			return;
		e.Interactive = true;
		c.Insert(Interaction.None).Insert(new UiContainsByBounds());
	}

	private static void WriteRange(EntityCommands c, Element e)
	{
		c.Insert(RangeOf(e.Dom)).Insert(new SliderStep(Number(e.Dom, "step", 1))).Insert(new SliderValue(e.Number));
		e.RangeDirty = false;
	}

	/// A text field in the element (the hook's, else the UI's own), its placeholder and its limits.
	private void Field(Commands commands, Element e, ITextMeasurer measurer)
	{
		var s = e.Style!;
		var dom = e.Dom;
		var multiline = dom.Tag == "textarea";
		var lengths = Lengths(e);
		float Len(Prop p) => CssValue.Px(s[p], lengths, out var v) ? v : 0;
		var req = new TextFieldRequest
		{
			Frame = e.Entity,
			Font = FontOf(s),
			Color = TextColorOf(s),
			ColorValue = s[Prop.Color],
			Initial = e.Value ?? "",
			Masked = !multiline && InputType(dom) == "password",
			Multiline = multiline,
			ContentOffset = new Vector2(Len(Prop.PaddingLeft), Len(Prop.PaddingTop)),
			// A textarea wraps at its content box.
			WrapWidth = multiline ? (int)MathF.Max(0, Len(Prop.Width) - (s.Keyword(Prop.BoxSizing) == "border-box" ? Len(Prop.PaddingLeft) + Len(Prop.PaddingRight) : 0)) : 0,
			ClipWidth = !multiline && CssValue.SplitNumber(dom.Attr("data-clip-width"), out var clip, out _) ? (int)clip : 0,
		};
		var frame = commands.Entity(e.Entity);
		// `white-space: pre` / `nowrap` / `pre-wrap`: a code field (the host's code text engine lays it out;
		// `pre-wrap` soft-wraps it). The element is the text node, so CSS sizes it.
		var soft = s.Keyword(Prop.WhiteSpace) is "pre-wrap" or "break-spaces";
		if (multiline && (soft || StyleMap.Wrap(s) != TextWrapKind.Words))
		{
			frame.Insert(new Text(req.Initial)).Insert(req.Font).Insert(new TextColor(req.Color)).Insert(new TextWrap(soft ? TextWrapKind.Words : TextWrapKind.None))
				.Insert(new TextInput()).Insert(new EditableText { Multiline = true }).Insert(new UiNoWindowDrag()).Insert(Interaction.None);
			e.Part = e.Entity;
		}
		else
			e.Part = Hooks.TextField?.Invoke(commands, req) is { } own and not 0
				? own
				: UiTextField.Spawn(commands, TextEditMeasurer.For(measurer), frame, new UiTextFieldOptions
				{
					ContentOffset = req.ContentOffset, Font = req.Font, Color = req.Color, Initial = req.Initial, Masked = req.Masked,
					Multiline = multiline, WrapWidth = req.WrapWidth, ClipWidth = req.ClipWidth,
				});
		_byEntity[e.Part] = e;
		(e.Interactive, e.ValueDirty, e.FieldFont, e.FieldColor) = (true, false, req.Font, req.Color);
		// Dimmed text over the empty field (focused or not), never a pick target.
		if (dom.Attr("placeholder") is { } hint && !string.IsNullOrWhiteSpace(hint))
			commands.AddChild(e.Entity, commands.Spawn()
				.Insert(Node.Default with { PositionType = PositionType.Absolute, Left = Val.Px(req.ContentOffset.X), Top = Val.Px(req.ContentOffset.Y) })
				.Insert(new Text(hint)).Insert(req.Font).Insert(new TextColor(req.Color with { A = req.Color.A * 0.5f }))
				// As the glyph row: an absolute part without it escapes a scrolled list's clip.
				.Insert(new UiPointerEventsNone()).Insert(new ClipToParent()).Insert(new MarkupPlaceholder { Field = e.Handle }).Id);
		Limit(commands, e);
	}

	/// The field's `maxlength` and digits-only input.
	private static void Limit(Commands commands, Element e)
	{
		int.TryParse(e.Dom.Attr("maxlength"), out var max);
		var digits = CssValue.Is(e.Dom.Attr("type"), "number") || CssValue.Is(e.Dom.Attr("inputmode"), "numeric");
		if (max > 0 || digits)
			commands.Entity(e.Part).Insert(new TextLimit { MaxChars = Math.Max(0, max), DigitsOnly = digits });
		else
			commands.Entity(e.Part).Remove<TextLimit>();
	}

	/// The widget state code moved since the last sync.
	private static void SyncWidget(Commands commands, Element e, FieldQueries fields)
	{
		var c = commands.Entity(e.Entity);
		Flag<Checked>(c, ref e.HasChecked, e.Checked);
		Flag<Selected>(c, ref e.HasSelected, e.Selected);
		Flag<InteractionDisabled>(c, ref e.HasDisabled, e.Disabled);
		if (e.RangeDirty)
			WriteRange(c, e);
		if (e.ValueDirty)
		{
			e.ValueDirty = false;
			WriteField(commands, e.Part, e.Value ?? "", fields);
		}
		if (e.LimitDirty)
		{
			e.LimitDirty = false;
			Limit(commands, e);
		}
		if (e.Mask is { } masked)
		{
			e.Mask = null;
			var glyph = commands.Entity(e.Part);
			if (masked) glyph.Insert(new MaskedText { Value = e.Value ?? "", MaskChar = '*' });
			else glyph.Remove<MaskedText>().Insert(new Text(e.Value ?? ""));
		}
		if (e.Ops is { } ops)
		{
			e.Ops = null;
			foreach (var (op, focus) in ops)
				op(focus ? commands.Entity(e.FocusTarget) : c);
		}
	}

	private static void WriteField(Commands commands, ulong glyph, string value, FieldQueries fields)
	{
		if (fields.Masked.TryGet(glyph, out var masked))
		{
			var (_, m) = masked;
			m.Ref.Value = value;
			fields.Masked.SetChanged<MaskedText>(glyph);
		}
		else if (fields.Multiline.TryGet(glyph, out var lines))
		{
			var (_, m) = lines;
			m.Ref.Value = value;
			fields.Multiline.SetChanged<MultilineText>(glyph);
		}
		else
			commands.Entity(glyph).Insert(new Text(value));
	}

	// ── the style ───────────────────────────────────────────────────────────

	private LengthContext Lengths(Element e) => new(e.Style!.FontSize, e.RootFont, _viewport.X, _viewport.Y);

	private UiColor TextColorOf(Style s)
		=> s[Prop.Color] is not { } v ? UiColor.Black : CssValue.Color(v, UiColor.Black, out var c) ? c : Hooks.Color?.Invoke(v) ?? UiColor.Black;

	private TextFont FontOf(Style s)
	{
		var (bold, italic) = s.BoldItalic();
		return new TextFont
		{
			FontId = Hooks.Font?.Invoke(new FontRequest(s[Prop.FontFamily] ?? "sans-serif", s.FontSize, bold, italic)) ?? 0,
			Size = (ushort)Math.Clamp(MathF.Round(s.FontSize, MidpointRounding.AwayFromZero), 1, ushort.MaxValue),
		};
	}

	/// The CSS box with the code's over it and its scrollbar's strip.
	private static void WriteNode(Commands commands, Element e)
	{
		var n = e.CssNode;
		if (e.Overlay is { } o)
		{
			if (o.Hidden) n.Display = Display.None;
			if (o.Position is { } at) (n.Left, n.Top) = (Val.Px(at.X), Val.Px(at.Y));
			if (o.Width is { } w) n.Width = w;
		}
		// Here too, not only by the scrollbar plugin: a restyled list must not lay out a frame without its strip.
		if (e.Bar is { } bar && e.Lane == null)
			UiScrollbarPlugin.Reserve(ref n, new UiScrollbar { Width = bar.Width, Style = bar.Style });
		if (e.Node == n)
			return;
		e.Node = n;
		commands.Entity(e.Entity).Insert(n);
	}

	/// Inserts, replaces or removes the component when it isn't what the entity has.
	private static void Put<T>(EntityCommands c, ref T? has, T? want) where T : struct
	{
		if (EqualityComparer<T?>.Default.Equals(has, want))
			return;
		has = want;
		if (want is { } v) c.Insert(v);
		else c.Remove<T>();
	}

	private static void Flag<T>(EntityCommands c, ref bool has, bool want) where T : struct
	{
		if (has == want)
			return;
		has = want;
		if (want) c.Insert(default(T));
		else c.Remove<T>();
	}

	/// Writes the components of a computed style onto an element and its text runs.
	private void Project(Commands commands, Element e)
	{
		if (!e.Apply)
			return;
		e.Apply = false;
		var s = e.Style!;
		var c = commands.Entity(e.Entity);
		var lengths = Lengths(e);
		var n = StyleMap.Node(s, lengths, e.InlineContent);
		// As in CSS, an overflow ancestor clips an absolute box; `fixed` is the way out of it.
		Flag<ClipToParent>(c, ref e.ClipToParent, s.Keyword(Prop.Position) == "absolute");

		if (e.Kind == ElementKind.Br)
			// A full-width zero-height item: the wrapping row breaks there.
			n = Node.Default with { Width = Val.Percent(100), Height = Val.Px(0) };
		if (Image(commands, e, s, lengths) is { } size)
		{
			if (n.Width.IsAuto && n.Height.IsAuto) (n.Width, n.Height) = (Val.Px(size.X), Val.Px(size.Y));
			else if (n.Width.IsAuto != n.Height.IsAuto && size.Y > 0 && n.AspectRatio == 0) n.AspectRatio = size.X / size.Y;
		}
		// A button centres its label in a height taller than it, whatever the lines' own alignment.
		// shortcut: only inline content (text, icons), a block inside a button stays on top until one needs it.
		if (e.Dom.Tag == "button" && !e.Generated && e.InlineContent && n.FlexWrap == FlexWrap.Wrap)
			n.AlignContent ??= AlignContent.Center;
		e.CssNode = n;
		var radius = Paint(c, e, s, n, lengths);

		Flag<UiPointerEventsNone>(c, ref e.PointerNone, s.Keyword(Prop.PointerEvents) == "none");
		var z = int.TryParse(s[Prop.ZIndex], out var layer) ? layer : (int?)null;
		if (z != e.ZIndex)
		{
			e.ZIndex = z;
			if (z is { } v) c.Insert(new ZIndex(v));
			else c.Remove<ZIndex>();
		}
		Grid(c, e, s, lengths);
		Scroll(c, e, s, n, lengths);
		WriteNode(commands, e);

		var font = FontOf(s);
		TextSpacing? spacing = Hooks.FixedSpacing?.Invoke(font.FontId) == true ? null : StyleMap.Spacing(s);
		var color = s.Hidden ? UiColor.Transparent : Fade(TextColorOf(s), s.Opacity);
		if (e.Kind == ElementKind.Range)
			Thumb(commands, c, e, color, radius, s.Opacity);
		foreach (var run in e.Generated ? e.GeneratedRuns : e.Dom.Children)
			if (run.Run is { } box)
				WriteRunStyle(commands, box, font, color, s, spacing);
		if (e.Kind == ElementKind.TextInput)
		{
			// Only a change of the CSS reaches the glyph: a font or colour the host gave it stays until then.
			var glyph = commands.Entity(e.Part);
			if (!SameFont(e.FieldFont, font))
				glyph.Insert(e.FieldFont = font);
			if (e.FieldColor != color)
				glyph.Insert(new TextColor(e.FieldColor = color));
		}
		if (e.Generated)
			return;
		if (e.Dom.Attr("title") != null || e.Page.Rules.HoverTargets.Exists(t => t.Matches(e.Dom, MatchContext.Plain)))
			Pickable(c, e);
		Hooks.Apply?.Invoke(commands, new StyledElement(e, e.Page.Rules, font, color));
	}

	/// The hook's picture of an `img` or a `background-image` and its natural size, which (unlike in a browser) sizes
	/// an auto box.
	private Vector2? Image(Commands commands, Element e, Style s, in LengthContext lengths)
	{
		var src = e.Kind == ElementKind.Img ? e.Dom.Attr("src") : CssValue.Url(s[Prop.BackgroundImage]);
		if (src == null || Hooks.Image == null)
		{
			if (e.Imaged)
				Hooks.ClearImage?.Invoke(commands, e.Entity);
			e.Imaged = false;
			return null;
		}
		e.Imaged = true;
		var fit = ImageFit.Parse(s, lengths);
		var repeat = s.Keyword(Prop.BackgroundRepeat);
		var size = Hooks.Image(commands, e.Entity, new ImageRequest
		{
			Src = src, Base = e.Page.Base, Opacity = s.Hidden ? 0 : s.Opacity, Fit = fit,
			OneRow = repeat == "repeat-x", OneColumn = repeat == "repeat-y",
			Repeat = repeat is "repeat" or "repeat-x" or "repeat-y" or "round" or "space",
		});
		// A sliced image is a frame for whatever box it gets: it has no size of its own.
		return fit.Slice > 0 ? null : size;
	}

	private static UiColor Fade(UiColor c, float opacity) => c with { A = c.A * opacity };

	/// Background, borders, radius and shadow. Returns the radius.
	private BorderRadius Paint(EntityCommands c, Element e, Style s, in Node n, in LengthContext lengths)
	{
		var hidden = s.Hidden;
		var current = TextColorOf(s);
		// A colour a transition can reach keeps its rectangle, or there is nothing to paint the fade on.
		UiColor? Shown(UiColor x, Prop p) => hidden ? null : x.A > 0 ? Fade(x, s.Opacity) : Transitions.TimingOf(s, p) != null ? x with { A = Transitions.FadeFloor } : null;

		var back = CssValue.Color(s[Prop.BackgroundColor] ?? "transparent", current, out var b) ? Shown(b, Prop.BackgroundColor) : null;
		if (back != e.Background)
		{
			e.Background = back;
			if (back is { } v) c.Insert(new BackgroundColor(v));
			else c.Remove<BackgroundColor>();
		}
		var gradients = hidden ? null : StyleMap.Gradients(s, current, s.Opacity);
		if (gradients != null) c.Insert(new UiGradient(gradients));
		else if (e.Gradient) c.Remove<UiGradient>();
		e.Gradient = gradients != null;

		// A side's colour: its longhand, else `border-color`, else currentColor (transparent: none).
		UiColor Side(Prop p) => ((s[p] ?? s[Prop.BorderColor]) is not { } v ? Shown(current, p) : CssValue.Color(v, current, out var x) ? Shown(x, p) : null) ?? UiColor.Transparent;
		UiColor? border = null;
		BorderSideColors? sides = null;
		if (n.Border.Left.Value > 0 || n.Border.Right.Value > 0 || n.Border.Top.Value > 0 || n.Border.Bottom.Value > 0)
		{
			var each = new BorderSideColors { Top = Side(Prop.BorderTopColor), Right = Side(Prop.BorderRightColor), Bottom = Side(Prop.BorderBottomColor), Left = Side(Prop.BorderLeftColor) };
			border = each.Top.A > 0 ? each.Top : each.Right.A > 0 ? each.Right : each.Bottom.A > 0 ? each.Bottom : each.Left.A > 0 ? each.Left : null;
			if (border != null && (each.Right != each.Top || each.Bottom != each.Top || each.Left != each.Top))
				sides = each;
		}
		if (border != e.Border)
		{
			e.Border = border;
			if (border is { } v) c.Insert(new BorderColor(v));
			else c.Remove<BorderColor>();
		}
		Put(c, ref e.Sides, sides);
		var radius = StyleMap.Radius(s, lengths);
		Put(c, ref e.Radius, radius == default ? null : radius);
		Put(c, ref e.Shadow, !hidden && StyleMap.Shadow(s, lengths, current) is { } shadow ? shadow with { Color = Fade(shadow.Color, s.Opacity) } : null);
		Put(c, ref e.Backdrop, hidden || s.Opacity <= 0 ? null : StyleMap.Backdrop(s, lengths));
		return radius;
	}

	private static void Grid(EntityCommands c, Element e, Style s, in LengthContext lengths)
	{
		if (e.TemplateStyle == null || !StyleMap.SameTemplate(e.TemplateStyle, s))
		{
			e.TemplateStyle = s;
			Put(c, ref e.Template, StyleMap.Template(s, lengths));
		}
		var (placement, names) = StyleMap.Placement(s);
		Put(c, ref e.Placement, placement);
		Put(c, ref e.PlacementNames, names);
	}

	/// `overflow: scroll|auto`: a scroll box with the UI's scrollbar (`scrollbar-width: none` hides it).
	private void Scroll(EntityCommands c, Element e, Style s, in Node n, in LengthContext lengths)
	{
		var scrolls = n.ScrollsX || n.ScrollsY;
		if (scrolls && !e.Scrolls)
		{
			c.Insert(new ScrollPosition());
			if (Hooks.WheelStep > 0)
				c.Insert(new UiWheelStep { Pixels = Hooks.WheelStep });
		}
		e.Scrolls |= scrolls;
		var width = s.Keyword(Prop.ScrollbarWidth);
		(float Width, UiScrollbarStyle Style)? bar = scrolls && width != "none" ? (CssValue.Px(width, lengths, out var px) ? px : 0, StyleMap.BarStyle(s)) : null;
		if (bar != e.Bar)
		{
			e.Bar = bar;
			if (bar is { } v) c.Insert(new UiScrollbar { Width = v.Width, Style = v.Style });
			else c.Remove<UiScrollbar>();
		}
		Put(c, ref e.BarColors, scrolls ? StyleMap.BarColors(s, CssValue.Color(s[Prop.Color], UiColor.Black, out var current) ? current : UiColor.Black) : null);
	}

	private static bool SameFont(in TextFont a, in TextFont b) => a.FontId == b.FontId && a.Size == b.Size;

	private static void WriteRunStyle(Commands commands, TextRunBox run, TextFont font, UiColor color, Style s, TextSpacing? spacing)
	{
		var wrap = StyleMap.Wrap(s);
		var ellipsis = s.Keyword(Prop.TextOverflow) == "ellipsis";
		var justify = s.Keyword(Prop.TextAlign) switch { "center" => TextAlignment.Center, "right" or "end" => TextAlignment.Right, _ => TextAlignment.Left };
		var c = commands.Entity(run.Entity);
		if (!run.Styled || !SameFont(run.Font, font)) c.Insert(run.Font = font);
		if (!run.Styled || run.Color != color) c.Insert(new TextColor(run.Color = color));
		if (!run.Styled || run.Wrap != wrap || run.Ellipsis != ellipsis) c.Insert(new TextWrap(run.Wrap = wrap) { Ellipsis = run.Ellipsis = ellipsis });
		if (run.Justify != justify)
		{
			run.Justify = justify;
			if (justify == TextAlignment.Left) c.Remove<TextJustify>();
			else c.Insert(new TextJustify(justify));
		}
		Put(c, ref run.Spacing, spacing);
		Flag<UiPointerEventsNone>(c, ref run.PointerNone, s.Keyword(Prop.PointerEvents) == "none");
		run.Styled = true;
	}

	/// A range's thumb: the `data-thumb` image (its length along the track), else a box in `color`; it has no CSS of
	/// its own, so it takes the input's `border-radius` (a round knob).
	private void Thumb(Commands commands, EntityCommands range, Element e, UiColor color, BorderRadius radius, float opacity)
	{
		var size = e.Dom.Attr("data-thumb") is { } art
			? Hooks.Image?.Invoke(commands, e.Part, new ImageRequest { Src = art, Base = e.Page.Base, Opacity = opacity, Fit = ImageFit.Stretch })
			: null;
		var thumb = commands.Entity(e.Part);
		if (size == null) thumb.Insert(new BackgroundColor(color));
		else thumb.Remove<BackgroundColor>();
		thumb.Insert(radius);
		var vertical = Vertical(e.Dom);
		range.Insert(new Slider
		{
			ThumbLength = size is { } v ? vertical ? v.Y : v.X : 0,
			Orientation = vertical ? ScrollbarOrientation.Vertical : ScrollbarOrientation.Horizontal,
		});
	}
}
