using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>
/// Component beside a <see cref="Mesh3d"/>: bends the mesh, which has to have <see cref="Mesh.Joints"/>, by other entities, its joints. Where the mesh is depends on them alone:
/// the <see cref="Transform"/> of its own entity does not move it. While a joint is gone or has no <see cref="GlobalTransform"/> the mesh is not drawn. Its <see cref="Aabb"/>
/// follows the joints.
/// </summary>
/// <remarks>
/// Entities with the same two arrays share their place on the GPU, so give the same ones to all meshes of a character. To change something, set another array, and do not write into one that is in use.
/// Arrays that do not fit each other or the mesh are reported, once, and the mesh is not drawn.
/// </remarks>
public struct SkinnedMesh
{
	/// <summary>For each joint, from the space of the mesh to that of the joint, as they were when the mesh was bound to it.</summary>
	public Matrix4x4[] InverseBindposes;
	/// <summary>The entities that are the joints, as many as there are <see cref="InverseBindposes"/>. <see cref="Mesh.Joints"/> are their places in it.</summary>
	public ulong[] Joints;
}

/// <summary>Finds where joints are, for one part of the work: what is found last is kept, as the joints of a character are mostly of one archetype.</summary>
internal ref struct JointWorlds(World world)
{
	private Archetype? _archetype;
	private Span<GlobalTransform> _worlds;

	/// <summary>False when the entity is gone or is nowhere.</summary>
	public bool TryGet(ulong joint, out Matrix4x4 at)
	{
		at = default;
		if (!world.TryGetRow(joint, out var archetype, out var row))
			return false;
		if (archetype != _archetype)
		{
			_archetype = archetype;
			_worlds = QueryRows.Column<GlobalTransform>(archetype);
		}
		if (_worlds.IsEmpty)
			return false;
		at = _worlds[row].Value;
		return true;
	}
}

/// <summary>For each joint of a mesh the box around the vertices that it moves, and for each morph target how far it moves them, computed again when the mesh changes.</summary>
internal sealed class JointBoxes
{
	// By the index of the mesh, with the version they are of.
	private readonly List<(ulong Version, Aabb[]? Boxes, (Vector3 Min, Vector3 Max)[] Moves)> _computed = [];

	/// <summary>
	/// By the number of the joint, up to the last one that the mesh needs; one that moves nothing has half extents below 0. A mesh that has morph targets and no joints hangs on the first one, as
	/// it does on the GPU. Null when the mesh is not there or has neither, or not as many joints as positions. Any thread may ask again for what one has asked for since the mesh changed.
	/// </summary>
	public Aabb[]? Of(Handle<Mesh> handle, Assets<Mesh> meshes)
	{
		if (!meshes.TryGet(handle, out var mesh))
			return null;

		var index = (int)handle.Index;
		while (_computed.Count <= index)
			_computed.Add(default);
		var version = meshes.Version(handle);
		if (_computed[index].Version != version)
			_computed[index] = (version, Around(mesh), [.. (mesh.MorphTargets ?? []).Select(MovesOf)]);
		return _computed[index].Boxes;
	}

	/// <summary>For each morph target the smallest and the largest difference of a position on each axis, 0 among them. Empty where <see cref="Of"/> is null.</summary>
	public ReadOnlySpan<(Vector3 Min, Vector3 Max)> MovesOf(Handle<Mesh> handle, Assets<Mesh> meshes) => Of(handle, meshes) is null ? default : _computed[(int)handle.Index].Moves;

	// One that is missing is reported when the mesh is sent.
	private static (Vector3 Min, Vector3 Max) MovesOf(MorphTarget? target)
	{
		var (min, max) = (Vector3.Zero, Vector3.Zero);
		foreach (var position in target?.Positions ?? [])
		{
			var move = MorphDifference.Finite(position);
			(min, max) = (Vector3.Min(min, move), Vector3.Max(max, move));
		}
		return (min, max);
	}

