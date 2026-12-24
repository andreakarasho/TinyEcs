using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace TinyEcs;

public sealed class QueryBuilder
{
	private readonly World _world;
	private readonly Dictionary<EcsID, IQueryTerm> _components = new();
	private readonly List<Func<Archetype, bool>> _predicates = new();
	private Query? _query;

	internal QueryBuilder(World world) => _world = world;

	public World World => _world;

	public QueryBuilder With<T>() where T : struct
	{
		if (ColumnAccess<T>.Read is not { } read)
			return With(_world.Component<T>().ID);
		read.With(this);
		return this;
	}

#if USE_PAIR
	public QueryBuilder With<TAction, TTarget>()
		where TAction : struct
		where TTarget : struct
		=> With(_world.Component<TAction>().ID, _world.Component<TTarget>().ID);

	public QueryBuilder With<TAction>(EcsID target)
		where TAction : struct
		=> With(_world.Component<TAction>().ID, target);

	public QueryBuilder With(EcsID action, EcsID target)
		=> With(IDOp.Pair(action, target));
#endif

	public QueryBuilder With(EcsID id)
		=> Term(new WithTerm(id));

	public QueryBuilder Without<T>() where T : struct
		=> Without(_world.Component<T>().ID);

#if USE_PAIR
	public QueryBuilder Without<TAction, TTarget>()
		where TAction : struct
		where TTarget : struct
		=> Without(_world.Component<TAction>().ID, _world.Component<TTarget>().ID);

	public QueryBuilder Without<TAction>(EcsID target)
		where TAction : struct
		=> Without(_world.Component<TAction>().ID, target);

	public QueryBuilder Without(EcsID action, EcsID target)
		=> Without(IDOp.Pair(action, target));
#endif

	public QueryBuilder Without(EcsID id)
		=> Term(new WithoutTerm(id));

	public QueryBuilder Optional<T>() where T : struct
	{
		ref readonly var cmp = ref _world.Component<T>();
		EcsAssert.Panic(cmp.Size > 0, "You can't access Tag as Component");
		return Optional(cmp.ID);
	}

	public QueryBuilder Optional(EcsID id)
		=> Term(new OptionalTerm(id));

	public QueryBuilder Term(IQueryTerm term)
	{
		_components[term.Id] = term;
		return this;
	}

	/// <summary>
	/// Keeps only the archetypes <paramref name="predicate"/> accepts, for what the terms, all
	/// required, cannot say. It may ask about the components of <paramref name="terms"/>: the ones
	/// nothing else in this query names are read as optional.
	/// </summary>
	public QueryBuilder Where(Func<Archetype, bool> predicate, QueryBuilder terms)
	{
		foreach (var term in terms._components.Values)
		{
			if (term.Op != TermOp.Without && _world.GetComponentInfo(term.Id).Size > 0)
				_components.TryAdd(term.Id, new OptionalTerm(term.Id));
		}
		_predicates.Add(predicate);
		return this;
	}

	public Query Build()
	{
		_query = null;
		_query ??= new Query(_world, _components.Values.ToArray(), _predicates.ToArray());
		return _query;
	}
}

public sealed class Query
{
	private readonly IQueryTerm[] _terms;
	private readonly ulong[] _termIds;
	private readonly TermOp[] _termOps;
	private readonly ulong[]? _withMask;
	private readonly ulong[]? _withoutMask;
	private readonly bool _fastPath;
	private readonly List<Archetype> _matchedArchetypes;
	private readonly HashSet<EcsID> _archetypesIdSet;
	// The last archetype a single-entity Iter asked about and whether it matched: lookups in a
	// loop mostly land in the same archetype, and the id set probe was a hashed lookup each.
	private Archetype? _probeArchetype;
	private bool _probeMatched;
	private ulong _lastStructuralVersion = ulong.MaxValue; // never matched
	private readonly int[] _indices;
	private readonly ulong[] _termIdsAccess;
	private readonly bool _hasOptional;
	private readonly Func<Archetype, bool>[] _predicates;

