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

	/// <summary>
	/// Two quads facing +Z that share the edge on the X axis, where U is 0 and grows to both sides; V is along +X.
	/// With <paramref name="shear"/> U leans towards +X on both sides, so the two do not quite cancel.
	/// </summary>
	[Theory, InlineData(0f), InlineData(0.01f), InlineData(-0.2f)]
	public void MirroredSeamKeepsItsDirection(float shear)
	{
		var mesh = new Mesh
		{
			Positions = [new(0, -1, 0), new(1, -1, 0), new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 1, 0)],
			Indices = [0, 1, 3, 0, 3, 2, 2, 3, 4, 3, 5, 4],
		};
		mesh.Uvs = [.. mesh.Positions.Select(p => new Vector2(MathF.Abs(p.Y), p.X - shear * MathF.Abs(p.Y)))];
		mesh.ComputeNormals();
		mesh.GenerateTangents();

		// Not on the seam: along U.
		AssertClose(Vector3.Normalize(new(shear, -1, 0)), mesh.Tangents![0].AsVector3());
		AssertClose(Vector3.Normalize(new(shear, 1, 0)), mesh.Tangents[5].AsVector3());
		foreach (var tangent in mesh.Tangents[2..4])
		{
			Assert.Equal(1, MathF.Abs(tangent.Y), precision: 4);
			AssertClose(-Vector3.UnitX, tangent.W * Vector3.Cross(Vector3.UnitZ, tangent.AsVector3()));
		}
		// Turned around between them, the tangent would be zero in the middle of the edge.
		Assert.Equal(mesh.Tangents[2], mesh.Tangents[3]);
	}

	/// <summary>Around a sharp edge most of U cancels too, but there it says which way the texture runs.</summary>
	[Theory, InlineData(1f), InlineData(-1f)]
	public void SharpEdgeKeepsTheDirectionOfU(float u)
	{
		// A steep roof with its ridge along Z, U across it.
		var mesh = new Mesh
		{
			Positions = [new(-1, -4, 0), new(-1, -4, 1), new(0, 0, 0), new(0, 0, 1), new(1, -4, 0), new(1, -4, 1)],
			Indices = [0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4],
		};
		mesh.Uvs = [.. mesh.Positions.Select(p => new Vector2(u * p.X, p.Z))];
		mesh.ComputeNormals();
		mesh.Normals![2] = mesh.Normals[3] = Vector3.UnitY;
		mesh.GenerateTangents();
		foreach (var tangent in mesh.Tangents![2..4])
		{
			AssertClose(u * Vector3.UnitX, tangent.AsVector3());
			Assert.Equal(u, tangent.W);
		}
	}

	[Fact]
	public void EdgeOfAFlatFinTurnsAcrossV()
	{
		// Two sides back to back that share the upper edge, along X. U runs up one side and down the other: it cancels out.
		var mesh = new Mesh
		{
			Positions = [new(0, -1, 0), new(1, -1, 0), new(0, 0, 0), new(1, 0, 0), new(0, -1, 0), new(1, -1, 0)],
			Uvs = [new(-1, 0), new(-1, 1), new(0, 0), new(0, 1), new(1, 0), new(1, 1)],
			Normals = [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitY, -Vector3.UnitZ, -Vector3.UnitZ],
			Indices = [0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4],
		};
		mesh.GenerateTangents();
		Assert.All(mesh.Tangents![2..4], t => Assert.Equal(1, MathF.Abs(t.Z), precision: 4));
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
		AssertThrows(m => m.Positions = null!);
		AssertThrows(m => (m.Positions, m.Normals, m.Uvs, m.Indices) = (null!, [], [], null));
		// ComputeNormals replaces the normals and does not read the UVs.
		AssertThrows(m => m.Normals = [Vector3.UnitY], normals: false);
		AssertThrows(m => m.Uvs = [Vector2.Zero], normals: false);
	}

	[Fact]
	public void WeightsAddUpToOne()
	{
		static (VertexJoints Joints, int[] Weights) Pack(Vector4 weights)
		{
			// What a former mesh left in the list must not stay.
			List<MeshJoints> packed = [default, default];
			MeshJoints.Pack(new() { Positions = new Vector3[1], Joints = [new(5, 6, 7, 8)], JointWeights = [weights] }, packed);
			var one = Assert.Single(packed);
			return (one.Joints, [one.WeightA, one.WeightB, one.WeightC, one.WeightD]);
		}

		var (joints, bits) = Pack(new(0.1f, 0.2f, 0.3f, 0));
		Assert.Equal((new(5, 6, 7, 0), 65535), (joints, bits.Sum()));
		for (var i = 0; i < 4; i++)
			Assert.InRange(bits[i], ShareOf(i) - 1, ShareOf(i) + 1);
		static double ShareOf(int i) => 65535 * new[] { 1, 2, 3, 0 }[i] / 6.0;

		const float Huge = float.MaxValue, Tiny = float.Epsilon, None = float.NaN, Endless = float.PositiveInfinity;
		foreach (var nothing in new Vector4[] { default, new(None), new(-1), new(Endless), new(None, -1, -Endless, 0) })
		{
			(joints, bits) = Pack(nothing);
			Assert.Equal(new(5, 0, 0, 0), joints);
			Assert.Equal([65535, 0, 0, 0], bits);
		}
		(joints, bits) = Pack(new(None, 0.5f, -3, Endless));
		Assert.Equal(new(0, 6, 0, 0), joints);
		Assert.Equal([0, 65535, 0, 0], bits);
		// So little that nothing of it is left in 16 bits.
		(joints, bits) = Pack(new(1, 0, 1e-6f, 0));
		Assert.Equal(new(5, 0, 0, 0), joints);
		Assert.Equal([65535, 0, 0, 0], bits);
		foreach (var same in new[] { Huge, Tiny, 1 })
			Assert.Equal([16383, 16384, 16384, 16384], Pack(new(same)).Weights.Order());

		var random = new Random(6);
		for (var n = 0; n < 1000; n++)
		{
			float[] weights = [random.NextSingle(), random.NextSingle(), random.NextSingle(), random.Next(2) * random.NextSingle()];
			(_, bits) = Pack(new(weights));
			Assert.Equal(65535, bits.Sum());
			// Half for rounding, and the largest takes what that leaves of the three others.
			for (var i = 0; i < 4; i++)
				Assert.InRange(bits[i] - 65535 * (double)weights[i] / weights.Sum(weight => (double)weight), -1.51, 1.51);
		}
	}

	[Fact]
	public void JointsNeedWeights()
	{
		static string? Check(int? joints, int? weights) => new Mesh
		{
			Positions = new Vector3[3], Joints = joints is { } j ? new VertexJoints[j] : null, JointWeights = weights is { } w ? new Vector4[w] : null,
		}.Check();
		Assert.Null(Check(null, null));
		Assert.Null(Check(3, 3));
		Assert.Equal("The mesh has joints but no joint weights.", Check(3, null));
		Assert.Equal("The mesh has joint weights but no joints.", Check(null, 3));
		Assert.Equal("The mesh has 3 positions but 2 joints.", Check(2, 3));
		Assert.Equal("The mesh has 3 positions but 4 joint weights.", Check(3, 4));
		Assert.Equal("The mesh has 3 positions but 0 joints.", Check(0, 0));
		Assert.Null(new Mesh { Joints = [], JointWeights = [] }.Check());
	}
}
