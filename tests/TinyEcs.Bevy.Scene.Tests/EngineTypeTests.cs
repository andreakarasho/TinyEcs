using TinyEcs.Bevy.Audio;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Scene.Tests;

/// <summary>What the engine registers comes back as it was, with its private fields.</summary>
public class EngineTypeTests : SceneHarness
{
	private App NewEngineApp()
	{
		var app = NewApp();
		// Twice, as a game may ask for both.
		app.RegisterRenderTypes().RegisterPbrTypes().RegisterAudioTypes();
		// The loaders of the plugins, which would need a device.
		app.RegisterAssetLoader(_ => Image.FromPixels(1, 1, [1, 2, 3, 4]), "png");
		app.RegisterAssetLoader(AudioSource.FromFile, "ogg");
		return app;
	}

	/// <summary>Compared field by field, as `Equals` of a struct does. References in it are to be equal too.</summary>
	private void ComesBack<T>(params ReadOnlySpan<T> values) where T : struct
	{
		var app = NewEngineApp();
		var world = app.GetWorld();
		List<ulong> all = [];
		foreach (var value in values)
		{
			all.Add(world.Entity().ID);
			world.Set(all[^1], value);
		}
		var scene = Take(app, [.. all]).Build();
		Assert.Empty(scene.Warnings);
		var other = NewEngineApp();
		var entities = Spawn(other, Read(other, scene.Serialize()));
		for (var i = 0; i < values.Length; i++)
		{
			Assert.True(other.GetWorld().Has<T>(entities[i + 1]), typeof(T).Name);
			if (!world.IsTag<T>())
				Assert.Equal(values[i], other.GetWorld().Get<T>(entities[i + 1]));
		}
		Assert.Empty(Errors);
	}

	[Fact]
	public void SpritesAndText()
	{
		var slicer = new TextureSlicer { Border = BorderRect.Axes(1, 2), CenterScaleMode = SliceScaleMode.Tile(0.5f), MaxCornerScale = 3 };
		ComesBack(
			new Sprite(),
			Sprite.FromColor(Color.Srgb(0.1f, 0.2f, 0.3f, 0.4f), new(5, 6)) with { FlipX = true, Rect = new Rect { Min = new(1, 2), Max = new(3, 4) }, Atlas = new TextureAtlas { Index = 4 } },
			new Sprite { ImageMode = SpriteImageMode.Sliced(slicer), AlphaMode = SpriteAlphaMode.Mask(0.3f) },
			new Sprite { ImageMode = SpriteImageMode.Tiled(true, false, 0.7f), AlphaMode = SpriteAlphaMode.Opaque },
			new Sprite { ImageMode = SpriteImageMode.Scale(SpriteScalingMode.FitEnd) });
		ComesBack(Anchor.TopRight);
		ComesBack(new NoFrustumCulling());
		ComesBack(new VisibilityRange { StartMargin = new(1, 2), EndMargin = new(3, 4), UseAabb = true }, VisibilityRange.Abrupt(5, float.PositiveInfinity), default);
		ComesBack(new SpritePickingCamera());
		ComesBack(new Text2d("Grüße\n\"x\"") { FontSize = 7, Justify = Justify.Right, Color = Color.Red });
		ComesBack(new Text2dSpan("part") { FontSize = 7, Color = Color.Red }, new Text2dSpan("as its parent"));
		ComesBack(new TextBounds { Width = 4 });
		ComesBack(new Pickable(), Pickable.Ignore, new Pickable { IsHoverable = false });
		ComesBack(Visibility.Inherited, Visibility.Hidden, Visibility.Visible);
		ComesBack(new RenderLayers(), RenderLayers.Layer(31));
		ComesBack(new Wireframe2d());
		ComesBack(new NoWireframe2d());
		ComesBack(new Wireframe2dColor { Color = Color.Srgb(0.1f, 0.2f, 0.3f, 0.4f) });
	}

