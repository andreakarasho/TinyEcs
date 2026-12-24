using System.Numerics;
using System.Text;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

public sealed class AnimationClipTests
{
	private static readonly Vector3 End = new(4, 2, 0);

	private static void Close(Vector4 expected, Vector4 actual)
		=> Assert.True(Vector4.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");

	private static Vector4 V(Vector3 value) => new(value, 0);

	private static Vector4 V(Quaternion value) => new(value.X, value.Y, value.Z, value.W);

	private static Quaternion AroundY(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);

	[Fact]
	public void LinearGoesStraight()
	{
		var curve = AnimationCurve.Translation([0, 2], [Vector3.Zero, End]);

		Close(V(Vector3.Zero), curve.Sample(-1));
		Close(V(End * (0.5f / 2)), curve.Sample(0.5f));
		Close(V(End), curve.Sample(2));
		Close(V(End), curve.Sample(9));
		Assert.Equal(AnimatedProperty.Translation, curve.Property);
		Assert.Equal(2, curve.End);
	}

	[Fact]
	public void StepKeepsTheKeyBefore()
	{
		var curve = AnimationCurve.Scale([0, 2], [Vector3.Zero, End], Interpolation.Step);

		Close(V(Vector3.Zero), curve.Sample(1.999f));
		Close(V(End), curve.Sample(2));
		Assert.Equal(AnimatedProperty.Scale, curve.Property);
	}

	[Fact]
	public void SplineIsThatOfTheFormat()
	{
		// In-tangent, value, out-tangent for each key.
		Vector3 v0 = new(1, 2, 3), b0 = new(3, 0, -1), a1 = new(1, 5, 2), v1 = new(-2, 4, 0);
		var curve = AnimationCurve.Translation([0, 2], [new(7), v0, b0, a1, v1, new(9)], Interpolation.CubicSpline);

		const float dt = 2;
		float t = 0.5f / dt, t2 = t * t, t3 = t2 * t;
		var expected = (2 * t3 - 3 * t2 + 1) * v0 + dt * (t3 - 2 * t2 + t) * b0 + (-2 * t3 + 3 * t2) * v1 + dt * (t3 - t2) * a1;

		Close(V(expected), curve.Sample(0.5f));
		Close(V(v0), curve.Sample(-1));
		Close(V(v0), curve.Sample(0));
		Close(V(v1), curve.Sample(2));
		Close(V(v1), curve.Sample(3));
	}

	[Theory]
	[InlineData(Interpolation.Linear, float.MaxValue, 0)]
	[InlineData(Interpolation.CubicSpline, 4, 1e38f)]
	[InlineData(Interpolation.CubicSpline, float.MaxValue, 0)]
	public void WhatIsTooLargeIsFinite(Interpolation interpolation, float value, float tangent)
	{
		Vector3 v = new(value), t = new(tangent);
		foreach (var make in new[] { AnimationCurve.Translation, AnimationCurve.Scale })
		{
			var curve = make([0, 100], interpolation == Interpolation.CubicSpline ? [t, v, t, t, v, t] : [v, v], interpolation);
			for (var i = 1; i < 100; i++)
			{
				var got = curve.Sample(i);
				Assert.True(float.IsFinite(got.X) && float.IsFinite(got.Y) && float.IsFinite(got.Z), $"{got} at {i}");
			}
			// There the spline is infinite, so the key before holds.
			Assert.InRange(curve.Sample(25).X, value * 0.9999f, value);
		}
	}

	[Fact]
	public void SplinesOfRotationsAreNormalised()
	{
		Quaternion zero = default, v0 = Quaternion.Identity, v1 = AroundY(90);
		var curve = AnimationCurve.Rotation([0, 1], [zero, v0, zero, zero, v1, zero], Interpolation.CubicSpline);

		// Halfway, with tangents of 0, Hermite is half of each key.
		Close(V(Quaternion.Normalize((v0 + v1) * 0.5f)), curve.Sample(0.5f));
	}

	[Fact]
	public void SplineThroughNothingStaysARotation()
	{
		Quaternion zero = default, v0 = Quaternion.Identity, v1 = -Quaternion.Identity;
		var curve = AnimationCurve.Rotation([0, 1], [zero, v0, zero, zero, v1, zero], Interpolation.CubicSpline);

		Close(V(v0), curve.Sample(0.5f));
	}

	[Fact]
	public void RotationsGoTheShortWay()
	{
		var curve = AnimationCurve.Rotation([0, 1], [Quaternion.Identity, -AroundY(90)]);
		var half = curve.Sample(0.5f);

		Close(V(AroundY(45)), half);
		Assert.InRange(half.Length(), 0.99999f, 1.00001f);
		Assert.Equal(AnimatedProperty.Rotation, curve.Property);
	}

	[Theory]
	[InlineData(Interpolation.Linear)]
	[InlineData(Interpolation.Step)]
	public void RotationsAreNormalised(Interpolation interpolation)
	{
		var curve = AnimationCurve.Rotation([0, 1], [AroundY(30) * 3, AroundY(30) * 0.5f], interpolation);

		foreach (var time in new[] { 0, 0.5f, 1 })
			Close(V(AroundY(30)), curve.Sample(time));
	}

	[Fact]
	public void OneKeyIsEverywhere()
	{
		var curve = AnimationCurve.Translation([1], [End]);
		var spline = AnimationCurve.Translation([1], [new(7), End, new(9)], Interpolation.CubicSpline);

		foreach (var time in new[] { -1, 0, 1, 5, float.NaN })
		{
			Close(V(End), curve.Sample(time));
			Close(V(End), spline.Sample(time));
		}
	}

	[Fact]
	public void KeysAreFoundInALongCurve()
	{
		var times = new float[1000];
		var values = new Vector3[1000];
		for (var i = 0; i < times.Length; i++)
			(times[i], values[i]) = (i * 0.5f, new(i * i % 101, i, 0));
		var curve = AnimationCurve.Translation(times, values);

		for (var i = 0; i < times.Length; i++)
		{
			Close(V(values[i]), curve.Sample(times[i]));
			if (i + 1 < times.Length)
				Close(V((values[i] + values[i + 1]) / 2), curve.Sample((times[i] + times[i + 1]) / 2));
		}
	}

	public static TheoryData<string, Action> NoCurves => new()
	{
		{ "no keys", () => AnimationCurve.Translation([], []) },
		{ "key 1", () => AnimationCurve.Translation([1, 1], [default, default]) },
		{ "key 2", () => AnimationCurve.Translation([0, 2, 1], [default, default, default]) },
		{ "key 1", () => AnimationCurve.Translation([0, float.NaN], [default, default]) },
		{ "key 1", () => AnimationCurve.Translation([0, float.PositiveInfinity], [default, default]) },
		{ "key 0", () => AnimationCurve.Translation([-1], [default]) },
		{ "1 value", () => AnimationCurve.Scale([0, 1], [default]) },
		{ "2 value", () => AnimationCurve.Translation([0, 1], [default, default], Interpolation.CubicSpline) },
		{ "3 value", () => AnimationCurve.Translation([0], [default, default, default]) },
		{ "key 1", () => AnimationCurve.Translation([0, 1], [default, new(0, float.NaN, 0)]) },
		{ "key 0", () => AnimationCurve.Scale([0], [new(float.PositiveInfinity)]) },
		{ "The in-tangent of key 0", () => AnimationCurve.Translation([0], [new(float.NaN), default, default], Interpolation.CubicSpline) },
		{ "The value of key 0", () => AnimationCurve.Translation([0], [default, new(float.NaN), default], Interpolation.CubicSpline) },
		{ "The out-tangent of key 0", () => AnimationCurve.Translation([0], [default, default, new(float.NaN)], Interpolation.CubicSpline) },
		{ $"not finite: {new Vector3(0, float.NaN, 0)}.", () => AnimationCurve.Translation([0], [new(0, float.NaN, 0)]) },
		{ "key 1", () => AnimationCurve.Rotation([0, 1], [Quaternion.Identity, default]) },
		{ "key 0", () => AnimationCurve.Rotation([0], [new(float.NaN, 0, 0, 1)]) },
		{ "key 0", () => AnimationCurve.Rotation([0], [new(1e30f, 0, 0, 1)]) },
		{ "key 0", () => AnimationCurve.Rotation([0], [new(float.NaN, 0, 0, 0), Quaternion.Identity, default], Interpolation.CubicSpline) },
		{ "interpolation", () => AnimationCurve.Translation([0], [default], (Interpolation)9) },
		{ "times", () => AnimationCurve.Translation(null!, []) },
		{ "values", () => AnimationCurve.Rotation([0], null!) },
	};

	[Theory]
	[MemberData(nameof(NoCurves))]
	public void RefusesWhatIsNoCurve(string says, Action make)
		=> Assert.Contains(says, Assert.ThrowsAny<ArgumentException>(make).Message);

	[Fact]
	public void DurationIsTheLastKeyOfAll()
	{
		var clip = new AnimationClip();
		Assert.Equal(0, clip.Duration);

		clip.AddCurve(new(1), AnimationCurve.Translation([0, 1], [default, default]));
		clip.AddCurve(new(2), AnimationCurve.Translation([3], [default]));
		clip.AddCurve(new(3), AnimationCurve.Translation([2], [default]));
		Assert.Equal(3, clip.Duration);

		clip.Duration = 5;
		Assert.Equal(5, clip.Duration);
		Assert.Throws<ArgumentOutOfRangeException>(() => clip.Duration = float.NaN);
		Assert.Throws<ArgumentOutOfRangeException>(() => clip.Duration = -1);
		Assert.Throws<ArgumentOutOfRangeException>(() => clip.Duration = float.PositiveInfinity);
		Assert.Equal(5, clip.Duration);
	}

	[Fact]
	public void CurvesAreFoundByTargetAndProperty()
	{
		var clip = new AnimationClip();
		var translation = AnimationCurve.Translation([0], [default]);
		var rotation = AnimationCurve.Rotation([0], [Quaternion.Identity]);
		var scale = AnimationCurve.Scale([0], [Vector3.One]);
		clip.AddCurve(new(1), translation);
		clip.AddCurve(new(1), rotation);
		clip.AddCurve(new(1), scale);
		clip.AddCurve(new(2), scale);

		Assert.True(clip.TryGetCurves(new(1), out var all));
		Assert.Equal((translation, rotation, scale), (all.Translation, all.Rotation, all.Scale));
		Assert.True(clip.TryGetCurves(new(2), out var one));
		Assert.Equal((null, null, scale), (one.Translation, one.Rotation, one.Scale));
		Assert.False(clip.TryGetCurves(new(3), out _));
	}

	[Fact]
	public void SecondCurveOfAPropertyIsRefused()
	{
		var clip = new AnimationClip();
		var first = AnimationCurve.Translation([1], [default]);
		clip.AddCurve(new(1), first);

		Assert.Throws<ArgumentException>(() => clip.AddCurve(new(1), AnimationCurve.Translation([9], [default])));
		Assert.Equal(1, clip.Duration);
		Assert.True(clip.TryGetCurves(new(1), out var curves));
		Assert.Same(first, curves.Translation);
	}

	[Fact]
	public void IdIsTheSameInEveryRun()
	{
		var hash = 14695981039346656037ul;
		foreach (var name in new[] { "Hips", "Spine", "Bein é 🦊" })
		{
			foreach (var b in Encoding.UTF8.GetBytes(name))
				hash = unchecked((hash ^ b) * 1099511628211);
			hash = unchecked((hash ^ 0xFF) * 1099511628211);
		}

		Assert.Equal(hash, AnimationTargetId.FromNames("Hips", "Spine", "Bein é 🦊").Value);
		Assert.NotEqual(AnimationTargetId.FromNames("ab", "c"), AnimationTargetId.FromNames("a", "bc"));
		Assert.Equal(AnimationTargetId.FromNames("a", "b"), AnimationTargetId.FromNames("a").Then("b"));
	}

	[Fact]
	public void GraphKeepsItsNodes()
	{
		var clips = new Assets<AnimationClip>();
		var (walk, run) = (clips.Add(new()), clips.Add(new()));
		var graph = AnimationGraph.FromClips([walk, run], out var nodes);

		Assert.Equal(0, graph.Root.Value);
		Assert.Equal(2, nodes.Length);
		Assert.Equal(nodes, graph.Nodes[0].Children);
		Assert.Equal((walk, 1f), (graph.Nodes[nodes[0].Value].Clip!.Value, graph.Nodes[nodes[0].Value].Weight));
		Assert.Equal((run, 1f), (graph.Nodes[nodes[1].Value].Clip!.Value, graph.Nodes[nodes[1].Value].Weight));

		var blend = graph.AddBlend(0.5f, graph.Root);
		var below = graph.AddClip(walk, 0.25f, blend);
		Assert.Null(graph.Nodes[blend.Value].Clip);
		Assert.Equal(new[] { below }, graph.Nodes[blend.Value].Children);
		Assert.Equal(0.25f, graph.Nodes[below.Value].Weight);

		Assert.Throws<ArgumentException>(() => graph.AddClip(walk, 1, nodes[0]));
		Assert.Throws<ArgumentException>(() => graph.AddBlend(1, new(99)));
		Assert.Throws<ArgumentException>(() => graph.AddBlend(1, new(-1)));

		var single = AnimationGraph.FromClip(walk, out var node);
		Assert.Equal(new[] { node }, single.Nodes[0].Children);
	}
}
