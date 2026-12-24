using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Animation;

/// <summary>The sets of <see cref="AnimationPlugin"/>.</summary>
public static class AnimationSystems
{
	/// <summary>
	/// Goes on with all players by <see cref="Time.Frame"/> and writes the <see cref="Transform"/> of what they move, in
	/// <see cref="Stage.PostUpdate"/> before <see cref="TransformSystems.Propagate"/>. Order what changes an animated transform after it.
	/// </summary>
	public static readonly SystemSet Animate = new("animation:animate");
}

/// <summary>
/// Moves entities by <see cref="AnimationClip"/>s: those with a <see cref="Transform"/>, an <see cref="AnimationTargetId"/> and an
/// <see cref="AnimatedBy"/>. Adds <see cref="TransformPlugin"/>, and a <see cref="Time"/> when there is none, which the host moves on.
/// </summary>
public struct AnimationPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new TransformPlugin());
		if (!app.HasResource<Time>())
			app.AddPlugin(new TimePlugin());
		if (!app.HasResource<Assets<AnimationClip>>())
			app.AddResource(new Assets<AnimationClip>());
		if (!app.HasResource<Assets<AnimationGraph>>())
			app.AddResource(new Assets<AnimationGraph>());

		OwnWhenInserted<AnimationPlayer>(app);
		OwnWhenInserted<AnimationTransitions>(app);

		app.ConfigureSets(AnimationSystems.Animate).Before(TransformSystems.Propagate);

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
				Own(app.GetWorld(), entity.Ref, ref player.Ref);
			foreach (var (entity, transition) in transitions)
				Own(app.GetWorld(), entity.Ref, ref transition.Ref);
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
			Res<Assets<AnimationClip>> _,
			Res<Assets<AnimationGraph>> _,
			Local<TargetWork> work) => work.Value.Run(app, targets.Inner))
			.InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Chain().Build();
	}

	/// <summary>The events of the frame, from the system that finds them to the one that triggers them.</summary>
	private sealed class PassedEvents
	{
		public readonly List<(ulong Player, ClipEvent Event)> Found = [];
	}

	// So that a system that sees the component for the first time changes that of one entity only.
	private static void OwnWhenInserted<T>(App app) where T : struct, IHasEntityState
	{
		var world = app.GetWorld();
		void OnInserted(ulong entity)
		{
			// An observer before this one may have taken it away.
			if (world.Exists(entity) && world.Has<T>(entity))
				Own(world, entity, ref world.Get<T>(entity));
		}
		// OnAdd comes first, and the game may have an observer of it. A value that replaces another has only OnInsert.
		app.AddObserver<OnAdd<T>>(trigger => OnInserted(trigger.EntityId));
		app.AddObserver<OnInsert<T>>(trigger => OnInserted(trigger.EntityId));
	}

	// The first entity that has a state keeps it, others get a copy. When that one is gone or has another, the next takes it over.
	private static void Own<T>(World world, ulong entity, ref T component) where T : struct, IHasEntityState
	{
		if (component.State is not { } state || state.Entity == entity)
			return;
		if (world.TryGetRow(state.Entity, out var archetype, out var row) && QueryRows.Column<T>(archetype) is { IsEmpty: false } column && column[row].State == state)
			component.State = state = state.Copy();
		state.Entity = entity;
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

		public void Add(in Pose other, double weight)
		{
			if (other.Translation.Weight > 0)
				Translation.Add(other.Translation.Value, weight, false);
			if (other.Rotation.Weight > 0)
				Rotation.Add(other.Rotation.Value, weight, true);
			if (other.Scale.Weight > 0)
				Scale.Add(other.Scale.Value, weight, false);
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

		public void Add(in PoseDifference other, double weight, bool isSum)
		{
			Translation.Add(other.Translation, weight, false, isSum);
			Rotation.Add(other.Rotation, weight, true, isSum);
			Scale.Add(other.Scale, weight, false, isSum);
		}
	}

	// Each part writes the transforms of its own rows, and only reads players, also when a row has both.
	private sealed class TargetWork
	{
		private readonly QueryRows _rows = new();
		private readonly Action<int, int> _animate;
		private World _world = null!;

		public TargetWork() => _animate = Animate;

		public void Run(App app, TinyEcs.Query targets)
		{
			_world = app.GetWorld();
			app.RunParts(_animate, app.PartsFor(_rows.Match(targets)));
		}

		private void Animate(int part, int parts)
		{
			var lastPlayer = 0ul;
			ReadOnlySpan<AnimationPlayer.Step> steps = default;
			Dictionary<AnimationTargetId, ulong>? groups = null;
			foreach (var (archetype, first, count) in _rows.Of(part, parts))
			{
				var transforms = QueryRows.Column<Transform>(archetype).Slice(first, count);
				var players = QueryRows.Column<AnimatedBy>(archetype).Slice(first, count);
				var ids = QueryRows.Column<AnimationTargetId>(archetype).Slice(first, count);
				for (var i = 0; i < transforms.Length; i++)
				{
					if (players[i].Player != lastPlayer)
					{
						lastPlayer = players[i].Player;
						steps = StepsOf(lastPlayer, out groups);
					}
					if (steps.IsEmpty)
						continue;

					var pose = Blend(steps, 0, steps.Length, ids[i], groups?.GetValueOrDefault(ids[i]) ?? 0);
					ref var transform = ref transforms[i];
					if (pose.Translation.Weight > 0)
						transform.Translation = pose.Translation.Value.AsVector3();
					if (pose.Rotation.Weight > 0)
						transform.Rotation = pose.Rotation.Value.AsQuaternion();
					if (pose.Scale.Weight > 0)
						transform.Scale = pose.Scale.Value.AsVector3();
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
		private static Pose Blend(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups)
		{
			Pose pose = default;
			for (var i = first; i < end; i = steps[i].End)
			{
				ref readonly var step = ref steps[i];
				if ((step.Mask & groups) != 0)
					continue;
				if (step.Clip is null)
				{
					pose.Add(step.IsAdditive ? AddUp(steps, i + 1, step.End, id, groups) : Blend(steps, i + 1, step.End, id, groups), step.Weight);
				}
				else if (step.Clip.TryGetCurves(id, out var curves))
				{
					if (curves.Translation is not null)
						pose.Translation.Add(curves.Translation.Sample(step.Time), step.Weight, false);
					if (curves.Rotation is not null)
						pose.Rotation.Add(curves.Rotation.Sample(step.Time), step.Weight, true);
					if (curves.Scale is not null)
						pose.Scale.Add(curves.Scale.Sample(step.Time), step.Weight, false);
				}
			}
			return pose;
		}

		/// <summary>The pose of an additive blend.</summary>
		private static Pose AddUp(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups)
		{
			Pose pose = default;
			if (!steps[first].IsAdded)
			{
				// Alone in its mix, so its weight does not count.
				var added = steps[first].End;
				pose = Blend(steps, first, added, id, groups);
				first = added;
			}
			var difference = DifferenceOf(steps, first, end, id, groups, true);
			difference.Translation.AddTo(ref pose.Translation, false);
			difference.Rotation.AddTo(ref pose.Rotation, true);
			difference.Scale.AddTo(ref pose.Scale, false);
			return pose;
		}

		/// <summary>The sum or the mix of the differences of these steps.</summary>
		private static PoseDifference DifferenceOf(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id, ulong groups, bool isSum)
		{
			PoseDifference all = default;
			for (var i = first; i < end; i = steps[i].End)
			{
				ref readonly var step = ref steps[i];
				if ((step.Mask & groups) != 0)
					continue;
				PoseDifference one = default;
				if (step.Clip is null)
					one = DifferenceOf(steps, i + 1, step.End, id, groups, step.IsAdditive);
				else if (step.Clip.TryGetCurves(id, out var curves))
				{
					if (curves.Translation is not null)
						one.Translation = new(curves.Translation.Sample(step.Time), curves.TranslationFrom, false);
					if (curves.Rotation is not null)
						one.Rotation = new(curves.Rotation.Sample(step.Time), curves.RotationFrom, true);
					if (curves.Scale is not null)
						one.Scale = new(curves.Scale.Sample(step.Time), curves.ScaleFrom, false);
				}
				all.Add(one, step.Weight, isSum);
			}
			return all;
		}
	}
}
