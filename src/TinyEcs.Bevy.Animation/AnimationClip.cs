using System.Text;

namespace TinyEcs.Bevy.Animation;

/// <summary>
/// Component: which curves of a clip an entity takes. It is a hash of the names on the way from the player to the entity, the
/// same in every run and program, so a clip fits each skeleton with the same names.
/// </summary>
public readonly record struct AnimationTargetId(ulong Value)
{
	// FNV-1a of 64 bits; string.GetHashCode differs from run to run.
	private const ulong Offset = 14695981039346656037, Prime = 1099511628211;

	/// <summary>The id of the entity at the end of <paramref name="path"/>.</summary>
	public static AnimationTargetId FromNames(params ReadOnlySpan<string> path)
	{
		var id = new AnimationTargetId(Offset);
		foreach (var name in path)
			id = id.Then(name);
		return id;
	}

	/// <summary>The id of a child with this name.</summary>
	internal AnimationTargetId Then(string name)
	{
		ArgumentNullException.ThrowIfNull(name);
		var hash = Value;
		Span<byte> utf8 = stackalloc byte[4];
		foreach (var rune in name.EnumerateRunes())
		{
			var length = rune.EncodeToUtf8(utf8);
			for (var i = 0; i < length; i++)
				hash = (hash ^ utf8[i]) * Prime;
		}

		// No UTF-8 has this byte, so it ends a name: ("ab", "c") is not ("a", "bc").
		return new((hash ^ 0xFF) * Prime);
	}
}

/// <summary>The curves that a clip has for one target.</summary>
internal struct CurveSet
{
	public AnimationCurve? Translation, Rotation, Scale;
}

/// <summary>An asset: curves by the target that they move.</summary>
public sealed class AnimationClip
{
	private readonly Dictionary<AnimationTargetId, CurveSet> _curves = [];
	private float _duration;

	/// <summary>Length in seconds: the last key of all curves, unless it was set.</summary>
	/// <exception cref="ArgumentOutOfRangeException">Set below 0, or to what is not finite.</exception>
	public float Duration
	{
		get => _duration;
		set
		{
			if (!float.IsFinite(value) || value < 0)
				throw new ArgumentOutOfRangeException(nameof(value), value, "A duration is finite and not below 0.");
			_duration = value;
		}
	}

	/// <summary>Adds a curve for a property of a target, and lengthens <see cref="Duration"/> to its last key.</summary>
	/// <exception cref="ArgumentException">The target has a curve for that property already.</exception>
	public void AddCurve(AnimationTargetId target, AnimationCurve curve)
	{
		ArgumentNullException.ThrowIfNull(curve);
		_curves.TryGetValue(target, out var set);
		ref var slot = ref set.Translation;
		if (curve.Property == AnimatedProperty.Rotation)
			slot = ref set.Rotation;
		else if (curve.Property == AnimatedProperty.Scale)
			slot = ref set.Scale;
		if (slot is not null)
			throw new ArgumentException($"Target {target.Value} has a {curve.Property} curve already.", nameof(curve));

		slot = curve;
		_curves[target] = set;
		_duration = Math.Max(_duration, curve.End);
	}

	internal bool TryGetCurves(AnimationTargetId target, out CurveSet curves) => _curves.TryGetValue(target, out curves);
}
