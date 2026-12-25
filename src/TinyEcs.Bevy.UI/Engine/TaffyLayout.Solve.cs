using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using TaffySharp;
using Tf = TaffySharp;

namespace TinyEcs.Bevy.UI;

// The declared tree -> Taffy -> absolute element boxes.
public sealed partial class TaffyLayout
{
	/// A text run's measure context.
	internal sealed class TextLeaf
	{
		public string Text = "";
		public TextConfig Config;
		/// Wrap to the width Taffy offers.
		public bool Wraps;
		/// The measurer's version its size is from.
		public int Version;
		/// fix_pass's last width for a row of the given width.
		public bool HasFix;
		public float FixAvail;
		public Dimension FixWidth;
		/// Made once per leaf: Taffy's measure callback without a closure per call.
		public Func<Size<float?>, Size<AvailableSpace>, Size<float>> Measure = null!;
	}

	/// An element's node, kept across layouts so Taffy's cache survives an unchanged subtree.
	internal sealed class Retained
	{
		public NodeId Node;
		/// Used again for whatever the node gets other than the style it was declared with.
		private Style? _own;

		public Style Own(Style from)
		{
			_own ??= new();
			if (!ReferenceEquals(_own, from))
				_own.CopyFrom(from);
			return _own;
		}

		/// The style it was declared with, and what the node got from it (before fix_pass).
		public Style? Source;
		public float MainPercent;
		public bool ParentRow;
		public bool Fixed;
		public TextLeaf? Leaf;
		/// In this frame: a dirty node does not say whether it is that or something in it.
		public bool IsRestyled = true;
		/// Of the last layout, see <see cref="Elem"/>.
		public bool IsWidthGiven, IsHeightGiven;
		/// Whether fix_pass began anew with it in this layout.
		public bool IsStarted;
		/// As the last layout left it.
		public Size<float> Size;
	}

	internal readonly TaffyTree<TextLeaf> Tree = new();
	private Dictionary<uint, Retained> _nodes = new();
	private Dictionary<uint, Retained> _kept = new();
	private readonly List<NodeId> _orphans = new();
	private NodeId[] _node = new NodeId[256];
	private Vector2[] _origin = new Vector2[256];
	// The scroll container each element is in (0: none).
	private int[] _scroller = new int[256];
	private readonly List<int> _fixes = new();
	private readonly List<int> _stack = new();
	private readonly List<int> _openScroll = new();
	private readonly List<ScrollState> _scrollScratch = new();
	private readonly Func<LayoutInput, NodeId, TextLeaf?, Style, LayoutOutput> _measure;
	private static readonly Func<object, float, float> s_noCalc = static (_, _) => 0f;
	private static readonly Func<Size<float?>, Size<AvailableSpace>, Size<float>> s_zero = static (_, _) => Size.Zero;

	private Style _rootStyle = RootStyle(default);
	private Dimensions _rootDims;

	/// The viewport: a row of the roots, sized to the surface.
	private static Style RootStyle(Dimensions d) => new()
	{
		Size = new(Dimension.Length(d.Width), Dimension.Length(d.Height)),
		MinSize = new(LengthPercentageAuto.Length(0), LengthPercentageAuto.Length(0)),
		FlexShrink = 0,
		JustifyContent = Tf.AlignContent.FlexStart,
		AlignItems = Tf.AlignItems.FlexStart,
		Position = Position.Relative,
	};

	private static readonly Style s_textStyle = new()
	{
		FlexShrink = 0,
		MinSize = new(LengthPercentageAuto.Length(0), LengthPercentageAuto.Length(0)),
	};

	/// Text measured as one line, or wrapped to <paramref name="maxWidth"/> (> 0), the height
	/// scaled to an explicit line height.
	private Dimensions MeasureText(string text, in TextConfig cfg, float maxWidth)
	{
		var d = _measurer.MeasureText(text, cfg.FontId, cfg.FontSize, cfg.LetterSpacing, maxWidth);
		if (cfg.LineHeight > 0 && _measurer.MeasureText("x", cfg.FontId, cfg.FontSize, 0).Height is > 0 and var line)
			d.Height *= cfg.LineHeight / line;
		return d;
	}

