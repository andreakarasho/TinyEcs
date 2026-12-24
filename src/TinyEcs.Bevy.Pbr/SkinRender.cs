using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component of what has a <see cref="SkinnedMesh"/> or a <see cref="MeshMorphWeights"/>: which of the <see cref="SkinMatrices"/> are its own, and which of the <see cref="MorphLists"/>. Written once a
/// frame when it has a <see cref="Mesh3d"/> too.
/// </summary>
internal struct SkinPlace
{
	/// <summary>Where they begin in the buffer, counted in matrices: those of this frame, and those of the last one, or <see cref="First"/> again when nothing is known of it.</summary>
	public uint First, Before;
	/// <summary>Whether it is to be drawn. False too while all that share the skin are hidden.</summary>
	public bool Fits;
	/// <summary>By the matrix of the first joint. That of the last frame in which there was one.</summary>
	public bool IsMirrored;
	/// <summary>Of the <see cref="MorphLists"/>: where its own begins. 0 for that of what has no face, in which nothing is on.</summary>
	public uint List;
	/// <summary>How many targets that has room for, and the <see cref="Prepasses.Frame"/> that it was last filled in while a camera had a prepass.</summary>
	public int Targets;
	public uint ListFrame;
}

/// <summary>
/// Resource of the render app: the matrices of the joints of all skins in one buffer, a <see cref="MeshInstance"/> each, from the space of the mesh to the world. While a camera has a prepass, those
/// of the last frame lie behind those of this one. What has a face but no <see cref="SkinnedMesh"/> has a skin too: its own matrix, once for each joint that its mesh needs.
/// </summary>
internal sealed class SkinMatrices : IDisposable
{
	/// <summary>The arrays of a <see cref="SkinnedMesh"/>, by themselves and not by what is in them; or an entity that is its own joint, and none.</summary>
	private readonly record struct Key(Matrix4x4[]? InverseBindposes, ulong[]? Joints, ulong Entity, int Count);

	private struct Skin
	{
		public Key Key;
		/// <summary>In the matrices of this frame, in those of the last frame, and what <see cref="SkinPlace.Before"/> is.</summary>
		public int First, LastFirst, Before;
		/// <summary>The <see cref="Prepasses.Frame"/> that it was last computed in while a camera had a prepass. 0 for a new one, which no frame has as its last.</summary>
		public uint Frame;
		/// <summary>Whether an entity of this frame has it, and one that is not hidden.</summary>
		public bool IsUsed, IsShown;
		public bool Fits, IsMirrored;
	}

	/// <summary>Of <see cref="RenderStages.Extract"/>: writes each <see cref="SkinPlace"/>. The matrices are sent in <see cref="RenderSteps.PrepareViews"/>.</summary>
	public static readonly SystemSet Extracted = new("extract:skins");

	private readonly RenderDevice _device;
	private readonly Prepasses _prepasses;
	private readonly JointBoxes _boxes;
	private readonly GpuBuffer<MeshInstance> _matrices = new("joint matrices", BufferUsage.Storage);
	private readonly QueryRows _walk = new();
	private readonly Action<int, int> _compute;
	// In the order in which they appeared, so that places stay while the skins do; and where each is.
	private readonly List<Skin> _skins = [];
	private readonly Dictionary<Key, int> _numbers = [];
	// By row: the number of its skin, or -1.
	private int[] _skinOf = [];
	// Those of the last frame, as they lay in it.
	private MeshInstance[] _last = [];
	// Matrices of one frame.
	private int _count;
	private bool _hasBefore;
	private World _world = null!;
	// The mesh, how many joints it needs, and how many of each array there are; -1 for none. All are 0 when it is morph targets that it lacks.
	private readonly HashSet<(Handle<Mesh> Mesh, int Needed, int InverseBindposes, int Joints)> _reported = [];

	private SkinMatrices(RenderApp render, JointBoxes boxes)
		=> (_device, _prepasses, _boxes, _compute) = (render.Device, render.App.GetResource<Prepasses>(), boxes, Compute);

	/// <summary>None until there is a skin, and when the GPU refused it, which was reported. Settled in <see cref="RenderSteps.PrepareViews"/>.</summary>
	public BufferId Buffer => _matrices.Buffer;

	/// <summary>Goes on when <see cref="Buffer"/> is another one.</summary>
	public int Version { get; private set; }

	/// <summary>Whether nothing of the frame is bent.</summary>
	public bool IsEmpty => _skins.Count == 0;

	/// <summary>Where the origin of a mesh is by one of the matrices of this frame.</summary>
	public Vector3 OriginOf(uint matrix) => _matrices.Items[(int)matrix].Origin;

