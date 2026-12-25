using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

/// <summary>What is kept of a thing beside its matrix, as the shader takes it. All numbers are finite.</summary>
internal struct CullBounds
{
	/// <summary>In <see cref="Group"/>: whether it is left out where its box is not seen, whether it casts shadows, and whether it blends, which no camera takes from the table.</summary>
	public const uint Culled = 1u << 31, Casts = 1u << 30, Blends = 1u << 29;

	/// <summary>In <see cref="Group"/> too: whether it has a <see cref="VisibilityRange"/>, and whether that goes by the middle of its box.</summary>
	public const uint Ranged = 1u << 28, RangedByBox = 1u << 27;

	/// <summary>And whether <see cref="OcclusionCulling"/> leaves it alone, as it is drawn nearer than its box is.</summary>
	public const uint NeverHidden = 1u << 26;

	/// <summary>The bits of <see cref="Group"/> that are the number.</summary>
	public const uint Number = (1u << 26) - 1;

	/// <summary>The middle of its <see cref="Aabb"/>.</summary>
	public Vector3 Center;
	/// <summary>The <see cref="Number"/> of its group, and the flags.</summary>
	public uint Group;
	/// <summary>Of its <see cref="Aabb"/>.</summary>
	public Vector3 HalfExtents;
	/// <summary>Its <see cref="RenderLayers"/>; 0 is seen by nothing.</summary>
	public uint Layers;

	/// <param name="world">Where it is.</param>
	/// <param name="box">default without one.</param>
	/// <param name="isCulled">False too for a thing without an <see cref="Aabb"/>.</param>
	/// <param name="casts">Whether it casts shadows.</param>
	/// <param name="blends">Whether its material blends.</param>
	/// <param name="layers">None when it is hidden.</param>
	/// <param name="group">Its number in <see cref="MeshTable.Groups"/>.</param>
	/// <param name="more">Those of the other flags that it has.</param>
	public static CullBounds Of(in MeshInstance world, in Aabb box, bool isCulled, bool casts, bool blends, RenderLayers layers, int group, uint more = 0)
	{
		var (center, half) = (box.Center, box.HalfExtents);
		if (isCulled && IsTooFar(world, box))
		{
			isCulled = false;
			Vector3 c = Vector3.Abs(center), h = Vector3.Abs(half);
			// What is not a number is outside of everything.
			if (!box.IsEverywhere && (!IsFinite(world) || float.IsNaN(c.X + c.Y + c.Z + h.X + h.Y + h.Z)))
				layers.Mask = 0;
		}
		if (!isCulled)
			(center, half) = (IsFinite(center) ? center : default, IsFinite(half) ? half : default);
		return new()
		{
			Center = center,
			Group = (uint)group | more | (isCulled ? Culled : 0) | (casts ? Casts : 0) | (blends ? Blends : 0),
			HalfExtents = half,
			Layers = layers.Mask,
		};
	}

	/// <summary>Whether a number of a thing, or what <see cref="CullView.Sees(in CullBoxes)"/> makes of them, may be more than <see cref="CullView.Farthest"/>, or none. Of the matrix, <see cref="Of"/> asks nothing else.</summary>
	public static bool IsTooFar(in MeshInstance world, in Aabb box)
	{
		Vector3 x = Vector3.Abs(world.XAxis), y = Vector3.Abs(world.YAxis), z = Vector3.Abs(world.ZAxis), c = Vector3.Abs(box.Center), h = Vector3.Abs(box.HalfExtents);
		var sum = x + y + z + Vector3.Abs(world.Origin) + c + h + x * (c.X + h.X) + y * (c.Y + h.Y) + z * (c.Z + h.Z);
		// Not `>`: it may be no number.
		return !(sum.X + sum.Y + sum.Z <= CullView.Farthest);
	}

	// Not by their sum, as ExtractedLight.IsFinite: two that are finite may be infinite together.
	internal static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
	internal static bool IsFinite(in MeshInstance world) => IsFinite(world.XAxis) && IsFinite(world.YAxis) && IsFinite(world.ZAxis) && IsFinite(world.Origin);
}

