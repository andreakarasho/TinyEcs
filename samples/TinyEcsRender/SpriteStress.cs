using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;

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

	private readonly List<double> _frames = new(100_000), _cpu = new(100_000);
	private long _recorded;
	private int _done;

	public void Build(App app)
	{
		var area = new Vector2(1280, 720);
		app.AddPlugin(new DriftPlugin { Area = area });
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "pepe.png")));
			commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Target = Target });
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
		_frames.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
		_cpu.Add(Stopwatch.GetElapsedTime(start, _recorded).TotalMilliseconds);
	}

	public void Print()
	{
		if (_frames.Count == 0)
		{
			Console.WriteLine($"No numbers: the first {WarmUp} frames are not counted.");
			return;
		}
		Console.WriteLine($"{Count} sprites, {_frames.Count} frames after the first {WarmUp}");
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
