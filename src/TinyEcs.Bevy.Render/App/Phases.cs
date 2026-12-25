using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>One thing to draw in one view.</summary>
public struct PhaseItem
{
	/// <summary>Its depth, higher is in front: in the world for 2D, in the space of the camera for 3D.</summary>
	public float Z;
	/// <summary>Neighbours of the same drawer with an equal group go into one <see cref="IDrawer.Draw"/>.</summary>
	public ulong Group;
	/// <summary>From <see cref="RenderPhases.AddDrawer"/>.</summary>
	public int Drawer;
	/// <summary>The drawer's own number: when queued, what the item is; from <see cref="IDrawer.Prepare"/> on, where its instance is.</summary>
	public int Instance;
}

/// <summary>What one view draws, in this order.</summary>
public sealed class ViewPhases
{
	/// <summary>
	/// The opaque things and those with holes, ordered by drawer and group, with a depth buffer; the
	/// transparent things from back to front, equal depths in the order they were added.
	/// </summary>
	public List<PhaseItem> Opaque = [], AlphaMask = [], Transparent = [];

	/// <summary>What shows, bent, the picture of all that is drawn before it, from back to front. Drawn before <see cref="Transparent"/>, but for what is infinitely far there.</summary>
	internal readonly List<PhaseItem> Transmissive = [];
}

/// <summary>
/// Draws the items of one kind. It is made with <see cref="RenderApp.Device"/>, and queues its items in
/// <see cref="RenderSteps.Queue"/>. What it collects in <see cref="Prepare"/> goes to the GPU in a system of
/// <see cref="RenderSteps.Prepare"/>, after <see cref="PrepareSets.Phases"/>.
/// </summary>
public interface IDrawer
{
	/// <summary>
	/// Gets each longest run of its items, sorted: writes their instances one after another, and where each
	/// one is into <see cref="PhaseItem.Instance"/>.
	/// </summary>
	void Prepare(int view, Span<PhaseItem> run);

	/// <summary>Draws a longest run of items with one <see cref="PhaseItem.Group"/>. The instances lie one after another.</summary>
	void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch);
}

/// <summary>One that takes part in the prepass of a camera too, with its opaque items and those with holes: <see cref="IDrawer.Draw"/> is called for them once more, with <see cref="RenderPass.IsPrepass"/>.</summary>
internal interface IPrepassDrawer : IDrawer;

/// <summary>Resource of the render app: the phases of each view of the frame, by its index in <see cref="ExtractedViews"/>. Views that are no cameras come after those.</summary>
public sealed class RenderPhases
{
	private const int Failed = -1;

	private readonly List<ViewPhases> _views = [];
	private readonly List<IDrawer> _drawers = [];
	private PhaseItem[] _scratch = [];
	private int _count;

	/// <summary>The phases of a view.</summary>
	public ViewPhases this[int view] => _views[view];

	/// <summary>Calls of <see cref="IDrawer.Draw"/> in the last frame.</summary>
	internal int Batches { get; private set; }

	/// <summary>Adds a drawer and returns what its items have as <see cref="PhaseItem.Drawer"/>.</summary>
	public int AddDrawer(IDrawer drawer)
	{
		_drawers.Add(drawer);
		return _drawers.Count - 1;
	}

	/// <summary>Empties the phases for a frame of so many views.</summary>
	internal void Begin(int views)
	{
		Batches = 0;
		_count = views;
		while (_views.Count < views)
			_views.Add(new());
		foreach (var view in _views)
		{
			view.Opaque.Clear();
			view.AlphaMask.Clear();
			view.Transmissive.Clear();
			view.Transparent.Clear();
		}
	}

	internal void Sort()
	{
		for (var view = 0; view < _count; view++)
		{
			Sort(_views[view].Opaque, byDepth: false);
			Sort(_views[view].AlphaMask, byDepth: false);
			Sort(_views[view].Transmissive, byDepth: true);
			Sort(_views[view].Transparent, byDepth: true);
		}
	}

	internal void Prepare(RenderErrors errors)
	{
		for (var view = 0; view < _count; view++)
		{
			Prepare(view, _views[view].Opaque, errors);
			Prepare(view, _views[view].AlphaMask, errors);
			Prepare(view, _views[view].Transmissive, errors);
			Prepare(view, _views[view].Transparent, errors);
		}
	}

	/// <summary>Draws all of a view in one pass.</summary>
	internal void Draw(ref RenderPass pass, int view, RenderErrors errors) => Draw(ref pass, view, 0, 0, errors);

