using System.Numerics;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public class CurveTests
{
	private static readonly (EaseFunction In, EaseFunction Out, EaseFunction InOut, string Name)[] Families =
	[
		(EaseFunction.QuadraticIn, EaseFunction.QuadraticOut, EaseFunction.QuadraticInOut, "quadratic"),
		(EaseFunction.CubicIn, EaseFunction.CubicOut, EaseFunction.CubicInOut, "cubic"),
		(EaseFunction.QuarticIn, EaseFunction.QuarticOut, EaseFunction.QuarticInOut, "quartic"),
		(EaseFunction.QuinticIn, EaseFunction.QuinticOut, EaseFunction.QuinticInOut, "quintic"),
		(EaseFunction.SmoothStepIn, EaseFunction.SmoothStepOut, EaseFunction.SmoothStep, "smooth step"),
		(EaseFunction.SmootherStepIn, EaseFunction.SmootherStepOut, EaseFunction.SmootherStep, "smoother step"),
		(EaseFunction.SineIn, EaseFunction.SineOut, EaseFunction.SineInOut, "sine"),
		(EaseFunction.CircularIn, EaseFunction.CircularOut, EaseFunction.CircularInOut, "circular"),
		(EaseFunction.ExponentialIn, EaseFunction.ExponentialOut, EaseFunction.ExponentialInOut, "exponential"),
		(EaseFunction.ElasticIn, EaseFunction.ElasticOut, EaseFunction.ElasticInOut, "elastic"),
		(EaseFunction.BackIn, EaseFunction.BackOut, EaseFunction.BackInOut, "back"),
		(EaseFunction.BounceIn, EaseFunction.BounceOut, EaseFunction.BounceInOut, "bounce"),
	];

	private static void Near(float expected, float actual, float tolerance = 1e-5f)
		=> Assert.True(MathF.Abs(expected - actual) <= tolerance, $"expected {expected}, got {actual}");

	private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f)
		=> Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

	[Fact]
	public void EveryEasingGoesFromZeroToOne()
	{
		foreach (var ease in Families.SelectMany(f => new[] { f.In, f.Out, f.InOut }).Concat([EaseFunction.Linear, default, EaseFunction.Elastic(20)]))
		{
			Near(0, ease.Sample(0));
			Near(1, ease.Sample(1));
			// Limited, and never NaN.
			Assert.Equal(ease.Sample(0), ease.Sample(-3));
			Assert.Equal(ease.Sample(0), ease.Sample(float.NaN));
			Assert.Equal(ease.Sample(1), ease.Sample(float.PositiveInfinity));
		}
	}

	[Fact]
	public void OutIsInTurnedAroundAndInOutIsBothHalves()
	{
		foreach (var (start, end, both, name) in Families)
			for (var i = 0; i <= 100; i++)
			{
				var t = i / 100f;
				Near(1 - start.Sample(1 - t), end.Sample(t), 1e-4f);
				Near(1, both.Sample(t) + both.Sample(1 - t), 1e-4f);
				// These two have numbers of their own there.
				if (name is not ("elastic" or "back"))
					Near(t < 0.5f ? start.Sample(2 * t) / 2 : 0.5f + end.Sample(2 * t - 1) / 2, both.Sample(t), 1e-4f);
			}
	}

	// Worked out by hand from the formulas of Bevy.
	[Fact]
	public void KnownValues()
	{
		Near(0.125f, EaseFunction.CubicIn.Sample(0.5f));
		Near(0.0625f, EaseFunction.QuarticIn.Sample(0.5f));
		Near(0.3125f, EaseFunction.SmoothStepIn.Sample(0.5f));
		Near(0.6875f, EaseFunction.SmoothStepOut.Sample(0.5f));
		Near(0.15625f, EaseFunction.SmoothStep.Sample(0.25f));
		Near(0.103515625f, EaseFunction.SmootherStep.Sample(0.25f));
		Near(0.29289322f, EaseFunction.SineIn.Sample(0.5f));
		Near(0.1339746f, EaseFunction.CircularIn.Sample(0.5f));
		Near(31 / 1023f, EaseFunction.ExponentialIn.Sample(0.5f));
		Near(-0.0876975f, EaseFunction.BackIn.Sample(0.5f));
		Near(-0.015625f, EaseFunction.ElasticIn.Sample(0.5f));
		Near(0.71875f, EaseFunction.BounceOut.Sample(0.5f));
	}

	[Theory]
	[InlineData(JumpAt.End, 0, 0.25f, 0.75f, 1)]
	[InlineData(JumpAt.Start, 0.25f, 0.5f, 1, 1)]
	[InlineData(JumpAt.None, 0, 1 / 3f, 1, 1)]
	[InlineData(JumpAt.Both, 0.2f, 0.4f, 0.8f, 1)]
	public void Steps(JumpAt jumpAt, float atZero, float second, float last, float atOne)
	{
		var steps = EaseFunction.Steps(4, jumpAt);
		Near(atZero, steps.Sample(0));
		Near(atZero, steps.Sample(0.24f));
		Near(second, steps.Sample(0.25f));
		Near(last, steps.Sample(0.99f));
		Near(atOne, steps.Sample(1));
		Assert.Equal(EaseFunction.Steps(4), EaseFunction.Steps(4, JumpAt.End));
	}

	[Fact]
	public void WrongParametersThrow()
	{
		Assert.Throws<ArgumentOutOfRangeException>(() => EaseFunction.Steps(0));
		Assert.Throws<ArgumentOutOfRangeException>(() => EaseFunction.Elastic(0));
		Assert.Throws<ArgumentOutOfRangeException>(() => EaseFunction.Elastic(float.NaN));
		Assert.Throws<NotSupportedException>(() => new EasingCurve<int>(1, 2, EaseFunction.Linear).Sample(0.5f));
	}

	[Fact]
	public void AnEasingCurveGoesFromOneValueToAnother()
	{
		Near(12.5f, new EasingCurve<float>(10, 30, EaseFunction.CubicIn).Sample(0.5f));
		Assert.Equal(new Vector2(15, -5), new EasingCurve<Vector2>(new(10, 0), new(20, -10), EaseFunction.Linear).Sample(0.5f));
		Near(new(1, 2, 3), new EasingCurve<Vector3>(Vector3.Zero, new(2, 4, 6), EaseFunction.Linear).Sample(0.5f));
		Assert.Equal(new Vector4(2), new EasingCurve<Vector4>(new(1), new(3), EaseFunction.Linear).Sample(0.5f));
		// Exactly there at the ends, however far apart the two are.
		Assert.Equal(1f, new EasingCurve<float>(1e9f, 1, EaseFunction.Linear).Sample(1));
		// Beyond them.
		Assert.True(new EasingCurve<float>(0, 1, EaseFunction.BackOut).Sample(0.6f) > 1);
	}

	[Fact]
	public void ARotationTurnsTheShorterWay()
	{
		static Quaternion Turn(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * MathF.PI / 180);
		void Same(Quaternion a, Quaternion b) => Near(1, MathF.Abs(Quaternion.Dot(a, b)));

		Same(Turn(30), new EasingCurve<Quaternion>(Turn(0), Turn(90), EaseFunction.Linear).Sample(1 / 3f));
		Same(Turn(-5), new EasingCurve<Quaternion>(Turn(10), Turn(340), EaseFunction.Linear).Sample(0.5f));
		var over = EaseFunction.BackOut.Sample(0.6f);
		Same(Turn(90 * over), new EasingCurve<Quaternion>(Turn(0), Turn(90), EaseFunction.BackOut).Sample(0.6f));
	}

	private static readonly Vector3[] Points = [new(0, 0, 0), new(1, 2, 0), new(3, 1, -1), new(4, 4, 2), new(6, 0, 1)];

	[Fact]
	public void ABezierCurveIsThatOfDeCasteljau()
	{
		var curve = CubicCurve.Bezier<Vector3>([.. Points[..4], .. Points[1..]]);
		Assert.Equal(2, curve.Segments.Length);
		for (var i = 0; i <= 20; i++)
		{
			var t = i / 10f;
			var from = t < 1 ? 0 : 1;
			Near(Casteljau(Points[from..(from + 4)], t - from), curve.Position(t));
		}

		static Vector3 Casteljau(Vector3[] p, float t)
			=> p.Length == 1 ? p[0] : Casteljau([.. p.Zip(p.Skip(1), (a, b) => Vector3.Lerp(a, b, t))], t);
	}

	[Fact]
	public void AHermiteCurveHasThePointsAndTheVelocities()
	{
		Vector3[] velocities = [new(1, 0, 0), new(0, 1, 0), new(2, 0, 1), new(0, 0, 0), new(-1, 0, 3)];
		foreach (var cyclic in new[] { false, true })
		{
			var curve = CubicCurve.Hermite<Vector3>(Points, velocities, cyclic);
			Assert.Equal(cyclic ? 5 : 4, curve.Segments.Length);
			for (var i = 0; i < 5; i++)
			{
				Near(Points[i], curve.Position(i));
				Near(velocities[i], curve.Velocity(i));
			}
		}
		Near(Points[0], CubicCurve.Hermite<Vector3>(Points, velocities, true).Position(5));
	}

	[Fact]
	public void ACatmullRomSplineGoesThroughAllPointsSmoothly()
	{
		var open = CubicCurve.CatmullRom<Vector3>(Points);
		var closed = CubicCurve.CatmullRom<Vector3>(Points, cyclic: true);
		Assert.Equal((4, 5), (open.Segments.Length, closed.Segments.Length));
		for (var i = 0; i < 5; i++)
		{
			Near(Points[i], open.Position(i));
			Near(Points[i], closed.Position(i));
			Near((Points[(i + 1) % 5] - Points[(i + 4) % 5]) / 2, closed.Velocity(i));
			Near(closed.Segments[(i + 4) % 5].Velocity(1), closed.Velocity(i));
		}
		Near(Points[0], closed.Position(5));
		// At an open end as if it had gone on straight.
		Near(Points[1] - Points[0], open.Velocity(0));
		Near(Points[4] - Points[3], open.Velocity(4));
		Near(Vector3.Zero, CubicCurve.CardinalSpline<Vector3>(0, Points).Velocity(2));
	}

	[Fact]
	public void ABSplineHasNoJumpUpToItsAcceleration()
	{
		var open = CubicCurve.BSpline<Vector3>(Points);
		var closed = CubicCurve.BSpline<Vector3>(Points, cyclic: true);
		Assert.Equal((2, 5), (open.Segments.Length, closed.Segments.Length));
		Near((Points[0] + 4 * Points[1] + Points[2]) / 6, open.Position(0));
		foreach (var (curve, joins) in new[] { (open, 1), (closed, 5) })
			for (var i = 0; i < joins; i++)
			{
				var (a, b) = (curve.Segments[i], curve.Segments[(i + 1) % curve.Segments.Length]);
				Near(a.Position(1), b.Position(0));
				Near(a.Velocity(1), b.Velocity(0));
				Near(a.Acceleration(1), b.Acceleration(0));
			}
	}

	[Fact]
	public void ALinearSplineIsStraight()
	{
		var curve = CubicCurve.Linear([1f, 3f, 0f], cyclic: true);
		Near(2, curve.Position(0.5f));
		Near(1.5f, curve.Position(1.5f));
		Near(0.5f, curve.Position(2.5f));
		Near(1, curve.Position(3));
		Near(-3, curve.Velocity(1.5f));
		// Outside the first and the last go on.
		Near(-1, curve.Position(-1));
		Near(2, curve.Position(4));
		Assert.True(float.IsNaN(curve.Position(float.NaN)));
	}

	[Fact]
	public void TooFewPointsThrow()
	{
		Vector2[] one = [new(1, 1)], three = [new(1, 1), new(2, 2), new(3, 3)];
		Assert.Throws<ArgumentException>(() => CubicCurve.Bezier<Vector2>([]));
		Assert.Throws<ArgumentException>(() => CubicCurve.Bezier<Vector2>(three));
		Assert.Throws<ArgumentException>(() => CubicCurve.CatmullRom<Vector2>(one));
		Assert.Throws<ArgumentException>(() => CubicCurve.CatmullRom<Vector2>(one, true));
		Assert.Throws<ArgumentException>(() => CubicCurve.Hermite<Vector2>(three, one));
		Assert.Throws<ArgumentException>(() => CubicCurve.BSpline<Vector2>(three));
		Assert.Equal(3, CubicCurve.BSpline<Vector2>(three, true).Segments.Length);
		Assert.Throws<ArgumentException>(() => CubicCurve.Linear<Vector2>(one));
	}

	// CSS "ease", and one that is steep and flat.
	[Fact]
	public void ABezierEasingIsThatOfCss()
	{
		var ease = CubicSegment.BezierEasing(new(0.25f, 0.1f), new(0.25f, 1));
		Near(0, ease.Ease(0));
		Near(0.4085f, ease.Ease(0.25f), 1e-3f);
		Near(0.8024f, ease.Ease(0.5f), 1e-3f);
		Near(1, ease.Ease(1));
		Assert.Equal((0, 1, 0), (ease.Ease(-1), ease.Ease(2), ease.Ease(float.NaN)));

		var straight = CubicSegment.BezierEasing(new(0, 0), new(1, 1));
		var harsh = CubicSegment.BezierEasing(new(1, 0), new(0, 1));
		var before = 0f;
		for (var i = 0; i <= 100; i++)
		{
			Near(i / 100f, straight.Ease(i / 100f));
			var now = harsh.Ease(i / 100f);
			Assert.True(now >= before);
			before = now;
		}
		Assert.Throws<ArgumentOutOfRangeException>(() => CubicSegment.BezierEasing(new(1.1f, 0), new(0, 1)));
		Assert.Throws<ArgumentOutOfRangeException>(() => CubicSegment.BezierEasing(new(0, 0), new(float.NaN, 1)));
	}

	[Fact]
	public void SamplingAllocatesNothing()
	{
		var road = CubicCurve.CatmullRom<Vector3>(Points);
		var ease = new EasingCurve<Quaternion>(Quaternion.Identity, new(0, 1, 0, 0), EaseFunction.ElasticOut);
		float Run() => road.Position(1.5f).X + road.Velocity(1.5f).X + ease.Sample(0.5f).X;
		Run();
		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			Run();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}
}
