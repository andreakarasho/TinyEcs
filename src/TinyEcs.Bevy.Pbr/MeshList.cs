using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What is drawn one after another with the same pipeline, bind groups and buffers.</summary>
internal struct MeshBatch
{
	/// <summary>Of <see cref="MeshTable.Groups"/>.</summary>
	public int FirstGroup, Groups;
	/// <summary>The index of its handle.</summary>
	public uint Material;
	/// <summary>Whether the world shows them mirrored, whether they get no shadows, and whether the material blends: then the batch is for shadow maps alone.</summary>
	public bool Mirrored, Unshadowed, Blends;
	/// <summary>Of <see cref="MeshList{T}"/>s of <see cref="MeshKind.Lightmapped"/> meshes; default when they are drawn without.</summary>
	public Handle<Image> Lightmap;
	/// <summary>Of <see cref="MeshTable.Ranges"/> when they fade in or out by it; default for the others.</summary>
	public Vector4 Fades;
	/// <summary>Of <see cref="GpuMeshes.Vertices"/> and <see cref="GpuMeshes.Indices"/>.</summary>
	public int VertexBuffer, IndexBuffer;
}

/// <summary>Which meshes a <see cref="MeshList{T}"/> has.</summary>
internal enum MeshKind : byte
{
	Usual,
	/// <summary>Those with a <see cref="SkinnedMesh"/> or a <see cref="MeshMorphWeights"/>.</summary>
	Bent,
	/// <summary>Those with a <see cref="Lightmap"/> that are not bent.</summary>
	Lightmapped,
}

/// <summary>A buffer that is made from a <see cref="MeshTable"/>.</summary>
internal enum TableBuffer { Worlds, Before, Bounds }

/// <summary>What is kept of a mesh in the order in which the queries give them. 64 bytes, as all of them are read in each frame.</summary>
internal struct MeshRow<T> where T : struct, IMaterial<T>
{
	public ulong Entity;
	public Handle<Mesh> Mesh;
	public Handle<T> Material;
	/// <summary>default without one.</summary>
	public Aabb Box;
	/// <summary>None while it is hidden.</summary>
	public RenderLayers Layers;
	/// <summary>In the <see cref="MeshTable"/>, which has the matrices; -1 without one, as it is new, or its mesh or its material is not there.</summary>
	public int Place;
	public bool Receives, IsMirrored, IsCulled, Casts, Blends;
	/// <summary><see cref="CullBounds.IsTooFar"/>, of one that is culled.</summary>
	public bool IsTooFar;
	/// <summary>Drawn nearer than it is, so <see cref="CullBounds.NeverHidden"/>.</summary>
	public bool IsNearer;
}

/// <summary>
/// Resource of the render app: every 3D mesh with a material of one type, seen or not, kept from frame to frame. Each frame compares it with the world, thing by thing, as a write through a
/// <c>.Ref</c> leaves no mark. What moved or was hidden is changed in the <see cref="Table"/>; when anything else is different, the table is made anew.
/// </summary>
/// <remarks>
/// There is one for each <see cref="MeshKind"/>. In that of bent meshes <see cref="MeshTable.Before"/> has the <see cref="SkinPlace"/> of each instead of where it was, whether or not a camera has a
/// prepass, so that each view finds it beside what it sees, and in that of those with a lightmap their <see cref="LightmapPlace"/>.
/// </remarks>
internal sealed class MeshList<T> where T : struct, IMaterial<T>
{
	/// <summary>In <see cref="MeshGroup.Key"/>, between the index of the material and the <see cref="GpuMeshes.NumberOf"/> the mesh, or the number of it with its lightmap and its range, which are never as high.</summary>
	public const uint Mirrored = 1u << 31, Unshadowed = 1u << 30;

	// Places that have one mark, and ranges that TakeChanges gives.
	private const int BlockSize = 64, MostChanges = 16;

	// Farther than any two things that are told apart are from each other.
	private const float Far = 1e18f;

