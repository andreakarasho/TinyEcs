using System.Numerics;
using SDL;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Markup;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using static SDL.SDL3;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The examples of docs/render.md and docs/animation.md, run. Change them there too.</summary>
public class DocExamples
{
	private struct Tank;
	private struct Turret;
	private struct Enemy;
	private struct Fox;
	private struct Health { public int Value; }
	private struct Walking;
	private struct Waving { public bool IsOn; public float Share; }
	private struct Footstep { public bool IsLeft; }
	private struct Dust;
	private struct Swing;
	private sealed class Sound;

	private sealed class OsClipboard : IClipboardBackend
	{
		public string? Get() => SdlClipboard.Get();
		public bool Set(string text) => SdlClipboard.Set(text);
	}

	private static App NewApp() => new App(new World(), ThreadingMode.Single).AddPlugin(new CameraPlugin());

	private static ulong OpenWindow(App app, float width = 1280, float height = 720)
		=> app.GetWorld().Entity().Set(new Window { LogicalSize = new(width, height) }).Set(new PrimaryWindow()).ID;

	private static ulong Only<T>(App app) where T : struct
	{
		var found = 0ul;
		foreach (var (entity, _) in app.GetWorld().Query<Data<GlobalTransform>, With<T>>())
		{
			Assert.Equal(0ul, found);
			found = entity.Ref;
		}
		Assert.NotEqual(0ul, found);
		return found;
	}

	private static unsafe void UseDummyVideo()
		=> Assert.True(SDL_SetHintWithPriority(SDL_HINT_VIDEO_DRIVER, "dummy"u8, SDL_HintPriority.SDL_HINT_OVERRIDE));

	internal struct StripeMaterial : IMaterial2d<StripeMaterial>
	{
		public Color Color;
		public float Stripes;

		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Blend;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.Uniform(0, Color.ToLinear());
			builder.Uniform(1, Stripes);
		}

