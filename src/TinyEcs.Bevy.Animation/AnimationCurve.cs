using System.Numerics;

namespace TinyEcs.Bevy.Animation;

/// <summary>How a curve goes from one key to the next.</summary>
public enum Interpolation : byte
{
	/// <summary>Straight; rotations go the short way round.</summary>
	Linear,

	/// <summary>The value of the key before holds until the next.</summary>
	Step,

	/// <summary>The Hermite spline of glTF: in-tangent, value and out-tangent for each key.</summary>
	CubicSpline,
}

internal enum AnimatedProperty : byte
{
	Translation,
	Rotation,
	Scale,
	Weights,
}

/// <summary>
/// The values of one property of a <c>Transform</c>, or of all <see cref="MorphWeights"/> of an entity, over time. Before the first key the first value holds, after the last the
/// last. The arrays are kept, not copied, so curves can share them; do not change them afterwards.
/// </summary>
public sealed class AnimationCurve
{
	private readonly float[] _times;
	// One of the three is not null.
	private readonly Vector3[]? _vectors;
	private readonly Quaternion[]? _rotations;
	private readonly float[]? _weights;
	private readonly Interpolation _interpolation;

	internal AnimatedProperty Property { get; }

	/// <summary>How many weights each key has; 1 for the other properties.</summary>
	internal int Count { get; }

	/// <summary>The time of the last key.</summary>
	internal float End => _times[^1];

	private AnimationCurve(AnimatedProperty property, float[] times, Vector3[]? vectors, Quaternion[]? rotations, Interpolation interpolation, float[]? weights = null, int count = 1)
	{
		Property = property;
		_times = times;
		_vectors = vectors;
		_rotations = rotations;
		_interpolation = interpolation;
		_weights = weights;
		Count = count;
		Check();
	}

	/// <summary>A curve of translations.</summary>
	/// <param name="times">Seconds, one for each key: finite, not below 0, each later than the one before.</param>
	/// <param name="values">One for each key; three with <see cref="Interpolation.CubicSpline"/>.</param>
	/// <param name="interpolation">How to go from key to key.</param>
	/// <exception cref="ArgumentException">The arrays are no curve; the message says where.</exception>
	public static AnimationCurve Translation(float[] times, Vector3[] values, Interpolation interpolation = Interpolation.Linear)
	{
		ArgumentNullException.ThrowIfNull(values);
		return new(AnimatedProperty.Translation, times, values, null, interpolation);
	}

	/// <summary>A curve of rotations. Values are normalised when they are read; tangents may be 0.</summary>
	/// <inheritdoc cref="Translation"/>
	public static AnimationCurve Rotation(float[] times, Quaternion[] values, Interpolation interpolation = Interpolation.Linear)
	{
		ArgumentNullException.ThrowIfNull(values);
		return new(AnimatedProperty.Rotation, times, null, values, interpolation);
	}

	/// <summary>A curve of scales.</summary>
	/// <inheritdoc cref="Translation"/>
	public static AnimationCurve Scale(float[] times, Vector3[] values, Interpolation interpolation = Interpolation.Linear)
	{
		ArgumentNullException.ThrowIfNull(values);
		return new(AnimatedProperty.Scale, times, values, null, interpolation);
	}

	/// <summary>
	/// A curve of all <see cref="MorphWeights"/> of an entity. When it has more than the entity, those are ignored; when it has fewer, it leaves the
	/// others alone.
	/// </summary>
	/// <param name="times">Seconds, one for each key: finite, not below 0, each later than the one before.</param>
	/// <param name="values">
	/// <paramref name="count"/> for each key. With <see cref="Interpolation.CubicSpline"/> three times as many: all in-tangents of the key, then all
	/// values, then all out-tangents.
	/// </param>
	/// <param name="count">How many weights it moves.</param>
	/// <param name="interpolation">How to go from key to key.</param>
	/// <exception cref="ArgumentException">The arrays are no curve, or <paramref name="count"/> is below 1; the message says where.</exception>
	public static AnimationCurve Weights(float[] times, float[] values, int count, Interpolation interpolation = Interpolation.Linear)
	{
		ArgumentNullException.ThrowIfNull(values);
		ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
		return new(AnimatedProperty.Weights, times, null, null, interpolation, values, count);
	}

	/// <summary>The key whose value holds at <paramref name="time"/>, with a duration of 0, or the one before it and the time until the next.</summary>
	private int Find(float time, out float duration)
	{
		duration = 0;
		var last = _times.Length - 1;
		// Written so that NaN is before the first key.
		if (!(time > _times[0]))
			return 0;
		if (time >= _times[last])
			return last;

		var key = Array.BinarySearch(_times, time);
		if (key >= 0)
			return key;
		key = ~key - 1;
		if (_interpolation != Interpolation.Step)
			duration = _times[key + 1] - _times[key];
		return key;
	}

	/// <summary>The parts of the value and the out-tangent of a key, and of the value and the in-tangent of the next.</summary>
	private static (float Value, float Out, float NextValue, float NextIn) Spline(float t, float duration)
	{
		float t2 = t * t, t3 = t2 * t;
		return (2 * t3 - 3 * t2 + 1, duration * (t3 - 2 * t2 + t), -2 * t3 + 3 * t2, duration * (t3 - t2));
	}

