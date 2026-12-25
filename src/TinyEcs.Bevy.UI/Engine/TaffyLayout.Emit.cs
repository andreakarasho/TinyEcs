using System.Numerics;
using TinyEcs.Bevy.UI.Paint;

namespace TinyEcs.Bevy.UI;

// Element boxes -> render commands, in the order the renderer has always had them: the viewport's
// tree, then each absolute element's (a z root of its own) by z, stable.
public sealed partial class TaffyLayout
{
	private readonly List<(int Elem, short Z, long Order)> _roots = new();
	/// What the commands pushed now carry as <see cref="RenderCommand.Window"/>.
	private Vector2 _window;
	/// And as <see cref="RenderCommand.Transform"/>.
	private Matrix3x2? _world;
	/// And as <see cref="RenderCommand.Camera"/>.
	private ulong _camera;

	private Vector2 WindowOf(int i)
	{
		if (i <= 0) return default;
		while (Elems[i].Parent > Elems[i].Surface) i = Elems[i].Parent;
		return new Vector2(Elems[i].BBox.X, Elems[i].BBox.Y);
	}

	/// What a clipping element clips to: its box inside a border in the layout (CSS's padding box), the
	/// whole box when the border is paint only.
	private static BoundingBox ClipBox(Elem e)
	{
		var (box, b) = (e.BBox, e.Style.Border);
		ref readonly var margin = ref e.Decl.ClipMargin;
		float l = Resolve(b.Left, box.Width), r = Resolve(b.Right, box.Width);
		float t = Resolve(b.Top, box.Width), bo = Resolve(b.Bottom, box.Width);
		if (margin != default)
		{
			var by = MathF.Max(0, margin.Margin);
			if (margin.VisualBox == VisualBox.BorderBox)
				(l, r, t, bo) = (0, 0, 0, 0);
			else if (margin.VisualBox == VisualBox.ContentBox)
			{
				var p = e.Style.Padding;
				l += Resolve(p.Left, box.Width);
				r += Resolve(p.Right, box.Width) + (e.Style.Overflow.Y == TaffySharp.Overflow.Scroll ? e.Style.ScrollbarWidth : 0);
				t += Resolve(p.Top, box.Width);
				bo += Resolve(p.Bottom, box.Width) + (e.Style.Overflow.X == TaffySharp.Overflow.Scroll ? e.Style.ScrollbarWidth : 0);
			}
			(l, r, t, bo) = (l - by, r - by, t - by, bo - by);
		}
		return new BoundingBox(box.X + l, box.Y + t, MathF.Max(0, box.Width - l - r), MathF.Max(0, box.Height - t - bo));
	}

	private static bool Clips(Elem e) => e.Decl.Scroll != null || (e.Decl.Layout?.ClipContent ?? false);

	/// The clip an absolute element with <c>FloatingClipTo.AttachedParent</c> paints under: its
	/// nearest clipping ancestor's box, cut by that one's own clipping ancestors.
	/// <param name="moves">Whether a transform is on one of them, so that no one box is all of it.</param>
	private bool TryClipChain(int i, out BoundingBox bounds, out bool moves)
	{
		(bounds, moves) = (default, false);
		var found = false;
		for (var p = Elems[i].Parent; p >= 0; p = Elems[p].Parent)
		{
			if (!Clips(Elems[p]))
				continue;
			moves |= Elems[p].World != null;
			var box = ClipBox(Elems[p]);
			if (!found)
			{
				bounds = box;
				found = true;
				continue;
			}
			float x = MathF.Max(bounds.X, box.X), y = MathF.Max(bounds.Y, box.Y);
			float r = MathF.Min(bounds.Right, box.Right), b = MathF.Min(bounds.Bottom, box.Bottom);
			bounds = new BoundingBox(x, y, MathF.Max(0, r - x), MathF.Max(0, b - y));
		}
		return found;
	}

