using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Light that is laid over a mesh by its second set of UVs.</summary>
public sealed class LightmapTests : LitScene
{
	private static readonly StandardMaterial Plaster = new() { BaseColor = Color.Srgb(0.8f, 0.7f, 0.5f), PerceptualRoughness = 0.8f, LightmapExposure = 1 / LightMath.Exposure };
	private static readonly (int X, int Y)[] s_places = [(5, 9), (20, 50), (32, 32), (44, 14), (59, 58)];

	/// <summary>The wall of <see cref="LitScene.Wall"/>, with UVs of its own for light: (0, 0) at the bottom left and (1, 1) at the top right. The first set is all 0.</summary>
	private static Mesh WallMesh(float size = 6)
	{
		var mesh = Mesh.Rectangle(size, size);
		mesh.Uvs = new Vector2[4];
		mesh.Uvs1 = [.. mesh.Positions.Select(UvOf)];
		return mesh;

		Vector2 UvOf(Vector3 at) => new Vector2(at.X, at.Y) / size + new Vector2(0.5f);
	}

	private static Vector2 UvAt(int x, int y) => new Vector2(OnWall(x, y).X, OnWall(x, y).Y) / 6 + new Vector2(0.5f);

	/// <summary>Linear, and not smoothed unless said.</summary>
	private Handle<Image> Light(int width, byte[] pixels, ImageFilter filter = ImageFilter.Nearest)
	{
		var image = Image.FromPixels(width, pixels.Length / width / 4, pixels, ImageFormat.Rgba8Unorm);
		(image.Filter, image.AddressMode) = (filter, ImageAddressMode.ClampToEdge);
		return _h.Images.Add(image);
	}

	private Handle<Image> Even(byte r, byte g, byte b) => Light(1, [r, g, b, 255]);

	private ulong Lit(StandardMaterial material, Lightmap lightmap, Mesh? mesh = null, Transform? at = null)
	{
		var entity = Spawn(Meshes.Add(mesh ?? WallMesh()), material, at);
		World.Entity(entity).Set(lightmap);
		return entity;
	}

	// Of a material whose exposure takes that of the camera back.
	private static Vector3 Of(in StandardMaterial m, Vector3 light) => m.BaseColor.ToLinear().AsVector3() * (1 - m.Metallic) * light * m.LightmapExposure * LightMath.Exposure;

	private static Vector3 Rgb(byte r, byte g, byte b) => new Vector3(r, g, b) / 255;

	private void Culls(bool onGpu) => _h.CullsOnGpu(onGpu);

	private (int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];

	[GpuTheory]
	[BothWays]
	public void LiesByTheSecondUvs(bool isOnGpu)
	{
		Culls(isOnGpu);
		// Top left, top right, bottom left, bottom right in the image, whose v goes down; on the wall it goes up.
		Lit(Plaster, new() { Image = Light(2, [200, 0, 0, 255, 0, 200, 0, 255, 0, 0, 200, 255, 90, 90, 90, 255]) });
		Frame();
		ShowsAbout(Of(Plaster, Rgb(200, 0, 0)), 10, 50);
		ShowsAbout(Of(Plaster, Rgb(0, 200, 0)), 50, 50);
		ShowsAbout(Of(Plaster, Rgb(0, 0, 200)), 10, 10);
		ShowsAbout(Of(Plaster, Rgb(90, 90, 90)), 50, 10);
	}

