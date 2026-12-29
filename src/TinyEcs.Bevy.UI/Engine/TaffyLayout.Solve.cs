using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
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
		/// The measurer's version its size is from.
		public int Version;
		/// Its size in one line, once it was asked for.
		public Dimensions? Natural;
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

		/// The style it was declared with.
		public Style? Source;
		public TextLeaf? Leaf;
	}

	internal readonly TaffyTree<TextLeaf> Tree = new();
	private Dictionary<uint, Retained> _nodes = new();
	private Dictionary<uint, Retained> _kept = new();
	private readonly List<NodeId> _orphans = new();
	private NodeId[] _node = new NodeId[256];
	private Vector2[] _origin = new Vector2[256];
	// The scroll container each element is in (0: none).
	private int[] _scroller = new int[256];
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

	/// As CSS has the text in a flex box: it shrinks to its longest word and wraps to what it gets.
	private static readonly Style s_textStyle = new() { FlexShrink = 1 };
	/// But a word longer than the whole node breaks, as in a text area: the rows of a field are counted by the width of the node.
	private static readonly Style s_wrappedTextStyle = new() { FlexShrink = 1, MaxSize = new(LengthPercentageAuto.Percent(1), LengthPercentageAuto.Auto) };
	/// In a grid the percent is of the column, which would be as wide as the word.
	private static readonly Style s_gridTextStyle = new() { MaxSize = s_wrappedTextStyle.MaxSize, MinSize = new(LengthPercentageAuto.Length(0), LengthPercentageAuto.Auto) };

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

	private Dimensions NaturalSize(TextLeaf leaf) => leaf.Natural ??= MeasureText(leaf.Text, leaf.Config, 0);

	private Size<float> MeasureLeafText(TextLeaf leaf, Size<float?> known, Size<AvailableSpace> avail)
	{
		var natural = NaturalSize(leaf);
		float? limit = known.Width ?? (avail.Width.IsDefinite ? avail.Width.Value : avail.Width.IsMinContent ? LongestWord(leaf) : null);
		if (limit is float w && leaf.Config.WrapMode == TextWrapMode.Words && natural.Width > w)
		{
			var d = MeasureText(leaf.Text, leaf.Config, w);
			return new Size<float>(MathF.Min(d.Width, w), d.Height);
		}
		return new Size<float>(natural.Width, natural.Height);
	}

	/// The narrowest a text gets without a break in a word. Chinese and Japanese break between any two letters:
	/// those count one by one, but for the few pairs that stay together.
	private float LongestWord(TextLeaf leaf)
	{
		var longest = 0f;
		var text = leaf.Text.AsSpan();
		var start = 0;
		for (int i = 0, count; i < text.Length; i += count)
		{
			Rune.DecodeFromUtf16(text[i..], out var letter, out count);
			var isAlone = IsIdeographic(letter.Value);
			if (!isAlone && letter.Value is not (' ' or '\n'))
				continue;
			Count(text[start..i]);
			start = i + count;
			if (isAlone)
				Count(text[i..start]);
		}
		Count(text[start..]);
		return longest;

		void Count(ReadOnlySpan<char> word)
		{
			if (!word.IsEmpty)
				longest = MathF.Max(longest, _measurer.MeasureText(word, leaf.Config.FontId, leaf.Config.FontSize, leaf.Config.LetterSpacing).Width);
		}
	}

	/// As LineBreaker.IsIdeographic, which breaks the lines when they are painted.
	private static bool IsIdeographic(int c)
		=> c >= 0x2E80 && c is <= 0x312F or >= 0x3190 and <= 0xA4CF or >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE4F or >= 0xFF01 and <= 0xFF9F or >= 0x20000 and <= 0x3FFFD;

	private static bool Row(Style s) => s.FlexDirection is Tf.FlexDirection.Row or Tf.FlexDirection.RowReverse;

	/// A length or a percent of <paramref name="basis"/>.
	internal static float Resolve(LengthPercentage v, float basis)
		=> v.Raw.Tag == CompactLength.PercentTag ? v.Raw.Value * basis : v.Raw.Value;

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
		var space = new Size<AvailableSpace>(AvailableSpace.Definite(_dimensions.Width), AvailableSpace.Definite(_dimensions.Height));
		if (Tree.Dirty(_node[0]))
			Tree.ComputeLayoutWithMeasure(_node[0], space, _measure);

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
						scroll.Add(new ScrollState { Id = e.Id, Position = sc.Start });
						k = scroll.Count - 1;
					}
					ref var s = ref CollectionsMarshal.AsSpan(scroll)[k];
					s.Camera = Elems[e.Surface].Camera;
					s.Horizontal = sc.Horizontal;
					s.Vertical = sc.Vertical;
					s.Container = e.BBox;
					s.Content = content;
					// Clamped before it offsets the children (no frame of overscroll).
					s.Position.X = MathF.Max(MathF.Min(s.Position.X, content.Width - l.Size.Width), 0);
					s.Position.Y = MathF.Max(MathF.Min(s.Position.Y, content.Height - l.Size.Height), 0);
					s.OpenThisFrame = true;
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
			_nodes.Remove(e.Id, out var r);
			// An id that changed between element and text run: start over.
			if (r != null && (r.Leaf != null) != e.IsText)
			{
				Tree.Remove(r.Node);
				r = null;
			}

			if (r != null)
			{
				if (e.IsText)
				{
					var leaf = r.Leaf!;
					if (!string.Equals(leaf.Text, e.Text, StringComparison.Ordinal) || !SameMetrics(leaf.Config, e.TextConfig) || leaf.Version != _measurer.Version || !ReferenceEquals(Tree.Style(r.Node), e.Style))
					{
						leaf.Text = e.Text!;
						leaf.Config = e.TextConfig;
						leaf.Version = _measurer.Version;
						leaf.Natural = null;
						Tree.SetStyle(r.Node, e.Style);
					}
				}
				else
				{
					if (!(ReferenceEquals(r.Source, e.Style) || SameBox(r.Source!, e.Style)))
						Tree.SetStyle(r.Node, Derive(r, e.Style));
					r.Source = e.Style;
					if (!SameChildren(r.Node, e))
						Tree.SetChildren(r.Node, Kids(e));
				}
			}
			else if (e.IsText)
			{
				var leaf = new TextLeaf { Text = e.Text!, Config = e.TextConfig, Version = _measurer.Version };
				leaf.Measure = (known, avail) => MeasureLeafText(leaf, known, avail);
				r = new Retained { Node = Tree.NewLeafWithContext(e.Style, leaf), Leaf = leaf };
			}
			else
			{
				r = new Retained { Source = e.Style };
				r.Node = Tree.NewWithChildren(Derive(r, e.Style), Kids(e));
			}
			_node[i] = r.Node;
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
	/// its parent's box).
	private static Style Derive(Retained r, Style s)
	{
		if (s.Position != Position.Static)
			return s;
		var d = r.Own(s);
		d.Position = Position.Relative;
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
