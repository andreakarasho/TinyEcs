using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>From the layout's space, <c>LogicalSize * UiScale</c> wide, to the pixels of the output it fills.</summary>
internal struct UiSpace
{
	public Vector2 PixelsPerUnit;
	/// <summary>What a window is moved by to have its corner on a whole pixel.</summary>
	public Vector2 Offset;

	public readonly Vector2 ToPixels(Vector2 point) => point * PixelsPerUnit + Offset;

	public static UiSpace From(Vector2 logical, Vector2 physical, float uiScale)
		=> new() { PixelsPerUnit = physical / (logical * Usable(uiScale)) };

	/// <summary>A scale as the layout takes it (its LayoutSystem.Usable): 0.01 for 0, a NaN and what is endless.</summary>
	public static float Usable(float scale) => scale is > 0.01f and < float.PositiveInfinity ? scale : 0.01f;
}

/// <summary>What is painted behind the letters of a text, under and through them.</summary>
internal struct TextDecoration
{
	public UiColor Background;
	public bool IsUnderlined, IsStruckThrough;
	/// <summary>Null for the colour of the text.</summary>
	public UiColor? Underline, Strikethrough;
}

/// <summary>System parameter: the texts that have some.</summary>
internal sealed class TextDecorations : CompositeSystemParam
{
	private readonly Query<View<TextBackgroundColor>> _backgrounds;
	private readonly Query<View<Text, UnderlineColor>, Filter<With<Underline>, Optional<UnderlineColor>>> _underlined;
	private readonly Query<View<Text, StrikethroughColor>, Filter<With<Strikethrough>, Optional<StrikethroughColor>>> _struckThrough;

	public TextDecorations()
	{
		_backgrounds = Add(new Query<View<TextBackgroundColor>>());
		_underlined = Add(new Query<View<Text, UnderlineColor>, Filter<With<Underline>, Optional<UnderlineColor>>>());
		_struckThrough = Add(new Query<View<Text, StrikethroughColor>, Filter<With<Strikethrough>, Optional<StrikethroughColor>>>());
	}

	public void CopyTo(Dictionary<uint, TextDecoration> all)
	{
		all.Clear();
		foreach (var (entity, color) in _backgrounds)
			Of(entity.Ref).Background = color.Ref.Value;
		foreach (var (entity, _, color) in _underlined)
		{
			ref var own = ref Of(entity.Ref);
			(own.IsUnderlined, own.Underline) = (true, color.IsValid() ? color.Ref.Value : null);
		}
		foreach (var (entity, _, color) in _struckThrough)
		{
			ref var own = ref Of(entity.Ref);
			(own.IsStruckThrough, own.Strikethrough) = (true, color.IsValid() ? color.Ref.Value : null);
		}

		ref TextDecoration Of(ulong entity) => ref CollectionsMarshal.GetValueRefOrAddDefault(all, SelfEditGeometry.TextElementId(SelfEditGeometry.NodeElementId(entity)), out _);
	}
}

/// <summary>What the UI publishes in a frame, copied for the painter. Boxes are in the layout's space.</summary>
internal sealed class ExtractedUi
{
	public RenderCommand[] Commands = [];
	public int Count;

	public Vector2 LogicalSize;
	public float UiScale = 1;

	/// <summary>The surfaces of <see cref="UiTargetCamera"/>s: what each is laid out in, and the part of an output it is painted to.</summary>
	public readonly List<(ulong Camera, Vector2 LogicalSize, RenderTarget Target, Viewport Part)> Cameras = [];
	/// <summary>Whether the painter has not seen this frame yet.</summary>
	public bool IsNew;

	/// <summary>The bars along the right and the bottom edge, by the id of their container's commands.</summary>
	public readonly Dictionary<uint, ScrollbarBar> Scrollbars = new(), HorizontalScrollbars = new();
	/// <summary>By the id of the element's border command.</summary>
	public readonly Dictionary<uint, BorderSideColors> BorderSides = new();

