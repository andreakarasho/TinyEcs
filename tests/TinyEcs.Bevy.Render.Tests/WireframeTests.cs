using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public sealed class WireframeTests : BentScene
{
	private struct TwoSided : IMaterial<TwoSided>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;
		public readonly CullMode CullMode => CullMode.None;
		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);
	}

	private WireframeConfig Add()
	{
		_h.App.AddPlugin(new WireframePlugin());
		return _h.App.GetResource<WireframeConfig>();
	}

	private int Count((int, int, int, int) color)
	{
		var count = 0;
		for (var i = 0; i < 64 * 64; i++)
			count += Pixel(i % 64, i / 64) == color ? 1 : 0;
		return count;
	}

	[GpuTheory]
	[BothWays]
	public void ShowsTheEdgesOverTheMesh(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Add();
		var cube = World.Entity(Cube(Unlit(Color.Red)));
		Frame();
		var whole = Count(Red);
		Assert.Equal((18 * 18, 0), (whole, Count(White)));

		cube.Set<Wireframe>();
		Frame();
		// The front is 18 pixels wide: its border and its diagonal.
		Assert.InRange(Count(White), 4 * 16 + 10, 4 * 18 + 18);
		Assert.InRange(Count(Red), 180, whole);
		Assert.Equal((Red, Red), (Pixel(29, 27), Pixel(35, 37)));

		cube.Unset<Wireframe>();
		Frame();
		Assert.Equal((whole, 0), (Count(Red), Count(White)));
	}

	[GpuFact]
	public void TheConfigSaysWhichAndInWhatColour()
	{
		var config = Add();
		var materials = _h.App.GetResource<Assets<WireframeMaterial>>();
		var cube = World.Entity(Cube(Unlit(Color.Red)));
		config.Global = true;
		config.DefaultColor = Color.Green;
		Frame();
		Assert.InRange(Count(Green), 74, 90);

		cube.Set(new WireframeColor { Color = Color.Blue });
		Frame();
		Assert.Equal(0, Count(Green));
		Assert.InRange(Count(Blue), 74, 90);
		Assert.Equal(1, materials.Count);

		cube.Set<NoWireframe>().Set<Wireframe>();
		Frame();
		Assert.Equal((18 * 18, 0), (Count(Red), materials.Count));

		cube.Unset<NoWireframe>();
		config.Global = false;
		Frame();
		Assert.InRange(Count(Blue), 74, 90);
		cube.Unset<Wireframe>();
		Frame();
		Assert.Equal(18 * 18, Count(Red));
	}

	/// <summary>Seen at a slant, from near and from far, no part of an edge is lost in its own face.</summary>
	[GpuTheory]
	[InlineData(5f, 0f)]
	[InlineData(5f, 70f)]
	[InlineData(500f, 0f)]
	[InlineData(500f, 60f)]
	public void NoEdgeIsLostInItsFace(float far, float turn)
	{
		Add();
		var size = far / 5;
		_h.Get<Transform>(_camera).Translation = new(0, 0, far);
		var at = new Transform { Rotation = About(Vector3.UnitY, turn) * About(Vector3.UnitX, turn / 2), Scale = new(size) };
		var mesh = Meshes.Add(Mesh.Cuboid());
		var bare = World.Entity().Set(at).Set(new Mesh3d { Mesh = mesh }).Set<Wireframe>();
		Frame();
		var alone = Count(White);
		bare.Set(new MeshMaterial3d<StandardMaterial> { Material = Standard.Add(Unlit(Color.Red)) });
		Frame();
		Assert.InRange(alone, 50, 300);
		Assert.Equal(alone, Count(White));
	}

	[GpuTheory]
	[InlineData(2)]
	[InlineData(100)]
	public void AMaterialWithADepthBiasDoesNotHideThem(float bias)
	{
		Add().Global = true;
		Cube(Unlit(Color.Red) with { DepthBias = bias });
		Frame();
		Assert.InRange(Count(White), 4 * 16 + 10, 4 * 18 + 18);
	}

	[GpuTheory]
	[InlineData(5f, 0.001f)]
	[InlineData(100f, 0.01f)]
	public void WhatIsJustInFrontHidesThem(float far, float gap)
	{
		Add().Global = true;
		var size = far / 5;
		_h.Get<Transform>(_camera).Translation = new(0, 0, far);
		var quad = Meshes.Add(Mesh.Rectangle(1, 1));
		Spawn(quad, Unlit(Color.Red), new() { Scale = new(size) });
		World.Entity(Spawn(quad, Unlit(Color.Green), new() { Translation = new(0, 0, gap), Scale = new(size * 1.2f) })).Set<NoWireframe>();
		Frame();
		Assert.Equal(0, Count(White));
	}

	[GpuFact]
	public void WhatIsInFrontHidesThem()
	{
		Add().Global = true;
		Cube(Unlit(Color.Red));
		World.Entity(Cube(Unlit(Color.Green), new() { Translation = new(0, 0, 2), Scale = new(2, 2, 0.1f) })).Set<NoWireframe>();
		Frame();
		Assert.Equal(0, Count(White));
	}

	/// <summary>Its meshes are drawn after the edges, over what is as near.</summary>
	[GpuTheory]
	[BothWays]
	public void AlsoOverGlassAndWithALightmap(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Add();
		var mesh = Mesh.Cuboid();
		mesh.Uvs1 = mesh.Uvs;
		var cube = World.Entity(Spawn(Meshes.Add(mesh), new StandardMaterial { SpecularTransmission = 1 })).Set<Wireframe>();
		Frame();
		Assert.InRange(Count(White), 74, 90);

		cube.Set(new Lightmap { Image = _h.App.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [200, 100, 50, 255])) });
		Frame();
		Assert.InRange(Count(White), 74, 90);
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void AlsoOverAMaterialThatIsAddedLater()
	{
		Add().Global = true;
		Spawn(Meshes.Add(Mesh.Cuboid()), Use(Lifted.Fragment, null, new Lifted { Color = new(1, 0, 0, 1) }));
		Frame();
		Assert.InRange(Count(White), 4 * 16 + 10, 4 * 18 + 18);
	}

	[GpuTheory]
	[BothWays]
	public void BendsWithJointsAndFaces(bool isOnGpu)
	{
		_h.CullsOnGpu(isOnGpu);
		Add().Global = true;
		var mesh = SkinScene.Face(Bar());
		var skin = Skin(Root(), 40);
		var material = Standard.Add(Unlit(Color.Red));
		float[] weights = [0.4f, 0, 0.7f];
		var face = Bent(skin, material, Meshes.Add(mesh)).Set(new MorphWeights(weights)).Set(new MeshMorphWeights());
		var got = Picture();
		Assert.InRange(Count(White), 60, 600);
		face.Set(Visibility.Hidden);
		var expected = PictureOf(material, null, Shape(mesh, weights, skin));
		// Two ways to compute a vertex, and a line is in one pixel or in the next.
		Assert.InRange(Differing(expected, got), 0, 12);
	}

	[Fact]
	public void CastNoShadowAndAreInNoPrepass()
	{
		var (shadows, prepass, lit) = Draws(false);
		Assert.True(shadows > 0 && prepass > 0);
		Assert.Equal((shadows, prepass, lit + 1), Draws(true));
	}

	private static (int Shadows, int Prepass, int Lit) Draws(bool isGlobal)
	{
		var device = new BlankDevice { KeepsData = true };
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: device);
		h.CullsOnGpu(false);
		h.App.AddPlugin(new WireframePlugin());
		h.App.GetResource<WireframeConfig>().Global = isGlobal;
		var world = h.App.GetWorld();
		world.Entity().Set(LookingFrom(0, 0, 5)).Set(new Camera3d()).Set(new MotionBlur()).Set(new Camera { Target = new() { Image = h.Target } });
		world.Entity().Set(LookingFrom(1, 5, 1)).Set(new DirectionalLight { ShadowMapsEnabled = true });
		world.Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Empty(device.Mistakes);
		int Of(string pass) => device.Drawn.Count(draw => device.Passes[draw.Pass] == pass);
		return (Of("shadow pass"), Of("prepass"), Of("camera pass"));
	}

	[Fact]
	public void WithoutLinesItIsReportedAndNothingElse()
	{
		using var h = new RenderHarness(plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice { HasLines = false });
		h.App.AddPlugin(new WireframePlugin()).AddPlugin(new Wireframe2dPlugin());
		h.App.GetResource<WireframeConfig>().Global = h.App.GetResource<Wireframe2dConfig>().Global = true;
		var entity = h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) });
		h.Frame();
		h.Frame();
		Assert.Equal([nameof(WireframePlugin), nameof(Wireframe2dPlugin)], h.Errors.Select(error => error.Source));
		Assert.False(entity.Has<MeshMaterial3d<WireframeMaterial>>());
	}

	[Fact]
	public void ARayStillHitsTheBackOfWhatShowsBoth()
	{
		using var h = new RenderHarness(plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		h.App.AddPlugin(new WireframePlugin());
		h.App.AddPlugin(new MaterialPlugin<TwoSided> { FragmentShader = h.Shaders.Add(new() { Source = Lifted.Fragment }) });
		h.App.GetResource<WireframeConfig>().Global = true;
		var quad = Mesh.Rectangle(2, 2);
		h.App.GetWorld().Entity().Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(quad) })
			.Set(new MeshMaterial3d<TwoSided> { Material = h.App.GetResource<Assets<TwoSided>>().Add(new()) });
		var hits = 0;
		h.App.AddSystem((MeshRayCast cast) => hits = cast.CastRay(new Ray3d { Origin = new(0.3f, 0, -5), Direction = Vector3.UnitZ }, new() { Visibility = RayCastVisibility.Any }).Length).InStage(Stage.Update).Build();
		h.Frame();
		h.Frame();
		Assert.Equal(1, hits);
	}

	[GpuFact]
	public void In2d()
	{
		using var h = new RenderHarness();
		h.App.AddPlugin(new Wireframe2dPlugin());
		var config = h.App.GetResource<Wireframe2dConfig>();
		var mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(20, 20));
		var materials = h.App.GetResource<Assets<ColorMaterial>>();
		EntityView Quad(float x, AlphaMode2d alpha) => h.App.GetWorld().Entity().Set(Transform.FromXYZ(x + 0.5f, 0.5f, 3)).Set(new Mesh2d { Mesh = mesh })
			.Set(new MeshMaterial2d<ColorMaterial> { Material = materials.Add(new() { Color = Color.Red, AlphaMode = alpha }) });
		var solid = Quad(-15, AlphaMode2d.Opaque).Set<Wireframe2d>();
		Quad(15, AlphaMode2d.Blend);
		int White(int from) => Enumerable.Range(0, 32 * 64).Count(i => h.Pixel(from + i % 32, i / 32) == (255, 255, 255, 255));

		h.Frame();
		Assert.InRange(White(0), 4 * 19 + 10, 4 * 21 + 21);
		Assert.Equal((0, (255, 0, 0, 255)), (White(32), h.Pixel(13, 27)));

		config.Global = true;
		solid.Set<NoWireframe2d>();
		h.Frame();
		Assert.Equal(0, White(0));
		Assert.InRange(White(32), 4 * 19 + 10, 4 * 21 + 21);
		Assert.Empty(h.Errors);
	}
}
