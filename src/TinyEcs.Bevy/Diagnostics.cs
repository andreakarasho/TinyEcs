using System.Diagnostics;
using System.Globalization;

namespace TinyEcs.Bevy;

/// <summary>One value of a <see cref="Diagnostic"/>.</summary>
/// <param name="Time">When, from any fixed moment. Only the difference between two counts.</param>
/// <param name="Value">What was measured.</param>
public readonly record struct DiagnosticMeasurement(TimeSpan Time, double Value);

/// <summary>Something that is measured again and again, as the time of a frame, and what it was lately (Bevy's <c>Diagnostic</c>).</summary>
public sealed class Diagnostic
{
	/// <summary>The <see cref="MaxHistoryLength"/> of one that says nothing else.</summary>
	public const int DefaultMaxHistoryLength = 120;

	private DiagnosticMeasurement[]? _history; // a ring
	private int _first;
	private double _sum;
	private int _numbers; // how many in it are neither NaN nor infinite
	private double? _smoothed;
	private TimeSpan _smoothedAt;

	/// <param name="path">Its name, in parts if you like: <c>"game/enemies"</c>.</param>
	/// <exception cref="ArgumentException">The path is empty, or one of its parts is.</exception>
	public Diagnostic(string path)
	{
		if (path.Length == 0 || path[0] == '/' || path[^1] == '/' || path.Contains("//"))
			throw new ArgumentException($"\"{path}\" is no path of a diagnostic: neither it nor a part between two '/' may be empty.", nameof(path));
		Path = path;
	}

	/// <summary>What it is found by in the <see cref="DiagnosticsStore"/>.</summary>
	public string Path { get; }

	/// <summary>The unit, to show after the value.</summary>
	public string Suffix { get; init; } = "";

	/// <summary>How many values it remembers. With 0 or 1 only the last one: for what has no sensible average.</summary>
	public int MaxHistoryLength { get; init; } = DefaultMaxHistoryLength;

	/// <summary>In how many seconds <see cref="Smoothed"/> follows a change. With 0 it is the last value.</summary>
	public double SmoothingFactor { get; init; } = 2.0 / 21;

	/// <summary>Whether values are taken, and shown by <see cref="LogDiagnosticsPlugin"/>.</summary>
	public bool IsEnabled { get; set; } = true;

	/// <summary>How many values it remembers now.</summary>
	public int HistoryLength { get; private set; }

	/// <summary>One of its last values, the oldest at 0.</summary>
	public DiagnosticMeasurement this[int index]
	{
		get
		{
			ArgumentOutOfRangeException.ThrowIfNegative(index);
			ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, HistoryLength);
			return _history![(_first + index) % _history.Length];
		}
	}

	/// <summary>The last value, null when there is none.</summary>
	public double? Value => HistoryLength == 0 ? null : this[HistoryLength - 1].Value;

	/// <summary>The average of what it remembers, without what is no number.</summary>
	public double? Average => _numbers == 0 ? null : _sum / _numbers;

	/// <summary>A value that follows the last ones without their jumps, to show on the screen (an exponential moving average).</summary>
	public double? Smoothed => _smoothed;

	/// <summary>The time from the oldest value it remembers to the last, null when there are not two.</summary>
	public TimeSpan? Duration => HistoryLength < 2 ? null : this[HistoryLength - 1].Time - this[0].Time;

	/// <summary>Adds a value. Mostly <see cref="DiagnosticsStore.AddMeasurement(string, double)"/> is the simpler way.</summary>
	public void AddMeasurement(DiagnosticMeasurement measurement)
	{
		_history ??= new DiagnosticMeasurement[Math.Max(MaxHistoryLength, 1)];
		if (HistoryLength == _history.Length)
		{
			var oldest = _history[_first].Value;
			_first = (_first + 1) % _history.Length;
			HistoryLength--;
			if (double.IsFinite(oldest))
			{
				// Not what is left of a difference, when there is nothing else.
				_sum = --_numbers == 0 ? 0 : _sum - oldest;
			}
		}
		_history[(_first + HistoryLength++) % _history.Length] = measurement;

		var value = measurement.Value;
		if (!double.IsFinite(value))
			return;
		_sum += value;
		_numbers++;

		var seconds = (measurement.Time - _smoothedAt).TotalSeconds;
		_smoothed = _smoothed is { } before && seconds < SmoothingFactor ? before + Math.Max(seconds / SmoothingFactor, 0) * (value - before) : value;
		_smoothedAt = measurement.Time;
	}

	/// <summary>Forgets all values.</summary>
	public void ClearHistory()
	{
		(_first, HistoryLength, _sum, _numbers, _smoothed) = (0, 0, 0, 0, null);
	}
}