	/// <summary>The caret and the selection of the focused self-editable field; only what is painted is copied.</summary>
	public readonly SelfEditOverlay Edit = new();
	/// <summary>The colours of texts, by the id of their command.</summary>
	public readonly TextSpanTable Spans = new();
	/// <summary>By the id of the text's command.</summary>
	public readonly Dictionary<uint, TextShadow> TextShadows = new();
	/// <summary>By the id of the text's command.</summary>
	public readonly Dictionary<uint, TextDecoration> Decorations = new();
	/// <summary>The commands of texts that are edited.</summary>
	public readonly HashSet<uint> Fields = new();
	/// <summary>The wrapped fields, by the id of their custom command.</summary>
	public readonly Dictionary<uint, (MultilineText Field, TextFont Font, UiColor Color)> Multiline = new();

	public void Copy(UiRenderCommands commands, UiSurface surface, UiScale scale, ScrollbarOverlays bars, SelfEditOverlay edit,
		Query<Data<BorderSideColors>> sides, Query<Data<TextSpans>> spans, Query<View<TextShadow>> shadows, TextDecorations decorations, Query<View<Text>, With<TextInput>> edited,
		Query<Data<MultilineText, TextFont, TextColor>, Filter<Optional<TextColor>>> fields, Query<View<Camera>> cameras)
	{
		Copy(commands.Span, ref Commands, ref Count);
		LogicalSize = surface.LogicalSize;
		UiScale = scale.Value;
		IsNew = true;
		Cameras.Clear();
		foreach (var own in surface.Cameras)
		{
			if (!cameras.TryGet(own.Camera, out var row))
				continue;
			row.Deconstruct(out PtrRO<Camera> camera);
			Cameras.Add((own.Camera, own.LogicalSize, camera.Ref.Target, camera.Ref.PhysicalViewport));
		}

		Copy(bars.ByElementId, Scrollbars);
		Copy(bars.HorizontalByElementId, HorizontalScrollbars);

		BorderSides.Clear();
		foreach (var (entity, colors) in sides)
			BorderSides[SelfEditGeometry.NodeElementId(entity.Ref)] = colors.Ref;

		(Edit.Active, Edit.CaretOn, Edit.SelOn) = (edit.Active, edit.CaretOn, edit.SelOn);
		(Edit.CaretPaintId, Edit.SelPaintId) = (edit.CaretPaintId, edit.SelPaintId);
		(Edit.CaretX, Edit.CaretY, Edit.CaretW, Edit.CaretH, Edit.CaretColor) = (edit.CaretX, edit.CaretY, edit.CaretW, edit.CaretH, edit.CaretColor);
		Copy(edit.SelRects.AsSpan(0, edit.SelRectCount), ref Edit.SelRects, ref Edit.SelRectCount);

		Spans.Clear();
		foreach (var (entity, own) in spans)
			Spans.Add(entity.Ref, own.Ref.Spans);

		TextShadows.Clear();
		foreach (var (entity, shadow) in shadows)
			TextShadows[SelfEditGeometry.TextElementId(SelfEditGeometry.NodeElementId(entity.Ref))] = shadow.Ref;

		decorations.CopyTo(Decorations);

		Fields.Clear();
		foreach (var (entity, _) in edited)
			Fields.Add(SelfEditGeometry.TextElementId(SelfEditGeometry.NodeElementId(entity.Ref)));

		Multiline.Clear();
		foreach (var (entity, field, font, color) in fields)
			Multiline[SelfEditGeometry.NodeElementId(entity.Ref)] = (field.Ref, font.Ref, color.IsValid() ? color.Ref.Value : TextConfig.Default.TextColor);
	}

	private static void Copy<T>(ReadOnlySpan<T> from, ref T[] to, ref int count)
	{
		if (to.Length < from.Length)
			to = new T[Math.Max(from.Length, to.Length * 2)];
		else if (from.Length < count)
			to.AsSpan(from.Length..count).Clear(); // or it keeps texts and painters alive
		from.CopyTo(to);
		count = from.Length;
	}

	private static void Copy(Dictionary<uint, ScrollbarBar> from, Dictionary<uint, ScrollbarBar> to)
	{
		to.Clear();
		foreach (var (id, bar) in from)
			to[id] = bar;
	}
}
