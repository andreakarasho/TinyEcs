using System.Numerics;
using System.Runtime.InteropServices;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>What surfaces show of the surroundings that are those of a place: nothing else shines.</summary>
public sealed class LightProbeTests : LitScene
{
	private static readonly float s_asItIs = 1 / LightMath.Exposure;

	/// <summary>White, and mirrors all that comes.</summary>
	private static readonly StandardMaterial s_mirror = new() { Metallic = 1, PerceptualRoughness = 0 };

	/// <summary>White, and mirrors nothing.</summary>
	private static readonly StandardMaterial s_chalk = new() { PerceptualRoughness = 1, Reflectance = 0 };

	private Handle<Image> Even(float r, float g, float b) => _h.Images.Add(EnvironmentMapTests.CubeBy(1, _ => new(r, g, b)));

	private void SetCameraMap(Handle<Image> image) => World.Entity(_camera).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = image, Intensity = s_asItIs });

	private EntityView Probe(Handle<Image> image, Transform at, float falloff = 0)
		=> World.Entity().Set(at).Set(new LightProbe { Falloff = new(falloff) }).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = image, Intensity = s_asItIs });

	private static Transform Box(Vector3 middle, Vector3 size) => new() { Translation = middle, Scale = size };

	private void Shows(Vector3 expected, float most, int x = 32, int y = 32)
	{
		var actual = LinearOf(Pixel(x, y));
		Assert.True(Vector3.Distance(expected, actual) <= most, $"({x}, {y}): expected {expected}, got {actual}");
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void InsideTheBoxItIsTheOnlyOne(bool isMirror)
	{
		SetCameraMap(Even(0.5f, 0, 0));
		Wall(isMirror ? s_mirror : s_chalk);
		// Over the right half of the wall.
		var probe = Probe(Even(0, 0.5f, 0), Box(new(2, 0, 0), new(4, 8, 1)));
		Frame();
		Shows(new(0.5f, 0, 0), 0.01f, 10);
		Shows(new(0, 0.5f, 0), 0.01f, 54);

		probe.Set(Visibility.Hidden);
		Frame();
		Shows(new(0.5f, 0, 0), 0.01f, 54);
		probe.Set(Visibility.Visible).Set(new LightProbe());
		World.Get<GeneratedEnvironmentMapLight>(probe.ID).Intensity /= 2;
		Frame();
		Shows(new(0, 0.25f, 0), 0.01f, 54);
		probe.Delete();
		Frame();
		Shows(new(0.5f, 0, 0), 0.01f, 54);
	}

	// By the formula: the share of each is how near the point is to a side of its box, in the space of the box.
	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void FadesAndMixes(bool hasCameraMap)
	{
		if (hasCameraMap)
			SetCameraMap(Even(0, 0, 0.5f));
		Wall(s_chalk);
		Transform left = Box(new(-1, 0, 0), new(4, 8, 2)), right = new() { Translation = new(0.8f, 0, 0), Scale = new(3, 8, 2), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) };
		Probe(Even(0.5f, 0, 0), left, 0.25f);
		Probe(Even(0, 0.5f, 0), right, 0.4f);
		Frame();
		for (var x = 2; x < 64; x += 6)
		{
			var (a, b) = (Share(left, 0.25f), Share(right, 0.4f));
			Shows(new Vector3(a, b, hasCameraMap ? MathF.Max(1 - a - b, 0) : 0) * 0.5f / MathF.Max(a + b, 1), 0.012f, x, 20);

			float Share(Transform box, float falloff)
			{
				Assert.True(Matrix4x4.Invert(box.ToMatrix(), out var toBox));
				var at = Vector3.Abs(Vector3.Transform(OnWall(x, 20), toBox));
				var shares = Vector3.Clamp((new Vector3(0.5f) - at) / falloff, Vector3.Zero, Vector3.One);
				return MathF.Min(shares.X, MathF.Min(shares.Y, shares.Z));
			}
		}
	}

	private static Vector3 ColorOf(Vector3 direction) => new Vector3(0.5f) + Vector3.Normalize(direction) * 0.4f;

	// Every direction has a colour of its own, so that a pixel says where it looked.
	[GpuTheory]
	[InlineData(ParallaxCorrectionMode.Auto)]
	[InlineData(ParallaxCorrectionMode.Custom)]
	[InlineData(ParallaxCorrectionMode.None)]
	public void MirrorsWhereTheWallsAre(ParallaxCorrectionMode mode)
	{
		Wall(s_mirror);
		var turn = Quaternion.CreateFromYawPitchRoll(0.5f, 0.2f, -0.1f);
		Transform box = new() { Translation = new(0.5f, 0.3f, 1), Rotation = turn, Scale = new(12, 9, 10) };
		var bounds = mode == ParallaxCorrectionMode.Custom ? new Vector3(0.4f, 0.3f, 0.45f) : new(0.5f);
		var probe = Probe(_h.Images.Add(EnvironmentMapTests.CubeBy(64, ColorOf)), box);
		if (mode != ParallaxCorrectionMode.Auto)
			probe.Set(mode == ParallaxCorrectionMode.None ? ParallaxCorrection.None : ParallaxCorrection.Custom(bounds));
		var turnOfMap = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f);
		World.Get<GeneratedEnvironmentMapLight>(probe.ID).Rotation = turnOfMap;
		Frame();
		foreach (var (x, y) in new[] { (32, 32), (6, 10), (57, 14), (30, 60), (48, 50) })
		{
			var (at, ray) = (OnWall(x, y), RayOf(x, y));
			var direction = ray with { Z = -ray.Z };
			if (mode != ParallaxCorrectionMode.None)
			{
				var (inBox, along) = (Vector3.Transform(at - box.Translation, Quaternion.Conjugate(turn)) / box.Scale, Vector3.Transform(direction, Quaternion.Conjugate(turn)) / box.Scale);
				var distance = Enumerable.Range(0, 3).Min(i => (MathF.CopySign(bounds[i], along[i]) - inBox[i]) / along[i]);
				direction = at + direction * distance - box.Translation;
			}
			// What the map shows is turned with the box, and by the rotation of its own.
			Shows(ColorOf(Vector3.Transform(Vector3.Transform(direction, Quaternion.Conjugate(turn)), Quaternion.Conjugate(turnOfMap))), 0.02f, x, y);
		}
	}

	// Turned below a parent that is stretched: the picture turns with the box as far as a turn can say it, to where the far side of the box is.
	[GpuFact]
	public void TurnsInAStretchedParentToo()
	{
		Wall(s_mirror);
		var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4);
		var probe = Probe(_h.Images.Add(EnvironmentMapTests.CubeBy(64, ColorOf)), new() { Rotation = turn, Scale = new(40) }).Set(ParallaxCorrection.None);
		World.Entity().Set(new Transform { Scale = new(3, 1, 1) }).AddChild(probe.ID);
		Frame();
		var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan(3));
		foreach (var (x, y) in new[] { (32, 32), (10, 20), (50, 44) })
			Shows(ColorOf(Vector3.Transform(RayOf(x, y) with { Z = -RayOf(x, y).Z }, Quaternion.Conjugate(turned))), 0.02f, x, y);
	}

	// The same light from the camera and from a probe around everything, in every place that reads it.
	[GpuTheory]
	[InlineData("plain")]
	[InlineData("rough")]
	[InlineData("clearcoat")]
	[InlineData("leaf")]
	[InlineData("glass")]
	[InlineData("lightmap")]
	[InlineData("bent")]
	public void OneOfTheWholeWorldIsAsThatOfTheCamera(string kind)
	{
		// As wide as the maps of probes, so that they have as many levels.
		var sky = _h.Images.Add(EnvironmentMapTests.CubeBy(256, direction => new Vector3(0.4f) + direction * 0.3f));
		StandardMaterial material = new() { BaseColor = Color.Srgb(0.8f, 0.6f, 0.4f), PerceptualRoughness = 0.3f, Metallic = 0.2f };
		material = kind switch
		{
			"rough" => material with { PerceptualRoughness = 0.7f },
			"clearcoat" => material with { Clearcoat = 0.8f, ClearcoatPerceptualRoughness = 0.4f },
			"leaf" => material with { DiffuseTransmission = 0.6f },
			"glass" => material with { SpecularTransmission = 0.5f, PerceptualRoughness = 0.5f },
			_ => material,
		};
		var mesh = kind == "bent" ? SkinScene.Bar() : Mesh.UvSphere(1.5f, 48, 27);
		mesh.Uvs1 = mesh.Uvs;
		var thing = World.Entity(Spawn(Meshes.Add(mesh), material));
		if (kind == "lightmap")
			thing.Set(new Lightmap { Image = _h.Images.Add(Image.FromPixels(1, 1, [100, 100, 100, 255])) });
		if (kind == "bent")
			thing.Set(SkinScene.Skin(World, new()));
		SetCameraMap(sky);
		Frame();
		var pixels = All();
		Assert.True(pixels.Count(pixel => pixel.R > 30) > 200);
		World.Entity(_camera).Unset<GeneratedEnvironmentMapLight>();
		Probe(sky, Box(Vector3.Zero, new(100))).Set(ParallaxCorrection.None);
		Frame();
		var off = All().Zip(pixels).Max(two => Math.Max(Math.Abs(two.First.R - two.Second.R), Math.Abs(two.First.B - two.Second.B)));
		Assert.InRange(off, 0, 1);

		(int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];
	}

	[GpuFact]
	public void ReadyDiffuseMapIsTakenAsItIs()
	{
		EnvironmentMapLight light = new() { DiffuseMap = _h.Images.Add(EnvironmentMapTests.CubeBy(32, ColorOf)), SpecularMap = Even(0.1f, 0.2f, 0.3f), Intensity = s_asItIs };
		World.Entity(_camera).Set(light);
		Spawn(Meshes.Add(Mesh.Rectangle(3, 6)), s_chalk, At(-1.5f, 0, 0));
		Spawn(Meshes.Add(Mesh.Rectangle(3, 6)), s_mirror, At(1.5f, 0, 0));
		var probe = World.Entity().Set(Box(new(0, 5, 0), new(20, 10, 9))).Set(new LightProbe()).Set(light with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) }).Set(ParallaxCorrection.None);
		Frame();
		// Below it is the light of the camera.
		Shows(ColorOf(Vector3.UnitZ), 0.01f, 16, 50);
		Shows(new(0.1f, 0.2f, 0.3f), 0.01f, 48, 50);
		Shows(ColorOf(-Vector3.UnitX), 0.01f, 16, 10);
		Shows(new(0.1f, 0.2f, 0.3f), 0.01f, 48, 10);

		// The one that is filtered wins.
		probe.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = light.SpecularMap, Intensity = s_asItIs });
		Frame();
		Shows(new(0.1f, 0.2f, 0.3f), 0.01f, 16, 10);
	}

	[GpuFact]
	public void TheNearestEightThatAreInView()
	{
		Wall(s_chalk);
		var red = Even(0.8f, 0, 0);
		// Those beside the picture do not count, near as they are.
		for (var i = 0; i < 9; i++)
			Probe(red, Box(new(0, 0, 8 + i), Vector3.One));
		var far = Probe(Even(0, 0.8f, 0), Box(new(0, 0, -20), new(100, 100, 41)));
		Frame();
		Shows(new(0, 0.8f, 0), 0.02f);
		for (var i = 0; i < 8; i++)
			Probe(red, Box(new(1.5f, 0.1f * i, 0), new(0.5f)));
		Frame();
		Shows(Vector3.Zero, 0.01f);
		far.Set(Box(new(0, 0, 1), new(100, 100, 41)));
		Frame();
		Shows(new(0, 0.8f, 0), 0.02f);
	}

	/// <summary>By the grid point and the direction: 0 to 5 for +x, +y, +z, -x, -y and -z.</summary>
	private static Vector3 Voxel(int x, int y, int z, int side) => new Vector3((x * 7 + y * 3 + z * 5 + side * 11) % 10, (x * 3 + y * 7 + z + side * 4) % 10, (x + y * 5 + z * 7 + side * 7) % 10) / 12;

	private Handle<Image> Voxels(int width, int height, int depth)
	{
		List<Half> data = [];
		for (var axis = 0; axis < 3; axis++)
		{
			for (var z = 0; z < depth; z++)
			{
				for (var y = 0; y < 2 * height; y++)
				{
					for (var x = 0; x < width; x++)
					{
						var light = Voxel(x, y % height, z, axis + (y < height ? 0 : 3));
						data.AddRange([(Half)light.X, (Half)light.Y, (Half)light.Z, Half.One]);
					}
				}
			}
		}
		return _h.Images.Add(new() { Width = width, Height = 2 * height, ArrayLayers = 3 * depth, Format = ImageFormat.Rgba16Float, Data = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(data)).ToArray() });
	}

	// By the formula, in boxes that are turned, of several sizes, on what is turned too.
	[GpuFact]
	public void VolumeByTheFormula()
	{
		(int X, int Y, int Z)[] sizes = [(3, 2, 4), (1, 5, 2)];
		SetCameraMap(Even(0.2f, 0.2f, 0.2f));
		var wall = Spawn(Meshes.Add(Mesh.Rectangle(40, 40)), s_chalk);
		Transform[] boxes =
		[
			new() { Translation = new(-1.2f, 0, 0), Rotation = Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f), Scale = new(2.4f, 5, 6) },
			new() { Translation = new(1.4f, 0.2f, 0), Rotation = Quaternion.CreateFromYawPitchRoll(-1, 0.4f, 2), Scale = new(6, 2, 4) },
		];
		const float Falloff = 0.2f;
		for (var i = 0; i < 2; i++)
			World.Entity().Set(boxes[i]).Set(new LightProbe { Falloff = new(Falloff) }).Set(new IrradianceVolume { Voxels = Voxels(sizes[i].X, sizes[i].Y, sizes[i].Z), Intensity = s_asItIs });
		foreach (var turn in new[] { Quaternion.Identity, Quaternion.CreateFromYawPitchRoll(0.6f, 0.3f, 0), Quaternion.CreateFromYawPitchRoll(-0.5f, -0.6f, 0.4f) })
		{
			World.Entity(wall).Set(new Transform { Rotation = turn });
			Frame();
			var normal = Vector3.Transform(Vector3.UnitZ, turn);
			for (var i = 0; i < 40; i++)
			{
				var (x, y) = (i * 23 % 64, i * 37 % 64);
				var at = Eye + RayOf(x, y) * (Vector3.Dot(-Eye, normal) / Vector3.Dot(RayOf(x, y), normal));
				var (light, weight) = (Vector3.Zero, 0f);
				for (var j = 0; j < 2; j++)
				{
					Assert.True(Matrix4x4.Invert(boxes[j].ToMatrix(), out var toBox));
					var inBox = Vector3.Transform(at, toBox);
					var shares = Vector3.Clamp((new Vector3(0.5f) - Vector3.Abs(inBox)) / Falloff, Vector3.Zero, Vector3.One);
					var share = MathF.Min(shares.X, MathF.Min(shares.Y, shares.Z));
					light += share * LightMath.Volume(sizes[j], (vx, vy, vz, side) => Voxel(vx, vy, vz, side), inBox, Vector3.Transform(normal, Quaternion.Conjugate(boxes[j].Rotation)));
					weight += share;
				}
				Shows(light / MathF.Max(weight, 1) + new Vector3(0.2f) * MathF.Max(1 - weight, 0), 0.02f, x, y);
			}
		}
	}

	// Its light takes the place of the diffuse one of a probe, whose mirrored one stays.
	[GpuFact]
	public void VolumeAndProbeInOne()
	{
		Spawn(Meshes.Add(Mesh.Rectangle(3, 6)), s_chalk, At(-1.5f, 0, 0));
		Spawn(Meshes.Add(Mesh.Rectangle(3, 6)), s_mirror, At(1.5f, 0, 0));
		var probe = Probe(Even(0.5f, 0, 0), Box(Vector3.Zero, new(10)));
		Frame();
		Shows(new(0.5f, 0, 0), 0.01f, 16);
		Shows(new(0.5f, 0, 0), 0.01f, 48);
		probe.Set(new IrradianceVolume { Voxels = _h.Images.Add(new() { Width = 1, Height = 2, ArrayLayers = 3, Data = [.. Enumerable.Repeat<byte[]>([0, 128, 0, 255], 6).SelectMany(p => p)], Format = ImageFormat.Rgba8Unorm }), Intensity = s_asItIs });
		Frame();
		Shows(new(0, 0.5f, 0), 0.01f, 16);
		Shows(new(0.5f, 0, 0), 0.01f, 48);
		probe.Unset<GeneratedEnvironmentMapLight>();
		Frame();
		Shows(new(0, 0.5f, 0), 0.01f, 16);
		Shows(Vector3.Zero, 0.01f, 48);
	}
}

