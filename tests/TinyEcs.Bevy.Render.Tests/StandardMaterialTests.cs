using System.Numerics;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class StandardMaterialTests : LitScene
{
	private static readonly DirectionalLight Sun = new() { Illuminance = 1800 };
	private static readonly Transform SunAt = Towards(2, 3, 6);

	private Handle<Image> LinearPixel(byte r, byte g, byte b) => _h.Images.Add(Image.FromPixels(1, 1, [r, g, b, 255], ImageFormat.Rgba8Unorm));

	private static Vector3 Sunlit(StandardMaterial material, Vector3 normal, int x = 32, int y = 32)
		=> LightMath.Radiance(material, normal, -RayOf(x, y), OnWall(x, y), Sun, SunAt);

	/// <summary>A mesh of a wall, with tangents along +X.</summary>
	private Handle<Mesh> WallWithTangents()
	{
		var mesh = Mesh.Rectangle(6, 6);
		mesh.GenerateTangents();
		Assert.All(mesh.Tangents!, tangent => Assert.True((tangent.AsVector3() - Vector3.UnitX).Length() < 0.001f));
		return Meshes.Add(mesh);
	}

	[GpuFact]
	public void MetallicRoughnessReflectance()
	{
		var material = Wall(new());
		Light(Sun, SunAt);
		foreach (var metallic in new[] { 0, 0.5f, 1 })
		{
			foreach (var roughness in new[] { 0.35f, 0.6f, 1 })
			{
				foreach (var reflectance in new[] { 0, 0.5f, 1 })
				{
					StandardMaterial values = new() { BaseColor = Color.Srgb(0.9f, 0.6f, 0.4f), Metallic = metallic, PerceptualRoughness = roughness, Reflectance = reflectance };
					Standard.GetMut(material) = values;
					Frame();
					// Near where it reflects the light, and away from it.
					ShowsAbout(Sunlit(values, Vector3.UnitZ, 44, 14), 44, 14);
					ShowsAbout(Sunlit(values, Vector3.UnitZ, 5, 60), 5, 60);
					ShowsLight(Sunlit(values, Vector3.UnitZ, 40, 20), 40, 20);
				}
			}
		}
	}

	// A mirror would show no light that is a point: nothing is smoother than 0.089.
	[GpuFact]
	public void SmoothestIsNoMirror()
	{
		var values = new StandardMaterial { Metallic = 1, PerceptualRoughness = 0 };
		Wall(values);
		Light(Sun, new Transform());
		Frame();
		var told = 0;
		for (var i = 0; i < 64 * 64; i++)
		{
			var expected = LightMath.Radiance(values, Vector3.UnitZ, -RayOf(i % 64, i / 64), OnWall(i % 64, i / 64), Sun, new Transform());
			ShowsAbout(expected, i % 64, i / 64);
			told += expected.X is > 0.05f and < 1 ? 1 : 0;
		}
		Assert.True(told > 20, $"{told} pixels");
	}

	[GpuFact]
	public void UvTransformIsForAllTextures()
	{
		// The left half of each is another than the right one, which the transform shows alone.
		Handle<Image> Halves(params byte[] pixels)
		{
			var image = Image.FromPixels(2, 1, pixels, ImageFormat.Rgba8Unorm);
			image.Filter = ImageFilter.Nearest;
			return _h.Images.Add(image);
		}
		var right = Matrix3x2.CreateScale(0.5f) * Matrix3x2.CreateTranslation(0.5f, 0);
		StandardMaterial values = new() { BaseColor = Color.Srgb(0.6f, 0.6f, 0.6f), PerceptualRoughness = 1, Metallic = 1, UvTransform = right };
		var normals = values with { Metallic = 0, PerceptualRoughness = 0.8f };
		var material = Standard.Add(values);
		Spawn(WallWithTangents(), material);
		Light(Sun, SunAt);
		Ambient.Brightness = 300;

		void Shows(StandardMaterial textured, StandardMaterial right)
		{
			Standard.GetMut(material) = right;
			Frame();
			var expected = (Pixel(16, 32), Pixel(48, 32));
			Standard.GetMut(material) = textured;
			Frame();
			Assert.Equal(expected, (Pixel(16, 32), Pixel(48, 32)));
			Standard.GetMut(material) = textured with { UvTransform = Matrix3x2.Identity };
			Frame();
			Assert.NotEqual(expected.Item1, Pixel(16, 32));
		}
		Shows(values with { MetallicRoughnessTexture = Halves(0, 255, 255, 255, 0, 128, 0, 255) }, values with { MetallicRoughnessTexture = LinearPixel(0, 128, 0) });
		Shows(values with { Emissive = new(0.3f), EmissiveTexture = Halves(255, 0, 0, 255, 0, 255, 0, 255) }, values with { Emissive = new(0.3f), EmissiveTexture = LinearPixel(0, 255, 0) });
		Shows(values with { OcclusionTexture = Halves(255, 0, 0, 255, 0, 0, 0, 255) }, values with { OcclusionTexture = LinearPixel(0, 0, 0) });
		Shows(normals with { NormalMapTexture = Halves(60, 128, 220, 255, 200, 128, 220, 255) }, normals with { NormalMapTexture = LinearPixel(200, 128, 220) });
	}

	[GpuFact]
	public void SpecularTint()
	{
		var material = Wall(new());
		Light(Sun, SunAt);
		foreach (var metallic in new[] { 0f, 1 })
		{
			StandardMaterial values = new() { BaseColor = Color.Srgb(0.3f, 0.3f, 0.3f), SpecularTint = Color.Srgb(1, 0.5f, 0), Reflectance = 1, PerceptualRoughness = 0.4f, Metallic = metallic };
			Standard.GetMut(material) = values;
			Frame();
			ShowsLight(Sunlit(values, Vector3.UnitZ, 44, 14), 44, 14);
			// A metal has no use for it.
			Assert.Equal(metallic == 0, Pixel(44, 14).R > Pixel(44, 14).B + 5);
		}
	}

	[GpuFact]
	public void SpecularTexturesMultiply()
	{
		StandardMaterial values = new() { BaseColor = Color.Srgb(0.3f, 0.3f, 0.3f), SpecularTint = Color.Srgb(1, 0.8f, 0.9f), Reflectance = 1, PerceptualRoughness = 0.4f };
		var alpha = _h.Images.Add(Image.FromPixels(1, 1, [0, 0, 0, 153], ImageFormat.Rgba8Unorm));
		var tint = _h.Images.Add(Image.FromPixels(1, 1, [255, 128, 0, 0]));
		var tinted = values.SpecularTint.ToLinear() * new Vector4(1, Color.Srgb(0, 128 / 255f, 0).ToLinear().Y, 0, 1);
		var material = Wall(values);
		Light(Sun, SunAt);
		foreach (var (shown, expected) in new[]
		{
			(values with { SpecularTexture = alpha }, values with { Reflectance = 0.6f }),
			(values with { SpecularTintTexture = tint }, values with { SpecularTint = GltfMaterials.FromLinear(tinted) }),
			(values with { SpecularTexture = alpha, SpecularTintTexture = tint }, values with { Reflectance = 0.6f, SpecularTint = GltfMaterials.FromLinear(tinted) }),
		})
		{
			Standard.GetMut(material) = shown;
			Frame();
			ShowsLight(Sunlit(expected, Vector3.UnitZ, 44, 14), 44, 14);
		}
	}

	[GpuFact]
	public void MetallicRoughnessTextureUsesGAndB()
	{
		StandardMaterial values = new() { BaseColor = Color.Srgb(0.9f, 0.6f, 0.4f), PerceptualRoughness = 0.9f, Metallic = 0.8f };
		var material = Wall(values with { MetallicRoughnessTexture = LinearPixel(0, 153, 51) });
		Light(Sun, SunAt);
		Frame();
		ShowsLight(Sunlit(values with { PerceptualRoughness = 0.9f * 0.6f, Metallic = 0.8f * 0.2f }, Vector3.UnitZ, 44, 14), 44, 14);
		Standard.GetMut(material).MetallicRoughnessTexture = LinearPixel(255, 153, 51);
		var before = Pixel(44, 14);
		Frame();
		Assert.Equal(before, Pixel(44, 14));
	}

	[GpuFact]
	public void OcclusionDarkensAmbientOnly()
	{
		StandardMaterial values = new() { BaseColor = Color.Srgb(0.9f, 0.6f, 0.4f) };
		Wall(values with { OcclusionTexture = LinearPixel(51, 255, 255) });
		Ambient.Brightness = 900;
		Frame();
		ShowsLight(LightMath.Ambient(values, Vector3.UnitZ, -RayOf(32, 32), Color.White, 900, 0.2f));
		Ambient.Brightness = 0;
		Light(Sun, SunAt);
		Frame();
		ShowsLight(Sunlit(values, Vector3.UnitZ));
	}

	[GpuFact]
	public void EmissiveIsOutsideTheExposure()
	{
		var material = Wall(new() { BaseColor = Color.Black, Emissive = new(0.5f, 0, 0) });
		Frame();
		ShowsLinear(0.5f, 0, 0);
		Standard.GetMut(material).Emissive = new(500, 0, 0);
		Standard.GetMut(material).EmissiveExposureWeight = 1;
		Frame();
		ShowsLinear(500 * LightMath.Exposure, 0, 0);
	}

	// An opaque material has alpha 1, whatever its colour says.
	[GpuFact]
	public void EmissiveGoesByTheAlphaThatShows()
	{
		var material = Wall(new() { BaseColor = Color.Srgb(0, 0, 0, 0.5f), Emissive = new(0.5f, 0, 0) });
		Frame();
		ShowsLinear(0.5f, 0, 0);
		Standard.GetMut(material).AlphaMode = AlphaMode.Mask(0.4f);
		Frame();
		ShowsLinear(0.5f, 0, 0);
		Standard.GetMut(material).AlphaMode = AlphaMode.Mask(0.6f);
		Frame();
		Assert.Equal(Black, Pixel());
		Standard.GetMut(material).AlphaMode = AlphaMode.Blend;
		Frame();
		ShowsLinear(0.125f, 0, 0);
	}

	[GpuFact]
	public void EmissiveTexture()
	{
		var image = Picture(2, 1, 255, 0, 0, 255, 188, 255, 0, 255);
		Wall(new() { BaseColor = Color.Black, Emissive = new(0.5f, 0.25f, 1), EmissiveTexture = image });
		Frame();
		ShowsLinear(0.5f, 0, 0, 20);
		var half = Color.Srgb(188 / 255f, 0, 0).ToLinear().X;
		ShowsLinear(0.5f * half, 0.25f, 0, 44);
	}

	// Each holds back what has it while it is not there, as the base colour does.
	[GpuFact]
	public void EveryTextureIsWaitedFor()
	{
		Ambient.Brightness = 900;
		var there = LinearPixel(255, 255, 255);
		Action<Handle<Image>>[] set = new Action<Handle<Image>>[4];
		var material = Wall(new());
		set[0] = image => Standard.GetMut(material).MetallicRoughnessTexture = image;
		set[1] = image => Standard.GetMut(material).EmissiveTexture = image;
		set[2] = image => Standard.GetMut(material).OcclusionTexture = image;
		set[3] = image => Standard.GetMut(material).NormalMapTexture = image;
		var gone = LinearPixel(0, 0, 0);
		_h.Images.Remove(gone);
		foreach (var use in set)
		{
			use(gone);
			_h.Frame();
			Assert.Equal(Black, Pixel());
			use(there);
			_h.Frame();
			Assert.NotEqual(Black, Pixel());
			use(default);
			_h.Frame();
			Assert.NotEqual(Black, Pixel());
		}
	}

	private static Vector3 Tilted(byte r, byte g, byte b) => Vector3.Normalize(new Vector3(r, g, b) / 255 * 2 - Vector3.One);

	[GpuFact]
	public void NormalMapTilts()
	{
		StandardMaterial values = new() { PerceptualRoughness = 0.8f };
		var wall = WallWithTangents();
		foreach (var (r, g, b) in new (byte, byte, byte)[] { (200, 128, 220), (128, 200, 220), (60, 90, 200) })
		{
			var entity = Spawn(wall, values with { NormalMapTexture = LinearPixel(r, g, b) });
			var sun = Light(Sun, SunAt);
			Frame();
			// Red is to the right, green is up.
			ShowsLight(Sunlit(values, Tilted(r, g, b)));
			World.Delete(entity);
			World.Delete(sun);
		}
	}

	[GpuFact]
	public void FlipNormalMapYTurnsGreenAround()
	{
		StandardMaterial values = new() { PerceptualRoughness = 0.8f };
		Spawn(WallWithTangents(), values with { NormalMapTexture = LinearPixel(150, 200, 220), FlipNormalMapY = true });
		Light(Sun, SunAt);
		Frame();
		ShowsLight(Sunlit(values, Tilted(150, 200, 220) * new Vector3(1, -1, 1)));
	}

	[GpuFact]
	public void NormalMapWithoutTangentsIsIgnoredAndReportedOnceNamingTheMesh()
	{
		StandardMaterial values = new() { PerceptualRoughness = 0.8f };
		var (bare, other) = (Meshes.Add(Mesh.Rectangle(6, 6)), Meshes.Add(Mesh.Cuboid(0.1f, 0.1f, 0.1f)));
		var mapped = Standard.Add(values with { NormalMapTexture = LinearPixel(200, 200, 200) });
		Spawn(bare, mapped);
		Spawn(bare, mapped, At(0, 0, -1));
		Light(Sun, SunAt);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Contains($"mesh {bare.Index} ", source);
		Assert.Contains("tangents", error.Message);
		ShowsLight(Sunlit(values, Vector3.UnitZ));

		// Nothing is missing where there is no light, or no normal map.
		_h.Errors.Clear();
		Spawn(other, Standard.Add(values with { NormalMapTexture = LinearPixel(200, 200, 200), Unlit = true }));
		Spawn(other, values);
		Frame();
		Spawn(other, mapped);
		_h.Frame();
		Assert.Contains($"mesh {other.Index} ", Assert.Single(_h.Errors).Source);
	}

	public enum Mirror { None, Object, Parent, Camera, CameraAndObject }

	[GpuTheory]
	[InlineData(Mirror.None)]
	[InlineData(Mirror.Object)]
	[InlineData(Mirror.Parent)]
	[InlineData(Mirror.Camera)]
	[InlineData(Mirror.CameraAndObject)]
	public void DoubleSidedLightsTheBack(Mirror mirror)
	{
		var mesh = WallWithTangents();
		StandardMaterial values = new() { PerceptualRoughness = 0.8f, CullMode = CullMode.None };
		var parent = World.Entity().Set(new Transform { Scale = new(mirror == Mirror.Parent ? -1 : 1, 1, 1) }).ID;
		if (mirror is Mirror.Camera or Mirror.CameraAndObject)
			World.Get<Transform>(_camera).Scale = new(-1, 1, 1);
		// Its back is towards the camera.
		var turned = new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI), Scale = new(mirror is Mirror.Object or Mirror.CameraAndObject ? -1 : 1, 1, 1) };
		var material = Standard.Add(values);
		var wall = Spawn(mesh, material, turned);
		World.AddChild(parent, wall);
		var sun = Light(Sun, SunAt);
		Frame();
		Assert.Equal(Black, Pixel());
		Standard.GetMut(material).DoubleSided = true;
		Frame();
		ShowsLight(Sunlit(values, Vector3.UnitZ));

		// The normal map is seen from behind too.
		Standard.GetMut(material).NormalMapTexture = LinearPixel(128, 200, 220);
		Frame();
		ShowsLight(Sunlit(values, Tilted(128, 200, 220) * new Vector3(0, -1, 1) + new Vector3(0.001f, 0, 0)));

		// Lit from behind it is dark, and lit where it says that it has no side of its own.
		Standard.GetMut(material).NormalMapTexture = default;
		World.Get<Transform>(sun) = Towards(0, 0, -4);
		Frame();
		Assert.Equal(Black, Pixel());
		Standard.GetMut(material).DoubleSided = false;
		Frame();
		Assert.NotEqual(Black, Pixel());

		// Its front is as it is, double sided or not.
		World.Get<Transform>(wall).Rotation = Quaternion.Identity;
		World.Get<Transform>(sun) = SunAt;
		Frame();
		ShowsLight(Sunlit(values, Vector3.UnitZ));
		Standard.GetMut(material).DoubleSided = true;
		Frame();
		ShowsLight(Sunlit(values, Vector3.UnitZ));
	}

	// Every pixel of a ball, so it is brightest where the formulas say.
	[GpuTheory]
	[InlineData(4, 1, 1)]
	[InlineData(-1, 1, 1)]
	[InlineData(-2, 3, 1)]
	[InlineData(1, -2, -1.5f)]
	public void StretchedAndMirroredNormals(float x, float y, float z)
	{
		// As large as the picture has room for.
		var radius = 1.7f / MathF.Max(MathF.Abs(x), MathF.Abs(y));
		var values = new StandardMaterial { PerceptualRoughness = 0.7f };
		var ball = Spawn(Meshes.Add(Mesh.Sphere(radius, 30)), values);
		var parent = World.Entity().Set(new Transform()).ID;
		World.AddChild(parent, ball);
		Light(Sun, SunAt);
		foreach (var outer in new[] { new(), new Transform { Rotation = Quaternion.CreateFromYawPitchRoll(0.6f, -0.4f, 0.8f), Scale = new(1, 0.8f, -1) } })
		{
			(World.Get<Transform>(ball).Scale, World.Get<Transform>(parent)) = (new(x, y, z), outer);
			Frame();
			var world = Matrix4x4.CreateScale(x, y, z) * outer.ToMatrix();
			Assert.True(Matrix4x4.Invert(world, out var inverse));
			var compared = 0;
			for (var i = 0; i < 64 * 64; i++)
			{
				var (px, py) = (i % 64, i / 64);
				var (from, along) = (Vector3.Transform(Eye, inverse), Vector3.TransformNormal(RayOf(px, py), inverse));
				// Where the ray meets the ball, in the space of the ball.
				float a = along.LengthSquared(), b = Vector3.Dot(from, along), c = from.LengthSquared() - radius * radius;
				var inside = b * b - a * c;
				if (inside <= 0)
					continue;
				var hit = from + along * ((-b - MathF.Sqrt(inside)) / a);
				var normal = Vector3.Normalize(Vector3.TransformNormal(hit, Matrix4x4.Transpose(inverse)));
				// Not at the rim, where a pixel is much of the ball.
				if (Vector3.Dot(normal, -RayOf(px, py)) < 0.35f)
					continue;
				ShowsAbout(LightMath.Radiance(values, normal, -RayOf(px, py), Vector3.Transform(hit, world), Sun, SunAt), px, py);
				compared++;
			}
			Assert.True(compared > 200, $"{compared} pixels");
		}
	}
}
