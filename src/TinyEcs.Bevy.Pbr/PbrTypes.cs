using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Scene;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Lets a <see cref="DynamicWorld"/> have the components of 3D.</summary>
public static class PbrTypes
{
	/// <summary>
	/// Registers what <see cref="RenderTypes.RegisterRenderTypes"/> does, lights and shadows, 3D meshes with a <see cref="StandardMaterial"/>, and the sky, fog and effects of cameras, with their
	/// own names, and the <see cref="GlobalAmbientLight"/>. It needs no <see cref="PbrPlugin"/>.
	/// </summary>
	public static App RegisterPbrTypes(this App app)
	{
		var json = PbrJson.Default;
		app.RegisterRenderTypes().RegisterAssetType<StandardMaterial>().RegisterAssetType<ScatteringMedium>();
		app.RegisterConverter(json.FogFalloffData, (FogFalloff v) => new(v.Kind, v.A, v.B), v => new()
		{
			Kind = v.Kind,
			A = v.A ?? (v.Kind == FogFalloffKind.Linear ? new DistanceFog().Falloff.A : throw new JsonException($"{v.Kind} needs an A.")),
			B = v.B,
		});
		app.RegisterConverter(json.QualityLevelData, (ScreenSpaceAmbientOcclusionQualityLevel v) => new(v.Slices, v.Samples), v => ScreenSpaceAmbientOcclusionQualityLevel.Custom(v.Slices, v.Samples));
		app.RegisterConverter(json.NullableSingle, (ClusterFarZMode v) => v.Depth, v => new() { Depth = v });
		app.RegisterConverter(json.ClusterConfigData, (ClusterConfig v) => new(v.Kind, v.Total, v.X, v.Y, v.Z, v.ZConfig),
			v => v.Kind switch
			{
				ClusterConfig.Mode.None => ClusterConfig.None,
				ClusterConfig.Mode.XYZ => ClusterConfig.XYZ(v.X, v.Y, v.Z, v.ZConfig),
				_ => ClusterConfig.FixedZ(v.Total, v.Z, v.ZConfig),
			});

		return app
			.RegisterType(nameof(PointLight), json.PointLight)
			.RegisterType(nameof(SpotLight), json.SpotLight)
			.RegisterType(nameof(DirectionalLight), json.DirectionalLight)
			.RegisterType(nameof(RectLight), json.RectLight)
			.RegisterType(nameof(AmbientLight), json.AmbientLight)
			.RegisterType(nameof(CascadeShadowConfig), json.CascadeShadowConfig)
			.RegisterType(nameof(NotShadowCaster), json.NotShadowCaster)
			.RegisterType(nameof(NotShadowReceiver), json.NotShadowReceiver)
			.RegisterType(nameof(ShadowFilteringMethod), json.ShadowFilteringMethod)
			.RegisterType(nameof(ShadowLodOrigin), json.ShadowLodOrigin)
			.RegisterType(nameof(OcclusionCulling), json.OcclusionCulling)
			.RegisterType(nameof(Mesh3d), json.Mesh3d)
			.RegisterType("MeshMaterial3d<StandardMaterial>", json.MeshMaterial3dStandardMaterial)
			.RegisterType(nameof(MeshPickingCamera), json.MeshPickingCamera)
			.RegisterType(nameof(Wireframe), json.Wireframe)
			.RegisterType(nameof(NoWireframe), json.NoWireframe)
			.RegisterType(nameof(WireframeColor), json.WireframeColor)
			.RegisterType(nameof(Skybox), json.Skybox)
			.RegisterType(nameof(GeneratedEnvironmentMapLight), json.GeneratedEnvironmentMapLight)
			.RegisterType(nameof(EnvironmentMapLight), json.EnvironmentMapLight)
			.RegisterType(nameof(LightProbe), json.LightProbe)
			.RegisterType(nameof(ParallaxCorrection), json.ParallaxCorrection)
			.RegisterType(nameof(IrradianceVolume), json.IrradianceVolume)
			.RegisterType(nameof(DistanceFog), json.DistanceFog)
			.RegisterType(nameof(VolumetricFog), json.VolumetricFog)
			.RegisterType(nameof(VolumetricLight), json.VolumetricLight)
			.RegisterType(nameof(FogVolume), json.FogVolume)
			.RegisterType(nameof(Atmosphere), json.Atmosphere)
			.RegisterType(nameof(AtmosphereSettings), json.AtmosphereSettings)
			.RegisterType(nameof(AtmosphereEnvironmentMapLight), json.AtmosphereEnvironmentMapLight)
			.RegisterType(nameof(SunDisk), json.SunDisk)
			.RegisterType(nameof(ScreenSpaceAmbientOcclusion), json.ScreenSpaceAmbientOcclusion)
			.RegisterType(nameof(ScreenSpaceReflections), json.ScreenSpaceReflections)
			.RegisterType(nameof(OrderIndependentTransparencySettings), json.OrderIndependentTransparencySettings)
			.RegisterType(nameof(TemporalAntiAliasing), json.TemporalAntiAliasing)
			.RegisterType(nameof(MotionBlur), json.MotionBlur)
			.RegisterType(nameof(DepthOfField), json.DepthOfField)
			.RegisterType(nameof(ClusterConfig), json.ClusterConfig)
			.RegisterType(nameof(Lightmap), json.Lightmap)
			.RegisterType(nameof(ForwardDecal), json.ForwardDecal)
			.RegisterType(nameof(ClusteredDecal), json.ClusteredDecal)
			.RegisterType(nameof(ScreenSpaceTransmission), json.ScreenSpaceTransmission)
			.RegisterResourceType(nameof(GlobalAmbientLight), json.GlobalAmbientLight);
	}
}

