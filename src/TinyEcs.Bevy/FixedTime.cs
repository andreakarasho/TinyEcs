using System.Diagnostics.CodeAnalysis;

namespace TinyEcs.Bevy;

public partial class App
{
	private static readonly Stage[] s_fixedStages =
		[Stage.FixedFirst, Stage.FixedPreUpdate, Stage.FixedUpdate, Stage.FixedPostUpdate, Stage.FixedLast];

	// Shows the time of the game until the frame ends.
	private Time? _shown;

	// A fixed step has run in this frame, or runs now.
	private bool _stepped;

	/// <summary>A system of a fixed stage may be running.</summary>
	internal bool InFixedStep { get; private set; }

	// The access of the systems in the fixed stages: which events they read (IEventChannel.ReadInSteps).
	private HashSet<Type> _readInSteps = [];

	private void FindEventsReadInSteps()
	{
		var read = new HashSet<Type>();
		foreach (var stage in s_fixedStages)
		{
			foreach (var system in _stageRuntimes[stage].Systems)
			{
				if (system.System is ParameterizedSystem parameterized)
					read.UnionWith(parameterized.GetAccess().ReadResources);
			}
		}
		_readInSteps = read;
		foreach (var channel in EventChannels())
			channel.ReadInSteps |= read.Contains(channel.Access);
	}

	private bool TryGetResource<T>([NotNullWhen(true)] out T? resource) where T : class
	{
		resource = _appState.Resources.TryGetValue(typeof(T), out var box) ? ((ResourceBox<T>)box).Value : null;
		return resource != null;
	}

	/// <summary>After <see cref="Stage.First"/>, in which a host may still feed <see cref="Time"/>.</summary>
	private void AdvanceClocks()
	{
		if (TryGetResource<Time>(out var time) && TryGetResource<Time.Real>(out var real) && TryGetResource<Time.Virtual>(out var game))
		{
			time.StartFrame(real, game);
			_shown = time;
		}
	}

	/// <summary>
	/// Runs the fixed stages as many times as the time of the game asks for (Bevy's <c>RunFixedMainLoop</c>). How many times
	/// is bounded by <see cref="Time.Virtual.MaxDelta"/>: steps that take longer than they cover make the game slower.
	/// </summary>
	private void RunFixedSteps()
	{
		if (!TryGetResource<Time>(out var time) || !TryGetResource<Time.Virtual>(out var game) || !TryGetResource<Time.Fixed>(out var clock))
		{
			foreach (var stage in s_fixedStages)
			{
				if (_stageRuntimes[stage].Sorted != null)
					throw new InvalidOperationException($"The systems of {stage} need a clock. Did you forget to add TimePlugin?");
			}
			return;
		}

		var frame = time.Shown;
		clock.Accumulate(game.Delta);
		try
		{
			while (clock.TryStep())
			{
				_stepped = InFixedStep = true;
				time.Shown = (clock.Frame, clock.Total, clock.Delta);
				foreach (var stage in s_fixedStages)
				{
					if (_stageRuntimes[stage].Sorted != null)
						RunStage(stage);
				}
			}
		}
		finally
		{
			InFixedStep = false;
			clock.DropWholeSteps(); // there are some when a step threw, and they would pile up
			time.Shown = frame;
		}
	}
}
