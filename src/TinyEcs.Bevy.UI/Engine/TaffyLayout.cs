using System.Numerics;
using TinyEcs.Bevy.UI.Paint;
using TaffySharp;
using Tf = TaffySharp;

namespace TinyEcs.Bevy.UI;

/// The layout engine: a retained element tree laid out by Taffy. Declare the tree between
/// <see cref="BeginLayout"/> / <see cref="EndLayout"/>, then read back render commands, element
/// boxes and scroll containers. Each element comes with its Taffy style (its box) and a
/// declaration (its paint: colours, image, custom, border, shadow, its clip and scroll, and the z
/// and clip of an absolute element in <c>Floating</c>; its <c>Layout</c> is only read for
/// <c>ClipContent</c>).
///
/// On top of CSS flexbox the engine keeps the two rules the UI was built on: a percent
/// along a flex parent's main axis is a share of what the gaps and the non-growing siblings leave,
/// and a text run in a flex row wraps to the whole row, not to what its siblings leave. A text run
/// wraps only under an element whose width doesn't come from its content. An absolute element is
/// placed in its parent's box, outside the parent's scroll offset, and paints as a z root of its own.
public sealed partial class TaffyLayout
{
	/// One declared element (or the text run of one) of the current frame. Pooled across layouts.
	internal sealed class Elem
	{
		/// Element id. A text run gets <c>ElementId.HashNumber(0, ownerId)</c>.
		public uint Id;
		public int Parent;
		/// Arena indices in declaration order (a text run comes first: it is declared first).
		public readonly List<int> Children = new();
		/// Paint only. Default for a text run.
		public ElementDeclaration Decl;
		/// The box. Unused for a text run (a measured leaf).
		public Style Style = null!;
		/// Set on text runs only.
		public string? Text;
		public TextConfig TextConfig;
		/// Its node, once the tree is synced.
		public Retained Kept = null!;
		/// Whether its size surely does not come from its content.
		public bool IsWidthGiven, IsHeightGiven;
		/// If not: the highest box it is in of which this is true, itself or one above.
		public int WidthTop, HeightTop;
		/// Whether it has something in it that fix_pass began anew with.
		public bool IsAboveStarted;
		/// Absolute box after the solve (scroll offsets of the enclosing containers applied).
		public BoundingBox BBox;
		/// The index of the viewport it is in: 0, or that of one opened by <see cref="OpenSurface"/>, which is its own.
		public int Surface;
		/// Of such a viewport.
		public ulong Camera;
		/// Where the transforms put it, its own and those above; null without any.
		public Matrix3x2? World;

		public bool IsText => Text != null;
		public bool Absolute => Style.Position == Position.Absolute;
	}

	/// Retained per scroll container (by element id), across frames.
	internal struct ScrollState
	{
		public uint Id;
		public ulong Camera;
		/// Positive = scrolled right / down.
		public Vector2 Position;
		public BoundingBox Container;
		public Dimensions Content;
		public bool Horizontal;
		public bool Vertical;
		/// Laid out by the last <see cref="EndLayout"/>.
		public bool OpenThisFrame;
	}

	private readonly ITextMeasurer _measurer;
	private Dimensions _dimensions;
	/// Index 0 is the implicit root: the viewport, fixed to the layout dimensions.
	internal readonly List<Elem> Elems = new();
	private readonly List<Elem> _pool = new();
	private readonly List<int> _open = new();
	private RenderCommand[] _commands = new RenderCommand[256];
	private int _commandCount;
	/// Element id -> last laid-out box (answers <see cref="ElementData"/>, also between frames).
	private readonly Dictionary<uint, BoundingBox> _boxes = new();
	/// Element id -> its <see cref="Elem.World"/>, of those that have one.
	private readonly Dictionary<uint, Matrix3x2> _worlds = new();
	/// Element id -> the camera of its viewport, of those in one that has one.
	private readonly Dictionary<uint, ulong> _cameras = new();
	private readonly HashSet<uint> _hidden = new();
	private readonly Dictionary<uint, Vector4> _clipReaches = new(), _radii = new();
	private readonly Dictionary<ulong, (Dimensions Size, Style Style)> _surfaces = new();
	private ulong _pointerCamera;
	/// Kept in declaration order of the last layout (inner containers after outer ones).
	internal readonly List<ScrollState> Scroll = new();
	private Vector2 _pointer;

	public TaffyLayout(Dimensions dimensions, ITextMeasurer measurer)
	{
		_dimensions = dimensions;
		_measurer = measurer;
		Tree.DisableRounding();
		_measure = MeasureLeaf;
	}

	public ITextMeasurer Measurer => _measurer;

	public Dimensions LayoutDimensions
	{
		get => _dimensions;
		set => _dimensions = value;
	}

	public ReadOnlySpan<RenderCommand> RenderCommands => _commands.AsSpan(0, _commandCount);

