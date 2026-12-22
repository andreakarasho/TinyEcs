namespace TinyEcs;


// What World.Delete needs of a mapper, whatever its kind.
internal interface IEntityMapper
{
	/// <summary>One step of <see cref="World.QueueUnlink"/>: the child at <paramref name="index"/>, or what is left to do after the last.</summary>
	void UnlinkNext(EcsID parentId, List<EcsID> children, int index);
	/// <summary>Undoes the links that were made to and from an entity while it was being deleted, whatever the policy.</summary>
	void Forget(EcsID deadId);
}

public abstract class EntityMapper<TParentComponent, TChildrenComponent> : IEntityMapper
	where TParentComponent : struct, IParentComponent
	where TChildrenComponent : struct, IChildrenComponent
{
	private readonly Dictionary<EcsID, EcsID> _childrenToParent = new();
	private readonly Dictionary<EcsID, List<EcsID>> _parentsToChildren = new();
	private readonly World _world;
	private readonly CleanupPolicy _policy;
	// Counts every link made or taken. The same after a call of a handler: what was read before it still holds.
	private int _changes;

	internal CleanupPolicy Policy => _policy;

	protected EntityMapper(World world, CleanupPolicy policy)
	{
		_world = world;
		_policy = policy;

		world.EntityMappers.Add(this);
		world.OnEntityDeleted += OnEntityRemoved;
	}

	public virtual void Clear()
	{
		_childrenToParent.Clear();
		_parentsToChildren.Clear();
		_world.OnEntityDeleted -= OnEntityRemoved;
	}

	public EcsID GetParent(EcsID childId)
	{
		_childrenToParent.TryGetValue(childId, out EcsID parentId);
		return parentId;
	}

	public List<EcsID>? GetChildren(EcsID parentId)
	{
		_parentsToChildren.TryGetValue(parentId, out var children);
		return children;
	}

	public void Add(EcsID parentId, EcsID childId, int index = -1)
	{
		// Throws for a dead one, before anything is changed. A parent that has a list is alive.
		var isNew = !_parentsToChildren.TryGetValue(parentId, out var children);
		if (isNew)
			_world.GetRecord(parentId);
		_world.GetRecord(childId);

		// update current parent — detach only: reparenting must never touch
		// the child's own subtree (its children move with it).
		// A handler may delete one of them meanwhile, or link the child itself.
		if (Detach(childId))
		{
			if (!_world.Exists(parentId) || !_world.Exists(childId) || _childrenToParent.ContainsKey(childId))
				return;
			isNew = !_parentsToChildren.TryGetValue(parentId, out children);
		}

		_world.LinkedSinceDelete = true;
		_childrenToParent.Add(childId, parentId);

		if (isNew)
			_parentsToChildren.Add(parentId, children = new());

		// Before the components: their handlers find the link whole.
		if (index >= 0 && index < children!.Count)
			children.Insert(index, childId);
		else
			children!.Add(childId);

		var changes = ++_changes;
		if (isNew)
			_world.Set(parentId, new TChildrenComponent() { Value = children });
		if (_changes == changes)
			_world.Set<TParentComponent>(childId, new() { Id = parentId });
		if (_changes != changes)
		{
			WriteChildren(parentId);
			WriteParent(childId);
		}
		if (_changes == changes || _parentsToChildren.ContainsKey(parentId))
			_world.SetChanged<TChildrenComponent>(parentId);
	}

	// After a handler changed links: the component as they are now, if there is one. Again when that calls such a handler.
	private void WriteParent(EcsID childId)
	{
		int changes;
		do
		{
			changes = _changes;
			if (_childrenToParent.TryGetValue(childId, out var parentId))
				_world.Set<TParentComponent>(childId, new() { Id = parentId });
		}
		while (_changes != changes);
	}

	private void WriteChildren(EcsID parentId)
	{
		int changes;
		do
		{
			changes = _changes;
			if (_parentsToChildren.TryGetValue(parentId, out var children))
				_world.Set(parentId, new TChildrenComponent() { Value = children });
		}
		while (_changes != changes);
	}

	private void UnsetParent(EcsID childId)
	{
		var changes = _changes;
		_world.Unset<TParentComponent>(childId);
		if (_changes != changes)
			WriteParent(childId);
	}

	private void UnsetChildren(EcsID parentId)
	{
		var changes = _changes;
		_world.Unset<TChildrenComponent>(parentId);
		if (_changes != changes)
			WriteChildren(parentId);
	}

	// Explicit unlink (world.RemoveChild): detach the entity from its parent
	// only. Its own subtree stays linked and alive — the cleanup policy applies
	// exclusively to entity deletion (OnEntityRemoved).
	public void Remove(EcsID id) => Detach(id, true);

	// False when it had no parent. The list of a parent that is being deleted is gone already, the child's component
	// is not: only an explicit unlink takes it then, else the child is being deleted or gets another parent.
	private bool Detach(EcsID childId, bool isExplicit = false)
	{
		// remove the child
		if (!_childrenToParent.Remove(childId, out var parentId))
			return false;

		var changes = ++_changes;
		var hasList = _parentsToChildren.TryGetValue(parentId, out var children);
		if (!hasList && !isExplicit)
			return true;

		if (_world.Exists(childId))
			UnsetParent(childId);

		// A handler may have deleted the parent: its list is not the mapper's any more.
		if (!hasList || _changes != changes && (!_parentsToChildren.TryGetValue(parentId, out var now) || now != children))
			return true;

		// update children list on parent
		children!.Remove(childId);

		_world.SetChanged<TChildrenComponent>(parentId);

		if (children.Count == 0)
		{
			_parentsToChildren.Remove(parentId);
			UnsetChildren(parentId);
		}
		return true;
	}

	private void RemoveParent(EcsID parentId)
	{
		if (!_parentsToChildren.Remove(parentId, out var children))
			return;
		_changes++;
		_world.QueueUnlink(this, parentId, children);
	}

	void IEntityMapper.UnlinkNext(EcsID parentId, List<EcsID> children, int index)
	{
		if (index < children.Count)
		{
			var id = children[index];
			// While it waited, a handler may have unlinked it, moved it or linked it anew.
			if (!_childrenToParent.Remove(id, out var current))
				return;
			if (_world.LinkedSinceDelete && (current != parentId
				|| _parentsToChildren.TryGetValue(parentId, out var newer) && newer.Contains(id)))
			{
				_childrenToParent.Add(id, current);
				return;
			}

			if (_world.Exists(id))
			{
				UnsetParent(id);
				if (_world.LinkedSinceDelete && _childrenToParent.ContainsKey(id))
					return;
				if (_policy == CleanupPolicy.DeleteDescendants)
				{
					_world.QueueDelete(id);
					return;
				}
			}

			// if child is a parent, remove associated children too
			RemoveParent(id);
			return;
		}

		children.Clear();
		// A handler may have deleted it, or linked other children to it.
		if (_world.Exists(parentId) && !_parentsToChildren.ContainsKey(parentId))
			UnsetChildren(parentId);
	}

	void IEntityMapper.Forget(EcsID deadId)
	{
		Detach(deadId);
		if (!_parentsToChildren.Remove(deadId, out var children))
			return;

		_changes++;
		foreach (var id in children)
		{
			if (!_childrenToParent.TryGetValue(id, out var current) || current != deadId)
				continue;
			_childrenToParent.Remove(id);
			if (_world.Exists(id))
				UnsetParent(id);
		}
	}

	// Entity deletion: detach from its parent, then apply the cleanup policy
	// to its descendants (DeleteDescendants cascades the delete down).
	private void OnEntityRemoved(World world, EcsID id)
	{
		Detach(id);
		RemoveParent(id);
	}
}


