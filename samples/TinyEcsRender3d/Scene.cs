using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>Component: turns around the vertical. See <see cref="SpinPlugin"/>.</summary>
struct Spin
{
	/// <summary>Radians per second.</summary>
	public float Speed;
}

/// <summary>Turns what has a <see cref="Spin"/>.</summary>
struct SpinPlugin : IPlugin
{
	public readonly void Build(App app) => app.AddSystem((Query<Data<Transform, Spin>> spinning, Res<Time> time) =>
	{
		foreach (var (_, transform, spin) in spinning)
			transform.Ref.Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, spin.Ref.Speed * time.Value.Frame) * transform.Ref.Rotation);
	}).InStage(Stage.Update).Build();
}

/// <summary>Lights up what is under the mouse, with all that has the same material.</summary>
struct HighlightPlugin : IPlugin
{
	public readonly void Build(App app)
	{
		app.AddPlugin(new MeshPickingPlugin());
		app.AddObserver<On<PointerOver>, Query<View<MeshMaterial3d<StandardMaterial>>>, ResMut<Assets<StandardMaterial>>>((over, meshes, materials) => Glow(over.EntityId, 0.15f, meshes, materials.Value));
		app.AddObserver<On<PointerOut>, Query<View<MeshMaterial3d<StandardMaterial>>>, ResMut<Assets<StandardMaterial>>>((left, meshes, materials) => Glow(left.EntityId, -0.15f, meshes, materials.Value));
	}

	private static void Glow(ulong entity, float more, Query<View<MeshMaterial3d<StandardMaterial>>> meshes, Assets<StandardMaterial> materials)
	{
		if (!meshes.TryGet(entity, out var row))
			return;
		var (_, mesh) = row;
		materials.GetMut(mesh.Ref.Material).Emissive += new Vector3(more);
	}
}

/// <summary>Component: flies around the shapes, once in 2 seconds.</summary>
struct Racer;

/// <summary>
/// The shapes in a row on a tiled floor, each of another material, balls of metal from smooth to rough behind them, one that races around all, a figure that walks, waves, blinks, smiles and leaves footprints, a light of each kind,
/// and a camera to fly around them. What is <see cref="OfEffect"/> comes with those.
/// </summary>
sealed class ScenePlugin : IPlugin
{
	private static readonly Vector3 s_middle = new(0, 0.8f, 0.6f);

	public RenderTarget Target;
	/// <summary>How high it stands behind the scene, in degrees. None: beside it.</summary>
	public float? Sun;

	public void Build(App app)
	{
		app.AddPlugin(new SpinPlugin());
		app.AddPlugin(new CharacterPlugin());
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Camera { Target = Target })
				.Insert(new FreeCamera())
				.Insert(Transform.FromXYZ(0, 3, 8.5f).LookingAt(new(0, 1.1f, 0), Vector3.UnitY));

