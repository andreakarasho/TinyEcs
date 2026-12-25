using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The prepass of 3D cameras with effects, and the main pass that goes on with its depth. The effect is a <see cref="MotionBlur"/> unless said.</summary>
public sealed class PrepassTests : LitScene
{
	/// <summary>A colour, with or without holes, on a mesh that its own vertex shader bends.</summary>
	private struct Bent : IMaterial<Bent>
	{
		public Vector4 Color;

		public AlphaMode AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Vertex = """
			#import tinyecs::mesh3d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var bent = in;
				bent.position += in.normal * sin(in.position.y * 9.0 + in.position.x * 7.0) * 0.1;
				return mesh3d_vertex(bent);
			}
			""";

		public const string Fragment = """
			#import tinyecs::pbr
			@group(2) @binding(0) var<uniform> color: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return main_pass_post_lighting_processing(pbr_input_new(), color * vec4f(0.5 + 0.5 * in.world_normal, 1));
			}
			""";
	}

	/// <summary>All that settles a depth in its own way, close together and cutting each other, for two cameras of 256 pixels, one with a viewport.</summary>
	private static (RenderHarness, EntityView[] Cameras) Resting(Msaa msaa, bool isHdr)
	{
		var h = new RenderHarness(256, 256, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var (app, world) = (h.App, h.App.GetWorld());
		app.AddPlugin(new MaterialPlugin<Bent>
		{
			VertexShader = h.Shaders.Add(new() { ImportName = "test::bent_vertex", Source = Bent.Vertex }),
			FragmentShader = h.Shaders.Add(new() { ImportName = "test::bent", Source = Bent.Fragment }),
		});
		void Add<T>(Mesh mesh, T material, Transform at) where T : struct, IMaterial<T> => world.Entity().Set(at)
			.Set(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(mesh) }).Set(new MeshMaterial3d<T> { Material = app.GetResource<Assets<T>>().Add(material) });
		static Transform Turned(float x, float y, float z, float yaw, float pitch, float scale = 1)
			=> new() { Translation = new(x, y, z), Rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0.3f), Scale = new(scale) };

		var holes = h.Images.Add(new Image { Width = 8, Height = 8, Data = [.. Enumerable.Range(0, 64).SelectMany(i => (byte[])[200, (byte)(i * 4), 90, (byte)(i % 3 * 127)])] });
		Add<StandardMaterial>(Mesh.Cuboid(), Color.Srgb(0.8f, 0.3f, 0.2f), Turned(-1.2f, 0.7f, 0, 0.6f, 0.4f));
		Add<StandardMaterial>(Mesh.Sphere(0.8f, 12), Color.Srgb(0.2f, 0.7f, 0.3f), Turned(0.4f, 0.3f, -0.4f, 0.2f, 0.1f));
		Add(Mesh.Plane3d(9, 9), new StandardMaterial { BaseColor = Color.Srgb(0.6f, 0.6f, 0.7f) }, Turned(0, -0.3f, 0, 0.3f, 0.2f));
		Add(Mesh.Plane3d(9, 9), new StandardMaterial { BaseColor = Color.Srgb(0.7f, 0.6f, 0.2f), CullMode = CullMode.None }, Turned(0, -0.3f, -1, 1.3f, 0.21f));
		Add<StandardMaterial>(Mesh.Torus(0.3f, 0.7f), Color.Srgb(0.3f, 0.3f, 0.9f), Turned(1.4f, 0.8f, 0.2f, 0.5f, 1) with { Scale = new(-1, 1.2f, 0.8f) });
		Add(Mesh.Cuboid(), new StandardMaterial { BaseColor = Color.Srgb(0.1f, 0.9f, 0.9f, 0) }, Turned(0.3f, 1.5f, -0.5f, 0.8f, 0.3f, 0.8f));
		// Each in the same place as another one: which of them shows is a matter of the last bit.
		foreach (var bias in new[] { 0, -100, 100 })
			Add(Mesh.Rectangle(1.2f, 0.8f), new StandardMaterial { BaseColor = Color.Srgb(0.5f + bias / 250f, 0.2f, 0.5f), DepthBias = bias }, Turned(-0.3f + bias / 400f, 0.2f, 1.2f, 0.4f, -0.3f));
		Add(Mesh.Cuboid(), new StandardMaterial { BaseColorTexture = holes, AlphaMode = AlphaMode.Mask(0.4f), CullMode = CullMode.None }, Turned(-1, -0.2f, 1.1f, 0.5f, 0.6f, 0.9f));
		Add<StandardMaterial>(Mesh.Cuboid(), Color.Srgb(0.9f, 0.9f, 0.9f), Turned(-1.1f, -0.2f, 0.3f, 0.2f, 0.6f, 0.7f));
		Add(Mesh.Sphere(0.6f, 20), new Bent { Color = Vector4.One }, Turned(1.1f, -0.2f, 1, 0.4f, 0.2f));
		Add(Mesh.Sphere(0.4f, 8), new Bent { Color = Vector4.One, AlphaMode = AlphaMode.Mask(0.5f) }, Turned(0.3f, -0.3f, 1.7f, 0.4f, 0.2f));
		world.Entity().Set(Towards(1, 3, 2)).Set(new DirectionalLight { Illuminance = 2000 });

