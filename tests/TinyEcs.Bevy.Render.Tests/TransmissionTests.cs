using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Light that goes through a <see cref="StandardMaterial"/>, spread as by a leaf or straight as by glass.</summary>
public sealed class TransmissionTests : LitScene
{
	private static readonly (int X, int Y)[] s_places = [(44, 14), (5, 60), (32, 32), (50, 24)];
	private static readonly StandardMaterial Leaf = new() { BaseColor = Color.Srgb(0.5f, 0.8f, 0.3f), PerceptualRoughness = 0.7f, DiffuseTransmission = 0.6f };
	/// <summary>Mirrors nothing, so that it shows what is behind it and no more.</summary>
	private static readonly StandardMaterial Clear = new() { SpecularTransmission = 1, PerceptualRoughness = 0, Reflectance = 0 };

	private Handle<Image> Linear(params byte[] pixels)
	{
		var image = Image.FromPixels(pixels.Length / 4, 1, pixels, ImageFormat.Rgba8Unorm);
		image.Filter = ImageFilter.Nearest;
		return _h.Images.Add(image);
	}

	/// <summary>Fills the picture, farther away than <see cref="LitScene.Wall"/>.</summary>
	private ulong Behind(StandardMaterial material, float size = 20) => Spawn(Meshes.Add(Mesh.Rectangle(size, size)), material, At(0, 0, -2));