	[Fact]
	public void TileMaps()
	{
		ComesBack(new TilemapChunk { ChunkSize = new(2, 3), TileDisplaySize = new(16, 8), AlphaMode = AlphaMode2d.Mask(0.3f) }, new TilemapChunk { AlphaMode = AlphaMode2d.Blend });
		TileData[] tiles = [default, new(), new(7), new(65535) { Color = Color.Srgb(1, 0.2f, 0, 0.4f), Orientation = TileOrientation.Rotate90, Visible = false }];
		var app = NewEngineApp();
		var map = app.GetWorld().Entity().Set(new TilemapChunkTileData { Tiles = tiles }).ID;
		var scene = Take(app, [map]).Build();
		Assert.Empty(scene.Warnings);
		var other = NewEngineApp();
		var entities = Spawn(other, Read(other, scene.Serialize()));
		Assert.Equal(tiles, other.GetWorld().Get<TilemapChunkTileData>(entities[1]).Tiles);
		Assert.Equal([default, new TileData(3)], ByHand<TilemapChunkTileData>(app, "TilemapChunkTileData", """{ "Tiles": [ {}, { "TilesetIndex": 3 } ] }""").Tiles);
	}

	[Fact]
	public void Cameras()
	{
		ComesBack(new Projection(), Projection.Perspective(1, 0.5f, float.PositiveInfinity),
			new Projection { ScalingMode = ScalingMode.FixedVertical(10) }, new Projection { ScalingMode = ScalingMode.AutoMax(3, 4) }, new Projection { ScalingMode = ScalingMode.AutoMin(3, 4) });
		ComesBack(new Exposure { Ev100 = 3 });
		ComesBack(Tonemapping.TonyMcMapface, Tonemapping.None);
		ComesBack(Msaa.Off, Msaa.Sample4);
		ComesBack(Bloom.OldSchool, Bloom.Anamorphic);
		ComesBack(new Fxaa { Enabled = false, EdgeThreshold = Sensitivity.Extreme });
		ComesBack(new ColorGrading { Global = new() { Exposure = 1, MidtonesRange = new(0.1f, 0.5f) }, Shadows = new() { Lift = 0.1f }, Highlights = new() { Gamma = 2 } });
		ComesBack(new Smaa { Preset = SmaaPreset.Ultra });
		ComesBack(new ContrastAdaptiveSharpening { SharpeningStrength = 0.3f, Denoise = true });
		ComesBack(DebandDither.Enabled);
		ComesBack(new AutoExposure { Range = new(-4, 4), SpeedDarken = 2 });
		ComesBack(new ChromaticAberration { Intensity = 0.1f, MaxSamples = 4 });
		ComesBack(new LensDistortion { Intensity = -0.2f, Multiplier = new(1, 0), EdgeCurvature = 0.3f });
		ComesBack(new Vignette { Center = new(0.4f, 0.6f), Color = Color.Red });
		ComesBack(new Camera2d());
		ComesBack(new Camera3d());
		ComesBack(new Hdr());
		ComesBack(new FreeCamera(), new FreeCamera { Sensitivity = 1, KeyForward = KeyCode.Up, KeyRun = KeyCode.None, MouseKeyCursorGrab = MouseButton.Middle, VerticalMovementAxis = VerticalMovementAxis.Local });
		ComesBack(new PanCamera(), new PanCamera { Enabled = false, ZoomFactor = 2, ZoomTarget = ZoomTarget.Cursor, KeyZoomIn = KeyCode.PageUp, MousePanSettings = new() { Enabled = false, Button = MouseButton.Right } });
	}

