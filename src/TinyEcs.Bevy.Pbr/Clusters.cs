using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Pbr;

// The formulas are those of Bevy 0.20 (MIT or Apache-2.0, bevy.org): cluster/mod.rs and cluster/assign.rs of bevy_light. The ball of a light is cut as in "Practical Clustered Shading" (Persson), the
// cone is tested as in "Cull that cone" (Wronski). What differs, mostly as Bevy can leave out a light that reaches a cluster:
// - a ball is cut by the plane that is nearest to its middle as it is after the cut before, not to its first middle;
// - the last slice, which has no end, is not tested against the cone;
// - clusters are equal shares of the picture, and not of whole pixels;
// - the lights of this frame say how far the slices go, not those of the frame before;
// - all distances are in the space of the camera. Bevy takes the scale of the camera out of FirstSliceDepth, but not out of Constant.

/// <summary>How the view of a camera is cut into clusters: into columns and rows by its matrix, into slices by the distance along its axis.</summary>
internal struct ClusterGrid
{
	// How far outside of the view, as a part of it, a point still belongs to the clusters at its edge.
	private const float Edge = 1.001f;

	/// <summary>
	/// Nothing is told apart beyond this distance: the square of what is a hundred times as far is still a number. A point there is outside of the view, a light is in every cluster, and slices end before it.
	/// </summary>
	public const float Farthest = 1e15f;
	// A first slice thinner than this only makes logarithms less exact.
	private const float Thinnest = 1e-6f;

	/// <summary>Columns, rows from the top, and slices. 0 for <see cref="ClusterConfig.None"/>.</summary>
	public int X, Y, Z;
	/// <summary>From the world to clip x, clip y, the distance along the axis of the camera, and clip w, for row vectors. Without the jitter of TAA.</summary>
	public Matrix4x4 FromWorld;
	/// <summary>What the logarithm of the distance is multiplied by to get the slice, and what is added. In an orthographic view the distance itself.</summary>
	public Vector2 Slices;
	public bool IsOrthographic;

	public readonly int Count => X * Y * Z;

	/// <param name="config">The component of the camera.</param>
	/// <param name="view">The camera.</param>
	/// <param name="farthest">What <see cref="ClusterLists.FarthestOf"/> says.</param>
	/// <param name="isDefault">Whether what <paramref name="config"/> says makes no sense, and the default is used.</param>
	public static ClusterGrid Of(in ClusterConfig config, in ExtractedView view, float farthest, out bool isDefault)
	{
		isDefault = !config.MakesSense;
		var used = isDefault ? new() : config;
		if (used.Kind == ClusterConfig.Mode.None)
			return default;

		var (x, y, z) = (used.X, used.Y, used.Z);
		if (used.Kind == ClusterConfig.Mode.FixedZ)
		{
			z = Math.Min(z, used.Total);
			var perSlice = (float)used.Total / z;
			var aspect = (float)view.Viewport.Width / view.Viewport.Height;
			var rows = MathF.Sqrt(perSlice / aspect);
			(x, y) = ((int)(rows * aspect), (int)rows);
			if (x == 0)
				(x, y) = (1, (int)perSlice);
			else if (y == 0)
				(x, y) = ((int)perSlice, 1);
		}

		var fromWorld = view.ClipFromWorld;
		var toView = view.ViewFromWorld;
		(fromWorld.M13, fromWorld.M23, fromWorld.M33, fromWorld.M43) = (-toView.M13, -toView.M23, -toView.M33, -toView.M43);
		var clip = view.ClipFromView;
		var isOrthographic = clip.M44 == 1;
		var first = Math.Clamp(used.ZConfig.FirstSliceDepth, Thinnest, Farthest);
		var far = MathF.Min(used.ZConfig.FarZMode.Depth ?? farthest, Farthest);
		Vector2 slices;
		if (isOrthographic)
		{
			// Where the depth is 1.
			var near = (clip.M43 - 1) / clip.M33;
			// Not less than what can be told apart there.
			var scale = z / MathF.Max(MathF.Max(far - near, first), MathF.Abs(near) * 1e-6f);
			slices = new(scale, -near * scale);
		}
		else
		{
			// Not 0 when nothing is farther away than the first slice: all others are thin then, and the last begins right behind it.
			var scale = (z - 1) / MathF.Max(MathF.Log(MathF.Max(far, first)) - MathF.Log(first), 1e-3f);
			slices = new(scale, 1 - MathF.Log(first) * scale);
		}
		return new() { X = x, Y = y, Z = z, FromWorld = fromWorld, Slices = slices, IsOrthographic = isOrthographic };
	}

