using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes that a skin bends, against plain meshes that have the shape of <see cref="SkinMath"/>, and what they are drawn with.</summary>
public sealed class SkinDrawTests : LitScene
{
	private static Quaternion About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);

	/// <summary>Where no edge of a bar goes through the middle of a pixel.</summary>
	private static Transform Root(float x = 0.13f, float z = 0.07f, float turn = 25) => new() { Translation = new(x, -0.97f, z), Rotation = About(Vector3.UnitY, turn) };

	/// <summary>The bar of <see cref="SkinScene"/> with all that a vertex can have.</summary>
	private static Mesh Bar()
	{
		var bar = SkinScene.Bar();
		bar.Uvs = [.. bar.Positions.Select(position => new Vector2(position.X * 2 + 0.5f, position.Y / 2))];
		bar.ComputeNormals();
		bar.GenerateTangents();
		return bar;
	}

	private EntityView Bent<T>(SkinnedMesh skin, Handle<T> material, Handle<Mesh>? mesh = null) where T : struct, IMaterial<T>
		=> World.Entity(Spawn(mesh ?? Meshes.Add(Bar()), material)).Set(skin);

	private SkinnedMesh Skin(Transform at, float degrees = 0, Vector3? axis = null)
	{
		var skin = SkinScene.Skin(World, at);
		_h.Get<Transform>(skin.Joints[1]).Rotation = About(axis ?? Vector3.UnitZ, degrees);
		return skin;
	}

	private Matrix4x4[] Worlds(SkinnedMesh skin) => [.. skin.Joints.Select(joint => _h.Get<GlobalTransform>(joint).Value)];

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private static void IsSame(byte[] expected, byte[] got, int steps, string what = "")
	{
		var wrong = Enumerable.Range(0, expected.Length / 4).Where(i => Enumerable.Range(i * 4, 4).Any(at => Math.Abs(expected[at] - got[at]) > steps)).ToArray();
		Assert.True(wrong.Length == 0, $"{what} {wrong.Length} pixels differ: " + string.Join(", ", wrong.Take(9).Select(i =>
			$"({i % 64}, {i / 64}) {string.Join(' ', expected.Skip(i * 4).Take(4))} => {string.Join(' ', got.Skip(i * 4).Take(4))}")));
	}

	/// <summary>Draws the bars, then plain meshes of their shapes instead of them, and compares the pictures, which it gives.</summary>
	private byte[] IsDrawnAsItsShape<T>(int steps, params (SkinnedMesh Skin, Handle<T> Material)[] bars) where T : struct, IMaterial<T>
	{
		var bent = bars.Select(bar => Bent(bar.Skin, bar.Material)).ToArray();
		var got = Picture();
		foreach (var entity in bent)
			entity.Delete();
		var nothing = Picture();
		foreach (var bar in bars)
			Spawn(Meshes.Add(SkinMath.Shape(Bar(), bar.Skin, Worlds(bar.Skin))), bar.Material);
		var expected = Picture();
		// It shows something.
		Assert.InRange(Differing(expected, nothing), 150, 64 * 64);
		IsSame(expected, got, steps);
		return got;
	}

	private static int Differing(byte[] a, byte[] b) => Enumerable.Range(0, a.Length / 4).Count(i => !a.AsSpan(i * 4, 4).SequenceEqual(b.AsSpan(i * 4, 4)));

	public enum Lit { Unlit, Sun, Bumps }

	public static IEnumerable<object[]> Angles => from lit in Enum.GetValues<Lit>() from degrees in new[] { 0f, 45, 90 } from isOnGpu in new[] { false, true } select (object[])[lit, degrees, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Angles))]
	public void BentAsTheFormula(Lit lit, float degrees, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		StandardMaterial material = lit switch
		{
			Lit.Unlit => Unlit(Color.Srgb(0.9f, 0.6f, 0.3f)),
			Lit.Sun => new(),
			_ => new() { NormalMapTexture = _h.Images.Add(Image.FromPixels(1, 1, [190, 90, 200, 255], ImageFormat.Rgba8Unorm)) },
		};
		// With a scale that is not the same in all directions a normal does not go the way of a position.
		var at = Root() with { Scale = new(1.4f, 1, 0.6f) };
		IsDrawnAsItsShape(lit == Lit.Unlit ? 1 : 2, (Skin(at, degrees, Vector3.Normalize(new(0.3f, 0, 1))), Standard.Add(material)));
	}

	[GpuTheory]
	[BothWays]
	public void EntityItselfDoesNotCount(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		var bar = Bent(Skin(Root(), 45), Standard.Add(new()));
		var expected = Picture();
		Assert.InRange(expected.Chunk(4).Count(pixel => pixel[0] > 20), 150, 64 * 64);
		foreach (var at in new Transform[] { At(10, 0, 0), At(0, 0, -10) with { Rotation = About(Vector3.UnitX, 70) }, new() { Scale = new(-1, 1, 1) }, new() { Scale = Vector3.Zero }, At(float.NaN, 0, 0) })
		{
			bar.Set(at);
			Assert.Equal(expected, Picture());
		}
	}

	// It changes without the mesh being moved, and back.
	[GpuTheory]
	[BothWays]
	public void MirroredJointShowsItsFront(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var skin = Skin(Root(turn: 0));
		// The two ends of the bar have no middle to see through.
		var open = Bar();
		open.Indices = open.Indices![..^12];
		var texture = Picture(1, 1, 255, 0, 0, 255);
		Bent(skin, Standard.Add(Unlit(Color.White) with { BaseColorTexture = texture }), Meshes.Add(open));
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), Unlit(Color.Blue), At(0, 0, -3));
		var list = _h.Render.App.GetResource<BentMeshes<StandardMaterial>>().List;
		var plain = _h.Render.App.GetResource<MeshList<StandardMaterial>>();
		var probe = new PrepassProbe(_h);
		World.Entity(_camera).Set(new MotionBlur());
		Frame();
		var (remakes, plainRemakes) = (list.Remakes, plain.Remakes);
		for (var i = 0; i < 4; i++)
		{
			Frame();
			Assert.Equal(Red, Pixel(35));
			// The front: 0.25 before its middle.
			Assert.Equal(0.1f / (5 - 0.07f - 0.25f), probe.Depth(35), 1e-5);
			Assert.Equal((remakes + i, plainRemakes), (list.Remakes, plain.Remakes));
			_h.Get<Transform>(skin.Joints[0]).Scale.X *= -1;
		}
	}

	/// <summary>The built-in place, then half a unit higher.</summary>
	private struct Lifted : IMaterial<Lifted>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var out = mesh3d_vertex(in);
				out.world_position.y += 0.5;
				out.position = view.clip_from_world * out.world_position;
				return out;
			}
			""";

		public const string Fragment = """
			#import tinyecs::mesh3d
			@group(2) @binding(0) var<uniform> color: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return apply_alpha_mode(color * vec4f(in.uv, 1, 1));
			}
			""";
	}

	private Handle<T> Use<T>(string fragment, string? vertex, T material) where T : struct, IMaterial<T>
	{
		_h.App.AddPlugin(new MaterialPlugin<T>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = $"test::{typeof(T).Name}", Source = fragment }),
			VertexShader = vertex is null ? default : _h.Shaders.Add(new() { ImportName = $"test::{typeof(T).Name}_vertex", Source = vertex }),
		});
		return Materials<T>().Add(material);
	}

	public enum Kind { Opaque, Mask, Blend, NearFirst, FarFirst, Stripes, Lifted }

	public static IEnumerable<object[]> Kinds => from kind in Enum.GetValues<Kind>() from hasPrepass in new[] { false, true } from isOnGpu in new[] { false, true } select (object[])[kind, hasPrepass, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Kinds))]
	public void EachKind(Kind kind, bool hasPrepass, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		if (hasPrepass)
			// Ambient occlusion is of the prepass, and moves nothing in the picture.
			World.Entity(_camera).Set(new ScreenSpaceAmbientOcclusion());
		Ambient.Brightness = 500;
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), new StandardMaterial { BaseColor = Color.Srgb(0.4f, 0.5f, 0.7f) }, At(0, 0, -1));
		var holes = Picture(4, 4, [.. Enumerable.Range(0, 16).SelectMany(i => (byte[])[255, (byte)(i * 16), 50, (byte)(i % 3 * 100)])]);
		StandardMaterial Half(Color color) => new() { BaseColor = color with { A = 0.5f }, AlphaMode = AlphaMode.Blend };
		var skin = Skin(Root(), 45);
		switch (kind)
		{
			case Kind.Opaque: IsDrawnAsItsShape(2, (skin, Standard.Add(new()))); break;
			case Kind.Mask: IsDrawnAsItsShape(2, (skin, Standard.Add(new() { BaseColorTexture = holes, AlphaMode = AlphaMode.Mask(0.5f), CullMode = CullMode.None }))); break;
			case Kind.Blend: IsDrawnAsItsShape(2, (skin, Standard.Add(Half(Color.Red)))); break;
			case Kind.NearFirst or Kind.FarFirst:
				var (near, far) = ((Skin(Root(0.3f, 1), 45), Standard.Add(Half(Color.Red))), (Skin(Root(-0.2f, -0.4f), 30), Standard.Add(Half(Color.Green))));
				if (kind == Kind.NearFirst)
					IsDrawnAsItsShape(2, near, far);
				else
					IsDrawnAsItsShape(2, far, near);
				break;
			case Kind.Stripes: IsDrawnAsItsShape(2, (skin, Use(DocExamples.Stripes3d.Shader, null, new DocExamples.Stripes3d()))); break;
			case Kind.Lifted: IsDrawnAsItsShape(1, (skin, Use(Lifted.Fragment, Lifted.Vertex, new Lifted { Color = Vector4.One }))); break;
		}
	}

	// A bent one between two that are not, and the other way round.
	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void BlendsWithPlainOnesByDepth(bool isMiddleBent, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		StandardMaterial Half(Color color) => Unlit(color with { A = 0.5f }) with { AlphaMode = AlphaMode.Blend, CullMode = CullMode.Back };
		void Add(float z, Color color, bool isBent)
		{
			if (isBent)
				// Its front is at z. Where the entity is says nothing.
				Bent(Skin(At(0, -1, z - 0.25f)), Standard.Add(Half(color))).Set(At(0, 0, -20 * z));
			else
				Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Half(color), At(0, 0, z));
		}
		Add(1.5f, Color.Red, !isMiddleBent);
		Add(0, Color.Green, isMiddleBent);
		Add(-1.5f, Color.Blue, !isMiddleBent);
		Frame();
		ShowsLinear(0.5f, 0.25f, 0.125f);
	}

	// The matrix of the entity has no numbers, or none that say where the mesh is.
	[GpuTheory]
	[InlineData(float.NaN)]
	[InlineData(0)]
	public void BlendsByItsJointsWhenItsEntityIsNowhere(float scale)
	{
		StandardMaterial Half(Color color) => Unlit(color with { A = 0.5f }) with { AlphaMode = AlphaMode.Blend };
		foreach (var (z, color) in new[] { (1.5f, Color.Red), (0, Color.Green), (-1.5f, Color.Blue) })
			Bent(Skin(At(0, -1, z)), Standard.Add(Half(color))).Set(At(0, 0, -20 * z) with { Scale = new(scale) });
		Frame();
		ShowsLinear(0.5f, 0.25f, 0.125f);
	}

	public static IEnumerable<object[]> Lights => from light in new[] { "sun", "spot", "point" } from isMask in new[] { false, true } from isOnGpu in new[] { false, true } select (object[])[light, isMask, isOnGpu];

	[GpuTheory]
	[MemberData(nameof(Lights))]
	public void Shadows(string light, bool isMask, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Wall(new() { PerceptualRoughness = 1 });
		var at = Towards(-3, 1, 4);
		var lamp = World.Entity(light switch
		{
			"sun" => Light(new DirectionalLight { Illuminance = 2500, ShadowMapsEnabled = true }, at),
			"spot" => Light(new SpotLight { Intensity = 300_000, ShadowMapsEnabled = true }, at),
			_ => Light(new PointLight { Intensity = 300_000, ShadowMapsEnabled = true }, at),
		});
		StandardMaterial material = isMask ? new() { BaseColorTexture = Picture(4, 4, [.. Enumerable.Range(0, 16).SelectMany(i => (byte[])[255, 255, 255, (byte)(i % 3 * 100)])]), AlphaMode = AlphaMode.Mask(0.5f) } : new();
		var with = IsDrawnAsItsShape(2, (Skin(Root(-0.3f, 0.8f), 60), Standard.Add(material)));
		if (lamp.Has<DirectionalLight>())
			lamp.Get<DirectionalLight>().ShadowMapsEnabled = false;
		else if (lamp.Has<SpotLight>())
			lamp.Get<SpotLight>().ShadowMapsEnabled = false;
		else
			lamp.Get<PointLight>().ShadowMapsEnabled = false;
		// The shadow shows, though not much of what has holes.
		Assert.InRange(Differing(with, Picture()), 50, 64 * 64);
	}

	private static Vector2 OnScreen(Vector3 world) => new Vector2(world.X, -world.Y) / ((Eye.Z - world.Z) * MathF.Tan(MathF.PI / 8) * 2);

	[GpuTheory]
	[BothWays]
	public void MotionIsThatOfTheVertices(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		const float Front = 0.25f, Step = 10;
		var probe = new PrepassProbe(_h);
		var skin = Skin(At(0, -1, 0));
		var bar = Bent(skin, Standard.Add(new()));
		var degrees = 0f;
		void Turn() => _h.Get<Transform>(skin.Joints[1]).Rotation = About(Vector3.UnitZ, degrees += Step);
		void Rests()
		{
			for (var i = 0; i < 64 * 64; i++)
				Assert.Equal(Vector2.Zero, probe.Motion(i % 64, i / 64));
		}
		void Moves()
		{
			// The upper half turns about the origin, in the plane of the front of the bar.
			var checkedOnes = 0;
			for (var y = 0; y < 64; y++)
			{
				for (var x = 0; x < 64; x++)
				{
					var ray = RayOf(x, y);
					var now = Eye + ray * ((Eye.Z - Front) / -ray.Z);
					var own = Vector3.Transform(now, About(Vector3.UnitZ, -degrees));
					// Above, where the second joint has all the weight; its sides show nothing here, as they lie behind the front.
					if (own.Y is < 0.55f or > 0.95f || MathF.Abs(own.X) > 0.2f)
						continue;
					var before = Vector3.Transform(own, About(Vector3.UnitZ, degrees - Step));
					var (expected, got) = (OnScreen(now) - OnScreen(before), probe.Motion(x, y));
					Assert.True((expected - got).Length() < 0.001f, $"({x}, {y}): expected {expected}, got {got}");
					checkedOnes++;
				}
			}
			Assert.InRange(checkedOnes, 25, 200);
			// Below nothing moves.
			Assert.True(probe.IsDrawn(32, 44));
			Assert.Equal(Vector2.Zero, probe.Motion(32, 44));
		}

		Frame();
		Turn();
		Frame();
		// The first frame with an effect: it moves already.
		World.Entity(_camera).Set(new MotionBlur());
		Turn();
		Frame();
		Assert.True(probe.IsDrawn(32, 44));
		Rests();
		for (var i = 0; i < 3; i++)
		{
			Turn();
			Frame();
			Moves();
		}
		// Shown again after it was hidden.
		bar.Set(Visibility.Hidden);
		Turn();
		Frame();
		Assert.False(probe.IsDrawn(32, 44));
		bar.Set(Visibility.Inherited);
		Turn();
		Frame();
		Rests();
		Turn();
		Frame();
		Moves();
		Frame();
		Rests();
	}

	// Where depths of the two passes differ, the mesh has holes.
	[GpuTheory]
	[BothWays]
	public void PrepassLeavesThePictureAsItIs(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		var bars = new[] { Skin(Root(-0.6f), 33), Skin(Root(0.5f, -0.4f, 70), 110, Vector3.Normalize(new(1, 1, 0))), Skin(Root(0.1f, 0.5f, 10) with { Scale = new(-0.7f, 1.1f, 1.3f) }, 71) };
		foreach (var skin in bars)
			Bent(skin, Standard.Add(new()));
		Bent(Skin(Root(-1.2f, 0.1f), 20), Use(Lifted.Fragment, Lifted.Vertex, new Lifted { Color = Vector4.One }));
		var expected = Picture();
		var probe = new PrepassProbe(_h);
		World.Entity(_camera).Set(new MotionBlur());
		Assert.Equal(expected, Picture());
		Assert.Equal(expected, Picture());
		Assert.InRange(Enumerable.Range(0, 64 * 64).Count(i => probe.IsDrawn(i % 64, i / 64)), 400, 3000);
	}

	/// <summary>Reads where it was in the last frame, as only a mesh that is not bent can.</summary>
	private struct Axes : IMaterial<Axes>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var out = mesh3d_vertex(in);
			#ifdef PREPASS
				out.previous_world_position += vec4f(in.previous_origin - in.origin, 0);
			#endif
				return out;
			}
			""";
	}

	[GpuTheory]
	[BothWays]
	public void VertexShaderWithPreviousAxesIsLeftOutOfThePrepass(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var material = Use(Lifted.Fragment.Replace("vec4f(in.uv, 1, 1)", "1"), Axes.Vertex, new Axes { Color = new(1, 0, 0, 1) });
		var probe = new PrepassProbe(_h);
		World.Entity(_camera).Set(new MotionBlur());
		Bent(Skin(Root(0.8f)), material);
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), material, At(-0.8f, 0, 0));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal((Red, Red), (Pixel(42), Pixel(20)));
		Assert.Equal((false, true), (probe.IsDrawn(42), probe.IsDrawn(20)));
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains(_h.Errors, error => error.Source.Contains("test::Axes_vertex") && error.Error.Message.Contains("previous_origin"));
		Assert.Contains(_h.Errors, error => error.Source == nameof(Axes) && error.Error.Message.Contains("prepass"));
	}

	/// <summary>Finds the place without mesh3d_vertex, and says what it was given of <c>SKINNED</c>.</summary>
	private struct Own : IMaterial<Own>
	{
		public Vector4 Color;
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			struct Mine {
				@location(0) position: vec3f,
				@location(3) x_axis: vec3f,
				@location(4) y_axis: vec3f,
				@location(5) z_axis: vec3f,
				@location(6) origin: vec3f,
			}
			@vertex fn vertex(in: Mine) -> VertexOutput {
				var out: VertexOutput;
				out.world_position = vec4f(mat3x3f(in.x_axis, in.y_axis, in.z_axis) * in.position + in.origin, 1);
				out.position = view.clip_from_world * out.world_position;
				out.uv = vec2f(1, 0);
			#ifdef SKINNED
				out.uv = vec2f(0, 1);
			#endif
				return out;
			}
			""";
	}

	[GpuTheory]
	[BothWays]
	public void VertexShaderWithInputsOfItsOwnDrawsUnbent(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var material = Use(Lifted.Fragment.Replace("vec4f(in.uv, 1, 1)", "vec4f(in.uv, 0, 1)"), Own.Vertex, new Own { Color = Vector4.One });
		// The box is that of the joints, so they are in view.
		Bent(Skin(At(0, -1, 0)), material).Set(At(0.8f, -1, 0));
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), material, At(-0.8f, 0, 0));
		Frame();
		Assert.Equal((Green, Red, Black), (Pixel(43), Pixel(20), Pixel(32)));
	}

	// 500 come after the buffer of matrices was made for one. Out of bounds or from the old one, they would be elsewhere.
	[GpuTheory]
	[BothWays]
	public void MoreCharactersAtOnceArePictured(bool isOnGpu)
	{
		byte[] Of(bool isAtOnce)
		{
			using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
			h.CullsOnGpu(isOnGpu);
			var world = h.App.GetWorld();
			world.Entity().Set(At(0, 0, 20)).Set(new Camera3d()).Set(Msaa.Off).Set(new MotionBlur { ShutterAngle = 0.001f }).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
			var mesh = h.App.GetResource<Assets<Mesh>>().Add(Bar());
			var materials = new StandardMaterial[] { Unlit(Color.Red), Unlit(Color.Green) with { AlphaMode = AlphaMode.Mask(0.5f) }, Unlit(Color.Srgb(0, 0, 1, 0.5f)) with { AlphaMode = AlphaMode.Blend } }
				.Select(h.App.GetResource<Assets<StandardMaterial>>().Add).ToArray();
			void Add(int i)
			{
				var skin = SkinScene.Skin(world, At(i % 25 * 0.6f - 7.2f, i / 25 * 0.75f - 7.5f, i % 7 * 0.1f) with { Scale = new(0.3f) });
				world.Get<Transform>(skin.Joints[1]).Rotation = About(Vector3.UnitZ, i * 7);
				world.Entity().Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = materials[i % 3] }).Set(skin);
			}
			for (var i = 0; i < 501; i++)
			{
				Add(i);
				if (i is 0 or 1 or 2 && isAtOnce)
					h.Frame();
			}
			h.Frame();
			Assert.Empty(h.Errors);
			return h.Render.ReadImage(h.Target);
		}
		var expected = Of(false);
		Assert.InRange(expected.Chunk(4).Select(pixel => (pixel[0], pixel[1], pixel[2])).Distinct().Count(), 4, 1000);
		Assert.Equal(expected, Of(true));
	}

	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void JointWithoutNumbers(bool blends, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var material = Standard.Add(blends ? Unlit(Color.Green with { A = 0.5f }) with { AlphaMode = AlphaMode.Blend } : Unlit(Color.Green));
		World.Entity(_camera).Set(new MotionBlur());
		Bent(Skin(Root(0.8f)), material);
		// A pixel of its lower half.
		const int Low = (45 * 64 + 21) * 4;
		var broken = Skin(Root(-0.8f));
		var bar = Bent(broken, material);
		var whole = Picture();
		bar.Delete();
		var alone = Picture();
		Bent(broken, material);
		foreach (var bad in new[] { float.NaN, float.PositiveInfinity, 0 })
		{
			_h.Get<Transform>(broken.Joints[1]).Scale = new(bad);
			for (var i = 0; i < 2; i++)
			{
				var got = Picture();
				for (var pixel = 0; pixel < 64 * 64; pixel++)
				{
					if (pixel % 64 >= 32)
						Assert.Equal(alone[(pixel * 4)..(pixel * 4 + 4)], got[(pixel * 4)..(pixel * 4 + 4)]);
				}
				// Its lower half has the first joint alone.
				Assert.Equal(whole[Low..(Low + 4)], got[Low..(Low + 4)]);
			}
		}
		_h.Get<Transform>(broken.Joints[1]).Scale = Vector3.One;
		Frame();
		Assert.Equal(whole, Picture());
	}

	// It changes to the other list in one frame: in it, it is drawn once, and not twice or not at all.
	[GpuTheory]
	[BothWays(false)]
	[BothWays(true)]
	public void GetsAndLosesItsSkin(bool hasPrepass, bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		if (hasPrepass)
			World.Entity(_camera).Set(new MotionBlur { ShutterAngle = 0.001f });
		var skin = Skin(At(0.8f, -1, 0));
		var mesh = Meshes.Add(Bar());
		var bar = Bent(skin, Standard.Add(Unlit(Color.Red)), mesh).Set(At(-0.8f, -1, 0));
		for (var i = 0; i < 3; i++)
		{
			Frame();
			Assert.Equal((Black, Red), (Pixel(20), Pixel(43)));
			bar.Unset<SkinnedMesh>();
			Frame();
			Assert.Equal((Red, Black), (Pixel(20), Pixel(43)));
			bar.Set(skin);
		}
		Frame();

		// A mesh without joints is not bent, and says so once.
		var bent = Meshes.GetMut(mesh);
		Meshes.GetMut(mesh) = new() { Positions = bent.Positions, Indices = bent.Indices };
		for (var i = 0; i < 2; i++)
		{
			_h.Frame();
			Assert.Equal((Black, Black), (Pixel(20), Pixel(43)));
		}
		Assert.Contains("it has a SkinnedMesh, but no Mesh.Joints", Assert.Single(_h.Errors).Error.Message);
		_h.Errors.Clear();
		Meshes.GetMut(mesh) = bent;
		Frame();
		Assert.Equal((Black, Red), (Pixel(20), Pixel(43)));
	}

	// Each has a bind group of its own for the matrices, and both have to follow a new buffer.
	[GpuTheory]
	[BothWays]
	public void MaterialsOfTwoTypes(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var lifted = Use(Lifted.Fragment.Replace("vec4f(in.uv, 1, 1)", "1"), Lifted.Vertex, new Lifted { Color = new(0, 1, 0, 1) });
		var red = Standard.Add(Unlit(Color.Red));
		Bent(Skin(At(-0.8f, -1, 0)), red);
		Bent(Skin(At(0.8f, -1, 0)), lifted);
		Spawn(Meshes.Add(Mesh.Rectangle(0.3f, 0.3f)), Standard.Add(Unlit(Color.Blue)));
		void IsWhole() => Assert.Equal((Red, Blue, Green), (Pixel(20), Pixel(32), Pixel(43)));
		Frame();
		IsWhole();
		for (var i = 0; i < 20; i++)
		{
			Bent(Skin(At(0, 50, 0)), red);
			Bent(Skin(At(0, 50, 0)), lifted);
		}
		Frame();
		IsWhole();
		Frame();
		IsWhole();
	}

	// The first joint is also what a vertex has at a weight of 0.
	[GpuTheory]
	[BothWays]
	public void FirstJointWithoutNumbersLeavesTheUpperHalf(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		var skin = Skin(At(0, -1, 0));
		skin.InverseBindposes[0].M11 = float.NaN;
		Bent(skin, Standard.Add(Unlit(Color.Green)));
		Frame();
		Assert.Equal((Green, Black), (Pixel(32, 20), Pixel(32, 44)));
	}

	/// <summary>In a pass of its kind: for each draw what it drew, the matrices of a bent mesh, or the only one of a plain one.</summary>
	/// <param name="device">Without culling on the GPU.</param>
	/// <param name="pass">The label of the passes.</param>
	/// <param name="number">0 for the matrices of this frame, 1 for those of the last.</param>
	private static List<MeshInstance[]> Drawn(BlankDevice device, string pass = "camera pass", int number = 0)
	{
		var joints = MemoryMarshal.Cast<byte, MeshInstance>(device.Data.SingleOrDefault(buffer => buffer.Label == "joint matrices").Data).ToArray();
		List<MeshInstance[]> drawn = [];
		foreach (var draw in device.Drawn.Where(draw => device.Passes[draw.Pass] == pass && draw.Buffers.ContainsKey(1)))
		{
			for (var i = draw.First; i < draw.First + draw.Instances; i++)
			{
				if (!draw.Buffers.ContainsKey(4))
				{
					drawn.Add([MemoryMarshal.Cast<byte, MeshInstance>(draw.Buffers[1])[i]]);
					continue;
				}
				var numbers = MemoryMarshal.Cast<byte, uint>(draw.Buffers[3].AsSpan(i * 48, 48));
				Assert.Equal(new uint[10], numbers[2..].ToArray());
				drawn.Add([.. joints.AsSpan((int)numbers[number], 2)]);
			}
		}
		return drawn;
	}

	// The box follows the joints: where the entity is does not matter.
	[Fact]
	public void CulledByItsBox()
	{
		using var scene = new SkinScene();
		scene.H.CullsOnGpu(false);
		var skin = scene.Skin(Transform.FromXYZ(0, -50, 0));
		var bar = scene.Spawn(skin).Set(Transform.FromXYZ(100, 0, 0));
		scene.Frame();
		Assert.Empty(Drawn(scene.Device));
		// Bent into view.
		scene.Joint(skin, 1).Translation.Y = 50;
		scene.Frame();
		Assert.Equal(scene.Expected(skin), Assert.Single(Drawn(scene.Device)));
		// Out of it again, behind the camera.
		scene.Joint(skin, 1) = Transform.FromXYZ(0, 0, 60);
		scene.Frame();
		Assert.Empty(Drawn(scene.Device));
		bar.Set<NoFrustumCulling>();
		scene.Frame();
		Assert.Single(Drawn(scene.Device));
	}

	// Ids are used again, and places of matrices change: nothing is drawn with those of another, in no frame and not as those of the last one.
	[Fact]
	public void DespawnedFromTheMiddle()
	{
		using var scene = new SkinScene(hasPrepass: true);
		scene.H.CullsOnGpu(false);
		List<(SkinnedMesh Skin, EntityView Bar)> bars = [];
		var x = 0;
		void Add()
		{
			var skin = scene.Skin(Transform.FromXYZ(x++ * 0.1f - 1, 0, 0));
			bars.Add((skin, scene.Spawn(skin)));
		}
		void Check()
		{
			scene.Frame();
			var expected = bars.Select(bar => scene.Expected(bar.Skin)).OrderBy(matrices => matrices[0].Origin.X).ToArray();
			foreach (var pass in new[] { "prepass", "camera pass" })
				Assert.Equal(expected, Drawn(scene.Device, pass).OrderBy(matrices => matrices[0].Origin.X));
			// None of them ever moved.
			Assert.Equal(Drawn(scene.Device, "prepass"), Drawn(scene.Device, "prepass", number: 1));
		}
		for (var i = 0; i < 6; i++)
			Add();
		Check();
		Check();
		for (var i = 0; i < 4; i++)
		{
			var (skin, bar) = bars[2];
			bars.RemoveAt(2);
			// In any order.
			foreach (var id in i % 2 == 0 ? [bar.ID, .. skin.Joints.Reverse()] : (ulong[])[.. skin.Joints.Reverse(), bar.ID])
				scene.World.Delete(id);
			if (i > 1)
				Add();
			if (i == 3)
				Add();
			Check();
			Check();
		}
		// A joint alone: its character is not drawn, the others are.
		scene.World.Delete(bars[1].Skin.Joints[1]);
		bars.RemoveAt(1);
		Check();
		Assert.Empty(scene.H.Errors);
	}

	[Theory]
	[BothWays]
	public void ManyAreOneDraw(bool isOnGpu)
	{
		using var scene = new SkinScene(hasPrepass: true);
		scene.H.CullsOnGpu(isOnGpu);
		scene.World.Entity().Set(Transform.FromXYZ(3, 4, 5).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new SpotLight { ShadowMapsEnabled = true });
		var skins = Enumerable.Range(0, 100).Select(i => scene.Skin(Transform.FromXYZ(i % 10 * 0.1f, 0, i / 10 * -0.1f))).ToArray();
		foreach (var skin in skins)
			scene.Spawn(skin);
		for (var i = 0; i < 2; i++)
			scene.Frame();
		Assert.Empty(scene.H.Errors);
		foreach (var pass in new[] { "shadow pass", "prepass", "camera pass" })
		{
			var draw = Assert.Single(scene.Device.Drawn, draw => scene.Device.Passes[draw.Pass] == pass && draw.Buffers.ContainsKey(4));
			if (isOnGpu)
				Assert.Equal(1, draw.Indirect!.Value.Count);
			else
				Assert.Equal((100, 100), (draw.Instances, Drawn(scene.Device, pass).Select(matrices => matrices[0].Origin).Distinct().Count()));
		}
	}

	[Theory]
	[BothWays(false)]
	[BothWays(true)]
	public void MoreCharactersAtOnce(bool hasPrepass, bool isOnGpu)
	{
		using var scene = new SkinScene(hasPrepass);
		scene.H.CullsOnGpu(isOnGpu);
		List<SkinnedMesh> skins = [];
		void Add(int i)
		{
			skins.Add(scene.Skin(Transform.FromXYZ(i * 0.001f, 0, 0)));
			scene.Spawn(skins[^1]);
		}
		Add(0);
		scene.Frame();
		var version = scene.Matrices.Version;
		for (var i = 1; i <= 500; i++)
			Add(i);
		for (var frame = 0; frame < 2; frame++)
		{
			// In their frame already.
			scene.Frame();
			Assert.Equal(version + 1, scene.Matrices.Version);
			// A layout and one bind group: that of the old buffer is gone.
			Assert.Equal(2, scene.Device.Live.Count(label => label == "alpha threshold and joints"));
			Assert.True(Assert.Single(scene.Device.HoldsWhatLives("alpha threshold and joints")));
			if (!isOnGpu)
				Assert.Equal(skins.Select(scene.Expected).OrderBy(matrices => matrices[0].Origin.X), Drawn(scene.Device).OrderBy(matrices => matrices[0].Origin.X));
		}
		Assert.Empty(scene.H.Errors);
	}

	// They are two lists of one phase: in which order they were spawned says nothing.
	[Theory]
	[BothWays(false)]
	[BothWays(true)]
	public void PlainOnesBlendBeforeBentOnesAtTheSameDepth(bool isBentFirst, bool isOnGpu)
	{
		using var scene = new SkinScene();
		scene.H.CullsOnGpu(isOnGpu);
		var app = scene.H.App;
		var glass = new MeshMaterial3d<StandardMaterial> { Material = app.GetResource<Assets<StandardMaterial>>().Add(new() { AlphaMode = AlphaMode.Blend }) };
		// Both boxes have their middle at 0, 1, 0.
		var box = app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid(0.5f, 2, 0.5f));
		for (var i = 0; i < 2; i++)
		{
			if (i == 0 == isBentFirst)
				scene.Spawn(scene.Skin()).Set(glass);
			else
				scene.World.Entity().Set(Transform.FromXYZ(0, 1, 0)).Set(new Mesh3d { Mesh = box }).Set(glass);
		}
		scene.Frame();
		Assert.Equal([false, true], scene.Device.Drawn.Where(draw => scene.Device.Passes[draw.Pass] == "camera pass").Select(draw => draw.Buffers.ContainsKey(4)));
		Assert.Empty(scene.H.Errors);
	}

	// What the GPU refuses is reported once, the cube is drawn all the same, and the bars again when it takes it.
	[Theory]
	[BothWays("joint matrices")]
	[BothWays("alpha threshold and joints")]
	[BothWays("skins of 3D meshes blended")]
	[InlineData("3D meshes before", false)]
	[InlineData("culled meshes before", true)]
	public void Refused(string label, bool isOnGpu)
	{
		using var scene = new SkinScene();
		scene.H.CullsOnGpu(isOnGpu);
		var app = scene.H.App;
		scene.World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }).Set(new MeshMaterial3d<StandardMaterial> { Material = scene.Material });
		var glass = app.GetResource<Assets<StandardMaterial>>().Add(new() { AlphaMode = AlphaMode.Blend });
		void Add()
		{
			scene.Spawn(scene.Skin());
			scene.Spawn(scene.Skin()).Set(new MeshMaterial3d<StandardMaterial> { Material = glass });
		}
		Add();
		var asks = 0;
		scene.Device.Refuses = asked =>
		{
			asks += asked == label ? 1 : 0;
			return asked == label;
		};
		(int Plain, int Bent) Draws()
		{
			var draws = scene.Device.Drawn.Where(draw => scene.Device.Passes[draw.Pass] == "camera pass").ToArray();
			return (draws.Count(draw => !draw.Buffers.ContainsKey(4)), draws.Count(draw => draw.Buffers.ContainsKey(4)));
		}
		for (var i = 0; i < 3; i++)
		{
			scene.Frame();
			Assert.Equal((1, label switch { "skins of 3D meshes blended" => 1, "3D meshes before" => 1, "culled meshes before" => 2, _ => 0 }), Draws());
		}
		Assert.InRange(scene.H.Errors.Count, 1, 2);
		Assert.Equal(label, scene.H.Errors[0].Source);
		var errors = scene.H.Errors.Count;
		// One for both materials, not again in each frame.
		if (label == "alpha threshold and joints")
			Assert.Equal(1, asks);

		scene.Device.Refuses = null;
		// More than there was room for: another buffer.
		for (var i = 0; i < 30; i++)
			Add();
		scene.Frame();
		Assert.Equal(1, Draws().Plain);
		Assert.InRange(Draws().Bent, 2, 32);
		Assert.Equal(errors, scene.H.Errors.Count);
	}

	[Theory]
	[InlineData(false, true, true)]
	[InlineData(true, false, true)]
	[InlineData(true, true, false)]
	[InlineData(false, false, false)]
	public void WithLessOfADevice(bool hasPrepass, bool hasCompute, bool hasIndirect)
	{
		using var scene = new SkinScene();
		(scene.Device.HasPrepass, scene.Device.HasCompute, scene.Device.HasIndirect) = (hasPrepass, hasCompute, hasIndirect);
		scene.H.CullsOnGpu(true);
		var skin = scene.Skin();
		scene.Spawn(skin);
		scene.Frame();
		var isOnGpu = hasCompute && hasIndirect;
		Assert.Equal(isOnGpu, scene.H.Render.App.GetResource<BentMeshes<StandardMaterial>>().Drawer.IsOnGpu);
		if (isOnGpu)
			Assert.Single(scene.Device.Drawn, draw => draw.Buffers.ContainsKey(4));
		else
			Assert.Equal(scene.Expected(skin), Assert.Single(Drawn(scene.Device)));
		Assert.Empty(scene.H.Errors);
	}
}
