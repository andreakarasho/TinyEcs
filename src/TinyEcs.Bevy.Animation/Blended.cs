using System.Numerics;

namespace TinyEcs.Bevy.Animation;

/// <summary>The value of one property, of what was added so far.</summary>
internal struct Blended
{
	public Vector4 Value;
	public double Weight;

	public void Add(Vector4 value, double weight, bool isRotation)
	{
		var isFirst = Weight == 0;
		Weight += weight;
		var part = (float)(weight / Weight);
		Value = isFirst ? value
			: isRotation ? Quaternion.Slerp(Value.AsQuaternion(), value.AsQuaternion(), part).AsVector4()
			: Vector4.Lerp(Value, value, part);
	}
}

/// <summary>How one property changes, of what was added so far.</summary>
internal struct Difference
{
	/// <summary>What is to add. A rotation is one in the space of the parent. Its weight only counts in a mix.</summary>
	public Blended By;

	/// <summary>What it is the difference to, mixed as <see cref="By"/> is, or by the weights of what is summed. Without a weight there is no difference.</summary>
	public Blended From;

	public Difference(Vector4 value, Vector4 from, bool isRotation)
	{
		By.Add(isRotation ? (value.AsQuaternion() * Quaternion.Conjugate(from.AsQuaternion())).AsVector4() : value - from, 1, isRotation);
		From.Add(from, 1, isRotation);
	}

	public void Add(in Difference other, double weight, bool isRotation, bool isSum)
	{
		if (other.From.Weight == 0)
			return;
		if (isSum)
			By.Value = Sum(From.Weight == 0 && isRotation ? Vector4.UnitW : By.Value, other.By.Value, (float)weight, isRotation);
		else
			By.Add(other.By.Value, weight, isRotation);
		From.Add(other.From.Value, weight, isRotation);
	}

	/// <summary>Adds it to a pose. Where that has nothing, <see cref="From"/> takes its place.</summary>
	public readonly void AddTo(ref Blended pose, bool isRotation)
	{
		if (From.Weight == 0)
			return;
		if (pose.Weight == 0)
			pose = From;
		pose.Value = Sum(pose.Value, By.Value, 1, isRotation);
	}

	// Weights and values are finite, but what is computed of very large ones may not be: that is not added.
	private static Vector4 Sum(Vector4 value, Vector4 by, float weight, bool isRotation)
	{
		if (isRotation)
		{
			// As Bevy 0.20 adds them (MIT or Apache-2.0, bevy.org): animatable.rs of bevy_animation.
			var turned = (Quaternion.Slerp(Quaternion.Identity, by.AsQuaternion(), weight) * value.AsQuaternion()).AsVector4();
			var length = turned.LengthSquared();
			return float.IsNormal(length) ? turned / MathF.Sqrt(length) : value;
		}
		var sum = value + weight * by;
		return AnimationCurve.IsFinite(sum) ? sum : value;
	}
}