	private static Aabb[]? Around(Mesh mesh)
	{
		if (mesh.Positions is not { } positions)
			return null;
		List<(Vector3 Min, Vector3 Max)> corners = [];
		if (mesh is { Joints: null, JointWeights: null, MorphTargets.Length: > 0 })
		{
			foreach (var position in positions)
				Add(0, ushort.MaxValue, position);
			return Boxes();
		}
		if (mesh.Joints is not { } joints || mesh.JointWeights is not { } weights || joints.Length != positions.Length || weights.Length != positions.Length)
			return null;

		for (var i = 0; i < positions.Length; i++)
		{
			var moved = MeshJoints.Of(joints[i], weights[i]);
			Add(moved.Joints.A, moved.WeightA, positions[i]);
			Add(moved.Joints.B, moved.WeightB, positions[i]);
			Add(moved.Joints.C, moved.WeightC, positions[i]);
			Add(moved.Joints.D, moved.WeightD, positions[i]);
		}
		return Boxes();

		// Halved first: the size of a box may be more than a float holds.
		Aabb[] Boxes() => [.. corners.Select(box => box.Min.X <= box.Max.X ? new Aabb { Center = box.Min / 2 + box.Max / 2, HalfExtents = box.Max / 2 - box.Min / 2 } : new() { HalfExtents = new(-1) })];

		void Add(ushort joint, ushort weight, Vector3 position)
		{
			if (weight == 0)
				return;
			while (corners.Count <= joint)
				corners.Add((new(float.PositiveInfinity), new(float.NegativeInfinity)));
			// The triangles of a position that is none do not show; the others do.
			if (CullBounds.IsFinite(position))
				corners[joint] = (Vector3.Min(corners[joint].Min, position), Vector3.Max(corners[joint].Max, position));
		}
	}
}

/// <summary>
/// Keeps the <see cref="Aabb"/> of each <see cref="SkinnedMesh"/>, as the DynamicSkinnedMeshBounds of Bevy: around the boxes of its joints where these are. With a <see cref="MeshMorphWeights"/>, with
/// or without a skin, it has room for all that the targets move: Bevy leaves the box of the resting mesh, so that a face vanishes at the edge of the screen.
/// </summary>
internal sealed class SkinBounds
{
	// Of the volume of the axes of an entity, each divided by its largest number: with less they are taken to lie in a plane. Below a parent that is flat, rounding leaves some 1e-7 instead of 0, and
	// the error of an inverse is that divided by the volume. Of 4,000 turned bars, 2 long, none missed its box by more than 0.0015 with this limit, but by 0.02 with 1e-6 and by 2.5 with 1e-7.
	// That is with both joints below the flat parent; with joints anywhere it was 0.021 at a height of 1e-6.
	private const float Flattest = 1e-5f;

	private readonly JointBoxes _boxes;
	private readonly QueryRows _walk = new();
	private readonly Action<int, int> _place;
	private World _world = null!;
	private Assets<Mesh> _meshes = null!;

	private SkinBounds(JointBoxes boxes) => (_boxes, _place) = (boxes, Place);

	/// <summary>Right after the system that writes the other boxes.</summary>
	public static void AddTo(App app, JointBoxes boxes)
	{
		var bounds = new SkinBounds(boxes);
		app.AddSystem((
			Query<Data<Read<Mesh3d>, Read<SkinnedMesh>, Read<MeshMorphWeights>, Read<GlobalTransform>, Aabb>,
				Filter<Optional<SkinnedMesh>, Optional<MeshMorphWeights>, Or<With<SkinnedMesh>, With<MeshMorphWeights>>>> bent,
			// Of the joints.
			Query<View<GlobalTransform>> _,
			Query<View<MorphWeights>> _,
			Res<Assets<Mesh>> meshes) => bounds.Run(app, bent.Inner, meshes.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).Chain().After(TransformSystems.Propagate).After(MorphWeightsPlugin.Separated).Before(VisibilitySystems.Check).Build();
	}

	private void Run(App app, TinyEcs.Query bent, Assets<Mesh> meshes)
	{
		(_world, _meshes) = (app.GetWorld(), meshes);
		_walk.Match(bent);
		var work = 0;
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			var hasFace = With<MeshMorphWeights>.Matches(archetype);
			// Before the parts, which then only look them up.
			foreach (ref readonly var mesh in QueryRows.Column<Mesh3d>(archetype).Slice(first, count))
				work += (_boxes.Of(mesh.Mesh, meshes)?.Length ?? 0) + (hasFace ? _boxes.MovesOf(mesh.Mesh, meshes).Length : 0);
		}
		app.RunParts(_place, app.PartsFor(work));
	}

	private void Place(int part, int parts)
	{
		JointWorlds joints = new(_world);
		foreach (var (archetype, first, count) in _walk.Of(part, parts))
		{
			var meshes = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			OptionalColumn<SkinnedMesh> skins = new(archetype, first);
			OptionalColumn<MeshMorphWeights> faces = new(archetype, first);
			var worlds = QueryRows.Column<GlobalTransform>(archetype).Slice(first, count);
			var boxes = QueryRows.Column<Aabb>(archetype).Slice(first, count);
			for (var i = 0; i < count; i++)
			{
				var mesh = meshes[i].Mesh;
				var moves = faces[i].IsValid() ? Moves(_boxes.MovesOf(mesh, _meshes), MorphLists.WeightsOf(_world, faces[i].Ref, archetype, first + i)) : default;
				boxes[i] = skins[i].IsValid() ? Around(_boxes.Of(mesh, _meshes), moves, skins[i].Ref, worlds[i].Value, ref joints) : Around(_boxes.Of(mesh, _meshes), moves);
			}
		}
	}