	internal Query(World world, IQueryTerm[] terms, Func<Archetype, bool>[] predicates)
	{
		World = world;
		_predicates = predicates;
		_matchedArchetypes = new();
		_archetypesIdSet = new();

		_terms = new IQueryTerm[terms.Length];
		terms.CopyTo(_terms, 0);
		Array.Sort(_terms);

		_termIds = new ulong[_terms.Length];
		_termOps = new TermOp[_terms.Length];
		for (var i = 0; i < _terms.Length; i++)
		{
			_termIds[i] = _terms[i].Id;
			_termOps[i] = _terms[i].Op;
			if (_termOps[i] == TermOp.Optional)
				_hasOptional = true;
		}

		var words = world.ComponentBitsetWords;
		var maxBit = (ulong)(words << 6);
		var fast = words > 0;
		ulong[]? withMask = null;
		ulong[]? withoutMask = null;
		if (fast)
		{
			withMask = new ulong[words];
			withoutMask = new ulong[words];
			for (var i = 0; i < _terms.Length; i++)
			{
				var id = _termIds[i];
#if USE_PAIR
				if (id.IsPair()) { fast = false; break; }
#endif
				if (id >= maxBit) { fast = false; break; }
				var w = (int)(id >> 6);
				var bit = 1ul << (int)(id & 63);
				switch (_termOps[i])
				{
					case TermOp.With: withMask[w] |= bit; break;
					case TermOp.Without: withoutMask[w] |= bit; break;
					case TermOp.Optional: break;
				}
			}
		}
		_fastPath = fast;
		_withMask = fast ? withMask : null;
		_withoutMask = fast ? withoutMask : null;

		TermsAccess = terms
			.Where(s => World.GetComponentInfo(s.Id).Size > 0)
			.ToArray();

		_termIdsAccess = new ulong[TermsAccess.Length];
		for (var i = 0; i < TermsAccess.Length; i++)
			_termIdsAccess[i] = TermsAccess[i].Id;

		_indices = new int[TermsAccess.Length];
		_indices.AsSpan().Fill(-1);
	}

	internal World World { get; }
	internal IQueryTerm[] TermsAccess { get; }
	internal ulong[] TermIds => _termIds;
	internal TermOp[] TermOps => _termOps;
	internal ulong[]? WithMask => _withMask;
	internal ulong[]? WithoutMask => _withoutMask;
	internal bool FastPath => _fastPath;
	internal bool HasOptional => _hasOptional;



	private void Match()
	{
		// Only archetypes made or removed change the list; an entity moving between them doesn't.
		if (_lastStructuralVersion == World.StructuralChangeVersion)
			return;

		_lastStructuralVersion = World.StructuralChangeVersion;

		_matchedArchetypes.Clear();
		World.Root.GetSuperSets(this, _matchedArchetypes);
		foreach (var predicate in _predicates)
			_matchedArchetypes.RemoveAll(arch => !predicate(arch));

		_archetypesIdSet.Clear();
		foreach (var arch in _matchedArchetypes)
			_archetypesIdSet.Add(arch.Id);
		_probeArchetype = null;
	}

	public int Count()
	{
		Match();

		// Enumerable.Sum boxes the List enumerator on every call. Count() sits under
		// every RunIf gate, so that box was the single largest allocator in the client.
		var count = 0;
		foreach (var arch in CollectionsMarshal.AsSpan(_matchedArchetypes))
			count += arch.Count;
		return count;
	}

	public QueryIterator Iter()
	{
		Match();

		return Iter(CollectionsMarshal.AsSpan(_matchedArchetypes), 0, -1);
	}

	public QueryIterator Iter(EcsID entity)
	{
		Match();

		ref var record = ref World.TryGetRecord(entity);
		return Matches(ref record)
			? Iter(new ReadOnlySpan<Archetype>(ref record.Archetype), record.Row, 1)
			: Iter([], 0, 0);
	}

	/// <summary>Whether the entity is in an archetype this query matches.</summary>
	public bool Matches(EcsID entity)
	{
		Match();
		return Matches(ref World.TryGetRecord(entity));
	}

	private bool Matches(ref EcsRecord record)
	{
		if (Unsafe.IsNullRef(ref record))
			return false;

		var arch = record.Archetype;
		if (!ReferenceEquals(arch, _probeArchetype))
		{
			// The bit test costs less than the set's hash.
			_probeMatched = _fastPath && _predicates.Length == 0
				? FilterMatch.MatchBits(arch, _withMask!, _withoutMask!) == ArchetypeSearchResult.Found
				: _archetypesIdSet.Contains(arch.Id);
			_probeArchetype = arch;
		}
		return _probeMatched;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private QueryIterator Iter(ReadOnlySpan<Archetype> archetypes, int start, int count)
	{
		return new(archetypes, _termIdsAccess, _indices, start, count, _hasOptional, World.CurrentTick);
	}
}


[SkipLocalsInit]
public ref struct QueryIterator
{
	private ReadOnlySpan<Archetype>.Enumerator _archetypeIterator;
	private readonly ReadOnlySpan<ulong> _termIds;
	private readonly Span<int> _indices;
	private readonly int _start, _count;
	private readonly bool _hasOptional;
	private readonly uint _currentTick;


	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal QueryIterator(ReadOnlySpan<Archetype> archetypes, ReadOnlySpan<ulong> termIds, Span<int> indices, int start, int count, bool hasOptional, uint currentTick)
	{
		_archetypeIterator = archetypes.GetEnumerator();
		_termIds = termIds;
		_indices = indices;
		_start = start;
		_count = count;
		_hasOptional = hasOptional;
		_currentTick = currentTick;
	}

	/// <summary>
	/// World change tick snapshotted when this iterator was created. Filters
	/// that STAMP a tick (MarkChanged) use this rather than the read window's
	/// upper bound: a window may deliberately end in the past (the ad-hoc
	/// <c>World.Query&lt;&gt;()</c> helpers read the previous frame), but a
	/// stamp must always mean "now" or the mark is invisible to everyone.
	/// </summary>
	public readonly uint CurrentTick
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => _currentTick;
	}