	private LayoutOutput MeasureLeaf(LayoutInput inputs, NodeId _, TextLeaf? leaf, Style style)
		=> Compute.ComputeLeafLayout(inputs, style, s_noCalc, leaf?.Measure ?? s_zero);

	private Size<float> MeasureLeafText(TextLeaf leaf, Size<float?> known, Size<AvailableSpace> avail)
	{
		var natural = MeasureText(leaf.Text, leaf.Config, 0);
		float? limit = known.Width ?? (leaf.Wraps && avail.Width.IsDefinite ? avail.Width.Value : null);
		if (limit is float w && leaf.Config.WrapMode == TextWrapMode.Words && natural.Width > w)
		{
			var d = MeasureText(leaf.Text, leaf.Config, w);
			return new Size<float>(MathF.Min(d.Width, w), d.Height);
		}
		return new Size<float>(natural.Width, natural.Height);
	}

	private static bool Row(Style s) => s.FlexDirection is Tf.FlexDirection.Row or Tf.FlexDirection.RowReverse;

	private static bool IsPercent(Dimension d) => d.Raw.Tag == CompactLength.PercentTag;

	/// A length or a percent of <paramref name="basis"/>.
	internal static float Resolve(LengthPercentage v, float basis)
		=> v.Raw.Tag == CompactLength.PercentTag ? v.Raw.Value * basis : v.Raw.Value;

	/// The fraction of a percent along its flex parent's main axis, or -1.
	private float MainPercent(int i)
	{
		var e = Elems[i];
		if (e.Parent < 0 || e.IsText || e.Absolute)
			return -1;
		var p = Elems[e.Parent].Style;
		if (p.Display != Tf.Display.Flex)
			return -1;
		var d = Row(p) ? e.Style.Size.Width : e.Style.Size.Height;
		return IsPercent(d) ? d.Raw.Value : -1;
	}

	/// Whether element <paramref name="i"/> takes its width from its content: its text grows it rather than wrap.
	private bool FitsContentWidth(int i)
	{
		var e = Elems[i];
		var s = e.Style;
		if (!s.Size.Width.IsAuto() || !s.MaxSize.Width.IsAuto())
			return false;
		if (e.Absolute)
			return s.Inset.Left.IsAuto() || s.Inset.Right.IsAuto();
		if (e.Parent < 0)
			return false;
		var p = Elems[e.Parent].Style;
		if (p.Display != Tf.Display.Flex)
			return false;
		return Row(p) ? s.FlexGrow <= 0 : (s.AlignSelf ?? p.AlignItems) != Tf.AlignItems.Stretch;
	}

	/// Whether fix_pass sizes element <paramref name="i"/>: a percent on its flex parent's main
	/// axis, or a wrapping text run in a flex row.
	private bool NeedsFix(int i)
	{
		var e = Elems[i];
		if (e.IsText)
		{
			if (e.Parent < 0 || e.TextConfig.WrapMode != TextWrapMode.Words)
				return false;
			var p = Elems[e.Parent].Style;
			return p.Display == Tf.Display.Flex && Row(p);
		}
		return MainPercent(i) >= 0;
	}