			SpawnShapes(commands, images.Value, meshes.Value, materials.Value);
			SpawnBalls(commands, meshes.Value, materials.Value);
			SpawnPaint(commands, images.Value, materials.Value);
			SpawnPanes(commands, meshes.Value, materials.Value);
			SpawnLevels(commands, meshes.Value, materials.Value);
			SpawnLights(commands, meshes.Value, materials.Value, Sun);
			SpawnSurroundings(commands, images.Value);
			commands.Spawn()
				.Insert(new Racer())
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Sphere(0.25f)) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(Color.FromHex(0xFF7020FF)) })
				.Insert(new Transform());
		}).InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Transform>, With<Racer>> racers, Res<Time> time) =>
		{
			var (sin, cos) = MathF.SinCos(time.Value.Total / 1000 % 2 * MathF.PI);
			foreach (var (_, transform) in racers)
				transform.Ref.Translation = new(6.5f * sin, 2.2f, -1 - 3 * cos);
		}).InStage(Stage.Update).Build();

		// A lens that is wide open, and follows what is in the middle wherever the camera flies.
		app.AddSystem((Query<Data<Transform, DepthOfField>> cameras) =>
		{
			foreach (var (_, transform, lens) in cameras)
				(lens.Ref.FocalDistance, lens.Ref.ApertureFStops) = (Vector3.Distance(transform.Ref.Translation, s_middle), 1 / 8f);
		}).InStage(Stage.PostUpdate).Build();
	}

	private static void SpawnShapes(Commands commands, Assets<Image> images, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
	{
		var tiles = Paint(64, (x, y) => (x < 32) == (y < 32) ? Color.FromHex(0x5C6B73FF) : Color.FromHex(0x9DB4C0FF));
		Show(Mesh.Plane3d(1600, 1600), new() { BaseColorTexture = images.Add(tiles), UvTransform = Matrix3x2.CreateScale(800) }, new()) // to where the fog or the air hides it
			.Insert<Ground>()
			.Insert(new Pickable { IsHoverable = false }); // the mouse is nearly always over it

		Show(Mesh.Cuboid(1.1f, 1.1f, 1.1f), images.Add(Crate()), Transform.FromXYZ(-4.8f, 0.55f, 0.6f)).Insert(new Spin { Speed = 0.4f });

		var (bricks, bumps) = Bricks();
		var column = Mesh.Cylinder(0.5f, 1.4f);
		column.GenerateTangents(); // for the bumps
		Show(column, new() { BaseColorTexture = images.Add(bricks), NormalMapTexture = images.Add(bumps), PerceptualRoughness = 0.8f, UvTransform = Matrix3x2.CreateScale(3, 1.5f) },
			Transform.FromXYZ(-3.2f, 0.7f, 0.6f)).Insert(new Spin { Speed = -0.4f });

		// Holes, through which its inside shows, and light falls.
		var holes = Paint(64, (x, y) => Color.FromHex(0x4FA36BFF) with { A = Vector2.Distance(new(x, y), new(31.5f)) < 18 ? 0 : 1 });
		Show(Mesh.Cone(0.65f, 1.4f),
			new() { BaseColorTexture = images.Add(holes), UvTransform = Matrix3x2.CreateScale(8), AlphaMode = AlphaMode.Mask(0.5f), CullMode = CullMode.None, DoubleSided = true },
			Transform.FromXYZ(-1.6f, 0.7f, 0.6f)).Insert(new Spin { Speed = 0.4f });

		Show(Mesh.Sphere(0.6f), new() { BaseColor = Color.FromHex(0xF0F0F0FF), PerceptualRoughness = 0.9f }, Transform.FromXYZ(0, 0.6f, 0.6f));
		Show(Mesh.UvSphere(0.6f), new() { BaseColor = Color.FromHex(0x60B0FF60), AlphaMode = AlphaMode.Blend, PerceptualRoughness = 0.1f }, Transform.FromXYZ(1.6f, 0.6f, 0.6f))
			.Insert(new NotShadowCaster()); // it would be as dark as that of the others
		Show(Mesh.Capsule3d(0.4f, 0.7f), new() { BaseColor = Color.FromHex(0xD03030FF), PerceptualRoughness = 0.25f }, Transform.FromXYZ(3.2f, 0.75f, 0.6f));
		Show(Mesh.Torus(0.35f, 0.7f), new() { BaseColor = Color.FromHex(0xD8B060FF), Metallic = 1, PerceptualRoughness = 0.35f },
			Transform.FromXYZ(4.8f, 0.7f, 0.6f) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2) }).Insert(new Spin { Speed = 0.6f });

		EntityCommands Show(Mesh mesh, StandardMaterial material, Transform at) => commands.Spawn()
			.Insert(new Mesh3d { Mesh = meshes.Add(mesh) })
			.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(material) })
			.Insert(at);
	}

	// A target on the ground and on what stands there, and a crack in the ground.
	private static void SpawnPaint(Commands commands, Assets<Image> images, Assets<StandardMaterial> materials)
	{
		var rings = images.Add(Paint(128, (x, y) => Vector2.Distance(new(x, y), new(63.5f)) is var far && far < 60 ? (int)(far / 12) % 2 == 0 ? Color.FromHex(0xC02020FF) : Color.White : default));
		var crack = images.Add(Paint(128, (x, y) => Color.FromHex(0x101010FF) with { A = MathF.Abs(y - 64 - 14 * MathF.Sin(x * 0.11f) - 6 * MathF.Sin(x * 0.37f)) < 5 - MathF.Abs(x - 64) * 0.075f ? 1 : 0 }));
		var down = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2);
		foreach (var (x, z, size) in new[] { (-4.1f, 1.1f, 2f), (0.5f, 1.2f, 1.6f), (4f, 1.8f, 1.2f) })
			commands.Spawn().Insert(new ClusteredDecal { BaseColorTexture = rings }).Insert(new Transform { Translation = new(x, 0.4f, z), Rotation = down, Scale = new(size) }).Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Decals });
		commands.Spawn().Insert(new ForwardDecal()).Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(new() { BaseColorTexture = crack, DepthFadeFactor = 0.3f }) })
			.Insert(new Transform { Translation = new(-1.5f, 0.05f, 3), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f), Scale = new(3) }).Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Decals });
	}

	// Two panes that go through each other: only in order pixel by pixel each is in front on one side.
	private static void SpawnPanes(Commands commands, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
	{
		var pane = meshes.Add(Mesh.Rectangle(1.6f, 1));
		foreach (var (color, turned) in new[] { (Color.FromHex(0xE0503080), 0.7f), (Color.FromHex(0x3070E080), -0.7f) })
			commands.Spawn().Insert(new Mesh3d { Mesh = pane }).Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(new() { BaseColor = color, AlphaMode = AlphaMode.Blend, CullMode = CullMode.None, DoubleSided = true }) })
				.Insert(new Transform { Translation = new(2.4f, 0.5f, 2.6f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned), Scale = Vector3.One })
				.Insert<NotShadowCaster>().Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Oit });
	}

	// A row of balls that are cubes from afar, so that one sees where one takes the place of the other.
	private static void SpawnLevels(Commands commands, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
	{
		var (ball, cube, material) = (meshes.Add(Mesh.Sphere(0.3f)), meshes.Add(Mesh.Cuboid(0.5f, 0.5f, 0.5f)), materials.Add(Color.FromHex(0x60B070FF)));
		for (var i = 0; i < 8; i++)
			foreach (var (mesh, range) in new[] { (ball, new VisibilityRange { EndMargin = new(9, 13) }), (cube, new() { StartMargin = new(9, 13), EndMargin = new(1000, 1000) }) })
				commands.Spawn().Insert(new Mesh3d { Mesh = mesh }).Insert(new MeshMaterial3d<StandardMaterial> { Material = material }).Insert(Transform.FromXYZ(-1.9f - i * 0.25f, 0.3f, 2.5f - i * 1.6f)).Insert(range)
					.Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Fade });
	}

	// Rougher to the right: copper, gold and silver, which show little but what is around them.
	private static void SpawnBalls(Commands commands, Assets<Mesh> meshes, Assets<StandardMaterial> materials)
	{
		var ball = meshes.Add(Mesh.Sphere(0.3f));
		Color[] metals = [Color.FromHex(0xF4A48AFF), Color.FromHex(0xFFDC9DFF), Color.FromHex(0xFAF9F5FF)];
		for (var metal = 0; metal < metals.Length; metal++)
		{
			for (var roughness = 0; roughness < 6; roughness++)
			{
				commands.Spawn()
					.Insert(new Mesh3d { Mesh = ball })
					.Insert(new MeshMaterial3d<StandardMaterial>
					{
						Material = materials.Add(new() { BaseColor = metals[metal], Metallic = 1, PerceptualRoughness = roughness / 5f }),
					})
					.Insert(Transform.FromXYZ(-2 + roughness * 0.8f, 0.3f + metal * 0.8f, -2.5f));
			}
		}
	}

	private static void SpawnLights(Commands commands, Assets<Mesh> meshes, Assets<StandardMaterial> materials, float? height)
	{
		var (up, ahead) = MathF.SinCos((height ?? 0) * MathF.PI / 180);
		var toSun = height is null ? Vector3.Normalize(new(-3, 5, 1)) : new(-0.35f * ahead, up, -0.94f * ahead);
		var sun = new Transform().LookingAt(-toSun, MathF.Abs(toSun.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY);
		commands.Spawn()
			.Insert(new DirectionalLight { Illuminance = 2000, ShadowMapsEnabled = true })
			.Insert(new VolumetricLight())
			.Insert(sun);

		// Planks along and across before the sun, and haze for what comes through the holes between them.
		var (along, across, wood) = (meshes.Add(Mesh.Cuboid(1.3f, 13, 0.05f)), meshes.Add(Mesh.Cuboid(13, 1.3f, 0.05f)), materials.Add(Color.FromHex(0x6E4A2CFF)));
		for (var i = -3; i <= 3; i++)
		{
			Panel(along, wood, Effects.Shafts, sun with { Translation = new Vector3(0, 1.5f, 0.6f) + 4.5f * toSun + Vector3.Transform(new(i * 1.8f, 0, 0), sun.Rotation) });
			Panel(across, wood, Effects.Shafts, sun with { Translation = new Vector3(0, 1.5f, 0.6f) + 4.6f * toSun + Vector3.Transform(new(0, i * 1.8f, 0), sun.Rotation) });
		}
		commands.Spawn()
			.Insert(new FogVolume { DensityFactor = 0.1f, LightIntensity = 40 })
			.Insert(new Transform { Translation = new(0, 3, 0), Scale = new(16, 6, 13) });

		// It casts no shadows, so nothing says that it hangs in the air.
		var lamp = Transform.FromXYZ(2.5f, 3.2f, 2.9f).LookingAt(new(2.5f, 0, 3.9f), Vector3.UnitY);
		commands.Spawn()
			.Insert(new RectLight { Color = Color.FromHex(0xFFC890FF), Width = 2.4f, Height = 0.8f, Intensity = 120_000, Range = 12 })
			.Insert(lamp).Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Rect });
		// A rectangle is seen from where its +Z is, and this shines to its -Z. Behind it, or it would light itself.
		var glows = lamp with { Translation = lamp.Translation - 0.02f * lamp.Forward, Rotation = lamp.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) };
		Panel(meshes.Add(Mesh.Rectangle(2.4f, 0.8f)), materials.Add(new() { Emissive = Color.FromHex(0xFFC890FF).ToLinear().AsVector3() * 6 }), Effects.Rect, glows);

		void Panel(Handle<Mesh> mesh, Handle<StandardMaterial> material, Effects effect, Transform at) => commands.Spawn()
			.Insert(new Mesh3d { Mesh = mesh })
			.Insert(new MeshMaterial3d<StandardMaterial> { Material = material })
			.Insert(at).Insert(Visibility.Hidden).Insert(new OfEffect { Effect = effect });

		var bulb = meshes.Add(Mesh.Sphere(0.07f));
		var (warm, cold) = (Color.FromHex(0xFFD0A0FF), Color.FromHex(0x80B0FFFF));
		Bulb(warm, Transform.FromXYZ(-0.8f, 2.8f, 2.4f))
			.Insert(new PointLight { Color = warm, Intensity = 250_000, Radius = 0.07f, ShadowMapsEnabled = true });
		Bulb(cold, Transform.FromXYZ(5.5f, 3.5f, 3.5f).LookingAt(new(4, 0, 0.3f), Vector3.UnitY))
			.Insert(new SpotLight { Color = cold, Intensity = 700_000, InnerAngle = 0.3f, OuterAngle = 0.4f, ShadowMapsEnabled = true });

		// So that one sees where the light comes from: much brighter than white, for the bloom.
		EntityCommands Bulb(Color color, Transform at) => commands.Spawn()
			.Insert(new Mesh3d { Mesh = bulb })
			.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Add(new() { Emissive = color.ToLinear().AsVector3() * 200 }) })
			.Insert(new NotShadowCaster())
			.Insert(at);
	}

	// A room of warm walls for the metal balls to mirror, and light that is red from the left and blue from the right for what stands on the left.
	private static void SpawnSurroundings(Commands commands, Assets<Image> images)
	{
		Spawn(new() { Translation = new(0, 1.1f, -2.5f), Scale = new(5.6f, 2.6f, 2) })
			.Insert(new GeneratedEnvironmentMapLight { EnvironmentMap = images.Add(Image.HemisphericalGradient(Color.FromHex(0xFFF0D0FF), Color.FromHex(0xB04020FF), Color.FromHex(0x302018FF))) });

		// One point: +X, +Y and +Z are layers, and what faces the other way is in the second row.
		Color[] sides = [Color.FromHex(0x3050FFFF), Color.FromHex(0xFF4020FF), Color.FromHex(0x808080FF), Color.FromHex(0x202020FF), Color.FromHex(0x606060FF), Color.FromHex(0x606060FF)];
		Spawn(new() { Translation = new(-3.4f, 0.9f, 0.6f), Scale = new(4.6f, 2, 2) })
			.Insert(new IrradianceVolume
			{
				Voxels = images.Add(new() { Width = 1, Height = 2, ArrayLayers = 3, Data = [.. sides.SelectMany(side => new[] { (byte)(side.R * 255), (byte)(side.G * 255), (byte)(side.B * 255), (byte)255 })] }),
				Intensity = 1000,
			});

		EntityCommands Spawn(Transform box) => commands.Spawn().Insert(new LightProbe { Falloff = new(0.1f) }).Insert(box).Insert(Visibility.Hidden).Insert(new OfEffect { Effect = Effects.Probes });
	}

	/// <summary>Planks in a frame, with a board across.</summary>
	private static Image Crate() => Paint(64, (x, y) =>
	{
		var isFrame = Math.Min(Math.Min(x, y), Math.Min(63 - x, 63 - y)) < 8 || Math.Abs(x - y) < 6;
		var isGap = isFrame ? x is 0 or 63 || y is 0 or 63 : y % 12 == 0;
		return isGap ? Color.FromHex(0x4A2F1AFF) : isFrame ? Color.FromHex(0xB98A56FF) : Color.FromHex(0x8F6238FF);
	});

	/// <summary>The colours and the normals of a wall of bricks.</summary>
	private static (Image Colors, Image Normals) Bricks()
	{
		// Four rows, every other one moved by half a brick. The joints are 3 pixels wide, and the edges round.
		static float HeightOf(int x, int y)
		{
			var (row, across) = (y & 63, (x + (y / 16 % 2) * 16) & 31);
			return Math.Clamp(Math.Min(Math.Min(across, 31 - across), Math.Min(row % 16, 15 - row % 16)) - 0.5f, 0, 2) / 2;
		}
		var colors = Paint(64, (x, y) => HeightOf(x, y) == 0 ? Color.FromHex(0xB0A898FF) : Color.FromHex(0xA0543CFF));
		var normals = Paint(64, (x, y) =>
		{
			// Red to the right, green up.
			var normal = Vector3.Normalize(new(HeightOf(x + 63, y + 64) - HeightOf(x + 1, y + 64), HeightOf(x + 64, y + 1) - HeightOf(x + 64, y + 63), 1));
			return Color.Srgb(normal.X / 2 + 0.5f, normal.Y / 2 + 0.5f, normal.Z / 2 + 0.5f);
		});
		normals.Format = ImageFormat.Rgba8Unorm;
		return (colors, normals);
	}

	private static Image Paint(int size, Func<int, int, Color> colorAt)
	{
		var pixels = new byte[size * size * 4];
		for (var i = 0; i < size * size; i++)
		{
			var color = colorAt(i % size, i / size);
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)(color.R * 255), (byte)(color.G * 255), (byte)(color.B * 255), (byte)(color.A * 255));
		}
		var image = Image.FromPixels(size, size, pixels);
		(image.Mipmaps, image.AddressMode) = (true, ImageAddressMode.Repeat);
		return image;
	}
}
