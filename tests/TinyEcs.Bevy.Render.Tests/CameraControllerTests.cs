using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What the keys and the mouse do with a <see cref="FreeCamera"/> and a <see cref="PanCamera"/>.</summary>
public sealed class CameraControllerTests
{
	private const float Step = 0.1f;

	private readonly App _app = new App(new World(), ThreadingMode.Single).AddPlugin(new CameraPlugin()).AddPlugin(new TransformPlugin())
		.AddPlugin(new FreeCameraPlugin()).AddPlugin(new PanCameraPlugin());
	private readonly ulong _window;
	private Vector2 _mouse;

	public CameraControllerTests() => _window = World.Entity().Set(new Window { LogicalSize = new(200, 100) }).Set<PrimaryWindow>().ID;

	private World World => _app.GetWorld();

	private CursorGrabMode Grab(ulong window) => World.Get<Window>(window).CursorGrabMode;

	private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 2e-3f, $"expected {expected}, got {actual}");

	private void Frame(KeyCode[]? keys = null, MouseButtons buttons = default, Vector2 move = default, float wheel = 0, bool active = true, ulong window = 0, float seconds = Step)
	{
		_mouse += move;
		var (mouse, keyboard, time) = (_app.GetResource<MouseInput>(), _app.GetResource<KeyboardInput>(), _app.GetResource<Time>());
		mouse.SetSnapshot(_mouse, buttons, wheel, active, window: window);
		mouse.Update(0);
		keyboard.SetSnapshot(keys ?? [], active);
		keyboard.Update(0);
		time.Frame = seconds;
		time.Total += seconds * 1000;
		_app.Update();
	}

	private ulong Free(FreeCamera? camera = null, Transform? transform = null, ulong window = 0)
		=> World.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Window = window } }).Set(transform ?? new Transform()).Set(camera ?? new FreeCamera()).ID;

	private ulong Pan(PanCamera? camera = null) => World.Entity().Set(new Camera2d()).Set(new Transform()).Set(camera ?? new PanCamera()).ID;

	private Transform Of(ulong camera) => World.Get<Transform>(camera);

	[Theory]
	[InlineData(KeyCode.W, 0, 0, -1)]
	[InlineData(KeyCode.S, 0, 0, 1)]
	[InlineData(KeyCode.A, -1, 0, 0)]
	[InlineData(KeyCode.D, 1, 0, 0)]
	[InlineData(KeyCode.E, 0, 1, 0)]
	[InlineData(KeyCode.Q, 0, -1, 0)]
	public void FliesWithTheKeys(KeyCode key, float x, float y, float z)
	{
		var camera = Free();
		Frame();
		Assert.Equal(Vector3.Zero, Of(camera).Translation);
		Frame([key]); // from the first frame on
		AssertNear(new Vector3(x, y, z) * 5 * Step, Of(camera).Translation);
		Frame([key, KeyCode.LeftShift]);
		AssertNear(new Vector3(x, y, z) * 20 * Step, Of(camera).Translation);
		// It glides to a stop.
		Frame();
		Assert.InRange(Vector3.Distance(Of(camera).Translation, new Vector3(x, y, z) * 20 * Step), 0.001f, 0.1f);
		Frame();
		var there = Of(camera).Translation;
		Frame();
		Assert.Equal(there, Of(camera).Translation);
	}

	[Fact]
	public void FliesWhereItLooksAndNoFasterAtAnAngle()
	{
		var down = Transform.FromXYZ(1, 2, 3).LookingAt(new(1, 0, 1), Vector3.UnitY); // 45 degrees down
		var (world, local) = (Free(transform: down), Free(new() { VerticalMovementAxis = VerticalMovementAxis.Local }, down));
		Frame([KeyCode.W]);
		AssertNear(down.Translation + down.Forward * 5 * Step, Of(world).Translation);
		Frame([KeyCode.W, KeyCode.D]);
		AssertNear(down.Translation + (down.Forward + Vector3.Normalize(down.Forward + Vector3.UnitX)) * 5 * Step, Of(world).Translation);
		var (before, beforeLocal) = (Of(world).Translation, Of(local).Translation);
		Frame([KeyCode.E]);
		AssertNear(before + Vector3.UnitY * 5 * Step, Of(world).Translation);
		AssertNear(beforeLocal + down.Up * 5 * Step, Of(local).Translation);
	}

	[Fact]
	public void TheWheelSetsTheSpeed()
	{
		var camera = Free();
		Frame(wheel: 2);
		Assert.Equal(1.05f * 1.05f, World.Get<FreeCameraState>(camera).SpeedMultiplier, 1e-4f);
		Frame([KeyCode.W]);
		AssertNear(new(0, 0, -5 * 1.1025f * Step), Of(camera).Translation);
		Frame(wheel: -100000);
		Assert.True(World.Get<FreeCameraState>(camera).SpeedMultiplier > 0);
		Frame(wheel: 1000000);
		Assert.True(float.IsFinite(World.Get<FreeCameraState>(camera).SpeedMultiplier));
	}

	[Fact]
	public void LooksWhileTheMouseIsHeld()
	{
		var camera = Free();
		Frame(move: new(50, 50));
		Assert.Equal((Quaternion.Identity, CursorGrabMode.None), (Of(camera).Rotation, Grab(_window)));
		Frame(buttons: MouseButtons.Right, move: new(9, 9));
		Assert.Equal((Quaternion.Identity, CursorGrabMode.Locked), (Of(camera).Rotation, Grab(_window)));
		Frame(buttons: MouseButtons.Right, move: new(MathF.PI / 2 * 180 / 0.2f, 0)); // a quarter to the right
		AssertNear(Vector3.UnitX, Of(camera).Forward);
		Frame(buttons: MouseButtons.Right, move: new(0, MathF.PI / 4 * 180 / 0.2f));
		AssertNear(Vector3.Normalize(new(1, -1, 0)), Of(camera).Forward);
		AssertNear(Vector3.UnitZ, Of(camera).Right);
		Frame(move: new(100, 100));
		AssertNear(Vector3.Normalize(new(1, -1, 0)), Of(camera).Forward);
		Assert.Equal(CursorGrabMode.None, Grab(_window));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(-1)]
	public void LooksStraightUpAndTurnsThere(int sign)
	{
		var camera = Free();
		Frame(buttons: MouseButtons.Right);
		for (var i = 0; i < 5; i++)
			Frame(buttons: MouseButtons.Right, move: new(0, -sign * 5000));
		AssertNear(Vector3.UnitY * sign, Of(camera).Forward);
		AssertNear(Vector3.UnitX, Of(camera).Right);
		Frame(buttons: MouseButtons.Right, move: new(MathF.PI / 2 * 180 / 0.2f, 0));
		AssertNear(Vector3.UnitZ, Of(camera).Right);
		Frame(buttons: MouseButtons.Right, move: new(0, sign * MathF.PI / 2 * 180 / 0.2f));
		AssertNear(Vector3.UnitX, Of(camera).Forward);
	}

	[Fact]
	public void AKeyHoldsTheMouseUntilItIsPressedAgain()
	{
		var camera = Free();
		Frame([KeyCode.M]);
		Assert.Equal(CursorGrabMode.Locked, Grab(_window));
		Frame(move: new(900, 0));
		Assert.NotEqual(Quaternion.Identity, Of(camera).Rotation);
		Frame([KeyCode.M]);
		Assert.Equal(CursorGrabMode.None, Grab(_window));

		// What the game had set comes back.
		World.Get<Window>(_window).CursorGrabMode = CursorGrabMode.Confined;
		Frame(buttons: MouseButtons.Right);
		Assert.Equal(CursorGrabMode.Locked, Grab(_window));
		Frame();
		Assert.Equal(CursorGrabMode.Confined, Grab(_window));
		// And what it sets meanwhile stays.
		Frame(buttons: MouseButtons.Right);
		World.Get<Window>(_window).CursorGrabMode = CursorGrabMode.None;
		Frame();
		Assert.Equal(CursorGrabMode.None, Grab(_window));

		// What the game sets itself stays: only a change is written.
		World.Get<Window>(_window).CursorGrabMode = CursorGrabMode.Confined;
		Frame();
		Assert.Equal(CursorGrabMode.Confined, Grab(_window));
	}

	[Fact]
	public void LetsGoOfTheMouse()
	{
		var camera = Free();
		void Hold()
		{
			Frame();
			Frame([KeyCode.M]);
			Assert.Equal(CursorGrabMode.Locked, Grab(_window));
		}
		Hold();
		World.Get<FreeCameraState>(camera).Enabled = false;
		Frame([KeyCode.W], wheel: 3);
		Assert.Equal((CursorGrabMode.None, Vector3.Zero, 1f), (Grab(_window), Of(camera).Translation, World.Get<FreeCameraState>(camera).SpeedMultiplier));
		World.Get<FreeCameraState>(camera).Enabled = true;
		Frame();
		Assert.Equal(CursorGrabMode.None, Grab(_window));
		Hold();
		World.Delete(camera);
		Frame();
		Assert.Equal(CursorGrabMode.None, Grab(_window));

		// The button goes up while another program has the focus.
		Free();
		Frame(buttons: MouseButtons.Right);
		Assert.Equal(CursorGrabMode.Locked, Grab(_window));
		Frame(active: false);
		Assert.Equal(CursorGrabMode.None, Grab(_window));
	}

	[Fact]
	public void LooksInTheWindowOfTheMouse()
	{
		var other = World.Entity().Set(new Window { LogicalSize = new(200, 100) }).ID;
		var (first, second) = (Free(), Free(window: other));
		Frame(buttons: MouseButtons.Right, window: other);
		Frame(buttons: MouseButtons.Right, move: new(500, 0), window: other);
		Assert.Equal((CursorGrabMode.None, CursorGrabMode.Locked), (Grab(_window), Grab(other)));
		Assert.Equal(Quaternion.Identity, Of(first).Rotation);
		Assert.NotEqual(Quaternion.Identity, Of(second).Rotation);
		World.Delete(other); // while it holds the mouse
		Frame(window: _window);
		Frame(buttons: MouseButtons.Right, window: _window);
		Assert.Equal(CursorGrabMode.Locked, Grab(_window));
	}

	[Theory]
	[InlineData(KeyCode.NumPad1, false, 0, 0, -1)]
	[InlineData(KeyCode.NumPad1, true, 0, 0, 1)]
	[InlineData(KeyCode.NumPad3, false, 1, 0, 0)]
	[InlineData(KeyCode.NumPad3, true, -1, 0, 0)]
	[InlineData(KeyCode.NumPad7, false, 0, 1, 0)]
	[InlineData(KeyCode.NumPad7, true, 0, -1, 0)]
	public void TurnsToAnAxis(KeyCode key, bool reverse, float x, float y, float z)
	{
		var start = new Transform().LookingAt(new(1, -1, 1), Vector3.UnitY);
		var camera = Free(transform: start);
		Frame(reverse ? [key, KeyCode.LeftControl] : [key], seconds: 0.01f);
		var angle = MathF.Acos(Vector3.Dot(start.Forward, Of(camera).Forward));
		Assert.InRange(angle, 0.001f, MathF.PI / 16 * 60 * 0.01f + 1e-3f); // a part of the way
		for (var i = 0; i < 60; i++)
			Frame(seconds: 0.01f);
		AssertNear(new(x, y, z), Of(camera).Forward);
		// From there the mouse goes on.
		Frame(buttons: MouseButtons.Right);
		Frame(buttons: MouseButtons.Right, move: new(100, 0));
		Assert.NotEqual(default, Of(camera).Rotation);
		Assert.InRange(MathF.Acos(Math.Clamp(Vector3.Dot(new(x, y, z), Of(camera).Forward), -1, 1)), 0, 0.12f);
	}

	// Pausing the game leaves the camera free, and keys that are none do nothing.
	[Fact]
	public void GoesByTheRealTime()
	{
		_app.GetResource<Time.Virtual>().Pause();
		var (free, pan) = (Free(), Pan());
		var keyless = Free(new() { KeyForward = KeyCode.None });
		Frame([KeyCode.W, KeyCode.None]);
		Frame([KeyCode.W, KeyCode.None]);
		AssertNear(new(0, 0, -10 * Step), Of(free).Translation);
		AssertNear(new(0, 1000 * Step, 0), Of(pan).Translation);
		Assert.Equal(Vector3.Zero, Of(keyless).Translation);
	}

	[Fact]
	public void PansAndTurnsWithTheKeys()
	{
		var camera = Pan();
		Frame([KeyCode.D]);
		AssertNear(new(500 * Step, 0, 0), Of(camera).Translation);
		Frame([KeyCode.A, KeyCode.W]);
		AssertNear(new Vector3(500 - 500 * MathF.Sqrt(0.5f), 500 * MathF.Sqrt(0.5f), 0) * Step, Of(camera).Translation);
		World.Get<Transform>(camera).Translation = new(0, 0, 7);
		for (var i = 0; i < 5; i++)
			Frame([KeyCode.Q]); // half a turn in a second
		AssertNear(Vector3.UnitY, Of(camera).Right);
		Frame([KeyCode.D]); // along its own axes
		AssertNear(new(0, 500 * Step, 7), Of(camera).Translation);
		Frame([KeyCode.E]);
		Assert.True(Of(camera).Right.X > 0);
		World.Get<PanCamera>(camera).Enabled = false;
		var before = Of(camera);
		Frame([KeyCode.D, KeyCode.Q, KeyCode.OemPlus], MouseButtons.Left, new(5, 5), 1);
		Frame([KeyCode.D, KeyCode.Q, KeyCode.OemPlus], MouseButtons.Left, new(5, 5), 1);
		Assert.Equal((before.Translation, before.Rotation, before.Scale), (Of(camera).Translation, Of(camera).Rotation, Of(camera).Scale));
	}

	[Fact]
	public void ZoomsWithinItsLimits()
	{
		var camera = Pan();
		Frame(wheel: 1);
		Assert.Equal(0.9f, World.Get<PanCamera>(camera).ZoomFactor, 1e-5f);
		AssertNear(new(0.9f, 0.9f, 1), Of(camera).Scale); // the depth stays, or what is far in front would be cut off
		Assert.Equal(Vector3.Zero, Of(camera).Translation);
		Frame(wheel: 100);
		Assert.Equal(0.1f, Of(camera).Scale.X, 1e-5f);
		Frame(wheel: -100);
		Assert.Equal(5, Of(camera).Scale.X);
		Frame([KeyCode.OemPlus], seconds: 1 / 60f);
		Assert.Equal(4.9f, Of(camera).Scale.X, 1e-4f);
		Frame([KeyCode.OemMinus], seconds: 1 / 120f); // held for a time, not for a number of frames
		Assert.Equal(4.95f, Of(camera).Scale.X, 1e-4f);
		World.Get<PanCamera>(camera).MinZoom = 9; // above the largest
		Frame(wheel: 1);
		Assert.Equal(9, Of(camera).Scale.X);
	}

	[Fact]
	public void KeepsWhatIsUnderTheCursor()
	{
		var camera = Pan(new() { ZoomTarget = ZoomTarget.Cursor });
		World.Get<Transform>(camera) = new Transform { Translation = new(30, 40, 5), Rotation = Quaternion.CreateFromYawPitchRoll(0, 0, 0.5f) };
		Vector2 Under() => World.Get<Camera>(camera).ViewportToWorld2D(new GlobalTransform { Value = Of(camera).ToMatrix() }, _mouse)!.Value;
		Frame(move: new(170, 20));
		var before = Under();
		foreach (var wheel in (float[])[1, 3, -7, -100])
		{
			Frame(wheel: wheel);
			Assert.True(Vector2.Distance(before, Under()) < 0.01f, $"{before} went to {Under()}");
			Assert.Equal(5, Of(camera).Translation.Z);
		}
		Assert.Equal(5, Of(camera).Scale.X);

		// The mouse in another window has nothing under it here.
		var there = Of(camera).Translation;
		Frame(wheel: 1, window: World.Entity().Set(new Window()).ID);
		Assert.Equal((there, 5f), (Of(camera).Translation, Of(camera).Scale.X));
	}

	[Fact]
	public void TheTwoAreOrdered()
	{
		Frame();
		Assert.Empty(_app.FindAmbiguities());
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		Free();
		Pan(new() { ZoomTarget = ZoomTarget.Cursor });
		KeyCode[] keys = [KeyCode.W, KeyCode.Q];
		void Run(int frames)
		{
			for (var i = 0; i < frames; i++)
				Frame(keys, MouseButtons.Left | MouseButtons.Right, new(1, 1), i % 2 * 2 - 1);
		}
		Run(50);
		var before = GC.GetAllocatedBytesForCurrentThread();
		Run(50);
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[Fact]
	public void DragsTheWorldWithTheMouse()
	{
		var camera = Pan();
		World.Get<Transform>(camera) = new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(0, 0, 0.5f) };
		Vector2 Under() => World.Get<Camera>(camera).ViewportToWorld2D(new GlobalTransform { Value = Of(camera).ToMatrix() }, _mouse)!.Value;
		Frame(move: new(100, 50), wheel: -10); // twice the size
		Frame(move: new(10, 10));
		Assert.Equal(Vector3.Zero, Of(camera).Translation);
		Frame(buttons: MouseButtons.Left);
		var before = Under();
		Frame(buttons: MouseButtons.Left, move: new(30, -20));
		Assert.True(Vector2.Distance(before, Under()) < 0.01f, $"{before} went to {Under()}");
		Assert.NotEqual(Vector3.Zero, Of(camera).Translation);

		var there = Of(camera).Translation;
		Frame(buttons: MouseButtons.Right, move: new(30, -20));
		Frame(buttons: MouseButtons.Right, move: new(30, -20));
		World.Get<PanCamera>(camera).MousePanSettings.Enabled = false;
		Frame(buttons: MouseButtons.Left, move: new(30, -20));
		Frame(buttons: MouseButtons.Left, move: new(30, -20));
		Assert.Equal(there, Of(camera).Translation);
	}
}
