using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>Which meshes a ray can hit, by what is known of them since the last <see cref="VisibilitySystems.Check"/>.</summary>
public enum RayCastVisibility : byte
{
	/// <summary>Those that some camera sees.</summary>
	VisibleInView,
	/// <summary>Those that are not hidden, in view or not.</summary>
	Visible,
	/// <summary>All, also what is hidden.</summary>
	Any,
}

/// <summary>What <see cref="MeshRayCast"/> looks for. The default is the nearest mesh that a camera sees.</summary>
public struct MeshRayCastSettings
{
	/// <summary>Which meshes can be hit.</summary>
	public RayCastVisibility Visibility;
	/// <summary>Whether an entity can be hit; null for all. Asked before its triangles are looked at.</summary>
	public Func<ulong, bool>? Filter;
	/// <summary>
	/// Whether the ray ends at an entity that it hit; null for always, which gives the nearest hit alone. One that is always false gives all, and is slower, as nothing behind a hit can be skipped.
	/// </summary>
	public Func<ulong, bool>? EarlyExitTest;
}

/// <summary>
/// System parameter: casts rays at the triangles of every <see cref="Mesh3d"/>, where it was last drawn, bent by its <see cref="SkinnedMesh"/> and with its
/// <see cref="MeshMorphWeights"/>. Each triangle is hit from the sides that the <see cref="IMaterial{T}.CullMode"/> of its material shows; what a mask or a
/// translucent material leaves out counts as there. Not of <see cref="Mesh2d"/> and sprites.
/// </summary>
/// <remarks>
/// Entities are where <see cref="TransformSystems.Propagate"/> last put them: in <see cref="Stage.Update"/> where they were in the last frame. A mesh that has just been spawned
/// is not hit before its first <see cref="Stage.PostUpdate"/>. A mesh whose <see cref="Mesh.Positions"/> are gone is not hit, though its copy on the GPU is still drawn.
/// </remarks>
public sealed class MeshRayCast : CompositeSystemParam
{
	private readonly Query<View<Mesh3d, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb, RenderLayers>, Optional<RenderLayers>> _entities;
	private readonly Res<Assets<Mesh>> _meshes;
	private readonly ResMut<MeshCaster> _caster;
	private World _world = null!;

	/// <summary>For the scheduler: it is a parameter of a system.</summary>
	public MeshRayCast()
	{
		_entities = Add(new Query<View<Mesh3d, GlobalTransform, InheritedVisibility, ViewVisibility, Aabb, RenderLayers>, Optional<RenderLayers>>());
		_meshes = Add(new Res<Assets<Mesh>>());
		_caster = Add(new ResMut<MeshCaster>());
		// Read by row, not through these.
		Add(new Query<View<SkinnedMesh>>());
		Add(new Query<View<MeshMorphWeights>>());
		Add(new Query<View<MorphWeights>>());
		Add(new Query<View<VisibilityRange>>());
	}

	/// <inheritdoc/>
	public override void Initialize(App app)
	{
		_world = app.GetWorld();
		MeshCaster.Of(app);
		base.Initialize(app);
	}

	/// <inheritdoc/>
	public override SystemParamAccess GetAccess()
	{
		var access = base.GetAccess();
		access.ReadResources.UnionWith(MeshCaster.ReadOfMaterials);
		return access;
	}

	/// <summary>Finds the nearest mesh that a camera sees; empty when there is none.</summary>
	/// <inheritdoc cref="CastRay(in Ray3d, MeshRayCastSettings)"/>
	public ReadOnlySpan<(ulong Entity, RayMeshHit Hit)> CastRay(scoped in Ray3d ray) => CastRay(ray, default);

	/// <summary>Finds the meshes on a ray, the nearest one first, each once and where the ray meets it first.</summary>
	/// <param name="ray">In the world, such as <see cref="Camera.ViewportToWorld(in GlobalTransform, Vector2)"/> gives. One without a direction hits nothing.</param>
	/// <param name="settings">What to look for.</param>
	/// <returns>Good until the next cast of any system.</returns>
	public ReadOnlySpan<(ulong Entity, RayMeshHit Hit)> CastRay(scoped in Ray3d ray, MeshRayCastSettings settings)
		=> _caster.Value.Cast(_world, _entities.Inner, _meshes.Value, ray, settings, new() { Length = float.PositiveInfinity });

	/// <summary>The same for what one camera shows.</summary>
	internal ReadOnlySpan<(ulong Entity, RayMeshHit Hit)> CastRay(scoped in Ray3d ray, MeshRayCastSettings settings, scoped in MeshCaster.Limits limits)
		=> _caster.Value.Cast(_world, _entities.Inner, _meshes.Value, ray, settings, limits);
}

