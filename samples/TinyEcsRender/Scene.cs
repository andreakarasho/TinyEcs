using System.Numerics;
using TinyEcs;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Paint;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using Color = TinyEcs.Bevy.Render.Color;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

namespace TinyEcsRender;

struct MainCamera;
struct Minimap;
/// <summary>On the main camera's child: shows on the minimap what that camera sees.</summary>
struct ViewMarker;
struct Spin;
struct Chomp;

/// <summary>An image with waves in it.</summary>
struct WaveMaterial : IMaterial2d<WaveMaterial>
{
	public Vector4 Color;
	public Handle<Image> Texture;
	public float Seconds;

	public readonly AlphaMode2d AlphaMode => AlphaMode2d.Blend;

	public readonly void Bind(ref BindGroupBuilder builder)
	{
		builder.Uniform(0, Color);
		builder.Texture(1, Texture);
		builder.Sampler(2, Texture);
		builder.Uniform(3, Seconds);
	}

	public const string Shader = """
		#import tinyecs::mesh2d
		@group(2) @binding(0) var<uniform> color: vec4f;
		@group(2) @binding(1) var image: texture_2d<f32>;
		@group(2) @binding(2) var image_sampler: sampler;
		@group(2) @binding(3) var<uniform> seconds: f32;

		@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f {
			let wave = vec2f(sin(in.uv.y * 9.0 + seconds * 2.0), sin(in.uv.x * 12.0 + seconds * 3.0)) * 0.12;
			return color * textureSample(image, image_sampler, in.uv * vec2f(6.0, 3.0) + wave);
		}
		""";
}

/// <summary>Sprites on the left, meshes on the right, a minimap, and a window to type in. The arrow keys move the camera
/// once Escape has left the text field, and so does the left stick of a gamepad.</summary>
sealed class ScenePlugin : IPlugin
{
	private const int ChompFrames = 6;
	private static readonly Vector2 World = new(1920, 1080);
	private static readonly Vector2 MinimapSize = new(240, 135);
	private const float MinimapMargin = 20;

	public RenderTarget Target;
	/// <summary>Logical size of an image as <see cref="Target"/>. A window knows its own.</summary>
	public Vector2 Size;
	/// <summary>Physical pixels per logical one of an image as <see cref="Target"/>. A window knows its own.</summary>
	public float Scale = 1;

