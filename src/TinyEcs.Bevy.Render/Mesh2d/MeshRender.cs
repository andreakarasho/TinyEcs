using System.Numerics;
using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Render;

/// <summary>A <see cref="Mesh"/> on the GPU.</summary>
internal struct GpuMesh
{
	public uint Generation;
	/// <summary>Where it is in <see cref="GpuMeshes.Vertices"/> and in <see cref="GpuMeshes.Indices"/>.</summary>
	public MeshPlace Vertices, Indices;
	/// <summary>What is drawn, which may be less than there is room for.</summary>
	public int IndexCount;
	/// <summary>Whether the mesh brought tangents; without, they are zero.</summary>
	public bool HasTangents;
	/// <summary>Whether it lies in a buffer that has a <see cref="MeshJoints"/> for each vertex: it has joints, or morph targets.</summary>
	public bool HasJoints;
	/// <summary>Whether it lies in a buffer that has a second set of UVs.</summary>
	public bool HasUvs1;
	/// <summary>How many morph targets it has in the <see cref="GpuMeshes.Differences"/>. 0 for none, and when there was no room for them.</summary>
	public int Targets;
	/// <summary>Where they begin, and the vertices of each: the difference of a vertex is at <c>FirstDifference + target * VertexCount + vertex</c>. 0 without <see cref="Targets"/>.</summary>
	public int FirstDifference, VertexCount;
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
	private List<MeshJoints> _joints = [];
	// Of a mesh that brings none.
	private List<Vector3> _normals = [];
	// 0, 1, 2 and so on, for meshes that bring no indices.
	private uint[] _counting = [];
	// See NumberOf: by the index of a handle; the meshes in their order; and the ListVersion they are of.
	private (uint Generation, int Number)[] _numbers = [];
	private ulong[] _order = [];
	private uint? _numbered;
	// Vertices of the largest mesh of the frame, and frames in a row that needed less than half the room.
	private int _largest, _unneeded;

	public Handle<Shader> VertexShader => vertexShader;

	/// <summary>
	/// Part 0 is the <see cref="MeshVertex"/>, and part 1 the <see cref="MeshSurface"/>, which there is only when <see cref="HasSurfaces"/>. Then meshes that have joints or morph targets lie in
	/// buffers of their own, with the <see cref="MeshJoints"/> as part 2, and so do those with <see cref="Mesh.Uvs1"/>, which are part 3.
	/// </summary>
	public MeshBuffers Vertices { get; private set; } = new(device, BufferUsage.Vertex, ("mesh vertices", sizeof(MeshVertex)));

	/// <summary>Of 32 bits, counted from the first vertex of their mesh.</summary>
	public MeshBuffers Indices { get; } = new(device, BufferUsage.Index, ("mesh indices", sizeof(uint)));

	/// <summary>Of the morph targets of all meshes, for 3D.</summary>
	public MorphDifferences Differences { get; } = new(device);

	/// <summary>Goes on when a mesh appeared, was removed, lies in other buffers than before, as when <see cref="GpuMesh.HasJoints"/> or <see cref="GpuMesh.HasUvs1"/> changed, or gained or lost its tangents. Not when only its morph targets are others.</summary>
	public uint ListVersion { get; private set; }

	/// <summary>Goes on when the place of a mesh or the number of its indices changed, also when it appeared or was removed.</summary>
	public uint DrawVersion { get; private set; }

	/// <summary>Whether each vertex gets a <see cref="MeshSurface"/> besides, for 3D.</summary>
	/// <exception cref="InvalidOperationException">It is set after a mesh was uploaded.</exception>
	public bool HasSurfaces
	{
		get;
		set
		{
			if (_meshes.Count > 0)
				throw new InvalidOperationException("PbrPlugin has to be added before the first frame: there are meshes on the GPU without their normals.");
			field = value;
			Vertices.Dispose();
			Vertices = new(device, BufferUsage.Vertex, value ? [("mesh vertices", sizeof(MeshVertex)), ("mesh surfaces", sizeof(MeshSurface)), ("mesh joints", sizeof(MeshJoints)), ("mesh lightmap UVs", sizeof(Vector2))] : [("mesh vertices", sizeof(MeshVertex))]);
		}
	}

