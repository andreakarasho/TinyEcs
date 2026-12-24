using System.Numerics;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>3D together with what else is drawn.</summary>
public class Scene3dTests : LitScene
{
	[GpuFact]
	public void UiAndSpritesOver3d()
	{
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target } });
		Cube(Unlit(Color.Red), new Transform { Scale = new(4) });
		_h.SpawnCamera(1, ClearColorConfig.None);
		World.Entity().Set(Transform.FromXY(-8, 0)).Set(Sprite.FromColor(Color.Green, new(32, 32)));
		World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Top = Val.Px(24), Width = Val.Px(24), Height = Val.Px(16) })
			.Set(new BackgroundColor(UiColor.Blue));
		Frame();
		Frame();
		Assert.Equal((Red, Green, Blue, Blue), (Pixel(50, 32), Pixel(32, 32), Pixel(16, 32), Pixel(2, 32)));
	}

	[GpuFact]
	public void CameraIntoAnImageOnAMesh()
	{
		var screen = _h.Images.Add(Image.NewRenderTarget(16, 16));
		var other = SpawnCamera(LookingFrom(0, 0, 5), order: -1);
		World.Entity(other).Set(RenderLayers.Layer(1));
		World.Get<Camera>(other).Target = new() { Image = screen };
		var paint = Standard.Add(Unlit(Color.Red));
		World.Entity(Spawn(Meshes.Add(Mesh.Cuboid(2, 2, 2)), paint)).Set(RenderLayers.Layer(1));
		// Nearly all of the picture.
		Spawn(Meshes.Add(Mesh.Rectangle(4, 4)), new StandardMaterial { BaseColorTexture = screen, Unlit = true });
		foreach (var (color, shown) in new[] { (Color.Red, Red), (Color.Green, Green), (Color.Blue, Blue) })
		{
			Standard.GetMut(paint).BaseColor = color;
			Frame();
			Assert.Equal((shown, Black), (Pixel(), Pixel(4, 32)));
		}
	}

	private struct Veil : IMaterial<Veil>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Mask(0.5f);

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Vector4.One);
	}

	// Broken in the picture or in the shadow map alone: the rest is drawn as it was, and all of it once the shader is right.
	[GpuTheory]
	[InlineData(false)]
	[InlineData(true)]
	public void BrokenMaterialShaderRecovers(bool inShadow)
	{
		const string Surface = """
			#import tinyecs::pbr
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				return vec4f(0, 1, 0, 1);
			}
			""", Prepass = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) {
				prepass_alpha_discard(vec4f(1));
			}
			""";
		var (surface, prepass) = (_h.Shaders.Add(new() { ImportName = "test::veil", Source = Surface }), _h.Shaders.Add(new() { ImportName = "test::veil_prepass", Source = Prepass }));
		_h.App.AddPlugin(new MaterialPlugin<Veil> { FragmentShader = surface, PrepassFragmentShader = prepass });
		// Lit from the left, so that the shadow is to the right of what casts it.
		Wall(new() { PerceptualRoughness = 1 });
		Light(new DirectionalLight { ShadowMapsEnabled = true }, Towards(-1, 0, 1));
		Spawn(Meshes.Add(Mesh.Rectangle(0.6f, 0.6f)), new Veil(), At(-0.5f, 0, 1));
		Spawn(Meshes.Add(Mesh.Rectangle(0.6f, 0.6f)), Standard.Add(Unlit(Color.Red)), At(-0.5f, 1.2f, 1));
		var (veil, shadow, lit) = ((23, 32), (39, 32), (50, 32));
		(int, int, int, int) See((int X, int Y) at) => Pixel(at.X, at.Y);
		void IsWhole()
		{
			Assert.Equal((Green, Black), (See(veil), See(shadow)));
			Assert.True(See(lit).Item1 > 100, $"{See(lit)}");
			Assert.Equal((Red, Black), (Pixel(23, 13), Pixel(39, 17)));
		}
		Frame();
		IsWhole();

		var broken = inShadow ? prepass : surface;
		_h.Shaders.GetMut(broken).Source += "oops";
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.NotEqual(inShadow ? Black : Green, See(inShadow ? shadow : veil));
		Assert.Equal((Red, Black), (Pixel(23, 13), Pixel(39, 17)));
		Assert.Equal(2, _h.Errors.Count);
		Assert.Contains(_h.Errors, e => e.Source.Contains(inShadow ? "test::veil_prepass" : "test::veil"));
		Assert.Contains(_h.Errors, e => e.Source == nameof(Veil));

		_h.Shaders.GetMut(broken).Source = inShadow ? Prepass : Surface;
		_h.Frame();
		IsWhole();
		Assert.Equal(2, _h.Errors.Count);
	}

	[GpuFact]
	public void RendersInAnyOrder()
	{
		byte[] Picture(int? seed)
		{
			using var h = WholeScene.Create();
			// As with TINYECS_SHUFFLE.
			(h.App.ShuffleSeed, h.Render.App.ShuffleSeed) = (seed, seed);
			var world = h.App.GetWorld();
			// NVIDIA's DX12 driver averages the samples below what is blended, for most tiles but not always the same ones: with one sample there is nothing to average.
			if (h.Render.Device.GraphicsApi == "DX12")
			{
				var cameras = new List<ulong>();
				foreach (var (id, _) in world.Query<Data<Camera>>())
					cameras.Add(id.Ref);
				foreach (var id in cameras)
					world.Entity(id).Set(Msaa.Off);
			}
			void LightsCast(bool casts)
			{
				foreach (var (_, sun) in world.Query<Data<DirectionalLight>>())
					sun.Ref.ShadowMapsEnabled = casts;
				foreach (var (_, point) in world.Query<Data<PointLight>>())
					point.Ref.ShadowMapsEnabled = casts && point.Ref.Range > 2; // not the hundred small ones
				foreach (var (_, spot) in world.Query<Data<SpotLight>>())
					spot.Ref.ShadowMapsEnabled = casts;
			}
			LightsCast(false);
			h.Frame();
			h.Frame();
			// All of it is another picture now: what is a frame late shows.
			LightsCast(true);
			foreach (var (_, transform) in world.Query<Data<Transform>>())
				transform.Ref.Translation.X += 0.2f;
			h.Frame();
			Assert.Empty(h.Errors);
			return h.Render.ReadImage(h.Target);
		}
		var expected = Picture(null);
		for (var seed = 1; seed <= 10; seed++)
		{
			var shuffled = Picture(seed);
			var different = Enumerable.Range(0, expected.Length).Count(i => expected[i] != shuffled[i]);
			Assert.True(different == 0, $"seed {seed}: {different} bytes differ");
		}
	}
}