/// <summary>Resource: what <see cref="MeshRayCast"/> keeps between casts, and the room that it works in.</summary>
internal sealed class MeshCaster
{
	/// <summary>What a camera does not show is not hit.</summary>
	public struct Limits
	{
		public RenderLayers? Layers;
		public Frustum? Frustum;
		public Vector3? Eye;
		public float Length;
	}

	private struct Candidate
	{
		public ulong Entity;
		public Archetype Archetype;
		public int Row;
		public float Near;
	}

	/// <summary>Knows the sides that the materials of one type show.</summary>
	private abstract class Sides
	{
		/// <summary>Null when the entity has none of the type, or one that is gone.</summary>
		public abstract CullMode? Of(Archetype archetype, int row);
	}

	private sealed class Sides<T>(Assets<T> materials) : Sides where T : struct, IMaterial<T>
	{
		// By the index of the material, with the version it is of: one that leaves out CullMode is boxed to be asked.
		private readonly List<(ulong Version, CullMode Cull)> _known = [];

		public override CullMode? Of(Archetype archetype, int row)
		{
			if (QueryRows.Column<MeshMaterial3d<T>>(archetype) is not { IsEmpty: false } column || !materials.TryGet(column[row].Material, out var material))
				return null;
			var index = (int)column[row].Material.Index;
			while (_known.Count <= index)
				_known.Add(default);
			var version = materials.Version(column[row].Material);
			if (_known[index].Version != version)
				_known[index] = (version, ((IMaterial<T>)material).CullMode);
			return _known[index].Cull;
		}
	}

	// Of all apps: the scheduler asks a parameter before it knows its app, and too much only keeps two systems apart.
	private static Type[] s_readOfMaterials = [];

	/// <summary>What is read to know the sides of materials.</summary>
	public static IEnumerable<Type> ReadOfMaterials => s_readOfMaterials;

	private readonly RayMeshes _rayMeshes = new();
	private readonly List<Sides> _sides = [];
	private readonly QueryRows _walk = new();
	private readonly List<Candidate> _candidates = [];
	private readonly List<(ulong Entity, RayMeshHit Hit)> _hits = [];
	private readonly List<Vector3> _moved = [];
	private readonly List<MeshInstance> _matrices = [];
	private readonly List<(Vector3[] Positions, Vector3[]? Normals, float Weight)> _targets = [];

	/// <summary>That of an app, which gets one when it has none.</summary>
	public static MeshCaster Of(App app)
	{
		if (!app.HasResource<MeshCaster>())
			app.AddResource(new MeshCaster());
		return app.GetResource<MeshCaster>();
	}

	/// <summary>Makes the sides of a type of material known.</summary>
	public static void AddMaterial<T>(App app) where T : struct, IMaterial<T>
	{
		Of(app)._sides.Add(new Sides<T>(app.GetResource<Assets<T>>()));
		Type[] before, after;
		do
		{
			before = s_readOfMaterials;
			after = [.. before.Union([typeof(Assets<T>), typeof(MeshMaterial3d<T>)])];
		}
		while (Interlocked.CompareExchange(ref s_readOfMaterials, after, before) != before);
	}

	public ReadOnlySpan<(ulong Entity, RayMeshHit Hit)> Cast(World world, TinyEcs.Query entities, Assets<Mesh> meshes, Ray3d ray, scoped in MeshRayCastSettings settings, scoped in Limits limits)
	{
		_hits.Clear();
		_rayMeshes.Trim(meshes);
		ray.Direction = RayMath.OrZero(ray.Direction);
		if (ray.Direction == default || !CullBounds.IsFinite(ray.Origin))
			return default;
		FindCandidates(entities, ray, settings.Visibility, limits);

		// Nothing behind it is asked for.
		var end = limits.Length;
		foreach (ref readonly var candidate in CollectionsMarshal.AsSpan(_candidates))
		{
			if (candidate.Near > end)
				break;
			var box = QueryRows.Column<Aabb>(candidate.Archetype)[candidate.Row];
			var at = QueryRows.Column<GlobalTransform>(candidate.Archetype)[candidate.Row].Value;
			if (limits.Frustum is { } frustum && !With<NoFrustumCulling>.Matches(candidate.Archetype) && !frustum.Intersects(box, at)
				|| settings.Filter is { } filter && !filter(candidate.Entity)
				|| _rayMeshes.Of(QueryRows.Column<Mesh3d>(candidate.Archetype)[candidate.Row].Mesh, meshes) is not { } mesh
				|| !TryHit(world, mesh, candidate, at, ray, end, out var hit))
				continue;
			_hits.Add((candidate.Entity, hit));
			if (settings.EarlyExitTest is not { } ends || ends(candidate.Entity))
				end = hit.Distance;
		}

		_hits.Sort(static (a, b) => a.Hit.Distance.CompareTo(b.Hit.Distance));
		while (_hits.Count > 0 && _hits[^1].Hit.Distance > end)
			_hits.RemoveAt(_hits.Count - 1);
		if (settings.EarlyExitTest is null && _hits.Count > 1)
			_hits.RemoveRange(1, _hits.Count - 1);
		return CollectionsMarshal.AsSpan(_hits);
	}

