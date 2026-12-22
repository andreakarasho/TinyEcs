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

	/// <summary>Two triangles that share the edge from (0,0,0) to (0,0,1): one faces +Y, the other +X.</summary>
	static Mesh Fold() => new()
	{
		Positions = [new(0, 0, 0), new(0, 0, 1), new(-1, 0, 0), new(0, -1, 0)],
		Indices = [0, 2, 1, 0, 1, 3],
	};

	static void AssertClose(Vector3 expected, Vector3 actual) =>
		Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");

	[Fact]
	public void SmoothWithIndices()
	{
		var mesh = Fold();
		mesh.ComputeNormals();
		var halfway = Vector3.Normalize(new(1, 1, 0));
		AssertClose(halfway, mesh.Normals![0]);
		AssertClose(halfway, mesh.Normals[1]);
		AssertClose(Vector3.UnitY, mesh.Normals[2]);
		AssertClose(Vector3.UnitX, mesh.Normals[3]);

		mesh.Positions = [.. mesh.Indices!.Select(i => mesh.Positions[i])];
		mesh.Indices = null;
		mesh.ComputeNormals();
		Assert.Equal(6, mesh.Normals.Length);
		for (var i = 0; i < 6; i++)
			AssertClose(i < 3 ? Vector3.UnitY : Vector3.UnitX, mesh.Normals[i]);
	}

	[Fact]
	public void SmoothNormalsAreWeightedByArea()
	{
		var mesh = Fold();
		mesh.Positions[3] = new(0, -3, 0);
		mesh.ComputeNormals();
		AssertClose(Vector3.Normalize(new(3, 1, 0)), mesh.Normals![0]);
	}

	[Fact]
	public void DegenerateTriangleGivesNoNaN()
	{
		foreach (var indices in new uint[]?[] { [0, 1, 2], null })
		{
			var mesh = new Mesh { Positions = [Vector3.One, Vector3.One, Vector3.One], Uvs = new Vector2[3], Indices = indices };
			mesh.ComputeNormals();
			Assert.All(mesh.Normals!, n => Assert.True(float.IsFinite(n.X + n.Y + n.Z)));
			mesh.GenerateTangents();
			Assert.All(mesh.Tangents!, t => Assert.Equal(1, t.AsVector3().Length(), precision: 4));
		}
	}

	[Fact]
	public void PlaneTangents()
	{
		var mesh = Mesh.Plane3d(2, 3, 1);
		mesh.GenerateTangents();
		for (var i = 0; i < mesh.Tangents!.Length; i++)
		{
			var tangent = mesh.Tangents[i];
			AssertClose(Vector3.UnitX, tangent.AsVector3());
			// V grows towards +Z, and the bitangent is up in the image.
			AssertClose(-Vector3.UnitZ, tangent.W * Vector3.Cross(mesh.Normals![i], tangent.AsVector3()));
		}
	}

	[Fact]
	public void MirroredUvsFlipW()
	{
		var mesh = Mesh.Plane3d();
		mesh.GenerateTangents();
		var w = mesh.Tangents![0].W;

		mesh.Uvs = [.. mesh.Uvs!.Select(uv => new Vector2(1 - uv.X, uv.Y))];
		mesh.GenerateTangents();
		Assert.All(mesh.Tangents, t =>
		{
			AssertClose(-Vector3.UnitX, t.AsVector3());
			Assert.Equal(-w, t.W);
		});
	}

	[Fact]
	public void TangentsAreWeightedByAngle()
	{
		// At the shared vertex: 90 degrees with U along +X, 45 degrees with U along +Y.
		var mesh = new Mesh
		{
			Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(-1, 0, 0), new(-1, -1, 0)],
			Uvs = [new(0, 0), new(1, 0), new(0, 1), new(0, 1), new(-1, 1)],
			Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ],
			Indices = [0, 1, 2, 0, 3, 4],
		};
		mesh.GenerateTangents();
		AssertClose(Vector3.Normalize(new(2, 1, 0)), mesh.Tangents![0].AsVector3());
	}

	[Fact]
	public void TangentsWithoutUvsThrow()
	{
		var mesh = Mesh.Plane3d();
		mesh.Uvs = null;
		Assert.Throws<InvalidOperationException>(mesh.GenerateTangents);
		mesh = Mesh.Plane3d();
		mesh.Normals = null;
		Assert.Throws<InvalidOperationException>(mesh.GenerateTangents);
		Assert.Null(mesh.Tangents);
	}

	[Fact]
	public void CollapsedUvsGiveAUnitTangent()
	{
		foreach (var (mesh, u) in new[] { (Mesh.Plane3d(), 0), (Mesh.Cuboid(), 0), (Mesh.Sphere(), 0), (Mesh.Cuboid(), float.NaN) })
		{
			Array.Fill(mesh.Uvs!, new(u));
			mesh.GenerateTangents();
			for (var i = 0; i < mesh.Tangents!.Length; i++)
			{
				var tangent = mesh.Tangents[i].AsVector3();
				Assert.Equal(1, tangent.Length(), precision: 4);
				Assert.Equal(0, Vector3.Dot(tangent, mesh.Normals![i]), precision: 4);
			}
		}
	}

	[Fact]
	public void MalformedMeshThrows()
	{
		static void AssertThrows(Action<Mesh> damage, bool normals = true)
		{
			var mesh = Mesh.Plane3d();
			mesh.GenerateTangents();
			damage(mesh);
			var before = (mesh.Positions, mesh.Normals, mesh.Uvs, mesh.Tangents, mesh.Indices);
			var values = (Normals: mesh.Normals!.ToArray(), Tangents: mesh.Tangents!.ToArray());
			if (normals)
				Assert.Throws<InvalidOperationException>(mesh.ComputeNormals);
			Assert.Throws<InvalidOperationException>(mesh.GenerateTangents);
			Assert.Equal(before, (mesh.Positions, mesh.Normals, mesh.Uvs, mesh.Tangents, mesh.Indices));
			Assert.Equal(values.Normals, mesh.Normals);
			Assert.Equal(values.Tangents, mesh.Tangents);
			if (!normals)
			{
				mesh.ComputeNormals();
				Assert.All(mesh.Normals!, n => AssertClose(Vector3.UnitY, n));
				Assert.Equal(4, mesh.Normals!.Length);
			}
		}

		AssertThrows(m => m.Indices![^1] = 4);
		AssertThrows(m => m.Indices![^1] = uint.MaxValue);
		AssertThrows(m => m.Indices = [0, 1]);
		// Four positions are no whole number of triangles.
		AssertThrows(m => m.Indices = null);
		// ComputeNormals replaces the normals and does not read the UVs.
		AssertThrows(m => m.Normals = [Vector3.UnitY], normals: false);
		AssertThrows(m => m.Uvs = [Vector2.Zero], normals: false);
	}
}