/// <summary>
/// The <see cref="Diagnostic"/>s of an app, by path, in the order they were added. A resource from the first
/// <see cref="App.RegisterDiagnostic"/> on.
/// </summary>
public sealed class DiagnosticsStore
{
	private readonly OrderedDictionary<string, Diagnostic> _diagnostics = [];

	/// <summary>All of them.</summary>
	public OrderedDictionary<string, Diagnostic>.ValueCollection All => _diagnostics.Values;

	/// <summary>Adds one, in the place of another of the same path.</summary>
	public void Add(Diagnostic diagnostic) => _diagnostics[diagnostic.Path] = diagnostic;

	/// <summary>The one of a path, null when there is none.</summary>
	public Diagnostic? Get(string path) => _diagnostics.GetValueOrDefault(path);

	/// <summary>
	/// Adds a value, measured now. Nothing happens when there is no diagnostic of that path or it is not enabled: so what
	/// measures needs not to know whether someone wants to see it.
	/// </summary>
	public void AddMeasurement(string path, double value) => AddMeasurement(path, value, Stopwatch.GetElapsedTime(0));

	/// <summary><see cref="AddMeasurement(string, double)"/> with a time of your own.</summary>
	public void AddMeasurement(string path, double value, TimeSpan time)
	{
		if (Get(path) is { IsEnabled: true } diagnostic)
			diagnostic.AddMeasurement(new(time, value));
	}
}

public partial class App
{
	/// <summary>Adds a <see cref="Diagnostic"/> to the <see cref="DiagnosticsStore"/>, and that one to the app if it is not there.</summary>
	public App RegisterDiagnostic(Diagnostic diagnostic)
	{
		if (!HasResource<DiagnosticsStore>())
			AddResource(new DiagnosticsStore());
		GetResource<DiagnosticsStore>().Add(diagnostic);
		return this;
	}
}

/// <summary>
/// Measures the frames, by the clock no pause stops (<see cref="Time.Real"/>): the diagnostics <see cref="Fps"/>, <see cref="FrameTime"/>
/// and <see cref="FrameCount"/>.
/// </summary>
public sealed class FrameTimeDiagnosticsPlugin : IPlugin
{
	/// <summary>Frames per second.</summary>
	public const string Fps = "fps";
	/// <summary>The time from frame to frame, in milliseconds.</summary>
	public const string FrameTime = "frame_time";
	/// <summary>How many frames there were.</summary>
	public const string FrameCount = "frame_count";

	/// <summary>Over how many frames the averages go.</summary>
	public int MaxHistoryLength { get; init; } = Diagnostic.DefaultMaxHistoryLength;

	public void Build(App app)
	{
		app.AddPlugin(new TimePlugin());
		var smoothing = 2.0 / (MaxHistoryLength + 1.0);
		app.RegisterDiagnostic(new(FrameTime) { Suffix = "ms", MaxHistoryLength = MaxHistoryLength, SmoothingFactor = smoothing });
		app.RegisterDiagnostic(new(Fps) { MaxHistoryLength = MaxHistoryLength, SmoothingFactor = smoothing });
		app.RegisterDiagnostic(new(FrameCount) { MaxHistoryLength = 0, SmoothingFactor = 0 });
		app.AddSystem((ResMut<DiagnosticsStore> store, Res<Time.Real> time) =>
		{
			store.Value.AddMeasurement(FrameCount, app.GetWorld().FrameCount);
			var seconds = time.Value.Delta.TotalSeconds;
			if (seconds == 0)
				return;
			store.Value.AddMeasurement(FrameTime, seconds * 1000);
			store.Value.AddMeasurement(Fps, 1 / seconds);
		}).InStage(Stage.Update).Build();
	}
}