	private static readonly uint RootId = ElementId.Hash("Ui__Root").Id;

	public void BeginLayout()
	{
		foreach (var e in Elems)
			_pool.Add(e);
		Elems.Clear();
		_open.Clear();
		_commandCount = 0;
		var root = Take();
		root.Id = RootId;
		root.Parent = -1;
		root.Style = _rootStyle;
		Elems.Add(root);
		_open.Add(0);
	}

	private Elem Take()
	{
		Elem e;
		if (_pool.Count > 0)
		{
			e = _pool[^1];
			_pool.RemoveAt(_pool.Count - 1);
			e.Children.Clear();
		}
		else
		{
			e = new Elem();
		}
		e.Decl = default;
		e.Text = null;
		e.TextConfig = default;
		e.BBox = default;
		e.World = null;
		(e.Surface, e.Camera) = (0, 0);
		return e;
	}

	private int Push(Elem e)
	{
		if (_open.Count == 0)
			throw new InvalidOperationException("declared outside BeginLayout/EndLayout");
		var parent = _open[^1];
		(e.Parent, e.Surface) = (parent, Elems[parent].Surface);
		var i = Elems.Count;
		Elems.Add(e);
		Elems[parent].Children.Add(i);
		return i;
	}

	/// Opens an element: <paramref name="style"/> lays it out, <paramref name="decl"/> paints it.
	/// The style is kept by reference: hand an unchanged element the same instance.
	public void OpenElement(in ElementDeclaration decl, Style style)
	{
		var e = Take();
		e.Id = decl.Id.Id;
		e.Decl = decl;
		e.Style = style;
		_open.Add(Push(e));
	}

	/// Opens a further viewport beside the first one: what is declared until its <see cref="CloseElement"/> is laid out in it as roots, and its boxes are from its top left.
	public void OpenSurface(ulong camera, Dimensions size)
	{
		if (!_surfaces.TryGetValue(camera, out var known) || known.Size.Width != size.Width || known.Size.Height != size.Height)
		{
			var style = RootStyle(size);
			(style.Position, style.Inset) = (Position.Absolute, new(LengthPercentageAuto.Length(0), LengthPercentageAuto.Auto, LengthPercentageAuto.Length(0), LengthPercentageAuto.Auto));
			_surfaces[camera] = known = (size, style);
		}
		OpenElement(new ElementDeclaration { Id = ElementId.HashNumber((uint)camera, RootId) }, known.Style);
		var i = _open[^1];
		(Elems[i].Surface, Elems[i].Camera) = (i, camera);
	}

	public void CloseElement()
	{
		// The root stays open until EndLayout.
		if (_open.Count > 1)
			_open.RemoveAt(_open.Count - 1);
	}

	public void AddText(string text, in TextConfig config)
	{
		var owner = Elems[_open[^1]].Id;
		var e = Take();
		e.Id = ElementId.HashNumber(0, owner).Id;
		e.Style = s_textStyle;
		e.Text = text;
		e.TextConfig = config;
		Push(e);
	}

	public ReadOnlySpan<RenderCommand> EndLayout()
	{
		_open.Clear();
		Solve();
		_boxes.Clear();
		_worlds.Clear();
		_cameras.Clear();
		_hidden.Clear();
		_clipReaches.Clear();
		_radii.Clear();
		foreach (var e in Elems)
		{
			_boxes[e.Id] = e.BBox;
			if (e.Decl.IsHidden)
				_hidden.Add(e.Id);
			if (e.Decl.CornerRadius is { HasRadius: true } r)
				_radii[e.Id] = new(Usable(r.TopLeft), Usable(r.TopRight), Usable(r.BottomRight), Usable(r.BottomLeft));
			if (e.Decl.ClipMargin != default && Clips(e))
			{
				var (box, clip) = (e.BBox, ClipBox(e));
				_clipReaches[e.Id] = new(box.X - clip.X, box.Y - clip.Y, clip.Right - box.Right, clip.Bottom - box.Bottom);
			}
			if (e.Surface > 0)
				_cameras[e.Id] = Elems[e.Surface].Camera;
			// A parent comes before its children.
			e.World = e.Parent >= 0 ? Elems[e.Parent].World : null;
			if (e.Decl.Transform is { } own && own.Around(e.BBox) is { IsIdentity: false } moved)
				e.World = e.World is { } above ? moved * above : moved;
			if (e.World is { } world)
				_worlds[e.Id] = world;
		}
		Emit();
		return RenderCommands;
	}

	public ElementData ElementData(ElementId id)
		=> _boxes.TryGetValue(id.Id, out var b) ? new ElementData { BoundingBox = b, Found = true } : default;

	/// <summary>The camera of the viewport an element is in; 0 for the first one, and for one that is not there.</summary>
	public ulong CameraOf(ElementId id) => _cameras.Count > 0 && _cameras.TryGetValue(id.Id, out var camera) ? camera : 0;

