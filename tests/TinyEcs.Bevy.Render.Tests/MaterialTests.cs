using System.Numerics;
using WebGPU;
using static WebGPU.WebGPU;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>Meshes and their materials on the GPU. The target is 64x64 with its centre at the origin; 1 unit is 1 pixel.</summary>
public class MaterialTests : IDisposable
{
	/// <summary>Its shader returns its uniform. <see cref="Second"/> gives it another shape, <see cref="Twice"/> one that the GPU refuses.</summary>
	private struct TestMaterial : IMaterial2d<TestMaterial>
	{
		public Vector4 Value;
		public bool Second, Twice, Throws;

		public AlphaMode2d AlphaMode { readonly get; set; }

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			if (Throws)
				throw new InvalidOperationException("no luck");
			builder.Uniform(0, Value);
			if (Second)
				builder.Uniform(1, Value);
			if (Twice)
				builder.Uniform(0, Value);
		}
	}

	private struct ImageMaterial : IMaterial2d<ImageMaterial>
	{
		public static int Binds;
		public Vector4 Tint;
		public Handle<Image> Image;

		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Blend;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			Binds++;
			builder.Texture(3, Image);
			builder.Sampler(5, Image);
			builder.Uniform(7, Tint);
		}
	}

	private const string TestFragment = """
		#import tinyecs::mesh2d
		@group(2) @binding(0) var<uniform> value: vec4f;
		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return apply_alpha_mode(value); }
		""";

	private const string ImageFragment = """
		#import tinyecs::mesh2d
		@group(2) @binding(3) var image: texture_2d<f32>;
		@group(2) @binding(5) var image_sampler: sampler;
		@group(2) @binding(7) var<uniform> tint: vec4f;
		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			return apply_alpha_mode(tint * textureSample(image, image_sampler, in.uv));
		}
		""";

	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), White = (255, 255, 255, 255),
		Red = (255, 0, 0, 255), Green = (0, 255, 0, 255), Blue = (0, 0, 255, 255);

	private static readonly Vector4 LinearRed = new(1, 0, 0, 1), LinearGreen = new(0, 1, 0, 1), LinearBlue = new(0, 0, 1, 1);

	private readonly RenderHarness _h = new();

	public void Dispose() => _h.Dispose();

	private Assets<Mesh> Meshes => _h.App.GetResource<Assets<Mesh>>();
	private Assets<T> Materials<T>() where T : struct => _h.App.GetResource<Assets<T>>();
	private int Batches => _h.Render.App.GetResource<RenderPhases>().Batches;

	private Handle<Shader> UseTestMaterial(string fragment = TestFragment, string? vertex = null)
	{
		var shader = _h.Shaders.Add(new() { ImportName = "test::fragment", Source = fragment });
		_h.App.AddPlugin(new Material2dPlugin<TestMaterial>
		{
			FragmentShader = shader,
			VertexShader = vertex is null ? default : _h.Shaders.Add(new() { ImportName = "test::vertex", Source = vertex }),
		});
		return shader;
	}

	private ulong Spawn<T>(Handle<Mesh> mesh, Handle<T> material, Transform transform) where T : struct, IMaterial2d<T>
		=> _h.App.GetWorld().Entity().Set(transform).Set(new Mesh2d { Mesh = mesh }).Set(new MeshMaterial2d<T> { Material = material }).ID;

	private ulong Spawn<T>(Handle<Mesh> mesh, T material, float x = 0, float y = 0, float z = 0) where T : struct, IMaterial2d<T>
		=> Spawn(mesh, Materials<T>().Add(material), Transform.FromXYZ(x, y, z));

	private Handle<Mesh> Square(float size = 16) => Meshes.Add(Mesh.Rectangle(size, size));

	private Handle<Image> Add(int width, int height, params byte[] pixels)
	{
		var image = Image.FromPixels(width, height, pixels);
		image.Filter = ImageFilter.Nearest;
		return _h.Images.Add(image);
	}

	private void Frame()
	{
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	private void IsFilled(int left, int top, int right, int bottom, (int, int, int, int) color)
	{
		for (var y = 0; y < 64; y++)
		for (var x = 0; x < 64; x++)
			Assert.Equal((x, y, x >= left && x < right && y >= top && y < bottom ? color : Black), (x, y, _h.Pixel(x, y)));
	}

	private void IsEmpty() => IsFilled(0, 0, 0, 0, Black);

	[GpuFact]
	public void CircleCoversItsCentreNotItsCorner()
	{
		Spawn(Meshes.Add(Mesh.Circle(20)), new ColorMaterial { Color = Color.Red });
		Frame();
		Assert.Equal((Red, Red, Red), (_h.Pixel(32, 32), _h.Pixel(14, 32), _h.Pixel(32, 49)));
		Assert.Equal((Black, Black), (_h.Pixel(14, 14), _h.Pixel(49, 49)));
	}

	[GpuFact]
	public void RotationAndScaleApply()
	{
		var bar = Meshes.Add(Mesh.Rectangle(10, 2));
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		var entity = Spawn(bar, red, Transform.FromXY(8, 0) with { Scale = new(4, 4, 1) });
		Frame();
		IsFilled(20, 28, 60, 36, Red);

		// Scaled along its own axes, then turned: it stands up.
		_h.Get<Transform>(entity).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
		Frame();
		IsFilled(36, 12, 44, 52, Red);
	}

	[GpuFact]
	public void NegativeScaleMirrors()
	{
		var mesh = Meshes.Add(Mesh.Triangle(new(0, 0), new(20, 0), new(0, 20)));
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		var entity = Spawn(mesh, red, new Transform());
		Frame();
		Assert.Equal((Red, Black), (_h.Pixel(36, 27), _h.Pixel(27, 27)));
		_h.Get<Transform>(entity).Scale = new(-1, 1, 1);
		Frame();
		Assert.Equal((Black, Red), (_h.Pixel(36, 27), _h.Pixel(27, 27)));
	}

	[GpuFact]
	public void VertexColoursMultiply()
	{
		var mesh = Mesh.Rectangle(16, 16);
		mesh.Colors = [new(1, 1, 0, 1), new(1, 1, 0, 1), new(1, 1, 0, 1), new(1, 1, 0, 1)];
		Spawn(Meshes.Add(mesh), new ColorMaterial { Color = Color.Srgb(0, 1, 1) });
		Frame();
		IsFilled(24, 24, 40, 40, Green);
	}

	[GpuFact]
	public void MeshWithoutIndicesDraws()
	{
		var mesh = new Mesh { Positions = [new(-8, -8, 0), new(8, -8, 0), new(8, 8, 0), new(-8, -8, 0), new(8, 8, 0), new(-8, 8, 0)] };
		Spawn(Meshes.Add(mesh), new ColorMaterial { Color = Color.Red });
		Frame();
		IsFilled(24, 24, 40, 40, Red);
	}

	[GpuFact]
	public void ColorMaterialTexture()
	{
		// Red, green / blue, white; (0, 0) of the UVs is the top left.
		var image = Add(2, 2, 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255);
		var material = Materials<ColorMaterial>().Add(new() { Texture = image });
		Spawn(Square(), material, new Transform());
		Frame();
		Assert.Equal((Red, Green, Blue, White), (_h.Pixel(28, 28), _h.Pixel(35, 28), _h.Pixel(28, 35), _h.Pixel(35, 35)));

		Materials<ColorMaterial>().GetMut(material).Color = Color.Red;
		Frame();
		Assert.Equal((Red, Black, Black, Red), (_h.Pixel(28, 28), _h.Pixel(35, 28), _h.Pixel(28, 35), _h.Pixel(35, 35)));
		Materials<ColorMaterial>().GetMut(material).Texture = null;
		Frame();
		IsFilled(24, 24, 40, 40, Red);
	}

	[GpuFact]
	public void ColorMaterialIsWhiteAndOpaqueByDefault()
	{
		Spawn(Square(), new ColorMaterial());
		Frame();
		IsFilled(24, 24, 40, 40, White);
	}

	[GpuFact]
	public void BlendMeshSortsWithSprites()
	{
		// Half blue over red, and half green over that: the order shows in the colour.
		_h.Spawn(Sprite.FromColor(Color.Srgb(0, 1, 0, 0.5f), new(16, 16)), Transform.FromXYZ(0, 0, 2));
		var mesh = Spawn(Square(), new ColorMaterial { Color = Color.Srgb(0, 0, 1, 0.5f), AlphaMode = AlphaMode2d.Blend }, z: 1);
		_h.Spawn(Sprite.FromColor(Color.Red, new(16, 16)), Transform.FromXYZ(0, 0, 0));
		Frame();
		var (r, g, b, a) = _h.Pixel(32, 32);
		Assert.InRange(r, 135, 139); // a quarter, in linear space
		Assert.InRange(g, 186, 190); // a half
		Assert.InRange(b, 135, 139);
		Assert.Equal(255, a);

		_h.Get<Transform>(mesh).Translation.Z = 3;
		Frame();
		(r, g, b, _) = _h.Pixel(32, 32);
		Assert.InRange(r, 135, 139);
		Assert.InRange(g, 135, 139);
		Assert.InRange(b, 186, 190);

		_h.Get<Transform>(mesh).Translation.Z = -1;
		Frame();
		Assert.Equal(0, _h.Pixel(32, 32).B);
	}

	// Each kind has a drawer of its own, but Z alone decides.
	[GpuFact]
	public void BlendMaterialsOfTwoTypesSortWithASpriteBetween()
	{
		UseTestMaterial();
		var square = Square();
		var blue = Spawn(square, new ColorMaterial { Color = Color.Srgb(0, 0, 1, 0.5f), AlphaMode = AlphaMode2d.Blend }, z: 2);
		var red = Spawn(square, new TestMaterial { Value = new(1, 0, 0, 0.5f), AlphaMode = AlphaMode2d.Blend });
		_h.Spawn(Sprite.FromColor(Color.Srgb(0, 1, 0, 0.5f), new(16, 16)), Transform.FromXYZ(0, 0, 1));

		// In linear space the front one is a half, the next a quarter, the last an eighth.
		Frame();
		var (r, g, b, _) = _h.Pixel(32, 32);
		Assert.InRange(r, 97, 101);
		Assert.InRange(g, 135, 139);
		Assert.InRange(b, 186, 190);

		(_h.Get<Transform>(blue).Translation.Z, _h.Get<Transform>(red).Translation.Z) = (0, 2);
		Frame();
		(r, g, b, _) = _h.Pixel(32, 32);
		Assert.InRange(r, 186, 190);
		Assert.InRange(g, 135, 139);
		Assert.InRange(b, 97, 101);
	}

	[GpuFact]
	public void OpaqueWritesDepth()
	{
		var square = Square();
		Spawn(square, new ColorMaterial { Color = Color.Red }, z: 5);
		Spawn(square, new ColorMaterial { Color = Color.Green });
		var sprite = _h.Spawn(Sprite.FromColor(Color.Blue, new(16, 16)), Transform.FromXYZ(0, 0, 3));
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		_h.Get<Transform>(sprite).Translation.Z = 6;
		Frame();
		IsFilled(24, 24, 40, 40, Blue);
	}

	[GpuFact]
	public void CustomMaterialUniform()
	{
		UseTestMaterial();
		Spawn(Square(), new TestMaterial { Value = LinearGreen });
		Frame();
		IsFilled(24, 24, 40, 40, Green);
	}

	[GpuFact]
	public void CustomMaterialTexture()
	{
		_h.App.AddPlugin(new Material2dPlugin<ImageMaterial> { FragmentShader = _h.Shaders.Add(new() { Source = ImageFragment }) });
		Spawn(Square(), new ImageMaterial { Tint = Vector4.One, Image = Add(2, 1, 255, 0, 0, 255, 0, 0, 255, 255) });
		Frame();
		Assert.Equal((Red, Blue), (_h.Pixel(28, 32), _h.Pixel(35, 32)));
	}

	[GpuFact]
	public void BindIsCalledOnlyOnAChange()
	{
		_h.App.AddPlugin(new Material2dPlugin<ImageMaterial> { FragmentShader = _h.Shaders.Add(new() { Source = ImageFragment }) });
		var image = Add(1, 1, 255, 0, 0, 255);
		var material = Materials<ImageMaterial>().Add(new() { Tint = Vector4.One, Image = image });
		Spawn(Square(), material, new Transform());
		ImageMaterial.Binds = 0;

		int BindsOfFrames()
		{
			var before = ImageMaterial.Binds;
			for (var i = 0; i < 4; i++)
				Frame();
			return ImageMaterial.Binds - before;
		}

		Assert.Equal(1, BindsOfFrames());
		Assert.Equal(0, BindsOfFrames());
		Materials<ImageMaterial>().GetMut(material).Tint.X = 0.5f;
		Assert.Equal(1, BindsOfFrames());
		_h.Images.GetMut(image);
		Assert.Equal(1, BindsOfFrames());
		_h.Images.Remove(image);
		Assert.Equal(1, BindsOfFrames());
	}

	[GpuFact]
	public void CustomVertexShader()
	{
		UseTestMaterial("""
			#import tinyecs::mesh2d
			@group(2) @binding(0) var<uniform> value: vec4f;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return select(vec4f(1, 0, 0, 1), value, in.world_position.x >= 0) * in.color;
			}
			""", """
			#import tinyecs::mesh2d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var moved = in;
				moved.position.y += 10;
				return mesh2d_vertex(moved);
			}
			""");
		Spawn(Square(), new TestMaterial { Value = LinearGreen });
		Frame();
		Assert.Equal((Red, Green), (_h.Pixel(28, 16), _h.Pixel(36, 16)));
		Assert.Equal((Black, Red), (_h.Pixel(28, 31), _h.Pixel(28, 29)));
	}

	[GpuFact]
	public void TwoMaterialsDoNotMix()
	{
		UseTestMaterial();
		var square = Square();
		Spawn(square, new TestMaterial { Value = LinearRed }, -20);
		Spawn(square, new TestMaterial { Value = LinearGreen });
		Spawn(square, new ColorMaterial { Color = Color.Blue }, 20);
		Frame();
		Assert.Equal((Red, Green, Blue), (_h.Pixel(12, 32), _h.Pixel(32, 32), _h.Pixel(52, 32)));
		Assert.Equal(3, Batches);
	}

	[GpuFact]
	public void ChangedMaterialUpdates()
	{
		UseTestMaterial();
		var materials = Materials<TestMaterial>();
		var (first, second) = (materials.Add(new() { Value = LinearRed }), materials.Add(new() { Value = LinearRed }));
		var square = Square();
		Spawn(square, first, Transform.FromXY(-16, 0));
		Spawn(square, second, Transform.FromXY(16, 0));
		Frame();
		Assert.Equal((Red, Red), (_h.Pixel(16, 32), _h.Pixel(48, 32)));
		materials.GetMut(second).Value = LinearBlue;
		Frame();
		Assert.Equal((Red, Blue), (_h.Pixel(16, 32), _h.Pixel(48, 32)));

		// Into another phase.
		materials.GetMut(first).AlphaMode = AlphaMode2d.Blend;
		materials.GetMut(first).Value.W = 0;
		Frame();
		Assert.Equal((Black, Blue), (_h.Pixel(16, 32), _h.Pixel(48, 32)));
	}

	[GpuFact]
	public void AlphaModesApply()
	{
		UseTestMaterial();
		var material = Materials<TestMaterial>().Add(new() { Value = new(1, 1, 1, 0.5f) });
		Spawn(Square(), material, new Transform());
		Frame();
		IsFilled(24, 24, 40, 40, White);

		Materials<TestMaterial>().GetMut(material).AlphaMode = AlphaMode2d.Blend;
		Frame();
		Assert.InRange(_h.Pixel(32, 32).R, 186, 190);

		// Outside 0..1, all or nothing is left.
		foreach (var (threshold, color) in new[] { (0.6f, Black), (0.4f, White), (-3f, White), (7f, Black), (float.PositiveInfinity, Black), (float.NegativeInfinity, White) })
		{
			Materials<TestMaterial>().GetMut(material).AlphaMode = AlphaMode2d.Mask(threshold);
			Frame();
			Assert.Equal((threshold, color), (threshold, _h.Pixel(32, 32)));
		}
		Materials<TestMaterial>().GetMut(material).AlphaMode = AlphaMode2d.Mask(float.NaN);
		Frame();
	}

	// As in Bevy, a shader that blends returns its colour as it is, not premultiplied. The sprite shows what is right.
	[GpuFact]
	public void BlendShaderReturnsStraightAlpha()
	{
		UseTestMaterial("""
			@fragment fn fragment() -> @location(0) vec4f { return vec4f(1, 1, 1, 0.5); }
			""");
		var mesh = Spawn(Square(), new TestMaterial { AlphaMode = AlphaMode2d.Blend }, 16);
		var sprite = _h.Spawn(Sprite.FromColor(Color.Srgb(1, 1, 1, 0.5f), new(16, 16)), Transform.FromXY(-16, 0));
		Frame();
		var half = _h.Pixel(48, 32);
		Assert.InRange(half.R, 186, 190);
		Assert.Equal((half.R, half.R, half.R, 255), half);
		// The GPU multiplies here, the shader there: they round apart.
		Assert.InRange(half.G - _h.Pixel(16, 32).G, -1, 1);

		// Through a camera that does not clear, over what another one drew.
		_h.Get<Camera>(_h.Camera).ClearColor = ClearColorConfig.Custom(Color.Red);
		_h.App.GetWorld().Entity(_h.SpawnCamera(1, ClearColorConfig.None)).Set(RenderLayers.Layer(1));
		_h.App.GetWorld().Entity(mesh).Set(RenderLayers.Layer(1));
		_h.App.GetWorld().Entity(sprite).Set(RenderLayers.Layer(1));
		Frame();
		half = _h.Pixel(48, 32);
		Assert.InRange(half.G, 186, 190);
		Assert.Equal((255, half.G, half.G, 255), half);
		Assert.InRange(half.G - _h.Pixel(16, 32).G, -1, 1);
	}

	[GpuFact]
	public void MaskMeshOverlapsSpritesByZ()
	{
		var holes = Add(2, 1, 0, 255, 0, 255, 0, 255, 0, 0);
		Spawn(Square(), new ColorMaterial { Texture = holes, AlphaMode = AlphaMode2d.Mask(0.5f) }, z: 1);
		_h.Spawn(Sprite.FromColor(Color.Red, new(16, 16)) with { AlphaMode = SpriteAlphaMode.Opaque });
		_h.Spawn(Sprite.FromColor(Color.Blue, new(16, 4)), Transform.FromXYZ(0, 0, 0.5f));
		Frame();
		Assert.Equal((Green, Red), (_h.Pixel(28, 26), _h.Pixel(35, 26)));
		Assert.Equal((Green, Blue), (_h.Pixel(28, 32), _h.Pixel(35, 32)));
	}

	[GpuFact]
	public void MaterialWithMissingImageIsSkipped()
	{
		var image = Add(1, 1, 255, 0, 0, 255);
		var later = image with { Index = image.Index + 1 };
		Spawn(Square(), new ColorMaterial { Texture = later }, -16);
		Spawn(Square(), new ColorMaterial { Texture = image }, 16);
		Frame();
		Assert.Equal((Black, Red), (_h.Pixel(16, 32), _h.Pixel(48, 32)));

		// It comes later, and the other one goes.
		Assert.Equal(later, Add(1, 1, 0, 255, 0, 255));
		_h.Images.Remove(image);
		Frame();
		Assert.Equal((Green, Black), (_h.Pixel(16, 32), _h.Pixel(48, 32)));

		// What takes its place is not it.
		Assert.Equal(image.Index, Add(1, 1, 0, 0, 255, 255).Index);
		Frame();
		Assert.Equal(Black, _h.Pixel(48, 32));
	}

	[GpuFact]
	public void ChangedImageShows()
	{
		var image = Add(1, 1, 255, 0, 0, 255);
		Spawn(Square(), new ColorMaterial { Texture = image });
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		_h.Images.GetMut(image).Data = [0, 255, 0, 255];
		Frame();
		IsFilled(24, 24, 40, 40, Green);
		_h.Images.GetMut(image) = Image.FromPixels(2, 1, [0, 0, 255, 255, 0, 0, 255, 255]);
		Frame();
		IsFilled(24, 24, 40, 40, Blue);
	}

	[GpuFact]
	public void RemovedMaterialDrawsNothing()
	{
		UseTestMaterial();
		var materials = Materials<TestMaterial>();
		var material = materials.Add(new() { Value = LinearRed });
		var entity = Spawn(Square(), material, new Transform());
		Spawn(Square(), default(Handle<TestMaterial>), Transform.FromXY(20, 0));
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		materials.Remove(material);
		Frame();
		IsEmpty();
		var next = materials.Add(new() { Value = LinearGreen });
		Assert.Equal(material.Index, next.Index);
		Frame();
		IsEmpty();
		_h.Get<MeshMaterial2d<TestMaterial>>(entity).Material = next;
		Frame();
		IsFilled(24, 24, 40, 40, Green);
	}

	[GpuFact]
	public void RemovedMeshDrawsNothing()
	{
		var mesh = Square();
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		Spawn(mesh, red, new Transform());
		Spawn(default, red, new Transform());
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		Meshes.Remove(mesh);
		Frame();
		IsEmpty();

		var next = Square(8);
		Assert.Equal(mesh.Index, next.Index);
		Frame();
		IsEmpty();
		Spawn(next, red, new Transform());
		Frame();
		IsFilled(28, 28, 36, 36, Red);
	}

	// More than have room in one buffer: 256.
	[GpuFact]
	public void EachOfManyMaterialsKeepsItsOwnColor()
	{
		var materials = Materials<ColorMaterial>();
		var square = Square(2);
		var spawned = new ulong[600];
		var colors = new Color[600];
		var handles = new Handle<ColorMaterial>[600];
		for (var i = 0; i < 600; i++)
		{
			colors[i] = Color.Srgb(i % 7 / 6f, i % 11 / 10f, i % 13 / 12f);
			// A mask has a threshold of its own among them.
			handles[i] = materials.Add(new() { Color = colors[i], AlphaMode = i % 5 == 0 ? AlphaMode2d.Mask(0.5f) : default });
			spawned[i] = Spawn(square, handles[i], At(i));
		}
		Check();

		foreach (var i in new[] { 0, 1, 255, 256, 599 })
			materials.GetMut(handles[i]).Color = colors[i] = Color.Srgb(1, i / 599f, 0);
		Check();

		// The room of the removed ones goes to new ones.
		for (var i = 100; i < 400; i++)
		{
			materials.Remove(handles[i]);
			_h.App.GetWorld().Delete(spawned[i]);
		}
		for (var i = 399; i >= 100; i--)
			Spawn(square, materials.Add(new() { Color = colors[i] = Color.Srgb(0, i % 3 / 2f, 1) }), At(i));
		Check();

		static Transform At(int i) => Transform.FromXY(i % 30 * 2 - 31, 31 - i / 30 * 2);

		void Check()
		{
			Frame();
			for (var i = 0; i < 600; i++)
			{
				var (r, g, b, _) = _h.Pixel(i % 30 * 2, i / 30 * 2);
				Assert.True(MathF.Abs(r / 255f - colors[i].R) + MathF.Abs(g / 255f - colors[i].G) + MathF.Abs(b / 255f - colors[i].B) < 0.02f, $"material {i} is {(r, g, b)}, not {colors[i]}");
			}
		}
	}

	[GpuFact]
	public void UniformsOfManyRemovedMaterialsAreGivenBack()
	{
		var materials = Materials<ColorMaterial>();
		var square = Square();
		Spawn(square, materials.Add(new() { Color = Color.Red }), new Transform());
		Frame();
		var before = OnTheGpu().Buffers;
		for (var round = 0; round < 2; round++)
		{
			var many = Enumerable.Range(0, 2000).Select(_ => materials.Add(new() { Color = Color.Green })).ToArray();
			Frame();
			Assert.InRange(OnTheGpu().Buffers, before + 7, before + 8);
			foreach (var material in many)
				materials.Remove(material);
			Frame();
			Frame();
			// One is kept for the next ones.
			Assert.Equal(before + 1, OnTheGpu().Buffers);
			Assert.Equal(Red, _h.Pixel(32, 32));
		}
	}

	// The one it had as a mask is not what it has as the next one.
	[GpuFact]
	public void MaskThatWasSomethingElseBetweenHasItsNewThreshold()
	{
		var materials = Materials<ColorMaterial>();
		var material = materials.Add(new() { Color = Color.Srgb(1, 0, 0, 0.5f), AlphaMode = AlphaMode2d.Mask(0.8f) });
		Spawn(Square(), material, new Transform());
		foreach (var (alpha, expected) in new[] { (AlphaMode2d.Mask(0.8f), Black), (AlphaMode2d.Opaque, Red), (AlphaMode2d.Mask(0), Red), (AlphaMode2d.Opaque, Red), (AlphaMode2d.Mask(0.8f), Black) })
		{
			materials.GetMut(material).AlphaMode = alpha;
			Frame();
			Assert.Equal(expected, _h.Pixel(32, 32));
		}
	}

	[GpuFact]
	public void ChangedMeshShows()
	{
		var mesh = Square();
		Spawn(mesh, new ColorMaterial { Color = Color.Red });
		Frame();

		// As many vertices, other ones; then more of them, and no indices.
		foreach (ref var position in Meshes.GetMut(mesh).Positions.AsSpan())
			position /= 2;
		Frame();
		IsFilled(28, 28, 36, 36, Red);
		Meshes.GetMut(mesh) = new() { Positions = [new(-8, -8, 0), new(8, -8, 0), new(8, 8, 0), new(-8, -8, 0), new(8, 8, 0), new(-8, 8, 0)] };
		Frame();
		IsFilled(24, 24, 40, 40, Red);

		// Fewer, in the buffers there are: what is left in them from before is not drawn.
		Meshes.GetMut(mesh) = new() { Positions = [new(-8, -8, 0), new(8, -8, 0), new(8, 8, 0)] };
		Frame();
		Assert.Equal((Red, Black), (_h.Pixel(37, 37), _h.Pixel(26, 26)));
		Meshes.GetMut(mesh) = Mesh.Rectangle(8, 8);
		Frame();
		IsFilled(28, 28, 36, 36, Red);
	}

	[GpuFact]
	public void BadVertexTakesOnlyItsTrianglesAway()
	{
		var mesh = Mesh.Rectangle(16, 16);
		mesh.Positions = [.. mesh.Positions, new(float.NaN), new(float.PositiveInfinity, 0, 0)];
		(mesh.Uvs, mesh.Normals) = (null, null);
		mesh.Indices = [.. mesh.Indices!, 0, 1, 4, 0, 4, 5];
		Spawn(Meshes.Add(mesh), new ColorMaterial { Color = Color.Red });
		Frame();
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void RoomOfALargeMeshIsGivenBack(bool anotherChanges)
	{
		var small = Square();
		if (anotherChanges)
			_h.App.AddSystem((ResMut<Assets<Mesh>> meshes) => { meshes.Value.GetMut(small); }).InStage(Stage.Update).Build();
		Frame();
		var before = GC.GetTotalMemory(forceFullCollection: true);
		Meshes.Remove(AddLarge());
		// It may be needed again soon.
		for (var i = 0; i < 70; i++)
			_h.Frame();
		Assert.InRange(GC.GetTotalMemory(forceFullCollection: true) - before, long.MinValue, 10_000_000);

		Handle<Mesh> AddLarge()
		{
			var large = Meshes.Add(new() { Positions = new Vector3[900_000] }); // 32 MB of vertices
			Frame();
			return large;
		}
	}

	[GpuTheory]
	[InlineData(1, false)]
	[InlineData(2, false)]
	[InlineData(2, true)]
	public void LargeMeshThatChangesOftenAllocatesNothing(int every, bool anotherBetween)
	{
		var large = Meshes.Add(new() { Positions = new Vector3[30_000] });
		var small = Square();
		var before = 0L;
		for (var i = 0; i < 200; i++)
		{
			if (i == 100)
				before = GC.GetAllocatedBytesForCurrentThread();
			if (i % every == 0)
				Meshes.GetMut(large).Positions[0].X++;
			else if (anotherBetween)
				Meshes.GetMut(small).Positions[0].X++;
			_h.App.Update();
		}
		Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[GpuFact]
	public void MalformedMeshIsReportedOnceAndSkipped()
	{
		var mesh = Square();
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		Spawn(mesh, red, new Transform());
		Spawn(Square(8), red, Transform.FromXY(20, 0));
		Frame();
		Meshes.GetMut(mesh).Indices![4] = 9;
		for (var i = 0; i < 3; i++)
		{
			_h.Frame();
			Meshes.GetMut(mesh);
		}
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Contains($"mesh {mesh.Index} ", source);
		Assert.Contains("index 9 ", error.Message);
		IsFilled(48, 28, 56, 36, Red);

		Meshes.GetMut(mesh).Indices![4] = 2;
		_h.Frame();
		Assert.Single(_h.Errors);
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	[GpuFact]
	public void EmptyMeshDrawsNothing()
	{
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		var emptied = Square();
		Spawn(emptied, red, new Transform());
		Spawn(Meshes.Add(new()), red, new Transform());
		Spawn(Meshes.Add(new() { Positions = new Vector3[4], Indices = [] }), red, new Transform());
		Frame();
		IsFilled(24, 24, 40, 40, Red);
		Meshes.GetMut(emptied) = new();
		Frame();
		IsEmpty();
		Assert.Equal(0, Batches);
	}

	[GpuFact]
	public void ShapeOfBindingsChangedThrows()
	{
		UseTestMaterial();
		var materials = Materials<TestMaterial>();
		var good = materials.Add(new() { Value = LinearRed });
		var changing = materials.Add(new() { Value = LinearRed });
		var square = Square();
		Spawn(square, good, Transform.FromXY(-16, 0));
		Spawn(square, changing, Transform.FromXY(16, 0));
		_h.Spawn(Sprite.FromColor(Color.Blue, new(8, 8)));
		Frame();
		Assert.Equal(Red, _h.Pixel(48, 32));

		materials.GetMut(changing).Second = true;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(nameof(TestMaterial), source);
		Assert.Contains("other bindings", error.Message);
		Assert.Equal((Red, Blue, Black), (_h.Pixel(16, 32), _h.Pixel(32, 32), _h.Pixel(48, 32)));

		materials.GetMut(changing) = new() { Value = LinearGreen };
		_h.Frame();
		Assert.Equal(Green, _h.Pixel(48, 32));
		Assert.Single(_h.Errors);
	}

	// What the GPU refused is not the shape that the others must have.
	[GpuFact]
	public void RefusedFirstShapeCanBeCorrected()
	{
		UseTestMaterial();
		var materials = Materials<TestMaterial>();
		var material = materials.Add(new() { Value = LinearGreen, Twice = true });
		Spawn(Square(), material, new Transform());
		for (var i = 0; i < 3; i++)
			_h.Frame();
		IsEmpty();
		var errors = _h.Errors.Count;
		Assert.Contains(_h.Errors, e => e.Source == nameof(TestMaterial));

		materials.GetMut(material).Twice = false;
		_h.Frame();
		IsFilled(24, 24, 40, 40, Green);
		Assert.Equal(errors, _h.Errors.Count);
	}

	[GpuFact]
	public void ThrowingMaterialIsReportedByNameAndSkipped()
	{
		UseTestMaterial();
		Spawn(Square(), new TestMaterial { Throws = true }, -16);
		Spawn(Square(), new TestMaterial { Value = LinearRed }, 16);
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal((nameof(TestMaterial), "no luck"), (source, error.Message));
		Assert.Equal((Black, Red), (_h.Pixel(16, 32), _h.Pixel(48, 32)));
	}

	// Of a wrong shader and of a uniform too small for it, the GPU says which shader; the material is named besides.
	[GpuFact]
	public void BrokenShaderSkipsOnlyItsMaterial()
	{
		var shader = UseTestMaterial(TestFragment.Replace("apply_alpha_mode(value)", "oops"));
		SkipsOnlyTestMaterial("oops");
		_h.Shaders.GetMut(shader).Source = TestFragment;
		_h.Frame();
		Assert.Equal((Green, Red, Blue), (_h.Pixel(12, 32), _h.Pixel(32, 32), _h.Pixel(52, 32)));
		Assert.Equal(2, _h.Errors.Count);
	}

	[GpuFact]
	public void UniformSmallerThanItsShaderSkipsOnlyItsMaterial()
	{
		UseTestMaterial("""
			#import tinyecs::mesh2d
			struct Params { a: vec4f, b: vec4f }
			@group(2) @binding(0) var<uniform> params: Params;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return params.a + params.b; }
			""");
		SkipsOnlyTestMaterial("");
	}

	private void SkipsOnlyTestMaterial(string message)
	{
		Spawn(Square(), new TestMaterial { Value = LinearGreen }, -20);
		Spawn(Square(), new ColorMaterial { Color = Color.Red });
		_h.Spawn(Sprite.FromColor(Color.Blue, new(16, 16)), Transform.FromXY(20, 0));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal((Black, Red, Blue), (_h.Pixel(12, 32), _h.Pixel(32, 32), _h.Pixel(52, 32)));
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains("test::fragment", _h.Errors[0].Source);
		Assert.Contains(message, _h.Errors[0].Error.Message);
		Assert.Equal(nameof(TestMaterial), _h.Errors[1].Source);
	}

	[GpuFact]
	public void MaterialWithoutAShaderIsReportedOnceAndDrawsNothing()
	{
		_h.App.AddPlugin(new Material2dPlugin<TestMaterial>());
		Spawn(Square(), new TestMaterial { Value = LinearGreen });
		for (var i = 0; i < 3; i++)
			_h.Frame();
		IsEmpty();
		var (source, error) = Assert.Single(_h.Errors);
		Assert.Equal(nameof(TestMaterial), source);
		Assert.Contains("FragmentShader", error.Message);
	}

	[GpuFact]
	public void SameMeshSameMaterialIsOneDraw()
	{
		var mesh = Meshes.Add(Mesh.Rectangle(2, 2));
		var red = Materials<ColorMaterial>().Add(new() { Color = Color.Red });
		for (var i = 0; i < 1000; i++)
			Spawn(mesh, red, Transform.FromXY(i % 32 * 2 - 31, 31 - i / 32 * 2));
		Frame();
		Assert.Equal(1, Batches);
		Assert.Equal((Red, Red, Black), (_h.Pixel(0, 0), _h.Pixel(14, 63), _h.Pixel(17, 63)));

		// Another mesh or another material is another draw.
		Spawn(Meshes.Add(Mesh.Rectangle(2, 2)), red, new Transform());
		Spawn(mesh, new ColorMaterial());
		Frame();
		Assert.Equal(3, Batches);
	}

	[GpuFact]
	public void EachCameraDrawsWhatItSees()
	{
		_h.SpawnCamera(1, ClearColorConfig.Custom(Color.Black), new() { X = 32, Width = 32, Height = 64 });
		_h.Get<RenderLayers>(_h.App.GetWorld().Entity(_h.Camera).Set(new RenderLayers()).ID) = RenderLayers.Layer(0);
		var second = _h.SpawnCamera(2, ClearColorConfig.Custom(Color.Black), new() { Width = 32, Height = 64 });
		_h.App.GetWorld().Entity(second).Set(RenderLayers.Layer(1));
		var square = Square();
		Spawn(square, new ColorMaterial { Color = Color.Red });
		var other = Spawn(square, new ColorMaterial { Color = Color.Green });
		_h.App.GetWorld().Entity(other).Set(RenderLayers.Layer(1));
		// Seen by the first camera only: beside what the narrow ones show.
		Spawn(square, new ColorMaterial { Color = Color.Blue }, 28);
		Frame();
		Assert.Equal((Green, Red), (_h.Pixel(16, 32), _h.Pixel(48, 32)));
		var phases = _h.Render.App.GetResource<RenderPhases>();
		Assert.Equal((2, 1, 1), (phases[0].Opaque.Count, phases[1].Opaque.Count, phases[2].Opaque.Count));
	}

	// Its shader moves it into view, which its bounds do not tell.
	[GpuFact]
	public void NoFrustumCullingDrawsOutsideItsBounds()
	{
		UseTestMaterial(vertex: """
			#import tinyecs::mesh2d
			@vertex fn vertex(in: VertexInput) -> VertexOutput {
				var moved = in;
				moved.origin.x -= 1000;
				return mesh2d_vertex(moved);
			}
			""");
		var entity = Spawn(Square(), new TestMaterial { Value = LinearGreen }, 1000);
		Frame();
		IsEmpty();
		_h.App.GetWorld().Entity(entity).Set(new NoFrustumCulling());
		Frame();
		IsFilled(24, 24, 40, 40, Green);
	}

	[GpuFact]
	public void HostileTransformsDoNotStopTheOthers()
	{
		var square = Square();
		foreach (var mode in new[] { AlphaMode2d.Opaque, AlphaMode2d.Mask(0.5f), AlphaMode2d.Blend })
		{
			var green = Materials<ColorMaterial>().Add(new() { Color = Color.Green, AlphaMode = mode });
			foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
			{
				foreach (var transform in new[] { Transform.FromXY(value, 0), Transform.FromXYZ(0, 0, value), new Transform { Scale = new(value) }, new Transform { Rotation = new(value, 0, 0, 1) } })
				{
					Spawn(square, green, transform);
					_h.App.GetWorld().Entity(Spawn(square, green, transform)).Set(new NoFrustumCulling());
				}
			}
			Spawn(square, green, new Transform { Scale = Vector3.Zero });
			Spawn(square, green, new Transform { Scale = new(1, 0, 1) });
		}
		Spawn(Meshes.Add(new() { Positions = [new(float.NaN), new(float.PositiveInfinity), new(1)] }), new ColorMaterial());
		Spawn(Square(8), new ColorMaterial { Color = Color.Red }, 24, 24, 9);
		_h.Spawn(Sprite.FromColor(Color.Blue, new(8, 8)), Transform.FromXYZ(-24, 24, 9));
		Frame();
		Frame();
		Assert.Equal((Red, Blue), (_h.Pixel(56, 8), _h.Pixel(8, 8)));
	}

	private static unsafe (nuint Textures, nuint Groups, nuint Buffers, nuint Layouts, nuint PipelineLayouts, nuint Pipelines, nuint Shaders) OnTheGpu()
	{
		WGPUGlobalReport report;
		wgpuDevicePoll(RenderHarness.Device.Device, true, null);
		wgpuGenerateReport(RenderHarness.Device.Instance, &report);
		ref var hub = ref report.hub;
		return (hub.textures.numAllocated, hub.bindGroups.numAllocated, hub.buffers.numAllocated,
			hub.bindGroupLayouts.numAllocated, hub.pipelineLayouts.numAllocated, hub.renderPipelines.numAllocated, hub.shaderModules.numAllocated);
	}

	[GpuFact]
	public void RemovedAndChangedAssetsLeaveNothingBehind()
	{
		var image = Add(1, 1, 255, 0, 0, 255);
		var material = Materials<ColorMaterial>().Add(new() { Texture = image });
		var entity = Spawn(Square(), material, new Transform());
		Frame();
		Frame();
		var drawn = OnTheGpu();
		for (var i = 0; i < 5; i++)
		{
			// While nothing draws the material, too.
			_h.Get<Visibility>(entity) = i % 2 == 0 ? Visibility.Hidden : Visibility.Visible;
			_h.Images.GetMut(image) = Image.FromPixels(2 + i, 1, new byte[(2 + i) * 4]);
			Meshes.GetMut(_h.Get<Mesh2d>(entity).Mesh) = Mesh.Circle(5, 5 + i);
			Materials<ColorMaterial>().GetMut(material).Color.G = i / 5f;
			Meshes.Remove(Square());
			Materials<ColorMaterial>().Remove(Materials<ColorMaterial>().Add(new()));
			Frame();
			Frame();
			Assert.Equal(drawn, OnTheGpu());
		}

		// Two buffers of the mesh, the group of the bindings, and the image. The page of uniforms and the threshold that
		// all but masks share stay.
		_h.Images.Remove(image);
		Frame();
		Frame();
		Assert.Equal(drawn with { Textures = drawn.Textures - 1, Groups = drawn.Groups - 1 }, OnTheGpu());
		Meshes.Remove(_h.Get<Mesh2d>(entity).Mesh);
		Materials<ColorMaterial>().Remove(material);
		Frame();
		Frame();
		Assert.Equal(drawn with { Textures = drawn.Textures - 1, Buffers = drawn.Buffers - 2, Groups = drawn.Groups - 1 }, OnTheGpu());
	}

	// The game may catch what a system of it threw, and go on.
	[GpuFact]
	public void AssetsOfFramesThatStoppedBeforeDrawingAreNotLost()
	{
		var stops = true;
		var stage = Stage.Custom("AfterExtract");
		_h.App.AddStage(stage).After(RenderStages.Extract).Before(RenderStages.Render);
		_h.App.AddSystem(() => throw new InvalidOperationException("stop")).InStage(stage).RunIf(_ => stops).Build();
		_h.App.SetErrorHandler(null);
		void Stopped() => Assert.Equal("stop", Assert.Throws<InvalidOperationException>(_h.App.Update).Message);

		var colors = Materials<ColorMaterial>();
		// What the stopped frames remove, first in a frame that is drawn.
		stops = false;
		Handle<Image> oldImage = Add(1, 1, 0, 0, 255, 255);
		Handle<Mesh> oldMesh = Square(4);
		Handle<ColorMaterial> oldColor = colors.Add(new() { Color = Color.Blue });
		var sprite = _h.Spawn(new Sprite { Image = oldImage, CustomSize = new(8, 8) }, Transform.FromXY(-20, 0));
		var mesh = Spawn(oldMesh, oldColor, Transform.FromXY(20, 0));
		var shader = _h.Shaders.Add(new() { Source = QuadPlugin.Vertex + QuadPlugin.Fragment });
		_h.Spawn(new Quad { Shader = shader });
		_h.App.Update();
		Assert.Equal((Blue, White, Blue), (_h.Pixel(12, 32), _h.Pixel(32, 32), _h.Pixel(52, 32)));
		var (images, buffers) = (_h.GpuImages.Count, OnTheGpu().Buffers);

		stops = true;
		_h.Images.Remove(oldImage);
		Meshes.Remove(oldMesh);
		colors.Remove(oldColor);
		var (image, square, color) = (Add(1, 1, 0, 0, 255, 255), Square(4), colors.Add(new()));
		_h.Shaders.GetMut(shader).Source = QuadPlugin.Vertex + "@fragment fn fragment(in: Varyings) -> @location(0) vec4f { return vec4f(1, 0, 0, 1); }";
		Stopped();
		// The same places once more, and what was changed is changed again.
		_h.Images.Remove(image);
		Meshes.Remove(square);
		colors.Remove(color);
		_h.Get<Sprite>(sprite).Image = Add(1, 1, 255, 0, 0, 255);
		_h.Get<Mesh2d>(mesh).Mesh = Square(8);
		_h.Get<MeshMaterial2d<ColorMaterial>>(mesh).Material = colors.Add(new() { Color = Color.Green });
		Stopped();
		Stopped();

		stops = false;
		_h.Frame();
		Assert.Equal((Red, Red, Green), (_h.Pixel(12, 32), _h.Pixel(32, 32), _h.Pixel(49, 32)));
		_h.Frame();
		Assert.Equal((images, buffers), (_h.GpuImages.Count, OnTheGpu().Buffers));
	}

	[GpuFact]
	public void ExtractedAssetsDoNotPileUpWhenNothingIsDrawn()
	{
		Frame();
		_h.Render.Dispose();
		for (var i = 0; i < 3; i++)
		{
			_h.Images.Remove(Add(1, 1, 0, 0, 0, 0));
			Meshes.Remove(Square());
			_h.Shaders.Remove(_h.Shaders.Add(new() { Source = "" }));
			Materials<ColorMaterial>().Add(new());
			Frame();
		}
		var render = _h.Render.App;
		Assert.Empty(render.GetResource<ExtractedAssets<Image>>().Removed);
		Assert.Empty(render.GetResource<ExtractedAssets<Shader>>().Removed);
		Assert.Empty(render.GetResource<ExtractedAssets<Mesh>>().Removed);
		Assert.Empty(render.GetResource<ExtractedAssets<ColorMaterial>>().Changed);
	}

	[GpuFact]
	public void DisposeFreesWhatMeshesUsed()
	{
		var before = OnTheGpu();
		using (var other = new RenderHarness())
		{
			var mesh = other.App.GetResource<Assets<Mesh>>().Add(Mesh.Circle(5));
			var material = other.App.GetResource<Assets<ColorMaterial>>().Add(new());
			other.Spawn(new Mesh2d { Mesh = mesh }, new MeshMaterial2d<ColorMaterial> { Material = material });
			other.Frame();
			Assert.Equal(White, other.Pixel(32, 32));
			Assert.NotEqual(before, OnTheGpu());
		}
		Assert.Equal(before, OnTheGpu());
	}

	// The systems that write the bounds of sprites and of meshes are the pair in question.
	[GpuFact]
	public void BoundsOfSpritesAndMeshesAreOrdered()
		=> Assert.DoesNotContain(_h.App.FindAmbiguities(), a => a.ToString()!.Contains(nameof(Bounds2d)));

	[GpuFact]
	public void WarmFrameAllocatesNothing()
	{
		UseTestMaterial();
		_h.SpawnCamera(1, ClearColorConfig.None, new() { Width = 20, Height = 20 });
		var (square, circle) = (Square(), Meshes.Add(Mesh.Circle(4)));
		var changing = Materials<TestMaterial>().Add(new() { Value = LinearRed });
		Mesh[] shapes = [Mesh.Circle(4, 5), Mesh.Circle(4, 50), new() { Positions = new Vector3[9] }];
		var (resized, frame) = (Meshes.Add(shapes[0]), 0);
		var textured = Materials<ColorMaterial>().Add(new() { Texture = Add(1, 1, 255, 0, 0, 255), AlphaMode = AlphaMode2d.Blend });
		var mask = Materials<ColorMaterial>().Add(new() { AlphaMode = AlphaMode2d.Mask(0.5f) });
		for (var i = 0; i < 100; i++)
		{
			Spawn(square, changing, Transform.FromXYZ(i % 50 - 25, 0, i % 7));
			Spawn(circle, textured, Transform.FromXYZ(i % 50 - 25, 9, i % 7));
			Spawn(resized, textured, Transform.FromXYZ(i % 50 - 25, -9, i % 7));
			_h.App.GetWorld().Entity(Spawn(square, mask, Transform.FromXYZ(i % 50 - 25, 20, i % 7))).Set(new NoFrustumCulling());
			_h.Spawn(Sprite.FromColor(Color.Red, new(3, 3)));
		}

		void Update()
		{
			Materials<TestMaterial>().GetMut(changing).Value.X *= 0.99f;
			Meshes.GetMut(circle).Positions[0].Y += 0.01f;
			Meshes.GetMut(resized) = shapes[++frame % shapes.Length];
			_h.App.Update();
		}

		for (var i = 0; i < 60; i++)
			Update();

		// The least of a few runs: the runtime itself may allocate once in a while.
		var least = long.MaxValue;
		for (var run = 0; run < 5; run++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 50; i++)
				Update();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
		Assert.Empty(_h.Errors);
	}
}
