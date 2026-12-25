using System.Numerics;
using System.Text.Json.Serialization;
using TinyEcs.Bevy.Windowing;

namespace TinyEcs.Bevy.Render;

/// <summary>What a camera draws to. The default is the primary window.</summary>
public struct RenderTarget
{
	/// <summary>The image to draw to, instead of a window.</summary>
	public Handle<Image> Image;
	/// <summary>The entity of the window to draw to, when there is no <see cref="Image"/>. 0 is the primary one.</summary>
	public ulong Window;

	/// <summary>The window of a target that has no image. False when there is none.</summary>
	internal readonly bool TryGetWindow(Query<View<Window>> windows, Query<View<Window>, With<PrimaryWindow>> primary, out Window window)
	{
		window = default;
		if (Window != 0)
		{
			if (!windows.TryGet(Window, out var row))
				return false;
			row.Deconstruct(out PtrRO<Window> named);
			window = named.Ref;
			return true;
		}
		foreach (var (_, first) in primary)
		{
			window = first.Ref;
			return true;
		}
		return false;
	}

	/// <summary>Whether two numbers mean the same window, one of which may be 0 for the primary one.</summary>
	/// <param name="a">A window.</param>
	/// <param name="b">Another.</param>
	/// <param name="primary">The primary one, or 0.</param>
	internal static bool IsSameWindow(ulong a, ulong b, ulong primary) => (a == primary ? 0 : a) == (b == primary ? 0 : b);
}

/// <summary>A part of a camera's target, in physical pixels from its top left.</summary>
public struct Viewport
{
	/// <summary>The top left corner.</summary>
	public int X, Y;
	/// <summary>The size.</summary>
	public int Width, Height;
}

/// <summary>What a camera's view is filled with before it draws.</summary>
public struct ClearColorConfig
{
	internal enum Mode : byte { Default, None, Custom }

	internal Mode Kind;
	internal Color Color;

	/// <summary>The <see cref="Render.ClearColor"/> resource.</summary>
	public static ClearColorConfig Default => default;

	/// <summary>Nothing: what cameras of a lower order drew stays.</summary>
	public static ClearColorConfig None => new() { Kind = Mode.None };

	/// <summary>A colour of its own.</summary>
	public static ClearColorConfig Custom(Color c) => new() { Kind = Mode.Custom, Color = c };
}

/// <summary>Resource: the colour behind everything, for cameras that do not choose their own.</summary>
public sealed class ClearColor
{
	/// <summary>Dark grey unless set.</summary>
	public Color Value = Color.FromHex(0x2B2C2FFF);
}

/// <summary>
/// A view of the world. Add <see cref="Camera2d"/> or <see cref="Camera3d"/> to get one that draws. A camera draws nothing while its
/// target is missing or has no size.
/// </summary>
public struct Camera
{
	internal enum Marker : byte { None, Camera2d, Camera3d }

	/// <summary>Cameras of one target draw from the lowest order to the highest.</summary>
	public int Order;
	/// <summary>Whether it draws. Yours to set; nothing here writes it.</summary>
	public bool IsActive;
	/// <summary>The part of the target it draws to; null is all of it. What lies outside the target is left out.</summary>
	public Viewport? Viewport;
	/// <summary>What its view is filled with first.</summary>
	public ClearColorConfig ClearColor;
	/// <summary>Where it draws to: the primary window unless set.</summary>
	public RenderTarget Target;

	/// <summary>An active camera over the whole primary window.</summary>
	public Camera() => IsActive = true;

	/// <summary>From the world to the camera's space, for row vectors. Written each frame, as the ones below.</summary>
	// Computed, so a DynamicWorld neither writes it nor misses it.
	[JsonIgnore]
	public Matrix4x4 ViewFromWorld { readonly get; internal set; }

	/// <summary>From the camera's space to clip space, for row vectors.</summary>
	[JsonIgnore]
	public Matrix4x4 ClipFromView { readonly get; internal set; }

	/// <summary>Size of the viewport in logical pixels; zero while there is nothing to draw to.</summary>
	[JsonIgnore]
	public Vector2 LogicalViewportSize { readonly get; internal set; }

	/// <summary><see cref="Viewport"/> within the target, or the whole target; empty while there is nothing to draw to.</summary>
	internal Viewport PhysicalViewport;

	/// <summary>The top left of <see cref="PhysicalViewport"/> in logical pixels.</summary>
	internal Vector2 LogicalViewportOffset;