	/// Lays out <see cref="Elems"/> into <c>Elem.BBox</c>, and refreshes the scroll containers'
	/// boxes and content sizes.
	private void Solve()
	{
		if (_rootDims.Width != _dimensions.Width || _rootDims.Height != _dimensions.Height)
		{
			_rootDims = _dimensions;
			_rootStyle = RootStyle(_dimensions);
		}
		Elems[0].Style = _rootStyle;
		var n = Elems.Count;
		if (_node.Length < n)
		{
			_node = new NodeId[n * 2];
			(_origin, _scroller) = (new Vector2[n * 2], new int[n * 2]);
		}
		SyncTree();
		// Sized from the parent's laid-out size (see FixPass), parents first.
		_fixes.Clear();
		for (var i = 0; i < n; i++)
			if (NeedsFix(i))
				_fixes.Add(i);

		var space = new Size<AvailableSpace>(AvailableSpace.Definite(_dimensions.Width), AvailableSpace.Definite(_dimensions.Height));
		// Without a change the boxes stay: more passes could move what does not settle.
		if (Tree.Dirty(_node[0]))
		{
			FindGiven();
			var isSettled = true;
			for (var round = 0; StartAnew(round, isSettled && round < 8); round++)
				isSettled = Settles(space);
			if (!isSettled)
			{
				// shortcut: percents nested deeper than this in boxes that take their size from them, or that never settle, stay as they
				// are here, but as in a new tree; more passes if somebody needs them.
				StartAgain();
				Settles(space, true);
			}
			KeepSizes();
		}

		var scroll = Scroll;
		_openScroll.Clear();
		// The viewport, then each absolute element by declaration order: scroll containers
		// inside an absolute element come after the in-flow ones.
		_origin[0] = Vector2.Zero;
		for (var r = 0; r < n; r++)
		{
			if (r != 0 && !Elems[r].Absolute)
				continue;
			// Depth first, parents before children.
			_stack.Clear();
			_stack.Add(r);
			while (_stack.Count > 0)
			{
				var i = _stack[^1];
				_stack.RemoveAt(_stack.Count - 1);
				var e = Elems[i];
				var at = _origin[i];
				var l = Tree.Layout(_node[i]);
				if (e.Decl.Sticky is { } keep && _scroller[i] is > 0 and var by)
				{
					var (view, room) = (Elems[by].BBox, Elems[e.Parent].BBox);
					if (at.X < view.X + keep.X) at.X = MathF.Max(at.X, MathF.Min(view.X + keep.X, room.Right - l.Size.Width));
					if (at.Y < view.Y + keep.Y) at.Y = MathF.Max(at.Y, MathF.Min(view.Y + keep.Y, room.Bottom - l.Size.Height));
				}
				e.BBox = new BoundingBox(at.X, at.Y, l.Size.Width, l.Size.Height);
				var childOrigin = at;
				if (e.Decl.Scroll is { } sc)
				{
					var content = ContentSize(i);
					var k = -1;
					for (var j = 0; j < scroll.Count; j++)
						if (scroll[j].Id == e.Id)
						{
							k = j;
							break;
						}
					if (k < 0)
					{
						scroll.Add(new ScrollState { Id = e.Id });
						k = scroll.Count - 1;
					}
					var s = scroll[k];
					s.Camera = Elems[e.Surface].Camera;
					s.Horizontal = sc.Horizontal;
					s.Vertical = sc.Vertical;
					s.Container = e.BBox;
					s.Content = content;
					// Clamped before it offsets the children (no frame of overscroll).
					s.Position.X = MathF.Max(MathF.Min(s.Position.X, content.Width - l.Size.Width), 0);
					s.Position.Y = MathF.Max(MathF.Min(s.Position.Y, content.Height - l.Size.Height), 0);
					s.OpenThisFrame = true;
					scroll[k] = s;
					childOrigin = new Vector2(at.X - s.Position.X, at.Y - s.Position.Y);
					_openScroll.Add(k);
				}
				for (var ci = e.Children.Count - 1; ci >= 0; ci--)
				{
					var c = e.Children[ci];
					var cl = Tree.Layout(_node[c]).Location;
					// An absolute child rides its parent's box, not its scroll; it is a root of its own.
					var abs = Elems[c].Absolute;
					var o = abs ? at : childOrigin;
					_origin[c] = new Vector2(o.X + cl.X, o.Y + cl.Y);
					_scroller[c] = abs ? 0 : e.Decl.Scroll != null ? i : _scroller[i];
					if (!abs)
						_stack.Add(c);
				}
			}
		}
		// This frame's containers in declaration order, the stale ones after them.
		_scrollScratch.Clear();
		foreach (var k in _openScroll)
			_scrollScratch.Add(scroll[k]);
		for (var k = 0; k < scroll.Count; k++)
			if (!_openScroll.Contains(k))
				_scrollScratch.Add(scroll[k]);
		scroll.Clear();
		scroll.AddRange(_scrollScratch);
	}

