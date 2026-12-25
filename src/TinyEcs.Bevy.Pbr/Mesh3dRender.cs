using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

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
		return new() { Alpha = alpha.Kind, Threshold = alpha.Threshold, Cull = box.CullMode, DepthBias = box.DepthBias, NeedsTangents = box.NeedsTangents, Features = box.Features, Refracts = box.Refracts, Lines = typeof(T) == typeof(WireframeMaterial) };
	}

	public static void Bind(in T material, ref BindGroupBuilder builder) => material.Bind(ref builder);

	public static string[] DefinesOf(uint features) => T.DefinesOf(features);
}

/// <summary>
/// Draws the 3D meshes with a material of one type: each group of its <see cref="MeshList{T}"/> in one draw, and what blends sorted by depth. What each view sees of the groups the GPU finds, or
/// the CPU when it cannot: the same in the same order.
/// </summary>
/// <remarks>
/// There is one for each <see cref="MeshKind"/>. They share the materials. That of bent ones gives its shaders
/// the define <c>SKINNED</c>, in <c>@group(1)</c> the <see cref="SkinMatrices"/> and the <see cref="MorphLists"/>, and in each pass, not only in the prepass,
/// a fourth vertex buffer, with the <see cref="SkinPlace"/> of each instance, and a fifth with the joints of each vertex and its number. That of those with a <see cref="Lightmap"/> gives the define
/// <c>LIGHTMAP</c>, and where they are lit the image in <c>@group(1)</c>, a fourth vertex buffer with the <see cref="LightmapPlace"/>, and a fifth with the second UVs.
/// What a <see cref="VisibilityRange"/> lets appear or go little by little has the define <c>VISIBILITY_RANGE_DITHER</c>, but for shadow maps, and that range in one more vertex buffer, the last: the same for all.
/// </remarks>
internal sealed class Mesh3dDrawer<T> : IPrepassDrawer, IDisposable where T : struct, IMaterial<T>
{
	// MeshInstance.Buffer again, for the previous_ ones of VertexInput.
	private static readonly VertexBuffer s_before = MeshInstance.Buffer with { Attributes = [.. MeshInstance.Buffer.Attributes.Select((attribute, i) => attribute with { Location = 9 + i })] };

	/// <summary>Those that a material is drawn with, but for what is of its own kind.</summary>
	public static readonly VertexBuffer[] Buffers = [MeshVertex.Buffer, MeshInstance.Buffer, MeshSurface.Buffer];

	// MeshTable.Before of a list of bent meshes, and what bends each vertex.
	private static readonly VertexBuffer[] s_bent =
	[
		.. Buffers,
		MeshInstance.Buffer with { Attributes = [new(VertexFormat.Uint32, 0, 9), new(VertexFormat.Uint32, sizeof(uint), 10), new(VertexFormat.Uint32, 2 * sizeof(uint), 13)] },
		MeshJoints.Buffer,
	];

	private static readonly VertexBuffer[] s_lightmapped = [.. Buffers, LightmapPlace.Buffer, LightmapPlace.Uvs];

	// One of MeshTable.Ranges: from each instance to the next it goes on by nothing.
	private static readonly VertexBuffer s_range = new(0, true, [new(VertexFormat.Float32x4, 0, 15)]);

