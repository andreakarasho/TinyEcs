using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>A crate on a tiled floor, and a camera to fly around it.</summary>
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
				.Insert(Transform.FromXYZ(-2, 2.2f, 4).LookingAt(new(0, 0.4f, 0), Vector3.UnitY));

			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Cuboid()) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(images.Value.Add(Crate())) })
				.Insert(Transform.FromXYZ(0, 0.5f, 0));
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) })
				.Insert(new MeshMaterial3d<StandardMaterial>
				{
					Material = materials.Value.Add(new() { BaseColorTexture = images.Value.Add(Tiles()), UvTransform = Matrix3x2.CreateScale(10) }),
				});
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
