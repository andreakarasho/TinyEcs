namespace TinyEcs.Bevy.Render;

/// <summary>What went wrong on a <see cref="RenderDevice"/>, until the render app hands it to the game.</summary>
public sealed class RenderErrors
{
	private readonly Lock _lock = new();
	private readonly List<(string Source, Exception Error)> _pending = [];
	private volatile int _count;
	private volatile string? _lost;

	/// <summary>Number of errors so far, of all threads.</summary>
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
	/// Drops the errors of <paramref name="source"/> added since <see cref="Count"/> was <paramref name="count"/>, before the next
	/// <see cref="Drain"/>: what a call to the device reported under its label. A lost device stays in <see cref="Lost"/>.
	/// </summary>
	/// <returns>The message of the last of them; null when there was none.</returns>
	internal string? Forget(int count, string source)
	{
		string? last = null;
		lock (_lock)
		{
			for (var i = _pending.Count - (_count - count); i < _pending.Count;)
			{
				if (_pending[i].Source != source)
				{
					i++;
					continue;
				}
				last = _pending[i].Error.Message;
				_pending.RemoveAt(i);
				_count--;
			}
		}
		return last;
	}

	/// <summary>Puts those errors under <paramref name="name"/> instead: what is made for one thing may have a label that says nothing of it.</summary>
	internal void Rename(int count, string source, string name)
	{
		lock (_lock)
		{
			for (var i = _pending.Count - (_count - count); i < _pending.Count; i++)
			{
				if (_pending[i].Source == source)
					_pending[i] = (name, _pending[i].Error);
			}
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
