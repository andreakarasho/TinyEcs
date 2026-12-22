using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.UI.Render;

/// <summary>A glyph in the atlas. The page and its place there are in texels; from the pen, on the baseline, to the
/// quad's corner, and the quad's size, in physical pixels.</summary>
internal struct GlyphSlot
{
	public int Page, X, Y, Width, Height;
	public float Left, Top, QuadWidth, QuadHeight;
}

/// <summary>Whole texels, right and bottom exclusive.</summary>
internal readonly record struct TexelRect(int Left, int Top, int Right, int Bottom)
{
	public bool IsEmpty => Right <= Left || Bottom <= Top;
}

/// <summary>
/// The glyphs text is painted with, as coverage bytes. A slot is good until the next <see cref="BeginFrame"/>, and stays
/// where it is when its page grows.
/// <para>When the largest page is full, the frame goes on in a further page, so nothing it was given is overwritten.
/// The next frame starts from an empty atlas, which then holds only what is in use; when that alone takes several
/// pages, they stay until some were of no use for <see cref="Patience"/> frames.</para>
/// </summary>
internal sealed class GlyphAtlas
{
	private const int FirstSize = 256;
	// So that a text that comes and goes does not empty the atlas each time.
	private const int Patience = 60;

	private readonly int _largest;
	private readonly Dictionary<(Font Font, int Glyph, float Px), GlyphSlot> _slots = new();
	private readonly List<GlyphPage> _pages = new();
	// Since the last BeginFrame: pages were added; the atlas started empty.
	private bool _spilled, _fresh = true;
	private int _generation, _frame, _wasteful;

	/// <param name="largest">Width and height a page grows up to: the largest texture.</param>
	public GlyphAtlas(int largest)
	{
		_largest = largest;
		AddPage();
	}

	public List<GlyphPage> Pages => _pages;

	/// <summary>Call before the first <see cref="TryGet"/> of a frame: slots of the last one may become invalid.</summary>
	public void BeginFrame()
	{
		var isUsed = true;
		foreach (var page in _pages)
			isUsed &= page.UsedIn == _frame;
		_wasteful = isUsed || _pages.Count == 1 ? 0 : _wasteful + 1;
		_frame++;
		if ((_spilled && !_fresh) || _wasteful == Patience)
		{
			_wasteful = 0;
			_slots.Clear();
			_pages.RemoveRange(1, _pages.Count - 1);
			_pages[0].Empty(++_generation);
		}
		(_spilled, _fresh) = (false, _slots.Count == 0);
	}

	/// <summary>The slot of a glyph at a pixel height, rasterised on first use; false when it has no ink.</summary>
	public bool TryGet(Font font, int glyph, float px, out GlyphSlot slot)
	{
		slot = default;
		if (!(px > 0))
			return false;
		ref var cached = ref CollectionsMarshal.GetValueRefOrAddDefault(_slots, (font, glyph, px), out var known);
		if (!known)
			cached = Rasterize(font, glyph, px);
		slot = cached;
		if (slot.Width == 0)
			return false;
		_pages[slot.Page].UsedIn = _frame;
		return true;
	}

	private GlyphSlot Rasterize(Font font, int glyph, float px)
	{
		// shortcut: a glyph over half the largest page is made smaller and stretched, so it is soft, distance fields when that shows.
		var made = MathF.Min(px, _largest / 2f);
		GlyphBitmap bitmap;
		while (true)
		{
			// With an empty texel on each side.
			if (!font.Rasterize(glyph, made, out bitmap, _largest - 2))
				return default;
			if (bitmap.Coverage is not null)
				break;
			made /= 2;
		}

		if (!Place(_pages[^1], bitmap, out var x, out var y))
		{
			AddPage();
			_spilled = true;
			Place(_pages[^1], bitmap, out x, out y);
		}
		var stretch = px / made;
		return new GlyphSlot
		{
			Page = _pages.Count - 1, X = x, Y = y, Width = bitmap.Width, Height = bitmap.Height,
			Left = bitmap.Left * stretch, Top = bitmap.Top * stretch,
			QuadWidth = bitmap.Width * stretch, QuadHeight = bitmap.Height * stretch,
		};
	}

