using System.Numerics;

namespace TinyEcs.Bevy.Render;

public sealed partial class Mesh
{
	/// <summary>A box centred on the origin. Every face shows the whole texture.</summary>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Cuboid(float x = 1, float y = 1, float z = 1)
	{
		(x, y, z) = (x / 2, y / 2, z / 2);
		var shape = new ShapeBuilder();

		void Face(Vector3 normal, (Vector3 At, Vector2 Uv) a, (Vector3 At, Vector2 Uv) b, (Vector3 At, Vector2 Uv) c, (Vector3 At, Vector2 Uv) d)
		{
			var first = shape.Vertex(a.At, normal, a.Uv);
			shape.Vertex(b.At, normal, b.Uv);
			shape.Vertex(c.At, normal, c.Uv);
			shape.Vertex(d.At, normal, d.Uv);
			shape.Triangle(first, first + 1, first + 2);
			shape.Triangle(first + 2, first + 3, first);
		}

		Face(Vector3.UnitZ, (new(-x, -y, z), new(0, 0)), (new(x, -y, z), new(1, 0)), (new(x, y, z), new(1, 1)), (new(-x, y, z), new(0, 1)));
		Face(-Vector3.UnitZ, (new(-x, y, -z), new(1, 0)), (new(x, y, -z), new(0, 0)), (new(x, -y, -z), new(0, 1)), (new(-x, -y, -z), new(1, 1)));
		Face(Vector3.UnitX, (new(x, -y, -z), new(0, 0)), (new(x, y, -z), new(1, 0)), (new(x, y, z), new(1, 1)), (new(x, -y, z), new(0, 1)));
		Face(-Vector3.UnitX, (new(-x, -y, z), new(1, 0)), (new(-x, y, z), new(0, 0)), (new(-x, y, -z), new(0, 1)), (new(-x, -y, -z), new(1, 1)));
		Face(Vector3.UnitY, (new(x, y, -z), new(1, 0)), (new(-x, y, -z), new(0, 0)), (new(-x, y, z), new(0, 1)), (new(x, y, z), new(1, 1)));
		Face(-Vector3.UnitY, (new(x, -y, z), new(0, 0)), (new(-x, -y, z), new(1, 0)), (new(-x, -y, -z), new(1, 1)), (new(x, -y, -z), new(0, 1)));
		return shape.Build();
	}

	/// <summary>
	/// A sphere made from an icosahedron, its triangles all of about the same size, its poles on Y.
	/// </summary>
	/// <param name="radius">The radius.</param>
	/// <param name="subdivisions">How many vertices are added on each edge of the icosahedron, 0 to 79.</param>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Sphere(float radius = 0.5f, int subdivisions = 5)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(subdivisions);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(subdivisions, 80);

		var shape = new ShapeBuilder();
		var shared = new Dictionary<(Vector3, float), uint>();
		var parts = subdivisions + 1;

		Vector3 north = Vector3.UnitY, south = -Vector3.UnitY;
		ReadOnlySpan<Vector3> upper =
		[
			new(0.8944272f, 0.4472136f, 0),
			new(0.2763932f, 0.4472136f, 0.8506508f),
			new(-0.7236068f, 0.4472136f, 0.5257311f),
			new(-0.7236068f, 0.4472136f, -0.5257311f),
			new(0.2763932f, 0.4472136f, -0.8506508f),
		];
		for (var i = 0; i < 5; i++)
		{
			var (upper0, upper1) = (upper[i], upper[(i + 1) % 5]);
			var (lower0, lower1) = (-upper[(i + 3) % 5], -upper[(i + 4) % 5]);
			Face(north, upper1, upper0);
			Face(lower0, upper0, upper1);
			Face(upper1, lower1, lower0);
			Face(south, lower0, lower1);
		}
		return shape.Build();

		void Face(Vector3 a, Vector3 b, Vector3 c)
		{
			for (var row = 0; row < parts; row++)
			{
				var (left, right) = (Arc(a, b, row, parts), Arc(a, c, row, parts));
				var (nextLeft, nextRight) = (Arc(a, b, row + 1, parts), Arc(a, c, row + 1, parts));
				for (var i = 0; i <= row; i++)
				{
					var (at, below) = (Arc(left, right, i, row), Arc(nextLeft, nextRight, i + 1, row + 1));
					Part(at, Arc(nextLeft, nextRight, i, row + 1), below);
					if (i < row)
						Part(at, below, Arc(left, right, i + 1, row));
				}
			}
		}

