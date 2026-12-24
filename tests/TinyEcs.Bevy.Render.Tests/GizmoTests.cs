using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What gizmos collect, without a GPU.</summary>
public class GizmoShapeTests
{
	private struct Mine
	{
		public int Setting;
	}

	private readonly App _app = new(ThreadingMode.Multi);
	private readonly GizmoConfigStore _store = new();

	public GizmoShapeTests() => _app.AddResource(_store);

	/// <summary>What a system draws in a frame.</summary>
	private GizmoLine[] Of(Action<Gizmos> draw)
	{
		_app.AddSystem((Gizmos gizmos) => draw(gizmos)).InStage(Stage.Update).Build();
		_app.Update();
		return Take();
	}

	private GizmoLine[] Take()
	{
		var written = _store.TakeWritten();
		GizmoLine[] all = [.. written.SelectMany(lines => lines.Items)];
		foreach (var lines in written)
			lines.Items.Clear();
		written.Clear();
		return all;
	}

	private static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} is not {actual}");

	private static void Same(ReadOnlySpan<(Vector3, Vector3)> expected, GizmoLine[] actual)
	{
		Assert.Equal(expected.Length, actual.Length);
		foreach (var (a, b) in expected)
			Assert.Contains(actual, line => Vector3.Distance(line.Start, a) + Vector3.Distance(line.End, b) < 1e-4f || Vector3.Distance(line.Start, b) + Vector3.Distance(line.End, a) < 1e-4f);
	}

	private static readonly Quaternion s_quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);

	[Fact]
	public void LinesHaveLinearColors()
	{
		var lines = Of(gizmos =>
		{
			gizmos.Line(new(1, 2, 3), new(4, 5, 6), Color.Srgb(0.5f, 0, 1, 0.5f));
			gizmos.Line2d(new(1, 2), new(3, 4), Color.White);
		});
		Assert.Equal((new Vector3(1, 2, 3), new Vector3(4, 5, 6), Color.Srgb(0.5f, 0, 1, 0.5f).ToLinear()), (lines[0].Start, lines[0].End, lines[0].Color));
		Assert.Equal((new Vector3(1, 2, 0), new Vector3(3, 4, 0)), (lines[1].Start, lines[1].End));
	}

	[Fact]
	public void Rectangles() => Same([(new(0, 0, 5), new(4, 0, 5)), (new(4, 0, 5), new(4, 2, 5)), (new(4, 2, 5), new(0, 2, 5)), (new(0, 2, 5), new(0, 0, 5))],
		Of(gizmos => gizmos.Rect(new(2, 1, 5), Quaternion.Identity, new(4, 2), Color.White)));

	[Fact]
	public void TurnedRectangle2d() => Same([(new(0, -1, 0), new(0, 3, 0)), (new(2, -1, 0), new(2, 3, 0)), (new(0, -1, 0), new(2, -1, 0)), (new(0, 3, 0), new(2, 3, 0))],
		Of(gizmos => gizmos.Rect2d(new(1, 1), MathF.PI / 2, new(4, 2), Color.White)));

	[Fact]
	public void CirclesAreClosed()
	{
		var lines = Of(gizmos => gizmos.Circle(new(1, 2, 3), s_quarter, 2, Color.White));
		Assert.Equal(32, lines.Length);
		for (var i = 0; i < 32; i++)
		{
			Near(lines[i].End, lines[(i + 1) % 32].Start);
			Assert.Equal(2, Vector3.Distance(lines[i].Start, new(1, 2, 3)), 1e-4f);
			Assert.Equal(2, lines[i].Start.Y, 1e-4f); // the plane of X and Z
		}
	}

	[Theory]
	[InlineData(4, 4)]
	[InlineData(0, 0)]
	[InlineData(-3, 0)]
	public void ResolutionIsTheNumberOfLines(int resolution, int lines) => Assert.Equal(lines, Of(gizmos => gizmos.Circle2d(default, 1, Color.White, resolution)).Length);

	[Fact]
	public void ArcsBeginWhereBevysDo()
	{
		var lines = Of(gizmos =>
		{
			gizmos.Arc2d(new(1, 0), 0, MathF.PI / 2, 2, Color.White);
			gizmos.Arc2d(default, MathF.PI / 2, -MathF.PI, 1, Color.White);
			gizmos.Arc3d(new(0, 1, 0), Quaternion.Identity, MathF.PI / 2, 2, Color.White);
		});
		Assert.Equal(8 + 16 + 8, lines.Length);
		Near(new(1, 2, 0), lines[0].Start); // the top, and to the left from there
		Near(new(-1, 0, 0), lines[7].End);
		Near(new(-1, 0, 0), lines[8].Start); // turned to the left; clockwise over the top
		Near(new(0, 1, 0), lines[15].End);
		Near(new(1, 0, 0), lines[23].End);
		Near(new(2, 1, 0), lines[24].Start);
		Near(new(0, 1, -2), lines[31].End);
	}

	[Theory]
	[InlineData(100f, 32)]
	[InlineData(float.PositiveInfinity, 32)]
	[InlineData(float.NaN, 0)]
	[InlineData(0f, 0)]
	public void ArcGoesAroundOnceAtMost(float angle, int lines) => Assert.Equal(lines, Of(gizmos => gizmos.Arc2d(default, 0, angle, 1, Color.White)).Length);

	[Fact]
	public void SphereIsThreeCircles()
	{
		var lines = Of(gizmos => gizmos.Sphere(new(1, 1, 1), 3, Color.White));
		Assert.Equal(96, lines.Length);
		Assert.All(lines, line => Assert.Equal(3, Vector3.Distance(line.Start, Vector3.One), 1e-4f));
		foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
			Assert.Equal(32, lines.Count(line => MathF.Abs(Vector3.Dot(line.Start - Vector3.One, axis)) + MathF.Abs(Vector3.Dot(line.End - Vector3.One, axis)) < 1e-4f));
	}

	[Fact]
	public void CubeHasItsEdges()
	{
		var transform = new Transform { Translation = new(5, 0, 0), Rotation = s_quarter, Scale = new(2, 4, 6) };
		var lines = Of(gizmos => gizmos.Cube(transform, Color.White));
		Assert.Equal(12, lines.Length);
		Matrix4x4.Invert(transform.ToMatrix(), out var back);
		Assert.All(lines, line =>
		{
			var (a, b) = (Vector3.Transform(line.Start, back), Vector3.Transform(line.End, back));
			Near(new(0.5f), Vector3.Abs(a));
			Near(new(0.5f), Vector3.Abs(b));
			Assert.Equal(1, Vector3.Distance(a, b), 1e-4f);
		});
		Assert.Equal(12, lines.Select(line => Vector3.Round((line.Start + line.End) * 10)).Distinct().Count());
	}

	[Fact]
	public void GridHasOnlyInnerLinesUnlessAsked()
	{
		var lines = Of(gizmos => gizmos.Grid2d(new(1, 0), 0, 3, 2, new(10, 5), Color.White));
		Same([(new(-4, -5, 0), new(-4, 5, 0)), (new(6, -5, 0), new(6, 5, 0)), (new(-14, 0, 0), new(16, 0, 0))], lines);
	}

	[Fact]
	public void GridWithEdges()
	{
		var lines = Of(gizmos =>
		{
			gizmos.Grid(default, s_quarter, 3, 2, Vector2.One, Color.White, outerEdges: true);
			gizmos.Grid(default, s_quarter, 0, 2, Vector2.One, Color.White, outerEdges: true);
			gizmos.Grid(default, s_quarter, 2, -2, Vector2.One, Color.White);
		});
		Assert.Equal(4 + 3, lines.Length);
		Assert.All(lines, line => Assert.Equal(0, line.Start.Y, 1e-4f));
	}

	public static TheoryData<float, float, float> Directions => new() { { 10, 0, 0 }, { 0, 10, 0 }, { 0, 0, -10 }, { 6, 0, 8 } };

	[Theory]
	[MemberData(nameof(Directions))]
	public void ArrowHasFourTips(float x, float y, float z)
	{
		var end = new Vector3(x, y, z);
		var lines = Of(gizmos => gizmos.Arrow(default, end, Color.White));
		Assert.Equal(5, lines.Length);
		Assert.Equal(end, lines[0].End);
		var back = Vector3.Zero;
		foreach (var tip in lines[1..])
		{
			Assert.Equal(end, tip.Start);
			Assert.Equal(1, Vector3.Distance(tip.Start, tip.End), 1e-4f);
			Assert.Equal(MathF.Sqrt(0.5f), Vector3.Dot(tip.Start - tip.End, end / 10), 1e-4f);
			back += tip.End - tip.Start;
		}
		Near(-end / 10 * 4 * MathF.Sqrt(0.5f), back); // all around it
	}

	[Fact]
	public void Arrow2dHasTwoTips() => Same([(default, new(10, 0, 0)), (new(10, 0, 0), new(10 - 0.70711f, 0.70711f, 0)), (new(10, 0, 0), new(10 - 0.70711f, -0.70711f, 0))],
		Of(gizmos => gizmos.Arrow2d(default, new(10, 0), Color.White)));

	// No direction: the line alone, which shows nothing.
	[Fact]
	public void ArrowOfNoLength() => Assert.Single(Of(gizmos => gizmos.Arrow(Vector3.One, Vector3.One, Color.White)));

	[Fact]
	public void AxesFollowTheTransform()
	{
		var lines = Of(gizmos => gizmos.Axes(new Transform { Translation = new(1, 1, 1), Rotation = s_quarter, Scale = new(1, 2, 3) }, 10));
		Assert.Equal(15, lines.Length);
		Near(new(11, 1, 1), lines[0].End);
		Near(new(1, 1, 21), lines[5].End);
		Near(new(1, -29, 1), lines[10].End);
		Assert.Equal((new Vector4(1, 0, 0, 1), new Vector4(0, 1, 0, 1), new Vector4(0, 0, 1, 1)), (lines[0].Color, lines[5].Color, lines[10].Color));
	}

	[Fact]
	public void Axes2dFollowTheTransform()
	{
		var lines = Of(gizmos => gizmos.Axes2d(new Transform { Translation = new(1, 1, 7), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) }, 10));
		Assert.Equal(6, lines.Length);
		Near(new(1, 11, 0), lines[0].End);
		Near(new(-9, 1, 0), lines[3].End);
	}

	[Theory]
	[InlineData(float.NaN)]
	[InlineData(float.PositiveInfinity)]
	[InlineData(float.NegativeInfinity)]
	public void WhatIsNowhereIsLeftOut(float x) => Assert.Single(Of(gizmos =>
	{
		gizmos.Line(new(x, 0, 0), default, Color.White);
		gizmos.Line(default, new(0, 0, x), Color.White);
		gizmos.Sphere(new(x, 0, 0), 1, Color.White);
		gizmos.Circle2d(default, x, Color.White);
		gizmos.Arrow(default, new(0, x, 0), Color.White);
		gizmos.Grid2d(default, 0, 2, 2, new(x, 1), Color.White);
		gizmos.Line2d(default, Vector2.One, Color.White);
	}));

	[Fact]
	public void SystemsDrawAtOnceAndInTheirOrder()
	{
		const int systems = 24, each = 500;
		for (var i = 0; i < systems; i++)
		{
			var number = i;
			_app.AddSystem((Gizmos gizmos) =>
			{
				for (var j = 0; j < each; j++)
					gizmos.Line(new(number, j, 0), default, Color.White);
			}).InStage(Stage.Update).Build();
		}
		for (var frame = 0; frame < 50; frame++)
		{
			_app.Update();
			var lines = Take();
			Assert.Equal(systems * each, lines.Length);
			for (var i = 0; i < lines.Length; i++)
				Assert.Equal(new(i / each, i % each, 0), lines[i].Start);
		}
	}

	[Fact]
	public void OnlyWhoChangesTheSettingsIsInTheWay()
	{
		_app.AddSystem((Gizmos gizmos) => { }).InStage(Stage.Update).Label("one").Build();
		_app.AddSystem((Gizmos<Mine> gizmos) => { }).InStage(Stage.Update).Label("two").Build();
		Assert.Empty(_app.FindAmbiguities());
		_app.AddSystem((ResMut<GizmoConfigStore> store) => { }).InStage(Stage.Update).Label("three").Build();
		Assert.Equal(2, _app.FindAmbiguities().Count);
	}

	[Fact]
	public void GroupsHaveSettingsOfTheirOwn()
	{
		Assert.Equal((true, 2f, 0f, 1u), (_store.Config<Mine>().Enabled, _store.Config<Mine>().Line.Width, _store.Config<Mine>().DepthBias, _store.Config<Mine>().RenderLayers.Mask));
		Assert.NotSame(_store.Config<Mine>(), _store.Config<DefaultGizmoConfigGroup>());
		_store.Group<Mine>().Setting = 3;
		Assert.Equal(3, _store.Group<Mine>().Setting);

		_store.Config<Mine>().Enabled = false;
		_app.AddSystem((Gizmos<Mine> gizmos) => gizmos.Line(default, new(2, 0, 0), Color.White)).InStage(Stage.Update).Build();
		Assert.Equal(1, Assert.Single(Of(gizmos => gizmos.Line(default, new(1, 0, 0), Color.White))).End.X);
		_store.Config<Mine>().Enabled = true;
		_app.Update();
		Assert.Equal(2, Take().Length);
		_store.Enabled = false;
		_app.Update();
		Assert.Empty(Take());
	}

	// As a scene that is loaded anew may do.
	[Fact]
	public void AnotherStoreTakesOver()
	{
		Of(gizmos => gizmos.Line(default, new(1, 0, 0), Color.White));
		_app.Update(); // lines that nobody takes
		var other = new GizmoConfigStore();
		_app.AddResource(other);
		_app.Update();
		Assert.Single(Assert.Single(other.TakeWritten()).Items);
	}

	[Fact]
	public void ObserversDrawToo()
	{
		_app.AddObserver<OnSpawn, Gizmos>((_, gizmos) => gizmos.Line(default, Vector3.One, Color.White));
		_app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Observe<OnInsert<Mine>, Gizmos>((_, gizmos) => gizmos.Line(default, Vector3.One, Color.White)).Insert(new Mine());
		}).InStage(Stage.Startup).Build();
		_app.Update();
		Assert.Equal(2, Take().Length);
	}

	[Fact]
	public void SystemThatRunsTwiceDrawsTwice()
	{
		var step = Stage.Custom("step");
		_app.AddSchedule(step);
		_app.AddSystem((Gizmos gizmos) => gizmos.Line(default, Vector3.One, Color.White)).InStage(step).Build();
		_app.RunSchedule(step);
		_app.RunSchedule(step);
		Assert.Equal(2, Take().Length);
	}
}

