using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="ScreenSpaceReflections"/> needs no GPU: its passes and textures.</summary>
public sealed class ReflectionPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private RenderHarness _h = null!;
	private EntityView _camera;

	private void Start()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_camera = _h.App.GetWorld().Entity().Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { Target = new() { Image = _h.Target } });
		_h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new()) }).Set(Transform.FromXYZ(0, 0, -5));
		_h.Frame(); // the first frame clears a new target sooner
	}

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	private string[] Passes()
	{
		_h.Frame();
		return [.. _device.Passes.Distinct()];
	}

	private static readonly string[] s_first = ["prepass", "camera pass", "clear pass", "blit pass"], s_with = ["prepass", "reflections", "mipmap", "camera pass", "clear pass", "blit pass"];

	[Fact]
	public void PassesAndTextures()
	{
		Start();
		_camera.Set<Hdr>();
		var without = Passes();
		foreach (var odd in new ScreenSpaceReflections[] { default, new() { LinearSteps = 0 }, new() { Thickness = 0 }, new() { Thickness = float.NaN }, new() { MinPerceptualRoughness = new(0.2f, 0.1f) },
			new() { MaxPerceptualRoughness = new(0.5f, float.NaN) }, new() { EdgeFadeout = new(-1, 0) }, new() { LinearMarchExponent = 0 }, new() { BisectionSteps = -1 } })
		{
			_camera.Set(odd);
			Assert.Equal(without, Passes());
		}
		Assert.DoesNotContain("SCREEN_SPACE_REFLECTIONS", _device.Defines);
		_camera.Set(new ScreenSpaceReflections());
		// There is no last picture yet.
		Assert.Equal(s_first, Passes());
		Assert.Equal(s_with, Passes());
		Assert.Contains("SCREEN_SPACE_REFLECTIONS", _device.Defines);
		Assert.Equal(1, _device.Live.Count(label => label == "last picture"));
		// After another size, and while it was off, too.
		_h.Get<Camera>(_camera.ID).Viewport = new() { Width = 30, Height = 20 };
		Assert.Equal(s_first, Passes());
		Assert.Equal(s_with, Passes());
		_camera.Unset<ScreenSpaceReflections>();
		Assert.Equal(without, Passes());
		Assert.DoesNotContain("last picture", _device.Live);
		Assert.DoesNotContain("reflections view", _device.Live);
		_camera.Set(new ScreenSpaceReflections());
		Assert.Equal(s_first, Passes());
		Assert.Equal(s_with, Passes());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void BringsHdr()
	{
		Start();
		_camera.Set(new ScreenSpaceReflections());
		Passes();
		Assert.True(_camera.Has<Hdr>());
		_camera.Unset<Hdr>();
		Passes();
		Assert.DoesNotContain("reflections", Passes());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void NeedsMsaaOff()
	{
		Start();
		_camera.Set<Hdr>().Set(Msaa.Sample4).Set(new ScreenSpaceReflections());
		for (var i = 0; i < 3; i++)
			Assert.DoesNotContain("prepass", Passes());
		Assert.Contains(nameof(ScreenSpaceReflections), Assert.Single(_h.Errors).Error.Message);
	}

	[Fact]
	public void NeedsAPrepass()
	{
		_device.HasPrepass = false;
		Start();
		_camera.Set<Hdr>().Set(new ScreenSpaceReflections());
		for (var i = 0; i < 3; i++)
			Assert.DoesNotContain("reflections", Passes());
		Assert.Contains(nameof(ScreenSpaceReflections), Assert.Single(_h.Errors).Error.Message);
	}

	[Theory]
	[InlineData("reflections")]
	[InlineData("reflections view")]
	[InlineData("reflections target")]
	[InlineData("last picture view")]
	[InlineData("reflections uniforms")]
	public void WhatTheGpuRefusesIsReportedAndLeftOut(string label)
	{
		_device.Refuses = wanted => wanted == label;
		Start();
		_camera.Set<Hdr>().Set(new ScreenSpaceReflections());
		for (var i = 0; i < 3; i++)
			Assert.Contains("camera pass", Passes());
		Assert.Equal(label, _h.Errors.Select(e => e.Source).Distinct().Single());
	}
}

/// <summary>What <see cref="ScreenSpaceReflections"/> show: a floor at -1 that ends at a wall 8 metres away, green below and red above 0.</summary>
public sealed class ScreenSpaceReflectionTests : LitScene
{
	private static readonly StandardMaterial s_mirror = new() { Metallic = 1, PerceptualRoughness = 0.15f };
	private static readonly Vector3 s_green = new(0, 0.6f, 0), s_red = new(0.6f, 0, 0);
	private static readonly Color s_around = Color.Srgb(0, 0, 0.665f);

	private readonly Handle<StandardMaterial> _floor;
	// What is around lights the floor a little also where it mirrors something else.
	private Vector3 _around;

	public ScreenSpaceReflectionTests()
	{
		_floor = Standard.Add(s_mirror);
		Spawn(Meshes.Add(Mesh.Rectangle(40, 40)), _floor, new() { Translation = new(0, -1, 0), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2) });
		World.Entity(_camera).Set<Hdr>().Set(new ScreenSpaceReflections());
	}

	private ulong Glowing(Vector3 light, Transform at, float width, float height = 10)
		=> Spawn(Meshes.Add(Mesh.Rectangle(width, height)), new StandardMaterial { BaseColor = Color.Black, Emissive = new(light.X, light.Y, light.Z), Reflectance = 0 }, at);

	private void Walls(float width = 40)
	{
		Glowing(s_green, At(0, -5, -3), width);
		Glowing(s_red, At(0, 5, -3), width);
	}

	private Vector3 Mirrored(Vector3 light, int x, int y) => LightMath.Environment(s_mirror, Vector3.UnitY, -RayOf(x, y), _around, light);

	private void Around()
	{
		_around = s_around.ToLinear().AsVector3();
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(Image.HemisphericalGradient(s_around, s_around, s_around)), Intensity = 1 / LightMath.Exposure });
	}

	private void IsMirrored(int x = 32)
	{
		// By similar triangles the red begins at the row 51.
		foreach (var y in new[] { 44, 47, 49 })
			ShowsAbout(Mirrored(s_green, x, y), x, y);
		foreach (var y in new[] { 54, 58, 62 })
			ShowsAbout(Mirrored(s_red, x, y), x, y);
	}

	[GpuFact]
	public void AFloorMirrorsAWall()
	{
		Walls();
		Frame();
		Assert.Equal((0, 0, 0), (Pixel(32, 47).R, Pixel(32, 47).G, Pixel(32, 47).B)); // there is no last picture
		Frame();
		foreach (var x in new[] { 5, 20, 32, 45, 60 })
			IsMirrored(x);
		// Another frame changes nothing, as the wall mirrors nothing.
		Frame();
		IsMirrored();
	}

	[GpuFact]
	public void WhatIsNotInThePictureIsTheSurroundings()
	{
		Walls(width: 2);
		Around();
		for (var i = 0; i < 3; i++)
			Frame();
		IsMirrored();
		foreach (var y in new[] { 47, 58 })
			ShowsAbout(Mirrored(_around, 4, y), 4, y);
	}

	[GpuFact]
	public void OnlyWithinTheRoughnesses()
	{
		Walls();
		Around();
		foreach (var (roughness, isMirrored) in new[] { (0.05f, false), (0.13f, true), (0.4f, true), (0.65f, false) })
		{
			Standard.GetMut(_floor).PerceptualRoughness = roughness;
			for (var i = 0; i < 2; i++)
				Frame();
			var (_, green, blue, _) = Pixel(32, 45);
			Assert.True(isMirrored ? green > 100 && blue < green : green < 10 && blue > 60, $"{roughness}: {Pixel(32, 45)}");
		}
		// Half of the way between.
		Standard.GetMut(_floor).PerceptualRoughness = 0.1f;
		Frame();
		Assert.True(Pixel(32, 45) is { G: > 60, B: > 60 }, $"{Pixel(32, 45)}");
	}

	// The ends themselves count, where the two are one. The effect of another camera, whose shaders this one has too, is not to be seen.
	[GpuTheory]
	[InlineData(0, 0, 0, 0.6f, true)]
	[InlineData(0, 0, 0, 0, true)]
	[InlineData(0, 0, 0.12f, 0.6f, false)]
	[InlineData(1, 0, 1, 1, true)]
	[InlineData(1, 1, 1, 1, true)]
	[InlineData(1, 0, 0.55f, 0.6f, false)]
	public void AtTheEndsOfTheRoughness(float roughness, float least, float full, float most, bool isMirrored)
	{
		Walls();
		Around();
		Standard.GetMut(_floor).PerceptualRoughness = roughness;
		(int R, int G, int B, int A) Shown()
		{
			for (var i = 0; i < 3; i++)
				Frame();
			return Pixel(32, 45);
		}
		World.Entity(_camera).Unset<ScreenSpaceReflections>();
		var without = Shown();
		Assert.True(without is { G: < 4, B: > 20 }, $"{without}");
		var other = SpawnCamera(LookingFrom(0, 0, 5), -1, new() { Width = 64, Height = 64 });
		// Without reflections the table of its curve is bound in their place.
		World.Entity(other).Set(Msaa.Off).Set<Hdr>().Set(new ScreenSpaceReflections()).Set(Tonemapping.TonyMcMapface);
		Assert.Equal(without, Shown());
		World.Entity(_camera).Set(new ScreenSpaceReflections { MinPerceptualRoughness = new(least, full), MaxPerceptualRoughness = new(most) });
		var with = Shown();
		Assert.True(isMirrored ? with.G > without.G + 20 : with == without, $"{without} {with}");
	}

	/// <summary>Black and smooth, with holes, and no shader for the prepass.</summary>
	private struct Net : IMaterial<Net>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Mask(0.5f);

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.UnitW);

		public const string Fragment = """
			#import tinyecs::pbr
			@group(2) @binding(0) var<uniform> color: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				var pbr_input = pbr_input_new();
				pbr_input.material.base_color = alpha_discard(color);
				pbr_input.material.perceptual_roughness = 0.15;
				pbr_input.world_position = in.world_position;
				pbr_input.world_normal = normalize(in.world_normal);
				pbr_input.N = pbr_input.world_normal;
				pbr_input.V = calculate_view(in.world_position);
				return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
			}
			""";
	}

	// The prepass has what is behind it there.
	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void WhatThePrepassLeavesOutDoesNotMirrorForWhatIsBehindIt(bool isGlass)
	{
		Walls();
		// Low, so that the wall is seen above it.
		var pane = Meshes.Add(Mesh.Rectangle(2, 0.5f));
		if (isGlass)
			Spawn(pane, new StandardMaterial { BaseColor = Color.Black, SpecularTransmission = 1, PerceptualRoughness = 0.15f }, At(0, -0.75f, 1));
		else
		{
			_h.App.AddPlugin(new MaterialPlugin<Net> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::net", Source = Net.Fragment }) });
			Spawn(pane, Materials<Net>().Add(default), At(0, -0.75f, 1));
		}
		for (var i = 0; i < 3; i++)
			Frame();
		Assert.Equal((0, 0, 0, 255), Pixel(32, 45));
		Assert.True(Pixel(3, 45).G > 100, $"{Pixel(3, 45)}");
	}

	[GpuFact]
	public void RoughIsBlurred()
	{
		Walls();
		int Step()
		{
			Frame();
			Frame();
			return Enumerable.Range(44, 16).Max(y => Math.Abs(Pixel(32, y).R - Pixel(32, y + 1).R));
		}
		var sharp = Step();
		Standard.GetMut(_floor).PerceptualRoughness = 0.54f;
		var blurred = Step();
		Assert.True(blurred * 3 < sharp, $"{sharp} {blurred}");
	}

	[GpuFact]
	public void WhatMovesIsWhereItIsNow()
	{
		var thing = Glowing(s_green, At(-1.5f, -1, -3), 1, 4);
		Frame();
		Frame();
		Assert.True(Pixel(18, 47).G > 100 && Pixel(46, 47).G < 10, $"{Pixel(18, 47)} {Pixel(46, 47)}");
		World.Get<Transform>(thing).Translation.X = 1.5f;
		Frame();
		Assert.True(Pixel(46, 47).G > 100 && Pixel(18, 47).G < 10, $"{Pixel(18, 47)} {Pixel(46, 47)}");
	}

	[GpuFact]
	public void WhatIsBehindSomethingThinIsNotTakenForIt()
	{
		// A thing in front of the wall whose back nobody sees: the rays go on behind it.
		Around();
		Glowing(s_green, At(0, 0.6f, 1), 4, 1);
		for (var i = 0; i < 2; i++)
			Frame();
		// Seen below it, the floor behind it mirrors what is above, not its front.
		var (_, green, blue, _) = Pixel(32, 43);
		Assert.True(blue > 60 && green < 30, $"{(green, blue)}");
	}

	[GpuFact]
	public void EdgeFades()
	{
		Walls();
		World.Entity(_camera).Set(new ScreenSpaceReflections { EdgeFadeout = new(0, 0.5f) });
		Frame();
		Frame();
		Assert.InRange(Pixel(32, 47).G, 1, 255);
		Assert.True(Pixel(3, 47).G < Pixel(32, 47).G / 2, $"{Pixel(3, 47)} {Pixel(32, 47)}");
	}

	[GpuFact]
	public void InAnOrthographicViewToo()
	{
		Walls();
		World.Get<Transform>(_camera) = At(0, 4, 8).LookingAt(Vector3.Zero, Vector3.UnitY);
		World.Entity(_camera).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(10) });
		for (var i = 0; i < 2; i++)
			Frame();
		// In the middle of the picture the ray is at -1 at z = -2, and comes up to -0.5 at the wall. A metre and more towards the camera it is above 0.
		var v = Vector3.Normalize(new Vector3(0, 4, 8));
		ShowsAbout(LightMath.Environment(s_mirror, Vector3.UnitY, v, Vector3.Zero, s_green), 32, 32);
		ShowsAbout(LightMath.Environment(s_mirror, Vector3.UnitY, v, Vector3.Zero, s_red), 32, 42);
	}

	[GpuFact]
	public void TwoCamerasEachWithItsOwn()
	{
		Walls();
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		var other = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 32, Width = 32, Height = 64 });
		World.Get<Camera>(other).ClearColor = ClearColorConfig.None;
		World.Entity(other).Set(Msaa.Off).Set<Hdr>();
		for (var i = 0; i < 3; i++)
			Frame();
		Assert.True(Pixel(16, 47).G > 100 && Pixel(48, 47).G < 5, $"{Pixel(16, 47)} {Pixel(48, 47)}");
	}

	[GpuFact]
	public void WithGlassAndTaaNothingBreaks()
	{
		Walls();
		World.Entity(_camera).Set(new TemporalAntiAliasing()).Set(new ScreenSpaceAmbientOcclusion()).Set(new Bloom { Intensity = 0 });
		Spawn(Meshes.Add(Mesh.UvSphere(0.3f)), new StandardMaterial { SpecularTransmission = 1, Clearcoat = 1 }, At(1, 1, 0));
		Spawn(Meshes.Add(Mesh.UvSphere(0.3f)), new StandardMaterial { Metallic = 1, Clearcoat = 1, PerceptualRoughness = 0.3f }, At(-1, 1, 0));
		for (var i = 0; i < 12; i++)
			Frame();
		Assert.True(Pixel(32, 46).G > 100, $"{Pixel(32, 46)}");
	}
}
