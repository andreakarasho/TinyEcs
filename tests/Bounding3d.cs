using System.Numerics;
using TinyEcs.Bevy;

namespace TinyEcs.Tests;

public class Bounding3dTests
{
	private readonly Random _random = new(7);

	private Vector3 Any(float size) => size * new Vector3((float)(_random.NextDouble() * 2 - 1), (float)(_random.NextDouble() * 2 - 1), (float)(_random.NextDouble() * 2 - 1));
	private Aabb3d AnyBox() => new(Any(4), Vector3.Abs(Any(2)));
	private BoundingSphere AnyRound() => new(Any(4), Any(2).Length());
	private static Vector3 In(Aabb3d b, Vector3 unit) => b.Center + b.HalfSize * unit;
	private static void Near(float expected, float actual, float tolerance = 1e-4f)
		=> Assert.True(MathF.Abs(expected - actual) <= tolerance, $"expected {expected}, got {actual}");
	private static void Near(Vector3 expected, Vector3 actual) => Near(0, Vector3.Distance(expected, actual));

	[Fact]
	public void ABoxIsWhatItSays()
	{
		var b = new Aabb3d(new Vector3(1, 2, 3), new Vector3(1, 2, 3));
		Assert.Equal((Vector3.Zero, new Vector3(2, 4, 6)), (b.Min, b.Max));
		Assert.Equal(b, Aabb3d.FromMinMax(b.Min, b.Max));
		Assert.Equal((new Vector3(1, 2, 3), new Vector3(1, 2, 3)), (b.Center, b.HalfSize));
		Assert.Equal(44, b.VisibleArea);
		Near(b.HalfSize.Length(), b.BoundingSphere().Radius);
		Assert.Equal((new Vector3(-1, -1, -1), new Vector3(3, 5, 7)), (b.Grow(Vector3.One).Min, b.Grow(Vector3.One).Max));
		Assert.Equal(b, b.Grow(Vector3.One).Shrink(Vector3.One));
		Assert.Equal(new Aabb3d(b.Center, 2 * b.HalfSize), b.ScaleAroundCenter(new(2)));
		Assert.Equal(new Aabb3d(Vector3.Zero, b.HalfSize), b.TranslatedBy(-b.Center));
		Assert.Equal(new Vector3(2, 0, 3), b.ClosestPoint(new Vector3(5, -1, 3)));
		Assert.Equal(new Vector3(1, 1, 1), b.ClosestPoint(new Vector3(1, 1, 1)));
	}

	[Fact]
	public void ARoundOneIsWhatItSays()
	{
		var s = new BoundingSphere(new Vector3(1, 2, 3), 2);
		Near(8 * MathF.PI, s.VisibleArea);
		Assert.Equal(new Aabb3d(new Vector3(1, 2, 3), Vector3.One * 2), s.Aabb3d());
		Assert.Equal((3, 1, 6), (s.Grow(1).Radius, s.Shrink(1).Radius, s.ScaleAroundCenter(3).Radius));
		Assert.Equal(new Vector3(0, 2, 3), s.TranslatedBy(new Vector3(-1, 0, 0)).Center);
		Assert.Equal(new Vector3(3, 2, 3), s.ClosestPoint(new Vector3(9, 2, 3)));
		Assert.Equal(new Vector3(1, 1, 3), s.ClosestPoint(new Vector3(1, 1, 3)));
	}

	[Fact]
	public void APointCloudIsInsideOfBoth()
	{
		for (var i = 0; i < 200; i++)
		{
			var points = Enumerable.Range(0, 1 + i % 9).Select(_ => Any(5)).ToArray();
			var (b, s) = (Aabb3d.FromPointCloud(points), BoundingSphere.FromPointCloud(points));
			Assert.All(points, p => Assert.Equal(p, b.ClosestPoint(p)));
			Assert.All(points, p => Near(p, s.ClosestPoint(p)));
		}
		Assert.Throws<ArgumentException>(() => Aabb3d.FromPointCloud([]));
		Assert.Throws<ArgumentException>(() => BoundingSphere.FromPointCloud([]));
	}

