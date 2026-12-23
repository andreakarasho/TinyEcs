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
	/// <summary>Whether some camera sees it, and whether it casts shadows and gets them.</summary>
	public bool Seen, Casts, Receives;
}

/// <summary>Resource of the render app: every 3D mesh with a material of one type that some camera sees, and while a light casts shadows those too that cast one.</summary>
internal sealed class ExtractedMeshes3d<T> where T : struct, IMaterial<T>
{
	public readonly List<ExtractedMesh3d<T>> Meshes = [];
	/// <summary>Where each of them was in the last frame; empty unless <see cref="Prepasses.IsWanted"/>.</summary>
	public readonly List<Matrix4x4> Previous = [];

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	public void Extract(
		Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb, RenderLayers, PreviousTransform>,
			Filter<Without<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>, Optional<PreviousTransform>>> culled,
		Query<View<Mesh3d, MeshMaterial3d<T>, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb, RenderLayers, PreviousTransform>,
			Filter<With<NoFrustumCulling>, Optional<Aabb>, Optional<RenderLayers>, Optional<PreviousTransform>>> unculled,
		Query<Empty, With<NotShadowCaster>> notCasters, Query<Empty, With<NotShadowReceiver>> notReceivers, bool hasShadows, Prepasses prepasses)
	{
		Meshes.Clear();
		Previous.Clear();
		// Few have them, most often none: then no entity is looked up.
		var (hasNotCasters, hasNotReceivers) = (hasShadows && notCasters.Count() > 0, hasShadows && notReceivers.Count() > 0);
		foreach (var (entity, mesh, material, global, shown, seen, box, layers, previous) in culled)
			Add(entity.Ref, mesh.Ref, material.Ref, global.Ref, shown.Ref.Value, seen.Ref.Value, box, box.IsValid(), layers, previous);
		foreach (var (entity, mesh, material, global, shown, seen, box, layers, previous) in unculled)
			Add(entity.Ref, mesh.Ref, material.Ref, global.Ref, shown.Ref.Value, seen.Ref.Value, box, false, layers, previous);

		void Add(ulong entity, in Mesh3d mesh, in MeshMaterial3d<T> material, in GlobalTransform global, bool shown, bool seen, PtrRO<Aabb> box, bool culled, PtrRO<RenderLayers> layers, PtrRO<PreviousTransform> previous)
		{
			var casts = hasShadows && shown && !(hasNotCasters && notCasters.Contains(entity));
			if (!seen && !casts)
				return;
			Meshes.Add(new()
			{
				Mesh = mesh.Mesh,
				Material = material.Material,
				World = global.Value,
				Box = box.IsValid() ? box.Ref : default,
				Culled = culled,
				Layers = layers.IsValid() ? layers.Ref : new(),
				Seen = seen,
				Casts = casts,
				Receives = !(hasNotReceivers && notReceivers.Contains(entity)),
			});
			if (prepasses.IsWanted)
				Previous.Add(prepasses.Before(previous, global.Value));
		}
	}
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
internal sealed class Mesh3dDrawer<T> : IPrepassDrawer, IDisposable where T : struct, IMaterial<T>
{
	// In PhaseItem.Group, between the material and the mesh: no mesh has an index as high.
	private const uint Mirrored = 1u << 31, Unshadowed = 1u << 30;

	// MeshInstance.Buffer again, for the previous_ ones of VertexInput.
	private static readonly VertexBuffer s_before = MeshInstance.Buffer with { Attributes = [.. MeshInstance.Buffer.Attributes.Select((attribute, i) => attribute with { Location = 9 + i })] };

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuMeshes _meshes;
	private readonly LightUniforms _lights;
	private readonly ShadowMaps _shadows;
	private readonly Prepasses _prepasses;
	private readonly GpuMaterials<T, Kind3d<T>> _materials;
	private readonly Handle<Shader> _vertexShader, _fragmentShader, _prepassFragmentShader, _wholePrepassShader;
	// Of the prepass; of those with NotShadowReceiver; of those that the prepass left out; and of those that are both.
	private readonly int[] _prepass, _unshadowed, _unoccluded, _unshadowedUnoccluded;
	private readonly int _drawer;
	private readonly GpuBuffer<MeshInstance> _instances = new("3D meshes", BufferUsage.Vertex);
	// Where they were in the last frame, at the same places: the views of cameras come first, so it ends with those.
	private readonly GpuBuffer<MeshInstance> _before = new("3D meshes before", BufferUsage.Vertex);
	private ExtractedMeshes3d<T> _extracted = new();
	private int _cameras, _prepassLayout = -1;
	// Meshes without tangents that were reported.
	private readonly HashSet<Handle<Mesh>> _bare = [];
	private bool _reportedPrepassShader;

