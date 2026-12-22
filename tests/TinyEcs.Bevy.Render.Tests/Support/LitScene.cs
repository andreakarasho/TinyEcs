using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>As <see cref="Scene3d"/>, without MSAA and without ambient light: what is lit is lit by the test's lights.</summary>
public abstract class LitScene : Scene3d
{
	protected static readonly Vector3 Eye = new(0, 0, 5);

	protected LitScene()
	{
		World.Entity(_camera).Set(Msaa.Off);
		Ambient.Brightness = 0;
	}

	protected GlobalAmbientLight Ambient => _h.App.GetResource<GlobalAmbientLight>();

	protected static Transform At(float x, float y, float z) => Transform.FromXYZ(x, y, z);

	/// <summary>Looks at the origin.</summary>
	protected static Transform Towards(float x, float y, float z) => At(x, y, z).LookingAt(Vector3.Zero, Vector3.UnitY);

	protected ulong Light<T>(T light, Transform? at = null) where T : struct => World.Entity().Set(at ?? new Transform()).Set(light).ID;

	/// <summary>A wall at the origin that fills the picture and faces the camera.</summary>
	protected Handle<StandardMaterial> Wall(StandardMaterial material)
	{
		var handle = Standard.Add(material);
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), handle);
		return handle;
	}

	/// <summary>Where the ray through a pixel goes.</summary>
	protected static Vector3 RayOf(int x, int y)
	{
		var half = MathF.Tan(MathF.PI / 8);
		return Vector3.Normalize(new(((x + 0.5f) / 32 - 1) * half, (1 - (y + 0.5f) / 32) * half, -1));
	}

	/// <summary>The point of the wall that a pixel shows.</summary>
	protected static Vector3 OnWall(int x, int y) => Eye + RayOf(x, y) * (5 / -RayOf(x, y).Z);

	/// <summary>What a pixel of the wall shows by a formula: of the normal, the direction to the camera, and the point.</summary>
	protected static Vector3 OfWall(Func<Vector3, Vector3, Vector3, Vector3> light, int x = 32, int y = 32)
		=> light(Vector3.UnitZ, -RayOf(x, y), OnWall(x, y));

	/// <summary>A pixel is this linear colour, give or take 3 of 255. One that is cut off, or black, proves nothing and fails.</summary>
	protected void ShowsLight(Vector3 linear, int x = 32, int y = 32)
	{
		var most = MathF.Max(linear.X, MathF.Max(linear.Y, linear.Z));
		Assert.True(most is > 0.01f and < 1, $"the test should show a light that can be told, not {linear}");
		ShowsAbout(linear, x, y);
	}

	/// <summary>As <see cref="ShowsLight"/>, for any colour.</summary>
	protected void ShowsAbout(Vector3 linear, int x = 32, int y = 32)
	{
		var (r, g, b, a) = Pixel(x, y);
		Assert.True(Math.Abs(r - Srgb(linear.X)) <= 3 && Math.Abs(g - Srgb(linear.Y)) <= 3 && Math.Abs(b - Srgb(linear.Z)) <= 3 && a == 255,
			$"({x}, {y}): expected {(Srgb(linear.X), Srgb(linear.Y), Srgb(linear.Z), 255)}, got {(r, g, b, a)}");
	}

	protected static Vector3 LinearOf((int R, int G, int B, int A) pixel)
		=> Color.Srgb(pixel.R / 255f, pixel.G / 255f, pixel.B / 255f).ToLinear().AsVector3();
}