		// U jumps from 1 to 0 at the half plane z = 0, x < 0. No row of edges lies there, so triangles are cut along it.
		void Part(Vector3 a, Vector3 b, Vector3 c)
		{
			for (var i = 0; i < 3; i++)
			{
				if (a.Z * b.Z < 0 && a.X + b.X < 0)
				{
					var cut = Vector3.Normalize(a * MathF.Abs(b.Z) + b * MathF.Abs(a.Z)) with { Z = 0 };
					Part(a, cut, c);
					Part(cut, b, c);
					return;
				}
				(a, b, c) = (b, c, a);
			}

			var seam = a.Z + b.Z + c.Z > 0 ? 0f : 1f;
			var (ua, ub, uc) = (U(a, seam), U(b, seam), U(c, seam));
			// A pole has every U: each triangle there gets its own vertex, in the middle of the other two.
			if (IsPole(a))
				ua = (ub + uc) / 2;
			else if (IsPole(b))
				ub = (uc + ua) / 2;
			else if (IsPole(c))
				uc = (ua + ub) / 2;
			shape.Triangle(Vertex(a, ua), Vertex(b, ub), Vertex(c, uc));
		}

		uint Vertex(Vector3 at, float u)
		{
			if (!shared.TryGetValue((at, u), out var vertex))
			{
				vertex = shape.Vertex(at * radius, at, new(u, MathF.Acos(Math.Clamp(at.Y, -1, 1)) / MathF.PI));
				shared.Add((at, u), vertex);
			}
			return vertex;
		}

		static bool IsPole(Vector3 at) => at.X == 0 && at.Z == 0;

		static float U(Vector3 at, float seam) =>
			at.Z == 0 && at.X < 0 ? seam : 0.5f - MathF.Atan2(at.Z, at.X) / MathF.Tau;

