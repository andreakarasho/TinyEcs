using System.Numerics;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>Component of a 3D camera: flies with the keys and looks around with the mouse. Needs <see cref="FreeCameraPlugin"/>. See <see cref="FreeCameraState"/> for what changes meanwhile.</summary>
public struct FreeCamera()
{
	/// <summary>How far it turns: 1 is 1/180 radian for each step that the mouse counts.</summary>
	public float Sensitivity = 0.2f;
	/// <summary>Flies where it looks. <see cref="KeyCode.None"/> turns this key off, as any of the others.</summary>
	public KeyCode KeyForward = KeyCode.W;
	/// <summary>Flies back.</summary>
	public KeyCode KeyBack = KeyCode.S;
	/// <summary>Flies to its left.</summary>
	public KeyCode KeyLeft = KeyCode.A;
	/// <summary>Flies to its right.</summary>
	public KeyCode KeyRight = KeyCode.D;
	/// <summary>Flies up, by <see cref="VerticalMovementAxis"/>.</summary>
	public KeyCode KeyUp = KeyCode.E;
	/// <summary>Flies down.</summary>
	public KeyCode KeyDown = KeyCode.Q;
	/// <summary>While held it flies with <see cref="RunSpeed"/>.</summary>
	public KeyCode KeyRun = KeyCode.LeftShift;
	/// <summary>While held the mouse looks around, and its cursor is locked.</summary>
	public MouseButton MouseKeyCursorGrab = MouseButton.Right;
	/// <summary>The same, until it is pressed again.</summary>
	public KeyCode KeyboardKeyToggleCursorGrab = KeyCode.M;
	/// <summary>Held with one of the three below, it turns to the other side.</summary>
	public KeyCode KeySnapReverse = KeyCode.LeftControl;
	/// <summary>Turns it to look along +Y.</summary>
	public KeyCode AxisTop = KeyCode.NumPad7;
	/// <summary>Turns it to look along +X.</summary>
	public KeyCode AxisRight = KeyCode.NumPad3;
	/// <summary>Turns it to look along -Z.</summary>
	public KeyCode AxisFront = KeyCode.NumPad1;
	/// <summary>Units per second.</summary>
	public float WalkSpeed = 5;
	/// <summary>Units per second with <see cref="KeyRun"/>.</summary>
	public float RunSpeed = 15;
	/// <summary>How much a notch of the wheel changes the speed: it is multiplied with e to the power of this, 1.05 by default.</summary>
	public float ScrollFactor = 0.04879016f;
	/// <summary>How fast it comes to rest without a key.</summary>
	public float Friction = 40;
	/// <summary>Radians per second in which it turns to an axis.</summary>
	public float RotationSpeed = MathF.PI / 16 * 60;
	/// <summary>What is up for <see cref="KeyUp"/> and <see cref="KeyDown"/>.</summary>
	public VerticalMovementAxis VerticalMovementAxis;
}

/// <summary>What is up for the keys of a <see cref="FreeCamera"/>.</summary>
public enum VerticalMovementAxis : byte
{
	/// <summary>Y of the world.</summary>
	World,
	/// <summary>Up in what the camera shows.</summary>
	Local,
}

/// <summary>Component that a <see cref="FreeCamera"/> gets: what it does at the moment.</summary>
public struct FreeCameraState()
{
	/// <summary>Whether it listens to keys and mouse.</summary>
	public bool Enabled = true;
	/// <summary>The speeds are multiplied with it. The wheel changes it.</summary>
	public float SpeedMultiplier = 1;
	/// <summary>Units per second to its right, up and forward.</summary>
	public Vector3 Velocity;

	internal bool HoldsMouse;
	// Where it turns to.
	internal Quaternion? Target;
}

