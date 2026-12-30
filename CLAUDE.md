# CLAUDE Project Brief

## Overview
TinyEcs is a high-performance, reflection-free entity component system (ECS) framework for .NET. It targets zero-runtime-allocation workflows, supports NativeAOT/bflat, and ships with an optional Bevy-inspired scheduling layer that brings modern stage orchestration, observers, system-parameter injection, and component bundles to C# game and simulation projects.

## Core Philosophy
- **Reflection-free**: All component registration and lookups avoid runtime reflection, enabling AOT and high determinism. **This is a strict requirement - no `GetType()`, `GetProperty()`, or other reflection APIs in hot paths.**
- **Zero-allocation**: Designed for minimal GC pressure in hot paths
- **Cache-friendly**: Archetype-based storage for optimal memory layout
- **Compile-time safety**: Strong typing with ref structs and source generation
- **Thread-safe**: Deferred command system for safe multi-threaded execution

## Repository Layout
- `src/TinyEcs/` — Core ECS runtime (world, entity views, archetype storage, queries, entity-tied observers)
- `src/TinyEcs.Bevy/` — Bevy-inspired extensions (App, stages, plugins, global observers, system parameters, bundles, resources, events, states)
- `src/TinyEcs.Bevy.Render/`, `src/TinyEcs.Bevy.Render.Wgpu/`, `src/TinyEcs.Bevy.Pbr/`, `src/TinyEcs.Bevy.Gltf/`, `src/TinyEcs.Bevy.UI.Render/`, `src/TinyEcs.Bevy.Sdl/`, `src/TinyEcs.Bevy.Windowing/` — renderer, its device on wgpu, 3D, glTF models, UI painting, SDL 3 window, window types (see "Rendering")
- `src/TinyEcs.Bevy.Animation/` — clips, graphs and players that move `Transform`s; knows no renderer (see "Animation")
- `src/TinyEcs.Bevy.Scene/` — entities and resources to JSON and back; `docs/scene.md`, its examples are `DocExamples.cs` in `tests/TinyEcs.Bevy.Scene.Tests`: change both. It references `TinyEcs.Bevy` only.
  A new component that belongs in savegames and levels goes into `RegisterRenderTypes`, `RegisterPbrTypes` or `RegisterAudioTypes` of its own project (`RenderTypes.cs` ...), with a value in `EngineTypeTests`:
  with a converter when it has private fields, with a `MapEntities` when it names entities. No plugin calls these methods, as a NativeAOT program without scenes would carry them.
  A `DynamicWorld` keeps JSON and no values, so that instances share nothing; all values are read before the first entity is spawned. `WorldSerializationPlugin.SpawnAnew` lets a root replace its instance.
- `src/TinyEcs.Bevy.Audio/`, `src/TinyEcs.Bevy.Audio.Sdl/` — sounds, and their device on SDL_mixer (see "Audio")
- `src/TinyEcs.Bevy.Modding/` — WASM mods (README, "Modding"). Wasmtime converts each element of a list that crosses, so a mod takes a whole column as `list<u64>`: `ComponentModQuery.PackedColumn`, `SetPackedColumn`.
  Its test mods are Rust crates in `tests/TinyEcs.Bevy.Modding.Tests/fixtures/`, each with a `build.sh`; the `.wasm` beside them is checked in.
  `hostile-guest` is a mod that misbehaves (`HostileModTests`): a new thing that a mod can call gets its misuse there, as a wrong call into Wasmtime ends the process and no `catch` sees it.
- `samples/` — Example programs (TinyEcsAudio, TinyEcsGame with Raylib, TinyEcsRender and TinyEcsRender3d with the wgpu renderer, MyBattleground)
- `tests/` — xUnit test suites covering all features
- `benchmarks/` — Performance evaluation scenarios

## Core ECS (src/TinyEcs/)

### World & Entities
- `World` - Pure ECS storage. Manages entities, components, archetypes, and entity-tied observers. Does NOT own resources, events, or states (those live on `App`).
- `EntityView` - Lightweight handle to an entity with `.Set()`, `.Get()`, `.Has()`, `.Unset()`, `.Delete()`
- Entities are 64-bit IDs with recycling support

### Components
- Must be `struct` types (value types)
- Zero-sized tags supported (e.g., `struct Player {}`)
- Change detection built-in with tick tracking
- Access via `Ptr<T>` (ref struct) for zero-copy reads/writes

### Queries
- `Query<Data<T1, T2, ...>>` - Multi-component iteration
- `Filter<T1, T2, ...>` - Combine multiple filters
- Built-in filters:
  - `With<T>` / `Without<T>` - Component presence
  - `Changed<T>` / `Added<T>` - Change detection
  - `Optional<T>` - Nullable component access
  - `MarkChanged<T>` - Manually mark components as changed
- Queries use `foreach` pattern with ref access via `.Ref`

### Archetypes
- Entities grouped by component signature
- Cache-friendly columnar storage
- Automatic archetype transitions on component add/remove

## Bevy Layer (src/TinyEcs.Bevy/)

### App & Stages
```csharp
var app = new App(ThreadingMode.Auto); // or Single, Multi
app.AddPlugin(new MyPlugin());
app.RunStartup(); // Runs once
while (running) app.Update(); // Run all stages
```

**Default Stages** (in execution order):
- `Stage.Startup` - Runs once on first frame (always single-threaded)
- `Stage.First` - First regular update stage
- `Stage.PreUpdate` - Before main update
- `Stage.Update` - Main gameplay logic
- `Stage.PostUpdate` - After main update
- `Stage.Last` - Final stage (rendering, cleanup)

**Custom Stages**:
```csharp
var stage = Stage.Custom("MyStage");
app.AddStage(stage).After(Stage.Update).Before(Stage.PostUpdate);
```

### Time (`Time.cs`, `FixedTime.cs`, `Timer.cs`; `docs/bevy.md` "Time")
- The host writes `Time` up to `Stage.First`; after it `App.AdvanceClocks` makes it show the game's time (pause, speed of `Time.Virtual`), in a fixed step the step's, and at the end of the frame the host's again. Without pause and speed it is bit for bit what the host wrote.
- `Stage.FixedFirst` ... `FixedLast` are schedules that `App.RunFixedSteps` runs 0 to n times right before `Stage.Update`. `Time.Virtual.MaxDelta` (250 ms) bounds how many.
- An interface that must go on while the game is paused reads `Time.Real`, as all of `TinyEcs.Bevy.UI` does.
- Events that a fixed system reads are not dropped in a frame without a step (`IEventChannel.ReadInSteps`).
- `Time.Timer` and `Time.Stopwatch` are inside `Time`, as beside it they would be ambiguous with those of .NET.

### System Registration
```csharp
// Fluent API with system parameters
app.AddSystem((Query<Data<Position, Velocity>> query, Res<Time> time) =>
{
    foreach (var (pos, vel) in query)
        pos.Ref.Value += vel.Ref.Value * time.Value.Delta;
})
.InStage(Stage.Update)
.Label("movement")
.After("input")
.SingleThreaded() // Force single-threaded execution
.RunIf(_ => !app.GetResource<GameState>().Paused)
.Build();
```

### System Ordering
- **Declaration order preserved** - Systems run in the order they're added when no dependencies exist
- **Explicit ordering**:
  - `.After("label")` - Run after labeled system
  - `.Before("label")` - Run before labeled system
  - `.Chain()` - Run after the previously added system
- **Topological sort** - Automatically resolves dependency graph
- **Error handling** - Throws exception if label doesn't exist

