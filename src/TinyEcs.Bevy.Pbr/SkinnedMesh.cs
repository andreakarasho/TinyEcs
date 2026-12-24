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

/// <summary>For each joint of a mesh the box around the vertices that it moves, computed again when the mesh changes.</summary>
internal sealed class JointBoxes
{
	// By the index of the mesh, with the version they are of.
	private readonly List<(ulong Version, Aabb[]? Boxes)> _computed = [];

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
			_computed[index] = (version, Around(mesh));
		return _computed[index].Boxes;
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

/// <summary>Keeps the <see cref="Aabb"/> of each <see cref="SkinnedMesh"/>, as the DynamicSkinnedMeshBounds of Bevy: around the boxes of its joints where these are.</summary>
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
			Query<Data<Read<Mesh3d>, Read<SkinnedMesh>, Read<GlobalTransform>, Aabb>, Empty> skinned,
			// Of the joints.
			Query<View<GlobalTransform>> _,
			Res<Assets<Mesh>> meshes) => bounds.Run(app, skinned.Inner, meshes.Value))
			.InStage(Stage.PostUpdate).InSet(VisibilitySystems.CalculateBounds).Chain().After(TransformSystems.Propagate).Before(VisibilitySystems.Check).Build();
	}

	private void Run(App app, TinyEcs.Query skinned, Assets<Mesh> meshes)
	{
		(_world, _meshes) = (app.GetWorld(), meshes);
		_walk.Match(skinned);
		var joints = 0;
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			// Before the parts, which then only look them up.
			foreach (ref readonly var mesh in QueryRows.Column<Mesh3d>(archetype).Slice(first, count))
				joints += _boxes.Of(mesh.Mesh, meshes)?.Length ?? 0;
		}
		app.RunParts(_place, app.PartsFor(joints));
	}

	private void Place(int part, int parts)
	{
		JointWorlds joints = new(_world);
		foreach (var (archetype, first, count) in _walk.Of(part, parts))
		{
			var meshes = QueryRows.Column<Mesh3d>(archetype).Slice(first, count);
			var skins = QueryRows.Column<SkinnedMesh>(archetype).Slice(first, count);
			var worlds = QueryRows.Column<GlobalTransform>(archetype).Slice(first, count);
			var boxes = QueryRows.Column<Aabb>(archetype).Slice(first, count);
			for (var i = 0; i < count; i++)
				boxes[i] = Around(_boxes.Of(meshes[i].Mesh, _meshes), skins[i], worlds[i].Value, ref joints);
		}
	}

	// In the space of the entity. Everywhere when that is not known or too large to be computed with, and for what is not drawn.
	private static Aabb Around(ReadOnlySpan<Aabb> boxes, in SkinnedMesh skin, in Matrix4x4 world, ref JointWorlds joints)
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
			var center = moved.Transform(box.Center);
			var half = Vector3.Abs(moved.XAxis) * box.HalfExtents.X + Vector3.Abs(moved.YAxis) * box.HalfExtents.Y + Vector3.Abs(moved.ZAxis) * box.HalfExtents.Z;
			// The smaller one of a number and none is none, which stays so to the end.
			(min, max) = (Vector3.Min(min, center - half), Vector3.Max(max, center + half));
		}
		Aabb around = new() { Center = (min + max) / 2, HalfExtents = (max - min) / 2 };
		// Without anything in it, it is none too.
		return CullBounds.IsTooFar(new(world), around) ? Aabb.Everywhere : around;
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
