namespace TinyEcs.Bevy.Animation;

/// <summary>Component beside an <see cref="AnimationTargetId"/>: the entity with the <see cref="AnimationPlayer"/> that moves this one.</summary>
public struct AnimatedBy
{
	/// <summary>The entity with the player. It may be this one itself.</summary>
	public ulong Player;
}

/// <summary>How often an animation is played. The default is <see cref="Never"/>.</summary>
public readonly record struct RepeatAnimation
{
	private const int NoEnd = int.MaxValue;

	// Beside the first time, so that the default plays once.
	private readonly int _more;

	private RepeatAnimation(int more) => _more = more;

	/// <summary>Once.</summary>
	public static RepeatAnimation Never => default;

	/// <summary>Again and again.</summary>
	public static RepeatAnimation Forever => new(NoEnd);

	/// <summary>So many times in all.</summary>
	/// <exception cref="ArgumentOutOfRangeException">Below 0.</exception>
	public static RepeatAnimation Count(int times)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(times);
		return new(times - 1);
	}

	/// <summary>How many completions are left after so many; null without an end.</summary>
	internal int? Left(int completions) => _more == NoEnd ? null : Math.Max(_more - completions + 1, 0);
}

/// <summary>An animation that an <see cref="AnimationPlayer"/> plays, until it is stopped: one that ended keeps its last pose.</summary>
public sealed class ActiveAnimation
{
	/// <summary>Where an animation went in a frame, for the events of its clip. The default is nowhere.</summary>
	/// <param name="From">Included, unless it is a given end.</param>
	/// <param name="To">Not included. After an end that it stays at it is the other one, from which it did not go on.</param>
	/// <param name="Ends">How often it came to an end, which is included: 0, 1, or 2 when it passed the whole clip. 0 for one that stands.</param>
	/// <param name="IsBackwards">Whether it went from late to early.</param>
	/// <param name="IsFromGivenEnd">Whether the events at <paramref name="From"/> were triggered when it came there.</param>
	internal readonly record struct Way(float From, float To, int Ends, bool IsBackwards, bool IsFromGivenEnd);

	private RepeatAnimation _repeat;
	// It ended here, so what lies here was passed.
	private bool _isAtGivenEnd;

	internal ActiveAnimation() { }

	/// <summary>How fast it runs: 1 as it was made, below 0 backwards.</summary>
	public float Speed { get; private set; } = 1;

	/// <summary>Its part beside the others that play, times the weight of its node. One that is not above 0, or not finite, has no part.</summary>
	public float Weight { get; private set; } = 1;

	/// <summary>Where in the clip it is, in seconds.</summary>
	public float SeekTime { get; private set; }

	/// <summary>How often it came to its end, or to its start when it runs backwards.</summary>
	public int Completions { get; private set; }

	/// <summary>Whether it stands still until <see cref="Resume"/>.</summary>
	public bool IsPaused { get; private set; }

	/// <summary>Whether it was played as often as it should.</summary>
	public bool IsFinished => _repeat.Left(Completions) == 0;

	/// <summary>Plays it again and again.</summary>
	public ActiveAnimation Repeat() => SetRepeat(RepeatAnimation.Forever);

	/// <summary>Sets how often it is played.</summary>
	public ActiveAnimation SetRepeat(RepeatAnimation repeat)
	{
		_repeat = repeat;
		return this;
	}

	/// <summary>Sets <see cref="Speed"/>. With one that is not finite it stands still.</summary>
	public ActiveAnimation SetSpeed(float speed)
	{
		Speed = speed;
		return this;
	}

	/// <summary>Sets <see cref="Weight"/>. <see cref="AnimationTransitions"/> sets that of what it plays in each frame.</summary>
	public ActiveAnimation SetWeight(float weight)
	{
		Weight = weight;
		return this;
	}

	/// <summary>Goes to a time of the clip, without the events between. What is finished stays so: see <see cref="Replay"/>.</summary>
	public ActiveAnimation SeekTo(float seconds)
	{
		SeekTime = seconds;
		_isAtGivenEnd = false;
		return this;
	}

	/// <summary>Holds the pose it has.</summary>
	public ActiveAnimation Pause()
	{
		IsPaused = true;
		return this;
	}

	/// <summary>Goes on after <see cref="Pause"/>.</summary>
	public ActiveAnimation Resume()
	{
		IsPaused = false;
		return this;
	}

	/// <summary>Goes back to time 0 without completions. Speed, weight, repetition and pause stay.</summary>
	public ActiveAnimation Replay()
	{
		SeekTime = 0;
		Completions = 0;
		_isAtGivenEnd = false;
		return this;
	}

