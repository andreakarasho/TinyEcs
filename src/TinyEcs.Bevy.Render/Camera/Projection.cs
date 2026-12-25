using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>How a <see cref="Projection"/> shows what is farther away.</summary>
public enum ProjectionKind : byte
{
	/// <summary>As large as what is near.</summary>
	Orthographic,
	/// <summary>Smaller.</summary>
	Perspective,
}

/// <summary>How much of the world a camera shows, and between which depths.</summary>
public struct Projection
{
	/// <summary>Which kind it is; orthographic unless made with <see cref="Perspective"/>.</summary>
	public ProjectionKind Kind;
	/// <summary>Of a perspective: the angle between the top and the bottom of the view, in radians, above 0 and below pi. The width follows the viewport.</summary>
	public float Fov;
	/// <summary>Distance in front of the camera where the view starts; negative is behind it. A perspective sees nothing unless it is above 0.</summary>
	public float Near;
	/// <summary>Distance in front of the camera where the view ends. A perspective only leaves out things that are wholly beyond it.</summary>
	public float Far;
	/// <summary>Orthographic only: multiplies the area shown; 2 shows twice the width and height.</summary>
	public float Scale;
	/// <summary>Orthographic only: where the camera's position is in the view: (0, 0) is the bottom left, (1, 1) the top right.</summary>
	public Vector2 ViewportOrigin;
	/// <summary>Orthographic only: how the area follows the size of the viewport.</summary>
	public ScalingMode ScalingMode;

	/// <summary>Orthographic: one world unit per logical pixel, the camera in the centre, depths -1000 to 1000.</summary>
	public Projection()
	{
		Fov = MathF.PI / 4;
		Near = -1000;
		Far = 1000;
		Scale = 1;
		ViewportOrigin = new(0.5f);
	}

	/// <summary>A perspective, what a <see cref="Camera3d"/> gets by default.</summary>
	/// <param name="fov">As <see cref="Fov"/>; 45 degrees by default.</param>
	/// <param name="near">As <see cref="Near"/>.</param>
	/// <param name="far">As <see cref="Far"/>.</param>
	public static Projection Perspective(float fov = MathF.PI / 4, float near = 0.1f, float far = 1000)
		=> new() { Kind = ProjectionKind.Perspective, Fov = fov, Near = near, Far = far };

	/// <summary>Why a camera sees nothing with it; null when it does. For a 2D camera, only what is wrong with a perspective.</summary>
	internal readonly string? ProblemOf(bool is3d)
	{
		if (Kind == ProjectionKind.Perspective)
		{
			if (!(Fov is > 0 and < MathF.PI))
				return "it sees nothing, as the Fov of its Projection is not between 0 and pi: it is in radians, not in degrees";
			if (!(Near > 0))
				return "it sees nothing, as the Near of its Projection is not above 0, which a perspective needs";
		}
		if (is3d && !(Far > Near))
			return "it sees nothing, as the Far of its Projection is not above its Near";
		return is3d && Kind == ProjectionKind.Orthographic && !float.IsFinite(Far - Near) ? "it sees nothing, as the Near or Far of its Projection is infinite, and an orthographic one needs both to be numbers" : null;
	}

	/// <summary>What an orthographic one shows, relative to the camera, in a viewport of a size in logical pixels.</summary>
	public readonly Rect Area(Vector2 logicalSize)
	{
		var size = ScalingMode.Resolve(logicalSize) * Scale;
		var min = -size * ViewportOrigin;
		return new() { Min = min, Max = min + size };
	}

	/// <summary>
	/// From the camera's space to clip space, for row vectors: X right and Y up in -1..1, depth 1 at
	/// <see cref="Near"/> to 0 at <see cref="Far"/>, so a higher Z has a greater depth. In a perspective it is 0
	/// infinitely far away, and X, Y and depth are to be divided by W.
	/// </summary>
	public readonly Matrix4x4 Matrix(Vector2 logicalSize)
	{
		if (Kind == ProjectionKind.Perspective)
		{
			var height = 1 / MathF.Tan(Fov / 2);
			return new(
				height * logicalSize.Y / logicalSize.X, 0, 0, 0,
				0, height, 0, 0,
				0, 0, 0, -1,
				0, 0, Near, 0);
		}

		var area = Area(logicalSize);
		return Matrix4x4.CreateOrthographicOffCenter(area.Min.X, area.Max.X, area.Min.Y, area.Max.Y, Far, Near);
	}
}

/// <summary>How the area a <see cref="Projection"/> shows follows the size of the viewport. The default is <see cref="WindowSize"/>.</summary>
public struct ScalingMode
{
	internal enum Kind : byte { WindowSize, Fixed, AutoMin, AutoMax, FixedVertical, FixedHorizontal }

	internal Kind _kind;
	internal Vector2 _size;

	/// <summary>One world unit per logical pixel.</summary>
	public static ScalingMode WindowSize => default;

	/// <summary>Always this size; the picture is stretched to the viewport.</summary>
	public static ScalingMode Fixed(float width, float height) => new() { _kind = Kind.Fixed, _size = new(width, height) };

	/// <summary>The smallest area of the viewport's shape that is at least this size on both sides.</summary>
	public static ScalingMode AutoMin(float width, float height) => new() { _kind = Kind.AutoMin, _size = new(width, height) };

	/// <summary>The largest area of the viewport's shape that is at most this size on both sides.</summary>
	public static ScalingMode AutoMax(float width, float height) => new() { _kind = Kind.AutoMax, _size = new(width, height) };

	/// <summary>Always this height; the width follows the viewport's shape.</summary>
	public static ScalingMode FixedVertical(float height) => new() { _kind = Kind.FixedVertical, _size = new(0, height) };

	/// <summary>Always this width; the height follows the viewport's shape.</summary>
	public static ScalingMode FixedHorizontal(float width) => new() { _kind = Kind.FixedHorizontal, _size = new(width, 0) };

	internal readonly Vector2 Resolve(Vector2 viewport)
	{
		var wider = viewport.X * _size.Y > _size.X * viewport.Y;
		return _kind switch
		{
			Kind.WindowSize => viewport,
			Kind.Fixed => _size,
			Kind.FixedVertical => FromHeight(viewport),
			Kind.FixedHorizontal => FromWidth(viewport),
			Kind.AutoMin => wider ? FromHeight(viewport) : FromWidth(viewport),
			_ => wider ? FromWidth(viewport) : FromHeight(viewport),
		};
	}

	private readonly Vector2 FromHeight(Vector2 viewport) => new(viewport.X * _size.Y / viewport.Y, _size.Y);

	private readonly Vector2 FromWidth(Vector2 viewport) => new(_size.X, viewport.Y * _size.X / viewport.X);
}
