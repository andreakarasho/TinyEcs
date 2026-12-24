using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What the prepass says of how things moved since the last frame: in widths and heights of the picture, to the right and down. The effect is a <see cref="MotionBlur"/>.</summary>
public sealed class MotionTests : LitScene
{
	private static readonly float s_tan = MathF.Tan(MathF.PI / 8);

	/// <summary>Ten pixels, 5 m away: in metres, and as motion.</summary>
	private static readonly float s_step = 10 * (10 * s_tan / 64);
	private const float Step = 10 / 64f;

	private readonly PrepassProbe _probe;

	public MotionTests()
	{
		_probe = new(_h);
		Seen.Set(new MotionBlur());
	}

	private EntityView Seen => World.Entity(_camera);

	private void Move(ulong entity, float x, float y = 0, float z = 0) => World.Get<Transform>(entity).Translation += new Vector3(x, y, z);

	private ulong Square(float size = 2, Transform? at = null) => Spawn(Meshes.Add(Mesh.Rectangle(size, size)), Unlit(Color.White), at);

	/// <summary>Where a camera shows a point, from the middle of its picture.</summary>
	private static Vector2 OnScreen(in Transform camera, Vector3 world)
	{
		var seen = Vector3.Transform(world - camera.Translation, Quaternion.Conjugate(camera.Rotation));
		return new Vector2(seen.X, -seen.Y) / (-seen.Z * s_tan * 2);
	}

	private static void IsAbout(Vector2 expected, Vector2 got) => Assert.True((expected - got).Length() < 0.001f, $"expected {expected}, got {got}");

	private void Shows(float x, float y, int atX = 32, int atY = 32) => IsAbout(new(x, y), _probe.Motion(atX, atY));

	private static IEnumerable<Vector2> All(PrepassProbe probe, int width = 64, int height = 64)
		=> from y in Enumerable.Range(0, height) from x in Enumerable.Range(0, width) select probe.Motion(x, y);

	/// <summary>To the last bit.</summary>
	private void NothingMoves() => Assert.All(All(_probe), motion => Assert.Equal(Vector2.Zero, motion));

	[GpuTheory]
	[InlineData(1, 0, Msaa.Off)]
	[InlineData(0, 1, Msaa.Off)]
	[InlineData(-1, 0.5f, Msaa.Sample4)]
	public void MovedMesh(float x, float y, Msaa msaa)
	{
		Seen.Set(msaa);
		var square = Square();
		Frame();
		for (var i = 0; i < 2; i++)
		{
			Move(square, x * s_step, y * s_step);
			Frame();
			Shows(x * Step, -y * Step);
			// Only the square.
			Assert.Equal(Vector2.Zero, _probe.Motion(2, 2));
			Move(square, -x * s_step, -y * s_step);
			Frame();
			Shows(-x * Step, y * Step);
		}
		Frame();
		NothingMoves();
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void TurnedMesh(bool isTilted)
	{
		var turn = Quaternion.CreateFromAxisAngle(isTilted ? Vector3.UnitY : Vector3.UnitZ, 10 * MathF.PI / 180);
		var square = Square(3);
		Frame();
		World.Get<Transform>(square).Rotation = turn;
		Frame();
		foreach (var (x, y) in new[] { (52, 32), (32, 52), (15, 40), (32, 32) })
		{
			var (ray, normal) = (RayOf(x, y), Vector3.Transform(Vector3.UnitZ, turn));
			var now = Eye + ray * (-Vector3.Dot(Eye, normal) / Vector3.Dot(ray, normal));
			var before = Vector3.Transform(now, Quaternion.Conjugate(turn));
			IsAbout(OnScreen(At(0, 0, 5), now) - OnScreen(At(0, 0, 5), before), _probe.Motion(x, y));
		}
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void RestingMesh(Msaa msaa)
	{
		Seen.Set(msaa).Set(Towards(3.3f, 1.7f, 4.1f));
		Cube(new(), At(0.123f, 0.456f, -0.789f) with { Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3), Scale = new(1.1f, -0.7f, 1.3f) });
		for (var i = 0; i < 3; i++)
		{
			Frame();
			NothingMoves();
		}
		Assert.InRange(Enumerable.Range(0, 64 * 64).Count(i => _probe.IsDrawn(i % 64, i / 64)), 100, 1000);
	}

	[GpuFact]
	public void MovedCamera()
	{
		Square(at: At(-1, 0, 0));
		Square(4, At(2, 0, -5));
		Frame();
		Move(_camera, s_step);
		Frame();
		Shows(-Step, 0, 15);
		Shows(-Step / 2, 0, 36);
		// What is without end far away stays where it is.
		Shows(0, 0, 32, 4);
		Assert.Equal((true, true, false), (_probe.IsDrawn(15), _probe.IsDrawn(36), _probe.IsDrawn(32, 4)));
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void TurnedCamera(Msaa msaa)
	{
		Seen.Set(msaa);
		Square(1, At(-1.2f, 0, 0));
		Frame();
		var before = World.Get<Transform>(_camera);
		// To the left, so that all goes to the right.
		var now = before with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 5 * MathF.PI / 180) };
		Seen.Set(now);
		Frame();
		Assert.False(_probe.IsDrawn());
		Shows(0.5f * MathF.Tan(5 * MathF.PI / 180) / s_tan, 0);
		foreach (var (x, y) in new[] { (2, 3), (60, 5), (50, 61) })
		{
			var ahead = now.Translation + Vector3.Transform(RayOf(x, y), now.Rotation) * 1000;
			var from = before.Translation + (ahead - now.Translation);
			IsAbout(OnScreen(now, ahead) - OnScreen(before, from), _probe.Motion(x, y));
		}
		Frame();
		NothingMoves();
	}