	[Fact]
	public void ThreeD()
	{
		ComesBack(new PointLight { Color = Color.Green, ShadowMapsEnabled = true, Range = 3 });
		ComesBack(new SpotLight { InnerAngle = 0.1f });
		ComesBack(new DirectionalLight { Illuminance = 5 });
		ComesBack(new RectLight { Width = 2 });
		ComesBack(new AmbientLight { Brightness = 2 });
		ComesBack(new NotShadowCaster());
		ComesBack(new MeshPickingCamera());
		ComesBack(new Wireframe());
		ComesBack(new NoWireframe());
		ComesBack(new WireframeColor { Color = Color.Green });
		ComesBack(new NotShadowReceiver());
		ComesBack(new ShadowLodOrigin());
		ComesBack(new OcclusionCulling());
		ComesBack(ShadowFilteringMethod.Hardware2x2);
		ComesBack(new DistanceFog(), new DistanceFog { Falloff = FogFalloff.Atmospheric(new(1, 2, 3), new(4, 5, 6)) }, new DistanceFog { Falloff = FogFalloff.ExponentialSquared(0.1f) });
		ComesBack(new ScreenSpaceAmbientOcclusion { Radius = 2, QualityLevel = ScreenSpaceAmbientOcclusionQualityLevel.Ultra });
		ComesBack(new ScreenSpaceReflections { Thickness = 2, UseSecant = false });
		ComesBack(new TemporalAntiAliasing { Reset = false });
		ComesBack(new MotionBlur { Samples = 4 });
		ComesBack(new DepthOfField { Mode = DepthOfFieldMode.Bokeh });
		ComesBack(new OrderIndependentTransparencySettings { FragmentsPerPixelAverage = 2.5f, AlphaThreshold = 0.1f });
		ComesBack(new ForwardDecal());
		ComesBack(new ClusteredDecal { Tag = 3 });
		ComesBack(new Lightmap(), new Lightmap { UvRect = new Rect { Min = new(0.5f, 0), Max = new(1, 0.25f) }, BicubicSampling = true });
		ComesBack(new VolumetricFog { StepCount = 9 });
		ComesBack(new VolumetricLight());
		ComesBack(new FogVolume { DensityTextureOffset = new(1, 2, 3) });
		ComesBack(new Atmosphere { GroundAlbedo = new(0.1f, 0.2f, 0.3f) });
		ComesBack(new AtmosphereSettings { SkyViewLutSamples = 9 });
		ComesBack(new AtmosphereEnvironmentMapLight { Intensity = 2 });
		ComesBack(SunDisk.Mars);
		ComesBack(new LightProbe { Falloff = new(0.1f, 0.2f, 0.3f) });
		ComesBack(ParallaxCorrection.None, ParallaxCorrection.Custom(new(1, 2, 3)));
		ComesBack(new ScreenSpaceTransmission { Steps = 3, Quality = ScreenSpaceTransmissionQuality.Ultra });
		ComesBack(new ClusterConfig(), default, ClusterConfig.None, ClusterConfig.XYZ(2, 3, 4, new ClusterZConfig { FirstSliceDepth = 2, FarZMode = ClusterFarZMode.Constant(9) }));
	}

	/// <summary>Saves an entity and its resources, and gives the text and the app where they are again.</summary>
	private (string Text, App App, ulong Entity) Again(App app, ulong entity)
	{
		var scene = Take(app, entity).ExtractResources().Build();
		Assert.Empty(scene.Warnings);
		var other = NewEngineApp();
		return (scene.Serialize(), other, Spawn(other, Read(other, scene.Serialize()))[1]);
	}

