using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What a 3D camera with a <see cref="GeneratedEnvironmentMapLight"/> shows of what it lights: nothing else shines.</summary>
public sealed class EnvironmentMapTests : LitScene
{
	/// <summary>The intensity with which light of the cube comes to the picture exactly as it is.</summary>
	private static readonly float s_asItIs = 1 / LightMath.Exposure;

	/// <summary>A white one: it sends back all light that it gets.</summary>
	private static StandardMaterial Metal(float roughness) => new() { Metallic = 1, PerceptualRoughness = roughness };

	/// <summary>It mirrors nothing.</summary>
	private static StandardMaterial Chalk(float color = 1) => new() { BaseColor = OfLight(color, color, color), PerceptualRoughness = 1, Reflectance = 0 };

	internal static Color OfLight(float r, float g, float b)
	{
		static float Encoded(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
		return Color.Srgb(Encoded(r), Encoded(g), Encoded(b));
	}

	/// <summary>Light by its direction in the world, of length 1.</summary>
	internal static Image CubeBy(int size, Func<Vector3, Vector3> light)
	{
		var pixels = new Half[6 * size * size * 4];
		for (var i = 0; i < pixels.Length / 4; i++)
		{
			var direction = Image.CubeDirection(i / (size * size), (i % size + 0.5f) * 2 / size - 1, (i / size % size + 0.5f) * 2 / size - 1);
			var color = light(Vector3.Normalize(direction with { Z = -direction.Z }));
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((Half)color.X, (Half)color.Y, (Half)color.Z, Half.One);
		}
		return new() { Width = size, Height = size, Format = ImageFormat.Rgba16Float, IsCube = true, Data = MemoryMarshal.AsBytes<Half>(pixels).ToArray() };
	}

	private static Image HalfASky() => CubeBy(64, direction => direction.Y > 0 ? Vector3.One : Vector3.Zero);

	private EnvironmentMaps Maps => _h.Render.App.GetResource<EnvironmentMaps>();

	private ref GeneratedEnvironmentMapLight SetMap(Image image, ulong? camera = null)
	{
		var entity = camera ?? _camera;
		World.Entity(entity).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = _h.Images.Add(image), Intensity = s_asItIs });
		return ref World.Get<GeneratedEnvironmentMapLight>(entity);
	}

	private void See(Vector3 from, Vector3 up) => World.Get<Transform>(_camera) = Transform.FromXYZ(from.X, from.Y, from.Z).LookingAt(Vector3.Zero, up);

	// Its front is where the camera would be that looks at it.
	private static Transform Facing(Vector3 normal) => new Transform().LookingAt(-normal, MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY);

	private ulong Mirror(StandardMaterial material, Vector3 normal) => Spawn(Meshes.Add(Mesh.Rectangle(8, 8)), material, Facing(normal));

	private static void IsNear(float expected, float actual, float most, string what)
		=> Assert.True(MathF.Abs(expected - actual) <= most, $"{what}: expected {expected}, got {actual}");

	private void IsNear(Vector3 expected, float share, string what, int x = 32, int y = 32)
	{
		var actual = LinearOf(Pixel(x, y));
		for (var i = 0; i < 3; i++)
			IsNear(expected[i], actual[i], share, $"{what}, {"rgb"[i]} at ({x}, {y})");
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(0.25f)]
	[InlineData(0.5f)]
	[InlineData(0.75f)]
	[InlineData(1)]
	public void WhiteFurnace(float roughness)
	{
		SetMap(SkyboxTests.Even(0.5f, 0.5f, 0.5f));
		Spawn(Meshes.Add(Mesh.UvSphere(1.5f, 64, 36)), Metal(roughness));
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (54, 32), (32, 9), (20, 44) })
			IsNear(new(0.5f), 0.01f, "metal", x, y);
		Assert.Equal(Black, Pixel(2, 2));
	}

	[GpuTheory]
	[InlineData(1, 1, 1.2f)]
	[InlineData(1, 1, 1.5f)]
	[InlineData(1, 0.5f, 2)]
	[InlineData(0.5f, 1, 1.5f)]
	public void MetalBrighterThanWhite(float metallic, float roughness, float color)
	{
		SetMap(SkyboxTests.Even(0.1f, 0.1f, 0.1f));
		var white = Metal(roughness) with { Metallic = metallic };
		var handle = Standard.Add(white);
		Spawn(Meshes.Add(Mesh.Rectangle(8, 8)), handle);
		Frame();
		var ofWhite = Pixel().R;
		var bright = white with { BaseColor = Color.Srgb(color, color, color) };
		Standard.GetMut(handle) = bright;
		Frame();
		Assert.InRange(Pixel().R, ofWhite, 254);
		IsNear(LightMath.Environment(bright, Vector3.UnitZ, Vector3.UnitZ, new(0.1f), new(0.1f)), 0.01f, "bright");
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(0.5f)]
	[InlineData(1)]
	public void DielectricInFurnace(float roughness)
	{
		SetMap(SkyboxTests.Even(0.5f, 0.5f, 0.5f));
		StandardMaterial white = new() { PerceptualRoughness = roughness };
		var handle = Standard.Add(white);
		Spawn(Meshes.Add(Mesh.UvSphere(1.5f, 64, 36)), handle);
		// Where the ray through a pixel hits the ball, the normal is.
		static (Vector3 N, Vector3 V) At(int x)
		{
			var ray = RayOf(x, 32);
			var toBall = Vector3.Dot(-Eye, ray);
			return (Vector3.Normalize(Eye + ray * (toBall - MathF.Sqrt(toBall * toBall - 25 + 1.5f * 1.5f))), -ray);
		}
		Frame();
		foreach (var x in new[] { 32, 45, 54 })
		{
			var expected = LightMath.Environment(white, At(x).N, At(x).V, new(0.5f), new(0.5f));
			IsNear(new(0.5f), 0.01f, "white", x);
			IsNear(expected, 0.01f, "white by the formula", x);
			Assert.InRange(Pixel(x).R, 0, Srgb(0.5f));
		}

		// Of what is no white, what is taken in shows: half a metal, and one that mirrors nothing, not even at its edge.
		foreach (var other in new[]
		{
			new StandardMaterial { PerceptualRoughness = roughness, Metallic = 0.5f, BaseColor = OfLight(0.8f, 0.4f, 0.1f), Reflectance = 0.8f },
			new StandardMaterial { PerceptualRoughness = roughness, BaseColor = OfLight(0.1f, 0.1f, 0.1f), Reflectance = 0 },
		})
		{
			Standard.GetMut(handle) = other;
			Frame();
			foreach (var x in new[] { 32, 45, 52 })
				IsNear(LightMath.Environment(other, At(x).N, At(x).V, new(0.5f), new(0.5f)), 0.01f, $"{other.BaseColor}", x);
		}
	}

	private void ShowsWhatTheSkyShows(Quaternion rotation, Image image)
	{
		SetMap(image).Rotation = rotation;
		World.Entity(_camera).Set(new Skybox { Image = World.Get<GeneratedEnvironmentMapLight>(_camera).EnvironmentMap, Brightness = s_asItIs, Rotation = rotation });
		var mirror = Mirror(Metal(0), Vector3.UnitZ);
		foreach (var (to, up) in SkyboxTests.s_looks)
		{
			World.Get<Transform>(_camera) = new Transform().LookingAt(to, up); // in the mirror, behind which nothing is drawn
			World.Entity(mirror).Set(Visibility.Hidden);
			Frame();
			var sky = Pixel();

			// Seen from that side, and from another one with the mirror half turned to it.
			World.Entity(mirror).Set(Visibility.Visible).Set(Facing(to));
			See(to * 5, up);
			Frame();
			AreAlike(sky, Pixel(), $"{to}, from there");
			World.Entity(mirror).Set(Facing(Vector3.Normalize(to + up)));
			See(up * 5, to);
			Frame();
			AreAlike(sky, Pixel(), $"{to}, from {up}");
		}
		World.Delete(mirror);

		static void AreAlike((int R, int G, int B, int A) a, (int R, int G, int B, int A) b, string where)
			=> Assert.True(Math.Abs(a.R - b.R) <= 3 && Math.Abs(a.G - b.G) <= 3 && Math.Abs(a.B - b.B) <= 3 && a.R + a.G + a.B > 100, $"{where}: the sky shows {a}, the mirror {b}");
	}

	[GpuFact]
	public void MirrorShowsTheSides()
	{
		SetMap(SkyboxTests.SixColors());
		var mirror = Mirror(Metal(0), Vector3.UnitZ);
		for (var face = 0; face < 6; face++)
		{
			var (to, up) = SkyboxTests.s_looks[face];
			World.Entity(mirror).Set(Facing(to));
			See(to * 5, up);
			Frame();
			Assert.Equal(SkyboxTests.s_sides[face], Pixel());
			World.Entity(mirror).Set(Facing(Vector3.Normalize(to + up)));
			See(up * 5, to);
			Frame();
			Assert.Equal(SkyboxTests.s_sides[face], Pixel());
		}
		World.Delete(mirror);
		ShowsWhatTheSkyShows(Quaternion.Identity, SkyboxTests.SixColors());
	}

	[GpuFact]
	public void RotationTurnsBoth()
	{
		// Every direction has a colour of its own.
		var places = CubeBy(64, direction => new Vector3(0.5f) + direction * 0.4f);
		foreach (var turn in new[] { Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), Quaternion.CreateFromYawPitchRoll(0.4f, -0.7f, 0.2f) })
			ShowsWhatTheSkyShows(turn * 3, places); // its length does not count

		// The diffuse light too: upside down.
		World.Entity(_camera).Unset<Skybox>();
		SetMap(HalfASky()).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
		var chalk = Mirror(Chalk(0.8f), Vector3.UnitY);
		See(new(0, 5, 0), Vector3.UnitZ);
		Frame();
		IsNear(Vector3.Zero, 0.016f, "up");
		World.Entity(chalk).Set(Facing(-Vector3.UnitY));
		See(new(0, -5, 0), Vector3.UnitZ);
		Frame();
		IsNear(new(0.8f), 0.016f, "down");
	}

	[GpuFact]
	public void RougherIsBlurrier()
	{
		// Linear light, so that the mean is that of light.
		SetMap(CubeBy(64, direction => direction.X > 0 ? new(0.8f) : Vector3.Zero));
		var mirror = Standard.Add(Metal(0));
		Spawn(Meshes.Add(Mesh.Rectangle(8, 8)), mirror);
		var last = float.PositiveInfinity;
		foreach (var roughness in new[] { 0, 0.25f, 0.5f, 0.75f, 1 })
		{
			Standard.GetMut(mirror).PerceptualRoughness = roughness;
			Frame();
			var row = Enumerable.Range(0, 64).Select(x => LinearOf(Pixel(x)).X).ToArray();
			IsNear(0.4f, row.Average(), 0.008f, $"mean at {roughness}");
			var slope = row.Zip(row.Skip(1), (left, right) => MathF.Abs(right - left)).Max();
			Assert.True(slope < last * 0.7f, $"at roughness {roughness} the steepest step is {slope}, before it was {last}");
			last = slope;
		}
	}

	[GpuFact]
	public void DiffuseOfHalfASky()
	{
		SetMap(HalfASky());
		var plane = Mirror(Chalk(0.8f), Vector3.UnitY);
		foreach (var (normal, share) in new[] { (Vector3.UnitY, 1), (Vector3.UnitZ, 0.5f), (-Vector3.UnitX, 0.5f), (-Vector3.UnitY, 0) })
		{
			World.Entity(plane).Set(Facing(normal));
			See(normal * 5, MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY);
			Frame();
			IsNear(new(0.8f * share), 0.016f, $"{normal}");
		}
	}

	/// <summary>The light in each pixel of a row through the middle of a ball that nearly fills a picture of that size.</summary>
	private static float[] RowOfBall(int size, StandardMaterial material, Image image, float intensity, Vector3 from)
	{
		using var h = new RenderHarness(size, size, camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		var world = h.App.GetWorld();
		world.Entity().Set(Transform.FromXYZ(from.X, from.Y, from.Z).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(Tonemapping.None).Set(Msaa.Off).Set(new Camera3d())
			.Set(new Camera { Target = new() { Image = h.Target }, ClearColor = ClearColorConfig.Custom(Color.Black) })
			.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = h.Images.Add(image), Intensity = intensity * s_asItIs });
		world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.UvSphere(1.5f, 128, 72)) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(material) });
		h.Frame();
		Assert.Empty(h.Errors);
		// The ball reaches over 0.76 of the picture.
		return [.. Enumerable.Range((int)(size * 0.15f), (int)(size * 0.7f)).Select(x => LinearOf(h.Pixel(x, size / 2)).X)];
	}

	private static void IsSmooth(float[] row)
	{
		Assert.True(row.Max() is > 0.1f and < 0.95f, $"its brightest pixel has {row.Max()}");
		for (var i = 1; i < row.Length; i++)
			IsNear(row[i - 1], row[i], 2.2f / 255, $"pixel {i}"); // and what a step of 8 bits is off
	}

	[GpuTheory]
	[InlineData(0, 1)]
	[InlineData(1, 1)]
	[InlineData(1, 0.75f)]
	public void SmallSunIsNoNoise(float metallic, float roughness)
	{
		var sky = CubeBy(256, _ => Vector3.Zero);
		MemoryMarshal.Cast<byte, Half>(sky.Data.AsSpan()).Slice((4 * 256 * 256 + 100 * 256 + 150) * 4, 3).Fill((Half)60_000); // a little up and right at -Z
		var material = Metal(roughness) with { Metallic = metallic, Reflectance = 0 };
		// All of its light, as from a sun: what the pixel takes of all directions, times its strength.
		var (u, v) = (150.5f / 128 - 1, 100.5f / 128 - 1);
		var light = 60_000 * (4f / (256 * 256)) / MathF.Pow(1 + u * u + v * v, 1.5f);
		var intensity = 0.25f / (light / MathF.PI);
		var row = RowOfBall(256, material, sky, intensity, new(0, 0, -5));
		IsSmooth(row);
		if (metallic == 0)
			IsNear(0.25f, row.Max(), 0.02f, "where it faces the sun");
	}

	private EnvironmentMap MapOf(Image image)
	{
		var handle = SetMap(image).EnvironmentMap;
		Frame();
		Assert.True(Maps.TryGet(handle, out var map));
		return map;
	}

	// Where the samples of neighbours are turned differently, their pattern jumps, which is a line across the glow of a small sun. They were where |z| passes 0.9.
	[GpuTheory]
	[InlineData(2)] // a roughness of 0.22
	[InlineData(3)] // and of 0.33
	public void NoLineAcrossTheGlow(int level)
	{
		var sun = Vector3.Normalize(new(0.4f, 0.3f, -1));
		var map = MapOf(CubeBy(512, direction => new(Vector3.Dot(direction, sun) > MathF.Cos(0.008f) ? 12_000 : 0.05f)));
		var width = 512 >> level;
		// The two pixels on either side of it, in each row.
		List<Vector3> directions = [];
		for (var y = 0; y < width; y++)
		{
			Vector3 At(int x) => Image.CubeDirection(4, (x + 0.5f) * 2 / width - 1, (y + 0.5f) * 2 / width - 1);
			bool IsInside(int x) => 1 / At(x).Length() > 0.9f;
			for (var x = 1; x < width - 2; x++)
			{
				if (IsInside(x) != IsInside(x + 1))
					directions.AddRange([At(x - 1), At(x), At(x + 1), At(x + 2)]);
			}
		}
		// How much more they differ than each does from the next one on its side. The sun itself is cut off.
		var steps = CubeProbe.See(map.Specular, level, [.. directions]).Select(color => color.X * 255).Chunk(4).Where(four => four.Max() < 254)
			.Select(four => MathF.Abs(four[2] - four[1] - (four[1] - four[0] + four[3] - four[2]) / 2)).ToArray();
		Assert.True(steps.Length > 20, $"only {steps.Length} are beside the sun");
		Assert.True(steps.Average() < 1.5f, $"steps of {steps.Average()} of 255 on average");
	}

	// A cube has smaller pixels at its corners than in the middle of its faces: a sun lights about as much from both.
	[GpuTheory]
	[InlineData(128, 128)]
	[InlineData(30, 50)]
	[InlineData(255, 253)]
	public void SunLightsAlikeFromEverywhere(int x, int y)
	{
		var sun = Vector3.Normalize(Image.CubeDirection(4, (x + 0.5f) / 128 - 1, (y + 0.5f) / 128 - 1));
		var sky = CubeBy(256, _ => Vector3.Zero);
		var size = 4f / (256 * 256) * MathF.Pow(sun.Z, 3); // of the pixel, seen from the middle
		MemoryMarshal.Cast<byte, Half>(sky.Data.AsSpan()).Slice((4 * 256 * 256 + y * 256 + x) * 4, 3).Fill((Half)(0.5f * MathF.PI / size / 4));
		// Spread over the ball.
		Vector3[] directions = [.. Enumerable.Range(0, 400).Select(i =>
		{
			var z = 1 - (2 * i + 1) / 400f;
			var (sin, cos) = MathF.SinCos(i * 2.39996f);
			return new Vector3(MathF.Sqrt(1 - z * z) * cos, MathF.Sqrt(1 - z * z) * sin, z);
		})];
		var seen = CubeProbe.See(MapOf(sky).Diffuse, 0, directions);
		// All of its light: right in the middle of a face, 8% too little beside it and 17% too much at a corner. The mean of a cosine over the ball is a quarter.
		IsNear(1, seen.Average(color => color.X) * 4 * 8, 0.2f, "all light");
		// And no spots, of which 1024 samples leave some: up to a quarter of the brightest place.
		for (var i = 0; i < directions.Length; i++)
			IsNear(MathF.Max(Vector3.Dot(directions[i], sun), 0) / 8, seen[i].X, 0.25f / 8, $"{directions[i]}");
	}

	[GpuFact]
	public void MirroredLightByTheFormula()
	{
		static float Sky(Vector3 direction) => MathF.Max(direction.Y, 0) * 0.9f;
		var map = MapOf(CubeBy(64, direction => new(Sky(direction))));
		Assert.Equal(7, map.Levels);
		for (var level = 1; level < map.Levels; level++)
		{
			var width = 64 >> level;
			// A pixel in a corner of a side, one beside its middle, and the first one of the upper face.
			foreach (var (face, x, y) in new[] { (0, 0, 0), (0, width / 2, width / 2), (2, 0, 0) })
			{
				var direction = Image.CubeDirection(face, (x + 0.5f) * 2 / width - 1, (y + 0.5f) * 2 / width - 1);
				IsNear(Mirrored(Vector3.Normalize(direction), MathF.Pow(level / 6f, 2)), CubeProbe.See(map.Specular, level, [direction])[0].X, 0.015f, $"level {level}, face {face}, ({x}, {y})");
			}
		}

		// All light by how much of it a surface with such a roughness sends to where it is seen from, straight ahead.
		static float Mirrored(Vector3 n, float roughness)
		{
			const int Steps = 300;
			var across = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
			var up = Vector3.Cross(n, across);
			var (sum, all) = (0f, 0f);
			for (var i = 0; i < Steps; i++)
			{
				var (sin, cos) = MathF.SinCos((i + 0.5f) / Steps * MathF.PI / 2);
				var half = (1 + cos) / 2; // the square of the cosine of half the angle
				var d = half * (roughness * roughness - 1) + 1;
				var share = sin * cos * cos / (cos * (1 - roughness / 2) + roughness / 2) / (d * d);
				for (var j = 0; j < Steps; j++)
				{
					var (y, x) = MathF.SinCos((j + 0.5f) / Steps * MathF.Tau);
					sum += Sky(n * cos + (across * x + up * y) * sin) * share;
					all += share;
				}
			}
			return sum / all;
		}
	}

	[GpuTheory]
	[InlineData(0)]
	[InlineData(0.3f)]
	[InlineData(0.6f)]
	[InlineData(1)]
	public void NoSeams(float roughness)
	{
		var sky = CubeBy(64, direction => new(0.4f + Vector3.Dot(direction, new(0.1f, 0.05f, 0.07f))));
		// At an edge between two faces, and at a corner of three.
		// In the middle of the picture: at the edge of a ball what it mirrors changes fast.
		foreach (var from in new[] { new Vector3(3.5f, 0, 3.5f), new Vector3(2.9f, 2.9f, 2.9f), new Vector3(0, -3.5f, 3.5f) })
			IsSmooth(RowOfBall(256, Metal(roughness), sky, 1, from)[30..^30]);
	}

	[GpuFact]
	public void IntensityAndExposure()
	{
		var plain = new GeneratedEnvironmentMapLight();
		Assert.Equal((1000, Quaternion.Identity), (plain.Intensity, plain.Rotation));
		Mirror(Chalk(), Vector3.UnitZ);
		SetMap(SkyboxTests.Even(0.5f, 0.25f, 0.1f)).Intensity = plain.Intensity;
		var light = new Vector3(0.5f, 0.25f, 0.1f) * 1000 * LightMath.Exposure;
		Frame();
		ShowsLight(light);
		World.Get<GeneratedEnvironmentMapLight>(_camera).Intensity = 500;
		Frame();
		ShowsLight(light / 2);
		World.Get<GeneratedEnvironmentMapLight>(_camera).Intensity = 1000;
		World.Get<Exposure>(_camera).Ev100 += 1;
		Frame();
		ShowsLight(light / 2);
		World.Get<Exposure>(_camera).Ev100 -= 1;
		Ambient.Brightness = 200;
		Frame();
		ShowsLight(light + LightMath.Ambient(Chalk(), Vector3.UnitZ, -RayOf(32, 32), Color.White, 200));
	}

	[GpuFact]
	public void OcclusionDimsTheDiffusePart()
	{
		SetMap(SkyboxTests.Even(0.5f, 0.5f, 0.5f));
		StandardMaterial material = new() { BaseColor = OfLight(0.8f, 0.4f, 0.2f), Metallic = 0.5f, PerceptualRoughness = 0.7f };
		var wall = Wall(material with { OcclusionTexture = Picture(1, 1, 0, 0, 0, 255) });
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Environment(material, n, v, new(0.5f), new(0.5f), occlusion: 0)));
		Standard.GetMut(wall) = material;
		Frame();
		ShowsLight(OfWall((n, v, _) => LightMath.Environment(material, n, v, new(0.5f), new(0.5f))));
	}

	[GpuFact]
	public void CubeOfOnePixel()
	{
		var sides = SkyboxTests.SixColors();
		SetMap(new() { Width = 1, Height = 1, IsCube = true, Data = [.. Enumerable.Range(0, 6).SelectMany(face => sides.Data!.AsSpan(face * 64, 4).ToArray())] });
		var mirror = Mirror(Metal(0), Vector3.UnitZ);
		for (var face = 0; face < 6; face++)
		{
			var (to, up) = SkyboxTests.s_looks[face];
			World.Entity(mirror).Set(Facing(to));
			See(to * 5, up);
			Frame();
			var (r, g, b, _) = SkyboxTests.s_sides[face];
			IsNear(new Vector3(r, g, b) / 255, 0.02f, $"{to}"); // half a pixel beside the middle there is a little of the next side
		}
	}

	[GpuFact]
	public void HemisphericalGradientAsMap()
	{
		Vector3 top = new(0.1f, 0.2f, 0.8f), middle = new(0.6f, 0.6f, 0.6f), bottom = new(0.3f, 0.1f, 0);
		SetMap(Image.HemisphericalGradient(OfLight(top.X, top.Y, top.Z), OfLight(middle.X, middle.Y, middle.Z), OfLight(bottom.X, bottom.Y, bottom.Z)));
		var plane = Mirror(Chalk(), Vector3.UnitY);
		// The mean height of the light that a plane gets, by the cosine: 2/3 of one that faces up, and 4/(3 pi) beside it.
		foreach (var (normal, expected) in new[] { (Vector3.UnitY, Vector3.Lerp(middle, top, 2 / 3f)), (-Vector3.UnitY, Vector3.Lerp(middle, bottom, 2 / 3f)),
			(Vector3.UnitX, Vector3.Lerp(middle, (top + bottom) / 2, 4 / (3 * MathF.PI))) })
		{
			World.Entity(plane).Set(Facing(normal));
			See(normal * 5, MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY);
			Frame();
			IsNear(expected, 0.015f, $"{normal}");
		}
	}

	[GpuFact]
	public void TwoCamerasTwoMaps()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 20, Height = 64 };
		var second = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 20, Width = 20, Height = 64 });
		SpawnCamera(LookingFrom(0, 0, 5), 2, new() { X = 40, Width = 24, Height = 64 });
		Mirror(Metal(0.5f), Vector3.UnitZ);
		var red = SetMap(SkyboxTests.Even(1, 0, 0));
		SetMap(SkyboxTests.Even(0, 1, 0), second);
		Frame();
		Assert.Equal((Red, Green, Black), (Pixel(10), Pixel(30), Pixel(50)));
		Assert.Equal(2, Maps.Filtered);

		// Of one image there is one map, however each camera uses it.
		World.Entity(second).Set(red with { Intensity = red.Intensity / 2 });
		Frame();
		Assert.Equal((Red, Black), (Pixel(10), Pixel(50)));
		ShowsLinear(0.5f, 0, 0, 30);
		Assert.Equal(2, Maps.Filtered);
	}

	[GpuFact]
	public void SameImageIsFilteredOnce()
	{
		var map = SetMap(SkyboxTests.Even(1, 0, 0));
		World.Entity(SpawnCamera(LookingFrom(0, 0, 5), 1)).Set(map);
		Mirror(Metal(0.5f), Vector3.UnitZ);
		for (var i = 0; i < 3; i++)
			Frame();
		Assert.Equal(Red, Pixel());
		Assert.Equal(1, Maps.Filtered);
	}

	[GpuFact]
	public void ExchangedRemovedChanged()
	{
		Mirror(Metal(0.5f), Vector3.UnitZ);
		var image = SetMap(SkyboxTests.Even(1, 0, 0)).EnvironmentMap;
		Frame();
		Assert.Equal(Red, Pixel());
		foreach (var other in new[] { SkyboxTests.Even(0, 1, 0), SkyboxTests.CubeOf(8, (_, _, _) => Blue) }) // of the same size, and of another
		{
			var changed = _h.Images.GetMut(image);
			(changed.Width, changed.Height, changed.Format, changed.Data) = (other.Width, other.Height, other.Format, other.Data);
			Frame();
			Assert.Equal(other.Width == 1 ? Green : Blue, Pixel());
		}
		ref var map = ref SetMap(SkyboxTests.Even(1, 1, 1));
		Frame();
		Assert.Equal(White, Pixel());
		map.EnvironmentMap = image;
		Frame();
		Assert.Equal(Blue, Pixel());
		_h.Images.Remove(image);
		Frame();
		Assert.Equal(Black, Pixel());
		SetMap(SkyboxTests.Even(1, 0, 0));
		Frame();
		Assert.Equal(Red, Pixel());
		World.Entity(_camera).Unset<GeneratedEnvironmentMapLight>();
		Frame();
		Assert.Equal(Black, Pixel());

		var picture = _h.Images.Add(Image.FromPixels(1, 1, [0, 255, 0, 255]));
		World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = picture });
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Equal(Black, Pixel());
		}
		Assert.Contains($"image {picture.Index} ", Assert.Single(_h.Errors).Source);
	}

	// What is no number, or has no end, is not mixed into the light of all other directions.
	[GpuFact]
	public void InfinityDoesNotSpread()
	{
		var image = CubeBy(64, _ => new(0.25f));
		var pixels = MemoryMarshal.Cast<byte, Half>(image.Data.AsSpan());
		pixels.Slice((4 * 64 * 64 + 32 * 64 + 32) * 4, 3).Fill(Half.NaN); // at -Z
		pixels.Slice((4 * 64 * 64 + 20 * 64 + 20) * 4, 3).Fill(Half.NegativeInfinity);
		SetMap(image);
		var mirror = Standard.Add(Metal(0));
		Spawn(Meshes.Add(Mesh.UvSphere(1.5f, 64, 36)), mirror);
		foreach (var from in new[] { new Vector3(0, 0, 5), new(0, 0, -5) })
		{
			See(from, Vector3.UnitY);
			foreach (var roughness in new[] { 0.3f, 0.6f, 1 })
			{
				Standard.GetMut(mirror).PerceptualRoughness = roughness;
				Frame();
				foreach (var x in new[] { 15, 25, 32, 40, 50 })
					IsNear(new(0.25f), roughness == 0.3f ? 0.05f : 0.01f, $"roughness {roughness} from {from}", x);
			}
		}

		Assert.True(Half.IsNaN(pixels[(4 * 64 * 64 + 32 * 64 + 32) * 4])); // the image itself stays as it is

		// Endless light is as much as the format holds, as in a panorama: a small sun, not white from all sides.
		pixels.Fill(Half.Zero);
		pixels.Slice((4 * 64 * 64 + 32 * 64 + 32) * 4, 3).Fill(Half.PositiveInfinity);
		_h.Images.GetMut(World.Get<GeneratedEnvironmentMapLight>(_camera).EnvironmentMap).Data = image.Data;
		Standard.GetMut(mirror) = Chalk(0.025f);
		Frame();
		var expected = 0.025f * 65504 * (4f / (64 * 64)) / MathF.PI;
		IsNear(new(expected), 0.1f * expected, "towards the sun");
		See(new(0, 0, 5), Vector3.UnitY);
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void NonsenseValues()
	{
		Mirror(Metal(0), Vector3.UnitZ);
		World.Entity(_camera).Set(default(GeneratedEnvironmentMapLight));
		Frame();
		Assert.Equal(Black, Pixel());
		var image = SetMap(SkyboxTests.SixColors()).EnvironmentMap;
		foreach (var intensity in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1, 0 })
		{
			World.Get<GeneratedEnvironmentMapLight>(_camera).Intensity = intensity;
			Frame();
			Assert.Equal(Black, Pixel());
		}
		foreach (var rotation in new Quaternion[] { default, new(0, float.NaN, 0, 1), new(0, 0, float.PositiveInfinity, 1) })
		{
			World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = image, Intensity = s_asItIs, Rotation = rotation });
			Frame();
			Assert.Equal(SkyboxTests.s_sides[5], Pixel());
		}
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void LitUserMaterial(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		_h.App.AddPlugin(new MaterialPlugin<DocExamples.Stripes3d> { FragmentShader = _h.Shaders.Add(new Shader { Source = DocExamples.Stripes3d.Shader }) });
		SetMap(SkyboxTests.Even(0.5f, 0.5f, 0.5f));
		Spawn(Meshes.Add(Mesh.Rectangle(8, 8)), new DocExamples.Stripes3d());
		Frame();
		StandardMaterial same = new() { BaseColor = Color.Green }, black = new() { BaseColor = Color.Black };
		var shown = Enumerable.Range(0, 64).Select(x => Pixel(x).G).ToArray();
		Assert.InRange(shown.Max(), Srgb(OfWall((n, v, _) => LightMath.Environment(same, n, v, new(0.5f), new(0.5f))).Y) - 3, 255);
		Assert.InRange(shown.Min(), 1, Srgb(OfWall((n, v, _) => LightMath.Environment(black, n, v, new(0.5f), new(0.5f))).Y) + 3);
	}
}