	private bool Place(GlyphPage page, in GlyphBitmap bitmap, out int x, out int y)
	{
		while (!page.TryAdd(bitmap, out x, out y))
		{
			if (page.Size >= _largest)
				return false;
			page.Grow(Math.Min(page.Size * 2, _largest), ++_generation);
		}
		return true;
	}

	private void AddPage() => _pages.Add(new GlyphPage(Math.Min(FirstSize, _largest), ++_generation));
}

/// <summary>A square of coverage bytes, filled in rows of glyphs with an empty texel around each.</summary>
internal sealed class GlyphPage
{
	private readonly List<(int Top, int Height, int End)> _rows = new();
	private int _bottom;
	private TexelRect _changed;

	public GlyphPage(int size, int generation)
	{
		Coverage = [];
		Resize(size, generation);
	}

	/// <summary>Width and height.</summary>
	public int Size { get; private set; }

	/// <summary>One byte a texel, row by row from the top.</summary>
	public byte[] Coverage { get; private set; }

	/// <summary>Moves when the page grew or was emptied, and is never that of another page of the atlas. All of it has
	/// changed then.</summary>
	public int Generation { get; private set; }

	/// <summary>The last frame of the atlas that showed a glyph of it.</summary>
	internal int UsedIn;

	/// <summary>What changed since the last call.</summary>
	public TexelRect TakeChanged()
	{
		var changed = _changed;
		_changed = default;
		return changed;
	}

	internal void Empty(int generation)
	{
		Array.Clear(Coverage);
		_rows.Clear();
		_bottom = 1;
		(Generation, _changed) = (generation, new(0, 0, Size, Size));
	}

	internal void Grow(int size, int generation)
	{
		var (old, oldSize, bottom) = (Coverage, Size, _bottom);
		Resize(size, generation);
		_bottom = bottom;
		for (var y = 0; y < oldSize; y++)
			old.AsSpan(y * oldSize, oldSize).CopyTo(Coverage.AsSpan(y * size));
	}

	private void Resize(int size, int generation)
	{
		(Size, Coverage, _bottom) = (size, new byte[size * size], 1);
		(Generation, _changed) = (generation, new(0, 0, size, size));
	}

	/// <summary>Copies a glyph in; false when there is no room.</summary>
	internal bool TryAdd(in GlyphBitmap bitmap, out int x, out int y)
	{
		(x, y) = (0, 0);
		var (width, height) = (bitmap.Width + 1, bitmap.Height + 1);
		// The lowest row it fits in, or a new one rather than waste half of that.
		var best = -1;
		for (var i = 0; i < _rows.Count; i++)
			if (_rows[i].Height >= height && _rows[i].End + width <= Size && (best < 0 || _rows[i].Height < _rows[best].Height))
				best = i;
		if ((best < 0 || _rows[best].Height > height * 2) && _bottom + height <= Size && 1 + width <= Size)
		{
			best = _rows.Count;
			_rows.Add((_bottom, height, 1));
			_bottom += height;
		}
		if (best < 0)
			return false;

		var row = _rows[best];
		(x, y) = (row.End, row.Top);
		_rows[best] = row with { End = row.End + width };
		for (var line = 0; line < bitmap.Height; line++)
			bitmap.Coverage.AsSpan(line * bitmap.Width, bitmap.Width).CopyTo(Coverage.AsSpan((y + line) * Size + x));
		var (right, bottom) = (x + bitmap.Width, y + bitmap.Height);
		_changed = _changed.IsEmpty
			? new(x, y, right, bottom)
			: new(Math.Min(_changed.Left, x), Math.Min(_changed.Top, y), Math.Max(_changed.Right, right), Math.Max(_changed.Bottom, bottom));
		return true;
	}
}