	/// <param name="render">The render app.</param>
	/// <param name="vertexShader">default for the built-in one.</param>
	/// <param name="fragmentShader">Gives each pixel.</param>
	/// <param name="prepassFragmentShader">Leaves out what casts no shadow of a material that is not opaque, and gives the normals of the prepass; default for nothing.</param>
	public Mesh3dDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader, Handle<Shader> prepassFragmentShader)
	{
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_meshes = render.App.GetResource<GpuMeshes>();
		_lights = render.App.GetResource<LightUniforms>();
		_shadows = render.App.GetResource<ShadowMaps>();
		_prepasses = render.App.GetResource<Prepasses>();
		_materials = new(render.App, fragmentShader, [_lights.Layout], MeshVertex.Buffer, MeshInstance.Buffer, MeshSurface.Buffer);
		var shaders = render.App.GetResource<Mesh3dShaders>();
		_vertexShader = vertexShader == default ? shaders.Vertex : vertexShader;
		(_fragmentShader, _prepassFragmentShader, _wholePrepassShader) = (fragmentShader, prepassFragmentShader, shaders.Prepass);
		(_prepass, _unshadowed) = (_materials.AddDefines("PREPASS"), _materials.AddDefines("NOT_SHADOW_RECEIVER"));
		(_unoccluded, _unshadowedUnoccluded) = (_materials.AddDefines("NO_OCCLUSION"), _materials.AddDefines("NOT_SHADOW_RECEIVER", "NO_OCCLUSION"));
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	public void Queue(ExtractedAssets<T> materials, ExtractedMeshes3d<T> meshes, List<ExtractedView> views, List<ExtraView> extra, RenderPhases phases)
	{
		_materials.Prepare(materials);

		(_extracted, _cameras) = (meshes, views.Count);
		_instances.Clear();
		_before.Clear();
		var all = CollectionsMarshal.AsSpan(meshes.Meshes);
		var cameras = CollectionsMarshal.AsSpan(views);
		// There are none when the GPU refused the uniforms.
		var shadows = extra.Count == 0 ? [] : CollectionsMarshal.AsSpan(_shadows.Views);
		for (var i = 0; i < all.Length; i++)
		{
			ref readonly var mesh = ref all[i];
			if (!_materials.TryGet(mesh.Material, out var material) || !_meshes.Contains(mesh.Mesh))
				continue;
			if (mesh.Seen && material.Traits.NeedsTangents && !_meshes[mesh.Mesh.Index].HasTangents && _bare.Add(mesh.Mesh))
				_device.Errors.Add(GpuMeshes.NameOf(mesh.Mesh), "It has no tangents, so the normal map of its material is left out. Mesh.GenerateTangents makes them.");

			PhaseItem item = new()
			{
				Drawer = _drawer,
				Instance = i,
			};
			var group = (ulong)mesh.Material.Index << 32 | mesh.Mesh.Index;
			var mirrored = IsMirrored(mesh.World);
			var center = Vector3.Transform(mesh.Box.Center, mesh.World);
			for (var view = 0; view < cameras.Length && mesh.Seen; view++)
			{
				ref readonly var camera = ref cameras[view];
				if (!camera.Is3d || !camera.Layers.Intersects(mesh.Layers) || mesh.Culled && !camera.Frustum.Intersects(mesh.Box, mesh.World))
					continue;
				// Mirrored twice is not mirrored.
				item.Group = group | (mirrored != camera.Mirrored ? Mirrored : 0) | (mesh.Receives ? 0 : Unshadowed);
				item.Z = Vector3.Transform(center, camera.ViewFromWorld).Z + material.Traits.DepthBias;
				material.Traits.PhaseOf(phases[view]).Add(item);
			}
			for (var map = 0; map < shadows.Length && mesh.Casts; map++)
			{
				ref readonly var shadow = ref shadows[map];
				// Beyond the reach of a point light: in none of its maps.
				if (shadow.IsOfCube && shadow.Layer % ShadowMaps.Sides == 0 && mesh.Culled && !mesh.Box.IsWithin(mesh.World, shadow.Position, shadow.Range))
				{
					map += ShadowMaps.Sides - 1;
					continue;
				}
				if (!shadow.Layers.Intersects(mesh.Layers) || mesh.Culled && !shadow.Frustum.Intersects(mesh.Box, mesh.World))
					continue;
				item.Group = group | (mirrored != shadow.Mirrored ? Mirrored : 0);
				var phase = phases[cameras.Length + map];
				(material.Traits.Alpha == AlphaKind.Opaque ? phase.Opaque : phase.AlphaMask).Add(item);
			}
		}
	}

	public void Prepare(int view, Span<PhaseItem> run)
	{
		var meshes = CollectionsMarshal.AsSpan(_extracted.Meshes);
		var previous = view < _cameras ? CollectionsMarshal.AsSpan(_extracted.Previous) : [];
		foreach (ref var item in run)
		{
			if (previous.Length > 0)
				_before.Add(new(previous[item.Instance]));
			item.Instance = _instances.Add(new(meshes[item.Instance].World));
		}
	}

	public void Upload()
	{
		_instances.Upload(_device);
		if (_prepasses.IsWanted)
			_before.Upload(_device);
		else
			_before.Dispose();
	}

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> batch)
	{
		var group = batch[0].Group;
		var material = _materials[(uint)(group >> 32)];
		var mirrored = (group & Mirrored) != 0;
		if (_instances.Buffer.IsNull)
			return;
		var isUnshadowed = (group & Unshadowed) != 0;
		PipelineId pipeline;
		// With the depth of what the main pass then does not draw, there would be a hole in all that is behind it.
		var isReady = pass.IsPrepass ? TryGetPrepass(material, mirrored, pass.Samples, out pipeline) && _lights.CanBind(view)
				&& _materials.TryGetPipeline(LitKey(material, mirrored, isUnshadowed, view, _prepasses[view].Format, pass.Samples), out _)
			: pass.IsDepthOnly ? TryGetShadow(material, mirrored, pass, out pipeline)
			: _materials.TryGetPipeline(LitKey(material, mirrored, isUnshadowed, view, pass.Format, pass.Samples), out pipeline) && _lights.TryBind(pass.State, view);
		if (!isReady)
			return;

		var mesh = _meshes[(uint)group & ~(Mirrored | Unshadowed)];
		pass.State.SetPipeline(pipeline);
		_materials.Set(pass.State, material);
		pass.State.SetVertexBuffer(2, mesh.Surfaces);
		if (pass.IsPrepass)
		{
			pass.State.SetVertexBuffer(3, _before.Buffer);
			_prepasses.Bind(pass.State, 3, view);
		}
		mesh.Draw(pass.State, _instances.Buffer, batch.Length, batch[0].Instance);
	}

