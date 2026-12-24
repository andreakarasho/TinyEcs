using System.Numerics;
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
			Res<Time> time) =>
		{
			foreach (var (player, handle) in players)
			{
				if (player.Ref.State is not { } state)
					continue;
				state.Steps.Clear();
				if (state.Active.Count > 0 && handle.IsValid() && graphs.Value.TryGet(handle.Ref.Value.Graph, out var graph))
					state.Advance(graph, clips.Value, time.Value.Frame);
			}
		}).InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Chain().Build();

		app.AddSystem((
			Query<Data<Transform, Read<AnimatedBy>, Read<AnimationTargetId>>> targets,
			// For the scheduler: the parts look up the player of each target, and read the clips that it plays.
			Query<View<AnimationPlayer>> _,
			Res<Assets<AnimationClip>> _,
			Local<TargetWork> work) => work.Value.Run(app, targets.Inner))
			.InStage(Stage.PostUpdate).InSet(AnimationSystems.Animate).Chain().Build();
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
						steps = StepsOf(lastPlayer);
					}
					if (steps.IsEmpty)
						continue;

					var pose = Blend(steps, 0, steps.Length, ids[i]);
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

		private ReadOnlySpan<AnimationPlayer.Step> StepsOf(ulong player)
		{
			if (!_world.TryGetRow(player, out var archetype, out var row))
				return default;
			var players = QueryRows.Column<AnimationPlayer>(archetype);
			return players.IsEmpty ? default : CollectionsMarshal.AsSpan(players[row].State?.Steps);
		}

		private static Pose Blend(ReadOnlySpan<AnimationPlayer.Step> steps, int first, int end, AnimationTargetId id)
		{
			Pose pose = default;
			for (var i = first; i < end; i = steps[i].End)
			{
				ref readonly var step = ref steps[i];
				if (step.Clip is null)
				{
					var below = Blend(steps, i + 1, step.End, id);
					if (below.Translation.Weight > 0)
						pose.Translation.Add(below.Translation.Value, step.Weight, false);
					if (below.Rotation.Weight > 0)
						pose.Rotation.Add(below.Rotation.Value, step.Weight, true);
					if (below.Scale.Weight > 0)
						pose.Scale.Add(below.Scale.Value, step.Weight, false);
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
	}
}
