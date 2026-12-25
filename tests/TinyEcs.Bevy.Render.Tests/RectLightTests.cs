using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Light from rectangles: nothing else shines.</summary>
public sealed class RectLightTests : LitScene
{
	private static readonly StandardMaterial s_chalk = new() { BaseColor = Color.Srgb(0.9f, 0.8f, 0.6f), PerceptualRoughness = 1, Reflectance = 0 };

	// As many lumens as make it look as bright as this.
	private static float Lumens(float bright, float area) => bright * area * MathF.PI / LightMath.Exposure;

	[GpuTheory]
	[InlineData("chalk", 0)]
	[InlineData("smooth metal", 0)]
	[InlineData("metal", 0)]
	[InlineData("rough metal", 0)]
	[InlineData("plastic", 0)]
	[InlineData("clearcoat", 0)]
	[InlineData("chalk", 65)]
	[InlineData("smooth metal", 65)]
	[InlineData("metal", 65)]
	[InlineData("rough metal", 65)]
	[InlineData("plastic", 65)]
	[InlineData("clearcoat", 65)]
	public void ByTheFormula(string kind, float tilt)
	{
		var material = kind switch
		{
			"smooth metal" => new() { Metallic = 1, PerceptualRoughness = 0.25f, BaseColor = Color.Srgb(0.9f, 0.7f, 0.5f) },
			"metal" => new() { Metallic = 1, PerceptualRoughness = 0.5f },
			"rough metal" => new() { Metallic = 1, PerceptualRoughness = 0.9f },
			"plastic" => new() { PerceptualRoughness = 0.3f, BaseColor = Color.Srgb(0.2f, 0.4f, 0.6f) },
			"clearcoat" => new() { PerceptualRoughness = 0.7f, Metallic = 0.5f, Clearcoat = 1, ClearcoatPerceptualRoughness = 0.3f },
			_ => s_chalk,
		};
		var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -tilt * MathF.PI / 180);
		var n = Vector3.Transform(Vector3.UnitZ, turned);
		Spawn(Meshes.Add(Mesh.Rectangle(20, 20)), Standard.Add(material), new Transform { Rotation = turned });
		var light = World.Entity().Set(new RectLight()).ID;
		var brightest = 0f;
		// Of plastic little comes back.
		var bright = kind == "plastic" ? 9 : 0.9f;
		foreach (var (from, to, width, height, turn) in new (Vector3, Vector3, float, float, float)[]
		{
			(new(0.5f, 0.3f, 2), Vector3.Zero, 2, 1, 0), (new(-2, 1, 1), new(0, 0, 0), 1, 3, 0.5f), (new(0, 2.2f, 0.4f), new(0, 0, 0.6f), 3, 2, 0), // part of the last one is behind the wall
			(new(1, -1.5f, 3), new(-1, 0, 0), 0.4f, 0.4f, 1),
		})
		{
			var at = Transform.FromXYZ(from.X, from.Y, from.Z).LookingAt(to, Vector3.UnitX + Vector3.UnitY);
			at.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn);
			at.Scale = new(1, 1.5f, 1);
			RectLight shines = new() { Width = width, Height = height, Range = 9, Color = Color.Srgb(1, 0.9f, 0.8f), Intensity = Lumens(bright, width * height * 1.5f) };
			World.Entity(light).Set(at).Set(shines);
			Frame();
			foreach (var (x, y) in new[] { (32, 32), (8, 20), (50, 12), (20, 55), (58, 58) })
			{
				var p = Eye + RayOf(x, y) * (Vector3.Dot(n, -Eye) / Vector3.Dot(n, RayOf(x, y)));
				var expected = LightMath.Radiance(material, n, -RayOf(x, y), p, shines, at);
				var got = LinearOf(Pixel(x, y));
				brightest = MathF.Max(brightest, expected.X);
				// The bent cosine is most off in what is seen from aside.
				Assert.True(Vector3.Distance(expected, got) < (tilt == 0 ? 0.01f : 0.04f), $"{from}, pixel ({x}, {y}): expected {expected}, got {got}");
			}
		}
		Assert.InRange(brightest, 0.1f, 1);
	}

	[GpuFact]
	public void AMirrorShowsItsShape()
	{
		Wall(new() { Metallic = 1, PerceptualRoughness = 0.089f });
		// Right behind the camera: a pixel mirrors what is twice as far from the middle.
		World.Entity().Set(Transform.FromXYZ(0, 0, 5)).Set(new RectLight { Width = 2, Height = 1, Intensity = Lumens(0.5f, 2) });
		Frame();
		foreach (var (x, y, isInside) in new[] { (32, 32, true), (38, 32, true), (32, 34, true), (43, 32, false), (32, 38, false), (43, 38, false) })
		{
			var at = OnWall(x, y) * 2;
			Assert.Equal(isInside, MathF.Abs(at.X) < 1 && MathF.Abs(at.Y) < 0.5f);
			Assert.InRange(LinearOf(Pixel(x, y)).X, isInside ? 0.42f : 0, isInside ? 0.51f : 0.06f);
		}
	}

	[GpuFact]
	public void WhereItDoesNotShine()
	{
		Wall(s_chalk);
		var light = World.Entity().Set(Transform.FromXYZ(0, 0, 2)).Set(new RectLight { Intensity = Lumens(1, 1) });
		Frame();
		var lit = Pixel();
		Assert.True(lit.R > 40, $"{lit}");
		light.Set(Transform.FromXYZ(0, 0, 2).LookingAt(new(0, 0, 9), Vector3.UnitY)); // away
		Frame();
		Assert.Equal(Black, Pixel());
		// Mirrored it shines to where its -Z points still.
		light.Set(Transform.FromXYZ(0, 0, 2) with { Scale = new(-1, 1, 1) });
		Frame();
		Assert.Equal(lit, Pixel());
		light.Set(Transform.FromXYZ(0, 0, 2) with { Scale = new(1, 1, -1) });
		Frame();
		Assert.Equal(Black, Pixel());
		light.Set(Transform.FromXYZ(0, 0, 2)).Set(Visibility.Hidden);
		Frame();
		Assert.Equal(Black, Pixel());
		light.Set(Visibility.Visible).Set(RenderLayers.Layer(3));
		Frame();
		Assert.Equal(Black, Pixel());
		World.Entity(_camera).Set(new RenderLayers { Mask = 0b1001 });
		Frame();
		Assert.Equal(lit, Pixel());
		foreach (var nonsense in new RectLight[] { new() { Width = 0 }, new() { Height = float.NaN }, new() { Intensity = float.PositiveInfinity }, new() { Range = 0 }, new() { Range = 1.9f, Intensity = 1e9f } })
		{
			light.Set(nonsense);
			Frame();
			Assert.Equal(Black, Pixel());
		}
	}

	[GpuFact]
	public void TheNearestSixteen()
	{
		Wall(s_chalk);
		for (var i = 0; i < 17; i++)
			World.Entity().Set(Transform.FromXYZ(0, 0, i == 0 ? 1 : 3)).Set(new RectLight { Intensity = Lumens(0.05f, 1), Color = i == 0 ? Color.Red : Color.Green });
		_h.Frame();
		_h.Frame();
		Assert.Contains("more than 16 rect lights", Assert.Single(_h.Errors).Error.Message);
		// The red one is the farthest from the camera.
		Assert.True(Pixel() is { R: 0, G: > 25 }, $"{Pixel()}");
	}

	// Where in the table the fit is asked for does not matter: it is found anew from a bad start.
	[Theory]
	[InlineData(0, 0)]
	[InlineData(1, 5)]
	[InlineData(3, 3)]
	[InlineData(4, 6)]
	[InlineData(6, 2)]
	[InlineData(7, 4)]
	public void TableIsWhatTheFitFinds(int roughness, int angle)
	{
		var found = LtcFit.Fit(0.089 + 0.911 * roughness / 7, 1 - Math.Pow(angle / 7.0, 2), new(1.2f, 1.2f, 0, 0));
		Assert.True(Vector4.Distance(found, RectLights.Fit[angle * 8 + roughness]) < 0.02f, $"{found}, and in the table {RectLights.Fit[angle * 8 + roughness]}");
	}
}
