# TinyEcs
TinyEcs: a high-performance, reflection-free entity component system (ECS) framework for .NET with Bevy-inspired scheduling.

## Key Features

-   **Reflection-free**: No `GetType()` or runtime reflection - perfect for NativeAOT/bflat
-   **Zero allocations**: Designed for minimal GC pressure in hot paths
-   **Cache-friendly**: Archetype-based storage for optimal memory layout
-   **Thread-safe**: Deferred command system with parallel execution support
-   **Modern scheduling**: Bevy-inspired App, stages, system parameters, and plugins
-   **Change detection**: Built-in tick tracking with `Changed<T>` and `Added<T>` filters
-   **Component bundles**: Group related components for cleaner entity spawning
-   **Observer system**: React to entity lifecycle events (spawn, despawn, component changes)
-   **State management**: Enum-based state transitions with OnEnter/OnExit systems
-   **Asset loading**: Images, shaders, fonts, sounds, models and your own files, read in the background (`AssetServer`)
-   **Rendering**: Sprites, 2D meshes, 3D with light, shadows, a sky, an atmosphere and fog, glTF models that move, tile maps, glass, reflections, decals, light probes, bloom, TAA, ambient occlusion, motion blur, depth of field, colour grading, occlusion culling, your own materials and the UI through wgpu, in SDL 3 windows (`TinyEcs.Bevy.Render`, `TinyEcs.Bevy.Pbr`, `TinyEcs.Bevy.Gltf`)
-   **Animation**: Clips that fade into each other, move a part of the body, are added on top and trigger events, for models with joints and faces, and any field of any component (`TinyEcs.Bevy.Animation`)
-   **Audio**: Sounds that entities play, also with a place in the world, on any sound library; one on SDL_mixer 3 is included (`TinyEcs.Bevy.Audio`, `TinyEcs.Bevy.Audio.Sdl`)
-   **Scenes**: Savegames, levels and prefabs as text, without reflection (`TinyEcs.Bevy.Scene`)
-   **WASM modding**: Load sandboxed WebAssembly component mods at runtime (`TinyEcs.Bevy.Modding`)

## Requirements
-   Core ECS (`TinyEcs`): .NET 8.0 / 9.0 / 10.0 / 11.0
-   Bevy layer (`TinyEcs.Bevy`): .NET 9.0 / 10.0 / 11.0

## Getting Started

Clone with submodules. Only the WASM-modding layer needs them, and with it `TinyEcs.slnx`; for the other projects a plain clone is enough.

```bash
# either clone recursively...
git clone --recurse-submodules https://github.com/andreakarasho/TinyEcs.git

# ...or, if already cloned, pull the submodules
git submodule update --init --recursive

cd TinyEcs
dotnet build TinyEcs.slnx
```

## Status

Active development - API stable for core features. Production-ready for single and multi-threaded scenarios.


# Documentation

## World
### Create an entity

```csharp
var world = new World();

// Get or create a new entity
EntityView entity = world.Entity();

// Get or create an entity with a specific name
EntityView entity = world.Entity("Player");

// Get or create an entity with a specific id
EntityView entity = world.Entity(1234);
```
---
### Delete an entity

```csharp
var world = new World();
EntityView entity = world.Entity();
entity.Delete(); // or world.Delete(entity);
```
---
### Entity exists

```csharp
bool exists = entity.Exists(); // or world.Exists(entity);
```
---
### Set component/tag
Components are the real data that an entity contains. An array will be allocated per component. You can access to the data using the `world.Get<T>()` api.
Tags are used to describe an entity. No data will get allocated when adding a tag. Tags are not accessible from the `world.Get<T>()` api.

Requirements:
- must be a `struct`

```csharp
EntityView entity = world.Entity()
    // This is a component
    .Set(new Position() { X = 0, Y = 1, Z = -1 })
    // This is a tag
    .Set<IsAlly>(); 

struct Position { public float X, Y, Z; }
struct IsAlly;
```
---
### Unset component/tag

```csharp
entity.Unset<IsAlly>()
      .Unset<Position>();
```
---
### Has component/tag

