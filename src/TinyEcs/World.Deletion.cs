namespace TinyEcs;

public sealed partial class World
{
	// An entity whose handlers are called one by one, or (with a mapper) a parent whose children are gone through.
	private struct DeletionStep
	{
		public EcsID Entity;
		public int Next;
		public Action<World, EcsID>[] Handlers;
		public IEntityMapper? Mapper;
		public List<EcsID>? Children;
	}

	// What Delete still has to do, the last one first. Not the call stack: a hierarchy may be of any depth.
	private DeletionStep[] _deletion = new DeletionStep[8];
	private int _deletionCount;
	// A mapper linked something since the innermost running Delete began: what is dying may have new links.
	internal bool LinkedSinceDelete;
	private Action<World, EcsID>? _deletedEvent;
	private Action<World, EcsID>[] _deletedHandlers = [];

	/// <summary>Deletes it before the running <see cref="Delete"/> goes on, unless it is dead or being deleted.</summary>
	internal void QueueDelete(EcsID entity)
	{
		ref var record = ref TryGetRecord(entity);
		if (Unsafe.IsNullRef(ref record) || record.Deleting)
			return;

		record.Deleting = true;
		AddStep(entity).Handlers = DeletedHandlers();
	}

	internal void QueueUnlink(IEntityMapper mapper, EcsID parent, List<EcsID> children)
	{
		ref var step = ref AddStep(parent);
		step.Mapper = mapper;
		step.Children = children;
	}

	private ref DeletionStep AddStep(EcsID entity)
	{
		if (_deletionCount == _deletion.Length)
			Array.Resize(ref _deletion, _deletionCount * 2);

		ref var step = ref _deletion[_deletionCount++];
		step.Entity = entity;
		step.Next = 0;
		return ref step;
	}

	private void RemoveStep()
	{
		ref var step = ref _deletion[--_deletionCount];
		if (step.Mapper != null)
			(step.Mapper, step.Children) = (null, null);
	}

	// False when it is being deleted already.
	private bool BeginDeletion(EcsID entity)
	{
		ref var record = ref TryGetRecord(entity);
		if (Unsafe.IsNullRef(ref record))
			return true; // the handlers are called for a dead one too, then it throws
		if (record.Deleting)
			return false;
		return record.Deleting = true;
	}

	// A handler threw: what is still alive can be deleted again.
	private void CancelDeletion(EcsID entity, int bottom)
	{
		LinkedSinceDelete = true;
		Cancel(entity);
		for (; _deletionCount > bottom; RemoveStep())
		{
			ref var step = ref _deletion[_deletionCount - 1];
			if (step.Mapper == null)
				Cancel(step.Entity);
		}

		void Cancel(EcsID id)
		{
			ref var record = ref TryGetRecord(id);
			if (!Unsafe.IsNullRef(ref record))
				record.Deleting = false;
		}
	}

	// Each once, those too that a handler adds meanwhile. The record stays: what is being deleted is not deleted by a handler.
	private void TellComponentsRemoved(EcsID entity, ref EcsRecord record)
	{
		var types = record.Archetype.All;
		var bottom = _unsetting.Count;
		var told = bottom > 0;
		try
		{
			for (var i = 0; i < types.Length; i++)
			{
				if (told && _unsetting.Contains((entity, types[i].ID)))
					continue;

				_unsetting.Add((entity, types[i].ID));
				OnComponentUnset?.Invoke(this, entity, types[i]);

				if (record.Archetype.All != types)
					(types, i, told) = (record.Archetype.All, -1, true);
			}
		}
		finally
		{
			_unsetting.RemoveRange(bottom, _unsetting.Count - bottom);
		}
	}

	private Action<World, EcsID>[] DeletedHandlers()
	{
		if (!ReferenceEquals(_deletedEvent, OnEntityDeleted))
		{
			_deletedEvent = OnEntityDeleted;
			_deletedHandlers = Array.ConvertAll(_deletedEvent?.GetInvocationList() ?? [], h => (Action<World, EcsID>)h);
		}
		return _deletedHandlers;
	}

	// Goes on with the last step. What it calls may add steps: they are done before it goes on.
	private void DeleteNext()
	{
		var depth = _deletionCount;
		ref var step = ref _deletion[depth - 1];
		var entity = step.Entity;

		if (step.Mapper is { } mapper)
		{
			var children = step.Children!;
			var index = step.Next++;
			if (index == children.Count)
				RemoveStep();
			mapper.UnlinkNext(entity, children, index);
			return;
		}

		var handlers = step.Handlers;
		for (var i = step.Next; i < handlers.Length; i++)
		{
			// Not through step: the array may have been replaced.
			_deletion[depth - 1].Next = i + 1;
			handlers[i](this, entity);
			if (_deletionCount > depth)
				return;
		}

		RemoveDeleted(entity);
		RemoveStep();
	}
}
