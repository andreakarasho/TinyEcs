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
	/// <summary>What <see cref="AnimationCurve.Animated"/> says.</summary>
	Field,
}

/// <summary>
/// The values of one property of a <c>Transform</c> or of any other component, or of all <see cref="MorphWeights"/> of an entity, over time. Before the first key the
/// first value holds, after the last the last. The arrays are kept, not copied, so curves can share them; do not change them afterwards.
/// </summary>
public sealed class AnimationCurve
{
	private readonly float[] _times;
	// One of the four is not null.
	private readonly Vector3[]? _vectors;
	private readonly Quaternion[]? _rotations;
	private readonly Vector4[]? _values;
	private readonly float[]? _weights;
	private readonly Interpolation _interpolation;
	// Whether it goes from key to key as _ease does.
	private bool _isEased;
	private EaseFunction _ease;

	internal AnimatedProperty Property { get; }

	/// <summary>What a curve of <see cref="AnimatedProperty.Field"/> moves; null for the others.</summary>
	internal AnimatedField? Animated { get; }

	/// <summary>How many weights each key has; 1 for the other properties.</summary>
	internal int Count { get; }

	/// <summary>The time of the last key.</summary>
	internal float End => _times[^1];

	private AnimationCurve(AnimatedProperty property, float[] times, Vector3[]? vectors, Quaternion[]? rotations, Interpolation interpolation, float[]? weights = null, int count = 1, Vector4[]? values = null, AnimatedField? animated = null)
	{
		Property = property;
		_times = times;
		_vectors = vectors;
		_rotations = rotations;
		_interpolation = interpolation;
		_weights = weights;
		_values = values;
		Animated = animated;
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

	/// <summary>A curve of a field of a component, or of what is made of its fields. The app needs an <see cref="AnimatedComponentPlugin{C}"/> for it.</summary>
	/// <param name="field">What it moves.</param>
	/// <param name="times">Seconds, one for each key: finite, not below 0, each later than the one before.</param>
	/// <param name="values">One for each key; three with <see cref="Interpolation.CubicSpline"/>: in-tangent, value, out-tangent. Quaternions are normalised when they are read.</param>
	/// <param name="interpolation">How to go from key to key.</param>
	/// <exception cref="ArgumentException">The arrays are no curve; the message says where.</exception>
	public static AnimationCurve Field<C, T>(AnimatedField<C, T> field, float[] times, T[] values, Interpolation interpolation = Interpolation.Linear)
		where C : struct where T : struct
	{
		ArgumentNullException.ThrowIfNull(field);
		ArgumentNullException.ThrowIfNull(values);
		var (vectors, rotations) = (values as Vector3[], values as Quaternion[]);
		var others = vectors is null && rotations is null ? Array.ConvertAll(values, CurveValue.From) : null;
		return new(AnimatedProperty.Field, times, vectors, rotations, interpolation, values: others, animated: field);
	}

	/// <summary>
	/// The same curve, but from each key to the next it goes as <paramref name="ease"/> says: with two keys as an <see cref="EasingCurve{T}"/> does.
	/// <c>Back</c> and <c>Elastic</c> go beyond the keys.
	/// </summary>
	/// <exception cref="InvalidOperationException">Its interpolation is not <see cref="Interpolation.Linear"/>.</exception>
	public AnimationCurve Eased(EaseFunction ease)
	{
		if (_interpolation != Interpolation.Linear)
			throw new InvalidOperationException($"Only a curve with {Interpolation.Linear} can be eased, and this one has {_interpolation}.");
		var curve = (AnimationCurve)MemberwiseClone();
		(curve._isEased, curve._ease) = (true, ease);
		return curve;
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

	/// <summary>How far it is from a key to the next. An eased one may be beyond them.</summary>
	private float PartOf(float time, int key, float duration)
	{
		var t = (time - _times[key]) / duration;
		return _isEased ? _ease.Sample(t) : t;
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

		var t = PartOf(time, key, duration);
		var next = WeightsOf(key + 1, 1);
		if (_interpolation == Interpolation.Linear)
		{
			for (var i = 0; i < into.Length; i++)
			{
				var value = float.Lerp(here[i], next[i], t);
				into[i] = float.IsFinite(value) ? value : here[i];
			}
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

		var t = PartOf(time, key, duration);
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
		=> _vectors is not null ? new(_vectors[index], 0) : _rotations is not null ? AsVector(_rotations[index]) : _values![index];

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
		var count = _weights?.Length ?? _rotations?.Length ?? _vectors?.Length ?? _values!.Length;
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
				var value = _weights?[index].ToString() ?? _rotations?[index].ToString() ?? _vectors?[index].ToString() ?? _values![index].ToString();
				throw new ArgumentException($"The {what} of key {key} of a {Property} curve is not finite: {value}.");
			}

			// Too long counts as well: its square is infinite, so it cannot be normalised.
			if (_rotations is not null && !float.IsNormal(Raw(key * parts + parts / 2).LengthSquared()))
				throw new ArgumentException($"The rotation of key {key} has a length of 0 or one too large to normalise.");
		}
	}
}

/// <summary>Turns the splines of <see cref="CubicCurve"/> into animations.</summary>
public static class CubicCurveKeys
{
	/// <summary>
	/// The values for a curve with <see cref="Interpolation.CubicSpline"/> that goes the same way:
	/// <code>AnimationCurve.Translation(times, road.ToKeys(times), Interpolation.CubicSpline)</code>
	/// </summary>
	/// <param name="curve">Its segments have to be joined: where one does not begin at the end of the one before, it is moved there.</param>
	/// <param name="times">When it is at the start of each segment, and last at the end: one more than there are segments, each later than the one before.</param>
	/// <exception cref="ArgumentException">There are not so many times.</exception>
	public static T[] ToKeys<T>(this CubicCurve<T> curve, float[] times) where T : struct
	{
		ArgumentNullException.ThrowIfNull(times);
		var segments = curve.Segments;
		if (times.Length != segments.Length + 1)
			throw new ArgumentException($"A curve of {segments.Length} segment(s) takes {segments.Length + 1} times, and these are {times.Length}.", nameof(times));
		var keys = new T[times.Length * 3];
		keys[1] = segments[0].Position(0);
		for (var i = 0; i < segments.Length; i++)
		{
			var each = 1 / (times[i + 1] - times[i]);
			keys[i * 3 + 2] = CurveValue.To<T>(CurveValue.From(segments[i].Velocity(0)) * each);
			keys[i * 3 + 3] = CurveValue.To<T>(CurveValue.From(segments[i].Velocity(1)) * each);
			keys[i * 3 + 4] = segments[i].Position(1);
		}
		return keys;
	}
}
