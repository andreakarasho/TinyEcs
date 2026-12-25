using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Curves for the fields of any component.</summary>
public sealed class AnimatedFieldTests : AnimationScene
{
	private struct Lamp
	{
		public long Padding;
		public float Light;
		public float? Glow;
		public ushort Size;
		public Inner Inside;
		public float[]? Many;
	}

	private struct Inner
	{
		public Vector2 Two;
		public Vector4 Four;
	}

	private struct Place
	{
		public Vector3 Translation, Scale;
		public Quaternion Rotation;
	}

	private static readonly AnimatedField<Lamp, float> Light = new((ref Lamp lamp) => ref lamp.Light);
	private static readonly AnimatedField<Lamp, float> Size = new(lamp => lamp.Size, (ref Lamp lamp, float size) => lamp.Size = (ushort)size);

	private readonly List<string> _errors = [];

	public AnimatedFieldTests()
	{
		_app.SetErrorHandler((source, error) => _errors.Add($"{source}: {error.Message}"));
		_app.AddPlugin(new AnimatedComponentPlugin<Lamp>());
	}

	/// <summary>From one to the other in 1 second.</summary>
	private Handle<AnimationClip> Shines(float from, float to) => Clip(AnimationCurve.Field(Light, [0, 1], [from, to]));

	private EntityView LampOf(ulong player) => _world.Entity().Set(new Lamp { Light = 7, Padding = -1 }).Set(Id).Set(new AnimatedBy { Player = player });

	/// <summary>A lamp moved by a new player of these nodes, half a second after its start.</summary>
	private EntityView Played(AnimationGraph graph, params AnimationNodeIndex[] nodes)
	{
		var player = Player(graph);
		foreach (var node in nodes)
			player.Get<AnimationPlayer>().Play(node);
		var lamp = LampOf(player.ID);
		Frame(0.5f);
		Assert.Empty(_errors);
		return lamp;
	}

	private EntityView Played(params AnimationCurve[] curves) => Played(AnimationGraph.FromClip(Clip(curves), out var node), node);

	[Fact]
	public void MovesAFieldWithoutATransform()
	{
		var lamp = Played(AnimationCurve.Field(Light, [0, 1], [2, 4])).Get<Lamp>();
		Assert.Equal((3, -1, null, 0), (lamp.Light, lamp.Padding, lamp.Glow, lamp.Size));
	}

	[Fact]
	public void MovesEachKindOfValue()
	{
		AnimatedField<Lamp, Vector2> two = new((ref Lamp lamp) => ref lamp.Inside.Two);
		AnimatedField<Lamp, Vector4> four = new((ref Lamp lamp) => ref lamp.Inside.Four);
		AnimatedField<Lamp, float> glow = new(lamp => lamp.Glow ?? 0, (ref Lamp lamp, float value) => lamp.Glow = value);
		var lamp = Played(
			AnimationCurve.Field(two, [0, 1], [new(0, 2), new(2, 4)]),
			AnimationCurve.Field(four, [0, 1], [Vector4.Zero, new(2, 4, 6, 8)]),
			AnimationCurve.Field(Light, [0, 1], [2, 4]),
			AnimationCurve.Field(glow, [0, 1], [0, 1], Interpolation.Step),
			AnimationCurve.Field(Size, [0, 1], [10, 15])).Get<Lamp>();
		Assert.Equal((new Vector2(1, 3), new Vector4(1, 2, 3, 4), 3, 0, (ushort)12), (lamp.Inside.Two, lamp.Inside.Four, lamp.Light, lamp.Glow, lamp.Size));
	}