	private readonly RenderDevice _device;
	private readonly PipelineCache _pipelines;
	private readonly GpuMeshes _meshes;
	private readonly LightUniforms _lights;
	private readonly ShadowMaps _shadows;
	private readonly Prepasses _prepasses;
	private readonly GpuMaterials<T, Kind3d<T>> _materials;
	private readonly Handle<Shader> _vertexShader, _fragmentShader, _prepassFragmentShader, _wholePrepassShader;
	// Of bent meshes; null for the others.
	private readonly SkinMatrices? _skins;
	private readonly MorphLists _faces;
	// Of those with a lightmap; null for the others.
	private readonly LightmapGroups? _lightmaps;
	// Of what is as it is, and of what fades by its range.
	private readonly List<Variant?> _variants = [], _fading = [];
	private readonly int _drawer;
	private readonly App _game;
	private readonly GpuBuffer<MeshInstance> _instances = new("3D meshes", BufferUsage.Vertex);
	// Where those that cameras see were in the last frame, at the same places: the views of cameras come first. Of bent ones the numbers of their skins, for all views, and of those with a lightmap where it is.
	private readonly GpuBuffer<MeshInstance> _before = new("3D meshes before", BufferUsage.Vertex);
	// Of what blends, as it is sorted.
	private readonly GpuBuffer<MeshInstance> _blended = new("3D meshes blended", BufferUsage.Vertex);
	// The numbers of their skins, when they are bent, or where their lightmaps are.
	private readonly GpuBuffer<MeshInstance> _blendedNumbers;
	// MeshTable.Ranges, while something fades.
	private readonly GpuBuffer<Vector4> _ranges = new("3D mesh ranges", BufferUsage.Vertex);
	private int _rangesOf;
	private readonly CpuCulling _culling = new();
	private readonly GpuCulling _gpuCulling;
	private readonly CullBuffers _culledOnGpu;
	// What is found once more for cameras with OcclusionCulling, and by view of a camera the index there, or -1.
	private readonly List<CullBuffers> _unhidden = [];
	private readonly List<int> _unhiddenOf = [];
	// Those of the list as the GPU takes them, and what they were made from.
	private readonly List<CullGroup> _groups = [];
	private (int Remakes, uint DrawVersion) _groupsOf;
	// The 3D cameras and the shadow maps that something of the list is for, and for each view of the frame its number there, or -1.
	private readonly List<CullView> _culled = [];
	private readonly List<int> _numbers = [];
	// The first of them, which get what is in _before too.
	private int _withBefore;
	// By view of a camera, for what blends.
	private readonly List<CullView> _eyes = [];
	// As _culled and _eyes, for what has a range: where the distance to it is taken from.
	private readonly List<Vector4> _culledFrom = [], _eyesFrom = [];
	private readonly ShadowEye _shadowEye;
	// What one thread at a time finds of what blends.
	private readonly List<List<(int View, bool Refracts, PhaseItem Item)>> _parts = [];
	private readonly Action<int, int> _cullBlended;
	private MeshList<T> _list;
	private List<ExtractedView> _views = [];
	private bool _reportedPrepassShader;

	/// <summary>What this adds to a <see cref="MaterialVariant"/>.</summary>
	/// <param name="Lit">The defines, by <see cref="AlphaKind"/>, for the colours: as they are, of those with <see cref="NotShadowReceiver"/>, of those that the prepass left out, and of those that are both.</param>
	/// <param name="Prepass">Of the prepass.</param>
	/// <param name="LitLayout">For the colours.</param>
	/// <param name="DepthLayout">For shadow maps.</param>
	private sealed record Variant(int[][] Lit, int[] Prepass, int LitLayout, int DepthLayout)
	{
		/// <summary>Once there is a prepass.</summary>
		public int PrepassLayout = -1;
		/// <summary>As the others, with a lightmap, once there is one.</summary>
		public int[][] Lightmapped = [];
		public int LightmappedLayout = -1;
		/// <summary>The defines and the layout for the colours, with and without a lightmap, once there were such <see cref="LightParts"/>.</summary>
		public readonly Dictionary<(LightParts Parts, bool HasLightmap), (int[][] Defines, int Layout)> More = [];
	}

	/// <summary>Whether the GPU found in the last frame what its views see; else the CPU did.</summary>
	public bool IsOnGpu { get; private set; }

	/// <param name="render">The render app.</param>
	/// <param name="vertexShader">default for the built-in one.</param>
	/// <param name="fragmentShader">Gives each pixel.</param>
	/// <param name="prepassFragmentShader">Leaves out what casts no shadow of a material that is not opaque, and gives the normals of the prepass; default for nothing.</param>
	/// <param name="materials">With the <see cref="Buffers"/>. They stay the caller's.</param>
	/// <param name="list">What it draws.</param>
	/// <param name="skins">When these are the bent ones.</param>
	/// <param name="lightmaps">When these are the ones with a lightmap.</param>
	public Mesh3dDrawer(RenderApp render, Handle<Shader> vertexShader, Handle<Shader> fragmentShader, Handle<Shader> prepassFragmentShader, GpuMaterials<T, Kind3d<T>> materials, MeshList<T> list,
		SkinMatrices? skins = null, LightmapGroups? lightmaps = null)
	{
		(_game, _cullBlended) = (render.Game, CullBlended);
		_device = render.Device;
		_pipelines = render.App.GetResource<PipelineCache>();
		_meshes = render.App.GetResource<GpuMeshes>();
		_lights = render.App.GetResource<LightUniforms>();
		_shadows = render.App.GetResource<ShadowMaps>();
		_prepasses = render.App.GetResource<Prepasses>();
		(_materials, _list, _skins, _lightmaps, _faces) = (materials, list, skins, lightmaps, render.App.GetResource<MorphLists>());
		(_gpuCulling, _culledOnGpu, _shadowEye) = (render.App.GetResource<GpuCulling>(), new(_device), render.App.GetResource<ShadowEye>());
		_blendedNumbers = new(lightmaps is null ? "skins of 3D meshes blended" : "lightmaps of 3D meshes blended", BufferUsage.Vertex);
		var shaders = render.App.GetResource<Mesh3dShaders>();
		_vertexShader = vertexShader == default ? shaders.Vertex : vertexShader;
		(_fragmentShader, _prepassFragmentShader, _wholePrepassShader) = (fragmentShader, prepassFragmentShader, shaders.Prepass);
		_drawer = render.App.GetResource<RenderPhases>().AddDrawer(this);
	}