/// <summary>What a camera or a shadow map sees, as the shader takes it: 128 bytes. All numbers are finite.</summary>
internal struct CullView
{
	/// <summary>No number of a thing that is culled is larger, nor what is computed of it: what is farther away than this is not told apart, and squares of it are still numbers.</summary>
	public const float Farthest = 1e15f;

	// What rounding may take from the numbers that a distance is made of, with some to spare: 24 times 2^-24, here and in Frustum together.
	// Without it a thing that touches a plane could be missing, or be there on one GPU and not on another.
	private const float Rounding = 4e-6f;

	[InlineArray(6)]
	private struct SixPlanes
	{
		private Vector4 _first;
	}

	// Of length 1, unlike those of Frustum.
	private SixPlanes _planes;
	private Vector3 _position;
	private float _range;
	// _wanted is what _asked has to be of the flags of CullBounds.
	private uint _layers, _asked, _wanted, _hasRange;

	public static CullView Of(in ExtractedView camera) => Of(camera.Frustum, camera.Layers, asked: CullBounds.Blends, wanted: 0);

	public static CullView Of(in ShadowView map)
	{
		var view = Of(map.Frustum, map.Layers, asked: CullBounds.Casts, wanted: CullBounds.Casts);
		// All that can be told apart is within a range that is larger.
		if (!map.IsOfCube || map.Range >= Farthest)
			return view;
		var position = CullBounds.IsFinite(map.Position) ? Vector3.Clamp(map.Position, new(-Farthest), new(Farthest)) : default;
		var size = Vector3.Abs(position);
		var range = float.IsFinite(map.Range) ? MathF.Min(MathF.Abs(map.Range), Farthest) : 0;
		// The slack for the numbers of the lamp. That for the numbers of a thing is taken from its distance, in Sees.
		(view._position, view._range, view._hasRange) = (position, range + Rounding * (range + size.X + size.Y + size.Z), 1);
		return view;
	}

	private static CullView Of(in Frustum frustum, RenderLayers layers, uint asked, uint wanted)
	{
		CullView view = new() { _layers = layers.Mask, _asked = asked, _wanted = wanted };
		for (var i = 0; i < 6; i++)
			view._planes[i] = PlaneOf(frustum.Planes[i]);
		return view;
	}

	private static Vector4 PlaneOf(Vector4 plane)
	{
		var normal = plane.AsVector3();
		// First by the largest: the square of a number may be too large or too small.
		var largest = MathF.Max(MathF.Max(MathF.Abs(normal.X), MathF.Abs(normal.Y)), MathF.Abs(normal.Z));
		// It does not depend on the place.
		if (largest == 0)
			return new(0, 0, 0, plane.W >= 0 ? Farthest : -Farthest);
		normal /= largest;
		var length = normal.Length();
		var w = plane.W / largest / length;
		// What is not a number has nothing on its inner side.
		if (!CullBounds.IsFinite(normal) || float.IsNaN(w))
			return new(0, 0, 0, -Farthest);
		// First without the slack: minus infinity and that would be no number.
		w = Math.Clamp(w, -Farthest, Farthest);
		return new(normal / length, Math.Clamp(w + Rounding * MathF.Abs(w), -Farthest, Farthest));
	}

	/// <summary>Whether it has a thing in it. Barely outside counts as inside, never the other way round.</summary>
	public readonly bool Sees(in MeshInstance world, in CullBounds bounds) => (Sees(CullBoxes.Of(new(in world), new(in bounds))) & 1) != 0;