	/// <summary>The box around how far a vertex can be moved by all targets together, 0 in it: what a box grows by, before joints move it.</summary>
	private static Aabb Moves(ReadOnlySpan<(Vector3 Min, Vector3 Max)> targets, ReadOnlySpan<float> weights)
	{
		var (min, max) = (Vector3.Zero, Vector3.Zero);
		for (var i = 0; i < Math.Min(targets.Length, weights.Length); i++)
		{
			var weight = weights[i];
			if (weight == 0 || !float.IsFinite(weight))
				continue;
			// Below 0 the sides change.
			var (from, to) = weight > 0 ? targets[i] : (targets[i].Max, targets[i].Min);
			(min, max) = (min + from * weight, max + to * weight);
		}
		return new() { Center = (min + max) / 2, HalfExtents = (max - min) / 2 };
	}

	/// <summary>Of one that has no skin: all of it is where its entity is.</summary>
	private static Aabb Around(ReadOnlySpan<Aabb> boxes, in Aabb moves)
	{
		Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
		foreach (ref readonly var box in boxes)
		{
			if (box.HalfExtents.X >= 0)
				(min, max) = (Vector3.Min(min, box.Center - box.HalfExtents), Vector3.Max(max, box.Center + box.HalfExtents));
		}
		return Checked(new() { Center = (min + max) / 2 + moves.Center, HalfExtents = (max - min) / 2 + moves.HalfExtents }, default);
	}

	// Also what has nothing in it is no number.
	private static Aabb Checked(in Aabb box, in Matrix4x4 world) => CullBounds.IsTooFar(new(world), box) ? Aabb.Everywhere : box;

	// In the space of the entity. Everywhere when that is not known or too large to be computed with, and for what is not drawn.
	private static Aabb Around(ReadOnlySpan<Aabb> boxes, in Aabb moves, in SkinnedMesh skin, in Matrix4x4 world, ref JointWorlds joints)
	{
		if (skin.InverseBindposes is not { } bindposes || skin.Joints is not { } ids || boxes.Length > Math.Min(bindposes.Length, ids.Length) || !TryInvertAxes(new(world), out var fromWorld))
			return Aabb.Everywhere;

		Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
		for (var i = 0; i < boxes.Length; i++)
		{
			ref readonly var box = ref boxes[i];
			if (box.HalfExtents.X < 0)
				continue;
			if (!joints.TryGet(ids[i], out var at))
				return Aabb.Everywhere;
			// Seen from the entity: far from the middle of the world its own place would be most of the error.
			at.Translation -= world.Translation;
			var moved = new MeshInstance(bindposes[i] * at * fromWorld);
			var center = moved.Transform(box.Center + moves.Center);
			var reach = box.HalfExtents + moves.HalfExtents;
			var half = Vector3.Abs(moved.XAxis) * reach.X + Vector3.Abs(moved.YAxis) * reach.Y + Vector3.Abs(moved.ZAxis) * reach.Z;
			// The smaller one of a number and none is none, which stays so to the end.
			(min, max) = (Vector3.Min(min, center - half), Vector3.Max(max, center + half));
		}
		return Checked(new() { Center = (min + max) / 2, HalfExtents = (max - min) / 2 }, world);
	}

	// Not Matrix4x4.Invert, which only refuses a determinant of 0: one that rounding left gives an inverse of any numbers, and that of small or large axes is none that a float holds.
	private static bool TryInvertAxes(in MeshInstance world, out Matrix4x4 inverse)
	{
		static float Largest(Vector3 axis) => MathF.Max(MathF.Abs(axis.X), MathF.Max(MathF.Abs(axis.Y), MathF.Abs(axis.Z)));
		var (sizeX, sizeY, sizeZ) = (Largest(world.XAxis), Largest(world.YAxis), Largest(world.ZAxis));
		Vector3 x = world.XAxis / sizeX, y = world.YAxis / sizeY, z = world.ZAxis / sizeZ;
		var volume = Vector3.Dot(Vector3.Cross(x, y), z);
		Vector3 toX = Vector3.Cross(y, z) / volume / sizeX, toY = Vector3.Cross(z, x) / volume / sizeY, toZ = Vector3.Cross(x, y) / volume / sizeZ;
		inverse = new(toX.X, toY.X, toZ.X, 0, toX.Y, toY.Y, toZ.Y, 0, toX.Z, toY.Z, toZ.Z, 0, 0, 0, 0, 1);
		// False too when it is no number.
		return MathF.Abs(volume) > Flattest;
	}
}
