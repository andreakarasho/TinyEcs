using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Animation;

/// <summary>What an <see cref="AnimationCurve.Field"/> moves.</summary>
public abstract class AnimatedField
{
	internal AnimatedField(Type component, bool isRotation) => (Component, IsRotation) = (component, isRotation);

	internal Type Component { get; }

	internal bool IsRotation { get; }

	/// <summary>Whether curves for the two are mixed. One is made for each clip, perhaps, so it is not the instance that counts.</summary>
	internal abstract bool IsSame(AnimatedField other);
}

/// <summary>A field of a <typeparamref name="C"/>.</summary>
public abstract class AnimatedField<C> : AnimatedField where C : struct
{
	private protected AnimatedField(bool isRotation) : base(typeof(C), isRotation) { }

	/// <summary>Writes it, and sets <paramref name="isOther"/> if it was another value before, also when it throws after that.</summary>
	internal abstract void Write(ref C component, Vector4 value, ref bool isOther);
}

/// <summary>
/// A field of a component that animations can move (Bevy's <c>AnimatableProperty</c>), for <see cref="AnimationCurve.Field"/>. The app needs an
/// <see cref="AnimatedComponentPlugin{C}"/>.
/// <code>
/// static readonly AnimatedField&lt;PointLight, float&gt; Intensity = new((ref PointLight light) => ref light.Intensity);
/// </code>
/// </summary>
/// <typeparam name="C">The component.</typeparam>
/// <typeparam name="T"><c>float</c>, <c>Vector2</c>, <c>Vector3</c>, <c>Vector4</c>, <c>Quaternion</c>, or an <see cref="IAnimatable"/> as a colour.</typeparam>
public sealed class AnimatedField<C, T> : AnimatedField<C> where C : struct where T : struct
{
	/// <summary>Gives a field of a component: <c>(ref PointLight light) => ref light.Intensity</c>.</summary>
	public delegate ref T Reference(ref C component);

	/// <summary>Writes a value into a component.</summary>
	public delegate void Setter(ref C component, T value);

	// Where the field is in the component, or the two that read and write it.
	private readonly nint _offset;
	private readonly Func<C, T>? _get;
	private readonly Setter? _set;

	/// <summary>A field, also one of a struct in the component. Two of these for the same field are the same.</summary>
	/// <param name="field">Asked once, here, for a component that is all 0: it has to give the same field for each component.</param>
	/// <exception cref="ArgumentException">What it gives is not in the component itself, but in an array or a class.</exception>
	/// <exception cref="NotSupportedException">There are no curves of <typeparamref name="T"/>.</exception>
	public AnimatedField(Reference field) : base(typeof(T) == typeof(Quaternion))
	{
		ArgumentNullException.ThrowIfNull(field);
		CheckType();
		C component = default;
		try
		{
			_offset = Unsafe.ByteOffset(ref Unsafe.As<C, byte>(ref component), ref Unsafe.As<T, byte>(ref field(ref component)));
		}
		catch (Exception e) when (e is NullReferenceException or IndexOutOfRangeException)
		{
			throw Elsewhere(e);
		}
		if (_offset < 0 || _offset + Unsafe.SizeOf<T>() > Unsafe.SizeOf<C>())
			throw Elsewhere();

		static ArgumentException Elsewhere(Exception? inner = null)
			=> new($"This is no field of {typeof(C).Name} itself. Give a function that reads it and one that writes it.", nameof(field), inner);
	}

	/// <summary>
	/// What is no field of such a type, as a <c>float?</c> or a whole number. They run on several threads, for one component each, so they touch nothing else.
	/// When one throws, the rest of that component is left out in this frame, the others are moved, and the first exception is thrown at the end.
	/// Make it once and use it in all clips: another one, with other functions, is another property, which is not mixed with this one.
	/// </summary>
	/// <param name="get">Reads the value, to tell whether <paramref name="set"/> changed something.</param>
	/// <param name="set">Writes it.</param>
	/// <exception cref="NotSupportedException">There are no curves of <typeparamref name="T"/>.</exception>
	public AnimatedField(Func<C, T> get, Setter set) : base(typeof(T) == typeof(Quaternion))
	{
		ArgumentNullException.ThrowIfNull(get);
		ArgumentNullException.ThrowIfNull(set);
		CheckType();
		(_get, _set) = (get, set);
	}

	private static void CheckType()
	{
		if (typeof(T) != typeof(Quaternion))
			CurveValue.From(default(T));
	}

	internal override bool IsSame(AnimatedField other)
		=> ReferenceEquals(this, other) || other is AnimatedField<C, T> field && field._offset == _offset && field._get == _get && field._set == _set;