	/// Brings the retained Taffy tree in line with this frame's elements (a node per element id,
	/// restyled, re-parented or re-measured only where that changed, the undeclared ones dropped).
	/// Fills <see cref="_node"/>.
	private void SyncTree()
	{
		var n = Elems.Count;
		foreach (var orphan in _orphans)
			Tree.Remove(orphan);
		_orphans.Clear();
		_kept.Clear();
		// Children have larger indices than their parent: bottom-up, so their nodes exist.
		for (var i = n - 1; i >= 0; i--)
		{
			var e = Elems[i];
			var isFixed = NeedsFix(i);
			var parentRow = e.Parent >= 0 && Row(Elems[e.Parent].Style);
			var pct = MainPercent(i);
			var wraps = e.IsText && e.TextConfig.WrapMode == TextWrapMode.Words && !FitsContentWidth(e.Parent);

			_nodes.Remove(e.Id, out var r);
			// An id that changed between element and text run: start over.
			if (r != null && (r.Leaf != null) != e.IsText)
			{
				Tree.Remove(r.Node);
				r = null;
			}

			if (r != null)
			{
				r.IsRestyled = false;
				if (e.IsText)
				{
					// Unchanged: the node keeps fix_pass's size from the last layout.
					if (r.Fixed != isFixed)
					{
						Tree.SetStyle(r.Node, s_textStyle);
						r.Fixed = isFixed;
					}
					var leaf = r.Leaf!;
					if (!string.Equals(leaf.Text, e.Text, StringComparison.Ordinal) || !SameMetrics(leaf.Config, e.TextConfig) || leaf.Wraps != wraps || leaf.Version != _measurer.Version)
					{
						leaf.Text = e.Text!;
						leaf.Config = e.TextConfig;
						leaf.Wraps = wraps;
						leaf.Version = _measurer.Version;
						leaf.HasFix = false;
						Tree.MarkDirty(r.Node);
					}
				}
				else
				{
					if (r.Fixed != isFixed || r.MainPercent != pct || r.ParentRow != parentRow
						|| !(ReferenceEquals(r.Source, e.Style) || SameBox(r.Source!, e.Style)))
					{
						Tree.SetStyle(r.Node, Derive(r, e.Style, pct, parentRow));
						(r.Source, r.Fixed, r.MainPercent, r.ParentRow) = (e.Style, isFixed, pct, parentRow);
						r.IsRestyled = true;
					}
					else
					{
						r.Source = e.Style;
					}
					if (!SameChildren(r.Node, e))
						Tree.SetChildren(r.Node, Kids(e));
				}
			}
			else if (e.IsText)
			{
				var leaf = new TextLeaf { Text = e.Text!, Config = e.TextConfig, Wraps = wraps, Version = _measurer.Version };
				leaf.Measure = (known, avail) => MeasureLeafText(leaf, known, avail);
				r = new Retained { Node = Tree.NewLeafWithContext(s_textStyle, leaf), Fixed = isFixed, Leaf = leaf };
			}
			else
			{
				r = new Retained { Source = e.Style, Fixed = isFixed, MainPercent = pct, ParentRow = parentRow };
				r.Node = Tree.NewWithChildren(Derive(r, e.Style, pct, parentRow), Kids(e));
			}
			_node[i] = r.Node;
			e.Kept = r;
			// A repeated id gets a node of its own, dropped next frame.
			if (!_kept.TryAdd(e.Id, r))
				_orphans.Add(r.Node);
		}
		// Not declared this frame. A removed node unlinks its children, moved ones included.
		foreach (var (_, r) in _nodes)
			Tree.Remove(r.Node);
		_nodes.Clear();
		(_nodes, _kept) = (_kept, _nodes);
		// A child that moved between parents can be unlinked by its old parent's update.
		for (var i = 1; i < n; i++)
		{
			var p = Elems[i].Parent;
			if (Tree.Parent(_node[i]) != _node[p])
				Tree.SetChildren(_node[p], Kids(Elems[p]));
		}
	}