	/// <summary>False when the mesh was removed, was not added yet, is empty or could not be uploaded.</summary>
	public bool Contains(Handle<Mesh> handle) => _meshes.TryGetValue(handle.Index, out var mesh) && mesh.Generation == handle.Generation;

	public GpuMesh this[uint index] => _meshes[index];

	/// <summary>For <see cref="NumberOf"/>, when <see cref="ListVersion"/> went on.</summary>
	public void Number()
	{
		if (_numbered == ListVersion)
			return;
		_numbered = ListVersion;
		if (_order.Length < _meshes.Count)
			_order = new ulong[Math.Max(_meshes.Count, _order.Length * 2)];
		var (count, indices) = (0, 0u);
		foreach (var (index, mesh) in _meshes)
		{
			_order[count++] = (ulong)mesh.Vertices.Buffer << 48 | (ulong)mesh.Indices.Buffer << 32 | index;
			indices = Math.Max(indices, index + 1);
		}
		Array.Sort(_order, 0, count);
		if (_numbers.Length < indices)
			_numbers = new (uint, int)[Math.Max((int)indices, _numbers.Length * 2)];
		Array.Fill(_numbers, (0u, -1));
		for (var i = 0; i < count; i++)
			_numbers[(uint)_order[i]] = (_meshes[(uint)_order[i]].Generation, i);
	}

	/// <summary>The index of the handle of a mesh, by the <see cref="NumberOf"/> it.</summary>
	public uint IndexOf(int number) => (uint)_order[number];

	/// <summary>One for each mesh, from 0 on, so that those in the same buffers follow each other, by their index; -1 for one that is not there. Any thread, after <see cref="Number"/>.</summary>
	public int NumberOf(Handle<Mesh> handle)
		=> handle.Index < (uint)_numbers.Length && _numbers[handle.Index] is var (generation, number) && generation == handle.Generation ? number : -1;

	/// <summary>Draws a mesh once for each of <paramref name="count"/> <see cref="MeshInstance"/>s.</summary>
	public void Draw(PassState pass, in GpuMesh mesh, BufferId instances, int count, int first)
	{
		pass.SetVertexBuffer(0, Vertices[mesh.Vertices.Buffer, 0]);
		pass.SetVertexBuffer(1, instances);
		pass.SetIndexBuffer(Indices[mesh.Indices.Buffer, 0]);
		pass.DrawIndexed(mesh.IndexCount, count, first, mesh.Indices.First, mesh.Vertices.First);
	}

	public void Prepare(ExtractedAssets<Mesh> extracted)
	{
		_largest = 0;
		foreach (var handle in extracted.Removed)
			Remove(handle.Index);
		for (var i = 0; i < extracted.Changed.Count; i++)
			Upload(extracted.Changed[i], extracted.Values[i]);
		Differences.Upload();

		// A list has room for less than twice what it grew for.
		_unneeded = _vertices.Capacity > Large && _vertices.Capacity / 2 > _largest ? _unneeded + 1 : 0;
		if (_unneeded > KeptFrames)
			(_vertices, _surfaces, _joints, _normals, _counting) = ([], [], [], [], []);
	}

	public void Dispose()
	{
		Vertices.Dispose();
		Indices.Dispose();
		Differences.Dispose();
		_meshes.Clear();
	}