	// What has the material can be drawn. Of a material that has something in the list this is asked in each frame before its threads ask, so that they make no bind group.
	private bool IsReady(GpuMaterials<T, Kind3d<T>>.Material material) => _materials.IsReady(material) && (_skins is null || _materials.TryBindJoints(material));

	// Of a material that is ready.
	private Variant VariantOf(GpuMaterials<T, Kind3d<T>>.Material material, bool fades)
	{
		var (of, variants) = (material.Variant, fades ? _fading : _variants);
		while (variants.Count <= of.Number)
			variants.Add(null);
		if (variants[of.Number] is { } variant)
			return variant;
		string[] names = [.. fades ? ["VISIBILITY_RANGE_DITHER"] : (string[])[], .. _skins is null ? (string[])[] : ["SKINNED"], .. of.Names];
		return variants[of.Number] = new(LitDefines(_skins is null && !fades ? of.Defines : _materials.AddDefines(names), names), _materials.AddDefines(_lightmaps is null ? ["PREPASS", .. names] : ["PREPASS", "LIGHTMAP", .. names]),
			_skins is null && !material.Traits.Refracts && !fades ? of.Layout : _materials.AddLayout(of, [LayoutOfLights(material)], WithRange(_skins is null ? Buffers : s_bent, fades), JointLayout),
			_skins is null ? of.DepthLayout : _materials.AddLayout(of, [], s_bent, JointLayout));
	}

	private static VertexBuffer[] WithRange(VertexBuffer[] buffers, bool fades) => fades ? [.. buffers, s_range] : buffers;

	private BindGroupLayoutId JointLayout => _skins is null ? default : _materials.JointLayout;

	private BindGroupLayoutId LayoutOfLights(GpuMaterials<T, Kind3d<T>>.Material material) => material.Traits.Refracts ? _lights.LayoutWithBehind : _lights.Layout;

	private int[][] LitDefines(int[] usual, string[] names)
		=> [usual, _materials.AddDefines(["NOT_SHADOW_RECEIVER", .. names]), _materials.AddDefines(["NO_OCCLUSION", .. names]), _materials.AddDefines(["NOT_SHADOW_RECEIVER", "NO_OCCLUSION", .. names])];

	// Once there is a bind group with a lightmap.
	private void AddLightmapped(Variant variant, GpuMaterials<T, Kind3d<T>>.Material material, bool fades)
	{
		if (variant.LightmappedLayout >= 0)
			return;
		string[] names = [.. fades ? ["VISIBILITY_RANGE_DITHER"] : (string[])[], "LIGHTMAP", .. material.Variant.Names];
		variant.Lightmapped = LitDefines(_materials.AddDefines(names), names);
		variant.LightmappedLayout = _materials.AddLayout(material.Variant, [LayoutOfLights(material)], WithRange(s_lightmapped, fades), _lightmaps!.Layout);
	}

	private (int[][] Defines, int Layout) LitOf(Variant variant, GpuMaterials<T, Kind3d<T>>.Material material, bool hasLightmap, bool fades)
	{
		if (_lights.Parts != 0)
		{
			if (variant.More.TryGetValue((_lights.Parts, hasLightmap), out var more))
				return more;
			string[] names = [.. LightUniforms.DefinesOf(_lights.Parts), .. fades ? ["VISIBILITY_RANGE_DITHER"] : (string[])[], .. (string[])(_skins is not null ? ["SKINNED"] : hasLightmap ? ["LIGHTMAP"] : []), .. material.Variant.Names];
			more = (LitDefines(_materials.AddDefines(names), names), _materials.AddLayout(material.Variant, [_lights.LayoutOf(material.Traits.Refracts)],
				WithRange(_skins is not null ? s_bent : hasLightmap ? s_lightmapped : Buffers, fades), _skins is not null ? JointLayout : hasLightmap ? _lightmaps!.Layout : default));
			variant.More.Add((_lights.Parts, hasLightmap), more);
			return more;
		}
		if (hasLightmap)
			AddLightmapped(variant, material, fades);
		return hasLightmap ? (variant.Lightmapped, variant.LightmappedLayout) : (variant.Lit, variant.LitLayout);
	}