	/// <summary>The same for up to eight things: a bit for each.</summary>
	public readonly uint Sees(in CullBoxes box)
	{
		var isAsked = ~Vector256.Equals(box.Layers & Vector256.Create(_layers), Vector256<uint>.Zero) & Vector256.Equals(box.Group & Vector256.Create(_asked), Vector256.Create(_wanted));

		var isInside = Vector256<float>.AllBitsSet;
		foreach (ref readonly var plane in (ReadOnlySpan<Vector4>)_planes)
		{
			var distance = box.CenterX * plane.X + box.CenterY * plane.Y + box.CenterZ * plane.Z + Vector256.Create(plane.W);
			var reach = Vector256.Abs(box.XAxisX * plane.X + box.XAxisY * plane.Y + box.XAxisZ * plane.Z)
				+ Vector256.Abs(box.YAxisX * plane.X + box.YAxisY * plane.Y + box.YAxisZ * plane.Z)
				+ Vector256.Abs(box.ZAxisX * plane.X + box.ZAxisY * plane.Y + box.ZAxisZ * plane.Z);
			isInside &= Vector256.GreaterThanOrEqual(distance + reach + box.Slack, Vector256<float>.Zero);
		}
		if (_hasRange != 0)
		{
			// Of the box around it that is not turned. The slack is for the numbers of the thing; that for those of the lamp is in _range already.
			var beyondX = Vector256.Max(Vector256.Abs(box.CenterX - Vector256.Create(_position.X)) - box.HalfX - box.Slack, Vector256<float>.Zero);
			var beyondY = Vector256.Max(Vector256.Abs(box.CenterY - Vector256.Create(_position.Y)) - box.HalfY - box.Slack, Vector256<float>.Zero);
			var beyondZ = Vector256.Max(Vector256.Abs(box.CenterZ - Vector256.Create(_position.Z)) - box.HalfZ - box.Slack, Vector256<float>.Zero);
			isInside &= Vector256.LessThanOrEqual(beyondX * beyondX + beyondY * beyondY + beyondZ * beyondZ, Vector256.Create(_range * _range));
		}

		var isCulled = ~Vector256.Equals(box.Group & Vector256.Create(CullBounds.Culled), Vector256<uint>.Zero);
		return (isAsked & (isInside.AsUInt32() | ~isCulled)).ExtractMostSignificantBits();
	}

	/// <summary>The things as the shaders of culling read them.</summary>
	public const string ThingsShader = """
		// CullBounds.
		struct Bounds {
			center: vec3f,
			group: u32,
			half_extents: vec3f,
			layers: u32,
		}

		// MeshInstance: four times three numbers without gaps, which vec3f would have.
		@group(0) @binding(1) var<storage, read> worlds: array<array<vec4f, 3>>;
		@group(0) @binding(2) var<storage, read> bounds: array<Bounds>;
		""";

	/// <summary>
	/// <see cref="Sees(in CullBoxes)"/> and <see cref="CullBoxes.Of"/> again, for one thing. The numbers are taken in the same order, and the slack is in the same places: change both.
	/// Only the last question comes first here, as nothing may be computed of a thing that is not culled: its numbers may be none.
	/// </summary>
	public const string SeesShader = ThingsShader + """


		const culled = 1u << 31u;
		const rounding = 4e-6;

		fn sees(view: u32, place: u32) -> bool {
			let group = bounds[place].group;
			if ((bounds[place].layers & tinyecs_culling.views[view].layers) == 0 || (group & tinyecs_culling.views[view].asked) != tinyecs_culling.views[view].wanted) {
				return false;
			}
			if ((group & culled) == 0) {
				return true;
			}

			let world = worlds[place];
			let x = world[0].xyz;
			let y = vec3f(world[0].w, world[1].xy);
			let z = vec3f(world[1].zw, world[2].x);
			let origin = world[2].yzw;
			let c = bounds[place].center;
			let h = bounds[place].half_extents;
			let center = x * c.x + y * c.y + z * c.z + origin;
			let x_axis = x * h.x;
			let y_axis = y * h.y;
			let z_axis = z * h.z;
			let half = abs(x_axis) + abs(y_axis) + abs(z_axis);
			// Of the numbers before they were added: together they may be small.
			let size = abs(x * c.x) + abs(y * c.y) + abs(z * c.z) + abs(origin) + half;
			let slack = (size.x + size.y + size.z) * rounding;

			for (var i = 0u; i < 6; i++) {
				let plane = tinyecs_culling.views[view].planes[i];
				let distance = dot(center, plane.xyz) + plane.w;
				let reach = abs(dot(x_axis, plane.xyz)) + abs(dot(y_axis, plane.xyz)) + abs(dot(z_axis, plane.xyz));
				if (distance + reach + slack < 0) {
					return false;
				}
			}
			if (tinyecs_culling.views[view].has_range != 0) {
				// Of the box around it that is not turned.
				let beyond = max(abs(center - tinyecs_culling.views[view].position) - half - slack, vec3f(0));
				let range = tinyecs_culling.views[view].range;
				return dot(beyond, beyond) <= range * range;
			}
			return true;
		}
		""";

