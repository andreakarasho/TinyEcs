using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>Component of a 2D camera: moves, turns and zooms with the keys, the mouse and the wheel. Needs <see cref="PanCameraPlugin"/>.</summary>
public struct PanCamera()
{
	/// <summary>Whether it listens to keys and mouse.</summary>
	public bool Enabled = true;
	/// <summary>The X and Y of its <see cref="Transform.Scale"/>, written in each frame: 2 shows twice the width and height. Z is 1, unlike in Bevy, so that it goes on seeing as deep.</summary>
	public float ZoomFactor = 1;
	/// <summary>The least <see cref="ZoomFactor"/>.</summary>
	public float MinZoom = 0.1f;
	/// <summary>The greatest one.</summary>
	public float MaxZoom = 5;
	/// <summary>How much a notch of the wheel changes <see cref="ZoomFactor"/>, and a key in each 1/60 second that it is held.</summary>
	public float ZoomSpeed = 0.1f;
	/// <summary>What stays in its place while it zooms.</summary>
	public ZoomTarget ZoomTarget;
	/// <summary>Shows less, but larger. <see cref="KeyCode.None"/> turns this key off, as any of the others.</summary>
	public KeyCode KeyZoomIn = KeyCode.OemPlus;
	/// <summary>Shows more.</summary>
	public KeyCode KeyZoomOut = KeyCode.OemMinus;
	/// <summary>Units per second with the keys.</summary>
	public float PanSpeed = 500;
	/// <summary>Moves up in what it shows.</summary>
	public KeyCode KeyUp = KeyCode.W;
	/// <summary>Moves down.</summary>
	public KeyCode KeyDown = KeyCode.S;
	/// <summary>Moves left.</summary>
	public KeyCode KeyLeft = KeyCode.A;
	/// <summary>Moves right.</summary>
	public KeyCode KeyRight = KeyCode.D;
	/// <summary>Radians per second.</summary>
	public float RotationSpeed = MathF.PI;
	/// <summary>Turns it counterclockwise, so that the world goes clockwise.</summary>
	public KeyCode KeyRotateCcw = KeyCode.Q;
	/// <summary>Turns it clockwise.</summary>
	public KeyCode KeyRotateCw = KeyCode.E;
	/// <summary>Dragging the world with the mouse.</summary>
	public MousePanSettings MousePanSettings = new();
}

/// <summary>How the mouse drags the world of a <see cref="PanCamera"/>.</summary>
public struct MousePanSettings()
{
	/// <summary>Whether it does.</summary>
	public bool Enabled = true;
	/// <summary>The button to hold.</summary>
	public MouseButton Button = MouseButton.Left;
}

/// <summary>What stays in its place while a <see cref="PanCamera"/> zooms.</summary>
public enum ZoomTarget : byte
{
	/// <summary>The middle of what it shows.</summary>
	Center,
	/// <summary>What is under the cursor.</summary>
	Cursor,
}

/// <summary>Moves cameras with a <see cref="PanCamera"/>, in <see cref="Stage.PreUpdate"/> and by the real time. Keys go to all of them, the mouse to those that draw to the window it is in.</summary>
public struct PanCameraPlugin : IPlugin
{
	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddPlugin(new InputPlugin());
		app.AddPlugin(new TimePlugin());
		app.AddSystem((Query<Data<Transform, PanCamera, Read<Camera>>> cameras, Query<View<Window>, With<PrimaryWindow>> primaries, Res<KeyboardInput> keyboard, Res<MouseInput> mouse, Res<Time.Real> time) =>
		{
			var primary = primaries.Primary();
			foreach (var (_, transform, pan, camera) in cameras)
			{
				if (pan.Ref.Enabled)
					Move(ref transform.Ref, ref pan.Ref, camera.Ref.Value, keyboard.Value, camera.Ref.Value.Target.HasMouse(mouse.Value, primary) ? mouse.Value : null, time.Value.Frame);
			}
		})
		.InStage(Stage.PreUpdate).After(FreeCameraPlugin.Moves).Build();
	}

	private static void Move(ref Transform transform, ref PanCamera pan, in Camera camera, KeyboardInput keyboard, MouseInput? mouse, float seconds)
	{
		var input = new Vector2(keyboard.Axis(pan.KeyLeft, pan.KeyRight), keyboard.Axis(pan.KeyDown, pan.KeyUp));
		if (input != Vector2.Zero)
		{
			input = Vector2.Normalize(input) * (pan.PanSpeed * seconds);
			transform.Translation += transform.Right * input.X + transform.Up * input.Y;
		}
		if (keyboard.Axis(pan.KeyRotateCw, pan.KeyRotateCcw) is var turn and not 0)
			transform.Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn * pan.RotationSpeed * seconds) * transform.Rotation);

		if (mouse is not null && pan.MousePanSettings.Enabled && mouse.IsPressed(pan.MousePanSettings.Button))
			Keep(ref transform, camera, transform, mouse.Position - mouse.PositionOffset, mouse.Position);

		var zoomed = pan.ZoomFactor - (keyboard.Axis(pan.KeyZoomOut, pan.KeyZoomIn) * seconds * 60 + (mouse?.Wheel ?? 0)) * pan.ZoomSpeed;
		pan.ZoomFactor = Math.Max(pan.MinZoom, Math.Min(pan.MaxZoom, zoomed));
		var before = transform;
		transform.Scale = new(pan.ZoomFactor, pan.ZoomFactor, 1);
		if (mouse is not null && pan.ZoomTarget == ZoomTarget.Cursor && before.Scale != transform.Scale)
			Keep(ref transform, camera, before, mouse.Position, mouse.Position);
	}

	/// <summary>Moves it so that <paramref name="to"/> shows what <paramref name="from"/> showed with another transform. Both are points of its window.</summary>
	private static void Keep(ref Transform transform, in Camera camera, in Transform before, Vector2 from, Vector2 to)
	{
		if (camera.ViewportToWorld2D(new GlobalTransform { Value = before.ToMatrix() }, from) is { } was
			&& camera.ViewportToWorld2D(new GlobalTransform { Value = transform.ToMatrix() }, to) is { } now)
			transform.Translation += new Vector3(was - now, 0);
	}
}
