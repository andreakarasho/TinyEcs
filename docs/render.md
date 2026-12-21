# Transforms, cameras, assets and the window

What a TinyEcs game needs around its drawing: where things are, what a camera sees,
the images, meshes and shaders, a window with its input, and fonts. Names and defaults
follow Bevy.

## Project requirements

| Project | Holds | Targets |
|---|---|---|
| `TinyEcs.Bevy` | `Transform`, required components, schedules | .NET 9.0 / 10.0 / 11.0 |
| `TinyEcs.Bevy.Render` | Assets, cameras, visibility, `Window` | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Sdl` | The window, input, time and clipboard, through SDL 3 | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.UI.Render` | Fonts and text measuring for the UI | .NET 10.0 / 11.0 |

Checked on Windows only so far.

## Quick start

```csharp
var app = new App(new World(), ThreadingMode.Auto);
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
app.AddPlugin(new CameraPlugin());   // adds TransformPlugin

app.AddSystem((Commands commands) =>
{
    commands.Spawn().Insert(new Camera2d());
    commands.Spawn().Insert(Transform.FromXY(100, 0)).Insert(Visibility.Inherited);
})
.InStage(Stage.Startup).Build();

using var window = app.GetResource<SdlWindow>();
while (!app.GetResource<WindowEvents>().CloseRequested)
    app.Update();
```

Install `TransformPlugin` and `CameraPlugin` before you spawn the first entity with a
`Transform`, `Camera2d` or `Visibility`. They add the components those need as the
entities get them; an entity that was there before stays without, and they pass it over.

A game without a camera, such as a server, adds `TransformPlugin` alone.

## Transforms

`Transform` is where an entity is: translation, rotation and scale, relative to its
parent. Y is up, a higher Z is in front, and one unit is one logical pixel unless the
camera says otherwise.

```csharp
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
```

- Write it in place, without `SetChanged`: every transform is computed every frame.
- `new Transform()` has scale 1. `default(Transform)` has scale 0, so nothing shows.
- A child of an entity without a `Transform` is placed in the world, as if it had no
  parent.

`GlobalTransform` is where the entity ended up in the world, a matrix for row vectors
(`Vector3.Transform(point, matrix)`). `TransformPlugin` adds it and writes it in
`Stage.PostUpdate`; never write it yourself. Before that, it holds the last frame's
value. For this frame's, read it after `TransformSystems.Propagate`:

```csharp
app.AddSystem((Query<View<GlobalTransform>, With<Turret>> turrets) =>
{
    foreach (var (_, placed) in turrets)
        muzzle = Vector3.Transform(new Vector3(20, 0, 0), placed.Ref.Value);
})
.InStage(Stage.PostUpdate).After(TransformSystems.Propagate).Build();
```

What moves an entity in `Stage.PostUpdate` goes `.Before(TransformSystems.Propagate)`.

## Required components

A component can bring others with it, as `Transform` brings `GlobalTransform`:

```csharp
app.RequireComponent<Enemy, Health>(() => new Health { Value = 100 });

app.AddSystem((Commands commands) =>
{
    commands.Spawn().Insert(new Enemy());                                     // Health 100
    commands.Spawn().Insert(new Enemy()).Insert(new Health { Value = 5 });    // Health 5
})
.InStage(Stage.Startup).Build();
```

- The check comes when the stage's commands are applied, so a `Health` inserted in the
  same stage is kept, whichever came first.
- Without the function the value is all zeros, also for a type with a parameterless
  constructor: pass `() => new T()` for those.
- It sees only what is added after the call.

## Schedules

A schedule is a stage that is not part of the frame. It runs when you ask:

```csharp
var step = Stage.Custom("PhysicsStep");
app.AddSchedule(step);
app.AddSystem(() => steps++).InStage(step).Build();

app.Update();             // does not run it
app.RunSchedule(step);
app.RunSchedule(step);    // twice between two frames
```

- Add the schedule before its systems. Order, sets and conditions work as in a stage.
- Its commands are applied, and their observers run, before `RunSchedule` returns.
  State changes and the observers of events wait for the next `Update`.
- Call it between two updates. From a system or an observer of the same app it throws;
  from a system of another app it is fine.

## Reporting errors

`ReportError` is for a failure the game should survive. It goes where the exceptions of
systems go, the handler of `SetErrorHandler`, or to standard error when there is none:

