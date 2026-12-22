namespace TinyEcs.Bevy.Render;

/// <summary>What went wrong on a <see cref="RenderDevice"/>, until the render app hands it to the game.</summary>
public sealed class RenderErrors
{
	private readonly Lock _lock = new();
	private readonly List<(string Source, Exception Error)> _pending = [];
	private volatile int _count;
	private volatile string? _lost;

	/// <summary>Number of errors so far: comparing it tells whether a call failed.</summary>
	public int Count => _count;

	/// <summary>Why the device was lost, as the game is told; null while it works.</summary>
	public string? Lost
	{
		get => _lost;
		set => _lost = value;
	}

	/// <summary>Adds an error. From any thread.</summary>
	/// <param name="source">The label of the object or pass at fault.</param>
	/// <param name="message">What is wrong.</param>
	public void Add(string source, string message) => Add(source, new InvalidOperationException(message));

	/// <summary>Adds an error. From any thread.</summary>
	/// <param name="source">The label of the object or pass at fault.</param>
	/// <param name="error">What is wrong.</param>
	public void Add(string source, Exception error)
	{
		lock (_lock)
		{
			_pending.Add((source, error));
			_count++;
		}
	}

	/// <summary>
	/// Drops every error added since <see cref="Count"/> was <paramref name="count"/>, whatever its source, before the next
	/// <see cref="Drain"/>. Only for right after a single call to the device on the render thread: it reports what it refuses inside
	/// the call and the render app runs on one thread, so there is no other error to lose. A lost device stays in <see cref="Lost"/>.
	/// </summary>
	internal void Forget(int count)
	{
		lock (_lock)
		{
			_pending.RemoveRange(_pending.Count - (_count - count), _count - count);
			_count = count;
		}
	}

	/// <summary>Moves what was added since the last call.</summary>
	internal void Drain(List<(string Source, Exception Error)> errors)
	{
		lock (_lock)
		{
			errors.AddRange(_pending);
			_pending.Clear();
		}
	}
}
