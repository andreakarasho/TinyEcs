using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;

namespace TinyEcsRender3d;

/// <summary>Component: flies with the keys and looks around with the mouse. See <see cref="FlyCameraPlugin"/>.</summary>
struct FlyCamera
{
	/// <summary>Metres per second.</summary>
	public float Speed;

	public FlyCamera() => Speed = 5;
}

/// <summary>W A S D fly, Q and E go down and up, Shift is faster, the right mouse button looks around.</summary>
struct FlyCameraPlugin : IPlugin
{
	private const float Faster = 4, RadiansPerPixel = 0.003f;

	public readonly void Build(App app)
	{
		app.AddSystem((Query<Data<Transform, FlyCamera>> cameras, Res<KeyboardInput> keyboard, Res<MouseInput> mouse, Res<Time> time) =>
		{
			var direction = new Vector3(Held(KeyCode.D) - Held(KeyCode.A), Held(KeyCode.E) - Held(KeyCode.Q), Held(KeyCode.S) - Held(KeyCode.W));
			var faster = Held(KeyCode.LeftShift) + Held(KeyCode.RightShift) > 0 ? Faster : 1;
			var look = mouse.Value.IsPressed(MouseButton.Right) ? mouse.Value.PositionOffset * RadiansPerPixel : Vector2.Zero;
			foreach (var (_, transform, camera) in cameras)
				Fly(ref transform.Ref, direction * (camera.Ref.Speed * faster * time.Value.Frame), look);

			int Held(KeyCode key) => keyboard.Value.IsPressed(key) ? 1 : 0;
		}).InStage(Stage.Update).Build();
	}

	/// <param name="transform">The camera's.</param>
	/// <param name="move">Metres to its right, up in the world, and backwards.</param>
	/// <param name="look">Radians to the right and down.</param>
	internal static void Fly(ref Transform transform, Vector3 move, Vector2 look)
	{
		if (look != Vector2.Zero)
		{
			var forward = transform.Forward;
			var yaw = MathF.Atan2(-forward.X, -forward.Z) - look.X;
			// Not quite straight up or down, where the yaw would be lost.
			var pitch = Math.Clamp(MathF.Asin(Math.Clamp(forward.Y, -1, 1)) - look.Y, -1.54f, 1.54f);
			transform.Rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0);
		}
		transform.Translation += transform.Right * move.X + Vector3.UnitY * move.Y - transform.Forward * move.Z;
	}
}
