using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Shadows of point lights. What is dark is worked out here: where something stands on the straight line to the light.</summary>
public class PointShadowTests : LitScene
{
	private static readonly StandardMaterial s_white = new() { PerceptualRoughness = 1 };
	private static readonly PointLight s_bulb = new() { Intensity = 300_000, ShadowMapsEnabled = true };
	// As in ShadowTests: a wall, and a cube before it whose shadow is beside it in the picture.
	private static readonly Vector3 s_shadow = new(0.4f, 0, 0);
	private static readonly Vector3 s_toLight = Vector3.Normalize(new(-1, 0, 1));
	private static readonly Transform s_light = new() { Translation = s_shadow + s_toLight * 5.6f };
	private static readonly Transform s_eye = LookingFrom(0, 0, 5);

	private ShadowMaps Maps => _h.Render.App.GetResource<ShadowMaps>();
	private PointLightShadowMap Map => _h.App.GetResource<PointLightShadowMap>();

	private static readonly Box s_box = new(s_shadow + s_toLight * 1.4f, 0.3f);

	/// <summary>A cube by its middle and half of its side.</summary>
	private readonly record struct Box(Vector3 Center, float Half)
	{
		public bool IsBetween(Vector3 from, Vector3 to, float larger = 0)
		{
			var (first, last) = (0f, 1f);
			for (var axis = 0; axis < 3; axis++)
			{
				var (at, along) = (from[axis] - Center[axis], to[axis] - from[axis]);
				if (MathF.Abs(along) < 1e-9f)
				{
					if (MathF.Abs(at) > Half + larger)
						return false;
					continue;
				}
				var (a, b) = ((-Half - larger - at) / along, (Half + larger - at) / along);
				(first, last) = (MathF.Max(first, MathF.Min(a, b)), MathF.Min(last, MathF.Max(a, b)));
			}
			return first <= last;
		}
	}

	/// <summary>What lights a point, given its normal, the direction to the camera and itself, and where from.</summary>
	private readonly record struct Lamp(Func<Vector3, Vector3, Vector3, Vector3> Light, Func<Vector3, Vector3> From, bool Casts = true)
	{
		public static Lamp Of(PointLight light, Transform at) => new((n, v, p) => LightMath.Radiance(s_white, n, v, p, light, at), _ => at.Translation);
		public static Lamp Of(SpotLight light, Transform at) => new((n, v, p) => LightMath.Radiance(s_white, n, v, p, light, at), _ => at.Translation);
		public static Lamp Of(DirectionalLight light, Transform at) => new((n, v, p) => LightMath.Radiance(s_white, n, v, p, light, at), p => p - at.Forward * 100);
	}

	private Handle<StandardMaterial> _white;
	private Handle<StandardMaterial> WhitePaint => _white == default ? _white = Standard.Add(s_white) : _white;

