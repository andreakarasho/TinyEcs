namespace TinyEcs.Bevy;

/// <summary>
/// Engine clock resource. The host backend feeds it once per frame, in <c>Stage.First</c> or before it:
/// <code>
/// time.Frame = elapsedSeconds;
/// time.Total = (float)millisecondsSinceStart; // from a clock, or a sum kept in a double
/// </code>
/// Do not add up <see cref="Total"/> itself: after some hours a frame is too short to change a float, and the clock stands.
/// Same contract as the input resources: the library never reads a wall
/// clock itself. <see cref="Total"/> is monotonic milliseconds from boot;
/// wall-clock APIs jump on system clock changes and break deterministic
/// replay, so consumers should use this instead.
/// <para>
/// After <c>Stage.First</c> it is the time of the game, with <see cref="TimePlugin"/>: it stands while
/// <see cref="Virtual"/> is paused and goes at its speed. In the fixed stages
/// (<see cref="Stage.FixedUpdate"/>) it is that of the step. At the end of the frame it is again what the host wrote.
/// </para>
/// </summary>
public sealed partial class Time
{
	private float _frame, _total;
	private TimeSpan _delta;
	private float _hostFrame, _hostTotal;

	/// <summary>
	/// What the host wrote into <see cref="Total"/>, also in the stages where that is the game's time. For what runs in all
	/// stages and must never see the clock go back; else read <see cref="Real"/>.
	/// </summary>
	public float HostTotal => _hostTotal;

	/// <summary>Monotonic clock in milliseconds.</summary>
	public float Total
	{
		get => _total;
		set => _total = _hostTotal = value;
	}

	/// <summary>Last frame's delta in seconds.</summary>
	public float Frame
	{
		get => _frame;
		set
		{
			_frame = _hostFrame = value;
			_delta = FrameSeconds(value);
		}
	}

	/// <summary><see cref="Frame"/> for <see cref="Timer.Tick"/>: never negative, and exact in a fixed step.</summary>
	public TimeSpan Delta => _delta;

	internal (float Frame, float Total, TimeSpan Delta) Shown
	{
		get => (_frame, _total, _delta);
		set => (_frame, _total, _delta) = value;
	}

	internal void ShowHost() => Shown = (_hostFrame, _hostTotal, FrameSeconds(_hostFrame));

	/// <summary>Moves the clocks on by the time the host wrote, and shows that of the game from now on.</summary>
	internal void StartFrame(Real real, Virtual game)
	{
		real.Set(FrameSeconds(_hostFrame), Seconds(_hostTotal / 1000.0));
		game.Advance(real.Delta);

		var (frame, delta, speed) = (_hostFrame, real.Delta, game.EffectiveSpeed);
		if (speed != 1)
		{
			var seconds = real.Delta.TotalSeconds * speed;
			(frame, delta) = ((float)seconds, FrameSeconds(seconds));
		}
		Shown = (frame, game.TotalOf(_hostTotal), delta);
	}

	// TimeSpan.FromSeconds cuts what is less than a tick, and a sum of many frames would lag.
	private static TimeSpan Seconds(double seconds)
		=> !(seconds > 0) ? TimeSpan.Zero // NaN too
			: seconds < TimeSpan.MaxValue.TotalSeconds ? new TimeSpan((long)Math.Round(seconds * TimeSpan.TicksPerSecond, MidpointRounding.AwayFromZero))
			: TimeSpan.MaxValue;

	// At most a day, so that no sum of frames overflows.
	private static TimeSpan FrameSeconds(double seconds) => Seconds(Math.Min(seconds, 86400));

	/// <summary>What the clocks beside <see cref="Time"/> have in common.</summary>
	public abstract class Clock
	{
		private protected Clock()
		{
		}

		/// <summary>How far the clock went on last.</summary>
		public TimeSpan Delta { get; private set; }

		/// <summary>How far it has gone since the start.</summary>
		public TimeSpan Elapsed { get; private set; }

		/// <summary><see cref="Delta"/> in seconds, as <see cref="Time.Frame"/>.</summary>
		public float Frame => (float)Delta.TotalSeconds;

		/// <summary><see cref="Elapsed"/> in milliseconds, as <see cref="Time.Total"/>.</summary>
		public float Total => (float)Elapsed.TotalMilliseconds;

		internal void Set(TimeSpan delta, TimeSpan elapsed) => (Delta, Elapsed) = (delta, elapsed);
	}

	/// <summary>
	/// The time of the host (Bevy's <c>Time&lt;Real&gt;</c>), which no pause and no speed changes: for menus and other
	/// interfaces. It goes on after <c>Stage.First</c>.
	/// </summary>
	public sealed class Real : Clock;

