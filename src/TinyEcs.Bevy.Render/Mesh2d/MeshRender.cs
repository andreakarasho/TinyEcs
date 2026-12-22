using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>A <see cref="Mesh"/> on the GPU.</summary>
internal struct GpuMesh
{
	public uint Generation;
	public WGPUBuffer Vertices;
	public WGPUBuffer Indices;
	/// <summary>A <see cref="MeshSurface"/> for each vertex; null unless <see cref="GpuMeshes.HasSurfaces"/>.</summary>
	public WGPUBuffer Surfaces;
	/// <summary>What is drawn. Without indices, the vertices are in triangle order.</summary>
	public int VertexCount, IndexCount;
	/// <summary>What the buffers have room for.</summary>
	public int VertexCapacity, IndexCapacity, SurfaceCapacity;

	/// <summary>Draws it once for each of <paramref name="count"/> <see cref="MeshInstance"/>s.</summary>
	public readonly void Draw(PassState pass, WGPUBuffer instances, int count, int first)
	{
		pass.SetVertexBuffer(0, Vertices);
		pass.SetVertexBuffer(1, instances);
		if (IndexCount == 0)
		{
			pass.Draw(VertexCount, count, first);
			return;
		}
		pass.SetIndexBuffer(Indices);
		pass.DrawIndexed(IndexCount, count, first);
	}
}

/// <summary>Resource of the render app: every mesh that can be drawn, by the index of its handle.</summary>
/// <param name="vertexShader">For materials that bring none.</param>
internal sealed unsafe class GpuMeshes(RenderDevice device, Handle<Shader> vertexShader) : IDisposable
{
	// Vertices of a mesh that is no longer usual: half a megabyte.
	private const int Large = 1 << 14;
	// Frames that the room for such a mesh is kept without need.
	private const int KeptFrames = 60;

	private readonly Dictionary<uint, GpuMesh> _meshes = [];
	private List<MeshVertex> _vertices = [];
	private List<MeshSurface> _surfaces = [];
	// Of a mesh that brings none.
	private List<Vector3> _normals = [];
	// Vertices of the largest mesh of the frame, and frames in a row that needed less than half the room.
	private int _largest, _unneeded;

	public Handle<Shader> VertexShader => vertexShader;

	/// <summary>Whether each mesh gets its <see cref="GpuMesh.Surfaces"/>, for 3D.</summary>
	/// <exception cref="InvalidOperationException">It is set after a mesh was uploaded.</exception>
	public bool HasSurfaces
	{
		get;
		set
		{
			if (_meshes.Count > 0)
				throw new InvalidOperationException("PbrPlugin has to be added before the first frame: there are meshes on the GPU without their normals.");
			field = value;
		}
	}

	/// <summary>False when the mesh was removed, was not added yet, is empty or could not be uploaded.</summary>
	public bool Contains(Handle<Mesh> handle) => _meshes.TryGetValue(handle.Index, out var mesh) && mesh.Generation == handle.Generation;

	public GpuMesh this[uint index] => _meshes[index];

	public void Prepare(ExtractedAssets<Mesh> extracted)
	{
		_largest = 0;
		foreach (var handle in extracted.Removed)
			Remove(handle.Index);
		for (var i = 0; i < extracted.Changed.Count; i++)
			Upload(extracted.Changed[i], extracted.Values[i]);

		// A list has room for less than twice what it grew for.
		_unneeded = _vertices.Capacity > Large && _vertices.Capacity / 2 > _largest ? _unneeded + 1 : 0;
		if (_unneeded > KeptFrames)
			(_vertices, _surfaces, _normals) = ([], [], []);
	}

	public void Dispose()
	{
		foreach (var mesh in _meshes.Values)
			Release(mesh);
		_meshes.Clear();
	}

