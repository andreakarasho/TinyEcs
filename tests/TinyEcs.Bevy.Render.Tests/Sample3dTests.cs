using System.Diagnostics;
using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcsRender;
using TinyEcsRender3d;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The arguments of the 3D sample, and the effects that it turns on and off.</summary>
public class Sample3dTests
{
	[Fact]
	public void EffectsOfTheArguments()
	{
		static Effects? Of(params string[] args) => Options.Parse(args, out _)?.Effects;
		const Effects Scene = Effects.Sky | Effects.Light | Effects.Fog | Effects.Bloom | Effects.Fxaa;
		Assert.Equal((Scene, Effects.None), (Of(), Of("--stress", "10")));
		Assert.Equal(Effects.All, Enum.GetValues<Effects>().Where(effect => effect != Effects.All).Aggregate((all, one) => all | one));
		Assert.Equal(Effects.Ssr | Effects.Grading | Effects.AutoExposure, Of("--effects", "ssr,grading,auto-exposure"));
		Assert.Equal(Effects.Ssao | Effects.Taa | Effects.MotionBlur | Effects.Dof, Of("--effects", "ssao,taa,motion-blur,dof"));
		Assert.Equal(Effects.Sky | Effects.Fxaa, Of("--effects", "sky,fxaa"));
		Assert.Equal(Effects.Air | Effects.Shafts | Effects.Rect | Effects.Probes, Of("--effects", "air,shafts,rect,probes"));
		Assert.Equal((Effects.All, Effects.None), (Of("--stress", "10", "--effects", "all"), Of("--effects", "none")));
		Assert.Equal((Scene, Effects.Sky | Effects.Light), (Of("--sky", "a.hdr"), Of("--stress", "10", "--sky", "a.hdr")));
		Assert.Equal(Effects.Light | Effects.Bloom, Of("--sky", "a.hdr", "--effects", "light,bloom"));
		foreach (var hidden in new[] { "none", "fog,bloom,fxaa" })
		{
			Assert.Null(Options.Parse(["--effects", hidden, "--sky", "a.hdr"], out var message));
			Assert.Equal("--sky needs sky or light in --effects", message);
		}
		foreach (var wrong in new[] { "", "sun", "sky,sun", "3", "sky,4", "-1", "-", "motion blur" })
		{
			Assert.Null(Options.Parse(["--effects", wrong], out var message));
			Assert.Contains("bloom", message);
		}
	}

	[Fact]
	public void SunOfTheArguments()
	{
		Assert.Equal((null, 2.5f), (Options.Parse([], out _)!.Value.Sun, Options.Parse(["--sun", "2.5"], out _)!.Value.Sun));
		foreach (var wrong in new[] { "", "-1", "91", "x" })
			Assert.Null(Options.Parse(["--sun", wrong], out _));
		Assert.Null(Options.Parse(["--stress", "1", "--sun", "2"], out var message));
		Assert.Equal("--stress has a --sun of its own", message);
	}

	// Their keys, what is seen of each in the scene, and how bright the sun is.
	[Fact]
	public void LightsOfTheSceneComeAndGo()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var (world, keyboard) = (h.App.GetWorld(), new KeyboardInput());
		h.App.AddResource(keyboard);
		h.App.AddPlugin(new AnimationPlugin()).AddPlugin(new EffectsPlugin { On = Effects.Sky | Effects.Light, Visibility = 80 }).AddPlugin(new EffectKeysPlugin())
			.AddPlugin(new ScenePlugin { Target = new() { Image = h.Target }, Sun = 45 });
		h.Frame();
		foreach (var (key, effect, count) in new[] { (KeyCode.D0, Effects.Air, 0), (KeyCode.T, Effects.Shafts, 14), (KeyCode.R, Effects.Rect, 2), (KeyCode.P, Effects.Probes, 2) })
		{
			Assert.Equal((Effects.None, 0, 2000), State());
			Press(key);
			Assert.Equal((effect, count, effect == Effects.Air ? 8000 : 2000), State());
			Press(key);
		}
		Assert.Equal((Effects.None, 0, 2000), State());
		Assert.Empty(h.Errors);

