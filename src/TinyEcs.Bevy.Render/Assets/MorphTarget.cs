using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// One of the <see cref="Mesh.MorphTargets"/> of a mesh, as a smile: how far each vertex goes when it is shown. All are differences to the mesh, one for each of its
/// <see cref="Mesh.Positions"/>. What is null does not change, and a number that is not finite counts as 0.
/// </summary>
public sealed class MorphTarget
{
	/// <summary>Null for one without.</summary>
	public string? Name;
	/// <summary>Differences of the <see cref="Mesh.Positions"/>.</summary>
	public Vector3[]? Positions;
	/// <summary>Differences of the <see cref="Mesh.Normals"/>. Without them the light on the moved mesh stays that of the resting one: <see cref="Mesh.ComputeMorphNormals"/> makes them.</summary>
	public Vector3[]? Normals;
	/// <summary>Differences of the XYZ of the <see cref="Mesh.Tangents"/>. They do not count when the mesh has none.</summary>
	public Vector3[]? Tangents;
}
