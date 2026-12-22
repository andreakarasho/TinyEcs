using System.Numerics;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

public class ProjectionTests
{
	private static readonly Vector2 Size = new(800, 600);

	private static void AssertNear(Vector2 expected, Vector2? actual, float within = 1e-2f)
		=> Assert.True(actual is { } a && Vector2.Distance(expected, a) < within, $"expected {expected}, got {actual}");

	private static void AssertArea(Vector2 min, Vector2 max, Projection projection)
	{
		var area = projection.Area(Size);
		AssertNear(min, area.Min);
		AssertNear(max, area.Max);
	}

	private static Vector2 SizeOf(ScalingMode mode) => new Projection { ScalingMode = mode }.Area(Size).Size;

	[Fact]
	public void WindowSizeArea()
	{
		AssertArea(new(-400, -300), new(400, 300), new Projection());
		AssertArea(new(-800, -600), new(800, 600), new Projection { Scale = 2 });
		AssertArea(new(0, 0), new(800, 600), new Projection { ViewportOrigin = Vector2.Zero });
	}

	[Fact]
	public void AutoMinCoversAtLeast() => AssertNear(new(320, 240), SizeOf(ScalingMode.AutoMin(320, 180)));

	[Fact]
	public void AutoMaxCoversAtMost() => AssertNear(new(240, 180), SizeOf(ScalingMode.AutoMax(320, 180)));

	// The view is wider than the wanted shape, so the other side decides.
	[Fact]
	public void AutoModesInAWiderView()
	{
		AssertNear(new(240, 180), SizeOf(ScalingMode.AutoMin(100, 180)));
		AssertNear(new(100, 75), SizeOf(ScalingMode.AutoMax(100, 180)));
	}

	[Fact]
	public void FixedVerticalKeepsTheHeight() => AssertNear(new(133.333f, 100), SizeOf(ScalingMode.FixedVertical(100)));

	[Fact]
	public void FixedHorizontalKeepsTheWidth() => AssertNear(new(100, 75), SizeOf(ScalingMode.FixedHorizontal(100)));

	[Fact]
	public void FixedIgnoresAspect() => AssertNear(new(50, 200), SizeOf(ScalingMode.Fixed(50, 200)));

	[Fact]
	public void MatrixMapsTheAreaToClipSpace()
	{
		var projection = new Projection { ViewportOrigin = Vector2.Zero };
		var corner = Vector3.Transform(new Vector3(800, 600, 0), projection.Matrix(Size));
		AssertNear(new(1, 1), new Vector2(corner.X, corner.Y), 1e-4f);
		var origin = Vector3.Transform(Vector3.Zero, projection.Matrix(Size));
		AssertNear(new(-1, -1), new Vector2(origin.X, origin.Y), 1e-4f);
	}

	[Fact]
	public void DepthRange()
	{
		var matrix = new Projection().Matrix(Size);
		float Depth(float z) => Vector3.Transform(new Vector3(0, 0, z), matrix).Z;

		Assert.InRange(Depth(1000), 0, 1);
		Assert.InRange(Depth(-1000), 0, 1);
		Assert.True(Depth(1000) > Depth(1));
		Assert.True(Depth(1) > Depth(0));
		Assert.True(Depth(0) > Depth(-1000));
	}

	[Fact]
	public void OrthographicDepthIsOneAtNear()
	{
		var matrix = new Projection { Near = -1000, Far = 1000 }.Matrix(Size);
		Assert.Equal(1, Vector3.Transform(new Vector3(0, 0, 1000), matrix).Z);
		Assert.Equal(0, Vector3.Transform(new Vector3(0, 0, -1000), matrix).Z);
	}

	[Fact]
	public void PerspectiveDepth()
	{
		var matrix = Projection.Perspective(near: 0.1f).Matrix(Size);
		float Depth(float z)
		{
			var clip = Vector4.Transform(new Vector3(0, 0, z), matrix);
			return clip.Z / clip.W;
		}
		Assert.Equal(1, Depth(-0.1f), 1e-6f);
		Assert.Equal(0.1f, Depth(-1), 1e-6f);
		Assert.True(Depth(-1e6f) is > 0 and < 1e-6f);
	}