	/// <summary>The cluster of a point of the world, as the shader finds it; <see cref="Count"/>, whose list has all lights, when it is outside of the view.</summary>
	public readonly int ClusterOf(Vector3 world)
	{
		var at = Vector4.Transform(world, FromWorld);
		var slice = SliceOf(at.Z);
		// Not `>`: what is not a number is outside. What is left is finite, and so is all that follows. In a perspective all that is in front of the camera is at least in the first slice.
		if (!(MathF.Abs(at.X) <= Edge * at.W && MathF.Abs(at.Y) <= Edge * at.W && at.W > 0 && MathF.Abs(at.Z) <= Farthest) || IsOrthographic && !(slice >= 0))
			return Count;
		var x = (int)Math.Clamp((0.5f + 0.5f * at.X / at.W) * X, 0, X - 1);
		var y = (int)Math.Clamp((0.5f - 0.5f * at.Y / at.W) * Y, 0, Y - 1);
		return ((int)Math.Clamp(slice, 0, Z - 1) * Y + y) * X + x;
	}

	/// <summary>Not rounded, and not limited to the slices there are.</summary>
	public readonly float SliceOf(float distance) => (IsOrthographic ? distance : MathF.Log(distance)) * Slices.X + Slices.Y;

	/// <summary>The distance at which a slice begins.</summary>
	public readonly float StartOf(int slice)
	{
		if (slice == Z)
			return float.PositiveInfinity;
		var value = (slice - Slices.Y) / Slices.X;
		return IsOrthographic ? value : slice == 0 ? 0 : MathF.Exp(value);
	}

	/// <summary>Where in clip space, from -1 to 1, a column begins, or a row counted from the bottom. The first and the last reach a little beyond what <see cref="ClusterOf"/> takes.</summary>
	public static float EdgeOf(int index, int count) => index == 0 ? -1.002f : index == count ? 1.002f : 2f * index / count - 1;
}

/// <summary>The lights of a cluster, in a list of indices: first those that cast shadows, then the others.</summary>
internal readonly record struct Cluster(int First, int Casters, int Others);

/// <summary>Which lights reach which cluster of one view. One that does not reach it may be there, but none that does is missing.</summary>
internal sealed class ClusterLists
{
	/// <summary>How many indices one view has at most.</summary>
	public const int MaxIndices = 4_194_304;

	// Such a light is in every cluster, and does not count for how far the slices go.
	private const float EndlessRange = 1e5f;

	/// <summary>One for each cluster, and a last one with all lights. Neighbours with the same lights share a list.</summary>
	public readonly List<Cluster> Clusters = [];
	/// <summary>Places in <c>chosen</c>, those of each list together and in that order.</summary>
	public readonly List<int> Indices = [];

	// Clusters that a light reaches, from the first to before the end. Those of a light are together, and in order.
	private readonly record struct Run(int Light, int First, int End);

	// What is different in a cluster from the one before it: how many more lights it has, and whether any begins or ends here. If so it has a list of its own, and else that of the one before it.
	private struct Change
	{
		public int Casters, Others;
		public bool IsAny;
		// How many lists there are before it.
		public int List;
	}

	private readonly List<Run> _runs = [];
	// One for each of Clusters, and one behind them.
	private readonly List<Change> _changes = [];
	// For each list, for those that cast shadows and for the others: where the next one goes.
	private readonly List<int> _next = [];
	// In the space of the camera, inside where dot(plane, (p, 1)) >= 0: what is right of where a column begins, and above where a row begins, which are counted from the bottom here.
	private readonly List<Vector4> _columns = [], _rows = [];
	// Where the slices begin, and the corners of the view there: left, bottom, right and top.
	private readonly List<float> _slices = [];
	private readonly List<Vector4> _corners = [];
	// Middle and radius of the ball around each cluster, 0 until it is asked for.
	private readonly List<Vector4> _balls = [];

