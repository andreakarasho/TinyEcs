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

/// <summary>Assets of one type, addressed by <see cref="Handle{T}"/>. Handles are not reference-counted.</summary>
public sealed class Assets<T> where T : notnull
{
	private struct Slot
	{
		public T Value;
		public uint Generation;
		public ulong Version;
		public bool Used, Changed;
	}

	private Slot[] _slots = [];
	private int _length;
	private readonly Stack<uint> _free = new();
	private readonly List<Handle<T>> _changed = [];
	private readonly List<Handle<T>> _removed = [];

	/// <summary>Number of assets in the store.</summary>
	public int Count => _length - _free.Count;

	/// <summary>Stores an asset and returns its handle.</summary>
	public Handle<T> Add(T asset)
	{
		if (!_free.TryPop(out var index))
		{
			if (_length == _slots.Length)
				Array.Resize(ref _slots, Math.Max(4, _length * 2));
			index = (uint)_length++;
			// Generations start at 1 so that default(Handle<T>) never matches.
			_slots[index].Generation = 1;
		}

		ref var slot = ref _slots[index];
		slot.Value = asset;
		slot.Used = true;
		MarkChanged(index);
		return new(index, slot.Generation);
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
	/// The stored asset, marked as changed. The reference is valid until the next <see cref="Add"/>.
	/// </summary>
	/// <exception cref="KeyNotFoundException">The handle names no asset.</exception>
	public ref T GetMut(Handle<T> handle)
	{
		if (!Contains(handle))
			throw new KeyNotFoundException($"No asset for {handle}.");
		MarkChanged(handle.Index);
		return ref _slots[handle.Index].Value;
	}

	/// <summary>Removes an asset; false when the handle names none.</summary>
	public bool Remove(Handle<T> handle)
	{
		if (!Contains(handle))
			return false;

		ref var slot = ref _slots[handle.Index];
		slot.Value = default!;
		slot.Used = slot.Changed = false;
		slot.Version++;
		if (++slot.Generation == 0)
			slot.Generation = 1;
		_free.Push(handle.Index);
		_removed.Add(handle);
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
			// Removed since it changed: it is reported as removed only.
			if (!Contains(handle))
				continue;
			_slots[handle.Index].Changed = false;
			changed.Add(handle);
		}

		removed.AddRange(_removed);
		_changed.Clear();
		_removed.Clear();
	}

	private bool Contains(Handle<T> handle)
		=> handle.Index < (uint)_length
			&& _slots[handle.Index].Used
			&& _slots[handle.Index].Generation == handle.Generation;

	private void MarkChanged(uint index)
	{
		ref var slot = ref _slots[index];
		slot.Version++;
		if (slot.Changed)
			return;
		slot.Changed = true;
		_changed.Add(new(index, slot.Generation));
	}
}
