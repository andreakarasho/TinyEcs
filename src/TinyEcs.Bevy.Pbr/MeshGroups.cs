using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Gives everything that is drawn a place, by view and then by group, as a stable sort of all would, but by counting: each part of the work
/// counts what it has of each group, then <see cref="Settle"/> says where each part puts its own. It knows no mesh and no GPU.
/// </summary>
internal sealed class MeshGroups
{
	/// <summary>What one thread at a time works with.</summary>
	private sealed class Part
	{
		// The number of a group in this part, by the key of the group.
		public readonly Dictionary<ulong, int> Numbers = [];
		public readonly List<ulong> Groups = [];
		// By the number in this part: the one in MeshGroups._groups.
		public readonly List<int> Shared = [];
		// For each group one per view: how many there are, and from Settle on where the next one goes.
		public int[] Counts = [];
		// For each call of Add its place in Counts. No List: with its count elsewhere, five threads took twice as long.
		public int[] Calls = new int[16];
		public int Called, Placed;
		// The group of the last call: neighbours are often alike.
		public ulong Last;
		public int LastNumber;
	}

	// Left free at the end of Part.Counts, 128 bytes: the garbage collector puts small arrays beside each other, and threads that write to
	// the same cache line wait for each other. With three groups that took a third longer.
	private const int Apart = 32;

	private readonly List<Part> _parts = [];
	private int _views, _used;
	// Of all parts: the numbers of the groups, the groups by these, and sorted; and by number where a group is among the sorted ones.
	private readonly Dictionary<ulong, int> _numbers = [];
	private readonly List<ulong> _groups = [];
	private ulong[] _sorted = [];
	private int[] _ranks = [], _order = [];
	// By view and rank: how many there are in all parts, and then where those of the next part go.
	private int[] _totals = [];
	private bool _isStale;
	private readonly List<(ulong Group, int First, int Count)> _filled = [];
	// By view: where its groups end in _filled.
	private readonly List<int> _ends = [];

	/// <summary>How many places there are.</summary>
	public int Total { get; private set; }

	/// <summary>Starts anew, on the caller.</summary>
	public void Begin(int views, int parts)
	{
		while (_parts.Count < parts)
			_parts.Add(new());
		(_views, _used) = (views, parts);
		if (_isStale)
		{
			_numbers.Clear();
			_groups.Clear();
		}
		foreach (var part in _parts)
		{
			// Most groups are there in the next frame too, so they keep their numbers: with 5,000 groups in 100,000 meshes that halves the time.
			if (_isStale)
			{
				part.Numbers.Clear();
				part.Groups.Clear();
				part.Shared.Clear();
			}
			Reserve(ref part.Counts, part.Groups.Count * views + Apart);
			Array.Clear(part.Counts, 0, part.Groups.Count * views);
			(part.Called, part.Placed) = (0, 0);
			part.LastNumber = -1;
		}
		_isStale = false;
	}

	/// <summary>Counts one of a group in a view. Any thread, but one at a time for each part.</summary>
	public void Add(int part, int view, ulong group)
	{
		var to = _parts[part];
		if (group != to.Last || to.LastNumber < 0)
			(to.Last, to.LastNumber) = (group, NumberOf(to, group));
		var call = to.LastNumber * _views + view;
		to.Counts[call]++;
		if (to.Called == to.Calls.Length)
			Array.Resize(ref to.Calls, to.Called * 2);
		to.Calls[to.Called++] = call;
	}

	private int NumberOf(Part part, ulong group)
	{
		ref var number = ref CollectionsMarshal.GetValueRefOrAddDefault(part.Numbers, KeyOf(group), out var isKnown);
		if (isKnown)
			return number;
		number = part.Groups.Count;
		part.Groups.Add(group);
		var first = number * _views;
		Reserve(ref part.Counts, first + _views + Apart);
		Array.Clear(part.Counts, first, _views);
		return number;
	}

