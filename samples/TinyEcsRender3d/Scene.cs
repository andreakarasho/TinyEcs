using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>A crate and balls of all sorts on a tiled floor, a light of each kind, and a camera to fly around them.</summary>
sealed class ScenePlugin : IPlugin
{
	public RenderTarget Target;

	public void Build(App app)
	{
		app.AddPlugin(new FlyCameraPlugin());
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Camera { Target = Target })
				.Insert(new FlyCamera())
				.Insert(Transform.FromXYZ(-1.5f, 3, 6).LookingAt(new(0, 0.9f, 0), Vector3.UnitY));

			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Cuboid()) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(images.Value.Add(Crate())) })
				.Insert(Transform.FromXYZ(-3, 0.5f, 0.5f) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f) });
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) })
				.Insert(new MeshMaterial3d<StandardMaterial>
				{
					Material = materials.Value.Add(new() { BaseColorTexture = images.Value.Add(Tiles()), UvTransform = Matrix3x2.CreateScale(10) }),
				});

			// Rougher to the right, more of a metal upwards.
			var ball = meshes.Value.Add(Mesh.Sphere(0.3f));
			for (var metallic = 0; metallic < 3; metallic++)
			{
				for (var roughness = 0; roughness < 6; roughness++)
				{
					commands.Spawn()
						.Insert(new Mesh3d { Mesh = ball })
						.Insert(new MeshMaterial3d<StandardMaterial>
						{
							Material = materials.Value.Add(new() { BaseColor = Color.FromHex(0xE0A050FF), Metallic = metallic / 2f, PerceptualRoughness = 0.1f + roughness * 0.18f }),
						})
						.Insert(Transform.FromXYZ(-1.4f + roughness * 0.7f, 0.4f + metallic * 0.7f, 0));
				}
			}

			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 2000, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY));
			commands.Spawn()
				.Insert(new PointLight { Color = Color.FromHex(0xFFD0A0FF), Intensity = 150_000, Radius = 0.1f, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(-1.5f, 2.5f, 2.5f));
			commands.Spawn()
				.Insert(new SpotLight { Color = Color.FromHex(0x80B0FFFF), Intensity = 500_000, InnerAngle = 0.3f, OuterAngle = 0.4f, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(4.5f, 4, 2).LookingAt(new(2.5f, 0, 0.5f), Vector3.UnitY));
		}).InStage(Stage.Startup).Build();
	}

	/// <summary>Planks in a frame, with a board across.</summary>
	private static Image Crate() => Paint(64, (x, y) =>
	{
		var isFrame = Math.Min(Math.Min(x, y), Math.Min(63 - x, 63 - y)) < 8 || Math.Abs(x - y) < 6;
		var isGap = isFrame ? x is 0 or 63 || y is 0 or 63 : y % 12 == 0;
		return isGap ? Color.FromHex(0x4A2F1AFF) : isFrame ? Color.FromHex(0xB98A56FF) : Color.FromHex(0x8F6238FF);
	});

	/// <summary>Two by two tiles, light and dark.</summary>
	private static Image Tiles()
	{
		var image = Paint(64, (x, y) => (x < 32) == (y < 32) ? Color.FromHex(0x5C6B73FF) : Color.FromHex(0x9DB4C0FF));
		image.AddressMode = ImageAddressMode.Repeat;
		return image;
	}

	private static Image Paint(int size, Func<int, int, Color> colorAt)
	{
		var pixels = new byte[size * size * 4];
		for (var i = 0; i < size * size; i++)
		{
			var color = colorAt(i % size, i / size);
			(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2], pixels[i * 4 + 3]) = ((byte)(color.R * 255), (byte)(color.G * 255), (byte)(color.B * 255), 255);
		}
		var image = Image.FromPixels(size, size, pixels);
		image.Mipmaps = true;
		return image;
	}
}