	public readonly bool HasOptional
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => _hasOptional;
	}

	public readonly int Count
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		get => _count > 0 ? Math.Min(_count, _archetypeIterator.Current.Count) : _archetypeIterator.Current.Count;
	}

	public readonly Archetype Archetype => _archetypeIterator.Current;


	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly int GetColumnIndexOf<T>() where T : struct
	{
		return _indices.IndexOf(_archetypeIterator.Current.GetComponentIndex<T>());
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly DataRow<T> GetColumn<T>(int index) where T : struct
	{
		if (index < 0 || index >= _indices.Length)
			return DataRow<T>.CreateAbsent();

		var i = _indices[index];
		if (i < 0)
			return DataRow<T>.CreateAbsent();

		var arch = _archetypeIterator.Current;
		if (ColumnAccess<T>.Read is { } read)
			return DataRow<T>.CreateFrom(ref Unsafe.Add(ref Unsafe.As<byte, T>(ref read.First(arch.Columns![i])), _start));
		var column = (Column<T>)arch.Columns![i];
		return DataRow<T>.CreateFrom(ref Unsafe.Add(ref column.GetFirstRef(), _start));
	}

	/// <summary>
	/// Whether a row of <typeparamref name="T"/>'s column may have changed after <paramref name="tick"/>.
	/// One comparison for the whole archetype; false means no row did.
	/// </summary>
	public readonly bool ChangedSince<T>(uint tick) where T : struct
	{
		var arch = _archetypeIterator.Current;
		var column = arch.GetColumn(arch.GetComponentIndex(arch.World.Component<T>().ID));
		return column is not null && ChangeTick.IsNewerThan(column.LastChanged, tick, arch.World.CurrentTick);
	}

	/// <summary><see cref="ChangedSince"/> for the ticks of the rows' addition.</summary>
	public readonly bool AddedSince<T>(uint tick) where T : struct
	{
		var arch = _archetypeIterator.Current;
		var column = arch.GetColumn(arch.GetComponentIndex(arch.World.Component<T>().ID));
		return column is not null && ChangeTick.IsNewerThan(column.LastAdded, tick, arch.World.CurrentTick);
	}

	/// <summary>Tells the column of the term <paramref name="index"/> that a row's changed tick is being written.</summary>
	public readonly void MarkColumnChanged(int index)
	{
		var arch = _archetypeIterator.Current;
		arch.Columns![_indices[index]].LastChanged = arch.World.CurrentTick;
	}

	/// <summary>
	/// The changed tick of every row, to read. Who writes one calls <see cref="MarkColumnChanged"/> too.
	/// </summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly Span<uint> GetChangedTicks(int index)
	{
		if (index >= _indices.Length)
			return Span<uint>.Empty;

		var i = _indices[index];
		if (i < 0)
			return Span<uint>.Empty;

		var arch = _archetypeIterator.Current;
		var column = arch.Columns![i];
		var span = column.ChangedTicks.AsSpan();
		if (!span.IsEmpty)
			span = span.Slice(_start, Count);
		return span;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly Span<uint> GetAddedTicks(int index)
	{
		if (index >= _indices.Length)
			return Span<uint>.Empty;

		var i = _indices[index];
		if (i < 0)
			return Span<uint>.Empty;

		var arch = _archetypeIterator.Current;
		var column = arch.Columns![i];
		var span = column.AddedTicks.AsSpan();
		if (!span.IsEmpty)
			span = span.Slice(_start, Count);
		return span;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly Span<T> Data<T>(int index) where T : struct
	{
		var arch = _archetypeIterator.Current;
		var span = arch.GetSpan<T>(_indices[index]);

		if (!span.IsEmpty)
			span = span.Slice(_start, Count);

		return span;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly ReadOnlySpan<EntityView> Entities()
	{
		var entities = _archetypeIterator.Current.Entities;

		if (!entities.IsEmpty)
			entities = entities.Slice(_start, Count);

		return entities;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool Next()
	{
	REDO:
		if (!_archetypeIterator.MoveNext())
			return false;

		if (_archetypeIterator.Current.Count <= 0)
			goto REDO;

		ref readonly var arch = ref _archetypeIterator.Current;
		for (var i = 0; i < _indices.Length; ++i)
			_indices[i] = arch.GetComponentIndex(_termIds[i]);
		return true;
	}
}