```csharp
bool isAlly = entity.Has<IsAlly>();
bool hasPosition = entity.Has<Position>();
```
---
### Get component
Attention: you can query for a non empty component only!
```csharp
ref Position pos = ref entity.Get<Position>(); // or world.Get<Position>(entity);
```
---
### AddChild/RemoveChild
`AddChild` will add a component called `Children` to the parent entity and `Parent` to each child.
`Children` contains a list of all entities associated to the parent.
A child can have an unique parent only.

```csharp
var root = world.Entity();
var child = world.Entity();
var anotherChild = world.Entity();

root.AddChild(child);
root.AddChild(anotherChild);

ref var children = ref root.Get<Children>();
foreach (var child in children) {
}

// Remove the child from the parent
root.RemoveChild(anotherchild);

// This will delete all children too
root.Delete();
```
---
### Typed relationships
Use `Parent<TKind>` / `Children<TKind>` for multiple relation kinds. `TKind` is any tag struct.

```csharp
struct Owns;
struct LikesEntity;

world.AddChild<Owns>(player, sword);
world.AddChild<LikesEntity>(player, npc);

EcsID owner   = world.GetParent<Owns>(sword);
var inventory = world.GetChildren<Owns>(player);

world.RemoveChild<Owns>(sword);
```

Non-generic `Parent`/`Children` unchanged. Default cleanup: `UnlinkDescendants` (non-generic uses `DeleteDescendants`).

## Bevy-Inspired App & Scheduling