		// The same bits from either end, so that neighbouring faces share their vertices.
		static Vector3 Arc(Vector3 from, Vector3 to, int step, int steps)
		{
			if (step == 0)
				return from;
			if (step == steps)
				return to;
			var angle = 2 * MathF.Asin(Vector3.Distance(from, to) / 2) / steps;
			return Vector3.Normalize(from * MathF.Sin((steps - step) * angle) + to * MathF.Sin(step * angle));
		}
	}

	/// <summary>A sphere made of <paramref name="sectors"/> around and <paramref name="stacks"/> from pole to pole; its poles are on Z.</summary>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh UvSphere(float radius = 0.5f, int sectors = 32, int stacks = 18)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(sectors, 3);
		ArgumentOutOfRangeException.ThrowIfLessThan(stacks, 2);

		var shape = new ShapeBuilder();
		for (var stack = 0; stack <= stacks; stack++)
		{
			var (z, ring) = MathF.SinCos(MathF.PI / 2 - stack * MathF.PI / stacks);
			for (var sector = 0; sector <= sectors; sector++)
			{
				var (sin, cos) = Around(sector, sectors);
				var normal = new Vector3(ring * cos, ring * sin, z);
				shape.Vertex(normal * radius, normal, new((float)sector / sectors, (float)stack / stacks));
			}
		}

		var columns = (uint)sectors + 1;
		for (var stack = 0u; stack < stacks; stack++)
			shape.Strip(stack * columns, (stack + 1) * columns, sectors, firstIsPole: stack == 0, secondIsPole: stack == stacks - 1);
		return shape.Build();
	}

	/// <summary>A rectangle on the XZ plane, centred on the origin, facing +Y.</summary>
	/// <param name="width">The size along X.</param>
	/// <param name="depth">The size along Z.</param>
	/// <param name="subdivisions">How many rows of vertices are added between the sides, both ways, 0 to 18917.</param>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Plane3d(float width = 1, float depth = 1, int subdivisions = 0)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(subdivisions);
		// With more, the indices do not fit an array: 6 * (subdivisions + 1)^2.
		ArgumentOutOfRangeException.ThrowIfGreaterThan(subdivisions, 18_917);

		var shape = new ShapeBuilder();
		var parts = subdivisions + 1;
		for (var z = 0; z <= parts; z++)
		{
			for (var x = 0; x <= parts; x++)
			{
				var uv = new Vector2(x, z) / parts;
				shape.Vertex(new((uv.X - 0.5f) * width, 0, (uv.Y - 0.5f) * depth), Vector3.UnitY, uv);
			}
		}

		var columns = (uint)parts + 1;
		for (var z = 0u; z < parts; z++)
			shape.Strip(z * columns, (z + 1) * columns, parts);
		return shape.Build();
	}

	/// <summary>A cylinder along Y, centred on the origin, with both caps.</summary>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Cylinder(float radius = 0.5f, float height = 1, int resolution = 32)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(resolution, 3);

		var shape = new ShapeBuilder();
		for (var ring = 0; ring < 2; ring++)
		{
			for (var i = 0; i <= resolution; i++)
			{
				var (sin, cos) = Around(i, resolution);
				shape.Vertex(new(radius * cos, (ring - 0.5f) * height, radius * sin), new(cos, 0, sin), new((float)i / resolution, ring));
			}
		}
		shape.Strip(0, (uint)resolution + 1, resolution);
		shape.Cap(radius, height / 2, resolution, up: true);
		shape.Cap(radius, -height / 2, resolution, up: false);
		return shape.Build();
	}

	/// <summary>A cylinder along Y with half a sphere on both ends, centred on the origin.</summary>
	/// <param name="radius">The radius.</param>
	/// <param name="length">The length of the cylinder, without the half spheres.</param>
	/// <param name="longitudes">How many sides it has around.</param>
	/// <param name="latitudes">How many rows of triangles both half spheres have together; an odd number counts as one less.</param>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Capsule3d(float radius = 0.5f, float length = 1, int longitudes = 32, int latitudes = 16)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(longitudes, 3);
		ArgumentOutOfRangeException.ThrowIfLessThan(latitudes, 2);

		var shape = new ShapeBuilder();
		var rows = latitudes / 2;
		var columns = (uint)longitudes + 1;
		// The share of V of one half sphere.
		var total = length + 2 * radius;
		var capV = total == 0 ? 0.5f : radius / total;

		Pole(1);
		var firstRing = (uint)longitudes;
		for (var row = 1; row <= rows; row++)
			Ring(row, length / 2, float.Lerp(1, 1 - capV, (float)row / rows));
		for (var row = 0; row < rows; row++)
			Ring(rows + row, -length / 2, float.Lerp(capV, 0, (float)row / rows));
		var lastRing = firstRing + (uint)(2 * rows - 1) * columns;
		var southPole = lastRing + columns;
		Pole(-1);

		for (var i = 0u; i < longitudes; i++)
			shape.Triangle(i, firstRing + i, firstRing + i + 1);
		for (var ring = firstRing; ring < lastRing; ring += columns)
			shape.Strip(ring, ring + columns, longitudes);
		for (var i = 0u; i < longitudes; i++)
			shape.Triangle(southPole + i, lastRing + i + 1, lastRing + i);
		return shape.Build();

		void Pole(float side)
		{
			for (var i = 0; i < longitudes; i++)
				shape.Vertex(new(0, side * (length / 2 + radius), 0), new(0, side, 0), new(1 - (i + 0.5f) / longitudes, (side + 1) / 2));
		}

		void Ring(int row, float middle, float v)
		{
			var (ring, y) = MathF.SinCos(row * (MathF.PI / 2) / rows);
			for (var i = 0; i <= longitudes; i++)
			{
				var (sin, cos) = Around(i, longitudes);
				var normal = new Vector3(ring * cos, y, -ring * sin);
				shape.Vertex(normal * radius + new Vector3(0, middle, 0), normal, new(1 - (float)i / longitudes, v));
			}
		}
	}

	/// <summary>
	/// A cone along Y, its tip up, centred on the origin. The normal of the tip is zero: no direction is right for all
	/// sides, and what is interpolated from it keeps the direction of the base.
	/// </summary>
	/// <remarks>Sizes are not checked: negative ones can turn the mesh inside out.</remarks>
	public static Mesh Cone(float radius = 0.5f, float height = 1, int resolution = 32)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(resolution, 3);

		var shape = new ShapeBuilder();
		var tip = shape.Vertex(new(0, height / 2, 0), Vector3.Zero, new(0.5f, 0.5f));
		for (var i = 0; i < resolution; i++)
		{
			var (sin, cos) = Around(i, resolution);
			var normal = NormalizeOrZero(new(height * cos, radius, height * sin));
			shape.Vertex(new(radius * cos, -height / 2, radius * sin), normal, new(0.5f + cos / 2, 0.5f + sin / 2));
		}
		for (var i = 0; i < resolution; i++)
			shape.Triangle(tip, (uint)((i + 1) % resolution) + 1, (uint)i + 1);
		shape.Cap(radius, -height / 2, resolution, up: false);
		return shape.Build();
	}

	/// <summary>A ring around Y, centred on the origin.</summary>
	/// <param name="innerRadius">The radius of the hole.</param>
	/// <param name="outerRadius">The radius of the whole.</param>
	/// <param name="minorResolution">How many sides the tube has.</param>
	/// <param name="majorResolution">Of how many pieces the ring is made.</param>
	/// <remarks>Sizes are not checked: negative ones, or an inner radius above the outer one, turn the mesh inside out.</remarks>
	public static Mesh Torus(float innerRadius = 0.5f, float outerRadius = 1, int minorResolution = 24, int majorResolution = 32)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(minorResolution, 3);
		ArgumentOutOfRangeException.ThrowIfLessThan(majorResolution, 3);

		var shape = new ShapeBuilder();
		var tube = (outerRadius - innerRadius) / 2;
		var ring = innerRadius + tube;
		for (var segment = 0; segment <= majorResolution; segment++)
		{
			var (sinRing, cosRing) = Around(segment, majorResolution);
			for (var side = 0; side <= minorResolution; side++)
			{
				var (sin, cos) = Around(side, minorResolution);
				var normal = new Vector3(cos * cosRing, sin, cos * sinRing);
				var middle = new Vector3(ring * cosRing, 0, ring * sinRing);
				shape.Vertex(middle + tube * normal, normal, new((float)segment / majorResolution, (float)side / minorResolution));
			}
		}

		var columns = (uint)minorResolution + 1;
		for (var segment = 0u; segment < majorResolution; segment++)
			shape.Strip((segment + 1) * columns, segment * columns, minorResolution);
		return shape.Build();
	}

	/// <summary>The last step gives exactly what the first one does, so that a seam has no gap.</summary>
	private static (float Sin, float Cos) Around(int step, int steps) => MathF.SinCos(step % steps * MathF.Tau / steps);

	private sealed class ShapeBuilder
	{
		private readonly List<Vector3> _positions = [];
		private readonly List<Vector3> _normals = [];
		private readonly List<Vector2> _uvs = [];
		private readonly List<uint> _indices = [];

		public uint Vertex(Vector3 position, Vector3 normal, Vector2 uv)
		{
			_positions.Add(position);
			_normals.Add(normal);
			_uvs.Add(uv);
			return (uint)_positions.Count - 1;
		}

		public void Triangle(uint a, uint b, uint c)
		{
			_indices.Add(a);
			_indices.Add(b);
			_indices.Add(c);
		}

		/// <summary>
		/// The quads between two rows of <paramref name="columns"/> + 1 vertices. Seen from the front, with the first row
		/// on top, the columns go to the right. All vertices of a pole are at one point.
		/// </summary>
		public void Strip(uint first, uint second, int columns, bool firstIsPole = false, bool secondIsPole = false)
		{
			for (var i = 0; i < columns; i++, first++, second++)
			{
				if (!firstIsPole)
					Triangle(first, second, first + 1);
				if (!secondIsPole)
					Triangle(first + 1, second, second + 1);
			}
		}

		/// <summary>A flat disc across Y.</summary>
		public void Cap(float radius, float y, int resolution, bool up)
		{
			var first = (uint)_positions.Count;
			for (var i = 0; i < resolution; i++)
			{
				var (sin, cos) = Around(i, resolution);
				Vertex(new(radius * cos, y, radius * sin), up ? Vector3.UnitY : -Vector3.UnitY, new((1 + cos) / 2, (1 - sin) / 2));
			}
			for (var i = first + 1; i < first + resolution - 1; i++)
				Triangle(first, up ? i + 1 : i, up ? i : i + 1);
		}

		public Mesh Build() => new()
		{
			Positions = [.. _positions],
			Normals = [.. _normals],
			Uvs = [.. _uvs],
			Indices = [.. _indices],
		};
	}
}
