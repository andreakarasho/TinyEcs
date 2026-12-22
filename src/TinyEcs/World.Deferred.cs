using System.Collections.Concurrent;

namespace TinyEcs;

public sealed partial class World
{
	private readonly ConcurrentQueue<DeferredOp> _operations = new();
	private readonly Dictionary<(EcsID entity, EcsID component), object> _deferredComponentCache = new();
	// Components with a queued unset: a set after it must queue too, or the unset would undo it.
	private readonly HashSet<(EcsID entity, EcsID component)> _deferredUnsets = new();
	private WorldState _worldState = new() { Locks = 0 };

	public bool IsDeferred => _worldState.Locks > 0;
	public bool IsMerging => _worldState.Locks < 0;




	// While deferred, a set queues when the component is missing or about to be removed.
	private bool QueuesSet(EcsID entity, EcsID id)
		=> IsDeferred && (!Has(entity, id) || _deferredUnsets.Contains((entity, id)));

	public void BeginDeferred()
	{
		if (IsMerging)
			return;

		var locks = _worldState.Begin();
		EcsAssert.Assert(locks > 0, "");
	}


	public void EndDeferred()
	{
		if (IsMerging)
			return;

		var locks = _worldState.End();
		EcsAssert.Assert(locks >= 0, "");

		if (locks == 0 && _operations.Count > 0)
		{
			_worldState.Lock();
			try
			{
				Merge();
			}
			catch
			{
				// What is left is applied by the next flush. Until then it is not seen, however the tables were emptied.
				_deferredComponentCache.Clear();
				_deferredUnsets.Clear();
				throw;
			}
			finally
			{
				// A throwing hook must not leave the world merging: nothing would ever be deferred again.
				_worldState.Unlock();
			}
		}
	}

