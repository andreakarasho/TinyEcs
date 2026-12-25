# Rendering

A window with sprites, 2D meshes, 3D with light, shadows, a sky and fog, glTF models, effects such as bloom, motion blur and depth of field, your own materials and the UI, drawn through wgpu.
Names and defaults follow Bevy 0.20: if you know Bevy, start at the quick start and look up the
rest. Two programs show it whole: `samples/TinyEcsRender` in 2D, and `samples/TinyEcsRender3d` in 3D.

## Project requirements

| Project | Holds | Targets |
|---|---|---|
| `TinyEcs.Bevy` | `Assets<T>`, `Transform`, required components, schedules | .NET 9.0 / 10.0 / 11.0 |
| `TinyEcs.Bevy.Windowing` | `Window`, `PrimaryWindow`, `WindowEvents`: a window without a renderer | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Render` | Cameras, visibility, sprites, tile maps, text, meshes, materials, the render app; no graphics library | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Render.Wgpu` | Draws it with wgpu | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Pbr` | 3D meshes, lights and materials | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Gltf` | Loads glTF models | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Animation` | Moves models with joints and faces, and any other entity, by [animations](animation.md); no renderer | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Sdl` | The window, input, touch, gamepads, time and clipboard, through SDL 3 | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.UI.Render` | Paints the UI of `TinyEcs.Bevy.UI`; measures its text | .NET 10.0 / 11.0 |

Checked on Windows only so far, with Vulkan and DirectX 12. NativeAOT works.

## Quick start

Reference `TinyEcs.Bevy.Render.Wgpu`, `TinyEcs.Bevy.Sdl` and `TinyEcs.Bevy.UI.Render`. A plain clone has all they need: the git submodule is only for
modding. For 3D add `TinyEcs.Bevy.Pbr`: see [3D and light](#3d-and-light). An image, a TTF file, and this program make a window with a sprite, a mesh with a
material of its own, and a label of the UI:

```csharp
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.UI;
using TinyEcs.Bevy.UI.Render;
using TinyEcs.Bevy.Windowing;
using UiColor = TinyEcs.Bevy.UI.Paint.Color;

var app = new App();
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
app.AddPlugin(new WgpuPlugin());
app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf") });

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

while (!app.GetResource<WindowEvents>().CloseRequested)
    app.Update();

app.GetResource<RenderApp>().Dispose();   // first what draws to the window, then the window
app.GetResource<SdlWindow>().Dispose();

struct StripeMaterial : IMaterial2d<StripeMaterial>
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
```

Add the plugins in this order: the window, `WgpuPlugin`, then `PbrPlugin` if you want 3D, then `UiRenderPlugin`, then
`UiTextEditPlugin` if you want text fields. Do it before you spawn anything: the
plugins add the components a `Transform`, a `Sprite` or a camera needs as the entities get
them, and pass over an entity that was there before.

- A path such as `Content/pepe.png` starts at the current directory. Copy the files to the output, with
  `<Content Include="Content\**" CopyToOutputDirectory="PreserveNewest" />` in the project, and put
  `AppContext.BaseDirectory` before the path to find them from everywhere.
- A `Color` is sRGB, as in a paint program. Shaders, and the colours of a mesh, want linear ones:
  `color.ToLinear()`. The UI has a `Color` type of its own, hence the `using`.
- In 2D, world units are logical pixels, Y is up, the origin is the centre of the window, and a
  higher Z is in front. The UI counts from the top left, Y down.
- `WgpuPlugin` throws when there is no GPU. Later mistakes, such as a shader that does not
  compile, never end the game: see [Errors](#errors).
- `RenderDevice.GraphicsApi`, of `RenderApp.Device`, tells the graphics API in use.
  `WGPU_BACKEND` set to `vulkan`, `dx12`, `metal` or `gl` chooses it; `gl` does not work at present, see [Known limits](#known-limits). Without it, it was Vulkan on the Windows machine this was checked on.
  `WgpuPlugin.ForceFallbackAdapter` takes a GPU in software, where the system has one: after
  `WgpuPlugin` threw, add it again with that set.
- `WgpuPlugin` opens the GPU and adds `RenderPlugin` with it, which does the drawing. To choose the device yourself, add
  `new RenderPlugin { Device = device }` instead, and dispose the device after the `RenderApp`. With `OwnsDevice = true`
  the `RenderApp` does that. An app has one `RenderPlugin`: when it is there, `WgpuPlugin` opens nothing, and a second
  `RenderPlugin` is skipped, so its device stays yours to dispose.
- A server without drawing adds `TransformPlugin` alone, and `CameraPlugin` if it needs
  visibility.

## Transforms

`Transform` is where an entity is: translation, rotation and scale, relative to its
parent. Y is up. For a 2D camera a higher Z is in front, and one unit is one logical pixel unless
the camera says otherwise.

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
- Link with `AddChild` and `RemoveChild`, and do not insert a `Parent` by hand. An entity whose `Parent` names
  another than the one that has it among its `Children` is not computed: it stays at its last place, and its visibility
  stays too.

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

## Sprites

A `Sprite` is an image, or a rectangle of one colour. It gets a `Transform`, a `Visibility`, an
`Anchor` and its `Bounds2d` when it has none.

```csharp
commands.Spawn().Insert(new Sprite { Image = pepe });                                  // as large as the image
commands.Spawn().Insert(new Sprite { Image = pepe, Color = Color.Red, FlipX = true });   // tinted, mirrored
commands.Spawn().Insert(new Sprite { Image = pepe, CustomSize = new Vector2(100, 40) });
commands.Spawn().Insert(Sprite.FromColor(Color.Blue, new Vector2(64, 8))).Insert(Anchor.BottomLeft);
```

| Field | |
|---|---|
| `Color` | Multiplies the image. `new Sprite()` is white; `default(Sprite)` is invisible. |
| `CustomSize` | The size in world units, instead of that of the image. |
| `Rect` | The part of the image shown, in pixels from its top left. |
| `Atlas` | The tile of the image shown. |
| `ImageMode` | How the image fills `CustomSize`; without one it has no effect. |
| `AlphaMode` | `Blend` (default), `Opaque`, or `Mask(threshold)`. |

Write a sprite in place, without `SetChanged`. An animation is an index that changes:

```csharp
app.AddSystem((Query<Data<Sprite>, With<Walking>> sprites, Res<Time> time) =>
{
    foreach (var (_, sprite) in sprites)
        if (sprite.Ref.Atlas is { } atlas)
            sprite.Ref.Atlas = atlas with { Index = (int)(time.Value.Total / 100) % 8 };   // ten a second
})
.InStage(Stage.Update).Build();
```

The image modes other than `Auto`, which stretches:

```csharp
var size = new Vector2(200, 60);
var photo = new Sprite { Image = pepe, CustomSize = size, ImageMode = SpriteImageMode.Scale(SpriteScalingMode.FitCenter) };
var floor = new Sprite { Image = pepe, CustomSize = size, ImageMode = SpriteImageMode.Tiled(true, true, 0.5f) };
var panel = new Sprite
{
    Image = pepe,
    CustomSize = size,
    ImageMode = SpriteImageMode.Sliced(new TextureSlicer { Border = BorderRect.All(8) }),   // the corners keep their size
};
```

- **Order.** A higher Z is in front. Do not rely on the order at an equal Z, as it changes when entities
  are despawned or get other components: give what overlaps a Z of its own.
- **Speed.** Neighbours in depth with the same image and alpha mode are one draw. Many blended
  sprites of different images, mixed in depth, are a draw each: put their pictures in one
  atlas, or use `Opaque` or `Mask`. Those are sorted by image and tested with a depth
  buffer.
- `FitCenter` and its kind keep the image inside `CustomSize` whatever the `Anchor`; Bevy
  anchors the fitted image.
- An image that is missing, was removed or is not there yet draws nothing, without an error.

## Tile maps

A `TilemapChunk` is a grid of tiles that is drawn as one thing: all of a small map, or a part of a large one. Its `TilemapChunkTileData` has a `TileData` for each place.

```csharp
app.AddSystem((Commands commands, ResMut<Assets<Image>> images) =>
{
    var tiles = Image.FromFile("Content/tiles.png").GridToArray(16, 16);   // numbered from the top left, row by row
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
```

| Field of `TilemapChunk` | |
|---|---|
| `ChunkSize` | Columns and rows. |
| `TileDisplaySize` | The size of a tile in world units, whatever that of its picture is. |
| `Tileset` | An image with a tile in each of its `ArrayLayers`, as `GridToArray` cuts them out of a picture. From an [`AssetServer`](bevy.md#loading-files--assetserver): `server.Value.Load<Image>("tiles.png", image => image.GridToArray(16, 16))`. |
| `AlphaMode` | `Opaque` (default), `Mask(threshold)`, or `Blend` for tiles that are half there. `Opaque` leaves out only what has no alpha at all. |

A `TileData` has the `TilesetIndex`, a `Color` that multiplies the picture, an `Orientation`, and `Visible`. `new TileData(3)` is a tile as it is, `default` an empty place. `Tiles` goes from the bottom left, row by
row, as Y goes up; `FromYDownTiles` turns rows that begin at the top. Change tiles in place, without `SetChanged`. This one removes the tile at a point of the world:

```csharp
foreach (var (chunk, data, at) in chunks)   // Query<Data<Read<TilemapChunk>, TilemapChunkTileData, Read<GlobalTransform>>>
    if (Matrix4x4.Invert(at.Ref.Value.Value, out var toChunk) && chunk.Ref.Value.TryGetTilePos(Vector2.Transform(point, toChunk), out var tile))
        data.Ref.Tiles[tile.Y * chunk.Ref.Value.ChunkSize.X + tile.X] = default;   // dug away
```

- **A chunk lies around its `Transform`**, whose Z says what it is in front of. `CalculateTileTransform` is the place of a tile in it, for a child that is to stand there.
- **No lines between tiles**, at any zoom, angle and filter: a tile never shows a pixel of another one, nor of what is behind the chunk. For chunks beside each other that holds too, if their places
  are a whole number of tiles apart. Leave the `AddressMode` of the tileset at `ClampToEdge`: with another one, a smooth tile mixes in its own opposite edge. Set `Mipmaps` on the tileset if the map is also shown much smaller than it is.
- **Large maps** are many chunks, as of 64 by 64 tiles: one out of view costs its culling and nothing else. Those with the same tileset and alpha mode are one draw while nothing lies between them in depth.
- **What changes cost:** the tiles of the chunks in view are compared with those of the last frame, and only what differs is sent, 8 bytes for a tile. 256 chunks in view, a million tiles, take about 1 ms of the CPU, and 10,000 more out of view another 0.5 ms (.NET 10, the best frames of two runs, on the machine under [How fast](#the-render-app)).
- A number of tiles other than that of the chunk is reported once, and nothing is drawn. A `TilesetIndex` that the tileset does not have draws nothing.
- **Not together with a `Sprite`, a `Mesh2d` or a `Text2d`** on one entity, as each has bounds of its own.
- **Unlike in Bevy** `TileDisplaySize` may be a fraction, an empty place is a `default(TileData)` instead of `None`, and the colour of a tile has 8 bits for each channel.
  As in Bevy there are no hexagons, no animated tiles and no layers in one chunk: write the index of what moves, and give each layer a chunk.

## Text in the world

A `Text2d` is text that lies among sprites and meshes, as the name above a head: 2D cameras show it, with its `Transform`, `Visibility` and `RenderLayers`, and
a higher Z is in front. For text that stays on the screen use [the UI](#the-ui).

```csharp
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
})
.InStage(Stage.Startup).Build();
```

| Field | |
|---|---|
| `Font` | A handle of `Assets<Font>`. There is no default as in Bevy: a text without one is not drawn, which is reported once. |
| `FontSize` | The height of a line in world units, 20 unless set, as the UI [measures it](#fonts). |
| `Justify` | `Left` (default), `Center` or `Right`: where a line lies that is shorter than the widest. `Justified` widens the spaces of lines that wrap, so that they reach both sides. `Start` is at the right for a paragraph that begins with a letter from right to left, as in Hebrew, else at the left; `End` is the other side. |

A `Text2dSpan` on a child goes on with the text in a `Font`, `FontSize` and `Color` of its own. What is null is as in its parent, which may be another span:

```csharp
var sign = commands.Spawn()
    .Insert(new Text2d("Press ") { Font = roboto, FontSize = 16 })
    .Insert(Transform.FromXY(0, 80));
sign.AddChild(commands.Spawn().Insert(new Text2dSpan("Enter") { Color = Color.Red, FontSize = 24 }));
sign.AddChild(commands.Spawn().Insert(new Text2dSpan(" to begin")));
```

All of it is one text: it wraps as one, letters of any size stand on one height in a line, and a line is as high as the largest of them needs. A span needs no `Transform`, and has none of its own. Until the
fonts of all its parts are there nothing of a text is drawn.

`TextBounds` is a box to stay in. With a `Width` lines wrap, and with a `Height` those that begin below it are left out. The `Anchor`, the centre unless
set, is a point of this box, or of the text itself. Write a text in place, without `SetChanged`; a frame allocates nothing but the string that you make:

```csharp
app.AddSystem((Query<Data<Text2d, Read<Score>>, Changed<Score>> texts) =>
{
    foreach (var (text, score) in texts)
        text.Ref.Value = $"{score.Ref.Value.Points} points";
})
.InStage(Stage.Update).Build();
```

- **Sharp at any zoom.** Letters are made in the size that each camera shows them in: with its zoom, the scale of the window and that of the entity counted. The nearest quarter of a pixel is
  taken, and in letters above 64 pixels the nearest of 16 steps between two powers of two, so that a zoom does not make new ones in every frame. Upright text is moved to whole pixels, so a slow
  one goes in steps of a pixel. What is turned lies between them and is a little softer. Above 512 pixels letters are stretched.
- **Blending** is in linear light, as for a sprite. The UI blends sRGB bytes, as a browser does: the same dark text on a light ground is a little thinner here, and light text on a dark ground a little bolder.
- **`TextLayoutInfo.Size`** is the size of the box, for a plate behind the text. Read it in `Stage.PostUpdate`, after `VisibilitySystems.CalculateBounds`.
- **Not together with a `Sprite` or a `Mesh2d`** on one entity, as each has bounds of its own: make the text a child, with [`AddChild`](#transforms).
- **What it costs:** every text is laid out in every frame. 10,000 letters in view take about 1.5 ms of the CPU, and out of view about a third of that. The letters of one font and size, and of others beside them, are one draw while nothing lies between them in depth.
- **Unlike in Bevy** font, size, colour and `Justify` are fields of `Text2d`, not components of their own. A `TextSpan` is called `Text2dSpan`, as the UI has another `TextSpan`, and what it does not set is that of its parent, not a default. Not there yet: another way to break lines, shadows, a background, lines under or through the letters, and a line height or letter spacing.

## Meshes and materials

A `Mesh2d` says what is drawn, a `MeshMaterial2d<T>` with what. `ColorMaterial` is built in:
a colour times an image times the colours of the mesh.

```csharp
commands.Spawn()
    .Insert(new Mesh2d { Mesh = meshes.Value.Add(Mesh.RegularPolygon(50, 6)) })
    .Insert(new MeshMaterial2d<ColorMaterial>
    {
        Material = colors.Value.Add(new ColorMaterial { Color = Color.Red with { A = 0.5f }, AlphaMode = AlphaMode2d.Blend }),
    });
```

`Opaque` is the default of materials, for `ColorMaterial` too: the alpha of its image then counts
for nothing.

### A material of your own

The quick start has a whole one: a struct with `IMaterial2d<T>`, a WGSL shader, and a
`Material2dPlugin<T>`, which adds `Assets<T>`. `Bind` stands for Bevy's `AsBindGroup`:

```csharp
public readonly void Bind(ref BindGroupBuilder builder)
{
    builder.Uniform(0, Tint);          // @group(2) @binding(0) var<uniform> tint: vec4f;
    builder.Texture(1, Texture);       // @group(2) @binding(1) var image: texture_2d<f32>;
    builder.Sampler(2, Texture);       // @group(2) @binding(2) var image_sampler: sampler;
    builder.Uniform(3, Seconds);       // @group(2) @binding(3) var<uniform> seconds: f32;
}
```

- `Bind` runs when the material or an image of it changed, not every frame. Numbers,
  kinds and order of the bindings are the same for every material of the type. Another shape is
  reported, and the material not drawn.
- A struct given to `Uniform` is copied as it is. Lay it out as WGSL does: a `vec3f` starts at a
  multiple of 16 bytes.
- While an image it binds is missing, the material is skipped without a report. There is no way
  to say "no image": bind a white one.
- Change a material through `GetMut`. There is no built-in time in shaders; put it into the
  material:

```csharp
app.AddSystem((Query<View<MeshMaterial2d<WaveMaterial>>> waves, ResMut<Assets<WaveMaterial>> materials, Res<Time> time) =>
{
    foreach (var (_, wave) in waves)
        materials.Value.GetMut(wave.Ref.Material).Seconds = time.Value.Total / 1000;
})
.InStage(Stage.Update).Build();
```

`#import tinyecs::mesh2d` gives the shader:

| | |
|---|---|
| `VertexOutput` | What the fragment shader gets: `position`, `world_position`, `uv`, `color` (of the mesh, linear, white without). |
| `apply_alpha_mode(color)` | For the colour you return. `Opaque`: sets alpha to 1. `Mask`: that too, and discards what is below the threshold. `Blend`: keeps alpha within 0 and 1. |
| `VertexInput`, `mesh2d_vertex(in)` | For a vertex shader of your own, `Material2dPlugin.VertexShader`. |
| `view.clip_from_world` | The camera's matrix. |

Entry points are named `fragment` and `vertex`. Return a linear colour, not multiplied by its
alpha, as in Bevy. For an `Opaque` material it needs alpha 1, and for a `Mask` one a
`discard`: `apply_alpha_mode` does both.

For a vertex shader too, give both to the one `Material2dPlugin` of the type, in place of the
`AddPlugin` of the quick start. A second one for the same type is skipped:

```csharp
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
```

What a vertex shader moves out of the mesh's rectangle is still culled by that rectangle: give
such an entity `NoFrustumCulling`.

Entities with the same mesh and material are one draw; with `Blend` only those that are neighbours in
depth. The order at an equal Z is not to be relied on, as with sprites.

## 3D and light

`PbrPlugin`, of `TinyEcs.Bevy.Pbr`, draws meshes in 3D. Add it after `WgpuPlugin`. This program, which needs `TinyEcs.Bevy.Render.Wgpu` and
`TinyEcs.Bevy.Sdl` too, shows a red ball in the light of a sun:

```csharp
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.Windowing;

var app = new App();
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
app.AddPlugin(new WgpuPlugin());
app.AddPlugin(new PbrPlugin());

app.AddSystem((Commands commands, ResMut<Assets<Mesh>> meshes, ResMut<Assets<StandardMaterial>> materials) =>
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

while (!app.GetResource<WindowEvents>().CloseRequested)
    app.Update();

app.GetResource<RenderApp>().Dispose();
app.GetResource<SdlWindow>().Dispose();
```

+Y is up, and a camera and a light look along their -Z: `LookingAt` turns them. The unit is a metre.

- The shapes are `Mesh.Cuboid`, `Sphere`, `UvSphere`, `Plane3d`, `Cylinder`, `Capsule3d`, `Cone` and `Torus`. A mesh of your own without
  `Normals` gets those of `Mesh.ComputeNormals`: smooth with `Indices`, flat without.