	private readonly RenderErrors _errors;
	private readonly MeshKind _kind;
	private readonly QueryRows _walk = new();
	private readonly MeshGroups _groups = new();
	private readonly Action<int, int> _compare, _countGroups, _write, _checkPairs;
	private MeshRow<T>[] _rows = [];
	// By row, for those without a place: where they are, and while a camera has a prepass where they were in the last frame.
	private MeshInstance[] _worlds = [], _before = [];
	private int _count;
	private bool _hasBefore, _hasShadows;
	// By row, when they have some, and what of them is drawn as one: sorted, with the numbers of the meshes, and the place of each there.
	private Handle<Image>[] _lightmaps = [];
	private readonly List<Pair> _pairs = [];
	// The same as they came, with some that are gone; the number of each there, that of each row, and which of the sorted ones it is. Kept, as most rows have the same the next time.
	private readonly List<Pair> _known = [];
	private readonly Dictionary<Pair, int> _knownNumbers = [];
	private int[] _knownOf = [], _ranks = [];
	// By row, while one has some, else empty: then those are a part of the pairs too.
	private VisibilityRange[] _ranges = [];
	private Prepasses _prepasses = null!;
	private GpuMeshes _meshes = null!;
	private uint _materialVersion, _meshVersion;
	// Whether the table is to be made anew. It stays so until that is done, as a frame may end before.
	private bool _isStale;
	private int[] _blended = [], _blendedOf = [];
	private int _blendedCount;
	// By TableBuffer, one for each block of places: not 0 when something in it changed. Threads set it, also two at once, and never clear it.
	private readonly byte[][] _marks = [[], [], []];
	private readonly (int First, int Count)[] _changes = new (int, int)[MostChanges];
	// By group.
	private readonly List<uint> _meshOf = [];
	private readonly List<Handle<Image>> _lightmapOf = [];
	// Meshes without tangents, and without a second set of UVs, that were reported.
	private readonly HashSet<Handle<Mesh>> _bare = [], _withoutUvs1 = [];

	/// <summary>What is drawn as one: a mesh, by its number, with its lightmap and its <see cref="VisibilityRange"/>, each default when nothing in the list has one.</summary>
	private readonly record struct Pair(Handle<Image> Lightmap, Vector4 Range, bool IsByBox, int Mesh)
	{
		// What fades has a range in its shaders, so those with the same one come together. Of the others the mesh decides first, and with it the buffers.
		public static int Compare(Pair a, Pair b)
		{
			var order = (a.Lightmap.Index, a.Lightmap.Generation, Fades(a.Range)).CompareTo((b.Lightmap.Index, b.Lightmap.Generation, Fades(b.Range)));
			if (order == 0 && Fades(a.Range))
				order = Numbers(a.Range).CompareTo(Numbers(b.Range));
			if (order == 0)
				order = a.Mesh.CompareTo(b.Mesh);
			return order != 0 ? order : (Numbers(a.Range), a.IsByBox).CompareTo((Numbers(b.Range), b.IsByBox));

			static (float, float, float, float) Numbers(Vector4 v) => (v.X, v.Y, v.Z, v.W);
		}
	}

	// That of what has none.
	private static readonly VisibilityRange s_everywhere = VisibilityRange.Abrupt(0, float.PositiveInfinity);

	/// <param name="errors">Gets what is wrong with the meshes.</param>
	/// <param name="kind">Of which meshes it is.</param>
	public MeshList(RenderErrors errors, MeshKind kind = MeshKind.Usual) => (_errors, _kind, _compare, _countGroups, _write, _checkPairs) = (errors, kind, Compare, CountGroups, Write, CheckPairs);

	/// <summary>What is drawn, in order. Of this frame from <see cref="Settle"/> on.</summary>
	public readonly MeshTable Table = new();

	/// <summary>In order; each group is in one of them. Those of a material that is not ready are among them.</summary>
	public readonly List<MeshBatch> Batches = [];

	/// <summary>The rows with a place whose material blends, in order.</summary>
	public ReadOnlySpan<int> Blended => _blended.AsSpan(0, _blendedCount);

	/// <summary>How often the table was made anew.</summary>
	public int Remakes { get; private set; }

	/// <summary>Those of the last <see cref="Settle"/> that made it anew.</summary>
	public GpuMaterials<T, Kind3d<T>> Materials { get; private set; } = null!;

	public ref readonly MeshRow<T> this[int row] => ref _rows[row];

	/// <summary>The index of the mesh of a group.</summary>
	public uint MeshOf(int group) => _meshOf[group];

	/// <summary>The lightmap of a group; default when it is drawn without.</summary>
	public Handle<Image> LightmapOf(int group) => _kind == MeshKind.Lightmapped ? _lightmapOf[group] : default;

