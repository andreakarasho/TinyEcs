using System.Runtime.InteropServices;

namespace TinyEcs.Bevy;

/// <summary>
/// The entities that lost their <typeparamref name="T"/> since this system last ran, whether it was removed or went with
/// its entity (bevy_ecs's <c>RemovedComponents</c>). The entity may be gone, or have a new <typeparamref name="T"/>: ask. For the value it
/// had, observe <see cref="OnRemove{T}"/>.
/// <para>
/// Each system sees each removal once, from when it was added to the app on, however long it did not run. What it has
/// not seen yet is kept, 8 bytes each: a system that never runs again keeps all.
/// </para>
/// </summary>
public class RemovedComponents<T> : ISystemParam, IAddedParam where T : struct
{
	private readonly List<ulong> _entities = [];
	private RemovalReader? _reader;

	void IAddedParam.OnAdded(App app) => _reader ??= app.RemovalsOf<T>().AddReader();

	public void Initialize(App app) => _reader ??= app.RemovalsOf<T>().AddReader();

	// Copied, as an observer may remove another one while this is read.
	public void Fetch(App app)
	{
		_entities.Clear();
		_reader!.Read(_entities);
	}

	/// <summary>Their ids, in the order they lost it. Valid until the system ends.</summary>
	public ReadOnlySpan<ulong> Read() => CollectionsMarshal.AsSpan(_entities);

	/// <summary>How many there are.</summary>
	public int Count => _entities.Count;

	// Written only where commands apply, when no system runs.
	public SystemParamAccess GetAccess() => new();
}

/// <summary>A system parameter that wants to know when its system is added, not only when it first runs.</summary>
internal interface IAddedParam
{
	void OnAdded(App app);
}

/// <summary>How far one system has read a <see cref="RemovalLog"/>.</summary>
internal sealed class RemovalReader(RemovalLog log)
{
	/// <summary>The number of the next one to read, from the first of the log ever.</summary>
	public long Next = log.End;

	public void Read(List<ulong> into)
	{
		into.AddRange(log.From(Next));
		Next = log.End;
	}
}

/// <summary>The entities that lost a component of one type, as long as a reader has not seen them.</summary>
internal sealed class RemovalLog
{
	private readonly List<WeakReference<RemovalReader>> _readers = [];
	private ulong[] _entities = new ulong[16];
	private int _count;
	private long _first; // the number of _entities[0]

	public long End => _first + _count;
	public int Capacity => _entities.Length;

	public ReadOnlySpan<ulong> From(long next) => _entities.AsSpan((int)(next - _first).._count);

	// Weak: a system that is no longer registered is not waited for.
	public RemovalReader AddReader()
	{
		var reader = new RemovalReader(this);
		_readers.Add(new(reader));
		return reader;
	}

	public void Add(ulong entity)
	{
		if (_count == _entities.Length)
			MakeRoom();
		_entities[_count++] = entity;
	}

	// Here and not in each frame: who removes nothing pays nothing.
	private void MakeRoom()
	{
		var seen = End;
		for (var i = _readers.Count - 1; i >= 0; i--)
		{
			if (_readers[i].TryGetTarget(out var reader))
				seen = Math.Min(seen, reader.Next);
			else
				_readers.RemoveAt(i);
		}

		var left = From(seen);
		// At least half of it is free afterwards, or each call would move everything for a few.
		var to = left.Length > _entities.Length / 2 ? new ulong[_entities.Length * 2] : _entities;
		left.CopyTo(to);
		(_entities, _count, _first) = (to, left.Length, seen);
	}
}

public partial class App
{
	private readonly Dictionary<Type, RemovalLog> _removals = [];

	internal int RemovalLogs => _removals.Count;

	internal RemovalLog RemovalsOf<T>() where T : struct
	{
		// Systems of one batch may run for the first time at once.
		lock (_removals)
		{
			if (!_removals.TryGetValue(typeof(T), out var log))
			{
				_removals.Add(typeof(T), log = new RemovalLog());
				var component = _world.Entity<T>().ID;
				_world.OnComponentUnset += (_, entity, info) =>
				{
					if (info.ID == component)
						log.Add(entity);
				};
			}
			return log;
		}
	}
}
