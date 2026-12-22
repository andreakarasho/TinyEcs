namespace TinyEcs;

public sealed partial class World
{
	// An entity whose handlers are called one by one, or (with a mapper) a parent whose children are gone through.
	private struct DeletionStep
	{
		public EcsID Entity;
		public int Next;
		public Action<World, EcsID>[]? Handlers;
		public IEntityMapper? Mapper;
		public List<EcsID>? Children;
	}

	// What Delete still has to do, the last one first. Not the call stack: a hierarchy may be of any depth.
	private readonly List<DeletionStep> _deletion = new();
	private Action<World, EcsID>? _deletedEvent;
	private Action<World, EcsID>[] _deletedHandlers = [];

	internal void QueueDelete(EcsID entity)
	{
		ref var record = ref TryGetRecord(entity);
		if (!Unsafe.IsNullRef(ref record))
		{
			if (record.Deleting)
				return;
			record.Deleting = true;
		}

		if (!ReferenceEquals(_deletedEvent, OnEntityDeleted))
		{
			_deletedEvent = OnEntityDeleted;
			_deletedHandlers = Array.ConvertAll(_deletedEvent?.GetInvocationList() ?? [], h => (Action<World, EcsID>)h);
		}
		_deletion.Add(new() { Entity = entity, Handlers = _deletedHandlers });
	}

	internal void QueueUnlink(IEntityMapper mapper, EcsID parent, List<EcsID> children)
		=> _deletion.Add(new() { Entity = parent, Mapper = mapper, Children = children });

	// Goes on with the last step. What it calls may add steps: they are done before it goes on.
	private void DeleteNext()
	{
		var depth = _deletion.Count;
		var step = _deletion[^1];

		if (step.Mapper != null)
		{
			CollectionsMarshal.AsSpan(_deletion)[^1].Next++;
			if (step.Next == step.Children!.Count)
				_deletion.RemoveAt(depth - 1);
			step.Mapper.UnlinkNext(step.Entity, step.Children, step.Next);
			return;
		}

		for (var i = step.Next; i < step.Handlers!.Length; i++)
		{
			CollectionsMarshal.AsSpan(_deletion)[^1].Next = i + 1;
			step.Handlers[i](this, step.Entity);
			if (_deletion.Count > depth)
				return;
		}

		RemoveDeleted(step.Entity);
		_deletion.RemoveAt(depth - 1);

		// A handler may have linked children to it after its mapper was through.
		foreach (var mapper in EntityMappers)
			mapper.RemoveParent(step.Entity);
	}
}