	/// <summary>Whether what has a range of <see cref="MeshTable.Ranges"/> appears or goes little by little.</summary>
	public static bool Fades(Vector4 range) => range.X != range.Y || range.Z != range.W;

	/// <summary>Whether some of the list does.</summary>
	public bool HasFading { get; private set; }

	/// <summary>The same of a group.</summary>
	public bool Fades(int group) => Table.Ranges.Count > 0 && Fades(Table.Ranges[group]);

	// Whether the number in a key is that of a pair, not of a mesh.
	private bool HasPairs => _kind == MeshKind.Lightmapped || _ranges.Length > 0;

	/// <summary>Where the matrices of the skin of a place begin, in a list of bent meshes.</summary>
	public uint SkinOf(int place) => Unsafe.As<MeshInstance, uint>(ref Table.Before[place]);

	// First, Before and List, as the shader takes them, and nothing else.
	private static MeshInstance NumbersOf(in SkinPlace skin)
	{
		MeshInstance numbers = default;
		ref var first = ref Unsafe.As<MeshInstance, uint>(ref numbers);
		(first, Unsafe.Add(ref first, 1), Unsafe.Add(ref first, 2)) = (skin.First, skin.Before, skin.List);
		return numbers;
	}

	private static MeshInstance NumbersOf(in Lightmap lightmap)
	{
		MeshInstance numbers = default;
		Unsafe.As<MeshInstance, LightmapPlace>(ref numbers) = new() { Min = lightmap.UvRect.Min, Max = lightmap.UvRect.Max, IsBicubic = lightmap.BicubicSampling ? 1u : 0 };
		return numbers;
	}

	/// <summary>Compares what is kept with the world. Of bent meshes after <see cref="MorphLists.Extracted"/>.</summary>
	// Two queries, as a query has no column for a tag; an entity is in one of them.
	public void Extract(App app, TinyEcs.Query culled, TinyEcs.Query unculled, bool hasShadows, Prepasses prepasses)
	{
		(_hasShadows, _prepasses) = (hasShadows, prepasses);
		if (_hasBefore != (_kind != MeshKind.Usual || prepasses.IsWanted))
		{
			_hasBefore = !_hasBefore;
			(_before, Table.Before) = ([], []);
			_isStale |= _hasBefore;
		}
		var count = _walk.Match(culled, unculled);
		if (_rows.Length < count)
		{
			Array.Resize(ref _rows, Math.Max(count, _rows.Length * 2));
			Array.Resize(ref _worlds, _rows.Length);
		}
		if (_hasBefore && _before.Length < count)
			Array.Resize(ref _before, _rows.Length);
		if (_kind == MeshKind.Lightmapped && _lightmaps.Length < count)
			Array.Resize(ref _lightmaps, _rows.Length);
		var hasRanges = false;
		foreach (var (archetype, _, _) in _walk.Of(0, 1))
			hasRanges |= !QueryRows.Column<VisibilityRange>(archetype).IsEmpty;
		if (hasRanges != _ranges.Length > 0)
			(_ranges, _isStale) = ([], true);
		if (hasRanges && _ranges.Length < count)
			Array.Resize(ref _ranges, _rows.Length);
		if (count != _count)
		{
			_isStale = true;
			// They may have been in use once, and their places are of an older table.
			if (count > _count)
				Array.Clear(_rows, _count, count - _count);
			_count = count;
		}
		app.RunParts(_compare, app.PartsFor(count));
	}