	// Whether each view gets numbers beside where a thing is, instead of where that was.
	private bool HasNumbers => _skins is not null || _lightmaps is not null;

	private bool HasBefore => HasNumbers || _prepasses.IsWanted;

	/// <summary>Once the materials of the frame are prepared.</summary>
	public void Queue(List<ExtractedView> views, List<ExtraView> extra, RenderPhases phases)
	{
		var list = _list;
		if (_skins is not null)
			// Each version only goes on, so another sum says that one did.
			_materials.UseJoints(new(_skins.Buffer, _faces.Differences, _faces.Buffer), _skins.Version + _faces.Version);
		list.Settle(_game, _materials, _meshes);

		_views = views;
		_instances.Clear();
		_before.Clear();
		_blended.Clear();
		_blendedNumbers.Clear();
		IsOnGpu = false;
		if (!HasBefore)
			_culledOnGpu.ReleaseBefore();
		// How many are ready, and how many of them are for cameras: what blends is for shadow maps alone.
		var (ready, solid) = (0, 0);
		_lightmaps?.Begin();
		foreach (ref readonly var batch in CollectionsMarshal.AsSpan(list.Batches))
		{
			if (!IsReady(_materials[batch.Material]))
				continue;
			if (batch.Lightmap != default)
				_lightmaps!.Use(batch.Lightmap, ThresholdOf(_materials[batch.Material]));
			ready++;
			if (!batch.Blends)
				solid++;
		}
		if (ready == 0)
		{
			Hide(false);
			return;
		}
		_culled.Clear();
		_numbers.Clear();
		_eyes.Clear();
		_culledFrom.Clear();
		_eyesFrom.Clear();
		var (has3d, prepasses, hides) = (false, 0, false);
		foreach (ref readonly var view in CollectionsMarshal.AsSpan(views))
		{
			has3d |= view.Is3d;
			if (_prepasses[_eyes.Count].Exists)
				prepasses++;
			_eyes.Add(view.Is3d ? CullView.Of(view) : default);
			_eyesFrom.Add(new(view.WorldPosition, 1));
			_numbers.Add(view.Is3d && solid > 0 ? _culled.Count : -1);
			if (_numbers[^1] < 0)
				continue;
			hides |= _prepasses[_eyes.Count - 1].Hides;
			_culled.Add(_eyes[^1]);
			_culledFrom.Add(_eyesFrom[^1]);
		}
		var cameras = _culled.Count;
		var shadowEye = _shadowEye.Of(views);
		// There are none when the GPU refused the uniforms.
		foreach (ref readonly var map in extra.Count > 0 ? CollectionsMarshal.AsSpan(_shadows.Views) : [])
		{
			_numbers.Add(_culled.Count);
			_culled.Add(CullView.Of(map));
			_culledFrom.Add(map.Camera >= 0 ? _eyesFrom[map.Camera] : shadowEye);
		}
		// Only the skins are needed in shadow maps too.
		_withBefore = _skins is not null ? _culled.Count : HasBefore ? cameras : 0;
		// A prepass draws all once more.
		var calls = (long)solid * (cameras + prepasses) + (long)ready * (_culled.Count - cameras);
		IsOnGpu = _gpuCulling.TryBegin(_culledOnGpu, list.Table, _culled.Count, _withBefore, calls, hides);
		Hide(hides);
		if (!IsOnGpu)
			_culling.Run(_game, list.Table, _culled, _withBefore, _instances, _before, _culledFrom);

		for (var i = 0; i < list.Batches.Count; i++)
		{
			var batch = list.Batches[i];
			var material = _materials[batch.Material];
			if (!IsReady(material))
				continue;
			PhaseItem item = new() { Drawer = _drawer, Group = list.Table.Groups[batch.FirstGroup].Key, Instance = i };
			for (var view = 0; view < _numbers.Count; view++)
			{
				if (IsSeen(view, batch))
					(material.Traits.Alpha == AlphaKind.Opaque ? phases[view].Opaque : phases[view].AlphaMask).Add(item);
			}
		}

		if (list.Blended.IsEmpty || !has3d)
			return;
		var parts = _game.PartsFor(list.Blended.Length);
		while (_parts.Count < parts)
			_parts.Add([]);
		_game.RunParts(_cullBlended, parts);
		for (var i = 0; i < parts; i++)
		{
			foreach (var (view, refracts, item) in _parts[i])
				(refracts ? phases[view].Transmissive : phases[view].Transparent).Add(item);
		}
	}

