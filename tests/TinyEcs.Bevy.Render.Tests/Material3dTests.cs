using System.Numerics;
using TinyEcs.Bevy.Pbr;

namespace TinyEcs.Bevy.Render.Tests;

public class Material3dTests : Scene3d
{
	/// <summary>An image times a colour, moved along Y by its vertex shader.</summary>
	private struct TestMaterial : IMaterial<TestMaterial>
	{
		public Vector4 Tint;
		public Handle<Image> Image;
		public float Up;
		public bool Throws;

		public AlphaMode AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			if (Throws)
				throw new InvalidOperationException("no luck");
			builder.Uniform(0, Tint);
			builder.Texture(1, Image);
			builder.Sampler(2, Image);
			builder.Uniform(3, Up);
		}
	}

	private const string TestFragment = """
		#import tinyecs::mesh3d
		@group(2) @binding(0) var<uniform> tint: vec4f;
		@group(2) @binding(1) var image: texture_2d<f32>;
		@group(2) @binding(2) var image_sampler: sampler;
		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			return apply_alpha_mode(tint * textureSample(image, image_sampler, in.uv));
		}
		""";

	private const string TestVertex = """
		#import tinyecs::mesh3d
		@group(2) @binding(3) var<uniform> up: f32;
		@vertex fn vertex(in: VertexInput) -> VertexOutput {
			var moved = in;
			moved.position.y += up;
			return mesh3d_vertex(moved);
		}
		""";

	private Handle<Shader> UseTestMaterial(string fragment = TestFragment, string? vertex = null)
	{
		var shader = _h.Shaders.Add(new() { ImportName = "test::fragment", Source = fragment });
		_h.App.AddPlugin(new MaterialPlugin<TestMaterial>
		{
			FragmentShader = shader,
			VertexShader = vertex is null ? default : _h.Shaders.Add(new() { ImportName = "test::vertex", Source = vertex }),
		});
		return shader;
	}

	private Handle<Image> OnePixel(byte r, byte g, byte b, byte a = 255) => Picture(1, 1, r, g, b, a);

	private ulong Quad(StandardMaterial material, float z = 0, float size = 2) => Spawn(Meshes.Add(Mesh.Rectangle(size, size)), material, Transform.FromXYZ(0, 0, z));

	private static StandardMaterial Half(Color color) => Unlit(color with { A = 0.5f }) with { AlphaMode = AlphaMode.Blend };

	// Red, green / blue, white; (0, 0) of the UVs is the top left.
	private Handle<Image> FourColours() => Picture(2, 2, 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255);

	[GpuFact]
	public void Defaults()
	{
		var material = new StandardMaterial();
		Assert.Equal((Color.White, default, 0.5f, 0f, default), (material.BaseColor, material.BaseColorTexture, material.PerceptualRoughness, material.Metallic, material.MetallicRoughnessTexture));
		Assert.Equal((0.5f, Color.White), (material.Reflectance, material.SpecularTint));
		Assert.Equal((Vector3.Zero, default, 0f), (material.Emissive, material.EmissiveTexture, material.EmissiveExposureWeight));
		Assert.Equal((default, false, default), (material.NormalMapTexture, material.FlipNormalMapY, material.OcclusionTexture));
		Assert.Equal((false, CullMode.Back, false, AlphaMode.Opaque, 0f), (material.DoubleSided, material.CullMode, material.Unlit, material.AlphaMode, material.DepthBias));
		Assert.Equal(Matrix3x2.Identity, material.UvTransform);
	}

	[GpuFact]
	public void ConversionFromColor()
	{
		StandardMaterial half = Color.Srgb(1, 0, 0, 0.5f), full = Color.Green;
		Assert.Equal((Color.Srgb(1, 0, 0, 0.5f), AlphaMode.Blend), (half.BaseColor, half.AlphaMode));
		Assert.Equal((Color.Green, AlphaMode.Opaque, 0.5f), (full.BaseColor, full.AlphaMode, full.PerceptualRoughness));

		var image = new Handle<Image>(3, 1);
		StandardMaterial textured = image;
		Assert.Equal((image, Color.White, AlphaMode.Opaque), (textured.BaseColorTexture, textured.BaseColor, textured.AlphaMode));
	}

	[GpuFact]
	public void BaseColorTextureAndUvTransform()
	{
		var image = FourColours();
		_h.Images.GetMut(image).AddressMode = ImageAddressMode.Repeat;
		var material = Standard.Add(Unlit(Color.White) with { BaseColorTexture = image });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material);
		(int, int, int, int)[] colours = [Red, Green, Blue, White];
		foreach (var uv in new[] { Matrix3x2.Identity, Matrix3x2.CreateTranslation(0.5f, 0), Matrix3x2.CreateRotation(MathF.PI / 2), Matrix3x2.CreateScale(1, -1) * Matrix3x2.CreateRotation(MathF.PI / 2) * Matrix3x2.CreateTranslation(0.5f, 0) })
		{
			Standard.GetMut(material).UvTransform = uv;
			Frame();
			for (var corner = 0; corner < 4; corner++)
			{
				var (x, y) = (corner % 2, corner / 2);
				var at = Vector2.Transform(new(x / 2f + 0.25f, y / 2f + 0.25f), uv);
				var (u, v) = ((int)MathF.Floor(at.X * 2) & 1, (int)MathF.Floor(at.Y * 2) & 1);
				Assert.Equal((uv, corner, colours[v * 2 + u]), (uv, corner, Pixel(24 + x * 16, 24 + y * 16)));
			}
		}

		Standard.GetMut(material).UvTransform = Matrix3x2.Identity;
		Standard.GetMut(material).BaseColor = Color.Red;
		Frame();
		Assert.Equal((Red, Black, Black, Red), (Pixel(24, 24), Pixel(40, 24), Pixel(24, 40), Pixel(40, 40)));
	}

	[GpuFact]
	public void VertexColoursMultiply()
	{
		var mesh = Mesh.Cuboid();
		mesh.Colors = Enumerable.Repeat(new Vector4(1, 1, 0, 1), mesh.Positions.Length).ToArray();
		Spawn(Meshes.Add(mesh), Unlit(Color.Srgb(0, 1, 1)));
		Frame();
		Assert.Equal(Green, Pixel());
	}

	[GpuFact]
	public void OpaqueIgnoresAlpha()
	{
		Quad(Unlit(Color.Srgb(1, 0, 0, 0.2f)));
		Frame();
		Assert.Equal(Red, Pixel());
	}

	[GpuFact]
	public void MaskCuts()
	{
		var holes = Picture(2, 1, 0, 255, 0, 255, 0, 255, 0, 100);
		var material = Standard.Add(Unlit(Color.White) with { BaseColorTexture = holes, AlphaMode = AlphaMode.Mask(0.5f) });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material);
		Quad(Unlit(Color.Red), -0.5f, 4);
		Frame();
		Assert.Equal((Green, Red), (Pixel(24, 32), Pixel(40, 32)));
		Standard.GetMut(material).AlphaMode = AlphaMode.Mask(0.3f);
		Frame();
		Assert.Equal((Green, Green), (Pixel(24, 32), Pixel(40, 32)));
	}

	[GpuFact]
	public void BlendMixes()
	{
		Quad(Half(Color.White));
		Quad(Unlit(Color.Red), -1, 4);
		Frame();
		ShowsLinear(1, 0.5f, 0.5f);
		Assert.Equal((1, 1), (Phases[0].Opaque.Count, Phases[0].Transparent.Count));
	}

	[GpuFact]
	public void PremultipliedAndAdd()
	{
		var color = Color.Srgb(0.2f, 0.5f, 0.7f, 0.25f);
		var (behind, front) = (Color.Srgb(0.6f, 0.3f, 0.1f).ToLinear(), color.ToLinear());
		var material = Standard.Add(Unlit(color) with { AlphaMode = AlphaMode.Premultiplied });
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), material);
		Quad(Unlit(Color.Srgb(0.6f, 0.3f, 0.1f)), -1, 4);
		Frame();
		var mixed = front + behind * (1 - front.W);
		ShowsLinear(mixed.X, mixed.Y, mixed.Z);

		Standard.GetMut(material).AlphaMode = AlphaMode.Add;
		Frame();
		mixed = front * front.W + behind;
		ShowsLinear(mixed.X, mixed.Y, mixed.Z);
	}

	// Two boxes side by side across the diagonal, seen along Z and along X at once: each camera has another one behind.
	[GpuFact]
	public void TransparentSortsByViewDepth()
	{
		World.Get<Camera>(_camera).Viewport = new() { Width = 32, Height = 64 };
		SpawnCamera(LookingFrom(5, 0, 0), 1, new() { X = 32, Width = 32, Height = 64 });
		var box = Meshes.Add(Mesh.Cuboid(2, 2, 2));
		var red = Standard.Add(Half(Color.Red));
		Spawn(box, red, Transform.FromXYZ(0.4f, 0, -0.4f));
		Spawn(box, Half(Color.Blue), Transform.FromXYZ(-0.4f, 0, 0.4f));
		Frame();
		ShowsLinear(0.25f, 0, 0.5f, 16);
		ShowsLinear(0.5f, 0, 0.25f, 48);

		Standard.GetMut(red).DepthBias = 10;
		Frame();
		ShowsLinear(0.5f, 0, 0.25f, 16);
		Standard.GetMut(red).DepthBias = -10;
		Frame();
		ShowsLinear(0.25f, 0, 0.5f, 48);
	}

	// By the middle of what is drawn, not by where its origin is.
	[GpuFact]
	public void TransparentSortsByTheMiddleOfTheMesh()
	{
		var mesh = Mesh.Rectangle(2, 2);
		foreach (ref var position in mesh.Positions.AsSpan())
			position.Z -= 3;
		Spawn(Meshes.Add(mesh), Half(Color.Red), Transform.FromXYZ(0, 0, 2));
		Quad(Half(Color.Blue));
		Frame();
		ShowsLinear(0.25f, 0, 0.5f);
	}

	[GpuTheory]
	[InlineData(true)]
	[InlineData(false)]
	public void DepthBiasSettlesEqualDepth(bool biasedFirst)
	{
		var quad = Meshes.Add(Mesh.Rectangle(2, 2));
		var turned = Transform.FromXYZ(0, 0, 0) with { Rotation = Quaternion.CreateFromYawPitchRoll(0.5f, 0.3f, 0) };
		if (biasedFirst)
			Spawn(quad, Unlit(Color.Green) with { DepthBias = 1 }, turned);
		Spawn(quad, Unlit(Color.Red), turned);
		if (!biasedFirst)
			Spawn(quad, Unlit(Color.Green) with { DepthBias = 1.9f }, turned);
		Frame();
		for (var i = 24; i < 40; i++)
			Assert.Equal((Green, Green), (Pixel(i, 32), Pixel(32, i)));
	}

	[GpuFact]
	public void NoTextureIsWhite()
	{
		Cube(new StandardMaterial { Unlit = true });
		Frame();
		Assert.Equal(White, Pixel());
	}

	[GpuFact]
	public void MissingTextureSkipsUntilItIsThere()
	{
		var image = OnePixel(255, 0, 0);
		var later = image with { Index = image.Index + 1 };
		Cube(Unlit(Color.White) with { BaseColorTexture = later });
		Frame();
		Assert.Equal(Black, Pixel());
		Assert.Equal(later, OnePixel(0, 255, 0));
		Frame();
		Assert.Equal(Green, Pixel());
	}

	[GpuFact]
	public void RemovedTextureMeshAndMaterialDrawNothing()
	{
		var image = OnePixel(255, 0, 0);
		var (cube, material) = (Meshes.Add(Mesh.Cuboid()), Standard.Add(Unlit(Color.White) with { BaseColorTexture = image }));
		var entity = Spawn(cube, material);
		Spawn(default, material);
		Spawn(cube, default(Handle<StandardMaterial>));
		Frame();
		Assert.Equal(Red, Pixel());

		_h.Images.Remove(image);
		Frame();
		Assert.Equal(Black, Pixel());
		// What takes its place is not it.
		Assert.Equal(image.Index, OnePixel(0, 0, 255).Index);
		Frame();
		Assert.Equal(Black, Pixel());
		Standard.GetMut(material).BaseColorTexture = default;
		Frame();
		Assert.Equal(White, Pixel());

		Meshes.Remove(cube);
		Frame();
		Assert.Equal(Black, Pixel());
		World.Get<Mesh3d>(entity).Mesh = Meshes.Add(Mesh.Cuboid());
		Frame();
		Assert.Equal(White, Pixel());

		Standard.Remove(material);
		Frame();
		Assert.Equal(Black, Pixel());
		Assert.Equal(material.Index, Standard.Add(Unlit(Color.Red)).Index);
		Frame();
		Assert.Equal(Black, Pixel());
	}

	[GpuFact]
	public void CustomMaterialUniformTextureAndVertexShader()
	{
		UseTestMaterial(vertex: TestVertex);
		var image = Picture(2, 1, 255, 0, 0, 255, 255, 255, 255, 255);
		Spawn(Meshes.Add(Mesh.Rectangle(1, 1)), new TestMaterial { Tint = new(1, 1, 0, 1), Image = image, Up = 1 });
		Frame();
		// Moved up by 15 pixels.
		Assert.Equal((Red, (255, 255, 0, 255)), (Pixel(28, 17), Pixel(35, 17)));
		Assert.Equal((Black, Black), (Pixel(28, 32), Pixel(35, 7)));

		// Its back does not show, as it does not say otherwise.
		World.Get<Transform>(_camera) = LookingFrom(0, 0, -5);
		Frame();
		Assert.Equal((Black, Black), (Pixel(28, 17), Pixel(35, 17)));
	}

	[GpuFact]
	public void BrokenShaderIsNamedOnceAndSkipsOnlyItsMaterial()
	{
		var shader = UseTestMaterial(TestFragment.Replace("apply_alpha_mode", "oops"));
		Quad(Unlit(Color.Red), -1);
		Spawn(Meshes.Add(Mesh.Cuboid()), new TestMaterial { Tint = Vector4.One, Image = OnePixel(0, 255, 0) });
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(Red, Pixel());
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains("test::fragment", _h.Errors[0].Source);
		Assert.Contains("oops", _h.Errors[0].Error.Message);
		Assert.Equal(nameof(TestMaterial), _h.Errors[1].Source);

		_h.Shaders.GetMut(shader).Source = TestFragment;
		_h.Frame();
		Assert.Equal(Green, Pixel());
		Assert.Equal(2, _h.Errors.Count);
	}

	[GpuFact]
	public void ThrowingMaterialIsNamedOnceAndSkipped()
	{
		UseTestMaterial();
		Quad(Unlit(Color.Red), -1);
		Spawn(Meshes.Add(Mesh.Cuboid()), new TestMaterial { Throws = true });
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal((nameof(TestMaterial), "no luck"), (source, error.Message));
		Assert.Equal(Red, Pixel());
	}

	[GpuFact]
	public void MaterialWithoutAShaderIsReportedOnceAndDrawsNothing()
	{
		_h.App.AddPlugin(new MaterialPlugin<TestMaterial>());
		Spawn(Meshes.Add(Mesh.Cuboid()), new TestMaterial());
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(Black, Pixel());
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(nameof(TestMaterial), source);
		Assert.Contains("FragmentShader", error.Message);
	}

	[Fact]
	public void PluginsBeforeTheRendererSayWhatToAddFirst()
	{
		foreach (var plugin in new IPlugin[] { new PbrPlugin(), new MaterialPlugin<TestMaterial>(), new Material2dPlugin<DocExamples.StripeMaterial>() })
			Assert.Contains("Add WgpuPlugin", Assert.Throws<InvalidOperationException>(() => new App().AddPlugin(plugin)).Message);
	}

	[Fact]
	public void LoaderWithoutPbrPluginNamesWhatIsMissing()
	{
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new RenderPlugin { Device = new BlankDevice() });
		var error = Assert.Throws<InvalidOperationException>(() =>
		{
			app.AddSystem((Bevy.Gltf.GltfLoader _) => { }).InStage(Stage.Update).Build();
			app.Update();
		});
		Assert.Contains("Assets<StandardMaterial>", error.Message);
		Assert.Contains("plugin", error.Message);
		app.GetResource<RenderApp>().Dispose();
	}

	[GpuFact]
	public void MaterialPluginWithoutPbrPluginThrows()
	{
		using var flat = new RenderHarness();
		Assert.Contains(nameof(PbrPlugin), Assert.Throws<InvalidOperationException>(() => flat.App.AddPlugin(new MaterialPlugin<TestMaterial>())).Message);
	}
}