	/// <summary>The greatest distance along the axis of the camera at which a light ends, without those that are endless; 0 when there is none.</summary>
	public static float FarthestOf(in ExtractedView view, ReadOnlySpan<ExtractedLight> lights, ReadOnlySpan<int> chosen)
	{
		var toView = view.ViewFromWorld;
		var stretch = new Vector3(toView.M13, toView.M23, toView.M33).Length();
		var farthest = 0f;
		foreach (var index in chosen)
		{
			ref readonly var light = ref lights[index];
			var end = light.Reach * stretch - Vector3.Transform(light.ReachCenter, toView).Z;
			// Not MathF.Max, which takes what is not a number.
			if (light.Range <= EndlessRange && end > farthest)
				farthest = end;
		}
		return farthest;
	}

	/// <summary>Fills <see cref="Clusters"/> and <see cref="Indices"/>.</summary>
	/// <param name="grid">The clusters.</param>
	/// <param name="view">The camera they were made for.</param>
	/// <param name="lights">All lights.</param>
	/// <param name="chosen">Which of them reach into the view, the most important first.</param>
	/// <param name="casts">For each of <paramref name="chosen"/> whether it has a shadow map.</param>
	/// <param name="maxIndices">How many indices there may be, those of the last list too, if no two clusters shared a list.</param>
	/// <returns>How many of <paramref name="chosen"/> found room, from the first on. The others are in no list.</returns>
	public int Assign(in ClusterGrid grid, in ExtractedView view, ReadOnlySpan<ExtractedLight> lights, ReadOnlySpan<int> chosen, ReadOnlySpan<bool> casts, int maxIndices = MaxIndices)
	{
		Clusters.Clear();
		Indices.Clear();
		if (grid.Count == 0)
		{
			Clusters.Add(default);
			return 0;
		}

		Cut(grid, view.ClipFromView);
		_runs.Clear();
		var space = new CameraSpace(grid, view);
		var (count, indices) = (0, 0);
		for (; count < chosen.Length; count++)
		{
			var before = _runs.Count;
			Collect(grid, view.ClipFromView, space, lights[chosen[count]], count);
			Add(count, grid.Count, grid.Count + 1);
			foreach (var run in CollectionsMarshal.AsSpan(_runs)[before..])
				indices += run.End - run.First;
			if (indices > maxIndices)
			{
				CollectionsMarshal.SetCount(_runs, before);
				break;
			}
		}
		Write(grid.Count + 1, casts);
		return count;
	}

	// Goes on with the last run of the light where it can.
	private void Add(int light, int first, int end)
	{
		var runs = CollectionsMarshal.AsSpan(_runs);
		if (runs.Length > 0 && runs[^1].Light == light && runs[^1].End == first)
			runs[^1] = new(light, runs[^1].First, end);
		else
			_runs.Add(new(light, first, end));
	}

	private void Write(int count, ReadOnlySpan<bool> casts)
	{
		var changes = Cleared(_changes, count + 1);
		var runs = CollectionsMarshal.AsSpan(_runs);
		foreach (var run in runs)
		{
			ref var first = ref changes[run.First];
			ref var end = ref changes[run.End];
			first.IsAny = end.IsAny = true;
			if (casts[run.Light])
			{
				first.Casters++;
				end.Casters--;
			}
			else
			{
				first.Others++;
				end.Others--;
			}
		}

		CollectionsMarshal.SetCount(Clusters, count);
		var clusters = CollectionsMarshal.AsSpan(Clusters);
		CollectionsMarshal.SetCount(_next, count * 2);
		var next = CollectionsMarshal.AsSpan(_next);
		var (lists, indices, current) = (0, 0, default(Cluster));
		for (var i = 0; i < count; i++)
		{
			ref var change = ref changes[i];
			change.List = lists;
			if (change.IsAny)
			{
				current = new(indices, current.Casters + change.Casters, current.Others + change.Others);
				(next[lists * 2], next[lists * 2 + 1]) = (indices, indices + current.Casters);
				indices += current.Casters + current.Others;
				lists++;
			}
			clusters[i] = current;
		}
		changes[count].List = lists;

		CollectionsMarshal.SetCount(Indices, indices);
		var places = CollectionsMarshal.AsSpan(Indices);
		foreach (var run in runs)
		{
			var other = casts[run.Light] ? 0 : 1;
			var end = changes[run.End].List;
			for (var list = changes[run.First].List; list < end; list++)
				places[next[list * 2 + other]++] = run.Light;
		}
	}