	private bool SameChildren(NodeId node, Elem e)
	{
		if (Tree.ChildCount(node) != e.Children.Count)
			return false;
		for (var k = 0; k < e.Children.Count; k++)
			if (Tree.GetChildId(node, k) != _node[e.Children[k]])
				return false;
		return true;
	}

	private NodeId[] Kids(Elem e)
	{
		if (e.Children.Count == 0)
			return Array.Empty<NodeId>();
		var kids = new NodeId[e.Children.Count];
		for (var k = 0; k < kids.Length; k++)
			kids[k] = _node[e.Children[k]];
		return kids;
	}

	/// The node's own style: every element is a containing block (an absolute child is placed in
	/// its parent's box), and a main-axis percent starts as a flex-grow by the fraction (fix_pass
	/// then sets its size).
	private static Style Derive(Retained r, Style s, float pct, bool parentRow)
	{
		if (s.Position != Position.Static && pct < 0)
			return s;
		var d = r.Own(s);
		if (d.Position == Position.Static)
			d.Position = Position.Relative;
		if (pct >= 0)
		{
			d.FlexBasis = Dimension.Length(0);
			d.FlexGrow = pct;
			var size = d.Size;
			if (parentRow)
				size.Width = Dimension.Auto;
			else
				size.Height = Dimension.Auto;
			d.Size = size;
		}
		return d;
	}

	/// What lays out a text run (its colour doesn't).
	private static bool SameMetrics(in TextConfig a, in TextConfig b)
		=> a.FontId == b.FontId && a.FontSize == b.FontSize && a.LetterSpacing == b.LetterSpacing
			&& a.LineHeight == b.LineHeight && a.WrapMode == b.WrapMode;

	/// Whether two styles lay out the same. Grids compare by instance: the caller keeps an unchanged
	/// node's style.
	internal static bool SameBox(Style a, Style b)
		=> a.Display == b.Display && a.Position == b.Position && a.Inset.Equals(b.Inset)
			&& a.Size.Equals(b.Size) && a.MinSize.Equals(b.MinSize) && a.MaxSize.Equals(b.MaxSize)
			&& a.Margin.Equals(b.Margin) && a.Padding.Equals(b.Padding) && a.Border.Equals(b.Border)
			&& a.Gap.Equals(b.Gap) && a.FlexDirection == b.FlexDirection && a.FlexWrap == b.FlexWrap
			&& a.JustifyContent == b.JustifyContent && a.AlignItems == b.AlignItems
			&& Nullable.Equals(a.AlignSelf, b.AlignSelf) && a.AlignContent == b.AlignContent
			&& a.FlexGrow == b.FlexGrow && a.FlexShrink == b.FlexShrink && a.FlexBasis == b.FlexBasis
			&& Nullable.Equals(a.AspectRatio, b.AspectRatio) && a.Overflow.Equals(b.Overflow)
			&& a.ScrollbarWidth == b.ScrollbarWidth && a.BoxSizing == b.BoxSizing
			&& a.Float == b.Float && a.Clear == b.Clear && a.Direction == b.Direction
			&& a.JustifyItems == b.JustifyItems && Nullable.Equals(a.JustifySelf, b.JustifySelf)
			&& a.GridRow.Equals(b.GridRow) && a.GridColumn.Equals(b.GridColumn)
			&& a.Display != Tf.Display.Grid;

	/// Lays out until fix_pass has nothing to change: a pass per level of nested fixes, at most. Whether it got there.
	/// The <paramref name="isLast"/> time the boxes stay as the last pass made them, and the next layout has only what changes to do.
	private bool Settles(Size<AvailableSpace> space, bool isLast = false)
	{
		for (var pass = 0; pass < 6; pass++)
		{
			Tree.ComputeLayoutWithMeasure(_node[0], space, _measure);
			if (isLast && pass == 5 || !FixPass())
				return true;
		}
		return false;
	}