	private ulong Caster(Vector3 at, float half) => Spawn(Meshes.Add(Mesh.Cuboid()), WhitePaint, new() { Translation = at, Scale = new(half * 2) });
	private ulong Caster() => Caster(s_box.Center, s_box.Half);
	private void Wall() => Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), WhitePaint);

	/// <summary>
	/// The picture shows a plane, and every pixel of it the light of the lamps that no box is in the way of. Those near an edge of a shadow do not count.
	/// </summary>
	/// <returns>For each lamp in how many pixels a box is in its way.</returns>
	private int[] ShowsShadows(Transform camera, Vector3 normal, Vector3 onPlane, Lamp[] lamps, Box[] boxes, float margin = 0.04f, float extent = 1000)
	{
		var dark = new int[lamps.Length];
		var lit = 0;
		for (var pixel = 0; pixel < 64 * 64; pixel++)
		{
			var (x, y) = (pixel % 64, pixel / 64);
			var ray = Vector3.Transform(RayOf(x, y), camera.Rotation);
			var p = camera.Translation + ray * (Vector3.Dot(onPlane - camera.Translation, normal) / Vector3.Dot(ray, normal));
			if (boxes.Any(box => box.IsBetween(camera.Translation, p, margin)) || MathF.Max(MathF.Abs(p.X), MathF.Abs(p.Y)) > extent)
				continue;
			var sum = Vector3.Zero;
			var isClear = true;
			var isDark = new bool[lamps.Length];
			for (var i = 0; i < lamps.Length && isClear; i++)
			{
				var from = lamps[i].From(p);
				isDark[i] = lamps[i].Casts && boxes.Any(box => box.IsBetween(from, p, -margin));
				isClear = !lamps[i].Casts || isDark[i] == boxes.Any(box => box.IsBetween(from, p, margin));
				if (!isDark[i])
					sum += lamps[i].Light(normal, -ray, p);
			}
			if (!isClear)
				continue;
			ShowsAbout(sum, x, y);
			lit += sum.X > 0.02f ? 1 : 0;
			for (var i = 0; i < lamps.Length; i++)
				dark[i] += isDark[i] ? 1 : 0;
		}
		Assert.True(lit > 500, $"{lit} lit pixels");
		return dark;
	}

	/// <summary>The wall with the cube before it, in its shadow or not.</summary>
	private int ShowsShadow(PointLight light, Transform? at = null, bool isShadowed = true)
		=> ShowsShadows(s_eye, Vector3.UnitZ, Vector3.Zero, [Lamp.Of(light, at ?? s_light) with { Casts = isShadowed }], [s_box])[0];

	private (int X, int Y) PixelOf(Vector3 onWall)
	{
		var half = 5 * MathF.Tan(MathF.PI / 8);
		return ((int)((onWall.X / half + 1) * 32), (int)((1 - onWall.Y / half) * 32));
	}

	private void IsDark(Vector3 onWall) => Assert.Equal(Black, Pixel(PixelOf(onWall).X, PixelOf(onWall).Y));

	// Each cube stands off to one side, so that a face that is turned, mirrored or another one's has its shadow elsewhere.
	[GpuTheory]
	[InlineData(ShadowFilteringMethod.Gaussian)]
	[InlineData(ShadowFilteringMethod.Hardware2x2)]
	public void SixDirections(ShadowFilteringMethod filter)
	{
		World.Entity(_camera).Set(filter);
		var middle = new Vector3(0.5f, -0.4f, 0.3f);
		var bulb = s_bulb with { Intensity = 400_000 };
		Light(bulb, new() { Translation = middle });
		var wall = Meshes.Add(Mesh.Rectangle(10, 10));
		var directions = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
		(Vector3 Across, Vector3 Up) AxesOf(Vector3 to) => (new(to.Y, to.Z, to.X), new(to.Z, to.X, to.Y));
		var boxes = directions.Select(to => new Box(middle + to * 1.5f + AxesOf(to).Across * 0.6f + AxesOf(to).Up * 0.3f, 0.15f)).ToArray();
		foreach (var (to, box) in directions.Zip(boxes))
		{
			Spawn(wall, WhitePaint, (new Transform { Translation = middle + to * 5 }).LookingAt(middle + to * 9, AxesOf(to).Up));
			Caster(box.Center, box.Half);
		}
		foreach (var to in directions)
		{
			// Between the cube and the wall, looking at where its shadow is.
			var shadow = middle + to * 5 + AxesOf(to).Across * 2 + AxesOf(to).Up;
			var camera = new Transform { Translation = shadow - to * 2.6f }.LookingAt(shadow, AxesOf(to).Up);
			World.Get<Transform>(_camera) = camera;
			Frame();
			Assert.Equal(6, Maps.Views.Count);
			Assert.True(ShowsShadows(camera, -to, shadow, [Lamp.Of(bulb, new() { Translation = middle })], boxes, 0.02f)[0] > 300);
			Assert.Equal(Black, Pixel());
		}
	}

	[GpuTheory]
	[InlineData(ShadowFilteringMethod.Gaussian)]
	[InlineData(ShadowFilteringMethod.Hardware2x2)]
	public void NoSeamBetweenFaces(ShadowFilteringMethod filter)
	{
		World.Entity(_camera).Set(filter);
		var bulb = s_bulb with { Intensity = 600_000 };
		Light(bulb);
		var ball = s_white with { DoubleSided = true, CullMode = CullMode.None };
		Spawn(Meshes.Add(Mesh.Sphere(5, 60)), ball);
		// To the corners of the cube, the middles of its edges and of its faces.
		for (var i = 0; i < 27; i++)
		{
			var to = new Vector3(i % 3 - 1, i / 3 % 3 - 1, i / 9 - 1);
			if (to == Vector3.Zero)
				continue;
			var camera = new Transform { Translation = new(0.3f, 0.2f, -0.1f) };
			camera = camera.LookingAt(camera.Translation + to, new(0.1f, 0.9f, 0.3f));
			World.Get<Transform>(_camera) = camera;
			Frame();
			for (var pixel = 0; pixel < 64 * 64; pixel++)
			{
				var (x, y) = (pixel % 64, pixel / 64);
				var ray = Vector3.Transform(RayOf(x, y), camera.Rotation);
				var b = Vector3.Dot(camera.Translation, ray);
				var p = camera.Translation + ray * (-b + MathF.Sqrt(b * b - camera.Translation.LengthSquared() + 25));
				var expected = Srgb(LightMath.Radiance(s_white, -Vector3.Normalize(p), -ray, p, bulb, new()).X);
				Assert.True(expected is > 100 and < 250 && Math.Abs(Pixel(x, y).R - expected) <= 4, $"to {to}, ({x}, {y}): expected {expected}, got {Pixel(x, y)}");
			}
		}
	}

	[GpuFact]
	public void CasterNearerThanNearZCastsNone()
	{
		Wall();
		Caster();
		// It is 3.9 m to 4.5 m away from the one, and 3.7 m to 4.6 m from the other. Both at once, as each has to have its own.
		var (far, near) = (s_bulb with { Color = Color.Red, ShadowMapNearZ = 5 }, s_bulb with { Color = Color.Green, ShadowMapNearZ = 1 });
		var other = At(1, 2.5f, 4);
		Light(far, s_light);
		Light(near, other);
		Frame();
		Assert.True(ShowsShadows(s_eye, Vector3.UnitZ, Vector3.Zero, [Lamp.Of(far, s_light) with { Casts = false }, Lamp.Of(near, other)], [s_box])[1] > 50);
		// What is nearer than that shines through walls, also through one that is all around it.
		Caster(other.Translation, 0.4f);
		Frame();
		Assert.True(ShowsShadows(s_eye, Vector3.UnitZ, Vector3.Zero, [Lamp.Of(far, s_light) with { Casts = false }, Lamp.Of(near, other)], [s_box])[1] > 50);
	}

	/// <summary>
	/// How much light of a lamp gets to a point of a plane through the origin that nothing but itself shadows, with the Gaussian filter: shadows.wesl and
	/// shadow_sampling.wesl of Bevy 0.20 once more, with the default biases and size.
	/// </summary>
	/// <param name="light">Where the lamp is.</param>
	/// <param name="p">The point.</param>
	/// <param name="normal">Of the plane.</param>
	/// <param name="off">The map is off by so many of its pixels, towards more shadow: a GPU puts the corners of what it draws on a grid of 1/256.</param>
	private static float LightOnPlane(Vector3 light, Vector3 p, Vector3 normal, float off)
	{
		const int Size = 1024;
		var toLight = light - p;
		var distance = MathF.Max(MathF.Abs(toLight.X), MathF.Max(MathF.Abs(toLight.Y), MathF.Abs(toLight.Z)));
		// In the space of the cube, whose z goes the other way.
		var to = p + Vector3.Normalize(toLight) * s_bulb.ShadowDepthBias + normal * (s_bulb.ShadowNormalBias * 2 / Size * MathF.Sqrt(2) * distance) - light;
		to.Z = -to.Z;
		var depth = 1 / MathF.Abs(to[LongestOf(to)]);
		var z = Vector3.Normalize(to);
		var sign = z.Z >= 0 ? 1 : -1;
		var a = -1 / (sign + z.Z);
		var (x, y) = (new Vector3(1 + sign * z.X * z.X * a, sign * z.X * z.Y * a, -sign * z.X), new Vector3(z.X * z.Y * a, sign + z.Y * z.Y * a, -z.Y));
		var sum = 0f;
		foreach (var (u, v, weight) in new[]
		{
			(0.125f, -0.375f, 0.157112f), (-0.125f, 0.375f, 0.157112f), (0.625f, 0.125f, 0.138651f), (-0.375f, -0.625f, 0.130251f),
			(-0.625f, 0.625f, 0.114946f), (-0.875f, -0.125f, 0.114946f), (0.375f, 0.875f, 0.107982f), (0.875f, -0.875f, 0.079001f),
		})
			sum += weight * Sample(to + (x * u + y * v) * 0.003f * distance);
		return sum;

		static int LongestOf(Vector3 v)
		{
			var size = Vector3.Abs(v);
			return size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
		}

		// The four pixels around, each lit or not.
		float Sample(Vector3 direction)
		{
			var axis = LongestOf(direction);
			direction /= MathF.Abs(direction[axis]);
			var (u, v) = (PixelsOf(direction[(axis + 1) % 3]) - 0.5f, PixelsOf(direction[(axis + 2) % 3]) - 0.5f);
			var (left, top) = (MathF.Floor(u), MathF.Floor(v));
			var lit = 0f;
			for (var i = 0; i < 4; i++)
			{
				var (isRight, isBelow) = (i % 2 == 1, i > 1);
				var texel = direction;
				texel[(axis + 1) % 3] = MiddleOf(left + (isRight ? 1 : 0));
				texel[(axis + 2) % 3] = MiddleOf(top + (isBelow ? 1 : 0));
				if (depth >= Stored(texel))
					lit += (isRight ? u - left : 1 - u + left) * (isBelow ? v - top : 1 - v + top);
			}
			return lit;
		}

		// The plane as it is in a pixel of the map; one past the edge is of the side next to it.
		float Stored(Vector3 texel)
		{
			var axis = LongestOf(texel);
			texel /= MathF.Abs(texel[axis]);
			var step = 0f;
			for (var i = axis + 1; i < axis + 3; i++)
			{
				texel[i % 3] = MiddleOf(MathF.Floor(PixelsOf(texel[i % 3])));
				step += MathF.Abs(normal[i % 3]) * 2 / Size;
			}
			texel.Z = -texel.Z;
			return MathF.Max(0, (off * step - Vector3.Dot(texel, normal)) / Vector3.Dot(light, normal));
		}

		static float PixelsOf(float at) => (at + 1) / 2 * Size;
		static float MiddleOf(float pixel) => (pixel + 0.5f) / Size * 2 - 1;
	}

	/// <summary>
	/// A plane through the origin shows no shadow of itself with Hardware2x2, and with Gaussian as little as in Bevy: when light comes in very flat, some samples
	/// of so wide a kernel are in the surface.
	/// </summary>
	private void ShadowsNothingOfItself(PointLight light, Transform at, Vector3 normal)
	{
		var bulb = Light(light, at);
		var camera = World.Get<Transform>(_camera);
		foreach (var filter in new[] { ShadowFilteringMethod.Hardware2x2, ShadowFilteringMethod.Gaussian })
		{
			World.Entity(_camera).Set(filter);
			Frame();
			var lit = 0;
			for (var i = 0; i < 64 * 64; i++)
			{
				var ray = Vector3.Transform(RayOf(i % 64, i / 64), camera.Rotation);
				var distance = -Vector3.Dot(camera.Translation, normal) / Vector3.Dot(ray, normal);
				var p = camera.Translation + ray * distance;
				if (distance <= 0 || MathF.Max(MathF.Abs(p.X), MathF.Max(MathF.Abs(p.Y), MathF.Abs(p.Z))) > 49)
					continue;
				var (least, most) = filter == ShadowFilteringMethod.Hardware2x2 ? (1, 1)
					: (LightOnPlane(at.Translation, p, normal, 0.02f), LightOnPlane(at.Translation, p, normal, -0.02f));
				var open = LightMath.Radiance(s_white, normal, -ray, p, light, at).X;
				var shown = Pixel(i % 64, i / 64).R;
				Assert.True(shown >= Srgb(open * least) - 3 && shown <= Srgb(open * most) + 3,
					$"{filter}, light {at.Translation}, ({i % 64}, {i / 64}): {shown}, not {Srgb(open * least)} to {Srgb(open * most)}; {Srgb(open)} without shadows");
				lit += shown > 20 ? 1 : 0;
			}
			Assert.True(lit > 1000, $"{lit} lit pixels");
		}
		World.Delete(bulb);
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(45)]
	[InlineData(70)]
	[InlineData(80)]
	public void PointFlatPlaneHasNoAcne(float degrees)
	{
		Spawn(Meshes.Add(Mesh.Rectangle(100, 100)), WhitePaint);
		var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
		ShadowsNothingOfItself(s_bulb, At(sin * 6, 0, cos * 6), Vector3.UnitZ);
	}

	// All around a light over it, and flat along it far away.
	[GpuFact]
	public void FloorUnderAPointLightHasNoAcne()
	{
		Spawn(Meshes.Add(Mesh.Plane3d(100, 100)), WhitePaint);
		World.Get<Transform>(_camera) = At(0, 1.8f, 0).LookingAt(new(0, 0, -6), Vector3.UnitY);
		foreach (var at in new[] { At(0, 2, -5), At(4, 1, -8), At(-0.7f, 6, 3) })
			ShadowsNothingOfItself(s_bulb with { Range = 60, Intensity = 1_000_000 }, at, Vector3.UnitY);
	}

	// A cube of 1 m on the ground, lit from behind: its dark side goes over into its shadow.
	[GpuTheory]
	[InlineData(1)]
	[InlineData(0.3f)]
	[InlineData(3)]
	public void PointShadowTouchesItsCube(float height)
	{
		using var h = new RenderHarness(512, 512, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var world = h.App.GetWorld();
		var (meshes, materials) = (h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>());
		h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		var white = new MeshMaterial3d<StandardMaterial> { Material = materials.Add(s_white) };
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = meshes.Add(Mesh.Plane3d(20, 20)) }).Set(white);
		world.Entity().Set(At(0, 0.5f, 0)).Set(new Mesh3d { Mesh = meshes.Add(Mesh.Cuboid()) }).Set(white);
		world.Entity().Set(At(0, 1.2f, 3.2f).LookingAt(new(0, 0, 0.5f), Vector3.UnitY)).Set(Tonemapping.None).Set(Msaa.Off).Set(new Camera3d())
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		world.Entity().Set(At(0, 4, -4 / height)).Set(s_bulb);
		h.Frame();
		Assert.Empty(h.Errors);
		for (var x = 200; x <= 312; x += 16)
		{
			// From the dark side of the cube down to well into the shadow, the foot in the middle.
			var bright = Enumerable.Range(220, 50).Count(y => h.Pixel(x, y).R > 10);
			Assert.True(bright <= 2, $"{bright} bright pixels at the foot of the cube, at {x}");
			Assert.True(h.Pixel(20, 256).R > 10);
		}
	}

	// Moved past the cube towards the light, the wall is no longer in its shadow.
	[GpuFact]
	public void PointDepthBiasIsInMetres()
	{
		Wall();
		Caster();
		var light = Light(s_bulb with { ShadowDepthBias = 0.8f }, s_light);
		Frame();
		IsDark(s_shadow);
		World.Get<PointLight>(light).ShadowDepthBias = 3;
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
	}

	// Along the normal by so many pixels of the map, as wide as they are at the wall and across their diagonal.
	[GpuFact]
	public void PointNormalBiasIsInPixelsOfTheMap()
	{
		Map.Size = 256;
		Wall();
		// Its side towards the light is 1.2 m from the wall: moved that far, the wall is no longer behind it.
		Box box = new(new(0, 0, 1), 0.2f);
		Caster(box.Center, box.Half);
		var (at, pixel) = (At(0, 0, 4), 4 * 2f / 256 * MathF.Sqrt(2));
		var camera = At(1.5f, 0, 5).LookingAt(new(0.1f, 0, 0), Vector3.UnitY);
		World.Get<Transform>(_camera) = camera;
		var light = Light(s_bulb with { ShadowDepthBias = 0, ShadowNormalBias = 1.1f / pixel }, at);
		Frame();
		Assert.Equal(Black, Pixel());
		World.Get<PointLight>(light).ShadowNormalBias = 1.3f / pixel;
		Frame();
		ShowsShadows(camera, Vector3.UnitZ, Vector3.Zero, [Lamp.Of(s_bulb, at) with { Casts = false }], [box], extent: 2.9f);
	}

	[GpuFact]
	public void NinthPointLightShinesWithoutShadow()
	{
		Spawn(Meshes.Add(Mesh.Rectangle(12, 12)), WhitePaint);
		Caster();
		// Each a little farther from the wall and the camera than the last, all along the same line.
		var bulb = s_bulb with { Range = 100, Intensity = 200_000 };
		var places = Enumerable.Range(0, 9).Select(i => new Transform { Translation = s_light.Translation + s_toLight * i }).ToArray();
		var lights = places.Reverse().Select(at => Light(bulb, at)).ToArray();
		void ShowsAllBut(int without, Transform camera)
		{
			_h.Frame();
			Assert.Equal(48, Maps.Views.Count);
			var lamps = places.Select((at, i) => Lamp.Of(bulb, at) with { Casts = i != without }).ToArray();
			var dark = ShowsShadows(camera, Vector3.UnitZ, Vector3.Zero, lamps, [s_box], extent: 5.9f);
			Assert.All(dark, (count, i) => Assert.Equal(i != without, count > 3));
			var error = Assert.Single(_h.Errors);
			Assert.Equal(("lights", "More than 8 point lights in view have shadow maps: only the 8 nearest to a camera cast shadows."), (error.Source, error.Error.Message));
		}
		ShowsAllBut(8, s_eye);
		// To the last of them, and up, so that the cube does not hide its shadow: now the first is the farthest.
		var camera = new Transform { Translation = s_shadow + s_toLight * 14 + new Vector3(0, 6, 0) }.LookingAt(s_shadow, Vector3.UnitY);
		World.Get<Transform>(_camera) = camera;
		ShowsAllBut(0, camera);

		// Another camera that is near the first one gives it back its shadow, and takes that of the one that is the farthest from both.
		World.Entity(SpawnCamera(s_eye, 1)).Set(Msaa.Off);
		_h.Frame();
		var distances = places.Select(at => MathF.Min(Vector3.Distance(at.Translation, camera.Translation), Vector3.Distance(at.Translation, s_eye.Translation))).ToArray();
		var farthest = Array.IndexOf(distances, distances.Max());
		Assert.InRange(farthest, 1, 7);
		ShowsAllBut(farthest, s_eye);

		World.Delete(lights[8 - farthest]);
		_h.Frame();
		IsDark(s_shadow);
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void TooManyOfBothKindsAreBothReported()
	{
		for (var i = 0; i < 9; i++)
		{
			Light(s_bulb, s_light);
			Light(new SpotLight { ShadowMapsEnabled = true }, s_light);
		}
		_h.Frame();
		_h.Frame();
		Assert.Equal(["More than 8 point lights", "More than 8 spot lights"], _h.Errors.Select(e => e.Error.Message[..e.Error.Message.IndexOf(" in view")]).Order());
	}

	[GpuFact]
	public void AllKindsTogether()
	{
		Wall();
		var box = new Box(new(0, 0, 1), 0.15f);
		Caster(box.Center, box.Half);
		var lamps = new List<Lamp>();
		// Two rings of lights, whose shadows are two rings on the wall. In three colours, so that one of so many can be told.
		var colors = new[] { Color.Srgb(1, 0, 0), Color.Srgb(0, 1, 0), Color.Srgb(0, 0, 1) };
		for (var i = 0; i < 8; i++)
		{
			var (sin, cos) = MathF.SinCos((i + 0.5f) * MathF.PI / 4);
			var (bulb, at) = (s_bulb with { Intensity = 70_000, Color = colors[lamps.Count % 3], ShadowMapNearZ = 0.1f * (i + 1) }, At(cos * 3, sin * 3, 3));
			Light(bulb, at);
			lamps.Add(Lamp.Of(bulb, at));
			(sin, cos) = MathF.SinCos(i * MathF.PI / 4);
			var (spot, from) = (new SpotLight { Intensity = 35_000, Color = colors[lamps.Count % 3], ShadowMapsEnabled = true }, At(cos * 1.8f, sin * 1.8f, 3).LookingAt(box.Center, Vector3.UnitZ));
			Light(spot, from);
			lamps.Add(Lamp.Of(spot, from));
		}
		var (sun, high) = (new DirectionalLight { Illuminance = 150, Color = colors[lamps.Count % 3], ShadowMapsEnabled = true }, Towards(-0.4f, 0.2f, 1));
		Light(sun, high);
		lamps.Add(Lamp.Of(sun, high));
		Frame();
		Assert.Equal(8 * 6 + 8 + 4, Maps.Views.Count);
		for (var i = 0; i < lamps.Count; i++)
		{
			var (without, with) = InShadowOf(i);
			Assert.True(without < 250 && without - with > 6, $"the shadow of light {i} should be one that can be told: {with} of {without}");
		}
		Assert.All(ShowsShadows(s_eye, Vector3.UnitZ, Vector3.Zero, [.. lamps], [box], 0.03f), count => Assert.True(count > 5, $"{count} dark pixels"));

		// In the middle of the shadow of a light: as if it cast none, and as it is.
		(int Without, int With) InShadowOf(int shadow)
		{
			var to = box.Center - lamps[shadow].From(box.Center);
			var p = box.Center - to / to.Z;
			var one = lamps.Select(lamp => lamp.Light(Vector3.UnitZ, Vector3.Normalize(Eye - p), p)).ToArray();
			var all = one.Aggregate(Vector3.Zero, (sum, light) => sum + light);
			return (Srgb(all[shadow % 3]), Srgb(all[shadow % 3] - one[shadow][shadow % 3]));
		}
	}

	[GpuFact]
	public void UnusedMapsAreFreed()
	{
		Caster();
		var (bulb, sun) = (Light(s_bulb, s_light), Light(new DirectionalLight { ShadowMapsEnabled = true }));
		Frame();
		Assert.Equal((1024, 2048, 10), (Maps.Cubes!.Size, Maps.Flat.Size, Maps.Views.Count));
		World.Get<PointLight>(bulb).ShadowMapsEnabled = false;
		for (var i = 0; i < 61; i++)
			Frame();
		Assert.Equal((1, 2048, 4), (Maps.Cubes.Size, Maps.Flat.Size, Maps.Views.Count));
		World.Get<DirectionalLight>(sun).ShadowMapsEnabled = false;
		for (var i = 0; i < 61; i++)
			Frame();
		Assert.Equal((1, 1, 0), (Maps.Cubes.Size, Maps.Flat.Size, Maps.Views.Count));
	}

	[GpuFact]
	public void PointShadowGoesWithItsLight()
	{
		Wall();
		Caster();
		var light = Light(s_bulb, s_light);
		Frame();
		Assert.True(ShowsShadow(s_bulb) > 50);
		foreach (var at in new[] { At(-2, 2, 4), At(0.5f, -1, 1.5f), At(3, 0.5f, 3) })
		{
			World.Get<Transform>(light) = at;
			Frame();
			Assert.True(ShowsShadow(s_bulb, at) > 50);
		}
		World.Get<Transform>(light) = s_light;
		World.Get<PointLight>(light).ShadowMapsEnabled = false;
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		World.Get<PointLight>(light).ShadowMapsEnabled = true;
		Frame();
		Assert.True(ShowsShadow(s_bulb) > 50);

		// One that casts none shows whether something is left of the other.
		Light(s_bulb with { ShadowMapsEnabled = false }, s_light);
		World.Entity(light).Set(Visibility.Hidden);
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		World.Entity(light).Set(Visibility.Inherited);
		Frame();
		ShowsShadows(s_eye, Vector3.UnitZ, Vector3.Zero, [Lamp.Of(s_bulb, s_light), Lamp.Of(s_bulb, s_light) with { Casts = false }], [s_box]);
		World.Delete(light);
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		Assert.Empty(Maps.Views);
	}

	[GpuFact]
	public void MapSizeOfPointLightsChangesWhilePlaying()
	{
		Assert.Equal(1024, Map.Size);
		Wall();
		Caster();
		Light(s_bulb, s_light);
		foreach (var size in new[] { 256, 2048, 1024 })
		{
			Map.Size = size;
			Frame();
			Assert.Equal(size, Maps.Cubes!.Size);
			Assert.True(ShowsShadow(s_bulb) > 50);
		}
		// It is not that of the other lights, whose size does not matter here.
		_h.App.GetResource<DirectionalLightShadowMap>().Size = 0;
		Frame();
		var reported = 0;
		foreach (var size in new[] { 0, 100_000, -1 })
		{
			Map.Size = size;
			_h.Frame();
			_h.Frame();
			Assert.Equal(++reported, _h.Errors.Count);
			Assert.Contains($"PointLightShadowMap.Size is {size}", _h.Errors[^1].Error.Message);
			ShowsShadow(s_bulb, isShadowed: false);
		}
		Map.Size = 512;
		_h.Frame();
		Assert.True(ShowsShadow(s_bulb) > 50);
		Assert.Equal(reported, _h.Errors.Count);
	}

	[GpuFact]
	public void WhatIsNotBetweenCastsNone()
	{
		var wall = Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), WhitePaint);
		Light(s_bulb, s_light);
		// Behind the light, and behind the wall.
		Caster(s_light.Translation + s_toLight * 1.4f, 0.3f);
		Caster(s_shadow - s_toLight * 1.4f, 0.3f);
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		var cube = Caster();
		Frame();
		Assert.True(ShowsShadow(s_bulb) > 50);
		World.Entity(wall).Set<NotShadowReceiver>();
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		World.Entity(wall).Unset<NotShadowReceiver>();
		World.Entity(cube).Set<NotShadowCaster>();
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
		World.Entity(cube).Unset<NotShadowCaster>().Set(RenderLayers.Layer(1));
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
	}

	// Only what can cast a shadow is drawn: nothing beyond the range, although it is ahead in a map, and in those maps alone that see it.
	[GpuFact]
	public void CastersAreCulledByFaceAndRange()
	{
		// The GPU finds that later: all is queued then.
		_h.CullsOnGpu(false);
		var bulb = Light(s_bulb with { Range = 5 }, At(0, 0, 2));
		int[] Drawn()
		{
			Frame();
			var cameras = _h.Render.App.GetResource<ExtractedViews>().Views.Count;
			return Enumerable.Range(0, Maps.Views.Count).Select(i => Phases[cameras + i].Opaque.Count).ToArray();
		}
		var cube = Caster(new(3, 0, 2), 0.3f);
		Assert.Equal([1, 0, 0, 0, 0, 0], Drawn());
		foreach (var (at, expected) in new (Vector3, int[])[]
		{
			(new(-3, 0, 2), [0, 1, 0, 0, 0, 0]), (new(0, 3, 2), [0, 0, 1, 0, 0, 0]), (new(0, -3, 2), [0, 0, 0, 1, 0, 0]),
			(new(0, 0, -1), [0, 0, 0, 0, 1, 0]), (new(0, 0, 5), [0, 0, 0, 0, 0, 1]),
			(new(2, 2, 2), [1, 0, 1, 0, 0, 0]),
			// Touches the ball, and then no more. 3.2 m along each axis is less than the range, but the way there is longer.
			(new(5.2f, 0, 2), [1, 0, 0, 0, 0, 0]), (new(5.4f, 0, 2), new int[6]), (new(3.7f, 3.7f, 5.7f), new int[6]),
		})
		{
			World.Get<Transform>(cube).Translation = at;
			Assert.Equal((at, string.Join(' ', expected)), (at, string.Join(' ', Drawn())));
		}
		World.Entity(cube).Set<NoFrustumCulling>();
		Assert.Equal([1, 1, 1, 1, 1, 1], Drawn());
		World.Entity(cube).Unset<NoFrustumCulling>();
		foreach (var range in new[] { 8, float.PositiveInfinity })
		{
			World.Get<PointLight>(bulb).Range = range;
			Assert.Equal(3, Drawn().Sum());
		}

		// Beyond the range of the nearest light, and in the first map of the next.
		World.Get<PointLight>(bulb).Range = 5;
		World.Get<Transform>(cube).Translation = new(13, 0, 2);
		Light(s_bulb with { Range = 5 }, At(10, 0, 2));
		World.Get<Transform>(_camera) = At(5, 0, 20);
		World.Get<Transform>(bulb) = At(4, 0, 2);
		Assert.Equal([0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0], Drawn());
	}

	// The edge of a shadow across the picture: with Gaussian it is several pixels wide, with Hardware2x2 hardly one. To each side, so in each map, and
	// between them, where the axes of the kernel are none of the cube.
	[GpuFact]
	public void GaussianIsSofterThanHardware()
	{
		var wall = Spawn(Meshes.Add(Mesh.Rectangle(6, 6)), WhitePaint);
		var edge = Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Standard.Add(s_white with { DoubleSided = true, CullMode = CullMode.None }));
		Light(s_bulb with { Intensity = 1_000_000 });
		foreach (var towards in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ, new(1, 0, 1), new(-1, 0, 1), new(2, 1, -3) })
		{
			var to = Vector3.Normalize(towards);
			var side = Vector3.Normalize(Vector3.Cross(to, new(to.Y, to.Z, to.X)));
			var up = Vector3.Cross(side, to);
			foreach (var across in new[] { side, up })
			{
				var other = across == side ? up : side;
				World.Get<Transform>(wall) = new Transform { Translation = to * 6 }.LookingAt(to * 9, up);
				// Its edge is right ahead.
				World.Get<Transform>(edge) = new Transform { Translation = to * 3 + across }.LookingAt(to * 9 + across, up);
				World.Get<Transform>(_camera) = new Transform { Translation = to * 5.8f }.LookingAt(to * 9, other);
				int Half(ShadowFilteringMethod filter)
				{
					World.Entity(_camera).Set(filter);
					Frame();
					var row = Enumerable.Range(0, 64).Select(x => LinearOf(Pixel(x, 32)).X).ToArray();
					Assert.True(row.Max() > 0.01f && row.Min() < 0.001f, string.Join(' ', row));
					return row.Count(light => light > row.Max() * 0.05f && light < row.Max() * 0.95f);
				}
				var (soft, hard) = (Half(ShadowFilteringMethod.Gaussian), Half(ShadowFilteringMethod.Hardware2x2));
				// The farthest samples are 16 mm to each side, 3 thousandths of the 6 m or less, and a pixel is 2.6 mm.
				Assert.True(soft is >= 9 and <= 15 && hard <= 6, $"to {to}, across {across}: {soft} pixels, {hard} with Hardware2x2");
			}
		}
	}

	public static TheoryData<bool, Aabb, Transform, float> BoxesAndRanges => new()
	{
		{ true, new() { HalfExtents = new(1) }, At(3, 0, 0), 2.01f },
		{ false, new() { HalfExtents = new(1) }, At(3, 0, 0), 1.99f },
		{ true, new() { HalfExtents = new(1) }, At(0.1f, 0, 0), 0 },
		{ true, new() { Center = new(-2, 0, 0), HalfExtents = new(1) }, At(3, 0, 0), 0.1f },
		{ true, new() { HalfExtents = new(1) }, At(6, 0, 0) with { Scale = new(4, 1, 1) }, 2.01f },
		// Turned by a quarter it is long the other way.
		{ true, new() { HalfExtents = new(1, 3, 1) }, At(5, 0, 0) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) }, 2.01f },
		{ false, new() { HalfExtents = new(3, 1, 1) }, At(5, 0, 0) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) }, 3.9f },
		{ true, new() { HalfExtents = new(float.PositiveInfinity, 1, 1) }, At(500, 0, 0), 1 },
		{ false, new() { HalfExtents = new(float.PositiveInfinity, 1, 1) }, At(500, 5, 0), 1 },
		{ true, new() { HalfExtents = new(1) }, At(1e6f, 0, 0), float.PositiveInfinity },
		{ false, new() { HalfExtents = new(1) }, At(float.NaN, 0, 0), 5 },
		// One without an end on any side is everywhere.
		{ true, new() { HalfExtents = new(float.PositiveInfinity) }, At(500, 0, 0) with { Scale = Vector3.Zero }, 1 },
		{ true, new() { HalfExtents = new(float.PositiveInfinity) }, At(float.NaN, 0, 0), 1 },
	};

	[Theory]
	[MemberData(nameof(BoxesAndRanges))]
	public void BoxIsWithinARange(bool expected, Aabb box, Transform at, float range)
	{
		var from = new Vector3(7, 8, 9);
		Assert.Equal(expected, box.IsWithin((at with { Translation = at.Translation + from }).ToMatrix(), from, range));
	}

	[GpuFact]
	public void PointLightsNoOneCanUseCastNothing()
	{
		Wall();
		Caster();
		foreach (var value in new[] { float.NaN, float.PositiveInfinity })
		{
			foreach (var bad in new[] { s_bulb with { ShadowDepthBias = value }, s_bulb with { ShadowNormalBias = value }, s_bulb with { ShadowMapNearZ = value } })
			{
				var light = Light(bad, s_light);
				Frame();
				ShowsShadow(s_bulb, isShadowed: false);
				World.Delete(light);
			}
		}
		foreach (var near in new[] { 0f, -1 })
		{
			var light = Light(s_bulb with { ShadowMapNearZ = near }, s_light);
			Frame();
			Assert.True(ShowsShadow(s_bulb) > 50);
			World.Delete(light);
		}
	}

	// What a GPU without cube arrays gets.
	[GpuFact]
	public void ShaderWithoutCubeArraysLights()
	{
		Wall();
		Caster();
		Light(s_bulb, s_light);
		Frame();
		var shaders = _h.Shaders;
		var handle = Enumerable.Range(0, shaders.Count).Select(i => new Handle<Shader>((uint)i, 1)).Single(shader => shaders.GetMut(shader).ImportName == "tinyecs::point_shadows");
		shaders.GetMut(handle).Source = ShadowShader.NoPointShadows;
		Frame();
		ShowsShadow(s_bulb, isShadowed: false);
	}
}
