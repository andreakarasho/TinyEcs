using System.Numerics;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The formulas of the effects after the main pass, as Bevy 0.20 has them: what their shaders should give.</summary>
internal static class EffectMath
{
	/// <summary>What a pixel has before an effect.</summary>
	/// <param name="Color">Linear, premultiplied.</param>
	/// <param name="Motion">In widths and heights of the picture, to the right and down.</param>
	/// <param name="Depth">1 at the near plane, 0 where nothing is.</param>
	public readonly record struct Seen(Vector4 Color, Vector2 Motion, float Depth);

	private static float Fract(float value) => value - MathF.Floor(value);

	/// <summary>From 0 to 1: another for each pixel, and for each of 64 frames.</summary>
	public static float Noise(int x, int y, int frame)
	{
		var by = 5.588238f * (frame % 64);
		return Fract(52.9829189f * Fract(0.06711056f * (x + by) + 0.00583715f * (y + by)));
	}

	/// <summary>A picture between its pixels, whose middles are at .5; beyond it, its edge.</summary>
	public static Vector4 Filtered(Func<int, int, Seen> picture, int width, int height, Vector2 place)
	{
		var (left, top) = ((int)MathF.Floor(place.X - 0.5f), (int)MathF.Floor(place.Y - 0.5f));
		Vector4 At(int x, int y) => picture(Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1)).Color;
		var (right, down) = (place.X - 0.5f - left, place.Y - 0.5f - top);
		return Vector4.Lerp(Vector4.Lerp(At(left, top), At(left + 1, top), right), Vector4.Lerp(At(left, top + 1), At(left + 1, top + 1), right), down);
	}

	/// <summary>A pixel after <c>MotionBlur</c>.</summary>
	/// <param name="frame">In how many the camera was drawn before this one.</param>
	public static Vector4 Blurred(Func<int, int, Seen> picture, int width, int height, int x, int y, float shutterAngle, int samples, int frame)
	{
		var (color, motion, depth) = picture(x, y);
		Vector2 size = new(width, height);
		if ((motion * size).Length() < 1)
			return color;
		var (sum, count) = (Vector4.Zero, 0);
		for (var i = -samples; i < samples; i++)
		{
			var step = 0.5f * shutterAngle * motion * (i + Noise(x, y, frame)) / samples;
			var place = new Vector2(x + 0.5f, y + 0.5f) + step * size;
			if (place.X < 0 || place.Y < 0 || place.X >= width || place.Y >= height)
				continue;
			var there = picture((int)place.X, (int)place.Y);
			// What is behind the pixel was there before it came, or after it left. What is before it only if it came as far as this.
			var speed = there.Motion.Length() / 2;
			var similarity = speed > 0 ? Math.Abs(Vector2.Dot(Vector2.Normalize(there.Motion), Vector2.Normalize(step))) : 0;
			if (there.Depth >= depth && there.Depth > 0 && speed * similarity < step.Length())
				continue;
			sum += Filtered(picture, width, height, place);
			count++;
		}
		return count > 0 ? sum / count : color;
	}
}
