using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcsRender;

/// <summary>How long the frames of a stress mode take.</summary>
sealed class FrameTimes
{
	// Pipelines are built and buffers grow in the first frames.
	private const int WarmUp = 60;

	private readonly List<double> _frames = new(100_000), _cpu = new(100_000);
	private readonly string _what, _output;
	private long _recorded;
	private int _done, _undrawn;

	/// <param name="app">After its <see cref="RenderPlugin"/>.</param>
	/// <param name="what">What is drawn, such as "1000 sprites".</param>
	/// <param name="imageSize">Of the image that is drawn into, in pixels; null for the window.</param>
	public FrameTimes(App app, string what, Vector2? imageSize)
	{
		_what = what;
		var size = imageSize ?? default;
		if (imageSize is null)
			foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
				size = new(window.Ref.PhysicalSize.Width, window.Ref.PhysicalSize.Height);
		var render = app.GetResource<RenderApp>();
		_output = $"{size.X}x{size.Y} pixels, {render.Device.GraphicsApi}";
		// What comes after this waits for the GPU and the window.
		render.App.AddSystem(() => _recorded = Stopwatch.GetTimestamp())
			.InStage(RenderSteps.Finish).After(FinishSets.Ui).Before(FinishSets.Present).Build();
	}

	/// <summary>Counts the frame that <paramref name="start"/> was the beginning of.</summary>
	public void FrameDone(long start)
	{
		if (++_done <= WarmUp)
			return;
		// No frame is drawn after the GPU was lost.
		if (_recorded < start)
		{
			_undrawn++;
			return;
		}
		_frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
		_cpu.Add(Stopwatch.GetElapsedTime(start, _recorded).TotalMilliseconds);
	}

	public void Print()
	{
		Console.WriteLine(_output);
		if (_undrawn > 0)
			Console.WriteLine($"{_undrawn} frames were not drawn, and are not counted.");
		if (_frames.Count == 0)
		{
			Console.WriteLine($"No numbers: the first {WarmUp} frames are not counted.");
			return;
		}
		Console.WriteLine($"{_what}, {_frames.Count} frames after the first {WarmUp}");
		Print("frame", _frames);
		Print("CPU until the frame is recorded", _cpu);
	}

	private static void Print(string what, List<double> times)
	{
		var average = times.Average();
		times.Sort();
		var slowest = Math.Max(1, times.Count / 100);
		Console.WriteLine($"{what}: average {average:F2} ms ({1000 / average:F0} per second), slowest 1% {times.TakeLast(slowest).Average():F2} ms, worst {times[^1]:F2} ms");
	}
}
