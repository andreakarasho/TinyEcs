using TinyEcs.Bevy.Audio;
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
		ComesBack(new Text2d("Grüße\n\"x\"") { FontSize = 7, Justify = Justify.Right, Color = Color.Red });
		ComesBack(new TextBounds { Width = 4 });
		ComesBack(new Pickable(), Pickable.Ignore, new Pickable { IsHoverable = false });
		ComesBack(Visibility.Inherited, Visibility.Hidden, Visibility.Visible);
		ComesBack(new RenderLayers(), RenderLayers.Layer(31));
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
		ComesBack(new Camera2d());
		ComesBack(new Camera3d());
		ComesBack(new Hdr());
	}

	[Fact]
	public void ThreeD()
	{
		ComesBack(new PointLight { Color = Color.Green, ShadowMapsEnabled = true, Range = 3 });
		ComesBack(new SpotLight { InnerAngle = 0.1f });
		ComesBack(new DirectionalLight { Illuminance = 5 });
		ComesBack(new AmbientLight { Brightness = 2 });
		ComesBack(new NotShadowCaster());
		ComesBack(new NotShadowReceiver());
		ComesBack(ShadowFilteringMethod.Hardware2x2);
		ComesBack(new DistanceFog(), new DistanceFog { Falloff = FogFalloff.Atmospheric(new(1, 2, 3), new(4, 5, 6)) }, new DistanceFog { Falloff = FogFalloff.ExponentialSquared(0.1f) });
		ComesBack(new ScreenSpaceAmbientOcclusion { Radius = 2, QualityLevel = ScreenSpaceAmbientOcclusionQualityLevel.Ultra });
		ComesBack(new TemporalAntiAliasing { Reset = false });
		ComesBack(new MotionBlur { Samples = 4 });
		ComesBack(new DepthOfField { Mode = DepthOfFieldMode.Bokeh });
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
		var (text, other, copy) = Again(app, one);
		var camera = other.GetWorld().Get<Camera>(copy);
		Assert.Equal((-1, false, new Viewport { X = 1, Y = 2, Width = 3, Height = 4 }, ClearColorConfig.Custom(Color.Red)), (camera.Order, camera.IsActive, camera.Viewport!.Value, camera.ClearColor));
		Assert.Equal("target.png", other.GetResource<AssetServer>().GetPath(camera.Target.Image));
		Assert.DoesNotContain("ViewFromWorld", text);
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
		Assert.Contains("Mesh3d: its Mesh is left out", Assert.Single(scene.Warnings));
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
}
