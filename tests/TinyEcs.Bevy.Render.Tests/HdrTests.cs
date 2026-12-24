using System.Numerics;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>3D cameras with <see cref="Hdr"/>: light above white until the tone curve.</summary>
public sealed class HdrTests : LitScene
{
	private void SetHdr(bool isHdr)
	{
		if (isHdr)
			World.Entity(_camera).Set<Hdr>();
		else
			World.Entity(_camera).Unset<Hdr>();
	}

	private Tonemapping Curve
	{
		set => World.Get<Tonemapping>(_camera) = value;
	}

	private static Color Linear(float r, float g, float b)
	{
		static float Encoded(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;
		return Color.Srgb(Encoded(r), Encoded(g), Encoded(b));
	}

	private (int R, int G, int B, int A)[] All() => [.. Enumerable.Range(0, 64 * 64).Select(i => Pixel(i % 64, i / 64))];

	private static void AreAlike((int R, int G, int B, int A)[] expected, (int R, int G, int B, int A)[] actual, int tolerance)
	{
		for (var i = 0; i < expected.Length; i++)
		{
			var (e, a) = (expected[i], actual[i]);
			Assert.True(Math.Abs(e.R - a.R) <= tolerance && Math.Abs(e.G - a.G) <= tolerance && Math.Abs(e.B - a.B) <= tolerance && Math.Abs(e.A - a.A) <= tolerance,
				$"({i % 64}, {i / 64}): expected {e}, got {a}");
		}
	}

	[GpuTheory]
	[InlineData(false, Tonemapping.Reinhard, 0.8889f)] // each brought into the picture, then added
	[InlineData(true, Tonemapping.Reinhard, 0.6154f)]
	[InlineData(true, Tonemapping.None, 1)]
	[InlineData(true, (Tonemapping)99, 1)] // no curve
	public void LightAboveWhiteIsKept(bool isHdr, Tonemapping curve, float shown)
	{
		SetHdr(isHdr);
		Curve = curve;
		foreach (var z in new[] { 0, 1 })
			Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Unlit(Linear(0.8f, 0.8f, 0.8f)) with { AlphaMode = AlphaMode.Add }, At(0, 0, z));
		Frame();
		ShowsLinear(shown, shown, shown);
		Assert.Equal(Black, Pixel(2, 2));
	}