	/// A scissor for each clipping ancestor, the outermost first; how many, and the innermost.
	private (int Count, int Innermost) PushClips(int i, uint id, short z)
	{
		var p = Elems[i].Parent;
		if (p < 0)
			return default;
		var above = PushClips(p, id, z);
		if (!Clips(Elems[p]))
			return above;
		_world = Elems[p].World;
		PushCommand(new RenderCommand { BoundingBox = ClipBox(Elems[p]), CommandType = RenderCommandType.ScissorStart, Id = id, ZIndex = z });
		return (above.Count + 1, p);
	}

	private void Emit()
	{
		_roots.Clear();
		for (var i = 0; i < Elems.Count; i++)
			if (i == 0 || Elems[i].Absolute)
			{
				var f = i == 0 ? null : Elems[i].Decl.Floating;
				_roots.Add((i, f?.ZIndex ?? 0, ((long)(f?.ZIndex ?? 0) << 48) + (f?.Local ?? 0)));
			}
		// Insertion sort: stable, and the roots come nearly sorted.
		for (var i = 1; i < _roots.Count; i++)
		{
			var key = _roots[i];
			var j = i - 1;
			while (j >= 0 && _roots[j].Order > key.Order)
			{
				_roots[j + 1] = _roots[j];
				j--;
			}
			_roots[j + 1] = key;
		}

		foreach (var (r, z, _) in _roots)
		{
			var e = Elems[r];
			(_window, _camera) = (WindowOf(r), Elems[e.Surface].Camera);
			_world = null;
			if (r == 0 || e.Decl.Floating?.ClipTo != FloatingClipTo.AttachedParent || !TryClipChain(r, out var clip, out var moves))
			{
				EmitElem(r, z, default, false, null);
				continue;
			}
			if (moves)
			{
				var (count, innermost) = PushClips(r, e.Id, z);
				EmitElem(r, z, ClipBox(Elems[innermost]), true, Elems[innermost].World);
				for (var c = 0; c < count; c++)
					PushCommand(new RenderCommand { CommandType = RenderCommandType.ScissorEnd, Id = e.Id, ZIndex = z });
				continue;
			}
			// A clipped absolute element: one scissor around the whole subtree, also its culling bounds.
			PushCommand(new RenderCommand { BoundingBox = clip, CommandType = RenderCommandType.ScissorStart, Id = e.Id, ZIndex = z });
			// Clips that do not meet leave an empty box, which is not inside them: its edge would still paint a line.
			if (clip.Width > 0 && clip.Height > 0)
				EmitElem(r, z, clip, true, null);
			_world = null;
			PushCommand(new RenderCommand { BoundingBox = clip, CommandType = RenderCommandType.ScissorEnd, Id = e.Id, ZIndex = z });
		}
	}

	/// Of a box and a clip that each may be moved by a transform: by the upright boxes around them.
	private static bool Outside(in BoundingBox b, in Matrix3x2? world, in BoundingBox clip, in Matrix3x2? clipWorld)
		=> Outside(world is { } w ? b.Transformed(w) : b, clipWorld is { } c ? clip.Transformed(c) : clip);

	private static bool Outside(in BoundingBox b, in BoundingBox clip)
		=> b.Right < clip.X || b.Bottom < clip.Y || b.X > clip.Right || b.Y > clip.Bottom;

	/// The box with what is painted around it.
	private static BoundingBox Reach(in BoundingBox box, in ElementDeclaration d)
	{
		var by = d.Outline is { } outline ? MathF.Max(0, outline.Width + outline.Offset) : 0;
		if (d.Shadow is { } shadow)
			by = MathF.Max(by, MathF.Max(MathF.Abs(shadow.OffsetX), MathF.Abs(shadow.OffsetY)) + shadow.SpreadRadius + shadow.BlurRadius + 1);
		foreach (var more in d.MoreShadows ?? [])
			by = MathF.Max(by, (MathF.Max(MathF.Abs(more.OffsetX), MathF.Abs(more.OffsetY)) + more.SpreadRadius + more.BlurRadius) * d.ShadowScale + 1);
		return by > 0 ? new(box.X - by, box.Y - by, box.Width + 2 * by, box.Height + 2 * by) : box;
	}