/// <summary>What <see cref="LightProbe"/>s make on the GPU, which needs none.</summary>
public sealed class LightProbeResourceTests : IDisposable
{
	private const string Maps = "maps of light probes", Volumes = "irradiance volumes", Filter = "environment filter";

	private readonly BlankDevice _device = new();
	private readonly RenderHarness _h;

	public LightProbeResourceTests()
	{
		_h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: _device);
		World.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = _h.Target } });
		World.Entity().Set(Transform.FromXYZ(0, 0, -5)).Set(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new()) });
	}

	public void Dispose() => _h.Dispose();

	private World World => _h.App.GetWorld();

	private Handle<Image> Sky() => _h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black));

	private EntityView Probe(Handle<Image>? sky = null) => World.Entity().Set(Transform.FromXYZ(0, 0, -5)).Set(new LightProbe()).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky ?? Sky() });

	private EntityView Volume(int width = 2, int height = 4, int layers = 6)
		=> World.Entity().Set(Transform.FromXYZ(0, 0, -5)).Set(new IrradianceVolume { Voxels = _h.Images.Add(new() { Width = width, Height = height, ArrayLayers = layers, Data = new byte[width * height * layers * 4] }) });

	private int Frame(string pass)
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Empty(_device.Mistakes);
		return _device.Passes.Count(name => name == pass);
	}

	private int LiveOf(string label) => _device.Live.Count(name => name == label);

	[Fact]
	public void MadeOnceAndGivenBack()
	{
		Assert.Equal(0, Frame(Filter));
		var before = _device.Live.Order().ToArray();
		const int OfOne = 6 * 9 + 6;
		var sky = Sky();
		var probes = new[] { Probe(sky), Probe(sky), Probe() };
		Assert.Equal(2 * OfOne, Frame(Filter));
		Assert.Equal(4, LiveOf(Maps)); // two textures and their views, for all
		Assert.Equal(0, Frame(Filter));
		// More than there is room for: all are drawn again into the larger ones.
		var more = Enumerable.Range(0, 4).Select(_ => Probe()).ToArray();
		Assert.Equal(6 * OfOne, Frame(Filter));
		Assert.Equal(4, LiveOf(Maps));
		more[0].Delete();
		Assert.Equal(0, Frame(Filter));
		// In the place of that one.
		more[0] = Probe();
		Assert.Equal(OfOne, Frame(Filter));
		_h.Images.GetMut(sky);
		Assert.Equal(OfOne, Frame(Filter));
		foreach (var probe in probes.Concat(more))
			probe.Delete();
		Frame(Filter);
		Frame(Filter);
		Assert.Equal(0, LiveOf(Maps));
		// But for the images, the layouts and the buffers.
		Assert.DoesNotContain(_device.Live.Except(before), name => name.Contains(" lights") || name.Contains("environment map of"));
	}

	// With all places taken, another picture has the place of the one that it is there instead of, and no other is drawn again.
	[Theory]
	[InlineData(4)]
	[InlineData(42)]
	public void AnotherPictureTakesThePlaceOfTheLast(int count)
	{
		var probes = Enumerable.Range(0, count).Select(_ => Probe()).ToArray();
		Frame(Filter);
		var before = _device.Live.Count(name => name.StartsWith(Maps));
		var maps = _h.Render.App.GetResource<EnvironmentMaps>();
		var room = maps.Probes;
		_h.Images.GetMut(World.Get<GeneratedEnvironmentMapLight>(probes[2].ID).EnvironmentMap);
		Assert.Equal(6 * 9 + 6, Frame(Filter));
		World.Get<GeneratedEnvironmentMapLight>(probes[1].ID).EnvironmentMap = Sky();
		Assert.Equal(6 * 9 + 6, Frame(Filter));
		Assert.Equal(0, Frame(Filter));
		Assert.Equal((room, before), (maps.Probes, _device.Live.Count(name => name.StartsWith(Maps))));
		Assert.All(probes, probe => Assert.True(maps.TryGetSlot(probe.ID, out _, out _)));
	}

	[Fact]
	public void VolumesAreDrawnWhenTheyChange()
	{
		Assert.Equal(0, Frame(Volumes));
		var first = Volume();
		Assert.Equal(1, Frame(Volumes));
		Assert.Equal(0, Frame(Volumes));
		var second = Volume(3, 2, 3);
		Assert.Equal(1, Frame(Volumes));
		_h.Images.GetMut(World.Get<IrradianceVolume>(first.ID).Voxels);
		Assert.Equal(1, Frame(Volumes));
		first.Delete();
		Assert.Equal(1, Frame(Volumes));
		second.Set(Visibility.Hidden);
		Assert.Equal(0, Frame(Volumes));
		Assert.DoesNotContain("IRRADIANCE_VOLUMES", _device.Labels);
	}

	[Fact]
	public void TooManyMaps()
	{
		for (var i = 0; i < 44; i++)
			Probe();
		_h.Frame();
		_h.Frame();
		Assert.Contains("more than 42 different maps", Assert.Single(_h.Errors).Error.Message);
		Assert.Empty(_device.Mistakes);
	}

	[Fact]
	public void WithoutCubeArrays()
	{
		using RenderHarness h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice { HasCubeArrays = false });
		var world = h.App.GetWorld();
		world.Entity().Set(new Camera3d()).Set(new Camera { Target = new() { Image = h.Target } });
		var probe = world.Entity().Set(new LightProbe());
		h.Frame();
		Assert.Empty(h.Errors); // it has no map
		probe.Set(new GeneratedEnvironmentMapLight { EnvironmentMap = h.Images.Add(Image.HemisphericalGradient(Color.Blue, Color.White, Color.Black)) });
		h.Frame();
		h.Frame();
		Assert.Contains("cannot read arrays of cubes", Assert.Single(h.Errors).Error.Message);
	}

	[Theory]
	[InlineData(2, 3, 6)]
	[InlineData(2, 4, 4)]
	public void VolumeOfAnotherShape(int width, int height, int layers)
	{
		Volume(width, height, layers);
		_h.Frame();
		_h.Frame();
		Assert.Contains($"it has {layers} layers of {width}x{height}", Assert.Single(_h.Errors).Error.Message);
		Assert.Equal(0, LiveOf(Volumes + " view"));
	}

	[Theory]
	[InlineData(Maps, 0)]
	[InlineData(Maps, 1)]
	[InlineData(Maps, 3)]
	[InlineData("irradiance volumes", 1)]
	[InlineData("irradiance volumes", 2)]
	[InlineData("light probes", 0)]
	public void Refused(string label, int after)
	{
		_h.Frame(); // the layouts and what the empty frame has
		Probe();
		Volume();
		var asked = 0;
		_device.Refuses = wanted => wanted == label && asked++ >= after;
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Assert.Contains("camera pass", _device.Passes);
		}
		Assert.Equal(label, _h.Errors.Select(e => e.Source).Distinct().Single());
		Assert.Empty(_device.Mistakes);
	}

	[Fact]
	public void WithoutLightPartsNothingOfThem()
	{
		var device = new BlankDevice();
		using var h = WholeScene.Create(device, hasEffects: false);
		for (var i = 0; i < 3; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.Contains("OPAQUE", device.Defines);
		string[] defines = ["MORE_LIGHT", "MORE_SURROUNDINGS", "LIGHT_PROBES", "IRRADIANCE_VOLUMES", "RECT_LIGHTS", "ATMOSPHERE"];
		Assert.Empty(device.Defines.Intersect(defines));
		Assert.DoesNotContain(device.Live, name => name.Contains(Maps) || name == Volumes + " view" || name is "light probes" or "rect lights" or "atmosphere sampler" or "air between" || name.StartsWith("lights with "));
		var lit = device.Shaders.Where(code => code.Contains("fn tinyecs_environment_map_light")).ToArray();
		Assert.NotEmpty(lit);
		Assert.All(lit, code =>
		{
			Assert.DoesNotContain("tinyecs_MoreLight", code);
			Assert.DoesNotContain("tinyecs_probe", code);
			for (var binding = 14; binding < 32; binding++)
				Assert.DoesNotContain($"@group(3) @binding({binding})", code);
		});
	}
}