	// Without what the engine computes, which cannot be compared.
	[Fact]
	public void ACamera()
	{
		var app = NewEngineApp();
		WriteFile("target.png", "");
		var one = app.GetWorld().Entity().ID;
		app.GetWorld().Set(one, new Camera
		{
			Order = -1, IsActive = false, Viewport = new Viewport { X = 1, Y = 2, Width = 3, Height = 4 }, ClearColor = ClearColorConfig.Custom(Color.Red),
			Target = new RenderTarget { Image = app.GetResource<AssetServer>().Load<Image>("target.png") },
		});
		// What the engine computes is not lost, and nothing is said about it: `Again` looks.
		object seen = app.GetWorld().Get<Camera>(one);
		typeof(Camera).GetProperty(nameof(Camera.LogicalViewportSize))!.SetValue(seen, new Vector2(3, 4));
		typeof(Camera).GetProperty(nameof(Camera.ViewFromWorld))!.SetValue(seen, Matrix4x4.Identity);
		typeof(Camera).GetProperty(nameof(Camera.ClipFromView))!.SetValue(seen, Matrix4x4.Identity);
		app.GetWorld().Set(one, (Camera)seen);
		var (text, other, copy) = Again(app, one);
		var camera = other.GetWorld().Get<Camera>(copy);
		Assert.Equal((-1, false, new Viewport { X = 1, Y = 2, Width = 3, Height = 4 }, ClearColorConfig.Custom(Color.Red)), (camera.Order, camera.IsActive, camera.Viewport!.Value, camera.ClearColor));
		Assert.Equal("target.png", other.GetResource<AssetServer>().GetPath(camera.Target.Image));
		Assert.DoesNotContain("ViewFromWorld", text);
	}

	[Fact]
	public void ACameraKeepsItsWindow()
	{
		var app = NewEngineApp();
		var (camera, window) = (app.GetWorld().Entity().ID, app.GetWorld().Entity().ID);
		app.GetWorld().Set(camera, new Camera { Target = new RenderTarget { Window = window } });
		var scene = Take(app, camera, window).Build();
		Assert.Empty(scene.Warnings);
		var other = NewEngineApp();
		other.GetWorld().Entity(); // so that the numbers differ
		var entities = Spawn(other, Read(other, scene.Serialize()));
		Assert.Contains(other.GetWorld().Get<Camera>(entities[1]).Target.Window, entities.Values);
		Assert.NotEqual(entities[1], other.GetWorld().Get<Camera>(entities[1]).Target.Window);
		// One that is not saved: the primary window.
		scene = Take(app, camera).Build();
		Assert.Single(scene.Warnings);
		other = NewEngineApp();
		Assert.Equal(0ul, other.GetWorld().Get<Camera>(Spawn(other, Read(other, scene.Serialize()))[1]).Target.Window);
	}

	[Fact]
	public void SoundsAndResources()
	{
		var app = NewEngineApp();
		WriteFile("song.ogg", "");
		var one = app.GetWorld().Entity().ID;
		var settings = PlaybackSettings.Loop with { Volume = Volume.Decibels(-6), Ears = new EarGains(1, 0.5f), SpatialScale = SpatialScale.New2d(2), StartPosition = TimeSpan.FromSeconds(1.5) };
		app.GetWorld().Set(one, new AudioPlayer(app.GetResource<AssetServer>().Load<AudioSource>("song.ogg")));
		app.GetWorld().Set(one, settings);
		app.GetWorld().Set(one, new SpatialListener(2));
		app.AddResource(new GlobalVolume(Volume.Linear(0.5f)));
		app.AddResource(new DefaultSpatialScale(SpatialScale.New(3)));
		app.AddResource(new ClearColor { Value = Color.Blue });
		app.AddResource(new GlobalAmbientLight { Brightness = 1 });
		var (text, other, copy) = Again(app, one);
		Assert.Contains("\"Source\":\"song.ogg\"", text);
		// The volume has an `Equals` of its own, which knows no unit.
		Assert.Contains("\"Volume\":{\"Value\":-6,\"IsDecibels\":true}", text);
		Assert.Equal(settings, other.GetWorld().Get<PlaybackSettings>(copy));
		Assert.Equal(new SpatialListener(2), other.GetWorld().Get<SpatialListener>(copy));
		Assert.Equal(0.5f, other.GetResource<GlobalVolume>().Volume.ToLinear());
		Assert.Equal(SpatialScale.New(3), other.GetResource<DefaultSpatialScale>().Scale);
		Assert.Equal(Color.Blue, other.GetResource<ClearColor>().Value);
		Assert.Equal(1, other.GetResource<GlobalAmbientLight>().Brightness);
	}

