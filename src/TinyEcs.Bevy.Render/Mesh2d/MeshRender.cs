using System.Numerics;
using System.Runtime.InteropServices;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render;

/// <summary>Resource of the render app: assets of one type added, changed or removed in the game since the last frame that got to be drawn.</summary>
internal sealed class ExtractedAssets<T> where T : notnull
{
	public readonly List<Handle<T>> Changed = [], Removed = [];
	/// <summary>One for each of <see cref="Changed"/>.</summary>
	public readonly List<T> Values = [];

	public void Extract(Assets<T> assets)
	{
		Values.Clear();
		assets.DrainChanges(Changed, Removed);
		foreach (var handle in Changed)
		{
			assets.TryGet(handle, out var asset);
			Values.Add(asset);
		}
	}

	public void Clear()
	{
		Changed.Clear();
		Removed.Clear();
		Values.Clear();
	}
}

/// <summary>A <see cref="Mesh"/> on the GPU.</summary>
internal struct GpuMesh
{
	public uint Generation;
	public WGPUBuffer Vertices;
	public WGPUBuffer Indices;
	/// <summary>What is drawn. Without indices, the vertices are in triangle order.</summary>
	public int VertexCount, IndexCount;
	/// <summary>What the buffers have room for.</summary>
	public int VertexCapacity, IndexCapacity;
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
	// Vertices of the largest mesh of the frame, and frames in a row that needed less than half the room.
	private int _largest, _unneeded;

	public Handle<Shader> VertexShader => vertexShader;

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
			_vertices = [];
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
			|| !Fit(ref mesh.Indices, ref mesh.IndexCapacity, indexCount, sizeof(uint), WGPUBufferUsage.Index, handle))
		{
			Remove(handle.Index);
			return;
		}

		fixed (MeshVertex* vertices = CollectionsMarshal.AsSpan(_vertices))
			wgpuQueueWriteBuffer(device.Queue, mesh.Vertices, 0, vertices, (nuint)vertexCount * (nuint)sizeof(MeshVertex));
		if (indexCount > 0)
		{
			fixed (uint* indices = source.Indices)
				wgpuQueueWriteBuffer(device.Queue, mesh.Indices, 0, indices, (nuint)indexCount * sizeof(uint));
		}
	}

	// Makes a buffer large enough, twice as large as before if there is room; false when the GPU refused it, which was reported.
	private bool Fit(ref WGPUBuffer buffer, ref int capacity, int count, int stride, WGPUBufferUsage usage, Handle<Mesh> handle)
	{
		if (count <= capacity)
			return true;
		if (buffer.IsNotNull)
			wgpuBufferRelease(buffer);
		capacity = Math.Max(count, capacity * 2);
		buffer = device.CreateBuffer(NameOf(handle), usage | WGPUBufferUsage.CopyDst, stride, count, ref capacity);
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
	}
}

