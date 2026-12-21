using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>An orthographic projection: how much of the world a camera shows, and between which depths.</summary>
public struct Projection
{
	/// <summary>Distance in front of the camera where the view starts; negative is behind it.</summary>
	public float Near;
	/// <summary>Distance in front of the camera where the view ends.</summary>
	public float Far;
	/// <summary>Multiplies the area shown: 2 shows twice the width and height.</summary>
	public float Scale;
	/// <summary>Where the camera's position is in the view: (0, 0) is the bottom left, (1, 1) the top right.</summary>
	public Vector2 ViewportOrigin;
	/// <summary>How the area follows the size of the viewport.</summary>
	public ScalingMode ScalingMode;

	/// <summary>One world unit per logical pixel, the camera in the centre, depths -1000 to 1000.</summary>
	public Projection()
	{
		Near = -1000;
		Far = 1000;
		Scale = 1;
		ViewportOrigin = new(0.5f);
	}

	/// <summary>What is shown, relative to the camera, in a viewport of a size in logical pixels.</summary>
	public readonly Rect Area(Vector2 logicalSize)
	{
		var size = ScalingMode.Resolve(logicalSize) * Scale;
		var min = -size * ViewportOrigin;
		return new() { Min = min, Max = min + size };
	}

	/// <summary>
	/// From the camera's space to wgpu clip space, for row vectors: X right and Y up in -1..1, depth 0 at
	/// <see cref="Near"/> to 1 at <see cref="Far"/>, so a higher Z has a smaller depth.
	/// </summary>
	public readonly Matrix4x4 Matrix(Vector2 logicalSize)
	{
		var area = Area(logicalSize);
		return Matrix4x4.CreateOrthographicOffCenter(area.Min.X, area.Max.X, area.Min.Y, area.Max.Y, Near, Far);
	}
}

/// <summary>How the area a <see cref="Projection"/> shows follows the size of the viewport. The default is <see cref="WindowSize"/>.</summary>
public struct ScalingMode
{
	private enum Kind : byte { WindowSize, Fixed, AutoMin, AutoMax, FixedVertical, FixedHorizontal }

	private Kind _kind;
	private Vector2 _size;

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
