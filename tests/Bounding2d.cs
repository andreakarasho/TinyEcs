using System.Numerics;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public class Bounding2dTests
{
	private readonly Random _random = new(7);

	private Vector2 Any(float size) => size * new Vector2((float)(_random.NextDouble() * 2 - 1), (float)(_random.NextDouble() * 2 - 1));
	private Aabb2d AnyBox() => new(Any(4), Vector2.Abs(Any(2)));
	private BoundingCircle AnyRound() => new(Any(4), Any(2).Length());
	private static Vector2 In(Aabb2d b, Vector2 unit) => b.Center + b.HalfSize * unit;
	private static void Near(float expected, float actual, float tolerance = 1e-4f)
		=> Assert.True(MathF.Abs(expected - actual) <= tolerance, $"expected {expected}, got {actual}");
	private static void Near(Vector2 expected, Vector2 actual) => Near(0, Vector2.Distance(expected, actual));

	[Fact]
	public void ABoxIsWhatItSays()
	{
		var b = new Aabb2d(new Vector2(1, 2), new Vector2(1, 2));
		Assert.Equal((Vector2.Zero, new Vector2(2, 4)), (b.Min, b.Max));
		Assert.Equal(b, Aabb2d.FromMinMax(b.Min, b.Max));
		Assert.Equal((new Vector2(1, 2), new Vector2(1, 2)), (b.Center, b.HalfSize));
		Assert.Equal(8, b.VisibleArea);
		Near(b.HalfSize.Length(), b.BoundingCircle().Radius);
		Assert.Equal((new Vector2(-1, -1), new Vector2(3, 5)), (b.Grow(Vector2.One).Min, b.Grow(Vector2.One).Max));
		Assert.Equal(b, b.Grow(Vector2.One).Shrink(Vector2.One));
		Assert.Equal(new Aabb2d(b.Center, 2 * b.HalfSize), b.ScaleAroundCenter(new(2)));
		Assert.Equal(new Aabb2d(Vector2.Zero, b.HalfSize), b.TranslatedBy(-b.Center));
		Assert.Equal(new Vector2(2, 0), b.ClosestPoint(new Vector2(5, -1)));
		Assert.Equal(new Vector2(1, 1), b.ClosestPoint(new Vector2(1, 1)));
	}

	[Fact]
	public void ARoundOneIsWhatItSays()
	{
		var s = new BoundingCircle(new Vector2(1, 2), 2);
		Near(4 * MathF.PI, s.VisibleArea);
		Assert.Equal(new Aabb2d(new Vector2(1, 2), Vector2.One * 2), s.Aabb2d());
		Assert.Equal((3, 1, 6), (s.Grow(1).Radius, s.Shrink(1).Radius, s.ScaleAroundCenter(3).Radius));
		Assert.Equal(new Vector2(0, 2), s.TranslatedBy(new Vector2(-1, 0)).Center);
		Assert.Equal(new Vector2(3, 2), s.ClosestPoint(new Vector2(9, 2)));
		Assert.Equal(new Vector2(1, 1), s.ClosestPoint(new Vector2(1, 1)));
	}

	[Fact]
	public void APointCloudIsInsideOfBoth()
	{
		for (var i = 0; i < 200; i++)
		{
			var points = Enumerable.Range(0, 1 + i % 9).Select(_ => Any(5)).ToArray();
			var (b, s) = (Aabb2d.FromPointCloud(points), BoundingCircle.FromPointCloud(points));
			Assert.All(points, p => Assert.Equal(p, b.ClosestPoint(p)));
			Assert.All(points, p => Near(p, s.ClosestPoint(p)));
		}
		Assert.Throws<ArgumentException>(() => Aabb2d.FromPointCloud([]));
		Assert.Throws<ArgumentException>(() => BoundingCircle.FromPointCloud([]));
	}

	[Fact]
	public void WhatTouchesAndWhatIsInside()
	{
		var one = new Aabb2d(Vector2.Zero, Vector2.One);
		Assert.True(one.Intersects(one.TranslatedBy(new Vector2(2, 0))));
		Assert.False(one.Intersects(one.TranslatedBy(new Vector2(2.01f, 0))));
		Assert.True(one.Contains(one) && one.Contains(one.Shrink(new(0.1f))) && !one.Shrink(new(0.1f)).Contains(one));
		Assert.False(one.Contains(one.TranslatedBy(new Vector2(0, 0.1f))));
		var ball = new BoundingCircle(Vector2.Zero, 1);
		Assert.True(ball.Intersects(ball.TranslatedBy(new Vector2(2, 0))) && !ball.Intersects(ball.TranslatedBy(new Vector2(2.01f, 0))));
		Assert.True(ball.Contains(ball) && ball.Contains(new(new Vector2(0.5f, 0), 0.5f)) && !ball.Contains(new(new Vector2(0.5f, 0), 0.6f)) && !ball.Contains(new(Vector2.Zero, 2)));
		Assert.True(one.Intersects(new BoundingCircle(new Vector2(2, 0), 1)) && new BoundingCircle(new Vector2(2, 0), 1).Intersects(one));
		// Near a corner, where the box around the round one would touch.
		Assert.False(one.Intersects(new BoundingCircle(new Vector2(1.9f, 1.9f), 1)));

		for (var i = 0; i < 1000; i++)
		{
			var (a, b, s, t) = (AnyBox(), AnyBox(), AnyRound(), AnyRound());
			// From the middle of one to the nearest in the other, and back: that is in both if they meet.
			var shared = a.ClosestPoint(b.ClosestPoint(a.Center));
			Assert.Equal(b.ClosestPoint(shared) == shared, a.Intersects(b));
			Assert.Equal(a.Intersects(b), b.Intersects(a));
			var both = a.Merge(b);
			Assert.True(both.Contains(a) && both.Contains(b));
			var round = s.Merge(t).Grow(1e-4f);
			Assert.True(round.Contains(s) && round.Contains(t), $"{s} {t}");
			Assert.True(s.Merge(t).Radius <= Vector2.Distance(s.Center, t.Center) + s.Radius + t.Radius);
		}
		Assert.Equal(ball, ball.Merge(new(new Vector2(0.5f, 0), 0.1f)));
		Assert.Equal(ball, new BoundingCircle(new Vector2(0.5f, 0), 0.1f).Merge(ball));
		Assert.Equal(ball, ball.Merge(ball));
	}

	[Fact]
	public void TurnedItHoldsItsCornersAndNoMore()
	{
		for (var i = 0; i < 200; i++)
		{
			var b = AnyBox();
			var turn = Any(4).X;
			var move = Any(3);
			var matrix = Matrix3x2.CreateRotation(turn);
			var corners = Enumerable.Range(0, 4).Select(k => Vector2.Transform(In(b, new((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1)), matrix) + move).ToArray();
			var expected = Aabb2d.FromPointCloud(corners);
			var turned = b.TransformedBy(move, turn);
			Near(expected.Min, turned.Min);
			Near(expected.Max, turned.Max);
			Near(Vector2.Transform(b.Center, matrix) + move, b.BoundingCircle().TransformedBy(move, turn).Center);
		}
	}

	[Fact]
	public void ARayHitsABoxOnlyInFront()
	{
		var b = new Aabb2d(new Vector2(5, 0), Vector2.One);
		RayCast2d Ray(Vector2 from, Vector2 way, float max = 100) => new(from, way, max);
		Assert.Equal(4, Ray(Vector2.Zero, new Vector2(1, 0)).AabbIntersectionAt(b));
		Assert.Equal(4, Ray(Vector2.Zero, new Vector2(20, 0)).AabbIntersectionAt(b)); // in any length
		Assert.Equal(4, Ray(new Vector2(10, 0), new Vector2(-1, 0)).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector2.Zero, new Vector2(-1, 0)).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector2.Zero, new Vector2(0, 1), float.PositiveInfinity).AabbIntersectionAt(b));
		Assert.Equal(0, Ray(new Vector2(5, 0), new Vector2(0, 1)).AabbIntersectionAt(b));
		Assert.Equal(4, Ray(Vector2.Zero, new Vector2(1, 0), 4).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector2.Zero, new Vector2(1, 0), 3.9f).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector2.Zero, new Vector2(1, 0), -1).AabbIntersectionAt(b));
		// Along one of its sides.
		foreach (var way in new[] { new Vector2(1, 0), new Vector2(1, -0.0f), new Vector2(1, 1e-41f) })
			Assert.Equal(4, Ray(new Vector2(0, 1), way).AabbIntersectionAt(b));
		Assert.True(Ray(Vector2.Zero, new Vector2(1, 0)).Intersects(b));

		foreach (var wrong in new[] { Vector2.Zero, new Vector2(float.NaN), new Vector2(float.PositiveInfinity) })
			Assert.Throws<ArgumentException>(() => Ray(Vector2.Zero, wrong));
	}

	[Fact]
	public void ARayHitsARoundOneOnlyInFront()
	{
		var s = new BoundingCircle(new Vector2(5, 0), 1);
		Assert.Equal(4, new RayCast2d(Vector2.Zero, new Vector2(1, 0), 100).CircleIntersectionAt(s));
		Assert.Null(new RayCast2d(Vector2.Zero, new Vector2(-1, 0), 100).CircleIntersectionAt(s));
		Assert.Null(new RayCast2d(Vector2.Zero, new Vector2(1, 0), 3).CircleIntersectionAt(s));
		Assert.Null(new RayCast2d(new Vector2(0, 1.01f), new Vector2(1, 0), 100).CircleIntersectionAt(s));
		Assert.Equal(0, new RayCast2d(new Vector2(5.5f, 0), new Vector2(1, 0), 100).CircleIntersectionAt(s));
		Assert.True(new RayCast2d(Vector2.Zero, new Vector2(1, 0), 100).Intersects(s));
	}

	[Theory]
	[InlineData(1e-45f)]
	[InlineData(1e-20f)]
	[InlineData(1e20f)]
	[InlineData(float.MaxValue)]
	public void ADirectionMayHaveAnyLength(float length)
	{
		var ray = new RayCast2d(Vector2.Zero, new Vector2(length, -length), 100);
		Near(new Vector2(1, -1) / MathF.Sqrt(2), ray.Direction);
		Near(4 * MathF.Sqrt(2), ray.AabbIntersectionAt(new(new Vector2(5, -5), Vector2.One))!.Value);
	}

	// It has no direction and no length: it hits what it is in.
	[Fact]
	public void ADefaultRayHitsNothingElsewhere()
	{
		var box = new Aabb2d(new Vector2(5, 0), Vector2.One);
		var round = new BoundingCircle(new Vector2(5, 0), 1);
		Assert.Null(default(RayCast2d).AabbIntersectionAt(box));
		Assert.Null(default(RayCast2d).CircleIntersectionAt(round));
		Assert.Null(default(AabbCast2d).AabbCollisionAt(box));
		Assert.Equal(0, default(RayCast2d).AabbIntersectionAt(new(Vector2.Zero, Vector2.One)));
	}

	// The example of the docs, for something that stands still.
	[Theory]
	[InlineData(0, null)]
	[InlineData(100, 1.5f)]
	public void HowFarABallCanGo(float speed, float? expected)
	{
		var (position, velocity, dt) = (Vector2.Zero, new Vector2(speed, 0), 0.1f);
		var blast = new BoundingCircle(new(5, 0), 3);

		var ball = new BoundingCircle(Vector2.Zero, 0.5f);
		float? free = velocity == Vector2.Zero ? null
			: new BoundingCircleCast(ball, position, velocity, velocity.Length() * dt).CircleCollisionAt(blast);

		Assert.Equal(expected, free);
	}

	// Against small steps along the way.
	[Fact]
	public void CastsFindWhatStepsFind()
	{
		var hits = 0;
		for (var i = 0; i < 1500; i++)
		{
			var (from, way, max) = (Any(8), Any(1), 12f);
			var ray = new RayCast2d(from, way, max);
			Aabb2d box = AnyBox(), moved = AnyBox();
			BoundingCircle round = AnyRound(), movedRound = AnyRound();
			Check(ray.AabbIntersectionAt(box), t => Vector2.Distance(box.ClosestPoint(At(t)), At(t)));
			Check(ray.CircleIntersectionAt(round), t => Vector2.Distance(round.ClosestPoint(At(t)), At(t)));
			Check(new AabbCast2d(moved, from, way, max).AabbCollisionAt(box), t =>
			{
				var there = moved.TranslatedBy(At(t));
				return Vector2.Max(Vector2.Max(there.Min - box.Max, box.Min - there.Max), Vector2.Zero).Length();
			});
			Check(new BoundingCircleCast(movedRound, from, way, max).CircleCollisionAt(round), t =>
				MathF.Max(Vector2.Distance(movedRound.Center + At(t), round.Center) - movedRound.Radius - round.Radius, 0));

			Vector2 At(float t) => ray.Origin + ray.Direction * t;

			// The gap is 0 where it says, and nowhere before.
			void Check(float? hit, Func<float, float> gap)
			{
				var until = hit ?? max;
				for (var t = 0f; t < until - 0.01f; t += 0.05f)
					Assert.True(gap(t) > 0, $"{hit}: touches at {t} already");
				if (hit is not { } at)
					return;
				hits++;
				Near(0, gap(at), 1e-3f);
			}
		}
		Assert.InRange(hits, 300, 5000);
		Assert.True(new AabbCast2d(new(Vector2.Zero, Vector2.One), Vector2.Zero, new Vector2(1, 0), 5).Intersects(new Aabb2d(new Vector2(5, 1.5f), Vector2.One)));
		Assert.True(new BoundingCircleCast(new(Vector2.Zero, 1), Vector2.Zero, new Vector2(1, 0), 5).Intersects(new BoundingCircle(new Vector2(5, 1.5f), 1)));
	}
}
