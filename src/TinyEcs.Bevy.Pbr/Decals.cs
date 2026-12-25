using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component: a picture laid over what is under it, such as a crack in a road: a flat square of a metre by a metre, facing up. Give it a <see cref="MeshMaterial3d{T}"/> whose
/// <see cref="StandardMaterial.DepthFadeFactor"/> is above 0. It gets the <see cref="Mesh3d"/>, casts no shadow, and lets every 3D camera draw its depth first.
/// </summary>
/// <remarks>It costs as much as something transparent of its size. Many of them, or ones that change the roughness of what they lie on, are better as a <see cref="ClusteredDecal"/>.</remarks>
public struct ForwardDecal;

/// <summary>
/// Component: images projected onto all lit <see cref="StandardMaterial"/>s in a box of a metre each way, along its -Z, as a stamp would. <see cref="Transform"/> places, turns and scales it.
/// Images that are <c>default</c> change nothing. It is not drawn before all of its images are there.
/// </summary>
public struct ClusteredDecal
{
	/// <summary>Covers the colour by its alpha.</summary>
	public Handle<Image> BaseColorTexture;
	/// <summary>Tilts the normals, by the alpha of the base colour. A linear image, whose red is along X of the box and whose green is along Y.</summary>
	public Handle<Image> NormalMapTexture;
	/// <summary>Takes the place of the roughness by its green and of the metallic by its blue, by the alpha of the base colour, without which it does nothing. A linear image.</summary>
	public Handle<Image> MetallicRoughnessTexture;
	/// <summary>Light that is added.</summary>
	public Handle<Image> EmissiveTexture;
	/// <summary>For shaders of your own: <c>tinyecs_decals[i].tag</c>.</summary>
	public uint Tag;
}