TinyEcs includes a powerful scheduling layer inspired by [Bevy](https://bevyengine.org/), bringing modern ECS patterns to .NET.

### Quick Start with App

```csharp
using TinyEcs;
using TinyEcs.Bevy;

var world = new World();
var app = new App(world, ThreadingMode.Auto); // Auto, Single, or Multi

app.AddResource(new Time { Frame = 1f / 60f });

app.AddSystem((Query<Data<Position, Velocity>> query, Res<Time> time) =>
{
    foreach (var (pos, vel) in query)
    {
        pos.Ref.X += vel.Ref.X * time.Value.Frame;
        pos.Ref.Y += vel.Ref.Y * time.Value.Frame;
    }
})
.InStage(Stage.Update)
.Build();

// Startup runs automatically on the first call.
while (running)
    app.Update();
```

### Stages

Systems execute in predefined stages (in order):
- `Stage.Startup` - Runs once on first frame (always single-threaded)
- `Stage.First` - First regular update stage
- `Stage.PreUpdate` - Before main update
- `Stage.Update` - Main gameplay logic
- `Stage.PostUpdate` - After main update
- `Stage.Last` - Final stage (rendering, cleanup)

Custom stages supported:
```csharp
var stage = Stage.Custom("Physics");
app.AddStage(stage).After(Stage.Update).Before(Stage.PostUpdate);
```

### System Ordering

```csharp
app.AddSystem(ProcessInput)
   .InStage(Stage.Update)
   .Label("input")
   .Build();

app.AddSystem(MovePlayer)
   .InStage(Stage.Update)
   .After("input")  // Runs after ProcessInput
   .Build();
```

Groups of systems are ordered and gated with a `SystemSet`: see
[System sets](docs/bevy.md#system-sets).

### Threading

```csharp
// Parallel execution (default with ThreadingMode.Auto)
app.AddSystem(ParallelSystem).InStage(Stage.Update).Build();

// Force single-threaded (e.g., for UI or graphics)
app.AddSystem(RenderSystem)
   .InStage(Stage.Last)
   .SingleThreaded()
   .Build();
```
---
### System parameters
You can set 0 to 16 parameters in any order of any type per system.
```csharp
app.AddSystem((
    World world,
    Query<Data<Position>> query1,
    Query<Data<Position>, Without<Velocity>> query2,
    Res<TileMap> tileMap
) => {
    // system logic
})
.InStage(Stage.Update)
.Build();
```

#### World
Access to the `World` instance.
```csharp
// Spawn an entity during the startup phase
app.AddSystem((World world) => world.Entity())
   .InStage(Stage.Startup)
   .Build();
```
---
#### Commands
Deferred command buffer for thread-safe entity operations.
```csharp
// Spawn an entity during the startup phase
app.AddSystem((Commands commands) => commands.Spawn())
   .InStage(Stage.Startup)
   .Build();
```
---
#### `Query<TData>`
`TData` is a `Data<T0...TN>` tuple naming the components a system reads or writes (no tags).
Queries are the workhorse system parameter: they pick the entities to operate on and expose their data via `Ptr<T>`.
```csharp
app.AddSystem((Query<Data<Position, Velocity>> query) =>
{
    // Component data via deconstruction
    foreach (var (pos, vel) in query)
    {
        pos.Ref.X += vel.Ref.X;
        pos.Ref.Y += vel.Ref.Y;
    }

    // Entity ID alongside components
    foreach (var (entityId, pos, vel) in query)
    {
        Console.WriteLine($"Entity {entityId.Ref}: pos=({pos.Ref.X}, {pos.Ref.Y})");
    }
})
.InStage(Stage.Update)
.Build();
```


Use `View<T0...TN>` in place of `Data<T0...TN>` when the system only reads: such systems can run in parallel. When it reads some and writes others, mark those that it reads: `Data<Read<Velocity>, Position>`, with the value at `vel.Ref.Value`.

#### `Query<TData, TFilter>`
Filters help you to express a more granular search.

##### `With<T>` 
This will tell to the query to grab all entities that contains the type `T`. `T` can be a component or a tag.
```csharp
Query<
    Data<Position, Velocity>,
    With<Mass>
> query
```

##### `Without<T>` 
This will tell to the query to exclude from the query all entities that contains the type `T`. `T` can be a component or a tag.
```csharp
Query<
    Data<Position, Velocity>,
    Without<Mass>
> query
```

##### `Changed<T>`
The query will check if `T` is changed from last execution.
```csharp
Query<
    Data<Position, Velocity>,
    Changed<Position>
> query
```

##### `Added<T>`
The query will check if `T` has been added from last execution.
```csharp
Query<
    Data<Position, Velocity>,
    Added<Position>
> query
```

##### `Optional<T>` 
This will tell to the query to try to get all entities that contains the type `T`.
Which means the query will returns entities which might not contains that `T`. 
Check if `T` is valid using `Ptr<T>::IsValid()` method.
```csharp
Query<
    Data<Position, Velocity>,
    Optional<Position>
> query

foreach ((Ptr<Position> maybePos, Ptr<Velocity> vel) in query) {
    if (maybePos.IsValid()) {
        maybePos.Ref.X += 1;
    }
}
```

##### `Empty`
Sometime you need to find entities without specifing any `Data<T0...TN>`.
```csharp
Query<
    Empty,
    Filter<With<Position>, With<Mass>, Without<Moon>>
> query
```

##### `Filter<T0...TN>` 
This is to mix all the filters above to create more complex queries.
```csharp
Query<
    Data<Position, Velocity>,
    Filter<Optional<Position>, With<Mass>, Without<Moon>>
> query
```

##### `Or<T0...TN>`
Passes when at least one of its filters does.
```csharp
Query<
    Data<Transform>,
    Or<Changed<Position>, Changed<Rotation>>
> query
```
---
#### Resources

##### `Res<T>` and `ResMut<T>`
Resources are app-owned singletons that systems can borrow read-only or mutably.

```csharp
// Resources live on the App.
app.AddResource(new Time { Frame = 0.016f });
app.AddResource(new Score());

// Read-only access
app.AddSystem((Res<Time> time) =>
    Console.WriteLine($"Delta: {time.Value.Frame}"))
.InStage(Stage.Update).Build();

// Mutable access
app.AddSystem((ResMut<Score> score) =>
    score.Value.Points += 10)
.InStage(Stage.Update).Build();
```

- `Res<T>.Value` returns `ref readonly T` (read-only borrowing)
- `ResMut<T>.Value` returns `ref T` (exclusive write access)

##### `Local<T>`
Per-system persistent state:
```csharp
app.AddSystem((Local<int> counter) => {
    counter.Value++;
    Console.WriteLine($"System A: {counter.Value}");
}).InStage(Stage.Update).Build();

app.AddSystem((Local<int> counter) => {
    counter.Value++;
    Console.WriteLine($"System B: {counter.Value}");
}).InStage(Stage.Update).Build();

// Prints: System A: 1, System B: 1 (separate counters)
```
---
#### Events
Events enable communication between systems. The later stages read an event in the same frame, the stage it is sent in and the earlier ones in the next; then it is gone.

```csharp
struct ScoreEvent { public int Points; }

// Write events
app.AddSystem((EventWriter<ScoreEvent> writer) => {
    writer.Send(new ScoreEvent { Points = 100 });
}).InStage(Stage.Update).Build();

// Read events (each reader reads each one once)
app.AddSystem((EventReader<ScoreEvent> reader) => {
    foreach (var evt in reader.Read())
        Console.WriteLine($"Score: {evt.Points}");
})
.InStage(Stage.PostUpdate)
.Build();
```
---
#### State Management
Enum-based state machines with transition systems:

```csharp
enum GameState { Menu, Playing, Paused }

app.AddState(GameState.Menu);

// Run when entering a state
app.AddSystem((Commands cmd) => cmd.Spawn().Insert(new Player()))
   .OnEnter(GameState.Playing)
   .Build();

// Run when leaving a state
app.AddSystem((Query<Data<Player>> query, Commands cmd) =>
{
    foreach (var (entityId, _) in query)
        cmd.Entity(entityId.Ref).Despawn();
})
.OnExit(GameState.Playing)
.Build();

// Queue a transition (applied after the frame)
app.AddSystem((ResMut<NextState<GameState>> next) =>
    next.Value.Set(GameState.Playing))
.InStage(Stage.Update)
.Build();
```

- `Res<State<TState>>` exposes `.Current` and `.Previous`.
- `ResMut<NextState<TState>>` queues the next transition; it runs after the frame.
- `DespawnOnExit<TState>` on an entity despawns it, with its children, when that state is left.
---
#### System conditions
Use `RunIf` to gate a system on any system parameter. Conditions stack — all must hold for the system to run.
```csharp
class Counter { public int Value; }

app.AddResource(new Counter());

app.AddSystem((ResMut<Counter> c) => c.Value.Value++)
   .InStage(Stage.Update)
   .Build();

app.AddSystem((Res<Counter> c) => Console.WriteLine($"tick: {c.Value.Value}"))
   .InStage(Stage.Update)
   // Run only when the counter is even
   .RunIf((Res<Counter> c) => c.Value.Value % 2 == 0)
   // And when there is at least one entity with Position + Velocity
   .RunIf((Query<Data<Position, Velocity>> q) => q.Count() > 0)
   .Build();
```
---
### Component Bundles

Group related components for cleaner entity spawning:

```csharp
struct PlayerBundle : IBundle
{
    public Position Position;
    public Health Health;
    public Sprite Sprite;

    public readonly void Insert(EntityCommands entity)
    {
        entity.Insert(Position);
        entity.Insert(Health);
        entity.Insert(Sprite);
    }
}

// Use bundle
commands.SpawnBundle(new PlayerBundle
{
    Position = new Position { X = 0, Y = 0 },
    Health = new Health { Value = 100 },
    Sprite = new Sprite { Color = Color.Red }
});
```

### Observers

React to entity lifecycle events:

```csharp
// OnSpawn - fired when entity is created
app.AddObserver<OnSpawn>(trigger => {
    Console.WriteLine($"Entity {trigger.EntityId} spawned");
});

// OnDespawn - fired when entity is deleted
app.AddObserver<OnDespawn>(trigger => {
    Console.WriteLine($"Entity {trigger.EntityId} despawned");
});

// OnAdd<T> - fired when component is added for the FIRST time
app.AddObserver<OnAdd<Health>>(trigger => {
    Console.WriteLine($"Health added first time: {trigger.Component.Value}");
});

// OnInsert<T> - fired when component is added OR updated
app.AddObserver<OnInsert<Health>>(trigger => {
    Console.WriteLine($"Health set to: {trigger.Component.Value}");
});

// OnRemove<T> - fired when component is removed
app.AddObserver<OnRemove<Health>>(trigger => {
    Console.WriteLine($"Health removed: {trigger.Component.Value}");
});

// Entity-specific observers (fire only for specific entity)
commands.Spawn()
    .Observe<OnInsert<Health>>((trigger) =>
        Console.WriteLine($"My health: {trigger.Component.Value}"))
    .Insert(new Health { Value = 100 });

// Entity observer with system parameters (World access hidden internally)
commands.Spawn()
    .Observe<OnInsert<Health>, Commands>((trigger, cmds) =>
    {
        // Spawn a particle effect when health changes
        cmds.Spawn().Insert(new Particle { X = 10, Y = 20 });
    })
    .Insert(new Health { Value = 100 });

// Custom events with On<T>
app.AddObserver<On<CustomEvent>>(trigger =>
{
    Console.WriteLine($"Custom event: {trigger.Event.Message}");
});

// Emit a custom event from a system - Commands wraps it in On<CustomEvent>.
app.AddSystem((Commands commands) =>
    commands.EmitTrigger(new CustomEvent { Message = "Hello" }))
.InStage(Stage.Update).Build();
```

**Available Observer Events:**
- `OnSpawn` - Entity created
- `OnDespawn` - Entity deleted
- `OnAdd<T>` - Component added (first time only)
- `OnInsert<T>` - Component added or updated
- `OnReplace<T>` - Old value about to be overwritten or removed
- `OnRemove<T>` - Component removed
- `On<TEvent>` - Custom user-defined events

### Plugins

Organize code into reusable modules:

```csharp
struct PhysicsPlugin : IPlugin
{
    public float Gravity;

    public void Build(App app)
    {
        app.AddResource(new PhysicsSettings { Gravity = Gravity });
        app.AddSystem(ApplyGravity).InStage(Stage.Update).Build();
    }
}

app.AddPlugin(new PhysicsPlugin { Gravity = 9.81f });
```
---


## Complete Example

A small but complete program that wires entities, a resource, and two ordered systems.

```csharp
using TinyEcs;
using TinyEcs.Bevy;

var world = new World();
var app = new App(world, ThreadingMode.Auto);

// Resources live on the App.
app.AddResource(new Time { Delta = 1.0f / 60.0f });

// Spawn entities in startup using deferred Commands.
app.AddSystem((Commands commands) =>
{
    for (int i = 0; i < 1000; i++)
    {
        commands.Spawn()
            .Insert(new Position { X = i * 10, Y = 0 })
            .Insert(new Velocity { X = 1, Y = 1 });
    }
})
.InStage(Stage.Startup)
.Build();

// Move entities.
app.AddSystem((Query<Data<Position, Velocity>> query, Res<Time> time) =>
{
    foreach (var (pos, vel) in query)
    {
        pos.Ref.X += vel.Ref.X * time.Value.Delta;
        pos.Ref.Y += vel.Ref.Y * time.Value.Delta;
    }
})
.InStage(Stage.Update)
.Label("movement")
.Build();

// Bounce off the screen edges, after movement.
app.AddSystem((Query<Data<Position, Velocity>> query) =>
{
    foreach (var (pos, vel) in query)
    {
        if (pos.Ref.X > 800) vel.Ref.X = -Math.Abs(vel.Ref.X);
        if (pos.Ref.X < 0)   vel.Ref.X =  Math.Abs(vel.Ref.X);
        if (pos.Ref.Y > 600) vel.Ref.Y = -Math.Abs(vel.Ref.Y);
        if (pos.Ref.Y < 0)   vel.Ref.Y =  Math.Abs(vel.Ref.Y);
    }
})
.InStage(Stage.Update)
.After("movement")
.Build();

// Startup runs automatically on the first call.
while (running)
    app.Update();


struct Position { public float X, Y; }
struct Velocity { public float X, Y; }
class Time { public float Delta; }
```

## Modding (WASM)

`TinyEcs.Bevy.Modding` lets you load **WebAssembly component** mods at runtime, inspired by
[wasvy](https://github.com/wasvy-org/wasvy). Mods implement the `tinyecs:modding` WIT contract and
run sandboxed through a [wasmtime-dotnet](https://github.com/andreakarasho/wasmtime-dotnet) fork
(component-model host + WIT source generator). The host stays in control: it chooses exactly which
components and resources to expose, keyed by a string type-path and (de)serialized as JSON — so the
path is reflection-free and NativeAOT-friendly.

```csharp
using TinyEcs.Bevy.Modding;

var config = new ModdingConfig { ModFolder = "ecs-mods" };

// Expose host state to mods by WIT type-path (closed generics + source-gen JSON).
config.Registry.Register("game/position", new ModComponent<Position>(GameJson.Default.Position));
config.Registry.RegisterResource("game/score", new ModResource<Score>(GameJson.Default.Score));

app.AddResource(config);
app.AddPlugin(new ModdingPlugin()); // loads *.wasm from ModFolder, runs setup, dispatches per stage
```

A mod registers systems into the standard stages (`First`/`Update`/`Last`/…) and drives the host ECS
through the bridge — spawn/despawn entities, query, get/set registered components, read/write
exposed resources. The plugin is a no-op when the mod folder is absent, so it is always safe to
install.

Mods must be `wasm32-wasip2` components; a core-wasm module is rejected at load ("rebuild against
the current SDK"). A host that itself runs as a wasm guest (no embedded wasmtime) builds the lib with
`-p:WasmGuest=true -p:ModRelayGuest=true` and sets `ModdingConfig.WasmExecutor`: every mod call is then
relayed over the FlatBuffers wire in `abi/mod-abi.fbs` (`ModRelayBackend` + `ModAbiRunner`) to its
native host, which runs the component mods.

### What a mod can and cannot do

A mod reaches the components, resources, events and functions that the host registers, and the files of its
own folder, which it may also write. Its `mod.json` cannot name a module outside of that folder.

- One call into a mod takes at most `ModdingConfig.MaxCallTime` (5 seconds), and its memory grows to at most
  `ModdingConfig.MaxMemory` (1 GB). A mod that traps ten times is disabled.
- It never changes an entity of another mod or one with `ModHidden`, nor a component registered as read-only.
  `ModHostContext.HostEntityWritable` says which of the host's own entities it may change: all, unless it is set.
- Systems and observers are declared in `setup` only.

These limits stop a mod that is broken, not every one that means harm: a mod can still sleep in a system call,
use its full time in every call, spawn entities without end, or fill the disk. Install only mods you trust.

### Packed columns

Wasmtime converts every element of a list that crosses between host and mod, and one of a single byte
costs as much as one of eight. A mod that reads or writes a component of many entities is therefore
several times faster with the whole column in one `list<u64>` than with a record, a list of bytes or a call
for each entity. The game defines the two functions in its own interface:

```wit
interface columns {
    use tinyecs:modding/ecs@0.1.0.{query, type-path};
    read: func(q: borrow<query>, term: u8, path: type-path) -> list<u64>;
    write: func(q: borrow<query>, term: u8, path: type-path, words: list<u64>);
}
```

```csharp
config.ComponentImports.Add(imports =>
{
    using var i = imports.DefineInstance("game:mod/columns@0.1.0");
    i.DefineFunction("read", (_, args, results, cx) =>
        results[0] = imports.Query(args[0].ToResourceRep(cx)).PackedColumn(args[1].ToByte(), args[2].ToStringValue()));
    i.DefineFunction("write", (_, args, _, cx) =>
        imports.Query(args[0].ToResourceRep(cx)).SetPackedColumn(args[1].ToByte(), args[2].ToStringValue(), args[3]));
});
```

```rust
// Two s32 in one word: x below, y above.
let mut pos = columns::read(&movers, 0, "game:ent/position");
for p in &mut pos {
    let (x, y) = (*p as i32 + 1, (*p >> 32) as i32);
    *p = x as u32 as u64 | (y as u32 as u64) << 32;
}
columns::write(&movers, 0, "game:ent/position", &pos);
```

- The rows are in the order of `query.entities`. Each is the value as the path's binary codec writes it,
  little-endian, filled up with zeros to whole words: three `s32` take two words.
- All values must take the same number of bytes. A component with a string or a list is refused.
- A write needs a `mut` term and a value for every entity. A row that is equal to the entity's value is not
  written, so it does not count as changed.

`tests/TinyEcs.Bevy.Modding.Tests/fixtures/packed-guest` is a whole mod that uses them.

> Requires `net10.0` or `net11.0` and the `external/wasmtime-dotnet` submodule
> (`git submodule update --init --recursive`).

## Rendering

`TinyEcs.Bevy.Render`, `TinyEcs.Bevy.UI.Render` and `TinyEcs.Bevy.Sdl` open a window and draw sprites, text, 2D
meshes with your own WGSL materials, debug lines, and the UI, with the names and defaults of Bevy. `TinyEcs.Bevy.Pbr` adds 3D meshes, lights and
shadows, and `TinyEcs.Bevy.Gltf` loads glTF models. The graphics library, wgpu, is only in
`TinyEcs.Bevy.Render.Wgpu`. Start with
[docs/render.md](docs/render.md), or run the samples:

```bash
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender      # 2D
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender3d    # 3D
```

> Requires `net10.0` or `net11.0`. Checked on Windows only so far.

## Animation

`TinyEcs.Bevy.Animation` plays the animations of glTF models, and clips made in code for any field of any component, with the names and defaults of Bevy. It knows no renderer.
Start with [docs/animation.md](docs/animation.md). The 3D sample above has a figure that walks, waves, breathes and leaves footprints; `-- --model fox.glb` plays the animations of a file.

> Requires `net10.0` or `net11.0`. Checked on Windows only so far.

## Audio

`TinyEcs.Bevy.Audio` plays files, samples and tones, with the names and defaults of Bevy. The sound library, SDL_mixer, is only in `TinyEcs.Bevy.Audio.Sdl`.
Start with [docs/audio.md](docs/audio.md), or run the sample, which is heard:

```bash
dotnet run -c Release -f net10.0 --project samples/TinyEcsAudio    # -- music.ogg
```

> Requires `net10.0` or `net11.0`. Checked on Windows only so far.

## Scenes

`TinyEcs.Bevy.Scene` writes chosen entities and resources to JSON and spawns them again, for savegames, levels and prefabs. The components of the engine are ready for it.
Start with [docs/scene.md](docs/scene.md).

> Requires `net10.0` or `net11.0`.

## Run the pepe game!

```bash
cd samples/TinyEcsGame
dotnet run -c Release
```

## Credits

Inspired by:

-   [entity-component-system](https://github.com/jasonliang-dev/entity-component-system)
-   [flecs](https://github.com/SanderMertens/flecs)
-   [bevy](https://github.com/bevyengine/bevy)

Contains:

-   The tone curve [TonyMcMapface](https://github.com/h3r2tic/tony-mc-mapface) by Tomasz Stachowiak, a table in `TinyEcs.Bevy.Render`, under the
    [MIT licence](src/TinyEcs.Bevy.Render/Assets/Luts/tony_mc_mapface.LICENSE-MIT.txt)
-   Formulas and shaders in `TinyEcs.Bevy.Pbr` after those of [Bevy](https://github.com/bevyengine/bevy), under the MIT or the Apache 2.0 licence. Its ambient occlusion is after
    [XeGTAO](https://github.com/GameTechDev/XeGTAO) by Intel, under the MIT licence

## Cool Design Reference

-   [flecs Manual](https://github.com/SanderMertens/flecs/blob/master/docs/Manual.md)
-   [wasvy](https://github.com/wasvy-org/wasvy) — WASM-based modding/scripting for Bevy