	[Fact]
	public void WhatTouchesAndWhatIsInside()
	{
		var one = new Aabb3d(Vector3.Zero, Vector3.One);
		Assert.True(one.Intersects(one.TranslatedBy(new Vector3(2, 0, 0))));
		Assert.False(one.Intersects(one.TranslatedBy(new Vector3(2.01f, 0, 0))));
		Assert.True(one.Contains(one) && one.Contains(one.Shrink(new(0.1f))) && !one.Shrink(new(0.1f)).Contains(one));
		Assert.False(one.Contains(one.TranslatedBy(new Vector3(0, 0.1f, 0))));
		var ball = new BoundingSphere(Vector3.Zero, 1);
		Assert.True(ball.Intersects(ball.TranslatedBy(new Vector3(2, 0, 0))) && !ball.Intersects(ball.TranslatedBy(new Vector3(2.01f, 0, 0))));
		Assert.True(ball.Contains(ball) && ball.Contains(new(new Vector3(0.5f, 0, 0), 0.5f)) && !ball.Contains(new(new Vector3(0.5f, 0, 0), 0.6f)) && !ball.Contains(new(Vector3.Zero, 2)));
		Assert.True(one.Intersects(new BoundingSphere(new Vector3(2, 0, 0), 1)) && new BoundingSphere(new Vector3(2, 0, 0), 1).Intersects(one));
		// Near a corner, where the box around the round one would touch.
		Assert.False(one.Intersects(new BoundingSphere(new Vector3(1.9f, 1.9f, 1.9f), 1)));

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
			Assert.True(s.Merge(t).Radius <= Vector3.Distance(s.Center, t.Center) + s.Radius + t.Radius);
		}
		Assert.Equal(ball, ball.Merge(new(new Vector3(0.5f, 0, 0), 0.1f)));
		Assert.Equal(ball, new BoundingSphere(new Vector3(0.5f, 0, 0), 0.1f).Merge(ball));
		Assert.Equal(ball, ball.Merge(ball));
	}

	[Fact]
	public void TurnedItHoldsItsCornersAndNoMore()
	{
		for (var i = 0; i < 200; i++)
		{
			var b = AnyBox();
			var turn = Quaternion.CreateFromYawPitchRoll(Any(4).X, Any(4).Y, Any(4).Z);
			var move = Any(3);
			var matrix = Matrix4x4.CreateFromQuaternion(turn);
			var corners = Enumerable.Range(0, 8).Select(k => Vector3.Transform(In(b, new((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)), matrix) + move).ToArray();
			var expected = Aabb3d.FromPointCloud(corners);
			var turned = b.TransformedBy(move, turn);
			Near(expected.Min, turned.Min);
			Near(expected.Max, turned.Max);
			Near(Vector3.Transform(b.Center, matrix) + move, b.BoundingSphere().TransformedBy(move, turn).Center);
		}
	}

	[Fact]
	public void ARayHitsABoxOnlyInFront()
	{
		var b = new Aabb3d(new Vector3(5, 0, 0), Vector3.One);
		RayCast3d Ray(Vector3 from, Vector3 way, float max = 100) => new(from, way, max);
		Assert.Equal(4, Ray(Vector3.Zero, new Vector3(1, 0, 0)).AabbIntersectionAt(b));
		Assert.Equal(4, Ray(Vector3.Zero, new Vector3(20, 0, 0)).AabbIntersectionAt(b)); // in any length
		Assert.Equal(4, Ray(new Vector3(10, 0, 0), new Vector3(-1, 0, 0)).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector3.Zero, new Vector3(-1, 0, 0)).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector3.Zero, new Vector3(0, 1, 0), float.PositiveInfinity).AabbIntersectionAt(b));
		Assert.Equal(0, Ray(new Vector3(5, 0, 0), new Vector3(0, 1, 0)).AabbIntersectionAt(b));
		Assert.Equal(4, Ray(Vector3.Zero, new Vector3(1, 0, 0), 4).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector3.Zero, new Vector3(1, 0, 0), 3.9f).AabbIntersectionAt(b));
		Assert.Null(Ray(Vector3.Zero, new Vector3(1, 0, 0), -1).AabbIntersectionAt(b));
		// Along one of its sides.
		foreach (var way in new[] { new Vector3(1, 0, 0), new Vector3(1, -0.0f, 0), new Vector3(1, 1e-41f, 0) })
			Assert.Equal(4, Ray(new Vector3(0, 1, 0), way).AabbIntersectionAt(b));
		Assert.True(Ray(Vector3.Zero, new Vector3(1, 0, 0)).Intersects(b));

		foreach (var wrong in new[] { Vector3.Zero, new Vector3(float.NaN), new Vector3(float.PositiveInfinity) })
			Assert.Throws<ArgumentException>(() => Ray(Vector3.Zero, wrong));
	}

	[Fact]
	public void ARayHitsARoundOneOnlyInFront()
	{
		var s = new BoundingSphere(new Vector3(5, 0, 0), 1);
		Assert.Equal(4, new RayCast3d(Vector3.Zero, new Vector3(1, 0, 0), 100).SphereIntersectionAt(s));
		Assert.Null(new RayCast3d(Vector3.Zero, new Vector3(-1, 0, 0), 100).SphereIntersectionAt(s));
		Assert.Null(new RayCast3d(Vector3.Zero, new Vector3(1, 0, 0), 3).SphereIntersectionAt(s));
		Assert.Null(new RayCast3d(new Vector3(0, 1.01f, 0), new Vector3(1, 0, 0), 100).SphereIntersectionAt(s));
		Assert.Equal(0, new RayCast3d(new Vector3(5.5f, 0, 0), new Vector3(1, 0, 0), 100).SphereIntersectionAt(s));
		Assert.True(new RayCast3d(Vector3.Zero, new Vector3(1, 0, 0), 100).Intersects(s));
	}

	[Theory]
	[InlineData(1e-45f)]
	[InlineData(1e-20f)]
	[InlineData(1e20f)]
	[InlineData(float.MaxValue)]
	public void ADirectionMayHaveAnyLength(float length)
	{
		var ray = new RayCast3d(Vector3.Zero, new Vector3(length, -length, 0), 100);
		Near(new Vector3(1, -1, 0) / MathF.Sqrt(2), ray.Direction);
		Near(4 * MathF.Sqrt(2), ray.AabbIntersectionAt(new(new Vector3(5, -5, 0), Vector3.One))!.Value);
	}

	// It has no direction and no length: it hits what it is in.
	[Fact]
	public void ADefaultRayHitsNothingElsewhere()
	{
		var box = new Aabb3d(new Vector3(5, 0, 0), Vector3.One);
		var round = new BoundingSphere(new Vector3(5, 0, 0), 1);
		Assert.Null(default(RayCast3d).AabbIntersectionAt(box));
		Assert.Null(default(RayCast3d).SphereIntersectionAt(round));
		Assert.Null(default(AabbCast3d).AabbCollisionAt(box));
		Assert.Equal(0, default(RayCast3d).AabbIntersectionAt(new(Vector3.Zero, Vector3.One)));
	}

	// Against small steps along the way.
	[Fact]
	public void CastsFindWhatStepsFind()
	{
		var hits = 0;
		for (var i = 0; i < 1500; i++)
		{
			var (from, way, max) = (Any(8), Any(1), 12f);
			var ray = new RayCast3d(from, way, max);
			Aabb3d box = AnyBox(), moved = AnyBox();
			BoundingSphere round = AnyRound(), movedRound = AnyRound();
			Check(ray.AabbIntersectionAt(box), t => Vector3.Distance(box.ClosestPoint(At(t)), At(t)));
			Check(ray.SphereIntersectionAt(round), t => Vector3.Distance(round.ClosestPoint(At(t)), At(t)));
			Check(new AabbCast3d(moved, from, way, max).AabbCollisionAt(box), t =>
			{
				var there = moved.TranslatedBy(At(t));
				return Vector3.Max(Vector3.Max(there.Min - box.Max, box.Min - there.Max), Vector3.Zero).Length();
			});
			Check(new BoundingSphereCast(movedRound, from, way, max).SphereCollisionAt(round), t =>
				MathF.Max(Vector3.Distance(movedRound.Center + At(t), round.Center) - movedRound.Radius - round.Radius, 0));

			Vector3 At(float t) => ray.Origin + ray.Direction * t;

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
		Assert.True(new AabbCast3d(new(Vector3.Zero, Vector3.One), Vector3.Zero, new Vector3(1, 0, 0), 5).Intersects(new Aabb3d(new Vector3(5, 1.5f, 0), Vector3.One)));
		Assert.True(new BoundingSphereCast(new(Vector3.Zero, 1), Vector3.Zero, new Vector3(1, 0, 0), 5).Intersects(new BoundingSphere(new Vector3(5, 1.5f, 0), 1)));
	}
}
