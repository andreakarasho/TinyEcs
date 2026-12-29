using System.Diagnostics.CodeAnalysis;

namespace TinyEcs;

/// <summary>
/// The entities container.
/// </summary>
public sealed partial class World
{
	/// <summary>
	/// Create the world.<para/>
	/// Optionally specify the number of components the world will handle.<para/>
	/// </summary>
	/// <param name="maxComponentId"></param>
	public World(ulong maxComponentId = 256)
	{
		_comparer = new ComponentComparer(this);
		_maxCmpId = maxComponentId;
		_componentBitsetWords = (int)((maxComponentId >> 6) + 1);
		_archRoot = new Archetype(
			this,
			[],
			_comparer
		);
		_typeIndex.Add(_archRoot.Id, _archRoot);

		_entities.MaxID = maxComponentId;

		RelationshipEntityMapper = new(this);
		NamingEntityMapper = new(this);

		OnPluginInitialization?.Invoke(this);
	}



	public event Action<World, EcsID>? OnEntityCreated, OnEntityDeleted;

	/// <summary>
	/// Raised last of a deletion, after <see cref="OnEntityDeleted"/> and the <see cref="OnComponentUnset"/> of each component: the entity is gone.
	/// </summary>
	public event Action<World, EcsID>? OnEntityRemoved;

	public event Action<World, EcsID, ComponentInfo>? OnComponentSet, OnComponentUnset;
	public event Action<World, EcsID, ComponentInfo>? OnComponentAdded;
	/// <summary>A component the entity already has is about to be set again: the old value is still readable.</summary>
	public event Action<World, EcsID, ComponentInfo>? OnComponentReplaced;
	public event Action<World>? OnDisposed;
	public static event Action<World>? OnPluginInitialization;



	/// <summary>
	/// Count of entities alive.<br/>
	/// ⚠️ If the count doesn't match with your expectations it's because
	/// in TinyEcs components are also entities!
	/// </summary>
	public int EntityCount => _entities.Length;



	/// <summary>
	/// Cleanup the world.
	/// </summary>
	public void Dispose()
	{
		OnDisposed?.Invoke(this);

		_entities.Clear();
		_archRoot.Clear();
		_typeIndex.Clear();
		_cachedComponents.Clear();
		RelationshipEntityMapper.Clear();
		NamingEntityMapper.Clear();

	}

	/// <summary>
	/// Every archetype currently known to the world, empty ones included.
	/// Not safe to enumerate while structural changes are being applied.
	/// </summary>
	public IEnumerable<Archetype> Archetypes => _typeIndex.Values;

	/// <summary>True when <typeparamref name="T"/> is a zero-size tag: it has no column,
	/// so <see cref="Get{T}"/> cannot read it — only <c>Has</c> answers.</summary>
	public bool IsTag<T>() where T : struct => Component<T>().Size <= 0;

	/// <summary>CLR type registered for a component id, or null when the id is not a typed component.</summary>
	public Type? ComponentType(EcsID id)
		=> Lookup.GetComponentType((ulong)SlotOf(id));

	/// <summary>
	/// Remove all empty archetypes.
	/// </summary>
	/// <returns></returns>
	public int RemoveEmptyArchetypes()
	{
		var removed = 0;
		_archRoot?.RemoveEmptyArchetypes(ref removed, _typeIndex);
		if (removed > 0)
		{
			_structuralChangeVersion++;
			foreach (var archetype in _typeIndex.Values)
				archetype.ForgetRemoved(_typeIndex);
		}
		return removed;
	}

	/// <summary>
	/// Get or create an archetype with the specified components.
	/// </summary>
	/// <param name="ids"></param>
	/// <returns></returns>
	public Archetype Archetype(params Span<ComponentInfo> ids)
	{
		if (ids.IsEmpty)
			return _archRoot;

		ids.SortNoAlloc(_comparisonCmps);

		var hash = 0ul;
		foreach (ref readonly var cmp in ids)
			hash = UnorderedSetHasher.Combine(hash, cmp.ID);
		if (!_typeIndex.TryGetValue(hash, out var archetype))
		{
			var archLessOne = Archetype(ids[..^1]);
			var arr = new ComponentInfo[ids.Length];
			archLessOne.All.CopyTo(arr, 0);
			arr[^1] = ids[^1];
			arr.AsSpan().SortNoAlloc(_comparisonCmps);
			archetype = NewArchetype(archLessOne, arr, arr[^1].ID);
		}

		return archetype;
	}