	/// <summary>The rectangle of the world around what it shows; without end for a perspective.</summary>
	internal Rect WorldArea;

	/// <summary>What it shows, for 3D.</summary>
	internal Frustum Frustum;

	/// <summary>Which of the two makes it draw.</summary>
	internal Marker Kind;

	internal readonly bool Is3d => Kind == Marker.Camera3d;

	/// <summary>Active, and with a target of some size.</summary>
	internal readonly bool Draws => IsActive && LogicalViewportSize != Vector2.Zero;

	/// <summary>
	/// Where a point of the world is on the camera's target, in logical pixels from the target's top left, Y
	/// down, as a cursor position in the window. Null when the camera has nothing to draw to or no size, or
	/// the point is behind it, or nearer or farther than it sees. A perspective gives an answer beyond its
	/// <see cref="Projection.Far"/> too.
	/// </summary>
	/// <param name="camera">The camera entity's own transform.</param>
	/// <param name="world">The point.</param>
	public readonly Vector2? WorldToViewport(in GlobalTransform camera, Vector3 world)
	{
		if (LogicalViewportSize == Vector2.Zero || !Matrix4x4.Invert(camera.Value, out var viewFromWorld))
			return null;

		var clip = Vector4.Transform(world, viewFromWorld * ClipFromView);
		if (!(clip.W > 0))
			return null;
		clip /= clip.W;
		if (!(clip.Z is >= 0 and <= 1))
			return null;
		return new Vector2(clip.X + 1, 1 - clip.Y) / 2 * LogicalViewportSize + LogicalViewportOffset;
	}

	/// <summary>
	/// All that is under a point of the camera's target, given as for <see cref="ViewportToWorld2D"/>: the ray that
	/// starts there on the near plane. Null when the camera has nothing to draw to or no size.
	/// </summary>
	/// <param name="camera">The camera entity's own transform.</param>
	/// <param name="viewport">The point; it may lie outside the viewport.</param>
	public readonly Ray3d? ViewportToWorld(in GlobalTransform camera, Vector2 viewport) => ViewportToWorld(camera, viewport, out _);

	/// <param name="camera">As for the other one.</param>
	/// <param name="viewport">As for the other one.</param>
	/// <param name="length">To the far plane of an orthographic one; infinite for a perspective, which has none.</param>
	internal readonly Ray3d? ViewportToWorld(in GlobalTransform camera, Vector2 viewport, out float length)
	{
		length = 0;
		if (LogicalViewportSize == Vector2.Zero || !Matrix4x4.Invert(ClipFromView, out var viewFromClip))
			return null;

		var clip = (viewport - LogicalViewportOffset) / LogicalViewportSize * 2 - Vector2.One;
		var near = Vector4.Transform(new Vector4(clip.X, -clip.Y, 1, 1), viewFromClip);
		// Of a perspective it is infinitely far away: a direction, with W 0.
		var far = Vector4.Transform(new Vector4(clip.X, -clip.Y, 0, 1), viewFromClip);
		var origin = near.AsVector3() / near.W;
		var direction = Vector3.TransformNormal(far.AsVector3() - origin * far.W, camera.Value);
		if (!float.IsNormal(direction.LengthSquared()))
			return null;
		length = far.W == 0 ? float.PositiveInfinity : direction.Length() / MathF.Abs(far.W);
		return new() { Origin = Vector3.Transform(origin, camera.Value), Direction = Vector3.Normalize(direction) };
	}

	/// <summary>
	/// The point of the near plane under a point of the camera's target, without its Z, given in logical pixels from the target's
	/// top left, Y down: a cursor position in the window can be passed as it is. Null when the camera has
	/// nothing to draw to or no size.
	/// </summary>
	/// <param name="camera">The camera entity's own transform.</param>
	/// <param name="viewport">The point; it may lie outside the viewport.</param>
	public readonly Vector2? ViewportToWorld2D(in GlobalTransform camera, Vector2 viewport)
		=> ViewportToWorld(camera, viewport)?.Origin.AsVector2();
}

/// <summary>
/// Makes an entity a 2D camera: it gets a <see cref="Camera"/>, <see cref="Projection"/>, <see cref="Msaa"/>
/// and <see cref="Transform"/> when it has none.
/// </summary>
public struct Camera2d;

/// <summary>Component of a camera: samples per pixel, for smooth edges.</summary>
public enum Msaa : byte
{
	/// <summary>One.</summary>
	Off = 1,
	/// <summary>Four, what a camera gets by default.</summary>
	Sample4 = 4,
}
