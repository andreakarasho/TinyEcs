using System.Numerics;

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

	/// <summary>The value of each curve that is taken away when the clip is added to others.</summary>
	public Vector4 TranslationFrom, RotationFrom, ScaleFrom;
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
		ref var from = ref set.TranslationFrom;
		if (curve.Property == AnimatedProperty.Rotation)
		{
			slot = ref set.Rotation;
			from = ref set.RotationFrom;
		}
		else if (curve.Property == AnimatedProperty.Scale)
		{
			slot = ref set.Scale;
			from = ref set.ScaleFrom;
		}
		if (slot is not null)
			throw new ArgumentException($"Target {target.Value} has a {curve.Property} curve already.", nameof(curve));

		slot = curve;
		from = curve.Sample(0);
		_curves[target] = set;
		_duration = Math.Max(_duration, curve.End);
	}

	/// <summary>
	/// A new clip with the same curves and <see cref="Duration"/>, of which another difference is added below an
	/// <see cref="AnimationGraph.AddAdditiveBlend"/>: that to the pose of <paramref name="reference"/>. Otherwise it is the difference to the first
	/// key of each curve, which is none for a clip that holds one pose. Where nothing is added, the new clip plays like this one.
	/// </summary>
	/// <param name="reference">For what it does not move, the first key counts again.</param>
	/// <param name="seconds">The time in <paramref name="reference"/>. Before the first key of a curve that key counts, after the last one the last.</param>
	public AnimationClip RelativeTo(AnimationClip reference, float seconds = 0)
	{
		ArgumentNullException.ThrowIfNull(reference);
		var clip = new AnimationClip { _duration = _duration };
		foreach (var (target, curves) in _curves)
		{
			reference._curves.TryGetValue(target, out var others);
			clip._curves.Add(target, curves with
			{
				TranslationFrom = others.Translation?.Sample(seconds) ?? curves.Translation?.Sample(0) ?? default,
				RotationFrom = others.Rotation?.Sample(seconds) ?? curves.Rotation?.Sample(0) ?? default,
				ScaleFrom = others.Scale?.Sample(seconds) ?? curves.Scale?.Sample(0) ?? default,
			});
		}
		return clip;
	}

	internal bool TryGetCurves(AnimationTargetId target, out CurveSet curves) => _curves.TryGetValue(target, out curves);
}