	[Fact]
	public void MovesColors()
	{
		_app.AddPlugin(new AnimatedComponentPlugin<PointLight>()).AddPlugin(new AnimatedComponentPlugin<BackgroundColor>());
		AnimatedField<PointLight, Color> color = new((ref PointLight light) => ref light.Color);
		AnimatedField<BackgroundColor, UiColor> background = new((ref BackgroundColor back) => ref back.Value);
		var (player, _, nodes) = Scene(Clip(
			AnimationCurve.Field(color, [0, 1], [Color.Red, Color.Blue with { A = 0 }]),
			AnimationCurve.Field(background, [0, 1], [UiColor.White, UiColor.Transparent])));
		player.Get<AnimationPlayer>().Play(nodes[0]);
		var entity = _world.Entity().Set(new PointLight()).Set(new BackgroundColor()).Set(Id).Set(new AnimatedBy { Player = player.ID });
		Frame(0.5f);

		Assert.Equal(Color.Srgb(0.5f, 0, 0.5f, 0.5f), entity.Get<PointLight>().Color);
		Assert.Equal(1_000_000, entity.Get<PointLight>().Intensity);
		Assert.Equal(new UiColor(127.5f, 127.5f, 127.5f, 127.5f), entity.Get<BackgroundColor>().Value);
		Assert.Equal(Color.Srgb(0.5f, 0, 0.5f), new EasingCurve<Color>(Color.Red, Color.Blue, EaseFunction.Linear).Sample(0.5f));
		Assert.Empty(_errors);
	}