/// <summary>What a <see cref="GeneratedEnvironmentMapLight"/> makes on the GPU, which needs none.</summary>
public sealed class EnvironmentMapResourceTests : IDisposable
{
	private const string Pass = "environment filter";

	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;
	private readonly Handle<Image> _image;
	private readonly ulong _camera;

	public EnvironmentMapResourceTests()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		_image = _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black));
		_camera = Camera(0);
		World.Entity().Set(Transform.FromXYZ(0, 0, -5)).Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
	}

	public void Dispose() => _h.Dispose();

	private World World => _h.App.GetWorld();
	private EnvironmentMaps Maps => _h.Render.App.GetResource<EnvironmentMaps>();

	private ulong Camera(int order, Handle<Image>? map = null) => World.Entity().Set(new Camera3d()).Set(new Camera { Order = order, Target = new() { Image = _h.Target } })
		.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = map ?? _image }).ID;

	private int Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(_device.Mistakes);
		return _device.Passes.Count(pass => pass == Pass);
	}

	private string NameOf(Handle<Image> image) => $"environment map of {GpuImages.NameOf(image)}";

	// The textures, their views, and what lights bind.
	private int LiveOf(Handle<Image> image) => _device.Live.Count(label => label.StartsWith(NameOf(image)));

	[Fact]
	public void MadeOnce()
	{
		const int All = 6 * 7 + 6; // the levels of 64 pixels, and the diffuse one
		Assert.Equal(All, Frame());
		for (var i = 0; i < 9; i++)
			Assert.Equal(0, Frame());
		Assert.Equal(1, Maps.Filtered);

		_h.Images.GetMut(_image);
		var drops = true;
		_h.Render.App.AddSystem((Res<RenderDevice> device) =>
		{
			if (drops)
				device.Value.AddMistake("test", "dropped");
		}).InStage(RenderSteps.Prepare).Build();
		for (var i = 0; i < 2; i++)
		{
			_h.Frame();
			Assert.Equal(All, _device.Passes.Count(pass => pass == Pass));
		}
		drops = false;
		Assert.Equal("test", Assert.Single(_h.Errors).Source);
		_h.Errors.Clear();
		Assert.Equal(All, Frame());
		Assert.Equal(0, Frame());
	}

	[Fact]
	public void ChangedIsFilteredIntoTheSameTextures()
	{
		Frame();
		Assert.True(Maps.TryGet(_image, out var before));
		_h.Images.GetMut(_image);
		Assert.NotEqual(0, Frame());
		Assert.True(Maps.TryGet(_image, out var after));
		Assert.Equal(before, after);
		// One with more pixels needs others.
		_h.Images.Insert(_image, EnvironmentMapTests.CubeBy(128, direction => direction));
		Assert.Equal(6 * 8 + 6, Frame());
		Assert.True(Maps.TryGet(_image, out after));
		Assert.Equal((8, false), (after.Levels, before.Specular == after.Specular));
		Assert.Equal(0, Frame());
	}

	// Its smaller levels came a frame late, and the light is made from those.
	[Fact]
	public void MadeAgainWithItsMipmaps()
	{
		_device.Refuses = label => label == "mipmap view";
		_h.Frame();
		Assert.Equal("mipmaps", Assert.Single(_h.Errors, e => e.Source == GpuImages.NameOf(_image)).Error.Message.Split(' ')[1]);
		_device.Refuses = null;
		_h.Errors.Clear();
		Assert.NotEqual(0, Frame());
		Assert.Equal(0, Frame());
	}

	[Fact]
	public void GivenBack()
	{
		Frame();
		var alone = _device.Live.Count();
		var other = _h.Images.Add(Image.HemisphericalGradient(Color.Red, Color.White, Color.Black));
		var second = Camera(1, other);
		Frame();
		Assert.Equal(LiveOf(_image), LiveOf(other));
		Assert.InRange(LiveOf(other), 4, 6);
		World.Get<Camera>(second).IsActive = false;
		Frame();
		Assert.Equal(0, LiveOf(other));
		Assert.Equal(alone + 2, _device.Live.Count()); // the other image and its view
		World.Get<Camera>(_camera).IsActive = false;
		Frame();
		Assert.Equal(0, LiveOf(_image));

		World.Get<Camera>(_camera).IsActive = true;
		Assert.NotEqual(0, Frame());
		_h.Images.Remove(_image);
		Frame();
		Assert.Equal(0, LiveOf(_image));
	}

	[Theory]
	[InlineData("", 0)] // the diffuse texture
	[InlineData("", 1)] // the mirrored one
	[InlineData(" view", 0)]
	[InlineData(" view", 1)]
	[InlineData(" view", 20)] // when some of it is drawn already
	[InlineData(" filter", 0)]
	[InlineData("environment filter settings", 0)]
	[InlineData(" lights", 0)] // what binds it, which is made after it
	public void Refused(string label, int after)
	{
		var isMade = label == " lights";
		if (label is "" or [' ', ..])
			label = NameOf(_image) + label;
		var asked = 0;
		_device.Refuses = wanted => wanted == label && asked++ >= after;
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Equal(isMade, Maps.TryGet(_image, out _));
			Assert.Contains("camera pass", _device.Passes);
			if (i > 0)
				Assert.Equal(2, _device.Draws); // the cube, and the picture over the output
		}
		Assert.Equal(label, Assert.Single(_h.Errors).Source);
		Assert.Empty(_device.Mistakes);
		Assert.Equal(isMade ? 4 : 0, LiveOf(_image)); // two textures and their views
		_device.Refuses = null;
		_h.Images.GetMut(_image); // changed, it is tried again
		_h.Frame();
		Assert.True(Maps.TryGet(_image, out _));
		Assert.Equal(5, LiveOf(_image));
	}

	[Fact]
	public void NothingIsLeft()
	{
		Frame();
		_h.Render.Dispose();
		Assert.Empty(_device.Live);
	}
}