/// <summary>
/// Moves cameras with a <see cref="FreeCamera"/>, in <see cref="Stage.PreUpdate"/> and by the real time. Keys go to all of them, the mouse to those that draw to the window it is in.
/// It reads <see cref="MouseInput"/> and <see cref="KeyboardInput"/>, and locks the cursor with <see cref="Window.CursorGrabMode"/>, which is afterwards as it was before.
/// </summary>
public struct FreeCameraPlugin : IPlugin
{
	/// <summary>Moving them, so that a <see cref="PanCamera"/> comes after.</summary>
	internal static readonly SystemSet Moves = new("free cameras");

	private const float RadiansPerDot = 1 / 180f, LeastSpeed = 1.1920929e-7f;

	/// <inheritdoc/>
	public readonly void Build(App app)
	{
		app.AddPlugin(new InputPlugin());
		app.AddPlugin(new TimePlugin());
		app.RequireComponent<FreeCamera, FreeCameraState>(() => new());
		app.AddSystem((Query<Data<Transform, FreeCameraState, Read<FreeCamera>, Read<Camera>>> cameras, Query<Data<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primaries,
			Res<KeyboardInput> keyboard, Res<MouseInput> mouse, Res<Time.Real> time, Local<(ulong Window, CursorGrabMode Before)> held) =>
		{
			var primary = primaries.Primary();
			var holds = 0ul;
			foreach (var (_, transform, state, free, camera) in cameras)
			{
				var hasMouse = camera.Ref.Value.Target.HasMouse(mouse.Value, primary);
				if (Move(ref transform.Ref, ref state.Ref, free.Ref.Value, keyboard.Value, mouse.Value, hasMouse, time.Value.Frame))
					holds = camera.Ref.Value.Target.Window == 0 ? primary : camera.Ref.Value.Target.Window;
			}
			// Only what changes is written, so that a game may set it when no camera does.
			if (held.Value.Window == holds)
				return;
			// What the game has set meanwhile stays.
			if (TryGet(windows, held.Value.Window, out var window) && window.Ref.CursorGrabMode == CursorGrabMode.Locked)
				window.Ref.CursorGrabMode = held.Value.Before;
			held.Value = (holds, default);
			if (!TryGet(windows, holds, out window))
				return;
			held.Value.Before = window.Ref.CursorGrabMode;
			window.Ref.CursorGrabMode = CursorGrabMode.Locked;
		})
		.InStage(Stage.PreUpdate).InSet(Moves).Build();
	}

	private static bool TryGet(Query<Data<Window>> windows, ulong entity, out Ptr<Window> window)
	{
		window = default;
		if (entity == 0 || !windows.TryGet(entity, out var row))
			return false;
		row.Deconstruct(out window);
		return true;
	}

	/// <returns>Whether it holds the mouse.</returns>
	private static bool Move(ref Transform transform, ref FreeCameraState state, in FreeCamera camera, KeyboardInput keyboard, MouseInput mouse, bool hasMouse, float seconds)
	{
		if (!state.Enabled)
		{
			(state.HoldsMouse, state.Velocity, state.Target) = (false, default, null);
			return false;
		}
		if (keyboard.IsPressedOnce(camera.KeyboardKeyToggleCursorGrab) && camera.KeyboardKeyToggleCursorGrab != KeyCode.None)
			state.HoldsMouse = !state.HoldsMouse;
		// How the mouse got here before the button went down is no look around.
		var looks = hasMouse && (state.HoldsMouse || mouse.IsPressed(camera.MouseKeyCursorGrab));
		if (hasMouse)
			state.SpeedMultiplier = Math.Clamp(state.SpeedMultiplier * MathF.Exp(camera.ScrollFactor * mouse.Wheel), LeastSpeed, float.MaxValue);

		Turn(ref transform, ref state, camera, keyboard, looks ? mouse.PositionOffset * (RadiansPerDot * camera.Sensitivity) : default, seconds);

		var input = new Vector3(keyboard.Axis(camera.KeyLeft, camera.KeyRight), keyboard.Axis(camera.KeyDown, camera.KeyUp), keyboard.Axis(camera.KeyBack, camera.KeyForward));
		if (input != Vector3.Zero)
			state.Velocity = Vector3.Normalize(input) * ((keyboard.IsHeld(camera.KeyRun) ? camera.RunSpeed : camera.WalkSpeed) * state.SpeedMultiplier);
		else
			state.Velocity *= MathF.Exp(-camera.Friction * seconds);
		if (state.Velocity.LengthSquared() < 1e-6f)
			state.Velocity = default;
		else
			transform.Translation += (transform.Right * state.Velocity.X + transform.Forward * state.Velocity.Z
				+ (camera.VerticalMovementAxis == VerticalMovementAxis.World ? Vector3.UnitY : transform.Up) * state.Velocity.Y) * seconds;
		return looks || hasMouse && mouse.IsPressedOnce(camera.MouseKeyCursorGrab);
	}

