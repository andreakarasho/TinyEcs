using System.Numerics;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcsRender;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;
using UiNode = TinyEcs.Bevy.UI.Node;

namespace TinyEcs.Bevy.Render.Tests;

using Gltf = TinyEcs.Bevy.Gltf.Gltf;

/// <summary>What has a handle of an <see cref="AssetServer"/> waits for the file without an error, and shows it once it is there.</summary>
public sealed class AssetServerTests : IDisposable
{
	private static readonly (int, int, int, int) Black = (0, 0, 0, 255), Red = (255, 0, 0, 255), Green = (0, 255, 0, 255);

	private readonly string _folder = Directory.CreateTempSubdirectory("tinyecs-assets-").FullName;
	private RenderHarness _h = null!;

	public void Dispose()
	{
		_h?.Dispose();
		Directory.Delete(_folder, recursive: true);
	}

	private AssetServer Server => _h.App.GetResource<AssetServer>();
	private World World => _h.App.GetWorld();

	private void Start(bool camera = true, Action<App>? plugins = null, RenderDevice? device = null, SystemExecutor? executor = null, string? folder = null)
	{
		_h = new(camera: camera, plugins: app =>
		{
			app.AddPlugin(new AssetPlugin { FilePath = folder ?? _folder });
			plugins?.Invoke(app);
		}, device: device, executor: executor);
	}

	private void WriteRed(string name, int width = 8, int height = 8) => Write(name, [255, 0, 0, 255], width, height);

	private void Write(string name, byte[] pixel, int width, int height)
		=> Png.Write(Path.Combine(_folder, name), [.. Enumerable.Repeat(pixel, width * height).SelectMany(bytes => bytes)], width);

	/// <summary>What changed on the disk is shown.</summary>
	private void ShowsAfterReload(string name, (int, int, int, int) expected, int x = 32, int y = 32)
	{
		Assert.True(Server.Reload(name));
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Equal(expected, _h.Pixel(x, y));
	}

	private void Spawn3dCamera() => World.Entity().Set(Transform.FromXYZ(0, 0, 5).LookingAt(Vector3.Zero, Vector3.UnitY)).Set(Tonemapping.None).Set(new Camera3d())
		.Set(new Camera { ClearColor = ClearColorConfig.Custom(Color.Black), Target = new() { Image = _h.Target } });

	/// <summary>The centre stays black while no file comes, and shows this when they do.</summary>
	private void ShowsOnceItIsThere((int, int, int, int) expected, int x = 32, int y = 32)
	{
		Server.MaxPerFrame = 0;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Equal(Black, _h.Pixel(x, y));
		Server.MaxPerFrame = int.MaxValue;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Empty(_h.Errors);
		Assert.Equal(expected, _h.Pixel(x, y));
	}

	[GpuFact]
	public void ASpriteWaitsForItsImage()
	{
		WriteRed("red.png");
		Start();
		var image = Server.Load<Image>("red.png", image => image.Filter = ImageFilter.Nearest);
		_h.Spawn(new Sprite { Image = image }, new Transform());
		ShowsOnceItIsThere(Red);
		Assert.True(_h.Images.TryGet(image, out var loaded));
		Assert.Equal((8, 8, ImageFilter.Nearest), (loaded.Width, loaded.Height, loaded.Filter));

		// Another picture, of another size.
		Write("red.png", [0, 255, 0, 255], 24, 16);
		ShowsAfterReload("red.png", Green);
		Assert.Equal(Green, _h.Pixel(32 + 10, 32));
		File.WriteAllText(Path.Combine(_folder, "red.png"), "no picture");
		Server.Reload("red.png");
		_h.Frame();
		_h.Frame();
		Assert.Single(_h.Errors);
		_h.Errors.Clear();
		Assert.Equal(Green, _h.Pixel(32, 32));

		// And it is gone when it is unloaded.
		Assert.True(Server.Unload(image));
		_h.Frame();
		Assert.Equal(Black, _h.Pixel(32, 32));
		Assert.Empty(_h.Errors);
		Assert.False(_h.Images.TryGet(image, out _));
	}