```csharp
try
{
    images.Add(Image.FromEncoded([1, 2, 3]));
}
catch (InvalidDataException e)
{
    app.ReportError("level.png", e);
}
```

## Assets and handles

`Assets<T>` is a resource that stores assets of one type. Components hold a
`Handle<T>`, a small value that names one:

```csharp
var images = app.GetResource<Assets<Image>>();             // added by CameraPlugin
app.AddResource(new Assets<Mesh>());                       // any other type: add it yourself

Handle<Image> handle = images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
images.GetMut(handle).Filter = ImageFilter.Nearest;        // marked as changed
if (images.TryGet(handle, out var image))
    Console.WriteLine($"{image.Width}x{image.Height}");
images.Remove(handle);
```

- Handles are not counted: an asset stays until you `Remove` it, used or not.
- A handle to a removed asset names nothing, also after its place is taken by another.
  `default(Handle<T>)` is "no asset".
- Change an asset through `GetMut`. A change to what `TryGet` returned goes unnoticed.
- The reference `GetMut` returns is valid until the next `Add`. Do not keep it.

### Images

```csharp
var pepe = images.Add(Image.FromFile("Content/pepe.png"));                    // PNG, JPEG, BMP, TGA
var mask = images.Add(Image.FromPixels(4, 4, pixels, ImageFormat.R8Unorm));   // not copied
var screen = images.Add(Image.NewRenderTarget(320, 180));                     // for a camera to draw into
```

Rows go from the top. A decoded file is `Rgba8UnormSrgb`. `Filter` is `Linear` (smooth)
unless you set `Nearest` (blocky, for pixel art); `AddressMode` is `ClampToEdge` or
`Repeat`. A file that cannot be decoded throws `InvalidDataException`.

### Meshes

```csharp
var card = meshes.Add(Mesh.Rectangle(64, 96));
var coin = meshes.Add(Mesh.Circle(16));
var arrow = meshes.Add(new Mesh
{
    Positions = [new(0, 20, 0), new(-10, -10, 0), new(10, -10, 0)],
    Colors = [Color.Red.ToLinear(), Color.Green.ToLinear(), Color.Blue.ToLinear()],
});
```

There are `Triangle` and `RegularPolygon` too, all centred on the origin but the
triangle. Front faces are counter-clockwise, UV (0, 0) is the top left, and vertex
colours are linear. Without `Indices`, every three positions are a triangle.

### Shaders

A `Shader` is WGSL with two additions, each on a line of its own:

```csharp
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
```

- `#import name` puts in the whole source of the shader with that `ImportName`, the
  first time it is asked for. Imports can import; a cycle is an error.
- `#ifdef NAME` keeps its lines when `NAME` is defined, `#else` the others. They nest.
  There is no `#define`, `#ifndef` or `#if`.
- An error names the line, and the shader when it is an imported one.

### Texture atlases

A `TextureAtlasLayout` lists the rectangles of an image that holds several pictures. A
`TextureAtlas` picks one:

```csharp
// 4 columns, 2 rows of 32x32 tiles, 1 pixel between them
var walk = layouts.Add(TextureAtlasLayout.FromGrid(new Vector2(32, 32), 4, 2, padding: new Vector2(1, 1)));
var frame = new TextureAtlas { Layout = walk, Index = 5 };   // second row, second column
```

Tiles are numbered row by row from 0. For tiles of different sizes, fill `Textures`
yourself, in pixels from the image's top left.

## Cameras

An entity with `Camera2d` is a camera. It gets a `Camera`, a `Projection`, `Msaa` (4
samples) and a `Transform` when it has none; move the camera by its `Transform`.

```csharp
commands.Spawn()
    .Insert(new Camera2d())
    .Insert(Transform.FromXY(0, 100))
    .Insert(new Projection { ScalingMode = ScalingMode.FixedVertical(360), Scale = 0.5f });
```

### Projection

`ScalingMode` says how much of the world the viewport shows. In a viewport of 1280x720:

| Mode | Shows | |
|---|---|---|
| `WindowSize` (default) | 1280x720 | One unit per logical pixel. |
| `FixedVertical(360)` | 640x360 | This height; the width follows the viewport. |
| `FixedHorizontal(320)` | 320x180 | This width; the height follows. |
| `AutoMin(320, 360)` | 640x360 | At least this much on both sides. |
| `AutoMax(320, 360)` | 320x180 | At most this much on both sides. |
| `Fixed(400, 400)` | 400x400 | Always this; the picture is stretched. |