	[GpuTheory]
	[InlineData(Tonemapping.None)]
	[InlineData(Tonemapping.Reinhard)]
	[InlineData(Tonemapping.ReinhardLuminance)]
	[InlineData(Tonemapping.AcesFitted)]
	[InlineData(Tonemapping.TonyMcMapface)]
	public void CurveInTheLastPass(Tonemapping curve)
	{
		Curve = curve;
		var material = Standard.Add(new() { BaseColor = Color.Black });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material);
		foreach (var light in new[] { new Vector3(4), new(4, 1, 0.25f), new(0.1f, 0.2f, 0.3f), Vector3.Zero })
		{
			Standard.GetMut(material).Emissive = light;
			SetHdr(false);
			Frame();
			var without = All();
			SetHdr(true);
			Frame();
			ShowsAbout(LightMath.Tone(curve, light + new Vector3(1e-9f)));
			AreAlike(without, All(), 1);
		}
	}

	[GpuFact]
	public void ClearColourGoesThroughTheCurve()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Linear(0.5f, 0.5f, 0.5f));
		Curve = Tonemapping.Reinhard;
		Frame();
		ShowsLinear(0.5f, 0.5f, 0.5f);
		SetHdr(true);
		Frame();
		ShowsLinear(1 / 3f, 1 / 3f, 1 / 3f);
	}

	// A light so near to a metal so smooth is brighter than the format holds. As infinity it would end as black, or spread as no number.
	[GpuTheory]
	[InlineData(Msaa.Off)]
	[InlineData(Msaa.Sample4)]
	public void BrightLightStaysBright(Msaa msaa)
	{
		World.Entity(_camera).Set(msaa);
		SetHdr(true);
		Curve = Tonemapping.ReinhardLuminance;
		Ambient.Brightness = 300;
		var metal = new StandardMaterial { BaseColor = Color.White, Metallic = 1, PerceptualRoughness = 0 };
		Wall(metal);
		Frame();
		var without = All();

		// A metre from what the middle pixel shows, where that mirrors it.
		var light = new PointLight();
		var at = Transform.FromXYZ(0, 0, 0) with { Translation = OnWall(32, 32) + Vector3.Reflect(RayOf(32, 32), Vector3.UnitZ) };
		Assert.True(OfWall((n, v, p) => LightMath.Radiance(metal, n, v, p, light, at)).X > 65504);
		Light(light, at);
		Frame();
		var lit = All();
		for (var i = 0; i < lit.Length; i++)
			Assert.True(lit[i].R >= without[i].R && lit[i].G >= without[i].G && lit[i].B >= without[i].B && lit[i].R > 0, $"({i % 64}, {i / 64}): {without[i]} without the light, {lit[i]} with it");
		Assert.Equal(White, Pixel());
	}

	// Some GPUs keep what is too bright at 65504 by themselves. Infinity itself none does.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void InfiniteLightOfAMaterialIsBright(bool isHdr)
	{
		SetHdr(isHdr);
		Curve = Tonemapping.ReinhardLuminance;
		Wall(new() { BaseColor = Color.Black, Emissive = new(float.PositiveInfinity) });
		Frame();
		Assert.Equal(White, Pixel());
	}

	// The 8 bits of a camera without Hdr cut alpha off at 1 by themselves.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void AlphaAboveOneIsOne(bool isPremultiplied)
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f));
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Unlit(Color.Srgb(0.4f, 0, 0, 1.5f)) with { AlphaMode = isPremultiplied ? AlphaMode.Premultiplied : AlphaMode.Blend });
		Frame();
		var without = All();
		Assert.Equal((isPremultiplied ? 102 : 123, 0, 0, 255), Pixel());
		SetHdr(true);
		Frame();
		AreAlike(without, All(), 1);
	}

	internal struct Unlimited : IMaterial<Unlimited>
	{
		public const string Shader = """
			#import tinyecs::mesh3d
			@group(2) @binding(0) var<uniform> light: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return light;
			}
			""";

		public Vector4 Light;

		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Light);
	}

	[GpuFact]
	public void InfiniteLightInThePictureIsBright()
	{
		_h.App.AddPlugin(new MaterialPlugin<Unlimited> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::unlimited", Source = Unlimited.Shader }) });
		SetHdr(true);
		Curve = Tonemapping.ReinhardLuminance;
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), new Unlimited { Light = new(new Vector3(float.PositiveInfinity), 1) });
		Frame();
		Assert.Equal((White, Black), (Pixel(), Pixel(2, 2)));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void UserMaterialInHdr(bool isHdr)
	{
		_h.App.AddPlugin(new MaterialPlugin<LightTests.LitMaterial> { FragmentShader = _h.Shaders.Add(new() { ImportName = "test::lit", Source = LightTests.LitMaterial.Shader }) });
		SetHdr(isHdr);
		Curve = Tonemapping.AcesFitted;
		Ambient.Brightness = 300;
		Light(new PointLight { Intensity = 300_000 }, At(1, 1, 3));
		Light(new DirectionalLight { Illuminance = 2000 }, Towards(-1, 1, 1));
		var color = Color.Srgb(0.7f, 0.3f, 0.2f, 0.6f);
		var ball = Meshes.Add(Mesh.Sphere(1.5f));
		var standard = Spawn(ball, (StandardMaterial)color with { PerceptualRoughness = 0.4f, Metallic = 0.7f });
		Frame();
		var expected = All();
		Assert.True(expected.Distinct().Count() > 50);
		World.Delete(standard);
		Spawn(ball, new LightTests.LitMaterial { Color = color.ToLinear(), RoughnessAndMetallic = new(0.4f, 0.7f, 0, 0) });
		Frame();
		AreAlike(expected, All(), 2);
	}

	[GpuFact]
	public void HdrSwitchedWhilePlaying()
	{
		Curve = Tonemapping.Reinhard;
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Linear(0.5f, 0.5f, 0.5f));
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), Unlit(Linear(0.8f, 0.8f, 0.8f)));
		foreach (var isHdr in new[] { true, false, true })
		{
			SetHdr(isHdr);
			Frame();
			var background = isHdr ? 1 / 3f : 0.5f;
			ShowsLinear(0.8f / 1.8f, 0.8f / 1.8f, 0.8f / 1.8f);
			ShowsLinear(background, background, background, 2, 2);
		}
	}

	[GpuFact]
	public void HdrInAPartOfTheTarget()
	{
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Blue);
		var part = SpawnCamera(LookingFrom(0, 0, 5), 1, new() { X = 16, Y = 8, Width = 32, Height = 32 });
		World.Entity(part).Set<Hdr>();
		World.Get<Tonemapping>(part) = Tonemapping.Reinhard;
		World.Get<Camera>(part).ClearColor = ClearColorConfig.Custom(Color.White);
		Frame();
		var inside = (188, 188, 188, 255); // a linear half
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
			Assert.Equal((x, y, x is >= 16 and < 48 && y is >= 8 and < 40 ? inside : Blue), (x, y, Pixel(x, y)));
	}

	[GpuFact]
	public void UiOverHdr()
	{
		_h.App.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = new() { Image = _h.Target } });
		World.Entity().Set(UI.Node.Default with { Width = UI.Val.Px(40), Height = UI.Val.Px(24) }).Set(new UI.BackgroundColor(new UiColor(20, 200, 40, 120)))
			.Set(new UI.Text("Hdr")).Set(new UI.TextFont { Size = 14 }).Set(new UI.TextColor(UiColor.White));
		World.Get<Camera>(_camera).ClearColor = ClearColorConfig.Custom(Color.Red);
		Frame();
		Frame();
		var without = All();
		Assert.True(without.Distinct().Count() > 5);
		SetHdr(true);
		Frame();
		Assert.Equal(without, All());
	}
}

