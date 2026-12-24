using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Animation;

/// <summary>
/// Component beside an <see cref="AnimationPlayer"/>: fades from one animation to the next. Like the player it may be given to many entities.
/// </summary>
/// <remarks>
/// It only knows what was started by its own <see cref="Play"/>. What was started on the player itself plays on beside that, with the weight that
/// it has: to fade from the first animation too, start that one here as well.
/// </remarks>
// The weights are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): transition.rs of bevy_animation.
public struct AnimationTransitions : IHasEntityState
{
	/// <param name="Weight">What it would have with nothing newer beside it. It declines to 0.</param>
	/// <param name="Seconds">In which it declines by 1.</param>
	private record struct Fade(AnimationNodeIndex Node, float Weight, double Seconds);

	private sealed class TransitionState : EntityState
	{
		/// <summary>What was started last.</summary>
		public AnimationNodeIndex? Main;
		/// <summary>The oldest first.</summary>
		public readonly List<Fade> Fades = [];

		public override EntityState Copy()
		{
			var copy = new TransitionState { Main = Main };
			copy.Fades.AddRange(Fades);
			return copy;
		}
	}

	private TransitionState? _state;

	EntityState? IHasEntityState.State
	{
		readonly get => _state;
		set => _state = (TransitionState?)value;
	}

	/// <summary>
	/// Starts a node from its beginning, and fades out the one that this started before. That one is stopped at the end of the fade, or at once
	/// when it is paused. With a duration of 0 all that this started before is stopped at once.
	/// </summary>
	/// <param name="player">That of the same entity.</param>
	/// <param name="node">Of its graph.</param>
	/// <param name="duration">Of the fade.</param>
	public ActiveAnimation Play(ref AnimationPlayer player, AnimationNodeIndex node, TimeSpan duration)
	{
		_state ??= new();
		var fades = _state.Fades;
		for (var i = fades.Count - 1; i >= 0; i--)
		{
			if (fades[i].Node == node)
				fades.RemoveAt(i);
			else if (duration <= TimeSpan.Zero)
			{
				player.Stop(fades[i].Node);
				fades.RemoveAt(i);
			}
		}

		if (_state.Main is { } old && old != node && player.Animation(old) is { } active)
		{
			if (duration > TimeSpan.Zero && !active.IsPaused && AnimationPlayer.HasPart(active.Weight))
				fades.Add(new(old, active.Weight, duration.TotalSeconds));
			else
				player.Stop(old);
		}
		_state.Main = node;
		return player.Start(node);
	}

	/// <summary>Gives each animation its weight for this frame.</summary>
	internal readonly void Advance(in AnimationPlayer player, float seconds)
	{
		if (_state is null)
			return;
		// In a frame whose time is no number nothing goes on, as for the player. What was started in it still needs its weight.
		if (!float.IsFinite(seconds))
			seconds = 0;
		// The newest takes what it wants, those before it share the rest, and what is left is for the one that was started last.
		var left = 1f;
		var fades = CollectionsMarshal.AsSpan(_state.Fades);
		for (var i = fades.Length - 1; i >= 0; i--)
		{
			ref var fade = ref fades[i];
			fade.Weight -= (float)(seconds / fade.Seconds);
			if (player.Animation(fade.Node) is { } active && fade.Weight > 0)
				left -= active.SetWeight(fade.Weight * left).Weight;
			else
			{
				player.Stop(fade.Node);
				_state.Fades.RemoveAt(i);
			}
		}
		if (_state.Main is { } main)
			player.Animation(main)?.SetWeight(left);
	}
}