	private PipelineKey LitKey(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, bool isUnshadowed, int view, TextureFormat format, int samples)
	{
		var traits = material.Traits;
		var hasDepth = traits.Alpha is AlphaKind.Opaque or AlphaKind.Mask;
		// Where the prepass has something else, the occlusion is of that.
		var isLeftOut = hasDepth && _prepasses[view].Occlusion is not null && !TryGetPrepass(material, mirrored, samples, out _);
		var defines = (isUnshadowed, isLeftOut) switch
		{
			(false, false) => _materials.DefinesOf(material),
			(true, false) => _unshadowed[(int)traits.Alpha],
			(false, true) => _unoccluded[(int)traits.Alpha],
			_ => _unshadowedUnoccluded[(int)traits.Alpha],
		};
		// apply_alpha_mode multiplies by alpha, whatever the mode.
		return new(_vertexShader, _fragmentShader, defines, _materials.Layout,
			format, samples, hasDepth ? BlendMode.Opaque : BlendMode.BlendWithDepth, traits.Cull, mirrored, (int)traits.DepthBias);
	}

	private bool TryGetShadow(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, in RenderPass pass, out PipelineId pipeline)
	{
		var traits = material.Traits;
		// An opaque one has nothing to leave out of its shadow.
		return _materials.TryGetPipeline(new(_vertexShader, traits.Alpha == AlphaKind.Opaque ? default : _prepassFragmentShader, _materials.DefinesOf(material), _materials.DepthLayout,
			pass.Format, pass.Samples, BlendMode.DepthOnly, traits.Cull, mirrored, ClampsDepth: pass.ClampsDepth), out pipeline);
	}

	// False for what the prepass leaves out. It is drawn as ever after it.
	private bool TryGetPrepass(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, int samples, out PipelineId pipeline)
	{
		pipeline = default;
		// Refused by the GPU.
		if (_before.Buffer.IsNull)
			return false;
		var traits = material.Traits;
		var (shader, defines) = (_prepassFragmentShader, _prepass[(int)traits.Alpha]);
		if (shader == default || !_pipelines.ReturnsSomething(shader, defines))
		{
			if (traits.Alpha != AlphaKind.Opaque)
			{
				// With its holes filled, what is behind them would never be drawn.
				if (shader != default && !_reportedPrepassShader)
				{
					_reportedPrepassShader = true;
					_device.Errors.Add(_pipelines.Name(shader), $"It returns nothing, so what has a {typeof(T).Name} with holes is left out of the prepass, and ambient occlusion and motion are of what is behind it. "
						+ "Let its fragment function return a tinyecs_PrepassOutput, with this as its last line: return tinyecs_prepass_output(in, in.world_normal);");
				}
				return false;
			}
			shader = _wholePrepassShader;
		}
		if (_prepassLayout < 0)
			_prepassLayout = _materials.AddLayout([_prepasses.Layout], [MeshVertex.Buffer, MeshInstance.Buffer, MeshSurface.Buffer, s_before]);
		// In all that settles the depth as the pipeline of the main pass.
		return _materials.TryGetPipeline(new(_vertexShader, shader, defines, _prepassLayout, Prepasses.NormalFormat, samples, BlendMode.Opaque, traits.Cull, mirrored, (int)traits.DepthBias,
			Second: Prepasses.MotionFormat), out pipeline, "Its pipeline for the prepass could not be made: what has this material is left out of that, and drawn all the same.");
	}

	public void Dispose()
	{
		_instances.Dispose();
		_before.Dispose();
		_materials.Dispose();
	}

	// As the shader finds it. One that is flat, with a scale of 0, has no inside to tell it by: mirrored too, it shows its back.
	private static bool IsMirrored(in Matrix4x4 world)
	{
		var instance = new MeshInstance(world);
		return Vector3.Dot(Vector3.Cross(instance.XAxis, instance.YAxis), instance.ZAxis) < 0;
	}
}