// What those with private fields are written as. What is missing in a file is as a constructor without parameters has it. docs/scene.md has them.
internal record struct FogFalloffData(FogFalloffKind Kind, Vector3? A, Vector3 B);
internal record struct QualityLevelData(int Slices, int Samples)
{
	public QualityLevelData() : this(3, 3) { }
}
internal record struct ClusterConfigData(ClusterConfig.Mode Kind, int Total, int X, int Y, int Z, ClusterZConfig ZConfig)
{
	public ClusterConfigData() : this(default, ClusterConfig.MaxClusters, 1, 1, 24, new()) { }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(float?))]
[JsonSerializable(typeof(FogFalloffData))]
[JsonSerializable(typeof(QualityLevelData))]
[JsonSerializable(typeof(ClusterConfigData))]
[JsonSerializable(typeof(PointLight))]
[JsonSerializable(typeof(SpotLight))]
[JsonSerializable(typeof(DirectionalLight))]
[JsonSerializable(typeof(RectLight))]
[JsonSerializable(typeof(AmbientLight))]
[JsonSerializable(typeof(CascadeShadowConfig))]
[JsonSerializable(typeof(NotShadowCaster))]
[JsonSerializable(typeof(NotShadowReceiver))]
[JsonSerializable(typeof(ShadowFilteringMethod))]
[JsonSerializable(typeof(ShadowLodOrigin))]
[JsonSerializable(typeof(OcclusionCulling))]
[JsonSerializable(typeof(Mesh3d))]
[JsonSerializable(typeof(MeshMaterial3d<StandardMaterial>))]
[JsonSerializable(typeof(MeshPickingCamera))]
[JsonSerializable(typeof(Wireframe))]
[JsonSerializable(typeof(NoWireframe))]
[JsonSerializable(typeof(WireframeColor))]
[JsonSerializable(typeof(Skybox))]
[JsonSerializable(typeof(GeneratedEnvironmentMapLight))]
[JsonSerializable(typeof(EnvironmentMapLight))]
[JsonSerializable(typeof(LightProbe))]
[JsonSerializable(typeof(ParallaxCorrection))]
[JsonSerializable(typeof(IrradianceVolume))]
[JsonSerializable(typeof(DistanceFog))]
[JsonSerializable(typeof(VolumetricFog))]
[JsonSerializable(typeof(VolumetricLight))]
[JsonSerializable(typeof(FogVolume))]
[JsonSerializable(typeof(Atmosphere))]
[JsonSerializable(typeof(AtmosphereSettings))]
[JsonSerializable(typeof(AtmosphereEnvironmentMapLight))]
[JsonSerializable(typeof(SunDisk))]
[JsonSerializable(typeof(ScreenSpaceAmbientOcclusion))]
[JsonSerializable(typeof(ScreenSpaceReflections))]
[JsonSerializable(typeof(OrderIndependentTransparencySettings))]
[JsonSerializable(typeof(TemporalAntiAliasing))]
[JsonSerializable(typeof(MotionBlur))]
[JsonSerializable(typeof(DepthOfField))]
[JsonSerializable(typeof(ClusterConfig))]
[JsonSerializable(typeof(Lightmap))]
[JsonSerializable(typeof(ForwardDecal))]
[JsonSerializable(typeof(ClusteredDecal))]
[JsonSerializable(typeof(ScreenSpaceTransmission))]
[JsonSerializable(typeof(GlobalAmbientLight))]
internal sealed partial class PbrJson : JsonSerializerContext;