	internal void AddDeferred<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.SetComponent,
			Entity = entity,
			Data = null!,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal void SetDeferred<T>(EcsID entity, T component) where T : struct
	{
		ref readonly var cmp = ref Component<T>();

		// Always box the component for the cache to allow mutation via Get
		var boxedComponent = (object)component;
		var key = (entity, cmp.ID);
		_deferredComponentCache[key] = boxedComponent;

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.SetComponent,
			Entity = entity,
			Data = boxedComponent,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal object? SetDeferred(EcsID entity, EcsID id, object? rawCmp, int size)
	{
		var cmp = new ComponentInfo(id, size);

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.SetComponent,
			Entity = entity,
			Data = rawCmp,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
		return rawCmp;
	}

	internal void SetChangedDeferred<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.SetChanged,
			Entity = entity,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal void SetChangedDeferred(EcsID entity, EcsID id)
	{
		var cmp = new ComponentInfo(id, -1);

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.SetChanged,
			Entity = entity,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal void UnsetDeferred<T>(EcsID entity) where T : struct
	{
		ref readonly var cmp = ref Component<T>();
		_deferredUnsets.Add((entity, cmp.ID));

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.UnsetComponent,
			Entity = entity,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal void UnsetDeferred(EcsID entity, EcsID id)
	{
		var cmp = new ComponentInfo(id, 0);
		_deferredUnsets.Add((entity, cmp.ID));

		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.UnsetComponent,
			Entity = entity,
			ComponentInfo = cmp
		};

		_operations.Enqueue(cmd);
	}

	internal void DeleteDeferred(EcsID entity)
	{
		var cmd = new DeferredOp()
		{
			Op = DeferredOpTypes.DestroyEntity,
			Entity = entity
		};

		_operations.Enqueue(cmd);
	}

	internal void AddChildDeferred(EcsID parent, EcsID child, int index)
	{
		_operations.Enqueue(new DeferredOp()
		{
			Op = DeferredOpTypes.AddChild,
			Entity = parent,
			TargetEntity = child,
			Index = index
		});
	}

	internal void RemoveChildDeferred(EcsID child)
	{
		_operations.Enqueue(new DeferredOp()
		{
			Op = DeferredOpTypes.RemoveChild,
			Entity = child
		});
	}

	private interface IDeferredTypedRelationship
	{
		void Apply(World world);
	}

	private readonly struct AddChildTypedOp<TKind> : IDeferredTypedRelationship
		where TKind : struct
	{
		private readonly EcsID _parent;
		private readonly EcsID _child;
		private readonly int _index;

		public AddChildTypedOp(EcsID parent, EcsID child, int index)
		{
			_parent = parent;
			_child = child;
			_index = index;
		}

		public void Apply(World world)
		{
			if (world.Exists(_parent) && world.Exists(_child))
				world.GetTypedRelationshipMapper<TKind>().Add(_parent, _child, _index);
		}
	}

	private readonly struct RemoveChildTypedOp<TKind> : IDeferredTypedRelationship
		where TKind : struct
	{
		private readonly EcsID _child;

		public RemoveChildTypedOp(EcsID child) { _child = child; }

		public void Apply(World world)
			=> world.GetTypedRelationshipMapper<TKind>().Remove(_child);
	}

	// In the same queue as every other operation: a link after a despawn stays after it.
	private void EnqueueTypedRelationship(IDeferredTypedRelationship op)
		=> _operations.Enqueue(new DeferredOp() { Op = DeferredOpTypes.TypedRelationship, Data = op });

	internal void AddChildTypedDeferred<TKind>(EcsID parent, EcsID child, int index)
		where TKind : struct
	{
		EnqueueTypedRelationship(new AddChildTypedOp<TKind>(parent, child, index));
	}

	internal void RemoveChildTypedDeferred<TKind>(EcsID child) where TKind : struct
	{
		EnqueueTypedRelationship(new RemoveChildTypedOp<TKind>(child));
	}


	// Clear costs the capacity, and one large flush leaves that behind for every small one after it: a few entries
	// are removed with their operations instead (each has one), not by a walk, which would meet the place of every entry
	// since the last Clear. The capacity stays, so large and small ones by turns allocate nothing.
	private void ForgetManyDeferred()
	{
		const int Sparse = 64;

		if (_deferredComponentCache.Count >= _deferredComponentCache.EnsureCapacity(0) / Sparse)
			_deferredComponentCache.Clear();
		if (_deferredUnsets.Count >= _deferredUnsets.EnsureCapacity(0) / Sparse)
			_deferredUnsets.Clear();
	}

	private void Merge()
	{
		ForgetManyDeferred();

		while (_operations.TryDequeue(out var op))
		{
			switch (op.Op)
			{
				case DeferredOpTypes.DestroyEntity:
					if (Exists(op.Entity))
						Delete(op.Entity);
					break;

				case DeferredOpTypes.SetComponent:
					{
						// A tag has no entry.
						if (op.Data != null && _deferredComponentCache.Count > 0)
							_deferredComponentCache.Remove((op.Entity, op.ComponentInfo.ID));

						if (!Exists(op.Entity))
							break;

						(var col, var row) = Attach(op.Entity, op.ComponentInfo.ID, op.ComponentInfo.Size);
						if (col != null && op.Data != null)
						{
							col.SetUntyped(row, op.Data);
						}

						break;
					}

				case DeferredOpTypes.UnsetComponent:
					{
						if (_deferredUnsets.Count > 0)
							_deferredUnsets.Remove((op.Entity, op.ComponentInfo.ID));

						if (!Exists(op.Entity))
							break;

						Detach(op.Entity, op.ComponentInfo.ID);

						break;
					}
				case DeferredOpTypes.SetChanged:
					{
						if (Exists(op.Entity) && Has(op.Entity, op.ComponentInfo.ID))
							SetChanged(op.Entity, op.ComponentInfo.ID);
						break;
					}
				case DeferredOpTypes.AddChild:
					{
						if (Exists(op.Entity) && Exists(op.TargetEntity))
							RelationshipEntityMapper.Add(op.Entity, op.TargetEntity, op.Index);
						break;
					}
				case DeferredOpTypes.RemoveChild:
					{
						if (Exists(op.Entity))
							RelationshipEntityMapper.Remove(op.Entity);
						break;
					}
				case DeferredOpTypes.TypedRelationship:
					((IDeferredTypedRelationship)op.Data!).Apply(this);
					break;
			}
		}
	}


	struct WorldState
	{
		public int Locks;

		public int Lock() => Locks = -1;
		public int Unlock() => Locks = 0;
		public int Begin() => Interlocked.Increment(ref Locks);
		public int End() => Interlocked.Decrement(ref Locks);
	}

	struct DeferredOp
	{
		public DeferredOpTypes Op;
		public EcsID Entity;
		public EcsID TargetEntity;
		public int Index;
		public ComponentInfo ComponentInfo;
		public object? Data;
	}

	enum DeferredOpTypes : byte
	{
		DestroyEntity,
		SetComponent,
		UnsetComponent,
		SetChanged,
		AddChild,
		RemoveChild,
		TypedRelationship
	}
}
