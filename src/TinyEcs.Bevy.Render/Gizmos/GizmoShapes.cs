using System.Numerics;

namespace TinyEcs.Bevy.Render;

// What has a rotation lies in the plane of X and Y before it is turned, unless it says otherwise. Angles are in radians.
public partial class Gizmos<T>
{
	private const int Resolution = 32;

	/// <summary>A line between two points.</summary>
	public void Line(Vector3 start, Vector3 end, Color color) => Add(start, end, color.ToLinear());

	/// <summary>A line between two points, at a Z of 0.</summary>
	public void Line2d(Vector2 start, Vector2 end, Color color) => Line(new(start, 0), new(end, 0), color);

	/// <summary>A rectangle around a point.</summary>
	public void Rect(Vector3 position, Quaternion rotation, Vector2 size, Color color)
		=> Quad(position, Vector3.Transform(new(size.X / 2, 0, 0), rotation), Vector3.Transform(new(0, size.Y / 2, 0), rotation), color.ToLinear());

	/// <summary>A rectangle around a point, turned counter-clockwise.</summary>
	public void Rect2d(Vector2 position, float rotation, Vector2 size, Color color) => Rect(new(position, 0), Turned(rotation), size, color);

	/// <summary>A circle around a point.</summary>
	/// <param name="resolution">The number of lines it is made of.</param>
	public void Circle(Vector3 position, Quaternion rotation, float radius, Color color, int resolution = Resolution)
		=> Arc(position, Vector3.Transform(new(radius, 0, 0), rotation), Vector3.Transform(new(0, radius, 0), rotation), MathF.Tau, resolution, color.ToLinear());

	/// <summary>A circle around a point.</summary>
	/// <param name="resolution">The number of lines it is made of.</param>
	public void Circle2d(Vector2 position, float radius, Color color, int resolution = Resolution) => Circle(new(position, 0), Quaternion.Identity, radius, color, resolution);

	/// <summary>A part of a circle around a point, which begins at the top, turned counter-clockwise, and goes on that way.</summary>
	/// <param name="angle">How far it goes; clockwise below 0. No farther than once around.</param>
	/// <param name="resolution">The number of lines a whole circle is made of.</param>
	public void Arc2d(Vector2 position, float rotation, float angle, float radius, Color color, int resolution = Resolution)
	{
		var (sin, cos) = MathF.SinCos(rotation);
		Arc(new(position, 0), new Vector3(-sin, cos, 0) * radius, new Vector3(-cos, -sin, 0) * radius, angle, resolution, color.ToLinear());
	}

	/// <summary>A part of a circle around a point, in the plane of X and Z: it begins at X and goes counter-clockwise as seen from Y.</summary>
	/// <param name="angle">How far it goes; clockwise below 0. No farther than once around.</param>
	/// <param name="resolution">The number of lines a whole circle is made of.</param>
	public void Arc3d(Vector3 position, Quaternion rotation, float angle, float radius, Color color, int resolution = Resolution)
		=> Arc(position, Vector3.Transform(new(radius, 0, 0), rotation), Vector3.Transform(new(0, 0, -radius), rotation), angle, resolution, color.ToLinear());

	/// <summary>A sphere, as three circles around the axes of the world.</summary>
	/// <param name="resolution">The number of lines each of them is made of.</param>
	public void Sphere(Vector3 position, float radius, Color color, int resolution = Resolution)
	{
		var linear = color.ToLinear();
		Vector3 x = new(radius, 0, 0), y = new(0, radius, 0), z = new(0, 0, radius);
		Arc(position, x, y, MathF.Tau, resolution, linear);
		Arc(position, y, z, MathF.Tau, resolution, linear);
		Arc(position, z, x, MathF.Tau, resolution, linear);
	}

	/// <summary>A cube of size 1 around the origin, moved, turned and scaled.</summary>
	public void Cuboid(Transform transform, Color color) => Cuboid(transform.ToMatrix(), color);

	/// <summary>The same, by the matrix of a <see cref="GlobalTransform"/>.</summary>
	public void Cuboid(in Matrix4x4 world, Color color)
	{
		var linear = color.ToLinear();
		var center = world.Translation;
		var x = new Vector3(world.M11, world.M12, world.M13) / 2;
		var y = new Vector3(world.M21, world.M22, world.M23) / 2;
		var z = new Vector3(world.M31, world.M32, world.M33) / 2;
		Quad(center - z, x, y, linear);
		Quad(center + z, x, y, linear);
		foreach (var corner in (ReadOnlySpan<Vector3>)[x + y, x - y, -x - y, -x + y])
			Add(center + corner - z, center + corner + z, linear);
	}