public sealed class RelationshipEntityMapper : EntityMapper<Parent, Children>
{
	internal RelationshipEntityMapper(World world) : base(world, CleanupPolicy.DeleteDescendants)
	{
	}
}

public sealed class NamingEntityMapper
{
	private readonly Dictionary<string, EcsID> _names = new();
	private readonly Dictionary<EcsID, string> _entitiesWithName = new();
	private readonly World _world;

	internal NamingEntityMapper(World world)
	{
		_world = world;
		_world.OnEntityDeleted += OnEntityDelete;
	}

	public EcsID SetName(EcsID id, string name)
	{
		if (_names.TryGetValue(name, out var entity))
		{
			if (entity != id)
				return entity;

			return id;
		}

		if (string.IsNullOrEmpty(name))
			return 0;

		id = _world.Entity(id);
		_names.Add(name, id);
		_entitiesWithName.Add(id, name);
		_world.Set(id, new Name() { Value = name });
		return id;
	}

	public void UnsetName(EcsID id)
	{
		if (_entitiesWithName.Remove(id, out var name))
			_names.Remove(name);
	}

	public string? GetName(EcsID id)
	{
		if (!id.IsValid() || !_entitiesWithName.TryGetValue(id, out var name))
			return string.Empty;
		return name;
	}

	public void Clear()
	{
		_names.Clear();
		_entitiesWithName.Clear();
		_world.OnEntityDeleted -= OnEntityDelete;
	}

	private void OnEntityDelete(World world, EcsID id)
	{
		UnsetName(id);
	}
}



