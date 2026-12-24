using System.Numerics;
using System.Runtime.InteropServices;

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
	public AnimationCurve? Translation, Rotation, Scale, Weights;

	/// <summary>The value of each curve that is taken away when the clip is added to others.</summary>
	public Vector4 TranslationFrom, RotationFrom, ScaleFrom;

	/// <summary>The same for each weight of <see cref="Weights"/>; null without that curve.</summary>
	public float[]? WeightsFrom;
}

/// <summary>What a clip triggers at a time of it. It does not change, so clips may share it.</summary>
internal abstract class ClipEvent(float time)
{
	public readonly float Time = time;

	public abstract void Trigger(Commands commands, ulong player);
}

internal sealed class ClipEvent<T>(float time, T value) : ClipEvent(time) where T : struct
{
	public override void Trigger(Commands commands, ulong player) => commands.Entity(player).EmitTrigger(value);
}

/// <summary>An asset: curves by the target that they move, and events.</summary>
public sealed class AnimationClip
{
	private readonly Dictionary<AnimationTargetId, CurveSet> _curves = [];
	// In the order in which they are passed. The second is not the first turned round: those of the same time keep their order.
	private readonly List<ClipEvent> _events = [], _eventsBackwards = [];
	private float _duration;

	/// <summary>Length in seconds: the last key of all curves or the last event, unless it was set. Events after it are not triggered.</summary>
	/// <remarks>When it is set shorter while an animation is beyond the new end, what lies at that end is triggered, perhaps a second time.</remarks>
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
		else if (curve.Property == AnimatedProperty.Weights)
			slot = ref set.Weights;
		if (slot is not null)
			throw new ArgumentException($"Target {target.Value} has a {curve.Property} curve already.", nameof(curve));

		slot = curve;
		if (curve.Property == AnimatedProperty.Weights)
			set.WeightsFrom = WeightsAt(curve, null, 0);
		else
			from = curve.Sample(0);
		_curves[target] = set;
		_duration = Math.Max(_duration, curve.End);
	}

	/// <summary>
	/// A new clip with the same curves, events and <see cref="Duration"/>, of which another difference is added below an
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
				WeightsFrom = curves.Weights is null ? null : WeightsAt(curves.Weights, others.Weights, seconds),
			});
		}
		clip._events.AddRange(_events);
		clip._eventsBackwards.AddRange(_eventsBackwards);
		return clip;
	}

	// Those of the reference; for what it does not have, the first key.
	private static float[] WeightsAt(AnimationCurve curve, AnimationCurve? reference, float seconds)
	{
		var weights = new float[curve.Count];
		curve.Sample(0, weights);
		reference?.Sample(seconds, weights);
		return weights;
	}

	/// <summary>
	/// Triggers a value whenever an animation of this clip passes a time of it, for the observers of <see cref="On{TEvent}"/>: those of the app, and
	/// those of the entity with the <see cref="AnimationPlayer"/>. Lengthens <see cref="Duration"/> when it ends before.
	/// </summary>
	/// <remarks>
	/// They run in <see cref="Stage.PostUpdate"/> after <see cref="TransformSystems.Propagate"/>, so they see the pose of the frame. In one frame each
	/// event is triggered once at most for each node that plays the clip, however often it is passed: two nodes of one clip both trigger it, and so do two
	/// clips that are mixed, each its own. An animation without a part, as its weight or that of a blend above it is 0,
	/// triggers nothing; a mask does not count.
	/// </remarks>
	/// <param name="seconds">At the same time as another event, this one comes after it, also backwards.</param>
	/// <param name="value">What the observers get.</param>
	/// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is below 0 or not finite.</exception>
	public void AddEvent<T>(float seconds, T value) where T : struct
	{
		if (!float.IsFinite(seconds) || seconds < 0)
			throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The time of an event is finite and not below 0.");
		var added = new ClipEvent<T>(seconds, value);
		var after = _events.FindIndex(other => other.Time > seconds);
		_events.Insert(after < 0 ? _events.Count : after, added);
		after = _eventsBackwards.FindIndex(other => other.Time < seconds);
		_eventsBackwards.Insert(after < 0 ? _eventsBackwards.Count : after, added);
		_duration = Math.Max(_duration, seconds);
	}

	internal bool HasEvents => _events.Count > 0;

	/// <summary>Finds the events on the way of an animation, in the order in which it passes them, each once.</summary>
	internal void FindEvents(in ActiveAnimation.Way way, ulong player, List<(ulong Player, ClipEvent Event)> found)
	{
		var events = CollectionsMarshal.AsSpan(way.IsBackwards ? _eventsBackwards : _events);
		// With this sign times grow on the way.
		var sign = way.IsBackwards ? -1 : 1;
		var next = 0;
		while (next < events.Length && (sign * events[next].Time < sign * way.From || way.IsFromGivenEnd && events[next].Time == way.From))
			next++;
		var ends = way.Ends;
		// Once round at most.
		for (var left = events.Length; left > 0; left--, next++)
		{
			if (next == events.Length)
			{
				if (ends-- == 0)
					return;
				next = 0;
			}
			if (ends == 0 && sign * events[next].Time >= sign * way.To)
				return;
			if (events[next].Time <= _duration)
				found.Add((player, events[next]));
		}
	}

	internal bool TryGetCurves(AnimationTargetId target, out CurveSet curves) => _curves.TryGetValue(target, out curves);
}