	/// <summary>Whether a view is as far from a thing as the range of that says. The squares are compared, so that of two things in one place, one with a range that ends where that of the other begins, each view sees one.</summary>
	/// <param name="eye">Where the view is that the distance goes by, and 1, or 0 when there is none: that sees nothing with a range.</param>
	/// <param name="range">Of <see cref="MeshTable.Ranges"/>.</param>
	/// <param name="world">Where the thing is.</param>
	/// <param name="bounds">Of the same thing.</param>
	public static bool IsInRange(Vector4 eye, Vector4 range, in MeshInstance world, in CullBounds bounds)
	{
		if ((bounds.Group & CullBounds.Ranged) == 0)
			return true;
		var way = ((bounds.Group & CullBounds.RangedByBox) != 0 ? world.Transform(bounds.Center) : world.Origin) - eye.AsVector3();
		var distance = Vector3.Dot(way, way);
		return eye.W != 0 && distance >= range.X * range.X && distance < range.W * range.W;
	}

	/// <summary><see cref="IsInRange"/> again: change both. After <see cref="SeesShader"/>.</summary>
	public const string InRangeShader = """
		const ranged = 1u << 28u;
		const ranged_by_box = 1u << 27u;
		const group_number = (1u << 26u) - 1u;

		// MeshTable.Ranges, and behind them the eye of each view.
		@group(0) @binding(4) var<storage, read> ranges: array<vec4f>;

		fn is_in_range(view: u32, place: u32) -> bool {
			let group = bounds[place].group;
			if ((group & ranged) == 0) {
				return true;
			}
			let eye = ranges[tinyecs_culling.groups + view];
			let range = ranges[group & group_number];
			let world = worlds[place];
			var at = world[2].yzw;
			if ((group & ranged_by_box) != 0) {
				let c = bounds[place].center;
				at += world[0].xyz * c.x + vec3f(world[0].w, world[1].xy) * c.y + vec3f(world[1].zw, world[2].x) * c.z;
			}
			let way = at - eye.xyz;
			let distance = dot(way, way);
			return eye.w != 0 && distance >= range.x * range.x && distance < range.w * range.w;
		}
		""";

	/// <summary>What <see cref="Sees(in CullBoxes)"/> needs of up to eight things: the first part of the formula, which is the same for each view.</summary>
	internal struct CullBoxes
	{
		/// <summary>In the world: the middle, the axes from there to the sides, and half of the box around it that is not turned.</summary>
		public Vector256<float> CenterX, CenterY, CenterZ, XAxisX, XAxisY, XAxisZ, YAxisX, YAxisY, YAxisZ, ZAxisX, ZAxisY, ZAxisZ, HalfX, HalfY, HalfZ;
		/// <summary>What rounding may have taken.</summary>
		public Vector256<float> Slack;
		public Vector256<uint> Group, Layers;

