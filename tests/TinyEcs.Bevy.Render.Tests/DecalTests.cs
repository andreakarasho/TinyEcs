using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of decals needs no GPU: their passes and textures, and what is reported.</summary>
public sealed class DecalPassTests : IDisposable
{
	private readonly BlankDevice _device = new();
	private RenderHarness _h = null!;
	private EntityView _camera;

	private void Start()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_camera = _h.App.GetWorld().Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target } });
		_h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }).Set(Material(new())).Set(Transform.FromXYZ(0, 0, -5));
		_h.Frame(); // the first frame clears a new target sooner
	}

	private MeshMaterial3d<StandardMaterial> Material(StandardMaterial material) => new() { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(material) };

	public void Dispose()
	{
		_h.Dispose();
		Assert.Empty(_device.Live);
		Assert.Empty(_device.Mistakes);
	}

	private string[] Passes()
	{
		_h.Frame();
		return [.. _device.Passes];
	}

	private static readonly string[] s_without = ["camera pass", "clear pass", "blit pass"], s_with = ["prepass", "scene depth", "camera pass", "clear pass", "blit pass"];

	private Handle<Image> Picture(byte red = 255, int size = 4) => _h.Images.Add(Image.FromPixels(size, size, [.. Enumerable.Repeat<byte[]>([red, 0, 0, 255], size * size).SelectMany(p => p)]));

	private EntityView Forward(float at = -3) => _h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, -0.5f, at)).Set(Material(new() { DepthFadeFactor = 1 })).Set<ForwardDecal>();

	private EntityView Clustered(ClusteredDecal decal, float at = -5) => _h.App.GetWorld().Entity().Set(Transform.FromXYZ(0, 0, at)).Set(decal);

	[Theory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void AForwardDecalHasTheDepth(Msaa msaa)
	{
		Start();
		_camera.Set(msaa);
		Assert.Equal(s_without, Passes());
		var decal = Forward();
		Passes();
		Assert.Equal(s_with, Passes());
		Assert.Contains("FORWARD_DECAL", _device.Defines);
		Assert.Contains("SCENE_DEPTH", _device.Defines);
		decal.Set(Visibility.Hidden);
		Assert.Equal(s_without, Passes());
		Assert.DoesNotContain("scene depth view", _device.Live);
		decal.Set(Visibility.Inherited);
		Assert.Equal(s_with, Passes());
		_h.Get<Camera>(_camera.ID).Viewport = new() { Width = 30, Height = 20 };
		Assert.Equal(s_with, Passes());
		decal.Delete();
		Assert.Equal(s_without, Passes());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void AForwardDecalGetsWhatItNeeds()
	{
		Start();
		var meshes = _h.App.GetResource<Assets<Mesh>>();
		var before = meshes.Count;
		var (first, second) = (Forward(), Forward());
		var own = Forward().Set(new Mesh3d { Mesh = meshes.Add(Mesh.Plane3d(3, 3)) });
		Passes();
		Assert.Equal(first.Get<Mesh3d>().Mesh, second.Get<Mesh3d>().Mesh);
		Assert.NotEqual(first.Get<Mesh3d>().Mesh, own.Get<Mesh3d>().Mesh);
		Assert.Equal(before + 2, meshes.Count);
		// As one from a saved world.
		var loaded = Forward().Set(new Mesh3d());
		Passes();
		Assert.Equal(first.Get<Mesh3d>().Mesh, loaded.Get<Mesh3d>().Mesh);
		Assert.True(first.Has<NotShadowCaster>() && first.Has<Visibility>() && first.Has<GlobalTransform>());
	}

	[Fact]
	public void WithoutAPrepassAForwardDecalIsReported()
	{
		_device.HasPrepass = false;
		Start();
		Forward();
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_without, Passes());
		Assert.Contains(nameof(ForwardDecal), Assert.Single(_h.Errors).Error.Message);
		Assert.DoesNotContain("SCENE_DEPTH", _device.Defines);
	}

	[Theory]
	[InlineData("scene depth")]
	[InlineData("scene depth view")]
	[InlineData("decal images")]
	[InlineData("decals")]
	public void WhatTheGpuRefusesIsReportedAndLeftOut(string label)
	{
		_device.Refuses = wanted => wanted == label;
		Start();
		Forward();
		Clustered(new() { BaseColorTexture = Picture() });
		for (var i = 0; i < 3; i++)
			Assert.Contains("camera pass", Passes());
		Assert.Contains(label, _h.Errors.Select(e => e.Source).Distinct());
	}

	private int DrawnImages() => Passes().Count(pass => pass == "decal images");

	[Fact]
	public void ImagesAreDrawnOnce()
	{
		Start();
		Assert.Equal(0, DrawnImages());
		var (first, second) = (Picture(), Picture(100, 8));
		var decal = Clustered(new() { BaseColorTexture = first, NormalMapTexture = second });
		Clustered(new() { EmissiveTexture = first });
		Assert.Equal(2, DrawnImages());
		Assert.Contains("CLUSTERED_DECALS", _device.Defines);
		Assert.Equal(0, DrawnImages());
		// Neither for one that goes, nor when it comes again.
		decal.Set(Visibility.Hidden);
		Assert.Equal(0, DrawnImages());
		decal.Set(Visibility.Inherited);
		Assert.Equal(0, DrawnImages());
		Clustered(new() { MetallicRoughnessTexture = Picture(), BaseColorTexture = second });
		Assert.Equal(3, DrawnImages());
		_h.Images.GetMut(first).Data![0] = 7;
		Assert.Equal(3, DrawnImages());
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void WhatShowsNothingIsNotThere()
	{
		Start();
		Clustered(default);
		Clustered(new() { MetallicRoughnessTexture = Picture() });
		Clustered(new() { BaseColorTexture = Picture() }).Set(Visibility.Hidden);
		Clustered(new() { BaseColorTexture = Picture() }).Set(new Transform { Scale = new(1, 0, 1), Rotation = Quaternion.Identity });
		Clustered(new() { BaseColorTexture = Picture() }).Set(Transform.FromXYZ(float.NaN, 0, 0));
		// It waits for its image.
		var waits = _h.Images.Reserve();
		Clustered(new() { BaseColorTexture = waits, NormalMapTexture = Picture() });
		for (var i = 0; i < 2; i++)
			Assert.Equal(s_without, Passes());
		Assert.DoesNotContain("CLUSTERED_DECALS", _device.Defines);
		Assert.DoesNotContain("decals", _device.Live);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void TooManyImagesAreReported()
	{
		Start();
		for (var i = 0; i < 70; i++)
			Clustered(new() { BaseColorTexture = Picture((byte)i, 1) });
		Assert.Equal(64, DrawnImages());
		Assert.Equal(0, DrawnImages());
		Assert.Contains("64 images", Assert.Single(_h.Errors).Error.Message);
	}

	[Theory]
	[InlineData(-5, 1)]
	[InlineData(5, 0)] // behind the camera
	public void TooManyDecalsAreReported(float at, int errors)
	{
		Start();
		var picture = Picture();
		for (var i = 0; i < 1025; i++)
			Clustered(new() { BaseColorTexture = picture }, at);
		for (var i = 0; i < 3; i++)
			Passes();
		Assert.Equal(errors, _h.Errors.Count(e => e.Error.Message.Contains("1024")));
		Assert.Equal(errors, _h.Errors.Count);
	}
}

/// <summary>What decals show, on a wall at the origin that faces a camera 5 metres before it.</summary>
public sealed class DecalTests : LitScene
{
	private static readonly Quaternion s_facingUs = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
	private static readonly byte[] s_red = [255, 0, 0, 255], s_green = [0, 255, 0, 255];
	private static readonly StandardMaterial s_grey = new() { BaseColor = Color.Srgb(0.5f, 0.5f, 0.5f), Unlit = true };

	// Each of the pixels 16 by 16 times, so that only their edges are blurred.
	private Handle<Image> Picture(int width, int height, params byte[][] pixels)
		=> _h.Images.Add(Image.FromPixels(width * 16, height * 16, [.. Enumerable.Range(0, width * height * 256).SelectMany(i => pixels[i / (width * 16) / 16 * width + i % (width * 16) / 16])]));

	private Handle<Image> Linear(byte r, byte g, byte b) => _h.Images.Add(Image.FromPixels(1, 1, [r, g, b, 255], ImageFormat.Rgba8Unorm));

	private ulong Forward(Transform at, StandardMaterial material)
	{
		var decal = World.Entity().Set(at).Set(new MeshMaterial3d<StandardMaterial> { Material = Standard.Add(material with { Unlit = true }) }).Set<ForwardDecal>().ID;
		_h.Frame();
		return decal;
	}

	private static Transform Before(float x, float y, float z, float size = 2) => new() { Translation = new(x, y, z), Rotation = s_facingUs, Scale = new(size) };

	[GpuTheory]
	[InlineData(Msaa.Off, false)]
	[InlineData(Msaa.Sample4, false)]
	[InlineData(Msaa.Off, true)]
	public void AForwardDecalLiesOnWhatIsUnderIt(Msaa msaa, bool isFlat)
	{
		World.Entity(_camera).Set(msaa);
		if (isFlat)
			World.Entity(_camera).Set(new Projection { ScalingMode = ScalingMode.FixedVertical(10 * MathF.Tan(MathF.PI / 8)) });
		Wall(s_grey);
		// Its middle is at 1 on the wall, 47.5 in the picture. Where the square is, a metre nearer, it would be seen at 51.3.
		Forward(Before(1, 0, 1), new() { BaseColorTexture = Picture(2, 1, s_red, s_green), DepthFadeFactor = 1000 });
		Frame();
		Assert.True(Pixel(45, 32) is { R: > 250, G: < 10 }, $"{Pixel(45, 32)}");
		Assert.True(Pixel(49, 32) is { R: < 10, G: > 250 }, $"{Pixel(49, 32)}");
		// The image is not turned over: up in it is away from us for one that lies on the ground, and so up here.
		Forward(Before(-1, 0, 0.5f), new() { BaseColorTexture = Picture(1, 2, s_red, s_green), DepthFadeFactor = 1000 });
		Frame();
		Assert.True(Pixel(20, 28) is { R: > 250, G: < 10 }, $"{Pixel(20, 28)}");
		Assert.True(Pixel(20, 36) is { R: < 10, G: > 250 }, $"{Pixel(20, 36)}");
	}

	[GpuFact]
	public void AlsoFromWithinWhatItLiesOn()
	{
		Wall(s_grey);
		Forward(Before(1, 0, -0.5f), new() { BaseColorTexture = Picture(2, 1, s_red, s_green), DepthFadeFactor = 1000 });
		Frame();
		Assert.True(Pixel(46, 32) is { R: > 250, G: < 10 }, $"{Pixel(46, 32)}");
		Assert.True(Pixel(49, 32) is { R: < 10, G: > 250 }, $"{Pixel(49, 32)}");
	}

	[GpuFact]
	public void ItFadesWithTheHeight()
	{
		Wall(s_grey);
		Forward(Before(0, 0, 0.5f), new() { BaseColor = Color.Srgb(1, 0, 0), DepthFadeFactor = 2, AlphaMode = AlphaMode.Blend });
		Frame();
		var grey = s_grey.BaseColor.ToLinear().X;
		ShowsAbout(new(0.75f + grey * 0.25f, grey * 0.25f, grey * 0.25f));
		// Nothing beyond the edge, which is at 1 on the wall, though the square covers more of the picture.
		ShowsAbout(new(grey), 49, 32);
	}

	[GpuFact]
	public void NothingWhereNothingIs()
	{
		// It lies in the air.
		Forward(Before(0, 0, 0), new() { BaseColor = Color.Srgb(1, 0, 0), DepthFadeFactor = 8 });
		Frame();
		var empty = Pixel(3, 3);
		Assert.Equal(empty, Pixel(32, 32));
	}

	[GpuFact]
	public void AForwardDecalIsLit()
	{
		var paint = new StandardMaterial { BaseColor = Color.Srgb(0.8f, 0.3f, 0.2f), PerceptualRoughness = 0.7f };
		Wall(s_grey);
		var (lamp, at) = (new PointLight { Intensity = 60_000 }, At(0, 1, 2));
		Light(lamp, at);
		World.Entity().Set(Before(0, 0, 0.6f, 4)).Set(new MeshMaterial3d<StandardMaterial> { Material = Standard.Add(paint with { DepthFadeFactor = 1e6f }) }).Set<ForwardDecal>();
		Frame();
		Frame();
		// As the wall would be, not as the square, which is nearer to the lamp.
		ShowsLight(OfWall((n, v, p) => LightMath.Radiance(paint, n, v, p, lamp, at), 38, 40), 38, 40);
	}

	private EntityView Clustered(ClusteredDecal decal, Transform? at = null) => World.Entity().Set(at ?? new Transform { Scale = new(2), Rotation = Quaternion.Identity }).Set(decal);

	private static readonly StandardMaterial s_wall = new() { BaseColor = Color.Srgb(0.5f, 0.5f, 0.5f), PerceptualRoughness = 0.6f };

	private void Shows(StandardMaterial material, int x = 32, int y = 32, Vector3? normal = null)
		=> ShowsLight(OfWall((_, v, p) => LightMath.Radiance(material, normal ?? Vector3.UnitZ, v, p, s_sun, s_sunAt), x, y), x, y);

	private static readonly DirectionalLight s_sun = new() { Illuminance = 2_500 };
	private static readonly Transform s_sunAt = Towards(1, 1, 3);

	private void Lit(StandardMaterial? wall = null)
	{
		Wall(wall ?? s_wall);
		Light(s_sun, s_sunAt);
	}

	[GpuFact]
	public void AClusteredDecalColoursWhatIsInItsBox()
	{
		Lit();
		// Half of the red covers. The box is from -1 to 1, which is 15.5 pixels.
		Clustered(new() { BaseColorTexture = Picture(2, 2, s_red, [0, 0, 255, 128], s_green, s_green) });
		Frame();
		Frame();
		Shows(s_wall with { BaseColor = Color.Srgb(1, 0, 0) }, 24, 24);
		Shows(s_wall with { BaseColor = Color.Srgb(0, 1, 0) }, 24, 40);
		Shows(s_wall with { BaseColor = Color.Srgb(0, 1, 0) }, 40, 40);
		var half = Vector3.Lerp(s_wall.BaseColor.ToLinear().AsVector3(), Vector3.UnitZ, 128 / 255f);
		Shows(s_wall with { BaseColor = Color.Srgb(Srgb(half.X) / 255f, Srgb(half.Y) / 255f, Srgb(half.Z) / 255f) }, 40, 24);
		foreach (var (x, y) in new[] { (15, 32), (49, 32), (32, 15), (32, 49) })
			Shows(s_wall, x, y);
	}

	[GpuFact]
	public void OnlyWhatIsInItsBoxIsColoured()
	{
		Lit();
		var decal = Clustered(new() { BaseColorTexture = Picture(1, 1, s_red) }, Transform.FromXYZ(0, 0, 0.6f));
		Frame();
		Shows(s_wall);
		World.Get<Transform>(decal.ID).Translation.Z = 0.4f;
		Frame();
		Shows(s_wall with { BaseColor = Color.Srgb(1, 0, 0) });
		// From behind it goes through as well, as in Bevy.
		World.Get<Transform>(decal.ID) = new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI), Scale = Vector3.One };
		Frame();
		Shows(s_wall with { BaseColor = Color.Srgb(1, 0, 0) });
		World.Entity(decal.ID).Set(RenderLayers.Layer(3));
		Frame();
		Shows(s_wall);
	}

	[GpuFact]
	public void ItChangesTheRoughnessAndTheMetallic()
	{
		Lit();
		Clustered(new() { BaseColorTexture = Picture(1, 1, [200, 180, 60, 255]), MetallicRoughnessTexture = Linear(0, 100, 180) });
		Frame();
		Shows(s_wall with { BaseColor = Color.Srgb(200 / 255f, 180 / 255f, 60 / 255f), PerceptualRoughness = 100 / 255f, Metallic = 180 / 255f });
	}

	[GpuFact]
	public void ItTiltsTheNormals()
	{
		Lit();
		// A quarter turn to the left: what is red in the image, to the right, is up on the wall.
		Clustered(new() { NormalMapTexture = Linear(200, 128, 220) }, new() { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), Scale = new(2) });
		Frame();
		Shows(s_wall, normal: Vector3.Normalize(new(0, 200 / 127.5f - 1, 220 / 127.5f - 1)));
		Shows(s_wall, 50, 32);
	}

	[GpuFact]
	public void ItGivesOffLight()
	{
		var dark = Wall(new() { BaseColor = Color.Black, Reflectance = 0 });
		Clustered(new() { EmissiveTexture = Picture(1, 1, [120, 60, 30, 255]) });
		Clustered(new() { EmissiveTexture = Picture(1, 1, [0, 0, 100, 255]) });
		Frame();
		var light = Color.Srgb(120 / 255f, 60 / 255f, 30 / 255f).ToLinear().AsVector3() + new Vector3(0, 0, Color.Srgb(0, 0, 100 / 255f).ToLinear().Z);
		ShowsLight(light);
	}

	[GpuFact]
	public void EachPixelFindsItsDecals()
	{
		// Many small ones in rows, each a colour of its own, beside lamps that light nothing.
		Lit();
		for (var i = 0; i < 20; i++)
			Light(new PointLight { Intensity = 0, Range = 1 }, At(i * 0.2f - 2, 0, 0.5f));
		Handle<Image>[] pictures = [Picture(1, 1, s_red), Picture(1, 1, s_green), Picture(8, 8, [.. Enumerable.Repeat<byte[]>([0, 0, 255, 255], 64)])];
		for (var i = 0; i < 100; i++)
			Clustered(new() { BaseColorTexture = pictures[i % 3] }, new() { Translation = new(i % 10 * 0.4f - 1.8f, i / 10 * 0.4f - 1.8f, 0), Rotation = Quaternion.Identity, Scale = new(0.4f) });
		Frame();
		for (var i = 0; i < 100; i++)
		{
			var seen = new Vector2(i % 10 * 0.4f - 1.8f, i / 10 * 0.4f - 1.8f) / (5 * MathF.Tan(MathF.PI / 8));
			var (r, g, b, _) = Pixel((int)(32 + 32 * seen.X), (int)(32 - 32 * seen.Y));
			Assert.True((i % 3) switch { 0 => r > g + 50 && r > b + 50, 1 => g > r + 50 && g > b + 50, _ => b > r + 50 && b > g + 50 }, $"{i}: {(r, g, b)}");
		}
	}

	[GpuFact]
	public void WithoutClustersThereIsNone()
	{
		Lit();
		World.Entity(_camera).Set(ClusterConfig.None);
		Clustered(new() { BaseColorTexture = Picture(1, 1, s_red) });
		Frame();
		Shows(s_wall);
	}
}
