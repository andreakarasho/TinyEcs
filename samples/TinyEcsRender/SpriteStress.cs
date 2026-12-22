using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;

namespace TinyEcsRender;

/// <summary>Component: units per second. See <see cref="DriftPlugin"/>.</summary>
struct Drift
{
	public Vector2 Velocity;
}

/// <summary>Moves what has a <see cref="Drift"/>, and turns it round at the edges of an area around the origin.</summary>
sealed class DriftPlugin : IPlugin
{
	public Vector2 Area;

	public void Build(App app)
	{
		var half = Area / 2;
		app.AddSystem((Query<Data<Transform, Drift>> moving, Res<Time> time) =>
		{
			var seconds = time.Value.Frame;
			foreach (var (_, transform, drift) in moving)
			{
				ref var at = ref transform.Ref.Translation;
				ref var velocity = ref drift.Ref.Velocity;
				at.X += velocity.X * seconds;
				at.Y += velocity.Y * seconds;
				if (MathF.Abs(at.X) > half.X)
					velocity.X = MathF.CopySign(velocity.X, -at.X);
				if (MathF.Abs(at.Y) > half.Y)
					velocity.Y = MathF.CopySign(velocity.Y, -at.Y);
			}
		}).InStage(Stage.Update).Build();
	}
}

/// <summary>Many moving sprites.</summary>
sealed class SpriteStress : IPlugin
{
	public int Count;
	public RenderTarget Target;
	/// <summary>Where they move, in logical pixels.</summary>
	public Vector2 Size;
	/// <summary>Pixels per logical one of an image as <see cref="Target"/>.</summary>
	public float Scale = 1;

	public void Build(App app)
	{
		var area = Size;
		app.AddPlugin(new DriftPlugin { Area = area });
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(ScenePlugin.Pepe());
			commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Target = Target }).Insert(new Projection { Scale = 1 / Scale });
			var random = new Random(1);
			for (var i = 0; i < Count; i++)
			{
				commands.Spawn()
					.Insert(new Sprite { Image = pepe, CustomSize = new(16, 16) })
					.Insert(Transform.FromXY((random.NextSingle() - 0.5f) * area.X, (random.NextSingle() - 0.5f) * area.Y))
					.Insert(new Drift { Velocity = new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 400 });
			}
		}).InStage(Stage.Startup).Build();
	}
}
