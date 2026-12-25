using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Paint;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>What a <see cref="UiQuad"/> paints.</summary>
internal enum UiQuadKind : uint
{
	Rectangle,
	/// <summary>The ring inside the box, <see cref="UiQuad.Widths"/> thick.</summary>
	Border,
	LinearGradient,
	RadialGradient,
	/// <summary>The box blurred by <see cref="UiQuad.Sigma"/>: it reaches about 3 of them past its edges.</summary>
	Shadow,
	/// <summary>Part of an image, times <see cref="UiQuad.Color"/>. The fields that share their place with those of a
	/// border are its own.</summary>
	Image,
	/// <summary>The coverage in a page of the glyph atlas, times <see cref="UiQuad.Color"/>.</summary>
	Glyph,
	ConicGradient,
}

/// <summary>How the image of a <see cref="UiQuadKind.Image"/> is read.</summary>
[Flags]
internal enum UiImageFlags : uint
{
	/// <summary>It starts again past its edges.</summary>
	Repeat = 1,
	/// <summary>A camera drew it: its linear colours are multiplied by its alpha.</summary>
	Premultiplied = 2,
	/// <summary>It holds what the UI writes, sRGB values times alpha: they are taken as they are.</summary>
	Ui = 4,
}

/// <summary>
/// An instance of the UI's quad pipeline, uploaded as it is. In WGSL, in the same order: eight <c>vec4f</c>,
/// then <c>kind: u32, sigma: f32, first_stop: u32, stop_count: u32</c>. Pixels of the output, Y down; colours
/// are sRGB, premultiplied.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 144)]
internal struct UiQuad
{
	/// <summary>Left, top, right, bottom.</summary>
	[FieldOffset(0)] public Vector4 Box;
	/// <summary>Top left, top right, bottom right, bottom left; neighbours never overlap.</summary>
	[FieldOffset(16)] public Vector4 Radii;
	/// <summary>The fill, or a border's top side.</summary>
	[FieldOffset(32)] public Vector4 Color;
	/// <summary>A border's other sides.</summary>
	[FieldOffset(48)] public Vector4 RightColor;
	[FieldOffset(64)] public Vector4 BottomColor;
	[FieldOffset(80)] public Vector4 LeftColor;
	/// <summary>A border's top, right, bottom, left.</summary>
	[FieldOffset(96)] public Vector4 Widths;
	/// <summary>
	/// Where a point <c>p</c>, from the box's top left, lies among the stops. Linear: <c>dot(p, xy) + z</c>.
	/// Radial: <c>length((p - xy) * zw)</c>. Conic: the turns from <c>z</c> on, clockwise around <c>xy</c>.
	/// </summary>
	[FieldOffset(112)] public Vector4 Gradient;

	/// <summary>An image: what it is turned around, and the cosine and sine of the angle, clockwise. The boxes and radii
	/// are those before it is turned.</summary>
	[FieldOffset(48)] public Vector4 Turn;
	/// <summary>An image: the centres of the outermost texels it may show, so that no others are mixed in.</summary>
	[FieldOffset(64)] public Vector4 TexelLimits;
	/// <summary>An image: the edges of all its quads together, which are smoothed; those between them are not.</summary>
	[FieldOffset(80)] public Vector4 Whole;
	/// <summary>An image: the box of its element, whose <see cref="Radii"/> cut it.</summary>
	[FieldOffset(96)] public Vector4 Element;
	/// <summary>An image or a glyph: the texel at the top left of <see cref="Box"/>, and texels for each pixel.</summary>
	[FieldOffset(112)] public Vector4 Texels;
	[FieldOffset(128)] public UiQuadKind Kind;
	/// <summary>A shadow's standard deviation.</summary>
	[FieldOffset(132)] public float Sigma;
	/// <summary>A gradient's stops in <see cref="UiPaintList.Stops"/>.</summary>
	[FieldOffset(136)] public uint FirstStop;
	[FieldOffset(136)] public UiImageFlags ImageFlags;
	[FieldOffset(140)] public uint StopCount;
}