	private void Upload(Handle<Mesh> handle, Mesh source)
	{
		var error = MeshVertex.Pack(source, _vertices);
		if (error is null && HasSurfaces)
			error = MeshSurface.Pack(source, _surfaces, _normals);
		if (error is not null)
			device.Errors.Add(NameOf(handle), error);
		var (vertexCount, indexCount) = (_vertices.Count, source.Indices?.Length ?? 0);
		_largest = Math.Max(_largest, vertexCount);
		if (error is not null || vertexCount == 0 || source.Indices is { Length: 0 })
		{
			Remove(handle.Index);
			return;
		}

		ref var mesh = ref CollectionsMarshal.GetValueRefOrAddDefault(_meshes, handle.Index, out _);
		(mesh.Generation, mesh.VertexCount, mesh.IndexCount) = (handle.Generation, vertexCount, indexCount);
		if (!Fit(ref mesh.Vertices, ref mesh.VertexCapacity, vertexCount, sizeof(MeshVertex), WGPUBufferUsage.Vertex, handle)
			|| !Fit(ref mesh.Indices, ref mesh.IndexCapacity, indexCount, sizeof(uint), WGPUBufferUsage.Index, handle)
			|| HasSurfaces && !Fit(ref mesh.Surfaces, ref mesh.SurfaceCapacity, vertexCount, sizeof(MeshSurface), WGPUBufferUsage.Vertex, handle, " surfaces"))
		{
			Remove(handle.Index);
			return;
		}

		fixed (MeshVertex* vertices = CollectionsMarshal.AsSpan(_vertices))
			wgpuQueueWriteBuffer(device.Queue, mesh.Vertices, 0, vertices, (nuint)vertexCount * (nuint)sizeof(MeshVertex));
		if (HasSurfaces)
		{
			fixed (MeshSurface* surfaces = CollectionsMarshal.AsSpan(_surfaces))
				wgpuQueueWriteBuffer(device.Queue, mesh.Surfaces, 0, surfaces, (nuint)vertexCount * (nuint)sizeof(MeshSurface));
		}
		if (indexCount > 0)
		{
			fixed (uint* indices = source.Indices)
				wgpuQueueWriteBuffer(device.Queue, mesh.Indices, 0, indices, (nuint)indexCount * sizeof(uint));
		}
	}

	// Makes a buffer large enough, twice as large as before if there is room; false when the GPU refused it, which was reported.
	private bool Fit(ref WGPUBuffer buffer, ref int capacity, int count, int stride, WGPUBufferUsage usage, Handle<Mesh> handle, string part = "")
	{
		if (count <= capacity)
			return true;
		if (buffer.IsNotNull)
			wgpuBufferRelease(buffer);
		capacity = Math.Max(count, capacity * 2);
		buffer = device.CreateBuffer(NameOf(handle) + part, usage | WGPUBufferUsage.CopyDst, stride, count, ref capacity);
		return buffer.IsNotNull;
	}

	private static string NameOf(Handle<Mesh> handle) => $"mesh {handle.Index} (generation {handle.Generation})";

	private void Remove(uint index)
	{
		if (_meshes.Remove(index, out var mesh))
			Release(mesh);
	}

	private static void Release(in GpuMesh mesh)
	{
		if (mesh.Vertices.IsNotNull)
			wgpuBufferRelease(mesh.Vertices);
		if (mesh.Indices.IsNotNull)
			wgpuBufferRelease(mesh.Indices);
		if (mesh.Surfaces.IsNotNull)
			wgpuBufferRelease(mesh.Surfaces);
	}
}

/// <summary>Where a mesh is in the world, as the shader takes it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshInstance
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(48, WGPUVertexStepMode.Instance,
	[
		new(WGPUVertexFormat.Float32x3, 0, 3), new(WGPUVertexFormat.Float32x3, 12, 4),
		new(WGPUVertexFormat.Float32x3, 24, 5), new(WGPUVertexFormat.Float32x3, 36, 6),
	]);

	public Vector3 XAxis, YAxis, ZAxis, Origin;

	public MeshInstance(in Matrix4x4 world)
	{
		XAxis = new(world.M11, world.M12, world.M13);
		YAxis = new(world.M21, world.M22, world.M23);
		ZAxis = new(world.M31, world.M32, world.M33);
		Origin = world.Translation;
	}
}

internal struct ExtractedMesh<T> where T : struct, IMaterial2d<T>
{
	public Handle<Mesh> Mesh;
	public Handle<T> Material;
	public Matrix4x4 World;
	/// <summary>Null when it is not to be culled.</summary>
	public Bounds2d? Bounds;
	public RenderLayers Layers;
}