		public static CullBoxes Of(ReadOnlySpan<MeshInstance> worlds, ReadOnlySpan<CullBounds> bounds)
		{
			// Turned round: a row for each number, with that of all things. What is not there is on no layer.
			const int Lanes = 8, OfWorld = 12, OfBounds = 8;
			Span<float> rows = stackalloc float[(OfWorld + OfBounds) * Lanes];
			for (var i = 0; i < worlds.Length; i++)
			{
				var world = MemoryMarshal.Cast<MeshInstance, float>(worlds.Slice(i, 1));
				for (var number = 0; number < world.Length; number++)
					rows[number * Lanes + i] = world[number];
				var bound = MemoryMarshal.Cast<CullBounds, float>(bounds.Slice(i, 1));
				for (var number = 0; number < bound.Length; number++)
					rows[(OfWorld + number) * Lanes + i] = bound[number];
			}
			var row = MemoryMarshal.Cast<float, Vector256<float>>(rows);
			Vector256<float> centerX = row[12], centerY = row[13], centerZ = row[14], halfX = row[16], halfY = row[17], halfZ = row[18];

			CullBoxes box;
			box.CenterX = row[0] * centerX + row[3] * centerY + row[6] * centerZ + row[9];
			box.CenterY = row[1] * centerX + row[4] * centerY + row[7] * centerZ + row[10];
			box.CenterZ = row[2] * centerX + row[5] * centerY + row[8] * centerZ + row[11];
			(box.XAxisX, box.XAxisY, box.XAxisZ) = (row[0] * halfX, row[1] * halfX, row[2] * halfX);
			(box.YAxisX, box.YAxisY, box.YAxisZ) = (row[3] * halfY, row[4] * halfY, row[5] * halfY);
			(box.ZAxisX, box.ZAxisY, box.ZAxisZ) = (row[6] * halfZ, row[7] * halfZ, row[8] * halfZ);
			box.HalfX = Vector256.Abs(box.XAxisX) + Vector256.Abs(box.YAxisX) + Vector256.Abs(box.ZAxisX);
			box.HalfY = Vector256.Abs(box.XAxisY) + Vector256.Abs(box.YAxisY) + Vector256.Abs(box.ZAxisY);
			box.HalfZ = Vector256.Abs(box.XAxisZ) + Vector256.Abs(box.YAxisZ) + Vector256.Abs(box.ZAxisZ);
			// Of the numbers before they were added: together they may be small.
			var sizeX = Vector256.Abs(row[0] * centerX) + Vector256.Abs(row[3] * centerY) + Vector256.Abs(row[6] * centerZ) + Vector256.Abs(row[9]) + box.HalfX;
			var sizeY = Vector256.Abs(row[1] * centerX) + Vector256.Abs(row[4] * centerY) + Vector256.Abs(row[7] * centerZ) + Vector256.Abs(row[10]) + box.HalfY;
			var sizeZ = Vector256.Abs(row[2] * centerX) + Vector256.Abs(row[5] * centerY) + Vector256.Abs(row[8] * centerZ) + Vector256.Abs(row[11]) + box.HalfZ;
			box.Slack = (sizeX + sizeY + sizeZ) * Rounding;
			(box.Group, box.Layers) = (row[15].AsUInt32(), row[19].AsUInt32());
			return box;
		}
	}
}

/// <summary>
/// Finds what each view sees of a <see cref="MeshTable"/>, in the order of the table, on the threads of the app. Five steps, each a method, that a
/// compute shader can do too: they only read what the step before has written, and nothing depends on which thread is first. The shader of each is behind it, and does
/// the same line by line, for <see cref="GpuCulling"/>: change both.
/// </summary>
internal sealed class CpuCulling
{
	// Things in a word of _bits, and words in a block.
	public const int WordSize = 32, BlockSize = 256;

	/// <summary><c>tinyecs::mesh_culling</c>: what all steps read. In them <c>id.x</c> is the word, block or group, and <c>id.y</c> the view.</summary>
	public const string Import = """
		const tinyecs_culling_word_size = 32u;
		const tinyecs_culling_block_size = 256u;

		// CullView.
		struct tinyecs_CullView {
			planes: array<vec4f, 6>,
			position: vec3f,
			range: f32,
			layers: u32,
			asked: u32,
			wanted: u32,
			has_range: u32,
		}

		struct tinyecs_Culling {
			things: u32,
			words: u32,
			blocks: u32,
			groups: u32,
			cameras: u32,
			views: array<tinyecs_CullView>,
		}

		@group(0) @binding(0) var<storage, read> tinyecs_culling: tinyecs_Culling;

		// Of a word in bits and ranks, and of a block in sums.
		fn tinyecs_culling_at(view: u32, word: u32) -> u32 {
			return view * tinyecs_culling.words + word;
		}

		fn tinyecs_culling_sum_at(view: u32, block: u32) -> u32 {
			return view * (tinyecs_culling.blocks + 1) + block;
		}
		""";

	private readonly Action<int, int> _mark, _rank, _write, _drawParts;
	private MeshTable _table = new();
	private List<CullView> _views = [];
	private List<Vector4> _eyes = [];
	private GpuBuffer<MeshInstance> _instances = null!, _before = null!;
	private int _cameras, _words, _blocks;
	// By view and word: a bit for each thing that is seen; and how many are set before the word in its block.
	private uint[] _bits = [];
	private int[] _ranks = [];
	// By view and block: how many there are, and from Sum on where they begin in the results. One more for each view: where these end.
	private int[] _sums = [];
	// By view and group.
	private (int First, int Count)[] _draws = [];

	private static readonly List<Vector4> s_noEyes = [];

