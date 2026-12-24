using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component: draws a mesh in 3D, with the material of its <see cref="MeshMaterial3d{T}"/>. It gets a
/// <see cref="Transform"/> and a <see cref="Visibility"/> when it has none, and an <see cref="Aabb"/> that follows the
/// mesh, also when it is changed through <see cref="Assets{T}.GetMut"/>. A mesh that was removed draws nothing. One
/// without <see cref="Mesh.Normals"/> is drawn with those that <see cref="Mesh.ComputeNormals"/> would give.
/// </summary>
public struct Mesh3d
{
	/// <summary>The mesh.</summary>
	public Handle<Mesh> Mesh;
}

internal static class Mesh3dBounds
{
	/// <summary>Gives each <see cref="Mesh3d"/> what it needs, and keeps its <see cref="Aabb"/>.</summary>
	/// <param name="app">The game.</param>
	/// <param name="boxes">For those that a <see cref="SkinnedMesh"/> bends or that have a face.</param>
	public static void AddTo(App app, JointBoxes boxes)
	{
		app.RequireComponent<Mesh3d, Transform>(() => new Transform());
		app.RequireComponent<Mesh3d, Visibility>();
		app.RequireComponent<Mesh3d, Aabb>();
		app.RequireComponent<Mesh3d, PreviousTransform>();

		app.AddSystem((Query<Data<Read<Mesh3d>, Aabb>, Filter<Without<SkinnedMesh>, Without<MeshMorphWeights>>> entities, Res<Assets<Mesh>> meshes, Local<MeshBounds> computed) =>
		{
			foreach (var (mesh, box) in entities)
			{
				var (min, max) = computed.Value.Of(mesh.Ref.Value.Mesh, meshes.Value);
				box.Ref = new() { Center = (min + max) / 2, HalfExtents = (max - min) / 2 };
			}
		}).InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).Before(VisibilitySystems.Check).Build();
		SkinBounds.AddTo(app, boxes);
	}
}