	/// <summary>
	/// Create an entity with the specified components attached.
	/// </summary>
	/// <param name="arch"></param>
	/// <returns></returns>
	public EntityView Entity(Archetype arch)
	{
		lock (_newEntLock)
		{
			ref var record = ref NewId(out var id);
			record.Archetype = arch;
			record.Row = arch.Add(id);
			foreach (var column in arch.Columns.AsSpan())
			{
				column.Clear(record.Row);
				column.MarkAdded(record.Row, _ticks);
				column.MarkChanged(record.Row, _ticks);
			}

			return new EntityView(this, id);
		}
	}

	/// <summary>
	/// Create or get an entity with the specified <paramref name="id"/>.<br/>
	/// When <paramref name="id"/> is not specified or is 0 a new entity is spawned.
	/// </summary>
	/// <param name="id"></param>
	/// <returns></returns>
	/// <exception cref="InvalidOperationException">The <paramref name="id"/> is dead, and another entity lives in its place.</exception>
	public EntityView Entity(ulong id = 0)
	{
		lock (_newEntLock)
		{
			EntityView ent;
			if (id == 0 || !Exists(id))
			{
				// if (IsDeferred)
				// {
				// 	if (id == 0)
				// 		id = ++_entities.MaxID;
				// 	CreateDeferred(id);
				// 	return new EntityView(this, id);
				// }

				ref var record = ref NewId(out id, id);
				record.Archetype = _archRoot;
				record.Row = _archRoot.Add(id);

				ent = new EntityView(this, id);
				OnEntityCreated?.Invoke(this, id);
			}
			else
			{
				ent = new(this, id);
			}
			return ent;
		}
	}

	/// <summary>
	/// Get or create an entity from a component.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <returns></returns>
	public EntityView Entity<T>() where T : struct
	{
		var id = Component<T>().ID;
		// Mirror Entity(string) behavior so typed and named lookups resolve to
		// the same entity: register the component's full type name on first
		// access. Idempotent for repeated calls.
		NamingEntityMapper.SetName(id, Lookup.Component<T>.Name);
		return new EntityView(this, id);
	}

	/// <summary>
	/// Create or get an entity using the specified <paramref name="name"/>.<br/>
	/// A relation (Identity, Name) will be automatically added to the entity.
	/// </summary>
	/// <param name="name"></param>
	/// <returns></returns>
	public EntityView Entity(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return EntityView.Invalid;

		var entity = new EntityView(this, NamingEntityMapper.SetName(0, name));

		return entity;
	}

	/// <summary>
	/// Delete the entity.<br/>
	/// Associated children are deleted too.
	/// </summary>
	/// <param name="entity"></param>
	public void Delete(EcsID entity)
	{
		if (IsDeferred)
		{
			if (Exists(entity))
				DeleteDeferred(entity);

			return;
		}

		lock (_newEntLock)
		{
			if (!BeginDeletion(entity))
				return;

			// A handler may delete too: what it adds is done when its call returns.
			var bottom = _deletionCount;
			var linkedBefore = LinkedSinceDelete;
			LinkedSinceDelete = false;
			try
			{
				foreach (var handler in DeletedHandlers())
				{
					handler(this, entity);
					while (_deletionCount > bottom)
						DeleteNext();
				}
				RemoveDeleted(entity);
				LinkedSinceDelete |= linkedBefore;
			}
			catch
			{
				CancelDeletion(entity, bottom);
				throw;
			}
		}
	}

	private void RemoveDeleted(EcsID entity)
	{
		ref var record = ref GetRecord(entity);

		if (OnComponentUnset != null)
			TellComponentsRemoved(entity, ref record);

		var removedId = record.Archetype.Remove(ref record);
		EcsAssert.Assert(removedId == entity);
		_entities.Remove(removedId);

		if (LinkedSinceDelete)
		{
			// Not foreach: a handler may make another mapper.
			for (var i = 0; i < EntityMappers.Count; i++)
				EntityMappers[i].Forget(entity);
		}

		OnEntityRemoved?.Invoke(this, entity);
	}

	/// <summary>
	/// Check if the entity is valid and alive.
	/// </summary>
	/// <param name="entity"></param>
	/// <returns></returns>
	public bool Exists(EcsID entity)
	{
		return _entities.Contains(entity);
	}