	public CpuCulling() => (_mark, _rank, _write, _drawParts) = (Mark, Rank, Write, Draws);

	/// <summary>
	/// Finds what each view sees, one view after another. The first <paramref name="cameras"/> views get their places in <paramref name="before"/>
	/// too, the same as in <paramref name="instances"/>: of plain meshes the 3D cameras while one of them has a prepass, else none; of bent ones, for which it says where their joints are,
	/// all views. What was in the two is gone. The <paramref name="eyes"/> of the views, as <see cref="CullView.IsInRange"/> has them, are for what has a range: without any there need be none.
	/// </summary>
	public void Run(App game, MeshTable table, List<CullView> views, int cameras, GpuBuffer<MeshInstance> instances, GpuBuffer<MeshInstance> before, List<Vector4>? eyes = null)
	{
		(_table, _views, _eyes, _cameras, _instances, _before) = (table, views, eyes ?? s_noEyes, cameras, instances, before);
		_words = (table.Count + WordSize - 1) / WordSize;
		_blocks = (_words + BlockSize - 1) / BlockSize;
		Reserve(ref _bits, views.Count * _words);
		Reserve(ref _ranks, views.Count * _words);
		Reserve(ref _sums, views.Count * (_blocks + 1));
		Reserve(ref _draws, views.Count * table.Groups.Count);

		var parts = game.PartsFor(table.Count);
		game.RunParts(_mark, parts);
		// Of a word this takes as long as the rest does of a thing, or less.
		game.RunParts(_rank, game.PartsFor(views.Count * _words / WordSize));
		Sum();
		instances.Clear();
		instances.AddRange(EndOf(views.Count));
		before.Clear();
		before.AddRange(EndOf(cameras));
		game.RunParts(_write, parts);
		game.RunParts(_drawParts, game.PartsFor(views.Count * table.Groups.Count));
	}

	/// <summary>Where a group is in the results of a view. Of one that is not seen the count is 0.</summary>
	public (int First, int Count) Drawn(int view, int group) => _draws[view * _table.Groups.Count + group];

	// Step 1: a bit for each thing and view.
	private void Mark(int part, int parts)
	{
		var (from, to) = PartOf(_words, part, parts);
		var views = CollectionsMarshal.AsSpan(_views);
		Span<CullView.CullBoxes> boxes = stackalloc CullView.CullBoxes[WordSize / 8];
		for (var word = from; word < to; word++)
		{
			var first = word * WordSize;
			var count = Math.Min(WordSize, _table.Count - first);
			var eights = (count + 7) / 8;
			for (var i = 0; i < eights; i++)
			{
				var length = Math.Min(8, count - i * 8);
				boxes[i] = CullView.CullBoxes.Of(_table.Worlds.AsSpan(first + i * 8, length), _table.Bounds.AsSpan(first + i * 8, length));
			}
			for (var view = 0; view < views.Length; view++)
			{
				var bits = 0u;
				for (var i = 0; i < eights; i++)
					bits |= views[view].Sees(boxes[i]) << i * 8;
				if (_table.Ranges.Count > 0)
					bits &= InRange(view, first, bits);
				_bits[view * _words + word] = bits;
			}
		}
	}

	// Which of some things from a place on are in their range.
	private uint InRange(int view, int first, uint bits)
	{
		var seen = 0u;
		for (var left = bits; left != 0; left &= left - 1)
		{
			var i = BitOperations.TrailingZeroCount(left);
			ref readonly var bounds = ref _table.Bounds[first + i];
			if (CullView.IsInRange(_eyes[view], _table.Ranges[(int)(bounds.Group & CullBounds.Number)], _table.Worlds[first + i], bounds))
				seen |= 1u << i;
		}
		return seen;
	}

	// RANGES is defined for a table that has some.
	public const string MarkShader = "#import tinyecs::mesh_culling\n" + CullView.SeesShader + "\n#ifdef RANGES\n" + CullView.InRangeShader + "\n#endif" + """

		@group(0) @binding(3) var<storage, read_write> bits: array<u32>;

		@compute @workgroup_size(64) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let word = id.x;
			if (word >= tinyecs_culling.words) {
				return;
			}
			let first = word * tinyecs_culling_word_size;
			let count = min(tinyecs_culling_word_size, tinyecs_culling.things - first);
			var marked = 0u;
			for (var i = 0u; i < count; i++) {
				if (sees(id.y, first + i)) {
					marked |= 1u << i;
				}
			}
		#ifdef RANGES
			for (var left = marked; left != 0; left &= left - 1) {
				let i = firstTrailingBit(left);
				if (!is_in_range(id.y, first + i)) {
					marked &= ~(1u << i);
				}
			}
		#endif
			bits[tinyecs_culling_at(id.y, word)] = marked;
		}
		""";

