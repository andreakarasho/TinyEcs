using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

internal struct ExtractedMesh3d<T> where T : struct, IMaterial<T>
{
	public Handle<Mesh> Mesh;
	public Handle<T> Material;
	public Matrix4x4 World;
	public Aabb Box;
	/// <summary>Whether it is left out where a camera does not see its box.</summary>
	public bool Culled;
	public RenderLayers Layers;
}

/// <summary>Resource of the render app: every 3D mesh with a material of one type that some camera sees.</summary>
internal sealed class ExtractedMeshes3d<T> where T : struct, IMaterial<T>
{
	public readonly List<ExtractedMesh3d<T>> Meshes = [];

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	public void Extract(
		Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, ViewVisibility, Aabb, RenderLayers>,
			Filter<Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> culled,
		Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, ViewVisibility, Aabb, RenderLayers>,
			Filter<With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>>> unculled)
	{
		Meshes.Clear();
		foreach (var (mesh, material, global, seen, box, layers) in culled)
		{
			if (seen.Ref.Value)
				Add(mesh.Ref, material.Ref, global.Ref, box, box.IsValid(), layers.IsValid() ? layers.Ref : new());
		}
		foreach (var (mesh, material, global, seen, box, layers) in unculled)
		{
			if (seen.Ref.Value)
				Add(mesh.Ref, material.Ref, global.Ref, box, false, layers.IsValid() ? layers.Ref : new());
		}
	}

	private void Add(in Mesh3d mesh, in MeshMaterial3d<T> material, in GlobalTransform global, PtrRO<Aabb> box, bool culled, RenderLayers layers)
		=> Meshes.Add(new() { Mesh = mesh.Mesh, Material = material.Material, World = global.Value, Box = box.IsValid() ? box.Ref : default, Culled = culled, Layers = layers });
}

/// <summary>How <see cref="GpuMaterials{T, TKind}"/> reads a 3D material.</summary>
internal readonly struct Kind3d<T> : IMaterialKind<T> where T : struct, IMaterial<T>
{
	// What an interface gives by default is called on a box: this one, instead of a new one for each call.
	[ThreadStatic]
	private static IMaterial<T>? s_box;

	public static MaterialTraits Traits(in T material)
	{
		var box = s_box ??= default(T);
		Unsafe.Unbox<T>(box) = material;
		var alpha = box.AlphaMode;
		return new() { Alpha = alpha.Kind, Threshold = alpha.Threshold, Cull = box.CullMode, DepthBias = box.DepthBias, NeedsTangents = box.NeedsTangents };
	}

	public static void Bind(in T material, ref BindGroupBuilder builder) => material.Bind(ref builder);
}

/// <summary>Draws the 3D meshes with a material of one type: those with the same mesh and material in one draw, those the view shows mirrored in another.</summary>
internal sealed class Mesh3dDrawer<T> : IDrawer, IDisposable where T : struct, IMaterial<T>
{
	// In PhaseItem.Group, between the material and the mesh: no mesh has an index as high.
	private const uint Mirrored = 1u << 31;

	private readonly RenderDevice _device;
	private readonly GpuMeshes _meshes;
	private readonly LightUniforms _lights;
	private readonly GpuMaterials<T, Kind3d<T>> _materials;
	private readonly Handle<Shader> _vertexShader, _fragmentShader;
	private readonly int _drawer;
	private readonly GpuBuffer<MeshInstance> _instances = new("3D meshes", BufferUsage.Vertex);
	private List<ExtractedMesh3d<T>> _extracted = [];
	// Meshes without tangents that were reported.
	private readonly HashSet<Handle<Mesh>> _bare = [];

