using System.Text.Json.Serialization;

namespace TinyEcs.Bevy.Scene;

/// <summary>What a <see cref="Time.Stopwatch"/> is written as.</summary>
internal record struct StopwatchData(TimeSpan Elapsed, bool IsPaused)
{
	public static StopwatchData Of(Time.Stopwatch watch) => new(watch.Elapsed, watch.IsPaused);

	public static Time.Stopwatch ToStopwatch(StopwatchData data)
	{
		var watch = new Time.Stopwatch();
		watch.Tick(data.Elapsed);
		if (data.IsPaused)
			watch.Pause();
		return watch;
	}
}

/// <summary>What a <see cref="Time.Timer"/> is written as. That it has just finished is not kept.</summary>
internal record struct TimerData(TimeSpan Duration, TimerMode Mode, TimeSpan Elapsed, bool IsPaused, bool IsFinished)
{
	public static TimerData Of(Time.Timer timer) => new(timer.Duration, timer.Mode, timer.Elapsed, timer.IsPaused, timer.IsFinished && timer.Mode == TimerMode.Once);

	public static Time.Timer ToTimer(TimerData data)
	{
		// The duration comes last, as one that was made shorter or longer meanwhile has no say until the next tick.
		var isFinished = data.IsFinished && data.Mode == TimerMode.Once;
		var timer = new Time.Timer(isFinished ? data.Elapsed : TimeSpan.MaxValue, data.Mode);
		timer.Tick(data.Elapsed);
		if (isFinished)
			timer.Tick(TimeSpan.Zero);
		timer.Duration = data.Duration;
		if (data.IsPaused)
			timer.Pause();
		return timer;
	}
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(StopwatchData))]
[JsonSerializable(typeof(TimerData))]
[JsonSerializable(typeof(Transform))]
[JsonSerializable(typeof(DynamicWorldRoot))]
[JsonSerializable(typeof(RootState))]
internal sealed partial class SceneJson : JsonSerializerContext;
