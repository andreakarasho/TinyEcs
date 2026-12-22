using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class LightChoiceTests
{
	private static ExtractedView View(uint layers = 1)
	{
		var camera = Transform.FromXYZ(0, 0, 5).ToMatrix();
		Matrix4x4.Invert(camera, out var viewFromWorld);
		// A quarter of a circle wide: its sides go down at 45 degrees.
		var clipFromView = Matrix4x4.Identity with { M33 = 0, M34 = -1, M43 = 0.1f, M44 = 0 };
		return new()
		{
			Is3d = true,
			ViewFromWorld = viewFromWorld,
			WorldPosition = new(0, 0, 5),
			Layers = new() { Mask = layers },
			Frustum = Frustum.From(viewFromWorld * clipFromView, camera, 1000),
		};
	}

	private static ExtractedLight Point(float x, float y, float z, float range = 1, uint layers = 1)
		=> ExtractedLight.From(new PointLight { Range = range }, Matrix4x4.CreateTranslation(x, y, z), new() { Mask = layers });

	private static List<int> Choose(out bool all, params ExtractedLight[] lights)
	{
		List<int> chosen = [7];
		all = LightChoice.Choose(lights, View(), chosen);
		return chosen;
	}

	[Fact]
	public void OutOfReachDoesNotCount()
	{
		var side = MathF.Sqrt(0.5f);
		Assert.Equal([0, 2, 4], Choose(out var all,
			Point(0, 0, 0),
			Point(0, 0, 6.5f), // behind the camera
			Point(0, 0, 5.5f), // behind it, but it reaches past it
			Point(10 + 1.05f * side, 0, -5 + 1.05f * side), // just past the right side, and just reaching in
			Point(10 + 0.95f * side, 0, -5 + 0.95f * side),
			Point(0, 0, -1000),
			Point(0, 0, 0, range: 0),
			Point(0, 0, 0, layers: 2),
			Point(float.NaN, 0, 0)).Order());
		Assert.True(all);
	}

	[Fact]
	public void SpotThatTurnsItsBackDoesNotCount()
	{
		var spot = new SpotLight { Range = 10, OuterAngle = 0.3f, InnerAngle = 0.1f };
		ExtractedLight Turned(Vector3 target, float outer = 0.3f)
			=> ExtractedLight.From(spot with { OuterAngle = outer }, Transform.FromXYZ(0, 0, 6).LookingAt(target, Vector3.UnitY).ToMatrix(), new());
		Assert.Equal([0, 2], Choose(out _, Turned(Vector3.Zero), Turned(new(0, 0, 20)), Turned(new(20, 0, 6), 1.5f)));
	}

	[Fact]
	public void LightWithoutAnEndReachesAll()
	{
		var at = Transform.FromXYZ(0, 0, 6).LookingAt(Vector3.Zero, Vector3.UnitY).ToMatrix();
		Assert.Equal([0, 1], Choose(out _, ExtractedLight.From(new PointLight { Range = float.PositiveInfinity }, at, new()),
			ExtractedLight.From(new SpotLight { Range = float.PositiveInfinity }, at, new())));
	}

	[Fact]
	public void NearestWinAbove64()
	{
		// Farthest first.
		var lights = Enumerable.Range(0, 70).Select(i => Point(0, 0, -(70 - i))).ToArray();
		Assert.Equal(Enumerable.Range(6, 64).Reverse(), Choose(out var all, lights));
		Assert.False(all);
		Assert.Equal(64, Choose(out all, lights[..64]).Count);
		Assert.True(all);
	}

	[Fact]
	public void EqualDistancesKeepTheirOrder()
	{
		var lights = Enumerable.Range(0, 70).Select(i => Point(i % 2 == 0 ? 1 : -1, 0, 0)).ToArray();
		Assert.Equal(Enumerable.Range(0, 64), Choose(out _, lights));
		lights[69] = Point(0, 0, 0);
		Assert.Equal([69, .. Enumerable.Range(0, 63)], Choose(out _, lights));
	}
}