	// By their boxes, the nearest one first.
	private void FindCandidates(TinyEcs.Query entities, in Ray3d ray, RayCastVisibility visibility, in Limits limits)
	{
		_candidates.Clear();
		var inverse = Vector3.One / ray.Direction;
		_walk.Match(entities);
		foreach (var (archetype, first, count) in _walk.Of(0, 1))
		{
			var worlds = QueryRows.Column<GlobalTransform>(archetype).Slice(first, count);
			var boxes = QueryRows.Column<Aabb>(archetype).Slice(first, count);
			var seen = QueryRows.Column<ViewVisibility>(archetype).Slice(first, count);
			var shown = QueryRows.Column<InheritedVisibility>(archetype).Slice(first, count);
			OptionalColumn<RenderLayers> layers = new(archetype, first);
			OptionalColumn<VisibilityRange> ranges = new(archetype, first);
			for (var i = 0; i < count; i++)
			{
				if (visibility == RayCastVisibility.VisibleInView ? !seen[i].Value : visibility == RayCastVisibility.Visible && !shown[i].Value)
					continue;
				if (limits.Layers is { } visible && !visible.Intersects(layers[i].IsValid() ? layers[i].Ref : new()))
					continue;
				if (limits.Eye is { } eye && ranges[i].IsValid() && !ranges[i].Ref.IsVisibleFrom(eye, worlds[i].Value, boxes[i]))
					continue;
				if (RayMath.Meets(boxes[i], worlds[i].Value, ray.Origin, inverse, limits.Length, out var near))
					_candidates.Add(new() { Entity = archetype.EntityIdAt(first + i), Archetype = archetype, Row = first + i, Near = near });
			}
		}
		_candidates.Sort(static (a, b) => a.Near.CompareTo(b.Near));
	}

	private bool TryHit(World world, RayMesh mesh, in Candidate candidate, in Matrix4x4 at, in Ray3d ray, float end, out RayMeshHit hit)
	{
		var (archetype, row) = (candidate.Archetype, candidate.Row);
		CullMode? cull = null;
		foreach (var sides in _sides)
			cull ??= sides.Of(archetype, row);
		var hidden = cull ?? CullMode.Back;

		hit = default;
		_targets.Clear();
		var faces = QueryRows.Column<MeshMorphWeights>(archetype);
		if (!faces.IsEmpty)
		{
			var weights = MorphLists.WeightsOf(world, faces[row], archetype, row);
			var targets = mesh.Mesh.MorphTargets ?? [];
			for (var i = 0; i < Math.Min(weights.Length, targets.Length); i++)
			{
				if (weights[i] != 0 && float.IsFinite(weights[i]))
					_targets.Add((targets[i].Positions ?? [], targets[i].Normals, weights[i]));
			}
		}

		if (QueryRows.Column<SkinnedMesh>(archetype) is { IsEmpty: false } skins)
			return TryFindJoints(world, mesh, skins[row], ray.Origin) && TryHitBent(mesh, ray, hidden, end, out hit);
		// Without targets it is not drawn, which is reported there.
		if (!faces.IsEmpty && mesh.Mesh.MorphTargets is not { Length: > 0 })
			return false;
		if (_targets.Count == 0)
			return RayMath.TryHit(mesh, at, ray, hidden, end, _moved, out hit);
		_matrices.Clear();
		_matrices.Add(new(at));
		CollectionsMarshal.AsSpan(_matrices)[0].Origin -= ray.Origin;
		return TryHitBent(mesh, ray, hidden, end, out hit);
	}

