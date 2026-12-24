using System.Numerics;
using TinyEcs.Bevy.Animation;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>An app that only animates, and what the tests of players make in it.</summary>
public abstract class AnimationScene
{
	protected static readonly AnimationTargetId Id = AnimationTargetId.FromNames("Hips");

	protected readonly App _app = new(ThreadingMode.Single);
	protected readonly World _world;
	protected readonly Assets<AnimationClip> _clips;
	protected readonly Assets<AnimationGraph> _graphs;

	protected AnimationScene()
	{
		_app.AddPlugin(new AnimationPlugin());
		_world = _app.GetWorld();
		_clips = _app.GetResource<Assets<AnimationClip>>();
		_graphs = _app.GetResource<Assets<AnimationGraph>>();
	}

	protected Handle<AnimationClip> Clip(params AnimationCurve[] curves)
	{
		var clip = new AnimationClip();
		foreach (var curve in curves)
			clip.AddCurve(Id, curve);
		return _clips.Add(clip);
	}

	/// <summary>X from 0 to 1 in 1 second.</summary>
	protected Handle<AnimationClip> Ramp() => Clip(AnimationCurve.Translation([0, 1], [Vector3.Zero, Vector3.UnitX]));

	/// <summary>Always there, for 1 second.</summary>
	protected Handle<AnimationClip> At(Vector3 place) => Clip(AnimationCurve.Translation([0, 1], [place, place]));

	protected Handle<AnimationClip> At(float x) => At(new Vector3(x, 0, 0));

	protected EntityView Player(AnimationGraph graph) => _world.Entity().Set(new AnimationPlayer()).Set(new AnimationGraphHandle { Graph = _graphs.Add(graph) });

	protected EntityView Target(ulong player) => _world.Entity().Set(new Transform()).Set(Id).Set(new AnimatedBy { Player = player });

	/// <summary>A player of these clips, which plays none of them yet, and what moves by it.</summary>
	protected (EntityView Player, EntityView Target, AnimationNodeIndex[] Nodes) Scene(params Handle<AnimationClip>[] clips)
	{
		var player = Player(AnimationGraph.FromClips(clips, out var nodes));
		return (player, Target(player.ID), nodes);
	}

	protected void Frame(float seconds)
	{
		_app.GetResource<Time>().Frame = seconds;
		_app.Update();
	}

	protected static float X(EntityView entity) => entity.Get<Transform>().Translation.X;

	protected static void Close(float expected, float actual) => Assert.InRange(actual, expected - 1e-5f, expected + 1e-5f);

	protected static void Close(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"expected {expected}, got {actual}");
}
