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
	private readonly RenderApp _render;
	// Where each step of the running frame ended.
	private readonly List<(string Name, long At)> _marks = new(16);
	// In the order in which the steps first ended.
	private readonly OrderedDictionary<string, List<double>> _steps = [];
	private readonly List<double> _gpu = new(100_000);
	private TextureId _probe;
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
		var render = _render = app.GetResource<RenderApp>();
		_output = $"{size.X}x{size.Y} pixels, {render.Device.GraphicsApi}";
		// What comes after this waits for the GPU and the window.
		render.App.AddSystem(() => _recorded = Stopwatch.GetTimestamp())
			.InStage(RenderSteps.Finish).After(FinishSets.Ui).Before(FinishSets.Present).Build();
	}

	/// <summary>Ends a step of the frame: it took the time since the step before ended, or since the frame began.</summary>
	public void Step(string name) => _marks.Add((name, Stopwatch.GetTimestamp()));

	/// <summary>Makes <paramref name="app"/> end the steps of each frame, between its systems. With <c>TINYECS_SHUFFLE</c> their times are wrong: most ends are placed only by the order in which systems were added.</summary>
	/// <param name="app">After all its plugins: what is added later may run after the end of a step.</param>
	public void AddSteps(App app)
	{
		app.AddSystem(() => Step("update")).InStage(Stage.Update).SingleThreaded().Build();
		app.AddSystem(() => Step("transforms")).InStage(Stage.PostUpdate).SingleThreaded().After(TransformSystems.Propagate).Before(VisibilitySystems.Propagate).Build();
		app.AddSystem(() => Step("visibility")).InStage(Stage.PostUpdate).SingleThreaded().After(VisibilitySystems.Check).Build();
		app.AddSystem(() => Step("extract")).InStage(RenderStages.Extract).SingleThreaded().Build();
		var render = _render.App;
		render.AddSystem(() => Step("assets and views")).InStage(RenderSteps.PrepareViews).SingleThreaded().Build();
		render.AddSystem(() => Step("queue")).InStage(RenderSteps.Queue).SingleThreaded().Build();
		render.AddSystem(() => Step("sort")).InStage(RenderSteps.PhaseSort).SingleThreaded().Build();
		render.AddSystem(() => Step("prepare")).InStage(RenderSteps.Prepare).SingleThreaded().Build();
		render.AddSystem(() => Step("record")).InStage(RenderSteps.Finish).After(FinishSets.Ui).Before(FinishSets.Present).Build();
	}

	/// <summary>Waits until the GPU has done what it was given, by reading a pixel. After <see cref="FrameDone"/>, so that the wait is no part of the frame.</summary>
	public void WaitForGpu()
	{
		var from = Stopwatch.GetTimestamp();
		if (_probe.IsNull)
			_probe = _render.Device.CreateTexture("probe", new(1, 1, TextureFormat.Rgba8Unorm, TextureUsage.Target | TextureUsage.Sampled | TextureUsage.CopySource));
		_render.Device.ReadTexture(_probe, 1, 1);
		if (_done > WarmUp)
			_gpu.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
	}

	/// <summary>Counts the frame that <paramref name="start"/> was the beginning of.</summary>
	public void FrameDone(long start)
	{
		if (++_done <= WarmUp)
		{
			_marks.Clear();
			return;
		}
		// No frame is drawn after the GPU was lost.
		if (_recorded < start)
		{
			_undrawn++;
			_marks.Clear();
			return;
		}
		_frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
		_cpu.Add(Stopwatch.GetElapsedTime(start, _recorded).TotalMilliseconds);
		foreach (var (name, at) in _marks)
		{
			if (!_steps.TryGetValue(name, out var times))
				_steps[name] = times = new(100_000);
			times.Add(Stopwatch.GetElapsedTime(start, at).TotalMilliseconds);
			start = at;
		}
		_marks.Clear();
	}

	/// <param name="output">The console unless given.</param>
	public void Print(TextWriter? output = null)
	{
		output ??= Console.Out;
		output.WriteLine(_output);
		if (_undrawn > 0)
			output.WriteLine($"{_undrawn} frames were not drawn, and are not counted.");
		if (_frames.Count == 0)
		{
			output.WriteLine($"No numbers: the first {WarmUp} frames are not counted.");
			return;
		}
		output.WriteLine($"{_what}, {_frames.Count} frames after the first {WarmUp}");
		Print(output, "frame", _frames);
		Print(output, "CPU until the frame is recorded", _cpu);
		if (_steps.Count > 0)
			output.WriteLine($"steps, median ms: {string.Join("; ", _steps.Select(step => $"{step.Key} {Median(step.Value):F2}"))}");
		if (_gpu.Count > 0)
			output.WriteLine($"GPU after the CPU: median {Median(_gpu):F2} ms");
	}

	private static double Median(List<double> times)
	{
		times.Sort();
		return times[times.Count / 2];
	}

	private static void Print(TextWriter output, string what, List<double> times)
	{
		var average = times.Average();
		times.Sort();
		var slowest = Math.Max(1, times.Count / 100);
		output.WriteLine($"{what}: average {average:F2} ms ({1000 / average:F0} per second), median {times[times.Count / 2]:F2} ms, slowest 1% {times.TakeLast(slowest).Average():F2} ms, worst {times[^1]:F2} ms");
	}
}