	[Fact]
	public void WhatTheGameMadeInCodeIsReported()
	{
		var app = NewEngineApp();
		var one = app.GetWorld().Entity().ID;
		app.GetWorld().Set(one, new Mesh3d { Mesh = new Assets<Mesh>().Add(new Mesh()) });
		app.GetWorld().Set(one, new MeshMaterial3d<StandardMaterial>());
		app.GetWorld().Set(one, new CascadeShadowConfigBuilder { NumCascades = 2 }.Build());
		var scene = Take(app, one).Build();
		Assert.Contains("Mesh3d: its handle of a Mesh is saved as none", Assert.Single(scene.Warnings));
		var (other, entities) = MoveEngine(scene);
		Assert.Equal(default, other.GetWorld().Get<Mesh3d>(entities[1]).Mesh);
		Assert.Equal(app.GetWorld().Get<CascadeShadowConfig>(one).Bounds, other.GetWorld().Get<CascadeShadowConfig>(entities[1]).Bounds);
	}

	private (App App, IReadOnlyDictionary<int, ulong> Entities) MoveEngine(DynamicWorld scene)
	{
		var app = NewEngineApp();
		return (app, Spawn(app, Read(app, scene.Serialize())));
	}

	// Names as people write them, so that a level can be made by hand.
	[Fact]
	public void ALevelWrittenByHand()
	{
		var app = NewEngineApp();
		var entities = Spawn(app, Read(app, """
			{ "entities": [
				{ "id": 1, "components": { "PointLight": { "Intensity": 500, "Color": { "G": 0.5 } }, "Visibility": "Hidden", "Tonemapping": "None" } }
			] }
			"""));
		var light = app.GetWorld().Get<PointLight>(entities[1]);
		Assert.Equal(new PointLight { Intensity = 500, Color = Color.Srgb(1, 0.5f, 1) }, light);
		Assert.Equal(Visibility.Hidden, app.GetWorld().Get<Visibility>(entities[1]));
	}

	// All with a handle of a file.
	[Fact]
	public void MeshesAndSkies()
	{
		WriteFile("sky.png", "");
		var app = NewEngineApp();
		// Of these no plugin loads files. A game may.
		app.RegisterAssetLoader(_ => new Mesh(), "mesh").RegisterAssetLoader(_ => new ColorMaterial(), "color").RegisterAssetLoader(_ => new StandardMaterial(), "mat");
		var server = app.GetResource<AssetServer>();
		var one = app.GetWorld().Entity().ID;
		var turn = Quaternion.CreateFromYawPitchRoll(1, 2, 3);
		app.GetWorld().Set(one, new Mesh2d { Mesh = server.Load<Mesh>("a.mesh") });
		app.GetWorld().Set(one, new MeshMaterial2d<ColorMaterial> { Material = server.Load<ColorMaterial>("a.color") });
		app.GetWorld().Set(one, new Mesh3d { Mesh = server.Load<Mesh>("b.mesh") });
		app.GetWorld().Set(one, new MeshMaterial3d<StandardMaterial> { Material = server.Load<StandardMaterial>("a.mat") });
		app.GetWorld().Set(one, new Skybox { Image = server.Load<Image>("sky.png"), Brightness = 5, Rotation = turn });
		app.GetWorld().Set(one, new GeneratedEnvironmentMapLight { EnvironmentMap = server.Load<Image>("sky.png"), Intensity = 6, Rotation = turn });
		app.GetWorld().Set(one, new EnvironmentMapLight { SpecularMap = server.Load<Image>("sky.png"), Intensity = 7, Rotation = turn });
		app.GetWorld().Set(one, new IrradianceVolume { Voxels = server.Load<Image>("sky.png"), Intensity = 8 });
		var scene = Take(app, one).Build();
		Assert.Empty(scene.Warnings);
		// The same app, so that the handles are the same ones.
		var (world, copy) = (app.GetWorld(), Spawn(app, Read(app, scene.Serialize()))[1]);
		Assert.Equal(world.Get<Mesh2d>(one), world.Get<Mesh2d>(copy));
		Assert.Equal(world.Get<MeshMaterial2d<ColorMaterial>>(one), world.Get<MeshMaterial2d<ColorMaterial>>(copy));
		Assert.Equal(world.Get<Mesh3d>(one), world.Get<Mesh3d>(copy));
		Assert.Equal(world.Get<MeshMaterial3d<StandardMaterial>>(one), world.Get<MeshMaterial3d<StandardMaterial>>(copy));
		Assert.Equal(world.Get<Skybox>(one), world.Get<Skybox>(copy));
		Assert.Equal(world.Get<GeneratedEnvironmentMapLight>(one), world.Get<GeneratedEnvironmentMapLight>(copy));
		Assert.Equal(world.Get<EnvironmentMapLight>(one), world.Get<EnvironmentMapLight>(copy));
		Assert.Equal(world.Get<IrradianceVolume>(one), world.Get<IrradianceVolume>(copy));
	}

