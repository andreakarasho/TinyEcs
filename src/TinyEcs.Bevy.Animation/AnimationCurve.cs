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
}

/// <summary>
/// The values of one property of a <c>Transform</c> over time. Before the first key the first value holds, after the last the
/// last. The arrays are kept, not copied, so curves can share them; do not change them afterwards.
/// </summary>
public sealed class AnimationCurve
{
	private readonly float[] _times;
	// One of the two is null.
	private readonly Vector3[]? _vectors;
	private readonly Quaternion[]? _rotations;
	private readonly Interpolation _interpolation;

	internal AnimatedProperty Property { get; }

	/// <summary>The time of the last key.</summary>
	internal float End => _times[^1];

	private AnimationCurve(AnimatedProperty property, float[] times, Vector3[]? vectors, Quaternion[]? rotations, Interpolation interpolation)
	{
		Property = property;
		_times = times;
		_vectors = vectors;
		_rotations = rotations;
		_interpolation = interpolation;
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

	/// <summary>The value at <paramref name="time"/>; a rotation as XYZW, normalised.</summary>
	internal Vector4 Sample(float time)
	{
		var last = _times.Length - 1;
		// Written so that NaN is before the first key.
		if (!(time > _times[0]))
			return Key(0);
		if (time >= _times[last])
			return Key(last);

		var key = Array.BinarySearch(_times, time);
		if (key >= 0)
			return Key(key);
		key = ~key - 1;
		if (_interpolation == Interpolation.Step)
			return Key(key);

		var duration = _times[key + 1] - _times[key];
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
			float t2 = t * t, t3 = t2 * t;
			value = (2 * t3 - 3 * t2 + 1) * Raw(key * 3 + 1)
				+ duration * (t3 - 2 * t2 + t) * Raw(key * 3 + 2)
				+ (-2 * t3 + 3 * t2) * Raw(key * 3 + 4)
				+ duration * (t3 - t2) * Raw(key * 3 + 3);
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

		var each = _interpolation == Interpolation.CubicSpline ? 3 : 1;
		var count = _rotations?.Length ?? _vectors!.Length;
		if (count != (long)_times.Length * each)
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
				var index = key * each + i;
				if (IsFinite(Raw(index)))
					continue;
				var what = each == 1 || i == 1 ? "value" : i == 0 ? "in-tangent" : "out-tangent";
				var value = _rotations is null ? _vectors![index].ToString() : _rotations[index].ToString();
				throw new ArgumentException($"The {what} of key {key} of a {Property} curve is not finite: {value}.");
			}

			// Too long counts as well: its square is infinite, so it cannot be normalised.
			if (_rotations is not null && !float.IsNormal(Raw(key * each + each / 2).LengthSquared()))
				throw new ArgumentException($"The rotation of key {key} has a length of 0 or one too large to normalise.");
		}
	}
}