	[Fact]
	public void PerspectiveFov()
	{
		var matrix = Projection.Perspective(MathF.PI / 2).Matrix(new(200, 100));
		var top = Vector4.Transform(new Vector3(0, 1, -1), matrix);
		Assert.Equal(1, top.Y / top.W, 1e-5f);
		var right = Vector4.Transform(new Vector3(2, 0, -1), matrix);
		Assert.Equal(1, right.X / right.W, 1e-5f);
	}

	[Fact]
	public void StageOneProjectionUnchanged()
	{
		var projection = new Projection();
		Assert.Equal(ProjectionKind.Orthographic, projection.Kind);
		Assert.Equal((-1000, 1000, 1), (projection.Near, projection.Far, projection.Scale));
		Assert.Equal(new Vector2(0.5f), projection.ViewportOrigin);
	}

	[Fact]
	public void WorldToViewportStillCutsDepth()
	{
		var camera = UpdatedCamera(new Transform(), out var global);
		Assert.NotNull(camera.WorldToViewport(global, new(0, 0, 999)));
		Assert.NotNull(camera.WorldToViewport(global, new(0, 0, -999)));
		Assert.Null(camera.WorldToViewport(global, new(0, 0, 1001)));
		Assert.Null(camera.WorldToViewport(global, new(0, 0, -1001)));
	}

	// Only a tilted camera shows at which depth the point is taken: it stays the near plane.
	[Fact]
	public void ViewportToWorld2DOfATiltedCameraStartsAtTheNearPlane()
	{
		var camera = UpdatedCamera(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 6) }, out var global);
		AssertNear(new(500, 0), camera.ViewportToWorld2D(global, Size / 2));
	}

	private static Camera UpdatedCamera(Transform transform, out GlobalTransform global, Viewport? viewport = null, float scale = 1)
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new CameraPlugin());
		var world = app.GetWorld();
		world.Entity().Set(new Window { LogicalSize = Size, ScaleFactor = scale }).Set(new PrimaryWindow());
		var camera = world.Entity().Set(new Camera { Viewport = viewport }).Set(new Camera2d()).Set(transform).ID;
		app.Update();
		global = world.Get<GlobalTransform>(camera);
		return world.Get<Camera>(camera);
	}

	[Fact]
	public void RoundTrip()
	{
		var camera = UpdatedCamera(new Transform
		{
			Translation = new(50, 20, 0),
			Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 6),
		}, out var global);

		foreach (var point in new Vector2[] { new(0, 0), new(50, 20), new(-120, 75), new(300, -200) })
			AssertNear(point, camera.ViewportToWorld2D(global, camera.WorldToViewport(global, new Vector3(point, 5))!.Value));
		AssertNear(Size / 2, camera.WorldToViewport(global, new(50, 20, 0)));
	}

	[Fact]
	public void ViewportStartsAtTheTopLeft()
	{
		var camera = UpdatedCamera(Transform.FromXY(50, 20), out var global);
		AssertNear(new(-350, 320), camera.ViewportToWorld2D(global, Vector2.Zero));
		AssertNear(new(450, -280), camera.ViewportToWorld2D(global, Size));
		AssertNear(Vector2.Zero, camera.WorldToViewport(global, new(-350, 320, 0)));
	}

	// Both are positions in the window, as the cursor's.
	[Fact]
	public void ConversionsCountTheViewportsOffset()
	{
		var viewport = new Viewport { X = 200, Y = 100, Width = 400, Height = 200 };
		var camera = UpdatedCamera(Transform.FromXY(50, 20), out var global, viewport, 2);

		// 200x100 logical pixels, from (100, 50).
		AssertNear(new(200, 100), camera.WorldToViewport(global, new(50, 20, 0)));
		AssertNear(new(100, 50), camera.WorldToViewport(global, new(-50, 70, 0)));
		AssertNear(new(50, 20), camera.ViewportToWorld2D(global, new(200, 100)));
		AssertNear(new(-50, 70), camera.ViewportToWorld2D(global, new(100, 50)));
	}

	[Fact]
	public void NoConversionWhenItCannotBeComputed()
	{
		var never = new Camera();
		Assert.Null(never.WorldToViewport(new GlobalTransform(), Vector3.Zero));
		Assert.Null(never.ViewportToWorld2D(new GlobalTransform(), Vector2.Zero));

		var camera = UpdatedCamera(new Transform(), out var global);
		Assert.Null(camera.WorldToViewport(default, Vector3.Zero));
		Assert.Null(camera.WorldToViewport(global, new(0, 0, 1500)));
	}
}