	[Fact]
	public void MissingPluginIsReportedOnce()
	{
		AnimatedField<PointLight, float> intensity = new((ref PointLight light) => ref light.Intensity);
		var (player, _, nodes) = Scene(Clip(AnimationCurve.Field(intensity, [0, 1], [2, 4])));
		var light = _world.Entity().Set(new PointLight()).Set(Id).Set(new AnimatedBy { Player = player.ID });
		Frame(0.1f);
		Assert.Empty(_errors); // nothing plays
		player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.1f);
		Frame(0.1f);
		Assert.Contains("AnimatedComponentPlugin<PointLight>", Assert.Single(_errors));
		Assert.Equal(1_000_000, light.Get<PointLight>().Intensity);
	}

	/// <summary>The field is made anew for each clip, and is the same all the same.</summary>
	[Fact]
	public void ClipsAreMixedByWeight()
	{
		var graph = AnimationGraph.FromClips([.. new[] { 1f, 5f }.Select(x =>
			Clip(AnimationCurve.Field(new AnimatedField<Lamp, float>((ref Lamp lamp) => ref lamp.Light), [0, 1], [x, x])))], out var nodes);
		var player = Player(graph);
		player.Get<AnimationPlayer>().Play(nodes[0]).SetWeight(3);
		player.Get<AnimationPlayer>().Play(nodes[1]);
		var lamp = LampOf(player.ID);
		Frame(0.5f);
		Close(2, lamp.Get<Lamp>().Light);

		player.Get<AnimationPlayer>().StopAll();
		lamp.Get<Lamp>().Light = 9;
		Frame(0.5f);
		Assert.Equal(9, lamp.Get<Lamp>().Light);
	}

	[Fact]
	public void SameFunctionsAreTheSameProperty()
	{
		static AnimatedField<Lamp, float> Make() => new(lamp => lamp.Size, (ref Lamp lamp, float size) => lamp.Size = (ushort)size);
		Assert.True(Make().IsSame(Make()));
		Assert.False(Make().IsSame(Size));
		Assert.False(Light.IsSame(Size));
		Assert.False(new AnimatedField<Lamp, float>((ref Lamp lamp) => ref lamp.Inside.Two.X).IsSame(new AnimatedField<Lamp, float>((ref Lamp lamp) => ref lamp.Inside.Two.Y)));

		var clip = new AnimationClip();
		clip.AddCurve(Id, AnimationCurve.Field(Light, [0, 1], [0, 1]));
		clip.AddCurve(Id, AnimationCurve.Field(Size, [0, 3], [0, 1]));
		clip.AddCurve(AnimationTargetId.FromNames("other"), AnimationCurve.Field(Light, [0], [0]));
		Assert.Equal(3, clip.Duration);
		var error = Assert.Throws<ArgumentException>(() => clip.AddCurve(Id, AnimationCurve.Field(new AnimatedField<Lamp, float>((ref Lamp lamp) => ref lamp.Light), [0], [0])));
		Assert.Contains("Lamp", error.Message);
	}

	private struct Named : IAnimatable { public string Name; }

	private struct WithNamed { public Named Named; }

	/// <summary>Floats written over a reference end the process at the next collection.</summary>
	[Fact]
	public void RefusesAReferenceThatSaysItIsAnimatable()
	{
		Assert.Throws<NotSupportedException>(() => new AnimatedField<WithNamed, Named>((ref WithNamed it) => ref it.Named));
		Assert.Throws<NotSupportedException>(() => new AnimatedField<WithNamed, Named>(it => it.Named, (ref WithNamed it, Named value) => it.Named = value));
		Assert.Throws<NotSupportedException>(() => new EasingCurve<Named>(default, default, EaseFunction.Linear).Sample(0.5f));
	}

	private struct Tag;

	[Fact]
	public void RefusesATag()
	{
		var app = new App();
		Assert.Contains("Tag", Assert.Throws<ArgumentException>(() => app.AddPlugin(new AnimatedComponentPlugin<Tag>())).Message);
	}

	private static float s_outside;

	[Fact]
	public void RefusesWhatIsNoField()
	{
		Assert.Throws<ArgumentException>(() => new AnimatedField<Lamp, float>((ref Lamp lamp) => ref lamp.Many![0]));
		Assert.Throws<ArgumentException>(() => new AnimatedField<MorphWeights, float>((ref MorphWeights weights) => ref weights[0]));
		Assert.Throws<ArgumentException>(() => new AnimatedField<Lamp, float>((ref Lamp lamp) => ref s_outside));
		Assert.Throws<NotSupportedException>(() => new AnimatedField<Lamp, ushort>((ref Lamp lamp) => ref lamp.Size));
		Assert.Throws<NotSupportedException>(() => new AnimatedField<UiNode, Val>((ref UiNode node) => ref node.Width));
		Assert.Throws<ArgumentException>(() => AnimationCurve.Field(Light, [0, 1], [0]));
		Assert.Throws<ArgumentException>(() => AnimationCurve.Field(Light, [0], [float.NaN]));
	}

	/// <summary>The same curves for a Transform and for a component of the game, in graphs of all kinds: the same to the bit.</summary>
	[Fact]
	public void FieldsAreMixedAsATransformIs()
	{
		_app.AddPlugin(new AnimatedComponentPlugin<Place>());
		AnimatedField<Place, Vector3> translation = new((ref Place place) => ref place.Translation), scale = new((ref Place place) => ref place.Scale);
		AnimatedField<Place, Quaternion> rotation = new((ref Place place) => ref place.Rotation);
		var random = new Random(3);
		float Any() => random.NextSingle() * 4 - 2;
		Vector3 Vector() => new(Any(), Any(), Any());
		var (moved, targets) = (0, new List<EntityView>());
		var ids = Enumerable.Range(0, 3).Select(i => AnimationTargetId.FromNames($"{i}")).ToArray();
		for (var scene = 0; scene < 100; scene++)
		{
			var graph = new AnimationGraph();
			List<AnimationNodeIndex> blends = [graph.Root], leaves = [];
			for (var i = 0; i < 5; i++)
				blends.Add(random.Next(2) == 0 ? graph.AddBlend(random.Next(5) / 2f, blends[random.Next(blends.Count)]) : graph.AddAdditiveBlend(random.Next(5) / 2f, blends[random.Next(blends.Count)]));
			AnimationClip? last = null;
			for (var i = 0; i < 6; i++)
			{
				var clip = new AnimationClip();
				foreach (var id in ids)
				{
					var how = (Interpolation)random.Next(3);
					T[] Keys<T>(Func<T> any) => [.. Enumerable.Range(0, how == Interpolation.CubicSpline ? 6 : 2).Select(_ => any())];
					if (random.Next(3) > 0)
					{
						var keys = Keys(Vector);
						clip.AddCurve(id, AnimationCurve.Translation([0, 1], keys, how));
						clip.AddCurve(id, AnimationCurve.Field(translation, [0, 1], keys, how));
					}
					if (random.Next(3) > 0)
					{
						var keys = Keys(() => new Quaternion(Vector(), Any()));
						clip.AddCurve(id, AnimationCurve.Rotation([0, 1], keys, how));
						clip.AddCurve(id, AnimationCurve.Field(rotation, [0, 1], keys, how));
					}
					if (random.Next(3) > 0)
					{
						var keys = Keys(Vector);
						clip.AddCurve(id, AnimationCurve.Scale([0, 1], keys, how));
						clip.AddCurve(id, AnimationCurve.Field(scale, [0, 1], keys, how));
					}
				}
				if (last is not null && random.Next(2) == 0)
					clip = clip.RelativeTo(last, 0.3f);
				last = clip;
				leaves.Add(graph.AddClip(_clips.Add(clip), random.Next(1, 4), blends[random.Next(blends.Count)]));
			}
			foreach (var id in ids)
				graph.AddTargetToMaskGroup(id, random.Next(2));
			foreach (var node in leaves.Concat(blends))
			{
				if (random.Next(5) == 0)
					graph.SetMask(node, random.Next(2));
			}
			var player = Player(graph);
			AnimationTransitions fades = new();
			player.Set(fades);
			foreach (var leaf in leaves)
			{
				if (random.Next(4) > 0)
					player.Get<AnimationPlayer>().Play(leaf).SetWeight(random.Next(1, 4)).SeekTo(random.NextSingle()).Repeat();
			}
			foreach (var id in ids)
				targets.Add(_world.Entity().Set(new Transform()).Set(new Place { Scale = Vector3.One, Rotation = Quaternion.Identity }).Set(id).Set(new AnimatedBy { Player = player.ID }));
		}

		for (var frame = 0; frame < 5; frame++)
		{
			Frame(0.17f);
			foreach (var target in targets)
			{
				var (transform, place) = (target.Get<Transform>(), target.Get<Place>());
				Assert.Equal((transform.Translation, transform.Rotation, transform.Scale), (place.Translation, place.Rotation, place.Scale));
				moved += transform.Translation != Vector3.Zero ? 1 : 0;
			}
		}
		Assert.InRange(moved, 500, 1500);
		Assert.Empty(_errors);
	}

	[Fact]
	public void FadesFromOneClipToAnother()
	{
		var (player, _, nodes) = Scene(Shines(2, 2), Shines(4, 4));
		var lamp = LampOf(player.ID);
		AnimationTransitions fades = new();
		fades.Play(ref player.Get<AnimationPlayer>(), nodes[0], TimeSpan.Zero).Repeat();
		player.Set(fades);
		Frame(0.1f);
		Close(2, lamp.Get<Lamp>().Light);
		player.Get<AnimationTransitions>().Play(ref player.Get<AnimationPlayer>(), nodes[1], TimeSpan.FromSeconds(1)).Repeat();
		Frame(0.5f);
		Close(3, lamp.Get<Lamp>().Light);
		Frame(0.6f);
		Close(4, lamp.Get<Lamp>().Light);
	}

	[Fact]
	public void IsAddedAsADifference()
	{
		var graph = new AnimationGraph();
		var both = graph.AddAdditiveBlend(1, graph.Root);
		Close(10 + 0.5f * 3, Played(graph, graph.AddClip(Shines(10, 10), 1, both), graph.AddClip(Shines(2, 8), 0.5f, both)).Get<Lamp>().Light);
	}

	// ---- Changed<T>

	/// <summary>How many lamps a system after the animations sees as changed, frame by frame.</summary>
	private List<int> Seen()
	{
		var seen = new List<int>();
		_app.AddSystem((Query<Data<Lamp>, Changed<Lamp>> lamps) =>
		{
			var count = 0;
			foreach (var _ in lamps)
				count++;
			seen.Add(count);
		}).InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Build();
		return seen;
	}

	[Fact]
	public void ChangedSeesWhatMovesInTheSameFrame()
	{
		var seen = Seen();
		var (player, _, nodes) = Scene(Shines(0, 1));
		LampOf(player.ID);
		LampOf(player.ID);
		_world.Entity().Set(new Lamp());
		player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0); // new, all three
		foreach (var seconds in new[] { 0.5f, 0, 0.25f, 0.5f, 0.5f })
			Frame(seconds);
		// It moves, stands, moves, comes to its end and holds that.
		Assert.Equal([3, 2, 0, 2, 2, 0], seen);
	}

	[Fact]
	public void ChangedAsksWhatWasWritten()
	{
		var seen = Seen();
		var (player, _, nodes) = Scene(Clip(AnimationCurve.Field(Size, [0, 1], [0, 2])));
		LampOf(player.ID);
		player.Get<AnimationPlayer>().Play(nodes[0]);
		for (var i = 0; i < 9; i++)
			Frame(0.125f);
		// A whole number: 0 until half a second, then 1, then 2.
		Assert.Equal([1, 0, 0, 1, 0, 0, 0, 1, 0], seen);
	}

	/// <summary>NaN is no other value than NaN, and -0 none than 0.</summary>
	[Fact]
	public void WhatStaysNaNOrZeroIsNotChanged()
	{
		var written = 0;
		AnimatedField<Lamp, float> lost = new(_ => float.NaN, (ref Lamp lamp, float value) => lamp.Glow = value);
		AnimatedField<Lamp, float> zero = new(lamp => lamp.Light, (ref Lamp lamp, float value) => lamp.Light = written++ % 2 == 0 ? -0f : 0);
		var seen = Seen();
		var (player, _, nodes) = Scene(Clip(AnimationCurve.Field(lost, [0, 9], [0, 9]), AnimationCurve.Field(zero, [0, 9], [0, 9])));
		LampOf(player.ID).Get<Lamp>().Light = 0;
		player.Get<AnimationPlayer>().Play(nodes[0]);
		for (var i = 0; i < 4; i++)
			Frame(1);
		Assert.Equal([1, 0, 0, 0], seen);
		Assert.Equal(4, written);
	}

	/// <summary>Two fields for each lamp. The second one throws for some, before it writes or after it.</summary>
	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(4)]
	public void OneThatThrowsStopsNoOther(int workers)
	{
		const int count = 6000;
		using var executor = new ThreadedSystemExecutor(workers);
		var app = new App(new World(), executor) { FewThings = 1 };
		app.AddPlugin(new AnimatedComponentPlugin<Lamp>());
		var errors = new List<string>();
		app.SetErrorHandler((_, error) => errors.Add(error.Message));
		var (seen, wrong) = (new List<ulong>(), new List<ulong>());
		app.AddSystem((Query<Data<Lamp>, Changed<Lamp>> lamps) =>
		{
			foreach (var (entity, _) in lamps)
				seen.Add(entity.Ref);
		}).InStage(Stage.Last).Build();
		AnimatedField<Lamp, float> picky = new(
			lamp => lamp.Padding % 10 == 3 ? throw new InvalidOperationException($"get {lamp.Padding}") : lamp.Size,
			(ref Lamp lamp, float value) =>
			{
				if (lamp.Padding % 10 == 7)
					throw new InvalidOperationException($"set {lamp.Padding}");
				lamp.Size = (ushort)value;
			});

		var clip = new AnimationClip();
		clip.AddCurve(Id, AnimationCurve.Field(Light, [0, 1], [2, 4]));
		clip.AddCurve(Id, AnimationCurve.Field(picky, [0, 1], [20, 40]));
		var graph = AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node);
		var player = app.GetWorld().Entity().Set(new AnimationPlayer()).Set(new AnimationGraphHandle { Graph = app.GetResource<Assets<AnimationGraph>>().Add(graph) });
		var lamps = Enumerable.Range(0, count).Select(i => app.GetWorld().Entity().Set(new Lamp { Padding = i }).Set(Id).Set(new AnimatedBy { Player = player.ID })).ToArray();
		app.Update();
		seen.Clear();
		Assert.Empty(errors);

		player.Get<AnimationPlayer>().Play(node);
		app.GetResource<Time>().Frame = 0.5f;
		app.Update();
		Assert.Equal(["get 3"], errors);
		Assert.Equal(lamps.Select(lamp => lamp.ID), seen);
		foreach (var lamp in lamps)
		{
			ref var at = ref lamp.Get<Lamp>();
			Assert.Equal((3f, at.Padding % 10 is 3 or 7 ? 0 : 30), (at.Light, (int)at.Size));
		}
		// Those of the next frame are reported in it.
		app.Update();
		Assert.Equal(["get 3", "get 3"], errors);
	}

	/// <summary>What was written before the throw is seen, also when the writing itself threw.</summary>
	[Fact]
	public void WhatWasWrittenBeforeAThrowIsChanged()
	{
		AnimatedField<Lamp, float> half = new(lamp => lamp.Light, (ref Lamp lamp, float value) =>
		{
			lamp.Light = value;
			throw new InvalidOperationException("late");
		});
		var seen = Seen();
		var (player, _, nodes) = Scene(Clip(AnimationCurve.Field(half, [0, 1], [2, 4])));
		var lamp = LampOf(player.ID);
		Frame(0);
		player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.5f);
		Assert.Equal(3, lamp.Get<Lamp>().Light);
		Assert.Equal([1, 1], seen);
		Assert.Contains("late", Assert.Single(_errors));
	}

	// ---- Easing and splines

	[Fact]
	public void EasedCurvesGoFromKeyToKeyAsTheFunctionSays()
	{
		var ease = EaseFunction.CubicIn;
		var curve = AnimationCurve.Field(Light, [0, 1, 3], [0, 8, 0]).Eased(ease);
		foreach (var t in new[] { 0, 0.3f, 0.5f, 0.9f, 1 })
		{
			Close(new EasingCurve<float>(0, 8, ease).Sample(t), curve.Sample(t).X);
			Close(new EasingCurve<float>(8, 0, ease).Sample(t), curve.Sample(1 + 2 * t).X);
		}
		// Beyond the keys, also a turn and weights.
		Assert.InRange(AnimationCurve.Translation([0, 1], [Vector3.Zero, Vector3.UnitX]).Eased(EaseFunction.BackIn).Sample(0.4f).X, -0.2f, -0.05f);
		var turn = AnimationCurve.Rotation([0, 1], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 1)]).Eased(EaseFunction.BackIn).Sample(0.4f);
		Assert.InRange(2 * MathF.Asin(turn.X), -0.2f, -0.05f);
		Span<float> weight = [0];
		AnimationCurve.Weights([0, 1], [0, 1], 1).Eased(EaseFunction.QuadraticIn).Sample(0.5f, weight);
		Close(0.25f, weight[0]);
		Assert.Throws<InvalidOperationException>(() => AnimationCurve.Field(Light, [0, 1], [0, 8], Interpolation.Step).Eased(ease));
	}

	[Fact]
	public void EasedCurveIsAnother()
	{
		var straight = AnimationCurve.Field(Light, [0, 1], [0, 8]);
		var eased = straight.Eased(EaseFunction.QuadraticIn);
		Assert.Equal((4, 2), (straight.Sample(0.5f).X, eased.Sample(0.5f).X));
		Close(2, Played(eased).Get<Lamp>().Light);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void SplineOfPointsIsACurve(bool isCyclic)
	{
		var road = CubicCurve.CatmullRom<Vector3>([new(0, 0, 0), new(1, 2, 3), new(4, 0, -1), new(5, 5, 5)], isCyclic);
		float[] times = isCyclic ? [1, 2, 4, 4.5f, 6] : [1, 2, 4, 4.5f];
		var curve = AnimationCurve.Translation(times, road.ToKeys(times), Interpolation.CubicSpline);
		for (var i = 0; i < times.Length - 1; i++)
		{
			foreach (var t in new[] { 0, 0.2f, 0.5f, 0.99f, 1 })
				Assert.True(Vector3.Distance(road.Position(i + t), curve.Sample(float.Lerp(times[i], times[i + 1], t)).AsVector3()) < 1e-3f);
		}
		Assert.Throws<ArgumentException>(() => road.ToKeys([0, 1]));
	}

	// ---- With the UI

	[Fact]
	public void MovesANodeOfTheUi()
	{
		_app.AddPlugin(new UiPlugin { LogicalSize = new(800, 600) }).AddPlugin(new AnimatedComponentPlugin<UiNode>());
		var profiler = _app.GetResource<SystemProfiler>();
		profiler.Enabled = true;
		AnimatedField<UiNode, float> width = new((ref UiNode node) => ref node.Width.Value);
		var (player, _, nodes) = Scene(Clip(AnimationCurve.Field(width, [0, 1], [100, 200])));
		var node = _world.Entity().Set(UiNode.Default with { Width = Val.Px(10), Height = Val.Px(10) }).Set(new BackgroundColor(UiColor.White)).Set(Id).Set(new AnimatedBy { Player = player.ID });
		for (var i = 0; i < 5; i++)
			Frame(0);
		Assert.Equal(10, node.Get<ComputedNode>().Size.X);

		player.Get<AnimationPlayer>().Play(nodes[0]);
		Frame(0.25f);
		Assert.Equal(125, node.Get<ComputedNode>().Size.X); // in the same frame
		Frame(0.25f);
		Assert.Equal(150, node.Get<ComputedNode>().Size.X);
		Frame(1);
		Assert.Equal(200, node.Get<ComputedNode>().Size.X);
		// What holds its last pose lays nothing out, once what followed from the last change is settled.
		for (var i = 0; i < 3; i++)
			Frame(1);
		var skipped = profiler.LayoutSkipped;
		for (var i = 0; i < 4; i++)
			Frame(1);
		Assert.Equal(skipped + 4, profiler.LayoutSkipped);
	}
}
