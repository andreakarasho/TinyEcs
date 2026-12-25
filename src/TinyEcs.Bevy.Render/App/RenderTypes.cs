using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using TinyEcs.Bevy.Scene;

namespace TinyEcs.Bevy.Render;

/// <summary>Lets a <see cref="DynamicWorld"/> have the components of the renderer.</summary>
public static class RenderTypes
{
	/// <summary>
	/// Registers sprites, 2D meshes with a <see cref="ColorMaterial"/>, <see cref="Text2d"/> and its spans, tile maps, cameras with their effects, <see cref="Visibility"/> and <see cref="Pickable"/>, with their own names,
	/// and the <see cref="ClearColor"/>. Not what the engine computes. It needs no <see cref="RenderPlugin"/>.
	/// </summary>
	public static App RegisterRenderTypes(this App app)
	{
		var json = RenderJson.Default;
		app.RegisterAssetType<Image>().RegisterAssetType<Font>().RegisterAssetType<TextureAtlasLayout>().RegisterAssetType<Mesh>().RegisterAssetType<ColorMaterial>().RegisterAssetType<AutoExposureCompensationCurve>();
		app.RegisterConverter(json.ClearColorConfigData, (ClearColorConfig v) => new(v.Kind, v.Color), v => v.Kind switch
		{
			ClearColorConfig.Mode.None => ClearColorConfig.None,
			ClearColorConfig.Mode.Custom => ClearColorConfig.Custom(v.Color),
			_ => ClearColorConfig.Default,
		});
		app.RegisterConverter(json.ScalingModeData, (ScalingMode v) => new(v._kind, v._size), v => new()
		{
			_kind = v.Kind,
			_size = v.Size ?? (v.Kind == ScalingMode.Kind.WindowSize ? default : throw new JsonException($"{v.Kind} needs a Size.")),
		});
		app.RegisterConverter(json.SpriteAlphaModeData, (SpriteAlphaMode v) => new(v.Mode, v.Threshold), v => v.Mode switch
		{
			SpriteAlphaMode.Kind.Opaque => SpriteAlphaMode.Opaque,
			SpriteAlphaMode.Kind.Mask => SpriteAlphaMode.Mask(v.Threshold),
			_ => SpriteAlphaMode.Blend,
		});
		app.RegisterConverter(json.SpriteImageModeData, (SpriteImageMode v) => new(v.Mode, v.Scaling, v.Slicer, v.TileX, v.TileY, v.StretchValue), v => v.Mode switch
		{
			SpriteImageMode.Kind.Scale => SpriteImageMode.Scale(v.Scaling),
			SpriteImageMode.Kind.Sliced => SpriteImageMode.Sliced(v.Slicer),
			SpriteImageMode.Kind.Tiled => SpriteImageMode.Tiled(v.TileX, v.TileY, v.StretchValue),
			_ => SpriteImageMode.Auto,
		});
		app.RegisterConverter(json.AlphaMode2dData, (AlphaMode2d v) => new(v.Kind, v.Threshold), v => v.Mode switch
		{
			AlphaMode2d.Mode.Mask => AlphaMode2d.Mask(v.Threshold),
			AlphaMode2d.Mode.Blend => AlphaMode2d.Blend,
			_ => AlphaMode2d.Opaque,
		});
		app.RegisterConverter(json.TileDataData, (TileData v) => TileDataData.Of(v), v => v.ToTile());
		app.RegisterConverter(json.Single, (SliceScaleMode v) => v.TileStretch, v => v == 0 ? SliceScaleMode.Stretch : SliceScaleMode.Tile(v));

		return app
			.RegisterType(nameof(Sprite), json.Sprite)
			.RegisterType(nameof(Anchor), json.Anchor)
			.RegisterType(nameof(Mesh2d), json.Mesh2d)
			.RegisterType("MeshMaterial2d<ColorMaterial>", json.MeshMaterial2dColorMaterial)
			.RegisterType(nameof(Text2d), json.Text2d)
			.RegisterType(nameof(Text2dSpan), json.Text2dSpan)
			.RegisterType(nameof(TextBounds), json.TextBounds)
			.RegisterType(nameof(TilemapChunk), json.TilemapChunk)
			.RegisterType(nameof(TilemapChunkTileData), json.TilemapChunkTileData)
			.RegisterType(nameof(Camera), json.Camera, (camera, map) =>
			{
				camera.Target.Window = map(camera.Target.Window);
				return camera;
			})
			.RegisterType(nameof(Camera2d), json.Camera2d)
			.RegisterType(nameof(Camera3d), json.Camera3d)
			.RegisterType(nameof(Projection), json.Projection)
			.RegisterType(nameof(Exposure), json.Exposure)
			.RegisterType(nameof(Tonemapping), json.Tonemapping)
			.RegisterType(nameof(Msaa), json.Msaa)
			.RegisterType(nameof(Hdr), json.Hdr)
			.RegisterType(nameof(Bloom), json.Bloom)
			.RegisterType(nameof(Fxaa), json.Fxaa)
			.RegisterType(nameof(Smaa), json.Smaa)
			.RegisterType(nameof(ContrastAdaptiveSharpening), json.ContrastAdaptiveSharpening)
			.RegisterType(nameof(ColorGrading), json.ColorGrading)
			.RegisterType(nameof(DebandDither), json.DebandDither)
			.RegisterType(nameof(AutoExposure), json.AutoExposure)
			.RegisterType(nameof(ChromaticAberration), json.ChromaticAberration)
			.RegisterType(nameof(Vignette), json.Vignette)
			.RegisterType(nameof(LensDistortion), json.LensDistortion)
			.RegisterType(nameof(RenderLayers), json.RenderLayers)
			.RegisterType(nameof(Visibility), json.Visibility)
			.RegisterType(nameof(NoFrustumCulling), json.NoFrustumCulling)
			.RegisterType(nameof(VisibilityRange), json.VisibilityRange)
			.RegisterType(nameof(Pickable), json.Pickable)
			.RegisterType(nameof(SpritePickingCamera), json.SpritePickingCamera)
			.RegisterType(nameof(FreeCamera), json.FreeCamera)
			.RegisterType(nameof(PanCamera), json.PanCamera)
			.RegisterType(nameof(Wireframe2d), json.Wireframe2d)
			.RegisterType(nameof(NoWireframe2d), json.NoWireframe2d)
			.RegisterType(nameof(Wireframe2dColor), json.Wireframe2dColor)
			.RegisterResourceType(nameof(ClearColor), json.ClearColor);
	}
}

