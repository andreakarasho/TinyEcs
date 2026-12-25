using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>Which places of a range of numbers are free.</summary>
internal sealed class FreeRanges(int capacity)
{
	// In order, and no two of them touch.
	private readonly List<(int First, int Count)> _gaps = [(0, capacity)];
	private int _capacity = capacity;

	/// <summary>Whether nothing is taken.</summary>
	public bool IsEmpty => _gaps is [var (_, count)] && count == _capacity;

	/// <summary>The number behind the last one that is taken.</summary>
	public int End => _gaps is [.., var (first, count)] && first + count == _capacity ? first : _capacity;

	/// <summary>Adds the numbers from the present capacity up to a larger one, all of them free.</summary>
	public void Grow(int capacity)
	{
		var before = _capacity;
		_capacity = capacity;
		Give(before, capacity - before);
	}

	/// <summary>Takes the first gap that is large enough, or its beginning; false when there is none.</summary>
	public bool TryTake(int count, out int first)
	{
		var gaps = CollectionsMarshal.AsSpan(_gaps);
		for (var i = 0; i < gaps.Length; i++)
		{
			if (gaps[i].Count < count)
				continue;
			first = gaps[i].First;
			if (gaps[i].Count == count)
				_gaps.RemoveAt(i);
			else
				gaps[i] = (first + count, gaps[i].Count - count);
			return true;
		}
		first = 0;
		return false;
	}

	/// <summary>Gives back what was taken. It becomes one with the gaps that it touches.</summary>
	public void Give(int first, int count)
	{
		var at = _gaps.Count;
		while (at > 0 && _gaps[at - 1].First > first)
			at--;
		if (at < _gaps.Count && _gaps[at].First == first + count)
		{
			count += _gaps[at].Count;
			_gaps.RemoveAt(at);
		}
		if (at > 0 && _gaps[at - 1] is var before && before.First + before.Count == first)
			_gaps[at - 1] = (before.First, before.Count + count);
		else
			_gaps.Insert(at, (first, count));
	}
}

/// <summary>What only some meshes have for each vertex: the third part of <see cref="MeshBuffers"/>, the fourth, or both.</summary>
[Flags]
internal enum MeshExtras : byte
{
	None,
	Joints = 1,
	Uvs1 = 2,
}

/// <summary>A part of one of the <see cref="MeshBuffers"/>.</summary>
/// <param name="Buffer">Which one.</param>
/// <param name="First">Where it begins, in vertices or indices.</param>
/// <param name="Count">What it has room for; 0 for no place.</param>
internal readonly record struct MeshPlace(int Buffer, int First, int Count);

/// <summary>
/// A few buffers for the vertices of all meshes, or for their indices. None of them ever grows: when all with the same <see cref="MeshExtras"/> are full there is another one, twice as large as the largest of these,
/// so that nothing has to be copied or bound anew.
/// </summary>
/// <param name="device">Makes them.</param>
/// <param name="usage">What they are for.</param>
/// <param name="parts">
/// What there is of each vertex, and its bytes. Each part has a buffer of its own, and is at the same place in it, so one base vertex does for all. The third is that of the joints, and the fourth
/// that of the second UVs: only those have them that are asked for with these <see cref="MeshExtras"/>.
/// </param>
internal sealed class MeshBuffers(RenderDevice device, BufferUsage usage, params (string Label, int Stride)[] parts) : IDisposable
{
	// Bytes of the part that takes the most.
	private const int First = 1 << 20, Most = 256 << 20;
	// Of the parts, that all have.
	private const int Usual = 2;

	/// <param name="Parts">One for each part, or none.</param>
	/// <param name="Extras">Which parts there are after the usual ones.</param>
	/// <param name="IsUsual">Whether it has the room that was its turn, not that of the one mesh it was made for.</param>
	private sealed record Shared(BufferId[] Parts, MeshExtras Extras, int Room, bool IsUsual)
	{
		public readonly FreeRanges Free = new(Room);
	}

	private readonly int _stride = parts.Max(part => part.Stride);
	// Null where one was released: a MeshPlace keeps the index of its own.
	private readonly List<Shared?> _buffers = [];

	/// <summary>Goes on when a buffer was made or released, for who binds them.</summary>
	public int Version { get; private set; }

	/// <param name="buffer">The <see cref="MeshPlace.Buffer"/>.</param>
	/// <param name="part">Of the vertex.</param>
	public BufferId this[int buffer, int part] => _buffers[buffer]!.Parts[part];

	/// <summary>Whether a place, or default, has room for <paramref name="count"/> vertices or indices, more than 0, and just these parts of them.</summary>
	public bool Fits(int count, MeshExtras extras, in MeshPlace place) => count <= place.Count && _buffers[place.Buffer]!.Extras == extras;