`Scale` multiplies it: 0.5 shows half the width and height, so things look twice as
large. `ViewportOrigin` is where the camera's position is in the view, (0.5, 0.5) being
the centre. `Near` and `Far` are -1000 and 1000: what is nearer or farther is cut off.

### Several cameras

Cameras of one target draw from the lowest `Order` to the highest. A `Viewport` is the
part of the target a camera draws to, here a map in the top right corner:

```csharp
commands.Spawn().Insert(new Camera2d());

commands.Spawn()
    .Insert(new Camera2d())
    .Insert(new Camera
    {
        Order = 1,
        Viewport = new Viewport { X = 1060, Y = 20, Width = 200, Height = 200 },
        ClearColor = ClearColorConfig.Custom(Color.Black),
    })
    .Insert(new Projection { Scale = 10 });
```

- A viewport is in physical pixels from the top left. What lies outside the target is
  left out; the camera shows what remains.
- `ClearColor` is what the view is filled with first: `Default` (the `ClearColor`
  resource, dark grey), `None` (what is there stays) or `Custom`.
- `IsActive = false` turns a camera off.

A camera can draw into an image instead of the window. Give it a lower `Order` than the
camera that shows the image:

```csharp
var screen = images.Value.Add(Image.NewRenderTarget(320, 180));
commands.Spawn()
    .Insert(new Camera2d())
    .Insert(new Camera { Order = -1, Target = new RenderTarget { Image = screen } });
```

### From the cursor to the world

`ViewportToWorld2D` turns a point of the target, such as the cursor's, into one of the
world, and `WorldToViewport` goes back. Both use logical pixels from the target's top
left, Y down, and count the viewport's offset:

```csharp
app.AddSystem((Query<View<Camera, GlobalTransform>, With<Camera2d>> cameras, Res<MouseInput> mouse) =>
{
    foreach (var (camera, placed) in cameras)
    {
        if (camera.Ref.ViewportToWorld2D(placed.Ref, mouse.Value.Position) is not { } world)
            continue;   // nothing to draw to
        Vector2? label = camera.Ref.WorldToViewport(placed.Ref, new Vector3(world, 0));
    }
})
.InStage(Stage.Update).Build();
```

- Both give null while the camera has nothing to draw to: no window or one of no size, a
  removed image, or before the first `Stage.PostUpdate`. `WorldToViewport` does too for a
  point nearer or farther than the camera sees.
- A minimised window on Windows keeps its size, so both keep answering.
- A point outside the viewport gives an answer as well. With several cameras, check
  which one the cursor is over.
- The camera's side is computed in `Stage.PostUpdate`. Before that you read the last
  frame's; after `VisibilitySystems.UpdateCameras`, this one's.

## Visibility

An entity with a `Visibility` is computed as seen or not, every frame:

```csharp
commands.Spawn()
    .Insert(Transform.FromXY(50, 0))
    .Insert(Visibility.Inherited)
    .Insert(new Bounds2d { Min = new Vector2(-16, -16), Max = new Vector2(16, 16) });
```

| `Visibility` | |
|---|---|
| `Inherited` (default) | As its parent; shown when it has none. |
| `Hidden` | Not shown, nor its children, but for those that are `Visible`. |
| `Visible` | Shown, even under a hidden parent. |

Write it in place, without `SetChanged`. The answers are in two components it brings:
`InheritedVisibility`, from the entity and its parents, and `ViewVisibility`, whether any
camera sees it. Read them after `VisibilitySystems.Check`:

```csharp
app.AddSystem((Query<View<ViewVisibility>> entities) =>
{
    foreach (var (entity, visible) in entities)
        if (visible.Ref.Value)
            seen.Add(entity.Ref);
})
.InStage(Stage.PostUpdate).After(VisibilitySystems.Check).Build();
```

**Culling.** `Bounds2d` is the rectangle the entity fills, in its own space. Outside of
every camera's view the entity is not seen; rotation and scale are counted. Without a
`Bounds2d`, or with `NoFrustumCulling`, it is never culled.

**Layers.** A camera sees the entities it shares a layer with. There are 32, and without
the component both are on layer 0:

