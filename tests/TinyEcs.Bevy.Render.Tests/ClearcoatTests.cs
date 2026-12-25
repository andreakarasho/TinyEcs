using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The clearcoat and the anisotropy of a <see cref="StandardMaterial"/>.</summary>
public sealed class ClearcoatTests : LitScene
{
	private static readonly DirectionalLight Sun = new() { Illuminance = 1800 };
	private static readonly Transform SunAt = Towards(2, 3, 6);
	private static readonly (int X, int Y)[] s_places = [(44, 14), (40, 20), (5, 60), (32, 32), (50, 24)];

	/// <summary>Dark, so that what a clearcoat adds is seen.</summary>
	private static readonly StandardMaterial Paint = new() { BaseColor = Color.Srgb(0.6f, 0.2f, 0.1f), PerceptualRoughness = 0.6f, Clearcoat = 1, ClearcoatPerceptualRoughness = 0.4f };
	private static readonly StandardMaterial Brushed = new() { BaseColor = Color.Srgb(0.7f, 0.6f, 0.5f), Metallic = 1, PerceptualRoughness = 0.45f, AnisotropyStrength = 0.8f };

	private Handle<Image> Linear(params byte[] pixels)
	{
		var image = Image.FromPixels(pixels.Length / 4, 1, pixels, ImageFormat.Rgba8Unorm);
		image.Filter = ImageFilter.Nearest;
		return _h.Images.Add(image);
	}

	private Handle<StandardMaterial> WallWithTangents(StandardMaterial material)
	{
		var mesh = Mesh.Rectangle(6, 6);
		mesh.GenerateTangents();
		var handle = Standard.Add(material);
		Spawn(Meshes.Add(mesh), handle);
		return handle;
	}