/// <summary>A gradient's stop: two <c>vec4f</c>, or two texels, the second one <c>(at, 0, 0, 0)</c>. Mixing the
/// premultiplied colours of two stops gives what <see cref="Paint.Gradient.ColorAt"/> does.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct UiStop
{
	[FieldOffset(0)] public Vector4 Color;
	[FieldOffset(16)] public float At;
}

/// <summary>A clip in pixels, never outside the output.</summary>
internal readonly record struct UiScissor(int X, int Y, int Width, int Height);

internal enum UiStepKind : byte
{
	/// <summary>Draw <see cref="UiStep.Count"/> of <see cref="UiPaintList.Quads"/> from <see cref="UiStep.First"/> on.</summary>
	Quads,
	/// <summary>Blur by <see cref="UiStep.Sigma"/> what is painted so far inside <see cref="UiStep.Box"/>, rounded by
	/// <see cref="UiStep.Radii"/>.</summary>
	Backdrop,
	/// <summary>Give <see cref="UiStep.Box"/> to <see cref="UiStep.Custom"/>.</summary>
	Custom,
}

/// <summary>What quads show: an image, or when it names none a page of <see cref="GlyphAtlas.Pages"/>.</summary>
internal readonly record struct UiTexture(Handle<Image> Image, int Page);

/// <summary>One thing to do, inside <see cref="Scissor"/>. Boxes and radii as in <see cref="UiQuad"/>.</summary>
internal struct UiStep
{
	public UiStepKind Kind;
	public UiScissor Scissor;
	public int First, Count;
	/// <summary>Of the quads that show one; null when none does.</summary>
	public UiTexture? Texture;
	/// <summary>What paints the quads, with its <see cref="Material"/>; null when the UI does.</summary>
	public UiMaterials? Materials;
	public uint Material;
	public Vector4 Box, Radii;
	public float Sigma;
	public IUiPainter? Custom;
}

/// <summary>
/// The UI as steps to paint one after the other, in the order the layout published it. Built anew each frame, in
/// lists that keep their room.
/// </summary>
/// <param name="target">The image it is painted to, which it cannot show.</param>
internal sealed class UiPaintList(UiText text, GpuImages images, Handle<Image> target = default)
{
	private const float Epsilon = 1e-7f; // as Gradient.ColorAt
	private const float Far = 1 << 24; // pixels: past any output, and still a whole number as a float and an int

	private static readonly UiColor Track = new(0, 0, 0, 80), Thumb = new(180, 200, 230, 220), HoveredThumb = new(210, 225, 245, 240);

	public readonly List<UiQuad> Quads = new();
	public readonly List<UiStop> Stops = new();
	public readonly List<UiStep> Steps = new();

	/// <summary>From the layout's space to the output of the last <see cref="Build"/>.</summary>
	public Vector2 PixelsPerUnit { get; private set; }

	/// <summary>Whether an element of the last <see cref="Build"/> was to show the image it is painted to.</summary>
	public bool ShowsTarget { get; private set; }

	private readonly List<UiPiece> _pieces = new();
	private readonly List<FitRects> _fits = new();
	private readonly List<(UiScissor Outer, bool Scrolls)> _clips = new();
	private UiScissor _clip;
	private Vector2 _windowOffset;
	private float _maxSigma;