	/// <summary>Finds room for <paramref name="count"/> vertices or indices. A place that <see cref="Fits"/> stays; else it is given back, what was in it is lost, and the new one has twice its room if it was too small and that can be had.</summary>
	/// <param name="count">How many, more than 0.</param>
	/// <param name="name">Names the mesh in errors.</param>
	/// <param name="extras">Which parts each vertex has besides.</param>
	/// <param name="place">Its place, or default.</param>
	/// <returns>False when they are too large or the GPU refused a buffer for them, which was reported.</returns>
	public bool TryPlace(int count, string name, MeshExtras extras, ref MeshPlace place)
	{
		if (!device.CanWrite(count, _stride))
		{
			device.Errors.Add(name, RenderDevice.TooLarge);
			return false;
		}
		if (Fits(count, extras, place))
			return true;
		// One that grew once may do so in each frame, and should not move each time.
		var wanted = count > place.Count ? Math.Max(count, place.Count * 2) : count;
		// First, as it may grow into the gap beside it.
		Give(place);
		var isPlaced = TryTake(wanted, extras, out place) || TryTake(count, extras, out place) || TryMake(count, wanted, name, extras, out place);
		ReleaseEmpty();
		return isPlaced;
	}

	/// <summary>Gives a place back; of none it does nothing.</summary>
	public void Free(ref MeshPlace place)
	{
		Give(place);
		place = default;
		ReleaseEmpty();
	}

	/// <summary>Writes into a place.</summary>
	/// <param name="place">Where.</param>
	/// <param name="part">Of the vertex.</param>
	/// <param name="data">What.</param>
	/// <param name="from">The first one that is written, counted from the beginning of the place.</param>
	public void Write(in MeshPlace place, int part, ReadOnlySpan<byte> data, int from = 0) => device.WriteBuffer(this[place.Buffer, part], ((ulong)place.First + (ulong)from) * (ulong)parts[part].Stride, data);

	public void Dispose()
	{
		foreach (var buffer in _buffers)
			Release(buffer?.Parts);
		_buffers.Clear();
	}

	private void Give(in MeshPlace place)
	{
		if (place.Count > 0)
			_buffers[place.Buffer]!.Free.Give(place.First, place.Count);
	}

	private bool TryTake(int count, MeshExtras extras, out MeshPlace place)
	{
		for (var i = 0; i < _buffers.Count; i++)
		{
			if (_buffers[i] is { } buffer && buffer.Extras == extras && buffer.Free.TryTake(count, out var first))
			{
				place = new(i, first, count);
				return true;
			}
		}
		place = default;
		return false;
	}

	// Makes another buffer, twice as large as those of its kind. One mesh that is larger than that would be gets one of its own size, or of twice what it had when it grew, and so does one for which the GPU refused more.
	private bool TryMake(int count, int wanted, string name, MeshExtras extras, out MeshPlace place)
	{
		place = default;
		var most = (int)(Math.Min(Most, device.MaxBufferSize) / (ulong)_stride);
		var usual = Math.Min(First / _stride, most);
		foreach (var buffer in _buffers)
		{
			if (buffer is { IsUsual: true } && buffer.Extras == extras)
				usual = Math.Max(usual, Math.Min(buffer.Room * 2, most));
		}

		var room = Math.Max(usual, (ulong)wanted * (ulong)_stride <= device.MaxBufferSize ? wanted : count);
		var made = new BufferId[parts.Length];
		for (var i = 0; i < made.Length; i++)
		{
			if (i >= Usual && ((int)extras >> i - Usual & 1) == 0)
				continue;
			var began = device.Errors.Count;
			// With less room than those before it, the rest of those stays unused.
			made[i] = device.CreateBuffer(parts[i].Label, usage, parts[i].Stride, count, ref room);
			if (made[i].IsNotNull)
				continue;
			device.Errors.Rename(began, parts[i].Label, name);
			Release(made);
			return false;
		}

		Shared shared = new(made, extras, room, room == usual);
		var at = _buffers.IndexOf(null);
		if (at < 0)
		{
			at = _buffers.Count;
			_buffers.Add(null);
		}
		_buffers[at] = shared;
		Version++;
		var taken = Math.Min(wanted, room);
		shared.Free.TryTake(taken, out var first);
		place = new(at, first, taken);
		return true;
	}

	// All but the last one of each kind, so that a mesh that comes and goes does not make one each time. One that was made for a single mesh may be very large, and goes too.
	private void ReleaseEmpty()
	{
		for (var i = 0; i < _buffers.Count; i++)
		{
			if (_buffers[i] is not { Free.IsEmpty: true } empty)
				continue;
			var live = 0;
			foreach (var buffer in _buffers)
				live += buffer is not null && buffer.Extras == empty.Extras ? 1 : 0;
			if (live == 1 && empty.IsUsual)
				continue;
			Release(empty.Parts);
			_buffers[i] = null;
			Version++;
		}
	}

	private void Release(BufferId[]? made)
	{
		foreach (var buffer in made ?? [])
			device.Release(buffer);
	}
}