	// It looks the same way everywhere, so there is no telling where a part of the sky was.
	[GpuFact]
	public void OrthographicSkyRests()
	{
		Seen.Set(new Projection { Near = 0.1f, Far = 100, Scale = 0.05f }); // 3.2 m
		Square(1);
		Frame();
		Seen.Set(At(0.5f, 0, 5) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 5 * MathF.PI / 180) });
		Frame();
		Assert.Equal((false, Vector2.Zero), (_probe.IsDrawn(4, 4), _probe.Motion(4, 4)));
		Assert.NotEqual(Vector2.Zero, _probe.Motion(28));
		// Nor when it was, or becomes, a perspective.
		foreach (var lens in new[] { Projection.Perspective(), new Projection { Near = 0.1f, Far = 100, Scale = 0.05f } })
		{
			Seen.Set(lens);
			Frame();
			Assert.Equal((false, Vector2.Zero), (_probe.IsDrawn(4, 4), _probe.Motion(4, 4)));
			Assert.All(All(_probe), motion => Assert.True(float.IsFinite(motion.X + motion.Y)));
		}
	}

	[GpuFact]
	public void FirstFrame()
	{
		Square(1, At(-1, 0, 0));
		Frame();
		NothingMoves();
		// A new one has the motion of the camera.
		Square(1, At(1, 0, 0));
		Move(_camera, s_step);
		Frame();
		Shows(-Step, 0, 38);
		Shows(-Step, 0, 7);
	}

	[GpuFact]
	public void HiddenForAWhile()
	{
		var square = World.Entity(Square());
		Frame();
		square.Set(Visibility.Hidden);
		Frame();
		square.Set(Visibility.Inherited);
		Move(square, 2);
		Frame();
		Assert.True(_probe.IsDrawn(55));
		NothingMoves();
		Move(square, -s_step);
		Frame();
		Shows(-Step, 0, 45);
	}

	// Not hidden, only out of view: that is how things fly in.
	[GpuFact]
	public void FromOutOfView()
	{
		var square = Square(at: At(-6, 0, 0));
		Frame();
		Assert.False(World.Get<ViewVisibility>(square).Value);
		Move(square, 6);
		Frame();
		Shows(6 / s_step * Step, 0);
	}

	[GpuFact]
	public void EffectsForAWhile()
	{
		var square = Square();
		Frame();
		Seen.Unset<MotionBlur>();
		for (var i = 0; i < 3; i++)
		{
			Move(square, s_step / 3);
			Frame();
		}
		Seen.Set(new MotionBlur());
		Move(square, s_step / 3);
		Frame();
		Assert.True(_probe.IsDrawn());
		NothingMoves();
	}

	[GpuFact]
	public void CameraOffForAWhile()
	{
		// Another one has the effect meanwhile.
		World.Entity(SpawnCamera(At(0, 0, 5), -1)).Set(Msaa.Off).Set(new MotionBlur());
		var probe = new PrepassProbe(_h, 1);
		Square();
		Frame();
		Seen.Get<Camera>().IsActive = false;
		Frame();
		Seen.Get<Camera>().IsActive = true;
		Move(_camera, s_step);
		Frame();
		Assert.True(probe.IsDrawn());
		Assert.All(All(probe), motion => Assert.Equal(Vector2.Zero, motion));
		Move(_camera, s_step);
		Frame();
		IsAbout(new(-Step, 0), probe.Motion(20));
	}

	/// <summary>White, on a mesh with a vertex shader of its own.</summary>
	private struct Plain : IMaterial<Plain>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);
	}

	private void UsePlain(string? vertex = null) => _h.App.AddPlugin(new MaterialPlugin<Plain>
	{
		FragmentShader = _h.Shaders.Add(new() { ImportName = "test::plain", Source = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return apply_alpha_mode(vec4f(1)); }
			""" }),
		VertexShader = vertex is null ? default : _h.Shaders.Add(new() { ImportName = "test::plain_vertex", Source = $$"""
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				let world = vec4f(mat3x3f(in.x_axis, in.y_axis, in.z_axis) * in.position + in.origin, 1);
				{{vertex}}
			}
			""" }),
	});

	[GpuFact]
	public void MaterialChanged()
	{
		UsePlain();
		var square = World.Entity(Square());
		Frame();
		square.Unset<MeshMaterial3d<StandardMaterial>>().Set(new MeshMaterial3d<Plain> { Material = Materials<Plain>().Add(new()) });
		Move(square, s_step);
		Frame();
		Shows(Step, 0);
	}

	// Moved by half a metre: of that the renderer knows nothing.
	[GpuTheory]
	[InlineData("var moved = in; moved.position.x += 0.5; return mesh3d_vertex(moved);")]
	[InlineData("var out = mesh3d_vertex(in); out.world_position.x += 0.5; out.position = view.clip_from_world * out.world_position; return out;")]
	[InlineData("var out = mesh3d_vertex(in); out.position.x += 0.5; return out;")]
	public void OwnVertexShaderThatMoves(string vertex)
	{
		UsePlain(vertex);
		var square = Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Plain());
		Frame();
		Frame();
		Assert.Equal((false, true), (_probe.IsDrawn(18), _probe.IsDrawn(42)));
		Assert.All(All(_probe), motion => IsAbout(Vector2.Zero, motion));
		Move(square, s_step);
		Frame();
		Shows(Step, 0, 45);
		Move(_camera, s_step);
		Frame();
		Shows(-Step, 0, 40);
	}

	[GpuTheory]
	[InlineData("", -Step)]
	[InlineData("out.world_position = vec4f(0);", 0)] // which is allowed for what is not lit
	public void OwnVertexShaderThatFillsInTheFields(string last, float expected)
	{
		UsePlain($"var out: VertexOutput; out.position = view.clip_from_world * world; out.world_position = world; out.world_normal = in.z_axis; {last} return out;");
		var square = Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Plain());
		Frame();
		Move(square, s_step);
		Move(_camera, s_step);
		Frame();
		Assert.True(_probe.IsDrawn());
		Shows(expected, 0);
	}

	private const string Filled = "var out: VertexOutput; out.position = view.clip_from_world * world; out.world_position = world; out.world_normal = in.z_axis;";
	private const string Before = "mat3x3f(in.previous_x_axis, in.previous_y_axis, in.previous_z_axis) * in.position + in.previous_origin";
	private const string Shifted = "var out = mesh3d_vertex(in); out.world_position.x += 0.5; out.position = view.clip_from_world * out.world_position;";

	/// <param name="vertex">Its beginning.</param>
	/// <param name="previous">What it does in the prepass alone.</param>
	/// <param name="way">How far it says that it came by itself, in metres.</param>
	/// <param name="isKnown">Whether it says where it was.</param>
	[GpuTheory]
	[InlineData(Filled, $"out.previous_world_position = vec4f({Before}, 1);", 0)]
	[InlineData(Filled, $"out.previous_world_position = vec4f({Before} - vec3f(0.2, 0, 0), 1);", 0.2f)]
	[InlineData(Shifted, "out.previous_world_position.x += 0.5;", 0)]
	[InlineData(Shifted, "out.previous_world_position.x += 0.3;", 0.2f)]
	[InlineData(Shifted, "out.previous_world_position = vec4f(0);", 0, false)]
	public void OwnVertexShaderThatSaysWhereItWas(string vertex, string previous, float way, bool isKnown = true)
	{
		UsePlain($"{vertex}\n#ifdef PREPASS\n{previous}\n#endif\nreturn out;");
		var square = Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Plain());
		var own = way / s_step * Step;
		Frame();
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (28, 25), (40, 39) })
			Shows(own, 0, x, y);
		Move(square, s_step);
		Frame();
		foreach (var (x, y) in new[] { (36, 32), (38, 25), (42, 39) })
			Shows(isKnown ? own + Step : 0, 0, x, y);
	}

	[GpuFact]
	public void OwnVertexShaderWithTheConstructor()
	{
		UsePlain("return VertexOutput(view.clip_from_world * world, world, in.normal, in.uv, in.tangent, in.color);");
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Plain());
		_h.Frame();
		var errors = _h.Render.Device.Errors.Count;
		_h.Frame();
		Assert.Equal((White, true, false), (Pixel(), _probe.Exists, _probe.IsDrawn()));
		Assert.Equal(errors, _h.Render.Device.Errors.Count);
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains(_h.Errors, e => e.Source.Contains("test::plain_vertex"));
		Assert.Contains(_h.Errors, e => e.Source == nameof(Plain) && e.Error.Message.Contains("prepass"));
	}

	[GpuFact]
	public void TwoCameras()
	{
		Seen.Get<Camera>().Viewport = new() { Width = 32, Height = 64 };
		var second = SpawnCamera(At(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		World.Entity(second).Set(Msaa.Off).Set(new MotionBlur());
		var probe = new PrepassProbe(_h, 1);
		Square(6);
		Frame();
		Move(second, s_step);
		Frame();
		// Of a picture half as wide.
		Shows(0, 0, 16);
		IsAbout(new(-Step * 2, 0), probe.Motion(16));
		Move(_camera, -s_step);
		Frame();
		Shows(Step * 2, 0, 16);
		IsAbout(default, probe.Motion(16));
	}

	// Instances are sorted, and those of shadow maps and of what blends lie among them.
	[GpuFact]
	public void EachItsOwn()
	{
		Light(new SpotLight { ShadowMapsEnabled = true }, Towards(1, 2, 3));
		World.Entity(SpawnCamera(At(0, 0, 5), 1)).Set(Msaa.Off);
		// Seen by the light alone.
		Cube(new(), At(1, 2.6f, 2.5f));
		var mesh = Meshes.Add(Mesh.Rectangle(0.6f, 0.6f));
		Handle<StandardMaterial>[] materials = [Standard.Add(new()), Standard.Add(new() { AlphaMode = AlphaMode.Mask(0.5f) }), Standard.Add(new() { AlphaMode = AlphaMode.Blend }), Standard.Add(new() { BaseColor = Color.Red })];
		var all = Enumerable.Range(0, 16).Select(i => (Entity: Spawn(mesh, materials[i % 7 % 4], At(i % 4 - 1.5f, i / 4 - 1.5f, 0)), Way: new Vector2(i % 5 - 2, i % 3 - 1) / 40, IsSeen: i % 7 % 4 != 2)).ToArray();
		Frame();
		foreach (var (entity, way, _) in all)
			Move(entity, way.X, way.Y);
		Frame();
		foreach (var (entity, way, isSeen) in all)
		{
			var at = (OnScreen(At(0, 0, 5), World.Get<Transform>(entity).Translation) + new Vector2(0.5f)) * 64;
			var expected = isSeen ? way * new Vector2(Step, -Step) / s_step : default;
			Assert.Equal(isSeen, _probe.IsDrawn((int)at.X, (int)at.Y));
			IsAbout(expected, _probe.Motion((int)at.X, (int)at.Y));
		}
	}

	[GpuFact]
	public void DroppedFrame()
	{
		var isWrong = false;
		_h.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (isWrong)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Queue).Build();
		var square = Square();
		Frame();
		isWrong = true;
		Move(square, s_step / 2);
		Move(_camera, s_step / 4);
		_h.Frame();
		Assert.Equal("test", Assert.Single(_h.Errors).Source);
		isWrong = false;
		Move(square, s_step / 2);
		Move(_camera, s_step / 4);
		_h.Frame();
		Assert.True(_probe.IsDrawn());
		NothingMoves();
		Move(square, s_step);
		_h.Frame();
		Shows(Step, 0, 40);
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void Resized()
	{
		using var h = new RenderHarness(1920, 64, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(Towards(1, 2, 5)).Set(new Camera3d()).Set(Msaa.Off).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		world.Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
		var probe = new PrepassProbe(h);
		foreach (var (width, height) in new[] { (64, 64), (1, 1), (1920, 30), (64, 64) })
		{
			camera.Get<Camera>().Viewport = new() { Width = width, Height = height };
			h.Frame();
			Assert.Empty(h.Errors);
			Assert.True(probe.IsDrawn(width / 2, height / 2));
			Assert.All(All(probe, width, height), motion => Assert.Equal(Vector2.Zero, motion));
		}
	}

	// An infinity, or what is not a number, would stay in a picture that is mixed with those before it.
	[GpuFact]
	public void WhatWasBehindTheCameraHasANumber()
	{
		void IsFinite() => Assert.All(All(_probe), motion => Assert.True(float.IsFinite(motion.X) && float.IsFinite(motion.Y), $"{motion}"));
		var square = Square(6, At(0, 0, 5));
		var broken = Square(1, At(float.NaN, 0, 0));
		Frame();
		// Where the camera is, and behind it.
		foreach (var z in new[] { 5, 9 })
		{
			World.Get<Transform>(square).Translation.Z = z;
			Frame();
			World.Get<Transform>(square).Translation.Z = 0;
			World.Get<Transform>(broken).Translation = new(0, 0, 1);
			Frame();
			Assert.True(_probe.IsDrawn(4, 4));
			IsFinite();
			Assert.Equal(Vector2.Zero, _probe.Motion());
			World.Get<Transform>(broken).Translation.X = float.NaN;
		}
		foreach (var degrees in new[] { 90, 270 })
		{
			World.Get<Transform>(_camera).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180);
			Frame();
			IsFinite();
		}
	}

	[Theory]
	[BothWays]
	public void NoCostWithout(bool isOnGpu)
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.CullsOnGpu(isOnGpu);
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var (cube, paint) = (h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()), h.App.GetResource<Assets<StandardMaterial>>().Add(new()));
		for (var i = 0; i < 3; i++)
			world.Entity().Set(new Mesh3d { Mesh = cube }).Set(new MeshMaterial3d<StandardMaterial> { Material = paint });
		var table = h.Render.App.GetResource<MeshList<StandardMaterial>>().Table;
		// Shaders have to be given something: the GPU keeps room for one.
		(string, ulong)[] Before() => [.. device.Buffers.Where(buffer => buffer.Label is "3D meshes before" or "culling worlds before" or "culled meshes before").Select(buffer => (buffer.Label, buffer.Size / 48)).Order()];
		for (var i = 0; i < 2; i++)
		{
			h.Frame();
			h.Frame();
			Assert.Equal((3, 0), (table.Count, table.Before.Length));
			Assert.Equal(isOnGpu ? [("culled meshes before", 1), ("culling worlds before", 1)] : [], Before());
			camera.Set(new MotionBlur());
			h.Frame();
			h.Frame();
			Assert.Equal((3, true), (table.Count, table.Before.Length > 0));
			Assert.Equal(isOnGpu ? ["culled meshes before", "culling worlds before"] : ["3D meshes before"], Before().Select(buffer => buffer.Item1));
			Assert.All(Before(), buffer => Assert.True(buffer.Item2 >= 3));
			camera.Unset<MotionBlur>();
		}
		// By the other way what this one had goes too.
		h.Frame();
		camera.Set(new MotionBlur());
		h.Frame();
		h.CullsOnGpu(!isOnGpu);
		camera.Unset<MotionBlur>();
		h.Frame();
		Assert.All(Before(), buffer => Assert.Equal(1ul, buffer.Item2));
		if (isOnGpu)
			Assert.DoesNotContain("mesh culling group", device.Live);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void RecordOfACamera()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var camera = h.App.GetWorld().Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		var prepasses = h.Render.App.GetResource<Prepasses>();
		var views = h.Render.App.GetResource<ExtractedViews>();
		h.Frame();
		var record = prepasses[0].Record;
		Assert.Equal((true, 0, views.Views[0].ClipFromWorld), (record.IsNew, record.Frame, record.PreviousClipFromWorld));
		for (var frame = 1; frame < 4; frame++)
		{
			var before = views.Views[0].ClipFromWorld;
			camera.Get<Transform>().Translation.X += 1;
			h.Frame();
			Assert.Same(record, prepasses[0].Record);
			Assert.Equal((false, frame, before), (record.IsNew, record.Frame, record.PreviousClipFromWorld));
		}
		camera.Get<Camera>().Viewport = new() { Width = 9, Height = 5 };
		h.Frame();
		Assert.Equal((true, 0, views.Views[0].ClipFromWorld), (record.IsNew, record.Frame, record.PreviousClipFromWorld));
		camera.Get<Camera>().IsActive = false;
		h.Frame();
		camera.Get<Camera>().IsActive = true;
		h.Frame();
		Assert.NotSame(record, prepasses[0].Record);
		Assert.True(prepasses[0].Record.IsNew);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[GpuFact]
	public void AnyOrder()
	{
		Vector2[] Motions(int? seed)
		{
			using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
			(h.App.ShuffleSeed, h.Render.App.ShuffleSeed) = (seed, seed);
			h.App.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = h.Shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });
			var world = h.App.GetWorld();
			var camera = world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = h.Target } });
			var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
			EntityView[] cubes = [
				world.Entity().Set(At(-1, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) }),
				world.Entity().Set(At(1, 0, 0)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<DocExamples.Stripes3d> { Material = h.App.GetResource<Assets<DocExamples.Stripes3d>>().Add(new()) })];
			var probe = new PrepassProbe(h);
			h.Frame();
			camera.Set(new MotionBlur());
			List<Vector2> all = [];
			for (var i = 0; i < 3; i++)
			{
				h.Frame();
				all.AddRange(All(probe));
				cubes[0].Get<Transform>().Translation.X += 0.1f;
				cubes[1].Get<Transform>().Translation.Y -= 0.1f;
				camera.Get<Transform>().Translation.X += 0.05f;
			}
			Assert.Empty(h.Errors);
			return [.. all];
		}
		var expected = Motions(null);
		// One went to the right, the other to the left.
		Assert.Contains(expected, motion => motion.X > 0);
		Assert.Contains(expected, motion => motion.X < 0);
		for (var seed = 1; seed <= 10; seed++)
			Assert.Equal(expected, Motions(seed));
	}
}
