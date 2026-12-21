using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Render.Tests;

public class MeshTests
{
	static void AssertCounterClockwise(Mesh mesh)
	{
		var indices = mesh.Indices!;
		for (var i = 0; i < indices.Length; i += 3)
		{
			var a = mesh.Positions[indices[i]];
			var ab = mesh.Positions[indices[i + 1]] - a;
			var ac = mesh.Positions[indices[i + 2]] - a;
			Assert.True(Vector3.Cross(ab, ac).Z > 0);
		}
	}

	[Fact]
	public void RectangleIsCentred()
	{
		var mesh = Mesh.Rectangle(4, 2);
		Assert.Equal(4, mesh.Positions.Length);
		foreach (var corner in new Vector3[] { new(-2, -1, 0), new(2, -1, 0), new(2, 1, 0), new(-2, 1, 0) })
			Assert.Contains(corner, mesh.Positions);
		Assert.Equal(6, mesh.Indices!.Length);
		AssertCounterClockwise(mesh);
		Assert.Equal(Vector2.Zero, mesh.Uvs![Array.IndexOf(mesh.Positions, new Vector3(-2, 1, 0))]);
		Assert.Equal(Vector2.One, mesh.Uvs[Array.IndexOf(mesh.Positions, new Vector3(2, -1, 0))]);
		Assert.All(mesh.Normals!, n => Assert.Equal(Vector3.UnitZ, n));
	}

	[Fact]
	public void CircleHasResolution()
	{
		var mesh = Mesh.Circle(1, 32);
		Assert.Equal(32, mesh.Positions.Length);
		Assert.All(mesh.Positions, p => Assert.Equal(1f, p.Length(), precision: 5));
		Assert.Equal(30 * 3, mesh.Indices!.Length);
		AssertCounterClockwise(mesh);
		Assert.All(mesh.Uvs!, uv => Assert.True(uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1));
	}

	[Fact]
	public void TriangleIsCounterClockwiseEitherWay()
	{
		AssertCounterClockwise(Mesh.Triangle(new(0, 0), new(1, 0), new(0, 1)));
		var clockwise = Mesh.Triangle(new(0, 0), new(0, 1), new(1, 0));
		AssertCounterClockwise(clockwise);
		// The top vertex has v = 0.
		Assert.Equal(Vector2.Zero, clockwise.Uvs![Array.IndexOf(clockwise.Positions, new Vector3(0, 1, 0))]);
		Assert.All(Mesh.Triangle(new(0, 0), new(1, 0), new(2, 0)).Uvs!, uv => Assert.False(float.IsNaN(uv.X + uv.Y)));
	}

	[Fact]
	public void RegularPolygonStartsAtTheTop()
	{
		var mesh = Mesh.RegularPolygon(2, 4);
		Assert.Equal(4, mesh.Positions.Length);
		Assert.Equal(2f, mesh.Positions[0].Y, precision: 5);
		Assert.Equal(0f, mesh.Positions[0].X, precision: 5);
		AssertCounterClockwise(mesh);
		Assert.Throws<ArgumentOutOfRangeException>(() => Mesh.RegularPolygon(1, 2));
	}
}
