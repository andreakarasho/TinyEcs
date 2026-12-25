using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The whole of <see cref="App.Update"/>, with everything that is drawn in it.</summary>
public sealed class AllocationTests : UiScene
{
	private struct Velocity
	{
		public Vector2 Value;
	}

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		Start();
		_h.App.AddPlugin(new UiTextEditPlugin());
		_h.App.AddSystem((Query<Data<Transform, Velocity>> moving) =>
		{
			foreach (var (transform, velocity) in moving)
			{
				ref var at = ref transform.Ref.Translation;
				at += new Vector3(velocity.Ref.Value, 0);
				if (MathF.Abs(at.X) > 50)
					velocity.Ref.Value.X = MathF.CopySign(velocity.Ref.Value.X, -at.X);
			}
		}).InStage(Stage.Update).Build();

		var world = _h.App.GetWorld();
		Handle<Image>[] images = [Picture(255, 0, 0), Picture(0, 255, 0), Picture(0, 0, 255)];
		for (var i = 0; i < 500; i++)
			world.Entity().Set(new Sprite { Image = images[i % 3], CustomSize = new(4) }).Set(Transform.FromXYZ(i % 100 - 50, i / 5 - 50, i % 7))
				.Set(new Velocity { Value = new(1 + i % 3, 0) });