	/// What fix_pass sizes from a parent that takes its size from its content starts anew when something that it depends on changed:
	/// parent and child size each other, so boxes would depend on what the tree was before, or grow with every layout. Until then it
	/// stays as the last layout left it, and fix_pass leaves it alone. For the others there is one size only, and it stays.
	/// Whether it found any: in a later <paramref name="round"/> those that the layout moved, and while it <paramref name="mayRepeat"/> those
	/// that began already, but in a box that has another size since.
	private bool StartAnew(int round, bool mayRepeat)
	{
		var found = round == 0;
		foreach (var i in _fixes)
		{
			var e = Elems[i];
			if (round == 0)
				e.Kept.IsStarted = false;
			if (e.Kept.IsStarted && !mayRepeat || IsParentGiven(i) || !IsTouched(i, round > 0))
				continue;
			e.Kept.IsStarted = found = true;
		}
		if (found)
			foreach (var i in _fixes)
				if (Elems[i].Kept.IsStarted)
					Restart(i, false);
		if (round > 0)
			KeepSizes();
		return found;
	}

	private void KeepSizes()
	{
		foreach (var e in Elems)
			e.Kept.Size = Tree.Layout(e.Kept.Node).Size;
	}

	/// Those that did not settle once more, now with all that has a part in their room: what the layouts before left there would show.
	private void StartAgain()
	{
		foreach (var e in Elems)
			e.IsAboveStarted = false;
		foreach (var i in _fixes)
			if (Elems[i].Kept.IsStarted)
				for (var p = Elems[i].Parent; p >= 0 && !Elems[p].IsAboveStarted; p = Elems[p].Parent)
					Elems[p].IsAboveStarted = true;
		foreach (var i in _fixes)
			if (Elems[i].Kept.IsStarted || IsParentGiven(i) && Elems[Elems[i].Parent].IsAboveStarted)
				Restart(i, true);
	}

	private void Restart(int i, bool all)
	{
		var e = Elems[i];
		// Any size is 100% of a parent that is as large as its content: a page that filled the screen stays as wide in a window.
		if (!all && e.Kept.MainPercent == 1)
			return;
		if (!e.IsText)
			Tree.SetStyle(_node[i], Derive(e.Kept, e.Style, e.Kept.MainPercent, e.Kept.ParentRow));
		else if (!Tree.Style(_node[i]).Size.Width.IsAuto())
			Tree.SetStyle(_node[i], s_textStyle);
	}

	/// Whether the main axis of the parent of a fix is given.
	private bool IsParentGiven(int i)
	{
		var p = Elems[Elems[i].Parent];
		return Row(p.Style) ? p.IsWidthGiven : p.IsHeightGiven;
	}

	/// Whether a fix in a parent sized by its content may come out otherwise than in the last layout. All boxes sized by content that it
	/// is in, up to the highest, depend on each other; that one on the box around it, which does not depend on them.
	private bool IsTouched(int i, bool isLaidOut)
	{
		var (p, isStarted) = (Elems[Elems[i].Parent], Elems[i].Kept.IsStarted);
		// Heights depend on widths too: texts wrap.
		return !p.IsWidthGiven && IsZoneTouched(p.WidthTop, isLaidOut, isStarted) || !Row(p.Style) && IsZoneTouched(p.HeightTop, isLaidOut, isStarted);
	}

	private bool IsZoneTouched(int highest, bool isLaidOut, bool isStarted)
	{
		var top = Elems[highest];
		var around = Elems[top.Parent];
		if (isLaidOut)
			return !isStarted && Tree.Layout(top.Kept.Node).Size != top.Kept.Size || Tree.Layout(around.Kept.Node).Size != around.Kept.Size;
		if (Tree.Dirty(top.Kept.Node) || around.Kept.IsRestyled || Elems[0].Kept.IsRestyled)
			return true;
		// Its siblings have a part in its size.
		var (s, a) = (top.Style, around.Style);
		return Tree.Dirty(around.Kept.Node) && (a.Display != Tf.Display.Flex || a.FlexWrap != Tf.FlexWrap.NoWrap || s.FlexGrow > 0 || s.FlexShrink > 0);
	}