	private void Cut(in ClusterGrid grid, in Matrix4x4 clipFromView)
	{
		Vector4 x = new(clipFromView.M11, clipFromView.M21, clipFromView.M31, clipFromView.M41), y = new(clipFromView.M12, clipFromView.M22, clipFromView.M32, clipFromView.M42),
			w = new(clipFromView.M14, clipFromView.M24, clipFromView.M34, clipFromView.M44);
		Planes(_columns, grid.X, x, w);
		Planes(_rows, grid.Y, y, w);
		_slices.Clear();
		_corners.Clear();
		for (var i = 0; i <= grid.Z; i++)
		{
			var start = grid.StartOf(i);
			var edge = ClusterGrid.EdgeOf(1, 1) * (grid.IsOrthographic ? 1 : start);
			_slices.Add(start);
			_corners.Add(new((-edge - clipFromView.M41) / clipFromView.M11, (-edge - clipFromView.M42) / clipFromView.M22, (edge - clipFromView.M41) / clipFromView.M11, (edge - clipFromView.M42) / clipFromView.M22));
		}
		Cleared(_balls, grid.Count);

		static void Planes(List<Vector4> planes, int count, Vector4 axis, Vector4 w)
		{
			planes.Clear();
			for (var i = 0; i <= count; i++)
			{
				var plane = axis - ClusterGrid.EdgeOf(i, count) * w;
				planes.Add(plane / plane.AsVector3().Length());
			}
		}
	}

	// How lengths of the world are in the space of the camera, which may be scaled, stretched or mirrored.
	private readonly struct CameraSpace
	{
		public readonly Matrix4x4 FromWorld;
		// No direction is stretched by more. And whether all are by as much, so that a cone stays one.
		public readonly float Stretch;
		public readonly bool IsUniform;
		// How exact a place is: for each metre from the camera, and anywhere.
		private readonly float _perMetre, _rounding;

		public CameraSpace(in ClusterGrid grid, in ExtractedView view)
		{
			var fromWorld = FromWorld = view.ViewFromWorld;
			Vector3 x = new(fromWorld.M11, fromWorld.M21, fromWorld.M31), y = new(fromWorld.M12, fromWorld.M22, fromWorld.M32), z = new(fromWorld.M13, fromWorld.M23, fromWorld.M33);
			var (squared, all) = (x.LengthSquared(), x.LengthSquared() + y.LengthSquared() + z.LengthSquared());
			var differs = new Vector3(MathF.Abs(y.LengthSquared() - squared), MathF.Abs(z.LengthSquared() - squared), MathF.Abs(Vector3.Dot(x, y)) + MathF.Abs(Vector3.Dot(y, z)) + MathF.Abs(Vector3.Dot(z, x)));
			IsUniform = Vector3.LessThanAll(differs, new(1e-4f * squared));
			Stretch = MathF.Sqrt(IsUniform ? squared : all);
			// A place in the picture is exact to a part of its width, which is long in a view a thousand times as wide as high.
			var across = 5e-7f / MathF.Min(MathF.Abs(view.ClipFromView.M11), MathF.Abs(view.ClipFromView.M22));
			_perMetre = grid.IsOrthographic ? 1e-5f : MathF.Max(1e-5f, across);
			_rounding = MathF.Abs(grid.StartOf(0)) * 1e-5f + (grid.IsOrthographic ? across : 0);
		}

		// How much farther a light may reach here than it does, so that it is in the cluster of each point that it reaches, however the shader rounds where that is.
		public float MarginOf(Vector3 world, Vector3 center, float reach) => (0.001f * reach + 1e-6f * world.Length()) * Stretch + _perMetre * (center.Length() + reach * Stretch) + _rounding;
	}

