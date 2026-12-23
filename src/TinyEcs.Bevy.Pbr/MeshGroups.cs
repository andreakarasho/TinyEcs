using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Gives everything that is drawn a place, by group, as a stable sort of all would, but by counting: each part of the work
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
		// The same: how many there are, and from Settle on where the next one goes, and which of the filled groups it is.
		public (int Count, int Group)[] Counts = [];
		// The group of the last call: neighbours are often alike.
		public ulong Last;
		public int LastNumber;
	}

	// Left free at the end of Part.Counts, 128 bytes: the garbage collector puts small arrays beside each other, and threads that write to
	// the same cache line wait for each other. With three groups that took a third longer.
	private const int Apart = 16;

	private readonly List<Part> _parts = [];
	private int _used;
	// Of all parts: the numbers of the groups, the groups by these, and sorted; and by number where a group is among the sorted ones.
	private readonly Dictionary<ulong, int> _numbers = [];
	private readonly List<ulong> _groups = [];
	private ulong[] _sorted = [];
	private int[] _ranks = [], _order = [];
	// By rank: how many there are in all parts, and then where those of the next part go, and which of the filled groups it is.
	private (int Count, int Group)[] _totals = [];
	private bool _isStale;

	/// <summary>Starts anew, on the caller.</summary>
	public void Begin(int parts)
	{
		while (_parts.Count < parts)
			_parts.Add(new());
		_used = parts;
		if (_isStale)
		{
			_numbers.Clear();
			_groups.Clear();
		}
		foreach (var part in _parts)
		{
			// Most groups are there the next time too, so they keep their numbers: with 5,000 groups in 100,000 meshes that halves the time.
			if (_isStale)
			{
				part.Numbers.Clear();
				part.Groups.Clear();
				part.Shared.Clear();
			}
			Array.Clear(part.Counts);
			part.LastNumber = -1;
		}
		_isStale = false;
	}

	/// <summary>Counts one of a group, and gives the number of that in this part, for <see cref="Place"/>. Any thread, but one at a time for each part.</summary>
	public int Add(int part, ulong group)
	{
		var to = _parts[part];
		if (group != to.Last || to.LastNumber < 0)
			(to.Last, to.LastNumber) = (group, NumberOf(to, group));
		to.Counts[to.LastNumber].Count++;
		return to.LastNumber;
	}

	private static int NumberOf(Part part, ulong group)
	{
		ref var number = ref CollectionsMarshal.GetValueRefOrAddDefault(part.Numbers, KeyOf(group), out var isKnown);
		if (isKnown)
			return number;
		number = part.Groups.Count;
		part.Groups.Add(group);
		Reserve(ref part.Counts, number + 1 + Apart);
		return number;
	}

	/// <summary>Once all is counted, on the caller: settles the places. It puts the groups that have something into <paramref name="filled"/>, in order, and returns how many places there are.</summary>
	public int Settle(List<MeshGroup> filled)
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

		Reserve(ref _totals, count);
		Array.Clear(_totals, 0, count);
		var (kept, needed) = (0, 0);
		foreach (var part in _parts)
		{
			kept += part.Groups.Count;
			// None in a part that is not used.
			for (var number = 0; number < part.Shared.Count; number++)
			{
				if (part.Counts[number].Count == 0)
					continue;
				needed++;
				_totals[_ranks[part.Shared[number]]].Count += part.Counts[number].Count;
			}
		}
		// What is gone costs memory and time.
		_isStale = kept > 2 * needed + 64;

		filled.Clear();
		var total = 0;
		for (var rank = 0; rank < count; rank++)
		{
			var of = _totals[rank].Count;
			if (of == 0)
				continue;
			_totals[rank] = (total, filled.Count);
			filled.Add(new() { Key = _sorted[rank], First = total, Count = of });
			total += of;
		}

		for (var i = 0; i < _used; i++)
		{
			var part = _parts[i];
			for (var number = 0; number < part.Shared.Count; number++)
			{
				ref var counted = ref part.Counts[number];
				if (counted.Count == 0)
					continue;
				ref var next = ref _totals[_ranks[part.Shared[number]]];
				var of = counted.Count;
				counted = next;
				next.Count += of;
			}
		}
		return total;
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

	/// <summary>The place of the next one of a group, by the number that <see cref="Add"/> gave, in the order in which the part added them; and which of the filled groups it is. Any thread, but one at a time for each part.</summary>
	public (int Place, int Group) Place(int part, int number)
	{
		ref var next = ref _parts[part].Counts[number];
		return (next.Count++, next.Group);
	}

	// A hash code of a ulong is one half of it with the other: with the index of a material in one and that of a mesh in the other, many
	// were the same, and 5,000 groups took twice as long. No two numbers become the same by this.
	private static ulong KeyOf(ulong group) => group * 0x9E3779B97F4A7C15;

	private static void Reserve<T>(ref T[] array, int count)
	{
		if (array.Length < count)
			Array.Resize(ref array, Math.Max(count, array.Length * 2));
	}
}
