using System.Numerics;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: draws a mesh in 2D, with the material of its <see cref="MeshMaterial2d{T}"/>. It gets a
/// <see cref="Transform"/> and a <see cref="Visibility"/> when it has none, and <see cref="Bounds2d"/> that
/// follow the mesh, also when it is changed through <see cref="Assets{T}.GetMut"/>. A mesh that was removed
/// draws nothing.
/// </summary>
public struct Mesh2d
{
	/// <summary>The mesh.</summary>
	public Handle<Mesh> Mesh;
}

/// <summary>What every <see cref="Mesh2d"/> needs, whatever its material. Adds <see cref="CameraPlugin"/>.</summary>
internal struct Mesh2dPlugin : IPlugin
{
	public void Build(App app)
	{
		app.AddPlugin(new CameraPlugin());
		if (!app.HasResource<Assets<Mesh>>())
			app.AddResource(new Assets<Mesh>());

		app.RequireComponent<Mesh2d, Transform>(() => new Transform());
		app.RequireComponent<Mesh2d, Visibility>();
		app.RequireComponent<Mesh2d, Bounds2d>();

		app.AddSystem((
			Query<Data<Mesh2d, Bounds2d>> entities,
			Res<Assets<Mesh>> meshes,
			Local<List<(ulong, Bounds2d)>> computed) => CalculateBounds(entities, meshes.Value, computed.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds)
			.After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}

	// computed holds the bounds of each mesh by its index, with the version they are of.
	private static void CalculateBounds(Query<Data<Mesh2d, Bounds2d>> entities, Assets<Mesh> meshes, List<(ulong Version, Bounds2d Bounds)> computed)
	{
		foreach (var (mesh, bounds) in entities)
		{
			var handle = mesh.Ref.Mesh;
			if (!meshes.TryGet(handle, out var asset))
			{
				bounds.Ref = default;
				continue;
			}

			var index = (int)handle.Index;
			while (computed.Count <= index)
				computed.Add(default);
			var version = meshes.Version(handle);
			if (computed[index].Version != version)
				computed[index] = (version, BoundsOf(asset));
			bounds.Ref = computed[index].Bounds;
		}
	}

	private static Bounds2d BoundsOf(Mesh mesh)
	{
		if (mesh.Positions is not { Length: > 0 } positions)
			return default;

		var (min, max) = (positions[0], positions[0]);
		foreach (var position in positions)
			(min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
		return new() { Min = new(min.X, min.Y), Max = new(max.X, max.Y) };
	}
}