	// Adds the clusters that a light may reach.
	private void Collect(in ClusterGrid grid, in Matrix4x4 clipFromView, in CameraSpace space, in ExtractedLight light, int place)
	{
		var center = Vector3.Transform(light.ReachCenter, space.FromWorld);
		var margin = space.MarginOf(light.ReachCenter, center, light.Reach);
		var radius = light.Reach * space.Stretch + margin;
		// Not `>=`: what is not a number is everywhere too.
		if (!(light.Range <= EndlessRange && center.Length() + radius < ClusterGrid.Farthest))
		{
			Add(place, 0, grid.Count);
			return;
		}
		var (nearest, farthest) = (-center.Z - radius, -center.Z + radius);
		var slices = CollectionsMarshal.AsSpan(_slices);
		if (!(farthest >= slices[0]))
			return;

		// The box around it, seen from where it is nearest and where it is farthest. What is behind the camera has no place in the picture.
		nearest = MathF.Max(nearest, grid.IsOrthographic ? slices[0] : 1.2e-38f);
		farthest = MathF.Max(farthest, nearest);
		Vector2 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
		foreach (var distance in (ReadOnlySpan<float>)[nearest, farthest])
		{
			foreach (var side in (ReadOnlySpan<float>)[-radius, radius])
			{
				var corner = Vector4.Transform(new Vector3(center.X + side, center.Y + side, -distance), clipFromView);
				var seen = corner.AsVector2() / corner.W;
				(min, max) = (Vector2.Min(min, seen), Vector2.Max(max, seen));
			}
		}
		var (left, right) = (Part(min.X, grid.X), Part(max.X, grid.X));
		var (bottom, top) = (Part(min.Y, grid.Y), Part(max.Y, grid.Y));
		var (front, back) = (Slice(grid, nearest), Slice(grid, farthest));

		var hasCone = !light.IsPoint && space.IsUniform;
		var cone = hasCone ? new Cone(light, space, margin) : default;
		var columns = CollectionsMarshal.AsSpan(_columns);
		var rows = CollectionsMarshal.AsSpan(_rows);
		var corners = CollectionsMarshal.AsSpan(_corners);
		var mayHold = !hasCone && left == 0 && right == grid.X - 1 && bottom == 0 && top == grid.Y - 1;
		var holdsEnd = mayHold && Holds(center, radius, corners[front], slices[front]);
		for (var z = front; z <= back; z++)
		{
			// With all corners of a slice the ball holds the whole slice. The last one has no end, so it is never held.
			var holdsStart = holdsEnd;
			holdsEnd = mayHold && Holds(center, radius, corners[z + 1], slices[z + 1]);
			if (holdsStart && holdsEnd)
			{
				Add(place, z * grid.Y * grid.X, (z + 1) * grid.Y * grid.X);
				continue;
			}

			// Cut by a plane that it is not in the middle of, what is left of the ball fits into a smaller one.
			var (inSlice, inSliceRadius) = (center, radius);
			var beyond = MathF.Max(slices[z] + center.Z, -center.Z - slices[z + 1]);
			if (beyond > 0)
			{
				if (beyond > radius)
					continue;
				inSlice.Z = -center.Z < slices[z] ? -slices[z] : -slices[z + 1];
				inSliceRadius = MathF.Sqrt(radius * radius - beyond * beyond);
			}

			Vector4 slice = new(inSlice, 1);
			// From the top, as clusters are numbered.
			for (var y = top; y >= bottom; y--)
			{
				var (inRow, inRowRadius) = (inSlice, inSliceRadius);
				var (below, above) = (-Vector4.Dot(rows[y], slice), Vector4.Dot(rows[y + 1], slice));
				beyond = MathF.Max(below, above);
				if (beyond > 0)
				{
					if (beyond > inSliceRadius)
						continue;
					inRow += below > above ? rows[y].AsVector3() * below : rows[y + 1].AsVector3() * -above;
					inRowRadius = MathF.Sqrt(inSliceRadius * inSliceRadius - beyond * beyond);
				}

				Vector4 row = new(inRow, 1);
				var (from, to) = (left, right);
				while (from <= to && Vector4.Dot(columns[from + 1], row) > inRowRadius)
					from++;
				while (from <= to && -Vector4.Dot(columns[to], row) > inRowRadius)
					to--;
				var first = (z * grid.Y + grid.Y - 1 - y) * grid.X;
				if (hasCone && z < grid.Z - 1)
				{
					for (var x = from; x <= to; x++)
					{
						if (cone.Meets(BallOf(grid, clipFromView, first + x, x, y, z)))
							continue;
						if (from < x)
							Add(place, first + from, first + x);
						from = x + 1;
					}
				}
				if (from <= to)
					Add(place, first + from, first + to + 1);
			}
		}

		static bool Holds(Vector3 center, float radius, Vector4 corners, float distance)
		{
			// Of the four, the one farthest away.
			var away = Vector2.Max(Vector2.Abs(corners.AsVector2() - center.AsVector2()), Vector2.Abs(new Vector2(corners.Z, corners.W) - center.AsVector2()));
			return new Vector3(away, distance + center.Z).LengthSquared() <= radius * radius;
		}
		static int Part(float place, int count) => (int)Math.Clamp((0.5f + 0.5f * place) * count, 0, count - 1);
		static int Slice(in ClusterGrid grid, float distance) => (int)Math.Clamp(grid.SliceOf(distance), 0, grid.Z - 1);
	}

