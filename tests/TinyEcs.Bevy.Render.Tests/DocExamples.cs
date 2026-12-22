using System.Numerics;
using SDL;
using TinyEcs.Bevy.Input;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using static SDL.SDL3;

namespace TinyEcs.Bevy.Render.Tests;

/// <summary>The examples of docs/render.md, run. Change them there too.</summary>
public class DocExamples
{
	private struct Tank;
	private struct Turret;
	private struct Enemy;
	private struct Health { public int Value; }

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

	[Fact]
	public unsafe void QuickStart()
	{
		UseDummyVideo();
		var app = new App(new World(), ThreadingMode.Auto);
		app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
		app.AddPlugin(new CameraPlugin());   // adds TransformPlugin

		app.AddSystem((Commands commands) =>
		{
			commands.Spawn().Insert(new Camera2d());
			commands.Spawn().Insert(Transform.FromXY(100, 0)).Insert(Visibility.Inherited);
		})
		.InStage(Stage.Startup).Build();

		var frames = 0;
		app.AddSystem(() =>
		{
			var quit = new SDL_Event { window = new() { type = SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED } };
			if (++frames == 3)
				Assert.True(SDL_PushEvent(&quit));
		}).InStage(Stage.Last).SingleThreaded().Build();

		using var window = app.GetResource<SdlWindow>();
		while (!app.GetResource<WindowEvents>().CloseRequested)
			app.Update();

		Assert.Equal(4, frames);
		foreach (var (_, seen) in app.GetWorld().Query<Data<ViewVisibility>>())
			Assert.True(seen.Ref.Value);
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
		var images = app.GetResource<Assets<Image>>();             // added by CameraPlugin
		app.AddResource(new Assets<Mesh>());                       // any other type: add it yourself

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

		Assert.Equal(3, images.Count);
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

	[Fact]
	public void CameraIntoAnImage()
	{
		var app = NewApp();
		app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
		{
			var screen = images.Value.Add(Image.NewRenderTarget(320, 180));
			commands.Spawn()
				.Insert(new Camera2d())
				.Insert(new Camera { Order = -1, Target = new RenderTarget { Image = screen } });
		})
		.InStage(Stage.Startup).Build();

		app.Update();
		Assert.Equal(new Vector2(320, 180), app.GetWorld().Get<Camera>(Only<Camera2d>(app)).LogicalViewportSize);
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
					window.Ref.LogicalSize = new Vector2(1920, 1080);
				window.Ref.CursorVisible = !mouse.Value.IsPressed(MouseButton.Right);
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
			Assert.Equal(new Vector2(1920, 1080), window.Ref.LogicalSize);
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

	[Fact]
	public void Fonts()
	{
		var app = new App(new World(), ThreadingMode.Single);
		var fonts = new UiFontRegistry();
		fonts.Register(0, Font.FromFile("Content/fonts/Roboto-Regular.ttf"));

		app.AddPlugin(new UiPlugin
		{
			TextMeasurer = new FontTextMeasurer(fonts)
			{
				MissingFont = id => app.ReportError("ui", new KeyNotFoundException($"no font {id}")),
			},
		});
		app.AddResource(fonts);   // in place of the empty registry UiPlugin adds

		var reported = new List<string>();
		app.SetErrorHandler((_, e) => reported.Add(e.Message));
		ulong label = 0;
		app.AddSystem((Commands commands) =>
		{
			label = commands.Spawn().Insert(new Node()).Insert(new Text("Hello")).Insert(new TextFont { Size = 20 }).Id;
			commands.Spawn().Insert(new Node()).Insert(new Text("Hello")).Insert(new TextFont { FontId = 7, Size = 20 });
		}).InStage(Stage.Startup).Build();
		app.Update();
		app.Update();

		Assert.Equal(["no font 7"], reported);
		Assert.Same(fonts, app.GetResource<UiFontRegistry>());
		Assert.Equal(20, app.GetWorld().Get<ComputedNode>(label).Size.Y);
	}

	// The limits the page names.
	[Fact]
	public void ReadersInPostUpdateAreReportedUntilOrdered()
	{
		string[] Found(bool ordered)
		{
			var app = NewApp();
			var reader = app.AddSystem((Query<View<GlobalTransform>> _, Query<View<Bounds2d, RenderLayers>> _) => { })
				.InStage(Stage.PostUpdate).After(TransformSystems.Propagate);
			if (ordered)
				reader = reader.After(VisibilitySystems.Check);
			reader.Build();
			return app.FindAmbiguities().Select(a => a.ToString()!).ToArray();
		}
		var found = Assert.Single(Found(false));
		Assert.Contains(nameof(GlobalTransform), found);
		Assert.Contains(nameof(Bounds2d), found);
		Assert.Contains(nameof(RenderLayers), found);
		Assert.Empty(Found(true));
	}

	[Fact]
	public void ReadersOfTheHierarchyAreReportedToo()
	{
		var app = NewApp();
		app.AddSystem((Query<View<Parent, Children>> _) => { }).InStage(Stage.PostUpdate).Build();
		Assert.Equal(2, app.FindAmbiguities().Count());
	}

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
}