	/// <summary>Lays <paramref name="ui"/> over an output of this size, in pixels.</summary>
	public void Build(ExtractedUi ui, int width, int height)
	{
		Quads.Clear();
		Stops.Clear();
		Steps.Clear();
		_clips.Clear();
		ShowsTarget = false;
		_clip = new(0, 0, width, height);
		_maxSigma = Math.Max(width, height);
		PixelsPerUnit = UiSpace.From(ui.LogicalSize, new(width, height), ui.UiScale).PixelsPerUnit;
		if (!(PixelsPerUnit is { X: > 0 and < float.PositiveInfinity, Y: > 0 and < float.PositiveInfinity }))
			return;

		for (var i = 0; i < ui.Count; i++)
		{
			ref readonly var command = ref ui.Commands[i];
			// Nothing shows under an empty clip.
			if ((_clip.Width <= 0 || _clip.Height <= 0) && command.CommandType is not (RenderCommandType.ScissorStart or RenderCommandType.ScissorEnd))
				continue;

			var window = command.Window * PixelsPerUnit;
			_windowOffset = Whole(window) - window;
			if (!float.IsFinite(_windowOffset.X + _windowOffset.Y))
				_windowOffset = default;

			switch (command.CommandType)
			{
				case RenderCommandType.Rectangle:
					AddRectangle(command.BoundingBox, command.Rectangle.CornerRadius, command.Rectangle.BackgroundColor);
					break;
				case RenderCommandType.Text:
					_pieces.Clear();
					if (ui.TextShadows.TryGetValue(command.Id, out var textShadow))
						text.Shadow(command, textShadow.Offset * UiSpace.Usable(ui.UiScale), textShadow.Color, ui.Fields.Contains(command.Id), Space, _clip, _pieces);
					text.Text(command, ui.Spans.Find(command.Id), ui.Edit, ui.Fields.Contains(command.Id), Space, _clip, _pieces);
					AddPieces();
					break;
				case RenderCommandType.Image:
					AddImage(command, ui.UiScale);
					break;
				case RenderCommandType.Border:
					AddBorder(command, ui.BorderSides);
					break;
				case RenderCommandType.Outline:
					AddBorder(command, null);
					break;
				case RenderCommandType.Gradient:
					AddGradient(command);
					break;
				case RenderCommandType.Shadow:
					AddShadow(command);
					break;
				case RenderCommandType.Backdrop:
					if (TryShape(command.BoundingBox, command.Backdrop.CornerRadius, out var blurred))
						Steps.Add(new() { Kind = UiStepKind.Backdrop, Scissor = _clip, Box = blurred.Box, Radii = blurred.Radii, Sigma = Within(command.Backdrop.BlurRadius * PixelsPerUnit.X, _maxSigma) });
					break;
				case RenderCommandType.Custom:
					if (command.Custom.CustomData is null && ui.Multiline.TryGetValue(command.Id, out var multiline))
					{
						_pieces.Clear();
						text.Multiline(multiline.Field, multiline.Font, multiline.Color, command.BoundingBox, UiSpace.Usable(ui.UiScale), Space, _clip, _pieces);
						AddPieces();
					}
					else if (command.Custom.CustomData is UiMaterials materials)
						AddMaterial(command, materials);
					else if (command.Custom.CustomData is IUiPainter painter && TryShape(command.BoundingBox, default, out var custom))
						Steps.Add(new() { Kind = UiStepKind.Custom, Scissor = _clip, Box = custom.Box, Custom = painter });
					break;
				case RenderCommandType.ScissorStart:
					_clips.Add((_clip, command.Scroll.Horizontal || command.Scroll.Vertical));
					_clip = TryEdges(command.BoundingBox, out var clip) ? Intersect(_clip, clip) : default;
					break;
				case RenderCommandType.ScissorEnd:
					EndScissor(command.Id, ui);
					break;
			}

			// The selection of a field goes over all that fills it: these commands follow each other.
			if (Fills(command) && !(i + 1 < ui.Count && ui.Commands[i + 1].Id == command.Id && Fills(ui.Commands[i + 1])))
			{
				_pieces.Clear();
				UiText.Selection(ui.Edit, command.Id, Space, _pieces);
				UiText.Caret(ui.Edit, command.Id, Space, _pieces);
				AddPieces();
			}
		}
	}

