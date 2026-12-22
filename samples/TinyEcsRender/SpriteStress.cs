using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcsRender;

/// <summary>Component: units per second. See <see cref="DriftPlugin"/>.</summary>
struct Drift
{
	public Vector2 Velocity;
}

/// <summary>Moves what has a <see cref="Drift"/>, and turns it round at the edges of an area around the origin.</summary>
sealed class DriftPlugin : IPlugin
{
	public Vector2 Area;

	public void Build(App app)
	{
		var half = Area / 2;
		app.AddSystem((Query<Data<Transform, Drift>> moving, Res<Time> time) =>
		{
			var seconds = time.Value.Frame;
			foreach (var (_, transform, drift) in moving)
			{
				ref var at = ref transform.Ref.Translation;
				ref var velocity = ref drift.Ref.Velocity;
				at.X += velocity.X * seconds;
				at.Y += velocity.Y * seconds;
				if (MathF.Abs(at.X) > half.X)
					velocity.X = MathF.CopySign(velocity.X, -at.X);
				if (MathF.Abs(at.Y) > half.Y)
					velocity.Y = MathF.CopySign(velocity.Y, -at.Y);
			}
		}).InStage(Stage.Update).Build();
	}
}

/// <summary>Many moving sprites, and how long their frames take.</summary>
sealed class SpriteStress : IPlugin
{
	// Pipelines are built and buffers grow in the first frames.
	private const int WarmUp = 60;

	public int Count;
	public RenderTarget Target;
	/// <summary>Where they move, in logical pixels.</summary>
	public Vector2 Size;
	/// <summary>Pixels per logical one of an image as <see cref="Target"/>.</summary>
	public float Scale = 1;

	private readonly List<double> _frames = new(100_000), _cpu = new(100_000);
	private long _recorded;
	private int _done, _undrawn;
	private string _output = "";

	public void Build(App app)
	{
		var area = Size;
		app.AddPlugin(new DriftPlugin { Area = area });
		_output = Describe(app);
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "pepe.png")));
			commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Target = Target }).Insert(new Projection { Scale = 1 / Scale });
			var random = new Random(1);
			for (var i = 0; i < Count; i++)
			{
				commands.Spawn()
					.Insert(new Sprite { Image = pepe, CustomSize = new(16, 16) })
					.Insert(Transform.FromXY((random.NextSingle() - 0.5f) * area.X, (random.NextSingle() - 0.5f) * area.Y))
					.Insert(new Drift { Velocity = new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 400 });
			}
		}).InStage(Stage.Startup).Build();

		// What comes after this waits for the GPU and the window.
		app.GetResource<RenderApp>().App.AddSystem(() => _recorded = Stopwatch.GetTimestamp())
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
		Console.WriteLine($"{Count} sprites, {_frames.Count} frames after the first {WarmUp}");
		Print("frame", _frames);
		Print("CPU until the frame is recorded", _cpu);
	}

	// The size and backend it draws with, and whether the window can do without vertical sync.
	private unsafe string Describe(App app)
	{
		var device = app.GetResource<RenderApp>().Device;
		var size = Size * Scale;
		var vsync = "";
		foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
		{
			if (Target.Image == default)
				size = new(window.Ref.PhysicalSize.Width, window.Ref.PhysicalSize.Height);
			var surface = CreateSurface(device, window.Ref.Handle);
			if (surface.IsNull)
				continue;
			wgpuSurfaceGetCapabilities(surface, Adapter(device), out WGPUSurfaceCapabilities can);
			var modes = new ReadOnlySpan<WGPUPresentMode>(can.presentModes, (int)can.presentModeCount);
			if (!modes.Contains(WGPUPresentMode.Immediate) && !modes.Contains(WGPUPresentMode.Mailbox))
				vsync = ". Vertical sync stays ON, this window has no mode without it: the frame times are those of the display";
			wgpuSurfaceCapabilitiesFreeMembers(can);
			wgpuSurfaceRelease(surface);
		}
		return $"{size.X}x{size.Y} pixels, {Backend(device)}{vsync}";
	}

	// shortcut: internals of the renderer, until RenderDevice tells its backend and the window its present mode.
	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Backend")]
	private static extern ref readonly WGPUBackendType Backend(RenderDevice device);
	[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "Adapter")]
	private static extern ref readonly WGPUAdapter Adapter(RenderDevice device);
	[UnsafeAccessor(UnsafeAccessorKind.Method, Name = "CreateSurface")]
	private static extern WGPUSurface CreateSurface(RenderDevice device, WindowHandle window);

	private static void Print(string what, List<double> times)
	{
		var average = times.Average();
		times.Sort();
		var slowest = Math.Max(1, times.Count / 100);
		Console.WriteLine($"{what}: average {average:F2} ms ({1000 / average:F0} per second), slowest 1% {times.TakeLast(slowest).Average():F2} ms, worst {times[^1]:F2} ms");
	}
}