	public void Build(App app)
	{
		app.AddPlugin(new DriftPlugin { Area = World });
		var shader = app.GetResource<Assets<Shader>>().Add(new Shader { Source = WaveMaterial.Shader });
		app.AddPlugin(new Material2dPlugin<WaveMaterial> { FragmentShader = shader });

		app.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<TextureAtlasLayout>> layouts, ResMut<Assets<Font>> fonts) => SpawnSprites(commands, images.Value, layouts.Value, fonts.Value))
			.InStage(Stage.Startup).Build();
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images, ResMut<Assets<Mesh>> meshes, ResMut<Assets<ColorMaterial>> colors, ResMut<Assets<WaveMaterial>> waves)
				=> SpawnMeshes(commands, images.Value, meshes.Value, colors.Value, waves.Value))
			.InStage(Stage.Startup).Build();
		app.AddSystem((Commands commands) => SpawnCameras(commands)).InStage(Stage.Startup).Build();
		app.AddSystem((Commands commands, Res<UiTextMeasure> measure, ResMut<Assets<Image>> images) => SpawnUi(commands, TextEditMeasurer.For(measure.Value.Measurer), images.Value))
			.InStage(Stage.Startup)
			.Label("raylib:create-window") // UiDemoPlugin, shared with the Raylib sample, asks for a system of this name
			.Build();

		app.AddSystem((Query<Data<Transform>, With<Spin>> spinning, Res<Time> time) =>
		{
			foreach (var (_, transform) in spinning)
				transform.Ref.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, time.Value.Total / 1000);
		}).InStage(Stage.Update).Build();

		app.AddSystem((Query<Data<Sprite>, With<Chomp>> chomping, Res<Time> time) =>
		{
			foreach (var (_, sprite) in chomping)
				sprite.Ref.Atlas = sprite.Ref.Atlas!.Value with { Index = (int)(time.Value.Total / 90) % ChompFrames };
		}).InStage(Stage.Update).Build();

		app.AddSystem((Query<Data<MeshMaterial2d<WaveMaterial>>> waving, ResMut<Assets<WaveMaterial>> materials, Res<Time> time) =>
		{
			foreach (var (_, material) in waving)
				materials.Value.GetMut(material.Ref.Material).Seconds = time.Value.Total / 1000;
		}).InStage(Stage.Update).Build();

		app.AddSystem((Query<Data<Transform>, With<MainCamera>> cameras, Query<View<Gamepad>> pads, Res<KeyboardInput> keyboard, Res<Time> time) =>
		{
			var step = 400 * time.Value.Frame;
			var stick = Vector2.Zero;
			foreach (var (_, pad) in pads)
				stick += pad.Ref.LeftStick;
			foreach (var (_, transform) in cameras)
			{
				transform.Ref.Translation.X += step * (Held(KeyCode.Right) - Held(KeyCode.Left) + stick.X);
				transform.Ref.Translation.Y += step * (Held(KeyCode.Up) - Held(KeyCode.Down) + stick.Y);
			}

			int Held(KeyCode key) => keyboard.Value.IsPressed(key) ? 1 : 0;
		}).InStage(Stage.Update).Build();

		app.AddSystem((Res<KeyboardInput> keyboard, ResMut<InputFocus> focus) =>
		{
			if (keyboard.Value.IsPressedOnce(KeyCode.Escape))
				focus.Value.Clear();
		}).InStage(Stage.Update).Build();

		app.AddSystem((Query<View<Window>, With<PrimaryWindow>> windows, Query<Data<Camera>, With<Minimap>> minimaps, Query<Data<Sprite>, With<ViewMarker>> markers) =>
		{
			foreach (var (_, window) in windows)
			{
				var (size, scale) = Target.Image == default ? (window.Ref.LogicalSize, window.Ref.ScaleFactor) : (Size, Scale);
				// A viewport is in physical pixels.
				foreach (var (_, camera) in minimaps)
					camera.Ref.Viewport = new Viewport
					{
						X = (int)((size.X - MinimapMargin - MinimapSize.X) * scale),
						Y = (int)(MinimapMargin * scale),
						Width = (int)(MinimapSize.X * scale),
						Height = (int)(MinimapSize.Y * scale),
					};
				foreach (var (_, marker) in markers)
					marker.Ref.CustomSize = size;
			}
		}).InStage(Stage.Update).Build();
	}

	private void SpawnCameras(Commands commands)
	{
		var camera = commands.Spawn()
			.Insert(new Camera2d())
			.Insert(new MainCamera())
			.Insert(new Camera { Target = Target })
			.Insert(new Projection { Scale = 1 / Scale });
		var marker = commands.Spawn()
			.Insert(new ViewMarker())
			.Insert(Sprite.FromColor(Color.White with { A = 0.05f }, Size))
			.Insert(Transform.FromXYZ(0, 0, 10))
			.Insert(RenderLayers.Layer(1));
		commands.AddChild(camera, marker);

		commands.Spawn()
			.Insert(new Camera2d())
			.Insert(new Minimap())
			.Insert(new Camera { Order = 1, Target = Target, ClearColor = ClearColorConfig.Custom(Color.FromHex(0x101820FF)) })
			.Insert(new Projection { ScalingMode = ScalingMode.Fixed(World.X, World.Y) })
			.Insert(new RenderLayers { Mask = 0b11 });
	}

	private static void SpawnSprites(Commands commands, Assets<Image> images, Assets<TextureAtlasLayout> layouts, Assets<Font> fonts)
	{
		var pepe = images.Add(Pepe());
		var random = new Random(1);
		for (var i = 0; i < 60; i++)
		{
			commands.Spawn()
				.Insert(new Sprite { Image = pepe, Color = Color.White with { A = 0.5f } })
				.Insert(Transform.FromXYZ((random.NextSingle() - 0.5f) * World.X, (random.NextSingle() - 0.5f) * World.Y, -1))
				.Insert(new Drift { Velocity = new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * 200 });
		}

		commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new(80, 80) }).Insert(Transform.FromXY(-580, 290));
		commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new(80, 80), Color = Color.FromHex(0xFF8040FF) }).Insert(Transform.FromXY(-480, 290));
		commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new(80, 80), FlipX = true, FlipY = true }).Insert(Transform.FromXY(-380, 290));
		commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new(80, 80) }).Insert(Transform.FromXY(-270, 290)).Insert(new Spin());
		commands.Spawn()
			.Insert(new Sprite { Image = pepe, CustomSize = new(200, 50), ImageMode = SpriteImageMode.Tiled(true, true, 0.5f) })
			.Insert(Transform.FromXY(-520, 200));

		var chomp = new TextureAtlas { Layout = layouts.Add(TextureAtlasLayout.FromGrid(new(ChompSize, ChompSize), ChompFrames, 1)) };
		var chomper = images.Add(ChompImage());
		for (var i = 0; i < 2; i++)
			commands.Spawn()
				.Insert(new Sprite { Image = chomper, Atlas = chomp, CustomSize = new(64, 64), FlipX = i == 1 })
				.Insert(Transform.FromXY(-370 + 90 * i, 200))
				.Insert(new Chomp());

		var font = fonts.Add(Font.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "fonts", "Roboto-Regular.ttf")));
		commands.Spawn()
			.Insert(new Text2d("Text in the world,\nalso on the minimap") { Font = font, FontSize = 28, Justify = Justify.Center })
			.Insert(Transform.FromXYZ(-460, 120, 1));
	}

	internal static Image Pepe() => Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Content", "pepe.png"));

	private const int ChompSize = 32;

	/// <summary>The pictures of the atlas, side by side: a yellow disc whose mouth opens and shuts.</summary>
	private static Image ChompImage()
	{
		var pixels = new byte[ChompFrames * ChompSize * ChompSize * 4];
		for (var i = 0; i < pixels.Length / 4; i++)
		{
			var frame = i / ChompSize % ChompFrames;
			var x = i % ChompSize - ChompSize / 2 + 0.5f;
			var y = i / (ChompFrames * ChompSize) - ChompSize / 2 + 0.5f;
			var mouth = 0.9f * (1 - MathF.Abs(frame - ChompFrames / 2) / (ChompFrames / 2f));
			if (x * x + y * y < 15 * 15 && MathF.Abs(MathF.Atan2(y, x)) > mouth)
				(pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 3]) = (255, 210, 255);
		}
		var image = Image.FromPixels(ChompFrames * ChompSize, ChompSize, pixels);
		image.Filter = ImageFilter.Nearest;
		return image;
	}

	private static void SpawnMeshes(Commands commands, Assets<Image> images, Assets<Mesh> meshes, Assets<ColorMaterial> colors, Assets<WaveMaterial> waves)
	{
		var pepe = Pepe();
		pepe.AddressMode = ImageAddressMode.Repeat;
		var tile = images.Add(pepe);

		// Opaque: the alpha of the image counts for nothing, so its hidden green shows.
		Show(meshes.Add(Mesh.RegularPolygon(55, 6)), new() { Texture = tile }, new(230, 60, 0));
		Show(meshes.Add(new()
		{
			Positions = [new(0, 55, 0), new(-55, -45, 0), new(55, -45, 0)],
			Colors = [Color.Red.ToLinear(), Color.Green.ToLinear(), Color.Blue.ToLinear()],
		}), new(), new(360, 60, 0));
		var circle = meshes.Add(Mesh.Circle(40));
		Show(circle, new() { Color = Color.FromHex(0xE05050B0), AlphaMode = AlphaMode2d.Blend }, new(480, 80, 0));
		Show(circle, new() { Color = Color.FromHex(0x50E050B0), AlphaMode = AlphaMode2d.Blend }, new(520, 80, 1));
		Show(circle, new() { Color = Color.FromHex(0x5050E0B0), AlphaMode = AlphaMode2d.Blend }, new(500, 45, 2));

		commands.Spawn()
			.Insert(new Mesh2d { Mesh = meshes.Add(Mesh.Rectangle(400, 200)) })
			.Insert(new MeshMaterial2d<WaveMaterial> { Material = waves.Add(new() { Color = new(0.6f, 0.9f, 1, 0.9f), Texture = tile }) })
			.Insert(Transform.FromXY(390, -170));

		void Show(Handle<Mesh> mesh, ColorMaterial material, Vector3 at) => commands.Spawn()
			.Insert(new Mesh2d { Mesh = mesh })
			.Insert(new MeshMaterial2d<ColorMaterial> { Material = colors.Add(material) })
			.Insert(Transform.FromXYZ(at.X, at.Y, at.Z));
	}

	private static void SpawnUi(Commands commands, ITextEditMeasurer measurer, Assets<Image> images)
	{
		// Around the minimap, which is drawn below the UI.
		commands.Spawn()
			.Insert(new Node
			{
				PositionType = PositionType.Absolute,
				Right = Val.Px(MinimapMargin - 2),
				Top = Val.Px(MinimapMargin - 2),
				Width = Val.Px(MinimapSize.X + 4),
				Height = Val.Px(MinimapSize.Y + 4),
				Border = UiRect.All(2),
			})
			.Insert(new BorderColor(UiColor.White));

		// A window: drag it by any part that is not a field, close it with the right button.
		var notes = commands.Spawn()
			.Insert(new Node
			{
				PositionType = PositionType.Absolute,
				Left = Val.Px(40),
				Top = Val.Px(380),
				Width = Val.Px(340),
				FlexDirection = FlexDirection.Column,
				Padding = UiRect.All(12),
				Gap = Val.Px(10),
				Border = UiRect.All(1),
			})
			.Insert(new UiMovable())
			.Insert(new GlobalZIndex(1))
			.Insert(new BorderColor(UiColor.Rgba(120, 140, 190, 255)))
			.Insert(BorderRadius.All(10))
			.Insert(new BoxShadow { Color = UiColor.Rgba(0, 0, 0, 160), OffsetY = 6, BlurRadius = 18 })
			.Insert(new UiGradient([new Gradient { Degrees = 180, Stops = [(0, UiColor.Rgba(58, 66, 96, 245)), (1, UiColor.Rgba(26, 30, 44, 245))] }]));

		var title = commands.Spawn().Insert(new Node { AlignItems = AlignItems.Center, Gap = Val.Px(8) });
		commands.AddChild(title, commands.Spawn()
			.Insert(new Node { Width = Val.Px(28), Height = Val.Px(28) })
			.Insert(new UiImage { ImageData = images.Add(Pepe()) })
			.Insert(BorderRadius.All(14)));
		commands.AddChild(title, Text("Notes: drag me, type below", 18));
		commands.AddChild(notes, title);

		var font = new TextFont { Size = 16 };
		var name = Field(30, Overflow.Clip);
		commands.AddChild(notes, name);
		UiTextField.Spawn(commands, measurer, name, new() { ContentOffset = new(8, 7), Font = font, Color = UiColor.White, Initial = "One line" });
		var body = Field(110, Overflow.Scroll);
		body.Insert(new ScrollPosition()).Insert(new UiScrollbar { Style = UiScrollbarStyle.Flat, Width = 10 });
		commands.AddChild(notes, body);
		UiTextField.Spawn(commands, measurer, body, new()
		{
			Font = font,
			Color = UiColor.White,
			Multiline = true,
			WrapWidth = 280,
			Initial = "Several lines, wrapped where the box ends. Copy and paste with Ctrl+C and Ctrl+V.\nÀ côté, żółw, Ελλάδα.",
		});

		EntityCommands Text(string value, ushort size) => commands.Spawn()
			.Insert(new Node())
			.Insert(new Text(value))
			.Insert(new TextFont { Size = size })
			.Insert(new TextColor(UiColor.White));

		EntityCommands Field(float height, Overflow overflow) => commands.Spawn()
			.Insert(new Node
			{
				Width = Val.Px(314),
				Height = Val.Px(height),
				Padding = overflow == Overflow.Scroll ? UiRect.All(8) : UiRect.Zero,
				Overflow = overflow,
				Border = UiRect.All(1),
			})
			.Insert(new BackgroundColor(UiColor.Rgba(12, 14, 20, 255)))
			.Insert(new BorderColor(UiColor.Rgba(90, 100, 130, 255)))
			.Insert(BorderRadius.All(4));
	}
}