/// <summary>Where a mesh is in the world, as the shader takes it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshInstance
{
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

/// <summary>Draws the meshes with a material of one type: those with the same mesh and material in one draw.</summary>
/// <param name="vertexShader">default for the built-in one.</param>
internal sealed unsafe class MaterialDrawer<T> : IDrawer, IDisposable where T : struct, IMaterial2d<T>
{
	private sealed class Material
	{
		public uint Generation;
		public T Value;
		public bool Changed;
		public AlphaMode2d Alpha;
		/// <summary>Only for a mask.</summary>
		public BoundGroup Threshold = new();
		public BoundGroup Bindings = new();

		public void Dispose()
		{
			Threshold.Dispose();
			Bindings.Dispose();
		}
	}

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly BindGroups _bindGroups;
	private readonly GpuImages _images;
	private readonly GpuMeshes _meshes;
	private readonly WGPUBindGroupLayout _viewLayout;
	private readonly Handle<Shader> _vertexShader, _fragmentShader;
	private readonly int _drawer, _opaque, _mask;
	private readonly GpuBuffer<MeshInstance> _instances = new("meshes", WGPUBufferUsage.Vertex);
	private readonly BindGroupShape _thresholdShape = new("alpha threshold"), _shape = new("material");
	// Of all that is no mask, so that a pass sets it once.
	private readonly BoundGroup _noThreshold = new();
	private readonly Dictionary<uint, Material> _materials = [];
	private List<ExtractedMesh<T>> _extracted = [];
	private int _layout = -1;

	public MaterialDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_bindGroups = render.App.GetResource<BindGroups>();
		_images = render.App.GetResource<GpuImages>();
		_meshes = render.App.GetResource<GpuMeshes>();
		_viewLayout = render.App.GetResource<ViewUniforms>().Layout;
		_vertexShader = vertexShader == default ? _meshes.VertexShader : vertexShader;
		_fragmentShader = fragmentShader;
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
		_opaque = _pipelines.AddDefines(MeshShader.Opaque);
		_mask = _pipelines.AddDefines(MeshShader.Mask);
	}

	public void Queue(ExtractedAssets<T> materials, List<ExtractedMesh<T>> meshes, List<ExtractedView> views, RenderPhases phases)
	{
		PrepareMaterials(materials);

		_extracted = meshes;
		_instances.Clear();
		var all = CollectionsMarshal.AsSpan(meshes);
		for (var i = 0; i < all.Length; i++)
		{
			ref readonly var mesh = ref all[i];
			if (!_materials.TryGetValue(mesh.Material.Index, out var material) || material.Generation != mesh.Material.Generation
				|| !IsReady(material) || !_meshes.Contains(mesh.Mesh))
				continue;

			PhaseItem item = new() { Z = mesh.World.M43, Group = (ulong)mesh.Material.Index << 32 | mesh.Mesh.Index, Drawer = _drawer, Instance = i };
			for (var view = 0; view < views.Count; view++)
			{
				if (!VisibilitySystems.Sees(views[view].WorldArea, views[view].Layers, mesh.Layers, mesh.Bounds, mesh.World))
					continue;
				var phase = material.Alpha.Kind switch
				{
					AlphaMode2d.Mode.Opaque => phases[view].Opaque,
					AlphaMode2d.Mode.Mask => phases[view].AlphaMask,
					_ => phases[view].Transparent,
				};
				phase.Add(item);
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
		var mesh = _meshes[(uint)batch[0].Group];
		var defines = material.Alpha.Kind switch
		{
			AlphaMode2d.Mode.Opaque => _opaque,
			AlphaMode2d.Mode.Mask => _mask,
			_ => 0,
		};
		var blend = material.Alpha.Kind == AlphaMode2d.Mode.Blend ? PipelineCache.BlendStraightWithDepth : PipelineCache.Opaque;
		var errors = _device.Errors.Count;
		if (_instances.Buffer.IsNull || !_pipelines.TryGet(new(_vertexShader, _fragmentShader, defines, _layout, pass.Format, pass.Samples, blend), out var pipeline))
		{
			NameErrorsSince(errors, "Its pipeline could not be made: nothing with this material is drawn.");
			return;
		}

		pass.State.SetPipeline(pipeline);
		pass.State.SetBindGroup(1, ThresholdOf(material).Group);
		pass.State.SetBindGroup(2, material.Bindings.Group);
		pass.State.SetVertexBuffer(0, mesh.Vertices);
		pass.State.SetVertexBuffer(1, _instances.Buffer);
		if (mesh.IndexCount == 0)
		{
			pass.State.Draw(mesh.VertexCount, batch.Length, batch[0].Instance);
			return;
		}
		pass.State.SetIndexBuffer(mesh.Indices);
		pass.State.DrawIndexed(mesh.IndexCount, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		foreach (var material in _materials.Values)
			material.Dispose();
		_materials.Clear();
		_noThreshold.Dispose();
		_thresholdShape.Dispose();
		_shape.Dispose();
	}

	private BoundGroup ThresholdOf(Material material) => material.Alpha.Kind == AlphaMode2d.Mode.Mask ? material.Threshold : _noThreshold;

	private bool IsReady(Material material) => ThresholdOf(material).Group.IsNotNull && material.Bindings.Group.IsNotNull;

	private void PrepareMaterials(ExtractedAssets<T> extracted)
	{
		foreach (var handle in extracted.Removed)
		{
			if (_materials.Remove(handle.Index, out var material))
				material.Dispose();
		}
		for (var i = 0; i < extracted.Changed.Count; i++)
		{
			var handle = extracted.Changed[i];
			if (!_materials.TryGetValue(handle.Index, out var material))
				_materials.Add(handle.Index, material = new());
			(material.Generation, material.Value, material.Changed) = (handle.Generation, extracted.Values[i], true);
		}

		// The others too: what is bound for an image keeps its old texture alive, and one that was missing may be there now.
		foreach (var material in _materials.Values)
		{
			if (material.Changed || !material.Bindings.IsCurrent(_images))
				Bind(material);
		}
	}

	// Once a frame at most for each: a second write would change what the first one is used for too.
	private void Bind(Material material)
	{
		material.Changed = false;
		var errors = _device.Errors.Count;
		try
		{
			material.Alpha = material.Value.AlphaMode;
			var threshold = ThresholdOf(material);
			if (threshold != _noThreshold || threshold.Group.IsNull)
			{
				var builder = _bindGroups.Begin();
				builder.Uniform(0, material.Alpha.Threshold);
				_bindGroups.End(_thresholdShape, threshold);
			}

			var bindings = _bindGroups.Begin();
			material.Value.Bind(ref bindings);
			_bindGroups.End(_shape, material.Bindings);
		}
		catch (Exception e)
		{
			_device.Errors.Add(typeof(T).Name, e);
			// A new one, with no images: it is not tried again before the material changes.
			material.Bindings.Dispose();
			material.Bindings = new();
			return;
		}
		NameErrorsSince(errors, "The GPU refused what it binds: it is not drawn.");

		if (_layout < 0 && IsReady(material))
			_layout = _pipelines.AddLayout([_viewLayout, _thresholdShape.Layout, _shape.Layout],
				new VertexBuffer(sizeof(MeshVertex), WGPUVertexStepMode.Vertex,
					[new(WGPUVertexFormat.Float32x3, 0, 0), new(WGPUVertexFormat.Float32x2, 12, 1), new(WGPUVertexFormat.Float32x4, 20, 2)]),
				new VertexBuffer(sizeof(MeshInstance), WGPUVertexStepMode.Instance,
				[
					new(WGPUVertexFormat.Float32x3, 0, 3), new(WGPUVertexFormat.Float32x3, 12, 4),
					new(WGPUVertexFormat.Float32x3, 24, 5), new(WGPUVertexFormat.Float32x3, 36, 6),
				]));
	}

	// What the GPU refuses is reported under the label of the object. This adds which material it was for.
	private void NameErrorsSince(int count, string message)
	{
		if (_device.Errors.Count != count)
			_device.Errors.Add(typeof(T).Name, message);
	}
}