	/// <summary>Once all is counted, on the caller: settles the places.</summary>
	public void Settle()
	{
		var known = _groups.Count;
		for (var i = 0; i < _used; i++)
		{
			var part = _parts[i];
			for (var number = part.Shared.Count; number < part.Groups.Count; number++)
			{
				ref var shared = ref CollectionsMarshal.GetValueRefOrAddDefault(_numbers, KeyOf(part.Groups[number]), out var isKnown);
				if (!isKnown)
				{
					shared = _groups.Count;
					_groups.Add(part.Groups[number]);
				}
				part.Shared.Add(shared);
			}
		}
		var count = _groups.Count;
		if (count != known)
			Sort();

		Reserve(ref _totals, count * _views);
		Array.Clear(_totals, 0, count * _views);
		var (kept, needed) = (0, 0);
		for (var i = 0; i < _parts.Count; i++)
		{
			var part = _parts[i];
			kept += part.Groups.Count;
			for (var number = 0; number < part.Shared.Count && i < _used; number++)
			{
				var rank = _ranks[part.Shared[number]];
				var counts = part.Counts.AsSpan(number * _views, _views);
				var view = Filled(counts, 0);
				if (view < _views)
					needed++;
				for (; view < _views; view = Filled(counts, view + 1))
					_totals[view * count + rank] += counts[view];
			}
		}
		// What is gone costs memory, and time for each view.
		_isStale = kept > 2 * needed + 64;

		_filled.Clear();
		_ends.Clear();
		Total = 0;
		for (var view = 0; view < _views; view++)
		{
			var totals = _totals.AsSpan(view * count, count);
			for (var rank = Filled(totals, 0); rank < count; rank = Filled(totals, rank + 1))
			{
				_filled.Add((_sorted[rank], Total, totals[rank]));
				(totals[rank], Total) = (Total, Total + totals[rank]);
			}
			_ends.Add(_filled.Count);
		}

		for (var i = 0; i < _used; i++)
		{
			var part = _parts[i];
			for (var number = 0; number < part.Shared.Count; number++)
			{
				var rank = _ranks[part.Shared[number]];
				var counts = part.Counts.AsSpan(number * _views, _views);
				for (var view = Filled(counts, 0); view < _views; view = Filled(counts, view + 1))
				{
					ref var next = ref _totals[view * count + rank];
					(counts[view], next) = (next, next + counts[view]);
				}
			}
		}
	}

	// The first that is not 0, from one on. Most are 0 where there are many views, the maps of lights, as each sees little.
	// shortcut: with 57 views and a group for each of 1,000 meshes, one thread takes 0.06 ms longer than sorting did. A list of the counts
	// that are not 0, kept by Add, would spare the search.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static int Filled(ReadOnlySpan<int> counts, int from)
	{
		if (from >= counts.Length || counts[from] != 0)
			return from;
		var more = counts[from..].IndexOfAnyExcept(0);
		return more < 0 ? counts.Length : from + more;
	}

	private void Sort()
	{
		var count = _groups.Count;
		Reserve(ref _sorted, count);
		Reserve(ref _order, count);
		Reserve(ref _ranks, count);
		_groups.CopyTo(_sorted);
		for (var number = 0; number < count; number++)
			_order[number] = number;
		Array.Sort(_sorted, _order, 0, count);
		for (var rank = 0; rank < count; rank++)
			_ranks[_order[rank]] = rank;
	}

	/// <summary>The place of what the part added first, then of the second, and so on. Any thread, but one at a time for each part.</summary>
	public int Place(int part)
	{
		var of = _parts[part];
		return of.Counts[of.Calls[of.Placed++]]++;
	}

	/// <summary>The groups that have something in a view, in order: the places of one follow each other.</summary>
	public ReadOnlySpan<(ulong Group, int First, int Count)> Of(int view)
		=> CollectionsMarshal.AsSpan(_filled)[(view == 0 ? 0 : _ends[view - 1]).._ends[view]];

	// A hash code of a ulong is one half of it with the other: with the index of a material in one and that of a mesh in the other, many
	// were the same, and 5,000 groups took twice as long. No two numbers become the same by this.
	private static ulong KeyOf(ulong group) => group * 0x9E3779B97F4A7C15;

	private static void Reserve<T>(ref T[] array, int count)
	{
		if (array.Length < count)
			Array.Resize(ref array, Math.Max(count, array.Length * 2));
	}
}
