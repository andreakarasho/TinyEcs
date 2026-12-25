using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What of <see cref="OrderIndependentTransparencySettings"/> needs no GPU: its pass and buffers, and what is reported.</summary>
public sealed class TransparencyPassTests : IDisposable
{
	private const string Fragments = "transparent fragments";
	private static readonly string[] s_without = ["camera pass", "clear pass", "blit pass"], s_with = ["camera pass", "transparency", "clear pass", "blit pass"];

	private readonly BlankDevice _device = new();
	private RenderHarness _h = null!;
	private EntityView _camera;

	private void Start()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_camera = _h.App.GetWorld().Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target } }).Set(Msaa.Off);
		_h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }).Set(Transform.FromXYZ(0, 0, -5))
			.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { AlphaMode = AlphaMode.Blend }) });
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
		return [.. _device.Passes];
	}

	[Fact]
	public void ItComesAndGoes()
	{
		Start();
		Assert.Equal(s_without, Passes());
		Assert.DoesNotContain("ORDER_INDEPENDENT_TRANSPARENCY", _device.Defines);
		_camera.Set(new OrderIndependentTransparencySettings());
		Assert.Equal(s_with, Passes());
		Assert.Contains("ORDER_INDEPENDENT_TRANSPARENCY", _device.Defines);
		_h.Get<Camera>(_camera.ID).Viewport = new() { Width = 30, Height = 20 };
		Assert.Equal(s_with, Passes());
		// One of the camera, one that is empty.
		Assert.Equal(2, _device.Live.Count(label => label == Fragments));
		_h.Get<OrderIndependentTransparencySettings>(_camera.ID).SortedFragmentMaxCount = 0;
		Assert.Equal(s_without, Passes());
		_h.Get<OrderIndependentTransparencySettings>(_camera.ID).SortedFragmentMaxCount = 1000;
		Assert.Equal(s_with, Passes());
		_camera.Unset<OrderIndependentTransparencySettings>();
		Assert.Equal(s_without, Passes());
		Assert.Single(_device.Live, label => label == Fragments);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void WithSamplesItIsReported()
	{
		Start();
		_camera.Set(new OrderIndependentTransparencySettings()).Set(Msaa.Sample4);
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_without, Passes());
		Assert.Contains("Msaa.Off", Assert.Single(_h.Errors).Error.Message);
		_camera.Set(Msaa.Off);
		Assert.Equal(s_with, Passes());
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void WithoutWhatItNeedsItIsReported(bool hasPrepass, bool hasWrites)
	{
		(_device.HasPrepass, _device.HasFragmentWrites) = (hasPrepass, hasWrites);
		Start();
		_camera.Set(new OrderIndependentTransparencySettings());
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_without, Passes());
		Assert.Contains(nameof(OrderIndependentTransparencySettings), Assert.Single(_h.Errors).Error.Message);
		Assert.DoesNotContain("ORDER_INDEPENDENT_TRANSPARENCY", _device.Defines);
	}

	[Fact]
	public void WhatTheGpuRefusesIsReportedAndLeftOut()
	{
		_device.Refuses = wanted => wanted == Fragments;
		Start();
		_camera.Set(new OrderIndependentTransparencySettings());
		for (var i = 0; i < 3; i++)
			Assert.Equal(s_without, Passes());
		Assert.Equal(Fragments, Assert.Single(_h.Errors).Source);
	}

	[Fact]
	public void TheRoomIsNeverMoreThanABufferHolds()
	{
		Start();
		_camera.Set(new OrderIndependentTransparencySettings { FragmentsPerPixelAverage = 1e30f });
		Assert.Equal(s_with, Passes());
		Assert.Empty(_h.Errors);
	}
}

/// <summary>What <see cref="OrderIndependentTransparencySettings"/> shows.</summary>
public sealed class OrderIndependentTransparencyTests : LitScene
{
	private static readonly StandardMaterial
		s_red = new() { BaseColor = Color.Srgb(1, 0, 0) with { A = 0.5f }, Unlit = true, AlphaMode = AlphaMode.Blend },
		s_green = s_red with { BaseColor = Color.Srgb(0, 1, 0) with { A = 0.5f } },
		s_blue = s_red with { BaseColor = Color.Srgb(0, 0, 1) with { A = 0.5f } };
	private static readonly StandardMaterial s_white = new() { BaseColor = Color.White, Unlit = true };

	private void Has(OrderIndependentTransparencySettings settings) => World.Entity(_camera).Set(settings);