/// <summary>Measures how many entities there are: the diagnostic <see cref="EntityCount"/>.</summary>
public sealed class EntityCountDiagnosticsPlugin : IPlugin
{
	/// <summary>How many entities there are.</summary>
	public const string EntityCount = "entity_count";

	/// <summary>Over how many frames the average goes.</summary>
	public int MaxHistoryLength { get; init; } = Diagnostic.DefaultMaxHistoryLength;

	public void Build(App app)
	{
		app.RegisterDiagnostic(new(EntityCount) { MaxHistoryLength = MaxHistoryLength });
		// Alone, as Commands.Spawn of another system counts at once.
		app.AddSystem((ResMut<DiagnosticsStore> store) => store.Value.AddMeasurement(EntityCount, Count(app.GetWorld())))
			.InStage(Stage.Update).SingleThreaded().Build();
	}

	// Without the entities of component types, which the world makes for itself and gives the lowest ids.
	private static int Count(World world)
	{
		var count = world.EntityCount;
		for (ulong id = 1; id <= world.MaxComponentId; id++)
		{
			if (world.Exists(id))
				count--;
		}
		return count;
	}
}

/// <summary>What <see cref="LogDiagnosticsPlugin"/> writes and when, a resource: to change while the app runs.</summary>
public sealed class LogDiagnosticsState
{
	/// <summary>When to write next.</summary>
	public Time.Timer Timer;

	/// <summary>The paths to write, null for all.</summary>
	public HashSet<string>? Filter;
}

/// <summary>Writes the diagnostics to the console, once a second. It measures nothing itself: add the other plugins too.</summary>
public sealed class LogDiagnosticsPlugin : IPlugin
{
	/// <summary>How long it waits from one time to the next, by the clock no pause stops.</summary>
	public TimeSpan WaitDuration { get; init; } = TimeSpan.FromSeconds(1);

	/// <summary>The paths to write, null for all.</summary>
	public HashSet<string>? Filter { get; init; }

	/// <summary>Where each line goes.</summary>
	public Action<string> WriteLine { get; init; } = Console.WriteLine;

	public void Build(App app)
	{
		app.AddPlugin(new TimePlugin());
		if (!app.HasResource<DiagnosticsStore>())
			app.AddResource(new DiagnosticsStore());
		app.AddResource(new LogDiagnosticsState { Timer = new(WaitDuration, TimerMode.Repeating), Filter = Filter });
		app.AddSystem((ResMut<LogDiagnosticsState> state, Res<Time.Real> time, Res<DiagnosticsStore> store) =>
		{
			if (state.Value.Timer.Tick(time.Value.Delta).JustFinished)
				Write(store.Value, state.Value.Filter);
		}).InStage(Stage.PostUpdate).Build();
	}

	private void Write(DiagnosticsStore store, HashSet<string>? filter)
	{
		bool IsShown(Diagnostic d) => d.IsEnabled && d.Smoothed != null && filter?.Contains(d.Path) != false;

		var width = 0;
		foreach (var d in store.All)
		{
			if (IsShown(d))
				width = Math.Max(width, d.Path.Length);
		}
		foreach (var d in store.All)
		{
			if (!IsShown(d))
				continue;
			var path = d.Path.PadRight(width);
			WriteLine(d.MaxHistoryLength > 1
				? string.Create(CultureInfo.InvariantCulture, $"{path}: {d.Smoothed,11:F6}{d.Suffix,-2} (avg {d.Average:F6}{d.Suffix})")
				: string.Create(CultureInfo.InvariantCulture, $"{path}: {d.Smoothed:F6}{d.Suffix}"));
		}
	}
}
