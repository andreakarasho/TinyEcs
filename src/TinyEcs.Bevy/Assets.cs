using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy;

/// <summary>Names an asset in an <see cref="Assets{T}"/>. The default value is "no asset".</summary>
public readonly record struct Handle<T>(uint Index, uint Generation)
{
	// What the compiler writes asks EqualityComparer for each part, which is slow in code shared by all T; renderers compare one per sprite.
	/// <summary>Whether both name the same asset.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public bool Equals(Handle<T> other) => Index == other.Index && Generation == other.Generation;

	/// <inheritdoc/>
	public override int GetHashCode() => (int)(Index * 397 ^ Generation);
}

/// <summary>A <see cref="Handle{T}"/> whose type is only known while the program runs, as of the files of a <see cref="LoadedFolder"/>.</summary>
/// <param name="Type">Of the asset.</param>
/// <param name="Index">Of the handle.</param>
/// <param name="Generation">Of the handle.</param>
public readonly record struct UntypedHandle(Type Type, uint Index, uint Generation)
{
	/// <summary>The handle, when it is one of a <typeparamref name="T"/>.</summary>
	public bool TryTyped<T>(out Handle<T> handle)
	{
		handle = Type == typeof(T) ? new(Index, Generation) : default;
		return Type == typeof(T);
	}
}

/// <summary>What an <see cref="AssetEvent{T}"/> tells.</summary>
public enum AssetEventKind
{
	/// <summary>It was added.</summary>
	Added,
	/// <summary>It was changed: <see cref="Assets{T}.GetMut"/> was called for it, or its file was read again.</summary>
	Modified,
	/// <summary>It was removed.</summary>
	Removed,
	/// <summary>An <see cref="AssetServer"/> has loaded it and all that it names: see <see cref="AssetServer.IsLoadedWithDependencies"/>. Again each time its file was read again.</summary>
	LoadedWithDependencies,
}

/// <summary>
/// Event: something happened to an asset in the <see cref="Assets{T}"/> of the app, whoever did it. It may be read from the next stage on. The first reader of a type gets
/// <see cref="AssetEventKind.Added"/> for all that is there already; one that is added to the app later does not.
/// </summary>
/// <param name="Kind">What.</param>
/// <param name="Handle">Of the asset.</param>
public readonly record struct AssetEvent<T>(AssetEventKind Kind, Handle<T> Handle) : IChannelOwner where T : notnull
{
	void IChannelOwner.Created(App app, IEventChannel channel)
	{
		if (app.HasResource<Assets<T>>())
			app.GetResource<Assets<T>>().Tell((EventChannel<AssetEvent<T>>)channel);
	}
}

/// <summary>An event that is told when somebody asks for it first.</summary>
internal interface IChannelOwner
{
	void Created(App app, IEventChannel channel);
}

/// <summary>A resource that is told when it is one.</summary>
internal interface IAddedResource
{
	void Added(App app);
}

/// <summary>Assets of one type, addressed by <see cref="Handle{T}"/>. Handles are not reference-counted.</summary>
public sealed class Assets<T> : IAddedResource where T : notnull
{
	private struct Slot
	{
		public T Value;
		public uint Generation;
		public ulong Version;
		public bool Used, Changed;
	}

	private Slot[] _slots = [];
	private readonly List<Handle<T>> _changed = [];
	private readonly List<Handle<T>> _removed = [];
	// Who gives out handles needs only these two, and their lock: an AssetServer does it while other systems read the slots.
	private readonly Stack<Handle<T>> _free = new();
	private uint _given;
	/// <summary>Null while nobody reads the events.</summary>
	private EventChannel<AssetEvent<T>>? _events;

	/// <summary>Number of assets in the store.</summary>
	public int Count { get; private set; }

	/// <summary>Goes on with every asset that is added, changed or removed.</summary>
	internal int Changes { get; private set; }

	/// <summary>Called for each asset that was removed.</summary>
	internal Action<Handle<T>>? Removed;

	/// <summary>Whether somebody reads the events.</summary>
	internal bool IsHeard => _events is not null;

	void IAddedResource.Added(App app)
	{
		if (app.FindEventChannel<AssetEvent<T>>() is { } events)
			Tell(events);
	}

	/// <summary>Sends events from now on, and one for each asset that is there.</summary>
	internal void Tell(EventChannel<AssetEvent<T>> events)
	{
		if (Interlocked.Exchange(ref _events, events) == events)
			return;
		for (var i = 0u; i < _slots.Length; i++)
			if (_slots[i].Used)
				Send(AssetEventKind.Added, new(i, _slots[i].Generation));
	}

	internal void Send(AssetEventKind kind, Handle<T> handle) => _events?.Enqueue(new(kind, handle));

	/// <summary>Stores an asset and returns its handle.</summary>
	public Handle<T> Add(T asset)
	{
		var handle = Reserve();
		Insert(handle, asset);
		return handle;
	}