	/// <summary>What the border in the layout, and the padding when asked, take from each side of an element; 0 for one that is not there.</summary>
	internal (float Left, float Top, float Right, float Bottom) InsetsOf(ElementId id, bool withPadding)
	{
		if (!_nodes.TryGetValue(id.Id, out var kept))
			return default;
		var layout = Tree.Layout(kept.Node);
		var (b, p) = (layout.Border, withPadding ? layout.Padding : default);
		return (b.Left + p.Left, b.Top + p.Top, b.Right + p.Right, b.Bottom + p.Bottom);
	}

	/// <summary>The elements that are in the layout but not painted.</summary>
	internal HashSet<uint> Hidden => _hidden;

	/// <summary>How much further than its box an element shows what is in it: left, top, right, bottom. 0 without a <see cref="OverflowClipMargin"/>.</summary>
	internal Vector4 ClipReachOf(ElementId id) => _clipReaches.GetValueOrDefault(id.Id);

	/// <summary>Of the corners of an element: top left, top right, bottom right, bottom left.</summary>
	internal Vector4 RadiiOf(ElementId id) => _radii.GetValueOrDefault(id.Id);

	private static float Usable(float radius) => radius > 0 ? MathF.Min(radius, 1e6f) : 0;

	/// <summary>Where the transforms put an element; null without any.</summary>
	public Matrix3x2? TransformOf(ElementId id) => _worlds.Count > 0 && _worlds.TryGetValue(id.Id, out var world) ? world : null;

	/// <summary>A point of the surface in the space of an element's box; not a number when nothing is left of the element.</summary>
	public Vector2 ToElement(ElementId id, Vector2 point) => new ComputedNode { Transform = TransformOf(id) }.ToLocal(point);

	private void PushCommand(in RenderCommand c)
	{
		if (_commandCount == _commands.Length)
			Array.Resize(ref _commands, _commands.Length * 2);
		_commands[_commandCount] = c;
		_commands[_commandCount].Transform = _world;
		_commands[_commandCount].Camera = _camera;
		_commands[_commandCount++].Window = _window;
	}

	// ── scroll containers, the wheel and the pointer ─────────────────────────

	public void SetPointerState(Vector2 position, ulong camera = 0) => (_pointer, _pointerCamera) = (position, camera);

	/// Applies the wheel to the innermost scroll container under the pointer (call before
	/// <see cref="BeginLayout"/>). Positive y scrolls up. Containers not laid out last frame are dropped.
	public void UpdateScrollContainers(Vector2 scrollDelta)
	{
		// A recycled id must not inherit a dead container's offset. In place, keeping declaration order.
		var n = 0;
		for (var i = 0; i < Scroll.Count; i++)
		{
			var s = Scroll[i];
			if (!s.OpenThisFrame || !_boxes.ContainsKey(s.Id))
				continue;
			s.OpenThisFrame = false;
			Scroll[n++] = s;
		}
		Scroll.RemoveRange(n, Scroll.Count - n);

		// Inner containers come after outer ones.
		for (var i = Scroll.Count - 1; i >= 0; i--)
		{
			var s = Scroll[i];
			if (s.Camera != _pointerCamera || !s.Container.Contains(ToElement(new ElementId { Id = s.Id }, _pointer)))
				continue;
			// A vertical wheel scrolls a horizontal-only (or not vertically overflowing) container sideways.
			var (dx, dy) = (scrollDelta.X, scrollDelta.Y);
			if (s.Horizontal && dy != 0 && (!s.Vertical || s.Content.Height <= s.Container.Height))
			{
				dx += dy;
				dy = 0;
			}
			if (s.Vertical && dy != 0)
				s.Position.Y = Math.Clamp(s.Position.Y - dy * 30, 0, MathF.Max(0, s.Content.Height - s.Container.Height));
			if (s.Horizontal && dx != 0)
				s.Position.X = Math.Clamp(s.Position.X - dx * 30, 0, MathF.Max(0, s.Content.Width - s.Container.Width));
			Scroll[i] = s;
			return;
		}
	}

	public ScrollContainerData ScrollContainerData(ElementId id)
	{
		foreach (var s in Scroll)
			if (s.Id == id.Id)
				return new ScrollContainerData
				{
					ScrollPosition = s.Position,
					ScrollContainerDimensions = new Dimensions(s.Container.Width, s.Container.Height),
					ContentDimensions = s.Content,
					Config = new ScrollConfig(s.Horizontal, s.Vertical),
					Found = true,
				};
		return default;
	}

	/// Sets a scroll container's offset (clamped at the next layout). No-op for an unknown id.
	public void SetScrollPosition(ElementId id, Vector2 position)
	{
		for (var i = 0; i < Scroll.Count; i++)
		{
			if (Scroll[i].Id != id.Id)
				continue;
			var s = Scroll[i];
			s.Position = position;
			Scroll[i] = s;
			return;
		}
	}
}