	/// <summary>In a frame that was drawn: what was found once more for a camera with <see cref="OcclusionCulling"/>; null when all that it sees is drawn.</summary>
	public CullBuffers? UnhiddenOf(int view) => view >= _unhiddenOf.Count || _unhiddenOf[view] < 0 ? null : _unhidden[_unhiddenOf[view]];

	private void Hide(bool hides)
	{
		_unhiddenOf.Clear();
		var count = 0;
		for (var view = 0; view < _views.Count; view++)
		{
			_unhiddenOf.Add(-1);
			if (!IsOnGpu || !hides || _numbers[view] < 0 || !_prepasses[view].Hides)
				continue;
			if (count == _unhidden.Count)
				_unhidden.Add(new(_device, _culledOnGpu));
			// Of the second, which the main pass draws, only the numbers beside.
			if (_gpuCulling.TryHide(_unhidden[count], _culledOnGpu, _list.Table, _numbers[view], view, HasNumbers ? 2 : 1, _views[view].Camera, _prepasses[view].Record.Pyramid!))
				_unhiddenOf[view] = count++;
		}
		ReleaseUnhidden(count);
	}

	private void ReleaseUnhidden(int first)
	{
		for (var i = first; i < _unhidden.Count; i++)
			_unhidden[i].Dispose();
	}

	// What is no mask has one that is not looked at.
	private static float ThresholdOf(GpuMaterials<T, Kind3d<T>>.Material material) => material.Traits.Alpha == AlphaKind.Mask ? material.Traits.Threshold : 0;

	private bool IsSeen(int view, in MeshBatch batch)
	{
		var number = _numbers[view];
		// What the GPU finds nobody knows here: a draw may be of nothing.
		if (IsOnGpu)
			return number >= 0 && !(batch.Blends && view < _views.Count);
		for (var group = batch.FirstGroup; number >= 0 && group < batch.FirstGroup + batch.Groups; group++)
		{
			if (_culling.Drawn(number, group).Count > 0)
				return true;
		}
		return false;
	}

	// Finds what each camera sees of a part of what blends.
	private void CullBlended(int index, int parts)
	{
		const int Lanes = 8;
		var found = _parts[index];
		found.Clear();
		var rows = _list.Blended;
		var table = _list.Table;
		var views = CollectionsMarshal.AsSpan(_views);
		var end = (int)((long)rows.Length * (index + 1) / parts);
		Span<MeshInstance> worlds = stackalloc MeshInstance[Lanes];
		Span<CullBounds> bounds = stackalloc CullBounds[Lanes];
		for (var first = (int)((long)rows.Length * index / parts); first < end; first += Lanes)
		{
			var count = Math.Min(Lanes, end - first);
			for (var i = 0; i < count; i++)
			{
				var place = _list[rows[first + i]].Place;
				(worlds[i], bounds[i]) = (table.Worlds[place], table.Bounds[place]);
				// Which no camera sees in the table.
				bounds[i].Group &= ~CullBounds.Blends;
			}
			var boxes = CullView.CullBoxes.Of(worlds[..count], bounds[..count]);
			for (var view = 0; view < views.Length; view++)
			{
				if (!views[view].Is3d)
					continue;
				for (var bits = _eyes[view].Sees(boxes); bits != 0; bits &= bits - 1)
				{
					var i = BitOperations.TrailingZeroCount(bits);
					ref readonly var row = ref _list[rows[first + i]];
					var group = bounds[i].Group & CullBounds.Number;
					if (table.Ranges.Count > 0 && !CullView.IsInRange(_eyesFrom[view], table.Ranges[(int)group], worlds[i], bounds[i]))
						continue;
					if (!_materials.TryGetAny(row.Material, out var material) || !IsReady(material))
						continue;
					found.Add((view, material.Traits.Refracts, new()
					{
						Z = Vector3.Transform(MiddleOf(row, worlds[i]), views[view].ViewFromWorld).Z + material.Traits.DepthBias,
						Drawer = _drawer,
						Group = (ulong)row.Material.Index << 32 | group,
						Instance = row.Place,
					}));
				}
			}
		}
	}

