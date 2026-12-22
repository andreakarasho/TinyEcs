using System.Numerics;
using TinyEcsRender3d;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>How the camera of the 3D sample flies.</summary>
public class FlyCameraTests
{
	private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-3f, $"expected {expected}, got {actual}");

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