	/// <summary>
	/// Mark the component as changed. A tag has no value that changes: marking one does nothing.
	/// </summary>
	public void SetChanged(EcsID entity, EcsID component)
	{
		if (IsDeferred)
		{
			SetChangedDeferred(entity, component);
			return;
		}

		ref var record = ref GetRecord(entity);
		var index = record.Archetype.GetComponentIndex(component);
		EcsAssert.Panic(index >= 0 || record.Archetype.HasIndex(component), "Component not found in the entity");
		if (index < 0)
			return;
		// Immediate path only (outside a deferred scope). Inside a system the
		// world IS deferred, so the mark lands at the stage flush with a fresh
		// tick instead — see SetChangedDeferred.
		record.Archetype.MarkChanged(index, record.Row, _ticks);
	}

	/// <inheritdoc cref="SetChanged"/>
	public void SetChanged<T>(EcsID entity) where T : struct
	{
		SetChanged(entity, Component<T>().ID);
	}

	/// <summary>
	/// Use this function to analyze pairs members.<br/>
	/// Pairs members lose their generation count. This function will bring it back!.
	/// </summary>
	/// <param name="id"></param>
	/// <returns></returns>
	public EcsID GetAlive(EcsID id)
	{
		if (Exists(id))
			return id;

		if ((uint)id != id)
			return 0;

		var current = _entities.GetNoGeneration(id);
		if (current == 0)
			return 0;

		if (!Exists(current))
			return 0;

		return current;
	}

	/// <summary>
	/// The archetype sign.<br/>The sign is unique.
	/// </summary>
	/// <param name="id"></param>
	/// <returns></returns>
	public ReadOnlySpan<ComponentInfo> GetType(EcsID id)
	{
		ref var record = ref GetRecord(id);
		return record.Archetype.All.AsSpan();
	}

	/// <summary>
	/// Add a Tag to the entity.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <param name="entity"></param>
	[Obsolete("PAIRS feature has been disabled. Use Set<T> instead")]
	public void Add<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		EcsAssert.Panic(cmp.Size <= 0, "this is not a tag");

		if (QueuesSet(entity, cmp.ID))
		{
			AddDeferred<T>(entity);

			return;
		}

