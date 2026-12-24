using System.Diagnostics.CodeAnalysis;

namespace TinyEcs.Bevy;

/// <summary>Whether a <see cref="Time.Timer"/> goes on after it has finished.</summary>
public enum TimerMode
{
	/// <summary>It finishes once and stays finished.</summary>
	Once,

	/// <summary>It begins anew each time it finishes.</summary>
	Repeating,
}

// Inside Time, as Bevy has them in bevy::time: beside it they would be ambiguous with System.Threading.Timer and
// System.Diagnostics.Stopwatch in every program that uses those.
public sealed partial class Time
{
	/// <summary>
	/// Adds up the time it is given (Bevy's <c>Stopwatch</c>). A value for a field of a component or a resource:
	/// call <see cref="Tick"/> through a <c>ref</c>, not on a copy.
	/// </summary>
	public struct Stopwatch
	{
		/// <summary>The time so far.</summary>
		public TimeSpan Elapsed { readonly get; internal set; }

		/// <summary>Whether <see cref="Tick"/> does nothing.</summary>
		public bool IsPaused { readonly get; private set; }

		/// <summary>Adds the time that has passed, usually <see cref="Time.Delta"/>.</summary>
		[UnscopedRef]
		public ref Stopwatch Tick(TimeSpan delta)
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);
			if (!IsPaused)
				Elapsed += delta;
			return ref this;
		}

		/// <summary>Stops it until <see cref="Unpause"/>.</summary>
		public void Pause() => IsPaused = true;

		/// <summary>Lets it go on.</summary>
		public void Unpause() => IsPaused = false;

		/// <summary>Back to 0. A paused one stays paused.</summary>
		public void Reset() => Elapsed = TimeSpan.Zero;
	}

	/// <summary>
	/// Finishes when it has been given its <see cref="Duration"/>, once or again and again (Bevy's <c>Timer</c>). A value
	/// for a field of a component or a resource: call <see cref="Tick"/> through a <c>ref</c>, not on a copy.
	/// <code>if (timer.Tick(time.Value.Delta).JustFinished) Fire();</code>
	/// </summary>
	public struct Timer
	{
		private Stopwatch _stopwatch;
		private TimeSpan _duration;

		/// <param name="duration">How long until it finishes. Not negative.</param>
		/// <param name="mode">Whether it then begins anew.</param>
		public Timer(TimeSpan duration, TimerMode mode)
		{
			Duration = duration;
			Mode = mode;
		}

		/// <summary>A timer of so many seconds.</summary>
		public static Timer FromSeconds(double seconds, TimerMode mode) => new(TimeSpan.FromSeconds(seconds), mode);

		/// <summary>Whether it begins anew when it finishes.</summary>
		public TimerMode Mode { get; }

		/// <summary>How long until it finishes. When it changes, the time so far stays; the next <see cref="Tick"/> looks at it.</summary>
		public TimeSpan Duration
		{
			readonly get => _duration;
			set
			{
				ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
				_duration = value;
			}
		}

		/// <summary>The time so far; in a repeating one, since it last finished.</summary>
		public readonly TimeSpan Elapsed => _stopwatch.Elapsed;

		/// <summary>The time left until it finishes.</summary>
		public readonly TimeSpan Remaining => Elapsed < _duration ? _duration - Elapsed : TimeSpan.Zero;

		/// <summary>How much of <see cref="Duration"/> has passed, from 0 to 1.</summary>
		public readonly float Fraction => Elapsed < _duration ? (float)(Elapsed / _duration) : 1;

		/// <summary>Whether it has finished; a repeating one is finished only for the tick in which it does.</summary>
		public bool IsFinished { readonly get; private set; }

		/// <summary>Whether it finished in the last <see cref="Tick"/>.</summary>
		public readonly bool JustFinished => TimesFinishedThisTick > 0;

		/// <summary>How many times it finished in the last <see cref="Tick"/>: a repeating one can do so several times.</summary>
		public int TimesFinishedThisTick { readonly get; private set; }

		/// <summary>Whether <see cref="Tick"/> adds no time.</summary>
		public readonly bool IsPaused => _stopwatch.IsPaused;

		/// <summary>Adds the time that has passed, usually <see cref="Time.Delta"/>. Call it once per frame, or step.</summary>
		[UnscopedRef]
		public ref Timer Tick(TimeSpan delta)
		{
			TimesFinishedThisTick = 0;
			if (IsPaused || (Mode == TimerMode.Once && IsFinished))
			{
				IsFinished &= Mode == TimerMode.Once;
				return ref this;
			}

			_stopwatch.Tick(delta);
			IsFinished = Elapsed >= _duration;
			if (IsFinished)
			{
				if (Mode == TimerMode.Once || _duration == TimeSpan.Zero)
				{
					TimesFinishedThisTick = 1;
					_stopwatch.Elapsed = _duration;
				}
				else
				{
					TimesFinishedThisTick = (int)Math.Min(Elapsed.Ticks / _duration.Ticks, int.MaxValue);
					_stopwatch.Elapsed = new TimeSpan(Elapsed.Ticks % _duration.Ticks);
				}
			}
			return ref this;
		}

		/// <summary>Stops it until <see cref="Unpause"/>.</summary>
		public void Pause() => _stopwatch.Pause();

		/// <summary>Lets it go on.</summary>
		public void Unpause() => _stopwatch.Unpause();

		/// <summary>Begins anew, not finished. A paused one stays paused.</summary>
		public void Reset()
		{
			_stopwatch.Reset();
			IsFinished = false;
			TimesFinishedThisTick = 0;
		}
	}
}

public partial class App
{
	/// <summary>
	/// A run condition that holds once every <paramref name="duration"/> of <see cref="Time"/> (Bevy's <c>on_timer</c>): of
	/// the game's, or in a fixed stage of the steps'. When several have passed in one frame it holds once.
	/// <code>app.AddSystem(SpawnWave).InStage(Stage.Update).RunIf(app.OnTimer(TimeSpan.FromSeconds(10))).Build();</code>
	/// Each call makes a timer, for one system, or for one set with all its systems in one stage: it is ticked each time it is
	/// asked, and a set is asked once per stage. It goes on when it is asked: a <c>RunIf</c> before it that does
	/// not hold stops it.
	/// </summary>
	public Func<World, bool> OnTimer(TimeSpan duration)
	{
		var timer = new Time.Timer(duration, TimerMode.Repeating);
		return this.When((Res<Time> time) => timer.Tick(time.Value.Delta).JustFinished);
	}

	/// <summary><see cref="OnTimer"/> by <see cref="Time.Real"/>: it goes on while the game is paused (Bevy's <c>on_real_timer</c>).</summary>
	public Func<World, bool> OnRealTimer(TimeSpan duration)
	{
		var timer = new Time.Timer(duration, TimerMode.Repeating);
		return this.When((Res<Time.Real> time) => timer.Tick(time.Value.Delta).JustFinished);
	}
}