	// Compiled once, fully: by what .NET saw in the first frames it took what moves for rare, and that then took three times as long.
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private void Compare(int part, int parts)
	{
		var isStale = false;
		var isBent = _kind == MeshKind.Bent;
		// Not in the first frame with a prepass.
		var hasBefore = Table.Before.Length > 0;
		var hasRanges = _ranges.Length > 0;
		var at = _walk.FirstOf(part, parts);
		foreach (var (archetype, first, count) in _walk.Of(part, parts))
		{
			var meshes = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			var materials = QueryRows.Column<MeshMaterial3d<T>>(archetype).Slice(first, count);
			var worlds = QueryRows.Column<GlobalTransform>(archetype).Slice(first, count);
			var shown = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
			var previous = QueryRows.Column<PreviousTransform>(archetype).Slice(first, count);
			var skins = isBent ? QueryRows.Column<SkinPlace>(archetype).Slice(first, count) : default;
			var lightmaps = _kind == MeshKind.Lightmapped ? QueryRows.Column<Lightmap>(archetype).Slice(first, count) : default;
			OptionalColumn<Aabb> boxes = new(archetype, first);
			OptionalColumn<RenderLayers> layersOf = new(archetype, first);
			OptionalColumn<VisibilityRange> ranges = new(archetype, first);
			var isCulled = Without<NoFrustumCulling>.Matches(archetype) && boxes[0].IsValid();
			var casts = Without<NotShadowCaster>.Matches(archetype);
			// While nothing casts a shadow they are drawn together.
			var receives = !_hasShadows || Without<NotShadowReceiver>.Matches(archetype);
			for (var i = 0; hasRanges && i < count; i++)
			{
				var range = ranges[i].IsValid() ? ranges[i].Ref : s_everywhere;
				if (_ranges[at + i] != range)
					(_ranges[at + i], isStale) = (range, true);
			}
			for (var i = 0; i < count; i++, at++)
			{
				ref var row = ref _rows[at];
				var entity = archetype.EntityIdAt(first + i);
				var isSame = row.Entity == entity && row.Mesh == meshes[i].Mesh && row.Material == materials[i].Material && row.Receives == receives;
				if (!isSame)
				{
					(row.Entity, row.Mesh, row.Material, row.Receives) = (entity, meshes[i].Mesh, materials[i].Material, receives);
					// The one that it has is of another thing.
					row.Place = -1;
					isStale = true;
				}
				var hasPlace = row.Place >= 0;

				ref var keptWorld = ref hasPlace ? ref Table.Worlds[row.Place] : ref _worlds[at];
				var isMoved = !isSame || !AreSame(worlds[i].Value, keptWorld);
				if (isMoved)
				{
					var world = keptWorld = new(worlds[i].Value);
					if (hasPlace)
						Mark(TableBuffer.Worlds, row.Place);
					// Not written again when it is the same: the memory would have to take all rows back.
					if (!isBent && row.IsMirrored != world.IsMirrored)
					{
						row.IsMirrored = !row.IsMirrored;
						isStale = true;
					}
				}
				// Its joints say it, which move without it.
				if (isBent && row.IsMirrored != skins[i].IsMirrored)
				{
					row.IsMirrored = !row.IsMirrored;
					isStale = true;
				}

				var box = boxes[i].IsValid() ? boxes[i].Ref : default;
				RenderLayers layers = !shown[i].Value || isBent && !skins[i].Fits ? default : layersOf[i].IsValid() ? layersOf[i].Ref : new();
				if (!isSame || row.Layers.Mask != layers.Mask || row.IsCulled != isCulled || row.Casts != casts || !AreSame(box, row.Box)
					|| isMoved && isCulled && row.IsTooFar | CullBounds.IsTooFar(keptWorld, box))
				{
					(row.Box, row.Layers, row.IsCulled, row.Casts, row.IsTooFar) = (box, layers, isCulled, casts, isCulled && CullBounds.IsTooFar(keptWorld, box));
					if (hasPlace)
						ChangeBounds(row, keptWorld);
				}
				if (!_hasBefore)
					continue;
				// Not with `?:`, which copies it once more: that took a twentieth longer.
				MeshInstance before;
				if (isBent)
					before = NumbersOf(skins[i]);
				else if (!lightmaps.IsEmpty)
				{
					before = NumbersOf(lightmaps[i]);
					if (_lightmaps[at] != lightmaps[i].Image)
						(_lightmaps[at], isStale) = (lightmaps[i].Image, true);
				}
				else
					before = new(_prepasses.Before(previous[i], worlds[i].Value));
				ref var keptBefore = ref hasPlace && hasBefore ? ref Table.Before[row.Place] : ref _before[at];
				if (AreSame(before, keptBefore))
					continue;
				keptBefore = before;
				if (hasPlace && hasBefore)
					Mark(TableBuffer.Before, row.Place);
			}
		}
		if (isStale)
			_isStale = true;
	}

	private void ChangeBounds(in MeshRow<T> row, in MeshInstance world)
	{
		ref var bounds = ref Table.Bounds[row.Place];
		var now = BoundsOf(row, world, (int)(bounds.Group & CullBounds.Number), bounds.Group & (CullBounds.Ranged | CullBounds.RangedByBox | CullBounds.NeverHidden));
		if (AreSame(now, bounds))
			return;
		bounds = now;
		Mark(TableBuffer.Bounds, row.Place);
	}