	/// <summary>From red to blue to the right, and from black to green upwards: each pixel is of another colour.</summary>
	private StandardMaterial Everywhere()
	{
		var pixels = new byte[256 * 256 * 4];
		for (var i = 0; i < 256 * 256; i++)
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)(255 - i % 256), (byte)(255 - i / 256), (byte)(i % 256), 255);
		return new() { BaseColorTexture = _h.Images.Add(Image.FromPixels(256, 256, pixels)), Unlit = true };
	}

	private (int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];

	private static void Near((int R, int G, int B, int A) expected, (int R, int G, int B, int A) got, int by = 3)
		=> Assert.True(Math.Abs(expected.R - got.R) <= by && Math.Abs(expected.G - got.G) <= by && Math.Abs(expected.B - got.B) <= by && expected.A == got.A, $"expected {expected}, got {got}");

	private int MainPasses => 1 + Phases[0].Transmissive.Count;

	[GpuFact]
	public void SunFromBehindShinesThroughALeaf()
	{
		var material = Wall(Leaf);
		DirectionalLight sun = new() { Illuminance = 4000 };
		var at = Towards(2, 3, -6);
		Light(sun, at);
		foreach (var values in new[] { Leaf, Leaf with { DiffuseTransmission = 1 }, Leaf with { Metallic = 0.5f }, Leaf with { Thickness = 0.5f, AttenuationDistance = 1, AttenuationColor = Color.Srgb(0.9f, 0.5f, 0.7f) } })
		{
			Standard.GetMut(material) = values;
			Frame();
			foreach (var (x, y) in s_places)
				ShowsLight(LightMath.Radiance(values, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), sun, at), x, y);
		}
		// Without it the front is dark.
		Standard.GetMut(material) = Leaf with { DiffuseTransmission = 0 };
		Frame();
		Assert.Equal(Black, Pixel());
	}

	/// <summary>Light from where the eye is: the directions to both are the same.</summary>
	[GpuFact]
	public void LampAtTheEyeAndALeaf()
	{
		Wall(Leaf);
		PointLight lamp = new() { Intensity = 200_000 };
		DirectionalLight sun = new() { Illuminance = 500 };
		Light(lamp, At(0, 0, 5));
		Light(sun, Towards(0, 0, 5));
		Frame();
		for (var y = 0; y < 64; y++)
		{
			for (var x = 0; x < 64; x++)
				ShowsLight(LightMath.Radiance(Leaf, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), lamp, At(0, 0, 5)) + LightMath.Radiance(Leaf, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), sun, Towards(0, 0, 5)), x, y);
		}
	}

	[GpuFact]
	public void LeafIsDarkerInFrontBySoMuch()
	{
		Wall(Leaf);
		DirectionalLight sun = new() { Illuminance = 4000 };
		Light(sun, Towards(2, 3, 6));
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(LightMath.Radiance(Leaf, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), sun, Towards(2, 3, 6)), x, y);
	}

	[GpuFact]
	public void LampBehindALeafWithAThickness()
	{
		var values = Leaf with { Thickness = 0.8f };
		Wall(values);
		PointLight lamp = new() { Intensity = 200_000 };
		Light(lamp, At(0.5f, 0.3f, -2));
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(LightMath.Radiance(values, Vector3.UnitZ, -RayOf(x, y), OnWall(x, y), lamp, At(0.5f, 0.3f, -2)), x, y);
	}

	[GpuFact]
	public void LightFromEverywhereGoesThroughALeafToo()
	{
		Ambient.Brightness = 500;
		Wall(Leaf);
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Ambient(Leaf, n, v, Color.White, 500)));

		Ambient.Brightness = 0;
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(SkyboxTests.Even(0.5f, 0.5f, 0.5f)), Intensity = 1 / LightMath.Exposure });
		Frame();
		var color = Leaf.BaseColor.ToLinear().AsVector3() * 0.6f;
		ShowsLight(OfWall((n, v, _) => LightMath.Environment(Leaf, n, v, new(0.5f), new(0.5f)) + color * 0.8f * 0.5f));
	}

	[GpuFact]
	public void ThinGlassShowsWhatIsBehindIt()
	{
		Behind(Everywhere());
		Frame();
		var without = All();
		var material = Wall(Clear);
		Frame();
		foreach (var (expected, got) in without.Zip(All()))
			Near(expected, got, by: 1);

		// In its colour, less by what it mirrors, and by its share.
		var values = Clear with { BaseColor = Color.Srgb(0.9f, 0.5f, 0.7f), Reflectance = 0.8f, SpecularTransmission = 0.7f };
		Standard.GetMut(material) = values;
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(OfWall((n, v, _) => LightMath.Glass(values, n, v, LinearOf(without[y * 64 + x])), x, y), x, y);
	}

	[GpuTheory]
	[InlineData(1.33f, 1)]
	[InlineData(1.5f, 2)]
	[InlineData(0.5f, 1)] // less than 1 is 1
	public void ThickGlassBendsIt(float ior, float scale)
	{
		Behind(Everywhere(), 6);
		Frame();
		var without = All();
		var values = Clear with { Ior = ior, Thickness = 10 / scale };
		// A thickness is in the space of the mesh.
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), values, new Transform { Scale = new(1, 1, scale) });
		Frame();
		values.Ior = MathF.Max(ior, 1);
		foreach (var (x, y) in new[] { (44, 14), (10, 50), (32, 32), (50, 24) })
		{
			var exit = OnWall(x, y) + LightMath.Bent(values, Vector3.UnitZ, -RayOf(x, y)) * 10 - Eye;
			var half = MathF.Tan(MathF.PI / 8);
			var (px, py) = ((exit.X / -exit.Z / half + 1) * 32, (1 - exit.Y / -exit.Z / half) * 32);
			// Between the four pixels around it, which are in sRGB nearly even.
			var (ix, iy) = ((int)(px - 0.5f), (int)(py - 0.5f));
			Near(without[iy * 64 + ix], Pixel(x, y), by: 5);
		}
		if (ior > 1)
			Assert.True(Math.Abs(without[14 * 64 + 44].R - Pixel(44, 14).R) > 5, "the test should show that something moved");
	}

	[GpuFact]
	public void GlassSwallowsLightByItsThickness()
	{
		Behind(Unlit(Color.White));
		var values = Clear with { Ior = 1, Thickness = 0.5f, AttenuationDistance = 2, AttenuationColor = Color.Srgb(0.9f, 0.3f, 0) };
		var material = Wall(values);
		Frame();
		ShowsAbout(OfWall((n, v, _) => LightMath.Glass(values, n, v, Vector3.One)));
		foreach (var none in new[] { 0, float.PositiveInfinity, float.NaN, -1 })
		{
			Standard.GetMut(material).AttenuationDistance = none;
			Frame();
			Near(White, Pixel());
		}
	}

	[GpuFact]
	public void RoughGlassBlurs()
	{
		// White on the left, black on the right.
		Behind(new() { BaseColorTexture = Picture(2, 1, 255, 255, 255, 255, 0, 0, 0, 255), Unlit = true });
		var material = Wall(Clear);
		Frame();
		Near(White, Pixel(31));
		Near(Black, Pixel(32));
		var rough = Clear with { PerceptualRoughness = 0.7f };
		Standard.GetMut(material) = rough;
		foreach (var quality in Enum.GetValues<ScreenSpaceTransmissionQuality>())
		{
			World.Entity(_camera).Set(new ScreenSpaceTransmission { Quality = quality });
			Frame();
			// Of 0.7 squared by 5 metres it is as wide as a tenth of the picture.
			Near(White, Pixel(20));
			Near(Black, Pixel(43));
			var beside = Enumerable.Range(0, 64).Average(y => LinearOf(Pixel(33, y)).X);
			Assert.InRange(beside, 0.1f, 0.5f);
		}
		// What bends no light does not spread it.
		Standard.GetMut(material) = rough with { Ior = 1 };
		Frame();
		Near(White, Pixel(31));
		Near(Black, Pixel(32));
	}

	[GpuFact]
	public void EachStepShowsTheGlassOfTheLast()
	{
		Behind(Unlit(Color.White));
		// The first is the farthest: red, then green, then blue. All three together let nothing through.
		StandardMaterial Pane(Color color) => Clear with { BaseColor = color };
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Pane(Color.Srgb(1, 1, 0)), At(0, 0, -1));
		Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Pane(Color.Srgb(0, 1, 1)), At(0, 0, 1));
		Frame();
		Near((0, 255, 255, 255), Pixel());
		foreach (var steps in new[] { 2, 5, int.MaxValue })
		{
			World.Entity(_camera).Set(new ScreenSpaceTransmission { Steps = steps });
			Frame();
			Near(Green, Pixel());
		}
		World.Entity(_camera).Set(new ScreenSpaceTransmission { Steps = 0 });
		Frame();
		Assert.Equal(Black, Pixel());
		World.Entity(_camera).Set(new ScreenSpaceTransmission { Steps = -3 });
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(0.6f)]
	public void WithoutAPictureTheSurroundingsAreSeenThroughIt(float roughness)
	{
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(SkyboxTests.Even(0.5f, 0.5f, 0.5f)), Intensity = 1 / LightMath.Exposure })
			.Set(new ScreenSpaceTransmission { Steps = 0 });
		Behind(Unlit(Color.White));
		var values = Clear with { PerceptualRoughness = roughness, Thickness = 0.3f, BaseColor = Color.Srgb(0.9f, 0.5f, 0.7f) };
		Wall(values);
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Environment(values, n, v, new(0.5f), new(0.5f)) + LightMath.Glass(values, n, v, new(0.2f * 0.5f))));

		// And where the picture has nothing in it.
		World.Entity(_camera).Set(new ScreenSpaceTransmission());
		_h.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(default);
		World.Entity(_camera).Set(RenderLayers.Layer(1));
		World.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = Meshes.Add(Mesh.Rectangle(6, 6)) }).Set(new MeshMaterial3d<StandardMaterial> { Material = Standard.Add(values) }).Set(RenderLayers.Layer(1));
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Environment(values, n, v, new(0.5f), new(0.5f)) + LightMath.Glass(values, n, v, new(0.2f * 0.5f))));
	}

	/// <summary>A picture has its colours multiplied by their alpha: where glass sees half of nothing, the other half is not darker.</summary>
	[GpuFact]
	public void TransparentClearMakesNoSeamInRoughGlass()
	{
		// What is under a transparent picture.
		_h.App.GetResource<ClearColor>().Value = Color.Black;
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), Unlit(Color.White), At(-10, 0, -2));
		Wall(Clear with { PerceptualRoughness = 0.7f });
		Frame();
		var expected = All();
		Assert.Contains(expected, pixel => pixel.R is > 50 and < 200);
		_h.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(default);
		Frame();
		foreach (var (black, none) in expected.Zip(All()))
			Assert.True(Math.Abs(black.R - none.R) <= 1 && Math.Abs(black.G - none.G) <= 1 && Math.Abs(black.B - none.B) <= 1, $"{none} for {black}");
	}

	/// <summary>What the first camera drew is seen through the glass of the second, which has nothing behind it, as if one had drawn both.</summary>
	[GpuTheory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void GlassOfACameraOverAnother(bool isHdr, bool isMask)
	{
		Behind(Everywhere());
		Frame();
		var without = All();
		var second = SpawnCamera(At(0, 0, 5), order: 1);
		World.Entity(second).Set(Msaa.Off).Set(RenderLayers.Layer(1));
		_h.Get<Camera>(second).ClearColor = ClearColorConfig.None;
		if (isHdr)
			World.Entity(second).Set(new Hdr());
		// Grey, as an alpha is one number for three colours.
		var values = Clear with { BaseColor = Color.Srgb(0.8f, 0.8f, 0.8f), SpecularTransmission = 0.9f, Reflectance = 0.8f, Clearcoat = 1, AlphaMode = isMask ? AlphaMode.Mask(0.5f) : AlphaMode.Opaque };
		World.Entity(Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), values)).Set(RenderLayers.Layer(1));
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(OfWall((n, v, _) => LightMath.Glass(values, n, v, LinearOf(without[y * 64 + x])), x, y), x, y);

		// Something solid of its own is all that is seen through it.
		World.Entity(Behind(Unlit(Color.White))).Set(RenderLayers.Layer(1));
		Frame();
		foreach (var (x, y) in s_places)
			ShowsLight(OfWall((n, v, _) => LightMath.Glass(values, n, v, Vector3.One), x, y), x, y);
	}

	/// <summary>Fog of the second camera lies over what the first one drew, too, as it does over something solid.</summary>
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void FogCoversWhatAnotherCameraShowsThroughGlass(bool isMask)
	{
		Behind(Everywhere());
		var second = SpawnCamera(At(0, 0, 5), order: 1);
		World.Entity(second).Set(Msaa.Off).Set(RenderLayers.Layer(1)).Set(new DistanceFog { Color = Color.Red, Falloff = FogFalloff.Linear(0, 1) });
		_h.Get<Camera>(second).ClearColor = ClearColorConfig.None;
		World.Entity(Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), Clear with { AlphaMode = isMask ? AlphaMode.Mask(0.5f) : AlphaMode.Opaque })).Set(RenderLayers.Layer(1));
		Frame();
		foreach (var (x, y) in s_places)
			Assert.Equal((255, 0, 0, 255), Pixel(x, y));
	}

	/// <summary>Along the surface a clearcoat takes most of the light, also of that which comes from behind.</summary>
	[GpuFact]
	public void ClearcoatDimsWhatComesThrough()
	{
		var eye = new Vector3(6, 0, 1);
		World.Get<Transform>(_camera) = Transform.FromXYZ(6, 0, 1).LookingAt(Vector3.Zero, Vector3.UnitY);
		Behind(Unlit(Color.White), 100);
		var glass = Clear with { Clearcoat = 1, ClearcoatPerceptualRoughness = 1 };
		var material = Wall(glass);
		var v = Vector3.Normalize(eye);
		Assert.InRange(LightMath.BelowCoat(glass, Vector3.UnitZ, v), 0.3f, 0.7f);
		Frame();
		ShowsLight(LightMath.Glass(glass, Vector3.UnitZ, v, Vector3.One));

		var leaf = Leaf with { Clearcoat = 1, ClearcoatPerceptualRoughness = 1 };
		Standard.GetMut(material) = leaf;
		DirectionalLight sun = new() { Illuminance = 4000 };
		Light(sun, Towards(2, 3, -6));
		Frame();
		ShowsLight(LightMath.Radiance(leaf, Vector3.UnitZ, v, Vector3.Zero, sun, Towards(2, 3, -6)));
	}

	/// <summary>As a file may have them, which nobody looked at.</summary>
	[GpuFact]
	public void ValuesOutOfRangeAreTheNearestInRange()
	{
		Behind(Everywhere());
		Light(new DirectionalLight { Illuminance = 4000 }, Towards(2, 3, 6));
		Light(new DirectionalLight { Illuminance = 4000 }, Towards(2, 3, -6));
		var material = Wall(new());
		(int, int, int, int)[] Of(StandardMaterial values)
		{
			Standard.GetMut(material) = values;
			Frame();
			return All();
		}
		var clear = Clear with { AttenuationColor = Color.Srgb(0.9f, 0.5f, 0.7f), AttenuationDistance = 1, Reflectance = 0.5f };
		Assert.Equal(Of(clear with { Clearcoat = 1 }), Of(clear with { Clearcoat = 7 }));
		Assert.Equal(Of(clear with { SpecularTransmission = 1 }), Of(clear with { SpecularTransmission = 3 }));
		Assert.Equal(Of(clear), Of(clear with { Thickness = -2 }));
		Assert.Equal(Of(Leaf with { DiffuseTransmission = 1 }), Of(Leaf with { DiffuseTransmission = 2 }));
		var mesh = Mesh.Rectangle(6, 6);
		mesh.GenerateTangents();
		material = Standard.Add(new());
		Spawn(Meshes.Add(mesh), material, At(0, 0, 0.1f));
		Assert.Equal(Of(new() { AnisotropyStrength = 1 }), Of(new() { AnisotropyStrength = 4 }));
	}

	[GpuFact]
	public void SkyIsSeenThroughItAndWhatIsBlendedIsNot()
	{
		World.Entity(_camera).Set(new Skybox { Image = _h.Images.Add(SkyboxTests.Even(0, 0.5f, 0)), Brightness = 1 / LightMath.Exposure });
		Wall(Clear);
		var pane = Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), new StandardMaterial { BaseColor = Color.Srgb(1, 0, 0) with { A = 0.5f }, Unlit = true, AlphaMode = AlphaMode.Blend }, At(0, 0, -2));
		Frame();
		ShowsAbout(new(0, 0.5f, 0));
		// In front of it, it covers it.
		_h.Get<Transform>(pane) = At(0, 0, 1);
		Frame();
		ShowsAbout(new(0.5f, 0.25f, 0));
	}

	[GpuTheory]
	[InlineData(false, Tonemapping.None)]
	[InlineData(true, Tonemapping.None)]
	[InlineData(false, Tonemapping.TonyMcMapface)]
	[InlineData(false, Tonemapping.AcesFitted)]
	[InlineData(false, Tonemapping.Reinhard)]
	[InlineData(true, Tonemapping.TonyMcMapface)]
	public void PictureIsAsBrightThroughIt(bool isHdr, Tonemapping curve)
	{
		World.Entity(_camera).Set(curve);
		if (isHdr)
			World.Entity(_camera).Set(new Hdr());
		Behind(Unlit(Color.Srgb(0.5f, 0.45f, 0.4f)));
		Frame();
		var without = Pixel();
		Wall(Clear);
		Frame();
		// Bevy too takes the curve back only by the length of the colour.
		Near(without, Pixel(), by: isHdr || curve == Tonemapping.None ? 1 : curve == Tonemapping.AcesFitted ? 25 : 12);
	}

	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void EdgesStaySmooth(Msaa msaa)
	{
		World.Entity(_camera).Set(msaa);
		var turned = new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) };
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), Unlit(Color.White), turned);
		Frame();
		var without = All();
		Assert.Equal(msaa == Msaa.Sample4, without.Any(pixel => pixel.R is > 20 and < 235));
		// Beside it, so that there are two passes and it is drawn in the first.
		Spawn(Meshes.Add(Mesh.Rectangle(0.2f, 0.2f)), Clear, At(-1.5f, 1.5f, 0));
		Frame();
		Assert.Equal(2, MainPasses);
		Assert.Equal(without, All());
	}

	[GpuFact]
	public void WithAPrepassAndOcclusionToo()
	{
		World.Entity(_camera).Set(new ScreenSpaceAmbientOcclusion()).Set(new TemporalAntiAliasing()).Set(new Hdr());
		Behind(Unlit(Color.Srgb(0.2f, 0.4f, 0.6f)));
		Ambient.Brightness = 500;
		Wall(Clear);
		for (var i = 0; i < 4; i++)
			Frame();
		Near((51, 102, 153, 255), Pixel(), by: 2);
	}

	[GpuFact]
	public void TexturesMultiply()
	{
		Behind(Unlit(Color.White));
		var (half, gone) = (Linear(128, 64, 255, 102), Linear(0, 0, 0, 0));
		_h.Images.Remove(gone);
		var values = Clear with { AttenuationColor = Color.Srgb(0.9f, 0.3f, 0.2f), AttenuationDistance = 1, Thickness = 2, DiffuseTransmission = 0.8f };
		var material = Wall(values with { SpecularTransmissionTexture = half, ThicknessTexture = half, DiffuseTransmissionTexture = half });
		DirectionalLight sun = new() { Illuminance = 4000 };
		Light(sun, Towards(1, 1, -6));
		Frame();
		var expected = values with { SpecularTransmission = 128 / 255f, Thickness = 2 * 64 / 255f, DiffuseTransmission = 0.8f * 102 / 255 };
		ShowsLight(OfWall((n, v, p) => LightMath.Glass(expected, n, v, Vector3.One) + LightMath.Radiance(expected, n, v, p, sun, Towards(1, 1, -6))));

		foreach (var use in new Action<Handle<Image>>[]
		{
			image => Standard.GetMut(material).SpecularTransmissionTexture = image, image => Standard.GetMut(material).ThicknessTexture = image, image => Standard.GetMut(material).DiffuseTransmissionTexture = image,
		})
		{
			use(gone);
			Frame();
			Near(White, Pixel());
			use(default);
			Frame();
			Assert.NotEqual(White, Pixel());
		}
	}

	[GpuFact]
	public void TurnedOnAndOffWhilePlaying()
	{
		Behind(Unlit(Color.Srgb(1, 0, 0)));
		var material = Wall(Unlit(Color.Srgb(0, 0, 1)));
		foreach (var mode in new[] { AlphaMode.Opaque, AlphaMode.Mask(0.5f), AlphaMode.Blend })
		{
			Standard.GetMut(material) = Clear with { AlphaMode = mode };
			Frame();
			Near(Red, Pixel());
			Assert.Equal(2, MainPasses);
			Standard.GetMut(material) = Unlit(Color.Srgb(0, 0, 1)) with { AlphaMode = mode };
			Frame();
			Near(Blue, Pixel());
			Assert.Equal(1, MainPasses);
		}
	}

	[GpuFact]
	public void ItsHolesAreHoles()
	{
		Behind(Unlit(Color.White));
		Wall(Clear with { BaseColorTexture = Picture(2, 1, 255, 0, 0, 255, 255, 0, 0, 0), AlphaMode = AlphaMode.Mask(0.5f) });
		Frame();
		Near(Red, Pixel(10));
		Near(White, Pixel(50));
	}

	// Nothing that it takes is there without something to see through.
	[Fact]
	public void CostsNothingWithoutAndOnePassMoreForEachStep()
	{
		var device = new BlankDevice();
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		var camera = world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } }).Set(new ScreenSpaceTransmission { Steps = 2 }).ID;
		var (meshes, materials) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		var mesh = meshes.Add(Mesh.Cuboid());
		int Passes() { h.Frame(); h.Frame(); return device.Passes.Count(pass => pass == "camera pass"); }
		void Add(StandardMaterial material, Transform at) => world.Entity().Set(at).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(material) });
		Add(new() { DiffuseTransmission = 1 }, new());
		// Behind the camera.
		Add(Clear, At(0, 0, 20));
		Assert.Equal(1, Passes());
		Add(Clear, At(1, 0, 0));
		Assert.Equal(2, Passes());
		Add(Clear, At(-1, 0, 0));
		Add(Clear, At(-1, 1, 0));
		Assert.Equal(3, Passes());
		world.Get<ScreenSpaceTransmission>(camera).Steps = 0;
		Assert.Equal(1, Passes());
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
	}

	[Fact]
	public void DeviceWithoutPrepassHasOnePassAndSaysSo()
	{
		var device = new BlankDevice { HasPrepass = false };
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		var world = h.App.GetWorld();
		world.Entity().Set(At(0, 0, 5)).Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		h.Frame();
		Assert.Empty(h.Errors);
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(Clear) });
		h.Frame();
		h.Frame();
		Assert.Contains("environment map", Assert.Single(h.Errors).Error.Message);
		Assert.Single(device.Passes, "camera pass");
		// And what the camera has drawn goes over the image.
		Assert.Equal(2, device.Draws);
		Assert.Empty(device.Mistakes);
	}
}