	private Vector3 MiddleOf(in MeshRow<T> row, in MeshInstance world)
	{
		// Of a bent one whose entity is nowhere, or in a plane: its box cannot say where its joints are.
		if (_skins is null || !row.Box.IsEverywhere)
			return world.Transform(row.Box.Center);
		var origin = _skins.OriginOf(_list.SkinOf(row.Place));
		// The order of the others may not depend on what is no number.
		return CullBounds.IsFinite(origin) ? origin : default;
	}

	// Whether each is an item of its own, sorted by depth. Its shadow is not.
	private bool Blends(int view, GpuMaterials<T, Kind3d<T>>.Material material) => view < _views.Count && material.Traits.IsSorted;

	public void Prepare(int view, Span<PhaseItem> run)
	{
		// The items of a phase are all of one kind. A batch has its instances already.
		if (!Blends(view, _materials[(uint)(run[0].Group >> 32)]))
			return;
		foreach (ref var item in run)
		{
			if (HasNumbers)
				_blendedNumbers.Add(_list.Table.Before[item.Instance]);
			item.Instance = _blended.Add(_list.Table.Worlds[item.Instance]);
		}
	}

	public void Upload()
	{
		_instances.Upload(_device);
		_blended.Upload(_device);
		_blendedNumbers.Upload(_device);
		UploadRanges();
		if (HasBefore)
			_before.Upload(_device);
		else
			_before.Dispose();
		if (IsOnGpu)
			UploadList();
	}

	// Of a table they stay the same.
	private void UploadRanges()
	{
		if (_rangesOf == _list.Remakes)
			return;
		_rangesOf = _list.Remakes;
		_ranges.Clear();
		foreach (var range in _list.Table.Ranges)
			_ranges.Add(range);
		if (_list.HasFading)
			_ranges.Upload(_device);
	}

	private void UploadList()
	{
		var table = _list.Table;
		if (_groupsOf != (_list.Remakes, _meshes.DrawVersion))
		{
			_groupsOf = (_list.Remakes, _meshes.DrawVersion);
			_groups.Clear();
			for (var i = 0; i < table.Groups.Count; i++)
			{
				var mesh = _meshes[_list.MeshOf(i)];
				_groups.Add(new() { First = table.Groups[i].First, Count = table.Groups[i].Count, Indices = mesh.IndexCount, FirstIndex = mesh.Indices.First, BaseVertex = mesh.Vertices.First });
			}
		}
		// The changes are given once: each is asked for only when it is written.
		_culledOnGpu.UploadWorlds(table, _list.TakeChanges(TableBuffer.Worlds));
		_culledOnGpu.UploadBounds(table, _list.TakeChanges(TableBuffer.Bounds));
		if (_withBefore > 0)
			_culledOnGpu.UploadBefore(table, _list.TakeChanges(TableBuffer.Before));
		_culledOnGpu.UploadViews(_culled, CollectionsMarshal.AsSpan(_groups));
		if (_culledOnGpu.HasRanges)
			_culledOnGpu.UploadRanges(CollectionsMarshal.AsSpan(table.Ranges), CollectionsMarshal.AsSpan(_culledFrom));
		foreach (var index in _unhiddenOf)
		{
			if (index >= 0)
				_unhidden[index].UploadHidden();
		}
	}

	private BufferId BufferOfBefore => IsOnGpu ? _culledOnGpu.Before : _before.Buffer;