- A `Camera3d` has a perspective of 45 degrees, from 0.1 to 1000 metres: `Projection.Perspective(fov, near, far)` makes another, with the angle in
  radians. The rest of [Cameras](#cameras) holds for it too. A camera draws either `Sprite` and `Mesh2d` or `Mesh3d`: for both, put a `Camera2d` of a
  higher `Order` with `ClearColorConfig.None` over it.
- What is translucent is drawn from the farthest to the nearest, by the middle of each mesh. Two that go through each other, or a large one around
  a small one, can come out in the wrong order.

The sample has all eight shapes and a light of each kind to fly around, under a sky that metal balls mirror. A small ball flies around them all, and a figure walks, waves and leaves footprints. Up and Down choose one of its effects, and Enter turns it on and off. So
does `--effects sky,light,fog,bloom,fxaa,ssao,taa,motion-blur,dof,air,shafts,rect,probes,fade,occlusion` with those you name, or `all`: `air` is an [atmosphere](#atmosphere), `shafts` are of [light in haze](#fog-in-a-box-and-shafts-of-light), `rect` is a [panel that shines](#light-from-rectangles)
`probes` are [surroundings of a place](#light-probes), `fade` is a row of balls that [are cubes from afar](#coarser-from-afar), and `occlusion` [leaves out what is hidden](#what-is-hidden). `--effects air,light,bloom --sun 3` is a sunset, with the sun 3 degrees high. `--sky meadow.hdr` shows a sky of yours, `--model tree.glb` a model, whose animations the key N goes through, `--gizmos` or the key G shows [boxes and axes](#gizmos), the key L the [edges of all triangles](#wireframes), `--screenshot out.png` writes a
picture, and `--stress 10000` measures: with `--lights 1000 --range 5` for many small lamps, `--characters 1000` for figures that walk, and `--still` for cubes and figures that do not move. `--meshes 2000` gives the cubes that many different meshes, and `--materials 50` that many materials, for [what many things cost](#many-things).

### Lights

| Component | Shines | Strength |
|---|---|---|
| `DirectionalLight` | Along its -Z, everywhere the same: the sun | `Illuminance`, in lux: 10,000 |
| `PointLight` | From its place in every direction | `Intensity`, in lumens: 1,000,000 |
| `SpotLight` | From its place along its -Z, in a cone | The same. `OuterAngle` is from the middle to the edge, 45 degrees; the light fades from `InnerAngle` on |
| [`RectLight`](#light-from-rectangles) | From a rectangle, to where its -Z points | `Intensity`, in lumens: 1,000,000 |
| `AmbientLight`, on a camera | From everywhere | `Brightness`: 80 |

- Without an `AmbientLight` a camera takes the resource `GlobalAmbientLight`, white with a brightness of 80. Set that to 0 for none.
- `Range`, 20 metres, is where a point or spot light ends. A larger `Radius` makes its highlights larger.
- A light needs no more than its component. A hidden one is dark, and one with `RenderLayers` lights only what the cameras of
  these layers see: all of it, as in Bevy.
- All point and spot lights that reach into the view of a camera shine: see [many lamps](#many-lamps). Of directional ones 4 do for each camera: of
  more, those that cast shadows first, then those with the lowest entity id. That is reported once for each camera.
- **Too dark or too bright?** The numbers are those of real lights, and the camera's `Exposure` brings them to the screen: `Ev100` is 9.7
  by default, good for a sun of a few thousand lux. For real ones, say 7 indoors with bulbs of 1,000 lumens, and 15 for a sun of 100,000 lux.
- `Tonemapping`, on the camera too, bends what is brighter than white back into the picture: see [tone curves](#tone-curves).

### Light from rectangles

A `RectLight` is a window, a screen or a panel in the ceiling. The larger it is, the softer its light, and what is smooth mirrors its shape.

```csharp
commands.Spawn()
    .Insert(new RectLight { Width = 2, Height = 1, Intensity = 200_000, Range = 10 })
    .Insert(Transform.FromXYZ(0, 3, 0).LookingAt(Vector3.Zero, Vector3.UnitZ));
```

- It is `Width` by `Height` metres, 1 by 1, times the scale of its `Transform`. `Intensity` is all that leaves it: a larger one is not brighter.
- It is not seen itself, and casts no shadow. Put a `Rectangle` with an `Emissive` material there, a little behind it.
- The 16 that are nearest to a camera and reach into its view shine for it; more are reported once. Unlike lamps, each of them costs something in every pixel that is lit, however short its `Range` is.
- As in Bevy, anisotropy does not bend what they mirror, and they do not shine through leaves and other thin things. The reflection is an approximation: seen from aside, in what is neither smooth nor rough, it is a few hundredths off.
  Rough metal is darker under them than under a lamp of the same light: the part that is mirrored more than once, which lamps, probes and the sky have, is missing, as in Bevy.

### Many lamps

There may be hundreds of point and spot lights. The view of a camera is cut into clusters, and a pixel adds up only the lamps that may reach into its own.

- **Keep `Range` short.** The GPU pays in each pixel for each lamp that reaches there. Lamps that reach everything are cheap for the CPU, but every one of them counts in
  every pixel, as do many that all reach the same place.
- The room of a camera is 4,194,304 places, and a lamp takes one in each cluster that it reaches. With the default clusters more than 1,000 lamps that reach everything
  fit in. When it is full, the lamps that are farthest from the camera do not shine, and that is reported once for each camera.
- A material whose shader moves the `world_position` out of the view, or gives none, gets all lamps of the camera there, and pays for each.

Every `Camera3d` gets a `ClusterConfig`, which says how its view is cut. The default suits most scenes. Seen from above, all lamps are about as far away: then
few slices are better, as each is cut into more parts.

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(ClusterConfig.FixedZ(zSlices: 4))      // instead of 24
    .Insert(Transform.FromXYZ(0, 40, 0).LookingAt(Vector3.Zero, -Vector3.UnitZ));
```

| `ClusterConfig` | |
|---|---|
| `FixedZ(4096, 24)` (default) | At most so many clusters, in so many slices from near to far. Each slice is cut into parts that are about square on the screen. |
| `XYZ(16, 9, 24)` | So many across, from top to bottom, and from near to far. |
| `Single` | One: each pixel adds up all lamps of the camera. For a few that reach everything, or to compare with. |
| `None` | No point or spot light shines for this camera, as for one that shows a scene in the light of the sun alone. |

- `FixedZ` and `XYZ` take a `ClusterZConfig` too. `FirstSliceDepth`, 5, is where the first slice ends; the others get deeper with the distance. In an orthographic view all are equally deep.
  `FarZMode` is how far they go: as far as the lamps in view reach, or `ClusterFarZMode.Constant(depth)`. What is farther away belongs to the last slice, so no lamp goes out there.
- With more than 4096 clusters, or numbers that make no sense, as in `default(ClusterConfig)`, the default is used, and that is reported once for each camera.

### Shadows

A light with `ShadowMapsEnabled` casts them, of each kind.

```csharp
app.GetResource<DirectionalLightShadowMap>().Size = 4096;   // sharper than with 2048
```

```csharp
commands.Spawn()
    .Insert(new DirectionalLight { Illuminance = 3000, ShadowMapsEnabled = true })
    .Insert(new CascadeShadowConfigBuilder { MaximumDistance = 60 }.Build())
    .Insert(Transform.FromXYZ(2, 4, 3).LookingAt(Vector3.Zero, Vector3.UnitY));
```

A lamp whose shadows go in every direction:

```csharp
app.GetResource<PointLightShadowMap>().Size = 2048;         // sharper than with 1024
```

```csharp
commands.Spawn()
    .Insert(new PointLight { Range = 8, ShadowMapsEnabled = true })
    .Insert(Transform.FromXYZ(0, 3, 0));
```

- `CascadeShadowConfig`, on a directional light, says how far from the camera its shadows go: 150 metres. The way there is cut into 4 parts, each with a
  map of its own, so that near shadows are the sharp ones. A shorter way has sharper shadows, and fewer parts cost less.
- The resource `DirectionalLightShadowMap` has the `Size` of every map, those of spot lights too: 2048 pixels. Those of point lights have the one of
  `PointLightShadowMap`: 1024. A point light has six, which take 24 MB together, and four times that with twice the size.
- `NotShadowCaster` and `NotShadowReceiver` on a mesh: it casts none, or none falls on it. An `Unlit` material casts one too.
- `ShadowLodOrigin` on one entity: from where point and spot lights look at [what goes by its distance](#coarser-from-afar).
- What no camera sees casts its shadow all the same. A hidden mesh casts none, and nor does one on other `RenderLayers` than the light.
- `AlphaMode.Mask` leaves holes in the shadow. With the other modes a pixel casts all of its shadow or, with an alpha below 0.05, none.
- 8 spot lights and 8 point lights at once: of more, the 8 nearest to a camera cast shadows, and that is reported once for each kind. The shadow of a very
  wide spot light is coarse.
- What is nearer to a spot or point light than its `ShadowMapNearZ`, 0.1 metres, casts none: a bulb may stand inside its lamp. What is farther away than its
  `Range` casts none either, and is not drawn into its maps.
- On a GPU without cube array textures point lights cast no shadows, and that is reported once.
- `ShadowFilteringMethod`, on a camera: `Gaussian` has soft edges, `Hardware2x2` costs less.
- **Stripes on what is lit?** Raise the light's `ShadowNormalBias` or `ShadowDepthBias`. **A gap between a thing and its shadow?** Lower them.
  The `DepthBias` of a material does not count here, unlike in Bevy. Far away from a point light, where its light comes in very flat, `Gaussian` darkens a floor a
  little, as in Bevy: `Hardware2x2` does not.
- Every map is drawn anew in each frame, with all that is in it: up to four times the meshes for one sun. For a point
  light those in its `Range`, mostly once each: a short one costs less. Without a light that casts shadows nothing is drawn or kept.

### A sky, and the light from it

A picture of all directions is the background of a 3D camera, and lights the scene from everywhere: metals mirror it, and what is in the shade is lit by the sky above
and the ground below. Both take the same image, a cube:

```csharp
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
```

Without a file, a sky of three colours, those of straight up, all around, and straight down:

```csharp
var sky = images.Value.Add(Image.HemisphericalGradient(Color.Srgb(0.1f, 0.3f, 0.8f), Color.Srgb(0.7f, 0.8f, 0.9f), Color.Srgb(0.2f, 0.15f, 0.1f)));
```

- **Set the ambient light to 0.** The light of the sky is added to it, and ambient light is the same from every side: it gives metals nothing to mirror, and smooth things
  a light rim where they are in the shade.
- `PanoramaToCube` wants a picture that is twice as wide as high, with -Z in its middle. A `.hdr` file (Radiance) is best, as it keeps how bright the sun is; a PNG or JPEG
  works too. It runs on the CPU, for about 0.2 seconds with a picture 4096 wide: call it while the game loads.
- `Skybox.Brightness` and `GeneratedEnvironmentMapLight.Intensity` are 1000: with the default `Exposure` that is the picture as it is. With another exposure change them
  too. `Rotation` turns each: give both the same.
- Either works without the other. With the light alone the clear colour is the background.
- It casts no shadows. For a sun that does, add a `DirectionalLight` that comes from where the sun is in the picture. The `OcclusionTexture` of a material dims the light of
  the sky, but not what is mirrored.
- The GPU filters the image when it is first used, and again when it changes: that takes a few milliseconds of one frame, and up to a tenth of a second the first time on DirectX 12.
  Cameras with the same image share the result.
- `.ktx2` and `.exr` files are not read. `EnvironmentMapLight` takes a diffuse map of your own beside the picture; what rough surfaces mirror the GPU makes itself, where in Bevy it is in the smaller levels of the image.
- One picture lights the whole scene, a room in it too: what is inside mirrors the sky, unless it has a [light probe](#light-probes).
- An orthographic camera looks the same way everywhere, so its sky is one colour.
- **A small, bright sun in the picture.** Near a corner of the cube it gives what is dull up to about 17% too much light. A very small, very bright lamp
  straight below can leave a small star in smooth metals: a larger, softer one does not.

### Light probes

In a room one sees other surroundings than under the sky. A `LightProbe` is a box in the world with surroundings of its own, for what is inside:

```csharp
commands.Spawn()
    .Insert(new LightProbe { Falloff = new(0.1f) })
    .Insert(new GeneratedEnvironmentMapLight { EnvironmentMap = room })
    .Insert(new Transform { Translation = new(0, 1.5f, 0), Scale = new(6, 3, 8) });    // 6 metres wide, 3 high and 8 deep
```

- The `Transform` is the box: a cube of 1 around the origin, moved, turned and scaled. `Falloff` is the part of it, from each side inwards, over which it fades, 0.5 for all the way to the middle. Where boxes overlap they are mixed, and where there is less
  than one probe the map of the camera fills the rest.
- **Mirrors look right only from the middle?** They need to know where the walls are: by default they are the sides of the box. `ParallaxCorrection.Custom(bounds)` says where else, for a box that is larger than its room, and `ParallaxCorrection.None` is for a view into
  the distance. The picture is taken from the middle of the box, and turns with it.
- The picture is a cube, as [the sky](#a-sky-and-the-light-from-it) has: made from a panorama, or by a program. The engine does not take it by itself, and neither does Bevy.
- Of all probes the 8 nearest that a camera sees count, and each costs a little in every pixel that is lit. On a GPU that cannot read arrays of cubes they mirror nothing, which is reported.
- All of them share maps of 256 pixels a side, about 4 MB for each picture, and there can be 42 different pictures: the others are left out, which is reported. A GPU without the memory for them reports that too, and then none of the probes shines.
- What the first probe adds to the shaders is compiled when it comes, for each kind of material: on DirectX 12 that takes about a second again. A probe that is there from the start, however small or far away, avoids it later. Without one nothing is added.
- Other than in Bevy, a probe without a camera's map fades to nothing at its side, and it does not bend what it mirrors where the box is longer than wide.

### Irradiance volumes

An `IrradianceVolume` is light that was baked for the air: at each point of a grid in a box, what comes from six directions. What moves through the box is lit as the place is, a figure under a red lamp from that side in red.

```csharp
commands.Spawn()
    .Insert(new IrradianceVolume { Voxels = baked })       // brings a LightProbe
    .Insert(new Transform { Translation = new(0, 1.5f, 0), Scale = new(6, 3, 8) });
```

- `Voxels` is an `Image` with `ArrayLayers`. For a grid of X by Y by Z points it is X pixels wide and 2 Y high and has 3 Z layers, best in `Rgba16Float`. Layer `z` has the light along the x axis, `Z + z` that along y and `2 Z + z` that along z; in
  each, row `y` is what faces the positive way, and row `Y + y` what faces the negative. That is the layout of Bevy, whose three-dimensional texture has the same bytes in the same order.
- **Where to get one?** Users of Bevy bake them in Blender, in Eevee, and write them with the tool `export-blender-gi` of the project `bevy-baked-gi`. It writes `.ktx2`, which this engine does not read: take the pixels out with a program of yours, or compute the
  light yourself, with a [ray](#casting-a-ray) for each direction, and give the numbers to an `Image`.
- It takes the place of the diffuse light of the surroundings, by its share where the `Falloff` leaves some; what is mirrored stays that of the probe or the camera. Ambient light and lamps are added. What has a [lightmap](#lightmaps) keeps that.
- The 8 nearest in view count, as with other probes.

### Fog

```csharp
var haze = Color.Srgb(0.6f, 0.7f, 0.8f);
commands.Spawn()
    .Insert(new Camera3d())
    .Insert<Hdr>()                                                        // the clear colour goes through the tone curve too
    .Insert(new Camera { ClearColor = ClearColorConfig.Custom(haze) })    // where nothing is
    .Insert(new DistanceFog { Color = haze, Falloff = FogFalloff.FromVisibility(80) });
```

- The sky and the clear colour have no fog: give them its colour, at least at the horizon. Without [`Hdr`](#light-above-white) the tone curve changes the fog but not the
  clear colour, so the two differ a little.
- `FogFalloff` says how it grows: `FromVisibility(80)` is fog in which one sees 80 metres far, and `FromVisibilitySquared` has less of it near the camera. `Linear(20, 100)` begins at 20 metres
  and hides all from 100 on. `Exponential`, `ExponentialSquared` and `Atmospheric` take densities, as Bevy's.
- `DirectionalLightColor` makes it glow towards each `DirectionalLight`, but not where that light is in shadow. A higher `DirectionalLightExponent` makes the glow narrower.
- `FogEnabled = false` on a `StandardMaterial` takes the fog off it. An `Unlit` one has fog too.
- An `Add` material fades to nothing in the fog, and a `Premultiplied` one takes as much fog as its alpha says. In Bevy both glow.

### Fog in a box, and shafts of light

A `FogVolume` is a box of fog: the unit cube of its `Transform`. What has a `VolumetricLight` shines in it, and with shadow maps what stands in the light leaves shafts of it. Only cameras with `VolumetricFog` show any.

```csharp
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
```

- `DensityFactor`, 0.1, is how thick it is, `Absorption` and `Scattering` say what becomes of light in it. `ScatteringAsymmetry`, 0.5, sends the light of the sun on: the fog is brightest where a camera looks towards it.
- `DensityTexture` makes clouds of it: an image with a layer for each step from back to front, of which red counts. Move `DensityTextureOffset` for wind, with an image that repeats.
- `StepCount`, 64, is how often the light is looked up on the way through a volume. With few steps shafts have stripes: a `Jitter` of 1 makes noise of them, which `TemporalAntiAliasing` smooths.
- Volumes lie over all else that is in front of them, by how far away their middles are. What blends does not end them, as it writes no depth: smoke in fog looks as if it were behind it. Glass does.
- Of point and spot lights the 16 that are nearest to the camera shine in a volume; more are reported once.
- **It costs**: a prepass, as `DepthOfField` does, and for each pixel of a volume `StepCount` looks into the shadow map of each light. Make the boxes as small as they may be.
- With `Hdr` the light adds up as it should. Without it each volume has the tone curve by itself.
- Bevy differs in three things: its `AmbientIntensity` is added at full strength also where there is hardly any fog, few steps are darker there, and only lights with shadow maps shine in a volume.

### Atmosphere

An `Atmosphere` is the air of a planet. The sky is computed from it and from where the `DirectionalLight`s are: blue by day, red where a sun sets, black at night. What is far away gets pale and blue, and a low sun is weaker and redder on all it lights.

```csharp
commands.Spawn().Insert(new Atmosphere());                                  // that of the earth
commands.Spawn()
    .Insert(new DirectionalLight { Illuminance = 130_000 })                 // the sun, before the air takes its part
    .Insert(Transform.FromXYZ(3, 4, 1).LookingAt(Vector3.Zero, Vector3.UnitY));
commands.Spawn()
    .Insert(new Camera3d()).Insert<Hdr>().Insert(new Bloom())
    .Insert(new AtmosphereSettings())                                       // this camera sees it
    .Insert(new AtmosphereEnvironmentMapLight())                            // and is lit by the sky
    .Insert(new Exposure { Ev100 = 14 });
```

- The ground of the planet is at a height of 0, and a unit is a metre. With a `Transform` the middle of the planet is where that is, and its scale says how many units a metre has: 0.001 for a world in kilometres.
- **Daylight is bright**: give the sun 130,000 lux and the camera an `Exposure` of 12 to 15 by day and 6 to 9 at dusk. With the default of both the sky is nearly black.
- `SunDisk`, beside a `DirectionalLight`, says how large the sun is in the sky, and how bright. Without one it is as the earth sees it; `SunDisk.Off` leaves it out.
- `AtmosphereEnvironmentMapLight` lights from the sky, where [an image](#a-sky-and-the-light-from-it) does otherwise, on a camera or a [light probe](#light-probes). All of them have the sky at the place of the first camera with `AtmosphereSettings`. It is made
  anew as soon as its light is about 2% another one: when a high sun has moved by a quarter of a degree, and down to a hundredth of one while it is low or has just set, so that dusk has no steps. Each time costs a filter of 60 small passes, 1 to 2
  milliseconds. A day of 20 minutes pays that in every third frame of dusk, and every 50 frames at noon; a sun that stands still pays nothing.
- On a light probe the sky stays above however its box is turned. In Bevy it turns with the box.
- Where the ground ends the view and no mesh is, it has the `GroundAlbedo`. A [`Skybox`](#a-sky-and-the-light-from-it) of the camera is seen through the air: stars at night.
- **Another air**: a `ScatteringMedium` is an asset with up to 8 terms, each with how much it swallows and sends elsewhere per metre, a `Falloff` by height and a `PhaseFunction`. `ScatteringMedium.Earth.WithDensityMultiplier(3)` is that of the earth, but thicker.
  Give it to `Atmosphere.Earth(medium)` or `Atmosphere.Mars(medium)`. For a change add another one: that is noticed. One that makes no sense, as with less than nothing of something or a `Falloff.Exponential(0)`, leaves out the
  whole air, which is reported once.
- `FogEnabled = false` on a `StandardMaterial` takes the air before it away too. [Volumes of fog](#fog-in-a-box-and-shafts-of-light) lie over the air, and what is drawn in 2D and gizmos have none.
- Mountains cast no shadows into the air. From above the end of the air it looks as from there. An orthographic camera sees none of it.
- What lies between the camera and a thing is known up to `AerialViewLutMaxDistance`, 32 kilometres; what is farther away has no more of it.
- What it adds to the lit shaders is compiled when a camera first sees it, as with light probes. A camera without `AtmosphereSettings` sees none of it, and its suns are as bright as they say.
- Bevy differs in this: `Hdr` is not needed here, but a sky without it has little to tell between bright and white. There is one `Atmosphere` in a world, that of the lowest entity, where Bevy takes the nearest. The sizes of the tables are fixed, that of the sky that lights
  too: 128 pixels a side, which Bevy's `AtmosphereEnvironmentMapLight.Size` says. That sky never lights what has a lightmap, as with `AffectsLightmappedMeshDiffuse` off in Bevy. `AtmosphereMode.Raymarched`, and terms that take their numbers from a curve or a texture, are not there.

### StandardMaterial

`BaseColor`, `PerceptualRoughness` and `Metallic` say most of it. A colour or an image stands for a material that has it as its base colour.

- **Translucent?** The alpha of the base colour counts only with an `AlphaMode`: `new() { BaseColor = Color.Red with { A = 0.5f }, AlphaMode = AlphaMode.Blend }`.
  Without one the material is opaque. Only a colour that stands for a material gets `Blend` by itself, when its alpha is below 1. There are `Opaque`,
  `Mask(threshold)`, `Blend`, `Premultiplied` and `Add`; Bevy's `Multiply` and `AlphaToCoverage` are missing.
- Each texture multiplies its value: `BaseColorTexture`, `EmissiveTexture`, `MetallicRoughnessTexture` (green is the roughness,
  blue the metal), `OcclusionTexture` (red, for ambient light and that of the sky only). While one is missing, nothing is drawn.
- `NormalMapTexture` needs a mesh with tangents: `Mesh.GenerateTangents` makes them. Without, it is left out, and that is reported.
  Bevy's own (MikkTSpace) may split vertices, this does not: where a texture meets its mirror image the two differ a little. For a map that was made for
  MikkTSpace, export the tangents with the model.
- `Reflectance` is how much of the light what is no metal mirrors, and `SpecularTint` colours that. `SpecularTexture` multiplies the one by its alpha, and `SpecularTintTexture` the other. A white one changes nothing,
  while in Bevy a `SpecularTexture` halves the reflectance.
- Make those that hold no colours as `ImageFormat.Rgba8Unorm`: metallic-roughness, occlusion, normal maps and the `SpecularTexture`.
- `Emissive` is what it gives off by itself: linear, 1 is full brightness whatever the exposure. It lights nothing else. Far above 1 it glows, with [`Bloom`](#bloom).
- `CullMode.None` shows the back too, and `DoubleSided` lights it from its own side.
- `Unlit` shows the base colour alone. The camera's `Tonemapping` still changes it, as in Bevy.
- A metal shows little but what it mirrors: give the camera [a sky and the light from it](#a-sky-and-the-light-from-it).

What follows is in the shader of a material only while it uses it, so nothing else pays for it. Each combination is a shader of its own, for which [DirectX 12 takes a moment](#known-limits) when it is first drawn:
set the values that turn something on before the game plays, and do not let them reach 0 while it does.

Each texture that a material adds to the five above counts: WebGPU promises 16 to a shader, and lights and those five take 11, with glass 12, and a [lightmap](#lightmaps) is one more. Devices of today have room for many more. One that has not refuses the material, which is reported.

### Clearcoat and anisotropy

```csharp
var paint = materials.Value.Add(new()
{
    BaseColor = Color.Srgb(0.5f, 0, 0), PerceptualRoughness = 0.6f,
    Clearcoat = 1, ClearcoatPerceptualRoughness = 0.1f,
});
var ball = Mesh.UvSphere(1);
ball.GenerateTangents();                       // or its highlight is round, which is reported
var pan = materials.Value.Add(new() { Metallic = 1, PerceptualRoughness = 0.4f, AnisotropyStrength = 0.8f });
```

- `Clearcoat` is a clear layer over the surface that mirrors by itself, as on the paint of a car. `ClearcoatTexture` (red) multiplies it, and `ClearcoatRoughnessTexture` (green) its roughness.
  A `NormalMapTexture` does not tilt it: that is what `ClearcoatNormalTexture` is for. It dims what is below it, as `KHR_materials_clearcoat` says: also what comes through [glass and leaves](#glass-and-leaves) and the light of a [lightmap](#lightmaps),
  which Bevy leaves as they are. Only `GlobalAmbientLight` and `AmbientLight` are not dimmed, as in Bevy.
- `AnisotropyStrength` draws highlights out along the surface, as on brushed metal and hair: along the tangent, or turned from it by `AnisotropyRotation`. `AnisotropyTexture` has the direction in red and green, and multiplies the strength by its blue.
  Unlike in Bevy a strength near 0 is the same as 0: Bevy squares the roughness once more, which makes the highlight smaller at once.
- All of these textures are linear: `ImageFormat.Rgba8Unorm`.

### Relief from a depth map

```csharp
var bricks = materials.Value.Add(new()
{
    BaseColorTexture = colors, NormalMapTexture = normals,
    DepthMap = depths,                             // black is the front, white 0.05 deep
    ParallaxDepthScale = 0.05f,
});
```

A `DepthMap` moves what all textures show, by how deep its red says that the surface lies: a flat wall seems to have a relief, and its bricks hide the joints behind them. The mesh needs tangents, as for a normal map.

- `ParallaxDepthScale` is how deep white is, where 1 is as deep as the texture is wide. 0.1 is the default, and much more looks wrong.
- **You see layers?** Raise `MaxParallaxLayerCount`, 16, or set `ParallaxMappingMethod = ParallaxMappingMethod.Relief()`, which looks closer between two layers. Each costs lookups of the texture for each pixel.
  Above 256 layers and 32 steps of `Relief` nothing more is done.
- The edge of the mesh stays straight, and shadow maps know nothing of the relief.
- It turns with the `UvTransform`, and is mirrored with it. Bevy's then goes the wrong way. The depth is in widths of the texture, so one that repeats twice as often is half as deep.
- Unlike in Bevy the holes of a `Mask` are moved in the [prepass](#the-prepass) too, so they are the same in the picture and in the effects.

### Glass and leaves

```csharp
var glass = materials.Value.Add(new()
{
    SpecularTransmission = 1, PerceptualRoughness = 0,
    Thickness = 1,                                 // it bends what is behind it
    AttenuationColor = Color.Srgb(0.2f, 0.9f, 0.5f), AttenuationDistance = 2,
});
var leaf = materials.Value.Add(new() { BaseColor = Color.Srgb(0.3f, 0.7f, 0.2f), DiffuseTransmission = 0.6f });
```

- `SpecularTransmission` lets light straight through, as glass and water do. The material stays `AlphaMode.Opaque`. What is behind it is seen in its `BaseColor`, blurred by its `PerceptualRoughness`, and beside it what its `Reflectance` mirrors.
- `Thickness` is how far light goes under the surface, in the space of the mesh, and `Ior` how strongly it is bent there: 1.5 for glass, 1.33 for water. A window has 0, a full ball about its diameter.
  On its way it takes on the `AttenuationColor`, in full after `AttenuationDistance` metres.
- `DiffuseTransmission` lets the light that falls on the back come out in front, spread to all sides, as leaves, paper and wax do. It costs no pass of its own.
- `SpecularTransmissionTexture` multiplies by its red, `ThicknessTexture` by its green and `DiffuseTransmissionTexture` by its alpha. All are linear.

What is seen through glass is the picture so far: all that is solid, and the sky. So it cannot show what is outside of the picture or behind something, and nothing that blends. Where the picture has no colour, because the camera
clears to a transparent one, the [light from the sky](#a-sky-and-the-light-from-it) is seen instead. Without a `GeneratedEnvironmentMapLight` the glass is transparent there: over the picture of another camera, with `ClearColorConfig.None`, it
shows what that one drew, but neither blurred nor bent, and coloured glass darkens it without its colour. In Bevy it is black there. A camera says how it is done:

```csharp
commands.Entity(camera).Insert(new ScreenSpaceTransmission { Steps = 2, Quality = ScreenSpaceTransmissionQuality.High });
```

- **Glass behind glass?** With `Steps = 1`, as for a camera without the component, no glass shows another. With more, the farther ones are drawn first, a share of all in each step. Each step copies the picture and begins a pass, but none when no
  glass is in view. With 0 there is no copy, and only the light from the sky is seen through it: a fifth of it, as in Bevy, so glass gets much darker. That is so too wherever the picture has no colour.
- **Rough glass is grainy?** Raise `Quality`, `Medium` by default: `Low` looks up the picture 4 times for each pixel, `Ultra` 32 times. Or use [TAA](#taa), with which a camera looks elsewhere in each frame.
- Without `Hdr` the picture has its [tone curve](#tone-curves) already, which is only roughly taken back: colours differ a little, most with `AcesFitted`. With `Hdr` they are exact.
- [Fog](#fog) counts twice for what is behind glass: from there to the camera, and once more from the glass to the camera, as in Bevy.
- [Depth of field](#depth-of-field) blurs glass and what is seen in it by how far away the glass is. So something blurred gets sharp where it is behind glass in focus.
- Values above 1, as a file may have them, are 1, and a `Thickness` below 0 is 0.
- Light from behind comes through a leaf without shadows, as in Bevy, where a component can ask for them, which is not here. Glass casts the shadow of something solid.
- Glass has no [ambient occlusion](#ambient-occlusion), and what is in front of it may show in its blur at the edges: Bevy leaves that out when the camera has a prepass.
- It needs a GPU with `CanPrepass`, as all that `WgpuPlugin` opens are. Without that it is as with `Steps = 0`, which is reported.

### Lightmaps

A lightmap is light that was computed beforehand, by a program that bakes it: what bounces from wall to wall, or comes from large soft lamps. It is an image that is laid over a mesh by a second set of UVs:

```csharp
var wall = Mesh.Rectangle(4, 3);
wall.Uvs1 = [new(1, 0), new(0, 0), new(0, 1), new(1, 1)];       // no two places of the surface have the same
commands.Spawn()
    .Insert(new Mesh3d { Mesh = meshes.Value.Add(wall) })
    .Insert(new MeshMaterial3d<StandardMaterial> { Material = plaster })
    .Insert(new Lightmap { Image = baked, UvRect = new() { Min = new(0, 0), Max = new(0.5f, 0.5f) } });
```

- **It is too dark?** The image has the light in cd/m², as the [exposure](#lights) of a camera takes it, so an image with values from 0 to 1 shows next to nothing. `StandardMaterial.LightmapExposure` multiplies it.
  Light above 1 needs an image of floats, such as `Rgba16Float`. An 8-bit one is best linear, not sRGB, unless your program wrote it so.
- `UvRect` is the part of the image that belongs to the entity. Things that share an image are drawn together, so put the light of many into one.
- `BicubicSampling` looks at the image four times instead of once, and hides the steps of a coarse one.
- It takes the place of the light that the [surroundings](#a-sky-and-the-light-from-it) send to the surface; what they mirror stays. Ambient light and all lamps are added: turn off for it those that are baked.
- It is for what stands still. [TAA](#taa) and [motion blur](#motion-blur) take what has one not to move by itself.
- A mesh without `Uvs1` is reported, and drawn without its lightmap. While the image is loading it is drawn without, too, and nothing is reported. What joints bend, or has a [face](animation.md#faces), never shows one.
- `Uvs1` take 8 bytes for each vertex, only of meshes that have them. They are for lightmaps alone: all textures of a `StandardMaterial` use `Uvs`.
- In a [material of your own](#a-3d-material-of-your-own) that is lit, this line shows it: `pbr_input.lightmap_light = tinyecs_lightmap_light(in, exposure);`, between `#ifdef LIGHTMAP` and `#endif`. A vertex shader of yours that reads the `previous_` axes does not compile in the
  prepass for what has a lightmap, which is then left out of it.

### Decals

A decal is a picture that lies on whatever is there, such as a crack, a bullet hole or a warning sign. There are two kinds:

```csharp
// Shines through a box of a metre each way, along its -Z: here down onto the ground.
commands.Spawn()
    .Insert(new ClusteredDecal { BaseColorTexture = sign })
    .Insert(new Transform { Translation = new(-1, 0, 0), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Scale = new(2) });

// A square of a metre that faces up, laid over what is under it.
commands.Spawn()
    .Insert(new ForwardDecal())
    .Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { BaseColorTexture = crack, DepthFadeFactor = 1 }) })
    .Insert(new Transform { Translation = new(1, 0.1f, 0), Scale = new(2) });
```

**`ClusteredDecal`** changes the surface before it is lit, so it takes shadows, fog and reflections as that does.

- `BaseColorTexture` covers the colour by its alpha, `MetallicRoughnessTexture` and `NormalMapTexture` count by the same alpha, and `EmissiveTexture` adds light. Each may be left out; metallic and roughness need a base colour.
- It is on every lit `StandardMaterial` in its box, on the back of things too, and on what moves through it. Unlit ones have none. Two that overlap are both there, in no promised order.
- In a [material of your own](#a-3d-material-of-your-own) that is lit, these lines show it, before `apply_pbr_lighting`: `#ifdef CLUSTERED_DECALS`, `tinyecs_apply_decals(&pbr_input);`, `#endif`. `Tag` is a number for such a shader.
- **A camera shows 1024 at most**, as in Bevy, and all of them together have 64 different images at most: what is beyond that is left out, which is reported once. With `ClusterConfig.None` there are none.
- All images are copied into one texture, so they cost a shader one of its [16](#a-3d-material-of-your-own), however many there are. Each copy is as large as the largest image, and 1024 by 1024 pixels at most: 64 of those take 350 MB. The copy is made when
  an image comes or changes, not when a camera draws into it. **All of them are copied anew then**, into a new texture: an image that changes in every frame costs that in every frame.

**`ForwardDecal`** is a mesh with a material of its own, which can have all that a `StandardMaterial` has.

- `DepthFadeFactor` makes the material that of a decal: it fades with the distance between the square and what is under it, or sticks out of it, and is gone at that many metres. Bevy takes 8. Without it the square is drawn as any other mesh.
- Nothing is shown beyond the edges of the square, whose picture is moved straight down onto what is there.
- Each one is drawn by itself, as something transparent: ten of them that cover the picture cost ten times. It takes no part in shadows.
- While there is one, every 3D camera draws [its depth first](#the-prepass), and a shader of such a material has one texture more. A GPU that cannot do that shows none, which is reported once.

### A 3D material of your own

It is an `IMaterial<T>` with a `MaterialPlugin<T>`, as in 2D. Its shader imports `tinyecs::mesh3d`, or
`tinyecs::pbr` to be lit as the built-in one:

```wgsl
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
```

`pbr_input_new()` is a white surface. Fill in what you know, and let the last two functions do the light, the fog, the tone curve and the alpha. Without a `world_position` it
has no fog, and adds up [all lamps](#many-lamps) of the camera. Make a `PbrInput` with `pbr_input_new()`, not with its constructor: it gets new fields, `fog` is one.
`MaterialPlugin<T>` lists the names that both have. Take `VertexOutput` for what the fragment shader gets, as inputs that it declares itself are
refused, and give no function of your own a name that is taken, such as `alpha_discard`.

It casts a shadow too, moved by its `VertexShader` when it has one. When its `AlphaMode` is not `Opaque`, the `PrepassFragmentShader` of the plugin cuts holes into
that shadow. Without one, all of the mesh casts. It also cuts the holes in the [prepass](#the-prepass), which four of the effects of a camera need. This one is for stripes:

```wgsl
#import tinyecs::mesh3d

@fragment fn fragment(in: VertexOutput) -> tinyecs_PrepassOutput {
    prepass_alpha_discard(vec4f(1, 1, 1, step(0.5, fract(in.uv.x * 8.0))));
    return tinyecs_prepass_output(in, in.world_normal);
}
```

- An opaque material needs none. With one, it can hand over another normal than that of the mesh, for ambient occlusion.
- A `Mask` without one, or with one that returns nothing, is drawn and casts its shadow, but is not in the prepass: there is no ambient occlusion on it, and TAA and motion blur take it to move
  as what is behind it. One that returns nothing is reported.
- **Does your fragment shader discard?** Then give the material `AlphaMode.Mask`, and discard the same in both shaders. An opaque one is whole in the prepass, so in a camera with one its holes hide what is behind them.
- **Does it write `@builtin(frag_depth)`, farther than the mesh?** Then give the material `AlphaMode.Mask` and no `PrepassFragmentShader`: it is left out of the prepass. An opaque one has the depth of the mesh there, so in a
  camera with one of the four effects it leaves a hole where it writes a farther one, without a report. Left out, it has no ambient occlusion, and TAA and motion blur take it to move as what is behind it does.
- **A vertex shader of your own** changes its `VertexInput`, and returns what `mesh3d_vertex(in)` gives, as [in 2D](#a-material-of-your-own). Do not call the constructor `VertexOutput(...)`: the struct has more fields in the
  prepass, so the shader does not compile there.
- One that changes the `world_position` afterwards is taken to have moved it as far in the last frame. So the mesh has no motion of its own in the first frame in which it is moved, and to turn or scale it, change the
  input instead. If you know where the point was, set `previous_world_position` too: it is used as it is.
- **A mesh that joints bend**, or that has a [face](animation.md#faces), needs nothing of your vertex shader but that it calls `mesh3d_vertex`: see [here](animation.md#a-shader-of-your-own).
- WebGPU promises 16 textures to a fragment shader. The lights use 6 of them, and one more in what [refracts](#glass-and-leaves), so a lit material has 10 for itself. Light probes take 2 of these while there are any, irradiance volumes 1, an atmosphere 1, [reflections](#reflections) 1 and `ClusteredDecal`s 1:
  with all of them 4 are left. A `StandardMaterial` always has 5, and one more for each texture of clearcoat, anisotropy, glass and leaves and for a lightmap. **With too many for the GPU** what has that material is not drawn, which is reported; all else is. GPUs of
  desktops take far more than 16, and the engine asks for all there are.

### Many things

3D meshes are kept from frame to frame: for each type of material a list of every entity with a `Mesh3d` and that material, seen or not, in the order they are drawn. From it each camera and shadow
map finds what it sees, on the GPU or on the CPU, with the same result.

| What there is much of | What it costs |
|---|---|
| Different meshes | Little: they [share buffers](#meshes). With culling on the GPU, what has the same material and buffers is one call, however many meshes are in it. On the CPU each mesh that is seen is a draw of its own in each view. |
| Materials | A call for each material and buffer, in each view. 5,000 materials are 5,000 calls. |
| Views: cameras, cascades, spot lights, the faces of point lights | On the GPU little: one compute pass for all of them. On the CPU each view goes through all things again. |
| Things at rest | A comparison each, their transform and their visibility. With culling on the GPU nothing is sent; on the CPU what is seen is sent in every frame. |
| Things that move | The same, and with culling on the GPU their matrices are sent. |
| Things that come and go | The list of their material type is made anew in that frame, and all of it is sent. |
| [Characters with joints](animation.md) | Where each joint is, computed and sent in every frame, moving or not, in view or not. They have a list of their own beside that of the other things of their material type. Those with a [face](animation.md#faces) send which expressions are on, too. |

**The list is made anew** when an entity with that material is spawned or despawned, gets another mesh or material, is mirrored or no longer is, gets or loses `NotShadowReceiver`, or comes to another place
among the entities, as when a component is added to it or taken away; when a mesh or a material appears, is removed, moves to another buffer, or changes its alpha mode or its need for tangents; and when
the first camera gets an effect with a [prepass](#the-prepass), or something another [`VisibilityRange`](#coarser-from-afar). A move, hiding, another layer or box only changes what is there. Everything is compared in each frame, as a write through `.Ref` leaves no mark.

**Who culls.** The GPU, for a list of at least 5,000 things that has at least 25 things for each indirect call it would need: the batches that are ready, times the views, and once more for each
camera with a prepass; and always for a camera with [`OcclusionCulling`](#what-is-hidden). A batch is what has the same material and buffers (mirrored meshes, and those with `NotShadowReceiver` while a light casts shadows, are
batches of their own). Otherwise the CPU does: it is faster there, and can leave out what no view sees. The environment variable
`TINYECS_GPU_CULLING`, read when `PbrPlugin` is added, settles it: `0` never the GPU, `1` always. Set it when a driver is at fault, or when your scene is one that the choice gets wrong, see
[Known limits](#known-limits). The CPU also does it on a GPU without `CanDrawIndirect`, when it refuses one of the culling shaders, for results of more than 256 MiB or than one buffer takes (100,000 things in
56 views), and for good once the GPU has refused a buffer for them, which is reported. For cameras, what blends is always culled and sorted on the CPU. Who culls is decided for each list on its own, so ten materials of different types are ten lists.

The times of a frame, the CPU part of it, measured without a window at 1920x1080 with 16 point lights and a sun, on an RTX 4080 and a CPU that was busy with other programs:

| Scene | Vulkan | DirectX 12 |
|---|---|---|
| 20,000 things of 2,000 meshes and 50 materials | 1.5 to 1.8 ms | 2.2 ms |
| 5,000 different meshes | 0.59 to 0.64 ms | 0.98 to 1.1 ms |
| the same with a sun of four shadow maps | 1.3 to 1.5 ms | 1.9 ms |
| 100,000 moving cubes | 3.5 to 4.7 ms | 4.8 to 5.6 ms |
| the same at rest | 2.7 to 2.8 ms | 3.2 to 4.1 ms |
| moving, with four shadow maps | 3.5 to 4.3 ms | 4.7 to 4.8 ms |
| at rest, one spawned and one despawned in each frame | 5.2 ms | 5.0 to 5.3 ms |
| moving, a tenth in view | 3.3 to 4.1 ms | 3.9 to 4.0 ms |
| 1,000 cubes (the CPU culls) | 0.23 to 0.24 ms | 0.28 to 0.29 ms |
| 1,000 [characters](animation.md) of 24 joints that all walk, each at another time of its step | 1.3 to 2.8 ms | 1.1 to 3.7 ms |
| the same characters without a player, standing | 1.2 to 4.6 ms | 0.91 to 2.4 ms |
| the same scene without them | 0.43 to 0.93 ms | 0.37 to 0.61 ms |

The last three are of a scene with one cube, `--stress 1 --characters 1000 --size 1920x1080 --frames 360 --screenshot out.png` of the [sample](#3d-and-light), with `--still` for those that stand. They are medians of 300 frames, each from the best to the worst of eight runs between which other programs were more or less busy. The middle of the eight is 2.0 and 1.5 ms with those that walk, 1.7 and 1.5 ms with those that stand,
and 0.7 and 0.5 ms without.

### Coarser from afar

`VisibilityRange`, on a `Mesh3d`, says how far away a camera has to be for it to be drawn. Of a tree make two entities in one place, a fine mesh for near and a coarse one for far:

```csharp
var near = new VisibilityRange { StartMargin = new(0, 0), EndMargin = new(40, 50) };       // whole until 40 metres, gone at 50
var far = new VisibilityRange { StartMargin = new(40, 50), EndMargin = new(400, 450) };     // the other way round
commands.Spawn().Insert(new Mesh3d { Mesh = tree }).Insert(new MeshMaterial3d<StandardMaterial> { Material = bark }).Insert(near);
commands.Spawn().Insert(new Mesh3d { Mesh = coarse }).Insert(new MeshMaterial3d<StandardMaterial> { Material = bark }).Insert(far);
```

Between the two distances of a margin some of the pixels are left out, in a pattern of 4 by 4: with the same margin at the end of one and the start of the other, each pixel is of one of them, whole and not see-through. The pattern
is always at the same pixels, so TAA does not smooth it for a camera that stands still.
`VisibilityRange.Abrupt(0, 40)` has no margins: it is there at once and gone at once, and costs less.

- It is for each camera by itself, and for the entity alone: its children need their own. The distance is that to the origin of the entity, or with `UseAabb` to the middle of its box. The pixels go by the origin all the same, as in Bevy.
- `default` is nowhere to be seen, as in Bevy, and so is one with a number that is none.
- **Shadows** have no pattern: all of what a camera sees something of casts. In the light of a sun that is each camera for itself. The maps of point and spot lights are shared by all cameras, so there the distance is
  taken from the entity with a `ShadowLodOrigin`, or without one from the first 3D camera that draws to a window, else from the first 3D camera. The first is the one that
  draws first of those that are active; Bevy takes the one with the lowest entity among those of a window.
- It holds for whatever is a `Mesh3d` with a material: with joints, a face, a lightmap, see-through, and with its [wireframe](#wireframes). [Rays](#casting-a-ray) that go by what a camera sees find nothing that it does not see. Sprites and 2D meshes have none.
- **What it costs.** Things with abrupt ranges are still one call. Each margin that is in use is a call of its own for each material, and has shaders of its own, which DirectX 12 compiles for a second. Another range makes the
  [list](#many-things) anew in that frame, as a thing that appears or goes does. With 100,000 things such a frame takes 1.5 ms longer when all have one range, and 4 ms with 4,000 different ones. The camera may move as it likes. Without any
  range nothing is asked or sent.
- A fragment shader of yours leaves nothing out unless you ask it to, at its beginning: until then both meshes are whole within the margin. A [`PrepassFragmentShader`](#a-3d-material-of-your-own) needs nothing, as `tinyecs_prepass_output` does it.

```wgsl
#ifdef VISIBILITY_RANGE_DITHER
    tinyecs_visibility_range_dither(in);
#endif
```

There are no meshlets, and nothing makes coarser meshes: they come from your modelling program.

### What is hidden

`OcclusionCulling`, on a `Camera3d`, leaves out what is wholly behind other things, as most of a city is for who stands in a street. The picture is the same with and without it, but for a material
of your own that is opaque and [discards](#a-3d-material-of-your-own): its holes hide what is behind them, as with every prepass.

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new OcclusionCulling());
```

It goes in two steps, as in Bevy. What the depth of the last frame did not hide is drawn into the [prepass](#the-prepass). From the depth of that the GPU finds what is hidden now: the prepass gets what is missing, and the camera draws only what is
seen. So nothing is missing for a frame when something moves, appears or goes, in the first frame, or when the camera jumps. That frame only takes longer.

- It makes a prepass by itself, unlike in Bevy, where you insert that: without an effect that needs one, this is what it costs. With such an effect there is one anyway.
- It needs culling on the GPU. A camera with it has the GPU cull all lists, also short ones. Without `CanPrepass` or `CanDrawIndirect` it is left out, which is reported, and with `TINYECS_GPU_CULLING=0` it does nothing.
  When the GPU refuses something for it, that is reported, and that camera draws all until you take the component off and insert it again.
- **What is tested** is the box of a `Mesh3d` that is opaque or a mask, also with joints, a face, a lightmap or a range. What it is hidden by is whatever is in the prepass, also what has holes.
- **What is always drawn**, as long as it is in view: what blends or lets light through, as neither is in the prepass; a material with a `DepthBias` above 0, and [wireframes](#wireframes), as they are nearer than their box is; what has `NoFrustumCulling`; sprites, and
  what an `IDrawer` of yours draws. If a vertex shader of yours moves things out of their box, or nearer to the camera, give them `NoFrustumCulling`.
- **Shadow maps** draw all they would without it. In Bevy a part of the first step is there for those of suns, and nothing for those of lamps.
- Where two surfaces are in the very same place, the prepass may have the normal and the motion of the other one.

**When it pays**: with many triangles behind walls, or with an effect that needs a prepass, which would draw all of them twice. Not with simple boxes, even 100,000 of them: a GPU draws those faster than it finds out that they are hidden, and
where each was in the last frame costs the CPU more. A city seen from one of its streets, `TinyEcsRender3d --stress 10000 --city --still --size 1920x1080 --frames 360 --screenshot out.png`, with and without `--occlusion`:

| What stands in the city | Vulkan, without | with | DirectX 12, without | with |
|---|---|---|---|---|
| 10,000 boxes of 12 triangles | 2.2 to 4.1 ms | 2.0 to 3.9 ms | 1.8 to 7.3 ms | 2.1 to 5.1 ms |
| 100,000 of them | 3.3 to 4.3 ms | 5.5 to 6.9 ms | 3.8 to 12.4 ms | 7.1 to 16.2 ms |
| 10,000 of 10,800 triangles, `--detail 30` | 5.8 ms | 2.8 ms | 6.6 ms | 3.1 ms |
| the same with `--effects ssao` | 9.5 ms | 2.9 ms | 9.9 ms | 3.3 ms |
| 10,000 boxes in a field, where nothing is hidden (without `--city`) | 1.7 to 2.6 ms | 2.1 to 7.3 ms | 1.7 to 4.7 ms | 2.2 to 13.9 ms |

Each is the time of the CPU until the frame is recorded and that of the GPU after it, each the median of 300 frames, on an RTX 4080 beside other programs, with a sun of four shadow maps: the best and the worst of seven runs. The third and the fourth row have the median of the seven instead, as other programs disturbed single runs: the best were at most 0.4 ms below it, the worst took 6 to 28 ms without and 9 to 18 ms with it.

### Models

`TinyEcs.Bevy.Gltf` loads glTF 2.0 files, `.gltf` and `.glb`. A system takes a `GltfLoader`, and needs no plugin besides `PbrPlugin`:

```csharp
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
```

- `Spawn` returns the root, a new entity over the nodes of the scene: move, hide or despawn it, and the whole model follows. Without a number it takes the
  file's default scene. All that is spawned of a model shares its assets.
- A node has a `Transform`, its name as `GltfName`, and its light or camera. Each part of its mesh is a child of it, with a `Mesh3d` and a
  `MeshMaterial3d<StandardMaterial>`. Cameras are spawned with `IsActive = false`.
- `Nodes`, `Meshes`, `Materials` and `Images` hold what the file has, with names and handles, to use a part by itself.
- `gltf.Unload(tree)` removes the assets, as handles are not counted. What was spawned draws nothing then: despawn it too. Outside of systems
  there are `Gltf.FromFile` and `Unload`, which take the three `Assets<T>`, and those of clips and graphs for a file with animations.
- **It blocks.** `Load` reads the file and decodes its pictures before it returns: load before the game starts. When a file is missing or damaged, it
  throws an `IOException` or `InvalidDataException` that names the place, and adds nothing.
- **In the background** an [`AssetServer`](bevy.md#loading-files--assetserver) loads it, when you add `GltfPlugin`: `server.Value.Load<Gltf>("tree.glb")`. Its assets come in one frame, and then
  `Assets<Gltf>` has the model, to `Spawn` it. `server.Value.Unload` removes them all. The animations of another file are only read by `gltf.LoadAnimations`, which blocks. A [part of a model](bevy.md#parts-of-a-file) is loaded by its label.
- **A scene that spawns itself** once its file is there, as Bevy's `WorldAssetRoot` does:

  ```csharp
  commands.Spawn()
      .Insert(new GltfSceneRoot { Scene = server.Value.Load<GltfScene>(GltfAssetLabel.Scene(0).FromAsset("tree.glb")) })
      .Insert(Transform.FromXYZ(-2, 0, 0));
  ```

  Another scene in the component replaces what it has spawned. For a model with animations the entity gets an `AnimationPlayer` and the graph, but keeps those that you gave it. It can be [saved](scene.md#assets), with `app.RegisterGltfTypes()`.
- **When the file is [read again](bevy.md#files-that-change)**, all handles stay, and what is spawned shows the new meshes, materials, pictures and animations. A `GltfSceneRoot` spawns its nodes anew as well: what you added to those is lost, and its player goes on. What
  `Spawn` has spawned keeps the nodes that it had. When a mesh has other joints or morph targets than before, use a `GltfSceneRoot`. Animations that were added by `gltf.LoadAnimations` are gone from the model then: add them in the function that `Load` takes, with `AddAnimations`,
  and they are read again too. A mesh, material or animation that the new file does not have any more stays until `Unload`.
- **Joints and animations:** a mesh with a skin follows its joints. What `Spawn` returns has an `AnimationPlayer` for the animations of the file, when there is an `AnimationPlugin`: see [Animation](animation.md). Those of other files are loaded [into the model](animation.md#animations-from-another-file).
- **Morph targets:** `POSITION`, `NORMAL` and `TANGENT`, the weights that the file begins with, the names in `targetNames`, and animations of weights: see [Faces](animation.md#faces).
- **Not read:** colours and UVs of morph targets, more than four joints for a vertex (`JOINTS_1`), lines and points, a third set of UVs and a second one of vertex colours (`TEXCOORD_2`,
  `COLOR_1` and further), pictures other than PNG and JPEG, and extensions that are not in the next point. The scale of normal maps and
  the strength of an occlusion map are taken as 1. All of that is in `Warnings`; a file that requires an extension that is not read throws.
- **Extensions that are read:** `KHR_lights_punctual`, `KHR_texture_transform`, of which only that of the base colour counts, and of materials `KHR_materials_unlit`, `_emissive_strength`,
  [`_clearcoat`, `_anisotropy`](#clearcoat-and-anisotropy), [`_transmission`, `_volume`, `_diffuse_transmission`](#glass-and-leaves), `_ior` and `_specular`. The last two set the `Reflectance` and `SpecularTint` that mirror as much from the front as the
  format says; Bevy leaves the index of refraction out of it. Between white and black, the alpha of a specular texture darkens what is mirrored more than the format has it, as in Bevy. The colour of `_diffuse_transmission` is not used, with a warning: what comes through has the base colour, also when the file
  names no colour and the format means white.
- **`TEXCOORD_1`** becomes `Mesh.Uvs1`, for a [lightmap](#lightmaps) that you add to what was spawned. A texture that asks for it is left out, with a warning.
- **Lights without a range** end at 20 metres, where the format has no end: that is in `Warnings` too. Change `Range` on what was spawned.
- **Are its lights too dark?** The format gives them in candela, as real lamps have: a few of them show almost nothing at the default `Exposure`, which
  suits the sun. Give the camera another one, `new Exposure { Ev100 = 7 }` for a room, and less for weaker lamps. A viewer that shows the
  same file bright, as Khronos' own, takes the numbers without an exposure: `Ev100 = -0.26f` is the same here. It makes your other lights brighter as well.
- Pictures always get mipmaps, also when the `minFilter` of the file asks for none. Only a nearest `magFilter` makes them blocky.
- The files a model names must lie in its folder or below. Its meshes and pictures may take 4 GB on the GPU together: a picture beyond that is left
  out, with a warning, and meshes beyond it throw. So does a scene that would spawn more than 200,000 entities: one for each node and each part of
  its mesh.
- As the decoder is not made for malicious pictures, load only files you trust.

## Assets and handles

`Assets<T>` is a resource that stores assets of one type. Components hold a
`Handle<T>`, a small value that names one:

```csharp
var images = app.GetResource<Assets<Image>>();
app.AddResource(new Assets<Sound>());                      // a type of your own

Handle<Image> handle = images.Add(Image.FromPixels(1, 1, [255, 0, 0, 255]));
images.GetMut(handle).Filter = ImageFilter.Nearest;        // marked as changed
if (images.TryGet(handle, out var image))
    Console.WriteLine($"{image.Width}x{image.Height}");
images.Remove(handle);
```

- `RenderPlugin` adds those of `Image`, `Mesh`, `Shader`, `TextureAtlasLayout` and
  `ColorMaterial`; `PbrPlugin` that of `StandardMaterial`; `Material2dPlugin<T>` and `MaterialPlugin<T>` that of `T`.
- Handles are not counted: an asset stays until you `Remove` it, used or not.
- A handle to a removed asset names nothing, also after its place is taken by another.
  `default(Handle<T>)` is "no asset".
- Change an asset through `GetMut`. A change to what `TryGet` returned goes unnoticed. An `EventReader<AssetEvent<Image>>` [tells](bevy.md#events-of-assets) what was added, changed and removed.
- The reference `GetMut` returns is valid until the next `Add`. Do not keep it.

### Images

```csharp
var pepe = images.Add(Image.FromFile("Content/pepe.png"));                    // PNG, JPEG, BMP, TGA
var mask = images.Add(Image.FromPixels(4, 4, pixels, ImageFormat.R8Unorm));   // not copied
var screen = images.Add(Image.NewRenderTarget(320, 180));                     // for a camera to draw into

var atlas = images.Add(new Image { Width = 4096, Height = 4096 });            // zeros, only on the GPU
images.GetMut(atlas).Write(RectInt.FromSize(64, 0, 32, 32), sprite);          // uploads that part, not all of it
```

Rows go from the top. A decoded file is `Rgba8UnormSrgb`, but a `.hdr` file (Radiance) is `Rgba16Float`: linear, with light above 1, up to 65504. `Filter` is `Linear` (smooth)
unless you set `Nearest` (blocky, for pixel art); `AddressMode` is `ClampToEdge`,
`Repeat` or `MirrorRepeat`, and `AddressModeV` another one from top to bottom. A file that
cannot be decoded throws `InvalidDataException`.

- A file is read and decoded in the call: load large ones before the game starts, or in the background with an [`AssetServer`](bevy.md#loading-files--assetserver),
  `server.Value.Load<Image>("pepe.png")`. Load only files you trust; the decoder is not made for malicious ones.
- A `.hdr` file of 16384x8192 ("16K") is refused, as the decoder does not take it: 8K works, and for a [sky](#a-sky-and-the-light-from-it) 4K is enough.
- `Image.IsCube` is six square pictures in one, as `PanoramaToCube` makes them. It is for skies and their light: on a sprite or in a material it is reported and not drawn.
- `ArrayLayers` is a number of pictures of one size in one image, one after the other in `Data`: for a [tile map](#tile-maps), or for a `texture_2d_array` in a material of your own, bound with
  `BindGroupBuilder.TextureArray`. On a sprite it is reported and not drawn. The GPU has room for 2048 at most, and some for fewer.
- An image shown much smaller than it is shimmers. On a mesh, `Mipmaps = true` stops that: smaller
  copies of it are made on the GPU, for a third more memory. Sprites and the UI do not use them.
  A smooth image with mipmaps stays sharp on floors and walls seen at a flat angle too (anisotropic filtering, 16 samples).
  Best with sides that are powers of two: when an odd size is halved, some pixels count less or not at all.
- Filtering mixes colours without regard to alpha, as in Bevy: when the invisible pixels of
  an image are black, its edges are darker once it is scaled.
- `Image.NewRenderTarget` makes the only kind a camera can draw to, an `Rgba8UnormSrgb`. Another
  one is reported.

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
triangle, and the shapes of [3D](#3d-and-light). Front faces are counter-clockwise, UV (0, 0) is the top left, and vertex
colours are linear. Without `Indices`, every three positions are a triangle.

A malformed mesh, such as one with fewer UVs than positions, is reported and not drawn. The
bounds of a `Mesh2d` are a rectangle in X and Y, so one with depth that is tilted can be culled too
early; `NoFrustumCulling` stops that. A mesh that shrank keeps its GPU memory until it is
removed.

All meshes, 2D and 3D, share a few buffers. The first holds 1 MiB; when none has room the next is twice as large as the largest, up to 256 MiB or what the device takes. None ever grows, so
nothing is copied. A mesh that is changed stays where it is while it fits, and one that grows gets twice the room it had, if that is to be had. A mesh without `Indices` gets 0, 1, 2 and so on.
In a vertex shader, `@builtin(vertex_index)` counts from where the mesh begins in its buffer, not from 0.

`MorphTargets` are the [expressions of a face](animation.md#made-in-code). They take 24 bytes on the GPU for each vertex and target, and as much again in main memory beside the arrays of the mesh: 6 MB for a head of 5,000 vertices with 52 of them. Those of all meshes lie in one buffer, which begins with 1 MiB,
grows to twice its size as long as the device takes that, and never shrinks. A mesh for which it has no room is reported and drawn at rest, until that mesh changes.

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
- An [`AssetServer`](bevy.md#loading-files--assetserver) loads `.wgsl` files. One that others import needs its name, `server.Value.Load<Shader>("noise.wgsl", shader => shader.ImportName = "noise")`,
  and has to be there first: what is drawn before is reported as an unknown import, and is right once it has come.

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

An entity with `Camera2d` is a camera, and so is one with [`Camera3d`](#3d-and-light). It gets a `Camera`, a `Projection`, `Msaa` (4
samples) and a `Transform` when it has none; move the camera by its `Transform`, or let [one that is ready](#cameras-to-look-around-with) follow keys and mouse.

```csharp
commands.Spawn()
    .Insert(new Camera2d())
    .Insert(Transform.FromXY(0, 100))
    .Insert(new Projection { ScalingMode = ScalingMode.FixedVertical(360), Scale = 0.5f });
```

### Projection

`ScalingMode` says how much of the world a 2D camera, or a 3D one without perspective, shows. In a viewport of 1280x720:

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

`Msaa.Sample4` smooths the edges of meshes and turned sprites. `Msaa.Off` is faster, and
right for pixel art. No other number of samples is offered.

### Light above white

A camera, 2D or 3D, draws into a picture in which nothing is brighter than white. With `Hdr` it keeps all light until the end: what is translucent is
mixed as light, what is very bright can glow, and the tone curve comes once, over the finished picture.

```csharp
commands.Spawn().Insert(new Camera3d()).Insert<Hdr>();
```

- So the curve changes the clear colour too, and sprites and 2D materials. With `Tonemapping.None` they keep their colours, and light above white is cut off.
- It takes twice the memory for colours: about 80 MB at 1920x1080 with 4 samples.
- With `Msaa` the edge of something much brighter than white stays jagged, as in Bevy: use [`Fxaa`](#fxaa) there.
- Light above 65504 is cut off, so a coloured highlight that strong turns white.
- **A shader of your own** returns light as before, and `tone_mapping` leaves it as it is: `view.tonemapping` is 0 there, whatever the camera has. Its alpha must not be above 1, or it makes a dark hole:
  `apply_alpha_mode` sees to that. A colour below 0 takes light away from what is behind.

### Tone curves

`Tonemapping`, on a camera, brings light of any strength into the range of the screen:

| | |
|---|---|
| `None` | Cuts off what is above white. What a `Camera2d` has. |
| `Reinhard` | Red, green and blue each by itself: bright colours fade. |
| `ReinhardLuminance` | By the brightness: colours stay. |
| `AcesFitted` | That of film: more contrast. |
| `TonyMcMapface` | Neutral; the brighter a colour is, the nearer it comes to white. What a `Camera3d` has, as in Bevy. |
| `Linear` | None, but [colour grading](#colour-grading) and what is below it there work. |
| `AgX` | Neutral and rather pale. |
| `SomewhatBoringDisplayTransform` | Between the two of Reinhard. |
| `KhronosPbrNeutral` | For goods in a shop: what is not bright keeps its colour. |

- A `Camera2d` has a curve only with `Hdr`, unlike in Bevy.
- A camera with one of the last three is drawn as with `Hdr`, whether it has it or not.
- `AgX` is computed by its formula, where Bevy reads a table made with it: a colour may differ by a step or two of 255. `BlenderFilmic` is missing: it is a table of measured values, and none is shipped.
- `TonyMcMapface` does not leave black quite black. Over another camera, what is black and partly transparent, as a painted shadow, gets up to one step of 255 lighter, and so
  does what is dark below a transparent camera with `Bloom`.
- The table of `TonyMcMapface`, about 440 KB inside `TinyEcs.Bevy.Render.dll`, is under the MIT licence, whose notice your game ships along: it is `tony_mc_mapface.LICENSE-MIT.txt` in the package.

### Colour grading

`ColorGrading`, on a camera, changes the colours of the finished picture before the tone curve: all of it by `Global`, and by themselves what is dark, bright and between. It brings `Hdr`:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new ColorGrading
    {
        Global = new() { Exposure = 0.5f, Temperature = 0.02f, PostSaturation = 0.9f },   // half a stop brighter, a little warmer and paler
        Shadows = new() { Lift = 0.01f },
        Highlights = new() { Gain = 0.9f, Contrast = 0.95f },
    })
    .Insert(DebandDither.Enabled);
```

- `DebandDither` spreads what is between two steps of the 8 bits of a screen over neighbouring pixels, so that a dark sky shows no bands. In Bevy each 3D camera has it; here you ask for it, as it needs `Hdr`.
- `Tonemapping.None` given to a camera turns both off, as in Bevy 0.20: a `Camera2d` has no curve by itself, and grades. To have no curve in a `Camera3d` that grades, give it `Tonemapping.Linear`.
- Bevy grades cameras without `Hdr` too, in the shader of each material. Here `Hdr` is needed, and stays when you remove the component.
- `Lift` also makes the edge of a transparent picture lighter, as the colour is not divided by its alpha first.

### Auto exposure

`AutoExposure`, on a camera, makes the picture brighter or darker by itself, bit by bit, as an eye gets used to a dark cellar. It brings `Hdr`, goes by the `Time` of the game, and adds to the exposure of the grading:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new AutoExposure
    {
        Range = new(-6, 4),                        // what is told apart, as powers of 2: 1 is 0, and 0.25 is -2
        SpeedDarken = 2,                           // stops a second towards the dark
        CompensationCurve = curves.Value.Add(AutoExposureCompensationCurve.FromPoints(new(-6, -3), new(0, 0))),
    });
```

- By itself it makes the mean light of the picture 1 before the tone curve, whatever it was, as in Bevy. The curve, an asset in `Assets<AutoExposureCompensationCurve>`, says by how many stops to leave it brighter or darker, for each mean light as a power of 2. Here a
  dark place stays 3 stops darker, so that it looks dark.
- `Filter` leaves out the darkest and the brightest tenth of the pixels, and `MeteringMask`, an image that is stretched over the picture, says by its red how much each place counts.
- A lamp or a sun in the picture can be 1000 times as bright as the rest: then lower the end of `Range`.
- It needs compute shaders that write buffers. Without them it is left out, and that is reported once.
- The curve has straight lines only; Bevy takes any of its curves.

### Bloom

What is very bright glows, as in a lens or an eye. `Bloom`, on a camera, brings `Hdr`:

```csharp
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
```

In 2D, with a tone curve, which a `Camera2d` does not have by itself:

```csharp
commands.Spawn().Insert(new Camera2d()).Insert(Bloom.OldSchool).Insert(Tonemapping.TonyMcMapface);
commands.Spawn().Insert(Sprite.FromColor(Color.Srgb(4, 2, 1), new Vector2(8, 8)));   // above 1: brighter than white
```

- To make one thing glow more, make it brighter, not the bloom stronger. `Intensity` is for the whole picture.
- However bright it is, a thing glows at most about three times as much as one of 20: that is Bevy's filter against flicker. A larger lamp glows more.
- `Bloom.Natural`, the default, moves light and makes none: also what is not bright gets a little softer. `OldSchool` adds a glow to what is bright and leaves the rest alone, `Anamorphic` stretches it to
  the sides, and `ScreenBlur` blurs everything.
- `Hdr` stays when you remove the `Bloom`: remove both.

### Faults of a lens

`ChromaticAberration` pulls the colours apart towards the edges of the picture, `LensDistortion` bends it, and `Vignette` darkens its corners. All are for any camera, bring `Hdr`, and cost no pass of their own:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new ChromaticAberration { Intensity = 0.05f })
    .Insert(new LensDistortion { Intensity = 0.3f, Scale = 1.1f })
    .Insert(new Vignette { Radius = 0.9f, Color = Color.Srgb(0.2f, 0, 0) });
```

- For a hit, let `Intensity` of any fall to 0 within a moment: with 0 nothing is computed.
- `ColorLut` is an image of one row with other colours for the `ChromaticAberration`. `MaxSamples`, 8, is what a pixel costs at most; where colours are farther apart than that many pixels, they show steps.
- `EdgeCompensation` of a `Vignette`, 1, makes it as wide as the picture. With 0 it is round.
- A `LensDistortion` above 0 lets straight lines bulge outwards, and stretches the pixels of the border into the corners: a `Scale` above 1 cuts them off. Below 0 lines bend inwards. `Multiplier` is how
  much of it there is across and down, and `EdgeCurvature` how much more far from the `Center`. Only the picture is bent: [picking](#picking) and the UI over it go on as if it were straight.
- All come after the [bloom](#bloom) and before the tone curve, also with `Tonemapping.None`. A camera over others keeps what is transparent as it was: only its own picture gets dark.

### FXAA

`Fxaa`, on a camera, smooths edges by a filter over the finished picture. It needs less memory than `Msaa`, and also finds edges within textures, of shadows and of bright
light with `Hdr`, but blurs fine detail a little.

```csharp
commands.Spawn().Insert(new Camera3d()).Insert(new Fxaa()).Insert(Msaa.Off);
```

Use one or the other: `Fxaa` does not turn `Msaa` off, and together you pay for both and see little more. `EdgeThreshold` and `EdgeThresholdMin` say how small a difference is an edge: `Low` is the
sharpest picture, `Extreme` the smoothest. The UI is painted later and stays sharp.

### SMAA, and a sharper picture

`Smaa`, on a camera, smooths the edges of the finished picture by their shape: it follows each edge to its ends and draws the line that was meant. It is sharper than `Fxaa`, takes three passes where that
takes one, and two more textures of 8 bits in the size of the picture. `ContrastAdaptiveSharpening` makes a picture sharper, such as one that `Fxaa` or [TAA](#taa) made soft:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(Msaa.Off)
    .Insert(new Smaa { Preset = SmaaPreset.High })
    .Insert(new ContrastAdaptiveSharpening { SharpeningStrength = 0.4f });
```

- `Low` and `Medium` follow an edge for 8 and 16 pixels each way and know no diagonals. `High`, the default, goes 32 pixels, smooths diagonals, and leaves corners alone. `Ultra` also takes weak edges, and goes 64.
- A camera with `Fxaa` too has only the `Smaa`. Neither needs `Hdr`, and both also find the edge of a picture that is transparent.
- `SharpeningStrength` goes from 0 to 1. It comes after what smooths. With `Denoise` grain is not made stronger.
- What Bevy looks up in two images is computed here, for the pixels at edges.

### TAA

`TemporalAntiAliasing`, on a `Camera3d`, moves the picture by a part of a pixel in each frame, and mixes it with those before it. It smooths edges, and also what is fine and would flicker, such as small
highlights and far away tiles.

```csharp
commands.Spawn().Insert(new Camera3d()).Insert(Msaa.Off).Insert(new TemporalAntiAliasing());
```

- **It needs `Msaa.Off`.** With several samples it is left out, and that is reported once. The same holds for [ambient occlusion](#ambient-occlusion).
- When the camera jumps, as at a cut, set `Reset`: the pictures before that are forgotten. It is false again afterwards. After a resize, a change of `Hdr`, a dropped frame, or a frame in which the camera was off,
  it starts anew by itself.
- The textures of a `StandardMaterial` are read a little sharper, as mixing makes them softer.
- What blends, as glass and fire, may leave a trail.
- Each new picture counts for at least 1/16. In Bevy that goes down to 0.015, and in fewer frames. What a shadow or a light leaves behind fades within about a second, at 60 frames a second, sooner than in Bevy;
  for that, what rests may flicker a little. A few pixels of a busy picture can keep an old colour.
- A camera over another one, as for a weapon in the hand, flickers a little at its edges against what is below. Use `Msaa` or `Fxaa` for that camera.

### Ambient occlusion

`ScreenSpaceAmbientOcclusion`, on a `Camera3d`, dims ambient light and that of a sky where things are close to each other: in corners, and under what stands on the ground. Lamps and suns are not dimmed.

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(Msaa.Off)                                  // with several samples it is left out
    .Insert(new ScreenSpaceAmbientOcclusion());
```

- `QualityLevel` says how many places are looked at: `Low`, `Medium`, `High` (the default), `Ultra` or `Custom(slices, samples)`. With [TAA](#taa) beside it the noise is evened out over time.
- `Radius` is how far away something may be to dim a place, 0.73 metres. `ConstantObjectThickness` is how thick things are taken to be, 0.25 metres: only their fronts are known.
- It knows only what is on the screen, so it changes near the edges of the picture.
- There is none on what blends.
- A thing far in front of a wall has a faint dark rim, as in Bevy: a direction that is covered in part counts as covered. At its darkest it takes about 11% of the ambient light of a light grey wall with
  `High`, and 16% with `Low`; more of a dark one. More samples make it fainter, as `Custom(9, 16)`, and take longer.
- It needs a GPU with compute shaders. Without them it is left out, and that is reported once.

### Reflections

`ScreenSpaceReflections`, on a `Camera3d`, lets smooth things mirror what else is in the picture, such as a wet street or a polished floor. It brings `Hdr`:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(Msaa.Off)                                  // with several samples it is left out
    .Insert(new ScreenSpaceReflections());
commands.Spawn()
    .Insert(new Mesh3d { Mesh = meshes.Value.Add(Mesh.Plane3d(20, 20)) })
    .Insert(new MeshMaterial3d<StandardMaterial> { Material = materials.Value.Add(new() { Metallic = 1, PerceptualRoughness = 0.15f }) });
```

- **It mirrors only what the camera sees.** What is behind something, or beyond the edge, is not there: such a place shows its environment map, or nothing without one. `EdgeFadeout` lets it fade towards the edge.
- By default only a `PerceptualRoughness` from 0.08 to 0.6 gets it. `MinPerceptualRoughness` and `MaxPerceptualRoughness` are the two ends, each with where it begins to fade; where both of its numbers are the same it ends at once. For a perfect mirror give `MinPerceptualRoughness = default`.
- `LinearSteps`, 10, is at how many places a ray is compared with the picture: more find what is thin. `Thickness` is how thick things are taken to be, in metres.
- What is mirrored is the picture of the last frame, moved to where it is now, and without what is made after the main pass: volumetric fog, blur and bloom. In the first frame there is none.
- Bevy has it only with its deferred renderer, which TinyEcs lacks. What is opaque or has holes mirrors here, also with a material of yours that is lit; what blends does not. A clearcoat mirrors only its environment map.
- Rough things get a blur by their roughness alone, however far away what they mirror is. In Bevy each pixel asks a few rays, which needs TAA to be smooth.
- Each camera with it keeps two more pictures in its size, at 8 bytes a pixel, one with its smaller levels.

### What is transparent in order

What blends is drawn mesh by mesh, from the farthest to the nearest. Where two of them go through each other, or a mesh has several layers, that is wrong somewhere. `OrderIndependentTransparencySettings`, on a
`Camera3d`, puts it in order pixel by pixel:

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(Msaa.Off)                                  // with several samples it is left out
    .Insert(new OrderIndependentTransparencySettings());
```

- `SortedFragmentMaxCount`, 8, is how many layers of a pixel are in order, the nearest ones, and 32 at most. Those behind them hide as much as they should, and have their mean colour.
- `FragmentsPerPixelAverage`, 4, is for how many layers there is room, on average over the picture. Each takes 16 bytes: 133 MB in 1920x1080 for each such camera, where Bevy takes 12. What finds no room is drawn as without it.
- `AlphaThreshold`, 0, leaves out what has less alpha.
- It is for what is lit: `StandardMaterial`, and a [material of your own](#a-3d-material-of-your-own) with these lines last in its fragment shader, for a colour multiplied by its alpha: `#ifdef ORDER_INDEPENDENT_TRANSPARENCY`,
  `color = tinyecs_keep_fragment(in.position, color);`, `#endif`. Sprites, gizmos, a `ForwardDecal` and other materials are drawn as always, below all that is kept.
- **It is dear where much blends**: four panes over a picture of 5120x2880 took 13 ms more on Vulkan, and 15 ms on DirectX 12, on an RTX 4080. Also what is hidden behind something solid is kept until the end, and takes room.
- It needs a GPU whose fragment shaders write buffers. Without that it is left out, and that is reported once.

### Motion blur

`MotionBlur`, on a `Camera3d`, smears what moves across the picture, as a film does: things that move, and all of it when the camera turns.

```csharp
commands.Spawn().Insert(new Camera3d()).Insert(new MotionBlur { ShutterAngle = 0.5f, Samples = 4 });
```

- `ShutterAngle` is for how much of the time between two pictures the shutter is open: 0.5, as in a film. With 1 a thing is smeared over all of its way.
- `Samples` is 1, as in Bevy. More make a long smear smoother, and more than 64 count as 64.
- A fast thing in front of a background at rest keeps sharp edges, as in Bevy.
- A mesh that its own vertex shader moves, as grass in the wind, has only the motion of its `Transform`, unless the shader [says more](#a-3d-material-of-your-own).
- A camera that jumps gives one blurred frame.

### Depth of field

`DepthOfField`, on a `Camera3d` with a perspective, blurs what is nearer or farther away than `FocalDistance`, as a lens does.

```csharp
commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new DepthOfField { FocalDistance = 2, ApertureFStops = 1 / 8f });   // sharp 2 metres away
```

- **Do you see no blur?** The defaults are those of Bevy, and of a real lens: `ApertureFStops` is 1, and at 10 metres nearly all is sharp. A smaller number blurs more, and so does a narrower field of view.
- To keep something sharp, set `FocalDistance` in each frame to how far in front of the camera it is: along the view, not in a straight line to it, which is farther for what is at the side.
- `Mode` is `Gaussian`, a soft blur, or `Bokeh`, which makes a hexagon of each bright dot, as the blades of a lens do. The hexagon has the weights of Bevy, in which one of its three parts is twice as bright as the other two: a
  bright dot looks like a little cube.
- `MaxCircleOfConfusionDiameter` is the widest blur, 64 pixels. A wider one takes longer, and more than 256 counts as 256.
- `MaxDepth` keeps a sky from being blurred as much as it would be: what is farther away is blurred as if it were there.
- What is sharp in front of something blurred bleeds a little into it, as in Bevy.
- Something blurred in front of what is sharp does not spread over it: the border between them stays sharp, as in Bevy, since each pixel is blurred by its own distance.
- The blur comes before the [bloom](#bloom), after it in Bevy: a lens blurs light before it glares.

### The prepass

The last five effects, and [`OcclusionCulling`](#what-is-hidden), work with each other, with `Hdr`, `Bloom` and `Fxaa`, and on several cameras. What they need is drawn first: the depth, the normal and the motion of each pixel.

- The meshes of such a camera are drawn twice. That counts where there are very many small triangles. In return, what is hidden is not lit, so with many pixels and lights the frame can get faster: see
  [How fast](#the-render-app).
- **What blends is not in it**, as in Bevy: both blurs treat smoke and fire as what is behind them. Nor is what has a [`SpecularTransmission`](#glass-and-leaves). What an `IDrawer` of yours draws is not in it either, but the blurs and TAA know its depth.
- In 1920x1080 the prepass takes 17 MB, and four times that with 4 samples. Ambient occlusion takes 28 MB, TAA 33 MB for each camera, and a second picture for TAA and the blurs 8 MB, or 17 MB with `Hdr`. `Bokeh` takes as much again
  for a third. All but the 33 MB are shared by cameras of one size.
- Materials of your own need [a line more](#a-3d-material-of-your-own) when they have holes.
- A value of 0 or less, or one that is not finite, turns ambient occlusion, motion blur or depth of field off, and is not reported; only `MaxDepth` may be infinite. Nor is it reported that `DepthOfField` does nothing with an orthographic camera.

### Several cameras

Cameras of one target draw from the lowest `Order` to the highest, each over the ones before
it: Z counts only within a camera. A `Viewport` is the part of the target a camera draws to,
here a map in the top right corner:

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
  resource, dark grey), `None` (what lower orders drew stays) or `Custom`, which may be
  translucent. So a second camera over the whole window hides the first unless it has `None`.
- The window starts each frame as the `ClearColor` resource, and so does an image in each frame
  something draws into it. That is what shows where no camera draws.
- `IsActive = false` turns a camera off.

A camera can draw into [another window](#several-windows), or into an image. Give one with an image a lower `Order` than the
camera that shows the image:

```csharp
var screen = images.Value.Add(Image.NewRenderTarget(320, 180));
commands.Spawn()
    .Insert(new Camera2d())
    .Insert(new Camera { Order = -1, Target = new RenderTarget { Image = screen } })
    .Insert(RenderLayers.Layer(1));                        // draws what is on layer 1
commands.Spawn().Insert(new Sprite { Image = screen });    // on layer 0, for the camera of the window
```

A camera that sees the image it draws to gets the picture from before it drew. One pixel of
an image is one logical pixel, whatever the scale of the window. `RenderApp.ReadImage(screen)`
gives the pixels, and waits for the GPU: it is for tests. A [screenshot](#screenshots) does not wait.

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

In 3D there is a whole line of the world under the cursor, which `ViewportToWorld` gives. Here is where it meets the floor:

```csharp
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
```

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

For a `Mesh3d`, `ViewVisibility` only says what is seen and does not settle it: what is drawn is found anew from `InheritedVisibility`, the layers and the box. Setting it to false hides nothing: use
`Visibility` or `RenderLayers`.

**Culling.** `Bounds2d` is the rectangle the entity fills, in its own space. Outside of
every camera's view the entity is not seen; rotation and scale are counted. Without a
`Bounds2d`, or with `NoFrustumCulling`, it is never culled. For 3D cameras it is the `Aabb`, a box, which a `Mesh3d` gets by itself.
Nor is a `Mesh3d` seen by a camera that is not as far away as its [`VisibilityRange`](#coarser-from-afar) says.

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

## Gizmos

Lines to see what a game does: take `Gizmos` in any system, and what you draw is there for this frame, in 2D and in 3D cameras.

```csharp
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
```

| Call | Draws |
|---|---|
| `Line`, `Line2d` | A line. |
| `Rect`, `Rect2d`, `Circle`, `Circle2d` | A rectangle or a circle around a point, in the plane of X and Y before its rotation. |
| `Arc2d`, `Arc3d` | A part of a circle: from the top, or from X around Y, counter-clockwise for an angle above 0. |
| `Sphere` | Three circles. |
| `Cube` | The unit cube with a `Transform`, or the matrix of a `GlobalTransform`. |
| `Grid`, `Grid2d` | The lines between cells; with `outerEdges: true` those around them too. |
| `Arrow`, `Arrow2d` | A line with a tip. |
| `Axes`, `Axes2d` | The axes of a transform: X red, Y green, Z blue. |

What ends in `2d` takes a `Vector2` and lies at a Z of 0. How the lines look is a setting of their group, in the resource `GizmoConfigStore`. `Gizmos` has one, and a struct of yours names another:

```csharp
struct PhysicsGizmos;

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
```

- **All off:** `store.Value.Enabled = false`.
- **`DepthBias`** goes from -1 to 1. At 0 what is in front of a line hides it, at -1 nothing does; a little below 0, as -0.01, shows a line that lies on a surface whole. 2D cameras always draw the lines over everything.
- **Boxes.** `AabbGizmoConfigGroup` shows what an entity is culled by, if some camera sees it: its `Aabb` in 3D cameras, its `Bounds2d` in 2D ones. `DefaultColor` gives all of them one colour.
- **Which cameras.** Every one that has a layer of the group, 2D and 3D: with one of each, give the group a layer that only one of them has.
- **Several systems** draw at the same time, without waiting for each other. The lines come in the order in which the systems were added, the last on top. A system that takes `ResMut<GizmoConfigStore>` runs
  alone among them. Do not share one `Gizmos` between threads of your own.
- **Effects.** The lines are the last thing in the pass of a camera, as in Bevy. Bloom, TAA, motion blur, depth of field, the tone curve and FXAA come after them, and change them as anything else: a colour
  is not exactly the one you gave when the camera has `Hdr`. They write no depth, so to an effect that reads it they are as far as what is behind them. The UI is drawn over them.
- **For this frame** means until it is drawn. What is drawn in a [schedule](#schedules) of yours, as a fixed step, is there only in frames in which it ran, and what is drawn in `RenderStages.Extract` or later comes in the next frame.
- A line with an end that is infinite or not a number is left out. One that begins behind the camera is cut where the view begins.
- Not there yet, unlike in Bevy: dashed lines, joints between lines, colours that change along a line, a width in metres, gizmos that stay, `ShowAabbGizmo` for a single entity, and those of lights, and the shapes that are not in the table.

## The UI

`UiRenderPlugin` paints everything of [the UI](ui.md) over the cameras, and feeds it the size
of the window, the mouse and the wheel. It adds `UiPlugin` when you have not, with a text
measurer that fits the fonts.

```csharp
app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf") });
app.GetResource<UiFontRegistry>().Register(1, Font.FromFile("Content/fonts/Roboto-Regular.ttf"));
app.GetResource<UiZoom>().Value = 1.5f;   // everything half as large again, and sharp
```

- `DefaultFont` is id 0, what a `TextFont` has unless set. Text with a number no font has is
  not drawn, takes no space, and is reported once.
- A line is as high as the size of its text. `Font.FromFile(path, lineGap: 2)` puts space between lines, and
  `font.Heavier()` is the font with thicker strokes, for a family without a bold one.
- The UI follows the scale of the display by itself. Zoom it with `UiZoom`.
- `Target` paints it into [another window](#several-windows), or into an image, which then also gives the layout its
  size. It is painted after the last camera that draws to the image, or before all cameras when none does,
  so a camera of a higher `Order` shows it in the same frame. The other way round, an image that the UI
  shows is that of the last frame when its camera draws after the UI is painted.
- For your own hit tests: the mouse times `UiLayoutContext.MouseToLayout` is a point of the layout.

To set up `UiPlugin` yourself, add it first: one added later is skipped. Give it the measurer that knows
the fonts. Without one it guesses the widths, so text does not fit and carets are off;
that is reported at startup.

```csharp
var fonts = new UiFontRegistry();
app.AddPlugin(new UiPlugin { TextMeasurer = new FontTextMeasurer(fonts) });
app.AddResource(fonts);   // after UiPlugin, in place of the empty one it adds
app.AddPlugin(new UiRenderPlugin { DefaultFont = Font.FromFile("Content/fonts/Roboto-Regular.ttf") });
```

### Images

`UiImage.ImageData` takes a `Handle<Image>`, stretched over the element, or a `UiImageDraw`:

```csharp
commands.Spawn()
    .Insert(new Node { Width = Val.Px(64), Height = Val.Px(64) })
    .Insert(new UiImage { ImageData = pepe })
    .Insert(BorderRadius.All(32));
commands.Spawn()
    .Insert(new Node { Width = Val.Px(200), Height = Val.Px(100) })
    .Insert(new UiImage { ImageData = new UiImageDraw { Image = pepe, Fit = new ImageFit { Size = BackgroundSize.Contain }, Repeat = true, Opacity = 0.5f } });
```

The image of a render target works too: that is how the world shows in a window of the UI.
Pages of markup load their images from files, next to the page, unless you set
`MarkupHooks.Image`. More on both is in [ui.md](ui.md#painted-by-uirenderplugin). `ImageFit` is in
the namespace `TinyEcs.Bevy.UI.Markup`.

### A camera in a node

`ViewportNode` shows what a camera draws, for example a model in a window of the game. The camera needs an image as its
target, of any size: it gets that of the node.

```csharp
var image = images.Value.Add(Image.NewRenderTarget(1, 1));
var camera = commands.Spawn()
    .Insert(new Camera3d())
    .Insert(new Camera { Target = new() { Image = image }, Order = -1 })
    .Insert(Transform.FromXYZ(0, 0, 5));

commands.Spawn()
    .Insert(new Node { Width = Val.Percent(50), Height = Val.Percent(50) })
    .Insert(new ViewportNode { Camera = camera.Id });
```

Give the camera a `RenderLayers` of its own when it is not to show what the others do. After the node changed its size, the camera is
one frame behind.

With [picking](#picking) the pointer reaches what the camera shows, meshes, sprites and texts, and hears of the node first: add `UiContainsByBounds` or a `BackgroundColor` to the
node, or the pointer goes through it. All cameras that draw to the image count, as in a window. The `Position` and `Delta` of an event stay those in the window;
`Hit` says where it is in the world. Bevy has a pointer of its own for that, with places in the image.

- The [UI of such a camera](ui.md#uitargetcamera) gets the events of picking, `PointerClick` and the others, but not `UiClick`, `Interaction` or the wheel: a `Button` does not work there.
- A `ViewportNode` that is shown in another one does not pass the pointer on.

### A material for a node

`MaterialNode<T>` paints a node with a shader of your own, over its background and under its children. The material is a
struct with `IUiMaterial<T>`, and `UiMaterialPlugin<T>` makes it usable. Here is what a cooldown over an icon can be:

```csharp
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

struct CooldownMaterial : IUiMaterial<CooldownMaterial>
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
```

`Bind`, and how to change a material, are as for [meshes](#a-material-of-your-own). `#import tinyecs::ui_material` gives the shader:

- `UiVertexOutput`: `uv`, `size` in pixels, `border_radius_x` and `border_radius_y` in pixels (top left, top right, bottom
  right, bottom left; both the same here), and `border_widths` (left, right, top, bottom) as parts of the size.
- `ui_color(color)`: what `fragment` returns. It takes a linear colour that is not premultiplied, as Bevy's shaders return, and gives what the
  UI blends, which is sRGB. Without it colours are too dark and transparency is off.
- `ui_shape(in)`: how much of the pixel is inside the rounded corners, and inside the boxes around it that a [`UiTransform`](ui.md#uitransform) turns. A material fills the whole box unless its shader
  asks, as in Bevy.
- `ui_material_vertex(corner, node)`: for a `VertexShader` of your own, which gets the two as `vertex_index` and `instance_index`.

Nodes next to each other in the painting order with the same material are one draw. A node has one `UiCustom` or one material,
the one that was inserted last. Unlike in Bevy the material is `@group(2)`, not 1, and there are no `globals` with the
time: put it into the material.

### Your own drawing

An element whose `UiCustom.Data` is an `IUiPainter` is painted by it, over its background and
under its children. It gets a `RenderDevice`, to make buffers, bind groups and pipelines with, and a
`PassEncoder` that draws: a pass whose clip space is the box of the element. Leave it open, and begin
no other.
Set your own pipeline first: none is set. It needs one `Rgba8Unorm` target, one sample and no depth;
colours are sRGB, premultiplied. `UiPaintTests.cs` in the test project has examples.

Do not write to a buffer or texture after a command of the same frame that uses it, in a painter or in an `IDrawer`:
with wgpu all writes come before all commands of the frame, so the last one counts for every draw. A painter that is the `Data`
of two elements and writes its buffer in each `Paint` does that, and both elements show what it wrote for the second. Give each element a
painter with a buffer of its own.

### Fonts

- A `Font` is a TTF or OTF file. Load only files you trust: the glyphs inside are read without a check,
  so a malicious one can end the process.
- An [`AssetServer`](bevy.md#loading-files--assetserver) loads one in the background: `fonts.Register(1, server.Load<Font>("Roboto-Regular.ttf"))`, where `fonts` is the `UiFontRegistry`. Text with that
  number takes no space until the font is there.
- A size is the height from the font's ascender to its descender, not the em, so the same
  number gives smaller letters than in a browser.
- A character the font lacks shows as the font's missing glyph, mostly a box. An emoji is one.
- Text wraps at spaces, and breaks at `\n` and `\r\n`. A word wider than the box breaks
  between letters.
- **Other scripts.** This goes for `Text2d` too. A `Font` shows the letters it has and a box for others: there is no other font that it falls back to.

  | Script | |
  |---|---|
  | Latin, Greek, Cyrillic | Right, with the kerning of the font; without ligatures. Letters and accents as one character, as `é`, not as two. |
  | Chinese, Japanese | Right. Lines also break between letters, and no line begins with a `。` or ends with a `「` (UAX 14). From the top down is not there. |
  | Korean | Right, in whole syllables. Lines break at spaces. |
  | Hebrew | Right without vowel points: letters, numbers and brackets stand in their order (UAX 9), also among Latin words. Points are not put in their places. |
  | Thai and others without spaces | Lines break where you put a zero width space, `\u200B`. Marks are not put in their places. |
  | Arabic, Persian, Indic scripts | Not right: they need shaping, by which a letter takes another form beside others. Arabic stands in its order, but its letters are not joined. |

  Text begins at the left unless you align it: give Hebrew `TextJustify.Right`. An editable field shows letters in the order they are typed in, from left to right, whatever they are.

## Picking

Events for what is under the mouse, or a finger: a mesh, a sprite or a node of the UI hears when the pointer comes over it, leaves it, clicks and drags it. Two plugins find it, each by itself if the other is not
needed:

```csharp
app.AddPlugin(new SpritePickingPlugin());   // Sprite, Text2d, Mesh2d and TilemapChunk, after RenderPlugin or WgpuPlugin
app.AddPlugin(new MeshPickingPlugin());     // Mesh3d, after PbrPlugin; in TinyEcs.Bevy.Pbr
```

Then observe an entity. An event goes up to the parents, so a model hears of a click on any part of it:

```csharp
gltf.Load("Content/car.glb").Spawn(commands)
    .Observe<On<PointerClick>>(click =>
    {
        if (click.Event.Button == PointerButton.Primary && click.Event.Hit.Position is { } point)
            Console.WriteLine($"{click.EntityId} was hit at {point}, {click.Event.Hit.Depth} away");
    });
```

`EntityId` is the part that was hit. `click.Propagate(false)` keeps an event from the parents. With `app.AddObserver<On<PointerClick>>(...)` you hear of all entities, once for each event, and can ask for
system parameters.

| Event | When |
|---|---|
| `PointerOver`, `PointerOut` | The pointer came over an entity, or is not over it any more: also when the entity moves, or another one gets in front |
| `PointerEnter`, `PointerLeave` | The same for an entity with all that is below it: not when the pointer goes from one part of a model to another. They do not go up: each entity hears its own |
| `PointerMove` | The pointer moved, and is over it |
| `PointerPress`, `PointerRelease` | A button went down or up over it. `Count` is 2 for a double click |
| `PointerClick` | It went down and up over the same entity, also after a drag: then `WasDragged` |
| `PointerDragStart`, `PointerDrag`, `PointerDragEnd` | The pointer moved with a button down, wherever it is now. They go to what was pressed |
| `PointerDragEnter`, `PointerDragOver`, `PointerDragLeave`, `PointerDragDrop` | Something is dragged over an entity, or dropped on it. They go to that, and name what is dragged |
| `PointerCancel` | A button was lost, as when the window loses the focus, or the camera of a `ViewportNode` or a `UiTargetCamera` that showed what was pressed is gone: there will be no click and no drop |

Each has the `Pointer`, the `Position` in the window, in logical pixels, Y down, and the `Hit`: the camera, the point and the normal in the world, and how far away it is. Those of a drag have the hit of the press.
So this moves a sprite with the mouse, where a unit is a pixel:

```csharp
app.AddObserver<On<PointerDrag>, Query<Data<Transform>, With<Sprite>>>((drag, sprites) =>
{
    if (sprites.TryGet(drag.EntityId, out var row))
    {
        var (_, transform) = row;
        transform.Ref.Translation += new Vector3(drag.Event.Delta.X, -drag.Event.Delta.Y, 0);
    }
});
```

Without events, `Res<HoverMap>` says what the mouse is over, the one in front first, and `Of(pointer)` the same for a finger.

**Fingers.** With [touch](#touch) each finger is a pointer of its own, `PointerId.Touch(id)`, beside `PointerId.Mouse`, and sends the same events with `PointerButton.Primary`. So the code above moves
two sprites with two fingers. In the frame in which a finger is put down it comes over what is there and presses it; when it is lifted it clicks, and leaves in the frame after. One that is canceled
sends `PointerCancel` and clicks nothing. A finger that is not down is over nothing: do not build on `PointerOver` alone. `Count` goes by the entity, for all fingers together, as each tap of a double
tap may have another id.

- **When.** In a stage of its own, after `Stage.PostUpdate` and the layout of the UI: what is hit is where it is drawn in this frame, also when it moves and the mouse rests. Observers run at its end,
  and what they move is drawn in the next frame. An entity that is gone hears nothing; what it was dragged over gets its `PointerDragLeave`.
- **Meshes** are hit by their triangles, from the sides that the `CullMode` of their material shows, and characters as their joints and faces bend them. What an alpha mask cuts out is hit too.
  `Mesh2d` is hit from both sides.
- **Sprites** are hit where the alpha of their image is above 0.1. `SpritePickingSettings.PickingMode` sets another cutoff, or takes the whole rectangle.
  At the same Z the later one counts as in front, and a sprite before a `Mesh2d`. What is opaque or a mask is drawn behind what blends there, so give them different Z.
- **Texts** are hit in the box of their lines, also between the letters, and with their spans as one: the `Text2d` hears. Where `TextBounds` are empty they are not. Bevy does not pick a `Text2d`. At the same Z a text counts as in front of a sprite, and a sprite as in front of a tile map. Give a label `Pickable.Ignore` if a click is
  to go through it to what it names, or make it a child of that, to which the click goes up.
- **Tile maps** are hit where they have a tile, by its alpha as a sprite; an `Opaque` one all over, but for what has no alpha. `TilemapChunk.TryGetTilePos` [says which](#tile-maps) for the `Position` of the hit.
- **The UI** needs `UiRenderPlugin` alone, and is hit in windows and through a [`ViewportNode`](#a-camera-in-a-node), not where an image is shown otherwise. It is in front of the world: nothing under a node with a
  `BackgroundColor`, a `Text`, a `UiCustom` or `UiContainsByBounds` is hit. Any other lets the pointer through, also one with nothing but a `UiImage` or a border: give it `UiContainsByBounds`. So does one with `UiPointerEventsNone`. Its own events, such as `UiClick`, stay as they are.
- **Cameras** count by their `Order`, viewport and `RenderLayers`. One that clears its viewport with an opaque colour hides what cameras before it drew there, so a `Camera2d` over a 3D world needs
  `ClearColorConfig.None`, as it does to show it. One that draws into an image is looked through only where a [`ViewportNode`](#a-camera-in-a-node) shows it.

### What can be picked

Everything, and what is hit hides what is behind it. A `Pickable` on the entity itself, not on its parents, changes that:

```csharp
commands.Entity(glass).Insert(new Pickable { ShouldBlockLower = false });   // hears, and so does what is behind it
commands.Entity(wall).Insert(new Pickable { IsHoverable = false });         // hides what is behind it, and hears nothing
commands.Entity(smoke).Insert(Pickable.Ignore);                             // as if it were not there
```

With `RequireMarkers` in `MeshPickingSettings` or `SpritePickingSettings`, only entities with a `Pickable` can be hit, and only through cameras with a `MeshPickingCamera` or `SpritePickingCamera`.
`PickingSettings.IsEnabled` turns all of it off, as while a cut scene plays. Its `DragThreshold` is how many pixels the pointer has to move before a drag starts: 0 by default, so any movement starts one.

Something else to hit: a system in `PickingPlugin.PickingStage`, `.InSet(PickingSystems.Backend)`, that calls `Add` of `ResMut<PointerHits>` for
each of `Res<PointerLocations>`: the mouse and the fingers, with position and window. It has to find out by itself which cameras show its things there.

### Casting a ray

`MeshRayCast` is a system parameter, and needs `PbrPlugin` but no picking. It finds every `Mesh3d` on a ray, the nearest first:

```csharp
app.AddSystem((MeshRayCast rays, Query<View<GlobalTransform>, With<Turret>> turrets, Query<Empty, With<Turret>> own) =>
{
    foreach (var (_, turret) in turrets)
    {
        var ray = new Ray3d { Origin = turret.Ref.Translation, Direction = -Vector3.UnitZ };
        foreach (var (entity, hit) in rays.CastRay(ray, new MeshRayCastSettings { Visibility = RayCastVisibility.Any, Filter = other => !own.Contains(other) }))
            Console.WriteLine($"{entity} is {hit.Distance} away, at {hit.Point}");
    }
})
.InStage(Stage.Update).Build();
```

- By default you get the nearest hit alone, of what some camera sees. `Visibility` widens that. `EarlyExitTest` says whether the ray ends at an entity: `_ => false` gives all.
- A hit also has the normal, the texture coordinates, and which triangle it is and where in it.
- Entities are where they were last drawn: in `Stage.Update` that is the last frame.
- For the ray of the cursor see [From the cursor to the world](#from-the-cursor-to-the-world).

What the stage costs each frame on one core of the machine under [How fast](#the-render-app), with .NET 10, the shortest frames of three runs:

| Under the pointer | Time |
|---|---|
| 100,000 cubes in view | 0.8 ms |
| 100,000 sprites | 1.9 ms |
| 100,000 `Mesh2d` | 1.0 to 1.9 ms |
| A mesh of 1,000,000 triangles | 0.13 ms, and 9 ms when it is first hit or was changed |
| A character of 51,000 vertices, bent by two joints each | 2.3 ms |

Boxes come first, then triangles, the nearest box first; only characters whose box the ray meets are bent. A mesh whose triangles are in no order costs more: 13 ms for 1,000,000 that were shuffled.
Frames without an event allocate nothing.

What differs from Bevy: it looks where things are in this frame, not in the last; cameras that clear hide what is behind them; characters are hit as they are bent;
pointers are no entities, and only the mouse and fingers are some. Not there: pointers of your own, turning off touch or the mouse alone, an event for the wheel, selecting with a rectangle, handles that move things, and `SimplifiedMesh`.

## The window

The types of a window are in `TinyEcs.Bevy.Windowing`, which knows no renderer and no window
library. `SdlWindowPlugin` opens the window as you add it, and throws when it cannot. The window
is an entity with a `Window` and a `PrimaryWindow`; write a field in place and the real window
follows at the start of the next frame:

```csharp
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
```

- Sizes are in logical pixels; `PhysicalSize` is that times `ScaleFactor`. The plugin
  keeps `LogicalSize`, `ScaleFactor`, `Position`, `Mode`, `Maximized`, `CursorGrabMode`, `Focused` and `Handle` as the
  real window has them, and puts back what the system refused.
- `WindowEvents` says what happened: `CloseRequested`, and `Resized` with the last new
  size. Both stay until you reset them. Closing is up to you: the plugin only tells.
- `PresentMode` is `AutoVsync` unless you set `AutoNoVsync`, on the plugin or in place. Where a display
  offers no mode without vertical sync, `AutoNoVsync` keeps it, and `--stress` of the sample then
  measures the display.
- Add the plugin on the thread that calls `App.Update`, and dispose `SdlWindow` on it
  after the last one, once the `RenderApp` is disposed.

| Field | Default | |
|---|---|---|
| `Title`, `LogicalSize`, `PresentMode`, `CursorVisible` | "App", 1280x720, with vertical sync, visible | |
| `Mode` | `Windowed` | `BorderlessFullscreen` fills the display that the window is on. Back in `Windowed` it has the size and place from before. |
| `Position` | where the system puts it | `WindowPosition.At(x, y)` is the top left corner, with the title bar, in physical pixels of the desktop; `Centered` the middle of the display. Read it with `Position.Corner`. Wayland tells and takes no position. |
| `Maximized` | false | Needs `Resizable`. |
| `Decorations`, `Resizable` | true | A title bar and a border; whether the user can change the size. |
| `ResizeConstraints` | none | `MinWidth`, `MinHeight`, `MaxWidth`, `MaxHeight` in logical pixels; 0 is no limit. |
| `Icon` | that of the system | `new WindowIcon(width, height, rgba)`. From an `Image` with 8 bits a colour: `new WindowIcon(image.Width, image.Height, image.Data!)`. |
| `CursorIcon` | `Default` | The names of Bevy, as `Pointer`, `Text`, `Crosshair` or `EwResize`. SDL has 20 pictures for the 34 names: the others show the nearest. |
| `CursorGrabMode` | `None` | `Confined` keeps the mouse in the window. `Locked` holds it still and hides it, to look around with. |

To open the window that way, rather than change it in the first frame, give the plugin a `Window`:

```csharp
app.AddPlugin(new SdlWindowPlugin
{
    Title = "Game",
    Window = new Window { Mode = WindowMode.BorderlessFullscreen, ResizeConstraints = new() { MinWidth = 640, MinHeight = 360 } },
});
```

- **A locked mouse** keeps its `MouseInput.Position`, and `PositionOffset` still says how far it moved, as the mouse counts, without the
  acceleration of the system. When you let go of it, the cursor is back where it was. A mouse that was not over the window is locked in its middle. Without the focus the
  mouse is free, and it is held again when the focus is back.
- **When the mouse leaves the window**, `MouseInput.IsInside` is false: nothing is under it any more, for the [picking](#picking) and for the UI. `Position` stays where it
  left. While a button is held that went down in the window, the mouse still belongs to it.
- **What differs from Bevy.** There is no exclusive full screen, which changes the resolution of the display, and no choice of the display: put the window there first. `CursorVisible`
  and `CursorGrabMode` are fields of `Window`, not of `CursorOptions`, and `CursorIcon` is one too, not a component. Without `ResizeConstraints` there is no least size, where Bevy has 180x120. Not there: a cursor from a
  picture, minimizing from code, transparent windows, and windows above all others.

### Several windows

An entity with a `Window` opens one at the start of the next frame, and despawning it, or removing its `Window`, closes it. A camera draws into it when its `Target` names that entity:

```csharp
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
```

- **`PrimaryWindow`** marks the main one, which `SdlWindowPlugin` opens. A camera, a UI or a `WindowHandle` that names no window means this one. `RenderTarget.Window` may name its entity too: that is the same.
- **Closing.** `WindowCloseRequested` comes for each window that the user asks to close, also the primary one. The plugin closes none by itself, where Bevy does. `WindowEvents` is about the primary window alone, but for `CloseRequested`,
  which the end of the whole program sets too, as when the user closes the last window that shows. A camera whose window is gone draws nothing.
- **Everything of the table above** is there for each window. The cursor is that of the window that it is over.
- **The mouse** is in one window at a time: `MouseInput.Window` is its entity, and `Position` is a place in it. From one window to another there is no `PositionOffset`.
  The [picking](#picking) sees the cameras of that window only. The keyboard belongs to the program while any of its windows has the focus: `Window.Focused` says which.
- **The UI** is in the primary window or that of `UiRenderPlugin.Target`, and in each window where a camera draws that a root names with [`UiTargetCamera`](ui.md#uitargetcamera). It hears the mouse only while it is in one of them, and the keys only while no other window of the program has the focus. A press in such another window blurs a text field. A UI in an image hears the mouse of the primary window, and the keys whichever window has the focus.
- **What it costs.** Each further window that shows is copied to and presented in a small frame of its own, after the one that draws everything. With vertical sync each waits for its display: give `AutoNoVsync` to all but one if they hold up each other.
- A window that cannot be opened is reported once and not tried again.

### Input, text and time

The plugin feeds these before `Stage.First`, so every stage of the frame sees them:

| | |
|---|---|
| `Res<KeyboardInput>` | `IsPressedOnce` in the frame a key goes down, `IsPressed` in the frames after, `IsReleased` in the one it goes up. Keys are places on a US keyboard. |
| `Res<MouseInput>` | The same for buttons, `Position` in logical pixels from the top left, `PositionOffset`, `IsInside`, `Wheel`. |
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

### Touch

Without a word from you, SDL moves the mouse with the first finger on a touch screen, and that is all a game hears. Ask for the fingers themselves:

```csharp
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Touch = true });
```

`Res<Touches>` then has all of them, and `MouseInput` is that of a mouse alone: no finger is both. A stick wherever the thumb is put down on the left half:

```csharp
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
```

| `Touches` | |
|---|---|
| `Iter`, `GetPressed` | The fingers that are down, in the order in which they were put down. |
| `IterJustPressed`, `IterJustReleased`, `IterJustCanceled` | What happened in this frame. A tap between two frames is in the first two, and not in `Iter`. |
| `JustPressed`, `JustReleased`, `JustCanceled` | The same for one finger. |
| `Release`, `ReleaseAll`, `Clear`, `ResetAll` | For a game that takes a finger for itself: later readers do not see it. |

A `Touch` has the `Id` of the finger, `Position`, `StartPosition`, `Delta` since the last frame, `Distance` since the start, `Force` and the entity of its `Window`. Positions are in logical pixels from
the top left. `EventReader<TouchInput>` has everything one by one.

Two fingers together send `PinchGesture`, `RotationGesture` and `PanGesture`, each what became of it since the last frame, so this zooms a map and moves it with the fingers:

```csharp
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
```

They are made from `Touches`, on every system; Bevy has those that macOS and iOS recognise, and a trackpad sends none here. The angle is in radians, above 0 for counterclockwise. There is no
`DoubleTapGesture`: `PointerClick.Count` of [picking](#picking) is 2 then.

- A pen is a mouse, as SDL has it, and no finger.
- **Canceled** means that nobody knows what became of the finger: the window lost the focus or closed, or the system took it for a gesture of its own. Give up what it began.
- `Force` goes from 0 to 1, and is null when the host does not know it. SDL always has a number; many screens say 1 whatever you do. Bevy tells apart two kinds of force.
- The `Id` may be that of another finger once it was lifted.
- [Picking](#picking) and the [UI](ui.md#fingers) work with fingers too.

### Gamepads

Ask the plugin for them. They are off otherwise, because starting them takes SDL about 0.1 seconds:

```csharp
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Gamepads = true });
```

Each pad is an entity with a `Gamepad` and a `GamepadSettings`. `GamepadConnectionEvent` tells when one is
plugged in, those that were there at the start included, and when one goes away. A game with one player
for each pad:

```csharp
struct Player { public ulong Pad; }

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
```

| `Gamepad` | |
|---|---|
| `Pressed`, `JustPressed`, `JustReleased` | Of a `GamepadButton`. `Pressed` is true from the first frame on, as in Bevy and unlike `KeyboardInput.IsPressed`. |
| `LeftStick`, `RightStick`, `DPad` | A `Vector2`; right and up are positive. A corner can be longer than 1. |
| `Get` | The value of a button, from 0 to 1, or of an axis, from -1 to 1. The triggers are `LeftTrigger2` and `RightTrigger2`. |
| `Name`, `Kind`, `VendorId`, `ProductId` | `Kind` is `Xbox`, `PlayStation`, `Nintendo` or `Unknown`. Buttons are places: `South` says A on an Xbox pad and B on a Nintendo one. |

- **Between two frames.** A button tapped in that time is `JustPressed` and `JustReleased` in one frame, and not `Pressed`. Of a stick only the last place counts.
- **Unplugged.** In the frame of the event the pad is still there, with everything released; in the next one the entity has no `Gamepad`. It keeps its
  `GamepadSettings` and whatever you gave it, and gets the `Gamepad` back when the same pad is plugged in again. Two pads of one model are told apart by their serial
  number; those without one take the entities in the order they come back. If you despawn the entity, the pad is gone for the game until it is plugged in again: when you
  clear a level, leave out what has a `GamepadSettings`.
- **Without the focus** nothing is held and no motor turns, as for keys. When the focus comes back, a button that is still held counts once it was let go; sticks and
  triggers are where they are.
- **Rumble.** Rumbles at the same time add up, to 1 at most. `GamepadRumbleRequest.Stop(pad)` ends all of them. A pad without motors ignores them.
- **A joystick that SDL does not know as a gamepad**, such as a flight stick, is not there. SDL reads the mapping of an unusual pad from the environment variable
  `SDL_GAMECONTROLLERCONFIG`.
- Not there: paddles, touchpads and other extra buttons (Bevy's `Other`), an event for each button and axis, sensors, lights and the battery.
- `DirectionalNavigationPlugin` moves the focus of the UI with a pad: see [ui.md](ui.md#arrows-and-gamepads-directionalnavigationplugin).

A stick at rest is never quite at 0. `GamepadSettings`, on the entity of the pad, says what counts, with the defaults of Bevy:

```csharp
app.AddSystem((Query<Data<GamepadSettings>> pads) =>
{
    foreach (var (_, settings) in pads)
    {
        settings.Ref.DefaultAxisSettings = new() { DeadzoneLowerbound = -0.15f, DeadzoneUpperbound = 0.15f };
        settings.Ref.ButtonSettings = new() { [GamepadButton.RightTrigger2] = new() { PressThreshold = 0.3f, ReleaseThreshold = 0.2f } };
    }
})
.InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.F1)).Build();
```

| | Default | |
|---|---|---|
| `DefaultAxisSettings` | dead zone ±0.05, live zone ±1, threshold 0.01 | In the dead zone a stick is at 0, from the live zone on at 1; between, the value goes evenly from 0 to 1, so there is no jump at the edge. |
| `DefaultButtonSettings` | pressed at 0.75, released at 0.65 | When a trigger counts as pressed. |
| `DefaultButtonAxisSettings` | 0 up to 0.05, 1 from 0.95, threshold 0.01 | The value of a trigger. |

`AxisSettings`, `ButtonSettings` and `ButtonAxisSettings` hold those of single axes and buttons. A change smaller than the threshold is ignored; one that ends at 0 or 1 never is.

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

A system of your own that calls `SdlClipboard` needs `.SingleThreaded()`: it has to run on the thread
that updates the app.

Set the backend of the resource that is there. The editor keeps the `UiClipboard` it found
when the plugin was added, so with a new one added later, copy and paste stay inside the app.

### Another window library

A plugin for one references `TinyEcs.Bevy.Windowing` and `TinyEcs.Bevy.Input`, not the renderer,
and does what `SdlWindowPlugin` does:

- In the plugin's `Build`, create the window and spawn the entity with `Window` and
  `PrimaryWindow`, `Handle` already filled. Add the plugin before `WgpuPlugin`, which picks a GPU
  that can present to that window.
- Each frame, do what follows in one `.SingleThreaded()` system in `InputPlugin.FeedStage`, in
  `InputPlugin.FeedSet`, added on the thread that calls `App.Update`.
- Follow what the game writes into the `Window`: apply a new `Title`, `LogicalSize`, `Mode` and so on
  to the real window. Do it before you write the real size back, or a resize the
  game asked for is lost. For what your library cannot do, write back what the window has.
- Feed input: add `InputPlugin`, call `SetSnapshot` and then `Update` on `MouseInput` and
  `KeyboardInput`, and send `CharInput`, `'\b'` for backspace. The mouse position is in logical
  pixels; pass `active: false` to `SetSnapshot` while the window has no focus, `inside: false` while the
  mouse is not over it, and, while it is locked, the same position with the way it moved as `motion`. Write `Time` too
  (`TimePlugin`).
- Feed a touch screen through `Touches`: `Feed` takes what happens to each finger, in order. Say `Canceled` of those that are down when their window loses the focus or closes. Do not make a mouse of them
  as well.
- Feed gamepads through `GamepadInput`: `Connect` gives a number, `Set` and `Disconnect` take it, in the order things
  happen; then call `Update` once a frame. In a system `.After(InputPlugin.GamepadSet)`, hand `Rumble(number)` to the
  motors. The entities, dead zones and edges are made from that.
- Add the `WindowEvents` resource, and write `CloseRequested` and `Resized` into it. Send a `WindowCloseRequested` too.
- For several windows, open one for each further entity with a `Window`, and pass the entity of the window that the mouse is in as `window` to `SetSnapshot`. When an entity is gone,
  close its window one frame later: the renderer lets go of it in the frame in which it finds the entity gone.
- Fill `Handle`, and keep it, `LogicalSize`, `ScaleFactor` and `Focused` as the real window has them, also
  after the game inserts a new `Window`; call `SetChanged<Window>` when you write one in place.
  A window that only your own `RenderDevice` can draw to has the system `WindowSystem.Other`.
  `LogicalSize * ScaleFactor` has to round to the drawable's size in pixels: the renderer
  configures the surface with it.
  Set `Handle` to `default` before you destroy the window; the second `App.Update` after that lets
  go of it, and so does `RenderApp.Dispose`.

## Tools for developers

What helps while a game is made. Screenshots come with the renderer; each of the others is a plugin, and costs nothing unless you add it.

### Screenshots

Spawn a `Screenshot`, and its entity gets a `ScreenshotCaptured` with the picture. `Screenshot.SaveToDisk` is an observer that writes it as a PNG file:

```csharp
app.AddSystem((Res<KeyboardInput> keyboard, Commands commands) =>
{
    if (keyboard.Value.IsPressedOnce(KeyCode.F12))
        commands.Spawn().Insert(Screenshot.PrimaryWindow()).Observe(Screenshot.SaveToDisk("shot.png"));
})
.InStage(Stage.Update).Build();

commands.Spawn().Insert(Screenshot.Image(minimap)).Observe((On<ScreenshotCaptured> captured) =>
{
    var image = captured.Event.Image;      // its pixels are in image.Data
    average = image.Data!.Average(value => value);
});
```

- `Screenshot.PrimaryWindow()` and `Screenshot.Window(entity)` show a window as the frame does, with its UI. `Screenshot.Image(handle)` is an image, also one that a camera draws to:
  `new Screenshot { Target = camera.Target }` is what a camera draws to, whichever it is.
- It is the picture of the frame in which you spawn it. The event comes a frame or a few later, in `Stage.First`, as nothing waits for the GPU. Then the entity is despawned.
- **What is not there is waited for**: a window that is minimised or has no handle yet, an image that is still being loaded. Despawn the entity to give up. An image that is no picture of four bytes for each pixel
  is reported.
- Where a target is translucent, the image has the colour itself and its alpha, as a picture that you load has, not the colour times alpha, as the target has.
- `SaveToDisk` writes `.png` alone, without alpha, so as over black, and replaces a file of that name. It writes in the frame of the event. A file that cannot be written is [reported](#errors) and does not end the game. `Image.SavePng(path)` writes any such image that has its pixels, with its alpha.
- `EasyScreenshotPlugin` takes one of the primary window with the key `Trigger`, `PrintScreen` by default, and writes `title-milliseconds.png` in the current directory.

What differs from Bevy: two screenshots of one target in one frame are both taken, there is no other format than PNG, and the game is not recorded as a film.

### Cameras to look around with

A `FreeCamera` flies through a 3D world, and a `PanCamera` moves over a 2D one. Add the plugin and the component:

```csharp
app.AddPlugin(new FreeCameraPlugin()).AddPlugin(new PanCameraPlugin());

commands.Spawn().Insert(new Camera3d()).Insert(new FreeCamera { WalkSpeed = 10 }).Insert(Transform.FromXYZ(0, 2, 8));
commands.Spawn().Insert(new Camera2d()).Insert(new PanCamera { ZoomTarget = ZoomTarget.Cursor });
```

| `FreeCamera` | Default |
|---|---|
| `KeyForward`, `KeyBack`, `KeyLeft`, `KeyRight`, `KeyUp`, `KeyDown` | W, S, A, D, E, Q. Up is that of the world, or of the view with `VerticalMovementAxis.Local`. |
| `WalkSpeed`, `RunSpeed`, `KeyRun` | 5 and 15 units per second, the left Shift. The wheel changes both, by `ScrollFactor`. |
| `MouseKeyCursorGrab`, `KeyboardKeyToggleCursorGrab`, `Sensitivity` | Looks around and locks the cursor while the right button is held, or from one M to the next. |
| `AxisFront`, `AxisRight`, `AxisTop`, `KeySnapReverse` | 1, 3 and 7 of the number pad turn it to look along -Z, +X and +Y, and with the left Ctrl the other way. |
| `Friction`, `RotationSpeed` | How fast it stops, and how fast it turns to an axis. |

| `PanCamera` | Default |
|---|---|
| `KeyUp`, `KeyDown`, `KeyLeft`, `KeyRight`, `PanSpeed` | W, S, A, D, 500 units per second along its own axes |
| `KeyRotateCcw`, `KeyRotateCw`, `RotationSpeed` | Q, E, half a turn in a second |
| `ZoomFactor`, `MinZoom`, `MaxZoom` | 1, 0.1, 5. It is the X and Y of the `Scale` of the `Transform`: 2 shows twice the width. |
| `KeyZoomIn`, `KeyZoomOut`, `ZoomSpeed` | `=` and `-`. The wheel does it too, 0.1 for each notch. `ZoomTarget` says what stays in its place: the `Center`, or what is under the `Cursor`. |
| `MousePanSettings` | The left button drags the world, also when it went down over a button of the UI. |

- They move in `Stage.PreUpdate` and by the real time, so also while the game is paused. `FreeCameraState.Enabled` and `PanCamera.Enabled` turn them off.
- `KeyCode.None` turns a key off. The keys go to every camera with one of the two, the mouse to those that draw to the window it is in.
- Write the `Transform` whenever you like: they go on from there. Only the `Scale` of a `PanCamera` belongs to its `ZoomFactor`, which writes it in each frame: write that instead.
- When a `FreeCamera` lets the cursor go, `Window.CursorGrabMode` is again what it was before.

What differs from Bevy: several cameras may have one, where Bevy then moves none; `FreeCameraState` has no pitch and yaw, as they are read from the `Transform`; the zoom keys go by the time they are held, not by
frames, and `=` shows less, as the wheel does; the zoom leaves the Z of the scale at 1, where Bevy scales it too and what lies far in front is then cut off; a `FreeCamera` does not look around by touch.

### The frame rate

`FpsOverlayPlugin` shows in the top left corner how many frames there are in a second, and a graph of the last 120:

```csharp
app.AddPlugin(new FpsOverlayPlugin
{
    Config = new FpsOverlayConfig
    {
        TextConfig = new TextFont { Size = 24 },
        FrameTimeGraphConfig = FrameTimeGraphConfig.Target(144),
    },
});

app.GetResource<FpsOverlayConfig>().Enabled = false;    // the text; the graph has an Enabled of its own
```

- Add it after `UiRenderPlugin`: it is a part of that UI, over all else of it, and the pointer goes through it. The text has the font with the id 0 unless `TextConfig` names another.
- Each bar is a frame, the newest at the right. One that took longer is higher, wider and more red: at `TargetFps` times 1.2 it has no height, and at `MinFps`, half of the target by default, the full one.
- The number is the smoothed one of `FrameTimeDiagnosticsPlugin`, which it adds. It is written anew every `RefreshInterval`, 100 ms, which allocates a string and lays out the UI; the graph does neither.
- In Bevy `min_fps` is 30 whatever the target is: for that, set `MinFps` after `Target`.
- To see more than that, `LogDiagnosticsPlugin` writes all diagnostics to the console.

### Wireframes

The edges of the triangles of a mesh, one pixel wide, over it:

```csharp
app.AddPlugin(new WireframePlugin()).AddPlugin(new Wireframe2dPlugin());

commands.Entity(tree).Insert<Wireframe>().Insert(new WireframeColor { Color = Color.Green });

var config = app.GetResource<WireframeConfig>();
config.Global = true;                              // every Mesh3d but those with a NoWireframe
config.DefaultColor = Color.Srgb(1, 1, 0);         // of those without a WireframeColor; white by default
```

- For a `Mesh2d` the same is called `Wireframe2dPlugin`, `Wireframe2d`, `NoWireframe2d`, `Wireframe2dColor` and `Wireframe2dConfig`. Sprites, text and tile maps have none.
- A mesh needs no material for it. Joints and faces bend the edges as they bend the mesh, and what is in front hides them. The edges of what is seen from behind are left out.
- The edges are where the built-in vertex shader puts them: what a `VertexShader` of your own does, they do not follow.
- They have no light, cast no shadow and are not in the [prepass](#the-prepass). Bloom, TAA and the tone curve of a camera with `Hdr` change them as anything else.
- In 2D the edges lie a least step in front of their mesh, so they show through another mesh or a sprite that covers it at the same Z. Give what is to cover them a higher Z.
- In 3D they lie 128 steps of depth in front, so a `DepthBias` of a material below that does not hide them.
- They belong to what is seen through [glass](#glass-and-leaves), its own as well: rough glass blurs them, and thick glass shows them twice. In Bevy they are drawn after it.
- Each colour is a material of its own: do not animate it on many meshes.
- They need a GPU that draws lines, `RenderDevice.CanDrawLines`. Vulkan, Direct3D 12 and Metal do, a phone may not. Where it does not, the plugins report that and do nothing.

What differs from Bevy: no width of lines, no edges through what is in front, and no `WireframeTopology` that leaves out the diagonal of two triangles.

## I see nothing

Look in this order. What is marked *silent* is not reported, as it can be meant:

1. **The errors.** They go to standard error, or to your handler: see [Errors](#errors). On DirectX 12 wait a few seconds too, while the
   [shaders compile](#the-render-app).
2. **The order of the plugins.** `WgpuPlugin` comes before all else that draws, and before the first entity is spawned: one spawned earlier lacks
   what it needs. *Silent.*
3. **A camera of the right kind.** A `Camera2d` draws `Sprite`, `Text2d` and `Mesh2d`, a `Camera3d` draws `Mesh3d`, and neither draws the other's. Cameras of
   a glTF file have `IsActive = false`. *Silent.*
4. **The material.** A mesh without a `MeshMaterial3d<T>` or `MeshMaterial2d<T>` draws nothing, and so does one whose `MaterialPlugin<T>` or
   `Material2dPlugin<T>` was not added: only that plugin knows the type. *Silent*, but asking for its `Assets<T>` throws unless you added those yourself.
   One of your own that is gone only while the camera has ambient occlusion, TAA, motion blur or depth of field may write a [depth farther than its mesh](#a-3d-material-of-your-own). *Silent.*
5. **The assets.** A handle that is `default`, or whose mesh, material or image was removed, draws nothing: also when it is only one image of a
   material. *Silent.*
6. **Where it is.** Too far or behind: a camera looks along its -Z, from `Near` to `Far`, 0.1 to 1000 metres for a `Camera3d`. One without a `Transform`
   of yours is at the origin, inside of what is there too. In 2D one unit is a pixel, so a mesh of size 1 is a dot. A scale of 0, as in
   `default(Transform)`, shows nothing. *Silent.* The [boxes of everything](#gizmos) show where things are.
7. **The side.** The back of a triangle is not drawn: a `Mesh.Plane3d` cannot be seen from below. `CullMode.None` shows both.
8. **Hidden.** A `Visibility.Hidden` of it or of a parent, or `RenderLayers` that it shares with no camera. *Silent.*
9. **Covered.** A camera of a higher `Order` clears what those before it drew, unless its `ClearColor` is `ClearColorConfig.None`.

**It is there, but dark?** Without a light only the ambient light is left, and even a white object is dark grey. A light shines along its -Z, up to its `Range`, on
the `RenderLayers` it shares with the camera, and may be too weak for the `Exposure`: see [Lights](#lights). With `Unlit = true` a `StandardMaterial` shows
its colour without any.

## Errors

What goes wrong while drawing goes to the handler of `SetErrorHandler`, or to standard error when
there is none. The game goes on, and each message comes once, not every frame:

```csharp
app.SetErrorHandler((source, error) => log.Add($"{source}: {error.Message}"));
```

- A shader that does not compile is reported with wgpu's message, which quotes the line. What
  uses it is not drawn until the shader changes through `GetMut`; then it is built again. A
  material's shader is reported twice, the second time with the name of the material's type.
- A draw that is wrong costs the whole frame, not only that draw. When you draw something
  yourself, look there first if nothing is drawn. The source is the label of the pass: `camera pass` for an
  `IDrawer`, `ui painter` for an `IUiPainter`. An object that is none, as a refused one is, counts as a mistake too:
  check what a `Create...` returned, and draw nothing with it.
- When the GPU is lost (a driver update or crash), that is reported once and nothing is drawn any
  more. The game runs on; restart it to draw again.

`ReportError` is for your own failures the game should survive. It takes the same way:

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

## The render app

As in Bevy, drawing has an `App` of its own: `RenderApp`, a resource of the game. Its world has no
entities, only resources. Each frame, after `Stage.Last`:

| Stage | Of | |
|---|---|---|
| `RenderStages.Extract` | the game | Systems copy what is drawn into resources of the render app, through `RenderRes<T>`. |
| `RenderStages.Render` | the game | Runs the render app: |
| `RenderSteps.PrepareAssets`, `PrepareViews` | the render app | Images and shaders to the GPU; the cameras of the frame. |
| `RenderSteps.Queue`, `PhaseSort`, `Prepare` | the render app | An item for each thing and camera into `RenderPhases`, sorted, then the buffers. The list of 3D meshes is brought up to date, and each view has one item for all of it that does not blend and has the same material and buffers (mirrored meshes, and those with `NotShadowReceiver` while a light casts shadows, are batches of their own). After them, the compute pass that culls on the GPU, and the shadow maps of spot and point lights. |
| `RenderSteps.Core2d` | the render app | A schedule, run for each 2D camera: `Core2dSets.MainPass`, `PostProcess`. |
| `RenderSteps.Core3d` | the render app | The same for each 3D camera: `Core3dSets.Shadows`, `Prepass`, `MainPass`, `PostProcess`. |
| `RenderSteps.Finish` | the render app | `FinishSets.Ui`, `FinishSets.Present`. |

Unlike Bevy, the systems of `Extract` belong to the game's app: `Changed<T>` then sees what it
should. A plugin that adds something of its own:

```csharp
sealed class SeenSprites { public int Count; }

sealed class CountPlugin : IPlugin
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

        render.AddSystem((Res<SeenSprites> seen) => Console.WriteLine($"{seen.Value.Count} sprites"))
            .InStage(RenderSteps.Finish).Before(FinishSets.Present).Build();
    }
}
```

- `Extract` is the only place that touches both apps. Clear what you extracted last frame, and
  allocate nothing.
- To draw things of a new kind, implement `IDrawer`, give it to `RenderPhases.AddDrawer`, and add its
  items in `Queue`. Upload in `Prepare`, `.After(PrepareSets.Phases)`. `RenderApp.Device`, a `RenderDevice`, makes
  buffers, textures, bind groups and pipelines, and `RenderPass.Encoder`, a `PassEncoder`, draws with them.
  Release nothing that you set before the pass has ended. The helpers the built-in drawers use are not public.
- A pass of your own, as for a picture that you draw first: `RenderDevice.BeginPass` with a label, in a system of the
  render app from `RenderSteps.PrepareAssets` to before `FinishSets.Present`, while no other is open. `End` it there.
  To draw into an `Image` so, which the UI or a sprite then shows, make it with `Image.NewRenderTarget`, let no camera draw to it, and begin the pass on the view that `GpuImages.TryGetTarget`
  gives from `RenderSteps.Queue` on. It takes sRGB values times alpha, as the UI writes them.
- For what these two do not have, call wgpu itself: with `WgpuPlugin`, `RenderApp.Device` is a `WgpuDevice`, whose `Device` and `Queue` are
  wgpu's own, and `WgpuDevice.Native` gives the handle of each object and of an open pass. wgpu ends the process when it
  gets one that is null.
- A camera's depth is 1 at `Near` and 0 at `Far`, and its buffer is cleared to 0. A pipeline of your
  own that tests depth compares with `GreaterEqual`.
- In a camera's pass `@group(0)` is set, and must be so for the next drawer: one that sets its own there calls `RenderPass.BindView` at its end. It holds the view, one uniform at `@binding(0)`:
  `struct View { clip_from_world: mat4x4f, view_from_world: mat4x4f, world_position: vec3f, exposure: f32, tonemapping: u32 }`.
  Your pipeline needs the same layout there: visible to the vertex and the fragment stage, with a dynamic
  offset and a `minBindingSize` of 160. The other groups are yours, but for the fragment shaders of a 3D material: group 3 is the lights.
- In a camera with `Hdr`, `RenderPass.Format` is `Rgba16Float`: make a pipeline for each format that you meet. Return light there, not multiplied down to white, with an alpha of at most 1: the tone
  curve comes later, and `tonemapping` in the view is 0.
- The views of `ExtractedViews` are those of 2D and 3D cameras. Queue into the ones you draw in: `Is3d` tells.
- **Not stable yet.** `IDrawer`, `IUiPainter`, `RenderPhases`, `RenderPass`, `Core2dSets`, `Core3dSets`, `FinishSets`,
  `RenderDevice` with `PassEncoder`, and `WgpuDevice` can change with the next version. Cameras, sprites, meshes, materials and assets are what to build on.

**How fast.** `--stress N` of both samples draws without vertical sync, and prints the time of the frames and the part the CPU takes. That of 3D also prints what each step takes, and with
`--screenshot` how long the GPU was still busy after the CPU.
The average time of a frame on an RTX 4080, in a window of 1600x900:

| | Vulkan | DirectX 12 |
|---|---|---|
| `TinyEcsRender --stress 100000`: moving sprites | 6.6 ms | not measured |
| `TinyEcsRender3d --stress 1000 --lights 1000 --range 5`: many small lamps | 1.3 ms | 1.4 ms |

The last one takes 0.84 ms on Vulkan as NativeAOT. For 3D meshes by the thousand, see [Many things](#many-things). The first seconds of a program that is not NativeAOT are slower, until .NET has compiled its code fully.

**On several cores.** Transforms, visibility and the meshes of 3D are shared out among a few threads, each of them once there are 2,000 things to go through. The picture is the same with any number of threads.

- An app has one thread less for that than the machine has cores, at most 4, beside the one that calls `Update`, and as many again for systems that run at the same time. `TINYECS_WORKERS`, an environment
  variable that is read when the app is made, sets another number. With one or two cores they bring little or nothing. `ThreadingMode.Single` starts none.
- When two systems want these threads at the same time, one gets them and the other works alone. So of two types of material whose meshes are extracted at the same time, one runs on one thread.
- Meshes that do not blend, with the same mesh and material, are one draw, however many there are. Different meshes [share buffers](#meshes), and different materials are what costs calls: see [Many things](#many-things).

What the effects cost was measured before a pixel paid only for the lamps of its cluster, in both tables below: compare the rows, as whole frames are faster now. In a window of 2400x1350 with 10,000 cubes `sky,light,fog,bloom,fxaa` together add 0.1 to 0.2 ms, as the CPU sets the pace there. They cost the GPU more, the more pixels there are:
the average frame of `TinyEcsRender3d --stress 1000 --frames 600 --screenshot out.png --scale 4 --effects ...`, 5120x2880 pixels, on the same machine.

| `--effects` | Vulkan | DirectX 12 |
|---|---|---|
| `none` | 3.0 ms | 2.7 ms |
| `sky` | 3.1 ms | 2.9 ms |
| `light` | 3.2 ms | 2.8 ms |
| `fog` | 3.0 ms | 2.8 ms |
| `bloom`, and with it `Hdr` | 3.4 ms | 3.1 ms |
| `fxaa`, in place of `Msaa` | 2.9 ms | 2.7 ms |
| `sky,light,fog,bloom`, with `Msaa` | 3.9 ms | 3.5 ms |
| `sky,light,fog,bloom,fxaa` | 3.5 ms | 3.3 ms |

The four effects with a [prepass](#the-prepass), on the same machine with .NET 10, in 6400x3600 pixels: `TinyEcsRender3d --stress 1000 --frames 600 --size 6400x3600 --effects ...`, the average of two runs, taken in turns. None has `Msaa`.

| `--effects` | Vulkan | DirectX 12 |
|---|---|---|
| `fxaa`, without a prepass | 4.15 ms | 4.31 ms |
| `taa` | 3.95 ms | 4.10 ms |
| `ssao` | 5.12 ms | 5.31 ms |
| `ssao,taa` | 6.01 ms | 6.19 ms |
| `ssao,dof` | 5.70 ms | 5.93 ms |
| `ssao,taa,motion-blur,dof` | 6.75 ms | 7.02 ms |
| `sky,light,fog,bloom,fxaa,ssao,taa,motion-blur,dof` | 8.05 ms | 8.54 ms |

In earlier runs `fxaa` took 4.43 and 4.53 ms, and `fxaa,motion-blur` 3.69 and 3.87 ms. `taa` and `fxaa,motion-blur` are faster than `fxaa` alone because the prepass spares the light on what is hidden, about 1.1 ms here. With 10,000 cubes in 2400x1350,
where the CPU sets the pace, a prepass made no difference that could be told from chance.

Depth of field costs more, the wider the blur. With every pixel at the widest, beside `ssao`, in one run each: `Bokeh` of 64 pixels 11.8 and 12.0 ms, `Bokeh` of 256 pixels 29.2 and 30.5 ms, `Gaussian` of 256 pixels 13.7 and 14.3 ms.

[Probes, volumes, rectangles](#light-probes), [fog in a box](#fog-in-a-box-and-shafts-of-light) and the [atmosphere](#atmosphere), on the same machine with .NET 10, in 5120x2880 pixels: 400 balls on a floor, a sun with
shadows, `Hdr`, the median of five runs of 300 frames. In a run alone the times differ by up to a millisecond.

| What is there | Vulkan | DirectX 12 |
|---|---|---|
| none of it | 1.4 ms | 2.6 ms |
| 8 light probes over each other | 3.1 ms | 5.2 ms |
| 8 irradiance volumes over each other | 2.4 ms | 3.7 ms |
| 1 rectangle | 1.5 ms | 2.8 ms |
| 16 rectangles | 7.9 ms | 10.8 ms |
| a `FogVolume` around all, 64 steps, one sun with shadows | 8.6 ms | 10.8 ms |
| an atmosphere | 1.4 ms | 2.6 ms |
| with its light from all around too | 1.5 ms | 2.8 ms |
| all of these, with 4 rectangles | 16.3 ms | 21.0 ms |

The first of each kind compiles the lit materials that are in view anew: 1.1 to 1.6 seconds for each on DirectX 12 with FXC, less than a tenth of one on Vulkan. The first camera that sees an atmosphere takes about 1.2 seconds more there, the first volume of fog 0.2.

The other effects, in the same way and the same scene, on another day: compare the rows of one table.

| What the camera has | Vulkan | DirectX 12 |
|---|---|---|
| none of it | 1.13 ms | 2.18 ms |
| [`ColorGrading`](#colour-grading) | 1.22 ms | 2.24 ms |
| `DebandDither` | 1.19 ms | 2.18 ms |
| `Tonemapping.AgX` | 1.24 ms | 2.16 ms |
| [`AutoExposure`](#auto-exposure) | 1.43 ms | 2.40 ms |
| [`ChromaticAberration`](#faults-of-a-lens) | 1.34 ms | 2.36 ms |
| `LensDistortion`, measured later: 1.01 ms where none of it took 0.99 ms, and 2.07 ms where that took as much | 0.02 ms more | no more |
| `Vignette` | 1.16 ms | 2.19 ms |
| [`Fxaa`](#fxaa) | 1.35 ms | 2.38 ms |
| [`Smaa`](#smaa-and-a-sharper-picture): `Low`, `High`, `Ultra` | 1.48, 1.59, 1.68 ms | 2.56, 2.67, 2.71 ms |
| `ContrastAdaptiveSharpening` | 1.27 ms | 2.34 ms |
| a [prepass](#the-prepass) alone | 1.48 ms | 2.25 ms |
| [`ScreenSpaceReflections`](#reflections), with a prepass, all of the floor mirrors | 4.53 ms | 4.98 ms |
| 16 [`ClusteredDecal`s](#decals) that cover the floor | 1.57 ms | 2.57 ms |
| 16 `ForwardDecal`s that do, with a prepass | 1.86 ms | 3.18 ms |
| four panes in front of each other, over most of the picture | 2.47 ms | 4.98 ms |
| the same with [`OrderIndependentTransparencySettings`](#what-is-transparent-in-order) | 15.0 ms | 20.2 ms |

**The first time is slow on DirectX 12.** A shader is compiled when something is first drawn with it, and the frame waits. For a lit material that took about a
second there with FXC, the compiler that is part of Windows, and less than a tenth of one on Vulkan: once for each `AlphaMode` of `StandardMaterial`, and for each `MaterialPlugin<T>` of your own that is lit. The first
object with `NotShadowReceiver` compiles one more, in about 0.15 seconds on DirectX 12. The first mesh that [joints bend](animation.md#meshes-with-joints), or that has a [face](animation.md#faces), compiles a whole one, also when something else is drawn with its material already: about a second on
DirectX 12 and 0.02 on Vulkan, in a scene with a sun, its shadow and TAA. It is the same one for both, so the second of them compiles nothing. Each combination
of [clearcoat, anisotropy, relief, glass and leaves](#clearcoat-and-anisotropy), and a [lightmap](#lightmaps), is one more too: 1.0 to 1.5 seconds with one of them, 1.7 with clearcoat, anisotropy, glass and leaves in one material, and 1.2 for a plain one, the fastest of five runs each. So a game
freezes when its first translucent object appears, and `samples/TinyEcsRender3d` shows a black window for several seconds. Use Vulkan or DXC, or show one object of
each kind while the game loads. More objects of a kind, other values, `CullMode` and `DepthBias` cost nothing of that, unless a value turns one of these parts on or off.

**DXC compiles faster.** It is Microsoft's newer compiler. When its file `dxcompiler.dll` lies beside your program, in `AppContext.BaseDirectory`, `WgpuPlugin` has DirectX 12 use it. TinyEcs does not
come with it: you decide whether the 14 MB are worth it. The first frame of a lit scene with shadows, with the opening of the GPU, the median of 7 starts:

| DirectX 12 with FXC | DirectX 12 with DXC | Vulkan |
|---|---|---|
| 1290 ms | 650 ms | 440 ms |

- Only DirectX 12 has a use for it. With Vulkan the file changes nothing, and later frames are as fast with one compiler as with the other.
- Microsoft offers it in three places (looked up in December 2026): the [releases of DirectXShaderCompiler](https://github.com/microsoft/DirectXShaderCompiler/releases), a zip of 31 MB; the NuGet package
  [Microsoft.Direct3D.DXC](https://www.nuget.org/packages/Microsoft.Direct3D.DXC), 51 MB; and the Windows SDK, in `Windows Kits\10\Redist\D3D\x64`. Take the file for the architecture of your program. Only that of the
  SDK was tried, version 1.9.2602 for x64, which has the 14 MB.
- The project and the NuGet package have the University of Illinois Open Source License, which allows you to pass the file on together with its notice. Read the licence that comes with the file you take.
- `dxil.dll` is not needed beside it: not with the version that was tried, and according to Microsoft not since [1.8.2502](https://github.com/microsoft/DirectXShaderCompiler/releases/tag/v1.8.2502).
- A file that cannot be used is reported once, under `shader compiler`, and FXC compiles. Without `WGPU_BACKEND` a machine may then get Vulkan where it would have got DirectX 12: that is not reported, and
  `RenderDevice.GraphicsApi` tells.
- In messages of wgpu itself the name of a shader has a space for `::`.

## Another implementation

`TinyEcs.Bevy.Render` knows no graphics library. It draws through a `RenderDevice`, and `WgpuDevice` is one. To draw with
something else, write another in a project of your own that references `TinyEcs.Bevy.Render`: everything it needs is
public or protected. The renderer, the 3D part and the UI stay as they are.

**Start from** `tests/TinyEcs.Bevy.Render.Tests/Support/BlankDevice.cs`. It draws nothing, but it is whole, and it shows what
each method gets. `WgpuDevice` shows what each has to do. The comments of `RenderDevice`, `PassEncoder`, `ComputeEncoder` and
`GpuTypes.cs` are the exact contract.

### What the library must have

- Views of a texture in another format: one RGBA8 texture is drawn into as sRGB by cameras, and as plain bytes by the UI.
- Views of one mip level, and a pass that draws into it while it reads another level of the same texture: that is how mipmaps and the glow of `Bloom` are made.
- Storage buffers that shaders read: the vertex and the fragment shader of the UI, the vertex shader of 3D meshes that joints bend or that have a face, and the fragment shader of a lit 3D material, each of which has three at once, and five with [light probes](#light-probes) and [rectangles](#light-from-rectangles). WebGPU promises eight for each stage.
- An instance index that counts from the first instance of the draw.
- Vertex attributes in each `VertexFormat`. `Uint16x4` and `Unorm16x4`, four numbers of 16 bits, are for meshes with joints or morph targets.
- Bind groups, one buffer of which gets its offset when the group is set.
- Targets with 4 samples that are resolved at the end of a pass, and a depth buffer of 32 bit floats.
- Textures of four half floats, `Rgba16Float`, for cameras with `Hdr`: drawn into and blended, with 4 samples too, and sampled with a linear filter.
- For shadows: depth textures with layers, a pass that draws depth alone into one of them, with a pipeline that may have no fragment shader, and a shader that reads all
  layers with a sampler that compares.
- For skies and the light from them: textures of `Rgba16Float` with six layers, each written on its own, a pass that draws into one level of one layer, and a shader
  that reads the six as a cube (`texture_cube`) with a linear filter, also between the levels. Every graphics library has cubes.
- For tile maps: textures with many layers that a shader reads as a `texture_2d_array<f32>`, `BindingKind.TextureArray`, with the gradients given, and a storage buffer in the fragment shader.
- Good to have, for what `CanPrepass` promises: passes and pipelines with a second colour target of another format; depth that is kept in a pass with colours, and that a later pass
  goes on with and shaders read; shaders that load single samples of textures with 4; and `Rg16Float` and `Rgb10a2Unorm` as targets, with 4 samples too.
- Good to have, for what `CanCompute` promises: compute shaders with workgroups of 8 x 8, that write up to four textures at once in `R32Float` or `R32Uint`, or four levels of one,
  which later dispatches and passes of the frame read. The GPU has to take four such textures in one shader.
- Good to have, for what `CanDrawIndirect` promises, so that the GPU culls 3D meshes: compute shaders that write storage buffers, with eight storage buffers in one shader and workgroups of 64 along one axis, and
  indexed draws whose numbers are read from a buffer, each with a first index, a base vertex and a first instance.
- Good to have, for `CanWriteInFragments`: fragment shaders that write a storage buffer with atomics, with eight storage buffers in one shader, which the next pass reads and writes. Without it nothing puts
  [what is transparent in order](#what-is-transparent-in-order).
- Good to have: anisotropic filtering. Without it, floors and walls are blurred at a flat angle.
- Good to have: a shader that reads the layers of such a texture as cubes, six for each. Without it point lights cast no shadows, and light probes mirror nothing.
- Good to have, for `CanDrawLines`: a pipeline that draws the edges of its triangles instead of filling them, with a depth bias by the slope of the triangle. Without it there are no wireframes.
- Good to have: a pipeline that clamps depth instead of cutting off what is in front of the near plane. Without it, what casts a shadow from more than 1,000 metres in front
  of the camera's view casts none.

| | |
|---|---|
| Vulkan, Direct3D 12, Metal, WebGPU | Have all of it. `WgpuDevice` says true for `CanPrepass` on each of them and on OpenGL, and for `CanCompute` where the GPU takes four storage textures in a shader; and `CanDrawIndirect` if it says `CanCompute`, the adapter has eight storage buffers in a shader and `IndirectFirstInstance`, and it is not OpenGL; and `CanWriteInFragments` with eight storage buffers in a shader, if the device takes such a layout; only Vulkan and Direct3D 12 were tried. Lines for `CanDrawLines` are not in the standard of WebGPU: wgpu adds them on the other three. |
| Direct3D 11, OpenGL 4.3 and later | Have the means, with some work in the implementation. Indirect draws are one at a time or partly there: say false for `CanDrawIndirect` if in doubt, and the CPU culls. |
| SDL_GPU | Has no views in another format: it would have to copy between two textures at each change between camera and UI. Possible, not a good fit. |
| FNA, MonoGame, Raylib | Show too little of the GPU. A renderer of the game's own, on the same components, is the way. |

### What to write

1. **The device**, a class that derives from `RenderDevice`. You override the protected methods. The public ones are done: they
   turn away what is none, keep frames and passes in order, and call yours only when it makes sense.
2. **The pass**, a class that derives from `PassEncoder`. One pass is open at a time, so one object does for all of them.
   With `CanCompute` one more, which derives from `ComputeEncoder`.
3. **The plugin**, which opens the device and adds `RenderPlugin` with it:

```csharp
public struct MyGpuPlugin : IPlugin
{
    public void Build(App app)
    {
        if (app.IsPluginAdded<RenderPlugin>())
            return;                             // or the device you open would be nobody's
        app.AddPlugin(new RenderPlugin { Device = new MyDevice(), OwnsDevice = true });
    }
}
```

With `OwnsDevice`, `RenderApp.Dispose` closes it. A game adds this plugin instead of `WgpuPlugin`, at the same place.

| You override | What it does |
|---|---|
| `GraphicsApi`, `MaxTextureSize`, `MaxBufferSize`, `CanClampDepth`, `CanReadCubeArrays`, `CanPrepass`, `CanCompute`, `CanDrawIndirect`, `CanWriteInFragments`, `CanDrawLines`, `CanDrawToWindows` | Say what the GPU is. The last eight are false unless you say otherwise, and `MaxBufferSize`, the largest buffer that you make and shaders read, is 128 MiB. Without `CanReadCubeArrays` you get no `ViewKind.CubeArray` and no `BindingKind.DepthCubeArray` or `CubeTextureArray`. Without `CanPrepass` you get no `Second`, `LoadDepth` or `KeepSamples` of a pass and no `SecondFormat` of a pipeline, no `KeepDepth` in a pass with colours, none of the bindings `DepthTexture`, `MultisampledDepthTexture` and `MultisampledTexture`, and no texture in `Rg16Float` or `Rgb10a2Unorm`: the renderer uses none of them then. Only `Second` and `SecondFormat` are refused, though: the rest reaches you from a game that uses it without asking `CanPrepass` first. Without `CanCompute` you get no compute pipeline or pass, no `ShaderStages.Compute`, none of the bindings `StorageTexture`, `UnfilteredTexture` and `UintTexture`, no texture in `R32Float` or `R32Uint`, and none with `TextureUsage.Storage`. Without `CanDrawIndirect`, which counts only with `CanCompute`, you get no `BufferUsage.Indirect`, no `BindingKind.StorageWrite` for compute shaders and no indirect draw. Without `CanWriteInFragments` you get none for fragment shaders. Without `CanDrawLines` you get no pipeline with `Lines`. |
| `Make...`, `Free` | Make an object and let go of it. An id is a number of your choice, only not 0: a native handle, or a place in a table. 0 says that it was refused. |
| `Write`, `Read` | Copy bytes to a buffer or to one layer of a texture, and pixels back. Only pixels of four bytes are read back. |
| `BeginRead` | As `Read`, without waiting for the GPU: you give a `TextureRead` that is asked in later frames whether it is done. Not abstract: without it a screenshot waits. |
| `StartFrame`, `StartPass`, `Copy`, `Check`, `Submit`, `Drop` | Record a frame, and send it or not. Each `StartFrame` is followed by one `Submit` or one `Drop`. |
| `MakeComputePipeline`, its `Free`, `StartComputePass` | The same for compute shaders: only with `CanCompute`, and not abstract, so you can leave them out. |
| `Configure`, `Acquire`, `Present`, `FreeWindow` | Draw to a window: its size, the next picture of it, showing that, and letting go of it. |
| `Close` | Closes the device: the last call it gets, once. |
| `Record...` of `PassEncoder` and `ComputeEncoder` | Set what a draw or a dispatch needs, draw or dispatch, and end the pass. |
| `RecordDrawIndexed` | Its last two numbers are the first index, counted from where the part of the index buffer begins, and the base vertex, which is added to each index. |
| `RecordDrawIndexedIndirect` | Only with `CanDrawIndirect`, and not abstract: `count` draws of five numbers of 32 bits each, one behind the other in the buffer from `offset` on: indices, instances, first index, base vertex, first instance. A draw of 0 instances draws nothing. A library without many in one call makes them one by one. |

### What you promise

- **Nothing throws or ends the process** for a mistake in what is drawn. Add it to `Errors`, under the label that you were given, and return
  none or false. What was refused has to be in `Errors` before the `Make...` method returns.
- **A lost device** sets `Errors.Lost`, at the latest in the next `StartFrame`, `Check`, `Submit` or `Drop`. The game is told once, and then the renderer asks
  nothing of the device but to free its objects, to let go of the window (`FreeWindow`) and to close.
- **`Check` and `Submit` say whether the frame is good.** If your library cannot tell, say true. After a false `Check`, or a mistake that the base class
  finds, only `Drop` comes. A mistake can come back in every frame, so `Drop` must leave nothing behind. With a library that records, a dropped frame changes nothing in the
  targets. A library that draws at once may leave a part of a dropped frame in the targets. The next frame clears or draws over it, except in an image that
  nothing draws to any more.
- **Views and bind groups keep what they were made with.** The renderer releases a texture and goes on drawing with a bind group that shows it.
- **What was released may still be in use by the GPU.** It is released after its pass, often before the frame is sent: keep it until the GPU is done.
- **A write stays, also when the frame is dropped.** Images and meshes are sent once.
- **What was never written is zero**, in a new texture or buffer. An `Image` with neither `Data` nor `IsRenderTarget` shows it, and a painter of a game may rely on it.
- **Depth** is 1 near and 0 far: buffers are cleared to 0, and what is greater or equal passes. **Clip space** has y up and z from 0 to 1.
  Textures, viewports and scissors begin at the top left. The front of a triangle goes round counterclockwise,
  or clockwise for a pipeline that is `Mirrored`.
- **No garbage in a frame**, once it is warm. A bind group is made and released in each frame for every camera's picture and sky, for the
  window and for the UI, and so is what you make for the window's view: if yours are objects, use them again.
- **Depth that is kept** (`PassDescriptor.KeepDepth`) is read by later passes of the same frame. One layer may be drawn, read, and then drawn and read again: each camera draws its
  own shadow maps into the same layers. A pass for a shadow map has no colour target, and its pipelines have the `BlendMode.DepthOnly` and the format `None`.
- **With `CanPrepass`** a pass with colours keeps its depth too, and a later one begins with it instead of 0 (`PassDescriptor.LoadDepth`), also after shaders have read it. What is drawn again at the
  same depth passes then. **The second target** (`PassDescriptor.Second`) is cleared to 0 or loaded, as the first one is, and kept, also with 4 samples, which are not resolved: shaders load them one by one. It is `@location(1)` of the
  fragment shader, and is written without blending. **With `KeepSamples`** a target of 4 samples is kept beside what it is resolved into, and a later pass goes on with it.
- **With `CanCompute`** what a dispatch wrote is there for the later ones, also in the same pass, and for the later passes of the frame: a library that does not see to it by itself puts a
  barrier between them. A dispatch of more workgroups than the GPU takes is a mistake as any other. A pass for dispatches has no targets, and none of drawing is open beside it.
- **A `VertexBuffer` with a `Stride` of 0** gives all instances the same, as meshes that [fade](#coarser-from-afar) ask for.
- **`@builtin(vertex_index)` has the base vertex in it**, and `@builtin(instance_index)` and the buffers of instances the first instance, in direct draws and indirect ones alike.
- **With `CanDrawIndirect`** what a dispatch wrote into a buffer is read by later passes of the frame as the numbers of indirect draws and as vertex buffers, and what the CPU wrote before is there for the
  dispatch. A library that does not keep track of who writes puts the barriers itself.
- **With `CanWriteInFragments`** what the fragment shaders of a pass wrote into a buffer is there for the next pass, which reads and writes it, and for the next frame.
- **A pipeline with a `CustomBlend`** blends by its factors and uses depth as its `DepthUse` says: its `BlendMode` then says nothing.
- **Bind groups and buffers may be set before any pipeline**, and stay set when the pipeline changes. A library that needs the pipeline's layout to bind a group,
  or its stride to bind a buffer, waits for the draw.
- **Layouts with the same bindings are interchangeable.** A bind group made with one fits a pipeline made with another.
- **`Copy`** takes `Rgba8Unorm` and `Rgba8UnormSrgb` for the same format, and leaves the bytes as they are.
- **`GraphicsApi` and `MaxTextureSize`** are still read after `Close`.

Three things decide how you build it:

- Writes also come outside of a frame, and while a pass is open, from an `IUiPainter`. No command of the frame has used the target of a write yet, so all writes can go into a
  list of commands of their own that runs before the frame, and that is sent when the frame is dropped as well.
- `Free` puts what it gets on a list with the number of the frame, which you empty when the GPU has finished that frame.
- `Acquire` comes when all else that can fail has succeeded, so that what it gives can be shown. Only the pass that draws to the window and
  `Submit` come after it. `Present` follows each `Acquire` that was true, also when `Submit` was false or the frame was dropped.

### What you are promised

- No id that is none, no pass or copy outside of a frame, one pass at a time, each one ended.
- Nothing that was set in a pass is released before it ends.
- No pass gets a texture to read that it draws into, but for another level or layer of it.
- No dispatch reads a texture that it writes, also not another level of it, or writes one level of it through two bindings. None has 0 workgroups.
- A buffer that a dispatch writes is at one binding of it only, also when the parts are different ones.
- The numbers of an indirect draw, and the vertex buffers that it reads, were last written by the CPU, or by an earlier dispatch of the same frame.
- A `StorageTexture` is only written, by compute shaders alone. Its view has one level, in the format that the layout names: `R32Float` or `R32Uint`.
- Depth is loaded, or read as a `DepthTexture` or `MultisampledDepthTexture`, only after a pass of the same frame kept it.
- A buffer or texture is written before the first command of the frame that uses it. A library that draws at once, as OpenGL does, needs no list for them.
- All calls come from one thread, the one that updates the app. `Errors.Add` may be called from any, as in a callback of a driver.
- A bind group is set with an offset when its layout has a buffer that asks for one, and without one otherwise.
- `Copy` gets two different textures.
- The offset given with a bind group, and that of a uniform buffer in one, is a multiple of 256. Offsets and lengths of what is written to a buffer are multiples of 4.

### Shaders

This is the largest piece of work. Shaders are WGSL. `MakePipeline` gets a `ShaderStage` for the vertex and one for the fragment shader, with the
finished text in `Source`, without `#import` and `#ifdef`, and `MakeComputePipeline` one for the compute shader. There are two ways:

- **Translate the text.** Naga and Tint do that, for SPIR-V, HLSL, MSL and GLSL. Neither is a .NET library. The shaders of a game work then too.
- **Bring your own version** of each built-in shader, and find it by `Name` and `Defines`. The name is the `Shader.ImportName`. A game
  names its own shaders in the same way to have them replaced; without a name there is none to find, so report the `Label` as one that you do not have.

These are the names that a stage can have, and what is defined for it:

| Name | Defines | Stages |
|---|---|---|
| `tinyecs::sprite` | none, `OPAQUE` or `MASK` | both |
| `tinyecs::tilemap_chunk` | none, `OPAQUE` or `MASK` | both |
| `tinyecs::mesh2d_vertex` | those of the material | vertex |
| `tinyecs::color_material` | none, `OPAQUE` or `MASK` | fragment |
| `tinyecs::mesh3d_vertex` | those of the fragment shader; `SKINNED` changes what it has to do, see below | vertex |
| `tinyecs::standard_material` | none, `OPAQUE`, `MASK`, `PREMULTIPLIED` or `ADD`; and `NOT_SHADOW_RECEIVER`, `NO_OCCLUSION` or both; and what the material uses, see below | fragment |
| `tinyecs::standard_material_prepass` | none, `MASK`, `PREMULTIPLIED` or `ADD` | fragment, of a shadow map |
| the same | `PREPASS`, and `OPAQUE` or `MASK` | fragment, of the prepass |
| `tinyecs::prepass` | `PREPASS` and `OPAQUE` | fragment, of the prepass, for opaque materials without a shader for it |
| `tinyecs::prepass_sky` | none | both |
| `tinyecs::ssao_depth`, `tinyecs::ssao`, `tinyecs::ssao_denoise` | none | compute |
| `tinyecs::screen_space_reflections` | none | fragment; the vertex shader is that of `tinyecs::blit` |
| `tinyecs::scene_depth` | none or `MULTISAMPLED` | fragment; the vertex shader is that of `tinyecs::blit` |
| `tinyecs::decal_images` | none | the same |
| `tinyecs::order_independent_transparency` | none | the same, only with `CanWriteInFragments` |
| `tinyecs::taa` | none, `RESET`, `HDR` or both | fragment |
| `tinyecs::motion_blur` | none or `MULTISAMPLED` | fragment |
| `tinyecs::depth_of_field` | none, or any of `SECOND`, `BOKEH` and `MULTISAMPLED` | fragment |
| `tinyecs::skybox` | none | both |
| `tinyecs::environment_filter` | none or `DIFFUSE` | both |
| `tinyecs::irradiance_volumes` | none | both |
| `tinyecs::atmosphere_tables` | one of `THROUGH`, `BOUNCES`, `SKY_VIEW`, `BETWEEN` and `AROUND`; `SKY`, also with `BEHIND` | both |
| `tinyecs::volumetric_fog` | `POINT_SHADOWS`, `DENSITY`, `MULTISAMPLED`, `ATMOSPHERE` with `MORE_LIGHT` | fragment; the vertex shader is that of `tinyecs::blit` |
| `tinyecs::ui_quad` | none | both |
| `tinyecs::ui_backdrop` | none or `ALONG_Y` | both |
| `tinyecs::blit` | none; those of `tinyecs::final_pass`, `fxaa`, `smaa`, `contrast_adaptive_sharpening`, `bloom`, `taa`, `motion_blur`, `depth_of_field` or `volumetric_fog` when it is the vertex shader of that | both |
| `tinyecs::final_pass` | `NONE`, `REINHARD`, `REINHARD_LUMINANCE`, `ACES_FITTED` or `TONY_MC_MAPFACE`; and `BLOOM` | fragment |
| the same, with [more](#colour-grading) to do | `EFFECTS`, the curve, and what of `BLOOM`, `CHROMATIC_ABERRATION`, `COLOR_LUT` with that, `VIGNETTE`, `GRADED`, `AUTO_EXPOSURE` and `DEBAND_DITHER` the camera has. The curve is one of those above, or `LATER_CURVE` with `AGX`, `SOMEWHAT_BORING_DISPLAY_TRANSFORM` or `KHRONOS_PBR_NEUTRAL` | fragment |
| `tinyecs::auto_exposure` | none or `COUNT` | compute, only with `CanDrawIndirect` |
| `tinyecs::fxaa` | `EDGE_THRESH_` and `EDGE_THRESH_MIN_`, each with `LOW`, `MEDIUM`, `HIGH`, `ULTRA` or `EXTREME` after it | fragment |
| `tinyecs::smaa` | one of `LOW`, `MEDIUM`, `HIGH` and `ULTRA`; `HIGH_OR_MORE` with the last two; and `EDGES`, `WEIGHTS` or neither | fragment |
| `tinyecs::contrast_adaptive_sharpening` | none or `DENOISE` | fragment |
| `tinyecs::bloom` | none, `FIRST` or `UP` | fragment |
| `tinyecs::mipmap` | none | both |
| `tinyecs::mesh_culling_mark`, `_rank`, `_sum`, `_write`, `_draws` | none; the first also `RANGES`, for lists with a [range](#coarser-from-afar) | compute, only with `CanDrawIndirect`; without your own version of one the CPU culls, which is reported |
| `tinyecs::occlusion_culling` | none or `LATE` | compute, only with `CanDrawIndirect` and `CanPrepass`; without your own version [what is hidden](#what-is-hidden) is drawn, which is reported |
| `tinyecs::depth_pyramid` | none, `FIRST`, or `FIRST` and `SAMPLES` | the same |

**With `CanPrepass`, `tinyecs::mesh3d_vertex` must give the same position with `PREPASS` and without, to the last bit**, or lit meshes have holes or flicker. Compute it in the same way in both, and keep the `@invariant` that it
has in WGSL: `precise` in HLSL, `invariant` in GLSL.

The lamps of a lit shader are in three storage buffers of `@group(3)`, for all cameras together: `@binding(10)` the point and spot lights, `11` the clusters, and `12` the indices of the lights in each. A version of your
own has to find the cluster of a pixel exactly as `tinyecs_cluster_of` in `PbrShader.cs` does, or lamps go out.

Two things of `@group(3)` in a lit shader depend on the device: `@binding(3)`, the shadow maps of point lights, is there only with `CanReadCubeArrays`, and `@binding(9)`, the ambient occlusion, only with
`CanCompute`.

**What only some scenes light with is defined for all lit shaders of a frame**: `LIGHT_PROBES` or `IRRADIANCE_VOLUMES`, `MORE_SURROUNDINGS` with either, `RECT_LIGHTS`, `ATMOSPHERE`, `SCREEN_SPACE_REFLECTIONS`, `SCENE_DEPTH`, `CLUSTERED_DECALS`, `ORDER_INDEPENDENT_TRANSPARENCY`, and `MORE_LIGHT` with any. The uniform `Lights` is longer then, and `@group(3)` has more: `@binding(14)` the probes and volumes in a storage buffer, `15` and `16` the
maps of the probes, each a `texture_cube_array`, `17` the light of the volumes, `18` the rectangles in a storage buffer, `19` a texture of the air, `20` what is mirrored, `21` the depth that a `ForwardDecal` lies on, `22` the `ClusteredDecal`s in a storage buffer, `23` their images, and `24` the buffer that keeps what blends. The clusters of those follow the ones with the lamps of the same camera. With `ATMOSPHERE` they import `tinyecs::atmosphere`. `PbrShader.cs` is what they mean.

**For meshes that joints bend or that have a face, each shader of a 3D mesh has `SKINNED` besides**, the vertex and the fragment shader, that of a shadow map and of the prepass too. It says nothing to a fragment shader. The vertex shader gets the joints and weights of a vertex and the places of two
matrices for each instance, from `@location(9)` on, and the matrices of all joints in a storage buffer at `@group(1) @binding(1)`. For the face it gets where the list of its expressions begins, `@location(13)`, and the number of the vertex in its mesh, `14`, and two more storage buffers: `@binding(2)` the differences of all morph targets, `3` the lists.
All three are there for each such mesh: one without a face has an empty list, and one without joints its own matrix. `Mesh3dShader.cs` is what it has to compute.

**Meshes that fade** have `VISIBILITY_RANGE_DITHER` in both shaders, lit and in the prepass, but not in shadow maps, and one more input for the vertex shader, the range at `@location(15)`. The fragment shader leaves pixels out as `tinyecs_visibility_range_dither` in `Mesh3dShader.cs` does.

**What only some materials use is defined for all shaders of their meshes**, and then has bindings in `@group(2)` from 11 on: `CLEARCOAT`, `ANISOTROPY`, `DEPTH_MAP`, `TRANSMISSION` and those that begin or end so, `THICKNESS_TEXTURE`, `SPECULAR_TEXTURE`, `SPECULAR_TINT_TEXTURE`, `LIGHTMAP_EXPOSURE` and `FORWARD_DECAL`,
and `MORE_OF_IT` with any of them. `StandardMaterial.cs` has the list. With `SPECULAR_TRANSMISSION` there is `@group(3) @binding(13)`, the picture so far. A mesh that shows a [lightmap](#lightmaps) has `LIGHTMAP`, the image and its sampler at `@group(1)`, `@binding(1)` and `2`, and where they
are lit three more inputs for the vertex shader, from `@location(9)` on. A version of your own that finds a define it does not know should say so.

The functions are called `vertex`, `fragment` and `compute`. The numbers of `@group`, `@binding` and `@location` are those of the layouts and vertex buffers of the
`PipelineDescriptor`: your version keeps them.

### The window

`Configure` gets a `WindowHandle` with the handles of the operating system, which is what Vulkan, Direct3D and Metal take: `SdlWindowPlugin` works with those as it is. A
library that needs the window made in its own way, as OpenGL does, or that wants its own object, as SDL_GPU does, comes with its own
window plugin: see [Another window library](#another-window-library). A device that only draws into images returns false from `Configure` and `Acquire`.

For [several windows](#several-windows) say true for `CanDrawToWindows`, and keep what you make for each `WindowHandle` until `FreeWindow` names it. `Configure` says which window `Acquire` and `Present` that follow are about; there is one frame for each window. A device
that leaves it false needs no change: it shows the primary window, and the renderer reports once that it cannot show the others.

### Check it

In tests of your own, `new RenderHarness(device: yours)` draws into an image with your device, and `ReadImage` gives its pixels. The renderer's own tests share one
`WgpuDevice`, so they do not test yours.
`SceneKeepsTheRules` in `BlankDeviceTests.cs` has one of everything that is drawn. `BlankDevice` also finds what a drawer or painter of your own
does wrong, without a GPU, and lists it in `Mistakes`. With `HasDepthClamp`, `HasLines`, `HasCubeArrays`, `HasPrepass`, `HasCompute` or `HasIndirect` false it is a GPU without that. A compute pipeline that writes more than four textures is a mistake too. It does not look at sizes, the samples of targets and pipelines, shaders, whether a pass has the depth that its pipelines use, and
what buffers and textures were made for, except textures that are copied, read or written by a shader.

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

## Names that changed

wgpu and the window's types were part of `TinyEcs.Bevy.Render`, and are now in projects of their own:

| Before | Now |
|---|---|
| `new RenderPlugin()` | `new WgpuPlugin()`, in `TinyEcs.Bevy.Render.Wgpu`: reference that project |
| `RenderPlugin.ForceFallbackAdapter` | `WgpuPlugin.ForceFallbackAdapter` |
| `RenderDevice.Create`, `RenderDevice.IsAvailable` | `WgpuDevice.Create`, `WgpuDevice.IsAvailable` |
| `Window`, `PrimaryWindow`, `PresentMode`, `WindowSystem`, `WindowHandle`, `WindowEvents` | The same names in `TinyEcs.Bevy.Windowing` |
| `RenderApp.Device.Device`, `.Queue`; the same of `UiPaintContext.Device`: wgpu's own | `((WgpuDevice)renderApp.Device).Device`, `.Queue`; `((WgpuDevice)context.Device).Device` |
| `RenderPass.Encoder`, `UiPaintContext.Pass`: wgpu's encoder | A `PassEncoder`; `WgpuDevice.Native` gives wgpu's |
| `GpuImage.Texture`, `View`, `Sampler`: wgpu's handles | Ids; `WgpuDevice.Native` gives wgpu's |
| `RenderPass.Format`: wgpu's format | A `TextureFormat`; `WgpuDevice.Native` gives wgpu's |

Two things changed that the compiler does not find, in a drawer that calls wgpu itself:

- **Depth** goes the other way: it is 1 at the near plane and 0 at the far one, and is cleared to 0. A pipeline that compared with
  `LessEqual` compares with `GreaterEqual`.
- **The view's uniform** at `@group(0)` is larger: the `minBindingSize` of your layout goes from 64 to 160.

Two things look or work differently in 3D than before there was `Hdr`:

- **The default tone curve** of a `Camera3d` is `TonyMcMapface`, as in Bevy. It was `ReinhardLuminance`: insert that if your colours are to stay as they were.
- **`PbrInput`** in shaders has a new last field, `fog`: a shader that calls its constructor does not compile any more. Use `pbr_input_new()`.

One thing changed with ambient occlusion, TAA, motion blur and depth of field:

- **A `PrepassFragmentShader`** that returns nothing keeps its shadows, and only those: a `Mask` with one is left out of the [prepass](#the-prepass), which is reported once a camera has one of these effects. Let it return a
  `tinyecs_PrepassOutput`, as [here](#a-3d-material-of-your-own).

Four things changed when lamps went into [clusters](#many-lamps) and the work onto several cores. Only for the last one may a shader of yours have to change:

- **All point and spot lights shine**, not only the 64 nearest: a scene with more of them is brighter.
- **A `Parent` that was inserted by hand** no longer moves an entity with the parent that has it among its `Children`: link with `AddChild`, as [here](#transforms).
- **`RenderPhases`** has one item in `Opaque` and `AlphaMask` for all 3D meshes that have the same material and buffers, not one for each mesh. That matters only to a system of yours that counts them.
- **A lit shader of yours** that reads `lights.points`, `lights.point_count` or `lights.caster_count`, or that calls `fetch_spot_shadow` or `fetch_point_shadow` with an index, does not compile any more, as the two now take the
  light: use `apply_pbr_lighting`, as [here](#a-3d-material-of-your-own). None of these names was ever documented.

If you wrote a [device of your own](#another-implementation):

- **`RenderDevice.Write` for textures** has a new last parameter, `int layer`: the layer to write to. Without it your override does not compile.
- **Three new values** compile without you, but your device has to know them: `TextureFormat.Rgba16Float`, with 8 bytes for each pixel in `Write`, `ViewKind.Cube` and `BindingKind.CubeTexture`.
  They are used without `Hdr` and without a sky too: the first in every game, the others in every one with `PbrPlugin`.
- **`CanPrepass` and `CanCompute`** are new, and false until you override them. Until then the renderer asks nothing new of your device, and TAA, ambient occlusion and the two blurs are left out, which is reported.
- **Shaders**, if you bring your own version of them: `tinyecs::final_pass`, `fxaa`, `bloom`, `skybox` and `environment_filter` are new, `tinyecs::blit` is the vertex shader of the first three, and those of
  sprites, `ColorMaterial` and `StandardMaterial` have changed. The effects with a prepass have [their own](#shaders-1).
- **Lamps in clusters** add nothing to `RenderDevice`, but a fragment shader now reads three storage buffers. A device that translates the text of shaders goes on working. One with its own versions has to change that of
  `tinyecs::standard_material`, and those of the game's materials that are lit: the array of 64 lights is gone from the uniform at `@group(3) @binding(0)`, whose other fields have moved, and the lamps are
  in [three buffers](#shaders-1).

Five things changed when meshes went into [shared buffers](#meshes) and 3D meshes were [kept and culled on the GPU](#many-things):

- **`@builtin(vertex_index)`** in a vertex shader of yours counts from where the mesh begins in its buffer, no longer from 0, as in Bevy. `VertexInput` and all else stay.
- **Surfaces in the very same place**: which of two meshes wins may differ from before when they are in different buffers. It stays the same from frame to frame.
- **`ViewVisibility`** says whether a 3D mesh is seen, and no longer settles it: one that you set to false after `VisibilitySystems.Check` is still drawn. Hide with `Visibility` or `RenderLayers`.
- **A device of yours** has to take the first index and the base vertex in `RecordDrawIndexed`: it does not compile without. `MaxBufferSize`, `CanDrawIndirect` and what comes with it are up to you.
- **A mesh without the tangents** that its material needs is reported as soon as it is in the scene, not when it is first seen.

Four things changed when meshes with joints began to [move](animation.md):

- **A model with a skin** stands where its joints are, no longer where the node of its mesh is, as the format asks.
- **`Gltf.Warnings`** no longer says that skins and animations are not read. It says that animations are left out, when there is no `AnimationPlugin`, or `FromFile` did not get the clips and the graphs.
- **A file with a damaged animation or skin** was loaded without it. Now it throws an `InvalidDataException`, as with anything else that is damaged, also when animations are left out: with two keys at the same time, for example, or `JOINTS_0` without `WEIGHTS_0`.
- **A device of yours** has to know two new values of `VertexFormat`, `Uint16x4` and `Unorm16x4`, and let a vertex shader of 3D read a storage buffer. They are used only for meshes with `Joints`. If you bring your own shaders, `tinyecs::mesh3d_vertex` has a [new define](#shaders-1), `SKINNED`.

Five things changed when [faces](animation.md#faces) began to move. The first three matter only for models with morph targets, which were loaded without them before:

- **The weights of the file show** from the first frame on.
- **They are always drawn as bent meshes are**, also while all weights are 0. So a vertex shader of yours gets `SKINNED` for them, with [what that means](animation.md#a-shader-of-your-own): changes of `x_axis` to `origin` before `mesh3d_vertex` do not count, and one that reads the `previous_` axes is left out of the prepass.
- **A file with damaged morph targets throws** an `InvalidDataException`, as with wrong numbers of targets or weights. Weights of a mesh that has no targets are only left out, with a warning.
- **A device of yours** has to let a vertex shader of 3D read three storage buffers instead of one, also for characters without a face. Nothing else is new. If you bring your own shaders, `tinyecs::mesh3d_vertex` with `SKINNED` has [more to do](#shaders-1).
- **On DirectX 12 the first bent mesh** takes a little longer to compile, also a character without a face: in one measurement its shader for shadow maps 41 instead of 23 ms, that for the prepass 69 instead of 45, and the lit one 0.93 instead of 0.91 seconds, which is less than two runs differ.

Three things changed when `StandardMaterial` got [clearcoat, relief, glass and leaves](#clearcoat-and-anisotropy) and [lightmaps](#lightmaps). What uses none of it is drawn with the same calls as before, by shaders that do the same. Their text has other empty lines and commas, which counts only for a device that knows shaders by their text:

- **Models** that ask for them in their file, with the [extensions that are read now](#models), look as the file says: glass that was solid before lets light through, for which the camera draws a pass more. A model with `TEXCOORD_1` takes 8 bytes more for each vertex.
- **A device of yours** gets `PassDescriptor.KeepSamples`, only from cameras that see glass and have `Msaa`. One that ignores it draws the edges in front of the glass wrong.
- **If you bring your own shaders**, `tinyecs::standard_material` has [new defines](#shaders-1). Without one of them it does what it did.

One thing changed with [what is hidden](#what-is-hidden), and only for a device of yours: a pass with the `LoadOp.Load` goes on with what is in its second target too, which was cleared to 0 always. That and the `Stride` of 0 come only from cameras with `OcclusionCulling` and meshes that fade.

One name moved when there was [text in the world](#text-in-the-world): `Font` is in `TinyEcs.Bevy.Render`, no longer in `TinyEcs.Bevy.UI.Render`. Add the `using` where it is missing.

`RenderPlugin` without a `Device` throws, and names `WgpuPlugin`. Without a GPU `WgpuPlugin` throws before it adds anything, while
`RenderPlugin` had added `TransformPlugin`, `CameraPlugin` and the assets by then: a game that goes on without drawing adds what it needs of them.

## Known limits

- `Changed<GlobalTransform>` is not maintained: it does not see an entity move. Compare
  with the last value if you need it.
- **Colours.** Sprites and meshes blend in linear space, as in Bevy. The UI blends sRGB
  bytes, as browsers do. The same translucent colour looks different in the two.
- **Translucent images of a camera.** What was drawn into an image is multiplied by its alpha. Sprites and
  the UI allow for that; `ColorMaterial` and materials of your own do not, so where such an image is
  translucent it is too dark. Give the camera an opaque clear colour, or divide by the alpha in your shader.
- **Translucent UI in an image.** On a sprite it looks right, unless a camera draws to the same image: where
  that leaves the image translucent, the UI over it is too dark. The two multiply by alpha in different spaces, and
  a pixel does not say which it was. Give the camera an opaque clear colour.
- **Images that only the UI draws to**, or passes of your own, hold sRGB values times alpha, the clear colour too. Sprites allow for that, and
  smooth such an image in sRGB values, not in linear ones: scaled, also an opaque one looks a little different when a camera
  begins or stops drawing to it. `ColorMaterial` does not allow for it: use an opaque `ClearColor`. A shader of your own
  has to encode the sample back to sRGB, divide it by its alpha, and then convert it to linear.
- **DirectX 12** freezes for about a second when a kind of lit material is first drawn, and for less with DXC: see [How fast](#the-render-app), at its end.
- **DirectX 12 on NVIDIA cards.** With `Msaa`, edges below something see-through are less smooth than on Vulkan. It is a fault of the driver, seen on an RTX 4080. Use Vulkan, or `Fxaa` with `Msaa.Off`.
- **Culling.** `Bounds2d` of a sprite and a mesh, and `Aabb` of a `Mesh3d`, are computed every frame: one you set is
  overwritten. `NoFrustumCulling` is the way out. That of a mesh with joints is around where these are.
- **Tiling.** With more than about 16 million tiles on an axis a tiled sprite is wrong.
- **UI.** Two root nodes that touch can part or overlap by a pixel at fractional scales: put them
  in one root. In the text editor an emoji is one character, but what is made of several (a family, a flag,
  a letter with a separate accent) takes several steps to cross or delete. The CSS `line-height` and
  `letter-spacing` of an `input` or a `textarea` do nothing. Text is laid out every
  frame: about 1 ms for 10,000 letters. Image files of a page are not watched, a missing one
  is not tried again, and those that were loaded stay in memory until the app ends.
- **Many 3D meshes.** One thing that comes or goes makes the whole list of its material type anew in that frame, and all of it is sent. A thing outside of all views still costs its comparison, its
  transform and its visibility: with a tenth of 100,000 in view the CPU does more than it did when only what was seen was extracted. What is hidden is drawn, unless the camera has [`OcclusionCulling`](#what-is-hidden).
- **Calls.** One for each material and buffer, in each view. Meshes above 1 MiB (29,127 vertices of 3D, or 262,144 indices) may each have a buffer of their own, and share nothing: a game of only such meshes
  has a call for each. With culling on the GPU wgpu checks each indirect draw, one for each mesh and view: with 20,000 different meshes and a sun of four cascades the check alone costs the CPU 1.4 ms. Without the check
  `vertex_index` would be wrong on DirectX 12, so it stays.
- **Who culls** is chosen by the number of things and calls, not by how much is in view. With nearly as many different pairs of mesh and material as things, that matters: 100,000 things, 2,000 meshes,
  200 materials and 5 views take 30 ms of the CPU in a frame when the CPU culls and 22 ms when the GPU does, with all in view; with a tenth in view 10 and 21 ms. Set `TINYECS_GPU_CULLING=0` for such a scene.
- **The culling shaders** are compiled when a list first goes to the GPU: one frame takes 56 to 170 ms longer.
- **DirectX 12, things that come and go.** With culling on the GPU all matrices and boxes are sent when the list is made anew: with 100,000 things, one coming and one going in each frame costs the GPU
  0.25 ms more at full load than when the CPU culls.
- **Characters.** The GPU bends their vertices anew in each pass, and hiding or pausing one saves the CPU little or nothing: see [what does](animation.md#what-it-costs). What is not there yet is [listed](animation.md#what-is-not-there-yet).
- **Memory for many things.** The buffers of 3D instances, of joints, of [morph targets](#meshes) and of culling grow and never shrink. With a camera, and a sun and a point light that cast shadows, about 30 MiB stay after 50,000 things were
  despawned, until the app ends. With culling on the GPU what the views see takes up to 256 MiB for each type of material, and that stays too when nothing with that type is left. Only what is there for a
  [prepass](#the-prepass) is freed, when no camera has an effect any more.
- **OpenGL** does not work at present. With `WGPU_BACKEND=gl` wgpu refuses every image: "Downlevel flags DownlevelFlags(VIEW_FORMATS) are required". Without the variable it is never chosen: a machine that has nothing else gets "No GPU adapter was found".
- **A stalled desktop ends the game, on Vulkan.** When Windows takes over a second to give the window's next texture, as it can while other
  programs keep the GPU busy, wgpu-native ends the process: "Error in wgpuSurfaceGetCurrentTexture", "Parent device is lost". The device is
  not lost then, and the game cannot catch it. It is a mistake of wgpu, corrected in
  [gfx-rs/wgpu#11000](https://github.com/gfx-rs/wgpu/pull/11000), which no wgpu-native has yet. DirectX 12 does not have it: set `WGPU_BACKEND` to
  `dx12`, or call `Environment.SetEnvironmentVariable("WGPU_BACKEND", "dx12")` before `WgpuPlugin` is added.
- **Two devices.** On Vulkan, an NVIDIA driver can crash when a device draws to a window while another
  device of the same process that did so is still open. Dispose the first one before that. One that was lost in the middle
  of a frame stays open whatever you do, as wgpu-native cannot free it: restart the game then.
- **Tests.** Those that need a GPU are skipped where there is none, as in the GitHub workflow. Run
  them on your own machine.
- **Pace.** Vertical sync is what paces the loop, on Windows for a minimised window too. While there is no
  window to draw to, or one of no size, nothing does: wait in your loop, or it takes a core and more.
- No output for HDR screens: the window has 8 bits for each colour.
- **3D.** A mesh that is flat, with a scale of 0 on one axis, and mirrored on another can only be seen from behind. The limits of lights, shadows, skies, fog and
  models are named where [these are](#3d-and-light), those of `Hdr` and the effects at the [cameras](#light-above-white).
- Linux: the tests that need no GPU pass there, and most of the others with the software Vulkan of Mesa. No window and no real GPU was tried. macOS: written for, never run.
