using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>From the layout's space, <c>LogicalSize * UiScale</c> wide, to the pixels of the output it fills.</summary>
internal struct UiSpace
{
	public Vector2 PixelsPerUnit;

	public static UiSpace From(Vector2 logical, Vector2 physical, float uiScale)
		=> new() { PixelsPerUnit = physical / (logical * Usable(uiScale)) };

	/// <summary>A scale as the layout takes it, which allows no 0.</summary>
	public static float Usable(float scale) => MathF.Max(0.01f, scale);
}

/// <summary>What the UI publishes in a frame, copied for the painter. Boxes are in the layout's space.</summary>
internal sealed class ExtractedUi
{
	public RenderCommand[] Commands = [];
	public int Count;

	public Vector2 LogicalSize;
	public float UiScale = 1;

	/// <summary>The bars along the right and the bottom edge, by the id of their container's commands.</summary>
	public readonly Dictionary<uint, ScrollbarBar> Scrollbars = new(), HorizontalScrollbars = new();
	/// <summary>By the id of the element's border command.</summary>
	public readonly Dictionary<uint, BorderSideColors> BorderSides = new();

	/// <summary>The caret and the selection of the focused self-editable field go over and under the command with
	/// this id. See <see cref="SelfEditOverlay"/>. No caret: the id is 0.</summary>
	public uint CaretId, SelectionId;
	public BoundingBox CaretBox;
	public UiColor CaretColor;
	public SelfEditSelRect[] Selection = [];
	public int SelectionCount;

	public void Copy(UiRenderCommands commands, UiSurface surface, UiScale scale, ScrollbarOverlays bars, SelfEditOverlay edit,
		Query<Data<BorderSideColors>> sides)
	{
		Copy(commands.Span, ref Commands, ref Count);
		LogicalSize = surface.LogicalSize;
		UiScale = scale.Value;

		Copy(bars.ByClayId, Scrollbars);
		Copy(bars.HorizontalByClayId, HorizontalScrollbars);

		BorderSides.Clear();
		foreach (var (entity, colors) in sides)
			BorderSides[SelfEditGeometry.NodeClayId(entity.Ref)] = colors.Ref;

		CaretId = edit.Active && edit.CaretOn ? edit.CaretPaintId : 0;
		CaretBox = new(edit.CaretX, edit.CaretY, edit.CaretW, edit.CaretH);
		CaretColor = edit.CaretColor;
		SelectionId = edit.SelPaintId;
		Copy(edit.SelRects.AsSpan(0, edit.Active && edit.SelOn ? edit.SelRectCount : 0), ref Selection, ref SelectionCount);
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
