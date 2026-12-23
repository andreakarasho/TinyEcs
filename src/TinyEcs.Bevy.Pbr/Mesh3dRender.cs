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

/// <summary>
/// Resource of the render app: every 3D mesh with a material of one type that some camera sees, and while a light casts shadows those too that cast one.
/// They are in as many lists as threads shared the work; one after another, these are in the order of the queries.
/// </summary>
internal sealed class ExtractedMeshes3d<T> where T : struct, IMaterial<T>
{
	private readonly List<(List<ExtractedMesh3d<T>> Meshes, List<Matrix4x4> Previous)> _parts = [];
	private readonly QueryRows _rows = new();
	private readonly Action<int, int> _extract;
	private bool _hasShadows;
	private Prepasses _prepasses = null!;

	public ExtractedMeshes3d() => _extract = ExtractPart;

	/// <summary>Of this frame.</summary>
	public int Parts { get; private set; }

	public List<ExtractedMesh3d<T>> MeshesOf(int part) => _parts[part].Meshes;

	/// <summary>Where each of them was in the last frame; empty unless <see cref="Prepasses.IsWanted"/>.</summary>
	public List<Matrix4x4> PreviousOf(int part) => _parts[part].Previous;

	/// <summary>In all parts.</summary>
	public int Count { get; private set; }

	/// <summary>The same for <see cref="PreviousOf"/>.</summary>
	public int PreviousCount { get; private set; }

	// Two queries, as a query has no column for a tag; an entity is in one of them.
	public void Extract(App app, TinyEcs.Query culled, TinyEcs.Query unculled, bool hasShadows, Prepasses prepasses)
	{
		(_hasShadows, _prepasses) = (hasShadows, prepasses);
		Parts = app.PartsFor(_rows.Match(culled, unculled));
		while (_parts.Count < Parts)
			_parts.Add(([], []));
		app.RunParts(_extract, Parts);
		(Count, PreviousCount) = (0, 0);
		for (var part = 0; part < Parts; part++)
		{
			Count += MeshesOf(part).Count;
			PreviousCount += PreviousOf(part).Count;
		}
	}