	private void Upload(Handle<Mesh> handle, Mesh source)
	{
		var error = MeshVertex.Pack(source, _vertices);
		if (error is null && HasSurfaces)
			error = MeshSurface.Pack(source, _surfaces, _normals);
		if (error is not null)
			device.Errors.Add(NameOf(handle), error);
		var vertexCount = _vertices.Count;
		_largest = Math.Max(_largest, vertexCount);
		if (error is not null || vertexCount == 0 || source.Indices is { Length: 0 })
		{
			Remove(handle.Index);
			return;
		}

		var indices = source.Indices is { } own ? own : CountTo(vertexCount);
		ref var mesh = ref CollectionsMarshal.GetValueRefOrAddDefault(_meshes, handle.Index, out _);
		var before = mesh;
		// Only 3D bends meshes, and what has morph targets is drawn as what has joints.
		var hasJoints = HasSurfaces && (source.Joints is not null || source.MorphTargets is { Length: > 0 });
		var hasUvs1 = HasSurfaces && source.Uvs1 is not null;
		var extras = (hasJoints ? MeshExtras.Joints : 0) | (hasUvs1 ? MeshExtras.Uvs1 : 0);
		if (!Fit(Vertices, vertexCount, extras, handle, ref mesh.Vertices) || !Fit(Indices, indices.Length, MeshExtras.None, handle, ref mesh.Indices))
		{
			Remove(handle.Index);
			return;
		}
		(mesh.Generation, mesh.IndexCount, mesh.HasTangents, mesh.HasJoints, mesh.HasUvs1) = (handle.Generation, indices.Length, source.Tangents is not null, hasJoints, hasUvs1);
		if (HasSurfaces)
			Differences.Place(handle, source, ref mesh);

		// One that is new was in no place, which has room for nothing.
		if ((before.Generation, before.Vertices.Buffer, before.Indices.Buffer, before.HasTangents) != (mesh.Generation, mesh.Vertices.Buffer, mesh.Indices.Buffer, mesh.HasTangents))
			ListVersion++;
		if ((before.Vertices, before.Indices, before.IndexCount) != (mesh.Vertices, mesh.Indices, mesh.IndexCount))
			DrawVersion++;

		Vertices.Write(mesh.Vertices, 0, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_vertices)));
		if (HasSurfaces)
			Vertices.Write(mesh.Vertices, 1, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_surfaces)));
		if (hasJoints)
		{
			MeshJoints.Pack(source, _joints);
			Vertices.Write(mesh.Vertices, 2, MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(_joints)));
		}
		if (hasUvs1)
			Vertices.Write(mesh.Vertices, 3, MemoryMarshal.AsBytes<Vector2>(source.Uvs1));
		Indices.Write(mesh.Indices, 0, MemoryMarshal.AsBytes(indices));
	}

	// Its name is made only when it may be needed: a mesh that changes in each frame then allocates nothing.
	private static bool Fit(MeshBuffers buffers, int count, MeshExtras extras, Handle<Mesh> handle, ref MeshPlace place)
		=> buffers.Fits(count, extras, place) || buffers.TryPlace(count, NameOf(handle), extras, ref place);

	private ReadOnlySpan<uint> CountTo(int count)
	{
		if (_counting.Length < count)
		{
			_counting = new uint[Math.Max(count, _counting.Length * 2)];
			for (var i = 0; i < _counting.Length; i++)
				_counting[i] = (uint)i;
		}
		return _counting.AsSpan(0, count);
	}

	/// <summary>Names it in errors.</summary>
	public static string NameOf(Handle<Mesh> handle) => $"mesh {handle.Index} (generation {handle.Generation})";

	private void Remove(uint index)
	{
		if (!_meshes.Remove(index, out var mesh))
			return;
		Vertices.Free(ref mesh.Vertices);
		Indices.Free(ref mesh.Indices);
		Differences.Free(ref mesh);
		ListVersion++;
		DrawVersion++;
	}
}

