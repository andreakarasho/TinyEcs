using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class CascadeTests
{
	private const int Size = 2048;

	private static readonly Vector3[] s_lights = [new(1, 2, 3), new(-3, 0.1f, 1), Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

	private static ExtractedView View(Transform camera, bool orthographic = false)
	{
		var world = camera.ToMatrix();
		Assert.True(Matrix4x4.Invert(world, out var viewFromWorld));
		// An eighth of a circle high and twice as wide, or 40 by 20.
		var clipFromView = orthographic
			? Matrix4x4.CreateOrthographicOffCenter(-10, 30, -10, 10, 0, 1000) * new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 0, 0, 1, 1)
			: new Matrix4x4(1.2071068f, 0, 0, 0, 0, 2.4142137f, 0, 0, 0, 0, 0, -1, 0, 0, 0.1f, 0);
		return new() { ClipFromView = clipFromView, WorldFromView = world, ViewFromWorld = viewFromWorld, ClipFromWorld = viewFromWorld * clipFromView };
	}

	private static Cascade[] Cascades(in ExtractedView view, Vector3 toLight, bool clampsDepth = true)
	{
		var config = new CascadeShadowConfigBuilder().Build();
		var cascades = new Cascade[4];
		for (var i = 0; i < 4; i++)
			cascades[i] = Cascade.Of(view, Vector3.Normalize(toLight), config, i, Size, clampsDepth);
		return cascades;
	}

	private static void IsInside(Vector3 clip, string what)
		=> Assert.True(MathF.Abs(clip.X) <= 1 && MathF.Abs(clip.Y) <= 1 && clip.Z is >= -1e-4f and <= 1.0001f, $"{what}: {clip}");

	[Fact]
	public void DefaultBounds()
	{
		foreach (var config in new[] { new CascadeShadowConfigBuilder().Build(), new CascadeShadowConfig() })
		{
			Assert.Equal([10, 24.66f, 60.82f, 150], config.Bounds, EqualityComparer<float>.Create((a, b) => MathF.Abs(a - b) <= 0.01f));
			Assert.Equal((0.2f, 0.1f), (config.OverlapProportion, config.MinimumDistance));
		}
		Assert.Equal([40], new CascadeShadowConfigBuilder { NumCascades = 1, MaximumDistance = 40 }.Build().Bounds);
	}

	[Theory]
	[InlineData(false, 1)]
	[InlineData(true, 1)]
	[InlineData(false, 2.5f)]
	public void EveryPointOfTheViewIsInItsCascade(bool orthographic, float scale)
	{
		var random = new Random(7);
		var bounds = new CascadeShadowConfigBuilder().Build().Bounds;
		foreach (var toLight in s_lights)
		{
			var view = View(new() { Translation = new(300, -20, 70), Rotation = Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 0.2f), Scale = new(scale) }, orthographic);
			var cascades = Cascades(view, toLight);
			for (var i = 0; i < 1000; i++)
			{
				var depth = 0.1f + (float)random.NextDouble() * 149.9f;
				var (x, y) = ((float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 2 - 1);
				var inView = orthographic ? new Vector3(10 + 20 * x, 10 * y, -depth) : new Vector3(x * depth / 1.2071068f, y * depth / 2.4142137f, -depth);
				var point = Vector3.Transform(inView, view.WorldFromView);
				var cascade = Array.FindIndex(bounds, bound => depth < bound);
				IsInside(Vector3.Transform(point, cascades[cascade].ClipFromWorld), $"light {toLight}, depth {depth}, cascade {cascade}");
			}
		}
	}

	// Else the edges of shadows would crawl.
	[Fact]
	public void MovingTheCameraDoesNotSwim()
	{
		var still = new Transform { Translation = new(3, 2, 7), Rotation = Quaternion.CreateFromYawPitchRoll(0.7f, -0.4f, 0) };
		var moved = still with { Translation = still.Translation + new Vector3(0.013f, 0.013f, -0.013f) };
		var turned = still with { Rotation = Quaternion.CreateFromYawPitchRoll(0.75f, -0.43f, 0) };
		foreach (var toLight in s_lights)
		{
			var before = Cascades(View(still), toLight);
			foreach (var after in new[] { Cascades(View(moved), toLight), Cascades(View(turned), toLight) })
			{
				for (var i = 0; i < 4; i++)
				{
					Assert.Equal(before[i].TexelSize, after[i].TexelSize);
					foreach (var point in new[] { Vector3.Zero, new(1, -4, 2) })
					{
						var texels = (Vector3.Transform(point, after[i].ClipFromWorld) - Vector3.Transform(point, before[i].ClipFromWorld)) * (Size / 2);
						Assert.True(MathF.Abs(texels.X - MathF.Round(texels.X)) < 0.02f && MathF.Abs(texels.Y - MathF.Round(texels.Y)) < 0.02f, $"light {toLight}, cascade {i}: moved by {texels} texels");
					}
				}
			}
		}
	}

	[Fact]
	public void LightAlongUpIsNotNaN()
	{
		foreach (var toLight in new[] { Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ, new(1e-20f, 1, -1e-20f), new(0, 0, -0.9999999f) })
		{
			foreach (var cascade in Cascades(View(Transform.FromXYZ(0, 1, 5)), toLight))
			{
				Assert.True(cascade.IsUsable);
				// Towards the light depth grows, up to 1 at the near plane.
				var (near, far) = (Vector3.Transform(Vector3.Zero, cascade.ClipFromWorld), Vector3.Transform(Vector3.Normalize(toLight), cascade.ClipFromWorld));
				Assert.True(far.Z > near.Z && Vector2.Distance(new(near.X, near.Y), new(far.X, far.Y)) < 1e-4f, $"{near}, {far}");
			}
		}
	}

	[Fact]
	public void WithoutDepthClampTheNearPlaneIsFurtherAway()
	{
		var view = View(Transform.FromXYZ(0, 1, 5));
		foreach (var toLight in s_lights)
		{
			var cascades = Cascades(view, toLight, clampsDepth: false);
			for (var i = 0; i < 4; i++)
			{
				var point = new Vector3(0, 1, 5 - new CascadeShadowConfig().Bounds[i] * 0.95f);
				IsInside(Vector3.Transform(point, cascades[i].ClipFromWorld), "in the view");
				IsInside(Vector3.Transform(point + Vector3.Normalize(toLight) * 950, cascades[i].ClipFromWorld), "950 towards the light");
			}
		}
	}

	[Fact]
	public void BadBuilderValuesThrow()
	{
		foreach (var builder in new CascadeShadowConfigBuilder[]
		{
			new() { NumCascades = 0 }, new() { NumCascades = 5 }, new() { FirstCascadeFarBound = 151 }, new() { FirstCascadeFarBound = 0.1f },
			new() { MinimumDistance = -1 }, new() { MinimumDistance = 150 }, new() { OverlapProportion = 1 }, new() { OverlapProportion = -0.1f },
			new() { MaximumDistance = float.NaN }, new() { MaximumDistance = float.PositiveInfinity }, new() { FirstCascadeFarBound = float.NaN },
		})
			Assert.Throws<ArgumentOutOfRangeException>(() => builder.Build());
	}
}