### System Sets (`src/TinyEcs.Bevy/SystemSets.cs`)
Bevy's `SystemSet`: a named group of systems ordered, nested and conditioned as one. Identity is the
instance, so declare each set once as a `static readonly SystemSet`.
```csharp
public static readonly SystemSet Prepare = new("draw:prepare"), Passes = new("draw:passes"), Finish = new("draw:finish");

app.ConfigureSets(Prepare, Passes, Finish).Chain();          // run in this order
app.ConfigureSets(Passes, Finish).RunIf((Res<Frame> f) => f.Value.Active);
app.ConfigureSets(Passes).InSet(Outer).After(OtherSet).Before(Later);

app.AddSystem(DrawTiles).InStage(Stage.PostUpdate).InSet(Passes).Build();
app.AddSystem(Hud).InStage(Stage.PostUpdate).After(Finish).Build();   // system ↔ set
```
- Sets are stage-agnostic: their ordering links only the systems of one stage; an order whose other side has no system in that stage adds nothing. Unlike a label, a set needs no system registered before it is referenced.
- A set's conditions run **at most once per stage run** (and per OnEnter/OnExit batch), before its first system; every system of the set sees that answer, even if an earlier one changed what the condition reads. A nested set must pass its parents' conditions too.
- `ConfigureSets(a, b).RunIf(...)` gives each set its own copy (Bevy's `distributive_run_if`): for one shared evaluation, condition a parent set.
- An OnEnter / OnExit batch is ordered like a stage (sets, `.After/.Before`, `.Chain()`), among its own systems only; with no edges it runs in registration order.
- Membership resolves when the execution order is built (`App.ResolveSets`, before the topological sort). Nesting a set in itself throws there.
- Sets do not flush commands. A sync point does: `app.AddSystem(new ApplyDeferred()).InStage(s).After(A).Before(B).Build()` applies what was queued so far in the stage and runs the observers it triggers, as a stage end does (always single-threaded). None is inserted automatically (Bevy does): `Query.SetChanged` is deferred too, so auto insertion would flush at almost every edge. `UiPlugin.UiStage` is the example: its steps are sets chained with a sync point between each (`UiPlugin.ChainWithSyncPoints`).

### Threading Modes
- `ThreadingMode.Auto` - Use parallel execution if `ProcessorCount > 1`
- `ThreadingMode.Single` - Force all systems to run sequentially
- `ThreadingMode.Multi` - Enable parallel execution
- **Per-system override**: `.SingleThreaded()` or `.WithThreadingMode(mode)`
- **Batching** - Systems without conflicts run in parallel batches
- **Declaration order in batches** - Nobody overtakes an earlier system that it shares data with (`BuildOneBatch` also counts the access of those it left out)
- **A system that takes the `World`**: unknown access, so it always runs alone (`SystemDescriptor.GetAccess` is null)
- **Around a batch** (`ThreadedSystemExecutor.RunBatch`): conditions are asked before it on the calling thread; commands without a stage to wait for, triggers and `OnSpawn` are kept (`KeepsCommands`, `KeepsSpawned`) and told after it, in order. An observer never runs on a worker
- **Startup stage**: `Stage.Startup` always runs in single-threaded mode regardless of app threading mode. This ensures deterministic initialization and proper resource setup.

### System Parameters

**Query Parameters**:
```csharp
Query<Data<Position, Velocity>> query
Query<Data<Sprite>, Filter<Changed<Position>>> filtered
Query<View<Position, Velocity>> onlyReads              // PtrRO: the refs are read-only
Query<Data<Read<Velocity>, Position>> readsAndWrites   // Bevy's (&Velocity, &mut Position)
```
- `Data<...>` declares that the system writes every component it names, `View<...>` that it writes none, and `Read<T>` inside `Data` that it only reads `T`. This decides what may run in parallel and what `app.FindAmbiguities()` reports: declare no write that is none.
- The value of a `Read<T>` is at `.Ref.Value`. It is a marker and no component (`src/TinyEcs/Read.cs`): `Set`, `Changed<T>`, `Optional<T>` and the other filters name `T` itself, and the world throws otherwise.

**Resource Access**:
```csharp
Res<TimeResource> time        // Immutable resource
ResMut<ScoreTracker> score    // Mutable resource
```
- Resources are owned by `App`, not `World`. Register with `app.AddResource(new T())` and inspect with `app.GetResource<T>()` / `app.HasResource<T>()`.
- Inside systems, always prefer the `Res<T>` / `ResMut<T>` system params over reaching for `App` directly.
- `Res<T>.Value` returns `ref readonly T`, ensuring read-only borrowing
- `ResMut<T>.Value` returns `ref T` for exclusive write access

**Deferred Commands**:
```csharp
Commands commands
commands.Spawn().Insert(new Position { X = 0 });
commands.Entity(id).Insert(new Health { Value = 100 });
commands.InsertResource(new GameSettings());
```

**Events**:
```csharp
EventWriter<ScoreEvent> writer
writer.Send(new ScoreEvent(100));

EventReader<ScoreEvent> reader
foreach (var evt in reader.Read()) { }
```
- Event queues live on `App`. Outside systems use `app.SendEvent(new ScoreEvent(100))`. Inside systems prefer the `EventReader<T>` / `EventWriter<T>` params.

**Local State**:
```csharp
Local<int> counter  // Per-system persistent state
counter.Value++;
```

**Composite System Parameters**:

You can create custom system parameters that group multiple parameters together, reducing clutter and improving code organization. This mirrors Bevy's `SystemParam` derive macro.

```csharp
// Define a composite parameter
public class PhysicsParams : CompositeSystemParam
{
    public readonly Query<Data<Position, Velocity>> MovingEntities;
    public readonly Res<TimeResource> Time;
    public readonly Commands Commands;

    public PhysicsParams()
    {
        MovingEntities = Add(new Query<Data<Position, Velocity>>());
        Time = Add(new Res<TimeResource>());
        Commands = Add(new Commands());
    }
}

// Use in a system (replaces 3 parameters with 1)
app.AddSystem((PhysicsParams physics) =>
{
    foreach (var (pos, vel) in physics.MovingEntities)
    {
        pos.Ref.X += vel.Ref.X * physics.Time.Value.Delta;
    }
}).InStage(Stage.Update).Build();
```

**Benefits**:
- Reduces parameter count (1 composite param vs 3+ individual params)
- Groups related functionality together
- Makes systems more readable and maintainable
- Reusable across multiple systems
- Still maintains proper access tracking for parallel execution

One that implements `ISystemParam` itself passes `Initialize(App)`, `Fetch(App)` and `GetAccess()` on to every inner parameter. `Commands` are found, at any depth, by their `Initialize` (`Commands.FindIn`), never by the type of a top-level parameter. See `docs/bevy.md` "Composite system parameters" and `src/TinyEcs.Bevy.UI/Widgets/`.

### Component Bundles
```csharp
// Define a bundle
struct SpriteBundle : IBundle
{
    public Position Position;
    public Sprite Sprite;
    public Velocity Velocity;

    public readonly void Insert(EntityCommands entity)
    {
        entity.Insert(Position);
        entity.Insert(Sprite);
        entity.Insert(Velocity);
    }
}

// Use bundles via Commands
commands.SpawnBundle(new SpriteBundle { /* ... */ });
commands.Entity(id).InsertBundle(bundle);
```

### Observers
Global observers are registered on `App` (they fan out to all entities). Entity-tied observers are registered through `commands.Spawn().Observe<T>()` / `commands.Entity(id).Observe<T>()` and kept beside the `World`, by entity.

```csharp
// Global observers - react to events on any entity
// AddObserver<T> takes an Action<T>: the trigger alone. What else it needs are system parameters.
app.AddObserver<OnSpawn>(trigger =>
    Console.WriteLine($"Entity {trigger.EntityId} spawned"));

app.AddObserver<OnInsert<Health>>(trigger =>
    Console.WriteLine($"Health added: {trigger.Component.Value}"));

app.AddObserver<OnRemove<Player>>(trigger =>
    Console.WriteLine($"Player removed from {trigger.EntityId}"));

// Observers with system parameters
app.AddObserver<OnDespawn, Res<EntityTracker>, ResMut<Stats>>((trigger, tracker, stats) =>
{
    tracker.Value.LogDespawn(trigger.EntityId);
    stats.Value.EntityCount--;
});

// Filter by entity ID in the observer callback if needed
app.AddObserver<OnInsert<Health>>(trigger =>
{
    if (trigger.EntityId == mySpecificEntityId)
    {
        Console.WriteLine("My specific entity's health changed!");
    }
});
```

**Observer Events**:
- `OnSpawn` - Entity created
- `OnDespawn` - Entity deleted
- `OnInsert<T>` - Component added/updated (includes the component value)
- `OnRemove<T>` - Component removed (includes the component value)
- `OnAdd<T>` - Component added for the first time
- Zero-size tags fire `OnAdd` / `OnInsert` / `OnRemove` too (Bevy fires hooks for ZSTs); the trigger's `Component` is `default(T)`
- `On<TEvent>` - Custom event triggered via `commands.EmitTrigger()`

All triggers implement `IEntityTrigger` interface providing reflection-free access to `EntityId`.

**Entity-Specific Observers** (`commands.Spawn().Observe()`):
```csharp
// Attach observer during entity spawn
commands.Spawn()
    .Observe<OnInsert<Health>>(trigger =>
        Console.WriteLine($"Health: {trigger.Component.Value}"))
    .Insert(new Health { Value = 100 });

// Attach to existing entity
commands.Entity(entityId)
    .Observe<OnInsert<Health>>(trigger => { /* ... */ })
    .Insert(new Health { Value = 99 });
```

**Implementation**:
- Observers are kept by entity in `ObserverState.EntityObservers`, not as a component
- Removed when the entity is gone (`World.OnEntityRemoved`): at a despawn they still get `OnDespawn`, then `OnRemove<T>` of each component
- Completely reflection-free using `IEntityTrigger` interface
- Observers inserted before Insert/Remove commands in queue

**When they fire**: `OnAdd` / `OnInsert` of a direct `entity.Set()` outside of systems wait for the next `app.Update()`. `OnSpawn`, `OnRemove` and `OnDespawn` fire at once, but for `OnSpawn` in a parallel batch, which fires after it.

### State Management
```csharp
enum GameState { Menu, Playing, Paused }

app.AddState(GameState.Menu);

app.AddSystem(StartGame)
   .OnEnter(GameState.Playing)
   .Build();

app.AddSystem(StopMusic)
   .OnExit(GameState.Playing)
   .Build();

// Outside systems (setup/teardown), go through the App
app.SetState(GameState.Paused);
var current = app.GetState<GameState>();
```
- States are owned by `App`. Use `app.AddState<T>()`, `app.SetState<T>()`, `app.GetState<T>()`, `app.HasState<T>()` for direct access.
- Inside systems, prefer the typed system params: `Res<State<GameState>>` exposes the current/previous values (`state.Value.Current`), and `ResMut<NextState<GameState>>` queues transitions (`next.Value.Set(GameState.Playing)`) that apply after the frame.

### On demand, derived states, removals, maths, diagnostics (`docs/bevy.md`)
- `OnDemandSystems.cs`: `app.RegisterSystem` → `SystemId`; `Commands.RunSystem` queues it, `App.RunAskedSystems` runs it wherever commands have been applied. A new place that ends a deferred scope calls it too.
- `DerivedStates.cs`: `app.AddComputedState`, `app.AddSubState`. Sources come first, so registration order is the order to compute in. With one of them all exits run before all enters.
- `RemovedComponents<T>`: a log for each type that a system asks for. A parameter that must know when its system is added, not first run, is an `IAddedParam`.
- `Curves/`, `Bounding/`: maths without plugin or renderer, in the namespace `TinyEcs.Bevy` (one that ends in `Math` would hide `System.Math`). `Render`'s `Aabb` is a component and another thing.
- `Diagnostics.cs`: `DiagnosticsStore`, `app.RegisterDiagnostic` and the plugins for frame times, entity count and the log.

### Plugins
```csharp
struct PhysicsPlugin : IPlugin
{
    public float Gravity;

    public void Build(App app)
    {
        app.AddResource(new PhysicsSettings { Gravity = Gravity });
        app.AddSystem(ApplyGravity).InStage(Stage.Update).Build();
        app.AddSystem(ResolveCollisions).InStage(Stage.PostUpdate).Build();
    }
}

app.AddPlugin(new PhysicsPlugin { Gravity = 9.81f });
```

- Duplicate installs are skipped silently (tracked by type in `_installedPlugins`).
- **Conditional plugins**: plain `if` + `app.IsPluginAdded<T>()` to gate installs.
  ```csharp
  if (!app.IsPluginAdded<PhysicsPlugin>())
      app.AddPlugin(new PhysicsPlugin());
  ```

## Rendering (`docs/render.md`)

Names and defaults follow Bevy 0.20. .NET 10 / 11 only; checked on Windows only (Vulkan, DX12).

- `TinyEcs.Bevy.Render` — cameras, visibility, sprites, `Font` and `Text2d`, `Mesh2d`, `Gizmos`, `IMaterial2d<T>`, the render app. Knows no graphics library, no window library and no UI.
- `TinyEcs.Bevy.Render.Wgpu` — `WgpuPlugin` opens a `WgpuDevice` and adds `RenderPlugin` with it. The only project that uses wgpu; it sees no internals of `Render`.
- `TinyEcs.Bevy.Pbr` — `PbrPlugin`: `Mesh3d`, `StandardMaterial`, `IMaterial<T>`, `PointLight`, `SpotLight`, `DirectionalLight`, ambient light; shadows of the first three (`ShadowRender.cs`: maps are views in `ExtraViews`, drawn anew each frame into the layers of a `ShadowTexture`: one for spot and directional lights, one of cubes for point lights; `Cascades.cs` is the maths of directional ones). Shaders import `tinyecs::pbr` to be lit. The lights of a camera are at `@group(3)`, written before the passes (`LightRender.cs`): suns, shadow matrices and fog in one uniform, point and spot lights in three storage buffers (lights, clusters, indices). In each cluster those that cast come first and have a loop of their own in the shader, which DX12 needs to be fast. `GeneratedEnvironmentMapLight` lights from a cube image: `EnvironmentRender.cs` filters it once into two cubes. `DistanceFog` (`Fog.cs`) is a part of the same uniform. `Skybox` is an `IDrawer`, the first of what is transparent. `Prepass.cs` draws depth, normal and motion before the lit pass, for `AmbientOcclusion.cs`, `TemporalAntiAliasing.cs`, `MotionBlur.cs` and `DepthOfField.cs`: a camera without one of these has none. `Support/LightMath.cs` in the tests is the same formulas on the CPU.
- `TinyEcs.Bevy.Gltf` — `GltfLoader` (system parameter) and `Gltf`: glTF 2.0 models into assets and entities. Its reader (`GltfFile`, `GltfReader`, `GltfAccessor`) checks all of a file and knows no assets; `GltfMeshes` and `GltfMaterials` make the assets. Nothing is added before everything is read. Test files are made by `Support/GltfBuilder.cs`.
- `TinyEcs.Bevy.Windowing` — `Window`, `PrimaryWindow`, `PresentMode`, `WindowHandle`, `WindowEvents`; references `TinyEcs.Bevy` only, so a window needs no renderer.
- `TinyEcs.Bevy.UI.Render` — `UiRenderPlugin` paints `TinyEcs.Bevy.UI`; `UiZoom`, `UiImageDraw`, `IUiPainter`.
- `TinyEcs.Bevy.Sdl` — `SdlWindowPlugin`: window, input, time, `SdlClipboard`. `SdlNativeWindow._has` is a `Window` as the real one is: a field of the component that differs is a request (`Apply`), then what is real is written back (`WriteTo`). What the system may refuse belongs into both.
- Several windows (`WindowSurface.cs`): the primary one is shown in the frame that draws, each other one in a small frame after it, so a program with one window records what it did. `RenderTarget.Window` 0 is the primary one: compare with `RenderTarget.IsSameWindow`. A closed window lives one frame longer than its entity, until the renderer let go of it.

```csharp
app.AddPlugin(new SdlWindowPlugin { Title = "Game", Size = new Vector2(1280, 720) });
app.AddPlugin(new WgpuPlugin());                            // before entities are spawned
app.AddPlugin(new PbrPlugin());                             // 3D; a MaterialPlugin<T> comes after it
app.AddPlugin(new UiRenderPlugin { DefaultFont = font });   // before UiTextEditPlugin
// ... at the end: RenderApp.Dispose(), then SdlWindow.Dispose()
```

**Two apps**: `RenderApp.App` has its own world without entities, only resources.
- `RenderStages.Extract` (game app, after `Stage.Last`) is the only place that touches both: a system copies into `RenderRes<T>`, a resource of the render app. No allocation per frame.
- `RenderStages.Render` runs the render app: `RenderSteps.PrepareAssets` → `PrepareViews` → `Queue` → `PhaseSort` → `Prepare`, then the schedule `Core2d` or `Core3d` once per camera, then `Finish` (`FinishSets.Ui`, `FinishSets.Present`).
- A new kind of thing to draw: an `IDrawer` in `RenderPhases`, items added in `Queue`, buffers uploaded in `Prepare` `.After(PrepareSets.Phases)`. `SpriteRender.cs`, `MeshRender.cs` and `Mesh3dRender.cs` are the examples.
- Meshes, 2D and 3D, lie in a few shared buffers (`Mesh2d/MeshBuffers.cs`): draw with a first index and base vertex, which `vertex_index` includes.
- `MeshList.cs` keeps every 3D mesh of a material type, seen or not, in drawing order (`MeshGroups` finds the places, as a stable sort would). Each frame compares all of them with the world, as a write through `.Ref` leaves no mark; moves, hiding, layers and boxes change the `MeshTable` in place and only marked blocks are sent (`TakeChanges`). It is made anew (`Remakes`) when the entity, mesh, material, mirroring or `NotShadowReceiver` at a place of the walk differs (spawn, despawn, archetype move), the count differs, `ListVersion` of `GpuMeshes` or `GpuMaterials` went on, or a prepass begins.
- Tiles (`Tilemap/`): a chunk is one quad whose fragment shader finds the tile, with gradients of the whole chunk, or a line shows at each tile. `TilemapDrawer` compares the tiles in view with its copy and sends the runs that differ.
  A tileset is an image with `ArrayLayers`. `textureNumLayers` returns the number of mipmaps on DX12: give a shader the number of layers.
- A `Text2d` with its `Text2dSpan` children is one text of several `TextRun`s: `LineBreaker` breaks both this and the texts of the UI, which are one run. `TextLines` keeps letters, runs and lines of the frame.
- One `PhaseItem` per batch (same material and buffers; mirrored meshes, and those with `NotShadowReceiver` while a light casts shadows, are batches of their own) and view in `Opaque` and `AlphaMask`, a draw per group (mesh) in it; what blends is one item per mesh.
- Culling (`MeshCulling.cs`): the same five steps in C# and in WGSL, line by line in one file: change both. `GpuCulling.cs` chooses: the GPU from 5,000 things and 25 per indirect call (`CullingSettings`; `TINYECS_GPU_CULLING` 0 never, 1 always). `ViewVisibility` is not read for 3D. Tests set `CullingSettings.Mode`, `FewThings`, `ThingsPerCall`, or take `[BothWays]`; `Mesh3dDrawer<T>.IsOnGpu` says who culled.
- `VisibilityRange`: `MeshTable.Ranges` has one for each group; both ways of culling ask it (`IsInRange`, define `RANGES`), and so do picking and `ViewVisibility`. What fades has pipelines with `VISIBILITY_RANGE_DITHER` and its range at location 15. It is a part of the key of a group: another range remakes the list.
- `OcclusionCulling` (`OcclusionCulling.cs`): in the pass "mesh culling" what the last `DepthPyramid` hides is taken from the bits of the camera; the prepass draws the rest; `Prepasses.Draw` then has `HideLate` find by the new depth what is drawn late and what is drawn in all, in a `CullBuffers` of its own that
  shares the table. The old depth settles only the order: never let the picture depend on it. What is drawn nearer than its box needs `CullBounds.NeverHidden`. The proof is `ThePictureIsTheSame`; after a change also with `TINYECS_OCCLUSION_SCENES=250,1`, on both APIs.
- A device may give the id of what was released to the next: keep a bind group by the object that it was made with, or make the new buffer before the old one goes.
- What only some materials use is a bit of `IMaterial.Features` (`StandardMaterial.Used`): each combination is a `MaterialVariant` with its defines, bindings of its own from 11 on (`More`, `MoreOfIt`) and its pipelines. What is not used is in no shader:
  `ClearcoatTests.WhatIsNotUsedIsInNoShader`. A new one needs a bit, its name in `s_features`, a field at the same place in both structs, and `#ifdef` around all of it.
- Glass (`SpecularTransmission`) goes into `ViewPhases.Transmissive`: `Core2d.cs` ends the pass, copies the picture (`CameraTexture.TryGetBehind`) and begins another, once for each step. `RenderPhases.Draw` with a step says what each of them draws.
- There is a `MeshList` and a `Mesh3dDrawer` for each `MeshKind`: usual, bent, with a `Lightmap`. In that of lightmaps `MeshTable.Before` has the `LightmapPlace` instead of where a thing was, also without a prepass. `MeshBuffers` have a part for `MeshExtras` only when a mesh has it.
- Bind groups: 0 the view, 1 what the drawer needs (in 3D the alpha threshold, then joints or the lightmap), 2 the material, 3 the lights, shadow maps, environment maps and ambient occlusion (3D only; in the prepass its own uniform).
- The prepass draws the lists `Opaque` and `AlphaMask` a second time, with the drawers that are an `IPrepassDrawer`: only that of `Mesh3d`. The lit pass goes on with its depth. `Prepasses` keeps the `CameraRecord` of each camera: its matrix of the last frame and the history of TAA.
- An effect that reads the picture of a camera draws into `CameraTexture.TryGetOther` and then calls `Swap`, so that what follows reads the new one, or draws back, as depth of field does. The order is `EffectSets.Temporal` → `MotionBlur` → `DepthOfField`, then the bloom.
- Something else to draw from than a camera, as a shadow map, is a view in `ExtraViews`: it has a phase and is queued and sorted like a camera, but its owner runs the pass. `ShadowRender.cs` is the example: `Core3dSets.Shadows` for directional lights, once per camera; the maps of spot and point lights are drawn once, after `Prepare`.

**Effects on the finished picture** (`FinalPass.cs`, `FinalEffects.cs`, `EdgeShaders.cs`) **and what is drawn for them**:
- Grading, the later curves, dithering, exposure, aberration and vignette are defines of one last pass (`FinalParts`): a camera without them keeps the old shader and layout. FXAA, SMAA and sharpening follow it on 8 bits.
- What some lit scenes only have is a `LightParts` flag: a define, bindings of `@group(3)` (free from 25 on) and nothing without it. `FinalEffectsTests.WithoutTheEffectsNothingOfThem` lists defines and labels of all: add yours.
- `ForwardDecal` is a mesh whose `DepthFadeFactor` puts it on the copied depth (`SceneDepths`); `ClusteredDecal` goes by a second set of clusters after that of the lamps.
- `OrderIndependentTransparency.cs` needs `RenderDevice.CanWriteInFragments`. The GPU runs overlapping fragments in another order each frame: nothing may depend on it.

**Text and gizmos** (`Text/`, `Gizmos/` of `Render`; neither records anything while there is none):
- Letters of a `Text2d` are made in the size a camera shows them in (`Text2dDrawer.GlyphSize`), for each camera anew, and upright ones begin at whole pixels: `LettersAreAsTheFontMakesThem` compares them with the font.
- A `Gizmos<T>` has a list of its own that no other thread writes, and tells `GizmoConfigStore` of it at the first line of a frame; `ExtractedGizmos` empties them all. They are drawn in the order the parameters were made.
- `vertex` in `GizmoRender.cs` cuts a line at the near plane before it divides by w. Gizmos have a Z of infinity in `Transparent`: the last of a pass.
- `AabbGizmoConfigGroup.DrawAll` shows the boxes things are culled by; in the 3D sample the key G or `--gizmos`.

**Tools for developers** (`docs/render.md`; each is a plugin that costs nothing without it, but for `Screenshot`):
- `App/Screenshot.cs`: `Extract` finds what is wanted, `Present` begins a `TextureRead` after the frame was sent, `Stage.First` delivers it. `RenderDevice.BeginReadTexture` is the read that waits for nothing.
- `Camera/FreeCamera.cs`, `PanCamera.cs`: by `Time.Real`, in `Stage.PreUpdate`. `UI.Render/FpsOverlay.cs`: a text and an `IUiPainter` for the graph.
- Wireframes (`Mesh2d/Wireframe2d.cs`, which has `Wires` for both, and `Pbr/Wireframe.cs`) are a second material on the entity, `MaterialTraits.Lines`, and so go through list, culling, joints and faces as any other. They need `CanDrawLines`. In the 3D sample the key L.

**More light** (`LightParts` in `LightProbeRender.cs`: `LightProbe`, `IrradianceVolume`, `RectLight`, `Atmosphere`; `VolumetricFog.cs`):
- What only some scenes light with is behind defines, bindings 14 to 19 of `@group(3)` and the struct `MoreLight` at the end of `Lights`, for all views of a frame. With none of it shaders and commands are as before: `WithoutLightPartsNothingOfThem`.
- A texture more in the lit shader is one less for materials (16 are promised): put numbers into a storage buffer, as `RectLights.Fit`, or pictures into one atlas, as the volumes and `AtmosphereRender.Between`.
- `EnvironmentMaps` filters for cameras and probes; the maps of probes are layers of one array. `AtmosphereRender.Around` is a handle without an asset, for which it asks the atmosphere.
- `VolumetricFog.cs` draws over the picture with the lights of `@group(3)`, so its shader needs the defines of the parts it reads.
- Air is computed in metres and with up as y. Tables that say how much is left of light are divided by nothing: along the horizon that is wrong.
- `LightMath`, `LtcFit` and `AtmosphereTests.Through` are the formulas on the CPU.

**Clusters** (`ClusterConfig.cs`, `Clusters.cs`, which knows no GPU):
- A cluster may have a light too many, never one too few, or a lamp goes out at its edge: `EveryLightThatReachesAPointIsInItsCluster`. Write a test on distances so that NaN counts as "reaches".
- `ClusterGrid.ClusterOf` in C# and `tinyecs_cluster_of` in `PbrShader.cs` are the same formula, line by line: change both.
- Neighbours with the same lights share a list. The limit `ClusterLists.MaxIndices` counts as if they did not: clusters times lamps.

**Work in parts** (`App.PartsFor`, `App.RunParts`, both internal; `QueryRows`, `HierarchyWalk`): transforms, visibility, extraction, listing and CPU culling of 3D meshes.
- A part only reads the world and writes components in place. No `Commands`, no `SetChanged`, no filter that asks for ticks, no iterator or lookup of a `Query`: those write into the query. The caller matches with `QueryRows.Match`; a part takes its rows with `Of`, which may be none, and finds a single entity with `World.TryGetRow`.
- Nor may a part be the first to ask for a component type: register it in `Build`.
- The result must not depend on the number of threads: `ThreadTests`, `HierarchyParts`. A row has one writer.
- Keep the delegate in a field, or each call allocates one. Lists that parts write to must not share cache lines: that made extraction up to three times slower.
- Below `App.FewThings` (2000) the caller works alone, as when another system has the threads. Tests set it to 1. `ThreadingMode.Single` starts no thread: `SingleStartsNoThread`.
- `WorkerBytes.OfWarmFrames` counts what is allocated on all threads; `GC.GetAllocatedBytesForCurrentThread` alone misses the workers.

**Picking** (`Render/Picking`, `Pbr/MeshPicking.cs`, `Pbr/MeshRayCast.cs`, `docs/render.md` "Picking"):
- Order: `PickingPlugin.PickingStage` after `UiPlugin.UiStage`: `PointerRays` (cameras of the window) → `Ui` (in `UiRenderPlugin`, when there are `PointerHits`), which adds the rays through a `ViewportNode` → `PickingSystems.Backend` fills `PointerHits`, with the `Node` of the ray → `Hover` (`PointerState`) sorts, writes the `HoverMap` and sends events.
- `RayMesh` tests triangles with one number per edge, the same from both sides of it but for its sign: no `Vector3.Cross`, no fused multiplications there, or rays fall between triangles (`NoRayFallsBetweenTwoTriangles`).
- `MeshCaster` bends as the shader does, joints and faces: when `SkinRender.cs`, `MorphRender.cs` or `mesh3d_vertex` change, change it too (`BentByJointsAndWithAFace`).

**DXC**: `WgpuDevice.Create` uses `dxcompiler.dll` beside the program on DX12, and opens the device anew without it when it does not work. It is not in the repository. DXC refuses labels with `::`, so wgpu gets them with a space.

**Rules**:
- Errors while drawing never throw into the game: `RenderDevice.Errors` → `App.ReportError`, each message once. One invalid draw drops the frame.
- Cameras draw into their own premultiplied texture, which is put over the output; the UI is blended on top in sRGB bytes.
- With `Hdr` that texture is `Rgba16Float`, `view.tonemapping` is 0, and materials return light, limited to 65504: infinity ends as black. `FinalPass.cs` then mixes in the bloom, applies the tone curve and, with `Fxaa`, smooths. Without `Hdr`
  materials apply the curve themselves. A camera without effects records the same passes as before: `CameraWithoutHdrRecordsWhatItDid`.
- New names in `tinyecs::pbr` and `tinyecs::tonemapping` begin with `tinyecs_`: a user's shader may have any other. `View` keeps its fields and its 160 bytes.
- A lit shader takes 1.3 seconds to compile on DX12 with FXC. Each place that calls a function compiles it anew there: call `fetch_directional_shadow`, `fetch_spot_shadow` and `fetch_point_shadow` in one place only.
- `Support/WholeScene.cs` and the scene of `BlankDeviceTests` have one of everything: add what is new to both. That is what checks 0 bytes per frame, any order of systems, and that everything is released.
- Two targets, depth that is loaded, and textures with samples in shaders need `RenderDevice.CanPrepass`; compute shaders need `CanCompute`, and write four textures at most; culling on the GPU needs `CanDrawIndirect` too (ask `DrawsIndirectly`). All are false unless a device overrides them. Without `CanPrepass` or `CanCompute` the effects are left out, which is reported; without `CanDrawIndirect` the CPU culls.
- A buffer or texture is written before the first command of the frame that uses it: `BlankDeviceTests` finds what breaks this and the other rules of `RenderDevice`, without a GPU. Another device: `docs/render.md`, "Another implementation".
- `Changed<GlobalTransform>` is not maintained. Handles are not counted: `Assets<T>.Remove` frees.
- Every example of `docs/render.md` is a test in `tests/TinyEcs.Bevy.Render.Tests/DocExamples.cs`: change both.
- GPU tests use `[GpuFact]` and `RenderHarness`. They are skipped without a GPU, as in the GitHub workflow: run them locally, for both frameworks.

```bash
dotnet test tests/TinyEcs.Bevy.Render.Tests
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender                        # the scene
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender -- --stress 100000     # frame times; also --frames N
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender -- --frames 60 --screenshot out.png --scale 1.5
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender3d                      # 3D; the same options, and --model x.glb, --sky x.hdr, --effects sky,bloom,ssao,taa,motion-blur,dof,air,shafts,rect,probes,ssr,grading,auto-exposure,decals,oit,lens,smaa,sharp, --sun 2, --size 1920x1080, --gizmos
dotnet run -c Release -f net10.0 --project samples/TinyEcsRender3d -- --stress 1000 --lights 1000 --range 5    # what each step takes; also --still, --characters 1000, and --city --occlusion
```
With `--screenshot` the 3D sample has a fixed clock: the same frame gives the same picture.
`WGPU_BACKEND=vulkan|dx12` chooses the graphics API. DX12 compiles a lit shader for about a second when it is first drawn with, less with DXC. `TINYECS_WORKERS` is the number of threads beside the caller.

**What the UI has of its own** (`docs/ui.md`):
- `UiMaterial.cs` in `UI.Render`: `IUiMaterial<T>`, drawn as a step of the paint list. `@group(0)` is that of the quads, so a node is a `UiQuad`; `GpuMaterials.ViewLayout` says so.
- The layout allocates nothing anew for flex boxes, absolute elements and texts (`UiLayoutAllocations`): styles and lists are used again, so a new field of `Style` belongs in `CopyFrom`. Grids and blocks still allocate.
- `BidiText.cs` (UAX 9) and `LineBreaker.CanBreak` (UAX 14 for Chinese and Japanese) are compared with the ICU of Windows in `BidiTests`. Who draws text goes through the letters as stored and asks `BidiText` for their places. Fields do not: their caret counts widths. No shaping: Arabic is not joined.
- `UiTransform` is applied in `TaffyLayout.Emit` (`Elem.World`): boxes stay those of the layout, and who compares one with the pointer takes `ToElement` or `ComputedNode.ToLocal`. In the paint list it is a "place", an entry in the buffer of the quads; `UiQuad` says how.
- `UiTargetCamera`: a further viewport in the one tree (`TaffyLayout.OpenSurface`), with boxes from its own top left: who looks for something by its place compares `Camera` too. What `Visibility` hides has `UiPick.NotPainted` as its `PaintOrder`; who looks by place without a pick asks `UiLayoutContext.IsHidden`. A parent may be a `GhostNode`: `UiLayoutContext.ParentOf`. Who walks a text skips `LineBreaker.IsInvisible`.
- `Accessibility.cs` makes `AccessibilityTree` when `AccessibilityRequested`; no backend reads it yet. A new widget needs its role in `RoleOf`.

## Animation (`docs/animation.md`)

Names and defaults follow Bevy 0.20. .NET 10 / 11 only.

- `TinyEcs.Bevy.Animation` references `TinyEcs.Bevy` alone, and `TinyEcs.Bevy.Pbr` does not reference it: they meet in the `Transform`s of the joints. `Gltf` references both.
- Set `AnimationSystems.Animate` in `Stage.PostUpdate`, before `TransformSystems.Propagate`: transitions, then players (`AnimationPlayer.PlayerState.Steps` is what to blend), then targets in parts. A target finds its player with `World.TryGetRow` and writes its own `Transform`.
- `AnimationPlayer` and `AnimationTransitions` are structs around a class. `EntityState.Entity` says whose it is; an entity with the state of another gets a copy when the component is inserted (observers of `OnAdd` and `OnInsert`), or in `Animate` when it was written in place.
- A `Step` has the mask of its node and of all above it, and says whether its blend adds up and whether it is itself added. `Blend` in `AnimationPlugin.cs` mixes poses, `DifferenceOf` differences with the reference beside each: both are mixed by the same weights, or a fade jumps at its end. `Blend` has to be inlined, or it costs a tenth more.
- The reference of a clip is the first key of each curve, set by `AddCurve`; `RelativeTo` sets another. It takes the place of a base that does not move a property.
- Events are found with the players, and triggered by a system of its own after `TransformSystems.Propagate`: `Commands` run observers as soon as their system ends, and those would see the pose of the last frame. No events without a part. A warm frame without an event allocates nothing.
- Any other component (`AnimatedField.cs`): `AnimatedComponentPlugin<C>` is one system for each `C`, after `AnimationPlugin.Moved`, as the scheduler has to know what is written. It mixes one field at a time, by `Blended` and `Difference` as `Blend` does: change both, `FieldsAreMixedAsATransformIs` compares them to the bit.
- An `AnimatedField` made of a `ref` is an offset in the component, so it is the same wherever it is made, and no code of the game runs in the parts. One of `get` and `set` is known by its two delegates.
- These writes are marked for `Changed<T>` in the parts, with the tick of the system, when the value differs. A `Transform` is not marked.
- Events for a target (`AddEventToTarget`) find it by going through all targets, only in a frame that has such an event.
- Bent meshes (`SkinnedMesh.cs`, `SkinRender.cs`): `SkinMatrices` computes `inverse bindpose * joint` in `Extract`, by skin, that is by the two arrays themselves; `SkinPlace` says where they lie in the buffer. `SkinBounds` writes the `Aabb`. They have a `MeshList` and a `Mesh3dDrawer` of
  their own for each material type, with the define `SKINNED` and a second layout for `@group(1)`; `GpuMaterials` is shared. The stream "where it was in the last frame" holds the two places instead.
- A scene without joints must record the same commands as one without this code: `MeshBuffers` have the third part, joints and weights, only for meshes that have them.
- Faces: `MorphWeights` (`TinyEcs.Bevy`, separated by `MorphWeightsPlugin` as the players are) are written by curves and shown by `MeshMorphWeights`. What has one is drawn as bent meshes are, with `SKINNED`, also without a skeleton: then its own matrix stands for each joint.
- `MorphDifferences` (`Render`) has the differences of all meshes, `MorphLists` (`MorphRender.cs`) a list of what is on for each face, with room for all its targets, so that no row is sent anew. Its head is written in `PrepareViews`, when `GpuMeshes` has settled: read `GpuMesh` anew in each frame.
- `Support/MorphMath.cs` is the formula of a face on the CPU, before that of the joints. `--stress 1000 --characters 1000 --faces` of the 3D sample measures them.
- `Support/SkinMath.cs` in the tests is the formula on the CPU, `Support/SkinScene.cs` a bar of two joints. Every example of `docs/animation.md` is a test in `DocExamples.cs`: change both.
- The figure of the 3D sample (`Character.cs`) is tested without a window in `Sample3dTests`.

## Gamepads (`docs/render.md`, "Gamepads")

- `TinyEcs.Bevy.Input` has all of it but the device: a backend feeds the resource `GamepadInput`, and one system (`InputPlugin.GamepadSet`, after `FeedSet`) makes `Gamepad`, `GamepadConnectionEvent` and the rumble of it. `SdlGamepads` is the backend; `SdlWindowPlugin.Gamepads` turns it on.
- `GamepadInput.Apply` steps buttons through every change in order, then reads all raw values anew each frame: so a new `GamepadSettings` holds for a stick at rest. `Rescale` must give a number for any zones.
- Tests need no pad: `tests/Gamepad.cs` feeds by hand, `SdlGamepadTests` uses SDL's virtual joystick. A real pad may be plugged in: look for yours by name.

## Touch and directional navigation (`docs/render.md` "Touch", `docs/ui.md` "Fingers", "Arrows and gamepads")

- A host feeds `Touches`; `InputPlugin.TouchSet` steps it, sends `TouchInput` and the gestures of two fingers. `SdlWindowPlugin.Touch` turns it on, and then SDL makes no mouse of a finger: one or the other, never both.
- Picking has a `PointerState` for each pointer, `PointerId.Mouse` first. A backend goes over `PointerLocations` (or `PointerRays`) and adds with the pointer. What a mouse alone sends is recorded in the two tests `AMouseAlone...`: a change there is a change for every game.
- The UI has one pointer. Its gestures read `UiMouse`, not `Res<MouseInput>`: that is the mouse, or `UiFinger`, which plays one finger as a mouse and scrolls. New gestures do the same.
- `DirectionalNavigationPlugin` runs after `UiFocusPlugin.DispatchLabel`, so it sees only the arrows that no widget captured.

## Audio (`docs/audio.md`)

Names and defaults follow Bevy 0.20. .NET 10 / 11 only; checked on Windows only. `Assets<T>` / `Handle<T>` are in `TinyEcs.Bevy` (`Assets.cs`).

- `TinyEcs.Bevy.Audio` — `AudioPlayer`, `PlaybackSettings`, `AudioSink`, `SpatialAudioSink`, `Volume`, `SpatialListener`, and the abstract `AudioDevice`. Knows no sound library: `AgnosticTests` holds this.
- `TinyEcs.Bevy.Audio.Sdl` — `SdlAudioPlugin` opens an `SdlAudioDevice` and adds `AudioPlugin` with it. It sees no internals of `Audio`.
- `AudioOutput`, a resource, has a table of voices; a sink names a slot of it. One system, `AudioPlaybackSystems.Set` in `Stage.PostUpdate` after `TransformSystems.Propagate`, ends, places and starts sounds.
  Each frame it releases the voices whose entity is gone or has another sink: that is the only way a voice is given back.
- What a device promises and is promised is in the comment of `AudioDevice`. A loop over nothing must end: SDL_mixer hangs in one, see `SdlAudioDevice.ShortestLoop`.
- Tests make no noise: `FakeAudioDevice` has a clock that the test moves, and finds broken promises; `SdlAudioDevice.InMemory` mixes into an array. Never open the real output in a test.
- Every example of `docs/audio.md` is a test in `tests/TinyEcs.Bevy.Audio.Tests/DocExamples.cs`: change both.

```bash
dotnet test tests/TinyEcs.Bevy.Audio.Tests
dotnet run -c Release -f net10.0 --project samples/TinyEcsAudio -- --silent    # without it, it is heard
```

## Loading files (`docs/bevy.md`, "Loading files")

- `AssetServer` (`src/TinyEcs.Bevy/AssetServer.cs`): `Load` reserves a handle in `Assets<T>`, threads of its own read, one system in `Stage.PreUpdate` that runs alone puts in what is ready. `ThreadingMode.Single` has no thread and reads there.
- A plugin brings a loader with `RegisterAssetLoader`. What a loader does on its thread may touch no `Assets<T>`; the form that returns a function does that part on the thread of the app (`GltfPlugin`).
- A handle whose file is not there yet must be waited for without an error by all that takes one: `AssetServerTests` of the renderer and of audio. `Assets<T>.Count` leaves reserved handles out.
- The gate of the server is never held while a loader runs. Tests: `tests/AssetServer.cs`; the examples of the docs are in `AssetServerTests.TheExamplesOfTheDocs`.
- Each file and each part of one (`file#label`) is a `Request` (`AssetRequests.cs`) with one handle that stays when the file is read again: `Assets<T>.Put` replaces the value. What keeps something made of an asset must notice that, by `DrainChanges` or by comparing the object (`DynamicWorldRoot`, `GltfSceneRoot`).
- A loader with parts is `RegisterLabeledAssetLoader`; `LoadContext.AddLabeledAsset` runs on the thread of the app. A second file that a loader reads goes to `AddLoaderDependency` before it is read, or it is not watched.
- Watching: the `FileSystemWatcher` only calls `Touch`; `ReloadTouched(now)` is the logic, and tests call both without a watcher.
- `AssetEvent<T>` is only made while somebody reads it (`Assets.IsHeard`).

## Important Implementation Details

### Ptr<T> and Component Access
- Components accessed via `Ptr<T>` ref struct
- `Ptr<T>.Ref` gives direct reference to component data
- Example: `pos.Ref.Value += velocity.Ref.Value * deltaTime`

### Query Iteration Patterns
```csharp
// Multi-component query
var query = world.Query<Data<Position, Velocity>>();
foreach (var (pos, vel) in query)
{
    pos.Ref.Value += vel.Ref.Value; // Direct ref access
}

// With filters
var query = world.Query<Data<Health>, Filter<Changed<Health>>>();
foreach (var health in query)
{
    if (health.Ref.Value <= 0)
        Console.WriteLine("Entity died!");
}
```

### Change Detection
- Each component has a "changed tick" and an "added tick" per row.
- The world change tick advances **once per system run**, plus once per
  deferred-command flush and once per observer flush — bevy_ecs' model. It is
  NOT a frame counter: use `World.FrameCount` for that (and export *that* to
  scripting/modding guests, never `CurrentTick`).
- `Changed<T>` / `Added<T>` match ticks in `(lastRun, thisRun]`, wrapping
  (`ChangeTick.InWindow`, Bevy's `Tick::is_newer_than`). `lastRun` is stored per
  system and only advances on a real run, so a `RunIf`-gated system never misses
  a change. Each consumer sees each change exactly once.
- **A change is visible the same frame it is made** — a `Stage.Update` producer
  reaches a `Stage.PostUpdate` `Changed<T>` consumer on that frame. Deferred
  writes (`Commands`, and `SetChanged` from inside a system) are stamped by the
  stage's command flush, which takes its own tick after every system of the
  stage.
- **Two systems in one stage may share a parallel batch**, so their tick order
  is not their source order. Same-frame producer→consumer wiring needs explicit
  ordering (`.After("label")`) or separate stages.
- Each system run captures its tick once, atomically, into `SystemTicks.Current`;
  every `Query<>` param of that run reads the same value. Never read
  `World.CurrentTick` from inside `ISystemParam.Fetch`.
- **In-place `.Ref` writes do NOT bump the changed tick.** After mutating through
  a query ref, call `query.SetChanged<T>(entityId)` — but only when the value
  really changed (Bevy's `set_if_neq`), otherwise `Changed<T>` consumers never
  settle.
- `MarkChanged<T>` stamps the iterator's live world tick.
- The stateless `world.Query<...>()` extension helpers keep no per-consumer
  `lastRun`; their window is the PREVIOUS frame's tick span. Fine for reading
  state and for tests, useless for same-frame wiring.
- Long-running worlds: `App` runs `World.CheckChangeTicks()` once a frame; it
  clamps stored ticks older than `ChangeTick.MaxChangeAge` every
  `ChangeTick.CheckTickThreshold` ticks, which is what keeps the 32-bit tick
  wrap (hours, at per-system ticking) from firing change detection spuriously.
- The UI relayout gate (`UiLayoutChanged` in `TinyEcs.Bevy.UI`) is the reference
  consumer — see `docs/ui.md` "The relayout gate".

### Deferred Commands Pattern
- Commands queued during system execution
- Applied after system completes (or after batch if parallel)
- Thread-safe - each system gets its own command buffer
- Prevents race conditions in parallel execution

## Code Generation

### T4 Templates
- `src/TinyEcs.Bevy/TinyEcs.Bevy.Data.tt` - Generates `Data<T1, ..., T16>` types
- `src/TinyEcs.Bevy/TinyEcs.Bevy.Filter.tt` - Generates `Filter<T1, ..., T16>` types
- Generated files: `.g.cs` suffix
- Run T4 transformation: `dotnet t4 <template>.tt`

### Namespace Organization
- Core types in `TinyEcs` namespace
- Bevy extensions in `TinyEcs.Bevy` namespace
- Filters, Data, and system parameters in `TinyEcs.Bevy`

## Testing Strategy

### Test Organization (tests/)
- `BevyApp.cs` - App, stages, system ordering, observers, events, bundles
- `ChangeDetection.cs` - Changed/Added filters, tick management
- `Query.cs` - Query iteration, filters, multi-component access
- `Entity.cs` - Entity creation, component add/remove, deletion
- `World.cs` - World lifecycle, entity recycling
- `Components.cs` - Component registration and access patterns

### Key Test Patterns
```csharp
[Fact]
public void SystemsRunInDeclarationOrder()
{
    var app = new App();
    var executed = new List<string>();

    app.AddSystem(w => executed.Add("First")).InStage(Stage.Update).Build();
    app.AddSystem(w => executed.Add("Second")).InStage(Stage.Update).Build();

    app.Run();
    Assert.Equal(new[] { "First", "Second" }, executed);
}
```

### Running Tests
```bash
dotnet test tests/TinyEcs.Tests.csproj                    # All tests
dotnet test --filter "FullyQualifiedName~BevyApp"        # BevyApp tests only
dotnet test --filter "FullyQualifiedName~SystemsRun"     # Specific test name
```

## Sample: TinyEcsGame

Located at `samples/TinyEcsGame/Program.cs` - Full game with Raylib integration.

**Key Patterns Demonstrated**:
- Plugin architecture (RaylibPlugin, GameplayPlugin, RenderingPlugin)
- Bundles (SpriteBundle)
- System ordering with labels and `.After()`
- Single-threaded systems (all Raylib calls)
- Resources (TimeResource, WindowSize, AssetsManager)
- Deferred commands for entity spawning
- 100,000 entity stress test

**Component Bundle Example**:
```csharp
commands.SpawnBundle(new SpriteBundle
{
    Position = new Position { Value = new Vector2(x, y) },
    Velocity = new Velocity { Value = new Vector2(vx, vy) },
    Sprite = new Sprite { Color = color, Scale = 1.0f },
    Rotation = new Rotation { Value = 0f }
});
```

## Common Patterns & Best Practices

### Thread Safety
- Mark Raylib/UI systems as `.SingleThreaded()`
- Use `ResMut<T>` for exclusive resource access
- Use `Res<T>` for shared read-only access
- Commands automatically thread-safe

### Performance
- Queries are cached and reused
- Batch operations when possible
- Use `Changed<T>` to skip unchanged entities
- Avoid allocations in hot paths (use structs, stackalloc, spans)

### System Organization
```csharp
// Group related systems in plugins
struct MovementPlugin : IPlugin
{
    public void Build(App app)
    {
        app.AddSystem(ApplyVelocity).InStage(Stage.Update).Label("move").Build();
        app.AddSystem(CheckBounds).InStage(Stage.Update).After("move").Build();
    }
}
```

### Error Handling
- Invalid label references throw `InvalidOperationException` with clear message
- Circular dependencies throw on topological sort
- Missing stage assignment throws when building system

## Building & Development

### Build Commands
```bash
dotnet build TinyEcs.slnx                              # Build everything
dotnet build src/TinyEcs.Bevy/TinyEcs.Bevy.csproj     # Just Bevy layer
dotnet build samples/TinyEcsGame/TinyEcsGame.csproj   # Sample game
```

### Project Structure
- `TinyEcs.slnx` - Solution file
- Targets: `TinyEcs` .NET 8.0 to 11.0, `TinyEcs.Bevy` .NET 9.0 to 11.0, the renderer .NET 10.0 and 11.0
- NativeAOT compatible
- No reflection usage

## Key Files Reference

**Core ECS**:
- `src/TinyEcs/World.cs` - Main world container
- `src/TinyEcs/Query.cs` - Query iteration, filters
- `src/TinyEcs/Ptr.cs` - Component pointer abstraction
- `src/TinyEcs/Archetype.cs` - Archetype storage

**Bevy Layer**:
- `src/TinyEcs.Bevy/BevyApp.cs` - App, stages, system scheduling (1300+ lines)
- `src/TinyEcs.Bevy/BevySystemParams.cs` - System parameters (Commands, Res, Local, etc.)
- `src/TinyEcs.Bevy/BevyFilters.cs` - Query filters (With, Without, Changed, Added, etc.)
- `src/TinyEcs.Bevy/BevyBundle.cs` - Component bundle system

**Generated Code**:
- `src/TinyEcs.Bevy/TinyEcs.Bevy.Data.g.cs` - Data<T1..T16> tuples
- `src/TinyEcs.Bevy/TinyEcs.Bevy.Filter.g.cs` - Filter<T1..T16> combinators

## Recent Improvements (2025)

### System Ordering Fixes
- Fixed topological sort to preserve declaration order
- Fixed batch building to process systems forward (not backward)
- Added better error messages for invalid label dependencies
- All systems now execute in predictable order

### Threading Enhancements
- Added `ThreadingMode` enum (Auto, Single, Multi)
- Per-system `.SingleThreaded()` and `.WithThreadingMode()` overrides
- Fixed parallel batching to respect single-threaded systems
- Proper ordering within batches maintained

### Resource Access Refinements
- Resources now live inside reusable boxes so systems can borrow by `ref`
- `Res<T>` exposes `ref readonly T` while `ResMut<T>` exposes `ref T` to enforce read-only vs. mutable access
- Added `State<T>` / `NextState<T>` resources mirroring Bevy’s queuing semantics for state transitions

### Bundle System
- Implemented `IBundle` interface for component grouping
- `SpawnBundle()` and `InsertBundle()` extension methods
- Support for both immediate and deferred operations
- Cleaner entity spawning code

### Change Detection
- Moved filters to `TinyEcs.Bevy` namespace
- Made `Ptr<T>.Ref` public (previously `.Value`)
- `Changed<T>`, `Added<T>`, `MarkChanged<T>` filters
- Tick-based tracking per component

### Composite System Parameters (NEW - 2025-10-10)
- Added support for custom `ISystemParam` implementations that group multiple parameters
- Mirrors Bevy's `SystemParam` derive macro pattern
- Reduces parameter count and improves code organization
- Example: Combine `Query`, `Res`, and `Commands` into a single `PhysicsParams` type
- See `CompositeSystemParam` in `src/TinyEcs.Bevy/BevySystemParams.cs`

### State Transition Bug Fix (2025-10-10)
- **Fixed critical bug**: `OnEnter` and `OnExit` systems were firing every frame instead of once per transition
- Root cause: `PreviousStates` dictionary was not being updated after state transitions processed
- Fix: Update `PreviousStates` to match `States` after running OnEnter/OnExit systems in `ProcessStateTransitions()`
- All existing tests pass (31/31)
- See [StateTransitionExample.cs](samples/MyBattleground/StateTransitionExample.cs) for verification test

### Resource/Event/State migration to App (2026-05-15)
- Resources, events, and states now live on `App`, not `World`.
- `World` is pure ECS storage (entities, components, archetypes, entity-tied observers).
- Old `world.GetResource<T>()` etc. removed. Use `app.GetResource<T>()` or `Res<T>` system params.
- Old `<InternalsVisibleTo>` from core to Bevy removed — clean assembly boundary.

### Plugin queries + UI pointer picking (2026-05-29)
- Added `app.IsPluginAdded<T>()` — public check enabling conditional plugin installs (`BevyApp.cs`).
- Added `UiMove` and `UiScroll` pointer events to `TinyEcs.Bevy.UI` (`Events.cs`, `InteractionSystem.cs`).
  - `UiMove` fires on cursor displacement over the hovered entity (carries `Delta`); skips the Over frame and stationary frames.
  - `UiScroll` dispatches host-fed `UiLayoutContext.ScrollDelta` to the hovered entity (Bevy Y-up convention).
  - Both bubble via `propagate: true`. `UiPointer.LastPosition` latches per frame for move delta.
- See `docs/ui.md` Pointer events table. Tests in `tests/UiBevy.cs`.

## Migration Notes

If updating from older TinyEcs versions:
1. `Ptr<T>.Value` renamed to `Ptr<T>.Ref`
2. Filters moved from `TinyEcs` to `TinyEcs.Bevy` namespace
3. `Data<T>` and `Filter<T>` now in `TinyEcs.Bevy` namespace
4. System ordering now preserves declaration order (breaking if you relied on undefined behavior)
5. `.After(label)` and `.Before(label)` now throw if label doesn't exist
6. Resources, events, and states moved from `World` to `App` (2026-05-15). Replace `world.AddResource` / `world.GetResource` / `world.HasResource` with `app.AddResource` / `app.GetResource` / `app.HasResource`. Replace `world.SendEvent` with `app.SendEvent`. Replace `world.SetState` / `world.GetState` with `app.SetState` / `app.GetState`. Inside systems, prefer `Res<T>` / `ResMut<T>` / `EventReader<T>` / `EventWriter<T>` / `Res<State<T>>` / `ResMut<NextState<T>>` system params.

## Contributing Guidelines

When adding features:
1. **Add tests first** - Minimum 3 tests per feature
2. **Preserve reflection-free design** - No `typeof()` in hot paths
3. **Maintain thread safety** - Use Commands for deferred operations
4. **Document with XML comments** - All public APIs
5. **Follow naming conventions** - PascalCase for public, _camelCase for private
6. **Keep zero-allocation** - Use structs, ref structs, spans
7. **Update CLAUDE.md** - Document new patterns and APIs

## Troubleshooting

**"System must be assigned to a stage"**
→ Call `.InStage(Stage.X)` or `.OnEnter()/.OnExit()` before `.Build()`

**"Circular dependency detected"**
→ Check `.After()` and `.Before()` chains for cycles

**"No system with label X found"**
→ Ensure labeled system is added before systems that reference it

**Access violation (0xC0000005) with Raylib**
→ Mark all Raylib systems as `.SingleThreaded()`

**Components not updating**
→ Check you're using `ref` access: `pos.Ref.Value` not `pos.Value`

**Commands not applying**
→ Commands are deferred - check after system/frame completes

## Status
Active development - API stable for core features. Bevy layer under refinement. Production-ready for single-threaded and deterministic multi-threaded scenarios.
