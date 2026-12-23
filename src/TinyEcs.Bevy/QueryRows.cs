using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy;

/// <summary>
/// Shares out the rows of one or more queries among the parts of <see cref="App.RunParts"/>, which may not use the query itself: going
/// through one writes into it. Each system keeps one, and matches anew each frame.
/// </summary>
internal sealed class QueryRows
{
	// With the number of rows before it.
	private readonly List<(Archetype Archetype, int Before)> _archetypes = [];
	private int _rows;

	/// <summary>Finds the archetypes of the queries, on the caller, and returns how many rows they have. Those of one query follow those of the one before. Good until something is added or removed.</summary>
	public int Match(params ReadOnlySpan<TinyEcs.Query> queries)
	{
		_archetypes.Clear();
		_rows = 0;
		foreach (var query in queries)
		{
			var iterator = query.Iter();
			while (iterator.Next())
			{
				_archetypes.Add((iterator.Archetype, _rows));
				_rows += iterator.Archetype.Count;
			}
		}
		return _rows;
	}

	/// <summary>How many rows <see cref="Of"/> gives.</summary>
	public int CountOf(int part, int parts) => (int)((long)_rows * (part + 1) / parts) - (int)((long)_rows * part / parts);

	/// <summary>The rows of one part, in the order of the queries: those of all parts, one after another, are the whole. A part may have none.</summary>
	public Enumerator Of(int part, int parts)
		=> new(CollectionsMarshal.AsSpan(_archetypes), (int)((long)_rows * part / parts), (int)((long)_rows * (part + 1) / parts));

	/// <summary>The components of all rows of an archetype, empty when it has none of that type. Not for tags, which have no column. Any thread, for what the query names.</summary>
	public static Span<T> Column<T>(Archetype archetype) where T : struct => archetype.GetSpan<T>(archetype.GetComponentIndex<T>());

	/// <summary>Goes through pieces of archetypes, each with one row at least.</summary>
	public ref struct Enumerator
	{
		private readonly ReadOnlySpan<(Archetype Archetype, int Before)> _archetypes;
		private readonly int _end;
		private int _next, _index;

		internal Enumerator(ReadOnlySpan<(Archetype Archetype, int Before)> archetypes, int first, int end)
		{
			_archetypes = archetypes;
			_next = first;
			_end = end;
		}

		public (Archetype Archetype, int First, int Count) Current { get; private set; }

		public readonly Enumerator GetEnumerator() => this;

		public bool MoveNext()
		{
			while (_next < _end)
			{
				var (archetype, before) = _archetypes[_index++];
				var first = _next - before;
				var count = Math.Min(archetype.Count, _end - before) - first;
				if (count <= 0)
					continue; // all of it is of the parts before
				_next += count;
				Current = (archetype, first, count);
				return true;
			}
			return false;
		}
	}
}

/// <summary>The components of an archetype from a row on. When it has none of that type, the pointer to each is invalid.</summary>
// Without a branch for each row: with one for each of four columns, 100,000 things were checked in 3.8 ms instead of 2.5.
internal readonly ref struct OptionalColumn<T> where T : struct
{
	private readonly ref T _first;
	private readonly nint _mask;

	public OptionalColumn(Archetype archetype, int first)
	{
		var column = QueryRows.Column<T>(archetype);
		if (column.IsEmpty)
			return;
		_first = ref column[first];
		_mask = -1;
	}

	/// <param name="row">Counted from the first one. It is not checked.</param>
	public Ptr<T> this[int row] => new() { Ref = ref Unsafe.Add(ref _first, row & _mask) };
}