// What those with private fields are written as. What is missing in a file is as a constructor without parameters has it. docs/scene.md has them.
internal record struct ClearColorConfigData(ClearColorConfig.Mode Kind, Color Color)
{
	public ClearColorConfigData() : this(default, new()) { }
}
internal record struct ScalingModeData(ScalingMode.Kind Kind, Vector2? Size);
internal record struct SpriteAlphaModeData(SpriteAlphaMode.Kind Mode, float Threshold)
{
	public SpriteAlphaModeData() : this(default, 0.5f) { }
}
internal record struct SpriteImageModeData(SpriteImageMode.Kind Mode, SpriteScalingMode Scaling, TextureSlicer Slicer, bool TileX, bool TileY, float StretchValue)
{
	public SpriteImageModeData() : this(default, default, new(), true, true, 1) { }
}

internal record struct AlphaMode2dData(AlphaMode2d.Mode Mode, float Threshold)
{
	public AlphaMode2dData() : this(default, 0.5f) { }
}
// A map has thousands of them: only what is not as a tile has it by itself is written, and nothing for an empty place.
internal record struct TileDataData(
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ushort? TilesetIndex,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Color? Color,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TileOrientation? Orientation,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Visible)
{
	public static TileDataData Of(TileData v)
	{
		if (v == default)
			return default;
		var plain = new TileData();
		return new(v.TilesetIndex, v.Color == plain.Color ? null : v.Color, v.Orientation == default ? null : v.Orientation, v.Visible ? null : false);
	}

	public readonly TileData ToTile()
	{
		if (this == default)
			return default;
		var tile = new TileData(TilesetIndex ?? 0) { Orientation = Orientation ?? default, Visible = Visible ?? true };
		if (Color is { } color)
			tile.Color = color;
		return tile;
	}
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(float))]
// Some have the same name.
[JsonSerializable(typeof(ScalingMode.Kind), TypeInfoPropertyName = "ScalingKind")]
[JsonSerializable(typeof(SpriteAlphaMode.Kind), TypeInfoPropertyName = "SpriteAlphaKind")]
[JsonSerializable(typeof(SpriteImageMode.Kind), TypeInfoPropertyName = "SpriteImageKind")]
[JsonSerializable(typeof(AlphaMode2d.Mode), TypeInfoPropertyName = "AlphaMode2dKind")]
[JsonSerializable(typeof(ClearColorConfigData))]
[JsonSerializable(typeof(ScalingModeData))]
[JsonSerializable(typeof(SpriteAlphaModeData))]
[JsonSerializable(typeof(SpriteImageModeData))]
[JsonSerializable(typeof(AlphaMode2dData))]
[JsonSerializable(typeof(TileDataData))]
[JsonSerializable(typeof(Sprite))]
[JsonSerializable(typeof(Anchor))]
[JsonSerializable(typeof(Mesh2d))]
[JsonSerializable(typeof(MeshMaterial2d<ColorMaterial>))]
[JsonSerializable(typeof(Text2d))]
[JsonSerializable(typeof(Text2dSpan))]
[JsonSerializable(typeof(TextBounds))]
[JsonSerializable(typeof(TilemapChunk))]
[JsonSerializable(typeof(TilemapChunkTileData))]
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
[JsonSerializable(typeof(Smaa))]
[JsonSerializable(typeof(ContrastAdaptiveSharpening))]
[JsonSerializable(typeof(ColorGrading))]
[JsonSerializable(typeof(DebandDither))]
[JsonSerializable(typeof(AutoExposure))]
[JsonSerializable(typeof(ChromaticAberration))]
[JsonSerializable(typeof(Vignette))]
[JsonSerializable(typeof(LensDistortion))]
[JsonSerializable(typeof(RenderLayers))]
[JsonSerializable(typeof(Visibility))]
[JsonSerializable(typeof(NoFrustumCulling))]
[JsonSerializable(typeof(VisibilityRange))]
[JsonSerializable(typeof(Pickable))]
[JsonSerializable(typeof(SpritePickingCamera))]
[JsonSerializable(typeof(FreeCamera))]
[JsonSerializable(typeof(PanCamera))]
[JsonSerializable(typeof(Wireframe2d))]
[JsonSerializable(typeof(NoWireframe2d))]
[JsonSerializable(typeof(Wireframe2dColor))]
[JsonSerializable(typeof(ClearColor))]
internal sealed partial class RenderJson : JsonSerializerContext;
