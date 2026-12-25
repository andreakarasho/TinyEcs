using System.Numerics;
using System.Runtime.CompilerServices;

namespace TinyEcs.Bevy;

/// <summary>
/// From one value to another while the time goes from 0 to 1 (bevy_math's <c>EasingCurve</c>):
/// <code>door.Ref.Translation = new EasingCurve&lt;Vector3&gt;(closed, open, EaseFunction.CubicInOut).Sample(timer.Fraction);</code>
/// </summary>
/// <typeparam name="T"><c>float</c>, <c>Vector2</c>, <c>Vector3</c>, <c>Vector4</c>, an <see cref="IAnimatable"/> as a colour, or <c>Quaternion</c>, which turns the shorter way.</typeparam>
public readonly record struct EasingCurve<T>(T Start, T End, EaseFunction Ease) where T : struct
{
	/// <summary>The value at <paramref name="t"/>, which is limited to 0..1. With <c>Back</c> and <c>Elastic</c> it goes beyond the two.</summary>
	public T Sample(float t)
	{
		var amount = Ease.Sample(t);
		if (typeof(T) == typeof(Quaternion))
		{
			var (start, end) = (Start, End);
			var turned = Quaternion.Normalize(Quaternion.Slerp(Unsafe.As<T, Quaternion>(ref start), Unsafe.As<T, Quaternion>(ref end), amount));
			return Unsafe.As<Quaternion, T>(ref turned);
		}
		return CurveValue.To<T>(CurveValue.From(Start) * (1 - amount) + CurveValue.From(End) * amount);
	}
}

/// <summary>
/// Marks a struct that holds one to four <c>float</c>s and nothing else, as a colour: curves and animations mix each of them by itself
/// (Bevy's <c>Animatable</c>).
/// </summary>
/// <remarks>
/// Whether they are <c>float</c>s cannot be checked: whole numbers, <c>Half</c>s or <c>bool</c>s of the same size are taken for them, and what comes out is
/// nonsense. An animation moves a field of such a type with a function that reads it as a <c>float</c> and one that writes it.
/// </remarks>
public interface IAnimatable;

/// <summary>What curves compute with. The compiler keeps only the line of the type.</summary>
internal static class CurveValue
{
	public static Vector4 From<T>(T value) where T : struct
	{
		if (typeof(T) == typeof(float))
			return new(Unsafe.As<T, float>(ref value), 0, 0, 0);
		if (typeof(T) == typeof(Vector2))
			return new(Unsafe.As<T, Vector2>(ref value), 0, 0);
		if (typeof(T) == typeof(Vector3))
			return new(Unsafe.As<T, Vector3>(ref value), 0);
		if (typeof(T) == typeof(Vector4))
			return Unsafe.As<T, Vector4>(ref value);
		if (Floats<T>.Only)
		{
			Vector4 floats = default;
			Unsafe.As<Vector4, T>(ref floats) = value;
			return floats;
		}
		throw new NotSupportedException($"No curve of {typeof(T).Name}: float, Vector2, Vector3, Vector4 and an IAnimatable of up to four floats can be had, and Quaternion where it says so.");
	}

	private static class Floats<T> where T : struct
	{
		// Once for each type: to ask default(T) at each use allocates.
		public static readonly bool Only = default(T) is IAnimatable && !RuntimeHelpers.IsReferenceOrContainsReferences<T>() && Unsafe.SizeOf<T>() is 4 or 8 or 12 or 16;
	}

	// The smaller ones are its first fields.
	public static T To<T>(Vector4 value) where T : struct => Unsafe.As<Vector4, T>(ref value);
}