	internal override void Write(ref C component, Vector4 value, ref bool isOther)
	{
		var written = CurveValue.To<T>(value);
		if (_set is not null)
		{
			var before = _get!(component);
			// If the second _get throws, it is not known, and counts as written.
			var wasOther = isOther;
			isOther = true;
			try
			{
				_set(ref component, written);
			}
			finally
			{
				isOther = wasOther || !AreSame(before, _get(component));
			}
			return;
		}
		ref var field = ref Unsafe.As<byte, T>(ref Unsafe.AddByteOffset(ref Unsafe.As<C, byte>(ref component), _offset));
		if (AreSame(field, written))
			return;
		field = written;
		isOther = true;
	}

	// Equals, not ==: NaN is the same as NaN, or it would be a change in each frame. 0 and -0 are the same with both.
	private static bool AreSame(T a, T b)
		=> typeof(T) == typeof(Quaternion) ? Unsafe.As<T, Quaternion>(ref a).Equals(Unsafe.As<T, Quaternion>(ref b)) : CurveValue.From(a).Equals(CurveValue.From(b));
}

/// <summary>
/// Lets animations move the fields of a component, by <see cref="AnimationCurve.Field"/>: one for each type, as the scheduler has to know what is written.
/// It moves those of the entities with an <see cref="AnimationTargetId"/> and an <see cref="AnimatedBy"/>, in <see cref="AnimationSystems.Animate"/>.
/// Adds <see cref="AnimationPlugin"/>.
/// </summary>
/// <remarks>
/// Unlike with a <see cref="Transform"/>, <see cref="Changed{T}"/> sees what it moves, in the same frame, whenever the value is another one than before.
/// </remarks>
public struct AnimatedComponentPlugin<C> : IPlugin where C : struct
{
	/// <exception cref="ArgumentException"><typeparamref name="C"/> is a tag, which has no fields.</exception>
	public void Build(App app)
	{
		if (app.GetWorld().IsTag<C>())
			throw new ArgumentException($"{typeof(C).Name} has no fields that an animation could move.");
		app.AddPlugin(new AnimationPlugin());
		app.GetResource<AnimatedComponents>().Known.Add(typeof(C));
		app.AddSystem((
			Query<Data<C, Read<AnimatedBy>, Read<AnimationTargetId>>> targets,
			// For the scheduler: as for the targets of AnimationPlugin.
			Query<View<AnimationPlayer>> _,
			Res<Assets<AnimationClip>> _,
			Res<Assets<AnimationGraph>> _,
			Local<FieldWork<C>> work) => work.Value.Run(app, targets.Inner))
			.InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).After(AnimationPlugin.Moved).Build();
	}
}

/// <summary>Resource: which components have an <see cref="AnimatedComponentPlugin{C}"/>, and which were missed.</summary>
internal sealed class AnimatedComponents
{
	/// <summary>Those that have one, or whose lack was reported.</summary>
	public readonly HashSet<Type> Known = [];

	public void Check(App app, ReadOnlySpan<AnimationPlayer.Step> steps)
	{
		foreach (ref readonly var step in steps)
		{
			if (step.Clip is null)
				continue;
			foreach (var component in step.Clip.Components)
			{
				if (Known.Add(component))
					app.ReportError(nameof(AnimationPlugin), new InvalidOperationException(
						$"An animation moves a field of {component.Name}, which stands still: add an AnimatedComponentPlugin<{component.Name}> to the app."));
			}
		}
	}
}

/// <summary>Moves the fields of one component. Each part writes those of its own rows, and only reads players.</summary>
internal sealed class FieldWork<C> where C : struct
{
	private readonly QueryRows _rows = new();
	private readonly Action<int, int> _animate;
	private World _world = null!;
	private uint _tick;

	// The first that threw, in the order of the rows, so that it does not depend on the threads.
	private readonly Lock _gate = new();
	private Exception? _error;
	private int _errorPart;

	public FieldWork() => _animate = Animate;

	public void Run(App app, TinyEcs.Query targets)
	{
		_world = app.GetWorld();
		// That of this system: no other that reads or writes the component runs beside it, so those after it see the change, once.
		_tick = SystemTicks.Current;
		_error = null;
		app.RunParts(_animate, app.PartsFor(_rows.Match(targets)));
		if (_error is not null)
			ExceptionDispatchInfo.Throw(_error);
	}