/// <summary>Resource of the render app: every mesh with a material of one type that some camera sees.</summary>
internal sealed class ExtractedMeshes<T> where T : struct, IMaterial2d<T>
{
	public readonly List<ExtractedMesh<T>> Meshes = [];

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	public void Extract(
		Query<View<Mesh2d, MeshMaterial2d<T>, GlobalTransform, ViewVisibility, Bounds2d, RenderLayers>,
			Filter<Without<NoFrustumCulling>, Optional<Bounds2d>, Optional<RenderLayers>>> culled,
		Query<View<Mesh2d, MeshMaterial2d<T>, GlobalTransform, ViewVisibility, RenderLayers>,
			Filter<With<NoFrustumCulling>, Optional<RenderLayers>>> unculled)
	{
		Meshes.Clear();
		foreach (var (mesh, material, global, seen, bounds, layers) in culled)
		{
			if (seen.Ref.Value)
				Add(mesh.Ref, material.Ref, global.Ref, bounds.IsValid() ? bounds.Ref : null, layers.IsValid() ? layers.Ref : new());
		}
		foreach (var (mesh, material, global, seen, layers) in unculled)
		{
			if (seen.Ref.Value)
				Add(mesh.Ref, material.Ref, global.Ref, null, layers.IsValid() ? layers.Ref : new());
		}
	}

	private void Add(in Mesh2d mesh, in MeshMaterial2d<T> material, in GlobalTransform global, Bounds2d? bounds, RenderLayers layers)
		=> Meshes.Add(new() { Mesh = mesh.Mesh, Material = material.Material, World = global.Value, Bounds = bounds, Layers = layers });
}

/// <summary>How <see cref="GpuMaterials{T, TKind}"/> reads a 2D material.</summary>
internal readonly struct Kind2d<T> : IMaterialKind<T> where T : struct, IMaterial2d<T>
{
	public static MaterialTraits Traits(in T material)
	{
		var alpha = material.AlphaMode;
		return new() { Alpha = (AlphaKind)alpha.Kind, Threshold = alpha.Threshold };
	}

	public static void Bind(in T material, ref BindGroupBuilder builder) => material.Bind(ref builder);
}

/// <summary>Draws the meshes with a material of one type: those with the same mesh and material in one draw.</summary>
/// <param name="render">The render app.</param>
/// <param name="vertexShader">default for the built-in one.</param>
/// <param name="fragmentShader">Gives each pixel.</param>
internal sealed class MaterialDrawer<T> : IDrawer, IDisposable where T : struct, IMaterial2d<T>
{
	private readonly RenderDevice _device;
	private readonly GpuMeshes _meshes;
	private readonly GpuMaterials<T, Kind2d<T>> _materials;
	private readonly Handle<Shader> _vertexShader, _fragmentShader;
	private readonly int _drawer;
	private readonly GpuBuffer<MeshInstance> _instances = new("meshes", WGPUBufferUsage.Vertex);
	private List<ExtractedMesh<T>> _extracted = [];

	public MaterialDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader)
	{
		_device = render.Device;
		_meshes = render.App.GetResource<GpuMeshes>();
		_materials = new(render.App, MeshVertex.Buffer, MeshInstance.Buffer);
		_vertexShader = vertexShader == default ? _meshes.VertexShader : vertexShader;
		_fragmentShader = fragmentShader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	public void Queue(ExtractedAssets<T> materials, List<ExtractedMesh<T>> meshes, List<ExtractedView> views, RenderPhases phases)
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

			PhaseItem item = new() { Z = mesh.World.M43, Group = (ulong)mesh.Material.Index << 32 | mesh.Mesh.Index, Drawer = _drawer, Instance = i };
			for (var view = 0; view < cameras.Length; view++)
			{
				if (cameras[view].Is3d || !VisibilitySystems.Sees(cameras[view].WorldArea, cameras[view].Layers, mesh.Layers, mesh.Bounds, mesh.World))
					continue;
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
		var material = _materials[(uint)(batch[0].Group >> 32)];
		var blend = material.Traits.Alpha == AlphaKind.Blend ? PipelineCache.BlendStraightWithDepth : PipelineCache.Opaque;
		if (_instances.Buffer.IsNull || !_materials.TryGetPipeline(
			new(_vertexShader, _fragmentShader, _materials.DefinesOf(material), _materials.Layout, pass.Format, pass.Samples, blend), out var pipeline))
			return;

		pass.State.SetPipeline(pipeline);
		_materials.Set(pass.State, material);
		_meshes[(uint)batch[0].Group].Draw(pass.State, _instances.Buffer, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		_materials.Dispose();
	}
}