	private EntityView Sheet(StandardMaterial material, float z, float turned = 0)
	{
		var sheet = World.Entity(Spawn(Meshes.Add(Mesh.Rectangle(3, 3)), Standard.Add(material)));
		return sheet.Set(new Transform { Translation = new(0, 0, z), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned), Scale = Vector3.One });
	}

	private static readonly Vector3 s_redOverGreen = new(0.5f, 0.25f, 0), s_greenOverRed = new(0.25f, 0.5f, 0);

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void SheetsThatGoThroughEachOther(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>().Set(Tonemapping.None);
		Wall(s_white with { BaseColor = Color.Black });
		Sheet(s_red, 0.9f, 0.6f);
		Sheet(s_green, 0.9f, -0.6f);
		Frame();
		// Whole meshes have one order.
		Assert.Equal(Pixel(26, 32).R > Pixel(26, 32).G, Pixel(38, 32).R > Pixel(38, 32).G);
		Has(new());
		Frame();
		ShowsAbout(s_redOverGreen, 26, 32);
		ShowsAbout(s_greenOverRed, 38, 32);
		// It is emptied each time.
		Frame();
		Frame();
		ShowsAbout(s_redOverGreen, 26, 32);
		ShowsAbout(s_greenOverRed, 38, 32);
	}

	[GpuFact]
	public void WhatIsHiddenIsNotShown()
	{
		Wall(s_white);
		Sheet(s_red, -1);
		Has(new());
		Frame();
		ShowsAbout(Vector3.One);
	}

	// Those behind the ones in order hide as much as they do, and have their mean colour.
	[GpuTheory]
	[InlineData(8, 0.3125f, 0.15625f)]
	[InlineData(2, 0.25f + 0.25f * 7 / 8 / 3, 0.25f * 7 / 8 * 2 / 3)]
	[InlineData(1, 0.5f * 15 / 16 / 2, 0.5f * 15 / 16 / 2)]
	public void ManyLayers(int sorted, float green, float blue)
	{
		Wall(s_white with { BaseColor = Color.Black });
		foreach (var (material, z) in new[] { (s_blue, 0.2f), (s_green, 0.4f), (s_blue, 0.6f), (s_green, 0.8f), (s_red, 1f) })
			Sheet(material, z);
		Has(new() { SortedFragmentMaxCount = sorted });
		Frame();
		ShowsAbout(new(0.5f, green, blue));
	}

	// The GPU may bring them in another order in each frame: the picture would flicker.
	[GpuTheory]
	[InlineData(8)]
	[InlineData(1)]
	public void OfTheSameDepthTheOrderIsAlwaysTheSame(int sorted)
	{
		Wall(s_white with { BaseColor = Color.Black });
		Has(new() { SortedFragmentMaxCount = sorted });
		// Whole things are drawn from the farthest to the nearest, by their middles. Of one the corners lie a quarter behind its middle, where those of the other are.
		var behind = Mesh.Rectangle(3, 3);
		behind.Positions = [.. behind.Positions.Select(at => at - new Vector3(0, 0, 0.25f))];
		var (red, green) = (Sheet(s_red, 0.75f), Sheet(s_green, 0.5f));
		var usual = green.Get<Mesh3d>();
		red.Set(new Mesh3d { Mesh = Meshes.Add(behind) });
		Frame();
		var first = Pixel(20, 20);
		green.Set(red.Get<Mesh3d>()).Set(Transform.FromXYZ(0, 0, 0.75f));
		red.Set(usual).Set(Transform.FromXYZ(0, 0, 0.5f));
		Frame();
		Assert.Equal(first, Pixel(20, 20));
	}

	[GpuFact]
	public void WhatFindsNoRoomIsDrawnAsWithout()
	{
		Wall(s_white with { BaseColor = Color.Black });
		Sheet(s_green, 0.5f);
		Sheet(s_red, 1);
		Has(new() { FragmentsPerPixelAverage = 1e-6f });
		Frame();
		// One finds room, and it may be anywhere.
		ShowsAbout(s_redOverGreen, 20, 20);
	}

	[GpuFact]
	public void WhatAddsAndWhatIsMultipliedAlready()
	{
		Wall(s_white with { BaseColor = Color.Black });
		Sheet(s_green with { AlphaMode = AlphaMode.Add }, 0.5f);
		Sheet(s_red with { BaseColor = Color.Srgb(0.5f, 0, 0) with { A = 0.25f }, AlphaMode = AlphaMode.Premultiplied }, 1);
		Has(new());
		Frame();
		var red = Color.Srgb(0.5f, 0, 0).ToLinear().X;
		ShowsAbout(new(red, 0.5f * 0.75f, 0));
	}

	[GpuFact]
	public void TheThresholdLeavesOut()
	{
		Wall(s_white with { BaseColor = Color.Black });
		Sheet(s_red, 0.5f);
		Sheet(s_green with { BaseColor = Color.Srgb(0, 1, 0) with { A = 0.2f } }, 1);
		Has(new() { AlphaThreshold = 0.3f });
		Frame();
		ShowsAbout(new(0.5f, 0, 0));
	}

	[GpuFact]
	public void OtherCamerasAreAsTheyWere()
	{
		Wall(s_white with { BaseColor = Color.Black });
		Sheet(s_green, 0.5f);
		Sheet(s_red, 1);
		Frame();
		var before = Pixel(20, 32);
		Has(new());
		World.Get<Camera>(_camera).Viewport = new() { X = 32, Width = 32, Height = 64 };
		World.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target }, Order = -1 }).Set(World.Get<Transform>(_camera)).Set(Msaa.Off).Set(Tonemapping.None);
		Frame();
		Assert.Equal(before, Pixel(20, 32));
		ShowsAbout(s_redOverGreen, 48, 32);
	}
}