	/// <summary>One image with the light of many: each shows its own part, alone and beside others with the same mesh and material.</summary>
	[GpuTheory]
	[BothWays]
	public void EachHasItsPartOfItsImage(bool isOnGpu)
	{
		Culls(isOnGpu);
		_h.App.FewThings = 1;
		Handle<Image>[] images = [Light(2, [200, 0, 0, 255, 0, 200, 0, 255]), Light(2, [0, 0, 200, 255, 90, 90, 90, 255])];
		Vector3[] colors = [Rgb(200, 0, 0), Rgb(0, 200, 0), Rgb(0, 0, 200), Rgb(90, 90, 90)];
		var mesh = Meshes.Add(WallMesh(0.8f));
		var materials = new[] { Plaster, Plaster with { AlphaMode = AlphaMode.Mask(0.5f) }, Plaster with { AlphaMode = AlphaMode.Blend } }.Select(Standard.Add).ToArray();
		var entities = new ulong[16];
		for (var i = 0; i < 16; i++)
		{
			entities[i] = Spawn(mesh, materials[i % 3], At(i % 4 - 1.5f, i / 4 - 1.5f, 0));
			World.Entity(entities[i]).Set(LightOf(i * 7 % 4));
		}
		Frame();
		for (var i = 0; i < 16; i++)
			Shows(i, i * 7 % 4);

		// Written in place: another part, and another image.
		World.Get<Lightmap>(entities[5]) = LightOf(i: 2);
		World.Get<Lightmap>(entities[6]).UvRect = LightOf(i: 1).UvRect;
		Frame();
		Shows(5, 2);
		Shows(6, 6 * 7 % 4 / 2 * 2 + 1);
		Shows(7, 7 * 7 % 4);

		Lightmap LightOf(int i) => new() { Image = images[i / 2], UvRect = new() { Min = new(i % 2 / 2f, 0), Max = new(i % 2 / 2f + 0.5f, 1) } };
		void Shows(int i, int light) => ShowsAbout(Of(Plaster, colors[light]), 32 + (int)((i % 4 - 1.5f) * 15.4f), 32 - (int)((i / 4 - 1.5f) * 15.4f));
	}

	[GpuFact]
	public void ExposureOfTheMaterialMultipliesIt()
	{
		var material = Standard.Add(Plaster);
		World.Entity(Spawn(Meshes.Add(WallMesh()), material)).Set(new Lightmap { Image = Even(200, 100, 50) });
		foreach (var values in new[] { Plaster, Plaster with { LightmapExposure = 300 }, Plaster with { Metallic = 0.5f } })
		{
			Standard.GetMut(material) = values;
			Frame();
			ShowsLight(Of(values, Rgb(200, 100, 50)));
		}
		// As it is in the image, in cd/m²: with 1 the camera shows next to nothing of it.
		Standard.GetMut(material) = Plaster with { LightmapExposure = 1 };
		Frame();
		ShowsAbout(Of(Plaster with { LightmapExposure = 1 }, Rgb(200, 100, 50)));
		Standard.GetMut(material) = Plaster with { LightmapExposure = 0 };
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void BicubicIsACubicSpline()
	{
		byte[] values = [0, 40, 255, 90, 255, 10, 60, 200, 20, 220, 130, 0, 255, 70, 5, 180];
		var image = Light(4, [.. values.SelectMany(value => (byte[])[value, value, value, 255])], ImageFilter.Linear);
		var white = Plaster with { BaseColor = Color.White };
		var entity = Lit(white, new() { Image = image });
		Frame();
		var straight = All();
		World.Get<Lightmap>(entity).BicubicSampling = true;
		Frame();
		Assert.NotEqual(straight, All());
		foreach (var (x, y) in s_places)
		{
			var at = UvAt(x, y) * 4 - new Vector2(0.5f);
			var sum = 0f;
			for (var row = 0; row < 4; row++)
			{
				for (var column = 0; column < 4; column++)
					sum += Spline(at.X - (MathF.Floor(at.X) - 1 + column)) * Spline(at.Y - (MathF.Floor(at.Y) - 1 + row)) * ValueAt((int)MathF.Floor(at.X) - 1 + column, (int)MathF.Floor(at.Y) - 1 + row);
			}
			ShowsLight(new(sum), x, y);
		}

		float ValueAt(int x, int y) => values[Math.Clamp(y, 0, 3) * 4 + Math.Clamp(x, 0, 3)] / 255f;
		static float Spline(float t)
		{
			t = MathF.Abs(t);
			return t < 1 ? 2 / 3f - t * t + t * t * t / 2 : t < 2 ? (2 - t) * (2 - t) * (2 - t) / 6 : 0;
		}
	}

	[GpuFact]
	public void TakesThePlaceOfTheDiffuseLightOfTheSurroundingsAlone()
	{
		var material = Plaster with { Reflectance = 1, PerceptualRoughness = 0.3f };
		Lit(material, new() { Image = Even(60, 60, 60) });
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(SkyboxTests.Even(0.5f, 0.5f, 0.5f)), Intensity = 1 / LightMath.Exposure });
		Frame();
		var expected = Of(material, Rgb(60, 60, 60)) + OfWall((n, v, _) => LightMath.Environment(material, n, v, default, new(0.5f)));
		ShowsLight(expected);