	private static bool Fills(in RenderCommand command)
		=> command.CommandType is RenderCommandType.Rectangle or RenderCommandType.Gradient or RenderCommandType.Image or RenderCommandType.Custom;

	private void AddRectangle(in BoundingBox box, in CornerRadius radius, in UiColor color)
	{
		if (!color.IsVisible || !TryShape(box, radius, out var quad))
			return;
		quad.Color = Premultiply(color);
		Add(quad);
	}

	private void AddBorder(in RenderCommand command, Dictionary<uint, BorderSideColors>? sides)
	{
		ref readonly var border = ref command.Border;
		var widths = Widths(border.Width);
		if (widths == Vector4.Zero || !TryShape(command.BoundingBox, border.CornerRadius, out var quad))
			return;

		quad.Kind = UiQuadKind.Border;
		quad.Widths = widths;
		quad.Color = quad.RightColor = quad.BottomColor = quad.LeftColor = Premultiply(border.Color);
		if (sides is not null && sides.TryGetValue(command.Id, out var own))
			(quad.Color, quad.RightColor, quad.BottomColor, quad.LeftColor) = (Premultiply(own.Top), Premultiply(own.Right), Premultiply(own.Bottom), Premultiply(own.Left));
		Add(quad);
	}

	private void AddMaterial(in RenderCommand command, UiMaterials materials)
	{
		if (!materials.TryGet(command.Id, out var item) || !TryShape(command.BoundingBox, item.Radius, out var quad))
			return;
		quad.Widths = Widths(item.Border);
		Add(quad, null, materials, item.Material);
	}

	// Of a border in pixels: top, right, bottom, left.
	private Vector4 Widths(in BorderWidth border)
	{
		return new(Thickness(border.Top, PixelsPerUnit.Y), Thickness(border.Right, PixelsPerUnit.X), Thickness(border.Bottom, PixelsPerUnit.Y), Thickness(border.Left, PixelsPerUnit.X));

		// The same wherever the box is, as in browsers: so the inner edge can be a pixel off that of what is inside.
		static float Thickness(ushort width, float scale)
			=> width == 0 ? 0 : Math.Clamp(MathF.Round(width * scale, MidpointRounding.AwayFromZero), 1, Far);
	}

	private void AddGradient(in RenderCommand command)
	{
		var gradient = command.Gradient.Gradient;
		if (gradient.Stops.Length == 0 || !TryShape(command.BoundingBox, command.Gradient.CornerRadius, out var quad))
			return;

		// The formulas of Gradient.ColorAt, split into what a box has and what a pixel has.
		var size = new Vector2(quad.Box.Z - quad.Box.X, quad.Box.W - quad.Box.Y);
		if (gradient.Conic)
		{
			quad.Kind = UiQuadKind.ConicGradient;
			quad.Gradient = new(gradient.Center * size, gradient.Degrees / 360, 0);
		}
		else if (gradient.Radial)
		{
			var center = gradient.Center * size;
			var farthest = Vector2.Max(center, size - center);
			var radii = gradient.Circle ? new Vector2(farthest.Length()) : farthest * 1.41421356f;
			quad.Kind = UiQuadKind.RadialGradient;
			quad.Gradient = new(center, 1 / MathF.Max(radii.X, Epsilon), 1 / MathF.Max(radii.Y, Epsilon));
		}
		else
		{
			var (sin, cos) = MathF.SinCos(gradient.Degrees * MathF.PI / 180);
			var direction = new Vector2(sin, -cos) / MathF.Max(size.X * MathF.Abs(sin) + size.Y * MathF.Abs(cos), Epsilon);
			quad.Kind = UiQuadKind.LinearGradient;
			quad.Gradient = new(direction, 0.5f - Vector2.Dot(size / 2, direction), 0);
		}

		quad.FirstStop = (uint)Stops.Count;
		quad.StopCount = (uint)gradient.Stops.Length;
		foreach (var (at, color) in gradient.Stops)
			Stops.Add(new() { Color = Premultiply(color), At = at });
		Add(quad);
	}