	// From the mesh to where the joints are, seen from the ray. False where SkinMatrices does not draw it either.
	private bool TryFindJoints(World world, RayMesh mesh, in SkinnedMesh skin, Vector3 origin)
	{
		if (mesh.Mesh.Joints is null || skin.InverseBindposes is not { } bindposes || skin.Joints is not { } ids || bindposes.Length != ids.Length || mesh.JointCount > ids.Length)
			return false;
		JointWorlds joints = new(world);
		_matrices.Clear();
		for (var i = 0; i < ids.Length; i++)
		{
			if (!joints.TryGet(ids[i], out var at))
				return false;
			at.Translation -= origin;
			_matrices.Add(new(bindposes[i] * at));
		}
		return _matrices.Count > 0;
	}

	// As mesh3d_vertex of the shader has it: first the targets, then the joints.
	private bool TryHitBent(RayMesh mesh, in Ray3d ray, CullMode cull, float end, out RayMeshHit hit)
	{
		CollectionsMarshal.SetCount(_moved, mesh.Positions.Length);
		var moved = CollectionsMarshal.AsSpan(_moved);
		mesh.Positions.CopyTo(moved);
		foreach (var (positions, _, weight) in _targets)
		{
			for (var i = 0; i < Math.Min(moved.Length, positions.Length); i++)
				moved[i] += MorphDifference.Finite(positions[i]) * weight;
		}
		// One matrix alone is that of the entity, whatever joints the mesh has.
		if (_matrices.Count == 1)
		{
			var only = _matrices[0];
			for (var i = 0; i < moved.Length; i++)
				moved[i] = only.Transform(moved[i]);
		}
		else
		{
			var joints = mesh.Joints;
			for (var i = 0; i < moved.Length; i++)
				moved[i] = Bent(joints[i], moved[i]);
		}

		hit = default;
		var isMirrored = _matrices[0].IsMirrored;
		if (!mesh.TryHit(moved, Vector3.Zero, ray.Direction, isMirrored ? RayMath.Other(cull) : cull, end, out var inside))
			return false;
		hit = RayMath.Answer(mesh, ray, inside);
		var (a, b, c) = mesh.CornersOf(inside.Triangle);
		hit.Normal = RayMath.OrZero(NormalOf(mesh, a) * inside.Barycentric.X + NormalOf(mesh, b) * inside.Barycentric.Y + NormalOf(mesh, c) * inside.Barycentric.Z);
		if (hit.Normal == default)
			hit.Normal = RayMath.OrZero(RayMath.FaceOf(moved, (a, b, c))) * (isMirrored ? -1 : 1);
		return true;
	}

	private Vector3 Bent(in MeshJoints by, Vector3 position)
	{
		const float Whole = ushort.MaxValue;
		var matrices = CollectionsMarshal.AsSpan(_matrices);
		var sum = Vector3.Zero;
		if (by.WeightA > 0)
			sum += matrices[by.Joints.A].Transform(position) * (by.WeightA / Whole);
		if (by.WeightB > 0)
			sum += matrices[by.Joints.B].Transform(position) * (by.WeightB / Whole);
		if (by.WeightC > 0)
			sum += matrices[by.Joints.C].Transform(position) * (by.WeightC / Whole);
		if (by.WeightD > 0)
			sum += matrices[by.Joints.D].Transform(position) * (by.WeightD / Whole);
		return sum;
	}

	// Zero for a mesh without normals.
	private Vector3 NormalOf(RayMesh mesh, int vertex)
	{
		if (mesh.Mesh.Normals is not { } normals || vertex >= normals.Length)
			return default;
		var normal = normals[vertex];
		foreach (var (_, differences, weight) in _targets)
		{
			if (vertex < differences?.Length)
				normal += MorphDifference.Finite(differences[vertex]) * weight;
		}
		if (_matrices.Count == 1)
			return RayMath.OrZero(RayMath.NormalIn(_matrices[0], normal));
		var by = mesh.Joints[vertex];
		MeshInstance sum = default;
		Add(by.Joints.A, by.WeightA);
		Add(by.Joints.B, by.WeightB);
		Add(by.Joints.C, by.WeightC);
		Add(by.Joints.D, by.WeightD);
		return RayMath.OrZero(RayMath.NormalIn(sum, normal));

		void Add(ushort joint, ushort weight)
		{
			if (weight == 0)
				return;
			var (matrix, share) = (_matrices[joint], weight / (float)ushort.MaxValue);
			(sum.XAxis, sum.YAxis, sum.ZAxis) = (sum.XAxis + matrix.XAxis * share, sum.YAxis + matrix.YAxis * share, sum.ZAxis + matrix.ZAxis * share);
		}
	}
}
