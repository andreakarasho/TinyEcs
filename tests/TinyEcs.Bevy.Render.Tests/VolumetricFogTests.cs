using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary><see cref="FogVolume"/>s, most often between the camera and a wall that shines by itself.</summary>
public sealed class VolumetricFogTests : LitScene
{
	private static readonly VolumetricFog s_dark = new() { AmbientIntensity = 0 };
	private static readonly StandardMaterial s_black = Unlit(Color.Black);

	private VolumetricFog Shows
	{
		set => World.Entity(_camera).Set(value);
	}

	private EntityView Volume(in FogVolume fog, Vector3 at, Vector3 size) => World.Entity().Set(new Transform { Translation = at, Scale = size }).Set(fog);

	// How long the ray through a pixel is within a box that it enters and leaves through the sides along Z.
	private static float Through(float depth, int x = 32, int y = 32) => depth / -RayOf(x, y).Z;

	[Fact]
	public void Defaults()
	{
		Assert.Equal((Color.White, 0.1f, 0f, 64), (new VolumetricFog().AmbientColor, new VolumetricFog().AmbientIntensity, new VolumetricFog().Jitter, new VolumetricFog().StepCount));
		var fog = new FogVolume();
		Assert.Equal((Color.White, 0.1f, default, Vector3.Zero), (fog.FogColor, fog.DensityFactor, fog.DensityTexture, fog.DensityTextureOffset));
		Assert.Equal((0.3f, 0.3f, 0.5f, Color.White, 1f), (fog.Absorption, fog.Scattering, fog.ScatteringAsymmetry, fog.LightTint, fog.LightIntensity));
	}