	private void AddShadow(in RenderCommand command)
	{
		ref readonly var shadow = ref command.Shadow;
		// The command's box is the shadow's, already moved and spread, grown by the blur and 1.
		var grown = shadow.BlurRadius + 1;
		var box = command.BoundingBox;
		box = new(box.X + grown, box.Y + grown, box.Width - grown * 2, box.Height - grown * 2);

		var spread = shadow.SpreadRadius;
		var radius = shadow.CornerRadius;
		radius = new(Spread(radius.TopLeft), Spread(radius.TopRight), Spread(radius.BottomLeft), Spread(radius.BottomRight));
		if (!shadow.Color.IsVisible || !TryShape(box, radius, out var quad))
			return;

		quad.Kind = UiQuadKind.Shadow;
		quad.Color = Premultiply(shadow.Color);
		// As in CSS, the deviation is half the blur radius.
		quad.Sigma = Within(shadow.BlurRadius / 2 * PixelsPerUnit.X, _maxSigma);
		Add(quad);

		// A square corner stays one.
		float Spread(float r) => r > 0 ? MathF.Max(0, r + spread) : 0;
	}

	private void AddPieces()
	{
		foreach (ref readonly var piece in CollectionsMarshal.AsSpan(_pieces))
		{
			var (min, max) = (piece.Rect.Min, piece.Rect.Max);
			// So that a NaN does not show either.
			if (!(max.X > _clip.X && max.Y > _clip.Y && min.X < _clip.X + _clip.Width && min.Y < _clip.Y + _clip.Height))
				continue;
			var quad = new UiQuad { Box = new(min.X, min.Y, max.X, max.Y), Color = Premultiply(piece.Color) };
			if (piece.Texels.Size == Vector2.Zero)
			{
				Add(quad);
				continue;
			}
			quad.Kind = UiQuadKind.Glyph;
			quad.Texels = Join(piece.Texels.Min, piece.Texels.Size / piece.Rect.Size);
			Add(quad, new UiTexture(default, piece.Page));
		}
	}

	private void AddImage(in RenderCommand command, float uiScale)
	{
		var handle = UiImages.HandleOf(command.Image.ImageData);
		if (handle == default || !images.TryGet(handle, out var image) || !TryShape(command.BoundingBox, command.Image.CornerRadius, out var quad))
			return;
		if (handle == target)
		{
			ShowsTarget = true;
			return;
		}

		_pieces.Clear();
		var shape = UiImages.Add(command, image.Width, image.Height, Space, UiSpace.Usable(uiScale), _fits, _pieces);
		var (sin, cos) = float.IsFinite(shape.Rotate) ? MathF.SinCos(shape.Rotate) : (0, 1);
		quad.Kind = UiQuadKind.Image;
		quad.Element = quad.Box;
		quad.Turn = new(shape.Pivot, cos, sin);
		quad.ImageFlags = (shape.Repeat ? UiImageFlags.Repeat : 0) | (image.IsUi ? UiImageFlags.Ui : image.Srgb.IsNotNull ? UiImageFlags.Premultiplied : 0);

		var whole = new Vector4(float.PositiveInfinity, float.PositiveInfinity, float.NegativeInfinity, float.NegativeInfinity);
		foreach (ref var piece in CollectionsMarshal.AsSpan(_pieces))
		{
			piece.Rect = new() { Min = Snap(piece.Rect.Min), Max = Snap(piece.Rect.Max) };
			// One line of pixels stays visible; parts of a sliced image would overlap.
			if (_pieces.Count == 1)
				piece.Rect.Max = Vector2.Max(piece.Rect.Max, piece.Rect.Min + Vector2.One);
			whole = new(Vector2.Min(whole.AsVector2(), piece.Rect.Min), MathF.Max(whole.Z, piece.Rect.Max.X), MathF.Max(whole.W, piece.Rect.Max.Y));
		}
		quad.Whole = whole;

		foreach (ref readonly var piece in CollectionsMarshal.AsSpan(_pieces))
		{
			var perPixel = piece.Texels.Size / piece.Rect.Size;
			// Nothing of it is left on whole pixels, or it is endless.
			if (!(perPixel is { X: > 0 and < float.PositiveInfinity, Y: > 0 and < float.PositiveInfinity }))
				continue;
			quad.Color = Premultiply(piece.Color);
			var (min, max) = (piece.Rect.Min, piece.Rect.Max);
			if (sin != 0)
			{
				// The outer edges are slanted: their smoothing reaches into the next pixel.
				min -= new Vector2(min.X == whole.X ? 1 : 0, min.Y == whole.Y ? 1 : 0);
				max += new Vector2(max.X == whole.Z ? 1 : 0, max.Y == whole.W ? 1 : 0);
			}
			quad.Box = new(min.X, min.Y, max.X, max.Y);
			quad.Texels = Join(piece.Texels.Min + (min - piece.Rect.Min) * perPixel, perPixel);
			quad.TexelLimits = shape.Repeat
				? new(0.5f, 0.5f, image.Width - 0.5f, image.Height - 0.5f)
				: Join(piece.Texels.Min + new Vector2(0.5f), piece.Texels.Max - new Vector2(0.5f));
			Add(quad, new UiTexture(handle, 0));
		}

		static Vector2 Snap(Vector2 pixels) => Whole(Vector2.Clamp(pixels, new(-Far), new(Far)));
	}