	// Step 2: how many are set before each word of a block, and in all of it.
	private void Rank(int part, int parts)
	{
		var (from, to) = PartOf(_views.Count * _blocks, part, parts);
		for (var i = from; i < to; i++)
		{
			var (view, block) = Math.DivRem(i, _blocks);
			var sum = 0;
			for (var word = block * BlockSize; word < Math.Min((block + 1) * BlockSize, _words); word++)
			{
				var at = view * _words + word;
				_ranks[at] = sum;
				sum += BitOperations.PopCount(_bits[at]);
			}
			_sums[view * (_blocks + 1) + block] = sum;
		}
	}

	public const string RankShader = """
		#import tinyecs::mesh_culling
		@group(0) @binding(1) var<storage, read> bits: array<u32>;
		@group(0) @binding(2) var<storage, read_write> ranks: array<u32>;
		@group(0) @binding(3) var<storage, read_write> sums: array<u32>;

		@compute @workgroup_size(1) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let block = id.x;
			var sum = 0u;
			for (var word = block * tinyecs_culling_block_size; word < min((block + 1) * tinyecs_culling_block_size, tinyecs_culling.words); word++) {
				let at = tinyecs_culling_at(id.y, word);
				ranks[at] = sum;
				sum += countOneBits(bits[at]);
			}
			sums[tinyecs_culling_sum_at(id.y, block)] = sum;
		}
		""";

	// Step 3: where each block begins in the results. Here a view begins where the one before ends; where nobody knows how many there will be,
	// it has to begin at view * Count, and that is the only difference.
	private void Sum()
	{
		var sum = 0;
		for (var view = 0; view < _views.Count; view++)
		{
			for (var block = 0; block <= _blocks; block++)
			{
				ref var at = ref _sums[view * (_blocks + 1) + block];
				var count = block < _blocks ? at : 0;
				at = sum;
				sum += count;
			}
		}
	}

	public const string SumShader = """
		#import tinyecs::mesh_culling
		@group(0) @binding(1) var<storage, read_write> sums: array<u32>;

		@compute @workgroup_size(1) fn compute(@builtin(global_invocation_id) id: vec3u) {
			var sum = id.y * tinyecs_culling.things;
			for (var block = 0u; block <= tinyecs_culling.blocks; block++) {
				let at = tinyecs_culling_sum_at(id.y, block);
				let count = select(0u, sums[at], block < tinyecs_culling.blocks);
				sums[at] = sum;
				sum += count;
			}
		}
		""";

	private int EndOf(int views) => views == 0 ? 0 : _sums[views * (_blocks + 1) - 1];

	// Step 4: what is seen, one behind the other.
	private void Write(int part, int parts)
	{
		var (from, to) = PartOf(_words, part, parts);
		var instances = _instances.Items;
		var before = _before.Items;
		for (var view = 0; view < _views.Count; view++)
		{
			for (var word = from; word < to; word++)
			{
				var bits = _bits[view * _words + word];
				var at = _sums[view * (_blocks + 1) + word / BlockSize] + _ranks[view * _words + word];
				while (bits != 0)
				{
					var place = word * WordSize + BitOperations.TrailingZeroCount(bits);
					instances[at] = _table.Worlds[place];
					if (view < _cameras)
						before[at] = _table.Before[place];
					at++;
					bits &= bits - 1;
				}
			}
		}
	}