	/// Parents first.
	private void FindGiven()
	{
		for (var i = 0; i < Elems.Count; i++)
		{
			var e = Elems[i];
			var (isWidth, isHeight) = (IsGiven(e, true), IsGiven(e, false));
			(e.IsWidthGiven, e.IsHeightGiven) = (isWidth, isHeight);
			if (!isWidth)
				e.WidthTop = Elems[e.Parent].IsWidthGiven ? i : Elems[e.Parent].WidthTop;
			if (!isHeight)
				e.HeightTop = Elems[e.Parent].IsHeightGiven ? i : Elems[e.Parent].HeightTop;
			var r = e.Kept;
			r.IsRestyled |= (r.IsWidthGiven, r.IsHeightGiven) != (isWidth, isHeight);
			(r.IsWidthGiven, r.IsHeightGiven) = (isWidth, isHeight);
		}
	}

	/// Whether an element's width (or height) surely does not come from what is in it.
	private bool IsGiven(Elem e, bool width)
	{
		if (e.Parent < 0)
			return true;
		if (e.IsText)
			return false;
		var (s, p) = (e.Style, Elems[e.Parent]);
		var isParentGiven = width ? p.IsWidthGiven : p.IsHeightGiven;
		var (size, min, max) = width ? (s.Size.Width, s.MinSize.Width, s.MaxSize.Width) : (s.Size.Height, s.MinSize.Height, s.MaxSize.Height);
		bool IsKnown(CompactLength length) => length.Tag == CompactLength.LengthTag || length.Tag == CompactLength.PercentTag && isParentGiven;
		var isFlex = p.Style.Display == Tf.Display.Flex;
		var isMain = isFlex && Row(p.Style) == width;
		if (!IsKnown(min.Raw) || !max.IsAuto() && !IsKnown(max.Raw) || s.AspectRatio != null)
			return false;
		if (!size.IsAuto())
			return IsKnown(size.Raw) && (!isMain || e.Absolute || s.FlexShrink == 0 && (s.FlexBasis.IsAuto() || IsKnown(s.FlexBasis.Raw)));
		if (e.Absolute)
			return isParentGiven && ((width ? s.JustifySelf : s.AlignSelf)?.IsStretchOrNormal() ?? true)
				&& !(width ? s.Inset.Left.IsAuto() || s.Inset.Right.IsAuto() : s.Inset.Top.IsAuto() || s.Inset.Bottom.IsAuto());
		if (!isParentGiven || !isFlex)
			return false;
		return isMain ? s.FlexGrow > 0 && IsKnown(s.FlexBasis.Raw)
			: p.Style.FlexWrap == Tf.FlexWrap.NoWrap && (s.AlignSelf ?? p.Style.AlignItems) == Tf.AlignItems.Stretch;
	}