		// All others are added.
		Ambient.Brightness = 100;
		DirectionalLight sun = new() { Illuminance = 500 };
		Light(sun, Towards(1, 2, 3));
		Frame();
		ShowsLight(expected + OfWall((n, v, p) => LightMath.Ambient(material, n, v, Color.White, 100) + LightMath.Radiance(material, n, v, p, sun, Towards(1, 2, 3))));
	}

	[GpuFact]
	public void IsLeftOutWhileItsImageIsNotThere()
	{
		Ambient.Brightness = 300;
		var plain = OfWall((n, v, _) => LightMath.Ambient(Plaster, n, v, Color.White, 300));
		var entity = Lit(Plaster, new());
		Frame();
		ShowsLight(plain);

		var image = _h.Images.Reserve();
		World.Get<Lightmap>(entity).Image = image;
		Frame();
		ShowsLight(plain);
		_h.Images.Insert(image, Image.FromPixels(1, 1, [90, 80, 70, 255], ImageFormat.Rgba8Unorm));
		Frame();
		ShowsLight(plain + Of(Plaster, Rgb(90, 80, 70)));
		_h.Images.Remove(image);
		Frame();
		ShowsLight(plain);

		// And without the component.
		World.Get<Lightmap>(entity).Image = Even(90, 80, 70);
		Frame();
		ShowsLight(plain + Of(Plaster, Rgb(90, 80, 70)));
		World.Entity(entity).Unset<Lightmap>();
		Frame();
		ShowsLight(plain);
	}

	[GpuFact]
	public void MeshWithoutASecondSetIsReportedOnceAndDrawnWithout()
	{
		Ambient.Brightness = 300;
		var plain = OfWall((n, v, _) => LightMath.Ambient(Plaster, n, v, Color.White, 300));
		var mesh = Meshes.Add(Mesh.Rectangle(6, 6));
		World.Entity(Spawn(mesh, Plaster)).Set(new Lightmap { Image = Even(90, 80, 70) });
		_h.Frame();
		Cube(Plaster, At(30, 0, 0));
		_h.Frame();
		var error = Assert.Single(_h.Errors);
		Assert.Contains("Mesh.Uvs1", error.Error.Message);
		ShowsLight(plain);

		// It gets one, and loses it.
		_h.Errors.Clear();
		Meshes.GetMut(mesh) = WallMesh();
		Frame();
		ShowsLight(plain + Of(Plaster, Rgb(90, 80, 70)));
		Meshes.GetMut(mesh).Uvs1 = null;
		Frame();
		ShowsLight(plain);
	}

	[GpuFact]
	public void WhatIsBentHasNone()
	{
		Ambient.Brightness = 300;
		var mesh = WallMesh();
		mesh.Joints = new VertexJoints[4];
		mesh.JointWeights = [.. Enumerable.Repeat(Vector4.UnitX, 4)];
		var entity = Lit(Plaster, new() { Image = Even(90, 80, 70) }, mesh);
		World.Entity(entity).Set(new SkinnedMesh { Joints = [World.Entity().Set(new Transform()).ID], InverseBindposes = [Matrix4x4.Identity] });
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(Plaster, n, v, Color.White, 300)));
		// Its buffers have both sets.
		World.Entity(entity).Unset<SkinnedMesh>();
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(Plaster, n, v, Color.White, 300)) + Of(Plaster, Rgb(90, 80, 70)));
	}

	[GpuTheory]
	[BothWays]
	public void WithEffectsThatNeedAPrepass(bool isOnGpu)
	{
		Culls(isOnGpu);
		var entity = Lit(Plaster, new() { Image = Even(200, 100, 50) });
		Lit(Plaster with { AlphaMode = AlphaMode.Mask(0.5f) }, new() { Image = Even(100, 200, 50) }, WallMesh(1), At(0, 0, 1));
		// One without lies beside it.
		Cube(Plaster, At(1.5f, 0, 1));
		foreach (var add in new Action<EntityView>[] { camera => camera.Set(new MotionBlur()), camera => camera.Set(new ScreenSpaceAmbientOcclusion()), camera => camera.Set(new TemporalAntiAliasing()) })
		{
			add(World.Entity(_camera));
			for (var i = 0; i < 3; i++)
			{
				// What has one does not move, for them.
				World.Get<Transform>(entity).Translation.Z -= 0.001f;
				Frame();
			}
			ShowsLight(Of(Plaster, Rgb(200, 100, 50)), 10, 50);
			ShowsLight(Of(Plaster, Rgb(100, 200, 50)), 32, 32);
		}
	}

	[GpuFact]
	public void TogetherWithWhatElseAMaterialHas()
	{
		Ambient.Brightness = 300;
		// So flat that a clearcoat takes much of what is below it.
		var above = World.Get<Transform>(_camera);
		World.Get<Transform>(_camera) = LookingFrom(6, 0, 1);
		var lightmap = new Lightmap { Image = Even(90, 80, 70) };
		var coated = Plaster with { Clearcoat = 1, ClearcoatPerceptualRoughness = 0.4f };
		var material = Standard.Add(coated);
		var entity = Spawn(Meshes.Add(WallMesh()), material);
		Frame();
		var plain = LinearOf(Pixel());
		World.Entity(entity).Set(lightmap);
		Frame();
		ShowsLight(plain + Of(coated, Rgb(90, 80, 70)) * LightMath.BelowCoat(coated, Vector3.UnitZ, Vector3.Normalize(new(6, 0, 1))));
		World.Get<Transform>(_camera) = above;

		// Of glass that lets half through, the half that is left.
		Ambient.Brightness = 0;
		Standard.GetMut(material) = Plaster with { SpecularTransmission = 0.5f };
		Frame();
		ShowsLight(Of(Plaster, Rgb(90, 80, 70)) * 0.5f);
	}

	[GpuFact]
	public void ShadowsFallOnItAndOfIt()
	{
		Lit(Plaster, new() { Image = Even(60, 50, 40) });
		// In front of the wall, out of the picture: its shadow falls into the middle.
		Lit(Plaster, new() { Image = Even(60, 50, 40) }, WallMesh(1), At(0, 3, 3) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 4) });
		DirectionalLight sun = new() { Illuminance = 3000, ShadowMapsEnabled = true };
		Light(sun, Towards(0, 3, 3));
		Frame();
		var light = Of(Plaster, Rgb(60, 50, 40));
		ShowsLight(light);
		ShowsLight(light + OfWall((n, v, p) => LightMath.Radiance(Plaster, n, v, p, sun, Towards(0, 3, 3)), 5, 32), 5, 32);
	}

	private struct Paint : IMaterial<Paint>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, new Vector4(0.5f, 0.4f, 0.3f, 1));
	}

	[GpuFact]
	public void MaterialOfYourOwnMayShowIt()
	{
		_h.App.AddPlugin(new MaterialPlugin<Paint>
		{
			FragmentShader = _h.Shaders.Add(new()
			{
				Source = """
					#import tinyecs::pbr
					@group(2) @binding(0) var<uniform> color: vec4f;
					@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
						var pbr_input = pbr_input_new();
						pbr_input.material.base_color = color;
						pbr_input.world_position = in.world_position;
						pbr_input.world_normal = normalize(in.world_normal);
						pbr_input.N = pbr_input.world_normal;
						pbr_input.V = calculate_view(in.world_position);
					#ifdef LIGHTMAP
						pbr_input.lightmap_light = tinyecs_lightmap_light(in, 1000);
					#endif
						return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
					}
					""",
			}),
		});
		var entity = Spawn(Meshes.Add(WallMesh()), new Paint());
		Frame();
		Assert.Equal(Black, Pixel());
		World.Entity(entity).Set(new Lightmap { Image = Even(200, 100, 50) });
		Frame();
		ShowsLight(new Vector3(0.5f, 0.4f, 0.3f) * Rgb(200, 100, 50) * 1000 * LightMath.Exposure);
	}

	[Fact]
	public void SecondUvsLieInBuffersOfTheirOwn()
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = new RenderHarness(device: device, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var meshes = h.App.GetResource<Assets<Mesh>>();
		var plain = WallMesh();
		plain.Uvs1 = null;
		var both = WallMesh();
		(both.Joints, both.JointWeights) = (new VertexJoints[4], new Vector4[4]);
		var handles = new[] { plain, WallMesh(), both, WallMesh(3) }.Select(meshes.Add).ToArray();
		h.Frame();
		Assert.Empty(h.Errors);
		var gpu = h.Render.App.GetResource<GpuMeshes>();
		Assert.Equal([(false, false), (false, true), (true, true), (false, true)], handles.Select(handle => (gpu[handle.Index].HasJoints, gpu[handle.Index].HasUvs1)));
		Assert.Equal(3, handles.Select(handle => gpu[handle.Index].Vertices.Buffer).Distinct().Count());
		Assert.Equal(gpu[handles[1].Index].Vertices.Buffer, gpu[handles[3].Index].Vertices.Buffer);
		Assert.Equal((3, 1, 2), (Count("mesh vertices"), Count("mesh joints"), Count("mesh lightmap UVs")));

		int Count(string label) => device.Data.Count(data => data.Label == label);
	}

	[Fact]
	public void SecondUvsHaveToBeAsManyAsPositions()
	{
		var mesh = WallMesh();
		mesh.Uvs1 = new Vector2[3];
		Assert.Contains("second set", mesh.Check());
	}

	/// <summary>One bind group for each image and threshold, beside the layout, which goes when nothing has it any more.</summary>
	[Fact]
	public void BindGroupsAreSharedAndReleased()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(device: device, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var (meshes, materials) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		var mesh = meshes.Add(WallMesh());
		var world = h.App.GetWorld();
		Handle<Image>[] images = [h.Images.Add(Image.FromPixels(1, 1, [1, 2, 3, 4])), h.Images.Add(Image.FromPixels(1, 1, [1, 2, 3, 4]))];
		var entities = new List<ulong>();
		for (var i = 0; i < 12; i++)
		{
			entities.Add(world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = mesh }).Set(new Lightmap { Image = images[i % 2] })
				.Set(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(new() { AlphaMode = i % 3 == 0 ? AlphaMode.Mask(0.3f) : AlphaMode.Opaque }) }).ID);
		}
		h.Frame();
		Assert.Equal(5, device.Live.Count(label => label == "lightmap"));
		for (var i = 0; i < 12; i += 2)
			world.Entity(entities[i]).Delete();
		h.Frame();
		h.Frame();
		Assert.Equal(3, device.Live.Count(label => label == "lightmap"));
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}
}