	private void ShowsSunlit(StandardMaterial values, Vector3? coat = null)
	{
		Frame();
		foreach (var (x, y) in s_places)
			ShowsAbout(LightMath.Radiance(values, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), Sun, SunAt, coat), x, y);
	}

	// How much the formula says that something changes, in 255ths: a test that would pass without it proves nothing.
	private static int Change(StandardMaterial values, StandardMaterial without, Vector3? coat = null)
		=> s_places.Max(at =>
		{
			var (v, p) = (-RayOf(at.X, at.Y), OnWall(at.X, at.Y));
			var difference = LightMath.Radiance(values, Vector3.UnitZ, v, p, Sun, SunAt, coat) - LightMath.Radiance(without, Vector3.UnitZ, v, p, Sun, SunAt);
			return (int)(Vector3.Abs(difference).X * 255);
		});

	[GpuFact]
	public void ClearcoatInTheSun()
	{
		var material = Wall(Paint);
		Light(Sun, SunAt);
		foreach (var clearcoat in new[] { 0.3f, 1 })
		{
			foreach (var roughness in new[] { 0.25f, 0.5f, 1 })
			{
				var values = Paint with { Clearcoat = clearcoat, ClearcoatPerceptualRoughness = roughness };
				Standard.GetMut(material) = values;
				ShowsSunlit(values);
			}
		}
		Assert.True(Change(Paint, Paint with { Clearcoat = 0 }) > 10);
		// And back: without one it is as it was.
		Standard.GetMut(material) = Paint with { Clearcoat = 0 };
		ShowsSunlit(Paint with { Clearcoat = 0 });
	}

	/// <summary>With joints that do not move it, a mesh looks as without.</summary>
	[GpuFact]
	public void BentMeshesHaveThemToo()
	{
		var wall = Mesh.Rectangle(6, 6);
		wall.GenerateTangents();
		var bent = Mesh.Rectangle(6, 6);
		bent.GenerateTangents();
		bent.Joints = new VertexJoints[bent.Positions.Length];
		bent.JointWeights = [.. bent.Positions.Select(_ => Vector4.UnitX)];
		var (usual, joined) = (Meshes.Add(wall), Meshes.Add(bent));
		var material = Standard.Add(Paint);
		var skin = SkinScene.Skin(World, new());
		Light(Sun, SunAt);
		Spawn(Meshes.Add(Mesh.Cuboid()), Standard.Add(new() { Unlit = true, BaseColor = Color.Red }), At(0, 0, -2));
		var shown = Spawn(usual, material);
		var depth = Linear(0, 0, 0, 255, 255, 255, 255, 255);
		foreach (var values in new[]
		{
			Paint, Brushed, Paint with { Clearcoat = 0, DepthMap = depth, ParallaxDepthScale = 0.3f },
			new() { SpecularTransmission = 0.8f, DiffuseTransmission = 0.5f, Thickness = 0.5f, PerceptualRoughness = 0.3f },
		})
		{
			Standard.GetMut(material) = values;
			World.Entity(shown).Set(new Mesh3d { Mesh = usual }).Unset<SkinnedMesh>();
			Frame();
			Frame();
			var expected = s_places.Select(at => Pixel(at.X, at.Y)).ToArray();
			World.Entity(shown).Set(new Mesh3d { Mesh = joined }).Set(skin);
			Frame();
			Frame();
			Assert.True(expected.Any(pixel => pixel.R > 20));
			Assert.Equal(expected, s_places.Select(at => Pixel(at.X, at.Y)));
		}
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(0.4f)]
	public void ClearcoatUnderALamp(float radius)
	{
		Wall(Paint);
		var lamp = new PointLight { Intensity = 60_000, Radius = radius };
		Light(lamp, At(0.6f, 0.8f, 2));
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(LightMath.Radiance(Paint, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), lamp, At(0.6f, 0.8f, 2)), x, y);
	}

	[GpuFact]
	public void ClearcoatTexturesMultiply()
	{
		Wall(Paint with { ClearcoatTexture = Linear(102, 255, 255, 255), ClearcoatPerceptualRoughness = 0.8f, ClearcoatRoughnessTexture = Linear(255, 128, 255, 255) });
		Light(Sun, SunAt);
		ShowsSunlit(Paint with { Clearcoat = 0.4f, ClearcoatPerceptualRoughness = 0.8f * 128 / 255 });
	}

	[GpuFact]
	public void ClearcoatHasNormalsOfItsOwn()
	{
		var tilted = Vector3.Normalize(new Vector3(160, 100, 220) / 255 * 2 - Vector3.One);
		var material = WallWithTangents(Paint with { ClearcoatNormalTexture = Linear(160, 100, 220, 255) });
		Light(Sun, SunAt);
		Assert.True(Change(Paint, Paint, tilted) > 10);
		ShowsSunlit(Paint, tilted);
		Standard.GetMut(material).FlipNormalMapY = true;
		ShowsSunlit(Paint, tilted * new Vector3(1, -1, 1));

		// The normal map of what is below does not tilt it.
		Standard.GetMut(material) = Paint with { NormalMapTexture = Linear(160, 100, 220, 255) };
		Frame();
		foreach (var (x, y) in s_places)
			ShowsAbout(LightMath.Radiance(Paint, tilted, -RayOf(x, y), OnWall(x, y), Sun, SunAt, Vector3.UnitZ), x, y);
	}

	[GpuFact]
	public void ClearcoatMirrorsTheSurroundings()
	{
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(SkyboxTests.Even(0.5f, 0.5f, 0.5f)), Intensity = 1 / LightMath.Exposure });
		Wall(Paint with { Emissive = new(0, 0.2f, 0) });
		Frame();
		foreach (var (x, y) in s_places)
		{
			var v = -RayOf(x, y);
			var passed = 1 - (0.04f + 0.96f * MathF.Pow(1 - v.Z, 5));
			ShowsLight(LightMath.Environment(Paint, Vector3.UnitZ, v, new(0.5f), new(0.5f)) + new Vector3(0, 0.2f * passed, 0), x, y);
		}
	}

	[GpuFact]
	public void AnisotropyInTheSun()
	{
		var material = WallWithTangents(Brushed);
		Light(Sun, SunAt);
		foreach (var strength in new[] { 0.3f, 0.8f, 1 })
		{
			foreach (var rotation in new[] { 0, 0.7f, -MathF.PI / 2 })
			{
				var values = Brushed with { AnisotropyStrength = strength, AnisotropyRotation = rotation };
				Standard.GetMut(material) = values;
				ShowsSunlit(values);
			}
		}
		Assert.True(Change(Brushed, Brushed with { AnisotropyStrength = 0 }) > 10);
		// Next to nothing is nothing.
		Standard.GetMut(material) = Brushed with { AnisotropyStrength = 0.001f };
		ShowsSunlit(Brushed with { AnisotropyStrength = 0 });
	}

	[GpuFact]
	public void AnisotropyTextureTurnsAndWeakens()
	{
		// To where it points: up; and half as strong.
		WallWithTangents(Brushed with { AnisotropyRotation = 0.3f, AnisotropyTexture = Linear(128, 255, 128, 255) });
		Light(Sun, SunAt);
		ShowsSunlit(Brushed with { AnisotropyRotation = 0.3f + MathF.PI / 2, AnisotropyStrength = 0.8f * 128 / 255 });
	}

	[GpuFact]
	public void WithoutTangentsNoAnisotropyWhichIsReported()
	{
		Wall(Brushed);
		Light(Sun, SunAt);
		_h.Frame();
		Assert.Contains("tangents", Assert.Single(_h.Errors).Error.Message);
		_h.Errors.Clear();
		ShowsSunlit(Brushed with { AnisotropyStrength = 0 });
	}

	// A smooth one mirrors as a surface with the bent normal would.
	[GpuFact]
	public void AnisotropyBendsWhatIsMirrored()
	{
		var pixels = new Half[6 * 64 * 64 * 4];
		for (var i = 0; i < pixels.Length / 4; i++)
		{
			var direction = Vector3.Normalize(Image.CubeDirection(i / 4096, (i % 64 + 0.5f) / 32 - 1, (i / 64 % 64 + 0.5f) / 32 - 1));
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((Half)(0.5f + direction.X / 2), (Half)(0.5f + direction.Y / 2), (Half)0.5f, Half.One);
		}
		var sky = new Image { Width = 64, Height = 64, Format = ImageFormat.Rgba16Float, IsCube = true, Data = MemoryMarshal.AsBytes<Half>(pixels).ToArray() };
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(sky), Intensity = 1 / LightMath.Exposure });
		StandardMaterial mirror = new() { Metallic = 1, PerceptualRoughness = 0, AnisotropyStrength = 0.6f, AnisotropyRotation = 0.4f };
		WallWithTangents(mirror);
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (2, 32), (60, 60), (32, 3) })
		{
			var (v, n) = (-RayOf(x, y), Vector3.UnitZ);
			var b = Vector3.Cross(n, LightMath.Along(mirror));
			var bent = Vector3.Normalize(v - b * Vector3.Dot(v, b));
			var normal = Vector3.Normalize(Vector3.Lerp(bent, n, MathF.Pow(1 - 0.6f * (1 - 0.089f * 0.089f), 4)));
			var towards = Vector3.Reflect(-v, normal);
			ShowsLight(new(0.5f + towards.X / 2, 0.5f + towards.Y / 2, 0.5f), x, y);
		}
	}

	[GpuFact]
	public void EachTextureIsWaitedFor()
	{
		var material = WallWithTangents(Paint with { AnisotropyStrength = 1 });
		Light(Sun, SunAt);
		var gone = Linear(0, 0, 0, 255);
		_h.Images.Remove(gone);
		foreach (var use in new Action<Handle<Image>>[]
		{
			image => Standard.GetMut(material).ClearcoatTexture = image, image => Standard.GetMut(material).ClearcoatRoughnessTexture = image,
			image => Standard.GetMut(material).ClearcoatNormalTexture = image, image => Standard.GetMut(material).AnisotropyTexture = image,
		})
		{
			use(gone);
			Frame();
			Assert.Equal(Black, Pixel());
			use(default);
			Frame();
			Assert.NotEqual(Black, Pixel());
		}
	}

	// Direct3D takes long for each line of a lit shader.
	[Fact]
	public void WhatIsNotUsedIsInNoShader()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var (world, white) = (h.App.GetWorld(), h.Images.Add(Image.FromPixels(1, 1, [255, 255, 255, 255])));
		world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } }).Set(Msaa.Off).Set(new ScreenSpaceAmbientOcclusion());
		world.Entity().Set(new DirectionalLight { ShadowMapsEnabled = true });
		var material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()
		{
			BaseColorTexture = white, MetallicRoughnessTexture = white, NormalMapTexture = white, OcclusionTexture = white, EmissiveTexture = white, AlphaMode = AlphaMode.Mask(0.5f),
			// Nor what does nothing without another.
			ClearcoatTexture = white, ClearcoatNormalTexture = white, AnisotropyTexture = white, AnisotropyRotation = 1, ParallaxMappingMethod = ParallaxMappingMethod.Relief(),
			ThicknessTexture = white, Thickness = 1, AttenuationDistance = 1, SpecularTransmissionTexture = white, DiffuseTransmissionTexture = white,
		});
		var mesh = Mesh.Cuboid();
		mesh.GenerateTangents();
		world.Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(mesh) }).Set(new MeshMaterial3d<StandardMaterial> { Material = material });
		string[] names = ["clearcoat", "anisotropy", "parallax", "relief", "MoreOfIt", "diffuse_transmission", "specular_transmission", "tinyecs_behind", "thickness_texture"];
		IEnumerable<string> Named() => names.Where(name => device.Shaders.Any(shader => shader.Contains(name)));
		h.Frame();
		h.Frame();
		Assert.Contains(device.Shaders, shader => shader.Contains("struct StandardMaterialUniform"));
		Assert.Empty(Named());
		Assert.DoesNotContain(device.Shaders, shader => shader.Contains("lightmap"));

		h.App.GetResource<Assets<StandardMaterial>>().GetMut(material) = new() { Clearcoat = 1, AnisotropyStrength = 1, DepthMap = white, ParallaxMappingMethod = ParallaxMappingMethod.Relief(), DiffuseTransmission = 1, SpecularTransmission = 1, ThicknessTexture = white };
		h.Frame();
		Assert.Equal(names, Named());
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}
}
