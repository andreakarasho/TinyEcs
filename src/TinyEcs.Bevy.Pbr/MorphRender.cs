using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Two numbers of a list of the <see cref="MorphLists"/>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal record struct MorphEntry(uint X, uint Y);

/// <summary>
/// Resource of the render app: for each mesh with a <see cref="MeshMorphWeights"/> a list of the morph targets that have a weight, so that a vertex reads no others, all in one buffer. Each has room for all
/// targets of its mesh, and so stays where it is when one comes on. While a camera has a prepass, the lists of the last frame lie behind those of this one.
/// </summary>
/// <remarks>
/// A list begins with where the <see cref="GpuMesh.FirstDifference"/> is and the <see cref="GpuMesh.VertexCount"/>; then how many targets are on, and where its list of the last frame begins, or
/// itself when nothing is known of that; then the number of each target that is on, and the bits of its weight. The first list, which has none on, is that of all that has no face.
/// </remarks>
internal sealed class MorphLists : IDisposable
{
	/// <summary>Of <see cref="RenderStages.Extract"/>: writes what <see cref="SkinPlace"/> says of lists. They are sent in <see cref="RenderSteps.PrepareViews"/>.</summary>
	public static readonly SystemSet Extracted = new("extract:morph lists");

	// Entries before the targets.
	private const int Head = 2;

	private readonly RenderDevice _device;
	private readonly GpuMeshes _meshes;
	private readonly SkinMatrices _skins;
	private readonly Prepasses _prepasses;
	private readonly GpuBuffer<MorphEntry> _lists = new("morph lists", BufferUsage.Storage);
	// Bound while there are no differences.
	private readonly GpuBuffer<MorphDifference> _none = new("no morph differences", BufferUsage.Storage);
	private readonly QueryRows _walk = new();
	private readonly Action<int, int> _fill;
	private readonly List<(Handle<Mesh> Mesh, int Targets, int List)> _faces = [];
	// Those of the last frame, as they lay in it.
	private MorphEntry[] _last = [];
	// By row: where its list lay in the last frame when it showed the same number of targets in that, or 0.
	private uint[] _lastOf = [];
	// Entries of one frame.
	private int _count;
	private bool _hasBefore;
	private int _version;
	private World _world = null!;

	private MorphLists(RenderApp render)
	{
		(_device, _fill) = (render.Device, Fill);
		_meshes = render.App.GetResource<GpuMeshes>();
		_skins = render.App.GetResource<SkinMatrices>();
		_prepasses = render.App.GetResource<Prepasses>();
	}

	/// <summary>The lists. None until something is bent, and when the GPU refused it, which was reported. Settled in <see cref="RenderSteps.PrepareViews"/>, as is all that follows.</summary>
	public BufferId Buffer => _lists.Buffer;

	/// <summary>Those of the <see cref="GpuMeshes"/>, or one that nothing reads while there are none.</summary>
	public BufferId Differences => _meshes.Differences.Buffer is { IsNotNull: true } buffer ? buffer : _none.Buffer;

	/// <summary>Goes on when <see cref="Buffer"/> or <see cref="Differences"/> is another one.</summary>
	public int Version => _version + _meshes.Differences.Version;

	/// <param name="app">The game, with the <see cref="SkinMatrices"/>.</param>
	public static void AddTo(App app)
	{
		var render = RenderApp.Of(app);
		render.Own(new MorphLists(render));
		app.AddSystem((
			Query<Data<Read<Mesh3d>, Read<MeshMorphWeights>, Read<InheritedVisibility>, SkinPlace>> faces,
			Query<View<MorphWeights>> _,
			Res<Assets<Mesh>> meshes, RenderRes<MorphLists> lists) => lists.Value.Extract(app, faces.Inner, meshes.Value))
			.InStage(RenderStages.Extract).InSet(Extracted).After(SkinMatrices.Extracted).Build();
		// The meshes have their places on the GPU by now.
		render.App.AddSystem((Res<MorphLists> lists) => lists.Value.Upload()).InStage(RenderSteps.PrepareViews).Build();
	}