	public void Draw(ref RenderPass pass, int view, ReadOnlySpan<PhaseItem> items)
	{
		var item = items[0];
		var material = _materials[(uint)(item.Group >> 32)];
		var blends = Blends(view, material);
		var (culled, number) = (_culledOnGpu, _numbers[view]);
		if (IsOnGpu && view < _views.Count && _unhiddenOf[view] is >= 0 and var unhidden)
		{
			// What the prepass draws first is in the others: the camera's own view of them.
			if (!pass.IsPrepass || _prepasses.IsLate)
				(culled, number) = (_unhidden[unhidden], pass.IsPrepass ? 0 : 1);
		}
		else if (_prepasses.IsLate)
			return;
		var instances = blends ? _blended.Buffer : IsOnGpu ? culled.Results : _instances.Buffer;
		var before = blends ? _blendedNumbers.Buffer : IsOnGpu ? culled.Before : _before.Buffer;
		if (instances.IsNull || HasNumbers && before.IsNull && !pass.IsDepthOnly)
			return;
		// What blends has the number of its group in the low half.
		var key = blends ? _list.Table.Groups[(int)(uint)item.Group].Key : item.Group;
		// Of all in a batch the range is the same, when they fade.
		var firstGroup = blends ? (int)(uint)item.Group : _list.Batches[item.Instance].FirstGroup;
		var fades = (!pass.IsDepthOnly || pass.IsPrepass) && _list.Fades(firstGroup);
		if (fades && _ranges.Buffer.IsNull)
			return;
		var isUnshadowed = (key & MeshList<T>.Unshadowed) != 0;
		// Mirrored twice is not mirrored.
		var mirrored = (key & MeshList<T>.Mirrored) != 0 != (view < _views.Count ? _views[view].Mirrored : _shadows.Views[view - _views.Count].Mirrored);
		var lightmap = _lightmaps is null || pass.IsDepthOnly ? default
			: _lightmaps.Of(_list.LightmapOf(firstGroup), ThresholdOf(material));
		PipelineId pipeline;
		// With the depth of what the main pass then does not draw, there would be a hole in all that is behind it.
		var isReady = pass.IsPrepass ? TryGetPrepass(material, mirrored, fades, pass.Samples, out pipeline) && _lights.CanBind(view)
				&& _materials.TryGetPipeline(LitKey(material, mirrored, isUnshadowed, lightmap.IsNotNull, fades, view, _prepasses[view].Format, pass.Samples), out _)
			: pass.IsDepthOnly ? TryGetShadow(material, mirrored, pass, out pipeline)
			: _materials.TryGetPipeline(LitKey(material, mirrored, isUnshadowed, lightmap.IsNotNull, fades, view, pass.Format, pass.Samples), out pipeline) && _lights.TryBind(pass.State, view, material.Traits.Refracts);
		if (!isReady)
			return;

		var state = pass.State;
		state.SetPipeline(pipeline);
		// The prepass asks only whether the lit pass can draw it.
		if (pass.IsPrepass)
			lightmap = default;
		_materials.Set(state, material, withJoints: _skins is not null, lightmap);
		if (_skins is not null || lightmap.IsNotNull || pass.IsPrepass && _lightmaps is null)
			state.SetVertexBuffer(3, before);
		if (fades)
			state.SetVertexBuffer(_skins is not null || lightmap.IsNotNull ? 5 : pass.IsPrepass && _lightmaps is null ? 4 : 3, _ranges.Buffer, (ulong)firstGroup * (ulong)Unsafe.SizeOf<Vector4>());
		if (pass.IsPrepass)
			_prepasses.Bind(state, 3, view);
		if (blends)
		{
			var one = _meshes[_list.MeshOf((int)(uint)item.Group)];
			state.SetVertexBuffer(2, _meshes.Vertices[one.Vertices.Buffer, 1]);
			if (_skins is not null)
				state.SetVertexBuffer(4, _meshes.Vertices[one.Vertices.Buffer, 2]);
			else if (lightmap.IsNotNull)
				state.SetVertexBuffer(4, _meshes.Vertices[one.Vertices.Buffer, 3]);
			_meshes.Draw(state, one, instances, items.Length, item.Instance);
			return;
		}
		var batch = _list.Batches[item.Instance];
		state.SetVertexBuffer(0, _meshes.Vertices[batch.VertexBuffer, 0]);
		state.SetVertexBuffer(1, instances);
		state.SetVertexBuffer(2, _meshes.Vertices[batch.VertexBuffer, 1]);
		if (_skins is not null)
			state.SetVertexBuffer(4, _meshes.Vertices[batch.VertexBuffer, 2]);
		else if (lightmap.IsNotNull)
			state.SetVertexBuffer(4, _meshes.Vertices[batch.VertexBuffer, 3]);
		state.SetIndexBuffer(_meshes.Indices[batch.IndexBuffer, 0]);
		if (IsOnGpu)
		{
			var draw = (ulong)number * (ulong)_list.Table.Groups.Count + (ulong)batch.FirstGroup;
			state.DrawIndexedIndirect(culled.Draws, draw * CullBuffers.DrawSize, batch.Groups);
			return;
		}
		for (var group = batch.FirstGroup; group < batch.FirstGroup + batch.Groups; group++)
		{
			var (first, count) = _culling.Drawn(number, group);
			if (count == 0)
				continue;
			var mesh = _meshes[_list.MeshOf(group)];
			state.DrawIndexed(mesh.IndexCount, count, first, mesh.Indices.First, mesh.Vertices.First);
		}
	}