	// Around a cluster that is not in the last slice. The row is counted from the bottom.
	private Vector4 BallOf(in ClusterGrid grid, in Matrix4x4 clipFromView, int cluster, int x, int y, int z)
	{
		ref var ball = ref CollectionsMarshal.AsSpan(_balls)[cluster];
		if (ball.W > 0)
			return ball;
		Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
		for (var i = 0; i < 8; i++)
		{
			var distance = _slices[z + (i & 1)];
			var w = grid.IsOrthographic ? 1 : distance;
			var corner = new Vector3(
				(ClusterGrid.EdgeOf(x + (i >> 1 & 1), grid.X) * w - clipFromView.M41) / clipFromView.M11,
				(ClusterGrid.EdgeOf(y + (i >> 2), grid.Y) * w - clipFromView.M42) / clipFromView.M22,
				-distance);
			(min, max) = (Vector3.Min(min, corner), Vector3.Max(max, corner));
		}
		return ball = new((min + max) / 2, Vector3.Distance(min, max) / 2);
	}

	// Of a spot light, in the space of the camera.
	private readonly struct Cone
	{
		private readonly Vector3 _tip, _direction;
		private readonly float _sin, _cos, _range, _margin;

		public Cone(in ExtractedLight light, in CameraSpace space, float margin)
		{
			_tip = Vector3.Transform(light.Position, space.FromWorld);
			_direction = Vector3.Normalize(Vector3.TransformNormal(light.Direction, space.FromWorld));
			// Where the shader has it end.
			_cos = Math.Clamp(-light.ConeOffset / light.ConeScale, 0, 1);
			_sin = MathF.Sqrt(1 - _cos * _cos);
			_range = light.Range * space.Stretch;
			_margin = margin;
		}

		public bool Meets(Vector4 ball)
		{
			var offset = ball.AsVector3() - _tip;
			var along = Vector3.Dot(offset, _direction);
			var beside = MathF.Sqrt(MathF.Max(offset.LengthSquared() - along * along, 0));
			// A deep cluster has a ball so large that the rounding of its middle is more than the margin.
			var radius = ball.W * 1.00001f + _margin;
			// Not `<=`: in a wide view the squares of a deep cluster may be no numbers, and a light too many is no harm.
			return !(_cos * beside - _sin * along > radius || along > radius + _range || along < -radius);
		}
	}

	private static Span<T> Cleared<T>(List<T> list, int count)
	{
		CollectionsMarshal.SetCount(list, count);
		var span = CollectionsMarshal.AsSpan(list);
		span.Clear();
		return span;
	}
}