	internal ActiveAnimation Copy() => (ActiveAnimation)MemberwiseClone();

	/// <summary>Goes on by a frame, in a clip that is <paramref name="duration"/> long.</summary>
	internal Way Advance(float seconds, float duration)
	{
		if (IsPaused || IsFinished)
			return default;
		// In double: no product of two floats is too large, and what is left after many rounds is exact.
		var moved = (double)seconds * Speed;
		var time = SeekTime + moved;
		if (!double.IsFinite(time))
			return default;
		var isBackwards = Speed < 0;
		var (from, isFromGivenEnd) = (SeekTime, _isAtGivenEnd);
		if (duration > 0 && (isBackwards ? time >= 0 : time < duration || Speed == 0))
		{
			SeekTime = (float)time;
			_isAtGivenEnd &= SeekTime == from;
			return new(from, SeekTime, 0, isBackwards, isFromGivenEnd);
		}

		double rest = 0, rounds = 1;
		if (duration > 0)
		{
			rest = time % duration;
			if (rest < 0)
				rest += duration;
			rounds = Math.Round(Math.Abs(time - rest) / duration);
		}

		// From beyond an end it is as from that end: the rounds between were not passed in this frame.
		from = Math.Clamp(from, 0, duration);
		// One without a length comes to its end also when it stands, but then it passes nothing.
		var ends = Speed == 0 ? 0 : Math.Abs(moved) < duration ? 1 : 2;
		if (_repeat.Left(Completions) is { } left && rounds >= left)
		{
			Completions += left;
			SeekTime = isBackwards ? 0 : duration;
			_isAtGivenEnd |= ends > 0;
			return new(from, isBackwards ? duration : 0, Math.Min(left, ends), isBackwards, isFromGivenEnd);
		}
		Completions = (int)Math.Min(Completions + rounds, int.MaxValue);
		SeekTime = (float)rest;
		// Rounded up to the end, it would count that once more.
		if (!isBackwards && SeekTime >= duration)
			SeekTime = 0;
		_isAtGivenEnd &= ends == 0;
		// Not the time that was rounded: from 0 it would have passed nothing of this round.
		return new(from, (float)rest, (int)Math.Min(rounds, ends), isBackwards, isFromGivenEnd);
	}
}

/// <summary>
/// Component: plays nodes of the <see cref="AnimationGraph"/> that an <see cref="AnimationGraphHandle"/> beside it names, for each entity with
/// an <see cref="AnimatedBy"/> that names this one. One value may be given to many entities: each gets a state of its own when the observers of
/// its insertion run, at the end of the stage. The first of them keeps the state behind the value, and others get a copy of it as it is then: for
/// entities that are spawned later, make a new value. To change one of them later, ask the component of that entity.
/// </summary>
/// <remarks>
/// Use <see cref="Data{T0}"/> in a query to change one, also when only an <see cref="ActiveAnimation"/> of it is changed, and <see cref="View{T0}"/>
/// only to look: the state is behind a reference, so the compiler lets a view change it too, and two systems with views may run at the same time.
/// </remarks>
public struct AnimationPlayer : IHasEntityState
{
	/// <summary>A clip that has a part in this frame, or a blend of those that follow it.</summary>
	/// <param name="Clip">Null for a blend.</param>
	/// <param name="Weight">Above 0 and finite.</param>
	/// <param name="End">The first step that is not below this one.</param>
	/// <param name="Mask">The groups of targets that it leaves alone, also those of all that is above it.</param>
	/// <param name="IsAdditive">Whether it is a blend that adds up what is below it.</param>
	/// <param name="IsAdded">Whether it is below such a blend and not its base. The base may have no step.</param>
	internal readonly record struct Step(AnimationClip? Clip, float Time, double Weight, int End, ulong Mask, bool IsAdditive, bool IsAdded);

	internal sealed class PlayerState : EntityState
	{
		public readonly Dictionary<AnimationNodeIndex, ActiveAnimation> Active = [];

		/// <summary>What is to blend in this frame, in the order of the graph. Its targets read it on many threads.</summary>
		public readonly List<Step> Steps = [];

		/// <summary>Whether one of them has curves for the fields of components.</summary>
		public bool HasFields;

		/// <summary>The groups of the graph of <see cref="Steps"/>, by target; null when it has none.</summary>
		public Dictionary<AnimationTargetId, ulong>? Groups;

		public override EntityState Copy()
		{
			var copy = new PlayerState();
			foreach (var (node, active) in Active)
				copy.Active.Add(node, active.Copy());
			return copy;
		}