		_ = Attach(entity, cmp.ID, cmp.Size);
	}

	/// <summary>
	/// Set a Component to the entity.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <param name="entity"></param>
	/// <param name="component"></param>
	public void Set<T>(EcsID entity, T component = default) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		if (QueuesSet(entity, cmp.ID))
		{
			if (cmp.Size > 0)
				SetDeferred(entity, component);
			else
				AddDeferred<T>(entity);

			return;
		}

		(var col, var row) = Attach(entity, cmp.ID, cmp.Size);
		if (col != null)
			((Column<T>)col).GetRef(row) = component;
	}

	/// <summary>
	/// Remove a component or a tag from the entity.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <param name="entity"></param>
	public void Unset<T>(EcsID entity) where T : struct
		=> Unset(entity, Component<T>().ID);

	/// <summary>
	/// Remove a component Id or a tag Id from the entity.
	/// </summary>
	/// <param name="entity"></param>
	/// <param name="id"></param>
	public void Unset(EcsID entity, EcsID id)
	{
		if (IsDeferred)
		{
			UnsetDeferred(entity, id);

			return;
		}

		Detach(entity, id);
	}

	/// <summary>
	/// Where the components of an entity are, until it gets or loses one or is deleted, or another entity of its archetype does or is.
	/// Any thread may ask, and several at once, while no component is added or removed and no entity is deleted. New empty entities may be made
	/// meanwhile, by <see cref="Entity(ulong)"/> without an id, as <c>Commands.Spawn</c> does: that moves no other entity, and what is looked up here
	/// stays as it is. Ask for a new one only after its maker has handed it over.
	/// </summary>
	/// <param name="entity">Any number.</param>
	/// <param name="archetype">Whose columns have them.</param>
	/// <param name="row">In these columns.</param>
	/// <returns>False when the entity is dead or never was.</returns>
	public bool TryGetRow(EcsID entity, [NotNullWhen(true)] out Archetype? archetype, out int row)
	{
		// The table looks only at the bits that an id has.
		ref var record = ref ((entity & ~(EcsConst.ECS_ENTITY_MASK | EcsConst.ECS_GENERATION_MASK)) == 0
			? ref TryGetRecord(entity)
			: ref Unsafe.NullRef<EcsRecord>());
		if (Unsafe.IsNullRef(ref record))
		{
			archetype = null;
			row = -1;
			return false;
		}
		archetype = record.Archetype;
		row = record.Row;
		return true;
	}

	/// <summary>
	/// Check if the entity has a component or tag.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <param name="entity"></param>
	/// <returns></returns>
	public bool Has<T>(EcsID entity) where T : struct
		=> Has(entity, Component<T>().ID);

	/// <summary>
	/// Check if the entity has a component or tag.<br/>
	/// Component or tag is an entity.
	/// </summary>
	/// <param name="entity"></param>
	/// <param name="id"></param>
	/// <returns></returns>
	public bool Has(EcsID entity, EcsID id)
	{
		return IsAttached(ref GetRecord(entity), id);
	}

	/// <summary>
	/// Get a component from the entity.
	/// </summary>
	/// <typeparam name="T"></typeparam>
	/// <param name="entity"></param>
	/// <returns></returns>
	public ref T Get<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		EcsAssert.Panic(cmp.Size > 0, "this is not a component");
		return ref GetUntrusted<T>(entity, cmp.ID, cmp.Size);
	}

	/// <summary>
	/// The tick at which <typeparamref name="T"/> was last written on the entity — the
	/// same column tick the <c>Changed&lt;T&gt;</c> filter compares. 0 when the entity
	/// is dead, lacks the component, or <typeparamref name="T"/> is a zero-size tag
	/// (tags have no column, hence no tick).
	/// <para>
	/// Point lookup by entity id, for callers that hold ids rather than a query cursor
	/// (the modding bridge's `Changed` query term). Reflection-free; no allocation.
	/// </para>
	/// </summary>
	public uint GetChangedTick<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		if (cmp.Size <= 0 || !Exists(entity))
			return 0;

		ref var record = ref GetRecord(entity);
		var column = record.Archetype.GetComponentIndex(cmp.ID);
		return column < 0 ? 0u : record.Archetype.GetChangedTick(column, record.Row);
	}

	/// <summary>
	/// The tick at which <typeparamref name="T"/> was added to the entity — the column
	/// tick the <c>Added&lt;T&gt;</c> filter compares. 0 under the same conditions as
	/// <see cref="GetChangedTick{T}"/>.
	/// </summary>
	public uint GetAddedTick<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		if (cmp.Size <= 0 || !Exists(entity))
			return 0;

		ref var record = ref GetRecord(entity);
		var column = record.Archetype.GetComponentIndex(cmp.ID);
		return column < 0 ? 0u : record.Archetype.GetAddedTick(column, record.Row);
	}

	/// <summary>
	/// Get the name associated to the entity.
	/// </summary>
	/// <param name="id"></param>
	/// <returns></returns>
	public string Name(EcsID id)
	{
		var name = NamingEntityMapper.GetName(id);
		if (!string.IsNullOrEmpty(name))
			return name;
		return string.Empty;
	}

	public void UnsetName(EcsID id)
	{
		NamingEntityMapper.UnsetName(id);
	}

	/// <summary>
	/// Print the archetype graph.
	/// </summary>
	public void PrintGraph()
	{
		_archRoot.Print(0);
	}

	/// <summary>
	///
	/// </summary>
	/// <returns></returns>
	public QueryBuilder QueryBuilder() => new QueryBuilder(this);

	/// <summary>
	/// Execute a deferred block.
	/// </summary>
	/// <param name="fn"></param>
	public void Deferred(Action<World> fn)
	{
		BeginDeferred();
		try
		{
			fn(this);
		}
		finally
		{
			EndDeferred();
		}
	}

	/// <summary>
	/// Uncached query iterator
	/// </summary>
	/// <param name="terms"></param>
	/// <returns></returns>
	public QueryIterator GetQueryIterator(Span<IQueryTerm> terms)
	{
		terms.SortNoAlloc(_comparisonTerms);
		return new QueryIterator(_archRoot, terms);
	}

	public readonly ref struct QueryIterator
	{
		private readonly ReadOnlySpan<IQueryTerm> _terms;
		private readonly Stack<Archetype> _archetypeStack;

		internal QueryIterator(Archetype root, ReadOnlySpan<IQueryTerm> terms)
		{
			_terms = terms;
			_archetypeStack = Renting<Stack<Archetype>>.Rent();
			_archetypeStack.Clear();
			_archetypeStack.Push(root);
		}

		public bool Next(out Archetype? archetype)
		{
			while (_archetypeStack.TryPop(out archetype))
			{
				var result = archetype.MatchWith(_terms);

				if (result == ArchetypeSearchResult.Stop)
					continue;

				foreach (var edge in archetype._add)
				{
					_archetypeStack.Push(edge.Archetype);
				}

				if (result == ArchetypeSearchResult.Found && archetype.Count > 0)
				{
					return true;
				}
			}

			archetype = null;
			return false; // No more archetypes to iterate over
		}

		public void Dispose()
		{
			_archetypeStack.Clear();
			Renting<Stack<Archetype>>.Return(_archetypeStack);
		}
	}
}