		(Effects On, int Seen, int Lux) State()
		{
			var (on, seen, lux) = (Effects.None, 0, 0f);
			foreach (var (camera, _) in world.Query<Data<FreeCamera>>())
			{
				var it = world.Entity(camera.Ref);
				on |= it.Has<AtmosphereSettings>() && it.Has<AtmosphereEnvironmentMapLight>() && !it.Has<Skybox>() && !it.Has<GeneratedEnvironmentMapLight>() ? Effects.Air : 0;
				on |= it.Has<VolumetricFog>() ? Effects.Shafts : 0;
			}
			foreach (var (_, of, visible) in world.Query<Data<OfEffect, InheritedVisibility>>())
			{
				seen += visible.Ref.Value ? 1 : 0;
				on |= visible.Ref.Value ? of.Ref.Effect : 0;
			}
			foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
				lux = sun.Ref.Illuminance;
			return (on, seen, (int)MathF.Round(lux));
		}
		void Press(KeyCode key)
		{
			keyboard.SetSnapshot([key]);
			keyboard.Update(0);
			h.Frame();
			keyboard.SetSnapshot([]);
			keyboard.Update(0);
		}
	}

	[Fact]
	public void WhatIsUnderTheMouseLightsUp()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var world = h.App.GetWorld();
		h.App.AddPlugin(new AnimationPlugin()).AddPlugin(new ScenePlugin()).AddPlugin(new HighlightPlugin());
		world.Entity().Set(new Windowing.Window { LogicalSize = new(1280, 720) }).Set(new Windowing.PrimaryWindow());

		// The white ball in the middle, then the floor in front of it.
		Vector3 ball = new(0, 0.6f, 0.6f);
		var glow = new List<Vector3>();
		foreach (var y in new[] { 10, 393, 700 })
		{
			h.App.GetResource<MouseInput>().SetSnapshot(new(640, y), MouseButtons.None);
			h.App.GetResource<MouseInput>().Update(0);
			h.Frame();
			h.Frame();
			foreach (var (at, mesh) in world.Query<Data<Transform, MeshMaterial3d<StandardMaterial>>>())
			{
				if (at.Ref.Translation == ball && h.App.GetResource<Assets<StandardMaterial>>().TryGet(mesh.Ref.Material, out var material))
					glow.Add(material.Emissive);
			}
		}
		Assert.Equal([Vector3.Zero, new(0.15f), Vector3.Zero], glow);
		Assert.Empty(h.App.GetResource<HoverMap>().Hovered.ToArray());
	}

	[Fact]
	public void SizeAndSkyOfTheArguments()
	{
		var options = Options.Parse(["--size", "1920x1080", "--sky", "a.hdr"], out _)!.Value;
		Assert.Equal((new(1920, 1080), "a.hdr"), (options.Size, options.Sky));
		Assert.Equal(new(1280, 720), Options.Parse([], out _)!.Value.Size);
		Assert.False(options.Gizmos);
		Assert.Equal((true, 3), Options.Parse(["--gizmos", "--frames", "3"], out _) is { } some ? (some.Gizmos, some.Frames) : default);
		Assert.Equal((true, true), Options.Parse(["--city", "--stress", "3", "--occlusion"], out _) is { } houses ? (houses.City, houses.Effects == Effects.Occlusion) : default);
		Assert.Null(Options.Parse(["--city"], out _));
		Assert.Null(Options.Parse(["--occlusion"], out _));
		foreach (var wrong in new[] { "", "1920", "0x5", "5x-1", "5x5x5", "x" })
			Assert.Null(Options.Parse(["--size", wrong], out _));
		Assert.Null(Options.Parse(["--sky"], out _));
	}

	[Fact]
	public void LightsOfTheArguments()
	{
		static (int, float, bool) Of(params string[] args)
		{
			var options = Options.Parse(args, out _)!.Value;
			return (options.Lights, options.Range, options.Still);
		}
		Assert.Equal((16, 20f, false), Of("--stress", "1000"));
		Assert.Equal((1000, 5f, true), Of("--stress", "1000", "--lights", "1000", "--range", "5", "--still"));
		Assert.Equal((1000, 5f, true), Of("--still", "--lights", "1000", "--range", "5", "--stress", "1000"));
		Assert.Equal(0, Of("--stress", "1000", "--lights", "0").Item1);
	}

	[Fact]
	public void WrongLightsOfTheArguments()
	{
		foreach (var (option, value) in new[] { ("--lights", "-1"), ("--lights", "x"), ("--range", "0"), ("--range", "nan") })
		{
			Assert.Null(Options.Parse(["--stress", "10", option, value], out var message));
			Assert.StartsWith($"{option} needs ", message);
		}
		foreach (var args in new string[][] { ["--lights", "1"], ["--range", "1"], ["--still"] })
		{
			Assert.Null(Options.Parse(args, out var message));
			Assert.Equal($"{args[0]} needs --stress", message);
		}
	}

	[Theory]
	[InlineData(16, 20, 5, 2_000_000)]
	[InlineData(3, 20, 5, 2_000_000)]
	[InlineData(64, 5, 2.5, 500_000)]
	[InlineData(0, 20, 5, 0)]
	public void LampsOfTheStressMode(int lights, float range, float height, float intensity)
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new CubeStress { Count = 4, Target = new() { Image = h.Target }, Lights = lights, Range = range, Still = true });
		h.Frame();
		h.Frame();

		var places = new List<Vector3>();
		foreach (var (light, transform) in h.App.GetWorld().Query<Data<PointLight, Transform>>())
		{
			Assert.Equal((range, intensity), (light.Ref.Range, light.Ref.Intensity));
			places.Add(transform.Ref.Translation);
		}
		// A square grid over the field of 100 metres.
		var side = (int)MathF.Ceiling(MathF.Sqrt(lights));
		Assert.Equal(Enumerable.Range(0, lights).Select(i => new Vector3((i % side + 0.5f) * 100 / side - 50, height, (i / side + 0.5f) * 100 / side - 50)).OrderBy(p => (p.Z, p.X)),
			places.OrderBy(p => (p.Z, p.X)));
		foreach (var (_, transform) in h.App.GetWorld().Query<Data<Transform>, With<Mesh3d>>())
			Assert.Equal(Quaternion.Identity, transform.Ref.Rotation);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void CharactersOfTheArguments()
	{
		Assert.Equal(0, Options.Parse(["--stress", "10"], out _)!.Value.Characters);
		Assert.Equal(1000, Options.Parse(["--stress", "10", "--characters", "1000"], out _)!.Value.Characters);
		foreach (var value in new[] { "0", "x" })
		{
			Assert.Null(Options.Parse(["--stress", "10", "--characters", value], out var message));
			Assert.Equal($"--characters needs a whole number above 0, not '{value}'", message);
		}
		Assert.Null(Options.Parse(["--characters", "1000"], out var alone));
		Assert.Equal("--characters needs --stress", alone);
	}

	[Fact]
	public void FacesOfTheArguments()
	{
		Assert.False(Options.Parse(["--stress", "10", "--characters", "7"], out _)!.Value.Faces);
		var options = Options.Parse(["--faces", "--stress", "10", "--characters", "7"], out _)!.Value;
		Assert.Equal((true, 7), (options.Faces, options.Characters));
		foreach (var args in new string[][] { ["--faces"], ["--stress", "10", "--faces"] })
		{
			Assert.Null(Options.Parse(args, out var message));
			Assert.Equal("--faces needs --characters", message);
		}
	}

	private static RenderHarness Animated(Action<App> scene) => new(camera: false, plugins: app => scene(app.AddPlugin(new PbrPlugin()).AddPlugin(new AnimationPlugin())), device: new BlankDevice());

	private static void Frame(RenderHarness h, float seconds)
	{
		h.App.GetResource<Time>().Frame = seconds;
		h.Frame();
		Assert.Empty(h.Errors);
	}

	private static Mesh MeshOf(RenderHarness h, ulong entity)
	{
		Assert.True(h.App.GetResource<Assets<Mesh>>().TryGet(h.Get<Mesh3d>(entity).Mesh, out var mesh));
		return mesh;
	}

	/// <summary>Its mesh with the expression that it has, by the formula, before joints bend it.</summary>
	private static Mesh MovedOf(RenderHarness h, ulong entity)
		=> h.App.GetWorld().Has<MeshMorphWeights>(entity) ? MorphMath.Moved(MeshOf(h, entity), h.Get<MorphWeights>(entity).Weights) : MeshOf(h, entity);

	/// <summary>Where the vertices of what is bent are, by the formula.</summary>
	private static Vector3[] BentOf(RenderHarness h, ulong entity)
	{
		var skin = h.Get<SkinnedMesh>(entity);
		return SkinMath.Bend(MovedOf(h, entity), skin, [.. skin.Joints.Select(joint => h.Get<GlobalTransform>(joint).Value)]);
	}

	/// <summary>The numbers of the vertices that a target moves.</summary>
	private static int[] MovedBy(Mesh mesh, string target)
	{
		var moves = Assert.Single(mesh.MorphTargets ?? [], one => one.Name == target).Positions!;
		return [.. Enumerable.Range(0, moves.Length).Where(i => moves[i] != default)];
	}

	private static List<ulong> BentIn(RenderHarness h)
	{
		List<ulong> found = [];
		foreach (var (entity, _) in h.App.GetWorld().Query<Data<SkinnedMesh>>())
			found.Add(entity.Ref);
		return found;
	}

	/// <summary>The joint at the end of these names.</summary>
	private static Matrix4x4 JointOf(RenderHarness h, params string[] path)
	{
		var id = AnimationTargetId.FromNames(path);
		foreach (var (own, place) in h.App.GetWorld().Query<Data<AnimationTargetId, GlobalTransform>>())
			if (own.Ref == id)
				return place.Ref.Value;
		throw new InvalidOperationException(path[^1]);
	}

	// A whole round, and what comes after it.
	[Fact]
	public void FigureWalksOnTheFloorAndWaves()
	{
		using var h = Animated(app => app.AddPlugin(new CharacterPlugin()));
		Frame(h, 0);
		Frame(h, 0);
		var body = Assert.Single(BentIn(h));
		Assert.InRange(h.Get<SkinnedMesh>(body).Joints.Length, 2, 24);
		var root = Assert.Single(PlayersOf(h));
		var figure = h.App.GetResource<Character>();

		var (walked, waved, faded, both, way, stands) = (0, 0, 0, 0, 0f, false);
		var last = h.Get<Transform>(root);
		var before = BentOf(h, body);
		for (var i = 0; i < 60 * 12; i++)
		{
			Frame(h, 1 / 60f);
			var player = h.Get<AnimationPlayer>(root);
			var (walks, waves) = (player.IsPlaying(figure.Walk), player.IsPlaying(figure.Wave));
			(walked, waved, faded) = (walked + (walks && !waves ? 1 : 0), waved + (waves && !walks ? 1 : 0), faded + (walks && waves ? 1 : 0));

			// Each vertex is in the box that is culled, and the lowest one is on the floor.
			var bent = BentOf(h, body);
			Assert.InRange(bent.Zip(before, Vector3.Distance).Max(), 0, 0.12f);
			before = bent;
			var box = h.Get<Aabb>(body);
			Assert.True(Matrix4x4.Invert(h.Get<GlobalTransform>(body).Value, out var toBody));
			foreach (var vertex in bent)
			{
				var outside = Vector3.Abs(Vector3.Transform(vertex, toBody) - box.Center) - box.HalfExtents;
				Assert.True(MathF.Max(outside.X, MathF.Max(outside.Y, outside.Z)) < 1e-4f, $"frame {i}: {vertex} is {outside} out of its box");
			}
			// Halfway from one pose to another the feet are where neither has them.
			Assert.InRange(bent.Min(vertex => vertex.Y), walks && waves ? -0.04f : -0.001f, 0.001f);
			Assert.True(player.IsPlaying(figure.Breathe));
			var hand = JointOf(h, "Hips", "Belly", "Chest", "Right shoulder", "Right arm", "Right forearm", "Right hand");
			if (player.Animation(figure.Walk)?.Weight == 1 && hand.Translation.Y > JointOf(h, "Hips", "Belly", "Chest", "Neck", "Head").Translation.Y)
				both++;
			// A sum that grows without end becomes too coarse for a step.
			Assert.InRange(h.Get<Walker>(root).Turned, 0, MathF.Tau);
			// It goes where it looks.
			var now = h.Get<Transform>(root);
			var step = now.Translation - last.Translation;
			way += step.Length();
			if (step.Length() > 1e-4f)
				Assert.InRange(Vector3.Dot(Vector3.Normalize(step), Vector3.Transform(Vector3.UnitZ, now.Rotation)), 0.99f, 1.001f);
			if (stands && waves)
				Assert.Equal(last, now);
			(last, stands) = (now, waves && !walks);
		}
		Assert.True(walked > 300 && waved > 100 && faded > 30, $"{walked} frames walked, {waved} waved, {faded} of both");
		Assert.True(both > 60, $"{both} frames in which it walks and waves");
		Assert.InRange(way, 6, 12);
	}

	[Fact]
	public void FigureBlinks()
	{
		using var h = Animated(app => app.AddPlugin(new CharacterPlugin()));
		Frame(h, 0);
		var body = Assert.Single(BentIn(h));
		var mesh = MeshOf(h, body);
		var eyes = MovedBy(mesh, "blink").GroupBy(i => mesh.Positions[i].X > 0).Select(eye => eye.ToArray()).ToArray();
		Assert.Equal(2, eyes.Length);
		// Of each eye, how high it is, as a part of what it is at rest.
		float[] Open()
		{
			var now = MovedOf(h, body).Positions;
			return [.. eyes.Select(eye => (eye.Max(i => now[i].Y) - eye.Min(i => now[i].Y)) / (eye.Max(i => mesh.Positions[i].Y) - eye.Min(i => mesh.Positions[i].Y)))];
		}
		var (blinks, frames, least, longest) = (0, 0, 1f, 0);
		for (var i = 0; i < 60 * 20; i++)
		{
			Frame(h, 1 / 60f);
			var open = Open();
			Assert.Equal(open[0], open[1], 1e-3f);
			if (open[0] < 0.999f)
			{
				(frames, least) = (frames + 1, MathF.Min(least, open[0]));
				longest = Math.Max(longest, frames);
			}
			else if (frames > 0)
			{
				// It was closed.
				Assert.InRange(least, 0, 0.3f);
				(blinks, frames, least) = (blinks + 1, 0, 1);
			}
		}
		Assert.InRange(blinks, 3, 20);
		Assert.InRange(longest / 60f, 0, 0.4f);
	}

	[Fact]
	public void FigureSmilesWhileItWaves()
	{
		using var h = Animated(app => app.AddPlugin(new CharacterPlugin()));
		Frame(h, 0);
		var (body, root, figure) = (Assert.Single(BentIn(h)), Assert.Single(PlayersOf(h)), h.App.GetResource<Character>());
		var mesh = MeshOf(h, body);
		var mouth = MovedBy(mesh, "smile").OrderBy(i => mesh.Positions[i].X).ToArray();
		int[] corners = [mouth[0], mouth[^1]];
		Assert.True(mesh.Positions[corners[0]].X < 0 && mesh.Positions[corners[1]].X > 0);
		Vector3[] Corners()
		{
			var now = MovedOf(h, body).Positions;
			return [.. corners.Select(i => now[i])];
		}
		var (before, walks, waves, both) = (Corners(), 0, 0, 0);
		for (var i = 0; i < 60 * 12; i++)
		{
			Frame(h, 1 / 60f);
			var now = Corners();
			Assert.InRange(now.Zip(before, Vector3.Distance).Max(), 0, 0.004f);
			before = now;
			var player = h.Get<AnimationPlayer>(root);
			var higher = now.Zip(corners, (at, corner) => at.Y - mesh.Positions[corner].Y).ToArray();
			var (walk, wave, arm) = (player.Animation(figure.Walk)?.Weight ?? 0, player.Animation(figure.Wave)?.Weight ?? 0, player.Animation(figure.WaveArm)?.Weight ?? 0);
			if (walk == 1 && arm == 0)
			{
				walks++;
				Assert.All(higher, by => Assert.Equal(0, by, 1e-5f));
			}
			// It stands and waves, or waves with one arm while it walks.
			else if (wave == 1 || arm > 50)
			{
				(waves, both) = (waves + (wave == 1 ? 1 : 0), both + (arm > 50 ? 1 : 0));
				Assert.All(higher, by => Assert.InRange(by, 0.005f, 0.02f));
			}
		}
		Assert.True(walks > 60 && waves > 60 && both > 60, $"{walks} frames walked, {waves} waved, {both} of both");
	}

	private static List<ulong> PlayersOf(RenderHarness h)
	{
		List<ulong> found = [];
		foreach (var (entity, _) in h.App.GetWorld().Query<Data<AnimationPlayer>>())
			found.Add(entity.Ref);
		return found;
	}

	/// <summary>A figure that stays where it is and plays one animation.</summary>
	private static RenderHarness Playing(Func<Character, AnimationNodeIndex> node) => Animated(app =>
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var figure = new Character(meshes.Value, materials.Value, clips.Value, graphs.Value);
			var player = new AnimationPlayer();
			player.Play(node(figure)).Repeat();
			figure.Spawn(commands).Insert(player);
		}).InStage(Stage.Startup).Build());

	[Fact]
	public void FigureBreathes()
	{
		using var h = Playing(figure => figure.Breathe);
		Frame(h, 0);
		var body = Assert.Single(BentIn(h));
		Quaternion Chest() => Quaternion.CreateFromRotationMatrix(JointOf(h, "Hips", "Belly", "Chest"));
		var (first, most) = (Chest(), 0f);
		for (var i = 0; i < 60 * 4; i++)
		{
			Frame(h, 1 / 60f);
			most = MathF.Max(most, 2 * MathF.Acos(MathF.Min(MathF.Abs(Quaternion.Dot(first, Chest())), 1)));
			Assert.InRange(BentOf(h, body).Min(vertex => vertex.Y), -0.001f, 0.001f);
		}
		Assert.InRange(most, 0.01f, 0.1f);
	}

	// While it walks, then waves, and walks again.
	[Fact]
	public void FootprintsAreWhereTheFeetAre()
	{
		using var h = Animated(app => app.AddPlugin(new CharacterPlugin()));
		Frame(h, 0);
		var (body, root) = (Assert.Single(BentIn(h)), Assert.Single(PlayersOf(h)));
		var prints = new Dictionary<ulong, (int Born, Vector3 Scale)>();
		for (var i = 1; i <= 60 * 14; i++)
		{
			Frame(h, 1 / 60f);
			// A round of the walk takes a second, and it does not stop in the first six.
			if (i == 60 * 6)
				Assert.Equal(2 * 6, prints.Count);
			foreach (var (entity, place, _) in h.App.GetWorld().Query<Data<Transform, Footprint>>())
			{
				var at = place.Ref;
				if (!prints.TryAdd(entity.Ref, (i, at.Scale)))
				{
					var (born, scale) = prints[entity.Ref];
					Assert.InRange(i - born, 0, 60 * 5);
					Assert.True(at.Scale.X < scale.X && at.Scale.Z < scale.Z, $"frame {i}: {scale}, then {at.Scale}");
					prints[entity.Ref] = (born, at.Scale);
					continue;
				}
				// The middle of a sole is 0.0675 in front of its ankle. That holds while it fades too, when no foot may be on the floor.
				var fromAnkle = new[] { "Left", "Right" }.Min(side =>
				{
					var ankle = JointOf(h, "Hips", $"{side} thigh", $"{side} shin", $"{side} foot").Translation;
					return Vector2.Distance(new(ankle.X, ankle.Z), new(at.Translation.X, at.Translation.Z));
				});
				Assert.InRange(fromAnkle, 0, 0.09f);
				if (i > 60 * 6)
					continue;
				// Of the feet the one that lies flat, not that on its toes: what is on the floor of it is as long as a sole.
				Assert.True(Matrix4x4.Invert(h.Get<GlobalTransform>(root).Value, out var toFigure));
				var soles = BentOf(h, body).Where(vertex => vertex.Y < 0.005f).Select(vertex => Vector3.Transform(vertex, toFigure)).GroupBy(vertex => vertex.X > 0)
					.Where(sole => sole.Max(vertex => vertex.Z) - sole.Min(vertex => vertex.Z) > 0.2f);
				var stands = Assert.Single(soles);
				// The left one first.
				Assert.Equal(prints.Count % 2 == 1, stands.Key);
				float Middle(Func<Vector3, float> of) => (stands.Min(of) + stands.Max(of)) / 2;
				var print = Vector3.Transform(at.Translation, toFigure);
				// Above the floor, or it would not be seen.
				Assert.InRange(print.Y, 0.0001f, 0.05f);
				Assert.InRange(Vector3.Distance(print, new(Middle(vertex => vertex.X), print.Y, Middle(vertex => vertex.Z))), 0, 0.05f);
				// It is seen, and lies as the sole does, which is longer than it is wide.
				Assert.True(h.App.GetResource<Assets<Mesh>>().TryGet(h.Get<Mesh3d>(entity.Ref).Mesh, out var mesh));
				Assert.True(h.App.GetResource<Assets<StandardMaterial>>().TryGet(h.Get<MeshMaterial3d<StandardMaterial>>(entity.Ref).Material, out _));
				Assert.InRange(mesh.Positions.Max(vertex => vertex.Z) - mesh.Positions.Min(vertex => vertex.Z), 0.2f, 0.3f);
				Vector3 End(float z) => stands.Where(vertex => MathF.Abs(vertex.Z - z) < 0.01f).Aggregate((a, b) => a + b) / stands.Count(vertex => MathF.Abs(vertex.Z - z) < 0.01f);
				var along = End(stands.Max(vertex => vertex.Z)) - End(stands.Min(vertex => vertex.Z));
				var ahead = Vector3.TransformNormal(Vector3.Transform(Vector3.UnitZ, at.Rotation), toFigure);
				Assert.InRange(MathF.Atan2(ahead.X, ahead.Z) - MathF.Atan2(along.X, along.Z), -0.1f, 0.1f);
			}
		}
		Assert.True(prints.Count > 14, $"{prints.Count}");
	}

	// The foot that carries stays where it is while the figure walks by.
	[Fact]
	public void FeetDoNotSlide()
	{
		using var h = Playing(figure => figure.Walk);
		Frame(h, 0);
		var body = Assert.Single(BentIn(h));
		var before = BentOf(h, body);
		const float Step = 1 / 64f;
		var steps = 0;
		for (var i = 0; i < 64; i++)
		{
			Frame(h, Step);
			var now = BentOf(h, body);
			// What stays on the floor goes backwards as fast as the figure walks forwards, 16 mm in a step, but for 3.1 mm at most: as the heel lands
			// the foot turns about its ball, which is 0.03 above the sole and 0.18 in front of the heel, by up to 0.059 in a step while it is still tipped by 0.125. That is 0.059 * (0.03 + 0.18 * 0.125).
			for (var vertex = 0; vertex < now.Length; vertex++)
			{
				if (before[vertex].Y > 0.001f || now[vertex].Y > 0.001f)
					continue;
				steps++;
				Assert.InRange(now[vertex].Z - before[vertex].Z + Character.Speed * Step, -0.004f, 0.004f);
			}
			before = now;
		}
		Assert.True(steps > 200, $"{steps}");
	}

	// A bar of two joints that lie where they bend it to be 4 high, not 2 as it is without them. It has 2 animations, or none.
	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void ModelIsAsLargeAsItIsBentAndPlaysItsAnimations(bool isAnimated, bool hasKeys)
	{
		using var file = new GltfBuilder();
		var bar = SkinScene.Bar();
		file.Mesh($"\"POSITION\":{file.Floats(bar.Positions)},\"JOINTS_0\":{file.Accessor(bar.Joints!, GltfBuilder.UShort, "VEC4", bar.Joints!.Length)},\"WEIGHTS_0\":{file.Floats(bar.JointWeights!)}",
			$",\"indices\":{file.Indices([.. bar.Indices!.Select(i => (ushort)i)])}");
		file.Nodes.Add("""{"name":"Hips","children":[1]}""");
		file.Nodes.Add("""{"name":"Spine","translation":[0,3,0]}""");
		file.Nodes.Add("""{"translation":[70,0,0],"mesh":0,"skin":0}""");
		file.Skins.Add($$"""{"joints":[0,1],"inverseBindMatrices":{{file.Floats(Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0))}}}""");
		if (isAnimated)
			foreach (var (name, x) in new[] { ("Left", 4), ("Right", 8) })
				file.Animations.Add($$"""
					{"name":"{{name}}","samplers":[{"input":{{file.Floats(0f, 1f)}},"output":{{file.Floats<Vector3>(new(x, 0, 0), new(x, 0, 0))}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"translation"} }]}
					""");

		using var h = Animated(_ => { });
		var keyboard = new KeyboardInput();
		h.App.AddResource(keyboard);
		Assert.True(Model.TryAdd(h.App, file.WriteGlb(), hasKeys));
		Frame(h, 0);
		var body = Assert.Single(BentIn(h));
		Assert.Equal(isAnimated, h.App.HasResource<ModelAnimation>());

		// 4 high is made 2, and it stands at 0, 0, 2.
		var bent = BentOf(h, body);
		Assert.Equal((0f, 2f), (bent.Min(vertex => vertex.Y), bent.Max(vertex => vertex.Y)));
		Assert.Equal(2, bent.Average(vertex => vertex.Z), 1e-4f);
		float Middle() => BentOf(h, body).Average(vertex => vertex.X);
		Assert.Equal(isAnimated ? 2 : 0, Middle(), 1e-4f);
		if (!isAnimated)
			return;

		Assert.Equal("1 of 2, Left", h.App.GetResource<ModelAnimation>().Name);
		void Press()
		{
			keyboard.SetSnapshot([KeyCode.N]);
			keyboard.Update(0);
			Frame(h, 0.15f);
			keyboard.SetSnapshot([]);
			keyboard.Update(0);
		}
		Press();
		Assert.Equal(hasKeys ? "2 of 2, Right" : "1 of 2, Left", h.App.GetResource<ModelAnimation>().Name);
		// Halfway through the 0.3 seconds, and at their end.
		Assert.Equal(hasKeys ? 3 : 2, Middle(), 1e-4f);
		Frame(h, 0.15f);
		Assert.Equal(hasKeys ? 4 : 2, Middle(), 1e-4f);
		// After the last comes the first.
		Press();
		Frame(h, 0.15f);
		Assert.Equal(("1 of 2, Left", 2f), (h.App.GetResource<ModelAnimation>().Name, MathF.Round(Middle(), 3)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void CharactersOfTheStressMode(bool still)
	{
		using var h = Animated(_ => { });
		h.App.AddPlugin(new CubeStress { Count = 4, Characters = 7, Target = new() { Image = h.Target }, Still = still });
		Frame(h, 0);
		Frame(h, 0.1f);
		var bodies = BentIn(h);
		Assert.Equal((7, still ? 0 : 7), (bodies.Count, PlayersOf(h).Count));
		Assert.Single(bodies.Select(body => h.Get<Mesh3d>(body).Mesh).Distinct());
		var before = bodies.Select(body => BentOf(h, body)).ToArray();
		// No two are at the same time of the walk: their shapes differ, wherever they stand.
		var shapes = bodies.Select((body, i) => string.Join(' ', before[i].Select(vertex => (vertex - before[i][0]).ToString("F3")))).Distinct().Count();
		Assert.Equal(still ? 1 : 7, shapes);
		Frame(h, 0.1f);
		Assert.Equal(!still, bodies.Select((body, i) => !BentOf(h, body).SequenceEqual(before[i])).All(moved => moved));
		if (still)
			Assert.Equal(before, bodies.Select(body => BentOf(h, body)));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FacesOfTheStressMode(bool still)
	{
		using var h = Animated(_ => { });
		h.App.AddPlugin(new CubeStress { Count = 4, Characters = 7, Faces = true, Target = new() { Image = h.Target }, Still = still });
		Frame(h, 0);
		Frame(h, 0.1f);
		var bodies = BentIn(h);
		Assert.Equal((7, still ? 0 : 7), (bodies.Count, PlayersOf(h).Count));
		Assert.Single(bodies.Select(body => h.Get<Mesh3d>(body).Mesh).Distinct());
		var targets = MeshOf(h, bodies[0]).MorphTargets ?? [];
		Assert.Equal(52, targets.Length);
		// Each of them can be seen.
		Assert.All(targets, target => Assert.Contains(target.Positions!, by => by.Length() > 0.001f));
		float[][] Weights() => [.. bodies.Select(body => h.Get<MorphWeights>(body).Weights.ToArray())];
		string[] Faces() => [.. Weights().Select(weights => string.Join(' ', weights))];
		// A few are on, as in a face that speaks.
		Assert.All(Weights(), weights =>
		{
			Assert.Equal(52, weights.Length);
			Assert.InRange(weights.Count(weight => weight != 0), still ? 0 : 4, still ? 0 : 6);
		});
		var before = Faces();
		// No two have the same expression at a time.
		Assert.Equal(still ? 1 : 7, before.Distinct().Count());
		Frame(h, 0.1f);
		Assert.Equal(!still, before.Zip(Faces()).All(face => face.First != face.Second));
	}

	// So that what it takes can be compared with that of a program from before there were faces.
	[Fact]
	public void NoFacesInTheStressModeUnlessAsked()
	{
		using var h = Animated(_ => { });
		h.App.AddPlugin(new CubeStress { Count = 4, Characters = 7, Target = new() { Image = h.Target } });
		Frame(h, 0);
		Assert.All(BentIn(h), body =>
		{
			Assert.Null(MeshOf(h, body).MorphTargets);
			Assert.False(h.App.GetWorld().Has<MorphWeights>(body) || h.App.GetWorld().Has<MeshMorphWeights>(body) || h.App.GetWorld().Has<AnimationTargetId>(body));
		});
	}

	[Fact]
	public void MeshesAndMaterialsOfTheArguments()
	{
		static (int, int) Of(params string[] args)
		{
			var options = Options.Parse(args, out _)!.Value;
			return (options.Meshes, options.Materials);
		}
		Assert.Equal((1, 10), Of("--stress", "1000"));
		Assert.Equal((2000, 50), Of("--stress", "20000", "--meshes", "2000", "--materials", "50"));
		foreach (var (option, value) in new[] { ("--meshes", "0"), ("--meshes", "x"), ("--materials", "0"), ("--detail", "0"), ("--detail", "101") })
		{
			Assert.Null(Options.Parse(["--stress", "10", option, value], out var message));
			Assert.StartsWith($"{option} needs ", message);
		}
		foreach (var option in new[] { "--meshes", "--materials", "--detail" })
		{
			Assert.Null(Options.Parse([option, "2"], out var message));
			Assert.Equal($"{option} needs --stress", message);
		}
	}

	[Fact]
	public void CubesOfSeveralMeshesAndMaterials()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new CubeStress { Count = 7, Meshes = 3, Materials = 5, Target = new() { Image = h.Target }, Still = true });
		h.Frame();
		h.Frame();

		var meshes = h.App.GetResource<Assets<Mesh>>();
		var cubes = new List<(Vector3 Place, Handle<Mesh> Mesh, Handle<StandardMaterial> Paint)>();
		foreach (var (transform, mesh, paint) in h.App.GetWorld().Query<Data<Transform, Mesh3d, MeshMaterial3d<StandardMaterial>>>())
			if (transform.Ref.Translation != Vector3.Zero) // Not the floor.
				cubes.Add((transform.Ref.Translation, mesh.Ref.Mesh, paint.Ref.Material));
		cubes = [.. cubes.OrderBy(c => c.Place.Z).ThenBy(c => c.Place.X)];

		// Cube i has mesh i % 3. Three columns, so the material is that of (x + 3z) % 5 = i % 5.
		Assert.Equal(7, cubes.Count);
		for (var i = 0; i < 7; i++)
			Assert.Equal((cubes[i % 3].Mesh, cubes[i % 5].Paint), (cubes[i].Mesh, cubes[i].Paint));
		Assert.Equal((3, 5), (cubes.Select(c => c.Mesh).Distinct().Count(), cubes.Select(c => c.Paint).Distinct().Count()));
		// Mesh m is m * 1e-5 higher than the first.
		float Top(int m)
		{
			Assert.True(meshes.TryGet(cubes[m].Mesh, out var mesh));
			return mesh.Positions.Max(p => p.Y);
		}
		for (var m = 1; m < 3; m++)
			Assert.Equal(m * 1e-5f / 2, Top(m) - Top(0), 1e-6f);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void StepsOfTheFrame()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new CubeStress { Count = 4, Target = new() { Image = h.Target }, Lights = 1, Range = 20, Still = true });
		var times = new FrameTimes(h.App, "4 cubes", new Vector2(64, 64));
		times.AddSteps(h.App);
		// The first 60 frames are not counted.
		for (var i = 0; i < 63; i++)
		{
			var start = Stopwatch.GetTimestamp();
			h.Frame();
			times.FrameDone(start);
			times.WaitForGpu();
		}
		var output = new StringWriter();
		times.Print(output);

		const string Ms = @" \d+[.,]\d\d";
		var steps = new[] { "update", "transforms", "visibility", "extract", "assets and views", "queue", "sort", "prepare", "record" };
		Assert.Matches($"(?m)^steps, median ms: {string.Join("; ", steps.Select(s => s + Ms))}\r?$", output.ToString());
		Assert.Matches($"(?m)^GPU after the CPU: median{Ms} ms\r?$", output.ToString());
		Assert.Contains("4 cubes, 3 frames", output.ToString());
		Assert.Empty(h.Errors);
	}

	[Theory]
	[InlineData("1x1", "0.25", "0.25x0.25")]
	[InlineData("100x3", "0.25", "25x0.75")]
	[InlineData("10000x100", "4", "40000x400")]
	[InlineData("100x4097", "4", "400x16388")]
	[InlineData("16385x100", null, "16385x100")]
	[InlineData("4x4", "0.25", null)]
	[InlineData("4096x4096", "4", null)]
	[InlineData("16384x1", null, null)]
	public void SizeTheGpuTakes(string size, string? scale, string? wrong)
	{
		var options = Options.Parse(["--size", size, "--screenshot", "a.png", .. scale is null ? (string[])[] : ["--scale", scale]], out var message);
		Assert.Equal(wrong is null, options is not null);
		Assert.Equal(wrong is null ? "" : $"--size times --scale is {wrong}: each side needs 1 to 16384 pixels", message);
	}

	[Theory]
	[InlineData(Effects.Ssao, Msaa.Off)]
	[InlineData(Effects.Taa, Msaa.Off)]
	[InlineData(Effects.Fxaa, Msaa.Off)]
	[InlineData(Effects.MotionBlur, Msaa.Sample4)]
	[InlineData(Effects.Dof, Msaa.Sample4)]
	[InlineData(Effects.Ssr, Msaa.Off)]
	[InlineData(Effects.Occlusion, Msaa.Sample4)]
	[InlineData(Effects.All, Msaa.Off)]
	public void EffectsWithAPrepass(object on, Msaa msaa)
	{
		var effects = (Effects)on;
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new EffectsPlugin { On = effects, Visibility = 80 });
		var camera = h.App.GetWorld().Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		h.Frame();
		Assert.Equal((effects.HasFlag(Effects.Ssao), effects.HasFlag(Effects.Taa), effects.HasFlag(Effects.MotionBlur), effects.HasFlag(Effects.Dof), msaa, effects.HasFlag(Effects.Occlusion)),
			(camera.Has<ScreenSpaceAmbientOcclusion>(), camera.Has<TemporalAntiAliasing>(), camera.Has<MotionBlur>(), camera.Has<DepthOfField>(), camera.Get<Msaa>(), camera.Has<OcclusionCulling>()));
		Assert.Equal(effects != Effects.Fxaa, h.Render.App.GetResource<Prepasses>().IsWanted);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void EveryEffectIsReachedByHandAndShown()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(1280, 720, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var (world, keyboard) = (h.App.GetWorld(), new KeyboardInput());
		h.App.AddResource(keyboard);
		h.App.AddResource(new ModelAnimation { Name = "Walk" });
		h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = h.Target }, DefaultFont = FontTests.Roboto });
		h.App.AddPlugin(new EffectsPlugin { Visibility = 80 }).AddPlugin(new EffectKeysPlugin()).AddPlugin(new OverlayPlugin());
		world.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var active = h.App.GetResource<ActiveEffects>();
		void Press(KeyCode key)
		{
			keyboard.SetSnapshot([key]);
			keyboard.Update(0);
			h.Frame();
			keyboard.SetSnapshot([]);
			keyboard.Update(0);
			h.Frame();
		}
		string[] Lines()
		{
			List<string> lines = [];
			foreach (var (_, text, _) in world.Query<Data<Text, EffectLabel>>())
				lines.Add(text.Ref.Value);
			return [.. lines];
		}
		float Height()
		{
			var lowest = 0f;
			foreach (var (_, node) in world.Query<Data<ComputedNode>>())
				lowest = MathF.Max(lowest, node.Ref.Position.Y + node.Ref.Size.Y);
			return lowest;
		}

		h.Frame();
		h.Frame();
		var (seen, height) = (Effects.None, Height());
		Assert.InRange(height, 200, 720);
		for (var i = 0; i < 23; i++)
		{
			var chosen = active.Chosen;
			Assert.False(seen.HasFlag(chosen));
			seen |= chosen;
			Assert.Single(Lines(), line => line.StartsWith("> ") && line.Contains(" off"));
			Press(KeyCode.Enter);
			Assert.Equal(chosen, active.Value);
			Assert.Single(Lines(), line => line.StartsWith("> ") && line.Contains(" on"));
			Press(KeyCode.Enter);
			Assert.Equal((Effects.None, height), (active.Value, Height()));
			Press(KeyCode.Down);
		}
		Assert.Equal((Effects.All, Effects.Sky), (seen, active.Chosen));
		Press(KeyCode.Up);
		Assert.Equal(Effects.Lens, active.Chosen);
		// A key of its own shows its page.
		Press(KeyCode.D7);
		Assert.Equal((Effects.Taa, Effects.Taa), (active.Value, active.Chosen));
		Assert.Contains("> TAA on (7)", Lines());
		Assert.Contains("MSAA is off, for one of them", Lines());
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void KeysTurnEffectsOnAndOff()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var world = h.App.GetWorld();
		var keyboard = new KeyboardInput();
		h.App.AddResource(keyboard);
		var sky = Image.HemisphericalGradient(Color.Red, Color.Green, Color.Blue);
		h.App.AddPlugin(new EffectsPlugin { On = Effects.Sky | Effects.Bloom, Sky = sky, Visibility = 80 }).AddPlugin(new EffectKeysPlugin());
		var camera = world.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });

		void Has(Effects on)
		{
			Assert.Equal((on.HasFlag(Effects.Sky), on.HasFlag(Effects.Light), on.HasFlag(Effects.Fog)),
				(camera.Has<Skybox>(), camera.Has<GeneratedEnvironmentMapLight>(), camera.Has<DistanceFog>()));
			Assert.Equal((on.HasFlag(Effects.Bloom), on.HasFlag(Effects.Bloom), on.HasFlag(Effects.Fxaa)), (camera.Has<Bloom>(), camera.Has<Hdr>(), camera.Has<Fxaa>()));
			Assert.Equal((on.HasFlag(Effects.Ssao), on.HasFlag(Effects.Taa), on.HasFlag(Effects.MotionBlur), on.HasFlag(Effects.Dof)),
				(camera.Has<ScreenSpaceAmbientOcclusion>(), camera.Has<TemporalAntiAliasing>(), camera.Has<MotionBlur>(), camera.Has<DepthOfField>()));
			Assert.Equal((on & (Effects.Fxaa | Effects.Ssao | Effects.Taa)) != 0 ? Msaa.Off : Msaa.Sample4, camera.Get<Msaa>());
			Assert.Equal(on.HasFlag(Effects.Light) ? 0 : 80, h.App.GetResource<GlobalAmbientLight>().Brightness);
			Assert.Empty(h.Errors);
		}
		void Press(params KeyCode[] keys)
		{
			keyboard.SetSnapshot(keys);
			keyboard.Update(0);
			h.Frame();
			keyboard.SetSnapshot([]);
			keyboard.Update(0);
		}
		h.Frame();
		Has(Effects.Sky | Effects.Bloom);
		Assert.True(h.Images.TryGet(camera.Get<Skybox>().Image, out var shown) && shown == sky);
		Press(KeyCode.D1, KeyCode.D2, KeyCode.D3, KeyCode.D4, KeyCode.D5);
		Has(Effects.Light | Effects.Fog | Effects.Fxaa);
		Press(KeyCode.D4);
		Has(Effects.Light | Effects.Fog | Effects.Bloom | Effects.Fxaa);
		Press(KeyCode.D5, KeyCode.D8, KeyCode.D9);
		Has(Effects.Light | Effects.Fog | Effects.Bloom | Effects.MotionBlur | Effects.Dof);
		foreach (var (key, effect) in new[] { (KeyCode.D6, Effects.Ssao), (KeyCode.D7, Effects.Taa), (KeyCode.D8, Effects.MotionBlur), (KeyCode.D9, Effects.Dof) })
		{
			h.App.GetResource<ActiveEffects>().Value = Effects.None;
			Press(key);
			Has(effect);
			Press(key);
			Has(Effects.None);
		}
	}
}