	/// <summary>A grid around a point.</summary>
	/// <param name="columns">Cells along X.</param>
	/// <param name="rows">Cells along Y.</param>
	/// <param name="spacing">The size of a cell.</param>
	/// <param name="outerEdges">Whether the lines around it are drawn, not only those between cells.</param>
	public void Grid(Vector3 position, Quaternion rotation, int columns, int rows, Vector2 spacing, Color color, bool outerEdges = false)
	{
		var linear = color.ToLinear();
		var x = Vector3.Transform(new(spacing.X, 0, 0), rotation);
		var y = Vector3.Transform(new(0, spacing.Y, 0), rotation);
		var corner = position - (x * columns + y * rows) / 2;
		var first = outerEdges ? 0 : 1;
		if (columns < 1 || rows < 1)
			return;
		for (var i = first; i <= columns - first; i++)
			Add(corner + x * i, corner + x * i + y * rows, linear);
		for (var i = first; i <= rows - first; i++)
			Add(corner + y * i, corner + y * i + x * columns, linear);
	}

	/// <summary>A grid around a point, turned counter-clockwise.</summary>
	/// <param name="columns">Cells along X.</param>
	/// <param name="rows">Cells along Y.</param>
	/// <param name="spacing">The size of a cell.</param>
	/// <param name="outerEdges">Whether the lines around it are drawn, not only those between cells.</param>
	public void Grid2d(Vector2 position, float rotation, int columns, int rows, Vector2 spacing, Color color, bool outerEdges = false)
		=> Grid(new(position, 0), Turned(rotation), columns, rows, spacing, color, outerEdges);

	/// <summary>A line with a tip of four lines at its end, a tenth as long as it.</summary>
	public void Arrow(Vector3 start, Vector3 end, Color color) => Arrow(start, end, color.ToLinear());

	/// <summary>A line with a tip of two lines at its end, a tenth as long as it.</summary>
	public void Arrow2d(Vector2 start, Vector2 end, Color color)
	{
		var linear = color.ToLinear();
		var along = (end - start) * (0.1f * MathF.Sqrt(0.5f));
		var across = new Vector2(-along.Y, along.X);
		Add(new(start, 0), new(end, 0), linear);
		Add(new(end, 0), new(end - along + across, 0), linear);
		Add(new(end, 0), new(end - along - across, 0), linear);
	}

	/// <summary>The axes of a transform as arrows: X red, Y green, Z blue.</summary>
	/// <param name="length">Of each, times the scale.</param>
	public void Axes(Transform transform, float length) => Axes(transform.ToMatrix(), length);

	/// <summary>The same, by the matrix of a <see cref="GlobalTransform"/>.</summary>
	public void Axes(in Matrix4x4 world, float length)
	{
		var center = world.Translation;
		Arrow(center, center + new Vector3(world.M11, world.M12, world.M13) * length, new Vector4(1, 0, 0, 1));
		Arrow(center, center + new Vector3(world.M21, world.M22, world.M23) * length, new Vector4(0, 1, 0, 1));
		Arrow(center, center + new Vector3(world.M31, world.M32, world.M33) * length, new Vector4(0, 0, 1, 1));
	}

	/// <summary>The axes of a transform as arrows, seen from Z: X red, Y green.</summary>
	/// <param name="length">Of each, times the scale.</param>
	public void Axes2d(Transform transform, float length)
	{
		var world = transform.ToMatrix();
		var center = new Vector2(world.M41, world.M42);
		Arrow2d(center, center + new Vector2(world.M11, world.M12) * length, Color.Red);
		Arrow2d(center, center + new Vector2(world.M21, world.M22) * length, Color.Green);
	}

	private static Quaternion Turned(float rotation) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, rotation);

	/// <param name="x">From the middle to a side.</param>
	/// <param name="y">From the middle to the next side.</param>
	private void Quad(Vector3 center, Vector3 x, Vector3 y, Vector4 color)
	{
		Add(center - x - y, center + x - y, color);
		Add(center + x - y, center + x + y, color);
		Add(center + x + y, center - x + y, color);
		Add(center - x + y, center - x - y, color);
	}

	/// <param name="from">From the centre to where it begins.</param>
	/// <param name="to">From the centre to where it is a quarter later.</param>
	private void Arc(Vector3 center, Vector3 from, Vector3 to, float angle, int resolution, Vector4 color)
	{
		angle = Math.Clamp(angle, -MathF.Tau, MathF.Tau);
		if (float.IsNaN(angle))
			return;
		var count = (int)MathF.Ceiling(MathF.Abs(angle) / MathF.Tau * resolution);
		var last = center + from;
		for (var i = 1; i <= count; i++)
		{
			var (sin, cos) = MathF.SinCos(angle * i / count);
			var next = center + from * cos + to * sin;
			Add(last, next, color);
			last = next;
		}
	}

	private void Arrow(Vector3 start, Vector3 end, Vector4 color)
	{
		Add(start, end, color);
		var along = (end - start) * (0.1f * MathF.Sqrt(0.5f));
		var length = along.Length();
		if (!(length > 0))
			return;
		// Any two across it: with the axis that it is farthest from.
		var axis = Vector3.Abs(along);
		var across = Vector3.Normalize(Vector3.Cross(along, axis.X <= axis.Y && axis.X <= axis.Z ? Vector3.UnitX : axis.Y <= axis.Z ? Vector3.UnitY : Vector3.UnitZ)) * length;
		var other = Vector3.Cross(along / length, across);
		foreach (var side in (ReadOnlySpan<Vector3>)[across, other, -across, -other])
			Add(end, end - along + side, color);
	}
}
