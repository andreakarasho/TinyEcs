using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy.Render;

// Read many times for each sprite: inlined also where the compiler goes for size.
/// <summary>A place or a size in whole pixels or tiles.</summary>
public record struct Vector2Int(int X, int Y)
{
	/// <summary>Both 0.</summary>
	public static Vector2Int Zero => default;

	/// <summary>The sum of each.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static Vector2Int operator +(Vector2Int a, Vector2Int b) => new(a.X + b.X, a.Y + b.Y);

	/// <summary>The difference of each.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static Vector2Int operator -(Vector2Int a, Vector2Int b) => new(a.X - b.X, a.Y - b.Y);
}

/// <summary>An axis-aligned rectangle of whole pixels or tiles: a <see cref="Rect"/> of integers. <paramref name="Max"/> is just outside of it.</summary>
/// <param name="Min">Left and top.</param>
/// <param name="Max">Right and bottom.</param>
public record struct RectInt(Vector2Int Min, Vector2Int Max)
{
	/// <summary>A rectangle from its left, top and size.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static RectInt FromSize(int x, int y, int width, int height) => new(new(x, y), new(x + width, y + height));

	/// <summary>A rectangle from its corner and size.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public static RectInt FromSize(Vector2Int min, Vector2Int size) => new(min, min + size);

	/// <summary>Width and height.</summary>
	public readonly Vector2Int Size { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Max - Min; }

	/// <summary>From left to right.</summary>
	public readonly int Width { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Max.X - Min.X; }

	/// <summary>From top to bottom.</summary>
	public readonly int Height { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Max.Y - Min.Y; }

	/// <summary>The middle, rounded to the corner.</summary>
	public readonly Vector2Int Center { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new(Min.X + Width / 2, Min.Y + Height / 2); }

	/// <summary>Whether nothing is in it.</summary>
	public readonly bool IsEmpty { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => Max.X <= Min.X || Max.Y <= Min.Y; }

	/// <summary>Whether a point is in it: one on the right or bottom edge is not.</summary>
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public readonly bool Contains(Vector2Int point) => point.X >= Min.X && point.X < Max.X && point.Y >= Min.Y && point.Y < Max.Y;

	/// <summary>What is in both; empty when they do not meet.</summary>
	public readonly RectInt Intersect(RectInt other)
	{
		var min = new Vector2Int(Math.Max(Min.X, other.Min.X), Math.Max(Min.Y, other.Min.Y));
		return new(min, new(Math.Max(min.X, Math.Min(Max.X, other.Max.X)), Math.Max(min.Y, Math.Min(Max.Y, other.Max.Y))));
	}

	/// <summary>The smallest one with both in it. An empty one adds nothing.</summary>
	public readonly RectInt Union(RectInt other)
		=> IsEmpty ? other : other.IsEmpty ? this : new(
			new(Math.Min(Min.X, other.Min.X), Math.Min(Min.Y, other.Min.Y)),
			new(Math.Max(Max.X, other.Max.X), Math.Max(Max.Y, other.Max.Y)));
}