/// <summary>Gizmos on the GPU: 64x64, no MSAA, so that a line covers whole pixels.</summary>
public class GizmoDrawTests : IDisposable
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), White = (255, 255, 255, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255);

	private RenderHarness _h = new(plugins: app => app.AddPlugin(new PbrPlugin()));

	public GizmoDrawTests() => _h.App.GetWorld().Entity(_h.Camera).Set(Msaa.Off);

	public void Dispose() => _h.Dispose();

	private GizmoConfigStore Store => _h.App.GetResource<GizmoConfigStore>();
	private GizmoConfig Config => Store.Config<DefaultGizmoConfigGroup>();

	private void Draw(Action<Gizmos> draw) => _h.App.AddSystem((Gizmos gizmos) => draw(gizmos)).InStage(Stage.Update).Build();

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private int Lit() => Enumerable.Range(0, 64 * 64).Count(i => _h.Pixel(i % 64, i / 64) != Black);

	/// <summary>In the place of the 2D camera, at the origin, looking along -Z, 90 degrees wide.</summary>
	private EntityView Camera3d(Msaa msaa = Msaa.Off)
	{
		_h.App.GetWorld().Delete(_h.Camera);
		return _h.App.GetWorld().Entity().Set(new Transform()).Set(new Camera3d()).Set(msaa).Set(Projection.Perspective() with { Fov = MathF.PI / 2 }).Set(Tonemapping.None)
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = _h.Target } });
	}

	/// <summary>A wall across the view.</summary>
	private void Wall(float distance) => _h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, -distance))
		.Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(100, 100)) })
		.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColor = Color.Green, Unlit = true }) });

	[GpuTheory]
	[InlineData(1f, 1)]
	[InlineData(2f, 2)]
	[InlineData(5f, 5)]
	public void WidthIsInPixels(float width, int pixels)
	{
		Config.Line.Width = width;
		// Through the middle of pixels when it is odd.
		var y = pixels % 2 / 2f;
		Draw(gizmos => gizmos.Line2d(new(-10, y), new(10, y), Color.Red));
		Frame();
		Assert.Equal(20 * pixels, Lit());
		Assert.Equal(Red, _h.Pixel(32, 31));
		// Whatever the camera shows.
		_h.Get<Projection>(_h.Camera).Scale = 0.5f;
		Frame();
		Assert.InRange(Lit(), 40 * pixels, 40 * (pixels + 1));
	}

	[GpuFact]
	public void ThinLineIsFaint()
	{
		Config.Line.Width = 0.5f;
		Draw(gizmos => gizmos.Line2d(new(-10, 0.5f), new(10, 0.5f), Color.White));
		Frame();
		Assert.Equal(20, Lit());
		Assert.InRange(_h.Pixel(32, 31).R, 186, 190); // half the light
	}

	[GpuTheory]
	[InlineData(0f)]
	[InlineData(-1f)]
	[InlineData(float.NaN)]
	public void LineWithoutAWidth(float width)
	{
		Config.Line.Width = width;
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.White));
		Frame();
		Assert.Equal(0, Lit());
	}

	[GpuFact]
	public void InfiniteWidthIsNoError()
	{
		Config.Line.Width = float.PositiveInfinity;
		Draw(gizmos => gizmos.Line2d(new(-32, 0), new(32, 0), Color.White));
		Frame();
		Assert.Equal(64 * 64, Lit());
	}

	[GpuFact]
	public void LinesAreForOneFrame()
	{
		var draws = true;
		Draw(gizmos =>
		{
			if (draws)
				gizmos.Line2d(new(-10, 0), new(10, 0), Color.White);
		});
		Frame();
		Assert.Equal(40, Lit());
		draws = false;
		Frame();
		Assert.Equal(0, Lit());
	}

	[GpuFact]
	public void PointShowsNothing()
	{
		Draw(gizmos => gizmos.Line2d(Vector2.One, Vector2.One, Color.White));
		Frame();
		Assert.Equal(0, Lit());
	}

	[GpuFact]
	public void In2dTheyLieOverAll()
	{
		foreach (var alphaMode in new[] { SpriteAlphaMode.Blend, SpriteAlphaMode.Opaque })
			_h.Spawn(Sprite.FromColor(Color.Green, new(60, 60)) with { AlphaMode = alphaMode }, Transform.FromXYZ(0, 0, 900));
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.Red));
		Frame();
		Assert.Equal((Red, Green), (_h.Pixel(32, 32), _h.Pixel(32, 40)));
	}

	[GpuFact]
	public void In3dWhatIsInFrontHidesThem()
	{
		Camera3d();
		Wall(5);
		Draw(gizmos =>
		{
			gizmos.Line(new(-1, 1, -4), new(1, 1, -4), Color.Red); // before the wall
			gizmos.Line(new(-2, -3, -6), new(2, -3, -6), Color.Red); // behind it
		});
		Frame();
		int[] Rows() => [.. Enumerable.Range(0, 64).Where(y => _h.Pixel(32, y) == Red)];
		Assert.Equal([23, 24], Rows());
		Config.DepthBias = -1;
		Frame();
		Assert.Equal([23, 24, 47, 48], Rows());
		// By a part: enough for what is only just behind it.
		Config.DepthBias = -0.1f;
		Frame();
		Assert.Equal([23, 24, 47, 48], Rows());
		Config.DepthBias = 0.5f;
		Frame();
		Assert.Empty(Rows());
		Config.DepthBias = 0;
		Frame();
		Assert.Equal([23, 24], Rows());
	}

	// A line that begins behind the camera shows just what is before it.
	[GpuTheory]
	[InlineData(0f)]
	[InlineData(-1f)]
	[InlineData(-0.5f)]
	public void LinesAreCutAtTheNearPlane(float bias)
	{
		Config.DepthBias = bias;
		Camera3d();
		var (start, end) = (new Vector3(-3, -1, 7), new Vector3(1, 1.5f, -10));
		var cuts = false;
		var turned = false;
		Draw(gizmos =>
		{
			var from = cuts ? Vector3.Lerp(start, end, (7 + 0.1001f) / 17) : start;
			gizmos.Line(turned ? end : from, turned ? from : end, Color.White);
		});
		Frame();
		var picture = Picture();
		Assert.InRange(Lit(), 30, 200);
		turned = true;
		Frame();
		Assert.InRange(Differences(picture), 0, 4);
		cuts = true;
		Frame();
		Assert.InRange(Differences(picture), 0, 4);
	}

	[GpuTheory]
	[InlineData(0f)]
	[InlineData(-1f)]
	public void CutAlsoWithoutAPerspective(float bias)
	{
		Config.DepthBias = bias;
		Camera3d().Set(new Projection { Near = 0, Far = 10 });
		var end = new Vector3(20, 0, -10);
		Draw(gizmos => gizmos.Line(new(-20, 0, 10), end, Color.White));
		Frame();
		Assert.InRange(Lit(), 38, 42); // from the middle to the right
		Assert.Equal((Black, White), (_h.Pixel(20, 32), _h.Pixel(44, 32)));
	}

	// Through the camera, as to the horizon of a large world: what is seen of it does not depend on how long it is.
	[GpuFact]
	public void VeryLongLinesAreWhereTheyAre()
	{
		Camera3d();
		Config.DepthBias = -1;
		(float Behind, float Before) length = (100, 1e5f);
		Draw(gizmos => gizmos.Line(new(0.5f, -1, length.Behind), new(0.5f, -1, -length.Before), Color.White));
		Frame();
		var picture = Picture();
		Assert.True(Lit() > 30);
		for (var i = 0; i < 40; i++)
		{
			length = (1e6f + i * 733_333, 1e7f - i * 111_111);
			Frame();
			Assert.InRange(Differences(picture), 0, 6);
		}
	}

	private (int, int, int, int)[] Picture() => [.. Enumerable.Range(0, 64 * 64).Select(i => _h.Pixel(i % 64, i / 64))];
	private int Differences((int, int, int, int)[] other) => Picture().Zip(other).Count(pair => pair.First != pair.Second);

	[GpuFact]
	public void WhatIsBehindTheCameraIsNotShown()
	{
		Camera3d();
		Config.DepthBias = -1;
		Draw(gizmos =>
		{
			gizmos.Line(new(-3, 1, 5), new(3, -1, 2), Color.White);
			gizmos.Line(new(0, 0, 0), new(1, 1, 0), Color.White); // where the camera is
			gizmos.Line(new(0, 0, 3), new(0, 0, -3), Color.White); // through it: a point
		});
		Frame();
		Assert.Equal(0, Lit());
	}

	[GpuFact]
	public void OnlyCamerasOfItsLayersShowThem()
	{
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.White));
		Config.RenderLayers = RenderLayers.Layer(3);
		Frame();
		Assert.Equal(0, Lit());
		_h.App.GetWorld().Entity(_h.Camera).Set(new RenderLayers { Mask = 8 });
		Frame();
		Assert.Equal(40, Lit());
	}

	[GpuFact]
	public void AllCanBeTurnedOff()
	{
		_h.App.AddSystem((ResMut<GizmoConfigStore> store) => store.Value.Enabled = false).InStage(Stage.Last).Build(); // after they were drawn
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.White));
		Frame();
		Assert.Equal(0, Lit());
		Frame();
		Assert.Equal(0, Lit());
	}

	[GpuFact]
	public void CamerasOfBothKindsShowThem()
	{
		var world = _h.App.GetWorld();
		_h.Get<Camera>(_h.Camera).Viewport = new() { Width = 32, Height = 64 };
		world.Entity().Set(Transform.FromXYZ(0, 0, 32)).Set(new Camera3d()).Set(Msaa.Off).Set(Projection.Perspective() with { Fov = MathF.PI / 2 }).Set(Tonemapping.None)
			.Set(new Camera { Order = 1, ClearColor = ClearColorConfig.Custom(Color.Black), Viewport = new() { X = 32, Width = 32, Height = 64 }, Target = new() { Image = _h.Target } });
		Draw(gizmos => gizmos.Line2d(new(-8, 0), new(8, 0), Color.White));
		Frame();
		Assert.Equal((White, White, Black), (_h.Pixel(16, 32), _h.Pixel(48, 32), _h.Pixel(32, 32)));
		Assert.Equal(2 * 16 * 2, Lit());
	}

	[GpuFact]
	public void GroupsLookAsTheySay()
	{
		_h.App.AddSystem((Gizmos<Own> gizmos) => gizmos.Line2d(new(-10, 10), new(10, 10), Color.Red)).InStage(Stage.Update).Build();
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.White));
		Store.Config<Own>().Line.Width = 4;
		Frame();
		int Rows(int from) => Enumerable.Range(from, 15).Count(y => _h.Pixel(32, y) != Black);
		Assert.Equal((4, 2), (Rows(12), Rows(27)));
	}

	private struct Own;

	[GpuFact]
	public void LaterSystemsDrawOver()
	{
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.Red));
		_h.App.AddSystem((Gizmos<Own> gizmos) => gizmos.Line2d(new(-10, 0), new(10, 0), Color.Green)).InStage(Stage.Update).Build();
		Frame();
		Assert.Equal(Green, _h.Pixel(32, 32));
		Draw(gizmos => gizmos.Line2d(new(-10, 0), new(10, 0), Color.White));
		Frame();
		Assert.Equal(White, _h.Pixel(32, 32));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void EffectsComeAfterThem(bool hasAll)
	{
		var camera = Camera3d().Set(new TemporalAntiAliasing());
		if (hasAll)
			camera.Set(new Bloom { Intensity = 0.5f }).Set(new Fxaa()).Set(new MotionBlur()).Set(new DepthOfField()).Set(new ScreenSpaceAmbientOcclusion());
		Wall(5);
		Draw(gizmos => gizmos.Line(new(-1, 0, -4), new(1, 0, -4), Color.Red));
		for (var i = 0; i < 20; i++)
			Frame();
		var (r, g, _, _) = _h.Pixel(32, 32);
		Assert.True(r > 100 && r > g, $"{(r, g)}");
	}

	[GpuFact]
	public void MsaaSmoothsThem()
	{
		_h.App.GetWorld().Entity(_h.Camera).Set(Msaa.Sample4);
		Draw(gizmos => gizmos.Line2d(new(-20, -3), new(20, 4), Color.White));
		Frame();
		Assert.True(Enumerable.Range(0, 64 * 64).Count(i => _h.Pixel(i % 64, i / 64).R is > 20 and < 235) > 20);
	}

	[GpuFact]
	public void BoxesOfEverything2d()
	{
		_h.Spawn(Sprite.FromColor(Color.Blue, new(20, 10)), Transform.FromXY(4, 0));
		_h.Spawn(Sprite.FromColor(Color.Blue, new(4, 4)), Transform.FromXY(-24, 0));
		Frame();
		var before = Lit();
		ref var group = ref Store.Group<AabbGizmoConfigGroup>();
		(group.DrawAll, group.DefaultColor) = (true, Color.White);
		Frame();
		Assert.Equal((White, White, (0, 0, 255, 255)), (_h.Pixel(26, 32), _h.Pixel(46, 32), _h.Pixel(36, 32)));
		Assert.True(Lit() > before);
		// Each its own colour.
		group.DefaultColor = null;
		Frame();
		var (one, other) = (_h.Pixel(26, 32), _h.Pixel(6, 32));
		Assert.NotEqual(one, other);
		Assert.All([one, other], color => Assert.NotEqual((0, 0, 255, 255), color));
	}

	[GpuFact]
	public void BoxesOfEverything3d()
	{
		Camera3d();
		var world = _h.App.GetWorld();
		void Cube(Vector3 at) => world.Entity().Set(new Transform { Translation = at, Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f) })
			.Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) });
		Cube(new(0, 0, -3));
		world.Entity().Set(new Transform()).Set(new Visibility()).Set(Aabb.Everywhere);
		// Of another kind of camera: it has no box here.
		_h.Spawn(Sprite.FromColor(Color.Blue, new(1, 1)), Transform.FromXYZ(0, 0, -2));
		Store.Group<AabbGizmoConfigGroup>().DrawAll = true;
		Store.Config<AabbGizmoConfigGroup>().Line.Width = 1;
		Frame();
		var lines = _h.Render.App.GetResource<ExtractedGizmos>();
		Assert.Equal([(GizmoCameras.Only3d, 12)], lines.Runs.Select(run => (run.Cameras, run.Count)));
		Assert.InRange(Lit(), 60, 250);
		// None when it is not seen.
		Cube(new(0, 0, 30));
		Frame();
		Assert.Equal(12, lines.Lines.Count);
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		_h.Dispose();
		_h = new(plugins: app => app.AddPlugin(new PbrPlugin()), executor: new ThreadedSystemExecutor(4));
		_h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, 32)).Set(new Camera3d()).Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = _h.Target } });
		for (var i = 0; i < 8; i++)
			_h.Spawn(Sprite.FromColor(Color.Blue, new(4, 4)), Transform.FromXY(i * 5 - 20, 0));
		Store.Group<AabbGizmoConfigGroup>().DrawAll = true;
		var frame = 0;
		_h.App.AddSystem(() => { frame++; }).InStage(Stage.First).Build();
		for (var i = 0; i < 6; i++)
		{
			var number = i;
			_h.App.AddSystem((Gizmos gizmos, Gizmos<Own> own) =>
			{
				// Another number of them in each frame.
				for (var j = 0; j < 20 + (frame + number) % 10; j++)
					gizmos.Line2d(new(-j, number), new(j, -number), Color.White);
				own.Sphere(default, number, Color.Red);
				own.Axes(new Transform(), 10);
				own.Cube(new Transform(), Color.Green);
				own.Grid2d(default, frame, 5, 5, Vector2.One, Color.White);
			}).InStage(Stage.Update).Build();
		}
		for (var i = 0; i < 60; i++)
			Frame();
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
		Assert.Empty(_h.Errors);
	}
}