	private void ExtractPart(int part, int parts)
	{
		// Written through spans, with the count in a local: List.Add writes to the list itself, and those of two parts may share a
		// cache line. That took up to three times as long, in some runs of an app and not in others.
		var (meshList, beforeList) = _parts[part];
		var room = _rows.CountOf(part, parts);
		CollectionsMarshal.SetCount(meshList, room);
		CollectionsMarshal.SetCount(beforeList, _prepasses.IsWanted ? room : 0);
		var extracted = CollectionsMarshal.AsSpan(meshList);
		var before = CollectionsMarshal.AsSpan(beforeList);
		var found = 0;
		foreach (var (archetype, first, count) in _rows.Of(part, parts))
		{
			var meshes = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			var materials = QueryRows.Column<MeshMaterial3d<T>>(archetype).Slice(first, count);
			var worlds = QueryRows.Column<GlobalTransform>(archetype).Slice(first, count);
			var shown = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
			var seen = QueryRows.Column<ViewVisibility>(archetype).Slice(first, count);
			OptionalColumn<Aabb> boxes = new(archetype, first);
			OptionalColumn<RenderLayers> layers = new(archetype, first);
			var previous = QueryRows.Column<PreviousTransform>(archetype).Slice(first, count);
			var isCulled = Without<NoFrustumCulling>.Matches(archetype);
			var canCast = _hasShadows && Without<NotShadowCaster>.Matches(archetype);
			var receives = !_hasShadows || Without<NotShadowReceiver>.Matches(archetype);
			for (var i = 0; i < meshes.Length; i++)
			{
				var casts = canCast && shown[i].Value;
				if (!seen[i].Value && !casts)
					continue;
				var box = boxes[i];
				var layer = layers[i];
				extracted[found] = new()
				{
					Mesh = meshes[i].Mesh,
					Material = materials[i].Material,
					World = worlds[i].Value,
					Box = box.IsValid() ? box.Ref : default,
					Culled = isCulled && box.IsValid(),
					Layers = layer.IsValid() ? layer.Ref : new(),
					Seen = seen[i].Value,
					Casts = casts,
					Receives = receives,
				};
				if (!before.IsEmpty)
					before[found] = _prepasses.Before(previous[i], worlds[i].Value);
				found++;
			}
		}
		CollectionsMarshal.SetCount(meshList, found);
		CollectionsMarshal.SetCount(beforeList, before.IsEmpty ? 0 : found);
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

	/// <summary>What one thread at a time finds.</summary>
	private sealed class Part
	{
		/// <summary>The mesh of each call of <see cref="MeshGroups.Add"/>.</summary>
		public readonly List<int> Grouped = [];
		public readonly List<(int View, PhaseItem Item, MeshInstance Instance)> Blended = [];
		/// <summary>Meshes without the tangents that their materials need.</summary>
		public readonly List<Handle<Mesh>> Bare = [];
	}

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
	private readonly App _game;
	// What is grouped comes first, in the order of _groups, then what blends.
	private readonly GpuBuffer<MeshInstance> _instances = new("3D meshes", BufferUsage.Vertex);
	// Where those of cameras that are grouped were in the last frame, at the same places: the views of cameras come first.
	private readonly GpuBuffer<MeshInstance> _before = new("3D meshes before", BufferUsage.Vertex);
	private readonly MeshGroups _groups = new();
	private readonly List<Part> _parts = [];
	private readonly List<MeshInstance> _blended = [];
	private readonly Action<int, int> _cull, _write;
	private ExtractedMeshes3d<T> _extracted = new();
	private List<ExtractedView> _views = [];
	private bool _hasMaps;
	private int _prepassLayout = -1;
	// Meshes without tangents that were reported.
	private readonly HashSet<Handle<Mesh>> _bare = [];
	private bool _reportedPrepassShader;

	/// <param name="render">The render app.</param>
	/// <param name="vertexShader">default for the built-in one.</param>
	/// <param name="fragmentShader">Gives each pixel.</param>
	/// <param name="prepassFragmentShader">Leaves out what casts no shadow of a material that is not opaque, and gives the normals of the prepass; default for nothing.</param>
	public Mesh3dDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader, Handle<Shader> prepassFragmentShader)
	{
		(_game, _cull, _write) = (render.Game, Cull, Write);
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

		(_extracted, _views) = (meshes, views);
		// There are none when the GPU refused the uniforms.
		_hasMaps = extra.Count > 0;
		_instances.Clear();
		_before.Clear();
		_blended.Clear();
		while (_parts.Count < meshes.Parts)
			_parts.Add(new());
		var all = views.Count + (_hasMaps ? _shadows.Views.Count : 0);
		_groups.Begin(all, meshes.Parts);
		_game.RunParts(_cull, meshes.Parts);
		_groups.Settle();

		var inCameras = 0;
		for (var view = 0; view < all; view++)
		{
			var groups = _groups.Of(view);
			for (var i = 0; i < groups.Length; i++)
			{
				var isOpaque = _materials[(uint)(groups[i].Group >> 32)].Traits.Alpha == AlphaKind.Opaque;
				(isOpaque ? phases[view].Opaque : phases[view].AlphaMask).Add(new() { Drawer = _drawer, Group = groups[i].Group, Instance = i });
				if (view < views.Count)
					inCameras += groups[i].Count;
			}
		}
		for (var i = 0; i < meshes.Parts; i++)
		{
			foreach (var mesh in _parts[i].Bare)
			{
				if (_bare.Add(mesh))
					_device.Errors.Add(GpuMeshes.NameOf(mesh), "It has no tangents, so the normal map of its material is left out. Mesh.GenerateTangents makes them.");
			}
			foreach (var (view, item, instance) in _parts[i].Blended)
			{
				phases[view].Transparent.Add(item with { Instance = _blended.Count });
				_blended.Add(instance);
			}
		}

		if (_groups.Total == 0)
			return;
		_instances.AddRange(_groups.Total);
		if (meshes.PreviousCount > 0)
			_before.AddRange(inCameras);
		_game.RunParts(_write, meshes.Parts);
	}

