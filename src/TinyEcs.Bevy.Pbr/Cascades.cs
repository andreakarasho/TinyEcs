using System.Numerics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What one shadow map of a directional light shows: a box along the light around one part of a camera's view.</summary>
internal struct Cascade
{
	/// <summary>How many a light has at most.</summary>
	public const int Max = 4;

	// How much nearer to the light the near plane is on a GPU that cuts off what is in front of it.
	private const float Pullback = 1000;

	public Matrix4x4 ClipFromWorld, ViewFromWorld, WorldFromView;
	/// <summary>Width of a pixel of the map, in metres.</summary>
	public float TexelSize;
	/// <summary>From the near plane to the far one.</summary>
	public float Depth;
	/// <summary>False when the camera or the light's <see cref="CascadeShadowConfig"/> make no box.</summary>
	public bool IsUsable;

	/// <param name="view">The camera.</param>
	/// <param name="toLight">Of length 1.</param>
	/// <param name="config">It has a bound with this index.</param>
	/// <param name="index">Which part.</param>
	/// <param name="size">Width of the map in pixels.</param>
	/// <param name="clampsDepth">Whether the map shows also what is in front of the near plane.</param>
	public static Cascade Of(in ExtractedView view, Vector3 toLight, in CascadeShadowConfig config, int index, int size, bool clampsDepth)
	{
		var near = index == 0 ? config.MinimumDistance : (1 - config.OverlapProportion) * config.Bounds[index - 1];
		var far = config.Bounds[index];
		if (!(near >= 0 && far > near))
			return default;

		var (x, y) = AxesOf(toLight);
		var (min, max) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
		for (var i = 0; i < 8; i++)
		{
			var corner = Vector3.Transform(CornerOf(view.ClipFromView, i, (i & 4) == 0 ? near : far), view.WorldFromView);
			var seen = new Vector3(Vector3.Dot(x, corner), Vector3.Dot(y, corner), Vector3.Dot(toLight, corner));
			(min, max) = (Vector3.Min(min, seen), Vector3.Max(max, seen));
		}

		// As wide as the part is long at most, whichever way it is turned: were it cut closer, shadows would crawl as the camera turns.
		// From the camera's own space, in which nothing moves, and by whole metres.
		var scale = new Vector3(LengthOf(view.WorldFromView, 0), LengthOf(view.WorldFromView, 1), LengthOf(view.WorldFromView, 2));
		Vector3 first = CornerOf(view.ClipFromView, 0, near) * scale, last = CornerOf(view.ClipFromView, 3, far) * scale, beside = CornerOf(view.ClipFromView, 0, far) * scale;
		// One pixel more on each side, for the rounding of the middle below.
		var width = MathF.Ceiling(MathF.Max(Vector3.Distance(first, last), Vector3.Distance(beside, last)) * (1 + 2f / size));
		var texel = width / size;
		// In whole pixels, for the same reason.
		var center = new Vector3(MathF.Floor((min.X + max.X) / 2 / texel) * texel, MathF.Floor((min.Y + max.Y) / 2 / texel) * texel, max.Z);
		if (!clampsDepth)
			center.Z += Pullback;
		var depth = center.Z - min.Z;

		var viewFromWorld = new Matrix4x4(
			x.X, y.X, toLight.X, 0,
			x.Y, y.Y, toLight.Y, 0,
			x.Z, y.Z, toLight.Z, 0,
			-center.X, -center.Y, -center.Z, 1);
		// 1 at the near plane, 0 at the far one.
		var clipFromView = new Matrix4x4(2 / width, 0, 0, 0, 0, 2 / width, 0, 0, 0, 0, 1 / depth, 0, 0, 0, 1, 1);
		var clipFromWorld = viewFromWorld * clipFromView;
		return new()
		{
			ClipFromWorld = clipFromWorld,
			ViewFromWorld = viewFromWorld,
			WorldFromView = LookingFrom(x, y, toLight, x * center.X + y * center.Y + toLight * center.Z),
			TexelSize = texel,
			Depth = depth,
			IsUsable = float.IsFinite(clipFromWorld.GetDeterminant()) && ExtractedLight.IsFinite(clipFromWorld.Translation) && width > 0 && depth > 0,
		};
	}

	/// <summary>Two axes across the third, of length 1 as it is. They are numbers for every direction, straight up included.</summary>
	public static (Vector3 X, Vector3 Y) AxesOf(Vector3 z)
	{
		// Duff and others, "Building an Orthonormal Basis, Revisited".
		var sign = MathF.CopySign(1, z.Z);
		var a = -1 / (sign + z.Z);
		var b = z.X * z.Y * a;
		return (new(1 + sign * z.X * z.X * a, sign * b, -sign * z.X), new(b, sign + z.Y * z.Y * a, -z.Y));
	}

	public static Matrix4x4 LookingFrom(Vector3 x, Vector3 y, Vector3 z, Vector3 at) => new(
		x.X, x.Y, x.Z, 0,
		y.X, y.Y, y.Z, 0,
		z.X, z.Y, z.Z, 0,
		at.X, at.Y, at.Z, 1);

	// In the space of the camera; bit 0 is right, bit 1 up. 0 and 3 are opposite.
	private static Vector3 CornerOf(in Matrix4x4 clipFromView, int corner, float distance)
	{
		var w = clipFromView.M44 - distance * clipFromView.M34;
		var (x, y) = ((corner & 1) == 0 ? -w : w, (corner & 2) == 0 ? -w : w);
		return new((x + distance * clipFromView.M31 - clipFromView.M41) / clipFromView.M11, (y + distance * clipFromView.M32 - clipFromView.M42) / clipFromView.M22, -distance);
	}

	// Rounded up to thousandths, so that turning does not change it.
	private static float LengthOf(in Matrix4x4 matrix, int row) => MathF.Ceiling(new Vector3(matrix[row, 0], matrix[row, 1], matrix[row, 2]).Length() * 1000 - 0.01f) / 1000;
}
