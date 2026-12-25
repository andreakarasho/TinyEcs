using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Draws every <see cref="Mesh3d"/> with a <see cref="StandardMaterial"/> for the 3D cameras that see it, in the light of <see cref="PointLight"/>,
/// <see cref="SpotLight"/>, <see cref="DirectionalLight"/> and <see cref="GlobalAmbientLight"/>, and in that of the <see cref="GeneratedEnvironmentMapLight"/> of cameras,
/// with the shadows of the lights that ask for them, the <see cref="Skybox"/> of cameras behind them, and their <see cref="DistanceFog"/>. Add it after <see cref="RenderPlugin"/> and before the
/// first frame; other materials add a <see cref="MaterialPlugin{T}"/> after it.
/// </summary>
public struct PbrPlugin : IPlugin
{
	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">There is no <see cref="RenderPlugin"/>, or there are meshes on the GPU already.</exception>
	public readonly void Build(App app)
	{
		var render = RenderApp.Of(app);
		render.App.GetResource<GpuMeshes>().HasSurfaces = true;
		var boxes = new JointBoxes();
		Mesh3dBounds.AddTo(app, boxes);
		EnvironmentMaps.AddTo(app);
		AtmosphereRender.AddTo(app);
		LightProbes.AddTo(app);
		RectLights.AddTo(app);
		AmbientOcclusion.AddTo(app);
		ReflectionRender.AddTo(app);
		SceneDepths.AddTo(app);
		ClusteredDecals.AddTo(app);
		TransparencyLists.AddTo(app);
		LightPlugin.AddTo(app);
		ShadowEye.AddTo(app);
		GpuCulling.AddTo(app);
		Prepasses.AddTo(app);
		SkinMatrices.AddTo(app, boxes);
		app.AddPlugin(new MorphWeightsPlugin());
		MorphLists.AddTo(app);
		TemporalRender.AddTo(app);
		MotionBlurRender.AddTo(app);
		DepthOfFieldRender.AddTo(app);
		VolumetricFogRender.AddTo(app);
		SkyboxDrawer.AddTo(app);

		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::mesh3d", Source = Mesh3dShader.Import });
		shaders.Add(new() { ImportName = "tinyecs::shadows", Source = ShadowShader.Import });
		shaders.Add(new() { ImportName = "tinyecs::point_shadows", Source = render.Device.CanReadCubeArrays ? ShadowShader.PointShadows : ShadowShader.NoPointShadows });
		shaders.Add(new() { ImportName = "tinyecs::pbr", Source = PbrShader.Import });
		render.App.AddResource(new Mesh3dShaders
		{
			Vertex = shaders.Add(new() { ImportName = "tinyecs::mesh3d_vertex", Source = Mesh3dShader.Vertex }),
			Prepass = shaders.Add(new() { ImportName = "tinyecs::prepass", Source = Mesh3dShader.Prepass }),
		});

		app.AddPlugin(new MaterialPlugin<StandardMaterial>
		{
			FragmentShader = shaders.Add(new() { ImportName = "tinyecs::standard_material", Source = PbrShader.Standard }),
			PrepassFragmentShader = shaders.Add(new() { ImportName = "tinyecs::standard_material_prepass", Source = PbrShader.StandardPrepass }),
		});
		// Handles belong to one app, so the material cannot know this one by itself.
		var white = app.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		render.App.AddSystem((Res<ExtractedAssets<StandardMaterial>> extracted) =>
		{
			foreach (ref var material in CollectionsMarshal.AsSpan(extracted.Value.Values))
				material.White = white;
		}).InStage(RenderSteps.PrepareAssets).Build();
	}
}