```csharp
commands.Spawn().Insert(new Camera2d());   // sees layer 0
commands.Spawn().Insert(new Camera2d()).Insert(new Camera { Order = 1 })
    .Insert(new RenderLayers { Mask = 0b11 });   // layers 0 and 1

commands.Spawn()
    .Insert(Transform.FromXY(50, 0))
    .Insert(Visibility.Inherited)
    .Insert(RenderLayers.Layer(1));
```

**Order.** All of this runs in `Stage.PostUpdate`, in the sets `UpdateCameras`,
`CalculateBounds`, `Propagate` and `Check` of `VisibilitySystems`, after
`TransformSystems.Propagate`. A system that computes `Bounds2d` joins `CalculateBounds`.

## The window

`SdlWindowPlugin` opens the window as you add it, and throws when it cannot. The window
is an entity with a `Window` and a `PrimaryWindow`; write `Title`, `LogicalSize` or
`CursorVisible` in place and the real window follows at the start of the next frame:

```csharp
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
```

- Sizes are in logical pixels; `PhysicalSize` is that times `ScaleFactor`. The plugin
  keeps `LogicalSize`, `ScaleFactor` and `Handle` as the real window has them.
- `WindowEvents` says what happened: `CloseRequested`, and `Resized` with the last new
  size. Both stay until you reset them. Closing is up to you: the plugin only tells.
- Add the plugin on the thread that calls `App.Update`, and dispose `SdlWindow` on it
  after the last one.

### Input, text and time

The plugin feeds these before `Stage.First`, so every stage of the frame sees them:

| | |
|---|---|
| `Res<KeyboardInput>` | `IsPressedOnce` in the frame a key goes down, `IsPressed` in the frames after, `IsReleased` in the one it goes up. Keys are places on a US keyboard. |
| `Res<MouseInput>` | The same for buttons, `Position` in logical pixels from the top left, `Wheel`. |
| `EventReader<CharInput>` | Typed text, one UTF-16 `char` at a time; an emoji is two. Backspace comes as `'\b'`, repeats included. |
| `Res<Time>` | `Frame`, the seconds since the last frame, and `Total`, milliseconds since the first. |

```csharp
app.AddSystem((EventReader<CharInput> chars) =>
{
    foreach (var c in chars)
        typed = c.Value == '\b' ? typed[..^Math.Min(1, typed.Length)] : typed + c.Value;
})
.InStage(Stage.Update).Build();
```

When the window loses the focus, all keys and buttons are let go.

### Clipboard

`SdlClipboard.Get()` and `Set(text)` reach the clipboard of the system while the window
is open. For the text fields of the UI, hand them over as the backend of `UiClipboard`,
after `UiTextEditPlugin`:

```csharp
sealed class OsClipboard : IClipboardBackend
{
    public string? Get() => SdlClipboard.Get();
    public bool Set(string text) => SdlClipboard.Set(text);
}

app.AddPlugin(new UiTextEditPlugin());
app.GetResource<UiClipboard>().Backend = new OsClipboard();
```

Set the backend of the resource that is there. The editor keeps the `UiClipboard` it found
when the plugin was added, so with a new one added later, copy and paste stay inside the app.

## Fonts

A `Font` is a TTF or OTF file. `FontTextMeasurer` measures the UI's text with it, so
layout, wrapping and carets fit the letters:

```csharp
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
```

- Add `UiTextEditPlugin` after `UiPlugin`: the editor takes the measurer as it is added.
- The number is the `FontId` of a `TextFont`; 0 is what a `TextFont` has unless set.
- A size is the height from the font's ascender to its descender, not the em, so the same
  number gives smaller letters than in a browser.
- Text with a number no font has measures zero. `MissingFont` is called once for each.
- A character the font lacks takes the space of the font's missing glyph.
- Text wraps at spaces, and breaks at `\n` and `\r\n`. A word wider than the box breaks
  between letters. There is no shaping for complex scripts and no right-to-left text.

## Known limits

- `Changed<GlobalTransform>` is not maintained: it does not see an entity move. Compare
  with the last value if you need it.
- `VisibilitySystems.Check` declares that it writes `GlobalTransform`, `Bounds2d` and
  `RenderLayers`, which it only reads. A system of `Stage.PostUpdate` that reads one of
  them therefore never runs beside it, and `app.FindAmbiguities()` reports the two until
  you order them, for example with `.After(VisibilitySystems.Check)`. The same goes for
  `Parent` and `Children`, with `TransformSystems.Propagate` and `VisibilitySystems.Propagate`.
- One window.
