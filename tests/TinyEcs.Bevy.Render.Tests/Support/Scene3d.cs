using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes in front of a 3D camera at (0, 0, 5) that looks at the origin: 64x64, on black, without a tone curve.</summary>
public abstract class Scene3d : IDisposable
{
	protected static readonly (int, int, int, int) Black = (0, 0, 0, 255), White = (255, 255, 255, 255),
		Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	protected readonly RenderHarness _h = new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
	protected readonly ulong _camera;

	protected Scene3d() => _camera = SpawnCamera(LookingFrom(0, 0, 5));

	public void Dispose() => _h.Dispose();

	protected World World => _h.App.GetWorld();
	protected Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();
	protected Assets<StandardMaterial> Standard => Materials<StandardMaterial>();
	protected Assets<T> Materials<T>() where T : struct => _h.App.GetResource<Assets<T>>();
	internal RenderPhases Phases => _h.Render.App.GetResource<RenderPhases>();

	protected static Transform LookingFrom(float x, float y, float z) => Transform.FromXYZ(x, y, z).LookingAt(Vector3.Zero, Vector3.UnitY);

	protected ulong SpawnCamera(Transform transform, int order = 0, Viewport? viewport = null)
		=> World.Entity().Set(transform).Set(Tonemapping.None).Set(new Camera3d())
			.Set(new Camera { Order = order, ClearColor = ClearColorConfig.Custom(Color.Black), Viewport = viewport, Target = new() { Image = _h.Target } }).ID;

	protected static StandardMaterial Unlit(Color color) => new() { BaseColor = color, Unlit = true };

	protected ulong Spawn<T>(Handle<Mesh> mesh, Handle<T> material, Transform? transform = null) where T : struct, IMaterial<T>
		=> World.Entity().Set(transform ?? new Transform()).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<T> { Material = material }).ID;

	protected ulong Spawn<T>(Handle<Mesh> mesh, T material, Transform? transform = null) where T : struct, IMaterial<T>
		=> Spawn(mesh, Materials<T>().Add(material), transform);

	protected ulong Cube(StandardMaterial material, Transform? transform = null) => Spawn(Meshes.Add(Mesh.Cuboid()), material, transform);

	/// <summary>An image that is not smoothed.</summary>
	protected Handle<Image> Picture(int width, int height, params byte[] pixels)
	{
		var image = Image.FromPixels(width, height, pixels);
		image.Filter = ImageFilter.Nearest;
		return _h.Images.Add(image);
	}

	protected void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	protected (int R, int G, int B, int A) Pixel(int x = 32, int y = 32) => _h.Pixel(x, y);

	/// <summary>The centre is this linear colour, give or take 1.</summary>
	protected void ShowsLinear(float r, float g, float b, int x = 32, int y = 32)
	{
		var (pr, pg, pb, a) = Pixel(x, y);
		Assert.True(Math.Abs(pr - Srgb(r)) <= 1 && Math.Abs(pg - Srgb(g)) <= 1 && Math.Abs(pb - Srgb(b)) <= 1 && a == 255,
			$"expected {(Srgb(r), Srgb(g), Srgb(b), 255)}, got {(pr, pg, pb, a)}");
	}

	protected static int Srgb(float linear)
	{
		linear = Math.Clamp(linear, 0, 1);
		return (int)MathF.Round(255 * (linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f));
	}
}