	private static void Turn(ref Transform transform, ref FreeCameraState state, in FreeCamera camera, KeyboardInput keyboard, Vector2 look, float seconds)
	{
		var sign = keyboard.IsHeld(camera.KeySnapReverse) ? -1 : 1;
		if (keyboard.IsPressedNow(camera.AxisFront))
			state.Target = Looking(-Vector3.UnitZ * sign, Vector3.UnitY);
		else if (keyboard.IsPressedNow(camera.AxisRight))
			state.Target = Looking(Vector3.UnitX * sign, Vector3.UnitY);
		else if (keyboard.IsPressedNow(camera.AxisTop))
			state.Target = Looking(Vector3.UnitY * sign, Vector3.UnitZ * sign);

		if (state.Target is { } target)
		{
			var angle = 2 * MathF.Acos(Math.Min(1, Math.Abs(Quaternion.Dot(transform.Rotation, target))));
			var step = camera.RotationSpeed * seconds;
			var isThere = angle <= step;
			transform.Rotation = isThere ? target : Quaternion.Slerp(transform.Rotation, target, step / angle);
			if (isThere)
				state.Target = null;
		}
		else if (look != Vector2.Zero)
		{
			// By what is right of it, which also tells where it is turned to when it looks straight up.
			var right = transform.Up.Y < -1e-3f ? -transform.Right : transform.Right;
			var yaw = MathF.Atan2(-right.Z, right.X) - look.X;
			var pitch = Math.Clamp(MathF.Asin(Math.Clamp(transform.Forward.Y, -1, 1)) - look.Y, -MathF.PI / 2, MathF.PI / 2);
			transform.Rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0);
		}

		static Quaternion Looking(Vector3 direction, Vector3 up) => new Transform().LookingAt(direction, up).Rotation;
	}
}

/// <summary>What the cameras that follow the input have in common.</summary>
internal static class CameraInput
{
	/// <summary>In the first frame too. Never for <see cref="KeyCode.None"/>, which is also what a host may call a key that it does not know.</summary>
	public static bool IsHeld(this KeyboardInput keyboard, KeyCode key) => key != KeyCode.None && (keyboard.IsPressed(key) || keyboard.IsPressedOnce(key));

	/// <summary>In the first frame alone.</summary>
	public static bool IsPressedNow(this KeyboardInput keyboard, KeyCode key) => key != KeyCode.None && keyboard.IsPressedOnce(key);

	public static float Axis(this KeyboardInput keyboard, KeyCode less, KeyCode more) => (keyboard.IsHeld(more) ? 1 : 0) - (keyboard.IsHeld(less) ? 1 : 0);

	/// <summary>The primary window, or 0.</summary>
	public static ulong Primary(this Query<View<Window>, With<PrimaryWindow>> windows)
	{
		foreach (var (entity, _) in windows)
			return entity.Ref;
		return 0;
	}

	/// <summary>Whether the mouse is in the window that this is.</summary>
	public static bool HasMouse(this in RenderTarget target, MouseInput mouse, ulong primary) => target.Image == default && RenderTarget.IsSameWindow(target.Window, mouse.Window, primary);
}