	/// <param name="app">The game.</param>
	/// <param name="boxes">Say which joints a mesh needs.</param>
	public static void AddTo(App app, JointBoxes boxes)
	{
		app.RequireComponent<SkinnedMesh, SkinPlace>();
		app.RequireComponent<MeshMorphWeights, SkinPlace>();
		var render = RenderApp.Of(app);
		render.Own(new SkinMatrices(render, boxes));
		app.AddSystem((
			Query<Data<Read<Mesh3d>, Read<SkinnedMesh>, Read<InheritedVisibility>, SkinPlace>, Filter<Optional<SkinnedMesh>, Or<With<SkinnedMesh>, With<MeshMorphWeights>>>> skinned,
			// Of the joints, and of what is its own.
			Query<View<GlobalTransform>> _,
			Res<Assets<Mesh>> meshes, RenderRes<SkinMatrices> matrices) => matrices.Value.Extract(app, skinned.Inner, meshes.Value))
			// After the meshes, so that a mesh that is sent is one that this knows, also when it was added in this frame.
			.InStage(RenderStages.Extract).InSet(Extracted).After(PrepassSets.Wanted).After(ExtractedAssets<Mesh>.Extracted).Build();
		render.App.AddSystem((Res<SkinMatrices> matrices) => matrices.Value.Upload()).InStage(RenderSteps.PrepareViews).Build();
	}

	private void Extract(App app, TinyEcs.Query skinned, Assets<Mesh> meshes)
	{
		(_world, _hasBefore) = (app.GetWorld(), _prepasses.IsWanted);
		if (_hasBefore)
		{
			if (_last.Length < _count)
				_last = new MeshInstance[Math.Max(_count, _last.Length * 2)];
			_matrices.Items[.._count].CopyTo(_last);
		}
		DropUnused();

		var rows = _walk.Match(skinned);
		if (_skinOf.Length < rows)
			_skinOf = new int[Math.Max(rows, _skinOf.Length * 2)];
		var at = 0;
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			var meshesOf = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			OptionalColumn<SkinnedMesh> skinsOf = new(archetype, first);
			var shown = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
			for (var i = 0; i < count; i++)
			{
				_skinOf[at++] = skinsOf[i].IsValid() ? Find(meshesOf[i].Mesh, skinsOf[i].Ref, shown[i].Value, meshes)
					: FindOwn(meshesOf[i].Mesh, archetype.EntityIdAt(first + i), shown[i].Value, meshes);
			}
		}

		var skins = CollectionsMarshal.AsSpan(_skins);
		_count = 0;
		foreach (ref var skin in skins)
		{
			skin.First = skin.Before = _count;
			_count += skin.Key.Count;
		}
		_matrices.Clear();
		_matrices.AddRange(_hasBefore ? _count * 2 : _count);
		app.RunParts(_compute, app.PartsFor(_count));