		/// <summary>Goes on by a frame, and finds what is to blend and to trigger.</summary>
		public void Advance(AnimationGraph graph, Assets<AnimationClip> clips, float seconds, List<(ulong, ClipEvent)> events)
		{
			Groups = graph.Groups;
			AddBelow(graph.Root, 0, true, graph, clips, seconds, events);
		}

		/// <param name="hasPart">Whether all blends from the root to <paramref name="parent"/> have one.</param>
		private void AddBelow(AnimationNodeIndex parent, ulong mask, bool hasPart, AnimationGraph graph, Assets<AnimationClip> clips, float seconds, List<(ulong, ClipEvent)> events)
		{
			var above = graph.Nodes[parent.Value];
			mask |= above.Mask;
			foreach (var index in above.Children)
			{
				var node = graph.Nodes[index.Value];
				var isAdded = above.IsAdditive && index != above.Children[0];
				var at = Steps.Count;
				if (node.Clip is { } handle)
				{
					if (!Active.TryGetValue(index, out var active) || !clips.TryGet(handle, out var clip))
						continue;
					var way = active.Advance(seconds, clip.Duration);
					if (!HasPart(node.Weight) || !HasPart(active.Weight))
						continue;
					Steps.Add(new(clip, active.SeekTime, (double)node.Weight * active.Weight, at + 1, mask | node.Mask, false, isAdded));
					HasFields |= clip.Components.Count > 0;
					if (clip.HasEvents && hasPart)
						clip.FindEvents(way, Entity, mask | node.Mask, Groups, events);
					continue;
				}

				// What is below goes on even when the blend has no part.
				Steps.Add(default);
				AddBelow(index, mask, hasPart && HasPart(node.Weight), graph, clips, seconds, events);
				if (Steps.Count > at + 1 && HasPart(node.Weight))
					Steps[at] = new(null, 0, node.Weight, Steps.Count, mask | node.Mask, node.IsAdditive, isAdded);
				else
					Steps.RemoveRange(at, Steps.Count - at);
			}
		}
	}

	internal PlayerState? State;

	EntityState? IHasEntityState.State
	{
		readonly get => State;
		set => State = (PlayerState?)value;
	}

	/// <summary>What an entity plays; null when it has no player. Any thread.</summary>
	internal static PlayerState? StateOf(World world, ulong player)
	{
		if (!world.TryGetRow(player, out var archetype, out var row))
			return null;
		var players = QueryRows.Column<AnimationPlayer>(archetype);
		return players.IsEmpty ? null : players[row].State;
	}

	internal static bool HasPart(float weight) => weight > 0 && float.IsFinite(weight);

	/// <summary>Plays a node of the graph, beside what plays already. One that plays goes on.</summary>
	public ActiveAnimation Play(AnimationNodeIndex node)
	{
		State ??= new();
		if (!State.Active.TryGetValue(node, out var active))
			State.Active.Add(node, active = new());
		return active;
	}

	/// <summary>Plays a node of the graph from its beginning, also when it plays already.</summary>
	public ActiveAnimation Start(AnimationNodeIndex node) => Play(node).Replay();

	/// <summary>Ends an animation. What no other animation moves stays where it is.</summary>
	public readonly void Stop(AnimationNodeIndex node) => State?.Active.Remove(node);

	/// <summary>Ends all animations.</summary>
	public readonly void StopAll() => State?.Active.Clear();

	/// <summary>Pauses all animations that play.</summary>
	public readonly void PauseAll()
	{
		if (State is null)
			return;
		foreach (var active in State.Active.Values)
			active.Pause();
	}

	/// <summary>Resumes all animations that play.</summary>
	public readonly void ResumeAll()
	{
		if (State is null)
			return;
		foreach (var active in State.Active.Values)
			active.Resume();
	}

	/// <summary>The animation of a node; null when it was not played, or was stopped.</summary>
	public readonly ActiveAnimation? Animation(AnimationNodeIndex node) => State?.Active.GetValueOrDefault(node);

	/// <summary>Whether a node was played and not stopped, also when it is paused or finished.</summary>
	public readonly bool IsPlaying(AnimationNodeIndex node) => Animation(node) is not null;

	/// <summary>Whether each animation is finished, also when there is none.</summary>
	public readonly bool AllFinished
	{
		get
		{
			if (State is null)
				return true;
			foreach (var active in State.Active.Values)
			{
				if (!active.IsFinished)
					return false;
			}
			return true;
		}
	}
}
