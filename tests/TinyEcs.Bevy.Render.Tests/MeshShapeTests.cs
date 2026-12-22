using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

public class MeshShapeTests
{
	/// <param name="Size">The extents of its bounds; null when so few sides do not reach them.</param>
	/// <param name="Wraps">U runs once around the shape, so it has a seam.</param>
	sealed record Shape(Func<Mesh> Build, Vector3? Size, bool Wraps = false, bool Closed = true, float RingRadius = 0);

	static readonly Dictionary<string, Shape> _shapes = new()
	{
		["Cuboid"] = new(() => Mesh.Cuboid(), Vector3.One),
		["Sphere"] = new(() => Mesh.Sphere(), null, Wraps: true),
		["UvSphere"] = new(() => Mesh.UvSphere(), Vector3.One, Wraps: true),
		["Plane3d"] = new(() => Mesh.Plane3d(), new(1, 0, 1), Closed: false),
		["Cylinder"] = new(() => Mesh.Cylinder(), Vector3.One, Wraps: true),
		["Capsule3d"] = new(() => Mesh.Capsule3d(), new(1, 2, 1), Wraps: true),
		["Cone"] = new(() => Mesh.Cone(), Vector3.One),
		["Torus"] = new(() => Mesh.Torus(), new(2, 0.5f, 2), Wraps: true, RingRadius: 0.75f),

		// Other sizes, and the fewest sides.
		["Cuboid 1 2 3"] = new(() => Mesh.Cuboid(1, 2, 3), new(1, 2, 3)),
		["Sphere 0"] = new(() => Mesh.Sphere(2, 0), null, Wraps: true),
		["Sphere 1"] = new(() => Mesh.Sphere(2, 1), null, Wraps: true),
		["Sphere 8"] = new(() => Mesh.Sphere(2, 8), null, Wraps: true),
		["Sphere 79"] = new(() => Mesh.Sphere(2, 79), null, Wraps: true),
		["UvSphere 3 2"] = new(() => Mesh.UvSphere(2, 3, 2), null, Wraps: true),
		["Plane3d 2 3 4"] = new(() => Mesh.Plane3d(2, 3, 4), new(2, 0, 3), Closed: false),
		["Cylinder 3"] = new(() => Mesh.Cylinder(2, 5, 3), null, Wraps: true),
		["Capsule3d 3 2"] = new(() => Mesh.Capsule3d(2, 5, 3, 2), null, Wraps: true),
		["Capsule3d 8 5"] = new(() => Mesh.Capsule3d(2, 5, 8, 5), new(4, 9, 4), Wraps: true),
		["Cone 3"] = new(() => Mesh.Cone(2, 5, 3), null),
		["Torus 3 12"] = new(() => Mesh.Torus(1, 3, 3, 12), null, Wraps: true, RingRadius: 2),
	};

	public static IEnumerable<object[]> Shapes => _shapes.Keys.Select(name => new object[] { name });

	static IEnumerable<(int A, int B, int C)> Triangles(Mesh mesh)
	{
		var indices = mesh.Indices!;
		Assert.NotEmpty(indices);
		for (var i = 0; i < indices.Length; i += 3)
			yield return ((int)indices[i], (int)indices[i + 1], (int)indices[i + 2]);
	}

	static Vector3 FaceNormal(Mesh mesh, (int A, int B, int C) t)
	{
		var a = mesh.Positions[t.A];
		return Vector3.Normalize(Vector3.Cross(mesh.Positions[t.B] - a, mesh.Positions[t.C] - a));
	}

	[Theory, MemberData(nameof(Shapes))]
	public void FacesOutward(string name)
	{
		var shape = _shapes[name];
		var mesh = shape.Build();
		foreach (var t in Triangles(mesh))
		{
			var centroid = (mesh.Positions[t.A] + mesh.Positions[t.B] + mesh.Positions[t.C]) / 3;
			var inside = shape.RingRadius > 0
				? Vector3.Normalize(centroid with { Y = 0 }) * shape.RingRadius
				: shape.Closed ? Vector3.Zero : -Vector3.UnitY;
			Assert.True(Vector3.Dot(FaceNormal(mesh, t), centroid - inside) > 0, $"triangle {t}");
		}
	}