public static class EntityMapperEx
{
	public static void AddChild(this World world, EcsID parent, EcsID child, int index = -1)
	{
		// Defer parent-child wiring while the world is in a deferred scope so the
		// mapper dict, Parent component, and Children component all become visible
		// together at merge time. Immediate writes mid-scope would let observers
		// (or other commands) see an inconsistent intermediate state.
		if (world.IsDeferred)
			world.AddChildDeferred(parent, child, index);
		else
			world.RelationshipEntityMapper.Add(parent, child, index);
	}

	public static void RemoveChild(this World world, EcsID child)
	{
		if (world.IsDeferred)
			world.RemoveChildDeferred(child);
		else
			world.RelationshipEntityMapper.Remove(child);
	}

	/// <summary>
	/// Get the parent entity of <paramref name="child"/> via the relationship mapper.
	/// Returns 0 when the entity has no parent (or the mapper hasn't applied the
	/// pending AddChild yet — that only happens during a deferred scope).
	/// </summary>
	public static EcsID GetParent(this World world, EcsID child)
	{
		return world.RelationshipEntityMapper.GetParent(child);
	}

	public static EntityView AddChild(this EntityView entity, EcsID childId, int index = -1)
	{
		entity.World.AddChild(entity.ID, childId, index);
		return entity;
	}

	public static EntityView RemoveChild(this EntityView entity, EcsID childId)
	{
		entity.World.RemoveChild(childId);
		return entity;
	}


	public static string Name(this EntityView entity)
		=> entity.World.Name(entity.ID);
}

public static class TypedRelationshipEx
{
	public static void AddChild<TKind>(this World world, EcsID parent, EcsID child, int index = -1)
		where TKind : struct
	{
		if (world.IsDeferred)
			world.AddChildTypedDeferred<TKind>(parent, child, index);
		else
			world.GetTypedRelationshipMapper<TKind>().Add(parent, child, index);
	}

	public static void RemoveChild<TKind>(this World world, EcsID child)
		where TKind : struct
	{
		if (world.IsDeferred)
			world.RemoveChildTypedDeferred<TKind>(child);
		else
			world.GetTypedRelationshipMapper<TKind>().Remove(child);
	}

	public static EcsID GetParent<TKind>(this World world, EcsID child)
		where TKind : struct
		=> world.FindTypedRelationshipMapper<TKind>()?.GetParent(child) ?? 0;

	public static List<EcsID>? GetChildren<TKind>(this World world, EcsID parent)
		where TKind : struct
		=> world.FindTypedRelationshipMapper<TKind>()?.GetChildren(parent);

	public static EntityView AddChild<TKind>(this EntityView entity, EcsID childId, int index = -1)
		where TKind : struct
	{
		entity.World.AddChild<TKind>(entity.ID, childId, index);
		return entity;
	}

	public static EntityView RemoveChild<TKind>(this EntityView entity, EcsID childId)
		where TKind : struct
	{
		entity.World.RemoveChild<TKind>(childId);
		return entity;
	}

	public static EcsID GetParent<TKind>(this EntityView entity)
		where TKind : struct
		=> entity.World.GetParent<TKind>(entity.ID);
}

public partial interface IParentComponent
{
	EcsID Id { get; init; }
}

public partial interface IChildrenComponent
{
	List<EcsID> Value { get; set; }

	List<EcsID>.Enumerator GetEnumerator();
}

public partial struct Parent : IParentComponent
{
	public EcsID Id { get; init; }
}

public struct Children : IChildrenComponent
{
	private static readonly List<EcsID> _empty = [];

	private List<EcsID> _value;

	List<EcsID> IChildrenComponent.Value
	{
		readonly get => _value;
		set => _value = value;
	}

	public int Count => _value.Count;

	public readonly List<EcsID>.Enumerator GetEnumerator()
		=> _value?.GetEnumerator() ?? _empty.GetEnumerator();
}


public partial struct Parent<TKind> : IParentComponent where TKind : struct
{
	public EcsID Id { get; init; }
}

public struct Children<TKind> : IChildrenComponent where TKind : struct
{
	private static readonly List<EcsID> _empty = [];

	private List<EcsID> _value;

	List<EcsID> IChildrenComponent.Value
	{
		readonly get => _value;
		set => _value = value;
	}

	public int Count => _value?.Count ?? 0;

	public readonly List<EcsID>.Enumerator GetEnumerator()
		=> _value?.GetEnumerator() ?? _empty.GetEnumerator();
}

public sealed class TypedRelationshipMapper<TKind>
	: EntityMapper<Parent<TKind>, Children<TKind>>
	where TKind : struct
{
	internal TypedRelationshipMapper(World world, CleanupPolicy policy)
		: base(world, policy) { }
}


public struct Name
{
	public string Value { get; internal set; }
}


public enum CleanupPolicy
{
	UnlinkDescendants,
	DeleteDescendants
}
