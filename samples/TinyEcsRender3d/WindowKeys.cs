using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Windowing;

namespace TinyEcsRender3d;

/// <summary>F11 fills the screen, and F10 shows the scene from above in a second window.</summary>
struct WindowKeysPlugin : IPlugin
{
	public readonly void Build(App app)
	{
		app.AddSystem((Query<Data<Window>, With<PrimaryWindow>> windows, Res<KeyboardInput> keyboard, Res<MouseInput> mouse) =>
		{
			foreach (var (entity, window) in windows)
			{
				if (keyboard.Value.IsPressedOnce(KeyCode.F11) && (mouse.Value.Window == 0 || mouse.Value.Window == entity.Ref))
					window.Ref.Mode = window.Ref.Mode == WindowMode.Windowed ? WindowMode.BorderlessFullscreen : WindowMode.Windowed;
			}
		}).InStage(Stage.Update).Build();

		app.AddSystem((Commands commands, Query<View<FromAbove>> all, EventReader<WindowCloseRequested> requests, Res<KeyboardInput> keyboard) =>
		{
			var (isOpen, toggles) = (false, keyboard.Value.IsPressedOnce(KeyCode.F10));
			foreach (var request in requests)
				toggles |= all.Contains(request.Window);
			if (!toggles)
				return;
			// The window and its camera.
			foreach (var (entity, _) in all)
			{
				commands.Entity(entity.Ref).Despawn();
				isOpen = true;
			}
			if (isOpen)
				return;
			var window = commands.Spawn().Insert(new FromAbove()).Insert(new Window { Title = "From above", LogicalSize = new(480, 480) });
			commands.Spawn().Insert(new FromAbove())
				.Insert(new Camera3d())
				.Insert(new Camera { Target = new() { Window = window.Id } })
				.Insert(Transform.FromXYZ(0, 16, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
		}).InStage(Stage.Update).Build();
	}

	/// <summary>On the second window and its camera.</summary>
	internal struct FromAbove;
}
