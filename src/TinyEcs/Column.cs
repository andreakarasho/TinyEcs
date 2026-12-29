namespace TinyEcs;

internal abstract class Column
{
	public uint[] ChangedTicks;
	public uint[] AddedTicks;
	// The newest tick any row ever took (bevy_ecs's summary tick), or newer: a consumer whose last run
	// is not older skips the whole column.
	public uint LastChanged;
	public uint LastAdded;

	protected Column(int initialCapacity)
	{
		ChangedTicks = initialCapacity > 0 ? new uint[initialCapacity] : Array.Empty<uint>();
		AddedTicks = initialCapacity > 0 ? new uint[initialCapacity] : Array.Empty<uint>();
	}

	public abstract int Capacity { get; }
	public abstract void CopyTo(int srcIdx, Column dst, int dstIdx);
	public abstract void EnsureCapacity(int capacity);
	public abstract void SetUntyped(int row, object value);
	public abstract object GetUntyped(int row);
	/// <summary>Whether values refer to objects, which a row that is free would keep alive.</summary>
	public abstract bool HasReferences { get; }
	public abstract void Clear(int row);

	/// <param name="ticks">The world's current tick, so never older than the column's.</param>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void MarkChanged(int index, uint ticks)
	{
		ChangedTicks[index] = ticks;
		// Threads that mark rows of one column with one tick share this line of the cache, and would take it from each other with each write.
		if (LastChanged != ticks)
			LastChanged = ticks;
	}

	/// <inheritdoc cref="MarkChanged"/>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public void MarkAdded(int index, uint ticks) => AddedTicks[index] = LastAdded = ticks;

	/// <summary>A row came from another column with its ticks, which can be older than this column's.</summary>
	public void TakeTicksOf(int row, uint now)
	{
		if (ChangeTick.Age(ChangedTicks[row], now) < ChangeTick.Age(LastChanged, now))
			LastChanged = ChangedTicks[row];
		if (ChangeTick.Age(AddedTicks[row], now) < ChangeTick.Age(LastAdded, now))
			LastAdded = AddedTicks[row];
	}

	protected void GrowTicks(int newCapacity)
	{
		Array.Resize(ref ChangedTicks, newCapacity);
		Array.Resize(ref AddedTicks, newCapacity);
	}
}

internal sealed class Column<T> : Column where T : struct
{
	internal T[] Data;

	public Column(int initialCapacity) : base(initialCapacity)
	{
		Data = initialCapacity > 0 ? new T[initialCapacity] : Array.Empty<T>();
	}

	public override int Capacity => Data.Length;

	public override void SetUntyped(int row, object value) => Data[row] = (T)value;
	public override object GetUntyped(int row) => Data[row];
	public override bool HasReferences => RuntimeHelpers.IsReferenceOrContainsReferences<T>();
	public override void Clear(int row) => Data[row] = default;

	public override void EnsureCapacity(int capacity)
	{
		if (Data.Length >= capacity)
			return;

		var newCap = Data.Length == 0 ? 8 : Data.Length;
		while (newCap < capacity) newCap *= 2;

		Array.Resize(ref Data, newCap);
		GrowTicks(newCap);
	}

	public override void CopyTo(int srcIdx, Column dst, int dstIdx)
	{
		var typed = (Column<T>)dst;
		typed.Data[dstIdx] = Data[srcIdx];
		typed.ChangedTicks[dstIdx] = ChangedTicks[srcIdx];
		typed.AddedTicks[dstIdx] = AddedTicks[srcIdx];
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ref T GetRef(int index) => ref Data[index];

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public ref T GetFirstRef() => ref MemoryMarshal.GetArrayDataReference(Data);

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public Span<T> AsSpan(int count) => Data.AsSpan(0, count);
}
