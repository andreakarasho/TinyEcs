using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;
using TinyEcsRender3d;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What the keys for windows do in the 3D sample.</summary>
public class WindowKeysTests
{
	[Fact]
	public void FillsTheScreen()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		app.AddPlugin(new WindowKeysPlugin());
		var entity = app.GetWorld().Entity().Set(new Window()).Set<PrimaryWindow>().ID;
		WindowMode Frame(params KeyCode[] keys)
		{
			app.GetResource<KeyboardInput>().SetSnapshot(keys, true);
			app.GetResource<KeyboardInput>().Update(0);
			app.Update();
			return app.GetWorld().Get<Window>(entity).Mode;
		}
		Assert.Equal(WindowMode.Windowed, Frame());
		Assert.Equal(WindowMode.BorderlessFullscreen, Frame(KeyCode.F11));
		Assert.Equal(WindowMode.BorderlessFullscreen, Frame(KeyCode.F11));
		Assert.Equal(WindowMode.BorderlessFullscreen, Frame());
		Assert.Equal(WindowMode.Windowed, Frame(KeyCode.F11));
	}

	[Fact]
	public void ShowsTheSceneFromAboveInASecondWindow()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		app.AddPlugin(new WindowKeysPlugin());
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
}