	[GpuFact]
	public void ATileMapWaitsForItsTileset()
	{
		WriteRed("tiles.png", 32, 16);
		Start();
		var tileset = Server.Load<Image>("tiles.png", image => image.GridToArray(16, 16));
		World.Entity().Set(new TilemapChunk { ChunkSize = new(1, 1), TileDisplaySize = new(16), Tileset = tileset }).Set(new TilemapChunkTileData { Tiles = [new(1)] });
		ShowsOnceItIsThere(Red);
		Assert.True(_h.Images.TryGet(tileset, out var loaded));
		Assert.Equal(2, loaded.ArrayLayers);
		Write("tiles.png", [0, 255, 0, 255], 48, 16);
		ShowsAfterReload("tiles.png", Green);
	}

	[GpuFact]
	public void AMeshWaitsForTheShaderAndTheImageOfItsMaterial()
	{
		WriteRed("red.png");
		File.WriteAllText(Path.Combine(_folder, "flat.wgsl"), """
			#import tinyecs::mesh2d
			@group(2) @binding(0) var image: texture_2d<f32>;
			@group(2) @binding(1) var image_sampler: sampler;
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return textureSample(image, image_sampler, in.uv); }
			""");
		Start(plugins: app => app.AddPlugin(new Material2dPlugin<Pictured> { FragmentShader = app.GetResource<AssetServer>().Load<Shader>("flat.wgsl") }));
		var material = _h.App.GetResource<Assets<Pictured>>().Add(new() { Image = Server.Load<Image>("red.png") });
		_h.Spawn(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) }, new MeshMaterial2d<Pictured> { Material = material });
		ShowsOnceItIsThere(Red);

		var shader = Path.Combine(_folder, "flat.wgsl");
		File.WriteAllText(shader, File.ReadAllText(shader).Replace("in.uv);", "in.uv).grba;"));
		ShowsAfterReload("flat.wgsl", Green);
		Write("red.png", [0, 255, 0, 255], 16, 4);
		ShowsAfterReload("red.png", Red);
	}

	private struct Pictured : IMaterial2d<Pictured>
	{
		public Handle<Image> Image;

		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Opaque;

		public readonly void Bind(ref BindGroupBuilder builder)
		{
			builder.Texture(0, Image);
			builder.Sampler(1, Image);
		}
	}

	// As docs/render.md says.
	[GpuFact]
	public void AnImportThatComesLaterIsReportedAndRightThen()
	{
		File.WriteAllText(Path.Combine(_folder, "red.wgsl"), "fn red() -> vec4f { return vec4f(1.0, 0.0, 0.0, 1.0); }");
		File.WriteAllText(Path.Combine(_folder, "flat.wgsl"), """
			#import tinyecs::mesh2d
			#import red
			@fragment fn fragment(in: VertexOutput) -> @location(0) vec4f { return red(); }
			""");
		Start(plugins: app => app.AddPlugin(new Material2dPlugin<Flat> { FragmentShader = app.GetResource<AssetServer>().Load<Shader>("flat.wgsl") }));
		_h.Spawn(new Mesh2d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Rectangle(40, 40)) },
			new MeshMaterial2d<Flat> { Material = _h.App.GetResource<Assets<Flat>>().Add(new()) });
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Contains(_h.Errors, e => e.Error.Message.Contains("unknown import 'red'"));
		var errors = _h.Errors.Count;
		Assert.Equal(Black, _h.Pixel(32, 32));

		Server.Load<Shader>("red.wgsl", shader => shader.ImportName = "red");
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(errors, _h.Errors.Count);
		Assert.Equal(Red, _h.Pixel(32, 32));

		// Those that import it follow, and one that is damaged shows nothing until it is mended.
		_h.Errors.Clear();
		File.WriteAllText(Path.Combine(_folder, "red.wgsl"), "fn red() -> vec4f { return vec4f(0.0, 1.0, 0.0, 1.0); }");
		ShowsAfterReload("red.wgsl", Green);
		File.WriteAllText(Path.Combine(_folder, "red.wgsl"), "fn red() -> vec4f { return nothing; }");
		Server.Reload("red.wgsl");
		_h.Frame();
		_h.Frame();
		Assert.NotEmpty(_h.Errors);
		_h.Errors.Clear();
		File.WriteAllText(Path.Combine(_folder, "red.wgsl"), "fn red() -> vec4f { return vec4f(1.0, 0.0, 0.0, 1.0); }");
		ShowsAfterReload("red.wgsl", Red);
	}

	private struct Flat : IMaterial2d<Flat>
	{
		public readonly AlphaMode2d AlphaMode => AlphaMode2d.Opaque;
		public readonly void Bind(ref BindGroupBuilder builder) { }
	}

	private enum Screen { Loading, Playing }
	private sealed record Level(string[] Lines);

	// The examples of docs/bevy.md: change them there too.
	[GpuFact]
	public void TheExamplesOfTheDocs()
	{
		WriteRed("tree.png");
		File.WriteAllLines(Path.Combine(_folder, "first.level"), ["tree", "house"]);
		Start();
		var app = _h.App;
		app.RegisterAssetLoader<Level>(path => new Level(File.ReadAllLines(path)), "level");
		app.RegisterAssetLoader(path => Font.FromFile(path, lineGap: 2), "ttf");

		app.AddSystem((Commands commands, Res<AssetServer> server) =>
		{
			Handle<Image> tree = server.Value.Load<Image>("tree.png");
			commands.Spawn().Insert(new Sprite { Image = tree });
		})
		.InStage(Stage.Startup).Build();

		List<string> lines = [];
		app.AddSystem((EventReader<AssetLoadedEvent<Image>> loaded, EventReader<AssetLoadFailedEvent<Image>> failed) =>
		{
			foreach (var file in loaded)
				lines.Add($"{file.Path} is there");
			foreach (var file in failed)
				lines.Add($"{file.Path}: {file.Error.Message}");
		})
		.InStage(Stage.Update).Build();

		app.AddState(Screen.Loading);
		app.AddResource(new AssetGroup());

		app.AddSystem((Res<AssetServer> server, ResMut<AssetGroup> level) =>
		{
			server.Value.Load<Image>("tree.png", level.Value);
			server.Value.Load<Image>("missing.png", level.Value);
			server.Value.Load<Level>("first.level", level.Value);
		})
		.OnEnter(Screen.Loading).Build();

		var last = "";
		app.AddSystem((Res<AssetGroup> level, ResMut<NextState<Screen>> next) =>
		{
			last = $"{level.Value.Loaded} of {level.Value.Count}, {level.Value.Failed} failed";
			if (level.Value.IsDone)
				next.Value.Set(Screen.Playing);
		})
		.InStage(Stage.Update).RunIfState(Screen.Loading).Build();

		for (var i = 0; i < 4; i++)
			_h.Frame();
		Assert.Equal(Screen.Playing, app.GetState<Screen>());
		Assert.Equal("2 of 3, 1 failed", last);
		Assert.Equal(2, lines.Count);
		Assert.Equal("tree.png is there", lines[0]);
		Assert.StartsWith("missing.png: ", lines[1]);
		Assert.True(app.GetResource<Assets<Level>>().TryGet(Server.Load<Level>("first.level"), out var first));
		Assert.Equal(["tree", "house"], first.Lines);
		Assert.Equal(Red, _h.Pixel(32, 32));
	}

	private sealed record Line(string Text);

	/// <summary>Those of "Files that change", "Parts of a file", "Folders", "Events of assets" and the loader with parts.</summary>
	[GpuFact]
	public void TheOtherExamplesOfTheDocs()
	{
		using (var gltf = new GltfBuilder())
		{
			gltf.Materials.Add("{}");
			gltf.Mesh($"\"POSITION\":{gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))}", ",\"material\":0");
			gltf.Nodes.Add("""{"mesh":0}""");
			File.Copy(gltf.WriteGlb(), Path.Combine(_folder, "tree.glb"));
		}
		Directory.CreateDirectory(Path.Combine(_folder, "levels", "first"));
		WriteRed("tree.png");
		WriteRed(Path.Combine("levels", "first", "a.png"));
		File.WriteAllLines(Path.Combine(_folder, "levels", "first", "first.level"), ["tree", "house"]);
		Start(plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new GltfPlugin()));
		var app = _h.App;
		app.RegisterLabeledAssetLoader<Level>(context =>
		{
			var read = File.ReadAllLines(context.Path);
			return () =>                                                       // alone, on the thread of the app
			{
				for (var i = 0; i < read.Length; i++)
					context.AddLabeledAsset($"Line{i}", new Line(read[i]));    // Load<Line>("first.level#Line0")
				return new Level(read);
			};
		}, unload: null, "level");
		app.AddResource(new Assets<Line>());

		var tree = Server.Load<Image>("tree.png");
		var changes = 0;
		app.AddSystem((EventReader<AssetEvent<Image>> events) =>
		{
			foreach (var e in events)
				if (e.Kind == AssetEventKind.Modified && e.Handle == tree)
					changes++;
		})
		.InStage(Stage.Update).Build();

		Handle<Mesh> crown = Server.Load<Mesh>("tree.glb#Mesh0/Primitive0");
		Handle<StandardMaterial> bark = Server.Load<StandardMaterial>(GltfAssetLabel.Material(0).FromAsset("tree.glb"));
		app.AddSystem((Commands commands, Res<AssetServer> server) =>
		{
			commands.Spawn()
				.Insert(new GltfSceneRoot { Scene = server.Value.Load<GltfScene>(GltfAssetLabel.Scene(0).FromAsset("tree.glb")) })
				.Insert(Transform.FromXYZ(-2, 0, 0));
		})
		.InStage(Stage.Startup).Build();

		var group = new AssetGroup();
		Handle<LoadedFolder> level = Server.LoadFolder("levels/first", group);
		List<Handle<Image>> pictures = [];
		app.AddSystem((Res<AssetServer> server, Res<Assets<LoadedFolder>> folders) =>
		{
			if (pictures.Count == 0 && server.Value.IsLoadedWithDependencies(level) && folders.Value.TryGet(level, out var folder))
				foreach (var file in folder.Handles)                 // in the order of their paths
					if (file.TryTyped<Image>(out var image))
						pictures.Add(image);
		})
		.InStage(Stage.Update).Build();

		for (var i = 0; i < 4; i++)
			_h.Frame();
		Assert.True(group.IsDone);
		Assert.Equal(Server.Load<Image>("levels/first/a.png"), Assert.Single(pictures));
		Assert.True(app.GetResource<Assets<Line>>().TryGet(Server.Load<Line>("levels/first/first.level#Line1"), out var line));
		Assert.Equal("house", line.Text);
		Assert.True(Server.IsLoaded(crown) && Server.IsLoaded(bark));
		List<float> places = [];
		foreach (var (_, global) in World.Query<Data<GlobalTransform>, With<Mesh3d>>())
			places.Add(global.Ref.Translation.X);
		Assert.Equal([-2], places);

		Assert.Equal(0, changes);
		Assert.True(Server.Reload("tree.png"));
		_h.Frame();
		_h.Frame();
		Assert.Equal(1, changes);
		Assert.Empty(_h.Errors);
	}

	[GpuFact]
	public void AMeshIn3dWaitsForItsTexture()
	{
		WriteRed("red.png");
		Start(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		Spawn3dCamera();
		var material = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { BaseColorTexture = Server.Load<Image>("red.png", image => image.Mipmaps = true), Unlit = true });
		_h.Spawn(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }, new MeshMaterial3d<StandardMaterial> { Material = material });
		ShowsOnceItIsThere(Red);
		Write("red.png", [0, 255, 0, 255], 16, 16);
		ShowsAfterReload("red.png", Green);
	}

	// Of a panorama, which is made a cube on the thread that reads it.
	[GpuFact]
	public void ASkyAndItsLightWaitForTheirImage()
	{
		WriteRed("sky.png", 32, 16);
		Start(camera: false, plugins: app => app.AddPlugin(new PbrPlugin()));
		Spawn3dCamera();
		var sky = Server.Load<Image>("sky.png", image => image.PanoramaToCube());
		foreach (var (entity, _) in World.Query<Data<Camera>>())
			World.Entity(entity.Ref).Set(new Skybox { Image = sky, Brightness = 100_000 }).Set(new GeneratedEnvironmentMapLight { EnvironmentMap = sky });
		// Lit by the sky alone.
		var white = _h.App.GetResource<Assets<StandardMaterial>>().Add(new() { PerceptualRoughness = 1 });
		var ball = _h.Spawn(new Mesh3d { Mesh = _h.App.GetResource<Assets<Mesh>>().Add(Mesh.Cuboid()) }, new MeshMaterial3d<StandardMaterial> { Material = white });
		ShowsOnceItIsThere(Red, 2, 2);
		Assert.True(_h.Images.TryGet(sky, out var cube) && cube.IsCube);
		var (red, green, _, _) = _h.Pixel(32, 32);
		Assert.True(red > 20 && green < red / 4, $"{red} {green}");
		Write("sky.png", [0, 255, 0, 255], 64, 32);
		ShowsAfterReload("sky.png", Green, 2, 2);
		(red, green, _, _) = _h.Pixel(32, 32);
		Assert.True(green > 20 && red < green / 4, $"{red} {green}");
	}

	[GpuFact]
	public void TheUiWaitsForAnImage()
	{
		WriteRed("red.png");
		Start();
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target }, DefaultFont = FontTests.Roboto });
		World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute, Width = Val.Px(64), Height = Val.Px(64) }).Set(new UiImage { ImageData = Server.Load<Image>("red.png") });
		ShowsOnceItIsThere(Red);
		Write("red.png", [0, 255, 0, 255], 16, 16);
		ShowsAfterReload("red.png", Green);
	}

	// The file says how much there is between two lines.
	[GpuFact]
	public void TextFollowsItsFont()
	{
		Start(camera: false);
		_h.App.RegisterAssetLoader(path => Font.FromFile("Content/fonts/Roboto-Regular.ttf", lineGap: float.Parse(File.ReadAllText(path))), "gap");
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target }, DefaultFont = FontTests.Roboto });
		File.WriteAllText(Path.Combine(_folder, "a.gap"), "0");
		var font = Server.Load<Font>("a.gap");
		_h.App.GetResource<UiFontRegistry>().Register(1, font);
		var ui = World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute }).Set(new Text("I\nI")).Set(new TextFont { Size = 20, FontId = 1 }).Set(new TextColor(UiColor.White)).ID;
		var text = World.Entity().Set(Transform.FromXY(0, 0)).Set(new Text2d("I\nI") { Font = font }).ID;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		var (before, uiBefore) = (World.Get<TextLayoutInfo>(text).Size.Y, World.Get<ComputedNode>(ui).Size.Y);
		File.WriteAllText(Path.Combine(_folder, "a.gap"), "30");
		Server.Reload("a.gap");
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.True(World.Get<TextLayoutInfo>(text).Size.Y > before + 10, $"{before} {World.Get<TextLayoutInfo>(text).Size.Y}");
		Assert.True(World.Get<ComputedNode>(ui).Size.Y > uiBefore + 10, $"{uiBefore} {World.Get<ComputedNode>(ui).Size.Y}");
		Assert.Empty(_h.Errors);
	}

	// Its place is laid out anew too: nothing else changes when the font is there.
	[Fact]
	public void TextWaitsForItsFont()
	{
		File.Copy("Content/fonts/Roboto-Regular.ttf", Path.Combine(_folder, "roboto.ttf"));
		Start(device: new BlankDevice());
		_h.App.AddPlugin(new UiRenderPlugin { Target = new() { Image = _h.Target }, DefaultFont = FontTests.Roboto });
		var font = Server.Load<Font>("roboto.ttf");
		_h.App.GetResource<UiFontRegistry>().Register(1, font);
		ulong Text(ushort id) => World.Entity().Set(UiNode.Default with { PositionType = PositionType.Absolute }).Set(new Text("Hello")).Set(new TextFont { Size = 20, FontId = id }).Set(new TextColor(UiColor.White)).ID;
		var (known, waiting) = (Text(0), Text(1));

		Vector2 SizeOf(ulong text) => World.Get<ComputedNode>(text).Size;
		Server.MaxPerFrame = 0;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.True(SizeOf(known).X > 10);
		Assert.Equal(0, SizeOf(waiting).X);
		Server.MaxPerFrame = 1;
		_h.Frame();
		_h.Frame();
		Assert.Equal(SizeOf(known), SizeOf(waiting));

		Server.Unload(font);
		_h.Frame();
		_h.Frame();
		Assert.Equal(0, SizeOf(waiting).X);
		Assert.Empty(_h.Errors);
	}

	// The renderer alone brings the loader of fonts: a game without a UI has text too.
	[Fact]
	public void TextInTheWorldWaitsForItsFontWithoutAUi()
	{
		File.Copy("Content/fonts/Roboto-Regular.ttf", Path.Combine(_folder, "roboto.ttf"));
		Start(device: new BlankDevice());
		var text = World.Entity().Set(Transform.FromXY(0, 0)).Set(new Text2d("Hello") { Font = Server.Load<Font>("roboto.ttf") }).ID;
		Server.MaxPerFrame = 0;
		for (var i = 0; i < 3; i++)
			_h.Frame();
		Assert.Equal(0, World.Get<TextLayoutInfo>(text).Size.X);
		Server.MaxPerFrame = 1;
		_h.Frame();
		_h.Frame();
		Assert.True(World.Get<TextLayoutInfo>(text).Size.X > 10);
		Assert.Empty(_h.Errors);
	}

	// The decoders were written for one thread: what they share would show here.
	[Fact]
	public void PicturesThatAreReadAtOnceAreAsReadAlone()
	{
		var random = new Random(3);
		for (var i = 0; i < 60; i++)
		{
			var pixels = new byte[(20 + i) * 30 * 4];
			random.NextBytes(pixels);
			Png.Write(Path.Combine(_folder, $"{i}.png"), pixels, 30);
		}
		for (var i = 0; i < 20; i++)
		{
			File.WriteAllBytes(Path.Combine(_folder, $"{i}.jpg"), DamagedPictures.Jpeg);
			File.WriteAllBytes(Path.Combine(_folder, $"{i}.hdr"), ImageTests.Hdr(16 + i, 6, i % 2 == 0, (x, y) => [(byte)(x * 7 + i), (byte)(x * y), 7, 130]));
		}
		File.Copy("Content/pepe.png", Path.Combine(_folder, "pepe.png"));
		File.Copy("Content/fonts/Roboto-Regular.ttf", Path.Combine(_folder, "roboto.ttf"));
		Start(device: new BlankDevice(), executor: new ThreadedSystemExecutor(2));
		_h.App.RegisterAssetLoader(path => Font.FromFile(path), "ttf");
		var group = new AssetGroup();
		string[] names = ["pepe.png", .. Enumerable.Range(0, 60).Select(i => $"{i}.png"), .. Enumerable.Range(0, 20).SelectMany(i => new[] { $"{i}.jpg", $"{i}.hdr" })];
		var handles = names.Select(name => Server.Load<Image>(name, group)).ToArray();
		Server.Load<Font>("roboto.ttf", group);
		Finish(group);
		Assert.Equal(102, group.Loaded);
		for (var i = 0; i < names.Length; i++)
		{
			Assert.True(_h.Images.TryGet(handles[i], out var image));
			Assert.Equal(Image.FromFile(Path.Combine(_folder, names[i])).Data, image.Data);
		}
	}

	private void Finish(AssetGroup group)
	{
		for (var i = 0; i < 4000 && !group.IsDone; i++)
		{
			_h.Frame();
			Thread.Sleep(5);
		}
		Assert.True(group.IsDone);
	}

	private (int, int, int, int, int) Counts => (_h.Images.Count, _h.App.GetResource<Assets<Mesh>>().Count, _h.App.GetResource<Assets<StandardMaterial>>().Count,
		_h.App.GetResource<Assets<AnimationClip>>().Count, _h.App.GetResource<Assets<AnimationGraph>>().Count);

	private static GltfBuilder Model()
	{
		var gltf = new GltfBuilder();
		var view = gltf.View(File.ReadAllBytes("Content/pepe.png"));
		gltf.Images.Add($$"""{"mimeType":"image/png","bufferView":{{view}}}""");
		gltf.Textures.Add("""{"source":0}""");
		gltf.Materials.Add("""{"pbrMetallicRoughness":{"baseColorTexture":{"index":0}}}""");
		gltf.Mesh($"\"POSITION\":{gltf.Floats<Vector3>(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0))}", ",\"material\":0");
		gltf.Nodes.Add("""{"name":"door","mesh":0}""");
		gltf.AddMoves("open", (0, 0, 1));
		return gltf;
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AModelComesWithAllItsAssetsInOneFrameAndGoesWithThem(bool threads)
	{
		using var gltf = Model();
		gltf.WriteGlb();
		File.WriteAllBytes(Path.Combine(gltf.Folder, "bad.glb"), File.ReadAllBytes(Path.Combine(gltf.Folder, "model.glb"))[..^40]);
		Start(plugins: app =>
		{
			app.AddPlugin(new PbrPlugin());
			app.AddPlugin(new AnimationPlugin());
			app.AddPlugin(new GltfPlugin());
		}, device: new BlankDevice(), executor: threads ? new ThreadedSystemExecutor(2) : null, folder: gltf.Folder);
		var before = Counts;
		var group = new AssetGroup();
		var bad = Server.Load<Gltf>("bad.glb", group);
		Finish(group);
		Assert.Equal(before, Counts);
		Assert.IsType<InvalidDataException>(Server.GetLoadError(bad));
		Assert.Single(_h.Errors);
		_h.Errors.Clear();

		if (threads)
			Server.MaxPerFrame = 0;
		var handle = Server.Load<Gltf>("model.glb", group);
		if (threads)
		{
			// All of the file was read before a frame wants it.
			Assert.True(SpinWait.SpinUntil(() => Server.Ready == 1, TimeSpan.FromSeconds(20)));
			File.Delete(Path.Combine(gltf.Folder, "model.glb"));
			_h.Frame();
			Assert.Equal(before, Counts);
			Server.MaxPerFrame = 1;
		}
		_h.Frame();
		Assert.Equal(1, group.Loaded);
		var (images, meshes, materials, clips, graphs) = before;
		Assert.Equal((images + 1, meshes + 1, materials + 1, clips + 1, graphs + 1), Counts);
		Assert.True(_h.App.GetResource<Assets<Gltf>>().TryGet(handle, out var model));
		Assert.Empty(model.Warnings);
		Assert.Equal("open", model.Animations[0].Name);
		_h.App.AddSystem((Commands commands) => model.Spawn(commands)).InStage(Stage.Update).RunIf(_ => !World.Query<Data<GltfName>>().GetEnumerator().MoveNext()).Build();
		_h.Frame();
		_h.Frame();
		Assert.Empty(_h.Errors);

		Server.Unload(handle);
		_h.Frame();
		Assert.Equal(before, Counts);
		Assert.Equal(0, _h.App.GetResource<Assets<Gltf>>().Count);
		Assert.Empty(_h.Errors);
	}

	[Fact]
	public void AModelWithoutTheAnimationPluginLeavesThemOut()
	{
		using var gltf = Model();
		gltf.WriteGlb();
		Start(plugins: app => app.AddPlugin(new PbrPlugin()).AddPlugin(new GltfPlugin()), device: new BlankDevice(), folder: gltf.Folder);
		var handle = Server.Load<Gltf>("model.glb");
		_h.Frame();
		Assert.True(_h.App.GetResource<Assets<Gltf>>().TryGet(handle, out var model));
		Assert.Equal("animations are left out: add AnimationPlugin", Assert.Single(model.Warnings));
		Server.Unload(handle);
		_h.Frame();
		Assert.Empty(_h.Errors);
	}

	// Reported as a failed file, and not thrown into the frame.
	[Fact]
	public void AModelWithoutTheRendererFails()
	{
		using var gltf = Model();
		gltf.WriteGlb();
		List<Exception> errors = [];
		var app = new App(ThreadingMode.Single).SetErrorHandler((_, error) => errors.Add(error));
		app.AddPlugin(new AssetPlugin { FilePath = gltf.Folder });
		app.AddPlugin(new GltfPlugin());
		var handle = app.GetResource<AssetServer>().Load<Gltf>("model.glb");
		app.Update();
		Assert.Equal(LoadState.Failed, app.GetResource<AssetServer>().GetLoadState(handle));
		Assert.Contains("add the plugin", Assert.Single(errors).Message);
	}
}
