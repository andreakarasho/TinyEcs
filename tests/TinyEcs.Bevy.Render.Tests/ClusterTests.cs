using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class ClusterTests
{
	private const int All = -1;

	private static ExtractedView View(Matrix4x4 world, Projection projection, int width = 1920, int height = 1080)
	{
		Assert.True(Matrix4x4.Invert(world, out var viewFromWorld));
		var clipFromView = projection.Matrix(new(width, height));
		return new()
		{
			Is3d = true,
			WorldFromView = world,
			ViewFromWorld = viewFromWorld,
			ClipFromView = clipFromView,
			ClipFromWorld = viewFromWorld * clipFromView,
			WorldPosition = world.Translation,
			Frustum = Frustum.From(viewFromWorld * clipFromView, world, projection.Far),
			Viewport = new() { Width = width, Height = height },
		};
	}

	// At the origin, looking along -Z.
	private static ExtractedView Plain(int width = 1920, int height = 1080) => View(Matrix4x4.Identity, Projection.Perspective(), width, height);

	private static Projection Orthographic(float height, float near, float far) => new() { ScalingMode = ScalingMode.FixedVertical(height), Near = near, Far = far };

	private static ExtractedLight Lamp(float x, float y, float z, float range) => ExtractedLight.From(new PointLight { Range = range }, Matrix4x4.CreateTranslation(x, y, z), new());

	private static ClusterGrid Grid(in ClusterConfig config, in ExtractedView view, float farthest = 100)
	{
		var grid = ClusterGrid.Of(config, view, farthest, out var isDefault);
		Assert.False(isDefault);
		return grid;
	}

	// All lamps in the order they are given, with the clusters a camera would have.
	private static (ClusterGrid Grid, ClusterLists Lists) Assign(in ClusterConfig config, in ExtractedView view, ExtractedLight[] lamps, bool[]? casts = null)
	{
		int[] chosen = [.. Enumerable.Range(0, lamps.Length)];
		var grid = Grid(config, view, ClusterLists.FarthestOf(view, lamps, chosen));
		var lists = new ClusterLists();
		Assert.Equal(lamps.Length, lists.Assign(grid, view, lamps, chosen, casts ?? new bool[lamps.Length]));
		return (grid, lists);
	}

	private static int[] ListOf(ClusterLists lists, int cluster)
	{
		var (first, casters, others) = lists.Clusters[cluster == All ? ^1 : cluster];
		return [.. lists.Indices[first..(first + casters + others)]];
	}

	private static int SliceOf(in ClusterGrid grid, int cluster) => cluster / (grid.X * grid.Y);

	private static int[] ClustersWith(ClusterLists lists, int lamp) => [.. Enumerable.Range(0, lists.Clusters.Count - 1).Where(cluster => ListOf(lists, cluster).Contains(lamp))];

	// The lamps of the program that measured what a frame costs.
	private static (ExtractedView View, ExtractedLight[] Lamps) SceneOfTheFacts(int count, float range)
	{
		const float Side = 100;
		var side = (int)MathF.Ceiling(MathF.Sqrt(count));
		var view = View(Transform.FromXYZ(0, 60, 95).LookingAt(new(0, 0, 8), Vector3.UnitY).ToMatrix(), Projection.Perspective());
		var lamps = Enumerable.Range(0, count)
			.Select(i => Lamp((i % side + 0.5f) * Side / side - Side / 2, MathF.Min(5, range / 2), (i / side + 0.5f) * Side / side - Side / 2, range))
			.Where(lamp => view.Frustum.Intersects(lamp.ReachCenter, lamp.Reach))
			.OrderBy(lamp => Vector3.DistanceSquared(lamp.Position, view.WorldPosition));
		return (view, [.. lamps]);
	}

	[Fact]
	public void DefaultIsBevys()
	{
		var grid = Grid(new(), Plain());
		// y = sqrt(4096 / 24 / (16 / 9)) = 9.8, x = y * 16 / 9 = 17.4
		Assert.Equal((17, 9, 24, 17 * 9 * 24), (grid.X, grid.Y, grid.Z, grid.Count));
		Assert.Equal(5, new ClusterZConfig().FirstSliceDepth);
		Assert.Equal(grid, Grid(ClusterConfig.FixedZ(4096, 24, new() { FarZMode = ClusterFarZMode.MaxClusterableObjectRange }), Plain()));
	}

	[Fact]
	public void SliverWindows()
	{
		Size(new(), 1, 1920, (1, 170, 24));
		Size(new(), 1920, 1, (170, 1, 24));
		Size(ClusterConfig.FixedZ(10, 24), 1920, 1080, (1, 1, 10));
		Size(ClusterConfig.Single, 1920, 1080, (1, 1, 1));
		Size(ClusterConfig.XYZ(3, 5, 7), 1, 1, (3, 5, 7));

		static void Size(in ClusterConfig config, int width, int height, (int, int, int) expected)
		{
			var grid = Grid(config, Plain(width, height));
			Assert.Equal(expected, (grid.X, grid.Y, grid.Z));
		}
	}

	[Fact]
	public void SlicesFollowTheFormula()
	{
		var grid = Grid(new(), Plain(), farthest: 200);
		var f = 23 / Math.Log(200 / 5.0);
		foreach (var distance in new[] { 0.01f, 0.1f, 1, 4.99f, 5.01f, 6, 7.7f, 20, 63, 150, 199, 201, 5000, 1e9f })
			Assert.Equal(distance <= 5 ? 0 : Math.Min((int)Math.Floor(Math.Log(distance) * f - Math.Log(5) * f + 1), 23), SliceAt(grid, distance));
		Assert.Equal(23, SliceAt(Grid(ClusterConfig.XYZ(2, 2, 24, new() { FarZMode = ClusterFarZMode.Constant(30) }), Plain(), farthest: 200), 30.1f));

		grid = Grid(new(), View(Matrix4x4.Identity, Orthographic(20, -40, 1000)), farthest: 200);
		foreach (var distance in new[] { -39.9f, -31, -29, 0.1f, 57, 199, 201, 999 })
			Assert.Equal(Math.Min((int)Math.Floor((distance + 40) / 240.0 * 24), 23), SliceAt(grid, distance));

		static int SliceAt(in ClusterGrid grid, float distance)
		{
			var cluster = grid.ClusterOf(new(0, 0, -distance));
			Assert.InRange(cluster, 0, grid.Count - 1);
			return SliceOf(grid, cluster);
		}
	}

	[Fact]
	public void ClustersAreEqualSharesOfThePicture()
	{
		var view = Plain();
		var grid = Grid(ClusterConfig.XYZ(4, 3, 2), view);
		// From the left, and from the top.
		for (var y = 0; y < 3; y++)
		{
			for (var x = 0; x < 4; x++)
			{
				foreach (var (u, v) in new[] { (0.01f, 0.01f), (0.99f, 0.99f), (0.5f, 0.5f) })
				{
					Assert.Equal(y * 4 + x, grid.ClusterOf(At(view, (x + u) / 4 * 2 - 1, 1 - (y + v) / 3 * 2, 3)));
					Assert.Equal((3 + y) * 4 + x, grid.ClusterOf(At(view, (x + u) / 4 * 2 - 1, 1 - (y + v) / 3 * 2, 30)));
				}
			}
		}
		Assert.Equal(0, grid.ClusterOf(At(view, -1.0009f, 1.0009f, 3)));
		Assert.Equal(grid.Count, grid.ClusterOf(At(view, -1.002f, 0, 3)));
		Assert.Equal(grid.Count, grid.ClusterOf(At(view, 0, 1.002f, 3)));
	}

	// Where in the world something is that is seen there, at a distance along the axis of the camera.
	private static Vector3 At(in ExtractedView view, float x, float y, float distance)
	{
		var clip = view.ClipFromView;
		var w = clip.M44 == 1 ? 1 : distance;
		return Vector3.Transform(new Vector3((x * w - clip.M41) / clip.M11, (y * w - clip.M42) / clip.M22, -distance), view.WorldFromView);
	}

	[Theory]
	[InlineData("perspective")]
	[InlineData("60 degrees")]
	[InlineData("120 degrees")]
	[InlineData("orthographic")]
	[InlineData("orthographic, from behind the camera")]
	[InlineData("1x1")]
	[InlineData("1920x30")]
	[InlineData("30x1920")]
	[InlineData("scaled")]
	[InlineData("stretched")]
	[InlineData("stretched by its parent")]
	[InlineData("mirrored")]
	[InlineData("orthographic, stretched by its parent and mirrored")]
	public void EveryLightThatReachesAPointIsInItsCluster(string kind)
	{
		var (rotation, position) = (Matrix4x4.CreateFromYawPitchRoll(0.7f, -0.4f, 0.2f), Matrix4x4.CreateTranslation(300, -20, 70));
		var world = rotation * position;
		var sixty = Projection.Perspective(MathF.PI / 3);
		var view = kind switch
		{
			"60 degrees" => View(world, sixty),
			"120 degrees" => View(world, Projection.Perspective(MathF.PI * 2 / 3)),
			"orthographic" => View(world, Orthographic(40, 0.1f, 150)),
			"orthographic, from behind the camera" => View(world, Orthographic(40, -80, 150) with { ViewportOrigin = new(0.2f, 0.9f) }),
			"1x1" => View(world, sixty, 1, 1),
			"1920x30" => View(world, sixty, 1920, 30),
			"30x1920" => View(world, sixty, 30, 1920),
			"scaled" => View(Matrix4x4.CreateScale(2) * world, sixty),
			"stretched" => View(Matrix4x4.CreateScale(1, 3, 1) * world, sixty),
			"stretched by its parent" => View(rotation * Matrix4x4.CreateScale(1, 3, 1) * world, sixty),
			"mirrored" => View(Matrix4x4.CreateScale(-1, 1, 1) * world, sixty),
			"orthographic, stretched by its parent and mirrored" => View(rotation * Matrix4x4.CreateScale(1, -3, 1) * world, Orthographic(40, -30, 150)),
			_ => View(world, Projection.Perspective()),
		};
		var isOrthographic = view.ClipFromView.M44 == 1;
		var near = isOrthographic ? (view.ClipFromView.M43 - 1) / view.ClipFromView.M33 : 0.1f;

		var random = new Random(11);
		float Between(float a, float b) => a + (b - a) * random.NextSingle();
		float Growing(float a, float b) => a * MathF.Pow(b / a, random.NextSingle());
		float Distance() => isOrthographic ? Between(near, 150) : Growing(0.1f, 150);
		Vector3 Direction() => Vector3.Normalize(new Vector3(Between(-1, 1), Between(-1, 1), Between(-1, 1)) + new Vector3(1e-3f));

		var lamps = new ExtractedLight[200];
		for (var i = 0; i < lamps.Length; i++)
		{
			var at = new Transform { Translation = At(view, Between(-1.2f, 1.2f), Between(-1.2f, 1.2f), Distance()) };
			var range = i < 2 ? 200_000 : Growing(0.3f, 30);
			lamps[i] = i % 2 == 0
				? ExtractedLight.From(new PointLight { Range = range }, at.ToMatrix(), new())
				: ExtractedLight.From(new SpotLight { Range = range, OuterAngle = i % 20 == 1 ? MathF.PI / 2 : Between(0.02f, 1.5f), InnerAngle = 0 }, at.LookingAt(at.Translation + Direction(), Vector3.UnitY).ToMatrix(), new());
		}
		int[] chosen = [.. Enumerable.Range(0, lamps.Length).Where(i => view.Frustum.Intersects(lamps[i].ReachCenter, lamps[i].Reach)).OrderBy(i => Vector3.DistanceSquared(lamps[i].Position, view.WorldPosition))];
		bool[] casts = [.. chosen.Select(_ => random.Next(3) == 0)];

		// A third anywhere in the view. The others where the light of a lamp ends: there, one that is left out by mistake is missed.
		var points = new List<(Vector3 At, int[] Lamps)>();
		int tries = 0, atTheEdge = 0;
		while (points.Count < 20_000)
		{
			Assert.True(++tries < 2_000_000);
			var point = At(view, Between(-1.0009f, 1.0009f), Between(-1.0009f, 1.0009f), Distance());
			if (points.Count % 3 != 0)
			{
				ref readonly var lamp = ref lamps[chosen[random.Next(chosen.Length)]];
				var direction = Direction();
				// Where its ball reaches farthest past a plane between two clusters: straight towards the plane.
				if (random.Next(3) > 0)
				{
					var (clip, t) = (view.ClipFromWorld, Between(-1, 1));
					direction = Vector3.Normalize(random.Next(3) switch
					{
						0 => new(clip.M11 - t * clip.M14, clip.M21 - t * clip.M24, clip.M31 - t * clip.M34),
						1 => new(clip.M12 - t * clip.M14, clip.M22 - t * clip.M24, clip.M32 - t * clip.M34),
						_ => new Vector3(view.ViewFromWorld.M13, view.ViewFromWorld.M23, view.ViewFromWorld.M33),
					}) * (random.Next(2) * 2 - 1);
				}
				if (!lamp.IsPoint && !IsInCone(lamp, direction))
				{
					// At the edge of its cone.
					var side = Vector3.Normalize(Vector3.Cross(lamp.Direction, direction));
					var (sin, cos) = MathF.SinCos(lamp.OuterAngle * (1 - Growing(1e-5f, 0.5f)));
					direction = lamp.Direction * cos + Vector3.Cross(side, lamp.Direction) * sin;
				}
				var part = random.Next(2) == 0 ? 1 - Growing(1e-6f, 0.1f) : random.NextSingle();
				point = lamp.Position + direction * (MathF.Min(lamp.Range, 1000) * part);
			}
			var seen = Vector4.Transform(point, view.ClipFromWorld);
			var distance = -Vector3.Transform(point, view.ViewFromWorld).Z;
			if (!(MathF.Abs(seen.X) <= 1.0009f * seen.W && MathF.Abs(seen.Y) <= 1.0009f * seen.W && distance > near + 0.001f && distance < 1000))
				continue;
			points.Add((point, [.. Enumerable.Range(0, chosen.Length).Where(place => Reaches(lamps[chosen[place]], point))]));
			atTheEdge += points[^1].Lamps.Count(place => Vector3.Distance(lamps[chosen[place]].Position, point) > 0.999f * lamps[chosen[place]].Range);
		}
		Assert.True(atTheEdge > 2000, $"only {atTheEdge} at the edge");

		var lists = new ClusterLists();
		var farthest = ClusterLists.FarthestOf(view, lamps, chosen);
		foreach (var config in new[]
		{
			new(), ClusterConfig.Single, ClusterConfig.XYZ(1, 1, 24), ClusterConfig.XYZ(16, 9, 1), ClusterConfig.XYZ(4, 4, 4, new() { FarZMode = ClusterFarZMode.Constant(10) }),
			ClusterConfig.XYZ(4, 4, 4, new() { FarZMode = ClusterFarZMode.Constant(1) }),
		})
		{
			var grid = Grid(config, view, farthest);
			Assert.Equal(chosen.Length, lists.Assign(grid, view, lamps, chosen, casts));
			foreach (var (point, reached) in points)
			{
				var cluster = grid.ClusterOf(point);
				Assert.InRange(cluster, 0, grid.Count - 1);
				var (first, casters, others) = lists.Clusters[cluster];
				var list = CollectionsMarshal.AsSpan(lists.Indices).Slice(first, casters + others);
				foreach (var place in reached)
				{
					if (list.Contains(place))
						continue;
					var lamp = lamps[chosen[place]];
					Assert.Fail($"{grid.X}x{grid.Y}x{grid.Z}: {(lamp.IsPoint ? "point" : "spot")} light at {lamp.Position} of {lamp.Range} m, {Vector3.Distance(lamp.Position, point)} m from {point}, "
						+ $"is not in cluster {cluster}");
				}
			}
		}
	}

	// A point where two clusters meet may be in the one or the other for the shader, which rounds otherwise. So a light that ends right before the second is in both.
	[Theory]
	[InlineData(0.05f)]
	[InlineData(1)]
	[InlineData(20)]
	public void LightThatEndsWhereTwoClustersMeet(float range)
	{
		foreach (var view in new[] { Plain(), Plain(1920, 1), View(Matrix4x4.Identity, Orthographic(40, 0.1f, 200)), View(Matrix4x4.Identity, Orthographic(40, 0.1f, 200) with { Scale = -1 }, 1920, 1) })
		{
			var grid = Grid(ClusterConfig.XYZ(16, 9, 24), view, farthest: 200);
			var lists = new ClusterLists();
			for (var i = 1; i < 16; i++)
			{
				var clip = view.ClipFromView;
				var edge = i * 2 / 16f - 1;
				// The wider the view, the less exact is a place in it.
				Ends(At(view, edge, 0, 90), Vector3.Normalize(new(clip.M11, 0, -edge * clip.M34)), MathF.Max(2e-6f * 90, 1.2e-7f * (clip.M44 == 1 ? 1 : 90) / MathF.Abs(clip.M11)), At(view, edge + 1e-3f, 0, 90), At(view, edge - 1e-3f, 0, 90));
				var start = grid.StartOf(i);
				Vector3 before = new(0, 0, -0.999f * start), behind = new(0, 0, -1.001f * start);
				Ends(new(0, 0, -start), Vector3.UnitZ, 2e-6f * start, before, behind);
				Ends(new(0, 0, -start), -Vector3.UnitZ, 2e-6f * start, behind, before);
			}

			void Ends(Vector3 point, Vector3 towards, float gap, Vector3 inside, Vector3 beyond)
			{
				var center = point + towards * (range + gap);
				Assert.Equal(1, lists.Assign(grid, view, [Lamp(center.X, center.Y, center.Z, range)], [0], [false]));
				Assert.NotEqual(grid.ClusterOf(inside), grid.ClusterOf(beyond));
				Assert.Equal([0], ListOf(lists, grid.ClusterOf(inside)));
				Assert.Equal([0], ListOf(lists, grid.ClusterOf(beyond)));
			}
		}
	}

	// They reach only what is a little outside of the view, and still belongs to the clusters at its edge.
	[Theory]
	[InlineData(1, 0)]
	[InlineData(-1, 0)]
	[InlineData(0, 1)]
	[InlineData(0, -1)]
	public void LightsBesideTheView(int x, int y)
	{
		foreach (var view in new[] { Plain(), View(Matrix4x4.Identity, Orthographic(8, 0.1f, 100)) })
		{
			var (point, beside) = (At(view, x * 1.0009f, y * 1.0009f, 10), At(view, x * 1.1f, y * 1.1f, 10));
			var (grid, lists) = Assign(new(), view, [Lamp(beside.X, beside.Y, beside.Z, 1.0001f * Vector3.Distance(point, beside))]);
			Assert.InRange(grid.ClusterOf(point), 0, grid.Count - 1);
			Assert.Equal([0], ListOf(lists, grid.ClusterOf(point)));
		}
	}

	private static bool Reaches(in ExtractedLight lamp, Vector3 point)
	{
		var (x, y, z) = ((double)point.X - lamp.Position.X, (double)point.Y - lamp.Position.Y, (double)point.Z - lamp.Position.Z);
		return Math.Sqrt(x * x + y * y + z * z) < lamp.Range && (lamp.IsPoint || IsInCone(lamp, point - lamp.Position));
	}

	private static bool IsInCone(in ExtractedLight lamp, Vector3 d)
	{
		var along = (double)d.X * lamp.Direction.X + (double)d.Y * lamp.Direction.Y + (double)d.Z * lamp.Direction.Z;
		return along > Math.Cos(lamp.OuterAngle) * Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
	}

	// The large ones hold some slices whole, and end in others.
	[Theory]
	[InlineData(64, 8, 1.5)]
	[InlineData(16, 100, 1.1)]
	public void FewNeedless(int count, float range, double bound)
	{
		var (view, lamps) = SceneOfTheFacts(count, range);
		var (grid, lists) = Assign(new(), view, lamps);
		var farthest = ClusterLists.FarthestOf(view, lamps, [.. Enumerable.Range(0, lamps.Length)]);
		int found = 0, needed = 0;
		foreach (var (cluster, lamp) in from cluster in Enumerable.Range(0, grid.Count) from lamp in Enumerable.Range(0, lamps.Length) select (cluster, lamp))
		{
			var isThere = ListOf(lists, cluster).Contains(lamp);
			found += isThere ? 1 : 0;
			if (Meets(cluster, lamps[lamp]))
			{
				needed++;
				Assert.True(isThere);
			}
		}
		Assert.True(needed > 500, $"{needed}");
		Assert.True(found <= bound * needed, $"{found} entries, {needed} needed");

		// Whether the ball meets the cluster itself: how far the nearest point of it is, found by turns as Dykstra does.
		bool Meets(int cluster, ExtractedLight lamp)
		{
			var (x, y, z) = (cluster % grid.X, cluster / grid.X % grid.Y, SliceOf(grid, cluster));
			double DepthOf(int slice) => slice == 0 ? 0 : 5 * Math.Pow(farthest / 5.0, (slice - 1) / 23.0);
			var clip = view.ClipFromView;
			// Inside where n * p <= d.
			(Vector3 N, float D)[] planes =
			[
				(new(-clip.M11, 0, -(x * 2f / grid.X - 1)), 0), (new(clip.M11, 0, (x + 1) * 2f / grid.X - 1), 0),
				(new(0, clip.M22, 1 - y * 2f / grid.Y), 0), (new(0, -clip.M22, -(1 - (y + 1) * 2f / grid.Y)), 0),
				(Vector3.UnitZ, -(float)DepthOf(z)), (-Vector3.UnitZ, z == 23 ? 1e6f : (float)DepthOf(z + 1)),
			];
			var center = Vector3.Transform(lamp.Position, view.ViewFromWorld);
			if (planes.Any(plane => Vector3.Dot(plane.N, center) - plane.D > lamp.Range * plane.N.Length()))
				return false;
			var nearest = center;
			var steps = new Vector3[6];
			for (var i = 0; i < 100; i++)
			{
				for (var k = 0; k < 6; k++)
				{
					var (n, d) = planes[k];
					var from = nearest + steps[k];
					nearest = from - n * (MathF.Max(Vector3.Dot(n, from) - d, 0) / n.LengthSquared());
					steps[k] = from - nearest;
				}
			}
			return Vector3.Distance(nearest, center) < lamp.Range * 0.999f;
		}
	}

	[Fact]
	public void SpotsAreInFewerClustersThanTheirBalls()
	{
		var view = Plain();
		var at = Transform.FromXYZ(0, 0, -20).LookingAt(new(1, 0, -20), Vector3.UnitY).ToMatrix();
		var (grid, lists) = Assign(new(), view, [ExtractedLight.From(new SpotLight { Range = 10, OuterAngle = 0.3f, InnerAngle = 0 }, at, new()), ExtractedLight.From(new PointLight { Range = 10 }, at, new())]);
		Assert.InRange(ClustersWith(lists, 0).Length, 1, ClustersWith(lists, 1).Length / 5);
		// Behind its back.
		Assert.DoesNotContain(0, ListOf(lists, grid.ClusterOf(new(-3, 0, -20))));
		Assert.Contains(1, ListOf(lists, grid.ClusterOf(new(-3, 0, -20))));

		// And than the ball around all that it lights, which is cut before the cone is.
		var spot = ExtractedLight.From(new SpotLight { Range = 40, OuterAngle = 0.15f, InnerAngle = 0 }, Transform.FromXYZ(-15, 0, -40).LookingAt(new(1, 0, -40), Vector3.UnitY).ToMatrix(), new());
		(_, lists) = Assign(new(), view, [spot, Lamp(spot.ReachCenter.X, spot.ReachCenter.Y, spot.ReachCenter.Z, spot.Reach)]);
		Assert.InRange(ClustersWith(lists, 0).Length, 1, ClustersWith(lists, 1).Length / 3);
	}

	[Fact]
	public void TheReviewersCase()
	{
		// The top half of the view goes up by 0.5 a metre: between its two rows by 0.25. The first slice ends at 6.
		var view = View(Matrix4x4.Identity, Projection.Perspective(2 * MathF.Atan(0.5f)));
		var config = ClusterConfig.XYZ(1, 4, 4, new() { FirstSliceDepth = 6, FarZMode = ClusterFarZMode.Constant(60) });
		var (grid, lists) = Assign(config, view, [Lamp(0, 2, -10, 4.011f)]);
		var point = new Vector3(0, 1.79f, -5.999f);
		Assert.True(Vector3.Distance(point, new(0, 2, -10)) < 4.011f);
		Assert.Equal(0, grid.ClusterOf(point));
		Assert.Equal(1 * 4 + 1, grid.ClusterOf(new(0, 2, -10)));
		Assert.Equal([0], ListOf(lists, 0));
	}

	[Fact]
	public void CamerasInsideAndLampsBehind()
	{
		var (grid, lists) = Assign(new(), Plain(), [Lamp(0, 0, 0.5f, 2), Lamp(1, 0, 3, 2), Lamp(0, 0, -50, 60)]);
		foreach (var point in new[] { new Vector3(0, 0, -0.01f), new(0.2f, 0.1f, -0.6f), new(0, 0, -1.4f) })
		{
			Assert.Equal(0, SliceOf(grid, grid.ClusterOf(point)));
			Assert.Equal([0, 2], ListOf(lists, grid.ClusterOf(point)));
		}
		Assert.All(ClustersWith(lists, 0), cluster => Assert.Equal(0, SliceOf(grid, cluster)));
		Assert.Empty(ClustersWith(lists, 1));
		Assert.Equal([0, 1, 2], ListOf(lists, All));
	}

	[Fact]
	public void EndlessRange()
	{
		var view = Plain();
		ExtractedLight[] lamps = [Lamp(0, 0, -10, float.PositiveInfinity), Lamp(3, 0, -10, 2), Lamp(0, 5, 10, 200_000)];
		Assert.Equal(12, ClusterLists.FarthestOf(view, lamps, [0, 1, 2]), 1e-3);
		Assert.Equal(0, ClusterLists.FarthestOf(view, lamps, [0, 2]));
		var (grid, lists) = Assign(new(), view, lamps);
		Assert.Equal(grid.Count, ClustersWith(lists, 0).Length);
		Assert.Equal(grid.Count, ClustersWith(lists, 2).Length);
		Assert.InRange(ClustersWith(lists, 1).Length, 1, grid.Count / 10);

		foreach (var some in new ExtractedLight[][] { [lamps[0], lamps[2]], [] })
		{
			foreach (var orthographic in new[] { false, true })
			{
				(grid, lists) = Assign(new(), orthographic ? View(Matrix4x4.Identity, Orthographic(20, 0, 1000)) : view, some);
				Assert.True(float.IsFinite(grid.Slices.X) && float.IsFinite(grid.Slices.Y));
				// The first slice ends at 5 metres, or all do.
				Assert.Equal(orthographic ? 23 : 0, SliceOf(grid, grid.ClusterOf(new(0, 0, -4.95f))));
				Assert.Equal(23, SliceOf(grid, grid.ClusterOf(new(0, 0, -5.1f))));
				Assert.All(Enumerable.Range(0, grid.Count + 1), cluster => Assert.Equal(Enumerable.Range(0, some.Length), ListOf(lists, cluster)));
			}
		}
	}

	[Fact]
	public void InfiniteFarOfTheCamera()
	{
		var lamps = SceneOfTheFacts(64, 8).Lamps;
		var world = Transform.FromXYZ(0, 60, 95).LookingAt(new(0, 0, 8), Vector3.UnitY).ToMatrix();
		var (grid, lists) = Assign(new(), View(world, Projection.Perspective(far: 1000)), lamps);
		var (endless, same) = Assign(new(), View(world, Projection.Perspective(far: float.PositiveInfinity)), lamps);
		Assert.Equal(grid, endless);
		Assert.Equal(lists.Clusters, same.Clusters);
		Assert.Equal(lists.Indices, same.Indices);
	}

	// Slices so deep, or so thin, that a float overflows: where a number is none, a light has to stay.
	[Theory]
	[InlineData("24 slices to the end of floats", true)]
	[InlineData("3 slices to 1e30", true)]
	[InlineData("3 slices to the end of floats", true)]
	[InlineData("3 slices to the end of floats", false)]
	[InlineData("from 0.5 to the end of floats", true)]
	[InlineData("from 0.5 to the end of floats", false)]
	[InlineData("first slice 1e30", true)]
	[InlineData("first slice 1e30", false)]
	[InlineData("first slice 1e-38", true)]
	[InlineData("first slice 1e-38", false)]
	[InlineData("first slice and end at the end of floats", true)]
	[InlineData("first slice and end at the end of floats", false)]
	[InlineData("from 1e-38 to the end of floats", true)]
	[InlineData("from 1e-38 to the end of floats", false)]
	[InlineData("4 columns and first slice 1e30", true)]
	[InlineData("4 columns and first slice 1e30", false)]
	[InlineData("one slice to the end of floats", true)]
	[InlineData("one slice to the end of floats", false)]
	public void NoLightIsLostWhereFloatsEnd(string slices, bool orthographic)
	{
		const float End = float.MaxValue;
		var config = slices switch
		{
			"24 slices to the end of floats" => Config(5, End, 24),
			"3 slices to 1e30" => Config(5, 1e30f, 3),
			"3 slices to the end of floats" => Config(5, End, 3),
			"from 0.5 to the end of floats" => Config(0.5f, End, 24),
			"first slice 1e30" => Config(1e30f, null, 24),
			"first slice 1e-38" => Config(1e-38f, null, 24),
			"first slice and end at the end of floats" => Config(End, End, 24),
			"from 1e-38 to the end of floats" => Config(1e-38f, End, 24),
			"4 columns and first slice 1e30" => ClusterConfig.XYZ(4, 4, 2, new() { FirstSliceDepth = 1e30f }),
			_ => Config(5, End, 1),
		};
		// The orthographic ones begin at the camera, behind it, and where a float is far coarser than a lamp. The last perspective is so wide that squares of what it shows overflow.
		foreach (var view in orthographic ? new[] { 0.1f, -1000, -1e10f, -2e38f }.Select(near => View(Matrix4x4.Identity, Orthographic(40, near, 1000))) : [Plain(), View(Matrix4x4.CreateRotationY(1), Projection.Perspective(MathF.PI - 1e-5f))])
		{
			foreach (var towards in new[] { -Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, Vector3.Normalize(new(1, 2, -3)) })
			{
				var at = At(view, 0, 0, 20);
				var turned = Vector3.TransformNormal(towards, view.WorldFromView);
				var world = new Transform { Translation = at }.LookingAt(at + turned, Vector3.Normalize(new(0.3f, 1, 0.2f))).ToMatrix();
				ExtractedLight[] lamps =
				[
					ExtractedLight.From(new SpotLight { Range = 10, OuterAngle = 0.5f, InnerAngle = 0 }, world, new()), ExtractedLight.From(new SpotLight { Range = 10, OuterAngle = MathF.PI / 2, InnerAngle = 0 }, world, new()),
					ExtractedLight.From(new SpotLight { Range = 10, OuterAngle = 0.0002f, InnerAngle = 0 }, world, new()), ExtractedLight.From(new PointLight { Range = 10 }, world, new()),
				];
				var (grid, lists) = Assign(config, view, lamps);
				foreach (var distance in new[] { 0.01f, 1, 5, 9.9f })
					Assert.Equal([0, 1, 2, 3], ListOf(lists, grid.ClusterOf(at + turned * distance)));
				Assert.True(float.IsFinite(grid.Slices.X) && float.IsFinite(grid.Slices.Y), $"{grid.Slices}");
				for (var slice = 0; slice < grid.Z; slice++)
					Assert.True(float.IsFinite(grid.StartOf(slice)), $"slice {slice} begins at {grid.StartOf(slice)}");
			}
		}

		static ClusterConfig Config(float first, float? far, int slices)
			=> ClusterConfig.FixedZ(4096, slices, new() { FirstSliceDepth = first, FarZMode = far is { } depth ? ClusterFarZMode.Constant(depth) : ClusterFarZMode.MaxClusterableObjectRange });
	}

	// The middle of a deep cluster is rounded by more than a small lamp reaches.
	[Fact]
	public void NarrowSpotsInDeepSlices()
	{
		var view = View(Matrix4x4.Identity, Orthographic(1, 0.1f, 1000));
		for (var i = 0; i < 1000; i++)
		{
			var config = ClusterConfig.XYZ(1, 1, 2, new() { FarZMode = ClusterFarZMode.Constant(1e6f + i * 9973.3f) });
			var at = new Vector3(0, 0, -0.1001f - i * 1e-5f);
			var (grid, lists) = Assign(config, view, [ExtractedLight.From(new SpotLight { Range = 0.5f, OuterAngle = 0.0002f, InnerAngle = 0 }, new Transform { Translation = at }.LookingAt(at + Vector3.UnitX, Vector3.UnitY).ToMatrix(), new())]);
			Assert.Equal([0], ListOf(lists, grid.ClusterOf(at + new Vector3(0.2f, 0, 0))));
		}
	}

	// A ball in the space of the camera that is no number, or nearly none, is everywhere, and says nothing of how far the slices go.
	[Fact]
	public void LampsWhereFloatsEnd()
	{
		const float End = float.MaxValue;
		foreach (var (view, lamp) in from scale in new[] { 1, 0.1f }
			from lamp in new[] { Lamp(End, End, End, 5), Lamp(-End, End, -End, 5), Lamp(End, -End, End, 5), Lamp(End, End, -End, 5), Lamp(End, -End, -End, 5), Lamp(0, 1e30f, 0, 5), Lamp(float.PositiveInfinity, float.NegativeInfinity, 0, 5) }
			select (View(Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromYawPitchRoll(0.7f, -0.4f, 0.2f), Projection.Perspective()), lamp))
		{
			ExtractedLight[] lamps = [lamp, Lamp(0, 0, 0, 3)];
			Assert.True(ClusterLists.FarthestOf(view, lamps, [0, 1]) >= 3);
			var (grid, lists) = Assign(new(), view, lamps);
			Assert.True(float.IsFinite(grid.Slices.X) && float.IsFinite(grid.Slices.Y));
			Assert.Equal(grid.Count, ClustersWith(lists, 0).Length);
			// What far away is no number is outside of the view.
			foreach (var point in new[] { new Vector3(End, End, End), new(-End, End, -End), new(float.PositiveInfinity, 0, 0), new(0, 0, float.NegativeInfinity), At(view, 0, 0, 1e30f) })
				Assert.Equal(grid.Count, grid.ClusterOf(point));
		}
	}

	[Fact]
	public void OutsideOfTheView()
	{
		var view = Plain();
		var (grid, lists) = Assign(new(), view, [Lamp(0, 0, -5, 3), Lamp(0, 0, -20, 3), Lamp(2, 0, -30, 3)]);
		foreach (var point in new[] { new Vector3(0, 0, 3), Vector3.Zero, At(view, 2, 0, 10), At(view, 0, -2, 10), new(float.NaN) })
			Assert.Equal(grid.Count, grid.ClusterOf(point));
		Assert.Equal(grid.Count + 1, lists.Clusters.Count);
		Assert.Equal([0, 1, 2], ListOf(lists, grid.Count));

		// An orthographic view begins at its near plane.
		var orthographic = Grid(new(), View(Matrix4x4.Identity, Orthographic(20, 10, 100)));
		Assert.Equal(orthographic.Count, orthographic.ClusterOf(new(0, 0, -9)));
		Assert.NotEqual(orthographic.Count, orthographic.ClusterOf(new(0, 0, -11)));
	}

	[Fact]
	public void CastersComeFirst()
	{
		var random = new Random(5);
		var (view, lamps) = SceneOfTheFacts(200, 20);
		bool[] casts = [.. lamps.Select(_ => random.Next(2) == 0)];
		var (grid, lists) = Assign(new(), view, lamps, casts);
		var mixed = 0;
		for (var cluster = 0; cluster <= grid.Count; cluster++)
		{
			var list = ListOf(lists, cluster);
			Assert.Equal(list.OrderBy(place => !casts[place]).ThenBy(place => place), list);
			Assert.Equal(list.Count(place => casts[place]), lists.Clusters[cluster].Casters);
			mixed += lists.Clusters[cluster] is { Casters: > 0, Others: > 0 } ? 1 : 0;
		}
		Assert.True(mixed > 100);
	}

	[Fact]
	public void LampsThatReachEverythingShareLists()
	{
		// Around the camera, and it sees so narrow a part that they reach the corners of the last slice too.
		var view = View(Matrix4x4.Identity, Projection.Perspective(MathF.PI / 9));
		ExtractedLight[] lamps = [.. Enumerable.Range(0, 16).Select(i => Lamp(i % 4 - 1.5f, i / 4 - 1.5f, 0, 300)).OrderBy(lamp => lamp.Position.LengthSquared())];
		bool[] casts = [.. lamps.Select((_, i) => i % 5 == 2)];
		var (grid, lists) = Assign(new(), view, lamps, casts);
		Assert.Equal(17 * 9 * 24, grid.Count);
		for (var cluster = 0; cluster <= grid.Count; cluster++)
		{
			Assert.Equal([2, 7, 12, 0, 1, 3, 4, 5, 6, 8, 9, 10, 11, 13, 14, 15], ListOf(lists, cluster));
			Assert.Equal(3, lists.Clusters[cluster].Casters);
		}
		Assert.InRange(lists.Indices.Count, 16, 3999);

		// In a wider view not all of them reach the corners farthest away.
		(view, lamps) = SceneOfTheFacts(16, 300);
		Assert.Equal(16, lamps.Length);
		Assert.InRange(Assign(new(), view, lamps).Lists.Indices.Count, 16, 3999);
	}

	[Fact]
	public void SharedListsAreThoseOfEachClusterAlone()
	{
		var random = new Random(17);
		float Between(float a, float b) => a + (b - a) * random.NextSingle();
		var world = Matrix4x4.CreateFromYawPitchRoll(0.7f, -0.4f, 0.2f) * Matrix4x4.CreateTranslation(300, -20, 70);
		foreach (var view in new[]
		{
			View(world, Projection.Perspective()), View(world, Projection.Perspective(MathF.PI * 2 / 3)), View(world, Orthographic(40, 0.1f, 150)), View(world, Orthographic(40, -80, 150)),
			View(world, Projection.Perspective(), 1920, 30), View(Matrix4x4.CreateScale(1, 3, 1) * world, Projection.Perspective()), View(Matrix4x4.CreateScale(-2, 2, 2) * world, Projection.Perspective()),
		})
		{
			var lamps = new ExtractedLight[40];
			for (var i = 0; i < lamps.Length; i++)
			{
				var at = new Transform { Translation = At(view, Between(-1.2f, 1.2f), Between(-1.2f, 1.2f), Between(0.1f, 150)) };
				var range = i == 7 ? 200_000 : 0.3f * MathF.Pow(1000, random.NextSingle());
				lamps[i] = i % 3 != 0
					? ExtractedLight.From(new PointLight { Range = range }, at.ToMatrix(), new())
					: ExtractedLight.From(new SpotLight { Range = range, OuterAngle = Between(0.02f, 1.5f), InnerAngle = 0 }, at.LookingAt(view.WorldPosition, Vector3.UnitX).ToMatrix(), new());
			}
			bool[] casts = [.. lamps.Select(_ => random.Next(3) == 0)];
			foreach (var config in new[] { new(), ClusterConfig.Single, ClusterConfig.XYZ(1, 1, 24), ClusterConfig.XYZ(16, 9, 1), ClusterConfig.XYZ(4, 5, 6, new() { FarZMode = ClusterFarZMode.Constant(30) }) })
			{
				var (grid, lists) = Assign(config, view, lamps, casts);
				var expected = Enumerable.Range(0, grid.Count + 1).Select(_ => new List<int>()).ToArray();
				var alone = new ClusterLists();
				foreach (var lamp in Enumerable.Range(0, lamps.Length).OrderBy(lamp => !casts[lamp]))
				{
					alone.Assign(grid, view, [lamps[lamp]], [0], [false]);
					for (var cluster = 0; cluster <= grid.Count; cluster++)
					{
						if (alone.Clusters[cluster].Others == 1)
							expected[cluster].Add(lamp);
					}
				}
				for (var cluster = 0; cluster <= grid.Count; cluster++)
				{
					Assert.Equal(expected[cluster], ListOf(lists, cluster));
					Assert.Equal(expected[cluster].Count(lamp => casts[lamp]), lists.Clusters[cluster].Casters);
				}
				if (grid.Count > 1000)
					Assert.InRange(lists.Indices.Count, 1, expected.Sum(list => list.Count) * 3 / 4);
			}
		}
	}

	// Room is counted as if each cluster had a list of its own.
	[Theory]
	[InlineData(12)]
	[InlineData(300)]
	public void FullListLeavesOutTheFarthest(float range)
	{
		var (view, lamps) = SceneOfTheFacts(25, range);
		lamps = lamps[..20];
		var (grid, all) = Assign(new(), view, lamps);
		int[] chosen = [.. Enumerable.Range(0, 20)];
		// The last list, which has each once, takes room as well.
		int RoomFor(int count) => Enumerable.Range(0, grid.Count + 1).Sum(cluster => ListOf(all, cluster).Count(place => place < count));
		var room = RoomFor(10);
		var lists = new ClusterLists();
		Assert.Equal(10, lists.Assign(grid, view, lamps, chosen, new bool[20], room));
		Assert.InRange(lists.Indices.Count, 10, room - 1);
		for (var cluster = 0; cluster <= grid.Count; cluster++)
			Assert.Equal(ListOf(all, cluster).Where(place => place < 10), ListOf(lists, cluster));
		Assert.Equal(9, lists.Assign(grid, view, lamps, chosen, new bool[20], room - 1));
		Assert.Equal(20, lists.Assign(grid, view, lamps, chosen, new bool[20], RoomFor(20)));
		Assert.Equal(0, lists.Assign(grid, view, lamps, chosen, new bool[20], 0));
		Assert.Equal(grid.Count + 1, lists.Clusters.Count);
		Assert.All(lists.Clusters, cluster => Assert.Equal(default, cluster));
		Assert.Empty(lists.Indices);
	}

	[Fact]
	public void WrongConfigIsTheDefault()
	{
		var view = Plain();
		var expected = Grid(new(), view);
		foreach (var config in new[]
		{
			ClusterConfig.XYZ(0, 1, 1), ClusterConfig.XYZ(1, -1, -1), ClusterConfig.XYZ(100, 100, 100), ClusterConfig.XYZ(65536, 65536, 1), ClusterConfig.FixedZ(5000), ClusterConfig.FixedZ(0),
			ClusterConfig.FixedZ(4096, 0), default, ClusterConfig.FixedZ(zConfig: new() { FirstSliceDepth = 0 }), ClusterConfig.FixedZ(zConfig: new() { FirstSliceDepth = float.NaN }),
			ClusterConfig.XYZ(1, 1, 1, new() { FarZMode = ClusterFarZMode.Constant(-1) }), ClusterConfig.XYZ(1, 1, 1, new() { FarZMode = ClusterFarZMode.Constant(float.PositiveInfinity) }),
		})
		{
			Assert.Equal(expected, ClusterGrid.Of(config, view, 100, out var isDefault));
			Assert.True(isDefault);
		}
	}

	[Fact]
	public void NoneHasNoClusters()
	{
		var view = Plain();
		var grid = Grid(ClusterConfig.None, view);
		Assert.Equal(0, grid.Count);
		Assert.Equal(0, grid.ClusterOf(new(0, 0, -5)));
		var lists = new ClusterLists();
		Assert.Equal(0, lists.Assign(grid, view, [Lamp(0, 0, -5, 3), Lamp(0, 0, -5, float.PositiveInfinity)], [0, 1], [true, false]));
		Assert.Equal([default], lists.Clusters);
		Assert.Empty(lists.Indices);
	}

	[Fact]
	public void WarmAssignAllocatesNothing()
	{
		var (view, lamps) = SceneOfTheFacts(200, 12);
		var random = new Random(3);
		for (var i = 0; i < lamps.Length; i += 3)
			lamps[i] = ExtractedLight.From(new SpotLight { Range = 12 }, new Transform { Translation = lamps[i].Position }.LookingAt(new(random.Next(50), 0, 0), Vector3.UnitY).ToMatrix(), new());
		int[] chosen = [.. Enumerable.Range(0, lamps.Length)];
		for (var i = 1; i < lamps.Length; i += 9)
			lamps[i] = Lamp(lamps[i].Position.X, lamps[i].Position.Y, lamps[i].Position.Z, 300);
		var casts = new bool[lamps.Length];
		var lists = new ClusterLists();
		Run();
		Run();
		var before = GC.GetAllocatedBytesForCurrentThread();
		Run();
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

		void Run()
		{
			var grid = ClusterGrid.Of(new(), view, ClusterLists.FarthestOf(view, lamps, chosen), out _);
			lists.Assign(grid, view, lamps, chosen, casts);
		}
	}
}