	private PipelineKey LitKey(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, bool isUnshadowed, bool hasLightmap, bool fades, int view, TextureFormat format, int samples)
	{
		var traits = material.Traits;
		var hasDepth = traits.Alpha is AlphaKind.Opaque or AlphaKind.Mask;
		// Where the prepass has something else, the occlusion and the reflections are of that.
		var isLeftOut = hasDepth && _prepasses[view] is { Occlusion: not null } or { Reflections: not null } && (traits.Refracts || !TryGetPrepass(material, mirrored, fades, samples, out _));
		var (lit, layout) = LitOf(VariantOf(material, fades), material, hasLightmap, fades);
		var defines = lit[(isUnshadowed ? 1 : 0) + (isLeftOut ? 2 : 0)];
		// apply_alpha_mode multiplies by alpha, whatever the mode.
		return new(_vertexShader, _fragmentShader, defines[(int)traits.Alpha], layout, format, samples, hasDepth ? BlendMode.Opaque : BlendMode.BlendWithDepth, traits.Cull, mirrored, (int)traits.DepthBias, Lines: traits.Lines);
	}

	private bool TryGetShadow(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, in RenderPass pass, out PipelineId pipeline)
	{
		// All of what fades casts.
		var (traits, variant) = (material.Traits, VariantOf(material, fades: false));
		pipeline = default;
		// An opaque one has nothing to leave out of its shadow.
		return !traits.Lines && _materials.TryGetPipeline(new(_vertexShader, traits.Alpha == AlphaKind.Opaque ? default : _prepassFragmentShader, variant.Lit[0][(int)traits.Alpha], variant.DepthLayout,
			pass.Format, pass.Samples, BlendMode.DepthOnly, traits.Cull, mirrored, ClampsDepth: pass.ClampsDepth), out pipeline);
	}

	// False for what the prepass leaves out. It is drawn as ever after it.
	private bool TryGetPrepass(GpuMaterials<T, Kind3d<T>>.Material material, bool mirrored, bool fades, int samples, out PipelineId pipeline)
	{
		pipeline = default;
		// Lines, and what the GPU refused.
		if (material.Traits.Lines || BufferOfBefore.IsNull)
			return false;
		var (traits, variant) = (material.Traits, VariantOf(material, fades));
		var (shader, defines) = (_prepassFragmentShader, variant.Prepass[(int)traits.Alpha]);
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
		if (variant.PrepassLayout < 0)
			variant.PrepassLayout = _materials.AddLayout(material.Variant, [_prepasses.Layout], WithRange(_skins is not null ? s_bent : _lightmaps is not null ? Buffers : [.. Buffers, s_before], fades), JointLayout);
		// In all that settles the depth as the pipeline of the main pass.
		return _materials.TryGetPipeline(new(_vertexShader, shader, defines, variant.PrepassLayout, Prepasses.NormalFormat, samples, BlendMode.Opaque, traits.Cull, mirrored, (int)traits.DepthBias,
			Second: Prepasses.MotionFormat), out pipeline, "Its pipeline for the prepass could not be made: what has this material is left out of that, and drawn all the same.");
	}

	public void Dispose()
	{
		_instances.Dispose();
		_before.Dispose();
		_blended.Dispose();
		_blendedNumbers.Dispose();
		_ranges.Dispose();
		_lightmaps?.Dispose();
		ReleaseUnhidden(0);
		_culledOnGpu.Dispose();
	}
}

/// <summary>Resource of the render app: the meshes with a <see cref="SkinnedMesh"/> or a <see cref="MeshMorphWeights"/> and a material of one type, and what draws them.</summary>
internal sealed class BentMeshes<T>(MeshList<T> list, Mesh3dDrawer<T> drawer) : IDisposable where T : struct, IMaterial<T>
{
	public MeshList<T> List => list;
	public Mesh3dDrawer<T> Drawer => drawer;

	public void Dispose() => drawer.Dispose();
}

/// <summary>Resource of the render app: the meshes with a <see cref="Lightmap"/> and a material of one type, and what draws them.</summary>
internal sealed class LightmappedMeshes<T>(MeshList<T> list, Mesh3dDrawer<T> drawer) : IDisposable where T : struct, IMaterial<T>
{
	public MeshList<T> List => list;
	public Mesh3dDrawer<T> Drawer => drawer;

	public void Dispose() => drawer.Dispose();
}
