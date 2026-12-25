using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component of a camera, 2D or 3D: makes the picture brighter or darker by itself, bit by bit, as an eye gets used to the dark, so that its mean light comes to 1 before the <see cref="Tonemapping"/>. It brings
/// <see cref="Hdr"/>, without which it does nothing, as it does with <see cref="Tonemapping.None"/> given on purpose and with numbers that make no sense. It comes on top of <see cref="ColorGradingGlobal.Exposure"/>. The GPU has to
/// have compute shaders that write buffers (<see cref="RenderDevice.CanDrawIndirect"/>): without them it is left out, which is reported.
/// </summary>
public record struct AutoExposure()
{
	/// <summary>From where to where light is told apart, as powers of 2: -8 to 8. What is darker is not counted, what is brighter counts as the brightest.</summary>
	public Vector2 Range = new(-8, 8);
	/// <summary>Which part of the pixels counts, from the darkest to the brightest: 0.1 to 0.9, so not the tenth that is darkest and not that which is brightest.</summary>
	public Vector2 Filter = new(0.1f, 0.9f);
	/// <summary>How fast it gets used to more light, in stops for each second: 3.</summary>
	public float SpeedBrighten = 3;
	/// <summary>How fast it gets used to less light: 1.</summary>
	public float SpeedDarken = 1;
	/// <summary>How many stops before the end it begins to slow down: 1.5.</summary>
	public float ExponentialTransitionDistance = 1.5f;
	/// <summary>How much each part of the picture counts, by the red of an image that is stretched over it, in 16 steps. Without one all count the same.</summary>
	public Handle<Image> MeteringMask;
	/// <summary>How much brighter or darker than that it is to be, by the light there is. Without one: not at all.</summary>
	public Handle<AutoExposureCompensationCurve> CompensationCurve;

	internal readonly bool IsOn => float.IsFinite(Range.X) && float.IsFinite(Range.Y) && Range.X < Range.Y && Filter.X >= 0 && Filter.X < Filter.Y && Filter.Y <= 1
		&& SpeedBrighten is >= 0 and < float.PositiveInfinity && SpeedDarken is >= 0 and < float.PositiveInfinity && ExponentialTransitionDistance is > 0 and < float.PositiveInfinity;
}

/// <summary>Asset: by the mean light of a picture, how many stops brighter than usual an <see cref="AutoExposure"/> is to make it. So a night can stay dark.</summary>
public sealed class AutoExposureCompensationCurve
{
	/// <summary>What the shader has of it.</summary>
	internal const int Steps = 256;

	/// <summary>The stops at as many places, evenly from the first point to the last.</summary>
	internal readonly float[] Stops = new float[Steps];
	/// <summary>The light, as a power of 2, of the first place and the last.</summary>
	internal readonly Vector2 Range;

	private AutoExposureCompensationCurve(Vector2 range) => Range = range;

	/// <summary>Straight lines from point to point.</summary>
	/// <param name="points">X is the light, as a power of 2, and Y the stops. Before the first and after the last it stays as there. At least two.</param>
	/// <exception cref="ArgumentException">There are fewer than two, an X is not greater than the one before, or one is not finite.</exception>
	public static AutoExposureCompensationCurve FromPoints(params ReadOnlySpan<Vector2> points)
	{
		if (points.Length < 2)
			throw new ArgumentException("A curve needs at least two points.", nameof(points));
		for (var i = 0; i < points.Length; i++)
			if (!float.IsFinite(points[i].X + points[i].Y) || i > 0 && !(points[i].X > points[i - 1].X))
				throw new ArgumentException($"Point {i} is {points[i]}: each X has to be finite and greater than the one before, and each Y finite.", nameof(points));

		var curve = new AutoExposureCompensationCurve(new(points[0].X, points[^1].X));
		var next = 1;
		for (var i = 0; i < Steps; i++)
		{
			var light = float.Lerp(points[0].X, points[^1].X, i / (Steps - 1f));
			while (next < points.Length - 1 && points[next].X < light)
				next++;
			var (from, to) = (points[next - 1], points[next]);
			curve.Stops[i] = float.Lerp(from.Y, to.Y, Math.Clamp((light - from.X) / (to.X - from.X), 0, 1));
		}
		return curve;
	}
}