	/// <summary>
	/// The time of the game (Bevy's <c>Time&lt;Virtual&gt;</c>): it can be paused, and go slower or faster than
	/// <see cref="Real"/>. What is set here counts from the next frame on, and before the end of <c>Stage.First</c>
	/// from this one.
	/// </summary>
	public sealed class Virtual : Clock
	{
		private float _speed = 1;
		private TimeSpan _maxDelta = TimeSpan.FromMilliseconds(250);

		/// <summary>Whether the time of the game stands.</summary>
		public bool IsPaused { get; private set; }

		/// <summary>Stops the time of the game: no fixed step runs, and <see cref="Time.Frame"/> is 0.</summary>
		public void Pause() => IsPaused = true;

		/// <summary>Lets it go on.</summary>
		public void Unpause() => IsPaused = false;

		/// <summary>Pauses it, or lets it go on.</summary>
		public void Toggle() => IsPaused = !IsPaused;

		/// <summary>How many seconds of the game are in a real one: 1 unless set. Not negative.</summary>
		public float RelativeSpeed
		{
			get => _speed;
			set
			{
				if (!float.IsFinite(value) || value < 0)
					throw new ArgumentOutOfRangeException(nameof(value), value, "The speed must be finite and not negative.");
				_speed = value;
			}
		}

		/// <summary>
		/// The most real time that one frame adds, 250 ms unless set: a longer frame makes the game slower instead of
		/// asking for ever more fixed steps. It does not cut <see cref="Time.Frame"/>.
		/// </summary>
		public TimeSpan MaxDelta
		{
			get => _maxDelta;
			set
			{
				ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
				_maxDelta = value;
			}
		}

		internal double EffectiveSpeed { get; private set; }

		// How far the game is behind the host's Time.Total, in milliseconds. Here and not in Time, which apps may share.
		private double _behind;
		private float _lastTotal;

		internal float TotalOf(float host)
		{
			var lost = ((double)host - _lastTotal) * (1 - EffectiveSpeed);
			_lastTotal = host;
			if (double.IsFinite(lost))
				_behind += lost;
			return (float)(host - _behind);
		}

		internal void Advance(TimeSpan real)
		{
			EffectiveSpeed = IsPaused ? 0 : _speed;
			var delta = real < _maxDelta ? real : _maxDelta;
			if (EffectiveSpeed != 1)
				delta = FrameSeconds(delta.TotalSeconds * EffectiveSpeed);
			Set(delta, Elapsed + delta);
		}
	}

	/// <summary>
	/// The time of the fixed stages (Bevy's <c>Time&lt;Fixed&gt;</c>), from <see cref="Stage.FixedFirst"/> to
	/// <see cref="Stage.FixedLast"/>: it follows <see cref="Virtual"/> in steps of <see cref="Timestep"/>.
	/// </summary>
	public sealed class Fixed : Clock
	{
		private TimeSpan _timestep = TimeSpan.FromMicroseconds(15625);

		/// <summary>A clock with so many steps in a second.</summary>
		public static Fixed FromHz(double hz)
		{
			var timestep = Seconds(1 / hz);
			if (timestep == TimeSpan.Zero || timestep == TimeSpan.MaxValue)
				throw new ArgumentOutOfRangeException(nameof(hz), hz, "No step has the length this asks for.");
			return new Fixed { Timestep = timestep };
		}

		/// <summary>The length of a step: 1/64 of a second unless set. It may change at any time.</summary>
		public TimeSpan Timestep
		{
			get => _timestep;
			set
			{
				ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
				_timestep = value;
			}
		}

		/// <summary>The time of the game that no step has covered yet.</summary>
		public TimeSpan Overstep { get; private set; }

		/// <summary>
		/// <see cref="Overstep"/> as a part of the next step, from 0 to 1: how far to draw between the last two steps.
		/// </summary>
		public float OverstepFraction => (float)Math.Min(1, Overstep / _timestep); // more when the timestep got shorter

		internal void Accumulate(TimeSpan delta) => Overstep += delta;

		internal bool TryStep()
		{
			if (Overstep < _timestep)
				return false;
			Overstep -= _timestep;
			Set(_timestep, Elapsed + _timestep);
			return true;
		}

		internal void DropWholeSteps() => Overstep = new TimeSpan(Overstep.Ticks % _timestep.Ticks);
	}
}

/// <summary>
/// Registers <see cref="Time"/> and its clocks <see cref="Time.Real"/>, <see cref="Time.Virtual"/> and
/// <see cref="Time.Fixed"/>, unless they are there. Install-once; safe to add from multiple plugins.
/// </summary>
public readonly struct TimePlugin : IPlugin
{
	public void Build(App app)
	{
		if (!app.HasResource<Time>())
			app.AddResource(new Time());
		if (!app.HasResource<Time.Real>())
			app.AddResource(new Time.Real());
		if (!app.HasResource<Time.Virtual>())
			app.AddResource(new Time.Virtual());
		if (!app.HasResource<Time.Fixed>())
			app.AddResource(new Time.Fixed());
	}
}