		EntityView Camera(int order, Transform at, Viewport? viewport) => world.Entity().Set(at).Set(new Camera3d()).Set(msaa)
			.Set(new Camera { Order = order, ClearColor = ClearColorConfig.Custom(Color.Srgb(0.1f, 0.1f, 0.2f)), Viewport = viewport, Target = new() { Image = h.Target } });
		EntityView[] cameras = [Camera(0, Towards(0.5f, 1.5f, 5), null), Camera(1, Towards(-3, 2, 4), new() { X = 150, Y = 7, Width = 99, Height = 71 })];
		if (isHdr)
			Array.ForEach(cameras, camera => camera.Set<Hdr>());
		return (h, cameras);
	}

	// Finds depths that differ between the two passes.
	[GpuTheory]
	[InlineData(Msaa.Off, false)]
	[InlineData(Msaa.Off, true)]
	[InlineData(Msaa.Sample4, false)]
	[InlineData(Msaa.Sample4, true)]
	// As TAA moves the picture in its fourth frame, and in its fifth.
	[InlineData(Msaa.Off, false, 3)]
	[InlineData(Msaa.Off, false, 4)]
	public void RestingPictureStaysTheSame(Msaa msaa, bool isHdr, int jitter = 0)
	{
		var (h, cameras) = Resting(msaa, isHdr);
		using var used = h;
		h.Render.App.AddSystem((Res<ExtractedViews> views) =>
		{
			foreach (ref var view in CollectionsMarshal.AsSpan(views.Value.Views))
				view.Jitter = EffectMath.Jitter[jitter] * new Vector2(2, -2) / new Vector2(view.Viewport.Width, view.Viewport.Height);
		}).InStage(RenderSteps.PrepareViews).After(ViewSets.Cameras).Before(ViewSets.Upload).Build();
		h.Frame();
		h.Frame();
		var expected = h.Render.ReadImage(h.Target);
		Array.ForEach(cameras, camera => camera.Set(new MotionBlur()));
		h.Frame();
		Assert.Empty(h.Errors);
		var prepasses = h.Render.App.GetResource<Prepasses>();
		Assert.Equal((true, true), (prepasses[0].Exists, prepasses[1].Exists));
		var got = h.Render.ReadImage(h.Target);
		var wrong = Enumerable.Range(0, 256 * 256).Where(i => !expected.AsSpan(i * 4, 4).SequenceEqual(got.AsSpan(i * 4, 4))).ToArray();
		Assert.True(wrong.Length == 0, $"{wrong.Length} pixels differ: " + string.Join(", ", wrong.Take(9).Select(i =>
			$"({i % 256}, {i / 256}) {string.Join(' ', expected.Skip(i * 4).Take(4))} => {string.Join(' ', got.Skip(i * 4).Take(4))}")));
		// It shows something.
		Assert.True(expected.Chunk(4).Select(p => (p[0], p[1], p[2])).Distinct().Count() > 1000);
	}

	private EntityView Seen => World.Entity(_camera);

	private byte[] Picture()
	{
		Frame();
		return _h.Render.ReadImage(_h.Target);
	}

	private Handle<Mesh> Large(bool hasTangents = false)
	{
		var mesh = Mesh.Rectangle(6, 6);
		if (hasTangents)
			mesh.GenerateTangents();
		return Meshes.Add(mesh);
	}

	private static Transform Turned(Vector3 axis, float degrees, float z = 0) => At(0, 0, z) with { Rotation = Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180) };

	private static void IsAbout(Vector3 expected, Vector3 got) => Assert.True((expected - got).Length() < 0.0025f, $"expected {expected}, got {got}");

	private static readonly Vector3 s_slanted = new(0, 0.5f, MathF.Sqrt(3) / 2);

	[GpuTheory]
	[InlineData(Msaa.Off, false)]
	[InlineData(Msaa.Sample4, false)]
	[InlineData(Msaa.Off, true)]
	public void Normals(Msaa msaa, bool isOrthographic)
	{
		Seen.Set(msaa).Set(new MotionBlur());
		if (isOrthographic)
			Seen.Set(new Projection { Near = 0.1f, Far = 100, Scale = 0.05f }); // 3.2 m
		var probe = new PrepassProbe(_h);
		var picture = _h.Images.Add(Image.FromPixels(1, 1, [200, 90, 220, 255], ImageFormat.Rgba8Unorm));
		var tilt = Vector3.Normalize(new Vector3(200, 90, 220) / 255 * 2 - Vector3.One);
		StandardMaterial bothSides = new() { CullMode = CullMode.None, DoubleSided = true };
		foreach (var (transform, material, expected) in new[]
		{
			(new Transform(), new StandardMaterial(), Vector3.UnitZ),
			(Turned(Vector3.UnitX, -30), new StandardMaterial(), s_slanted),
			// From behind.
			(Turned(Vector3.UnitX, 150), bothSides, s_slanted),
			(new Transform(), new StandardMaterial { NormalMapTexture = picture }, tilt),
			(Turned(Vector3.UnitX, -30), new StandardMaterial { NormalMapTexture = picture, FlipNormalMapY = true },
				Vector3.Transform(tilt * new Vector3(1, -1, 1), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 6))),
		})
		{
			var wall = Spawn(Large(hasTangents: true), material, transform);
			Frame();
			Assert.True(probe.IsDrawn());
			IsAbout(expected, probe.Normal());
			IsAbout(expected, probe.Normal(5, 50));
			Assert.Equal(Vector2.Zero, probe.Motion());
			World.Delete(wall);
		}
		Frame();
		Assert.Equal((false, 0), (probe.IsDrawn(), probe.Depth()));
	}

	/// <summary>Only the camera moves it.</summary>
	[GpuTheory]
	[BothWays]
	public void WhatHasALightmapStandsStill(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Seen.Set(new MotionBlur());
		var probe = new PrepassProbe(_h);
		var wall = Spawn(Large(), new StandardMaterial());
		foreach (var hasLightmap in new[] { false, true })
		{
			if (hasLightmap)
				World.Entity(wall).Set(new Lightmap());
			Frame();
			Frame();
			World.Get<Transform>(wall).Translation.X += 0.1f;
			Frame();
			Assert.True(probe.IsDrawn());
			Assert.Equal(!hasLightmap, probe.Motion().X != 0);
		}
		World.Get<Transform>(_camera).Translation.X += 0.1f;
		_h.Frame();
		Assert.NotEqual(0, probe.Motion().X);
	}

	[GpuFact]
	public void NothingOfWhatBlends()
	{
		var probe = new PrepassProbe(_h);
		var late = new PrepassProbe(_h, set: Core3dSets.PostProcess);
		Seen.Set(new Skybox { Image = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Red)) });
		Spawn(Meshes.Add(Mesh.Rectangle(1, 6)), Unlit(Color.Srgb(1, 0, 0, 0.5f)) with { AlphaMode = AlphaMode.Blend }, At(-1, 0, 0));
		Spawn(Meshes.Add(Mesh.Rectangle(1, 6)), Unlit(Color.Srgb(0, 0.5f, 0, 0.5f)) with { AlphaMode = AlphaMode.Add }, At(1, 0, 0));
		_h.Spawn(new Quad { Size = new(0.5f), Phase = QuadPhase.Opaque });
		var expected = Picture();
		Assert.False(probe.Exists);
		Seen.Set(new MotionBlur());
		Assert.Equal(expected, Picture());
		foreach (var x in new[] { 3, 16, 32, 48 })
			Assert.Equal((false, 0f), (probe.IsDrawn(x), probe.Depth(x)));
		// The effects after the main pass know how far away that is, though not how it moves.
		Assert.False(late.IsDrawn());
		Assert.Equal(0.1f / 5, late.Depth(), 1e-6);
		Assert.Equal(0, late.Depth(16));
	}

	/// <summary>White at the right half of the mesh, and nothing at the left. Red where it knows of no shadows, and blue where it knows of no occlusion.</summary>
	private struct Half : IMaterial<Half>
	{
		public AlphaMode AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);

		public const string Fragment = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				var color = vec4f(1, 1, 1, step(0.5, in.uv.x));
			#ifdef NOT_SHADOW_RECEIVER
				color.r = 0.5;
			#endif
			#ifdef NO_OCCLUSION
				color.b = 0.5;
			#endif
				return apply_alpha_mode(color);
			}
			""";

		public const string Old = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) {
				prepass_alpha_discard(vec4f(1, 1, 1, step(0.5, in.uv.x)));
			}
			""";

		public const string New = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
				prepass_alpha_discard(vec4f(1, 1, 1, step(0.5, in.uv.x)));
				return tinyecs_prepass_output(in, in.world_normal);
			}
			""";
	}

	private Handle<Shader> UseHalf(string? prepass)
	{
		var shader = prepass is null ? default : _h.Shaders.Add(new() { ImportName = "test::half_prepass", Source = prepass });
		_h.App.AddPlugin(new MaterialPlugin<Half> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::half", Source = Half.Fragment }), PrepassFragmentShader = shader });
		return shader;
	}

	[GpuTheory]
	[InlineData(null, true)]
	[InlineData(Half.Old, true)]
	[InlineData(Half.New, false)]
	[InlineData(Half.New + "oops", true)]
	public void MaskIsRightWithAndWithoutPrepassShader(string? prepass, bool isLeftOut)
	{
		UseHalf(prepass);
		var probe = new PrepassProbe(_h);
		Spawn(Large(), Unlit(Color.Red), Turned(Vector3.UnitX, -30, -2));
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Half { AlphaMode = AlphaMode.Mask(0.5f) });
		var expected = Picture();
		Assert.Equal((Red, White), (Pixel(25), Pixel(40)));
		Seen.Set(new MotionBlur());
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(expected, _h.Render.ReadImage(_h.Target));
		IsAbout(s_slanted, probe.Normal(25));
		IsAbout(isLeftOut ? s_slanted : Vector3.UnitZ, probe.Normal(40));

		switch (prepass)
		{
			case Half.Old:
				var (source, error) = Assert.Single(_h.Errors);
				Assert.Contains("test::half_prepass", source);
				Assert.Contains("return tinyecs_prepass_output(in, in.world_normal);", error.Message);
				break;
			case null or Half.New:
				Assert.Empty(_h.Errors);
				break;
			default:
				Assert.Equal(2, _h.Errors.Count);
				Assert.Contains(_h.Errors, e => e.Source.Contains("test::half_prepass"));
				Assert.Contains(_h.Errors, e => e.Source == nameof(Half) && e.Error.Message.Contains("prepass"));
				break;
		}
		// Nothing is added anew each frame.
		var errors = _h.Render.Device.Errors.Count;
		_h.Frame();
		Assert.Equal(errors, _h.Render.Device.Errors.Count);
	}

	[GpuFact]
	public void MaskIsDrawnInThePrepassOnceItsShaderIsMended()
	{
		var shader = UseHalf(Half.Old);
		var probe = new PrepassProbe(_h);
		Seen.Set(new MotionBlur());
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Half { AlphaMode = AlphaMode.Mask(0.5f) });
		_h.Frame();
		Assert.False(probe.IsDrawn(40));
		_h.Shaders.GetMut(shader).Source = Half.New;
		_h.Frame();
		Assert.Equal((false, true), (probe.IsDrawn(25), probe.IsDrawn(40)));
	}

	[GpuTheory]
	[InlineData(null)]
	[InlineData(Half.Old)]
	[InlineData(Half.New)]
	public void OpaqueIsWholeInThePrepass(string? prepass)
	{
		UseHalf(prepass);
		var probe = new PrepassProbe(_h);
		Seen.Set(new MotionBlur());
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Half());
		Frame();
		foreach (var x in new[] { 25, 40 })
			Assert.Equal((White, true, 0.1f / 5), (Pixel(x), probe.IsDrawn(x), MathF.Round(probe.Depth(x), 6)));
	}

	/// <summary>Writes a depth a little farther than the mesh.</summary>
	private struct Deep : IMaterial<Deep>
	{
		public AlphaMode AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);

		public const string Fragment = """
			#import tinyecs::mesh3d
			struct Output { @location(0) color: vec4f, @builtin(frag_depth) depth: f32 }
			@fragment fn fragment(in: VertexOutput) -> Output {
				return Output(vec4f(1, 0, 0, 1), in.position.z * 0.99);
			}
			""";
	}

	// What the guide says of such a material: an opaque one is hidden by its own mesh, and so is the wall.
	[GpuFact]
	public void MaskThatWritesAFartherDepthIsDrawn()
	{
		_h.App.AddPlugin(new MaterialPlugin<Deep> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::deep", Source = Deep.Fragment }) });
		var probe = new PrepassProbe(_h);
		var late = new PrepassProbe(_h, set: Core3dSets.PostProcess);
		Seen.Set(new MotionBlur());
		Spawn(Large(), Unlit(Color.Blue), At(0, 0, -1));
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Deep { AlphaMode = AlphaMode.Mask(0.5f) });
		for (var i = 0; i < 3; i++)
			Frame();
		Assert.Equal((Red, Blue), (Pixel(), Pixel(5)));
		// The prepass has the wall there, and the effects after the main pass know the depth that was written.
		Assert.Equal(0.1f / 6, probe.Depth(), 1e-6);
		Assert.Equal(0.1f / 5 * 0.99f, late.Depth(), 1e-6);
	}

	public enum Broken { NoShader, Removed, Error, VertexError, ErrorWithoutShadows }

	public static IEnumerable<object[]> AllBroken => from broken in Enum.GetValues<Broken>() from isMask in new[] { false, true } from isHdr in new[] { false, true }
		select (object[])[broken, isMask, isHdr];

	[GpuTheory]
	[MemberData(nameof(AllBroken))]
	public void WhatTheMainPassCannotDrawHidesNothing(Broken broken, bool isMask, bool isHdr)
	{
		Handle<Shader> Add(string name, string source) => _h.Shaders.Add(new() { ImportName = name, Source = source });
		var fragment = broken == Broken.NoShader ? default : Add("test::broken", broken switch
		{
			Broken.Error => Half.Fragment + "oops",
			Broken.ErrorWithoutShadows => Half.Fragment + "\n#ifdef NOT_SHADOW_RECEIVER\noops\n#endif",
			_ => Half.Fragment,
		});
		_h.App.AddPlugin(new MaterialPlugin<Half>
		{
			FragmentShader = fragment,
			VertexShader = broken == Broken.VertexError ? Add("test::broken_vertex", "oops") : default,
			PrepassFragmentShader = isMask ? Add("test::half_prepass", Half.New) : default,
		});
		if (broken == Broken.Removed)
			_h.Shaders.Remove(fragment);
		if (isHdr)
			Seen.Set<Hdr>();
		Seen.Set(new MotionBlur());
		var probe = new PrepassProbe(_h);
		// Without a light that casts there is no NOT_SHADOW_RECEIVER.
		Light(new SpotLight { ShadowMapsEnabled = true }, Towards(0, 0, 3));
		Spawn(Large(), Unlit(Color.Red), At(0, 0, -2));
		World.Entity(Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Half { AlphaMode = isMask ? AlphaMode.Mask(0.5f) : AlphaMode.Opaque })).Set<NotShadowReceiver>();
		_h.Frame();
		_h.Frame();
		Assert.Equal((true, Red), (probe.Exists, Pixel(40)));
		Assert.Equal(0.1f / 7, probe.Depth(40), 1e-6);
		var errors = _h.Errors.Count;
		Assert.Equal(broken != Broken.Removed, errors > 0);
		Seen.Unset<MotionBlur>();
		_h.Frame();
		Assert.Equal((Red, errors), (Pixel(40), _h.Errors.Count));
	}

	[Theory]
	[BothWays("lights", true, 3)] // the sky, the blur, and the picture over the output
	[BothWays("material", true, 3)]
	[InlineData("3D meshes before", true, 5, false)] // the two cubes as well, but not in the prepass; that of the GPU is in RefusedPipelineOrBuffer
	[BothWays("prepass uniforms", false, 3)]
	[BothWays("prepass", false, 3)]
	public void WhatIsRefusedHidesNothing(string label, bool hasPrepass, int draws, bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, _) = Blank(device, isOnGpu);
		using var used = h;
		device.Refuses = made => made == label;
		h.Frame();
		h.Frame();
		Assert.Equal(hasPrepass ? s_with : s_without, device.PassesBut(isOnGpu));
		Assert.Equal(draws, device.Draws);
		Assert.Equal(hasPrepass, h.Render.App.GetResource<Prepasses>()[0].Exists);
		Assert.Contains(h.Errors, e => e.Source == label);
		Assert.Empty(device.Mistakes);
	}

	// Ambient occlusion is of what the prepass has.
	[GpuTheory]
	[InlineData(Half.Old)]
	[InlineData(Half.New)]
	public void WhatIsLeftOutKnowsOfNoOcclusion(string prepass)
	{
		UseHalf(prepass);
		Light(new SpotLight { ShadowMapsEnabled = true }, Towards(0, 0, 3));
		var mask = Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Half { AlphaMode = AlphaMode.Mask(0.5f) });
		(bool IsShadowed, bool HasOcclusion) Defined()
		{
			_h.Frame();
			var (r, _, b, _) = Pixel(40);
			return (r == 255, b == 255);
		}
		Assert.Equal((true, true), Defined());
		Seen.Set(new ScreenSpaceAmbientOcclusion());
		Assert.Equal((true, prepass == Half.New), Defined());
		World.Entity(mask).Set<NotShadowReceiver>();
		Assert.Equal((false, prepass == Half.New), Defined());
		Seen.Unset<ScreenSpaceAmbientOcclusion>();
		Assert.Equal((false, true), Defined());
	}

	// As it was before there was a prepass.
	private const string OldStandard = """
		#import tinyecs::mesh3d
		struct StandardMaterialUniform {
			base_color: vec4f,
			emissive: vec4f,
			reflectance: vec3f,
			perceptual_roughness: f32,
			uv_transform: mat3x2f,
		}
		@group(2) @binding(0) var<uniform> material: StandardMaterialUniform;
		@group(2) @binding(1) var base_color_texture: texture_2d<f32>;
		@group(2) @binding(2) var base_color_sampler: sampler;

		@fragment fn fragment(in: VertexOutput) {
			let uv = material.uv_transform * vec3f(in.uv, 1);
			prepass_alpha_discard(material.base_color * in.color * textureSample(base_color_texture, base_color_sampler, uv));
		}
		""";

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void ShadowsStayTheSame(bool isStandard)
	{
		var shader = UseHalf(Half.New);
		_h.App.GetResource<DirectionalLightShadowMap>().Size = 64;
		Light(new SpotLight { ShadowMapsEnabled = true, OuterAngle = 0.5f }, Towards(0.3f, 0.2f, 3));
		var holes = Picture(4, 4, [.. Enumerable.Range(0, 16).SelectMany(i => (byte[])[255, 255, 255, (byte)(i % 3 * 100)])]);
		foreach (var alpha in new[] { AlphaMode.Mask(0.5f), AlphaMode.Blend })
		{
			var mesh = Meshes.Add(Mesh.UvSphere(1));
			var caster = isStandard ? Spawn(mesh, new StandardMaterial { BaseColorTexture = holes, AlphaMode = alpha }) : Spawn(mesh, new Half { AlphaMode = alpha });
			if (isStandard)
				shader = Enumerable.Range(0, _h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(s => _h.Shaders.TryGet(s, out var found) && found.ImportName == "tinyecs::standard_material_prepass");
			var source = _h.Shaders.GetMut(shader).Source;
			var got = ShadowMap();
			_h.Shaders.GetMut(shader).Source = isStandard ? OldStandard : Half.Old;
			Assert.Equal(ShadowMap(), got);
			_h.Shaders.GetMut(shader).Source = source;
			// With holes and without.
			Assert.InRange(got.Count(depth => depth != 0), 200, 64 * 64 - 200);
			World.Delete(caster);
		}

		uint[] ShadowMap()
		{
			Frame();
			var device = _h.Render.Device;
			var texture = device.CreateTexture("shadow probe", new(64, 64, BitProbe.Format, TextureUsage.Target | TextureUsage.CopySource));
			var view = device.CreateView("shadow probe", texture, new(BitProbe.Format));
			device.BeginFrame();
			BitProbe.Draw(device, view, "@group(0) @binding(0) var maps: texture_depth_2d_array;", "bitcast<u32>(textureLoad(maps, at, 0, 0))",
				[new(0, BindingKind.DepthTextureArray, ShaderStages.Fragment)], [new(0, _h.Render.App.GetResource<ShadowMaps>().Flat.All)]);
			Assert.True(device.SubmitFrame());
			var bits = BitProbe.Read(device, texture, 64, 64);
			device.Release(view);
			device.Release(texture);
			return bits;
		}
	}

	[Theory]
	[InlineData("@fragment fn fragment(in: VertexOutput) -> X { }", true)]
	[InlineData("fn fragment()->X{}", true)]
	[InlineData("fn fragment(\n\t@location(0) a: f32,\n\t@builtin(position) b: vec4f,\n)\n\t-> @location(0) vec4f\n{ }", true)]
	[InlineData("fn /* it */ fragment (a: f32 /* ) { */) // so\n -> @location(0)\n@interpolate(flat) u32 {}", true)]
	[InlineData("fn fragment(in: X) { }", false)]
	[InlineData("fn fragment(in: X) /* -> Y */ { }", false)]
	[InlineData("fn fragment(in: X) // -> Y\n{ let a = 1; }", false)]
	[InlineData("fn other() -> X { }\nfn fragment() { }", false)]
	[InlineData("fn fragment_of() -> X { }\nfn my_fragment() -> X { }\nfn fragment() { other(); }\nfn other() -> X { return fragment(); }", false)]
	[InlineData("fn other() { }\nfn fragment() -> X { }", true)]
	[InlineData("// fn fragment() { }\n/* /* */ fn fragment() { } */fn fragment() -> X { }", true)]
	[InlineData("fn fragment(", false)]
	[InlineData("// fragment", false)]
	[InlineData("", false)]
	public void ReturnsSomething(string source, bool expected) => Assert.Equal(expected, ShaderPreprocessor.ReturnsSomething(source, "fragment"));

	/// <summary>Two cubes, one before the other, with a device that draws nothing. The camera is without <see cref="Msaa"/>.</summary>
	private static (RenderHarness, EntityView Camera) Blank(BlankDevice device, bool isOnGpu, bool hasEffect = true)
	{
		var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.CullsOnGpu(isOnGpu);
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = h.Target } });
		if (hasEffect)
			camera.Set(new MotionBlur());
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		foreach (var z in new[] { 0, -2 })
			world.Entity().Set(At(0, 0, z)).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
		return (h, camera);
	}

	private static readonly string[] s_without = ["camera pass", "clear pass", "blit pass"], s_with = ["prepass", "camera pass", "motion blur", "clear pass", "blit pass"];

	[Theory]
	[BothWays]
	public void HiddenIsNotLit(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		h.Frame();
		h.Frame();
		Assert.Equal(isOnGpu ? ["mesh culling", .. s_with] : s_with, device.Passes);
		Assert.Equal(["camera pass"], device.DepthLoads);
		// Good for one pass.
		Assert.False(h.Render.App.GetResource<CameraTextures>().Get(h.Render.App.GetResource<ExtractedViews>().Views[0]).HasDepth);
		// Each cube twice, the sky, the blur, and the picture over the output.
		Assert.Equal(7, device.Draws);
		camera.Unset<MotionBlur>();
		h.Frame();
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		Assert.Empty(device.DepthLoads);
		Assert.Equal(3, device.Draws);
		Assert.Empty(device.Mistakes);
		Assert.Empty(h.Errors);
	}

	// Two probes, as the effects will read: before the main pass, and after it.
	[Theory]
	[BothWays]
	public void DepthIsKeptForWhatReadsIt(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		_ = new PrepassProbe(h);
		_ = new PrepassProbe(h, set: Core3dSets.PostProcess);
		h.Frame();
		foreach (var msaa in new[] { Msaa.Off, Msaa.Sample4 })
		{
			camera.Set(msaa);
			h.Frame();
			Assert.Equal(["prepass", "bit probe", "camera pass", "motion blur", "bit probe", "clear pass", "blit pass"], device.PassesBut(isOnGpu));
		}
		Assert.Empty(device.Mistakes);
		Assert.Empty(h.Errors);
	}

	[Theory]
	[BothWays]
	public void WithoutCanPrepass(bool isOnGpu)
	{
		var device = new BlankDevice { HasPrepass = false };
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		camera.Set(new DepthOfField()).Set(new TemporalAntiAliasing()).Set(new ScreenSpaceAmbientOcclusion()).Set(Msaa.Sample4);
		for (var i = 0; i < 3; i++)
			h.Frame();
		var message = Assert.Single(h.Errors).Error.Message;
		foreach (var effect in new[] { nameof(MotionBlur), nameof(DepthOfField), nameof(TemporalAntiAliasing), nameof(ScreenSpaceAmbientOcclusion) })
			Assert.Contains(effect, message);
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays("prepass normal")]
	[BothWays("prepass normal view")]
	[BothWays("prepass motion")]
	[BothWays("prepass motion view")]
	public void RefusedPrepassTexture(string label, bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		var asked = 0;
		device.Refuses = made => made == label && asked++ >= 0;
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal((label, 1), (Assert.Single(h.Errors).Source, asked));
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		// It is tried again once it was not wanted for a frame.
		device.Refuses = null;
		camera.Unset<MotionBlur>();
		h.Frame();
		camera.Set(new MotionBlur());
		h.Frame();
		Assert.Equal(s_with, device.PassesBut(isOnGpu));
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays]
	public void DepthThatShadersReadIsRefused(bool isOnGpu)
	{
		var device = new BlankDevice();
		var asked = 0;
		device.Refuses = made => made == "camera depth" && asked++ == 0;
		var (h, _) = Blank(device, isOnGpu);
		using var used = h;
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(("camera depth", 2), (Assert.Single(h.Errors).Source, asked));
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays]
	public void FourSamplesAreReported(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu, hasEffect: false);
		using var used = h;
		var prepasses = h.Render.App.GetResource<Prepasses>();
		// What a camera has that says nothing of it.
		camera.Set(new TemporalAntiAliasing()).Set(new ScreenSpaceAmbientOcclusion()).Set(Msaa.Sample4);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal(2, h.Errors.Count);
		foreach (var effect in new[] { nameof(TemporalAntiAliasing), nameof(ScreenSpaceAmbientOcclusion) })
			Assert.Single(h.Errors, e => e.Error.Message.Contains(effect) && e.Error.Message.Contains("Msaa.Off"));
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		Assert.False(prepasses.IsWanted);

		// The other two do not mind.
		camera.Set(new MotionBlur()).Set(new DepthOfField());
		h.Frame();
		Assert.True(prepasses[0] is { Exists: true, Samples: 4, Occlusion: null, HasTaa: false, MotionBlur: not null, DepthOfField: not null });
		camera.Set(Msaa.Off);
		h.Frame();
		Assert.True(prepasses[0] is { Exists: true, Samples: 1, Occlusion: not null, HasTaa: true, MotionBlur: not null, DepthOfField: not null });
		Assert.Equal(2, h.Errors.Count);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void DefaultsAreThoseOfBevy()
	{
		ScreenSpaceAmbientOcclusion occlusion = new();
		Assert.Equal((0.7285f, 0.25f), (occlusion.Radius, occlusion.ConstantObjectThickness));
		static (int, int) Of(ScreenSpaceAmbientOcclusionQualityLevel level) => (level.Slices, level.Samples);
		Assert.Equal([(3, 3), (3, 3), (1, 2), (2, 2), (9, 3), (5, 7), (32, 16)], (List<(int, int)>)[Of(occlusion.QualityLevel), Of(ScreenSpaceAmbientOcclusionQualityLevel.High),
			Of(ScreenSpaceAmbientOcclusionQualityLevel.Low), Of(ScreenSpaceAmbientOcclusionQualityLevel.Medium), Of(ScreenSpaceAmbientOcclusionQualityLevel.Ultra),
			Of(ScreenSpaceAmbientOcclusionQualityLevel.Custom(5, 7)), Of(ScreenSpaceAmbientOcclusionQualityLevel.Custom(99, 99))]);
		Assert.True(new TemporalAntiAliasing().Reset);
		MotionBlur blur = new();
		Assert.Equal((0.5f, 1), (blur.ShutterAngle, blur.Samples));
		DepthOfField lens = new();
		Assert.Equal((DepthOfFieldMode.Gaussian, 10, 0.01866f, 1, 64, float.PositiveInfinity),
			(lens.Mode, lens.FocalDistance, lens.SensorHeight, lens.ApertureFStops, lens.MaxCircleOfConfusionDiameter, lens.MaxDepth));
	}

	[Theory]
	[BothWays]
	public void NonsenseSwitchesTheEffectOff(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu, hasEffect: false);
		using var used = h;
		var prepasses = h.Render.App.GetResource<Prepasses>();
		void Is<T>(bool isOn, T effect, float value = 0, [CallerArgumentExpression(nameof(effect))] string what = "") where T : struct
		{
			camera.Set(effect);
			h.Frame();
			Assert.True(isOn == prepasses[0].Exists, $"{what} with {value}");
			Assert.Equal(isOn, prepasses.IsWanted);
			camera.Unset<T>();
		}
		foreach (var (value, isOn) in new[] { (1, true), (float.NaN, false), (float.PositiveInfinity, false), (float.NegativeInfinity, false), (0, false), (-1, false) })
		{
			Is(isOn, new ScreenSpaceAmbientOcclusion { Radius = value }, value);
			Is(isOn, new ScreenSpaceAmbientOcclusion { ConstantObjectThickness = value }, value);
			Is(isOn, new MotionBlur { ShutterAngle = value }, value);
			Is(isOn, new DepthOfField { FocalDistance = value }, value);
			Is(isOn, new DepthOfField { SensorHeight = value }, value);
			Is(isOn, new DepthOfField { ApertureFStops = value }, value);
			Is(isOn, new DepthOfField { MaxCircleOfConfusionDiameter = value }, value);
			Is(isOn || float.IsPositiveInfinity(value), new DepthOfField { MaxDepth = value }, value);
		}
		foreach (var count in new[] { 0, -1 })
		{
			Is(false, new MotionBlur { Samples = count });
			Is(false, new ScreenSpaceAmbientOcclusion { QualityLevel = ScreenSpaceAmbientOcclusionQualityLevel.Custom(count, 2) });
			Is(false, new ScreenSpaceAmbientOcclusion { QualityLevel = ScreenSpaceAmbientOcclusionQualityLevel.Custom(2, count) });
		}
		// An orthographic view has no lens, and may have the others.
		camera.Set(new Projection { Near = 0.1f });
		Is(false, new DepthOfField());
		Is(true, new MotionBlur());
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void OnACamera2dNothingHappens()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.App.GetWorld().Entity(h.Camera).Set(new MotionBlur()).Set(new DepthOfField()).Set(new TemporalAntiAliasing()).Set(new ScreenSpaceAmbientOcclusion());
		h.Frame();
		h.Frame();
		Assert.Equal(s_without, device.Passes);
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[GpuFact]
	public void CamerasOfOneSize()
	{
		// Each a half of the picture; the second one sees the cube from another side.
		Seen.Get<Camera>().Viewport = new() { Width = 32, Height = 64 };
		var second = World.Entity(SpawnCamera(Towards(3, 2, 4), 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		Cube(new() { BaseColor = Color.Srgb(0.8f, 0.4f, 0.2f) });
		Spawn(Large(), Unlit(Color.Blue), At(0, 0, -2));
		Light(new DirectionalLight { Illuminance = 3000 }, Towards(1, 2, 3));
		var expected = Picture();
		var (textures, views, prepasses) = (_h.Render.App.GetResource<CameraTextures>(), _h.Render.App.GetResource<ExtractedViews>().Views, _h.Render.App.GetResource<Prepasses>());
		foreach (var camera in new[] { Seen, second })
		{
			camera.Set(new MotionBlur());
			Assert.Equal(expected, Picture());
			var is0 = camera.ID == _camera;
			Assert.Equal((is0, !is0), (prepasses[0].Exists, prepasses[1].Exists));
			Assert.NotSame(textures.Get(views[0]), textures.Get(views[1]));
			camera.Unset<MotionBlur>();
		}
	}

	[Theory]
	[BothWays]
	public void TexturesAreFreed(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		int Live(string label) => device.Live.Count(live => live == label);
		h.Frame();
		h.Frame();
		Assert.Equal((1, 1, 1), (Live("prepass normal"), Live("prepass motion"), Live("camera depth")));
		// Another size, and none.
		camera.Get<Camera>().Viewport = new() { Width = 9, Height = 5 };
		h.Frame();
		h.Frame();
		Assert.Equal((1, 1, 1), (Live("prepass normal"), Live("prepass motion"), Live("camera depth")));
		camera.Unset<MotionBlur>();
		h.Frame();
		h.Frame();
		Assert.Equal((0, 0, 1), (Live("prepass normal"), Live("prepass motion"), Live("camera depth")));
		Assert.Empty(device.Mistakes);
	}

	[GpuTheory]
	[InlineData(1, 1, Msaa.Off)]
	[InlineData(1, 1, Msaa.Sample4)]
	[InlineData(1920, 30, Msaa.Sample4)]
	public void AnySize(int width, int height, Msaa msaa)
	{
		using var h = new RenderHarness(width, height, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		h.App.GetWorld().Entity().Set(At(0, 0, 5)).Set(Tonemapping.None).Set(new Camera3d()).Set(msaa).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(500, 6)) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(Unlit(Color.Green)) });
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((Green, Green), (h.Pixel(0, 0), h.Pixel(width - 1, height - 1)));
	}

	private sealed class Thrower : IPrepassDrawer
	{
		public int Others;
		public void Prepare(int view, Span<PhaseItem> run) { }

		public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
		{
			if (pass.IsPrepass)
				throw new InvalidOperationException("no luck");
			Others++;
		}
	}

	[Theory]
	[BothWays]
	public void DrawerThatThrowsInThePrepass(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, _) = Blank(device, isOnGpu);
		using var used = h;
		var phases = h.Render.App.GetResource<RenderPhases>();
		var thrower = new Thrower();
		var number = phases.AddDrawer(thrower);
		h.Render.App.AddSystem(() => phases[0].Opaque.Add(new() { Drawer = number })).InStage(RenderSteps.Queue).Build();
		h.Frame();
		h.Frame();
		Assert.Equal((nameof(Thrower), "no luck"), (Assert.Single(h.Errors).Source, h.Errors[0].Error.Message));
		Assert.Equal(s_with, device.PassesBut(isOnGpu));
		Assert.Equal((7, 2), (device.Draws, thrower.Others));
		Assert.Empty(device.Mistakes);
	}
}