	/// <summary>
	/// A handle for an asset that comes later, with <see cref="Insert"/>; until then it names none. Any thread may ask for one, while others read or change assets.
	/// </summary>
	internal Handle<T> Reserve()
	{
		lock (_free)
		{
			// Generations start at 1 so that default(Handle<T>) never matches.
			return _free.TryPop(out var handle) ? handle : new(_given++, 1);
		}
	}

	/// <summary>Gives a handle of <see cref="Reserve"/> its asset.</summary>
	internal void Insert(Handle<T> handle, T asset)
	{
		if (handle.Index >= _slots.Length)
			Array.Resize(ref _slots, Math.Max(4, Math.Max(_slots.Length * 2, (int)handle.Index + 1)));
		ref var slot = ref _slots[handle.Index];
		(slot.Value, slot.Generation, slot.Used) = (asset, handle.Generation, true);
		Count++;
		MarkChanged(handle.Index);
		Send(AssetEventKind.Added, handle);
	}

	/// <summary>Gives a handle that was not removed an asset, or another one.</summary>
	internal void Put(Handle<T> handle, T asset)
	{
		if (Contains(handle))
			GetMut(handle) = asset;
		else
			Insert(handle, asset);
	}

	/// <summary>Takes the asset from a handle, which is as after <see cref="Reserve"/> then.</summary>
	internal void TakeBack(Handle<T> handle)
	{
		ref var slot = ref _slots[handle.Index];
		slot.Value = default!;
		slot.Used = slot.Changed = false;
		slot.Version++;
		Count--;
		Changes++;
		_removed.Add(handle);
		Send(AssetEventKind.Removed, handle);
	}

	/// <summary>Takes a handle back that never got its asset. Any thread may do it.</summary>
	internal void Release(Handle<T> handle)
	{
		var generation = handle.Generation + 1;
		lock (_free)
			_free.Push(new(handle.Index, generation == 0 ? 1 : generation));
	}

	/// <summary>Reads an asset; false when the handle names none.</summary>
	public bool TryGet(Handle<T> handle, out T asset)
	{
		if (Contains(handle))
		{
			asset = _slots[handle.Index].Value;
			return true;
		}

		asset = default!;
		return false;
	}

	/// <summary>
	/// The stored asset, marked as changed. The reference is valid until the next <see cref="Add"/>, and until the next frame when an <see cref="AssetServer"/> loads.
	/// </summary>
	/// <exception cref="KeyNotFoundException">The handle names no asset.</exception>
	public ref T GetMut(Handle<T> handle)
	{
		if (!Contains(handle))
			throw new KeyNotFoundException($"No asset for {handle}.");
		MarkChanged(handle.Index);
		Send(AssetEventKind.Modified, handle);
		return ref _slots[handle.Index].Value;
	}

	/// <summary>Removes an asset; false when the handle names none, as while an <see cref="AssetServer"/> loads it: that has <see cref="AssetServer.Unload"/>. The labeled parts of a file go a frame later.</summary>
	public bool Remove(Handle<T> handle)
	{
		if (!Contains(handle))
			return false;

		TakeBack(handle);
		Release(handle);
		Removed?.Invoke(handle);
		return true;
	}

	/// <summary>
	/// Rises when the asset is added or changed, for readers that do not drain the changes; never the same for
	/// two assets of one index. 0 when the handle names none.
	/// </summary>
	internal ulong Version(Handle<T> handle) => Contains(handle) ? _slots[handle.Index].Version : 0;

	/// <summary>
	/// Appends what was added or changed, and what was removed, since the last call. What <paramref name="changed"/> still
	/// has from that call stays in it, but for what was removed since.
	/// </summary>
	internal void DrainChanges(List<Handle<T>> changed, List<Handle<T>> removed)
	{
		for (var i = changed.Count - 1; i >= 0; i--)
		{
			// Changed again: it is appended below.
			if (!Contains(changed[i]) || _slots[changed[i].Index].Changed)
				changed.RemoveAt(i);
		}

		foreach (var handle in _changed)
		{
			// Removed since it changed: it is reported as removed only. Or it is here twice, as it was taken back meanwhile.
			if (!Contains(handle) || !_slots[handle.Index].Changed)
				continue;
			_slots[handle.Index].Changed = false;
			changed.Add(handle);
		}

		foreach (var handle in _removed)
		{
			// Taken back, and given another one since: it has only changed.
			if (!Contains(handle))
				removed.Add(handle);
		}
		_changed.Clear();
		_removed.Clear();
	}

	private bool Contains(Handle<T> handle)
		=> handle.Index < (uint)_slots.Length
			&& _slots[handle.Index].Used
			&& _slots[handle.Index].Generation == handle.Generation;

	private void MarkChanged(uint index)
	{
		ref var slot = ref _slots[index];
		slot.Version++;
		Changes++;
		if (slot.Changed)
			return;
		slot.Changed = true;
		_changed.Add(new(index, slot.Generation));
	}
}
