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

/// <summary>A curve that a clip has for a field of one target.</summary>
/// <param name="Curve">Its <see cref="AnimationCurve.Animated"/> says which.</param>
/// <param name="From">The value that is taken away when the clip is added to others.</param>
internal readonly record struct FieldCurve(AnimationCurve Curve, Vector4 From);

/// <summary>What a clip triggers at a time of it. It does not change, so clips may share it.</summary>
/// <param name="time">In seconds.</param>
/// <param name="target">Whom it is for; null for the player.</param>
internal abstract class ClipEvent(float time, AnimationTargetId? target)
{
	public readonly float Time = time;
	public readonly AnimationTargetId? Target = target;

	public abstract void Trigger(Commands commands, ulong entity);
}

internal sealed class ClipEvent<T>(float time, AnimationTargetId? target, T value) : ClipEvent(time, target) where T : struct
{
	public override void Trigger(Commands commands, ulong entity) => commands.Entity(entity).EmitTrigger(value);
}

/// <summary>An asset: curves by the target that they move, and events.</summary>
public sealed class AnimationClip
{
	private readonly Dictionary<AnimationTargetId, CurveSet> _curves = [];
	// Those of fields; null while there are none, and then a target of such a component does not ask.
	private Dictionary<AnimationTargetId, FieldCurve[]>? _fields;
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
		if (curve.Animated is { } field)
		{
			if (TryGetField(target, field, out _))
				throw new ArgumentException($"Target {target.Value} has a curve for this field of {field.Component.Name} already.", nameof(curve));
			_fields ??= [];
			_fields[target] = [.. _fields.GetValueOrDefault(target) ?? [], new(curve, curve.Sample(0))];
			if (!Components.Contains(field.Component))
				Components.Add(field.Component);
			_duration = Math.Max(_duration, curve.End);
			return;
		}

		ref var set = ref CollectionsMarshal.GetValueRefOrAddDefault(_curves, target, out _);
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
		if (_fields is not null)
		{
			clip._fields = [];
			clip.Components.AddRange(Components);
			foreach (var (target, curves) in _fields)
				clip._fields.Add(target, Array.ConvertAll(curves, own => own with
				{
					From = reference.TryGetField(target, own.Curve.Animated!, out var other) ? other.Curve.Sample(seconds) : own.Curve.Sample(0),
				}));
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
	public void AddEvent<T>(float seconds, T value) where T : struct => Add(null, seconds, value);

	/// <summary>
	/// As <see cref="AddEvent"/>, but for the entity that this clip moves as <paramref name="target"/>, as a foot: it needs that id and an
	/// <see cref="AnimatedBy"/>. When there are several, it is triggered for each, and for none that a mask leaves alone.
	/// </summary>
	/// <remarks>In a frame in which such an event is passed, the entities of all players are looked through for it.</remarks>
	/// <inheritdoc cref="AddEvent"/>
	public void AddEventToTarget<T>(AnimationTargetId target, float seconds, T value) where T : struct => Add(target, seconds, value);

	private void Add<T>(AnimationTargetId? target, float seconds, T value) where T : struct
	{
		if (!float.IsFinite(seconds) || seconds < 0)
			throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "The time of an event is finite and not below 0.");
		var added = new ClipEvent<T>(seconds, target, value);
		var after = _events.FindIndex(other => other.Time > seconds);
		_events.Insert(after < 0 ? _events.Count : after, added);
		after = _eventsBackwards.FindIndex(other => other.Time < seconds);
		_eventsBackwards.Insert(after < 0 ? _eventsBackwards.Count : after, added);
		_duration = Math.Max(_duration, seconds);
	}

	internal bool HasEvents => _events.Count > 0;

	/// <summary>Finds the events on the way of an animation, in the order in which it passes them, each once.</summary>
	/// <param name="way">Where it went.</param>
	/// <param name="player">Whose it is.</param>
	/// <param name="mask">The groups of targets that it leaves alone.</param>
	/// <param name="groups">Those that each target is in.</param>
	/// <param name="found">Where they are added.</param>
	internal void FindEvents(in ActiveAnimation.Way way, ulong player, ulong mask, Dictionary<AnimationTargetId, ulong>? groups, List<(ulong Player, ClipEvent Event)> found)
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
			if (events[next].Time > _duration || events[next].Target is { } target && groups is not null && (mask & groups.GetValueOrDefault(target)) != 0)
				continue;
			found.Add((player, events[next]));
		}
	}

	/// <summary>The components that it has curves for, but for those that <see cref="AnimationPlugin"/> moves by itself.</summary>
	internal List<Type> Components { get; } = [];

	/// <summary>Its curves for the fields of a target, of any component.</summary>
	internal ReadOnlySpan<FieldCurve> FieldsOf(AnimationTargetId target) => _fields is null ? default : _fields.GetValueOrDefault(target);

	/// <summary>Its curve for a field of a target.</summary>
	internal bool TryGetField(AnimationTargetId target, AnimatedField field, out FieldCurve found)
	{
		foreach (var curve in FieldsOf(target))
		{
			if (!field.IsSame(curve.Curve.Animated!))
				continue;
			found = curve;
			return true;
		}
		found = default;
		return false;
	}

	internal bool TryGetCurves(AnimationTargetId target, out CurveSet curves) => _curves.TryGetValue(target, out curves);
}