	/// Sizes from the parent's resolved main axis what flexbox can't express: a text in a row
	/// wraps to the whole row (not what its siblings leave), and a percent takes its share of what
	/// the gaps, the margins and the non-growing siblings leave. Whether any style changed (lay
	/// out again).
	private bool FixPass()
	{
		var changed = false;
		foreach (var i in _fixes)
		{
			var e = Elems[i];
			if (!e.Kept.IsStarted && !IsParentGiven(i))
				continue;
			var p = e.Parent;
			var ps = Elems[p].Style;
			var row = Row(ps);
			var pl = Tree.Layout(_node[p]);
			var inner = Main(pl.Size, row) - Margin(pl.Padding, row) - Margin(pl.Border, row) - Main(pl.ScrollbarSize, row);
			var gap = Resolve(row ? ps.Gap.Width : ps.Gap.Height, inner);
			var kids = 0;
			foreach (var c in Elems[p].Children)
				if (!Elems[c].Absolute)
					kids++;
			var avail = inner - (Math.Max(kids, 1) - 1) * gap;
			var cur = Tree.Style(_node[i]);
			if (e.IsText)
			{
				var leaf = Tree.GetNodeContext(_node[i])!;
				Dimension w;
				if (leaf.HasFix && leaf.FixAvail == avail)
				{
					w = leaf.FixWidth;
				}
				else
				{
					var natural = MeasureText(leaf.Text, leaf.Config, 0);
					w = avail > 0 && natural.Width > avail
						? Dimension.Length(MathF.Min(MeasureText(leaf.Text, leaf.Config, avail).Width, avail))
						: Dimension.Auto;
					(leaf.HasFix, leaf.FixAvail, leaf.FixWidth) = (true, avail, w);
				}
				if (cur.Size.Width != w)
				{
					var s = e.Kept.Own(cur);
					s.Size = new Size<Dimension>(w, s.Size.Height);
					Tree.SetStyle(_node[i], s);
					changed = true;
				}
			}
			else
			{
				var used = 0f;
				foreach (var c in Elems[p].Children)
				{
					if (Elems[c].Absolute)
						continue;
					var l = Tree.Layout(_node[c]);
					var grows = !Elems[c].IsText && (MainPercent(c) >= 0 || Elems[c].Style.FlexGrow > 0);
					used += Margin(l.Margin, row) + (grows ? 0 : Main(l.Size, row));
				}
				var size = Dimension.Length(MathF.Max(MainPercent(i) * (avail - used), 0));
				var sz = cur.Size;
				var same = cur.FlexBasis.IsAuto() && cur.FlexGrow == 0 && (row ? sz.Width : sz.Height) == size;
				if (!same)
				{
					var s = e.Kept.Own(cur);
					(s.FlexBasis, s.FlexGrow) = (Dimension.Auto, 0);
					s.Size = row ? new Size<Dimension>(size, sz.Height) : new Size<Dimension>(sz.Width, size);
					Tree.SetStyle(_node[i], s);
					changed = true;
				}
			}
		}
		return changed;
	}

	private static float Main(Size<float> s, bool row) => row ? s.Width : s.Height;
	private static float Margin(Rect<float> r, bool row) => row ? r.Left + r.Right : r.Top + r.Bottom;

	/// The scroll content size. A flex line: the children laid end to end from the padding (gaps
	/// and margins included, alignment ignored), across the largest child, plus the padding.
	/// Otherwise Taffy's. The offset scrolls against the whole box, so a border in the layout and a
	/// reserved scrollbar count in it.
	private Dimensions ContentSize(int i)
	{
		var e = Elems[i];
		var s = Tree.Style(_node[i]);
		var l = Tree.Layout(_node[i]);
		if (s.Display != Tf.Display.Flex || s.FlexWrap != Tf.FlexWrap.NoWrap)
		{
			var o = l.ScrollableOverflowRect;
			return new Dimensions(o.Right + l.ScrollbarSize.Width + l.Border.Left + l.Border.Right, o.Bottom + l.ScrollbarSize.Height + l.Border.Top + l.Border.Bottom);
		}
		var row = Row(s);
		var pw = l.Padding.Left + l.Padding.Right + l.Border.Left + l.Border.Right + l.ScrollbarSize.Width;
		var ph = l.Padding.Top + l.Padding.Bottom + l.Border.Top + l.Border.Bottom + l.ScrollbarSize.Height;
		var gap = row ? Resolve(s.Gap.Width, l.Size.Width - pw) : Resolve(s.Gap.Height, l.Size.Height - ph);
		float total = 0, cross = 0;
		var kids = 0;
		foreach (var c in e.Children)
		{
			if (Elems[c].Absolute)
				continue;
			kids++;
			var k = Tree.Layout(_node[c]);
			var w = k.Size.Width + k.Margin.Left + k.Margin.Right;
			var h = k.Size.Height + k.Margin.Top + k.Margin.Bottom;
			total += row ? w : h;
			cross = MathF.Max(cross, row ? h : w);
		}
		total += (Math.Max(kids, 1) - 1) * gap;
		return row ? new Dimensions(total + pw, cross + ph) : new Dimensions(cross + pw, total + ph);
	}
}
