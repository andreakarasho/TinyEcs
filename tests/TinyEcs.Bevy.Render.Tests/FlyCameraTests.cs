using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;
using TinyEcsRender3d;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>How the camera of the 3D sample flies.</summary>
public class FlyCameraTests
{
	private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"expected {expected}, got {actual}");

	[Fact]
	public void HoldsTheMouseAndFillsTheScreen()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		app.AddPlugin(new FlyCameraPlugin());
		var entity = app.GetWorld().Entity().Set(new Window()).Set<PrimaryWindow>().ID;
		(CursorGrabMode, WindowMode) Frame(MouseButtons down, params KeyCode[] keys)
		{
			app.GetResource<MouseInput>().SetSnapshot(default, down);
			app.GetResource<MouseInput>().Update(0);
			app.GetResource<KeyboardInput>().SetSnapshot(keys, true);
			app.GetResource<KeyboardInput>().Update(0);
			app.Update();
			ref var window = ref app.GetWorld().Get<Window>(entity);
			return (window.CursorGrabMode, window.Mode);
		}
		Assert.Equal((CursorGrabMode.None, WindowMode.Windowed), Frame(default));
		Assert.Equal((CursorGrabMode.Locked, WindowMode.BorderlessFullscreen), Frame(MouseButtons.Right, KeyCode.F11));
		Assert.Equal((CursorGrabMode.Locked, WindowMode.BorderlessFullscreen), Frame(MouseButtons.Right, KeyCode.F11));
		Assert.Equal((CursorGrabMode.None, WindowMode.BorderlessFullscreen), Frame(default));
		Assert.Equal((CursorGrabMode.None, WindowMode.Windowed), Frame(default, KeyCode.F11));
	}

	[Fact]
	public void ShowsTheSceneFromAboveInASecondWindow()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		app.AddPlugin(new FlyCameraPlugin());
		var primary = app.GetWorld().Entity().Set(new Window()).Set<PrimaryWindow>().ID;
		ulong Second(params KeyCode[] keys)
		{
			app.GetResource<KeyboardInput>().SetSnapshot(keys, true);
			app.GetResource<KeyboardInput>().Update(0);
			app.Update();
			foreach (var (entity, camera) in app.GetWorld().Query<Data<Camera>>())
				return camera.Ref.Target.Window;
			return 0;
		}
		Assert.Equal(0ul, Second());
		var window = Second(KeyCode.F10);
		Assert.Equal("From above", app.GetWorld().Get<Window>(window).Title);
		Assert.Equal(window, Second());
		Assert.Equal(0ul, Second(KeyCode.F10));
		Assert.False(app.GetWorld().Exists(window));

		Assert.Equal(0ul, Second());
		window = Second(KeyCode.F10);
		app.SendEvent(new WindowCloseRequested(primary));
		Assert.Equal(window, Second());
		app.SendEvent(new WindowCloseRequested(window));
		Second();
		Assert.Equal(0ul, Second());
		Assert.True(app.GetWorld().Exists(primary));
	}

	[Fact]
	public void MovesWhereItLooks()
	{
		var camera = Transform.FromXYZ(1, 2, 3).LookingAt(new(-4, 2, 3), Vector3.UnitY);
		FlyCameraPlugin.Fly(ref camera, new(1, 2, -3), Vector2.Zero);
		AssertNear(new(1 - 3, 2 + 2, 3 - 1), camera.Translation);
		AssertNear(-Vector3.UnitX, camera.Forward);
	}

	[Fact]
	public void LooksRightAndDownWithoutRolling()
	{
		var camera = new Transform();
		FlyCameraPlugin.Fly(ref camera, Vector3.Zero, new(MathF.PI / 2, 0));
		AssertNear(Vector3.UnitX, camera.Forward);
		FlyCameraPlugin.Fly(ref camera, Vector3.Zero, new(0, MathF.PI / 4));
		AssertNear(Vector3.Normalize(new(1, -1, 0)), camera.Forward);
		AssertNear(Vector3.UnitZ, camera.Right);

		// Not over the top, and it still turns there.
		for (var i = 0; i < 10; i++)
			FlyCameraPlugin.Fly(ref camera, Vector3.Zero, new(0, -1));
		Assert.InRange(camera.Up.Y, 0.01f, 0.1f);
		AssertNear(Vector3.UnitZ, camera.Right);
		FlyCameraPlugin.Fly(ref camera, Vector3.Zero, new(-MathF.PI / 2, 0));
		AssertNear(Vector3.UnitX, camera.Right);
	}
}