		at = 0;
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			// Its list is of the MorphLists, which go through these alone.
			var hasFace = With<MeshMorphWeights>.Matches(archetype);
			foreach (ref var place in QueryRows.Column<SkinPlace>(archetype).Slice(first, count))
			{
				if (!hasFace)
					place = default;
				var number = _skinOf[at++];
				if (number < 0)
				{
					(place.First, place.Before, place.Fits, place.IsMirrored) = (0, 0, false, false);
					continue;
				}
				ref readonly var skin = ref skins[number];
				(place.First, place.Before, place.Fits, place.IsMirrored) = ((uint)skin.First, (uint)skin.Before, skin.Fits, skin.IsMirrored);
			}
		}
	}

	// Those that nothing had in the last frame.
	private void DropUnused()
	{
		var skins = CollectionsMarshal.AsSpan(_skins);
		var kept = 0;
		for (var i = 0; i < skins.Length; i++)
		{
			ref var skin = ref skins[i];
			if (!skin.IsUsed)
			{
				_numbers.Remove(skin.Key);
				continue;
			}
			(skin.LastFirst, skin.IsUsed, skin.IsShown, skin.Fits) = (skin.First, false, false, false);
			if (kept < i)
			{
				skins[kept] = skin;
				_numbers[skin.Key] = kept;
			}
			kept++;
		}
		_skins.RemoveRange(kept, _skins.Count - kept);
	}

	/// <summary>The number of the skin of an entity; -1 when it cannot be drawn with it.</summary>
	private int Find(Handle<Mesh> mesh, in SkinnedMesh skin, bool isShown, Assets<Mesh> meshes)
	{
		var boxes = _boxes.Of(mesh, meshes);
		// One with morph targets has a box without joints too.
		var hasJoints = boxes is not null && meshes.TryGet(mesh, out var with) && with.Joints is not null;
		if (!hasJoints || skin.InverseBindposes is not { } bindposes || skin.Joints is not { } joints || bindposes.Length != joints.Length || boxes!.Length > joints.Length)
		{
			// What else is wrong with a mesh is reported when it is sent.
			if (meshes.TryGet(mesh, out var source) && (hasJoints || source.Joints is null && source.JointWeights is null))
				Report(mesh, hasJoints ? boxes!.Length : -1, skin.InverseBindposes?.Length ?? -1, skin.Joints?.Length ?? -1);
			return -1;
		}
		return Use(new(bindposes, joints, 0, joints.Length), isShown);
	}

	/// <summary>As <see cref="Find"/>, of one with a face and no <see cref="SkinnedMesh"/>.</summary>
	private int FindOwn(Handle<Mesh> mesh, ulong entity, bool isShown, Assets<Mesh> meshes)
	{
		if (!meshes.TryGet(mesh, out var source))
			return -1;
		if (source.MorphTargets is not { Length: > 0 })
		{
			if (_reported.Add((mesh, 0, 0, 0)))
				_device.Errors.Add(GpuMeshes.NameOf(mesh), $"It is not drawn: it has a {nameof(MeshMorphWeights)}, but no {nameof(Mesh)}.{nameof(Mesh.MorphTargets)}.");
			return -1;
		}
		return _boxes.Of(mesh, meshes) is { } boxes ? Use(new(null, null, entity, boxes.Length), isShown) : -1;
	}

	private int Use(Key key, bool isShown)
	{
		ref var number = ref CollectionsMarshal.GetValueRefOrAddDefault(_numbers, key, out var isThere);
		if (!isThere)
		{
			number = _skins.Count;
			_skins.Add(new() { Key = key });
		}
		ref var found = ref CollectionsMarshal.AsSpan(_skins)[number];
		found.IsUsed = true;
		found.IsShown |= isShown;
		return number;
	}

	private void Report(Handle<Mesh> mesh, int needed, int bindposes, int joints)
	{
		if (!_reported.Add((mesh, needed, bindposes, joints)))
			return;
		var wrong = bindposes < 0 || joints < 0 ? $"its {nameof(SkinnedMesh)} has no {(joints < 0 ? nameof(SkinnedMesh.Joints) : nameof(SkinnedMesh.InverseBindposes))}"
			: bindposes != joints ? $"its {nameof(SkinnedMesh)} has {bindposes} {nameof(SkinnedMesh.InverseBindposes)} but {joints} {nameof(SkinnedMesh.Joints)}"
			: needed < 0 ? $"it has a {nameof(SkinnedMesh)}, but no {nameof(Mesh)}.{nameof(Mesh.Joints)}"
			: $"it needs the joint {needed - 1}, counted from 0, but its {nameof(SkinnedMesh)} has {joints} {nameof(SkinnedMesh.Joints)}";
		_device.Errors.Add(GpuMeshes.NameOf(mesh), $"It is not drawn: {wrong}.");
	}

	private void Compute(int part, int parts)
	{
		var skins = CollectionsMarshal.AsSpan(_skins);
		var matrices = _matrices.Items;
		JointWorlds joints = new(_world);
		var end = (int)((long)skins.Length * (part + 1) / parts);
		for (var i = (int)((long)skins.Length * part / parts); i < end; i++)
		{
			ref var skin = ref skins[i];
			if (skin.IsShown)
				Compute(ref skin, matrices, ref joints);
		}
	}

	private void Compute(ref Skin skin, Span<MeshInstance> matrices, ref JointWorlds joints)
	{
		var now = matrices.Slice(skin.First, skin.Key.Count);
		if (skin.Key is not { Joints: { } ids, InverseBindposes: { } bindposes })
		{
			if (!joints.TryGet(skin.Key.Entity, out var world))
				return;
			now.Fill(new(world));
		}
		else
		{
			for (var i = 0; i < now.Length; i++)
			{
				// No error: a character is despawned in any order.
				if (!joints.TryGet(ids[i], out var at))
					return;
				now[i] = new(bindposes[i] * at);
			}
		}
		skin.Fits = true;
		skin.IsMirrored = now.Length > 0 && now[0].IsMirrored;
		if (!_hasBefore)
			return;
		if (skin.Frame == _prepasses.Frame - 1)
		{
			skin.Before = _count + skin.First;
			var last = _last.AsSpan(skin.LastFirst, now.Length);
			var before = matrices.Slice(skin.Before, now.Length);
			// Where it is, when it was nowhere.
			for (var i = 0; i < now.Length; i++)
				before[i] = CullBounds.IsFinite(last[i]) ? last[i] : now[i];
		}
		skin.Frame = _prepasses.Frame;
	}

	private void Upload()
	{
		var before = Buffer;
		_matrices.Upload(_device);
		if (Buffer != before)
			Version++;
	}

	public void Dispose() => _matrices.Dispose();
}