	/// The text with dots at the end of what fits in `width`, whole when all of it does.
	private string Cut(Elem e, float width)
	{
		const string dots = "...";
		var (text, cfg) = (e.Text!, e.TextConfig);
		if (MeasureText(text, cfg, 0).Width <= width + 0.5f)
			return text;
		int lo = 0, hi = text.Length;
		while (lo < hi)
		{
			var mid = (lo + hi + 1) / 2;
			if (MeasureText(text[..mid] + dots, cfg, 0).Width <= width) lo = mid;
			else hi = mid - 1;
		}
		if (lo > 0 && char.IsHighSurrogate(text[lo - 1]))
			lo--;
		return text[..lo].TrimEnd() + dots;
	}

	private void EmitElem(int i, short z, BoundingBox clip, bool hasClip, Matrix3x2? clipWorld)
	{
		var e = Elems[i];
		var box = e.BBox;
		var shows = !e.Decl.IsHidden;
		var painted = Reach(box, e.Decl);
		if (Outside(painted, e.World, e.Surface > 0 ? Elems[e.Surface].BBox : new(0, 0, _dimensions.Width, _dimensions.Height), null))
			return;
		if (hasClip && Outside(painted, e.World, clip, clipWorld))
			return;
		_world = e.World;
		// Here for every child of the viewport, the sticky ones too, which come after their siblings.
		if (e.Parent == 0)
			_window = new(box.X, box.Y);

		ref readonly var d = ref e.Decl;
		var bg = d.BackgroundColor ?? default;
		var radius = d.CornerRadius ?? default;

		// First: the element's own shadow isn't behind it.
		if (shows && d.BackdropBlur > 0)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Backdrop,
				Id = e.Id,
				ZIndex = z,
				Backdrop = new BackdropRenderData { BlurRadius = d.BackdropBlur, CornerRadius = radius },
			});

		if (shows)
		{
			for (var m = (d.MoreShadows?.Length ?? 0) - 1; m >= 0; m--)
			{
				ref readonly var more = ref d.MoreShadows![m];
				PushShadow(new() { Color = more.Color, OffsetX = more.OffsetX * d.ShadowScale, OffsetY = more.OffsetY * d.ShadowScale, BlurRadius = more.BlurRadius * d.ShadowScale, SpreadRadius = more.SpreadRadius * d.ShadowScale });
			}
			if (d.Shadow is { } nearest)
				PushShadow(nearest);
		}

		void PushShadow(in ShadowConfig sh)
		{
			// Grown by the offset, spread and blur, plus 1px so the innermost layer tucks under rounded corners.
			var expand = sh.SpreadRadius + sh.BlurRadius + 1;
			PushCommand(new RenderCommand
			{
				BoundingBox = new BoundingBox(box.X + sh.OffsetX - expand, box.Y + sh.OffsetY - expand, box.Width + expand * 2, box.Height + expand * 2),
				CommandType = RenderCommandType.Shadow,
				Id = e.Id,
				ZIndex = z,
				Shadow = new ShadowRenderData
				{
					Color = sh.Color,
					CornerRadius = sh.CornerRadius.HasRadius ? sh.CornerRadius : radius,
					OffsetX = sh.OffsetX,
					OffsetY = sh.OffsetY,
					BlurRadius = sh.BlurRadius,
					SpreadRadius = sh.SpreadRadius,
				},
			});
		}

		if (shows && bg.IsVisible)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Rectangle,
				Id = e.Id,
				ZIndex = z,
				Rectangle = new RectangleRenderData { BackgroundColor = bg, CornerRadius = radius },
			});

		for (var g = (shows ? d.Gradients?.Length ?? 0 : 0) - 1; g >= 0; g--)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Gradient,
				Id = e.Id,
				ZIndex = z,
				Gradient = new GradientRenderData { Gradient = d.Gradients![g], CornerRadius = radius },
			});

		if (shows && d.Image is { } img)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Image,
				Id = e.Id,
				ZIndex = z,
				Image = new ImageRenderData
				{
					ImageData = img.ImageData,
					SourceDimensions = img.SourceDimensions,
					BackgroundColor = img.Tint.A > 0 ? img.Tint : bg,
					CornerRadius = radius,
				},
			});

		// Behind the children: a custom fill is the element's background.
		if (shows && d.Custom is { } custom)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Custom,
				Id = e.Id,
				ZIndex = z,
				Custom = new CustomRenderData { CustomData = custom.CustomData, BackgroundColor = bg, CornerRadius = radius },
			});

		var scissor = Clips(e);
		var inside = scissor ? ClipBox(e) : box;
		if (scissor)
		{
			PushCommand(new RenderCommand
			{
				BoundingBox = inside,
				CommandType = RenderCommandType.ScissorStart,
				Id = e.Id,
				ZIndex = z,
				Scroll = shows && d.Scroll is { } sc ? new ScrollRenderData { Horizontal = sc.Horizontal, Vertical = sc.Vertical } : default,
			});
			clip = inside;
			hasClip = true;
			clipWorld = e.World;
		}

		var sticky = false;
		foreach (var c in e.Children)
		{
			var child = Elems[c];
			if (child.Absolute)
				continue;
			if (child.Decl.Sticky != null)
			{
				sticky = true;
				continue;
			}
			if (!child.IsText)
			{
				EmitElem(c, z, clip, hasClip, clipWorld);
				_world = e.World;
				continue;
			}
			if (!shows || hasClip && Outside(child.BBox, e.World, clip, clipWorld))
				continue;
			ref readonly var tc = ref child.TextConfig;
			PushCommand(new RenderCommand
			{
				BoundingBox = child.BBox,
				CommandType = RenderCommandType.Text,
				Id = child.Id,
				ZIndex = z,
				Text = new TextRenderData
				{
					Text = tc.Ellipsis && hasClip ? Cut(child, clip.Right - child.BBox.X) : child.Text!,
					TextColor = tc.TextColor,
					FontId = tc.FontId,
					FontSize = tc.FontSize,
					LetterSpacing = tc.LetterSpacing,
					LineHeight = tc.LineHeight,
					Alignment = tc.Alignment,
					WrapMode = tc.WrapMode,
				},
			});
		}

		if (sticky)
			foreach (var c in e.Children)
				if (Elems[c].Decl.Sticky != null)
					EmitElem(c, z, clip, hasClip, clipWorld);
		_world = e.World;

		if (scissor)
			PushCommand(new RenderCommand { BoundingBox = inside, CommandType = RenderCommandType.ScissorEnd, Id = e.Id, ZIndex = z });

		if (!shows)
			return;
		// After the children: it frames them.
		if (d.Border is { } border && border.Width.HasBorder && (d.BorderGradients is null || border.Color.IsVisible))
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.Border,
				Id = e.Id,
				ZIndex = z,
				Border = new BorderRenderData { Color = border.Color, Width = border.Width, CornerRadius = radius },
			});

		for (var g = (d.Border is { Width.HasBorder: true } ? d.BorderGradients?.Length ?? 0 : 0) - 1; g >= 0; g--)
			PushCommand(new RenderCommand
			{
				BoundingBox = box,
				CommandType = RenderCommandType.BorderGradient,
				Id = e.Id,
				ZIndex = z,
				Gradient = new GradientRenderData { Gradient = d.BorderGradients![g], CornerRadius = radius },
				Border = new BorderRenderData { Width = d.Border!.Value.Width },
			});

		if (d.Outline is { Width: > 0, Color.IsVisible: true } outline)
		{
			var grown = outline.Offset + outline.Width;
			PushCommand(new RenderCommand
			{
				BoundingBox = new BoundingBox(box.X - grown, box.Y - grown, box.Width + grown * 2, box.Height + grown * 2),
				CommandType = RenderCommandType.Outline,
				Id = e.Id,
				ZIndex = z,
				Border = new BorderRenderData
				{
					Color = outline.Color,
					Width = BorderWidth.All((ushort)Math.Clamp(MathF.Round(outline.Width), 1, ushort.MaxValue)),
					CornerRadius = new(Grow(radius.TopLeft), Grow(radius.TopRight), Grow(radius.BottomLeft), Grow(radius.BottomRight)),
				},
			});

			// A square corner stays one.
			float Grow(float r) => r > 0 ? MathF.Max(0, r + grown) : 0;
		}
	}
}