	private void Animate(int part, int parts)
	{
		var lastPlayer = 0ul;
		ReadOnlySpan<AnimationPlayer.Step> steps = default;
		Dictionary<AnimationTargetId, ulong>? groups = null;
		foreach (var (archetype, first, count) in _rows.Of(part, parts))
		{
			var components = QueryRows.Column<C>(archetype);
			var players = QueryRows.Column<AnimatedBy>(archetype);
			var ids = QueryRows.Column<AnimationTargetId>(archetype);
			var column = archetype.GetComponentIndex<C>();
			for (var row = first; row < first + count; row++)
			{
				if (players[row].Player != lastPlayer)
				{
					lastPlayer = players[row].Player;
					steps = default;
					groups = null;
					if (AnimationPlayer.StateOf(_world, lastPlayer) is { HasFields: true } state)
					{
						steps = CollectionsMarshal.AsSpan(state.Steps);
						groups = state.Groups;
					}
				}
				if (!steps.IsEmpty && TryMove(part, steps, ids[row], groups?.GetValueOrDefault(ids[row]) ?? 0, ref components[row]))
					archetype.MarkChanged(column, row, _tick);
			}
		}
	}

	/// <summary>Moves all fields of a target, and returns whether one is another now. A function of the game that throws ends this target, not those after it.</summary>
	private bool TryMove(int part, ReadOnlySpan<AnimationPlayer.Step> steps, AnimationTargetId id, ulong groups, ref C component)
	{
		var isOther = false;
		try
		{
			Move(steps, id, groups, ref component, ref isOther);
		}
		catch (Exception e)
		{
			lock (_gate)
			{
				if (_error is null || part < _errorPart)
					(_error, _errorPart) = (e, part);
			}
		}
		return isOther;
	}

	private static void Move(ReadOnlySpan<AnimationPlayer.Step> steps, AnimationTargetId id, ulong groups, ref C component, ref bool isOther)
	{
		for (var i = 0; i < steps.Length; i++)
		{
			if (steps[i].Clip is not { } clip)
				continue;
			foreach (var curve in clip.FieldsOf(id))
			{
				if (curve.Curve.Animated is not AnimatedField<C> field || IsMoved(steps[..i], id, field))
					continue;
				var value = Blend(steps, 0, steps.Length, id, groups, field);
				if (value.Weight > 0)
					field.Write(ref component, value.Value, ref isOther);
			}
		}
	}

	/// <summary>Whether one of these clips has it too: then it was moved already.</summary>
	private static bool IsMoved(ReadOnlySpan<AnimationPlayer.Step> steps, AnimationTargetId id, AnimatedField field)
	{
		foreach (ref readonly var step in steps)
		{
			if (step.Clip is not null && step.Clip.TryGetField(id, field, out _))
				return true;
		}
		return false;
	}

	// These three do for one field what those of AnimationPlugin do for all of a Transform at once: change both.
	private static Blended Blend(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, AnimatedField field)
	{
		Blended value = default;
		for (var i = first; i < end; i = steps[i].End)
		{
			ref readonly var step = ref steps[i];
			if ((step.Mask & groups) != 0)
				continue;
			if (step.Clip is null)
			{
				var below = step.IsAdditive ? AddUp(steps, i + 1, step.End, id, groups, field) : Blend(steps, i + 1, step.End, id, groups, field);
				if (below.Weight > 0)
					value.Add(below.Value, step.Weight, field.IsRotation);
			}
			else if (step.Clip.TryGetField(id, field, out var curve))
				value.Add(curve.Curve.Sample(step.Time), step.Weight, field.IsRotation);
		}
		return value;
	}

	private static Blended AddUp(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, AnimatedField field)
	{
		Blended value = default;
		if (!steps[first].IsAdded)
		{
			var added = steps[first].End;
			value = Blend(steps, first, added, id, groups, field);
			first = added;
		}
		DifferenceOf(steps, first, end, id, groups, true, field).AddTo(ref value, field.IsRotation);
		return value;
	}

	private static Difference DifferenceOf(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, bool isSum, AnimatedField field)
	{
		Difference all = default;
		for (var i = first; i < end; i = steps[i].End)
		{
			ref readonly var step = ref steps[i];
			if ((step.Mask & groups) != 0)
				continue;
			Difference one = default;
			if (step.Clip is null)
				one = DifferenceOf(steps, i + 1, step.End, id, groups, step.IsAdditive, field);
			else if (step.Clip.TryGetField(id, field, out var curve))
				one = new(curve.Curve.Sample(step.Time), curve.From, field.IsRotation);
			all.Add(one, step.Weight, field.IsRotation, isSum);
		}
		return all;
	}
}