	private static Vector4 Join(Vector2 a, Vector2 b) => new(a.X, a.Y, b.X, b.Y);

	private void EndScissor(uint id, ExtractedUi ui)
	{
		if (_clips.Count == 0)
			return;
		(_clip, var scrolls) = _clips[^1];
		_clips.RemoveAt(_clips.Count - 1);
		// An absolute container has a second scissor under the same id, of the clip it is attached to.
		if (!scrolls)
			return;
		if (ui.HorizontalScrollbars.TryGetValue(id, out var bar))
			AddScrollbar(bar);
		if (ui.Scrollbars.TryGetValue(id, out bar))
			AddScrollbar(bar);
	}

	private void AddScrollbar(in ScrollbarBar bar)
	{
		var round = CornerRadius.All(MathF.Min(bar.TrackWidth, bar.TrackHeight) / 2);
		// A bar with art for its thumb is only that thumb.
		if (bar.ThumbArt == 0)
			AddRectangle(new(bar.TrackX, bar.TrackY, bar.TrackWidth, bar.TrackHeight), round, bar.Colors?.Track ?? Track);
		var thumb = bar.Horizontal
			? new BoundingBox(bar.ThumbTop, bar.TrackY, bar.ThumbHeight, bar.TrackHeight)
			: new BoundingBox(bar.TrackX, bar.ThumbTop, bar.TrackWidth, bar.ThumbHeight);
		var color = bar.Colors?.Thumb ?? (bar.ThumbHovered ? HoveredThumb : Thumb);
		if (bar is { Colors: not null, ThumbHovered: true })
			color.A = (byte)Math.Min(color.A * 2, 255); // the only way to show it in a colour of the app's
		AddRectangle(thumb, round, color);
	}

	// Appends to the run of the last step when that is under the same clip and shows no other texture or material.
	private void Add(in UiQuad quad, UiTexture? texture = null, UiMaterials? materials = null, uint material = 0)
	{
		Quads.Add(quad);
		if (Steps.Count > 0)
		{
			ref var last = ref CollectionsMarshal.AsSpan(Steps)[^1];
			if (last.Kind == UiStepKind.Quads && last.Scissor == _clip && last.Materials == materials && last.Material == material && (texture is null || last.Texture is null || last.Texture == texture))
			{
				last.Texture ??= texture;
				last.Count++;
				return;
			}
		}
		Steps.Add(new() { Kind = UiStepKind.Quads, Scissor = _clip, First = Quads.Count - 1, Count = 1, Texture = texture, Materials = materials, Material = material });
	}