	private static T ByHand<T>(App app, string name, string json) where T : struct
		=> app.GetWorld().Get<T>(Spawn(app, Read(app, $$"""{ "entities": [ { "id": 1, "components": { "{{name}}": {{json}} } } ] }"""))[1]);

	// Those of the table in docs/scene.md.
	[Theory]
	[InlineData("Camera", """{ "ClearColor": {"Kind":"Default","Color":{"R":1,"G":1,"B":1,"A":1}} }""")]
	[InlineData("Projection", """{ "ScalingMode": {"Kind":"WindowSize"} }""")]
	[InlineData("Projection", """{ "ScalingMode": {"Kind":"AutoMin","Size":{"X":16,"Y":9}} }""")]
	[InlineData("Sprite", """{ "AlphaMode": {"Mode":"Blend","Threshold":0.5}, "ImageMode": {"Mode":"Auto"} }""")]
	[InlineData("Sprite", """{ "ImageMode": {"Mode":"Scale","Scaling":"FillCenter"} }""")]
	[InlineData("Sprite", """{ "ImageMode": {"Mode":"Sliced","Slicer":{"MaxCornerScale":1,"CenterScaleMode":0.5}} }""")]
	[InlineData("Sprite", """{ "ImageMode": {"Mode":"Tiled","TileX":true,"TileY":true,"StretchValue":1} }""")]
	[InlineData("DistanceFog", """{ "Falloff": {"Kind":"Linear","A":{"X":0,"Y":100}} }""")]
	[InlineData("DistanceFog", """{ "Falloff": {"Kind":"Atmospheric","A":{"X":1,"Y":1,"Z":1},"B":{"X":1,"Y":1,"Z":1}} }""")]
	[InlineData("ScreenSpaceAmbientOcclusion", """{ "QualityLevel": {"Slices":3,"Samples":3} }""")]
	[InlineData("ClusterConfig", """{"Kind":"FixedZ","Total":4096,"Z":24,"ZConfig":{"FirstSliceDepth":5,"FarZMode":null}}""")]
	[InlineData("ClusterConfig", """{"Kind":"XYZ","X":1,"Y":1,"Z":24}""")]
	[InlineData("ClusterConfig", """{"Kind":"None"}""")]
	[InlineData("PlaybackSettings", """{ "Volume": {"Value":0,"IsDecibels":false} }""")]
	[InlineData("Skill", """{ "Cooldown": {"Duration":"00:00:03","Mode":"Once","Elapsed":"00:00:00","IsPaused":false,"IsFinished":false}, "Used": {"Elapsed":"00:00:00","IsPaused":false} }""")]
	public void TheShapesOfTheDocsAreRead(string name, string json)
		=> Read(NewEngineApp(), $$"""{ "entities": [ { "id": 1, "components": { "{{name}}": {{json}} } } ] }""");