/// <summary>Where a mesh is in the world, as the shader takes it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MeshInstance
{
	/// <summary>How a shader reads them.</summary>
	public static readonly VertexBuffer Buffer = new(48, PerInstance: true,
	[
		new(VertexFormat.Float32x3, 0, 3), new(VertexFormat.Float32x3, 12, 4),
		new(VertexFormat.Float32x3, 24, 5), new(VertexFormat.Float32x3, 36, 6),
	]);

	// Of the volume of the axes, each divided by its largest number: with less they are taken to lie in a plane. Below a parent that is flat, rounding leaves some 1e-7 instead of 0, and
	// the error of an inverse is that divided by the volume. Of 4,000 turned bars, 2 long, none missed its box by more than 0.0015 with this limit, but by 0.02 with 1e-6 and by 2.5 with 1e-7.
	// That is with both joints below the flat parent; with joints anywhere it was 0.021 at a height of 1e-6.
	private const float Flattest = 1e-5f;

	public Vector3 XAxis, YAxis, ZAxis, Origin;

	public MeshInstance(in Matrix4x4 world)
	{
		XAxis = new(world.M11, world.M12, world.M13);
		YAxis = new(world.M21, world.M22, world.M23);
		ZAxis = new(world.M31, world.M32, world.M33);
		Origin = world.Translation;
	}

	/// <summary>As the shader finds it. One that is flat, with a scale of 0, has no inside to tell it by: mirrored too, it shows its back.</summary>
	public readonly bool IsMirrored => Vector3.Dot(Vector3.Cross(XAxis, YAxis), ZAxis) < 0;

	/// <summary>Where a point of the mesh is in the world. It rounds as the matrix does, so that what is as deep as something else stays so.</summary>
	public readonly Vector3 Transform(Vector3 point)
		=> Vector3.Transform(point, new Matrix4x4(XAxis.X, XAxis.Y, XAxis.Z, 0, YAxis.X, YAxis.Y, YAxis.Z, 0, ZAxis.X, ZAxis.Y, ZAxis.Z, 0, Origin.X, Origin.Y, Origin.Z, 1));

	/// <summary>The way back from the world, without the <see cref="Origin"/>. False when the axes lie in a plane, or nearly, or are no numbers.</summary>
	// Not Matrix4x4.Invert, which only refuses a determinant of 0: one that rounding left gives an inverse of any numbers, and that of small or large axes is none that a float holds.
	public readonly bool TryInvertAxes(out Matrix4x4 inverse)
	{
		static float Largest(Vector3 axis) => MathF.Max(MathF.Abs(axis.X), MathF.Max(MathF.Abs(axis.Y), MathF.Abs(axis.Z)));
		var (sizeX, sizeY, sizeZ) = (Largest(XAxis), Largest(YAxis), Largest(ZAxis));
		Vector3 x = XAxis / sizeX, y = YAxis / sizeY, z = ZAxis / sizeZ;
		var volume = Vector3.Dot(Vector3.Cross(x, y), z);
		Vector3 toX = Vector3.Cross(y, z) / volume / sizeX, toY = Vector3.Cross(z, x) / volume / sizeY, toZ = Vector3.Cross(x, y) / volume / sizeZ;
		inverse = new(toX.X, toY.X, toZ.X, 0, toX.Y, toY.Y, toZ.Y, 0, toX.Z, toY.Z, toZ.Z, 0, 0, 0, 0, 1);
		return MathF.Abs(volume) > Flattest;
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
		return new() { Alpha = (AlphaKind)alpha.Kind, Threshold = alpha.Threshold, Lines = typeof(T) == typeof(Wireframe2dMaterial) };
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
	private readonly GpuBuffer<MeshInstance> _instances = new("meshes", BufferUsage.Vertex);
	private List<ExtractedMesh<T>> _extracted = [];

	public MaterialDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader)
	{
		_device = render.Device;
		_meshes = render.App.GetResource<GpuMeshes>();
		_materials = new(render.App, fragmentShader, [], MeshVertex.Buffer, MeshInstance.Buffer);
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
		var blend = material.Traits.Alpha == AlphaKind.Blend ? BlendMode.BlendStraightWithDepth : BlendMode.Opaque;
		if (_instances.Buffer.IsNull || !_materials.TryGetPipeline(
			new(_vertexShader, _fragmentShader, material.Variant.Defines[(int)material.Traits.Alpha], material.Variant.Layout, pass.Format, pass.Samples, blend,
				DepthBias: material.Traits.Lines ? 1 : 0, Lines: material.Traits.Lines), out var pipeline))
			return;

		pass.State.SetPipeline(pipeline);
		_materials.Set(pass.State, material);
		_meshes.Draw(pass.State, _meshes[(uint)batch[0].Group], _instances.Buffer, batch.Length, batch[0].Instance);
	}

	public void Dispose()
	{
		_instances.Dispose();
		_materials.Dispose();
	}
}
