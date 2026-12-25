using System.Numerics;
using TinyEcs.Bevy.Pbr;
using Level = TinyEcs.Bevy.Pbr.ScreenSpaceAmbientOcclusionQualityLevel;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary><see cref="ScreenSpaceAmbientOcclusion"/> of a camera, in ambient light alone unless a test says otherwise.</summary>
public sealed class AmbientOcclusionTests : LitScene
{
	private const float Radius = 0.7285f;

	private Handle<Image> _picture;
	private int _width = 64, _height = 64;

	public AmbientOcclusionTests()
	{
		_picture = _h.Target;
		Ambient.Brightness = 0.8f / LightMath.Exposure;
	}

	private EntityView Seen => World.Entity(_camera);

	private void Size(int width, int height)
	{
		(_width, _height, _picture) = (width, height, _h.Images.Add(Image.NewRenderTarget(width, height)));
		Seen.Get<Camera>().Target = new() { Image = _picture };
	}

	private byte[] Bytes()
	{
		Frame();
		return _h.Render.ReadImage(_picture);
	}

	/// <summary>The picture without the effect and with it.</summary>
	private (byte[] Without, byte[] With) Both(ScreenSpaceAmbientOcclusion? occlusion = null)
	{
		Seen.Unset<ScreenSpaceAmbientOcclusion>();
		var without = Bytes();
		Seen.Set(occlusion ?? new());
		return (without, Bytes());
	}

	/// <summary>How much of the light of each pixel is left by the effect.</summary>
	private float[] Left(ScreenSpaceAmbientOcclusion? occlusion = null)
	{
		var (without, with) = Both(occlusion);
		static float Of(byte[] pixels, int i) => Color.Srgb(0, pixels[i * 4 + 1] / 255f, 0).ToLinear().Y;
		return [.. Enumerable.Range(0, _width * _height).Select(i => Of(with, i) / Of(without, i))];
	}

	private (int X, int Y) PixelOf(Vector3 point)
	{
		var clip = Vector4.Transform(new Vector4(point, 1), _h.Render.App.GetResource<ExtractedViews>().Views[0].ClipFromWorld);
		return ((int)((clip.X / clip.W + 1) / 2 * _width), (int)((1 - clip.Y / clip.W) / 2 * _height));
	}

	/// <summary>The mean of the 5x5 pixels around a point of the world.</summary>
	private float Around(float[] pixels, float x, float y, float z)
	{
		var (px, py) = PixelOf(new(x, y, z));
		return Enumerable.Range(0, 25).Average(i => pixels[(py + i / 5 - 2) * _width + px + i % 5 - 2]);
	}

	private static StandardMaterial Chalk => new() { BaseColor = Color.Srgb(0.7f, 0.7f, 0.7f), PerceptualRoughness = 1, Reflectance = 0 };