	// What is missing in a type with private fields is as elsewhere: the default, and not 0. These are in docs/scene.md too.
	[Fact]
	public void ConvertedTypesWrittenByHand()
	{
		var app = NewEngineApp();
		Assert.Equal(
			new Sprite { ImageMode = SpriteImageMode.Sliced(new TextureSlicer { Border = BorderRect.All(8) }) },
			ByHand<Sprite>(app, "Sprite", """{ "ImageMode": { "Mode": "Sliced", "Slicer": { "Border": { "MinInset": { "X": 8, "Y": 8 }, "MaxInset": { "X": 8, "Y": 8 } } } } }"""));
		Assert.Equal(new Sprite { ImageMode = SpriteImageMode.Sliced(new TextureSlicer()) }, ByHand<Sprite>(app, "Sprite", """{ "ImageMode": { "Mode": "Sliced" } }"""));
		Assert.Equal(new Sprite { ImageMode = SpriteImageMode.Tiled(true, true, 1) }, ByHand<Sprite>(app, "Sprite", """{ "ImageMode": { "Mode": "Tiled", "Slicer": {} } }"""));
		// 0 would divide by it, and the methods do not allow it either.
		Assert.Equal(SpriteImageMode.Tiled(true, true, 0), ByHand<Sprite>(app, "Sprite", """{ "ImageMode": { "Mode": "Tiled", "StretchValue": 0 } }""").ImageMode);
		Assert.Equal(SpriteAlphaMode.Mask(0.5f), ByHand<Sprite>(app, "Sprite", """{ "AlphaMode": { "Mode": "Mask" } }""").AlphaMode);
		Assert.Equal(ClearColorConfig.Custom(new Color()), ByHand<Camera>(app, "Camera", """{ "ClearColor": { "Kind": "Custom" } }""").ClearColor);
		Assert.Equal(new Projection { ScalingMode = ScalingMode.FixedVertical(10) }, ByHand<Projection>(app, "Projection", """{ "ScalingMode": { "Kind": "FixedVertical", "Size": { "Y": 10 } } }"""));
		Assert.Contains("FixedVertical needs a Size", Assert.Throws<InvalidDataException>(() => ByHand<Projection>(app, "Projection", """{ "ScalingMode": { "Kind": "FixedVertical" } }""")).Message);
		Assert.Equal(new ClusterConfig(), ByHand<ClusterConfig>(app, "ClusterConfig", "{}"));
		Assert.Equal(ClusterConfig.XYZ(8, 4, 24), ByHand<ClusterConfig>(app, "ClusterConfig", """{ "Kind": "XYZ", "X": 8, "Y": 4 }"""));
		Assert.Equal(FogFalloff.Exponential(0.1f), ByHand<DistanceFog>(app, "DistanceFog", """{ "Falloff": { "Kind": "Exponential", "A": { "X": 0.1, "Y": 0.1, "Z": 0.1 } } }""").Falloff);
		Assert.Equal(new DistanceFog(), ByHand<DistanceFog>(app, "DistanceFog", """{ "Falloff": {} }"""));
		Assert.Contains("Exponential needs an A", Assert.Throws<InvalidDataException>(() => ByHand<DistanceFog>(app, "DistanceFog", """{ "Falloff": { "Kind": "Exponential" } }""")).Message);
		Assert.Equal(ScreenSpaceAmbientOcclusionQualityLevel.Custom(3, 4), ByHand<ScreenSpaceAmbientOcclusion>(app, "ScreenSpaceAmbientOcclusion", """{ "QualityLevel": { "Samples": 4 } }""").QualityLevel);
		Assert.Equal(-6, ByHand<PlaybackSettings>(app, "PlaybackSettings", """{ "Volume": { "Value": -6, "IsDecibels": true } }""").Volume.ToDecibels());
	}
}