	// False when nothing of it can show.
	private bool TryShape(in BoundingBox box, in CornerRadius radius, out UiQuad quad)
	{
		quad = default;
		if (_clip.Width <= 0 || _clip.Height <= 0 || !TryEdges(box, out var edges))
			return false;

		// A line thinner than a pixel stays visible.
		var size = Vector2.Max(new Vector2(edges.Z - edges.X, edges.W - edges.Y), Vector2.One);
		quad.Box = new(edges.X, edges.Y, edges.X + size.X, edges.Y + size.Y);
		if (!radius.HasRadius)
			return true;

		// One that is endless makes a pill.
		var radii = new Vector4(
			Within(radius.TopLeft * PixelsPerUnit.X, Far), Within(radius.TopRight * PixelsPerUnit.X, Far),
			Within(radius.BottomRight * PixelsPerUnit.X, Far), Within(radius.BottomLeft * PixelsPerUnit.X, Far));
		// As in CSS: all shrink alike until those of each side fit it.
		var fit = MathF.Min(
			MathF.Min(size.X / (radii.X + radii.Y), size.X / (radii.W + radii.Z)),
			MathF.Min(size.Y / (radii.X + radii.W), size.Y / (radii.Y + radii.Z)));
		quad.Radii = radii * MathF.Min(1, fit);
		return true;
	}

	/// <summary>
	/// A point of the current command in pixels, before rounding. All of a window moves by what puts its corner on a
	/// whole pixel, so that its contents round alike wherever it is.
	/// </summary>
	private Vector2 ToPixels(Vector2 point) => Space.ToPixels(point);

	private UiSpace Space => new() { PixelsPerUnit = PixelsPerUnit, Offset = _windowOffset };

	// Left, top, right, bottom on whole pixels, as a scissor is: neighbours share an edge, and none is soft. False
	// without a size or with a NaN; what is endless ends at Far.
	private bool TryEdges(in BoundingBox box, out Vector4 edges)
	{
		edges = default;
		if (!(box.Right > box.X && box.Bottom > box.Y))
			return false;
		var (min, max) = (Edge(new(box.X, box.Y)), Edge(new(box.Right, box.Bottom)));
		edges = new(min, max.X, max.Y);
		return true;

		Vector2 Edge(Vector2 point) => Whole(Vector2.Clamp(ToPixels(point), new(-Far), new(Far)));
	}

	// To 1/64 first: where a box ends and the next begins differ by the error of a float, and would part at a half.
	// Halves go up on both sides of 0, or a window would change where it crosses it.
	internal static Vector2 Whole(Vector2 pixels)
	{
		pixels = Vector2.Round(pixels * 64) / 64;
		return new(MathF.Floor(pixels.X + 0.5f), MathF.Floor(pixels.Y + 0.5f));
	}

	// NaN and what is negative are 0.
	private static float Within(float value, float max) => value > 0 ? MathF.Min(value, max) : 0;

	/// <summary>The part of a clip inside a box; without a size when they do not meet.</summary>
	public static UiScissor Intersect(UiScissor clip, Vector4 edges)
	{
		var left = (int)Math.Clamp(edges.X, clip.X, clip.X + clip.Width);
		var top = (int)Math.Clamp(edges.Y, clip.Y, clip.Y + clip.Height);
		var right = (int)Math.Clamp(edges.Z, left, clip.X + clip.Width);
		var bottom = (int)Math.Clamp(edges.W, top, clip.Y + clip.Height);
		return new(left, top, right - left, bottom - top);
	}

	private static Vector4 Premultiply(in UiColor color)
	{
		var alpha = color.A / 255;
		return new(new Vector3(color.R, color.G, color.B) / 255 * alpha, alpha);
	}
}
