using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Animation;

/// <summary>The sets of <see cref="AnimationPlugin"/>.</summary>
public static class AnimationSystems
{
	/// <summary>
	/// Goes on with all players by <see cref="Time.Frame"/> and writes the <see cref="Transform"/> and <see cref="MorphWeights"/> of what they move, in
	/// <see cref="Stage.PostUpdate"/> before <see cref="TransformSystems.Propagate"/>. Order what changes an animated transform, or animated weights, after it.
	/// </summary>
	public static readonly SystemSet Animate = new("animation:animate");
}

/// <summary>
/// Moves entities by <see cref="AnimationClip"/>s: those with a <see cref="Transform"/>, an <see cref="AnimationTargetId"/> and an
/// <see cref="AnimatedBy"/>, and the <see cref="MorphWeights"/> beside them. Adds <see cref="TransformPlugin"/>, and a <see cref="Time"/>
/// when there is none, which the host moves on.
/// </summary>
public struct AnimationPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new TransformPlugin());
		app.AddPlugin(new MorphWeightsPlugin());
		if (!app.HasResource<Time>())
			app.AddPlugin(new TimePlugin());
		if (!app.HasResource<Assets<AnimationClip>>())
			app.AddResource(new Assets<AnimationClip>());
		if (!app.HasResource<Assets<AnimationGraph>>())
			app.AddResource(new Assets<AnimationGraph>());

		EntityStates.OwnWhenInserted<AnimationPlayer>(app);
		EntityStates.OwnWhenInserted<AnimationTransitions>(app);

		app.ConfigureSets(AnimationSystems.Animate).After(MorphWeightsPlugin.Separated).Before(TransformSystems.Propagate);

		app.AddResource(new PassedEvents());
		// A trigger runs its observers as soon as its system ends. Those of the players' system would see the pose of the last frame.
		// Added first, so that a system that the game chains to this plugin comes after the one that moves the targets, and may come before the propagation.
		// It runs beside no other system, as the scheduler does not know what the observers touch.
		app.AddSystem((ResMut<PassedEvents> events, Commands commands) =>
		{
			foreach (var (player, passed) in events.Value.Found)
				passed.Trigger(commands, player);
			// The system that finds them may have a condition, and not run in the next frame.
			events.Value.Found.Clear();
		}).InStage(Stage.PostUpdate).After(TransformSystems.Propagate).SingleThreaded().Build();

		app.AddSystem((Query<Data<AnimationPlayer>> players, Query<Data<AnimationTransitions>> transitions, Query<Data<AnimationTransitions, AnimationPlayer>> fading, Res<Time> time) =>
		{
			// No observer sees a value that was written in place. All of them before the first goes on: a copy of one that went on would be a frame ahead.
			foreach (var (entity, player) in players)
				EntityStates.Own(app.GetWorld(), entity.Ref, ref player.Ref);
			foreach (var (entity, transition) in transitions)
				EntityStates.Own(app.GetWorld(), entity.Ref, ref transition.Ref);
			foreach (var (transition, player) in fading)
				transition.Ref.Advance(player.Ref, time.Value.Frame);
		}).InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Build();

		app.AddSystem((
			Query<Data<AnimationPlayer, Read<AnimationGraphHandle>>, Optional<AnimationGraphHandle>> players,
			Res<Assets<AnimationGraph>> graphs,
			Res<Assets<AnimationClip>> clips,
			ResMut<PassedEvents> events,
			Res<Time> time) =>
		{
			var (allGraphs, allClips, seconds, found) = (graphs.Value, clips.Value, time.Value.Frame, events.Value.Found);
			// Those of a frame that threw before they were triggered.
			found.Clear();
			foreach (var (player, handle) in players)
			{
				if (player.Ref.State is not { } state)
					continue;
				state.Steps.Clear();
				state.Groups = null;
				if (state.Active.Count > 0 && handle.IsValid() && allGraphs.TryGet(handle.Ref.Value.Graph, out var graph))
					state.Advance(graph, allClips, seconds, found);
			}
		}).InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Chain().Build();

		app.AddSystem((
			Query<Data<Transform, Read<AnimatedBy>, Read<AnimationTargetId>>> targets,
			// For the scheduler: the parts look up the player of each target, and read the clips that it plays and the groups of its graph.
			Query<View<AnimationPlayer>> _,
			Query<Data<MorphWeights>> weights,
			Res<Assets<AnimationClip>> _,
			Res<Assets<AnimationGraph>> _,
			Local<TargetWork> work) =>
		{
			// A system of the game before this one may have written one value to two entities since they were separated, and two parts would write to it.
			foreach (var (entity, own) in weights)
				EntityStates.Own(app.GetWorld(), entity.Ref, ref own.Ref);
			work.Value.Run(app, targets.Inner);
		})
			.InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Chain().Build();
	}

	/// <summary>The events of the frame, from the system that finds them to the one that triggers them.</summary>
	private sealed class PassedEvents
	{
		public readonly List<(ulong Player, ClipEvent Event)> Found = [];
	}

	/// <summary>The value of one property, of what was added so far.</summary>
	private struct Blended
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

	private struct Pose
	{
		public Blended Translation, Rotation, Scale;
		public WeightRange Weights;

		public void Add(in Pose other, double weight, WeightRoom room)
		{
			if (other.Translation.Weight > 0)
				Translation.Add(other.Translation.Value, weight, false);
			if (other.Rotation.Weight > 0)
				Rotation.Add(other.Rotation.Value, weight, true);
			if (other.Scale.Weight > 0)
				Scale.Add(other.Scale.Value, weight, false);
			if (other.Weights.Count > 0)
				room.Mix(ref Weights, other.Weights, weight);
		}
	}

	/// <summary>How one property changes, of what was added so far.</summary>
	private struct Difference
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

	private struct PoseDifference
	{
		public Difference Translation, Rotation, Scale;
		public WeightRange Weights;

		public void Add(in PoseDifference other, double weight, bool isSum, WeightRoom room)
		{
			Translation.Add(other.Translation, weight, false, isSum);
			Rotation.Add(other.Rotation, weight, true, isSum);
			Scale.Add(other.Scale, weight, false, isSum);
			if (other.Weights.Count > 0)
				room.Add(ref Weights, other.Weights, weight, isSum);
		}
	}

	/// <summary>Where the weights of a pose or of a difference are in a <see cref="WeightRoom"/>.</summary>
	/// <param name="First">Of as many as the target has.</param>
	/// <param name="Count">How many of them it moves, the first ones; without any there is no place either.</param>
	private record struct WeightRange(int First, int Count);

	/// <summary>
	/// Where a part mixes the weights of a target, as many as that has. Each is a property of its own, with its value in X, but for one rule: in a mix,
	/// what moves some of them counts as 0 for the others. So there all are filled, also those after <see cref="WeightRange.Count"/>.
	/// </summary>
	private sealed class WeightRoom
	{
		// So much from the start that those of two parts, which lie one after another in memory, do not write to one cache line.
		private const int AtFirst = 64;

		private float[] _sampled = new float[AtFirst];
		private readonly List<Blended> _poses = new(AtFirst);
		private readonly List<Difference> _differences = new(AtFirst);
		private int _count;

		/// <summary>Starts with a target that has so many.</summary>
		public void Begin(int count)
		{
			_poses.Clear();
			_differences.Clear();
			_count = count;
			if (_sampled.Length < count)
				_sampled = new float[count];
		}

		private Span<float> Sample(AnimationCurve curve, float time)
		{
			var sampled = _sampled.AsSpan(0, Math.Min(_count, curve.Count));
			curve.Sample(time, sampled);
			return sampled;
		}

		/// <summary>All of a range, after it was given a place if it had none, and at least so many.</summary>
		private Span<T> Fill<T>(List<T> room, ref WeightRange range, int count) where T : struct
		{
			if (range.Count == 0)
			{
				range.First = room.Count;
				CollectionsMarshal.SetCount(room, range.First + _count);
				CollectionsMarshal.AsSpan(room)[range.First..].Clear();
			}
			range.Count = Math.Max(range.Count, count);
			return CollectionsMarshal.AsSpan(room).Slice(range.First, _count);
		}

		private static Span<T> Of<T>(List<T> room, WeightRange range) => CollectionsMarshal.AsSpan(room).Slice(range.First, range.Count);

		/// <summary>Adds a clip to a mix.</summary>
		public void Mix(ref WeightRange pose, AnimationCurve curve, float time, double weight)
		{
			if (_count == 0)
				return;
			var others = Sample(curve, time);
			var own = Fill(_poses, ref pose, others.Length);
			for (var i = 0; i < own.Length; i++)
				own[i].Add(new(i < others.Length ? others[i] : 0, 0, 0, 0), weight, false);
		}

		/// <summary>Adds a pose to a mix.</summary>
		public void Mix(ref WeightRange pose, WeightRange other, double weight)
		{
			var own = Fill(_poses, ref pose, other.Count);
			var others = Of(_poses, other);
			for (var i = 0; i < own.Length; i++)
				own[i].Add(i < others.Length ? others[i].Value : default, weight, false);
		}

		/// <summary>The difference of a clip.</summary>
		public WeightRange DifferenceOf(AnimationCurve curve, float time, float[] from)
		{
			WeightRange difference = default;
			if (_count == 0)
				return difference;
			var sampled = Sample(curve, time);
			var own = Fill(_differences, ref difference, sampled.Length);
			for (var i = 0; i < sampled.Length; i++)
				own[i] = new(new(sampled[i], 0, 0, 0), new(from[i], 0, 0, 0), false);
			return difference;
		}

		/// <summary>Adds a difference to a sum or a mix of them.</summary>
		public void Add(ref WeightRange difference, WeightRange other, double weight, bool isSum)
		{
			var own = Fill(_differences, ref difference, other.Count);
			var others = Of(_differences, other);
			Difference none = new(default, default, false);
			for (var i = 0; i < (isSum ? others.Length : own.Length); i++)
				own[i].Add(i < others.Length ? others[i] : none, weight, false, isSum);
		}

		/// <summary>Adds a difference to a pose.</summary>
		public void AddTo(ref WeightRange pose, WeightRange difference)
		{
			var moved = pose.Count;
			var own = Fill(_poses, ref pose, difference.Count);
			var others = Of(_differences, difference);
			for (var i = 0; i < others.Length; i++)
			{
				if (i >= moved)
					own[i] = default;
				others[i].AddTo(ref own[i], false);
			}
		}

		/// <summary>Writes a pose to its target.</summary>
		public void Write(WeightRange pose, Span<float> target)
		{
			var own = Of(_poses, pose);
			for (var i = 0; i < own.Length; i++)
				target[i] = own[i].Value.X;
		}
	}

	// Each part writes the transforms and weights of its own rows, and only reads players, also when a row has both.
	private sealed class TargetWork
	{
		private readonly QueryRows _rows = new();
		private readonly Action<int, int> _animate;
		private readonly List<WeightRoom> _rooms = [];
		private World _world = null!;

		public TargetWork() => _animate = Animate;

		public void Run(App app, TinyEcs.Query targets)
		{
			_world = app.GetWorld();
			var parts = app.PartsFor(_rows.Match(targets));
			while (_rooms.Count < parts)
				_rooms.Add(new());
			app.RunParts(_animate, parts);
		}

		private void Animate(int part, int parts)
		{
			var room = _rooms[part];
			var lastPlayer = 0ul;
			ReadOnlySpan<AnimationPlayer.Step> steps = default;
			Dictionary<AnimationTargetId, ulong>? groups = null;
			foreach (var (archetype, first, count) in _rows.Of(part, parts))
			{
				var transforms = QueryRows.Column<Transform>(archetype).Slice(first, count);
				var players = QueryRows.Column<AnimatedBy>(archetype).Slice(first, count);
				var ids = QueryRows.Column<AnimationTargetId>(archetype).Slice(first, count);
				var weights = QueryRows.Column<MorphWeights>(archetype);
				room.Begin(0);
				for (var i = 0; i < transforms.Length; i++)
				{
					if (players[i].Player != lastPlayer)
					{
						lastPlayer = players[i].Player;
						steps = StepsOf(lastPlayer, out groups);
					}
					if (steps.IsEmpty)
						continue;

					if (!weights.IsEmpty)
						room.Begin(weights[first + i].Weights.Length);
					var pose = Blend(steps, 0, steps.Length, ids[i], groups?.GetValueOrDefault(ids[i]) ?? 0, room);
					ref var transform = ref transforms[i];
					if (pose.Translation.Weight > 0)
						transform.Translation = pose.Translation.Value.AsVector3();
					if (pose.Rotation.Weight > 0)
						transform.Rotation = pose.Rotation.Value.AsQuaternion();
					if (pose.Scale.Weight > 0)
						transform.Scale = pose.Scale.Value.AsVector3();
					if (pose.Weights.Count > 0)
						room.Write(pose.Weights, weights[first + i].Weights);
				}
			}
		}

		private ReadOnlySpan<AnimationPlayer.Step> StepsOf(ulong player, out Dictionary<AnimationTargetId, ulong>? groups)
		{
			groups = null;
			if (!_world.TryGetRow(player, out var archetype, out var row))
				return default;
			var players = QueryRows.Column<AnimationPlayer>(archetype);
			if (players.IsEmpty || players[row].State is not { } state)
				return default;
			groups = state.Groups;
			return CollectionsMarshal.AsSpan(state.Steps);
		}

		// Without this it is a call for each target, which costs a tenth more when nothing is masked or added.
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static Pose Blend(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, WeightRoom room)
		{
			Pose pose = default;
			for (var i = first; i < end; i = steps[i].End)
			{
				ref readonly var step = ref steps[i];
				if ((step.Mask & groups) != 0)
					continue;
				if (step.Clip is null)
				{
					pose.Add(step.IsAdditive ? AddUp(steps, i + 1, step.End, id, groups, room) : Blend(steps, i + 1, step.End, id, groups, room), step.Weight, room);
				}
				else if (step.Clip.TryGetCurves(id, out var curves))
				{
					if (curves.Translation is not null)
						pose.Translation.Add(curves.Translation.Sample(step.Time), step.Weight, false);
					if (curves.Rotation is not null)
						pose.Rotation.Add(curves.Rotation.Sample(step.Time), step.Weight, true);
					if (curves.Scale is not null)
						pose.Scale.Add(curves.Scale.Sample(step.Time), step.Weight, false);
					if (curves.Weights is not null)
						room.Mix(ref pose.Weights, curves.Weights, step.Time, step.Weight);
				}
			}
			return pose;
		}

		/// <summary>The pose of an additive blend.</summary>
		private static Pose AddUp(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, WeightRoom room)
		{
			Pose pose = default;
			if (!steps[first].IsAdded)
			{
				// Alone in its mix, so its weight does not count.
				var added = steps[first].End;
				pose = Blend(steps, first, added, id, groups, room);
				first = added;
			}
			var difference = DifferenceOf(steps, first, end, id, groups, true, room);
			difference.Translation.AddTo(ref pose.Translation, false);
			difference.Rotation.AddTo(ref pose.Rotation, true);
			difference.Scale.AddTo(ref pose.Scale, false);
			if (difference.Weights.Count > 0)
				room.AddTo(ref pose.Weights, difference.Weights);
			return pose;
		}

		/// <summary>The sum or the mix of the differences of these steps.</summary>
		private static PoseDifference DifferenceOf(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, bool isSum, WeightRoom room)
		{
			PoseDifference all = default;
			for (var i = first; i < end; i = steps[i].End)
			{
				ref readonly var step = ref steps[i];
				if ((step.Mask & groups) != 0)
					continue;
				PoseDifference one = default;
				if (step.Clip is null)
					one = DifferenceOf(steps, i + 1, step.End, id, groups, step.IsAdditive, room);
				else if (step.Clip.TryGetCurves(id, out var curves))
				{
					if (curves.Translation is not null)
						one.Translation = new(curves.Translation.Sample(step.Time), curves.TranslationFrom, false);
					if (curves.Rotation is not null)
						one.Rotation = new(curves.Rotation.Sample(step.Time), curves.RotationFrom, true);
					if (curves.Scale is not null)
						one.Scale = new(curves.Scale.Sample(step.Time), curves.ScaleFrom, false);
					if (curves.Weights is not null)
						one.Weights = room.DifferenceOf(curves.Weights, step.Time, curves.WeightsFrom!);
				}
				all.Add(one, step.Weight, isSum, room);
			}
			return all;
		}
	}
}
