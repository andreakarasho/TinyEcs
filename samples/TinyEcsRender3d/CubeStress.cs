using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender3d;

/// <summary>Many turning cubes, all in view, or a city of as many houses, in the light of a sun with four cascades and of <see cref="Lights"/> lamps without shadows.</summary>
sealed class CubeStress : IPlugin
{
	// Metres from a street to the next.
	private const float Block = 12;
	/// <summary>Metres. However many cubes there are, they fill this field; that of a city grows with it.</summary>
	private float Side => City ? MathF.Ceiling(MathF.Sqrt(Count)) * Block : 100;

	public int Count;
	/// <summary>Cube i has mesh i % this: each a little higher than the one before, so that they are different ones.</summary>
	public int Meshes = 1;
	public int Materials = 10;
	/// <summary>Each side of a cube has this many times this many squares.</summary>
	public int Detail = 1;
	public RenderTarget Target;
	/// <summary>Null for that of every 3D camera.</summary>
	public Tonemapping? Tonemapping;
	public int Lights;
	/// <summary>Of each lamp, in metres.</summary>
	public float Range;
	/// <summary>How many figures walk on the spot between the cubes, each at another time of the walk. They need an <see cref="AnimationPlugin"/>.</summary>
	public int Characters;
	/// <summary>Whether each figure has a face of <see cref="Character.ManyExpressions"/>, about five of them on at a time, moved by the clip of the walk.</summary>
	public bool Faces;
	/// <summary>The cubes do not turn, and the figures stand, without a player.</summary>
	public bool Still;
	/// <summary>The cubes are houses along streets, and the camera stands in one of these: most of what is before it is hidden.</summary>
	public bool City;
	/// <summary>Whether the camera has <see cref="OcclusionCulling"/>.</summary>
	public bool Hides;

	public void Build(App app)
	{
		if (!Still)
			app.AddPlugin(new SpinPlugin());
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			var camera = commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Camera { Target = Target })
				.Insert(City ? Transform.FromXYZ(Side / 2 - MathF.Ceiling(Side / Block / 2) * Block, 1.7f, Side / 2).LookingAt(new(Side / 10, 8, 0), Vector3.UnitY) : Transform.FromXYZ(0, 60, 95).LookingAt(new(0, 0, 8), Vector3.UnitY));
			if (Hides)
				camera.Insert(new OcclusionCulling());
			if (Tonemapping is { } curve)
				camera.Insert(curve);
			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 2000, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(-3, 5, 4).LookingAt(Vector3.Zero, Vector3.UnitY));

			var floor = materials.Value.Add(new() { BaseColor = Color.FromHex(0x808890FF), PerceptualRoughness = 0.9f });
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(Side, Side)) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = floor });

			var paints = new Handle<StandardMaterial>[Materials];
			for (var i = 0; i < paints.Length; i++)
				paints[i] = materials.Value.Add(new() { BaseColor = Rainbow(i / (float)paints.Length), Metallic = i % 2, PerceptualRoughness = 0.2f + i % 10 * 0.08f });
			var columns = (int)MathF.Ceiling(MathF.Sqrt(Count));
			var step = Side / columns;
			var cubes = new Handle<Mesh>[Meshes];
			for (var i = 0; i < cubes.Length; i++)
				cubes[i] = meshes.Value.Add(Detail == 1 ? Mesh.Cuboid(step * 0.5f, step * 0.5f + i * 1e-5f, step * 0.5f) : Cube(new(step * 0.5f, step * 0.5f + i * 1e-5f, step * 0.5f), Detail));
			for (var i = 0; i < Count; i++)
			{
				var (x, z) = (i % columns, i / columns);
				var at = Transform.FromXYZ((x + 0.5f) * step - Side / 2, step * 0.4f, (z + 0.5f) * step - Side / 2);
				if (City)
				{
					// 8 to 28 metres high.
					at.Scale = new(1.4f, 1 + (x * 7 + z * 13) % 11 * 0.35f, 1.4f);
					at.Translation.Y = at.Scale.Y * step / 4;
				}
				var cube = commands.Spawn()
					.Insert(new Mesh3d { Mesh = cubes[i % cubes.Length] })
					.Insert(new MeshMaterial3d<StandardMaterial> { Material = paints[(x + z * 3) % paints.Length] })
					.Insert(at);
				if (!City)
					cube.Insert(new Spin { Speed = 0.5f + i % 7 * 0.2f });
			}
			// A square grid over the field. More than 16 give as much light together as 16 do.
			var across = (int)MathF.Ceiling(MathF.Sqrt(Lights));
			var intensity = 2_000_000 * MathF.Min(1, 16f / Lights);
			for (var i = 0; i < Lights; i++)
			{
				commands.Spawn()
					.Insert(new PointLight { Color = Rainbow(i * 5 % 16 / 16f), Intensity = intensity, Range = Range })
					.Insert(Transform.FromXYZ((i % across + 0.5f) * Side / across - Side / 2, MathF.Min(5, Range / 2), (i / across + 0.5f) * Side / across - Side / 2));
			}
		}).InStage(Stage.Startup).Build();
		if (Characters == 0)
			return;

		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var figure = new Character(meshes.Value, materials.Value, clips.Value, graphs.Value, walksOnly: true, Faces ? Character.ManyExpressions : 0);
			var columns = (int)MathF.Ceiling(MathF.Sqrt(Characters));
			for (var i = 0; i < Characters; i++)
			{
				var root = figure.Spawn(commands).Insert(Transform.FromXYZ((i % columns * Side / columns) - Side / 2, 0, (i / columns * Side / columns) - Side / 2));
				if (Still)
					continue;
				var player = new AnimationPlayer();
				player.Play(figure.Walk).Repeat().SeekTo(Character.WalkSeconds * i / Characters);
				root.Insert(player);
			}
		}).InStage(Stage.Startup).Build();
	}

	private static Mesh Cube(Vector3 size, int detail)
	{
		List<Vector3> positions = [], normals = [];
		List<uint> indices = [];
		for (var side = 0; side < 6; side++)
		{
			var normal = new Vector3 { [side / 2] = side % 2 * 2 - 1 };
			var x = new Vector3(normal.Y, normal.Z, normal.X);
			var y = Vector3.Cross(normal, x);
			var first = (uint)positions.Count;
			for (var i = 0; i < (detail + 1) * (detail + 1); i++)
			{
				var (column, row) = (i % (detail + 1), i / (detail + 1));
				positions.Add((normal + x * (column * 2f / detail - 1) + y * (row * 2f / detail - 1)) * size / 2);
				normals.Add(normal);
				if (column == detail || row == detail)
					continue;
				var (at, above) = (first + (uint)i, first + (uint)(i + detail + 1));
				indices.AddRange([at, at + 1, above + 1, at, above + 1, above]);
			}
		}
		return new() { Positions = [.. positions], Normals = [.. normals], Indices = [.. indices] };
	}

	/// <summary>From red over green and blue back to red.</summary>
	private static Color Rainbow(float turn)
	{
		float Of(float shift) => 0.6f + 0.4f * MathF.Cos((turn + shift) * MathF.Tau);
		return Color.Srgb(Of(0), Of(-1 / 3f), Of(1 / 3f));
	}
}