	private void Extract(App app, TinyEcs.Query faces, Assets<Mesh> meshes)
	{
		(_world, _hasBefore) = (app.GetWorld(), _prepasses.IsWanted);
		if (_hasBefore)
		{
			if (_last.Length < _count)
				_last = new MorphEntry[Math.Max(_count, _last.Length * 2)];
			_lists.Items[..Math.Min(_count, _lists.Count)].CopyTo(_last);
		}

		var rows = _walk.Match(faces);
		if (_lastOf.Length < rows)
			_lastOf = new uint[Math.Max(rows, _lastOf.Length * 2)];
		_faces.Clear();
		_count = Head;
		var at = 0;
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			var meshesOf = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			var places = QueryRows.Column<SkinPlace>(archetype).Slice(first, count);
			for (var i = 0; i < count; i++)
			{
				ref var place = ref places[i];
				var mesh = meshesOf[i].Mesh;
				var targets = meshes.TryGet(mesh, out var source) ? source.MorphTargets?.Length ?? 0 : 0;
				_lastOf[at++] = place.ListFrame == _prepasses.Frame - 1 && place.Targets == targets ? place.List : 0;
				(place.Targets, place.List) = (targets, targets > 0 ? (uint)_count : 0);
				if (targets == 0)
					continue;
				// Hidden ones too: the others stay where they are when one is shown.
				_faces.Add((mesh, targets, _count));
				_count += Head + targets;
			}
		}
		_lists.Clear();
		_lists.AddRange(_hasBefore ? _count * 2 : _count)[..Head].Clear();
		app.RunParts(_fill, app.PartsFor(_count));
	}

	private void Fill(int part, int parts)
	{
		var lists = _lists.Items;
		var at = _walk.FirstOf(part, parts);
		foreach (var (archetype, first, count) in _walk.Of(part, parts))
		{
			var faces = QueryRows.Column<MeshMorphWeights>(archetype).Slice(first, count);
			var shown = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
			var places = QueryRows.Column<SkinPlace>(archetype).Slice(first, count);
			for (var i = 0; i < count; i++, at++)
			{
				ref var place = ref places[i];
				if (place.Targets == 0)
					continue;
				var list = lists.Slice((int)place.List, Head + place.Targets);
				if (!shown[i].Value || !place.Fits)
				{
					list[1] = default;
					continue;
				}
				var on = Fill(list[Head..], WeightsOf(_world, faces[i], archetype, first + i));
				var before = place.List;
				if (_hasBefore)
				{
					if (_lastOf[at] is > 0 and var last)
					{
						before += (uint)_count;
						_last.AsSpan((int)last, Head + (int)_last[last + 1].X).CopyTo(lists[(int)before..]);
					}
					place.ListFrame = _prepasses.Frame;
				}
				list[1] = new((uint)on, before);
			}
		}
	}

	/// <summary>Those that a face shows, for any thread. Empty when their entity is gone or has none.</summary>
	/// <param name="world">The world.</param>
	/// <param name="face">Of the entity that is this row of the archetype.</param>
	/// <param name="archetype">Its archetype.</param>
	/// <param name="row">Its row.</param>
	public static ReadOnlySpan<float> WeightsOf(World world, in MeshMorphWeights face, Archetype archetype, int row)
	{
		if (face.Reference != 0 && !world.TryGetRow(face.Reference, out archetype!, out row))
			return default;
		return QueryRows.Column<MorphWeights>(archetype) is { IsEmpty: false } column ? column[row].Weights : default;
	}

	/// <returns>How many are on.</returns>
	private static int Fill(Span<MorphEntry> targets, ReadOnlySpan<float> weights)
	{
		var on = 0;
		for (var i = 0; i < Math.Min(weights.Length, targets.Length); i++)
		{
			if (weights[i] != 0 && float.IsFinite(weights[i]))
				targets[on++] = new((uint)i, BitConverter.SingleToUInt32Bits(weights[i]));
		}
		return on;
	}

	private void Upload()
	{
		if (_skins.IsEmpty)
			return;
		var lists = _lists.Items;
		foreach (var (mesh, targets, list) in _faces)
		{
			var there = _meshes.Contains(mesh) ? _meshes[mesh.Index] : default;
			Settle(lists[list..], there, targets);
			// Its differences may lie elsewhere now.
			if (_hasBefore)
				Settle(lists[(_count + list)..], there, targets);
		}
		var before = (Buffer, _none.Buffer);
		_lists.Upload(_device);
		if (Differences.IsNull)
		{
			_none.Clear();
			_none.Add(default);
			_none.Upload(_device);
		}
		if (before != (Buffer, _none.Buffer))
			_version++;
	}

	private static void Settle(Span<MorphEntry> list, in GpuMesh mesh, int targets)
	{
		list[0] = new((uint)mesh.FirstDifference, (uint)mesh.VertexCount);
		// There was no room for them: at rest.
		if (mesh.Targets != targets)
			list[1].X = 0;
	}

	public void Dispose()
	{
		_lists.Dispose();
		_none.Dispose();
	}
}