		public const string Shader = """
			#import tinyecs::mesh2d
			@group(2) @binding(0) var<uniform> color: vec4f;
			@group(2) @binding(1) var<uniform> stripes: f32;

			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			    return vec4f(color.rgb, color.a * step(0.5, fract(in.uv.x * stripes)));
			}
			""";
	}

	private static void QuickStartScene(App app)
	{
		var shader = app.GetResource<Assets<Shader>>().Add(new Shader { Source = StripeMaterial.Shader });
		app.AddPlugin(new Material2dPlugin<StripeMaterial> { FragmentShader = shader });

		app.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StripeMaterial>> materials) =>
		{
			commands.Spawn().Insert(new Camera2d());

			commands.Spawn()
				.Insert(new Sprite { Image = images.Value.Add(Image.FromFile("Content/pepe.png")) })
				.Insert(Transform.FromXY(-100, 0));

			commands.Spawn()
				.Insert(new Mesh2d { Mesh = meshes.Value.Add(Mesh.Circle(50)) })
				.Insert(new MeshMaterial2d<StripeMaterial>
				{
					Material = materials.Value.Add(new StripeMaterial { Color = Color.Green, Stripes = 8 }),
				})
				.Insert(Transform.FromXY(100, 0));

			commands.Spawn()
				.Insert(new Node { PositionType = PositionType.Absolute, Left = Val.Px(20), Top = Val.Px(20), Padding = UiRect.All(8) })
				.Insert(new BackgroundColor(UiColor.Rgba(20, 24, 32, 230)))
				.Insert(new Text("Hello"))
				.Insert(new TextFont { Size = 24 })
				.Insert(new TextColor(UiColor.White));
		})
		.InStage(Stage.Startup).Build();
	}

	[GpuFact]
	public unsafe void QuickStart()
	{
		UseDummyVideo();
		var app = new App();
		app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
		app.AddPlugin(new WgpuPlugin());
		app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf") });
		var errors = new List<string>();
		app.SetErrorHandler((_, e) => errors.Add(e.Message));
		QuickStartScene(app);

		var frames = 0;
		app.AddSystem(() =>
		{
			var quit = new SDL_Event { window = new() { type = SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED } };
			if (++frames == 3)
				Assert.True(SDL_PushEvent(&quit));
		}).InStage(Stage.Last).SingleThreaded().Build();

		while (!app.GetResource<WindowEvents>().CloseRequested)
			app.Update();

		app.GetResource<RenderApp>().Dispose();
		app.GetResource<SdlWindow>().Dispose();
		Assert.Equal(4, frames);
		Assert.Empty(errors);
	}

	// The dummy window shows nothing: the same scene into an image.
	[GpuFact]
	public void QuickStartPicture()
	{
		using var h = new RenderHarness(500, 300, camera: false);
		h.App.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto, Target = new() { Image = h.Target } });
		QuickStartScene(h.App);
		h.Frame();
		h.Get<Camera>(Only<Camera2d>(h.App)).Target = new() { Image = h.Target };
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		var background = h.Pixel(490, 290);
		Assert.NotEqual(background, h.Pixel(150, 150));      // the sprite, 100 left of the centre
		var stripes = Enumerable.Range(300, 100).Select(x => h.Pixel(x, 150) == background).ToArray();
		Assert.Equal(8, stripes.Zip(stripes.Skip(1)).Count(p => p.First && !p.Second));
		var label = Enumerable.Range(20, 60).SelectMany(x => Enumerable.Range(20, 30).Select(y => h.Pixel(x, y))).ToArray();
		Assert.Contains((255, 255, 255, 255), label);
		Assert.Contains(label, p => p.R < 40);
	}

	[GpuFact]
	public void Sprites()
	{
		using var h = new RenderHarness(200, 100);
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(Image.FromPixels(20, 20, Enumerable.Repeat((byte)255, 1600).ToArray()));
			commands.Spawn().Insert(new Sprite { Image = pepe });                                  // as large as the image
			commands.Spawn().Insert(new Sprite { Image = pepe, Color = Color.Red, FlipX = true }).Insert(Transform.FromXY(-60, 0));   // tinted, mirrored
			commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new Vector2(100, 40) }).Insert(Transform.FromXY(0, -30));
			commands.Spawn().Insert(Sprite.FromColor(Color.Blue, new Vector2(64, 8))).Insert(Anchor.BottomLeft).Insert(Transform.FromXY(0, 30));
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal((255, 255, 255, 255), h.Pixel(100, 50));
		Assert.Equal((0, 0, 0, 255), h.Pixel(115, 50));
		Assert.Equal((255, 0, 0, 255), h.Pixel(40, 50));
		Assert.Equal((255, 255, 255, 255), h.Pixel(55, 80));
		Assert.Equal((0, 0, 255, 255), h.Pixel(160, 15));   // from (0, 30) to the right and up
		Assert.Equal((0, 0, 0, 255), h.Pixel(98, 15));
	}

	[Fact]
	public void SpriteAnimation()
	{
		var app = NewApp().AddResource(new Time { Total = 1300 });
		var sprite = app.GetWorld().Entity().Set(new Sprite { Atlas = new TextureAtlas { Index = 2 } }).Set(new Walking()).ID;
		app.AddSystem((Query<Data<Sprite>, With<Walking>> sprites, Res<Time> time) =>
		{
			foreach (var (_, sprite) in sprites)
				if (sprite.Ref.Atlas is { } atlas)
					sprite.Ref.Atlas = atlas with { Index = (int)(time.Value.Total / 100) % 8 };   // ten a second
		})
		.InStage(Stage.Update).Build();

		app.Update();
		Assert.Equal(5, app.GetWorld().Get<Sprite>(sprite).Atlas!.Value.Index);
	}

	[GpuFact]
	public void SpriteModes()
	{
		using var h = new RenderHarness(220, 220);
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(Image.FromPixels(20, 20, Enumerable.Repeat((byte)255, 1600).ToArray()));
			var size = new Vector2(200, 60);
			var photo = new Sprite { Image = pepe, CustomSize = size, ImageMode = SpriteImageMode.Scale(SpriteScalingMode.FitCenter) };
			var floor = new Sprite { Image = pepe, CustomSize = size, ImageMode = SpriteImageMode.Tiled(true, true, 0.5f) };
			var panel = new Sprite
			{
				Image = pepe,
				CustomSize = size,
				ImageMode = SpriteImageMode.Sliced(new TextureSlicer { Border = BorderRect.All(8) }),   // the corners keep their size
			};
			commands.Spawn().Insert(photo).Insert(Transform.FromXY(0, 70));
			commands.Spawn().Insert(floor);
			commands.Spawn().Insert(panel).Insert(Transform.FromXY(0, -70));
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal((255, 255, 255, 255), h.Pixel(110, 40));
		Assert.Equal((0, 0, 0, 255), h.Pixel(60, 40));      // fitted: 60 wide
		Assert.Equal((255, 255, 255, 255), h.Pixel(15, 110));
		Assert.Equal((255, 255, 255, 255), h.Pixel(15, 180));
	}

	[GpuFact]
	public void Tiles()
	{
		using var h = new RenderHarness(200, 200);
		var app = h.App;
		byte[] colors = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255]; // red, green, blue, white: four tiles of 16x16
		var file = Image.FromPixels(64, 16, [.. Enumerable.Range(0, 64 * 16).SelectMany(i => colors.AsSpan(i % 64 / 16 * 4, 4).ToArray())]);
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var tiles = file.GridToArray(16, 16);   // numbered from the top left, row by row
			tiles.Filter = ImageFilter.Nearest;     // for pixel art
			TileData grass = new(1), water = new(2), none = default;
			TileData slope = new(3) { Orientation = TileOrientation.MirrorH };

			commands.Spawn()
				.Insert(new TilemapChunk { ChunkSize = new(4, 2), TileDisplaySize = new(16, 16), Tileset = images.Value.Add(tiles) })
				.Insert(TilemapChunkTileData.FromYDownTiles(new(4, 2),
				[
					none, none, slope, grass,
					grass, water, water, grass,
				]));
		})
		.InStage(Stage.Startup).Build();
		var digs = false;
		app.AddSystem((Query<Data<Read<TilemapChunk>, TilemapChunkTileData, Read<GlobalTransform>>> chunks) =>
		{
			var point = new Vector2(24, -8);
			foreach (var (chunk, data, at) in chunks)
				if (Matrix4x4.Invert(at.Ref.Value.Value, out var toChunk) && chunk.Ref.Value.TryGetTilePos(Vector2.Transform(point, toChunk), out var tile))
					data.Ref.Tiles[tile.Y * chunk.Ref.Value.ChunkSize.X + tile.X] = default;   // dug away
		})
		.InStage(Stage.Update).RunIf(_ => digs).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		(int, int, int, int) black = (0, 0, 0, 255), green = (0, 255, 0, 255), blue = (0, 0, 255, 255), white = (255, 255, 255, 255);
		Assert.Equal((black, black, white, green), (h.Pixel(76, 92), h.Pixel(92, 92), h.Pixel(108, 92), h.Pixel(124, 92)));
		Assert.Equal((green, blue, blue, green), (h.Pixel(76, 108), h.Pixel(92, 108), h.Pixel(108, 108), h.Pixel(124, 108)));
		digs = true;
		h.Frame();
		Assert.Equal(black, h.Pixel(124, 108));
	}

	private struct PhysicsGizmos;

	private struct Speed
	{
		public Vector3 Value;
	}

	[GpuFact]
	public void GizmosIn3d()
	{
		using var h = new RenderHarness(100, 100, camera: false);
		var app = h.App;
		app.GetWorld().Entity().Set(Transform.FromXYZ(0, 6, 8).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(new Camera3d())
			.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		app.GetWorld().Entity().Set(Transform.FromXYZ(1, 1, 0)).Set(new Speed { Value = new(-3, 0, 0) });
		app.AddSystem((Gizmos gizmos, Query<View<GlobalTransform, Speed>> movers) =>
		{
			gizmos.Grid(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2), 10, 10, Vector2.One, Color.White with { A = 0.3f });
			foreach (var (_, global, velocity) in movers)
			{
				var at = global.Ref.Translation;
				gizmos.Axes(global.Ref.Value, 1);
				gizmos.Arrow(at, at + velocity.Ref.Value, Color.Red);
				gizmos.Sphere(at, 2, Color.Green);
			}
		})
		.InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		var pixels = Enumerable.Range(0, 10_000).Select(i => h.Pixel(i % 100, i / 100)).ToArray();
		Assert.Contains(pixels, p => p.R > 200 && p.G < 50);
		Assert.Contains(pixels, p => p.G > 200 && p.R < 50);
		Assert.Contains(pixels, p => p.B > 200 && p.R < 50);
		Assert.Contains(pixels, p => p.R > 40 && p.R == p.G && p.G == p.B);
	}

	[GpuFact]
	public void GizmoSettings()
	{
		using var h = new RenderHarness(60, 60);
		var app = h.App;
		app.GetWorld().Entity(h.Camera).Set(Msaa.Off);
		app.AddSystem((ResMut<GizmoConfigStore> store) =>
		{
			var config = store.Value.Config<PhysicsGizmos>();
			config.Line.Width = 4;                        // physical pixels, 2 unless set
			config.DepthBias = -1;                        // over what is in front of them, in 3D
			config.RenderLayers = RenderLayers.Layer(0);  // the cameras that show them

			store.Value.Config<DefaultGizmoConfigGroup>().Enabled = false;   // none of the plain Gizmos
			store.Value.Group<AabbGizmoConfigGroup>().DrawAll = true;        // the boxes of everything
		})
		.InStage(Stage.Startup).Build();
		app.AddSystem((Gizmos<PhysicsGizmos> gizmos) => gizmos.Line2d(new Vector2(-10, 0), new Vector2(10, 0), Color.Red)).InStage(Stage.Update).Build();
		app.AddSystem((Gizmos gizmos) => gizmos.Line2d(new(-10, 10), new(10, 10), Color.Green)).InStage(Stage.Update).Build();
		h.Spawn(Sprite.FromColor(Color.Black, new(10, 10)), Transform.FromXY(0, -20));
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal(4, Enumerable.Range(0, 40).Count(y => h.Pixel(30, y) != (0, 0, 0, 255)));
		Assert.Contains(Enumerable.Range(40, 20), y => h.Pixel(30, y) != (0, 0, 0, 255)); // the box of the sprite
	}

	private struct Score
	{
		public int Points;
	}

	[GpuFact]
	public void TextInTheWorld()
	{
		using var h = new RenderHarness(200, 200);
		var app = h.App;
		app.AddSystem((Commands commands, ResMut<Assets<Font>> fonts) =>
		{
			var roboto = fonts.Value.Add(Font.FromFile("Content/fonts/Roboto-Regular.ttf"));
			commands.Spawn()
				.Insert(new Text2d("Pepe") { Font = roboto, FontSize = 24, Color = Color.Green })
				.Insert(Transform.FromXYZ(0, 40, 1));

			commands.Spawn()
				.Insert(new Text2d("Three lines at most, each in the middle, that wrap where the box ends.") { Font = roboto, Justify = Justify.Center })
				.Insert(new TextBounds { Width = 150, Height = 60 })
				.Insert(Anchor.TopCenter)
				.Insert(Transform.FromXY(0, -20));

			var sign = commands.Spawn()
				.Insert(new Text2d("Press ") { Font = roboto, FontSize = 16 })
				.Insert(Transform.FromXY(0, 80));
			sign.AddChild(commands.Spawn().Insert(new Text2dSpan("Enter") { Color = Color.Red, FontSize = 24 }));
			sign.AddChild(commands.Spawn().Insert(new Text2dSpan(" to begin")));
		})
		.InStage(Stage.Startup).Build();
		app.AddSystem((Query<Data<Text2d, Read<Score>>, Changed<Score>> texts) =>
		{
			foreach (var (text, score) in texts)
				text.Ref.Value = $"{score.Ref.Value.Points} points";
		})
		.InStage(Stage.Update).Build();
		var counts = app.GetWorld().Entity().Set(new Text2d("none")).Set(new Score { Points = 3 });
		h.Frame();
		h.Frame();

		Assert.Equal("3 points", counts.Get<Text2d>().Value);
		Assert.Contains("no Font", Assert.Single(h.Errors).Error.Message); // that of the score
		bool Has(int x0, int y0, int x1, int y1, Func<(int R, int G, int B, int A), bool> of)
			=> Enumerable.Range(x0, x1 - x0).Any(x => Enumerable.Range(y0, y1 - y0).Any(y => of(h.Pixel(x, y))));
		Assert.True(Has(70, 48, 130, 72, p => p is { G: > 200, R: 0 }));
		Assert.True(Has(90, 8, 120, 32, p => p is { R: > 200, G: 0 }));
		Assert.True(Has(120, 8, 180, 32, p => p is { R: > 200, G: > 200 }));
		foreach (var top in new[] { 120, 140, 160 })
			Assert.True(Has(25, top, 175, top + 20, p => p.R > 200));
		Assert.False(Has(0, 180, 200, 200, p => p.R > 0) || Has(0, 120, 25, 200, p => p.R > 0) || Has(176, 120, 200, 200, p => p.R > 0));
	}

	[GpuFact]
	public void ColoredMesh()
	{
		using var h = new RenderHarness(120, 120);
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<ColorMaterial>> colors) =>
		{
			commands.Spawn()
				.Insert(new Mesh2d { Mesh = meshes.Value.Add(Mesh.RegularPolygon(50, 6)) })
				.Insert(new MeshMaterial2d<ColorMaterial>
				{
					Material = colors.Value.Add(new ColorMaterial { Color = Color.Red with { A = 0.5f }, AlphaMode = AlphaMode2d.Blend }),
				});
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.InRange(h.Pixel(60, 60).R, 187, 188);   // half of linear red
		Assert.Equal((0, 0, 0, 255), h.Pixel(5, 5));
	}

	private struct WaveMaterial : IMaterial2d<WaveMaterial>
	{
		public Vector4 Tint;
		public Handle<Image> Texture;
		public float Seconds;

		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.Uniform(0, Tint);          // @group(2) @binding(0) var<uniform> tint: vec4f;
			builder.Texture(1, Texture);       // @group(2) @binding(1) var image: texture_2d<f32>;
			builder.Sampler(2, Texture);       // @group(2) @binding(2) var image_sampler: sampler;
			builder.Uniform(3, Seconds);
		}
	}

	[GpuFact]
	public void MaterialWithAnImageAndTime()
	{
		using var h = new RenderHarness();
		var app = h.App.AddResource(new Time { Total = 1000 });
		var shader = h.Shaders.Add(new Shader
		{
			Source = """
				#import tinyecs::mesh2d
				@group(2) @binding(0) var<uniform> tint: vec4f;
				@group(2) @binding(1) var image: texture_2d<f32>;
				@group(2) @binding(2) var image_sampler: sampler;
				@group(2) @binding(3) var<uniform> seconds: f32;
				@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
				    return apply_alpha_mode(textureSample(image, image_sampler, in.uv) * tint * seconds);
				}
				""",
		});
		app.AddPlugin(new Material2dPlugin<WaveMaterial> { FragmentShader = shader });
		app.AddSystem((Query<View<MeshMaterial2d<WaveMaterial>>> waves, ResMut<Assets<WaveMaterial>> materials, Res<Time> time) =>
		{
			foreach (var (_, wave) in waves)
				materials.Value.GetMut(wave.Ref.Material).Seconds = time.Value.Total / 1000;
		})
		.InStage(Stage.Update).Build();
		var white = h.Images.Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
		h.Spawn(new Mesh2d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) },
			new MeshMaterial2d<WaveMaterial> { Material = app.GetResource<Assets<WaveMaterial>>().Add(new() { Tint = new(1, 0, 1, 1), Texture = white }) });

		h.Frame();
		Assert.Equal((255, 0, 255, 255), h.Pixel(32, 32));
		app.GetResource<Time>().Total = 0;
		h.Frame();
		Assert.Equal((0, 0, 0, 255), h.Pixel(32, 32));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void VertexShader()
	{
		using var h = new RenderHarness(100, 100);
		var app = h.App;
		var shaders = app.GetResource<Assets<Shader>>();
		var stripes = shaders.Add(new Shader { Source = StripeMaterial.Shader });
		var sway = shaders.Add(new Shader
		{
			Source = """
				#import tinyecs::mesh2d
				@vertex fn vertex(in: VertexInput) -> VertexOutput {
				    var moved = in;
				    moved.position.x += in.uv.y * 20.0;
				    return mesh2d_vertex(moved);
				}
				""",
		});
		app.AddPlugin(new Material2dPlugin<StripeMaterial> { FragmentShader = stripes, VertexShader = sway });
		// One stripe: the right half of the rectangle is filled.
		h.Spawn(new Mesh2d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) },
			new MeshMaterial2d<StripeMaterial> { Material = app.GetResource<Assets<StripeMaterial>>().Add(new() { Color = Color.Green, Stripes = 1 }) });
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal((0, 0, 0, 255), h.Pixel(75, 32));     // the top stays: x 50..70 is filled
		Assert.NotEqual((0, 0, 0, 255), h.Pixel(65, 32));
		Assert.NotEqual((0, 0, 0, 255), h.Pixel(85, 68));  // the bottom moved right by 20
		Assert.Equal((0, 0, 0, 255), h.Pixel(65, 68));
	}

	internal struct Stripes3d : IMaterial<Stripes3d>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color.Green.ToLinear());

		public const string Shader = """
			#import tinyecs::pbr
			@group(2) @binding(0) var<uniform> color: vec4f;

			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			    var pbr_input = pbr_input_new();
			    pbr_input.material.base_color = color * step(0.5, fract(in.uv.x * 8.0));
			    pbr_input.world_position = in.world_position;
			    pbr_input.world_normal = normalize(in.world_normal);
			    pbr_input.N = pbr_input.world_normal;
			    pbr_input.V = calculate_view(in.world_position);
			    return main_pass_post_lighting_processing(pbr_input, apply_pbr_lighting(pbr_input));
			}
			""";
	}

	private static RenderHarness New3d() => new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));

	/// <summary>The cameras of an example draw into the window: here into the image.</summary>
	private static void TwoFrames(RenderHarness h)
	{
		h.App.AddSystem((Query<Data<Camera>> cameras) =>
		{
			foreach (var (_, camera) in cameras)
				camera.Ref.Target = new() { Image = h.Target };
		})
		.InStage(Stage.First).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void BallInTheSun()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(Transform.FromXYZ(0, 2, 6).LookingAt(Vector3.Zero, Vector3.UnitY));
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Sphere(1)) })
				.Insert(new MeshMaterial3d<StandardMaterial>
				{
					Material = materials.Value.Add(new() { BaseColor = Color.Red, PerceptualRoughness = 0.3f }),
				});
			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 3000 })
				.Insert(Transform.FromXYZ(2, 4, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);

		Assert.Empty(h.Errors);
		var (lit, dark) = (h.Pixel(36, 24), h.Pixel(26, 41));
		Assert.True(lit.R > 100 && lit.R > lit.B + 50, $"{lit}");
		Assert.InRange(dark.R, 5, lit.R / 2);   // the ambient light
	}

	[GpuFact]
	public void MaterialThatIsLit()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var app = h.App;
		app.AddPlugin(new MaterialPlugin<Stripes3d> { FragmentShader = app.GetResource<Assets<Shader>>().Add(new Shader { Source = Stripes3d.Shader }) });
		var camera = h.Spawn(new Camera3d(), new Camera { Target = new() { Image = h.Target } });
		app.GetWorld().Set(camera, Transform.FromXYZ(0, 0, 3));
		app.GetWorld().Set(camera, Tonemapping.ReinhardLuminance); // bright green stays green
		h.Spawn(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(4, 4)) },
			new MeshMaterial3d<Stripes3d> { Material = app.GetResource<Assets<Stripes3d>>().Add(new()) });
		var sun = h.Spawn(new DirectionalLight { Illuminance = 3000 });
		h.Frame();

		Assert.Empty(h.Errors);
		// Each half metre is dark and then green.
		var (stripe, gap) = (h.Pixel(41, 32), h.Pixel(34, 32));
		Assert.True(stripe.G > stripe.R + 100 && Math.Abs(gap.G - gap.R) <= 1, $"{stripe}, {gap}");
		app.GetWorld().Delete(sun);
		h.Frame();
		Assert.True(h.Pixel(41, 32).G < stripe.G - 50);
	}

	private static void Add3d(RenderHarness h, Mesh mesh, StandardMaterial material, Transform at) => h.App.GetWorld().Entity().Set(at)
		.Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(mesh) })
		.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(material) });

	/// <summary>A metal ball that mirrors what is around the camera, which is at the origin.</summary>
	private static void AddMirror(RenderHarness h) => Add3d(h, Mesh.Sphere(1), new() { Metallic = 1, PerceptualRoughness = 0.1f }, Transform.FromXYZ(0, 0, -5));

	[GpuFact]
	public void SkyFromAFile()
	{
		// Blue above, green below.
		File.WriteAllBytes("Content/meadow.hdr", ImageTests.Hdr(16, 8, true, (_, y) => y < 4 ? [0, 0, 128, 129] : [0, 128, 0, 128]));
		using var h = New3d();
		var app = h.App;
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var sky = images.Value.Add(Image.FromFile("Content/meadow.hdr").PanoramaToCube());
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Skybox { Image = sky })
				.Insert(new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
			commands.InsertResource(new GlobalAmbientLight { Brightness = 0 });   // the sky does its work now
		})
		.InStage(Stage.Startup).Build();
		AddMirror(h);
		TwoFrames(h);
		File.Delete("Content/meadow.hdr");

		Assert.Equal(0, app.GetResource<GlobalAmbientLight>().Brightness);
		// The sky, and below it what the ball shows of it.
		foreach (var (x, y, isBlue) in new[] { (4, 4, true), (32, 22, true), (4, 60, false), (32, 42, false) })
		{
			var pixel = h.Pixel(x, y);
			Assert.True((isBlue ? pixel.B - pixel.G : pixel.G - pixel.B) > 40, $"{pixel} at {x}, {y}");
		}
	}

	[GpuFact]
	public void SkyOfThreeColours()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var sky = images.Value.Add(Image.HemisphericalGradient(Color.Srgb(0.1f, 0.3f, 0.8f), Color.Srgb(0.7f, 0.8f, 0.9f), Color.Srgb(0.2f, 0.15f, 0.1f)));
			commands.Spawn().Insert(new Camera3d()).Insert(new Skybox { Image = sky }).Insert(new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
		})
		.InStage(Stage.Startup).Build();
		AddMirror(h);
		TwoFrames(h);
		// The horizon, and the top of the ball, which mirrors what is high up.
		Assert.True(h.Pixel(4, 32).R > h.Pixel(4, 2).R && h.Pixel(4, 32).R > h.Pixel(4, 62).R, $"{h.Pixel(4, 2)}, {h.Pixel(4, 32)}, {h.Pixel(4, 62)}");
		Assert.True(h.Pixel(32, 21).B > h.Pixel(32, 21).R + 40, $"{h.Pixel(32, 21)}");
	}

	[GpuFact]
	public void AnAtmosphere()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Atmosphere());                                  // that of the earth
			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 130_000 })                 // the sun, before the air takes its part
				.Insert(Transform.FromXYZ(3, 4, 1).LookingAt(Vector3.Zero, Vector3.UnitY));
			commands.Spawn()
				.Insert(new Camera3d()).Insert<Hdr>().Insert(new Bloom())
				.Insert(new AtmosphereSettings())                                       // this camera sees it
				.Insert(new AtmosphereEnvironmentMapLight())                            // and is lit by the sky
				.Insert(new Exposure { Ev100 = 14 });
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		var sky = h.Pixel(32, 4);
		Assert.True(sky.B > sky.R + 20 && sky.B > 60, $"{sky}");
	}

	[GpuFact]
	public void FogInABox()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new VolumetricFog { AmbientIntensity = 0 })
				.Insert(Transform.FromXYZ(0, 1, 5));
			commands.Spawn()
				.Insert(new FogVolume { DensityFactor = 0.3f })
				.Insert(new Transform { Translation = new(0, 1, 0), Scale = new(6, 3, 6) });     // 6 metres wide and deep, 3 high
			commands.Spawn()
				.Insert(new DirectionalLight { ShadowMapsEnabled = true })
				.Insert(new VolumetricLight())
				.Insert(Transform.FromXYZ(3, 5, -4).LookingAt(Vector3.Zero, Vector3.UnitY));
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		Assert.True(h.Pixel(32, 32).R > 60, $"{h.Pixel(32, 32)}");
	}

	[GpuFact]
	public void Rectangles()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(Transform.FromXYZ(0, 5, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
			commands.InsertResource(new GlobalAmbientLight { Brightness = 0 });

			commands.Spawn()
				.Insert(new RectLight { Width = 2, Height = 1, Intensity = 200_000, Range = 10 })
				.Insert(Transform.FromXYZ(0, 3, 0).LookingAt(Vector3.Zero, Vector3.UnitZ));
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(9, 9), new(), new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2) });
		TwoFrames(h);
		Assert.True(h.Pixel(32, 32).R > 60 && h.Pixel(32, 32).R > h.Pixel(2, 2).R + 10, $"{h.Pixel(32, 32)}, {h.Pixel(2, 2)}");
	}

	[GpuFact]
	public void Rooms()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var room = images.Value.Add(Image.HemisphericalGradient(Color.Green, Color.Green, Color.Green));
			var baked = images.Value.Add(new() { Width = 1, Height = 2, ArrayLayers = 3, Data = [.. Enumerable.Repeat<byte[]>([255, 0, 0, 255], 6).SelectMany(p => p)] });
			commands.Spawn().Insert(new Camera3d()).Insert(new Transform { Translation = new(0, 1.5f, 3) });
			commands.InsertResource(new GlobalAmbientLight { Brightness = 0 });

			commands.Spawn()
				.Insert(new LightProbe { Falloff = new(0.1f) })
				.Insert(new GeneratedEnvironmentMapLight { EnvironmentMap = room })
				.Insert(new Transform { Translation = new(0, 1.5f, 0), Scale = new(6, 3, 8) });    // 6 metres wide, 3 high and 8 deep

			commands.Spawn()
				.Insert(new IrradianceVolume { Voxels = baked })       // brings a LightProbe
				.Insert(new Transform { Translation = new(0, 1.5f, 0), Scale = new(6, 3, 8) });
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(2, 4), new() { Metallic = 1, PerceptualRoughness = 0.1f }, Transform.FromXYZ(-1, 1.5f, 0));
		Add3d(h, Mesh.Rectangle(2, 4), new() { Reflectance = 0 }, Transform.FromXYZ(1, 1.5f, 0));
		TwoFrames(h);
		// The metal mirrors the room, the other one is lit by the volume.
		Assert.True(h.Pixel(16, 32).G > 100 && h.Pixel(16, 32).G > h.Pixel(16, 32).R + 50, $"{h.Pixel(16, 32)}");
		Assert.True(h.Pixel(48, 32).R > 100 && h.Pixel(48, 32).R > h.Pixel(48, 32).G + 50, $"{h.Pixel(48, 32)}");
	}

	[GpuFact]
	public void Fog()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			var haze = Color.Srgb(0.6f, 0.7f, 0.8f);
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert<Hdr>()                                                        // the clear colour goes through the tone curve too
				.Insert(new Camera { ClearColor = ClearColorConfig.Custom(haze) })    // where nothing is
				.Insert(new DistanceFog { Color = haze, Falloff = FogFalloff.FromVisibility(80) });
		})
		.InStage(Stage.Startup).Build();
		foreach (var (x, distance) in new[] { (-0.25f, 4), (0.25f, 80) })
			Add3d(h, Mesh.Cuboid(), new() { BaseColor = Color.Black, Unlit = true }, new() { Translation = new Vector3(x, 0, -1) * distance, Scale = new(distance / 4f) });
		TwoFrames(h);
		var (near, far, nothing) = (h.Pixel(12, 32).G, h.Pixel(52, 32).G, h.Pixel(32, 2).G);
		Assert.True(near < nothing - 60 && far < nothing && far > nothing - 15, $"{near}, {far}, {nothing}");
	}

	[GpuFact]
	public void LightAboveWhite()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert<Hdr>();
		})
		.InStage(Stage.Startup).Build();
		h.App.GetResource<ClearColor>().Value = Color.White;
		TwoFrames(h);
		// The tone curve is over all of the picture, the clear colour too.
		Assert.InRange(h.Pixel(32, 32).R, 100, 245);
		h.App.GetWorld().Unset<Hdr>(Only<Camera3d>(h.App));
		h.Frame();
		Assert.Equal(255, h.Pixel(32, 32).R);
	}

	[GpuFact]
	public void GlowOfALamp()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Bloom())                       // brings Hdr
				.Insert(Transform.FromXYZ(0, 0, 5));
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Sphere(0.2f)) })
				.Insert(new MeshMaterial3d<StandardMaterial>
				{
					Material = materials.Value.Add(new() { BaseColor = Color.Black, Emissive = new(20, 14, 8) }),   // 20 times as bright as white
				});
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		Assert.True(h.Pixel(32, 32).R > 240 && h.Pixel(38, 32).R > h.Pixel(2, 2).R + 10, $"{h.Pixel(32, 32)}, {h.Pixel(38, 32)}, {h.Pixel(2, 2)}");
	}

	[GpuFact]
	public void GlowIn2d()
	{
		using var h = new RenderHarness(camera: false);
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera2d()).Insert(Bloom.OldSchool).Insert(Tonemapping.TonyMcMapface);
			commands.Spawn().Insert(Sprite.FromColor(Color.Srgb(4, 2, 1), new Vector2(8, 8)));   // above 1: brighter than white
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		Assert.True(h.Pixel(32, 32).R > 220 && h.Pixel(39, 32).R > h.Pixel(2, 2).R + 20, $"{h.Pixel(32, 32)}, {h.Pixel(39, 32)}, {h.Pixel(2, 2)}");
	}

	[GpuFact]
	public void GradesColours()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new ColorGrading
				{
					Global = new() { Exposure = 0.5f, Temperature = 0.02f, PostSaturation = 0.9f },   // half a stop brighter, a little warmer and paler
					Shadows = new() { Lift = 0.01f },
					Highlights = new() { Gain = 0.9f, Contrast = 0.95f },
				})
				.Insert(DebandDither.Enabled)
				.Insert(new Camera { ClearColor = ClearColorConfig.Custom(Color.Srgb(0.5f, 0.5f, 0.5f)) });
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		var (r, g, b, _) = h.Pixel(32, 32);
		Assert.True(r > g + 5 && r > b + 5 && g > 128, $"{(r, g, b)}");
	}

	[GpuFact]
	public void GetsUsedToTheDark()
	{
		using var h = New3d();
		h.App.AddResource(new Time { Frame = 10 });
		h.App.AddSystem((Commands commands, ResMut<Assets<AutoExposureCompensationCurve>> curves) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new AutoExposure
				{
					Range = new(-6, 4),                        // what is told apart, as powers of 2: 1 is 0, and 0.25 is -2
					SpeedDarken = 2,                           // stops a second towards the dark
					CompensationCurve = curves.Value.Add(AutoExposureCompensationCurve.FromPoints(new(-6, -3), new(0, 0))),
				})
				.Insert(new Camera { ClearColor = ClearColorConfig.Custom(Color.Srgb(0.194f, 0.194f, 0.194f)) });
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		// Light of 1 / 32: 5 stops up and 2.5 down.
		var r = h.Pixel(32, 32).R;
		Assert.InRange(r, 90, 130);
	}

	[GpuFact]
	public void SmoothEdges()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(new Fxaa()).Insert(Msaa.Off);
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(2, 2), new() { Unlit = true }, new() { Translation = new(0, 0, -5), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) });
		TwoFrames(h);
		var (dark, bright) = (h.Pixel(2, 2).R, h.Pixel(32, 32).R);
		Assert.InRange(Enumerable.Range(0, 64 * 64).Count(i => h.Pixel(i % 64, i / 64).R is var r && r > dark + 10 && r < bright - 10), 30, 200);
	}

	[GpuFact]
	public void DarkCorners()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(Msaa.Off)                                  // with several samples it is left out
				.Insert(new ScreenSpaceAmbientOcclusion());
		})
		.InStage(Stage.Startup).Build();
		h.App.GetResource<GlobalAmbientLight>().Brightness = 1000;
		// In white, light goes to and fro between the two, and little is lost.
		Add3d(h, Mesh.Rectangle(20, 20), Color.Srgb(0.5f, 0.5f, 0.5f), Transform.FromXYZ(0, 0, -6));
		Add3d(h, Mesh.Plane3d(20, 20), Color.Srgb(0.5f, 0.5f, 0.5f), Transform.FromXYZ(0, -1, 0));
		TwoFrames(h);
		// High on the wall, and just above the floor.
		Assert.True(h.Pixel(32, 10).R > h.Pixel(32, 43).R + 5, $"{h.Pixel(32, 10)}, {h.Pixel(32, 43)}");
	}

	[GpuFact]
	public void PicturesThatLieOnTheGround()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			var (sign, crack) = (images.Value.Add(Image.FromPixels(1, 1, [255, 0, 0, 255])), images.Value.Add(Image.FromPixels(1, 1, [0, 0, 255, 255])));
			// Shines through a box of a metre each way, along its -Z: here down onto the ground.
			commands.Spawn()
				.Insert(new ClusteredDecal { BaseColorTexture = sign })
				.Insert(new Transform { Translation = new(-1, 0, 0), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Scale = new(2) });

			// A square of a metre that faces up, laid over what is under it.
			commands.Spawn()
				.Insert(new ForwardDecal())
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { BaseColorTexture = crack, DepthFadeFactor = 1 }) })
				.Insert(new Transform { Translation = new(1, 0.1f, 0), Scale = new(2) });

			commands.Spawn().Insert(new Camera3d()).Insert(Transform.FromXYZ(0, 5, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) }).Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new()) });
			commands.InsertResource(new GlobalAmbientLight { Brightness = 1000 });
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		h.Frame();
		var ((r, _, b, _), (r2, _, b2, _), ground) = (h.Pixel(16, 32), h.Pixel(48, 32), h.Pixel(32, 4));
		Assert.True(r > b + 80 && b2 > r2 + 80 && ground.R == ground.B, $"{(r, b)} {(r2, b2)} {ground}");
	}

	[GpuFact]
	public void MirrorsThePicture()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(Msaa.Off)                                  // with several samples it is left out
				.Insert(new ScreenSpaceReflections());
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { Metallic = 1, PerceptualRoughness = 0.15f }) })
				.Insert(Transform.FromXYZ(0, -1, 0));
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Rectangle(20, 20)) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { BaseColor = Color.Black, Emissive = new(0, 1, 0) }) })
				.Insert(Transform.FromXYZ(0, 0, -6));
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		h.Frame();
		var (r, g, _, _) = h.Pixel(32, 48);
		Assert.True(g > r + 50, $"{(r, g)}");
	}

	[GpuFact]
	public void PutsWhatIsTransparentInOrder()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(Msaa.Off)                                  // with several samples it is left out
				.Insert(new OrderIndependentTransparencySettings());
		})
		.InStage(Stage.Startup).Build();
		foreach (var (color, turned) in new[] { (Color.Red, 0.6f), (Color.Green, -0.6f) })
			Add3d(h, Mesh.Rectangle(3, 3), new() { BaseColor = color with { A = 0.5f }, Unlit = true, AlphaMode = AlphaMode.Blend }, new() { Translation = new(0, 0, -5), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned) });
		TwoFrames(h);
		var ((r, g, _, _), (r2, g2, _, _)) = (h.Pixel(26, 32), h.Pixel(38, 32));
		Assert.True(r > g + 15 && g2 > r2 + 15, $"{(r, g)} {(r2, g2)}");
	}

	[GpuFact]
	public void FaultsOfALens()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new ChromaticAberration { Intensity = 0.05f })
				.Insert(new LensDistortion { Intensity = 0.3f, Scale = 1.1f })
				.Insert(new Vignette { Radius = 0.9f, Color = Color.Srgb(0.2f, 0, 0) });
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(9, 9), new() { Unlit = true }, Transform.FromXYZ(0, 0, -5));
		TwoFrames(h);
		var (middle, corner) = (h.Pixel(32, 32), h.Pixel(1, 1));
		Assert.True(middle.G > 180 && corner.G < middle.G - 60 && corner.R > corner.G, $"{middle} {corner}");
	}

	[GpuFact]
	public void SmoothByShapeAndSharp()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(Msaa.Off)
				.Insert(new Smaa { Preset = SmaaPreset.High })
				.Insert(new ContrastAdaptiveSharpening { SharpeningStrength = 0.4f });
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(2, 2), new() { Unlit = true }, new() { Translation = new(0, 0, -5), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) });
		TwoFrames(h);
		var (dark, bright) = (h.Pixel(2, 2).R, h.Pixel(32, 32).R);
		Assert.InRange(Enumerable.Range(0, 64 * 64).Count(i => h.Pixel(i % 64, i / 64).R is var r && r > dark + 10 && r < bright - 10), 30, 200);
	}

	[GpuFact]
	public void SmoothOverTime()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(Msaa.Off).Insert(new TemporalAntiAliasing());
		})
		.InStage(Stage.Startup).Build();
		Add3d(h, Mesh.Rectangle(2, 2), new() { Unlit = true }, new() { Translation = new(0, 0, -5), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f) });
		TwoFrames(h);
		for (var i = 0; i < 20; i++)
			h.Frame();
		var (dark, bright) = (h.Pixel(2, 2).R, h.Pixel(32, 32).R);
		Assert.InRange(Enumerable.Range(0, 64 * 64).Count(i => h.Pixel(i % 64, i / 64).R is var r && r > dark + 10 && r < bright - 10), 30, 200);
	}

	/// <summary>How many pixels of the middle row are neither dark nor bright.</summary>
	private static int BetweenDarkAndBright(RenderHarness h)
	{
		var row = Enumerable.Range(0, 64).Select(x => h.Pixel(x, 32).R).ToArray();
		return row.Count(r => r > row.Min() + 10 && r < row.Max() - 10);
	}

	[GpuFact]
	public void SmearedByMotion()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(new MotionBlur { ShutterAngle = 0.5f, Samples = 4 });
		})
		.InStage(Stage.Startup).Build();
		var thing = h.App.GetWorld().Entity().Set(Transform.FromXYZ(-0.5f, 0, -5)).Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(1.5f, 2)) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { Unlit = true }) });
		TwoFrames(h);
		Assert.InRange(BetweenDarkAndBright(h), 0, 2);
		thing.Get<Transform>().Translation.X += 0.8f;
		h.Frame();
		Assert.InRange(BetweenDarkAndBright(h), 3, 20);
	}

	[GpuFact]
	public void SharpWhereTheLensLooks()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new DepthOfField { FocalDistance = 2, ApertureFStops = 1 / 8f });   // sharp 2 metres away
		})
		.InStage(Stage.Startup).Build();
		// The one on the left is 2 metres away, the other 20.
		Add3d(h, Mesh.Rectangle(0.4f, 0.4f), new() { Unlit = true }, Transform.FromXYZ(-0.4f, 0, -2));
		Add3d(h, Mesh.Rectangle(4, 4), new() { Unlit = true }, Transform.FromXYZ(4, 0, -20));
		TwoFrames(h);
		// Just within the left edge of each, and in its middle.
		Assert.InRange(h.Pixel(10, 32).R, h.Pixel(16, 32).R - 2, 255);
		Assert.InRange(h.Pixel(40, 32).R, 0, h.Pixel(47, 32).R - 20);
	}

	// Stripes3d with a mask.
	private struct Slats : IMaterial<Slats>
	{
		public readonly AlphaMode AlphaMode => AlphaMode.Mask(0.5f);

		public readonly void Bind(ref BindGroupBuilder builder) => builder.Uniform(0, Color.Green.ToLinear());

		public const string Prepass = """
			#import tinyecs::mesh3d

			@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
			    prepass_alpha_discard(vec4f(1, 1, 1, step(0.5, fract(in.uv.x * 8.0))));
			    return tinyecs_prepass_output(in, in.world_normal);
			}
			""";
	}

	[GpuFact]
	public void PaintAndBrushedMetal()
	{
		using var h = New3d();
		var world = h.App.GetWorld();
		EntityView shown = default;
		Handle<StandardMaterial> metal = default;
		h.App.AddSystem((ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			var paint = materials.Value.Add(new()
			{
				BaseColor = Color.Srgb(0.5f, 0, 0), PerceptualRoughness = 0.6f,
				Clearcoat = 1, ClearcoatPerceptualRoughness = 0.1f,
			});
			var ball = Mesh.UvSphere(1);
			ball.GenerateTangents();                       // or its highlight is round, which is reported
			var pan = materials.Value.Add(new() { Metallic = 1, PerceptualRoughness = 0.4f, AnisotropyStrength = 0.8f });

			shown = world.Entity().Set(new Transform { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2) }).Set(new Mesh3d { Mesh = meshes.Value.Add(ball) }).Set(new MeshMaterial3d<StandardMaterial> { Material = paint });
			metal = pan;
		})
		.InStage(Stage.Startup).SingleThreaded().Build();
		world.Entity().Set(new Camera3d()).Set(Transform.FromXYZ(0, 0, 3));
		world.Entity().Set(new DirectionalLight { Illuminance = 3000 }).Set(Transform.FromXYZ(0, 0, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
		TwoFrames(h);
		// A white highlight on red.
		Assert.True(h.Pixel(32, 32).G > 200 && h.Pixel(40, 32).R > 2 * h.Pixel(40, 32).G, $"{h.Pixel(32, 32)}, {h.Pixel(40, 32)}");
		shown.Set(new MeshMaterial3d<StandardMaterial> { Material = metal });
		h.Frame();
		// Drawn out along the tangent, which goes around the ball, whose poles are above and below.
		Assert.True(h.Pixel(44, 32).R > h.Pixel(32, 44).R + 30, $"{h.Pixel(44, 32)}, {h.Pixel(32, 44)}");
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void Lightmaps()
	{
		using var h = New3d();
		var world = h.App.GetWorld();
		Handle<Image> baked = h.Images.Add(Image.FromPixels(1, 1, [200, 150, 100, 255], ImageFormat.Rgba8Unorm));
		var plaster = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { LightmapExposure = 1000 });
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes) =>
		{
			var wall = Mesh.Rectangle(4, 3);
			wall.Uvs1 = [new(1, 0), new(0, 0), new(0, 1), new(1, 1)];       // no two places of the surface have the same
			commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(wall) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = plaster })
				.Insert(new Lightmap { Image = baked, UvRect = new() { Min = new(0, 0), Max = new(0.5f, 0.5f) } });
		})
		.InStage(Stage.Startup).Build();
		world.Entity().Set(new Camera3d()).Set(Transform.FromXYZ(0, 0, 3)).Set(new Camera { Target = new() { Image = h.Target } });
		h.App.GetResource<GlobalAmbientLight>().Brightness = 0;
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		var (r, g, b, _) = h.Pixel(32, 32);
		Assert.True(r > g && g > b && b > 50, $"{(r, g, b)}");
	}

	[GpuFact]
	public void GlassAndLeaves()
	{
		using var h = New3d();
		var world = h.App.GetWorld();
		Handle<StandardMaterial> seen = default;
		h.App.AddSystem((ResMut<Assets<StandardMaterial>> materials) =>
		{
			var glass = materials.Value.Add(new()
			{
				SpecularTransmission = 1, PerceptualRoughness = 0,
				Thickness = 1,                                 // it bends what is behind it
				AttenuationColor = Color.Srgb(0.2f, 0.9f, 0.5f), AttenuationDistance = 2,
			});
			var leaf = materials.Value.Add(new() { BaseColor = Color.Srgb(0.3f, 0.7f, 0.2f), DiffuseTransmission = 0.6f });

			seen = leaf;
			world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(1, 1)) }).Set(new MeshMaterial3d<StandardMaterial> { Material = glass });
		})
		.InStage(Stage.Startup).SingleThreaded().Build();
		var camera = world.Entity().Set(new Camera3d()).Set(Transform.FromXYZ(0, 0, 3)).ID;
		var behind = world.Entity().Set(Transform.FromXYZ(0, 0, -1)).Set(new Mesh3d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(20, 20)) })
			.Set(new MeshMaterial3d<StandardMaterial> { Material = h.App.GetResource<Assets<StandardMaterial>>().Add(new() { Unlit = true }) });
		h.App.AddSystem((Commands commands) =>
		{
			commands.Entity(camera).Insert(new ScreenSpaceTransmission { Steps = 2, Quality = ScreenSpaceTransmissionQuality.High });
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		// White behind green glass.
		var (r, g, b, _) = h.Pixel(32, 32);
		Assert.True(g > b + 20 && b > r + 20, $"{(r, g, b)}");

		// With the sun behind it.
		behind.Set(new MeshMaterial3d<StandardMaterial> { Material = seen });
		world.Entity().Set(new DirectionalLight { Illuminance = 5000 }).Set(Transform.FromXYZ(0, 1, -3).LookingAt(Vector3.Zero, Vector3.UnitY));
		h.Frame();
		Assert.True(h.Pixel(3, 3).G > 100, $"{h.Pixel(3, 3)}");
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void Bricks()
	{
		using var h = New3d();
		Handle<Image> Pixels(params byte[] pixels) => h.Images.Add(Image.FromPixels(pixels.Length / 4, 1, pixels, ImageFormat.Rgba8Unorm));
		var (colors, normals, depths) = (Pixels(255, 0, 0, 255, 0, 255, 0, 255), Pixels(128, 128, 255, 255), Pixels(255, 0, 0, 255));
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			var bricks = materials.Value.Add(new()
			{
				BaseColorTexture = colors, NormalMapTexture = normals,
				DepthMap = depths,                             // black is the front, white 0.05 deep
				ParallaxDepthScale = 0.05f,
			});
			var wall = Mesh.Rectangle(4, 4);
			wall.GenerateTangents();
			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(wall) }).Insert(new MeshMaterial3d<StandardMaterial> { Material = bricks });
			commands.Spawn().Insert(new Camera3d()).Insert(Transform.FromXYZ(3, 0, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
			commands.Spawn().Insert(new DirectionalLight { Illuminance = 3000 }).Insert(Transform.FromXYZ(3, 0, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);
		// Red and green meet in the middle, 0.2 farther behind than the wall: seen from the right that is to the right.
		int Edge() => Enumerable.Range(0, 64).First(x => h.Pixel(x, 32) is var (r, g, _, _) && g > r && g > 60);
		var deep = Edge();
		h.App.GetResource<Assets<StandardMaterial>>().GetMut(new(0, 1)).ParallaxDepthScale = 0;
		h.Frame();
		Assert.InRange(deep - Edge(), 1, 5);
	}

	[GpuFact]
	public void LampsSeenFromAbove()
	{
		using var h = New3d();
		var app = h.App;
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(ClusterConfig.FixedZ(zSlices: 4))      // instead of 24
				.Insert(Transform.FromXYZ(0, 40, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));

			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(60, 60)) }).Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new()) });
			for (var i = 0; i < 100; i++)
				commands.Spawn().Insert(new PointLight { Range = 3 }).Insert(Transform.FromXYZ(i % 10 * 8 - 36, 2, i / 10 * 8 - 36));
		})
		.InStage(Stage.Startup).Build();
		TwoFrames(h);

		// 1.9 pixels for a metre: under the lamp at (4, 4), and between four of them.
		Assert.True(h.Pixel(39, 39).R > h.Pixel(32, 32).R + 60, $"{h.Pixel(39, 39)}, {h.Pixel(32, 32)}");
		var few = h.Render.ReadImage(h.Target);
		app.GetWorld().Get<ClusterConfig>(Only<Camera3d>(app)) = new();
		h.Frame();
		Assert.All(few.Zip(h.Render.ReadImage(h.Target)), pair => Assert.InRange(pair.First - pair.Second, -1, 1));
	}

	[GpuFact]
	public void ShadowsOnTheFloor()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var app = h.App;
		var shaders = app.GetResource<Assets<Shader>>();
		app.AddPlugin(new MaterialPlugin<Slats>
		{
			FragmentShader = shaders.Add(new Shader { Source = Stripes3d.Shader }),
			PrepassFragmentShader = shaders.Add(new Shader { Source = Slats.Prepass }),
		});
		app.GetResource<DirectionalLightShadowMap>().Size = 4096;   // sharper than with 2048
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials, ResMut<Assets<Slats>> slats) =>
		{
			commands.Spawn()
				.Insert(new DirectionalLight { Illuminance = 3000, ShadowMapsEnabled = true })
				.Insert(new CascadeShadowConfigBuilder { MaximumDistance = 60 }.Build())
				.Insert(Transform.FromXYZ(2, 4, 3).LookingAt(Vector3.Zero, Vector3.UnitY));

			// The blur brings a prepass, so the slats are drawn in one too.
			commands.Spawn().Insert(new Camera3d()).Insert(new MotionBlur()).Insert(new Camera { Target = new() { Image = h.Target } })
				.Insert(Transform.FromXYZ(0, 6, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) }).Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new()) });
			// 2 m above the floor: its shadow is 1 m to the left and 1.5 m up the picture.
			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(2, 1)) }).Insert(new MeshMaterial3d<Slats> { Material = slats.Value.Add(new()) })
				.Insert(Transform.FromXYZ(1, 2, 1.8f));
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal([10f, 60f], (float[])[app.GetWorld().Get<CascadeShadowConfig>(Only<DirectionalLight>(app)).Bounds[0], app.GetWorld().Get<CascadeShadowConfig>(Only<DirectionalLight>(app)).Bounds[^1]]);
		// Eight slats of 12 cm and their gaps, 3 pixels each.
		var row = Enumerable.Range(20, 24).Select(x => h.Pixel(x, 35).R).ToArray();
		var changes = row.Zip(row[1..]).Count(pair => pair.First > 100 != pair.Second > 100);
		Assert.True(changes > 8, string.Join(' ', row));
	}

	[GpuFact]
	public void ShadowsOfALamp()
	{
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		var app = h.App;
		app.GetResource<PointLightShadowMap>().Size = 2048;         // sharper than with 1024
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new PointLight { Range = 8, ShadowMapsEnabled = true })
				.Insert(Transform.FromXYZ(0, 3, 0));

			commands.Spawn().Insert(new Camera3d()).Insert(new Camera { Target = new() { Image = h.Target } })
				.Insert(Transform.FromXYZ(0, 10, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
			var material = materials.Value.Add(new());
			commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) }).Insert(new MeshMaterial3d<StandardMaterial> { Material = material });
			// To the left and right of it, 1 m high: their shadows are half as far away again.
			var cube = meshes.Value.Add(Mesh.Cuboid(0.4f, 0.4f, 0.4f));
			foreach (var x in new[] { -2f, 2 })
				commands.Spawn().Insert(new Mesh3d { Mesh = cube }).Insert(new MeshMaterial3d<StandardMaterial> { Material = material }).Insert(Transform.FromXYZ(x, 1, 0));
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		// 7.7 pixels for a metre.
		Assert.All([9, 54], x => Assert.True(h.Pixel(x, 32).R + 60 < h.Pixel(x, 55).R, $"{h.Pixel(x, 32)} at {x}, {h.Pixel(x, 55)} beside it"));
	}

	[Fact]
	public void Models()
	{
		using var file = new GltfBuilder();
		file.Mesh($"\"POSITION\":{file.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))}");
		file.Nodes.Add("""{"mesh":0}""");
		File.Move(file.WriteGlb(), "Content/tree.glb", true);
		using var h = new RenderHarness(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var app = h.App;

		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var tree = gltf.Load("Content/tree.glb");
			foreach (var warning in tree.Warnings)
				Console.WriteLine(warning);
			tree.Spawn(commands).Insert(Transform.FromXYZ(-2, 0, 0));
			tree.Spawn(commands).Insert(Transform.FromXYZ(2, 0, 0) with { Scale = new(1.5f) });
			commands.InsertResource(tree);    // to spawn more of it, and to unload it
		})
		.InStage(Stage.Startup).Build();
		app.AddSystem((GltfLoader gltf, Res<Gltf.Gltf> tree) => gltf.Unload(tree.Value)).InStage(Stage.Last).Build();
		app.Update();
		File.Delete("Content/tree.glb");

		List<float> places = [];
		foreach (var (_, global) in app.GetWorld().Query<Data<GlobalTransform>, With<Mesh3d>>())
			places.Add(global.Ref.Translation.X);
		Assert.Equal([-2, 2], places.Order());
		Assert.Equal(0, app.GetResource<Assets<Mesh>>().Count);
		Assert.Empty(h.Errors);
	}

	/// <summary>A fox whose hips are at an X of their own in each animation: 1 in "Walk", 3 in "Run", 7 in "Limp" and 5 in "Jump", which takes half a second. "Walk" holds its head too.</summary>
	private static void WriteFox()
	{
		using var file = new GltfBuilder();
		file.Nodes.Add("""{"name":"Hips","children":[1]}""");
		file.Nodes.Add("""{"name":"Head"}""");
		foreach (var (name, x, seconds) in new[] { ("Walk", 1f, 1f), ("Run", 3, 1), ("Limp", 7, 1), ("Jump", 5, 0.5f) })
		{
			var times = file.Floats(0, seconds);
			var head = name != "Walk" ? ("", "") : ($",{{\"input\":{times},\"output\":{file.Floats(Quaternion.Identity, Quaternion.Identity)}}}", ",{\"sampler\":1,\"target\":{\"node\":1,\"path\":\"rotation\"}}");
			file.Animations.Add($"{{\"name\":\"{name}\",\"samplers\":[{{\"input\":{times},\"output\":{file.Floats<Vector3>(new(x, 0, 0), new(x, 0, 0))}}}{head.Item1}],"
				+ $"\"channels\":[{{\"sampler\":0,\"target\":{{\"node\":0,\"path\":\"translation\"}}}}{head.Item2}]}}");
		}
		File.Move(file.WriteGlb(), "Content/fox.glb", true);
	}

	private static RenderHarness NewAnimated() => new(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new AnimationPlugin()), device: new BlankDevice());

	private static ulong Named(App app, string name)
	{
		foreach (var (entity, given) in app.GetWorld().Query<Data<GltfName>>())
			if (given.Ref.Value == name)
				return entity.Ref;
		throw new InvalidOperationException(name);
	}

	/// <summary>Where its hips are after a frame of so many seconds.</summary>
	private static float XOfHips(App app, float seconds)
	{
		app.GetResource<Time>().Frame = seconds;
		app.Update();
		return app.GetWorld().Get<Transform>(Named(app, "Hips")).Translation.X;
	}

	[Fact]
	public void FoxThatWalksRunsAndJumps()
	{
		WriteFox();
		using var h = NewAnimated();
		var app = h.App;
		var keyboard = new KeyboardInput();
		app.AddResource(keyboard);

		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var fox = gltf.Load("Content/fox.glb");
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, fox.Animation("Walk"), TimeSpan.Zero).Repeat();
			fox.Spawn(commands).Insert(player).Insert(transitions).Insert(new Fox());
			commands.InsertResource(fox);
		})
		.InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf.Gltf> fox) =>
		{
			foreach (var (player, transitions) in foxes)
				transitions.Ref.Play(ref player.Ref, fox.Value.Animation("Run"), TimeSpan.FromSeconds(0.25)).Repeat();
		})
		.InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.R)).Build();

		app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf.Gltf> fox) =>
		{
			foreach (var (player, transitions) in foxes)
				if (player.Ref.AllFinished)
					transitions.Ref.Play(ref player.Ref, fox.Value.Animation("Walk"), TimeSpan.FromSeconds(0.2)).Repeat();
		})
		.InStage(Stage.Update).Build();

		Assert.Equal(1, XOfHips(app, 0));
		File.Delete("Content/fox.glb");
		var gltf = app.GetResource<Gltf.Gltf>();
		Assert.Empty(gltf.Warnings);
		Assert.Equal(gltf.Animation("Walk"), gltf.Animation(0));

		// Halfway through the fade, and at its end.
		keyboard.SetSnapshot([KeyCode.R]);
		keyboard.Update(0);
		Assert.Equal(2, XOfHips(app, 0.125f), 1e-4f);
		keyboard.SetSnapshot([]);
		keyboard.Update(0);
		Assert.Equal(3, XOfHips(app, 0.125f), 1e-4f);

		var root = Only<Fox>(app);
		h.Get<AnimationTransitions>(root).Play(ref h.Get<AnimationPlayer>(root), gltf.Animation("Jump"), TimeSpan.Zero);
		Assert.Equal(5, XOfHips(app, 0.5f), 1e-4f);
		Assert.Equal(3, XOfHips(app, 0.1f), 1e-4f);
		Assert.Equal(1, XOfHips(app, 0.1f), 1e-4f);
		Assert.False(h.Get<AnimationPlayer>(root).IsPlaying(gltf.Animation("Jump")));

		// Run is pressed while it jumps, which ends while it fades out.
		h.Get<AnimationTransitions>(root).Play(ref h.Get<AnimationPlayer>(root), gltf.Animation("Jump"), TimeSpan.Zero);
		Assert.Equal(5, XOfHips(app, 0.4f), 1e-4f);
		keyboard.SetSnapshot([KeyCode.R]);
		keyboard.Update(0);
		Assert.Equal(5 * 0.2f + 3 * 0.8f, XOfHips(app, 0.2f), 1e-4f);
		keyboard.SetSnapshot([]);
		keyboard.Update(0);
		for (var i = 0; i < 5; i++)
			Assert.Equal(3, XOfHips(app, 0.1f), 1e-4f);
		Assert.False(h.Get<AnimationPlayer>(root).IsPlaying(gltf.Animation("Walk")));
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void FoxThatJumpsBesideWhatRepeats()
	{
		WriteFox();
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var fox = gltf.Load("Content/fox.glb");
			AnimationPlayer player = new();
			AnimationTransitions transitions = new();
			transitions.Play(ref player, fox.Animation("Jump"), TimeSpan.Zero);
			// It never ends, and moves nothing here.
			player.Play(fox.Animation("Limp")).Repeat().SetWeight(0);
			fox.Spawn(commands).Insert(player).Insert(transitions).Insert(new Fox());
			commands.InsertResource(fox);
		})
		.InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf.Gltf> fox) =>
		{
			var (walk, run, jump) = (fox.Value.Animation("Walk"), fox.Value.Animation("Run"), fox.Value.Animation("Jump"));
			foreach (var (player, transitions) in foxes)
				if (player.Ref.Animation(jump)?.IsFinished == true && !player.Ref.IsPlaying(walk) && !player.Ref.IsPlaying(run))
					transitions.Ref.Play(ref player.Ref, walk, TimeSpan.FromSeconds(0.2)).Repeat();
		})
		.InStage(Stage.Update).Build();

		Assert.Equal(5, XOfHips(app, 0.5f), 1e-4f);
		File.Delete("Content/fox.glb");
		Assert.Equal(3, XOfHips(app, 0.1f), 1e-4f);
		Assert.Equal(1, XOfHips(app, 0.1f), 1e-4f);
		// It was started once: it does not stand at its beginning while the jump fades out.
		var root = Only<Fox>(app);
		Assert.Equal(0.2f, h.Get<AnimationPlayer>(root).Animation(app.GetResource<Gltf.Gltf>().Animation("Walk"))!.SeekTime, 1e-4f);
		Assert.False(h.Get<AnimationPlayer>(root).AllFinished);

		// A run that is started shortly before the jump ends goes on, though that ends while it fades out.
		var gltf = app.GetResource<Gltf.Gltf>();
		ActiveAnimation Start(string name, double fade) =>
			h.Get<AnimationTransitions>(root).Play(ref h.Get<AnimationPlayer>(root), gltf.Animation(name), TimeSpan.FromSeconds(fade));
		Start("Jump", 0);
		Assert.Equal(5, XOfHips(app, 0.4f), 1e-4f);
		Start("Run", 0.25).Repeat();
		Assert.Equal(5 * 0.6f + 3 * 0.4f, XOfHips(app, 0.1f), 1e-4f);
		Assert.True(h.Get<AnimationPlayer>(root).Animation(gltf.Animation("Jump"))!.IsFinished);
		Assert.Equal(5 * 0.2f + 3 * 0.8f, XOfHips(app, 0.1f), 1e-4f);
		for (var i = 0; i < 5; i++)
			Assert.Equal(3, XOfHips(app, 0.1f), 1e-4f);

		// So does one that is started a frame after the walk: that is gone before the jump is.
		Start("Jump", 0);
		Assert.Equal(5, XOfHips(app, 0.5f), 1e-4f);
		Assert.Equal(5 * 0.95f + 1 * 0.05f, XOfHips(app, 0.01f), 1e-4f);
		Start("Run", 0.25).Repeat();
		Assert.Equal(5 * 0.85f + 3 * 0.15f, XOfHips(app, 0.02f), 1e-4f);
		Assert.False(h.Get<AnimationPlayer>(root).IsPlaying(gltf.Animation("Walk")));
		Assert.True(h.Get<AnimationPlayer>(root).Animation(gltf.Animation("Jump"))!.IsFinished);
		Assert.Equal(5 * 0.35f + 3 * 0.65f, XOfHips(app, 0.1f), 1e-4f);
		for (var i = 0; i < 5; i++)
			Assert.Equal(3, XOfHips(app, 0.1f), 1e-4f);
	}

	/// <summary>Writes a knight whose hips, right arm and right hand, each below the one before, go from one X to another in each animation, in a second.</summary>
	private static void WriteKnight(string path, params (string Name, (int Node, float From, float To)[] Moves)[] animations)
	{
		using var file = new GltfBuilder();
		file.Nodes.AddRange(["""{"name":"Hips","children":[1]}""", """{"name":"RightArm","children":[2]}""", """{"name":"RightHand"}"""]);
		foreach (var (name, moves) in animations)
			file.AddMoves(name, moves);
		File.Move(file.WriteGlb(), path, true);
	}

	/// <summary>Where its hips, its right arm and its right hand are after a frame of so many seconds.</summary>
	private static void KnightIsAt(App app, float seconds, float hips, float arm, float hand)
	{
		Assert.Equal(hips, XOfHips(app, seconds), 1e-4f);
		Assert.Equal(arm, app.GetWorld().Get<Transform>(Named(app, "RightArm")).Translation.X, 1e-4f);
		Assert.Equal(hand, app.GetWorld().Get<Transform>(Named(app, "RightHand")).Translation.X, 1e-4f);
	}

	// The knight has no animations of its own, or one of its arm alone.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AnimationsFromAnotherFile(bool nods)
	{
		WriteKnight("Content/knight.glb", nods ? [("Nod", [(1, 3, 3)])] : []);
		WriteKnight("Content/walk.glb", ("mixamo.com", [(0, 0, 4), (1, 0, 8), (2, 0, 2)]));
		WriteKnight("Content/moves.glb", ("Jump", [(0, 5, 5)]), ("Climb", [(2, 6, 6)]));
		using var h = NewAnimated();
		var app = h.App;

		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var knight = gltf.Load("Content/knight.glb");
			gltf.LoadAnimations("Content/walk.glb", knight, "Walk");   // one animation, and what to call it
			gltf.LoadAnimations("Content/moves.glb", knight);          // several, with the names of the file
			foreach (var warning in knight.Warnings)
				Console.WriteLine(warning);

			AnimationPlayer player = new();
			player.Play(knight.Animation("Walk")).Repeat();
			knight.Spawn(commands).Insert(player);
			commands.InsertResource(knight);
		})
		.InStage(Stage.Startup).Build();

		foreach (var time in new[] { 0.25f, 0.5f, 0.75f })
			KnightIsAt(app, 0.25f, 4 * time, 8 * time, 2 * time);
		foreach (var file in new[] { "knight", "walk", "moves" })
			File.Delete($"Content/{file}.glb");
		var knight = app.GetResource<Gltf.Gltf>();
		Assert.Empty(knight.Warnings);
		Assert.Equal([.. nods ? ["Nod"] : (string[])[], "Walk", "Jump", "Climb"], knight.Animations.Select(animation => animation.Name));
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void KnightThatWavesWithItsArm()
	{
		WriteKnight("Content/knight.glb", ("Walk", [(0, 1, 1), (1, 2, 2), (2, 3, 3)]), ("Wave", [(0, 10, 10), (1, 20, 20), (2, 30, 30)]));
		using var h = NewAnimated();
		var app = h.App;

		app.AddSystem((Commands commands, GltfLoader gltf, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var knight = gltf.Load("Content/knight.glb");

			const int Arm = 0, Rest = 1;
			var graph = graphs.Value.GetMut(knight.AnimationGraph!.Value);
			var arm = knight.Targets("RightArm");   // the node with this name, and all below it
			foreach (var target in knight.Targets())
				graph.AddTargetToMaskGroup(target, arm.Contains(target) ? Arm : Rest);
			graph.SetMask(knight.Animation("Walk"), Arm);    // walks with all but the arm
			graph.SetMask(knight.Animation("Wave"), Rest);   // waves with the arm alone

			AnimationPlayer player = new();
			player.Play(knight.Animation("Walk")).Repeat();
			player.Play(knight.Animation("Wave")).Repeat();
			knight.Spawn(commands).Insert(player).Insert(new Waving { IsOn = true });
			commands.InsertResource(knight);
		})
		.InStage(Stage.Startup).Build();
		KnightIsAt(app, 0.1f, 1, 20, 30);
		File.Delete("Content/knight.glb");

		// The other way: the walk has the arm too.
		var knight = app.GetResource<Gltf.Gltf>();
		app.GetResource<Assets<AnimationGraph>>().GetMut(knight.AnimationGraph!.Value).SetMask(knight.Animation("Walk"));
		app.AddSystem((Query<Data<AnimationPlayer, Waving>> knights, Res<Gltf.Gltf> knight, Res<Time> time) =>
		{
			foreach (var (player, waving) in knights)
			{
				// The share of the wave: from 0 to 1 in 0.4 seconds, or back.
				var step = time.Value.Frame / 0.4f;
				waving.Ref.Share = Math.Clamp(waving.Ref.Share + (waving.Ref.IsOn ? step : -step), 0, 0.99f);
				player.Ref.Animation(knight.Value.Animation("Wave"))?.SetWeight(waving.Ref.Share / (1 - waving.Ref.Share));
			}
		})
		.InStage(Stage.Update).Build();
		// The share after each frame.
		foreach (var share in new[] { 0.25f, 0.5f, 0.75f, 0.99f, 0.99f })
			KnightIsAt(app, 0.1f, 1, 2 + share * 18, 3 + share * 27);
		h.Get<Waving>(Only<Waving>(app)).IsOn = false;
		foreach (var share in new[] { 0.74f, 0.49f, 0.24f, 0, 0 })
			KnightIsAt(app, 0.1f, 1, 2 + share * 18, 3 + share * 27);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void KnightThatBreathesAndLeans()
	{
		WriteKnight("Content/knight.glb", ("Walk", [(0, 0, 4), (1, 2, 2)]), ("Run", [(0, 0, 8), (1, 2, 2)]), ("Breathe", [(1, 5, 7)]), ("Stand", [(1, 6, 6)]), ("Lean", [(1, 9, 9)]));
		using var h = NewAnimated();
		var app = h.App;

		app.AddSystem((Commands commands, GltfLoader gltf, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var knight = gltf.Load("Content/knight.glb");

			var graph = new AnimationGraph();
			var body = graph.AddAdditiveBlend(1, graph.Root);
			var moves = graph.AddBlend(1, body);                             // the first child is what is added to
			var walk = graph.AddClip(knight.Clip("Walk"), 1, moves);
			var run = graph.AddClip(knight.Clip("Run"), 1, moves);
			var breathe = graph.AddClip(knight.Clip("Breathe"), 0.5f, body); // half as deep

			var lean = clips.Value.GetMut(knight.Clip("Lean")).RelativeTo(clips.Value.GetMut(knight.Clip("Stand")));
			var leaning = graph.AddClip(clips.Value.Add(lean), 1, body);

			AnimationPlayer player = new();
			foreach (var node in new[] { walk, run, breathe, leaning })
				player.Play(node).Repeat();
			knight.Spawn(commands).Insert(player).Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) });
		})
		.InStage(Stage.Startup).Build();
		// Nothing moves the hand. Breathing goes 2 up in a second, and leaning is 3 from standing.
		KnightIsAt(app, 0.25f, (1 + 2) / 2f, 2 + 0.5f * 0.5f + 3, 0);
		KnightIsAt(app, 0.25f, (2 + 4) / 2f, 2 + 0.5f * 1 + 3, 0);
		File.Delete("Content/knight.glb");
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void StepsThatRaiseDust()
	{
		WriteKnight("Content/knight.glb", ("Walk", [(0, 0, 0), (1, 0, 0)]));
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, GltfLoader gltf, ResMut<Assets<AnimationClip>> clips) =>
		{
			var knight = gltf.Load("Content/knight.glb");

			var walk = clips.Value.GetMut(knight.Clip("Walk"));
			walk.AddEvent(0.1f, new Footstep { IsLeft = true });
			walk.AddEvent(0.6f, new Footstep());
			walk.AddEventToTarget(knight.Targets("RightArm")[0], 0.1f, new Swing());

			AnimationPlayer player = new();
			player.Play(knight.Animation("Walk")).Repeat();
			knight.Spawn(commands).Insert(player).Insert(Transform.FromXYZ(7, 0, 0));
		})
		.InStage(Stage.Startup).Build();

		app.AddObserver<On<Footstep>, Commands, Query<View<GlobalTransform>>>((step, commands, places) =>
		{
			var (_, place) = places.Get(step.EntityId);
			var side = step.Event.IsLeft ? 0.1f : -0.1f;
			commands.Spawn().Insert(new Dust()).Insert(new Transform { Translation = Vector3.Transform(new(side, 0, 0), place.Ref.Value) });
		});

		List<ulong> swings = [];
		app.AddObserver<On<Swing>>(swing => swings.Add(swing.EntityId));

		foreach (var expected in new[] { "7.1", "7.1", "7.1 6.9", "7.1 6.9", "7.1 6.9 7.1" })
		{
			app.GetResource<Time>().Frame = 0.25f;
			app.Update();
			List<float> places = [];
			foreach (var (at, _) in app.GetWorld().Query<Data<Transform, Dust>>())
				places.Add(at.Ref.Translation.X);
			Assert.All(swings, swing => Assert.Equal(Named(app, "RightArm"), swing));
			Assert.Equal(expected.Length > 7 ? 2 : 1, swings.Count);
			Assert.Equal(expected.Split(' ').Order(), places.Select(x => x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Order());
		}
		File.Delete("Content/knight.glb");
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void SeveralAnimationsAtOnce()
	{
		WriteFox();
		using var h = NewAnimated();
		var fox = Gltf.Gltf.FromFile("Content/fox.glb", h.Images, h.App.GetResource<Assets<Mesh>>(), h.App.GetResource<Assets<StandardMaterial>>(), h.App.GetResource<Assets<AnimationClip>>(), h.App.GetResource<Assets<AnimationGraph>>());
		File.Delete("Content/fox.glb");
		h.App.AddSystem((Commands commands) =>
		{
			AnimationPlayer player = new();
			player.Play(fox.Animation("Walk")).Repeat().SetWeight(0.7f);
			player.Play(fox.Animation("Limp")).Repeat().SetWeight(0.3f);
			fox.Spawn(commands).Insert(player).Insert(new Fox());
		})
		.InStage(Stage.Startup).Build();
		Assert.Equal(1 * 0.7f + 7 * 0.3f, XOfHips(h.App, 0.1f), 1e-4f);
		h.App.GetWorld().Delete(Only<Fox>(h.App));

		var isSpawned = false;
		h.App.AddSystem((Commands commands, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			isSpawned = true;
			var graph = new AnimationGraph();
			var moving = graph.AddBlend(1, graph.Root);
			var walk = graph.AddClip(fox.Clip("Walk"), 1, moving);
			var run = graph.AddClip(fox.Clip("Run"), 1, moving);
			var look = graph.AddClip(fox.Clip("Limp"), 3, graph.Root);   // three times as strong as walk and run together

			AnimationPlayer player = new();
			foreach (var node in new[] { walk, run, look })
				player.Play(node).Repeat();
			fox.Spawn(commands).Insert(player).Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) });
		})
		.InStage(Stage.Update).RunIf(_ => !isSpawned).Build();
		Assert.Equal(((1 + 3) / 2f + 3 * 7) / 4, XOfHips(h.App, 0.1f), 1e-4f);
	}

	[Fact]
	public void SpriteThatMoves()
	{
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var id = AnimationTargetId.FromNames("Coin");
			var clip = new AnimationClip();
			clip.AddCurve(id, AnimationCurve.Translation([0, 0.5f, 1], [new(0, 0, 0), new(0, 12, 0), new(0, 0, 0)]));
			clip.AddCurve(id, AnimationCurve.Rotation([0, 0.5f], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f)], Interpolation.Step));

			var graph = AnimationGraph.FromClip(clips.Value.Add(clip), out var node);
			AnimationPlayer player = new();
			player.Play(node).Repeat().SetSpeed(2);

			var coin = commands.Spawn()
				.Insert(Sprite.FromColor(Color.Srgb(1, 0.8f, 0.2f), new Vector2(16, 16)))
				.Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) })
				.Insert(player)
				.Insert(id);
			coin.Insert(new AnimatedBy { Player = coin.Id });
		})
		.InStage(Stage.Startup).Build();

		foreach (var (y, angle) in new[] { (6f, 0f), (12, 0.4f), (6, 0.4f), (0, 0) })
		{
			app.GetResource<Time>().Frame = 0.125f;
			app.Update();
			var at = h.Get<Transform>(Only<Sprite>(app));
			Assert.Equal((y, 1f), (MathF.Round(at.Translation.Y, 3), MathF.Round(MathF.Abs(Quaternion.Dot(at.Rotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle))), 5)));
		}
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void LampThatShines()
	{
		using var h = NewAnimated();
		var app = h.App;
		app.AddPlugin(new AnimatedComponentPlugin<PointLight>());

		app.AddSystem((Commands commands, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			AnimatedField<PointLight, float> intensity = new((ref PointLight light) => ref light.Intensity);
			AnimatedField<PointLight, Color> color = new((ref PointLight light) => ref light.Color);

			var id = AnimationTargetId.FromNames("Lamp");
			var clip = new AnimationClip();
			clip.AddCurve(id, AnimationCurve.Field(intensity, [0, 1, 2], [0, 800_000, 0]).Eased(EaseFunction.SineInOut));
			clip.AddCurve(id, AnimationCurve.Field(color, [0, 2], [Color.Red, Color.White]));

			var graph = AnimationGraph.FromClip(clips.Value.Add(clip), out var node);
			AnimationPlayer player = new();
			player.Play(node).Repeat();

			var lamp = commands.Spawn()
				.Insert(new PointLight())
				.Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) })
				.Insert(player)
				.Insert(id);
			lamp.Insert(new AnimatedBy { Player = lamp.Id });
		})
		.InStage(Stage.Startup).Build();

		foreach (var (intensity, green) in new[] { (400_000f, 0.25f), (800_000, 0.5f), (400_000, 0.75f), (0, 0) })
		{
			app.GetResource<Time>().Frame = 0.5f;
			app.Update();
			var light = h.Get<PointLight>(Only<PointLight>(app));
			Assert.Equal(intensity, light.Intensity, 0.1f);
			Assert.Equal(green, light.Color.G, 1e-5f);
		}
		Assert.Empty(h.Errors);
	}

	private static readonly AnimatedField<TextFont, float> FontSize = new(font => font.Size, (ref TextFont font, float size) => font.Size = (ushort)size);
	private static readonly AnimatedField<Sprite, float> SpriteFrame = new(sprite => sprite.Atlas?.Index ?? 0, (ref Sprite sprite, float index) =>
	{
		if (sprite.Atlas is { } atlas)
			sprite.Atlas = atlas with { Index = (int)index };
	});

	private struct Heat { public float Value; }

	/// <summary>The two fields of functions, the way of a camera, and a value that a system writes into a material.</summary>
	[Fact]
	public void OtherThingsThatClipsMove()
	{
		using var h = NewAnimated();
		var app = h.App;
		var world = app.GetWorld();
		app.AddPlugin(new AnimatedComponentPlugin<TextFont>()).AddPlugin(new AnimatedComponentPlugin<Sprite>());
		app.AddPlugin(new AnimatedComponentPlugin<Heat>());

		app.AddSystem((Query<View<Heat, MeshMaterial3d<StandardMaterial>>, Changed<Heat>> irons, ResMut<Assets<StandardMaterial>> materials) =>
		{
			foreach (var (_, heat, material) in irons)
				materials.Value.GetMut(material.Ref.Material).Emissive = new Vector3(1, 0.2f, 0) * heat.Ref.Value;
		})
		.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Build();

		var id = AnimationTargetId.FromNames("All");
		var clip = new AnimationClip();
		clip.AddCurve(id, AnimationCurve.Field(FontSize, [0, 4], [10, 20]));
		clip.AddCurve(id, AnimationCurve.Field(SpriteFrame, [0, 1, 2], [0, 1, 2], Interpolation.Step));
		clip.AddCurve(id, AnimationCurve.Field(new AnimatedField<Heat, float>((ref Heat heat) => ref heat.Value), [0, 4], [0, 4]));

		var road = CubicCurve.CatmullRom<Vector3>([new(0, 1, 9), new(5, 2, 5), new(9, 1, 0)]);
		float[] times = [0, 1, 4];   // when it is at each point
		clip.AddCurve(id, AnimationCurve.Translation(times, road.ToKeys(times), Interpolation.CubicSpline));
		clip.AddCurve(id, AnimationCurve.Rotation([0, 4], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.5f)]).Eased(EaseFunction.CubicInOut));

		var graph = AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node);
		AnimationPlayer player = new();
		player.Play(node);
		var materials = app.GetResource<Assets<StandardMaterial>>();
		var material = materials.Add(new StandardMaterial());
		var all = world.Entity().Set(new Transform()).Set(new TextFont()).Set(new Sprite { Atlas = new TextureAtlas() }).Set(new Heat())
			.Set(new MeshMaterial3d<StandardMaterial> { Material = material })
			.Set(new AnimationGraphHandle { Graph = app.GetResource<Assets<AnimationGraph>>().Add(graph) }).Set(player).Set(id);
		all.Set(new AnimatedBy { Player = all.ID });
		var plain = world.Entity().Set(new Sprite()).Set(id).Set(new AnimatedBy { Player = all.ID });
		foreach (var (seconds, size, index, place, turn) in new[] { (1, 12, 1, new Vector3(5, 2, 5), 1.5f / 16), (1, 15, 2, road.Position(4 / 3f), 0.75f), (2, 20, 2, new(9, 1, 0), 1.5f) })
		{
			app.GetResource<Time>().Frame = seconds;
			app.Update();
			var at = all.Get<Transform>();
			Assert.Equal((size, index), (all.Get<TextFont>().Size, all.Get<Sprite>().Atlas!.Value.Index));
			Assert.True(Vector3.Distance(place, at.Translation) < 1e-3f, $"{at.Translation}");
			Assert.Equal(turn, 2 * MathF.Asin(at.Rotation.Y), 1e-4f);
			Assert.Equal(new Vector3(1, 0.2f, 0) * all.Get<Heat>().Value, materials.GetMut(material).Emissive);
		}
		Assert.Null(plain.Get<Sprite>().Atlas);
		Assert.Equal(4, all.Get<Heat>().Value);
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void HeadThatIsTurnedAfterTheAnimation()
	{
		WriteFox();
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var fox = gltf.Load("Content/fox.glb");
			AnimationPlayer player = new();
			player.Play(fox.Animation("Walk")).Repeat();
			fox.Spawn(commands).Insert(player);
		})
		.InStage(Stage.Startup).Build();
		app.AddSystem((Query<Data<Transform, GltfName>> nodes) =>
		{
			foreach (var (_, transform, name) in nodes)
				if (name.Ref.Value == "Head")
					transform.Ref.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
		})
		.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(TransformSystems.Propagate).Build();
		for (var i = 0; i < 3; i++)
		{
			Assert.Equal(1, XOfHips(app, 0.1f), 1e-4f);
			var sideways = Vector3.TransformNormal(Vector3.UnitZ, h.Get<GlobalTransform>(Named(app, "Head")).Value);
			Assert.Equal(0.5f, MathF.Atan2(sideways.X, sideways.Z), 1e-4f);
		}
		File.Delete("Content/fox.glb");
	}

	[GpuFact]
	public void StripWithJoints()
	{
		using var h = New3d();
		h.App.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(Transform.FromXYZ(0.5f, 1, 4));

			var strip = meshes.Value.Add(new Mesh
			{
				Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(1, 1, 0), new(0, 2, 0), new(1, 2, 0)],
				Joints = [new(0, 0, 0, 0), new(0, 0, 0, 0), new(0, 1, 0, 0), new(0, 1, 0, 0), new(1, 0, 0, 0), new(1, 0, 0, 0)],
				JointWeights = [new(1, 0, 0, 0), new(1, 0, 0, 0), new(1, 1, 0, 0), new(1, 1, 0, 0), new(1, 0, 0, 0), new(1, 0, 0, 0)],
				Indices = [0, 1, 3, 0, 3, 2, 2, 3, 5, 2, 5, 4],
			});
			var lower = commands.Spawn().Insert(new Transform());
			var upper = commands.Spawn().Insert(Transform.FromXYZ(0, 1, 0) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.8f) });
			commands.AddChild(lower, upper);

			commands.Spawn()
				.Insert(new Mesh3d { Mesh = strip })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { CullMode = CullMode.None, DoubleSided = true }) })
				.Insert(new SkinnedMesh
				{
					Joints = [lower.Id, upper.Id],
					InverseBindposes = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0)],
				});
		})
		.InStage(Stage.Startup).Build();
		h.App.GetResource<GlobalAmbientLight>().Brightness = 1000;
		TwoFrames(h);

		Assert.Empty(h.Errors);
		var box = h.Get<Aabb>(Only<SkinnedMesh>(h.App));
		var top = box.Center + box.HalfExtents;
		Assert.Equal(1 + MathF.Cos(0.8f), top.Y, 1e-4f);
		Assert.Equal(MathF.Sin(0.8f), top.Z, 1e-4f);
		// Its upper edge is 0.70 above the middle of the view and 3.28 away, which is row 15.6. Straight it would be 1 above and 4 away: row 12.7.
		var clear = h.Pixel(2, 2);
		Assert.Equal(clear, h.Pixel(32, 14));
		Assert.All([17, 31, 40, 50], y => Assert.NotEqual(clear, h.Pixel(32, y)));
	}

	[Fact]
	public void KnightThatTalksAndBlinks()
	{
		using (var file = new GltfBuilder())
		{
			var corners = file.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0));
			file.Meshes.Add($$$"""{"primitives":[{"attributes":{"POSITION":{{{corners}}}},"targets":[{"POSITION":{{{corners}}}},{"POSITION":{{{corners}}}}]}],"extras":{"targetNames":["smile","blink"]}}""");
			file.Nodes.Add("""{"name":"Head","mesh":0}""");
			file.Animations.Add($$$"""{"name":"Talk","samplers":[{"input":{{{file.Floats(0f, 1f)}}},"output":{{{file.Floats(0f, 0.5f, 1f, 0.5f)}}}}],"channels":[{"sampler":0,"target":{"node":0,"path":"weights"}}]}""");
			Directory.CreateDirectory("Content");
			File.Move(file.WriteGlb(), "Content/knight.glb", true);
		}
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, GltfLoader gltf) =>
		{
			var knight = gltf.Load("Content/knight.glb");
			AnimationPlayer player = new();
			player.Play(knight.Animation("Talk")).Repeat();
			knight.Spawn(commands).Insert(player);
			commands.InsertResource(knight);
		})
		.InStage(Stage.Startup).Build();
		app.AddSystem((Query<Data<MorphWeights, Read<GltfName>>> faces, Res<Gltf.Gltf> knight, Res<Time> time) =>
		{
			var blink = knight.Value.MorphTarget("Head", "blink");   // the number of the expression, by the names of the node and of the target
			foreach (var (_, weights, name) in faces)
				if (name.Ref.Value.Value == "Head")
					weights.Ref[blink] = time.Value.Total % 4000 < 150 ? 1 : 0;   // milliseconds
		})
		.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(VisibilitySystems.CalculateBounds).Build();

		// The clip moves both, and the system has the last word on the second one.
		foreach (var (total, expected) in new[] { (100f, new[] { 0.25f, 1 }), (350, [0.5f, 0]), (4100, [0.75f, 1]) })
		{
			(app.GetResource<Time>().Total, app.GetResource<Time>().Frame) = (total, 0.25f);
			app.Update();
			var weights = h.Get<MorphWeights>(Named(app, "Head")).Weights;
			Assert.Equal((expected[0], expected[1]), (MathF.Round(weights[0], 4), weights[1]));
		}
		Assert.Empty(app.GetResource<Gltf.Gltf>().Warnings);
		Assert.Empty(h.Errors);
		File.Delete("Content/knight.glb");
	}

	[Fact]
	public void BallThatIsSquashed()
	{
		using var h = NewAnimated();
		var app = h.App;
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials, ResMut<Assets<AnimationClip>> clips, ResMut<Assets<AnimationGraph>> graphs) =>
		{
			var ball = Mesh.Sphere(1);
			ball.MorphTargets =
			[
				new() { Name = "wide", Positions = [.. ball.Positions.Select(at => new Vector3(at.X, 0, 0))] },
				new() { Name = "flat", Positions = [.. ball.Positions.Select(at => new Vector3(0, -at.Y / 2, 0))] },
			];
			ball.ComputeMorphNormals();   // or the light on it stays that of a round one

			var id = AnimationTargetId.FromNames("Ball");
			var clip = new AnimationClip();
			clip.AddCurve(id, AnimationCurve.Weights([0, 0.5f, 1], [0, 0, 1, 1, 0, 0], 2));   // three keys of two weights
			var graph = AnimationGraph.FromClip(clips.Value.Add(clip), out var node);
			AnimationPlayer player = new();
			player.Play(node).Repeat();

			var entity = commands.Spawn()
				.Insert(new Mesh3d { Mesh = meshes.Value.Add(ball) })
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(Color.FromHex(0xD03030FF)) })
				.Insert(new MorphWeights(0, 0))
				.Insert(new MeshMorphWeights())   // shows the weights of its own entity
				.Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) })
				.Insert(player)
				.Insert(id);
			entity.Insert(new AnimatedBy { Player = entity.Id });
		})
		.InStage(Stage.Startup).Build();

		foreach (var weight in new[] { 0.5f, 1, 0.5f })
		{
			app.GetResource<Time>().Frame = 0.25f;
			app.Update();
			var box = h.Get<Aabb>(Only<MeshMorphWeights>(app));
			var round = Mesh.Sphere(1).Positions;
			Assert.Equal([weight, weight], h.Get<MorphWeights>(Only<MeshMorphWeights>(app)).Weights.ToArray());
			// The second target moves the lower half up by as much as the upper one down, and the box has room for both.
			var expected = new Vector3(round.Max(at => at.X) * (1 + weight), round.Max(at => at.Y) * (1 + weight / 2), round.Max(at => at.Z));
			Assert.InRange(Vector3.Distance(expected, box.Center + box.HalfExtents), 0, 1e-4f);
		}
		Assert.True(app.GetResource<Assets<Mesh>>().TryGet(h.Get<Mesh3d>(Only<MeshMorphWeights>(app)).Mesh, out var mesh));
		Assert.All(mesh.MorphTargets!, target => Assert.Contains(target.Normals!, by => by.Length() > 0.1f));
		Assert.Empty(h.Errors);
	}

	// The weights of a face of several meshes, on an entity that is none of them: a clip moves what has a Transform.
	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void WeightsOnAnEntityWithoutAMesh(bool hasTransform)
	{
		using var h = NewAnimated();
		var (app, world) = (h.App, h.App.GetWorld());
		var id = AnimationTargetId.FromNames("Face");
		var clip = new AnimationClip();
		clip.AddCurve(id, AnimationCurve.Weights([0, 1], [0, 1], 1));
		var graph = AnimationGraph.FromClip(app.GetResource<Assets<AnimationClip>>().Add(clip), out var node);
		AnimationPlayer player = new();
		player.Play(node);
		var face = world.Entity().Set(new MorphWeights(0)).Set(id).Set(player).Set(new AnimationGraphHandle { Graph = app.GetResource<Assets<AnimationGraph>>().Add(graph) });
		face.Set(new AnimatedBy { Player = face.ID });
		if (hasTransform)
			face.Set(new Transform());
		var ball = Mesh.Sphere(1);
		ball.MorphTargets = [new() { Positions = [.. ball.Positions.Select(at => new Vector3(at.X, 0, 0))] }];
		var shown = world.Entity().Set(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(ball) }).Set(new MeshMaterial3d<StandardMaterial>()).Set(new MeshMorphWeights { Reference = face.ID });
		app.Update();

		app.GetResource<Time>().Frame = 0.5f;
		app.Update();

		Assert.Equal(hasTransform ? 0.5f : 0, face.Get<MorphWeights>()[0]);
		var box = shown.Get<Aabb>();
		Assert.Equal(ball.Positions.Max(at => at.X) * (hasTransform ? 1.5f : 1), box.Center.X + box.HalfExtents.X, 1e-4f);
	}

	[GpuFact]
	public void VertexShaderOfABentMesh()
	{
		using var h = New3d();
		var app = h.App;
		var (shaders, meshes) = (app.GetResource<Assets<Shader>>(), app.GetResource<Assets<Mesh>>());
		var fat = shaders.Add(new Shader
		{
			Source = """
				#import tinyecs::mesh3d

				@vertex fn vertex(in: VertexInput) -> VertexOutput {
				    var moved = in;
				    moved.position += in.normal * 0.05;
				    return mesh3d_vertex(moved);
				}
				""",
		});
		app.AddPlugin(new MaterialPlugin<Stripes3d> { FragmentShader = shaders.Add(new Shader { Source = Stripes3d.Shader }), VertexShader = fat });
		var world = app.GetWorld();
		world.Entity().Set(Transform.FromXYZ(0, 1, 3)).Set(new Camera3d()).Set(Msaa.Off).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		app.GetResource<GlobalAmbientLight>().Brightness = 1000;

		var bar = SkinScene.Bar();
		bar.Normals = [.. bar.Positions.Select(p => Vector3.Normalize(new(p.X, 0, p.Z)))];
		// In the green of a stripe.
		bar.Uvs = [.. bar.Positions.Select(_ => new Vector2(0.07f, 0))];
		var mesh = meshes.Add(bar);
		var material = app.GetResource<Assets<Stripes3d>>().Add(new());
		var skin = SkinScene.Skin(world, Transform.FromXYZ(0, 0, 0));
		h.Get<Transform>(skin.Joints[1]).Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.6f);
		int Covered() => Enumerable.Range(0, 64 * 64).Count(i => h.Pixel(i % 64, i / 64).G > 20);

		// What the shader makes of it is the mesh that is fatter to begin with, bent by the material that is built in, which has no such shader.
		var bent = world.Entity().Set(new Transform()).Set(new Mesh3d { Mesh = mesh }).Set(new MeshMaterial3d<Stripes3d> { Material = material }).Set(skin);
		h.Frame();
		var made = Covered();
		bent.Unset<MeshMaterial3d<Stripes3d>>();
		bent.Set(new MeshMaterial3d<StandardMaterial> { Material = app.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColor = Color.Green }) });
		h.Frame();
		var thin = Covered();
		bar = SkinScene.Bar();
		var normals = bar.Positions.Select(p => Vector3.Normalize(new(p.X, 0, p.Z))).ToArray();
		bar.Positions = [.. bar.Positions.Zip(normals, (p, normal) => p + normal * 0.05f)];
		bar.Normals = normals;
		h.Get<Mesh3d>(bent.ID).Mesh = meshes.Add(bar);
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.True(thin > 200 && made > thin + 40, $"{thin}, {made}");
		Assert.InRange(made, Covered() - 2, Covered() + 2);
	}

	[Fact]
	public void Transforms()
	{
		var app = NewApp().AddResource(new Time { Frame = 0.5f });
		app.AddSystem((Commands commands) =>
		{
			var tank = commands.Spawn().Insert(new Tank()).Insert(Transform.FromXY(100, 50));
			var turret = commands.Spawn().Insert(new Turret()).Insert(new Transform
			{
				Translation = new Vector3(0, 10, 1),
				Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2),
			});
			commands.AddChild(tank, turret);
		})
		.InStage(Stage.Startup).Build();

		app.AddSystem((Query<Data<Transform>, With<Tank>> tanks, Res<Time> time) =>
		{
			foreach (var (_, transform) in tanks)
				transform.Ref.Translation.X += 60 * time.Value.Frame;   // the turret follows
		})
		.InStage(Stage.Update).Build();

		var muzzle = Vector3.Zero;
		app.AddSystem((Query<View<GlobalTransform>, With<Turret>> turrets) =>
		{
			foreach (var (_, placed) in turrets)
				muzzle = Vector3.Transform(new Vector3(20, 0, 0), placed.Ref.Value);
		})
		.InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();

		app.Update();
		Assert.Equal(new Vector3(130, 60, 1), app.GetWorld().Get<GlobalTransform>(Only<Turret>(app)).Translation);
		Assert.True(Vector3.Distance(new(130, 80, 1), muzzle) < 1e-3f);
	}

	[Fact]
	public void TransformsBeforeThePluginAreNotPlaced()
	{
		var world = new World();
		var early = world.Entity().Set(Transform.FromXY(1, 0)).ID;
		new App(world, ThreadingMode.Single).AddPlugin(new TransformPlugin()).Update();
		Assert.False(world.Has<GlobalTransform>(early));
	}

	[Fact]
	public void Required()
	{
		var app = NewApp();
		ulong first = 0, second = 0;
		app.RequireComponent<Enemy, Health>(() => new Health { Value = 100 });

		app.AddSystem((Commands commands) =>
		{
			first = commands.Spawn().Insert(new Enemy()).Id;                                     // Health 100
			second = commands.Spawn().Insert(new Enemy()).Insert(new Health { Value = 5 }).Id;   // Health 5
		})
		.InStage(Stage.Startup).Build();

		app.Update();
		Assert.Equal(100, app.GetWorld().Get<Health>(first).Value);
		Assert.Equal(5, app.GetWorld().Get<Health>(second).Value);
	}

	[Fact]
	public void Schedules()
	{
		var app = NewApp();
		var steps = 0;
		var step = Stage.Custom("PhysicsStep");
		app.AddSchedule(step);
		app.AddSystem(() => steps++).InStage(step).Build();

		app.Update();             // does not run it
		app.RunSchedule(step);
		app.RunSchedule(step);    // twice between two frames

		Assert.Equal(2, steps);
	}

	[Fact]
	public void Errors()
	{
		var app = NewApp();
		var images = app.GetResource<Assets<Image>>();
		string? reported = null;
		app.SetErrorHandler((source, _) => reported = source);

		try
		{
			images.Add(Image.FromEncoded([1, 2, 3]));
		}
		catch (InvalidDataException e)
		{
			app.ReportError("level.png", e);
		}

		Assert.Equal("level.png", reported);
	}

	[Fact]
	public void AssetStore()
	{
		var app = NewApp();
		var images = app.GetResource<Assets<Image>>();
		app.AddResource(new Assets<Sound>());                      // a type of your own

		Handle<Image> handle = images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
		images.GetMut(handle).Filter = ImageFilter.Nearest;        // marked as changed
		if (images.TryGet(handle, out var image))
			Console.WriteLine($"{image.Width}x{image.Height}");
		images.Remove(handle);

		Assert.False(images.TryGet(handle, out _));
		Assert.False(images.TryGet(default, out _));
		Assert.NotEqual(handle, images.Add(Image.NewRenderTarget(1, 1)));
	}

	[Fact]
	public void Images()
	{
		var images = new Assets<Image>();
		var pixels = new byte[2 * 2 * 4];

		var pepe = images.Add(Image.FromFile("Content/pepe.png"));                               // PNG, JPEG, BMP, TGA
		var mask = images.Add(Image.FromPixels(4, 4, pixels, ImageFormat.R8Unorm));   // not copied
		var screen = images.Add(Image.NewRenderTarget(320, 180));                     // for a camera to draw into

		var sprite = new byte[32 * 32 * 4];
		var atlas = images.Add(new Image { Width = 4096, Height = 4096 });            // zeros, only on the GPU
		images.GetMut(atlas).Write(RectInt.FromSize(64, 0, 32, 32), sprite);          // uploads that part, not all of it

		Assert.Equal(4, images.Count);
		Assert.True(images.TryGet(pepe, out var decoded) && decoded.Format == ImageFormat.Rgba8UnormSrgb);
		Assert.True(images.TryGet(mask, out var wrapped) && wrapped.Data == pixels);
		Assert.True(images.TryGet(screen, out var target) && target.IsRenderTarget && target.Data is null);
	}

	[Fact]
	public void Meshes()
	{
		var app = NewApp().AddResource(new Assets<Mesh>());
		var meshes = app.GetResource<Assets<Mesh>>();

		var card = meshes.Add(Mesh.Rectangle(64, 96));
		var coin = meshes.Add(Mesh.Circle(16));
		var arrow = meshes.Add(new Mesh
		{
			Positions = [new(0, 20, 0), new(-10, -10, 0), new(10, -10, 0)],
			Colors = [Color.Red.ToLinear(), Color.Green.ToLinear(), Color.Blue.ToLinear()],
		});

		Assert.Equal(3, meshes.Count);
		Assert.True(meshes.TryGet(card, out var rectangle) && rectangle.Indices!.Length == 6);
		Assert.True(meshes.TryGet(coin, out var circle) && circle.Positions.Length == 32);
		Assert.True(meshes.TryGet(arrow, out var custom) && custom.Indices is null);
	}

	[Fact]
	public void Shaders()
	{
		var shaders = new Assets<Shader>();
		var noise = new Shader
		{
			ImportName = "noise",
			Source = """
				fn noise(p: vec2f) -> f32 { return fract(sin(dot(p, vec2f(12.9898, 78.233))) * 43758.5453); }
				""",
		};
		var grain = new Shader
		{
			Source = """
				#import noise

				@fragment
				fn fragment(@location(0) uv: vec2f) -> @location(0) vec4f {
				#ifdef GRAIN
				    return vec4f(vec3f(noise(uv)), 1.0);
				#else
				    return vec4f(1.0);
				#endif
				}
				""",
		};
		shaders.Add(noise);
		shaders.Add(grain);

		var imports = new Dictionary<string, string> { [noise.ImportName] = noise.Source };
		var with = ShaderPreprocessor.Process(grain.Source, imports, ["GRAIN"]);
		Assert.Contains("fn noise", with);
		Assert.Contains("noise(uv)", with);
		Assert.DoesNotContain("vec4f(1.0)", with);
		Assert.DoesNotContain("#", with);
		Assert.Contains("vec4f(1.0)", ShaderPreprocessor.Process(grain.Source, imports, []));
	}

	[Fact]
	public void Atlases()
	{
		var app = NewApp().AddResource(new Assets<TextureAtlasLayout>());
		var layouts = app.GetResource<Assets<TextureAtlasLayout>>();

		// 4 columns, 2 rows of 32x32 tiles, 1 pixel between them
		var walk = layouts.Add(TextureAtlasLayout.FromGrid(new Vector2(32, 32), 4, 2, padding: new Vector2(1, 1)));
		var frame = new TextureAtlas { Layout = walk, Index = 5 };   // second row, second column

		Assert.True(layouts.TryGet(frame.Layout, out var layout));
		Assert.Equal(new Rect { Min = new(33, 33), Max = new(65, 65) }, layout.Textures[frame.Index]);
	}

	[Fact]
	public void CameraWithAFixedHeight()
	{
		var app = NewApp();
		OpenWindow(app);
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera2d())
				.Insert(Transform.FromXY(0, 100))
				.Insert(new Projection { ScalingMode = ScalingMode.FixedVertical(360), Scale = 0.5f });
		})
		.InStage(Stage.Startup).Build();

		app.Update();
		var camera = app.GetWorld().Get<Camera>(Only<Camera2d>(app));
		Assert.Equal(new Rect { Min = new(-160, 10), Max = new(160, 190) }, camera.WorldArea);
	}

	// The table of scaling modes: a 1280x720 viewport.
	[Fact]
	public void ScalingModes()
	{
		static Vector2 Shown(ScalingMode mode) => new Projection { ScalingMode = mode }.Area(new(1280, 720)).Size;
		Assert.Equal(new(1280, 720), Shown(ScalingMode.WindowSize));
		Assert.Equal(new(400, 400), Shown(ScalingMode.Fixed(400, 400)));
		Assert.Equal(new(640, 360), Shown(ScalingMode.FixedVertical(360)));
		Assert.Equal(new(320, 180), Shown(ScalingMode.FixedHorizontal(320)));
		Assert.Equal(new(640, 360), Shown(ScalingMode.AutoMin(320, 360)));
		Assert.Equal(new(320, 180), Shown(ScalingMode.AutoMax(320, 360)));
	}

	[Fact]
	public void SeveralCameras()
	{
		var app = NewApp();
		OpenWindow(app);
		ulong map = 0;
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera2d());

			map = commands.Spawn()
				.Insert(new Camera2d())
				.Insert(new Camera
				{
					Order = 1,
					Viewport = new Viewport { X = 1060, Y = 20, Width = 200, Height = 200 },
					ClearColor = ClearColorConfig.Custom(Color.Black),
				})
				.Insert(new Projection { Scale = 10 })
				.Id;
		})
		.InStage(Stage.Startup).Build();

		app.Update();
		var camera = app.GetWorld().Get<Camera>(map);
		Assert.Equal(new Vector2(200, 200), camera.LogicalViewportSize);
		Assert.Equal(new Vector2(2000, 2000), camera.WorldArea.Size);
		Assert.Equal(new Vector2(1160, 120), camera.WorldToViewport(new GlobalTransform(), Vector3.Zero));
	}

	[GpuFact]
	public void CameraIntoAnImage()
	{
		using var h = new RenderHarness(400, 200);
		Handle<Image> shown = default;
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var screen = images.Value.Add(Image.NewRenderTarget(320, 180));
			commands.Spawn()
				.Insert(new Camera2d())
				.Insert(new Camera { Order = -1, Target = new RenderTarget { Image = screen } })
				.Insert(RenderLayers.Layer(1));                        // draws what is on layer 1
			commands.Spawn().Insert(new Sprite { Image = screen });    // on layer 0, for the camera of the window
			shown = screen;
			commands.Spawn().Insert(Sprite.FromColor(Color.Blue, new(100, 100))).Insert(RenderLayers.Layer(1));
		})
		.InStage(Stage.Startup).Build();

		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal((0, 0, 255, 255), h.Pixel(200, 100));
		Assert.NotEqual((0, 0, 0, 255), h.Pixel(50, 100));   // the grey the image was cleared to
		Assert.Equal((0, 0, 0, 255), h.Pixel(20, 100));      // past it
		Assert.Equal(320 * 180 * 4, h.Render.ReadImage(shown).Length);
	}

	[GpuFact]
	public void ACameraSeesItsOwnImageAsItWasBefore()
	{
		using var h = new RenderHarness();
		h.Spawn(new Sprite { Image = h.Target, CustomSize = new(32, 32) });
		h.Spawn(Sprite.FromColor(Color.Red, new(8, 8)), Transform.FromXY(-24, 0));
		h.Frame();
		Assert.NotEqual((255, 0, 0, 255), h.Pixel(20, 32));   // where the copy of the red one belongs
		h.Frame();
		Assert.Equal((255, 0, 0, 255), h.Pixel(20, 32));
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void ClearColorNoneKeepsWhatLowerOrdersDrew()
	{
		using var h = new RenderHarness();
		h.Spawn(Sprite.FromColor(Color.Red, new(20, 20)));
		var over = h.SpawnCamera(1, ClearColorConfig.None);
		h.Frame();
		Assert.Equal((255, 0, 0, 255), h.Pixel(32, 32));
		h.App.GetWorld().Set(over, RenderLayers.Layer(1));
		h.Frame();
		Assert.Equal((255, 0, 0, 255), h.Pixel(32, 32));
		h.Get<Camera>(over).ClearColor = ClearColorConfig.Custom(Color.Blue);
		h.Frame();
		Assert.Equal((0, 0, 255, 255), h.Pixel(32, 32));
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void CursorToWorldAndBack()
	{
		var app = NewApp().AddPlugin(new InputPlugin());
		OpenWindow(app, 800, 600);
		app.GetWorld().Entity().Set(new Camera2d()).Set(Transform.FromXY(1000, 0));
		app.GetResource<MouseInput>().SetSnapshot(new(500, 200), MouseButtons.None);
		app.GetResource<MouseInput>().Update(0);

		Vector2? found = null, back = null;
		app.AddSystem((Query<View<Camera, GlobalTransform>, With<Camera2d>> cameras, Res<MouseInput> mouse) =>
		{
			foreach (var (camera, placed) in cameras)
			{
				if (camera.Ref.ViewportToWorld2D(placed.Ref, mouse.Value.Position) is not { } world)
					continue;   // nothing to draw to
				Vector2? label = camera.Ref.WorldToViewport(placed.Ref, new Vector3(world, 0));
				(found, back) = (world, label);
			}
		})
		.InStage(Stage.Update).Build();

		app.Update();
		Assert.Null(found); // no frame computed the camera yet
		app.Update();
		Assert.True(Vector2.Distance(new(1100, 100), found!.Value) < 1e-2f);
		Assert.True(Vector2.Distance(new(500, 200), back!.Value) < 1e-2f);
	}

	[Fact]
	public void CursorOnTheFloor()
	{
		var app = NewApp().AddPlugin(new InputPlugin());
		OpenWindow(app, 800, 600);
		app.GetResource<MouseInput>().SetSnapshot(new(500, 150), MouseButtons.None);
		app.GetResource<MouseInput>().Update(0);
		app.GetWorld().Entity().Set(new Camera3d()).Set(Transform.FromXYZ(3, 4, 4).LookingAt(new(3, 0, 1), Vector3.UnitY));

		Vector3? floor = null;
		app.AddSystem((Query<View<Camera, GlobalTransform>, With<Camera3d>> cameras, Res<MouseInput> mouse) =>
		{
			foreach (var (camera, placed) in cameras)
			{
				if (camera.Ref.ViewportToWorld(placed.Ref, mouse.Value.Position) is not { } ray || ray.Direction.Y >= 0)
					continue;   // nothing to draw to, or the sky
				floor = ray.At(-ray.Origin.Y / ray.Direction.Y);
			}
		})
		.InStage(Stage.Update).Build();

		app.Update();
		app.Update();
		// To the right of the middle, which is (3, 0, 1), and farther away.
		Assert.True(Vector3.Distance(new(3.8173f, 0, -0.5325f), floor!.Value) < 1e-3f, $"{floor}");
	}

	[Fact]
	public void PickingAModel()
	{
		var app = NewPicking(out var click);
		ulong wheel = 0;
		List<(ulong, Vector3, float)> heard = [];
		app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes) =>
		{
			var root = commands.Spawn()
				.Insert(new Transform()).Insert(new Visibility())
				.Observe<On<PointerClick>>(click =>
				{
					if (click.Event.Button == PointerButton.Primary && click.Event.Hit.Position is { } point)
						heard.Add((click.EntityId, point, click.Event.Hit.Depth));
				});
			var part = commands.Spawn().Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Cuboid(2, 2, 2)) });
			commands.AddChild(root, part);
			wheel = part.Id;
		}).InStage(Stage.Startup).Build();
		app.GetWorld().Entity().Set(new Camera3d()).Set(Transform.FromXYZ(0, 0, 5));

		click(new(640, 360));
		var (entity, point, depth) = Assert.Single(heard);
		Assert.Equal(wheel, entity);
		Assert.True(Vector3.Distance(new(0, 0, 1), point) < 1e-3f && MathF.Abs(depth - 3.9f) < 1e-3f, $"{point} {depth}");
	}

	[Fact]
	public void DraggingASprite()
	{
		var app = NewPicking(out _);
		app.GetWorld().Entity().Set(new Camera2d());
		var sprite = app.GetWorld().Entity().Set(Sprite.FromColor(Color.Red, new(50, 50))).ID;
		app.AddObserver<On<PointerDrag>, Query<Data<Transform>, With<Sprite>>>((drag, sprites) =>
		{
			if (sprites.TryGet(drag.EntityId, out var row))
			{
				var (_, transform) = row;
				transform.Ref.Translation += new Vector3(drag.Event.Delta.X, -drag.Event.Delta.Y, 0);
			}
		});

		foreach (var (at, down) in new[] { (new Vector2(640, 360), MouseButtons.None), (new(640, 360), MouseButtons.Left), (new(650, 340), MouseButtons.Left), (new(700, 300), MouseButtons.Left), (new(700, 300), MouseButtons.None) })
			Point(app, at, down);
		Assert.Equal(new Vector3(60, 60, 0), app.GetWorld().Get<Transform>(sprite).Translation);

		// And two of them with two fingers.
		var other = app.GetWorld().Entity().Set(Sprite.FromColor(Color.Red, new(50, 50))).Set(Transform.FromXY(-300, 0)).ID;
		foreach (var (phase, by) in new[] { (TouchPhase.Started, 0), (TouchPhase.Moved, 10), (TouchPhase.Ended, 10) })
		{
			app.GetResource<Touches>().Feed(new() { Phase = phase, Id = 1, Position = new(700 + by, 300) });
			app.GetResource<Touches>().Feed(new() { Phase = phase, Id = 2, Position = new(340, 360 + by) });
			app.Update();
		}
		Assert.Equal((new Vector3(70, 60, 0), new Vector3(-300, -10, 0)), (app.GetWorld().Get<Transform>(sprite).Translation, app.GetWorld().Get<Transform>(other).Translation));
	}

	[Fact]
	public void WhatCanBePicked()
	{
		var app = NewPicking(out _);
		app.GetWorld().Entity().Set(new Camera2d());
		var things = Enumerable.Range(0, 4).Select(i => app.GetWorld().Entity().Set(Sprite.FromColor(Color.Red, new(50, 50))).Set(Transform.FromXYZ(0, 0, -i)).ID).ToArray();
		var (smoke, glass, wall) = (things[0], things[1], things[2]);
		app.AddSystem((Commands commands) =>
		{
			commands.Entity(glass).Insert(new Pickable { ShouldBlockLower = false });   // hears, and so does what is behind it
			commands.Entity(wall).Insert(new Pickable { IsHoverable = false });         // hides what is behind it, and hears nothing
			commands.Entity(smoke).Insert(Pickable.Ignore);                             // as if it were not there
		}).InStage(Stage.Startup).Build();
		Point(app, new(640, 360), MouseButtons.None);
		Assert.Equal([glass], app.GetResource<HoverMap>().Hovered.ToArray().Select(hit => hit.Entity));
	}

	[Fact]
	public void CastingARay()
	{
		var app = NewPicking(out _);
		var meshes = app.GetResource<Assets<Mesh>>();
		var cube = new Mesh3d { Mesh = meshes.Add(Mesh.Cuboid()) };
		app.GetWorld().Entity().Set(cube).Set(new Turret());
		var target = app.GetWorld().Entity().Set(cube).Set(Transform.FromXYZ(0, 0, -7)).ID;
		app.GetWorld().Entity().Set(cube).Set(Transform.FromXYZ(0, 0, -9));
		List<(ulong, float, Vector3)> found = [];
		app.AddSystem((MeshRayCast rays, Query<View<GlobalTransform>, With<Turret>> turrets, Query<Empty, With<Turret>> own) =>
		{
			foreach (var (_, turret) in turrets)
			{
				var ray = new Ray3d { Origin = turret.Ref.Translation, Direction = -Vector3.UnitZ };
				foreach (var (entity, hit) in rays.CastRay(ray, new MeshRayCastSettings { Visibility = RayCastVisibility.Any, Filter = other => !own.Contains(other) }))
					found.Add((entity, hit.Distance, hit.Point));
			}
		})
		.InStage(Stage.Update).Build();
		app.Update();
		found.Clear();
		app.Update();
		Assert.Equal((target, 6.5f, new Vector3(0, 0, -6.5f)), Assert.Single(found));
	}

	/// <summary>With a window of 1280 by 720, and all that picking needs but a GPU.</summary>
	private static App NewPicking(out Action<Vector2> click)
	{
		var app = NewApp();
		OpenWindow(app);
		app.AddResource(new Assets<Image>());
		SpritePlugin.AddBounds(app);
		Mesh2dPlugin.AddBounds(app);
		Mesh3dBounds.AddTo(app, new JointBoxes());
		app.AddPlugin(new SpritePickingPlugin());
		app.AddPlugin(new MeshPickingPlugin());
		click = at =>
		{
			foreach (var down in new[] { MouseButtons.None, MouseButtons.Left, MouseButtons.None })
				Point(app, at, down);
		};
		return app;
	}

	private static void Point(App app, Vector2 at, MouseButtons down)
	{
		var mouse = app.GetResource<MouseInput>();
		mouse.SetSnapshot(at, down);
		mouse.Update(0);
		app.Update();
	}

	[Fact]
	public void VisibilityLayersAndCulling()
	{
		var app = NewApp();
		OpenWindow(app);
		ulong crate = 0, far = 0, marker = 0;
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera2d());   // sees layer 0
			commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Order = 1 })
				.Insert(new RenderLayers { Mask = 0b11 });   // layers 0 and 1

			crate = commands.Spawn()
				.Insert(Transform.FromXY(50, 0))
				.Insert(Visibility.Inherited)
				.Insert(new Bounds2d { Min = new Vector2(-16, -16), Max = new Vector2(16, 16) })
				.Id;
			far = commands.Spawn().Insert(Transform.FromXY(5000, 0)).Insert(Visibility.Inherited)
				.Insert(new Bounds2d { Min = new Vector2(-16, -16), Max = new Vector2(16, 16) }).Id;
			marker = commands.Spawn()
				.Insert(Transform.FromXY(50, 0))
				.Insert(Visibility.Inherited)
				.Insert(RenderLayers.Layer(1))
				.Id;
		})
		.InStage(Stage.Startup).Build();

		var seen = new HashSet<ulong>();
		app.AddSystem((Query<View<ViewVisibility>> entities) =>
		{
			foreach (var (entity, visible) in entities)
				if (visible.Ref.Value)
					seen.Add(entity.Ref);
		})
		.InStage(Stage.PostUpdate).After(VisibilitySystems.Check).Build();

		app.Update();
		Assert.Equal([crate, marker], seen.Order());
		Assert.False(app.GetWorld().Get<ViewVisibility>(far).Value);
	}

	[Fact]
	public void WindowInputTextAndTime()
	{
		UseDummyVideo();
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new SdlWindowPlugin());
		using var sdl = app.GetResource<SdlWindow>();

		var typed = "";
		app.AddSystem((Query<Data<Window>, With<PrimaryWindow>> windows, Res<KeyboardInput> keyboard, Res<MouseInput> mouse, Res<Time> time) =>
		{
			foreach (var (_, window) in windows)
			{
				window.Ref.Title = $"{time.Value.Total / 1000:F0} s, cursor {mouse.Value.Position}";
				if (keyboard.Value.IsPressedOnce(KeyCode.F11))
					window.Ref.Mode = window.Ref.Mode == WindowMode.Windowed ? WindowMode.BorderlessFullscreen : WindowMode.Windowed;
				window.Ref.CursorGrabMode = mouse.Value.IsPressed(MouseButton.Right) ? CursorGrabMode.Locked : CursorGrabMode.None;
				window.Ref.CursorIcon = mouse.Value.IsPressed(MouseButton.Left) ? SystemCursorIcon.Grabbing : SystemCursorIcon.Default;
			}
		})
		.InStage(Stage.Update).Build();

		app.AddSystem((EventReader<CharInput> chars) =>
		{
			foreach (var c in chars)
				typed = c.Value == '\b' ? typed[..^Math.Min(1, typed.Length)] : typed + c.Value;
		})
		.InStage(Stage.Update).Build();

		PushKey(SDL_Scancode.SDL_SCANCODE_F11);
		PushText("ab"u8);
		PushKey(SDL_Scancode.SDL_SCANCODE_BACKSPACE);
		app.Update();
		app.Update();
		Assert.Equal("a", typed);
		foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
		{
			Assert.StartsWith("0 s, cursor", window.Ref.Title);
			Assert.Equal(WindowMode.BorderlessFullscreen, window.Ref.Mode);
		}
	}

	[Fact]
	public void WindowFromTheStart()
	{
		UseDummyVideo();
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new SdlWindowPlugin
		{
			Title = "Game",
			Window = new Window { Mode = WindowMode.BorderlessFullscreen, ResizeConstraints = new() { MinWidth = 640, MinHeight = 360 } },
		});
		using var sdl = app.GetResource<SdlWindow>();
		var image = Image.FromPixels(2, 2, new byte[16]);
		foreach (var (_, window) in app.GetWorld().Query<Data<Window>, With<PrimaryWindow>>())
		{
			Assert.Equal(("Game", WindowMode.BorderlessFullscreen), (window.Ref.Title, window.Ref.Mode));
			window.Ref.Icon = new WindowIcon(image.Width, image.Height, image.Data!);
		}
		app.Update();
	}

	[Fact]
	public void SeveralWindows()
	{
		UseDummyVideo();
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new SdlWindowPlugin { Title = "Game" });
		using var sdl = app.GetResource<SdlWindow>();
		app.AddSystem((Commands commands) =>
		{
			var map = commands.Spawn().Insert(new Window { Title = "Map", LogicalSize = new(400, 300) });
			commands.Spawn()
				.Insert(new Camera2d())
				.Insert(new Camera { Target = new RenderTarget { Window = map.Id } });
		})
		.InStage(Stage.Startup).Build();

		app.AddSystem((Commands commands, EventReader<WindowCloseRequested> requests, Query<View<Window>, Without<PrimaryWindow>> others) =>
		{
			foreach (var request in requests)
			{
				if (others.Contains(request.Window))
					commands.Entity(request.Window).Despawn();
			}
		})
		.InStage(Stage.Update).Build();
		(ulong, string)[] Windows()
		{
			List<(ulong, string)> all = [];
			foreach (var (entity, window) in app.GetWorld().Query<Data<Window>>())
				all.Add((entity.Ref, window.Ref.Title));
			return [.. all.OrderBy(window => window.Item2)];
		}
		app.Update();
		app.Update();
		Assert.Equal(["Game", "Map"], Windows().Select(window => window.Item2));
		foreach (var (entity, _) in Windows())
			app.SendEvent(new WindowCloseRequested(entity));
		app.Update();
		app.Update();
		Assert.Equal(["Game"], Windows().Select(window => window.Item2));
	}

	private struct Player { public ulong Pad; }

	[Fact]
	public void AStickForTheThumb()
	{
		var app = NewApp().AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		OpenWindow(app);
		var id = app.GetWorld().Entity().Set(new Player()).Set(new Transform()).ID;
		app.AddSystem((Res<Touches> touches, Query<Data<Transform>, With<Player>> players, Query<View<Window>, With<PrimaryWindow>> windows, Res<Time> time) =>
		{
			foreach (var (_, window) in windows)
				foreach (var touch in touches.Value.Iter())
				{
					if (touch.StartPosition.X > window.Ref.LogicalSize.X / 2)
						continue;
					var push = Vector2.Clamp(touch.Distance / 60, -Vector2.One, Vector2.One);
					foreach (var (_, player) in players)
						player.Ref.Translation += new Vector3(push.X, -push.Y, 0) * 200 * time.Value.Frame; // Y is down in the window
				}
		})
		.InStage(Stage.Update).Build();

		var touches = app.GetResource<Touches>();
		app.GetResource<Time>().Frame = 0.1f;
		touches.Feed(new() { Phase = TouchPhase.Started, Id = 1, Position = new(100, 100) });
		touches.Feed(new() { Phase = TouchPhase.Started, Id = 2, Position = new(1000, 100) });
		touches.Feed(new() { Phase = TouchPhase.Moved, Id = 1, Position = new(400, 130) });
		touches.Feed(new() { Phase = TouchPhase.Moved, Id = 2, Position = new(0, 0) });
		app.Update();
		Assert.Equal(new Vector3(20, -10, 0), app.GetWorld().Get<Transform>(id).Translation);
	}

	[Fact]
	public void AMapUnderTwoFingers()
	{
		var app = NewApp().AddPlugin(new InputPlugin());
		OpenWindow(app);
		var camera = app.GetWorld().Entity().Set(new Camera2d()).ID;
		app.AddSystem((EventReader<PinchGesture> pinches, EventReader<PanGesture> pans, Query<Data<Transform>, With<Camera2d>> cameras) =>
		{
			foreach (var (_, camera) in cameras)
			{
				foreach (var pinch in pinches)
					camera.Ref.Scale /= 1 + pinch.Value;
				foreach (var pan in pans)
					camera.Ref.Translation += new Vector3(-pan.Value.X, pan.Value.Y, 0) * camera.Ref.Scale.X;
			}
		})
		.InStage(Stage.Update).Build();

		foreach (var (phase, a, b) in new[] { (TouchPhase.Started, 500f, 600f), (TouchPhase.Moved, 450, 650), (TouchPhase.Moved, 470, 670) })
		{
			app.GetResource<Touches>().Feed(new() { Phase = phase, Id = 1, Position = new(a, 300) });
			app.GetResource<Touches>().Feed(new() { Phase = phase, Id = 2, Position = new(b, 300) });
			app.Update();
		}
		var transform = app.GetWorld().Get<Transform>(camera);
		Assert.Equal((new Vector3(0.5f), new Vector3(-10, 0, 0)), (transform.Scale, transform.Translation));
	}

	[Fact]
	public void Gamepads()
	{
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new InputPlugin()).AddPlugin(new TimePlugin());
		var known = new HashSet<ulong>();
		app.AddSystem((EventReader<GamepadConnectionEvent> events, Commands commands) =>
		{
			foreach (var e in events)
				if (e.Connected && known.Add(e.Gamepad)) // a pad that comes back is the same entity
					commands.Spawn().Insert(new Player { Pad = e.Gamepad }).Insert(Transform.FromXY(0, 0));
		})
		.InStage(Stage.Update).Build();

		app.AddSystem((Query<Data<Player, Transform>> players, Query<View<Gamepad>> pads, EventWriter<GamepadRumbleRequest> rumble, Res<Time> time) =>
		{
			foreach (var (_, player, transform) in players)
			{
				if (!pads.TryGet(player.Ref.Pad, out var row))
					continue; // unplugged
				row.Deconstruct(out var pad);
				var speed = 200 + 300 * pad.Ref.Get(GamepadButton.RightTrigger2);
				transform.Ref.Translation += new Vector3(pad.Ref.LeftStick, 0) * speed * time.Value.Frame;
				if (pad.Ref.JustPressed(GamepadButton.South))
					rumble.Send(GamepadRumbleRequest.Add(player.Ref.Pad, TimeSpan.FromSeconds(0.2), new(StrongMotor: 0.8f, WeakMotor: 0.3f)));
			}
		})
		.InStage(Stage.Update).Build();

		app.AddSystem((Query<Data<GamepadSettings>> pads) =>
		{
			foreach (var (_, settings) in pads)
			{
				settings.Ref.DefaultAxisSettings = new() { DeadzoneLowerbound = -0.15f, DeadzoneUpperbound = 0.15f };
				settings.Ref.ButtonSettings = new() { [GamepadButton.RightTrigger2] = new() { PressThreshold = 0.3f, ReleaseThreshold = 0.2f } };
			}
		})
		.InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.F1)).Build();

		var (input, keyboard) = (app.GetResource<GamepadInput>(), app.GetResource<KeyboardInput>());
		app.GetResource<Time>().Frame = 0.1f;
		var pad = input.Connect("Pad");
		input.Set(pad, GamepadAxis.LeftStickX, 1);
		input.Set(pad, GamepadButton.RightTrigger2, 1);
		input.Set(pad, GamepadButton.South, 1);
		app.Update(); // spawns the player
		Assert.Equal(new Vector3(0, 0, 0), Player());

		input.Set(pad, GamepadButton.South, 0);
		app.Update();
		Assert.Equal(50, Player().X, 1e-3f);
		input.Set(pad, GamepadButton.South, 1);
		app.Update();
		app.Update();
		Assert.Equal(new(0.8f, 0.3f), input.Rumble(pad));

		keyboard.SetSnapshot([KeyCode.F1]);
		keyboard.Update(0);
		input.Set(pad, GamepadAxis.LeftStickX, 0.12f);
		app.Update();
		input.Set(pad, GamepadButton.RightTrigger2, 0.25f);
		app.Update();
		foreach (var (_, state) in app.GetWorld().Query<Data<Gamepad>>())
			Assert.Equal((0f, true), (state.Ref.LeftStick.X, state.Ref.Pressed(GamepadButton.RightTrigger2)));

		input.Disconnect(pad);
		app.Update();
		app.Update();
		input.Connect("Pad");
		app.Update();
		app.Update();
		Player(); // still one

		Vector3 Player()
		{
			var places = new List<Vector3>();
			foreach (var (_, _, transform) in app.GetWorld().Query<Data<Player, Transform>>())
				places.Add(transform.Ref.Translation);
			return Assert.Single(places);
		}
	}

	private static unsafe void PushKey(SDL_Scancode scancode)
	{
		var e = new SDL_Event { key = new() { type = SDL_EventType.SDL_EVENT_KEY_DOWN, scancode = scancode, down = true } };
		Assert.True(SDL_PushEvent(&e));
	}

	private static unsafe void PushText(ReadOnlySpan<byte> literal)
	{
		fixed (byte* text = literal)
		{
			var e = new SDL_Event { text = new() { type = SDL_EventType.SDL_EVENT_TEXT_INPUT, text = text } };
			Assert.True(SDL_PushEvent(&e));
		}
	}

	[Fact]
	public void Clipboard()
	{
		UseDummyVideo();
		var app = new App(new World(), ThreadingMode.Single).AddPlugin(new SdlWindowPlugin());
		using var sdl = app.GetResource<SdlWindow>();

		app.AddPlugin(new UiTextEditPlugin());
		app.GetResource<UiClipboard>().Backend = new OsClipboard();

		app.GetResource<UiClipboard>().Text = "copied";
		Assert.Equal("copied", SdlClipboard.Get());
		Assert.IsType<OsClipboard>(app.GetResource<ActiveTextEdit>().ClipboardStore.Backend);
		Assert.False(app.GetResource<UiClipboard>().OsRefusedWrite);
	}

	[GpuFact]
	public void UiFontsAndZoom()
	{
		using var h = new RenderHarness(200, 100);
		var app = h.App;
		app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf"), Target = new() { Image = h.Target } });
		app.GetResource<UiFontRegistry>().Register(1, Font.FromFile("Content/fonts/Roboto-Regular.ttf"));
		app.GetResource<UiZoom>().Value = 1.5f;   // everything half as large again, and sharp

		ulong label = 0, missing = 0;
		app.AddSystem((Commands commands) =>
		{
			label = commands.Spawn().Insert(new Node()).Insert(new Text("Hello")).Insert(new TextFont { FontId = 1, Size = 20 }).Id;
			missing = commands.Spawn().Insert(new Node()).Insert(new Text("Hello")).Insert(new TextFont { FontId = 7, Size = 20 }).Id;
			commands.Spawn().Insert(new BackgroundColor(UiColor.Red))
				.Insert(new Node { PositionType = PositionType.Absolute, Left = Val.Px(100), Width = Val.Px(20), Height = Val.Px(20) });
		}).InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Contains("id 7", Assert.Single(h.Errors).Error.Message);
		Assert.Equal(20, app.GetWorld().Get<ComputedNode>(label).Size.Y);
		Assert.Equal(0, app.GetWorld().Get<ComputedNode>(missing).Size.X);
		Assert.Equal((0, 0, 0, 255), h.Pixel(148, 28));
		Assert.Equal((255, 0, 0, 255), h.Pixel(152, 28));
		Assert.Equal((0, 0, 0, 255), h.Pixel(182, 28));
	}

	[GpuFact]
	public void UiPluginOfTheApp()
	{
		using var h = new RenderHarness();
		var app = h.App;
		var fonts = new UiFontRegistry();
		app.AddPlugin(new UiPlugin { TextMeasurer = new FontTextMeasurer(fonts) });
		app.AddResource(fonts);   // after UiPlugin, in place of the empty one it adds
		app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf") });

		var label = app.GetWorld().Entity().Set(new Node { AlignSelf = AlignSelf.Start }).Set(new Text("Hello")).Set(new TextFont { Size = 20 }).ID;
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.Equal(new FontTextMeasurer(fonts).MeasureText("Hello", 0, 20, 0).Width, app.GetWorld().Get<ComputedNode>(label).Size.X, 1f);
	}

	[GpuFact]
	public void UiImages()
	{
		using var h = new RenderHarness(200, 200);
		h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = h.Target } });
		h.App.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var pepe = images.Value.Add(Image.FromPixels(1, 1, [255, 255, 255, 255]));
			var parent = commands.Spawn().Insert(new Node { FlexDirection = FlexDirection.Column, AlignItems = AlignItems.Start });
			var round = commands.Spawn()
				.Insert(new Node { Width = Val.Px(64), Height = Val.Px(64) })
				.Insert(new UiImage { ImageData = pepe })
				.Insert(BorderRadius.All(32));
			var tiled = commands.Spawn()
				.Insert(new Node { Width = Val.Px(200), Height = Val.Px(100) })
				.Insert(new UiImage { ImageData = new UiImageDraw { Image = pepe, Fit = new ImageFit { Size = BackgroundSize.Contain }, Repeat = true, Opacity = 0.5f } });
			commands.AddChild(parent, round);
			commands.AddChild(parent, tiled);
		}).InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();

		Assert.Empty(h.Errors);
		Assert.Equal((255, 255, 255, 255), h.Pixel(32, 32));
		Assert.Equal((0, 0, 0, 255), h.Pixel(2, 2));          // the corner is round
		Assert.InRange(h.Pixel(10, 114).R, 127, 128);
		Assert.InRange(h.Pixel(190, 114).R, 127, 128);        // tiled to the other end
	}

	[GpuFact]
	public void ABrokenShaderIsReportedUntilItChanges()
	{
		using var h = new RenderHarness();
		var log = new List<string>();
		h.App.SetErrorHandler((source, error) => log.Add($"{source}: {error.Message}"));
		var shader = h.Shaders.Add(new Shader { Source = "#import tinyecs::mesh2d\n@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return nonsense; }" });
		h.App.AddPlugin(new Material2dPlugin<StripeMaterial> { FragmentShader = shader });
		h.Spawn(new Mesh2d { Mesh = h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) },
			new MeshMaterial2d<StripeMaterial> { Material = h.App.GetResource<Assets<StripeMaterial>>().Add(new() { Color = Color.Green, Stripes = 1 }) });
		for (var i = 0; i < 4; i++)
			h.Frame();

		Assert.Equal(2, log.Count);
		Assert.Contains(log, l => l.Contains("nonsense"));
		Assert.Contains(log, l => l.Contains(nameof(StripeMaterial)));
		h.Shaders.GetMut(shader).Source = StripeMaterial.Shader;
		h.Frame();
		h.Frame();
		Assert.Equal(2, log.Count);
		Assert.NotEqual((0, 0, 0, 255), h.Pixel(45, 32));
	}

	private sealed class SeenSprites { public int Count; }

	private sealed class CountPlugin(Action<int> print) : IPlugin
	{
		public void Build(App app)
		{
			var render = app.GetResource<RenderApp>().App;      // after WgpuPlugin
			render.AddResource(new SeenSprites());

			app.AddSystem((Query<View<ViewVisibility>, With<Sprite>> sprites, RenderRes<SeenSprites> seen) =>
			{
				seen.Value.Count = 0;
				foreach (var (_, visible) in sprites)
					if (visible.Ref.Value)
						seen.Value.Count++;
			})
			.InStage(RenderStages.Extract).Build();

			render.AddSystem((Res<SeenSprites> seen) => print(seen.Value.Count))
				.InStage(RenderSteps.Finish).Before(FinishSets.Present).Build();
		}
	}

	[GpuFact]
	public void PluginInTheRenderApp()
	{
		using var h = new RenderHarness();
		var printed = new List<int>();
		h.App.AddPlugin(new CountPlugin(printed.Add));
		h.Spawn(Sprite.FromColor(Color.Red, new(8, 8)));
		h.Spawn(Sprite.FromColor(Color.Red, new(8, 8)), Transform.FromXY(5000, 0));
		h.Frame();
		h.Frame();
		Assert.Equal([1, 1], printed);
		Assert.Empty(h.Errors);
	}

	private struct MyGpuPlugin(BlankDevice device) : IPlugin
	{
		public void Build(App app)
		{
			if (app.IsPluginAdded<RenderPlugin>())
				return;                             // or the device you open would be nobody's
			app.AddPlugin(new RenderPlugin { Device = device, OwnsDevice = true });
		}
	}

	[Fact]
	public void PluginOfAnotherImplementation()
	{
		var device = new BlankDevice();
		var app = new App(new World(), ThreadingMode.Single);
		app.AddPlugin(new MyGpuPlugin(device));
		app.Update();
		Assert.Same(device, app.GetResource<RenderApp>().Device);
		app.GetResource<RenderApp>().Dispose();
		Assert.Equal([0], device.Disposals);
	}

	// The limits the page names.
	[Fact]
	public void ChangedDoesNotSeeGlobalTransform()
	{
		var app = NewApp();
		var entity = app.GetWorld().Entity().Set(new Transform()).ID;
		var changes = 0;
		app.AddSystem((Query<View<GlobalTransform>, Changed<GlobalTransform>> moved) => { foreach (var _ in moved) changes++; })
			.InStage(Stage.Last).Build();
		app.Update();
		changes = 0;

		app.GetWorld().Get<Transform>(entity).Translation.X = 5;
		app.Update();
		Assert.Equal(5, app.GetWorld().Get<GlobalTransform>(entity).Translation.X);
		Assert.Equal(0, changes);
	}

	public struct CooldownMaterial : IUiMaterial<CooldownMaterial>
	{
		public Color Color;
		public float Left;   // 1 to 0

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.Uniform(0, Color.ToLinear());
			builder.Uniform(1, Left);
		}

		public const string Shader = """
			#import tinyecs::ui_material
			@group(2) @binding(0) var<uniform> color: vec4f;
			@group(2) @binding(1) var<uniform> left: f32;

			@fragment fn fragment(in: UiVertexOutput) -> @location(0) vec4f {
			    let from_center = in.uv - 0.5;
			    let turn = atan2(-from_center.x, from_center.y) / 6.2831853 + 0.5;   // 0 at the top, clockwise
			    return ui_color(vec4f(color.rgb, color.a * step(1.0 - left, turn) * ui_shape(in)));
			}
			""";
	}

	[GpuFact]
	public void MaterialForANode()
	{
		using var h = new RenderHarness(40, 40);
		var app = h.App;
		app.AddPlugin(new UiRenderPlugin { Target = new() { Image = h.Target } });
		var shader = app.GetResource<Assets<Shader>>().Add(new Shader { Source = CooldownMaterial.Shader });
		app.AddPlugin(new UiMaterialPlugin<CooldownMaterial> { FragmentShader = shader });   // after UiRenderPlugin

		app.AddSystem((Commands commands, ResMut<Assets<CooldownMaterial>> materials) =>
		{
			commands.Spawn()
				.Insert(new Node { Width = Val.Px(40), Height = Val.Px(40) })
				.Insert(BorderRadius.All(8))
				.Insert(new BackgroundColor(UiColor.White))
				.Insert(new MaterialNode<CooldownMaterial>
				{
					Material = materials.Value.Add(new CooldownMaterial { Color = Color.Black with { A = 0.7f }, Left = 0.25f }),
				});
		})
		.InStage(Stage.Startup).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		// The last quarter of the turn, 30% of the white under it.
		Assert.InRange(h.Pixel(10, 10).R, 76, 77);
		Assert.Equal(255, h.Pixel(30, 10).R);
		Assert.Equal(255, h.Pixel(10, 30).R);
		Assert.Equal(0, h.Pixel(0, 0).R);
	}

	[GpuFact]
	public void CameraInANode()
	{
		using var h = new RenderHarness(80, 60);
		var app = h.App;
		app.AddPlugin(new UiRenderPlugin { Target = new() { Image = h.Target } });
		Handle<Image> made = default;
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var image = images.Value.Add(Image.NewRenderTarget(1, 1));
			var camera = commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new Camera { Target = new() { Image = image }, Order = -1 })
				.Insert(Transform.FromXYZ(0, 0, 5));

			commands.Spawn()
				.Insert(new Node { Width = Val.Percent(50), Height = Val.Percent(50) })
				.Insert(new ViewportNode { Camera = camera.Id });
			made = image;
		})
		.InStage(Stage.Startup).Build();
		app.GetResource<ClearColor>().Value = Color.Red;
		for (var i = 0; i < 4; i++)
			h.Frame();
		Assert.Empty(h.Errors);
		Assert.True(h.Images.TryGet(made, out var shown));
		Assert.Equal((40, 30), (shown.Width, shown.Height));
		Assert.Equal((255, 0, 0, 255), h.Pixel(39, 29));
	}

	[Fact]
	public void Screenshots()
	{
		using var h = new RenderHarness(device: new BlankDevice());
		var app = h.App;
		app.AddPlugin(new InputPlugin());
		var before = Directory.GetCurrentDirectory();
		var folder = Directory.CreateTempSubdirectory("doc").FullName;
		app.GetWorld().Entity().Set(new Window { LogicalSize = new(20, 10), Handle = new(WindowSystem.Win32, 1, 1) }).Set<PrimaryWindow>();
		var minimap = h.Target;
		var average = -1.0;
		try
		{
			Directory.SetCurrentDirectory(folder);
			app.AddSystem((Res<KeyboardInput> keyboard, Commands commands) =>
			{
				if (keyboard.Value.IsPressedOnce(KeyCode.F12))
					commands.Spawn().Insert(Screenshot.PrimaryWindow()).Observe(Screenshot.SaveToDisk("shot.png"));
			})
			.InStage(Stage.Update).Build();
			app.RunSystemOnce((Commands commands) =>
			{
				commands.Spawn().Insert(Screenshot.Image(minimap)).Observe((On<ScreenshotCaptured> captured) =>
				{
					var image = captured.Event.Image;
					average = image.Data!.Average(value => value);
				});
			});
			app.GetResource<KeyboardInput>().SetSnapshot([KeyCode.F12], true);
			app.GetResource<KeyboardInput>().Update(0);
			h.Frame();
			h.Frame();
			Assert.Equal(0, average);
			Assert.Equal((20, 10), (Image.FromFile("shot.png").Width, Image.FromFile("shot.png").Height));
			Assert.Empty(h.Errors);
		}
		finally
		{
			Directory.SetCurrentDirectory(before);
			Directory.Delete(folder, true);
		}
	}

	[Fact]
	public void CamerasToLookAroundWith()
	{
		var app = NewApp();
		app.AddPlugin(new FreeCameraPlugin()).AddPlugin(new PanCameraPlugin());
		app.RunSystemOnce((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera3d()).Insert(new FreeCamera { WalkSpeed = 10 }).Insert(Transform.FromXYZ(0, 2, 8));
			commands.Spawn().Insert(new Camera2d()).Insert(new PanCamera { ZoomTarget = ZoomTarget.Cursor });
		});
		app.GetResource<Time>().Frame = 0.1f;
		app.GetResource<KeyboardInput>().SetSnapshot([KeyCode.W], true);
		app.GetResource<KeyboardInput>().Update(0);
		app.Update();
		Assert.Equal(new(0, 2, 7), app.GetWorld().Get<Transform>(Only<FreeCamera>(app)).Translation);
		Assert.Equal(new(0, 50, 0), app.GetWorld().Get<Transform>(Only<PanCamera>(app)).Translation);
	}

	[Fact]
	public void TheFrameRate()
	{
		using var h = new RenderHarness(device: new BlankDevice());
		var app = h.App;
		app.AddPlugin(new UiRenderPlugin { DefaultFont = FontTests.Roboto });
		app.AddPlugin(new FpsOverlayPlugin
		{
			Config = new FpsOverlayConfig
			{
				TextConfig = new TextFont { Size = 24 },
				FrameTimeGraphConfig = FrameTimeGraphConfig.Target(144),
			},
		});
		app.GetResource<Time>().Frame = 0.01f;
		h.Frame();
		h.Frame();
		foreach (var (_, text) in app.GetWorld().Query<Data<Text>>())
			Assert.Equal("FPS: 100.00", text.Ref.Value);
		app.GetResource<FpsOverlayConfig>().Enabled = false;
		h.Frame();
		foreach (var (_, node) in app.GetWorld().Query<Data<UI.Node>, With<Text>>())
			Assert.Equal(Display.None, node.Ref.Display);
		Assert.Empty(h.Errors);
	}

	[GpuFact]
	public void WhatIsHidden()
	{
		using var h = new RenderHarness(camera: false, plugins: with => with.AddPlugin(new PbrPlugin()));
		var app = h.App;
		app.AddSystem((Commands commands) =>
		{
			commands.Spawn()
				.Insert(new Camera3d())
				.Insert(new OcclusionCulling());
			commands.Spawn().Insert(new Mesh3d { Mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }).Insert(Transform.FromXYZ(0, 0, -5))
				.Insert(new MeshMaterial3d<StandardMaterial> { Material = app.GetResource<Assets<StandardMaterial>>().Add(new()) });
		}).InStage(Stage.Startup).Build();
		// To the harness's image, as there is no window.
		app.AddSystem((Query<Data<Camera>> cameras) =>
		{
			foreach (var (_, camera) in cameras)
				camera.Ref.Target = new() { Image = h.Target };
		}).InStage(Stage.Update).Build();
		h.Frame();
		h.Frame();
		Assert.Empty(h.Errors);
		Assert.NotNull(h.Render.App.GetResource<Mesh3dDrawer<StandardMaterial>>().UnhiddenOf(0));
	}

	[GpuFact]
	public void CoarserFromAfar()
	{
		using var h = new RenderHarness(camera: false, plugins: with => with.AddPlugin(new PbrPlugin()));
		var app = h.App;
		var meshes = app.GetResource<Assets<Mesh>>();
		var (tree, coarse) = (meshes.Add(Mesh.UvSphere(2)), meshes.Add(Mesh.Cuboid(3, 3, 3)));
		var bark = app.GetResource<Assets<StandardMaterial>>().Add(new() { Unlit = true });
		app.AddSystem((Commands commands) =>
		{
			var near = new VisibilityRange { StartMargin = new(0, 0), EndMargin = new(40, 50) };       // whole until 40 metres, gone at 50
			var far = new VisibilityRange { StartMargin = new(40, 50), EndMargin = new(400, 450) };     // the other way round
			commands.Spawn().Insert(new Mesh3d { Mesh = tree }).Insert(new MeshMaterial3d<StandardMaterial> { Material = bark }).Insert(near);
			commands.Spawn().Insert(new Mesh3d { Mesh = coarse }).Insert(new MeshMaterial3d<StandardMaterial> { Material = bark }).Insert(far);
		}).InStage(Stage.Startup).Build();
		var camera = app.GetWorld().Entity().Set(new Transform()).Set(new Camera3d()).Set(Tonemapping.None).Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = h.Target } });
		int At(float distance)
		{
			camera.Get<Transform>().Translation.Z = distance;
			h.Frame();
			return Enumerable.Range(0, 64 * 64).Count(i => h.Pixel(i % 64, i / 64) == (255, 255, 255, 255));
		}
		Assert.InRange(At(39), 40, 60);
		Assert.InRange(At(45), 5, 60);
		Assert.True(At(100) > 0);
		Assert.Equal(0, At(451));

		// The shader of the reader's own.
		app.AddPlugin(new MaterialPlugin<Stripes3d> { FragmentShader = h.Shaders.Add(new Shader { Source = """
			#import tinyecs::mesh3d
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			#ifdef VISIBILITY_RANGE_DITHER
			    tinyecs_visibility_range_dither(in);
			#endif
			    return vec4f(1);
			}
			""" }) });
		app.GetWorld().Entity().Set(new Mesh3d { Mesh = meshes.Add(Mesh.Rectangle(1000, 1000)) }).Set(new MeshMaterial3d<Stripes3d> { Material = app.GetResource<Assets<Stripes3d>>().Add(new()) })
			.Set(new VisibilityRange { EndMargin = new(400, 600) });
		Assert.Equal(64 * 64 / 2, At(500));
		Assert.Empty(h.Errors);
	}

	[Fact]
	public void Wireframes()
	{
		using var h = new RenderHarness(plugins: with => with.AddPlugin(new PbrPlugin()), device: new BlankDevice());
		var app = h.App;
		app.AddPlugin(new WireframePlugin()).AddPlugin(new Wireframe2dPlugin());
		var mesh = app.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid());
		var tree = h.Spawn(new Mesh3d { Mesh = mesh });
		var other = h.Spawn(new Mesh3d { Mesh = mesh });
		app.AddSystem((Commands commands) => { commands.Entity(tree).Insert<Wireframe>().Insert(new WireframeColor { Color = Color.Green }); }).InStage(Stage.Startup).Build();
		h.Frame();
		Color ColorOf(ulong entity) => app.GetResource<Assets<WireframeMaterial>>().TryGet(h.Get<MeshMaterial3d<WireframeMaterial>>(entity).Material, out var material) ? material.Color : default;
		Assert.Equal(Color.Green, ColorOf(tree));
		Assert.False(app.GetWorld().Has<MeshMaterial3d<WireframeMaterial>>(other));

		var config = app.GetResource<WireframeConfig>();
		config.Global = true;
		config.DefaultColor = Color.Srgb(1, 1, 0);
		h.Frame();
		Assert.Equal((Color.Green, Color.Srgb(1, 1, 0)), (ColorOf(tree), ColorOf(other)));
		Assert.Empty(h.Errors);
	}
}