	/// <summary>A floor and two walls that meet at the origin, seen from between them.</summary>
	private void Corner<T>(Handle<T> material) where T : struct, IMaterial<T>
	{
		var wall = Meshes.Add(Mesh.Rectangle(20, 20));
		Spawn(wall, material, At(10, 10, 0));
		Spawn(wall, material, At(0, 10, 10) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) });
		Spawn(wall, material, At(10, 0, 10) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2) });
		Seen.Set(At(4, 4, 4).LookingAt(new(0.6f, 0.4f, 0.6f), Vector3.UnitY));
	}

	private void Corner() => Corner(Standard.Add(Chalk));

	private void SeeOrthographic(float height, float near = 0.1f, float far = 1000)
		=> Seen.Set(new Projection { Near = near, Far = far, ScalingMode = ScalingMode.FixedVertical(height) });

	private Handle<Shader> ShaderOf(string name)
		=> Enumerable.Range(0, _h.Shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).First(handle => _h.Shaders.TryGet(handle, out var shader) && shader.ImportName == name);

	/// <summary>What the lights read is what <c>tinyecs::ssao</c> writes.</summary>
	private void LeaveNoise() => _h.Shaders.GetMut(ShaderOf("tinyecs::ssao_denoise")).Source = """
		@group(0) @binding(0) var noisy: texture_2d<f32>;
		@group(0) @binding(2) var written: texture_storage_2d<r32float, write>;
		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			textureStore(written, id.xy, textureLoad(noisy, id.xy, 0));
		}
		""";

	/// <summary>What the effect gives each pixel, whatever is drawn.</summary>
	private void Occlude(float visibility) => _h.Shaders.GetMut(ShaderOf("tinyecs::ssao_denoise")).Source = FormattableString.Invariant($$"""
		@group(0) @binding(2) var written: texture_storage_2d<r32float, write>;
		@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
			textureStore(written, id.xy, vec4f({{visibility}}));
		}
		""");

	[GpuFact]
	public void OpenFloor()
	{
		Size(128, 128);
		Spawn(Meshes.Add(Mesh.Rectangle(4000, 4000)), Chalk);
		List<string> wrong = [];
		foreach (var degrees in new[] { 0, 60, 80 })
		{
			foreach (var distance in new[] { 0.3f, 5, 200 })
			{
				foreach (var (height, near) in new[] { (0f, 0.1f), (0.5f, 0.1f), (4, -300), (60, 0.1f) })
				{
					foreach (var mirror in new[] { 1, -1 })
					{
						if (height > 0)
							SeeOrthographic(height, near);
						else
							Seen.Set(Projection.Perspective());
						var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
						Seen.Set(At(distance * sin * 0.6f, distance * sin * 0.8f, distance * cos).LookingAt(Vector3.Zero, Vector3.UnitY) with { Scale = new(mirror, 1, 1) });
						// The sky is above what 80 degrees show.
						var left = Left().Where(float.IsFinite).ToArray();
						Assert.True(left.Length > 5000);
						if (left.Min() < 0.98f || left.Max() > 1.02f)
							wrong.Add($"{degrees} degrees, {distance} m, {(height > 0 ? $"{height} high" : "perspective")}, {mirror}: {left.Min()} to {left.Max()}, mean {left.Average()}");
					}
				}
			}
		}
		Assert.True(wrong.Count == 0, string.Join('\n', wrong));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void CornerIsDarker(bool isOrthographic)
	{
		Size(192, 192);
		Corner();
		if (isOrthographic)
			SeeOrthographic(4.5f);
		var left = Left();
		// Along the wall, and between both.
		var places = new[] { 0.06f, 0.2f, 0.4f, 0.6f }.Select(at => Around(left, 2, 0, at)).ToArray();
		var corner = Around(left, 0.12f, 0, 0.12f);
		Assert.True(corner < 0.75f, $"{corner} in the corner");
		Assert.True(corner < places[0], $"{corner} in the corner, {places[0]} at the wall");
		for (var i = 1; i < places.Length; i++)
			Assert.True(places[i] > places[i - 1], "from the wall: " + string.Join(", ", places));
		foreach (var (x, y, z) in new (float, float, float)[] { (2 * Radius, 0, 2 * Radius), (0, 2 * Radius, 2 * Radius), (2 * Radius, 2 * Radius, 0), (1.8f, 0, 1.8f) })
			Assert.InRange(Around(left, x, y, z), 0.98f, 1.02f);
	}

	[GpuFact]
	public void LargerRadiusReachesFurther()
	{
		Size(192, 192);
		Corner();
		// How far from the wall, in metres, is it dark?
		var reaches = new[] { 0.4f, Radius, 1.5f, 3 }.Select(radius =>
		{
			var left = Left(new() { Radius = radius });
			return Enumerable.Range(1, 17).Select(i => i * 0.1f).Last(x => new[] { 1.6f, 1.8f, 2, 2.2f, 2.4f }.Average(z => Around(left, x, 0, z)) < 0.985f);
		}).ToArray();
		Assert.True(reaches[0] < reaches[1] && reaches[1] < reaches[2] && reaches[2] < reaches[3], string.Join(", ", reaches));
		Assert.True(reaches[0] < 0.4f && reaches[1] < Radius && reaches[2] < 1.5f, string.Join(", ", reaches));
	}

	[GpuFact]
	public void QualityLevels()
	{
		Size(192, 192);
		Corner();
		var places = Enumerable.Range(1, 25).Select(i => (0.02f + i % 5 * 0.12f, 0.02f + i / 5 * 0.12f)).ToArray();
		float Light(Level level)
		{
			var left = Left(new() { QualityLevel = level });
			return places.Average(at => Around(left, at.Item1, 0, at.Item2));
		}
		var best = Light(Level.Ultra);
		var levels = new[] { Level.Low, Level.Medium, Level.High }.Select(level => Light(level) / best).ToArray();
		Assert.True(levels.All(level => level is > 0.9f and < 1.1f), $"Ultra {best}, and as shares of it {string.Join(", ", levels)}");
		// More samples along a wall leave no gaps between what each of them covers.
		Assert.InRange(Light(Level.Custom(99, 99)) / best, 0.85f, 0.95f);
	}

	// Sectors are rounded outwards, as in Bevy: even something far in front of a wall covers a whole one. With more samples they are smaller.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void FaintRimAroundWhatIsFarInFront(bool isOrthographic)
	{
		Size(128, 128);
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), Chalk, At(0, 0, -3));
		Cube(Unlit(Color.Red), At(0, 0, 0.5f));
		if (isOrthographic)
			SeeOrthographic(3);
		// Red has no green, so nothing is left of it.
		foreach (var (level, least, most) in new[] { (Level.Low, 0.8f, 0.88f), (Level.High, 0.86f, 0.93f), (Level.Custom(9, 16), 0.95f, 1) })
		{
			var left = Left(new() { QualityLevel = level });
			Assert.InRange(left.Count(float.IsNaN), 1000, 10000);
			Assert.InRange(left.Where(float.IsFinite).Min(), least, most);
		}
	}

	// The normals of a ball turn away from the camera a little before its flat triangles do.
	[GpuFact]
	public void NoDarkDotsAroundABall()
	{
		Size(192, 192);
		Spawn(Meshes.Add(Mesh.UvSphere(1.5f, 24, 14)), Chalk);
		Assert.InRange(Left().Where(float.IsFinite).Min(), 0.9f, 1);
	}

	[GpuFact]
	public void LampsAreNotDimmed()
	{
		Ambient.Brightness = 0;
		Corner();
		Light(new PointLight { Intensity = 300_000 }, At(2, 3, 3));
		Light(new DirectionalLight { Illuminance = 500 }, Towards(3, 4, 2));
		var (without, with) = Both();
		Assert.True(without.Chunk(4).Select(p => p[0]).Distinct().Count() > 20);
		Assert.Equal(without, with);
	}

	private static Vector3 LinearOf(Color color) => color.ToLinear().AsVector3();

	// By the facts: of diffuse light in three colours, as a bright surface gives some of it back, and of mirrored light.
	private static (Vector3 Diffuse, float Mirrored) Dimmed(in StandardMaterial m, Vector3 n, Vector3 v, float visibility)
	{
		var c = LinearOf(m.BaseColor);
		var (a, b, k) = (2.0404f * c - new Vector3(0.3324f), -4.7951f * c + new Vector3(0.6417f), 2.7552f * c + new Vector3(0.6903f));
		var roughness = MathF.Pow(Math.Clamp(m.PerceptualRoughness, 0.089f, 1), 2);
		return (Vector3.Min(Vector3.Max(new(visibility), ((visibility * a + b) * visibility + k) * visibility), Vector3.One),
			Math.Clamp(MathF.Pow(Vector3.Dot(n, v) + visibility, MathF.Pow(2, -16 * roughness - 1)) - 1 + visibility, 0, 1));
	}

	[GpuFact]
	public void AmbientAndEnvironmentAreDimmedByTheFormulas()
	{
		Color color = Color.Srgb(0.9f, 0.6f, 0.3f);
		var wall = Wall(new());
		Seen.Set(new ScreenSpaceAmbientOcclusion());
		var map = _h.Images.Add(SkyboxTests.Even(0.5f, 0.5f, 0.5f));
		foreach (var visibility in new[] { 0.8f, 0.3f, 0.03f })
		{
			Occlude(visibility);
			foreach (var material in new StandardMaterial[]
			{
				new() { BaseColor = color, PerceptualRoughness = 1, Reflectance = 0 },
				new() { BaseColor = color, PerceptualRoughness = 0.2f, Reflectance = 1 },
				new() { BaseColor = color, PerceptualRoughness = 0.1f, Metallic = 1 },
				new() { BaseColor = color, PerceptualRoughness = 0.6f, Metallic = 0.5f },
			})
			{
				Standard.GetMut(wall) = material;
				Ambient.Brightness = 0.8f / LightMath.Exposure;
				Seen.Unset<GeneratedEnvironmentMapLight>();
				Frame();
				foreach (var x in new[] { 32, 5 })
					ShowsAbout(OfWall((n, v, _) => LightMath.Ambient(material, n, v, Color.White, Ambient.Brightness) * Dimmed(material, n, v, visibility).Diffuse, x), x);

				Ambient.Brightness = 0;
				Seen.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = map, Intensity = 1 / LightMath.Exposure });
				Frame();
				foreach (var x in new[] { 32, 5 })
				{
					ShowsAbout(OfWall((n, v, _) =>
					{
						var (diffuse, mirrored) = Dimmed(material, n, v, visibility);
						return LightMath.Environment(material, n, v, new(0.5f), default) * diffuse + LightMath.Environment(material, n, v, default, new(0.5f)) * mirrored;
					}, x), x);
				}
			}
		}
	}

	[GpuFact]
	public void MapOfTheMaterialAndTheEffectDoNotAddUp()
	{
		Handle<Image> Occluded(byte r) => _h.Images.Add(Image.FromPixels(1, 1, [r, 0, 0, 255], ImageFormat.Rgba8Unorm));
		var wall = Wall(Chalk);
		Seen.Set(new ScreenSpaceAmbientOcclusion());
		Occlude(0.5f);
		var light = OfWall((n, v, _) => LightMath.Ambient(Chalk, n, v, Color.White, Ambient.Brightness));
		foreach (var share in new[] { 0.2f, 1 })
		{
			Standard.GetMut(wall).OcclusionTexture = Occluded((byte)(share * 255));
			Frame();
			ShowsLight(light * Vector3.Min(new(share), OfWall((n, v, _) => Dimmed(Chalk, n, v, 0.5f).Diffuse)));
		}
	}

	/// <summary>Lit as a <see cref="StandardMaterial"/> that is rough.</summary>
	private struct Lit : IMaterial<Lit>
	{
		public Vector4 Color;

		public AlphaMode AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color);

		public const string Fragment = """
			#import tinyecs::pbr
			@group(2) @binding(0) var<uniform> color: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				var pbr_input = pbr_input_new();
				pbr_input.material.base_color = alpha_discard(color);
				pbr_input.material.perceptual_roughness = 1.0;
				pbr_input.material.reflectance = vec3f(0);
				pbr_input.world_position = in.world_position;
				pbr_input.world_normal = normalize(in.world_normal);
				pbr_input.N = pbr_input.world_normal;
				pbr_input.V = calculate_view(in.world_position);
				return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
			}
			""";

		public const string Prepass = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
				return tinyecs_prepass_output(in, in.world_normal);
			}
			""";
	}

	private Handle<Lit> UseLit(Lit material, bool hasPrepass = false)
	{
		_h.App.AddPlugin(new MaterialPlugin<Lit>
		{
			FragmentShader = _h.Shaders.Add(new() { ImportName = "test::lit", Source = Lit.Fragment }),
			PrepassFragmentShader = hasPrepass ? _h.Shaders.Add(new() { ImportName = "test::lit_prepass", Source = Lit.Prepass }) : default,
		});
		return Materials<Lit>().Add(material);
	}

	/// <summary>Another material for all that is there.</summary>
	private void PaintAll<T>(Handle<T> material) where T : struct, IMaterial<T>
	{
		List<ulong> all = [];
		foreach (var (entity, _) in World.Query<Data<Mesh3d>>())
			all.Add(entity.Ref);
		foreach (var entity in all)
			World.Entity(entity).Unset<MeshMaterial3d<StandardMaterial>>().Unset<MeshMaterial3d<Lit>>().Set(new MeshMaterial3d<T> { Material = material });
	}

	[GpuFact]
	public void MaterialOfTheUser()
	{
		Corner(UseLit(new() { Color = Chalk.BaseColor.ToLinear() }));
		var (without, with) = Both();
		Assert.True(without.Zip(with, (a, b) => a - b).Max() > 8);
		PaintAll(Standard.Add(Chalk));
		var standard = Bytes();
		Assert.InRange(standard.Zip(with, (a, b) => Math.Abs(a - b)).Max(), 0, 2);
	}

	/// <summary>A surface in front of the corner, that hides it from the camera.</summary>
	private void Before<T>(Handle<T> material) where T : struct, IMaterial<T>
		=> Spawn(Meshes.Add(Mesh.Rectangle(3, 3)), material, At(0.9f, 0.8f, 0.9f) with { Rotation = Seen.Get<Transform>().Rotation });

	// The corner is as dark as it was, but black, so that only what is in front of it is seen.
	private void BlackCorner()
	{
		Corner();
		Assert.True(Left().Min() < 0.8f);
		PaintAll(Standard.Add(Unlit(Color.Black)));
	}

	[GpuFact]
	public void WhatBlendsIsNotDimmed()
	{
		BlackCorner();
		Before(Standard.Add(Chalk with { BaseColor = Color.White with { A = 0.5f }, AlphaMode = AlphaMode.Blend }));
		var (without, with) = Both();
		Assert.NotEqual(Black, Pixel());
		Assert.Equal(without, with);
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void WhatThePrepassLeavesOutIsNotDimmed(bool hasPrepass)
	{
		BlackCorner();
		Before(UseLit(new() { Color = Chalk.BaseColor.ToLinear(), AlphaMode = AlphaMode.Mask(0.5f) }, hasPrepass));
		var (without, with) = Both();
		Assert.NotEqual(Black, Pixel());
		// One that is in the prepass is, where it goes through the walls.
		Assert.Equal(hasPrepass, !without.SequenceEqual(with));
	}

	[GpuFact]
	public void ViewportOfTheCamera()
	{
		Corner();
		Seen.Set(new ScreenSpaceAmbientOcclusion());
		byte[] At(int x, int y)
		{
			Seen.Get<Camera>().Viewport = new() { X = x, Y = y, Width = 48, Height = 40 };
			var bytes = Bytes();
			return [.. Enumerable.Range(y, 40).SelectMany(row => bytes.AsSpan((row * 64 + x) * 4, 48 * 4).ToArray())];
		}
		var expected = At(0, 0);
		Assert.True(expected.Distinct().Count() > 8);
		Assert.Equal(expected, At(16, 8));
	}

	[GpuFact]
	public void EachCameraHasItsOwn()
	{
		Corner();
		Seen.Get<Camera>().Viewport = new() { Width = 32, Height = 64 };
		var second = World.Entity(SpawnCamera(At(2, 1.5f, 5).LookingAt(new(0.3f, 0.2f, 0.3f), Vector3.UnitY), 1, new() { X = 32, Width = 32, Height = 64 })).Set(Msaa.Off);
		byte[] Side(byte[] bytes, int x) => [.. Enumerable.Range(0, 64).SelectMany(row => bytes.AsSpan((row * 64 + x) * 4, 32 * 4).ToArray())];
		void Give(ScreenSpaceAmbientOcclusion? first, ScreenSpaceAmbientOcclusion? other)
		{
			foreach (var (camera, effect) in new[] { (Seen, first), (second, other) })
			{
				camera.Unset<ScreenSpaceAmbientOcclusion>();
				if (effect is { } on)
					camera.Set(on);
			}
		}
		var (near, wide) = (new ScreenSpaceAmbientOcclusion { QualityLevel = Level.Ultra, Radius = 0.4f }, new ScreenSpaceAmbientOcclusion { Radius = 2 });
		var without = Bytes();
		Give(near, null);
		var one = Bytes();
		Give(null, wide);
		var two = Bytes();
		Give(near, wide);
		var both = Bytes();
		Assert.NotEqual(Side(without, 0), Side(one, 0));
		Assert.NotEqual(Side(without, 32), Side(two, 32));
		Assert.Equal(Side(without, 32), Side(one, 32));
		Assert.Equal(Side(without, 0), Side(two, 0));
		Assert.Equal(Side(one, 0), Side(both, 0));
		Assert.Equal(Side(two, 32), Side(both, 32));
	}

	[GpuTheory]
	[InlineData(1, 1)]
	[InlineData(3, 2)]
	[InlineData(17, 9)]
	[InlineData(1920, 30)]
	public void AnySize(int width, int height)
	{
		Size(width, height);
		Spawn(Meshes.Add(Mesh.Rectangle(2000, 60)), Chalk);
		var left = Left();
		Assert.InRange(left.Min(), 0.98f, 1);
		Assert.InRange(left.Max(), 0.98f, 1.02f);
	}

	[GpuFact]
	public void NoiseStandsStill()
	{
		Corner();
		Seen.Set(new ScreenSpaceAmbientOcclusion());
		Bytes();
		Assert.Equal(Bytes(), Bytes());
		// With it, frames are put together: that is what noise is for.
		Seen.Set(new TemporalAntiAliasing());
		Bytes();
		Assert.NotEqual(Bytes(), Bytes());
	}

	// The depth is of a picture that TAA moves another way in each frame. By the matrix without that, what is slanted would be up to 2 cm beside its place.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void PositionsAreWhereTheDepthIsWithTemporalAntiAliasing(bool isOrthographic)
	{
		if (isOrthographic)
			SeeOrthographic(4);
		var turn = Quaternion.CreateFromYawPitchRoll(0.6f, 0.5f, 0);
		var normal = Vector3.Transform(Vector3.UnitZ, turn);
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), Chalk, new Transform { Rotation = turn });
		var shader = _h.Shaders.GetMut(ShaderOf("tinyecs::ssao"));
		const string last = "textureStore(written, pixel, vec4f(clamp(1 - f32(covered) / f32(slices * sector_count), 0.03, 1)));";
		Assert.Contains(last, shader.Source);
		// The camera looks from 5 m along z.
		shader.Source = shader.Source.Replace(last, FormattableString.Invariant(
			$"textureStore(written, pixel, vec4f(select(0.0, 1.0, abs(dot(on_surface + vec3f(0, 0, 5), vec3f({normal.X}, {normal.Y}, {normal.Z}))) < 0.002)));"));
		LeaveNoise();
		var probe = new ProbedPoints(_h, light: ProbedLight.BeforeEffects);
		Frame();
		var light = probe.Read()[0].Red;
		Assert.True(light > 0.1f);
		Seen.Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing());
		for (var frame = 0; frame < 9; frame++)
		{
			Frame();
			Assert.All(probe.Read(), pixel => Assert.InRange(pixel.Red, 0.9f * light, 1.1f * light));
		}
	}

	private static readonly string[] s_without = ["camera pass", "clear pass", "blit pass"],
		s_prepass = ["prepass", .. s_without], s_motionBlur = ["prepass", "camera pass", "motion blur", "clear pass", "blit pass"], s_with = ["prepass", "ssao depth", "ssao", "ssao denoise", .. s_without];

	/// <summary>A cube that is lit, with a device that draws nothing.</summary>
	private static (RenderHarness, EntityView Camera) Blank(BlankDevice device, bool isOnGpu)
	{
		var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.CullsOnGpu(isOnGpu);
		var world = h.App.GetWorld();
		world.Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
		return (h, world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = h.Target } }).Set(new ScreenSpaceAmbientOcclusion()));
	}

	[Theory]
	[BothWays]
	public void FourSamplesHaveNoComputePass(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		h.Frame();
		h.Frame();
		Assert.Equal(s_with, device.PassesBut(isOnGpu));
		camera.Set(Msaa.Sample4).Set(new MotionBlur());
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Contains("Msaa.Off", Assert.Single(h.Errors).Error.Message);
		Assert.Equal(s_motionBlur, device.PassesBut(isOnGpu));
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays]
	public void WithoutCanCompute(bool isOnGpu)
	{
		var device = new BlankDevice { HasCompute = false };
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		for (var i = 0; i < 3; i++)
			h.Frame();
		var error = Assert.Single(h.Errors);
		Assert.Contains(nameof(ScreenSpaceAmbientOcclusion), error.Error.Message);
		Assert.Equal(s_without, device.PassesBut(isOnGpu));
		Assert.Equal(2, device.Draws);
		// Other effects stay.
		camera.Set(new MotionBlur());
		h.Frame();
		Assert.Equal(s_motionBlur, device.PassesBut(isOnGpu));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays("ssao depth")]
	[BothWays("ssao depth view")]
	[BothWays("ssao visibility")]
	[BothWays("ssao visibility view")]
	[BothWays("ssao differences")]
	[BothWays("ssao differences view")]
	[BothWays("ssao")]
	[BothWays("ssao view")]
	[BothWays("ssao depth level")]
	[BothWays("ssao uniforms")]
	[BothWays("ssao depth group")]
	[BothWays("ssao group")]
	[BothWays("ssao denoise group")]
	public void Refused(string label, bool isOnGpu)
	{
		var device = new BlankDevice();
		var asked = 0;
		device.Refuses = made => made == label && asked++ >= 0;
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		for (var i = 0; i < 4; i++)
			h.Frame();
		Assert.True(asked > 0);
		Assert.Equal(label, Assert.Single(h.Errors).Source);
		Assert.Equal(s_prepass, device.PassesBut(isOnGpu));
		// It is tried again once it was not wanted for a frame.
		device.Refuses = null;
		camera.Unset<ScreenSpaceAmbientOcclusion>();
		h.Frame();
		camera.Set(new ScreenSpaceAmbientOcclusion());
		h.Frame();
		Assert.Equal(s_with, device.PassesBut(isOnGpu));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Theory]
	[BothWays("no ssao")]
	[BothWays("no ssao view")]
	public void WhitePixelIsRefused(string label, bool isOnGpu)
	{
		var device = new BlankDevice();
		var asked = 0;
		var isRefused = true;
		device.Refuses = made => made == label && asked++ >= 0 && isRefused;
		var (h, _) = Blank(device, isOnGpu);
		using var used = h;
		// One without the effect.
		h.App.GetWorld().Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Order = 1, Target = new() { Image = h.Target } });
		string[] passes = [.. s_with.Where(pass => pass != "clear pass"), "camera pass", "blit pass"];
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Equal((label, 3), (Assert.Single(h.Errors).Source, asked));
		Assert.Equal(passes, device.PassesBut(isOnGpu).Where(pass => pass != "clear pass"));
		// The first camera draws the cube. The second one only has its picture put over the output.
		Assert.Equal(5, device.Draws);
		isRefused = false;
		h.Frame();
		h.Frame();
		Assert.Equal((4, 6), (asked, device.Draws));
		Assert.Single(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	// What is far behind the nearest of four pixels does not count for the next level: how far that is follows from the radius.
	[GpuFact]
	public void LevelsOfTheDepthFollowTheRadius()
	{
		Wall(Chalk);
		// Half a metre before it, and up to the middle of a pixel of level 1.
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Chalk, At(4.5f * MathF.Tan(MathF.PI / 8) / 32 - 3, 0, 0.5f));
		// Light only where level 1 is more than 4.65 m away. The mean there is 4.75, or 4.56 when what is behind counts for 0.14.
		_h.Shaders.GetMut(ShaderOf("tinyecs::ssao")).Source = """
			@group(0) @binding(2) var levels: texture_2d<f32>;
			@group(0) @binding(4) var written: texture_storage_2d<r32float, write>;
			@compute @workgroup_size(8, 8) fn compute(@builtin(global_invocation_id) id: vec3u) {
				textureStore(written, id.xy, vec4f(select(0.0, 1.0, textureLoad(levels, id.xy / 2, 0).r > 4.65)));
			}
			""";
		LeaveNoise();
		bool[] LeftAt32(float radius)
		{
			var left = Left(new() { Radius = radius });
			return [.. Enumerable.Range(31, 4).Select(x => left[32 * 64 + x] > 0.5f)];
		}
		Assert.Equal([false, false, false, true], LeftAt32(Radius));
		Assert.Equal([false, true, true, true], LeftAt32(10));
	}

	[GpuTheory]
	[InlineData("tinyecs::ssao_depth")]
	[InlineData("tinyecs::ssao")]
	[InlineData("tinyecs::ssao_denoise")]
	public void BrokenShader(string name)
	{
		Corner();
		var (without, _) = Both();
		_h.Shaders.GetMut(ShaderOf(name)).Source += "oops";
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(without, _h.Render.ReadImage(_picture));
		Assert.Contains(name, Assert.Single(_h.Errors).Source);
	}

	[Theory]
	[BothWays]
	public void TexturesAreFreed(bool isOnGpu)
	{
		var device = new BlankDevice();
		var (h, camera) = Blank(device, isOnGpu);
		using var used = h;
		int Live() => device.Live.Count(live => live is "ssao depth view" or "ssao visibility view" or "ssao differences view" or "ssao view");
		h.Frame();
		h.Frame();
		Assert.Equal(4, Live());
		camera.Get<Camera>().Viewport = new() { Width = 9, Height = 5 };
		h.Frame();
		Assert.Equal(4, Live());
		camera.Unset<ScreenSpaceAmbientOcclusion>();
		h.Frame();
		Assert.Equal(0, Live());
		camera.Delete();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}
}