		var mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Circle(5));
		var materials = _h.App.GetResource<Assets<ColorMaterial>>();
		Handle<ColorMaterial>[] colors = [materials.Add(new() { Color = Color.Red }), materials.Add(new() { Texture = images[1], AlphaMode = AlphaMode2d.Blend })];
		for (var i = 0; i < 50; i++)
			world.Entity().Set(new Mesh2d { Mesh = mesh }).Set(new MeshMaterial2d<ColorMaterial> { Material = colors[i % 2] })
				.Set(Transform.FromXYZ(i * 2 - 50, 0, i % 5)).Set(new Velocity { Value = new(1, 0) });

		var font = _h.App.GetResource<Assets<Font>>().Add(FontTests.Roboto);
		for (var i = 0; i < 20; i++)
			world.Entity().Set(new Text2d("a name") { Font = font, FontSize = 10 + i % 3 }).Set(Transform.FromXYZ(i * 5 - 50, i, i % 7)).Set(new Velocity { Value = new(0.3f, 0) })
				.AddChild(world.Entity().Set(new Text2dSpan(" of two") { FontSize = 20, Color = Color.Red }).ID);

		world.Entity(_h.Spawn(new Camera3d(), new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = _h.Target } })).Set(new Bloom()).Set(new Fxaa());
		world.Entity(_h.Camera).Set(new Fxaa());
		world.Entity().Set(Transform.FromXYZ(0, 0, -5)).Set(Visibility.Inherited).Set(new Aabb { HalfExtents = Vector3.One });

		Node(0, 0, 60, 20).Set(new UiGradient([new Gradient { Stops = [(0, Red), (1, UiColor.Transparent)] }]))
			.Set(new Text("some text that wraps")).Set(new TextFont { Size = 10 });
		_h.App.AddPlugin(new UiMaterialPlugin<Tinted> { FragmentShader = _h.App.GetResource<Assets<Shader>>().Add(new Shader { Source = Tinted.Shader }) });
		for (var i = 0; i < 2; i++)
			Node(90, i * 5, 10, 5).Set(new MaterialNode<Tinted> { Material = _h.App.GetResource<Assets<Tinted>>().Add(new() { Color = new(1, 0, i, 1) }) });
		// Lays out anew in every frame.
		var grows = Node(60, 0, 30, 20).Set(new Text("a word and another one")).Set(new TextFont { Size = 10 });
		var scroll = Node(0, 40, 40, 30).Set(new ScrollPosition());
		scroll.Get<UiNode>().Overflow = Overflow.Scroll;
		for (var i = 0; i < 5; i++)
			Child(scroll, 30, 20, i % 2 == 0 ? Green : Blue);
		var field = Box(0, 80, 60, 20, Blue).Set(new Text("a field")).Set(new TextFont { Size = 14 }).Set(new TextInput()).Set(new EditableText()).Set(new Interaction()).ID;
		_h.App.GetResource<InputFocus>().Entity = field;

		void Frame()
		{
			scroll.Get<ScrollPosition>().OffsetY = (scroll.Get<ScrollPosition>().OffsetY + 1) % 50;
			grows.Get<UiNode>().Width = Val.Px(30 + scroll.Get<ScrollPosition>().OffsetY % 10);
			grows.SetChanged<UiNode>();
			_h.App.Update();
		}

		Frames(3);
		var editor = _h.App.GetResource<ActiveTextEdit>();
		(editor.State.SelectStart, editor.State.SelectEnd, editor.State.Cursor) = (1, 4, 4);
		for (var i = 0; i < 60; i++)
			Frame();
		Assert.True(_h.App.GetResource<SelfEditOverlay>() is { Active: true, SelOn: true });
		Assert.True(_h.Render.App.GetResource<RenderPhases>()[0].Transparent.Count > 500);

		var before = GC.GetAllocatedBytesForCurrentThread();
		for (var i = 0; i < 100; i++)
			Frame();
		var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.Equal(0, bytes);
		// Laid out in the last of them, so in each.
		Assert.Equal(grows.Get<UiNode>().Width.Value, grows.Get<ComputedNode>().Size.X);
		Assert.Empty(_h.Errors);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void WarmFrameWith3dAllocatesNothing(bool isOnGpu) => WarmWholeSceneAllocatesNothing(hasEffects: false, isOnGpu);

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void WarmFrameWithEffectsAllocatesNothing(bool isOnGpu) => WarmWholeSceneAllocatesNothing(hasEffects: true, isOnGpu);

	private void WarmWholeSceneAllocatesNothing(bool hasEffects, bool isOnGpu)
	{
		_h = WholeScene.Create(hasEffects: hasEffects);
		_h.CullsOnGpu(isOnGpu);
		var frame = 0;
		_h.App.AddSystem((Query<Data<Transform>> moving) =>
		{
			// Cameras and lights too, so that cascades and what is in view change.
			var step = frame++ % 40 < 20 ? 0.02f : -0.02f;
			foreach (var (_, transform) in moving)
				transform.Ref.Translation.X += step;
		}).InStage(Stage.Update).Build();
		// By more than the sky takes to be filtered anew.
		_h.App.AddSystem((Query<Data<Transform>, With<DirectionalLight>> suns) =>
		{
			foreach (var (_, transform) in suns)
				transform.Ref.Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, frame % 40 < 20 ? 0.01f : -0.01f) * transform.Ref.Rotation);
		}).InStage(Stage.Update).Build();
		_h.App.AddSystem((ResMut<Assets<StandardMaterial>> materials) =>
		{
			for (var i = 0u; i < 3; i++)
				materials.Value.GetMut(new(i, 1)).PerceptualRoughness = 0.3f + frame % 40 * 0.01f;
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		var render = _h.Render.App;
		// A sun with four maps for each of three cameras, a spot light with one and a point light with six.
		Assert.Equal(3 * 4 + 1 + 6, render.GetResource<ShadowMaps>().Views.Count);
		// Groups of what is opaque: the floor, the crate, the mirrored one, the one with a clearcoat, the two with a lightmap, the stripes, the screen, the bar that bends, the face on a skeleton and the edges of the ring. The other bar, the other face and one more with a lightmap blend, and so do two groups of gizmos; with effects the sky of the air and a decal are there too.
		// Of what goes by its distance a crate, the ball that takes its place, a bar and one with a lightmap, and one that blends.
		// And when the GPU culls, the green one behind the camera, of which it draws nothing.
		Assert.Equal((isOnGpu ? 16 : 15, 1, hasEffects ? 11 : 9), (render.GetResource<RenderPhases>()[1].Opaque.Count, render.GetResource<RenderPhases>()[1].AlphaMask.Count, render.GetResource<RenderPhases>()[1].Transparent.Count));

		var drawn = render.GetResource<EnvironmentMaps>().Filtered;
		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
		Assert.Empty(_h.Errors);
		Assert.Equal(hasEffects, render.GetResource<EnvironmentMaps>().Filtered >= drawn + 150);
		Assert.Equal((isOnGpu, isOnGpu), (render.GetResource<Mesh3dDrawer<StandardMaterial>>().IsOnGpu, render.GetResource<BentMeshes<StandardMaterial>>().Drawer.IsOnGpu));
		// The bloom of the last camera, and the texture that FXAA reads for the one with the sky.
		var smoothed = render.GetResource<CameraTextures>().Get(render.GetResource<ExtractedViews>().Views[1]).HasFinished;
		var prepasses = render.GetResource<Prepasses>();
		Assert.Equal((hasEffects, hasEffects, hasEffects, hasEffects), (render.GetResource<BloomRender>().GlowOf(3).View.IsNotNull, smoothed, prepasses[1].Exists, prepasses[2] is { HasTaa: true, Occlusion: not null, MotionBlur: not null, DepthOfField: not null }));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void ThousandMovingMeshesAllocateNothing(bool isOnGpu)
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), executor: new ThreadedSystemExecutor(4));
		_h.CullsOnGpu(isOnGpu);
		_h.App.FewThings = 1000;
		var world = _h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 0, 40)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = _h.Target } });
		var mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		var material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new());
		for (var i = 0; i < 1000; i++)
			world.Entity().Set(Transform.FromXYZ(i % 10 - 5, i / 10 % 10 - 5, i / 100)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
		_h.App.AddSystem((Query<Data<Transform>, With<Mesh3d>> moving) =>
		{
			foreach (var (_, transform) in moving)
				transform.Ref.Translation.X += 0.001f;
		}).InStage(Stage.Update).Build();
		for (var i = 0; i < 60; i++)
			_h.App.Update();
		var table = _h.Render.App.GetResource<MeshList<StandardMaterial>>().Table;
		Assert.Equal((10, 1000, true), (_h.App.PartsFor(table.Count), table.Count, table.Before.Length >= 1000));
		// One for the mesh and the material that all of them have.
		Assert.Single(_h.Render.App.GetResource<RenderPhases>()[0].Opaque);

		Assert.Equal(0, WorkerBytes.OfWarmFrames(_h.App));
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void FadingCharactersAllocateNothing()
	{
		const int characters = 100, targets = 20;
		using var executor = new ThreadedSystemExecutor(4);
		var app = new App(new World(), executor) { FewThings = 1000 };
		app.AddPlugin(new AnimatedComponentPlugin<Lamp>());
		AnimatedField<Lamp, Color> color = new((ref Lamp lamp) => ref lamp.Color);
		AnimatedField<Lamp, float> size = new(lamp => lamp.Size, (ref Lamp lamp, float value) => lamp.Size = (int)value);
		var world = app.GetWorld();
		var ids = Enumerable.Range(0, targets).Select(i => AnimationTargetId.FromNames($"bone {i}")).ToArray();
		Handle<AnimationClip> Clip(float x)
		{
			var clip = new AnimationClip();
			foreach (var id in ids)
			{
				clip.AddCurve(id, AnimationCurve.Translation([0, 1], [Vector3.Zero, new(x, 0, 0)]));
				clip.AddCurve(id, AnimationCurve.Rotation([0, 1], [Quaternion.Identity, new(0, x, 0, 1)]));
				clip.AddCurve(id, AnimationCurve.Weights([0, 1], [.. new float[70], .. Enumerable.Repeat(x, 70)], 70));
				clip.AddCurve(id, AnimationCurve.Field(color, [0, 1], [Color.Red, Color.Blue with { G = x }]).Eased(EaseFunction.ElasticIn));
				clip.AddCurve(id, AnimationCurve.Field(size, [0, 1], [0, 10 * x]));
			}
			return app.GetResource<Assets<AnimationClip>>().Add(clip);
		}
		var tree = new AnimationGraph();
		var both = tree.AddAdditiveBlend(1, tree.Root);
		var moves = tree.AddBlend(1, both);
		AnimationNodeIndex[] nodes = [tree.AddClip(Clip(1), 1, moves), tree.AddClip(Clip(2), 1, moves), tree.AddClip(Clip(3), 1, moves)];
		var breath = tree.AddClip(Clip(4), 0.5f, both);
		tree.AddTargetToMaskGroup(ids[0], 5);
		tree.SetMask(breath, 5);
		var graph = app.GetResource<Assets<AnimationGraph>>().Add(tree);

		// One value for all, and a fade that outlasts the test.
		AnimationPlayer player = new();
		AnimationTransitions transitions = new();
		transitions.Play(ref player, nodes[0], TimeSpan.Zero).Repeat();
		transitions.Play(ref player, nodes[1], TimeSpan.FromDays(1)).Repeat();
		player.Play(breath).Repeat();
		var last = default(EntityView);
		for (var i = 0; i < characters; i++)
		{
			var character = world.Entity().Set(player).Set(transitions).Set(new AnimationGraphHandle { Graph = graph });
			foreach (var id in ids)
				last = world.Entity().Set(new Transform()).Set(id).Set(new AnimatedBy { Player = character.ID }).Set(new MorphWeights(new float[70])).Set(new Lamp());
		}
		app.GetResource<Time>().Frame = 1f / 64;
		Assert.Equal(10, app.PartsFor(characters * targets));

		Assert.Equal(0, WorkerBytes.OfWarmFrames(app));
		var before = (last.Get<Transform>().Translation.X, last.Get<MorphWeights>()[69], last.Get<Lamp>().Color);
		app.Update();
		Assert.NotEqual(before.X, last.Get<Transform>().Translation.X);
		Assert.NotEqual(before.Item2, last.Get<MorphWeights>()[69]);
		Assert.NotEqual(before.Color, last.Get<Lamp>().Color);

		// Nor when what plays is started anew in each frame, and fades there and back.
		var frame = 0;
		app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>> characters) =>
		{
			// Halfway to the second in 32 frames, then 8 back and 8 there: neither is ever at 0, where it would be stopped.
			var node = ++frame == 1 ? 0 : frame <= 33 ? 1 : frame / 8 % 2;
			foreach (var (player, transitions) in characters)
			{
				player.Ref.Start(nodes[2]);
				transitions.Ref.Play(ref player.Ref, nodes[node], TimeSpan.FromSeconds(1)).Repeat();
			}
		}).InStage(Stage.Update).Build();
		Assert.Equal(0, WorkerBytes.OfWarmFrames(app));
		var one = world.Get<AnimationPlayer>(last.Get<AnimatedBy>().Player);
		Assert.All(nodes[..2], node => Assert.InRange(one.Animation(node)!.Weight, 0.3f, 0.7f));
	}

	private struct Lamp
	{
		public Color Color;
		public int Size;
	}

	private record struct Step(int Foot);

	/// <summary>The bytes of warm frames of 100 characters, whose clip is as long as a frame when <paramref name="isShort"/>.</summary>
	private static long BytesOfEvents(bool hasEvents, bool isShort, bool emitsItself)
	{
		const float seconds = 1f / 64;
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new AnimationPlugin());
		var clip = new AnimationClip { Duration = isShort ? seconds : 1000 };
		if (hasEvents)
		{
			clip.AddEvent(0, new Step(1));
			if (!isShort)
				clip.AddEvent(1000, new Step(2));
		}
		var graph = app.GetResource<Assets<AnimationGraph>>().Add(AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node));
		for (var i = 0; i < 100; i++)
		{
			AnimationPlayer player = new();
			player.Play(node).Repeat();
			app.GetWorld().Entity().Set(player).Set(new AnimationGraphHandle { Graph = graph });
		}
		if (emitsItself)
			app.AddSystem((Query<Data<AnimationPlayer>> players, Commands commands) =>
			{
				foreach (var (entity, _) in players)
					commands.Entity(entity.Ref).EmitTrigger(new Step(1));
			}).InStage(Stage.PostUpdate).Build();
		var (seen, frames) = (0, 0);
		app.AddObserver<On<Step>>(step => seen += step.Event.Foot);
		app.AddSystem((Res<Time> _) => { frames++; }).InStage(Stage.Update).Build();
		app.GetResource<Time>().Frame = seconds;
		var bytes = WorkerBytes.OfWarmFrames(app);
		// The long one passes that at its start only.
		Assert.Equal(isShort ? 100 * frames : 100, seen);
		return bytes;
	}

	[Fact]
	public void EventsThatAreNotPassedAllocateNothing() => Assert.Equal(0, BytesOfEvents(hasEvents: true, isShort: false, emitsItself: false));

	[Fact]
	public void EventAllocatesWhatATriggerDoes()
	{
		var bytes = BytesOfEvents(hasEvents: false, isShort: true, emitsItself: true);
		Assert.InRange(BytesOfEvents(hasEvents: true, isShort: true, emitsItself: false), 1, bytes);
	}

	private Handle<Image> Picture(byte r, byte g, byte b) => _h.Images.Add(Image.FromPixels(1, 1, [r, g, b, 255]));
}
