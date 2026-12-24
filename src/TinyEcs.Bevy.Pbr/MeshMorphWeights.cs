using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component beside a <see cref="Mesh3d"/> whose mesh has <see cref="Mesh.MorphTargets"/>: says which <see cref="MorphWeights"/> it shows. Without this component the mesh is drawn at rest, also when
/// its entity has weights. While the entity of the weights is gone or has none, it is drawn at rest too. Its <see cref="Aabb"/>
/// has room for what the targets move, by the weights as they are in <see cref="VisibilitySystems.CalculateBounds"/>: those that are written later are drawn in the same frame, but culled by the box of
/// the ones before.
/// </summary>
/// <remarks>The weights are of the targets in their order: those that are missing count as 0, and those that are too many are ignored.</remarks>
public struct MeshMorphWeights
{
	/// <summary>The entity with the <see cref="MorphWeights"/>, which several meshes of one face may share. 0, the default, is the entity of this component.</summary>
	public ulong Reference;
}