	private static CullBounds BoundsOf(in MeshRow<T> row, in MeshInstance world, int group, uint more) => CullBounds.Of(world, row.Box, row.IsCulled, row.Casts, row.Blends, row.Layers, group, more);

	private void Mark(TableBuffer buffer, int place)
	{
		ref var mark = ref _marks[(int)buffer][place / BlockSize];
		// Written once: other threads look at its neighbours.
		if (mark == 0)
			mark = 1;
	}

	// By their bits: what is no number is the same as itself.
	private static bool AreSame<TValue>(in TValue a, in TValue b) where TValue : unmanaged
		=> MemoryMarshal.AsBytes(new ReadOnlySpan<TValue>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<TValue>(in b)));

	// The same where the matrix lies: to make a MeshInstance of each first took a fifth longer.
	private static bool AreSame(in Matrix4x4 world, in MeshInstance kept)
	{
		ref var rows = ref Unsafe.As<Matrix4x4, Vector128<int>>(ref Unsafe.AsRef(in world));
		ref var numbers = ref Unsafe.As<MeshInstance, int>(ref Unsafe.AsRef(in kept));
		// Not of the last column. The last three numbers of the kept one are read with the one before them, as nothing may be after them.
		return ((rows ^ Vector128.LoadUnsafe(ref numbers) | Unsafe.Add(ref rows, 1) ^ Vector128.LoadUnsafe(ref numbers, 3) | Unsafe.Add(ref rows, 2) ^ Vector128.LoadUnsafe(ref numbers, 6)
			| Unsafe.Add(ref rows, 3) ^ Vector128.Shuffle(Vector128.LoadUnsafe(ref numbers, 8), Vector128.Create(1, 2, 3, 0))) & Vector128.Create(-1, -1, -1, 0)) == Vector128<int>.Zero;
	}

	/// <summary>Once the assets of the frame are there: makes the table anew when it has to be.</summary>
	public void Settle(App app, GpuMaterials<T, Kind3d<T>> materials, GpuMeshes meshes)
	{
		if (!_isStale && _materialVersion == materials.ListVersion && _meshVersion == meshes.ListVersion)
			return;
		Remakes++;
		(Materials, _meshes) = (materials, meshes);
		meshes.Number();
		var count = _count;
		// If this ends early, the places are of no table: then all begins anew.
		_count = 0;
		var parts = app.PartsFor(count);
		if (_blended.Length < count)
			_blended = new int[_rows.Length];
		if (_blendedOf.Length < parts)
			_blendedOf = new int[parts];
		if (HasPairs)
			NumberPairs(app, count, parts);
		_groups.Begin(parts);
		app.RunParts(_countGroups, parts);
		Table.Count = _groups.Settle(Table.Groups);
		AddBatches();

		Reserve(ref Table.Worlds, Table.Count);
		Reserve(ref Table.Bounds, Table.Count);
		if (_hasBefore)
			Reserve(ref Table.Before, Table.Count);
		app.RunParts(_write, parts);
		foreach (ref var marks in _marks.AsSpan())
		{
			Reserve(ref marks, Blocks);
			marks.AsSpan(0, Blocks).Fill(1);
		}

		_blendedCount = 0;
		for (var part = 0; part < parts; part++)
		{
			Array.Copy(_blended, _walk.FirstOf(part, parts), _blended, _blendedCount, _blendedOf[part]);
			_blendedCount += _blendedOf[part];
		}
		(_count, _isStale, _materialVersion, _meshVersion) = (count, false, materials.ListVersion, meshes.ListVersion);
	}

	private int Blocks => (Table.Count + BlockSize - 1) / BlockSize;

	private Pair PairOf(int row, int mesh)
	{
		var pair = new Pair { Lightmap = _kind == MeshKind.Lightmapped ? _lightmaps[row] : default, Mesh = mesh };
		if (_ranges.Length == 0)
			return pair;
		var range = _ranges[row];
		// What is no number is nowhere to be seen, as for VisibilityRange.IsCulled. The squares are finite.
		return pair with
		{
			Range = new(Finite(range.StartMargin.Start, Far), Finite(range.StartMargin.End, Far), Finite(range.EndMargin.Start, 0), Finite(range.EndMargin.End, 0)),
			IsByBox = range.UseAabb,
		};

		static float Finite(float distance, float other) => float.IsNaN(distance) ? other : Math.Clamp(distance, 0, Far);
	}

	// One for each mesh with a lightmap or a range that is in use, in an order that does not depend on that of the things.
	private void NumberPairs(App app, int count, int parts)
	{
		if (_knownOf.Length < count)
		{
			var length = _knownOf.Length;
			Array.Resize(ref _knownOf, _rows.Length);
			_knownOf.AsSpan(length).Fill(-1);
		}
		// As in MeshGroups: what is gone costs time. There are no more of them in use than groups.
		if (_known.Count > 2 * Table.Groups.Count + 64)
		{
			_known.Clear();
			_knownNumbers.Clear();
			_knownOf.AsSpan().Fill(-1);
			_pairs.Clear();
		}
		app.RunParts(_checkPairs, parts);
		for (var i = 0; i < count; i++)
		{
			if (_knownOf[i] >= 0 || _meshes.NumberOf(_rows[i].Mesh) is not (>= 0 and var mesh))
				continue;
			var pair = PairOf(i, mesh);
			ref var number = ref CollectionsMarshal.GetValueRefOrAddDefault(_knownNumbers, pair, out var isKnown);
			if (!isKnown)
			{
				number = _known.Count;
				_known.Add(pair);
			}
			_knownOf[i] = number;
		}
		if (_pairs.Count == _known.Count)
			return;
		_pairs.Clear();
		_pairs.AddRange(_known);
		_pairs.Sort(Pair.Compare);
		Reserve(ref _ranks, _pairs.Count);
		for (var i = 0; i < _pairs.Count; i++)
			_ranks[_knownNumbers[_pairs[i]]] = i;
	}

	// The number that a row had is wrong when it is another thing now, or that changed.
	private void CheckPairs(int part, int parts)
	{
		var end = _walk.FirstOf(part + 1, parts);
		for (var i = _walk.FirstOf(part, parts); i < end; i++)
		{
			ref var number = ref _knownOf[i];
			if (number >= 0 && _known[number] != PairOf(i, _meshes.NumberOf(_rows[i].Mesh)))
				number = -1;
		}
	}

	// Takes the matrices out of the old table. Until Write, the place of a row is what MeshGroups gives for it.
	private void CountGroups(int part, int parts)
	{
		var hasBefore = Table.Before.Length > 0;
		var (first, end, blended) = (_walk.FirstOf(part, parts), _walk.FirstOf(part + 1, parts), 0);
		for (var i = first; i < end; i++)
		{
			ref var row = ref _rows[i];
			if (row.Place >= 0)
			{
				_worlds[i] = Table.Worlds[row.Place];
				if (hasBefore)
					_before[i] = Table.Before[row.Place];
			}
			row.Place = -1;
			var mesh = _meshes.NumberOf(row.Mesh);
			// Without joints or morph targets it is in buffers that have none to read. That is reported where its skin is.
			if (mesh < 0 || !Materials.TryGetAny(row.Material, out var material) || _kind == MeshKind.Bent && !_meshes[row.Mesh.Index].HasJoints)
				continue;
			if (HasPairs)
				mesh = _ranks[_knownOf[i]];
			row.Blends = material.Traits.IsSorted;
			row.IsNearer = material.Traits.DepthBias > 0 || material.Traits.Lines;
			if (row.Blends)
				_blended[first + blended++] = i;
			row.Place = _groups.Add(part, (ulong)row.Material.Index << 32 | (row.IsMirrored ? Mirrored : 0) | (row.Receives ? 0 : Unshadowed) | (uint)mesh);
		}
		_blendedOf[part] = blended;
	}

	private void Write(int part, int parts)
	{
		var end = _walk.FirstOf(part + 1, parts);
		for (var i = _walk.FirstOf(part, parts); i < end; i++)
		{
			ref var row = ref _rows[i];
			if (row.Place < 0)
				continue;
			(row.Place, var group) = _groups.Place(part, row.Place);
			Table.Worlds[row.Place] = _worlds[i];
			var flags = _ranges.Length == 0 || _ranges[i] == s_everywhere ? 0 : _ranges[i].UseAabb ? CullBounds.Ranged | CullBounds.RangedByBox : CullBounds.Ranged;
			Table.Bounds[row.Place] = BoundsOf(row, _worlds[i], group, row.IsNearer ? flags | CullBounds.NeverHidden : flags);
			if (_hasBefore)
				Table.Before[row.Place] = _before[i];
		}
	}

	private void AddBatches()
	{
		Batches.Clear();
		_meshOf.Clear();
		_lightmapOf.Clear();
		Table.Ranges.Clear();
		HasFading = false;
		for (var i = 0; i < Table.Groups.Count; i++)
		{
			var key = Table.Groups[i].Key;
			var number = (int)((uint)key & ~(Mirrored | Unshadowed));
			var index = _meshes.IndexOf(HasPairs ? _pairs[number].Mesh : number);
			_meshOf.Add(index);
			var mesh = _meshes[index];
			if (_ranges.Length > 0)
				Table.Ranges.Add(_pairs[number].Range);
			HasFading |= Fades(i);
			Handle<Image> lightmap = default;
			if (_kind == MeshKind.Lightmapped)
			{
				if (mesh.HasUvs1)
					lightmap = _pairs[number].Lightmap;
				else if (_pairs[number].Lightmap != default && _withoutUvs1.Add(new(index, mesh.Generation)))
					_errors.Add(GpuMeshes.NameOf(new(index, mesh.Generation)), "It has no second set of UVs, so what has it is drawn without its lightmap. Set Mesh.Uvs1.");
				_lightmapOf.Add(lightmap);
			}
			MeshBatch batch = new()
			{
				FirstGroup = i,
				Groups = 1,
				Material = (uint)(key >> 32),
				Mirrored = (key & Mirrored) != 0,
				Unshadowed = (key & Unshadowed) != 0,
				Lightmap = lightmap,
				Fades = Fades(i) ? Table.Ranges[i] : default,
				VertexBuffer = mesh.Vertices.Buffer,
				IndexBuffer = mesh.Indices.Buffer,
			};
			var traits = Materials[batch.Material].Traits;
			batch.Blends = traits.IsSorted;
			if (traits.NeedsTangents && !mesh.HasTangents)
				ReportBare(new(index, mesh.Generation));

			if (Batches.Count > 0)
			{
				ref var last = ref CollectionsMarshal.AsSpan(Batches)[^1];
				if ((last.Material, last.Mirrored, last.Unshadowed, last.Lightmap, last.Fades, last.VertexBuffer, last.IndexBuffer) == (batch.Material, batch.Mirrored, batch.Unshadowed, batch.Lightmap, batch.Fades, batch.VertexBuffer, batch.IndexBuffer))
				{
					last.Groups++;
					continue;
				}
			}
			Batches.Add(batch);
		}
	}

	private void ReportBare(Handle<Mesh> mesh)
	{
		if (_bare.Add(mesh))
			_errors.Add(GpuMeshes.NameOf(mesh), "It has no tangents, so what its material needs them for is left out, as normal maps, depth maps and anisotropy. Mesh.GenerateTangents makes them.");
	}

	/// <summary>
	/// The places of a buffer that changed since the last call, in up to 16 ranges; when there would be more, one from the first to the last. For whoever sends them, after
	/// <see cref="Settle"/>: they are not given again. Good until the next call.
	/// </summary>
	public ReadOnlySpan<(int First, int Count)> TakeChanges(TableBuffer buffer)
	{
		if (buffer == TableBuffer.Before && !_hasBefore)
			return [];
		var marks = _marks[(int)buffer].AsSpan(0, Blocks);
		var count = 0;
		var isOne = false;
		for (var block = 0; block < marks.Length; block++)
		{
			if (marks[block] == 0)
				continue;
			marks[block] = 0;
			var first = block * BlockSize;
			var end = Math.Min(first + BlockSize, Table.Count);
			if (count == MostChanges && _changes[^1].First + _changes[^1].Count != first)
				(isOne, count) = (true, 1);
			if (count > 0 && (isOne || _changes[count - 1].First + _changes[count - 1].Count == first))
				_changes[count - 1].Count = end - _changes[count - 1].First;
			else
				_changes[count++] = (first, end - first);
		}
		return _changes.AsSpan(0, count);
	}

	// What was in it is not kept.
	private static void Reserve<TValue>(ref TValue[] array, int count)
	{
		if (array.Length < count)
			array = new TValue[Math.Max(count, array.Length * 2)];
	}
}
