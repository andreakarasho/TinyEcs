using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>
/// Component: draws a mesh in 2D, with the material of its <see cref="MeshMaterial2d{T}"/>. It gets a
/// <see cref="Transform"/> and a <see cref="Visibility"/> when it has none, and <see cref="Bounds2d"/> that
/// follow the mesh, also when it is changed through <see cref="Assets{T}.GetMut"/>. A mesh that was removed
/// draws nothing. Higher Z is in front; at the same Z as a sprite, or as a mesh with another type of material, which
/// one is in front is not defined.
/// </summary>
public struct Mesh2d
{
	/// <summary>The mesh.</summary>
	public Handle<Mesh> Mesh;
}

/// <summary>
/// Draws every <see cref="Mesh2d"/> with a <see cref="ColorMaterial"/>, and gives each what it needs and its
/// <see cref="Bounds2d"/>. <see cref="RenderPlugin"/> adds it; other materials add a <see cref="Material2dPlugin{T}"/>.
/// </summary>
internal struct Mesh2dPlugin : IPlugin
{
	public readonly void Build(App app)
	{
		var render = app.GetResource<RenderApp>();
		AddBounds(app);

		var shaders = app.GetResource<Assets<Shader>>();
		shaders.Add(new() { ImportName = "tinyecs::mesh2d", Source = MeshShader.Import });
		var vertex = shaders.Add(new() { ImportName = "tinyecs::mesh2d_vertex", Source = MeshShader.Vertex });
		render.Own(new GpuMeshes(render.Device, vertex));
		ExtractedAssets<Mesh>.AddTo(app);
		render.App.AddSystem((Res<ExtractedAssets<Mesh>> extracted, Res<GpuMeshes> meshes) => meshes.Value.Prepare(extracted.Value))
			.InStage(RenderSteps.PrepareAssets).Build();

		app.AddPlugin(new Material2dPlugin<ColorMaterial>
		{
			FragmentShader = shaders.Add(new() { ImportName = "tinyecs::color_material", Source = MeshShader.Color }),
		});
		// Handles belong to one app, so the material cannot know this one by itself.
		var white = app.GetResource<Assets<Image>>().Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		render.App.AddSystem((Res<ExtractedAssets<ColorMaterial>> extracted) =>
		{
			foreach (ref var material in CollectionsMarshal.AsSpan(extracted.Value.Values))
				material.White = white;
		}).InStage(RenderSteps.PrepareAssets).Build();
	}

	/// <summary>The half that needs no GPU.</summary>
	internal static void AddBounds(App app)
	{
		app.AddPlugin(new CameraPlugin());
		if (!app.HasResource<Assets<Mesh>>())
			app.AddResource(new Assets<Mesh>());

		app.RequireComponent<Mesh2d, Transform>(() => new Transform());
		app.RequireComponent<Mesh2d, Visibility>();
		app.RequireComponent<Mesh2d, Bounds2d>();

		app.AddSystem((
			QueryWriting<Bounds2d, Data<Mesh2d, Bounds2d>, Empty> entities,
			Res<Assets<Mesh>> meshes,
			Local<MeshBounds> computed) => CalculateBounds(entities.Query, meshes.Value, computed.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds)
			// After its own set too: the last in it, as sprites write their bounds there.
			.After(VisibilitySystems.CalculateBounds)
			.After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}

	private static void CalculateBounds(Query<Data<Mesh2d, Bounds2d>, Empty> entities, Assets<Mesh> meshes, MeshBounds computed)
	{
		foreach (var (mesh, bounds) in entities)
		{
			var (min, max) = computed.Of(mesh.Ref.Mesh, meshes);
			bounds.Ref = new() { Min = new(min.X, min.Y), Max = new(max.X, max.Y) };
		}
	}
}

/// <summary>The corners of the box around each mesh, computed again when the mesh changes.</summary>
internal sealed class MeshBounds
{
	// By the index of the mesh, with the version they are of.
	private readonly List<(ulong Version, Vector3 Min, Vector3 Max)> _computed = [];

	/// <summary>Zero for a mesh that is not there or has no positions.</summary>
	public (Vector3 Min, Vector3 Max) Of(Handle<Mesh> handle, Assets<Mesh> meshes)
	{
		if (!meshes.TryGet(handle, out var mesh))
			return default;

		var index = (int)handle.Index;
		while (_computed.Count <= index)
			_computed.Add(default);
		var version = meshes.Version(handle);
		if (_computed[index].Version != version)
		{
			var (min, max) = Around(mesh);
			_computed[index] = (version, min, max);
		}
		return (_computed[index].Min, _computed[index].Max);
	}

	private static (Vector3 Min, Vector3 Max) Around(Mesh mesh)
	{
		if (mesh.Positions is not { } positions)
			return default;

		Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
		foreach (var position in positions)
		{
			// The triangles of a position that is none do not show; the others do.
			if (float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z))
				(min, max) = (Vector3.Min(min, position), Vector3.Max(max, position));
		}
		return min.X <= max.X ? (min, max) : default;
	}
}