	[GpuTheory]
	[InlineData(false, 0, 64)]
	[InlineData(true, 0, 64)]
	[InlineData(false, 1, 5)] // as bright with few steps
	public void HidesWhatIsBehindAndShines(bool isMultisampled, float jitter, int steps)
	{
		var behind = Color.Srgb(0.7f, 0.5f, 0.3f);
		Wall(Unlit(behind));
		VolumetricFog camera = new() { AmbientColor = Color.Srgb(0.5f, 0.8f, 1), AmbientIntensity = 0.2f, Jitter = jitter, StepCount = steps };
		World.Entity(_camera).Set(isMultisampled ? Msaa.Sample4 : Msaa.Off).Set(camera);
		FogVolume fog = new()
		{
			DensityFactor = 0.8f, Absorption = 0.2f, Scattering = 0.4f, FogColor = Color.Srgb(1, 0.9f, 0.7f), LightTint = Color.Srgb(0.8f, 1, 1), LightIntensity = 1.5f, ScatteringAsymmetry = 0.3f,
		};
		Volume(fog, new(0, 0, 1.5f), new(8, 8, 2));
		var towards = Towards(2, 3, -1);
		DirectionalLight sun = new() { Illuminance = 4000, Color = Color.Srgb(1, 0.8f, 0.8f) };
		World.Entity().Set(towards).Set(sun).Set(new VolumetricLight());
		World.Entity().Set(Towards(-2, 3, -1)).Set(new DirectionalLight { Illuminance = 9000 }); // it does not shine in it
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (4, 4), (60, 32), (20, 58) })
		{
			var light = Color.Srgb(1, 0.8f, 0.8f).ToLinear().AsVector3() * sun.Illuminance * LightMath.Phase(fog.ScatteringAsymmetry, Vector3.Dot(RayOf(x, y), -towards.Forward));
			ShowsLight(LightMath.FogVolume(fog, camera, behind.ToLinear().AsVector3(), Through(2, x, y), light), x, y);
		}
	}

	[GpuFact]
	public void EndsAtWhatIsSeen()
	{
		Shows = new();
		FogVolume fog = new() { DensityFactor = 1 };
		Wall(s_black);
		var volume = Volume(fog, new(0, 0, 0), new(20, 20, 4)); // half of it is behind the wall
		Frame();
		ShowsLight(LightMath.FogVolume(fog, new(), default, Through(2), default));
		volume.Set(new Transform { Translation = new(0, 0, -5), Scale = new(20, 20, 4) }); // all of it
		Frame();
		Assert.Equal(Black, Pixel());
		volume.Set(new Transform { Translation = new(0, 0, 5), Scale = new(20, 20, 4) }); // the camera is in it
		Frame();
		ShowsLight(LightMath.FogVolume(fog, new(), default, Through(2 - 0.1f), default)); // from the near plane on
		volume.Set(new Transform { Translation = new(0, 0, 9), Scale = new(20, 20, 4) }); // behind it
		Frame();
		Assert.Equal(Black, Pixel());
		volume.Set(new Transform { Translation = new(1, 0, 2), Scale = new(1, 1, 1), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) }); // at the side
		Frame();
		Assert.Equal(Black, Pixel(20));
		Assert.True(Pixel(47).R > 20, $"{Pixel(47)}");
	}

	[GpuFact]
	public void OverTheSkyAndInAnOrthographicView()
	{
		Shows = new() { AmbientIntensity = 0.3f };
		FogVolume fog = new() { DensityFactor = 1 };
		Volume(fog, new(0, 0, 1), new(4, 4, 2));
		Frame();
		ShowsLight(LightMath.FogVolume(fog, new() { AmbientIntensity = 0.3f }, default, Through(2), default));
		World.Entity(_camera).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(8) });
		Frame();
		foreach (var x in new[] { 18, 32, 46 })
			ShowsLight(LightMath.FogVolume(fog, new() { AmbientIntensity = 0.3f }, default, 2, default), x);
		Assert.Equal(Black, Pixel(12));
	}

	[GpuTheory]
	[InlineData("sun", false)]
	[InlineData("spot", false)]
	[InlineData("point", false)]
	[InlineData("sun", true)]
	[InlineData("spot", true)]
	[InlineData("point", true)]
	public void ShaftsOfLight(string kind, bool castsShadows)
	{
		Shows = s_dark;
		Volume(new() { DensityFactor = 0.3f, ScatteringAsymmetry = 0 }, Vector3.Zero, new(5, 5, 1));
		// Above the volume: under it there is no light to the left.
		Cube(s_black, new Transform { Translation = new(-2, 2.75f, 0), Scale = new(3, 0.1f, 4) });
		var above = At(0, 6, 0).LookingAt(Vector3.Zero, Vector3.UnitZ);
		var light = World.Entity().Set(above).Set(new VolumetricLight());
		_ = kind switch
		{
			"sun" => light.Set(new DirectionalLight { Illuminance = 60_000, ShadowMapsEnabled = castsShadows }),
			"spot" => light.Set(new SpotLight { Intensity = 300_000, ShadowMapsEnabled = castsShadows }),
			_ => light.Set(new PointLight { Intensity = 300_000, ShadowMapsEnabled = castsShadows }),
		};
		Frame();
		var (left, right) = (Pixel(11), Pixel(52));
		Assert.InRange(right.R, 40, 250);
		if (castsShadows)
			Assert.Equal(Black, left);
		else
			Assert.True(Math.Abs(left.R - right.R) < 12, $"{left}, {right}");
	}

	[GpuFact]
	public void LampsByTheFormula()
	{
		Shows = s_dark;
		FogVolume fog = new() { DensityFactor = 0.2f };
		Wall(s_black);
		Volume(fog, new(0, 0, 1), new(4, 4, 0.02f));
		PointLight lamp = new() { Intensity = 9_000_000, Range = 6 };
		World.Entity().Set(At(0.5f, 1, 2)).Set(lamp).Set(new VolumetricLight());
		Frame();
		var p = Eye + RayOf(20, 20) * (4 / -RayOf(20, 20).Z);
		var light = new Vector3(lamp.Intensity / (4 * MathF.PI) * LightMath.Falloff(Vector3.Distance(p, new(0.5f, 1, 2)), lamp.Range));
		ShowsLight(LightMath.FogVolume(fog, s_dark, default, Through(0.02f, 20, 20), light), 20, 20);
		// 17 in reach of it.
		for (var i = 0; i < 16; i++)
			World.Entity().Set(At(0, 0, -5)).Set(new PointLight { Range = 9 }).Set(new VolumetricLight());
		_h.Frame();
		_h.Frame();
		Assert.Contains("more than 16 point and spot lights", Assert.Single(_h.Errors).Error.Message);
	}

	[GpuFact]
	public void AsThickAsATextureSays()
	{
		Shows = new();
		// Two pixels wide, three layers deep: nothing at the left, and from the back to the front 0, 1 and 0.4 at the right.
		var texture = _h.Images.Add(new() { Width = 2, Height = 1, ArrayLayers = 3, Format = ImageFormat.R8Unorm, Filter = ImageFilter.Nearest, Data = [0, 0, 0, 255, 0, 102] });
		FogVolume fog = new() { DensityFactor = 0.5f, DensityTexture = texture };
		var volume = Volume(fog, Vector3.Zero, new(4, 4, 3));
		Frame();
		Assert.Equal(Black, Pixel(24));
		// Between the layers it goes over from one to the next, also from the last to the first, so the mean is that of the three.
		ShowsLight(LightMath.FogVolume(fog with { DensityFactor = 0.5f * 1.4f / 3 }, new(), default, Through(3, 38), default), 38);
		volume.Set(fog with { DensityTextureOffset = new(0.5f, 0, 0) });
		Frame();
		ShowsLight(LightMath.FogVolume(fog with { DensityFactor = 0.5f * 1.4f / 3 }, new(), default, Through(3, 38), default), 24);
		// A thing in the middle: only what is in front of it. That is the nearest layer, and half a layer of the middle one.
		volume.Set(fog);
		Spawn(Meshes.Add(Mesh.Rectangle(9, 9)), s_black);
		Frame();
		// From the front: 0.4 to 0.2 (half of the way to the first), then 0.4 to 1.
		ShowsLight(LightMath.FogVolume(fog with { DensityFactor = 0.5f * (0.5f * 0.3f + 0.7f) / 1.5f }, new(), default, Through(1.5f, 38), default), 38);
	}

	[GpuFact]
	public void TheNearerOneIsInFront()
	{
		Shows = new() { AmbientIntensity = 0.5f };
		FogVolume red = new() { FogColor = Color.Red, DensityFactor = 9 }, green = red with { FogColor = Color.Green };
		var (first, second) = (Volume(red, new(0, 0, -1), Vector3.One), Volume(green, new(0, 0, 1), Vector3.One));
		Frame();
		Assert.True(Pixel() is { R: < 25, G: > 150 }, $"{Pixel()}");
		first.Set(green);
		second.Set(red);
		Frame();
		Assert.True(Pixel() is { R: > 150, G: < 25 }, $"{Pixel()}");
	}

	[GpuFact]
	public void OnlyWhereItIsAskedFor()
	{
		var volume = Volume(new() { DensityFactor = 2 }, Vector3.Zero, Vector3.One);
		Frame();
		Assert.Equal(Black, Pixel()); // no VolumetricFog
		Shows = new();
		Frame();
		var there = Pixel();
		Assert.True(there.R > 40, $"{there}");
		volume.Set(Visibility.Hidden);
		Frame();
		Assert.Equal(Black, Pixel());
		volume.Set(Visibility.Visible).Set(RenderLayers.Layer(2));
		Frame();
		Assert.Equal(Black, Pixel());
		volume.Set(new RenderLayers());
		foreach (var nonsense in new FogVolume[]
			{ new() { DensityFactor = 0 }, new() { DensityFactor = float.NaN }, new() { Absorption = -1 }, new() { Absorption = 0, Scattering = 0 }, new() { ScatteringAsymmetry = 2 }, new() { LightIntensity = float.PositiveInfinity } })
		{
			volume.Set(nonsense);
			Frame();
			Assert.Equal(Black, Pixel());
		}
		volume.Set(new FogVolume { DensityFactor = 2 });
		Shows = new() { StepCount = 0 };
		Frame();
		Assert.Equal(Black, Pixel());
		Shows = new() { StepCount = int.MaxValue };
		Frame();
		Assert.True(Math.Abs(Pixel().R - there.R) < 2, $"{Pixel()}, {there}");
	}

	[GpuFact]
	public void HidesWhatAnotherCameraDrewBehindIt()
	{
		Cube(Unlit(Color.White), new Transform { Scale = new(9, 9, 0.1f) });
		var above = SpawnCamera(LookingFrom(0, 0, 5), order: 1);
		World.Entity(above).Set(Msaa.Off).Set(RenderLayers.Layer(1)).Set(new VolumetricFog()).Set(new Camera { Order = 1, ClearColor = ClearColorConfig.None, Target = new() { Image = _h.Target } });
		FogVolume fog = new() { DensityFactor = 1 };
		Volume(fog, new(0, 0, 1), new(1, 1, 2)).Set(RenderLayers.Layer(1));
		Frame();
		var expected = LightMath.FogVolume(fog, new(), Vector3.One, Through(2), default);
		ShowsLight(expected);
		Assert.Equal(White, Pixel(1, 1));
	}
}