	[Theory, MemberData(nameof(Shapes))]
	public void NormalsAreRight(string name)
	{
		var mesh = _shapes[name].Build();
		Assert.Equal(mesh.Positions.Length, mesh.Normals!.Length);

		// The tip of a cone has no normal, as in Bevy.
		var tip = name.StartsWith("Cone") ? 0 : -1;
		if (tip == 0)
			Assert.Equal(Vector3.Zero, mesh.Normals[tip]);
		for (var i = 0; i < mesh.Normals.Length; i++)
		{
			if (i != tip)
				Assert.InRange(mesh.Normals[i].Length(), 1 - 1e-4f, 1 + 1e-4f);
		}

		foreach (var t in Triangles(mesh))
		{
			var normal = FaceNormal(mesh, t);
			foreach (var corner in new[] { t.A, t.B, t.C })
			{
				if (corner != tip)
					Assert.True(Vector3.Dot(mesh.Normals[corner], normal) > 0, $"triangle {t}, vertex {corner}");
			}
		}
	}

	[Theory, MemberData(nameof(Shapes))]
	public void IsClosed(string name)
	{
		var shape = _shapes[name];
		if (!shape.Closed)
			return;

		var mesh = shape.Build();
		(int, int, int) Key(int vertex)
		{
			var p = mesh.Positions[vertex] * 1e4f;
			return ((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z));
		}

		var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
		foreach (var t in Triangles(mesh))
		{
			foreach (var (from, to) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) })
			{
				var (a, b) = (Key(from), Key(to));
				Assert.NotEqual(a, b);
				var edge = a.CompareTo(b) < 0 ? (a, b) : (b, a);
				edges[edge] = edges.GetValueOrDefault(edge) + 1;
			}
		}
		Assert.All(edges, e => Assert.Equal(2, e.Value));
	}

	[Theory, MemberData(nameof(Shapes))]
	public void HasTheSize(string name)
	{
		var mesh = _shapes[name].Build();
		if (name.StartsWith("Sphere"))
		{
			var radius = name == "Sphere" ? 0.5f : 2;
			Assert.All(mesh.Positions, p => Assert.InRange(p.Length(), radius - 1e-4f, radius + 1e-4f));
			Assert.Contains(new Vector3(0, radius, 0), mesh.Positions);
			Assert.Contains(new Vector3(0, -radius, 0), mesh.Positions);
		}
		if (_shapes[name].Size is not { } size)
			return;

		var min = mesh.Positions.Aggregate(Vector3.Min);
		var max = mesh.Positions.Aggregate(Vector3.Max);
		Assert.True(Vector3.Distance(max, size / 2) < 1e-4f, $"max {max}");
		Assert.True(Vector3.Distance(min, -size / 2) < 1e-4f, $"min {min}");
	}

	[Theory, MemberData(nameof(Shapes))]
	public void UvsAreInRange(string name)
	{
		var shape = _shapes[name];
		var mesh = shape.Build();
		Assert.Equal(mesh.Positions.Length, mesh.Uvs!.Length);
		Assert.All(mesh.Uvs, uv => Assert.True(uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1, $"{uv}"));
		// A face of a cuboid, a plane, a cap and a cone show the whole picture: no seam there.
		if (!shape.Wraps)
			return;

		foreach (var t in Triangles(mesh))
		{
			if (name.StartsWith("Cylinder") && mesh.Normals![t.A].Y != 0)
				continue;
			var (a, b, c) = (mesh.Uvs[t.A].X, mesh.Uvs[t.B].X, mesh.Uvs[t.C].X);
			Assert.True(MathF.Max(a, MathF.Max(b, c)) - MathF.Min(a, MathF.Min(b, c)) <= 0.5f, $"triangle {t}: {a} {b} {c}");
		}
	}

	[Theory, MemberData(nameof(Shapes))]
	public void TangentsFollowU(string name)
	{
		var mesh = _shapes[name].Build();
		mesh.GenerateTangents();

		for (var i = 0; i < mesh.Tangents!.Length; i++)
		{
			var tangent = mesh.Tangents[i].AsVector3();
			Assert.InRange(tangent.Length(), 1 - 1e-4f, 1 + 1e-4f);
			Assert.InRange(Vector3.Dot(tangent, mesh.Normals![i]), -1e-3f, 1e-3f);
			Assert.Equal(1, MathF.Abs(mesh.Tangents[i].W));
		}
		foreach (var t in Triangles(mesh))
		{
			var (e1, e2) = (mesh.Positions[t.B] - mesh.Positions[t.A], mesh.Positions[t.C] - mesh.Positions[t.A]);
			var (d1, d2) = (mesh.Uvs![t.B] - mesh.Uvs[t.A], mesh.Uvs[t.C] - mesh.Uvs[t.A]);
			var alongU = (e1 * d2.Y - e2 * d1.Y) * (d1.X * d2.Y - d2.X * d1.Y);
			// Around the tip of a cone the picture turns once, so no single tangent follows it there.
			foreach (var corner in new[] { t.A, t.B, t.C })
			{
				if (mesh.Normals![corner] != Vector3.Zero)
					Assert.True(Vector3.Dot(mesh.Tangents[corner].AsVector3(), alongU) > 0, $"triangle {t}, vertex {corner}");
			}
		}
	}

	[Fact]
	public void SphereSharesItsVertices()
	{
		var mesh = Mesh.Sphere();
		// Only the seam, two vertices for each of its points, and the poles, one for each triangle, are doubled.
		foreach (var same in mesh.Positions.Zip(mesh.Uvs!).GroupBy(v => v.First))
		{
			var pole = same.Key.X == 0 && same.Key.Z == 0;
			var seam = same.Key.Z == 0 && same.Key.X < 0;
			// The seam meets the north pole inside a triangle, which is cut in two, and the south pole along an edge.
			Assert.Equal(pole ? (same.Key.Y > 0 ? 6 : 5) : seam ? 2 : 1, same.Count());
		}
	}

	[Fact]
	public void ShrunkToNothingIsFinite()
	{
		foreach (var mesh in new[]
		{
			Mesh.Cuboid(0, 0, 0), Mesh.Sphere(0), Mesh.UvSphere(0), Mesh.Plane3d(0, 0), Mesh.Cylinder(0, 0), Mesh.Torus(0, 0),
			Mesh.Capsule3d(0, 0), Mesh.Capsule3d(0.5f, 0), Mesh.Capsule3d(0, 1), Mesh.Capsule3d(0.5f, -1),
			Mesh.Cone(0, 0), Mesh.Cone(0.5f, 0), Mesh.Cone(0, 1),
		})
		{
			mesh.GenerateTangents();
			Assert.All(mesh.Positions, p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
			Assert.All(mesh.Normals!, n => Assert.True(float.IsFinite(n.X + n.Y + n.Z)));
			Assert.All(mesh.Uvs!, uv => Assert.True(float.IsFinite(uv.X + uv.Y)));
			Assert.All(mesh.Tangents!, t => Assert.Equal(1, t.AsVector3().Length(), precision: 4));
		}
	}

	[Fact]
	public void SizesBelowTheLeastThrow()
	{
		foreach (var build in new Func<Mesh>[]
		{
			() => Mesh.Sphere(1, -1),
			() => Mesh.Sphere(1, 80),
			() => Mesh.UvSphere(1, 2, 18),
			() => Mesh.UvSphere(1, 32, 1),
			() => Mesh.Plane3d(1, 1, -1),
			() => Mesh.Plane3d(1, 1, 18_918),
			() => Mesh.Plane3d(1, 1, int.MaxValue - 1),
			() => Mesh.Plane3d(1, 1, int.MaxValue),
			() => Mesh.Cylinder(1, 1, 2),
			() => Mesh.Capsule3d(1, 1, 2, 16),
			() => Mesh.Capsule3d(1, 1, 32, 1),
			() => Mesh.Cone(1, 1, 2),
			() => Mesh.Torus(1, 2, 2, 32),
			() => Mesh.Torus(1, 2, 24, 2),
		})
			Assert.Throws<ArgumentOutOfRangeException>(build);
	}
}
