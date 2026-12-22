using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>Many turning cubes of ten materials, all in view, in the light of a sun with four cascades and of 16 lamps without shadows.</summary>
sealed class CubeStress : IPlugin
{
	/// <summary>Metres. However many cubes there are, they fill this field.</summary>
	private const float Side = 100;

	public int Count;
	public RenderTarget Target;
	/// <summary>Null for that of every 3D camera.</summary>
	public Tonemapping? Tonemapping;

	public void Build(App app)
	{
		app.AddPlugin(new SpinPlugin());
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			var camera = commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Camera { Target = Target })
				.Insert(Transform.FromXYZ(0, 60, 95).LookingAt(new(0, 0, 8), Vector3.UnitY));
			if (Tonemapping is { } curve)
				camera.Insert(curve);
			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 2000, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY));

			var floor = materials.Value.Add(new() { BaseColor = Color.FromHex(0x808890FF), PerceptualRoughness = 0.9f });
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(Side, Side)) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = floor });

			var paints = new Handle<StandardMaterial>[10];
			for (var i = 0; i < paints.Length; i++)
				paints[i] = materials.Value.Add(new() { BaseColor = Rainbow(i / (float)paints.Length), Metallic = i % 2, PerceptualRoughness = 0.2f + i * 0.08f });
			var columns = (int)MathF.Ceiling(MathF.Sqrt(Count));
			var step = Side / columns;
			var cube = meshes.Value.Add(Mesh.Cuboid(step * 0.5f, step * 0.5f, step * 0.5f));
			for (var i = 0; i < Count; i++)
			{
				var (x, z) = (i % columns, i / columns);
				commands.Spawn()
					.Insert(new Mesh3d { Mesh = cube })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = paints[(x + z * 3) % paints.Length] })
					.Insert(Transform.FromXYZ((x + 0.5f) * step - Side / 2, step * 0.4f, (z + 0.5f) * step - Side / 2))
					.Insert(new Spin { Speed = 0.5f + i % 7 * 0.2f });
			}
			for (var i = 0; i < 16; i++)
			{
				commands.Spawn()
					.Insert(new PointLight { Color = Rainbow(i * 5 % 16 / 16f), Intensity = 2_000_000 })
					.Insert(Transform.FromXYZ((i % 4 - 1.5f) * Side / 4, 5, (i / 4 - 1.5f) * Side / 4));
			}
		}).InStage(Stage.Startup).Build();
	}

	/// <summary>From red over green and blue back to red.</summary>
	private static Color Rainbow(float turn)
	{
		float Of(float shift) => 0.6f + 0.4f * MathF.Cos((turn + shift) * MathF.Tau);
		return Color.Srgb(Of(0), Of(-1 / 3f), Of(1 / 3f));
	}
}