	/// <param name="render">The render app.</param>
	/// <param name="vertexShader">default for the built-in one.</param>
	/// <param name="fragmentShader">Gives each pixel.</param>
	public Mesh3dDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader)
	{
		_device = render.Device;
		_meshes = render.App.GetResource<GpuMeshes>();
		_lights = render.App.GetResource<LightUniforms>();
		_materials = new(render.App, [_lights.Layout], MeshVertex.Buffer, MeshInstance.Buffer, MeshSurface.Buffer);
		_vertexShader = vertexShader == default ? render.App.GetResource<Mesh3dShaders>().Vertex : vertexShader;
		_fragmentShader = fragmentShader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	public void Queue(ExtractedAssets<T> materials, List<ExtractedMesh3d<T>> meshes, List<ExtractedView> views, RenderPhases phases)
	{
		_materials.Prepare(materials);

		_extracted = meshes;
		_instances.Clear();
		var all = CollectionsMarshal.AsSpan(meshes);
		var cameras = CollectionsMarshal.AsSpan(views);
		for (var i = 0; i < all.Length; i++)
		{
			ref readonly var mesh = ref all[i];
			if (!_materials.TryGet(mesh.Material, out var material) || !_meshes.Contains(mesh.Mesh))
				continue;
			if (material.Traits.NeedsTangents && !_meshes[mesh.Mesh.Index].HasTangents && _bare.Add(mesh.Mesh))
				_device.Errors.Add(GpuMeshes.NameOf(mesh.Mesh), "It has no tangents, so the normal map of its material is left out. Mesh.GenerateTangents makes them.");

			PhaseItem item = new()
			{
				Drawer = _drawer,
				Instance = i,
			};
			var group = (ulong)mesh.Material.Index << 32 | mesh.Mesh.Index;
			var mirrored = IsMirrored(mesh.World);
			var center = Vector3.Transform(mesh.Box.Center, mesh.World);
			for (var view = 0; view < cameras.Length; view++)
			{
				ref readonly var camera = ref cameras[view];
				if (!camera.Is3d || !camera.Layers.Intersects(mesh.Layers) || mesh.Culled && !camera.Frustum.Intersects(mesh.Box, mesh.World))
					continue;
				// Mirrored twice is not mirrored.
				item.Group = group | (mirrored != camera.Mirrored ? Mirrored : 0);
				item.Z = Vector3.Transform(center, camera.ViewFromWorld).Z + material.Traits.DepthBias;
				material.Traits.PhaseOf(phases[view]).Add(item);
			}
		}
	}

	public void Prepare(int view, Span<PhaseItem> run)
	{
		var meshes = CollectionsMarshal.AsSpan(_extracted);
		foreach (ref var item in run)
			item.Instance = _instances.Add(new(meshes[item.Instance].World));
	}

	public void Upload() => _instances.Upload(_device);

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var group = batch[0].Group;
		var material = _materials[(uint)(group >> 32)];
		var traits = material.Traits;
		// apply_alpha_mode multiplies by alpha, whatever the mode.
		var blend = traits.Alpha is AlphaKind.Opaque or AlphaKind.Mask ? BlendMode.Opaque : BlendMode.BlendWithDepth;
		if (_instances.Buffer.IsNull || !_materials.TryGetPipeline(
			new(_vertexShader, _fragmentShader, _materials.DefinesOf(material), _materials.Layout, pass.Format, pass.Samples, blend,
				traits.Cull, (group & Mirrored) != 0, (int)traits.DepthBias), out var pipeline) || !_lights.TryBind(pass.State, view))
			return;

		var mesh = _meshes[(uint)group & ~Mirrored];
		pass.State.SetPipeline(pipeline);
		_materials.Set(pass.State, material);
		pass.State.SetVertexBuffer(2, mesh.Surfaces);
		mesh.Draw(pass.State, _instances.Buffer, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		_materials.Dispose();
	}

	// As the shader finds it.
	private static bool IsMirrored(in Matrix4x4 world)
	{
		var instance = new MeshInstance(world);
		return Vector3.Dot(Vector3.Cross(instance.XAxis, instance.YAxis), instance.ZAxis) < 0;
	}
}