	/// <summary>The weights at <paramref name="time"/>, as many as there are and as <paramref name="into"/> has room for.</summary>
	internal void Sample(float time, Span<float> into)
	{
		var key = Find(time, out var duration);
		var here = WeightsOf(key, 1);
		into = into[..Math.Min(into.Length, here.Length)];
		if (duration == 0)
		{
			here[..into.Length].CopyTo(into);
			return;
		}

		var t = (time - _times[key]) / duration;
		var next = WeightsOf(key + 1, 1);
		if (_interpolation == Interpolation.Linear)
		{
			for (var i = 0; i < into.Length; i++)
				into[i] = float.Lerp(here[i], next[i], t);
			return;
		}
		var part = Spline(t, duration);
		ReadOnlySpan<float> leaves = WeightsOf(key, 2), comes = WeightsOf(key + 1, 0);
		for (var i = 0; i < into.Length; i++)
		{
			var value = part.Value * here[i] + part.Out * leaves[i] + part.NextValue * next[i] + part.NextIn * comes[i];
			into[i] = float.IsFinite(value) ? value : here[i];
		}
	}

	/// <param name="key">The number of the key.</param>
	/// <param name="which">With a spline: 0 the in-tangents, 1 the values, 2 the out-tangents.</param>
	private ReadOnlySpan<float> WeightsOf(int key, int which)
		=> _weights.AsSpan((_interpolation == Interpolation.CubicSpline ? key * 3 + which : key) * Count, Count);

	/// <summary>The value at <paramref name="time"/>, not of weights; a rotation as XYZW, normalised.</summary>
	internal Vector4 Sample(float time)
	{
		var key = Find(time, out var duration);
		if (duration == 0)
			return Key(key);

		var t = (time - _times[key]) / duration;
		Vector4 value;
		if (_interpolation == Interpolation.Linear)
		{
			if (_rotations is not null)
			{
				return AsVector(Quaternion.Normalize(Quaternion.Slerp(
					Quaternion.Normalize(_rotations[key]), Quaternion.Normalize(_rotations[key + 1]), t)));
			}
			value = Vector4.Lerp(Key(key), Key(key + 1), t);
		}
		else
		{
			var part = Spline(t, duration);
			value = part.Value * Raw(key * 3 + 1)
				+ part.Out * Raw(key * 3 + 2)
				+ part.NextValue * Raw(key * 3 + 4)
				+ part.NextIn * Raw(key * 3 + 3);
		}

		// Keys and tangents are finite, but what is computed of very large ones may not be.
		if (_rotations is null)
			return IsFinite(value) ? value : Key(key);
		// A spline may pass through 0, which is no rotation.
		var length = value.LengthSquared();
		return float.IsNormal(length) ? value / MathF.Sqrt(length) : Key(key);
	}

	private Vector4 Key(int key)
	{
		var value = Raw(_interpolation == Interpolation.CubicSpline ? key * 3 + 1 : key);
		return _rotations is null ? value : value / value.Length();
	}

	private Vector4 Raw(int index)
		=> _rotations is null ? new(_vectors![index], 0) : AsVector(_rotations[index]);

	private static Vector4 AsVector(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

	internal static bool IsFinite(Vector4 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z) && float.IsFinite(v.W);

	// Files fill curves, so all of one is checked here and Sample trusts it.
	private void Check()
	{
		ArgumentNullException.ThrowIfNull(_times, "times");
		if (_interpolation > Interpolation.CubicSpline)
			throw new ArgumentException($"Unknown interpolation {_interpolation}.");
		if (_times.Length == 0)
			throw new ArgumentException($"A {Property} curve has no keys.");

		var parts = _interpolation == Interpolation.CubicSpline ? 3 : 1;
		var each = (long)parts * Count;
		var count = _weights?.Length ?? _rotations?.Length ?? _vectors!.Length;
		if (count != _times.Length * each)
			throw new ArgumentException($"A {Property} curve with {_times.Length} keys and {_interpolation} has {count} value(s), not {each} for each key.");

		for (var key = 0; key < _times.Length; key++)
		{
			var time = _times[key];
			if (!float.IsFinite(time) || time < 0)
				throw new ArgumentException($"The time of key {key} of a {Property} curve is {time}: it must be finite and not below 0.");
			if (key > 0 && !(time > _times[key - 1]))
				throw new ArgumentException($"The time of key {key} of a {Property} curve is {time}, which is not after {_times[key - 1]}.");

			for (var i = 0; i < each; i++)
			{
				// It fits: there are as many values.
				var index = (int)(key * each) + i;
				if (_weights is null ? IsFinite(Raw(index)) : float.IsFinite(_weights[index]))
					continue;
				var what = parts == 1 || i / Count == 1 ? "value" : i / Count == 0 ? "in-tangent" : "out-tangent";
				var value = _weights?[index].ToString() ?? _rotations?[index].ToString() ?? _vectors![index].ToString();
				throw new ArgumentException($"The {what} of key {key} of a {Property} curve is not finite: {value}.");
			}

			// Too long counts as well: its square is infinite, so it cannot be normalised.
			if (_rotations is not null && !float.IsNormal(Raw(key * parts + parts / 2).LengthSquared()))
				throw new ArgumentException($"The rotation of key {key} has a length of 0 or one too large to normalise.");
		}
	}
}