public class LightLimitTests : LitScene
{
	[GpuFact]
	public void WhichFourSunsShineDoesNotDependOnOtherComponents()
	{
		Wall(Color.White);
		DirectionalLight Sun(int i) => new() { Illuminance = 500, Color = i == 4 ? Color.Red : Color.White };
		var suns = Enumerable.Range(0, 5).Select(i => Light(Sun(i))).ToArray();
		_h.Frame();
		var four = Pixel();
		Assert.Equal(four.R, four.G);
		// Moves it, and then all but the last, into another table.
		foreach (var sun in suns[..4])
		{
			World.Entity(sun).Set(new NoFrustumCulling());
			_h.Frame();
			Assert.Equal(four, Pixel());
		}
		// One that casts shadows comes first, as in Bevy.
		World.Get<DirectionalLight>(suns[4]).ShadowMapsEnabled = true;
		_h.Frame();
		Assert.True(Pixel().R > Pixel().G, $"{Pixel()}");
		Assert.Single(_h.Errors);
	}

	[GpuFact]
	public void AllOf64Shine()
	{
		var material = Wall(new() { PerceptualRoughness = 0.8f });
		var values = Standard.TryGet(material, out var found) ? found : default;
		var lights = Enumerable.Range(0, 64).Select(i => (Light: new PointLight { Intensity = 300 + 40 * i, Color = i % 3 == 0 ? Color.Red : Color.White },
			At: At(i % 8 * 0.5f - 1.75f, i / 8 * 0.5f - 1.75f, 0.6f + 0.02f * i))).ToArray();
		foreach (var (light, at) in lights)
			Light(light, at);
		Frame();
		for (var i = 0; i < 64; i++)
		{
			var (x, y) = (i % 8 * 9, i / 8 * 9);
			ShowsLight(OfWall((n, v, p) => lights.Aggregate(Vector3.Zero, (sum, one) => sum + LightMath.Radiance(values, n, v, p, one.Light, one.At)), x, y), x, y);
		}
	}

	[GpuFact]
	public void MoreThan64IsReportedOnce()
	{
		Wall(Color.White);
		for (var i = 0; i < 64; i++)
			Light(new PointLight { Intensity = 300 }, At(0, 0, 1));
		Frame();
		Frame();
		var lit = Pixel();
		// The nearest to the camera, in place of one of the others.
		Light(new PointLight { Color = Color.Red, Intensity = 100_000 }, At(0, 0, 2));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal("lights", source);
		Assert.Contains("64", error.Message);
		Assert.Contains($"entity {_camera} ", error.Message);
		Assert.True(Pixel().R > lit.R + 20 && Pixel().G < lit.G, $"{lit}, then {Pixel()}");

		var other = SpawnCamera(LookingFrom(0, 0, 4), 1);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains($"entity {other} ", _h.Errors[1].Error.Message);
	}

	[GpuFact]
	public void MoreThanFourDirectionalIsReportedOnce()
	{
		Wall(Color.White);
		for (var i = 0; i < 4; i++)
			Light(new DirectionalLight { Illuminance = 500 });
		Frame();
		var material = (StandardMaterial)Color.White;
		ShowsLight(4 * OfWall((n, v, p) => LightMath.Radiance(material, n, v, p, new DirectionalLight { Illuminance = 500 }, new Transform())));
		var lit = Pixel();
		// Not on a layer of the camera: it is none too many.
		World.Entity(Light(new DirectionalLight { Illuminance = 500 })).Set(RenderLayers.Layer(1));
		Frame();
		Light(new DirectionalLight { Illuminance = 500 });
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal("lights", source);
		Assert.Contains("4 directional", error.Message);
		Assert.Contains($"entity {_camera} ", error.Message);
		Assert.Equal(lit, Pixel());

		var other = SpawnCamera(LookingFrom(0, 0, 4), 1);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains($"entity {other} ", _h.Errors[1].Error.Message);
	}
}
