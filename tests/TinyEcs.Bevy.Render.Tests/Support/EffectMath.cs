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

	/// <summary>How much of a pixel something covers, by 64 samples of it.</summary>
	/// <param name="isInside">Of a point of the picture, in pixels from its top left.</param>
	public static float Covered(Func<Vector2, bool> isInside, int x, int y)
		=> Enumerable.Range(0, 64).Count(i => isInside(new(x + (i % 8 + 0.5f) / 8, y + (i / 8 + 0.5f) / 8))) / 64f;

	/// <summary>How many pixels to the right and down the picture is moved for <c>TemporalAntiAliasing</c>, in each of eight frames.</summary>
	public static readonly Vector2[] Jitter = [new(0, 0), new(0, -0.1667f), new(-0.25f, 0.1667f), new(0.25f, -0.3889f), new(-0.375f, -0.0556f), new(0.125f, 0.2778f), new(-0.125f, -0.2778f), new(0.375f, 0.0556f)];

	/// <summary>The least that <c>TemporalAntiAliasing</c> takes of a new picture. Bevy: 0.015.</summary>
	public const float LeastShare = 1 / 16f;

	/// <summary>How much of a picture <c>TemporalAntiAliasing</c> still has after so many frames at rest.</summary>
	/// <param name="sure">How sure it was of that picture: 1 when something moved there, and 1 / <see cref="LeastShare"/> at most.</param>
	public static float Left(int frames, float sure)
	{
		var left = 1f;
		for (var i = 0; i < frames; i++)
		{
			sure = Math.Min(sure + 1, 1 / LeastShare);
			left *= 1 - Math.Clamp(1 / sure, LeastShare, 0.1f);
		}
		return left;
	}

	/// <summary>The light of a picture after <c>TemporalAntiAliasing</c>, row by row; W is how sure it is of it.</summary>
	/// <param name="history">What this gave for the last frame.</param>
	/// <param name="slip">How many pixels beside the right places it reads the history.</param>
	public static Vector4[] Mixed(Func<int, int, Seen> picture, Vector4[] history, int width, int height, bool isHdr, Vector2 slip)
	{
		Vector3 Compressed(Vector4 color) => isHdr ? color.AsVector3() / (1 + Math.Max(color.X, Math.Max(color.Y, color.Z))) : color.AsVector3();
		static Vector3 YCoCg(Vector3 c) => new(c.X / 4 + c.Y / 2 + c.Z / 4, c.X / 2 - c.Z / 2, -c.X / 4 + c.Y / 2 - c.Z / 4);
		static Vector3 Rgb(Vector3 c) => new(c.X + c.Y - c.Z, c.X + c.Z, c.X - c.Y - c.Z);
		Seen At(int x, int y) => picture(Math.Clamp(x, 0, width - 1), Math.Clamp(y, 0, height - 1));
		// The weights of Catmull and Rom, of the two in the middle together.
		static (float Before, float Middle, float After, float Place) Weights(float f)
		{
			var (w1, w2) = (1 + f * f * (-2.5f + 1.5f * f), f * (0.5f + f * (2 - 1.5f * f)));
			return (f * (-0.5f + f * (1 - 0.5f * f)), w1 + w2, f * f * (-0.5f + 0.5f * f), w2 / (w1 + w2));
		}

		Vector2 size = new(width, height);
		var mixed = new Vector4[width * height];
		for (var y = 0; y < height; y++)
		for (var x = 0; x < width; x++)
		{
			var nearest = At(x, y);
			foreach (var (right, down) in new[] { (-2, -2), (2, -2), (-2, 2), (2, 2) })
			{
				if (At(x + right, y + down) is var there && there.Depth > nearest.Depth)
					nearest = there;
			}
			var way = nearest.Motion * size;
			var place = new Vector2(x + 0.5f, y + 0.5f) - way;
			var current = Compressed(At(x, y).Color);
			var (old, share, sure) = (Vector3.Zero, 1f, 1f);
			if (place.X >= 0 && place.Y >= 0 && place.X <= width && place.Y <= height)
			{
				var (left, top) = (MathF.Floor(place.X - 0.5f) + 0.5f, MathF.Floor(place.Y - 0.5f) + 0.5f);
				var (wx, wy) = (Weights(place.X - left), Weights(place.Y - top));
				var weights = 0f;
				foreach (var (tapX, tapY, weight) in new[]
				{
					(left + wx.Place, top - 1, wx.Middle * wy.Before), (left - 1, top + wy.Place, wx.Before * wy.Middle), (left + wx.Place, top + wy.Place, wx.Middle * wy.Middle),
					(left + 2, top + wy.Place, wx.After * wy.Middle), (left + wx.Place, top + 2, wx.Middle * wy.After),
				})
				{
					old += Compressed(Filtered((x, y) => new(history[y * width + x], default, 0), width, height, new Vector2(tapX, tapY) + slip)) * weight;
					weights += weight;
				}
				var around = Enumerable.Range(0, 9).Select(i => YCoCg(Compressed(At(x + i % 3 - 1, y + i / 3 - 1).Color))).ToArray();
				var mean = around.Aggregate(Vector3.Add) / 9;
				var deviation = Vector3.SquareRoot(Vector3.Max(around.Aggregate(Vector3.Zero, (sum, c) => sum + c * c) / 9 - mean * mean, Vector3.Zero)) + new Vector3(1e-8f);
				var beyond = Vector3.Abs((YCoCg(old / weights) - mean) / deviation);
				old = Vector3.Clamp(Rgb(mean + (YCoCg(old / weights) - mean) / Math.Max(1, Math.Max(beyond.X, Math.Max(beyond.Y, beyond.Z)))), Vector3.Zero, Vector3.One);
				sure = Math.Abs(way.X) < 0.01f && Math.Abs(way.Y) < 0.01f ? history[y * width + x].W + 1 : 1;
				share = Math.Clamp(1 / sure, LeastShare, 0.1f);
			}
			var color = Vector3.Lerp(old, current, share);
			mixed[y * width + x] = new(isHdr ? color / (1 - Math.Max(color.X, Math.Max(color.Y, color.Z))) : color, sure);
		}
		return mixed;
	}

	/// <summary>A picture after <c>DepthOfField</c>, row by row.</summary>
	/// <param name="diameterOf">How many pixels wide a point becomes, by its depth.</param>
	/// <param name="isHexagon">Of <c>Bokeh</c>; else a soft spot.</param>
	public static Vector4[] OutOfFocus(Func<int, int, Seen> picture, int width, int height, Func<float, float> diameterOf, bool isHexagon)
	{
		// The first pass, or the second, along one direction.
		Func<int, int, Seen> Along(Func<int, int, Seen> from, float x, float y)
		{
			var blurred = new Seen[width * height];
			for (var i = 0; i < blurred.Length; i++)
			{
				Vector2 place = new(i % width + 0.5f, i / width + 0.5f);
				var seen = from(i % width, i / width);
				var diameter = diameterOf(seen.Depth);
				var (sum, weights) = (Vector4.Zero, 0f);
				void Add(int step, float weight)
				{
					sum += Filtered(from, width, height, place + step * new Vector2(x, y)) * weight;
					weights += weight;
				}
				if (diameter < 1)
					Add(0, 1);
				else if (isHexagon)
					Enumerable.Range(0, (int)MathF.Round(diameter / 2) + 1).ToList().ForEach(step => Add(step, 1));
				else
				{
					var sigma = diameter / 4;
					// Two pixels at a time to each side, so always an even number of them.
					var most = (int)MathF.Ceiling(sigma * 1.5f);
					most += most % 2;
					Enumerable.Range(-most, 2 * most + 1).ToList().ForEach(step => Add(step, MathF.Exp(-step * step / (2 * sigma * sigma))));
				}
				blurred[i] = seen with { Color = sum / weights };
			}
			return (x, y) => blurred[y * width + x];
		}
		static Func<int, int, Seen> Mean(Func<int, int, Seen> a, Func<int, int, Seen> b) => (x, y) => a(x, y) with { Color = (a(x, y).Color + b(x, y).Color) / 2 };

		Func<int, int, Seen> result;
		if (isHexagon)
		{
			// Down, and up to each side: each two of the three directions make a rhombus with a corner at the pixel.
			var (right, up) = (MathF.Cos(MathF.PI / 6), -MathF.Sin(MathF.PI / 6));
			var down = Along(picture, 0, 1);
			result = Mean(Along(down, right, up), Along(Mean(down, Along(picture, right, up)), -right, up));
		}
		else
			result = Along(Along(picture, 1, 0), 0, 1);
		return [.. Enumerable.Range(0, width * height).Select(i => result(i % width, i / width).Color)];
	}
}