	// Finds what each view shows of the meshes of one part.
	private void Cull(int index, int parts)
	{
		var part = _parts[index];
		part.Grouped.Clear();
		part.Blended.Clear();
		part.Bare.Clear();
		var all = CollectionsMarshal.AsSpan(_extracted.MeshesOf(index));
		var cameras = CollectionsMarshal.AsSpan(_views);
		var shadows = _hasMaps ? CollectionsMarshal.AsSpan(_shadows.Views) : [];
		for (var i = 0; i < all.Length; i++)
		{
			ref readonly var mesh = ref all[i];
			if (!_materials.TryGet(mesh.Material, out var material) || !_meshes.Contains(mesh.Mesh))
				continue;
			if (mesh.Seen && material.Traits.NeedsTangents && !_meshes[mesh.Mesh.Index].HasTangents && !_bare.Contains(mesh.Mesh))
				part.Bare.Add(mesh.Mesh);

			var group = (ulong)mesh.Material.Index << 32 | mesh.Mesh.Index;
			var mirrored = IsMirrored(mesh.World);
			for (var view = 0; view < cameras.Length && mesh.Seen; view++)
			{
				ref readonly var camera = ref cameras[view];
				if (!camera.Is3d || !camera.Layers.Intersects(mesh.Layers) || mesh.Culled && !camera.Frustum.Intersects(mesh.Box, mesh.World))
					continue;
				// Mirrored twice is not mirrored.
				var inView = group | (mirrored != camera.Mirrored ? Mirrored : 0) | (mesh.Receives ? 0 : Unshadowed);
				if (Blends(view, material))
				{
					var z = Vector3.Transform(Vector3.Transform(mesh.Box.Center, mesh.World), camera.ViewFromWorld).Z + material.Traits.DepthBias;
					part.Blended.Add((view, new() { Z = z, Drawer = _drawer, Group = inView }, new(mesh.World)));
					continue;
				}
				_groups.Add(index, view, inView);
				part.Grouped.Add(i);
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
				_groups.Add(index, cameras.Length + map, group | (mirrored != shadow.Mirrored ? Mirrored : 0));
				part.Grouped.Add(i);
			}
		}
	}

	// Puts the meshes that Cull counted where they belong.
	private void Write(int index, int parts)
	{
		var meshes = CollectionsMarshal.AsSpan(_extracted.MeshesOf(index));
		var previous = CollectionsMarshal.AsSpan(_extracted.PreviousOf(index));
		var instances = _instances.Items;
		var before = _before.Items;
		foreach (var i in _parts[index].Grouped)
		{
			var place = _groups.Place(index);
			instances[place] = new(meshes[i].World);
			if (place < before.Length)
				before[place] = new(previous[i]);
		}
	}

	// Whether each is an item of its own, sorted by depth. Its shadow is not.
	private bool Blends(int view, GpuMaterials<T, Kind3d<T>>.Material material) => view < _views.Count && material.Traits.Alpha is not (AlphaKind.Opaque or AlphaKind.Mask);

	public void Prepare(int view, Span<PhaseItem> run)
	{
		// The items of a phase are all of one kind. A group has its instances already.
		if (!Blends(view, _materials[(uint)(run[0].Group >> 32)]))
			return;
		foreach (ref var item in run)
			item.Instance = _instances.Add(_blended[item.Instance]);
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
		pass.State.SetVertexBuffer(2, _meshes.Vertices[mesh.Vertices.Buffer, 1]);
		if (pass.IsPrepass)
		{
			pass.State.SetVertexBuffer(3, _before.Buffer);
			_prepasses.Bind(pass.State, 3, view);
		}
		var (first, count) = (batch[0].Instance, batch.Length);
		if (!Blends(view, material))
			(_, first, count) = _groups.Of(view)[first];
		_meshes.Draw(pass.State, mesh, _instances.Buffer, count, first);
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