/// <summary>2D cameras with <see cref="Hdr"/>.</summary>
public sealed class Hdr2dTests : IDisposable
{
	private readonly RenderHarness _h = new(camera: false);

	public void Dispose() => _h.Dispose();

	private World World => _h.App.GetWorld();

	[GpuFact]
	public void SpritesLookTheSame()
	{
		var camera = _h.SpawnCamera(0, ClearColorConfig.Custom(Color.Srgb(0.2f, 0.3f, 0.4f)));
		var image = _h.Images.Add(Image.FromPixels(2, 2, [255, 0, 0, 255, 0, 255, 0, 200, 0, 0, 255, 100, 255, 255, 255, 255]));
		void Add(Sprite sprite, float x, float y, float z) => World.Entity().Set(Transform.FromXYZ(x, y, z)).Set(sprite);
		// One that is translucent at most at each place: the 8 bits of a camera without Hdr are rounded once more for each.
		Add(new() { Image = image, CustomSize = new(24, 24), AlphaMode = SpriteAlphaMode.Opaque }, -16, 16, 0);
		Add(new() { Image = image, CustomSize = new(24, 24) }, 16, 16, 1);
		Add(new() { Image = image, CustomSize = new(24, 24), Color = Color.Srgb(0.9f, 0.5f, 0.3f, 0.6f) }, 16, -16, 2);
		Add(Sprite.FromColor(Color.Srgb(0.1f, 0.8f, 0.5f, 0.3f), new(12, 24)), -22, 12, 3);
		World.Entity().Set(Transform.FromXYZ(-16, -18, 4)).Set(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Circle(9)) })
			.Set(new MeshMaterial2d<ColorMaterial> { Material = _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = Color.Srgb(0.9f, 0.7f, 0.1f, 0.5f), AlphaMode = AlphaMode2d.Blend }) });
		_h.Frame();
		var without = _h.Render.ReadImage(_h.Target);
		Assert.True(without.Chunk(4).Select(pixel => BitConverter.ToInt32(pixel)).Distinct().Count() > 20);

		World.Entity(camera).Set<Hdr>();
		_h.Frame();
		var with = _h.Render.ReadImage(_h.Target);
		Assert.Empty(_h.Errors);
		for (var i = 0; i < with.Length; i++)
			Assert.True(Math.Abs(with[i] - without[i]) <= 1, $"({i / 4 % 64}, {i / 256}), channel {i % 4}: expected {without[i]}, got {with[i]}");
	}

	// As in AlphaAboveOneIsOne.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void AlphaAboveOneIsOne(bool isMesh)
	{
		var camera = _h.SpawnCamera(0, ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f)));
		var color = Color.Srgb(0.4f, 0, 0, 1.5f);
		if (isMesh)
			World.Entity().Set(new Transform()).Set(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(32, 32)) })
				.Set(new MeshMaterial2d<ColorMaterial> { Material = _h.App.GetResource<Assets<ColorMaterial>>().Add(new() { Color = color, AlphaMode = AlphaMode2d.Blend }) });
		else
			World.Entity().Set(new Transform()).Set(Sprite.FromColor(color, new(32, 32)));
		_h.Frame();
		var without = (_h.Pixel(32, 32), _h.Pixel(4, 4));
		Assert.Equal(((isMesh ? 102 : 123, 0, 0, 255), (128, 128, 128, 255)), without);
		World.Entity(camera).Set<Hdr>();
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Equal(without, (_h.Pixel(32, 32), _h.Pixel(4, 4)));
	}

	[GpuTheory]
	[InlineData(Tonemapping.None, 0.5f)]
	[InlineData(Tonemapping.Reinhard, 1 / 3f)] // the curve of a half
	public void HdrOverAnotherCamera(Tonemapping curve, float red)
	{
		_h.SpawnCamera(0, ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f)));
		var upper = _h.SpawnCamera(1, ClearColorConfig.None);
		World.Entity(upper).Set<Hdr>().Set(curve).Set(RenderLayers.Layer(1));
		World.Entity().Set(new Transform()).Set(Sprite.FromColor(Color.Srgb(1, 0, 0, 0.5f), new(32, 32))).Set(RenderLayers.Layer(1));
		_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Equal((128, 128, 128, 255), _h.Pixel(4, 4));

		var grey = Color.Srgb(0.5f, 0.5f, 0.5f).ToLinear().X / 2;
		var (r, g, b, a) = _h.Pixel(32, 32);
		var shown = Color.Srgb(r / 255f, g / 255f, b / 255f).ToLinear();
		Assert.True(Vector3.Distance(shown.AsVector3(), new(red + grey, grey, grey)) < 0.006f && a == 255, $"got {(r, g, b, a)}");
	}
}
