using System.Numerics;
using System.Text.Json.Serialization;
using TinyEcs.Bevy.Scene;

namespace TinyEcs.Bevy.Render;

/// <summary>Lets a <see cref="DynamicWorld"/> have the components of the renderer.</summary>
public static class RenderTypes
{
	/// <summary>
	/// Registers sprites, 2D meshes with a <see cref="ColorMaterial"/>, <see cref="Text2d"/>, cameras with their effects, <see cref="Visibility"/> and <see cref="Pickable"/>, with their own names,
	/// and the <see cref="ClearColor"/>. Not what the engine computes. It needs no <see cref="RenderPlugin"/>.
	/// </summary>
	public static App RegisterRenderTypes(this App app)
	{
		var json = RenderJson.Default;
		app.RegisterAssetType<Image>().RegisterAssetType<Font>().RegisterAssetType<TextureAtlasLayout>().RegisterAssetType<Mesh>().RegisterAssetType<ColorMaterial>();
		app.RegisterConverter(json.ClearColorConfigData, (ClearColorConfig v) => new(v.Kind, v.Color), v => new() { Kind = v.Kind, Color = v.Color });
		app.RegisterConverter(json.ScalingModeData, (ScalingMode v) => new(v._kind, v._size), v => new() { _kind = v.Kind, _size = v.Size });
		app.RegisterConverter(json.SpriteAlphaModeData, (SpriteAlphaMode v) => new(v.Mode, v.Threshold), v => new() { Mode = v.Mode, Threshold = v.Threshold });
		app.RegisterConverter(json.SpriteImageModeData, (SpriteImageMode v) => new(v.Mode, v.Scaling, v.Slicer, v.TileX, v.TileY, v.StretchValue),
			v => new() { Mode = v.Mode, Scaling = v.Scaling, Slicer = v.Slicer, TileX = v.TileX, TileY = v.TileY, StretchValue = v.StretchValue });
		app.RegisterConverter(json.Single, (SliceScaleMode v) => v.TileStretch, v => new() { TileStretch = v });

		return app
			.RegisterType(nameof(Sprite), json.Sprite)
			.RegisterType(nameof(Anchor), json.Anchor)
			.RegisterType(nameof(Mesh2d), json.Mesh2d)
			.RegisterType("MeshMaterial2d<ColorMaterial>", json.MeshMaterial2dColorMaterial)
			.RegisterType(nameof(Text2d), json.Text2d)
			.RegisterType(nameof(TextBounds), json.TextBounds)
			.RegisterType(nameof(Camera), json.Camera)
			.RegisterType(nameof(Camera2d), json.Camera2d)
			.RegisterType(nameof(Camera3d), json.Camera3d)
			.RegisterType(nameof(Projection), json.Projection)
			.RegisterType(nameof(Exposure), json.Exposure)
			.RegisterType(nameof(Tonemapping), json.Tonemapping)
			.RegisterType(nameof(Msaa), json.Msaa)
			.RegisterType(nameof(Hdr), json.Hdr)
			.RegisterType(nameof(Bloom), json.Bloom)
			.RegisterType(nameof(Fxaa), json.Fxaa)
			.RegisterType(nameof(RenderLayers), json.RenderLayers)
			.RegisterType(nameof(Visibility), json.Visibility)
			.RegisterType(nameof(NoFrustumCulling), json.NoFrustumCulling)
			.RegisterType(nameof(Pickable), json.Pickable)
			.RegisterType(nameof(SpritePickingCamera), json.SpritePickingCamera)
			.RegisterResourceType(nameof(ClearColor), json.ClearColor);
	}
}

// What those with private fields are written as.
internal record struct ClearColorConfigData(ClearColorConfig.Mode Kind, Color Color);
internal record struct ScalingModeData(ScalingMode.Kind Kind, Vector2 Size);
internal record struct SpriteAlphaModeData(SpriteAlphaMode.Kind Mode, float Threshold);
internal record struct SpriteImageModeData(SpriteImageMode.Kind Mode, SpriteScalingMode Scaling, TextureSlicer Slicer, bool TileX, bool TileY, float StretchValue);

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(float))]
// Three have the same name.
[JsonSerializable(typeof(ScalingMode.Kind), TypeInfoPropertyName = "ScalingKind")]
[JsonSerializable(typeof(SpriteAlphaMode.Kind), TypeInfoPropertyName = "SpriteAlphaKind")]
[JsonSerializable(typeof(SpriteImageMode.Kind), TypeInfoPropertyName = "SpriteImageKind")]
[JsonSerializable(typeof(ClearColorConfigData))]
[JsonSerializable(typeof(ScalingModeData))]
[JsonSerializable(typeof(SpriteAlphaModeData))]
[JsonSerializable(typeof(SpriteImageModeData))]
[JsonSerializable(typeof(Sprite))]
[JsonSerializable(typeof(Anchor))]
[JsonSerializable(typeof(Mesh2d))]
[JsonSerializable(typeof(MeshMaterial2d<ColorMaterial>))]
[JsonSerializable(typeof(Text2d))]
[JsonSerializable(typeof(TextBounds))]
[JsonSerializable(typeof(Camera))]
[JsonSerializable(typeof(Camera2d))]
[JsonSerializable(typeof(Camera3d))]
[JsonSerializable(typeof(Projection))]
[JsonSerializable(typeof(Exposure))]
[JsonSerializable(typeof(Tonemapping))]
[JsonSerializable(typeof(Msaa))]
[JsonSerializable(typeof(Hdr))]
[JsonSerializable(typeof(Bloom))]
[JsonSerializable(typeof(Fxaa))]
[JsonSerializable(typeof(RenderLayers))]
[JsonSerializable(typeof(Visibility))]
[JsonSerializable(typeof(NoFrustumCulling))]
[JsonSerializable(typeof(Pickable))]
[JsonSerializable(typeof(SpritePickingCamera))]
[JsonSerializable(typeof(ClearColor))]
internal sealed partial class RenderJson : JsonSerializerContext;