	// As whole numbers: a matrix may hold what is no number, which a GPU may change on the way. By fours: one by one they take twice as long on Vulkan.
	public const string WriteShader = """
		#import tinyecs::mesh_culling
		@group(0) @binding(1) var<storage, read> worlds: array<array<vec4u, 3>>;
		@group(0) @binding(2) var<storage, read> worlds_before: array<array<vec4u, 3>>;
		@group(0) @binding(3) var<storage, read> bits: array<u32>;
		@group(0) @binding(4) var<storage, read> ranks: array<u32>;
		@group(0) @binding(5) var<storage, read> sums: array<u32>;
		@group(0) @binding(6) var<storage, read_write> instances: array<array<vec4u, 3>>;
		@group(0) @binding(7) var<storage, read_write> before: array<array<vec4u, 3>>;

		@compute @workgroup_size(64) fn compute(@builtin(global_invocation_id) id: vec3u) {
			let word = id.x;
			if (word >= tinyecs_culling.words) {
				return;
			}
			var marked = bits[tinyecs_culling_at(id.y, word)];
			var at = sums[tinyecs_culling_sum_at(id.y, word / tinyecs_culling_block_size)] + ranks[tinyecs_culling_at(id.y, word)];
			while (marked != 0) {
				let place = word * tinyecs_culling_word_size + firstTrailingBit(marked);
				instances[at] = worlds[place];
				if (id.y < tinyecs_culling.cameras) {
					before[at] = worlds_before[place];
				}
				at++;
				marked &= marked - 1;
			}
		}
		""";

	// Step 5: where each group begins in the results of each view, and how many it has there.
	private void Draws(int part, int parts)
	{
		var groups = CollectionsMarshal.AsSpan(_table.Groups);
		var (from, to) = PartOf(_views.Count * groups.Length, part, parts);
		for (var i = from; i < to; i++)
		{
			var (view, group) = Math.DivRem(i, groups.Length);
			var first = RankOf(view, groups[group].First);
			_draws[i] = (first, RankOf(view, groups[group].First + groups[group].Count) - first);
		}
	}

	// Where a place of the table is in the results of a view, or would be; also for the one after the last.
	private int RankOf(int view, int place)
	{
		var word = place / WordSize;
		if (word >= _words)
			return _sums[view * (_blocks + 1) + _blocks];
		var at = view * _words + word;
		return _sums[view * (_blocks + 1) + word / BlockSize] + _ranks[at] + BitOperations.PopCount(_bits[at] & ((1u << place % WordSize) - 1));
	}

	public const string DrawsShader = """
		#import tinyecs::mesh_culling
		// CullGroup.
		struct Group {
			first: u32,
			count: u32,
			indices: u32,
			first_index: u32,
			base_vertex: i32,
		}

		// As the GPU reads it for an indirect draw.
		struct Draw {
			indices: u32,
			instances: u32,
			first_index: u32,
			base_vertex: i32,
			first_instance: u32,
		}

		@group(0) @binding(1) var<storage, read> groups: array<Group>;
		@group(0) @binding(2) var<storage, read> bits: array<u32>;
		@group(0) @binding(3) var<storage, read> ranks: array<u32>;
		@group(0) @binding(4) var<storage, read> sums: array<u32>;
		@group(0) @binding(5) var<storage, read_write> draws: array<Draw>;

		@compute @workgroup_size(64) fn compute(@builtin(global_invocation_id) id: vec3u) {
			if (id.x >= tinyecs_culling.groups) {
				return;
			}
			let group = groups[id.x];
			let first = rank_of(id.y, group.first);
			draws[id.y * tinyecs_culling.groups + id.x] = Draw(group.indices, rank_of(id.y, group.first + group.count) - first, group.first_index, group.base_vertex, first);
		}

		fn rank_of(view: u32, place: u32) -> u32 {
			let word = place / tinyecs_culling_word_size;
			if (word >= tinyecs_culling.words) {
				return sums[tinyecs_culling_sum_at(view, tinyecs_culling.blocks)];
			}
			let at = tinyecs_culling_at(view, word);
			return sums[tinyecs_culling_sum_at(view, word / tinyecs_culling_block_size)] + ranks[at] + countOneBits(bits[at] & ((1u << (place % tinyecs_culling_word_size)) - 1u));
		}
		""";

	private static (int From, int To) PartOf(int count, int part, int parts) => ((int)((long)count * part / parts), (int)((long)count * (part + 1) / parts));

	// What was in it is not kept.
	private static void Reserve<T>(ref T[] array, int count)
	{
		if (array.Length < count)
			array = new T[Math.Max(count, array.Length * 2)];
	}
}