	/// <summary>Draws one of the passes of a camera, in which <see cref="ViewPhases.Transmissive"/> is split so that each part shows the ones before.</summary>
	/// <param name="pass">The pass.</param>
	/// <param name="view">The camera.</param>
	/// <param name="step">From 0 to <paramref name="steps"/>.</param>
	/// <param name="steps">In how many parts it is split, at most as many as there are items. With 0 there is one pass for all.</param>
	/// <param name="errors">Gets what a drawer throws.</param>
	internal void Draw(ref RenderPass pass, int view, int step, int steps, RenderErrors errors)
	{
		var phases = _views[view];
		ReadOnlySpan<PhaseItem> glass = CollectionsMarshal.AsSpan(phases.Transmissive), transparent = CollectionsMarshal.AsSpan(phases.Transparent);
		// The sky, which glass shows too.
		var sky = 0;
		while (sky < transparent.Length && transparent[sky].Z == float.NegativeInfinity)
			sky++;
		if (step == 0)
		{
			Draw(ref pass, view, CollectionsMarshal.AsSpan(phases.Opaque), errors);
			Draw(ref pass, view, CollectionsMarshal.AsSpan(phases.AlphaMask), errors);
			Draw(ref pass, view, transparent[..sky], errors);
		}
		if (steps == 0)
			Draw(ref pass, view, glass, errors);
		else if (step > 0)
			Draw(ref pass, view, glass[PartOf(step - 1, glass.Length, steps)..PartOf(step, glass.Length, steps)], errors);
		if (step == steps)
			Draw(ref pass, view, transparent[sky..], errors);
	}

	// Where one begins: those that get one more are the first, which are the farthest away.
	private static int PartOf(int part, int count, int parts) => part * (count / parts) + Math.Min(part, count % parts);

	/// <summary>Draws what is opaque or has holes, of each <see cref="IPrepassDrawer"/>.</summary>
	internal void DrawPrepass(ref RenderPass pass, int view, RenderErrors errors)
	{
		Draw(ref pass, view, CollectionsMarshal.AsSpan(_views[view].Opaque), errors);
		Draw(ref pass, view, CollectionsMarshal.AsSpan(_views[view].AlphaMask), errors);
	}

	private void Prepare(int view, List<PhaseItem> items, RenderErrors errors)
	{
		var rest = CollectionsMarshal.AsSpan(items);
		while (!rest.IsEmpty)
		{
			var drawer = rest[0].Drawer;
			var length = 1;
			while (length < rest.Length && rest[length].Drawer == drawer)
				length++;

			var run = rest[..length];
			rest = rest[length..];
			try
			{
				_drawers[drawer].Prepare(view, run);
			}
			catch (Exception e)
			{
				errors.Add(NameOf(drawer), e);
				foreach (ref var item in run)
					item.Drawer = Failed;
			}
		}
	}

	private void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> rest, RenderErrors errors)
	{
		while (!rest.IsEmpty)
		{
			var (drawer, group) = (rest[0].Drawer, rest[0].Group);
			var length = 1;
			while (length < rest.Length && rest[length].Drawer == drawer && rest[length].Group == group)
				length++;

			var batch = rest[..length];
			rest = rest[length..];
			if (drawer == Failed || pass.IsPrepass && _drawers[drawer] is not IPrepassDrawer)
				continue;
			Batches++;
			try
			{
				_drawers[drawer].Draw(ref pass, view, batch);
			}
			catch (Exception e)
			{
				errors.Add(NameOf(drawer), e);
			}
		}
	}

	private string NameOf(int drawer) => (uint)drawer < (uint)_drawers.Count ? _drawers[drawer].GetType().Name : $"drawer {drawer}";

	// A radix sort, a byte at a time from the least: stable, and it skips the bytes in which all items agree.
	private void Sort(List<PhaseItem> list, bool byDepth)
	{
		var items = CollectionsMarshal.AsSpan(list);
		if (items.Length < 2)
			return;
		if (_scratch.Length < items.Length)
			_scratch = new PhaseItem[Math.Max(items.Length, _scratch.Length * 2)];

		var from = items;
		var to = _scratch.AsSpan(0, items.Length);
		Span<int> places = stackalloc int[256];
		var digits = byDepth ? sizeof(float) : sizeof(ulong) + sizeof(int);
		for (var digit = 0; digit < digits; digit++)
		{
			places.Clear();
			foreach (ref readonly var item in from)
				places[Digit(item, digit, byDepth)]++;
			if (places[Digit(from[0], digit, byDepth)] == from.Length)
				continue;

			var place = 0;
			foreach (ref var count in places)
			{
				var next = place + count;
				count = place;
				place = next;
			}
			foreach (ref readonly var item in from)
				to[places[Digit(item, digit, byDepth)]++] = item;

			var sorted = to;
			to = from;
			from = sorted;
		}
		if (from != items)
			from.CopyTo(items);
	}

	private static int Digit(in PhaseItem item, int digit, bool byDepth)
	{
		if (byDepth)
		{
			// Bits that sort as the number does. Adding 0 makes -0 the same depth as 0.
			var bits = BitConverter.SingleToUInt32Bits(item.Z + 0f);
			bits = bits >> 31 != 0 ? ~bits : bits | 1u << 31;
			return (byte)(bits >> digit * 8);
		}
		return digit < sizeof(ulong) ? (byte)(item.Group >> digit * 8) : (byte)(item.Drawer >> (digit - sizeof(ulong)) * 8);
	}
}
