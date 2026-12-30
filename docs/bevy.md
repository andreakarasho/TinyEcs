# Bevy Layer (`TinyEcs.Bevy`)

Bevy-inspired scheduling on top of the pure ECS. Brings `App`, stages,
system-parameter injection, plugins, observers, states, events, bundles,
and threaded execution.

## Project requirements
- Targets: .NET 9.0 / 10.0 / 11.0
- Depends on `TinyEcs` core
- No reflection in hot paths

## Quick start

```csharp
using TinyEcs;
using TinyEcs.Bevy;

var world = new World();
var app   = new App(world, ThreadingMode.Auto); // Auto | Single | Multi

app.AddResource(new Time { Frame = 1f / 60f });   // a window plugin does this each frame

app.AddSystem((Query<Data<Position, Velocity>> q, Res<Time> time) =>
{
    foreach (var (pos, vel) in q)
    {
        pos.Ref.X += vel.Ref.X * time.Value.Frame;
        pos.Ref.Y += vel.Ref.Y * time.Value.Frame;
    }
})
.InStage(Stage.Update)
.Build();

while (running) app.Update();   // Startup runs once on the first call
```

## App

`App` owns resources, events, states, the schedule, and global observers.
`World` stays pure ECS.

```csharp
app.AddResource(new GameSettings());
var settings = app.GetResource<GameSettings>();
bool has     = app.HasResource<GameSettings>();

app.SendEvent(new ScoreEvent(100));    // outside a system
app.AddState(GameState.Menu);
app.SetState(GameState.Playing);       // immediate, outside systems
```

Inside systems, prefer the system parameters below.

## Stages

Default order:
- `Stage.Startup` — runs once on the first frame; always single-threaded.
- `Stage.First`
- `Stage.PreUpdate`
- the fixed stages, as many times as needed: see [Fixed steps](#fixed-steps)
- `Stage.Update`
- `Stage.PostUpdate`
- `Stage.Last`

Custom stages slot in via `After` / `Before`:

```csharp
var physics = Stage.Custom("Physics");
app.AddStage(physics).After(Stage.Update).Before(Stage.PostUpdate);
```

## Systems

A system is any delegate whose parameters are system parameters. Register with
`AddSystem`, configure with the fluent builder, finalize with `Build()`.

```csharp
app.AddSystem(ProcessInput)
   .InStage(Stage.Update)
   .Label("input")
   .Build();

app.AddSystem(MovePlayer)
   .InStage(Stage.Update)
   .After("input")
   .Build();
```

### Ordering
- Declaration order is preserved when no constraints are given.
- `.After(label)` / `.Before(label)` enforce explicit ordering.
- `.Chain()` runs after the previously added system.
- Topological sort resolves the graph. Missing labels throw.

### System sets

A `SystemSet` names a group of systems, so ordering and conditions are written once
for the group instead of once per label:

```csharp
public static readonly SystemSet Input = new("input");
public static readonly SystemSet Simulate = new("simulate");

app.ConfigureSets(Input, Simulate).Chain();               // Input, then Simulate
app.ConfigureSets(Simulate).RunIf((Res<Paused> p) => !p.Value.On);

app.AddSystem(ReadKeys).InStage(Stage.Update).InSet(Input).Build();
app.AddSystem(Move).InStage(Stage.Update).InSet(Simulate).Build();
app.AddSystem(Draw).InStage(Stage.Update).After(Simulate).Build();
```

- A set's `RunIf` is evaluated once per stage run: all its systems get the same answer.
- Sets nest (`ConfigureSets(child).InSet(parent)`), and can be ordered before any
  system joins them.
- Commands apply at the end of the stage. When a later set needs them earlier, put
  the sync point `new ApplyDeferred()` between the two, as a system.

### Finding missing constraints

Declaration order hides a missing `.After`. `app.ShuffleSeed = 1` (or the
`TINYECS_SHUFFLE=1` environment variable, for a whole test suite) runs the systems
that no constraint orders in a random order, the same for the same seed. What breaks
relied on the declaration order.

`app.FindAmbiguities()` names the suspects: every pair of systems of one stage that
touches the same data, one of them writing, with no order between the two. Call it in a
test, once all plugins are added:

```csharp
foreach (var ambiguity in app.FindAmbiguities())
    Console.WriteLine(ambiguity);   // Update: Move and Collide, on Position
```

Order the pair, or read with `View<...>` or `Data<Read<T>, ...>` what both only read. A pair can be harmless,
as two queries that no entity can both match: the check does not look at the filters. What a condition of a system with parameters reads is included; what a set's condition, a plain
`RunIf(_ => ...)` or a system with the `World` touches is not known.

### Errors

By default an exception in a system, a run condition or an observer reaches the
caller of `app.Update()`, and the rest of the frame does not run. With a handler the
frame goes on:

```csharp
app.SetErrorHandler((source, e) => Console.Error.WriteLine($"{source}: {e}"));
```

The commands of the run that threw are dropped; its in-place writes stay. A condition
that throws counts as false.

### Threading
- `ThreadingMode.Auto` — parallel if `ProcessorCount > 1`.
- `ThreadingMode.Single` — sequential.
- `ThreadingMode.Multi` — parallel.
- Per-system overrides: `.SingleThreaded()`, `.WithThreadingMode(mode)`.
- Systems without conflicting access run in parallel batches. What the conditions of a system read counts as its access.
- A system that takes the `World` runs alone, as nobody knows what it touches, and nobody passes it either.
- No system is started before an earlier one that it shares data with, so without `.After` those two run in declaration order.
- The conditions of a batch are asked before it starts, on the thread that called `app.Update()`. Observers of what its systems spawn or trigger run
  after it, on that thread too, in declaration order: at most one system or observer at a time has data that it writes.

## Systems on demand

A system that is in no stage and runs when something asks for it: opening a chest, starting a wave, a button of the UI.

```csharp
SystemId startWave = app.RegisterSystem((Commands commands, Local<int> wave) => { /* ... */ });
SystemId<int> heal = app.RegisterSystem((In<int> amount, Query<Data<Health>, With<Player>> players) =>
{
    foreach (var (_, health) in players)
        health.Ref.Value += amount.Value;
});

app.AddObserver<On<Drunk>, Commands>((potion, commands) =>
{
    commands.RunSystemWith(heal, potion.Event.Strength);
    commands.RunSystem(startWave);
});
```

- `In<T>`, the first parameter, is what the run was given. For several values take a struct or a tuple.
- `commands.RunSystem` runs it where commands apply: at the end of the stage, or at an `ApplyDeferred`. It sees what was queued and
  which events were sent until there, runs alone, and the next one asked for sees its commands. One that always asks for itself never ends.
- Outside of the app's own systems, `app.RunSystem(id)` and `app.RunSystemWith(id, input)` run it at once, with its commands and observers.
- `app.RunSystemOnce((Query<Data<Health>> all) => ...)` needs no id: for tests and for setting up.
- `app.UnregisterSystem(id)` takes it away; to run it is an error then.
- An id is a small value for a component, a resource or a variable: `struct OnClick { public SystemId Run; }`.

Not as in Bevy: systems return nothing (write to a variable or a resource), an id is no entity, commands do not register systems,
and there are no cached ones (`run_system_cached`).

## System parameters

A system can take 0–16 parameters, any order, any supported type.

### `World`
```csharp
app.AddSystem((World w) => w.Entity())
   .InStage(Stage.Startup).Build();
```

### `Commands`
Deferred entity / component / resource operations. Applied after the system
(or batch) finishes. Each system gets its own buffer — thread-safe.

```csharp
app.AddSystem((Commands cmd, Query<Data<Health>> wounded) =>
{
    // Spawn a brand-new entity with components.
    var spawned = cmd.Spawn()
        .Insert(new Position { X = 0, Y = 0 })
        .Insert(new Health { Value = 100 });

    // Patch an existing entity discovered via a query.
    foreach (var (entity, _) in wounded)
        cmd.Entity(entity.Ref).Insert(new Position { X = 0, Y = 0 });

    // Drop a resource onto the App (applies after the frame).
    cmd.InsertResource(new GameSettings());
})
.InStage(Stage.Update).Build();
```

### Queries

`Query<Data<T0..Tn>>` exposes components for iteration. `Data` lists the
components a system reads or writes (tags don't appear here).

```csharp
app.AddSystem((Query<Data<Position, Velocity>> q) =>
{
    foreach (var (pos, vel) in q)
    {
        pos.Ref.X += vel.Ref.X;
        pos.Ref.Y += vel.Ref.Y;
    }

    // Entity ID + components
    foreach (var (entity, pos, vel) in q)
        Console.WriteLine($"#{entity.Ref}: {pos.Ref.X}, {pos.Ref.Y}");
})
.InStage(Stage.Update).Build();
```

`Data<...>` counts as writing all its components. A system that only reads them asks
for `View<...>`: the same rows, but the refs are read-only and the systems that share a
component this way can run in parallel.

```csharp
app.AddSystem((Query<View<Position, Velocity>> q) =>
{
    foreach (var (entity, pos, vel) in q)
        Console.WriteLine(pos.Ref.X + vel.Ref.X);   // pos.Ref.X = 1 does not compile
})
.InStage(Stage.Update).Build();
```

A system that writes some of the components and only reads the others marks those with
`Read<T>`, as Bevy's `(&Velocity, &mut Position)`:

```csharp
app.AddSystem((Query<Data<Read<Velocity>, Position>> q) =>
{
    foreach (var (vel, pos) in q)
        pos.Ref.X += vel.Ref.Value.X;   // vel.Ref.Value.X = 1 does not compile
})
.InStage(Stage.Update).Build();
```

This one writes `Position` only: it may run beside a system that reads `Velocity`, and
`FindAmbiguities` does not name the two. `Read<T>` belongs in `Data` alone; filters,
`SetChanged` and `Set` name `T` itself.

Add a `Filter<...>` for matching constraints:

| Filter        | Effect                                                         |
|---------------|----------------------------------------------------------------|
| `With<T>`     | Entity must have `T` (component or tag).                       |
| `Without<T>`  | Entity must NOT have `T`.                                      |
| `Changed<T>`  | `T` modified in `(lastRun, thisRun]` — since this system's previous run, including earlier this frame. |
| `Added<T>`    | `T` was added in the same window.                              |
| `Optional<T>` | Include matching entities; `Ptr<T>.IsValid()` indicates state. |
| `MarkChanged<T>` | Manually flag `T` as changed.                                |
| `Or<A, B, ...>` | Passes when at least one of its filters does. A `Filter<...>` inside is one branch of several conditions. |

An in-place write through `.Ref` does NOT bump the component's change tick.
When a `Changed<T>` consumer must see it, mark the row explicitly (Bevy's
`set_if_neq` companion — only after a real change, or the consumer never
settles):

```csharp
foreach (var (e, hp) in q)
{
    if (hp.Ref.Value == next) continue;
    hp.Ref.Value = next;
    q.SetChanged<Health>(e.Ref);
}
```

### The change-detection window

`Changed<T>` / `Added<T>` report ticks in `(lastRun, thisRun]` — bevy_ecs
semantics, with wrapping comparison (`ChangeTick.InWindow`).

The world change tick (`World.CurrentTick`) advances **once per system run**,
plus once per deferred-command flush and once per observer flush. It is not a
frame counter; use `World.FrameCount` for that. Consequences:

- **A change is visible the same frame it is made.** A producer in `Stage.Update`
  is seen by a `Changed<T>` consumer in `Stage.PostUpdate` on that frame. Writes
  a system defers (`Commands`, and `SetChanged` called from inside a system) are
  stamped by the stage's command flush, which takes a tick of its own after
  every system of the stage — so they too land in time for later stages.
- **Exactly once.** The lower bound is exclusive and `lastRun` is stored per
  system, so no consumer sees a change twice and no consumer consumes it on
  another's behalf.
- **Nothing is lost while a system is gated out.** A `RunIf`-skipped run does
  not `Fetch`, so `lastRun` stays put and the next real run spans the gap.
- **Same-stage ordering is on you.** Two systems in one stage may share a
  parallel batch, in which case their tick order is not their source order. If a
  consumer must see a same-frame producer, order them (`.After("producer")`) or
  put them in different stages — the same requirement Bevy imposes.
- **A direct `world.Set` is stamped with the global tick**, which a sibling
  system of the same parallel batch may already have bumped. A system can
  therefore see its own direct write as "changed" on its next run. Go through
  `Commands` when that matters.
- **An idle consumer is nearly free.** Each column keeps the newest tick of its rows,
  so `Changed<T>` / `Added<T>` skip a whole archetype with one comparison when nothing
  in it changed.

Long-lived worlds: at ~300 systems and 1000 fps the 32-bit tick wraps in hours,
so `App` runs Bevy's `check_change_ticks` pass (`World.CheckChangeTicks`) every
`ChangeTick.CheckTickThreshold` ticks, clamping stored ticks that have aged past
`ChangeTick.MaxChangeAge`. Changes older than that may be dropped — the same
bound Bevy documents.

The stateless `world.Query<Data<..>, Filter<..>>()` helpers cannot do this: with
no per-consumer `lastRun` their window is the previous FRAME's tick span, so a
same-frame producer is invisible to them. They are for reading state and for
tests; same-frame wiring needs a real `Query<>` system param.

```csharp
Query<Data<Position, Velocity>, Without<Mass>> q1;
Query<Data<Position>, Changed<Position>>       q2;
Query<Data<Sprite>,    Filter<With<Mass>, Without<Moon>>> q3;
Query<Empty,           Filter<With<Position>, With<Mass>>>  q4;
Query<Data<Transform>, Or<Changed<Position>, Changed<Rotation>>> q5;
```

`Optional<T>` example — the query type is shown so the `Ptr<T>` shape of the
loop variables is obvious:
```csharp
app.AddSystem((Query<Data<Position, Velocity>, Filter<Optional<Position>>> q) =>
{
    foreach ((Ptr<Position> maybe, Ptr<Velocity> vel) in q)
        if (maybe.IsValid())
            maybe.Ref.X += 1;
})
.InStage(Stage.Update).Build();
```

### Resources — `Res<T>` and `ResMut<T>`

Resources are App-owned singletons.

```csharp
app.AddResource(new Time { Frame = 0.016f });

app.AddSystem((Res<Time> t)    => Console.WriteLine(t.Value.Frame));   // ref readonly
app.AddSystem((ResMut<Score> s) => s.Value.Points += 10);              // ref T
```

### `Local<T>`
Per-system persistent state. Each system gets its own copy.

```csharp
app.AddSystem((Local<int> n) => Console.WriteLine(++n.Value))
   .InStage(Stage.Update).Build();
```

### Events — `EventReader<T>` / `EventWriter<T>`
Queue lives on `App`. An event is readable from the stage after the one it is sent in,
when the commands of that stage are applied too: it never comes before the entity it is
about. The stages up to that one read it in the next frame, after which it is gone. Each
reader reads each event once. Events that a system of a fixed stage reads wait for it: see
[Fixed steps](#fixed-steps).

```csharp
struct ScoreEvent { public int Points; }

app.AddSystem((EventWriter<ScoreEvent> w) => w.Send(new ScoreEvent { Points = 100 }))
   .InStage(Stage.Update).Build();

app.AddSystem((EventReader<ScoreEvent> r) =>
{
    foreach (var e in r.Read())
        Console.WriteLine(e.Points);
})
.InStage(Stage.PostUpdate).Build();
```

A reader in a run condition reads too. Give what else must hold a `RunIf` of its own,
before it, or an event seen while that does not hold is gone for the condition:

```csharp
.RunIf((Res<State<GameState>> s) => s.Value.Current == GameState.Playing)
.RunIf((EventReader<ScoreEvent> r) => r.HasEvents)
```

### `RemovedComponents<T>`

The entities that lost a component since this system last ran, by `Remove` or with the entity itself:

```csharp
app.AddSystem((RemovedComponents<Burning> removed, Commands commands) =>
{
    foreach (var entity in removed.Read())
        commands.Spawn().Insert(new Smoke { From = entity });
}).InStage(Stage.PostUpdate).Build();
```

- Each system sees each removal once, from when it was added to the app on, also when a `RunIf` kept it from running for long (Bevy
  forgets after two frames). What it has not seen is kept, 8 bytes each: a system that never runs again keeps all.
- Commands apply at the end of a stage: a later stage sees the removal in the same frame, an earlier one in the next.
- The entity may be gone, or have the component again. For the value it had, observe `OnRemove<T>`.
- Types that no system asks for are not recorded.
- In a parameter of your own that is no `CompositeSystemParam` it sees only what is removed after the first run of its system.

### States — `Res<State<T>>` / `ResMut<NextState<T>>`

```csharp
enum GameState { Menu, Playing, Paused }
app.AddState(GameState.Menu);

app.AddSystem(StartGame).OnEnter(GameState.Playing).Build();
app.AddSystem(StopMusic).OnExit(GameState.Playing).Build();

app.AddSystem((ResMut<NextState<GameState>> next) =>
    next.Value.Set(GameState.Playing))
.InStage(Stage.Update).Build();

app.AddSystem((Res<State<GameState>> s) =>
    Console.WriteLine($"{s.Value.Previous} -> {s.Value.Current}"))
.InStage(Stage.Update).Build();
```

Transitions queue via `NextState` and apply after the frame.

An entity that belongs to a state needs no OnExit system to clean it up:

```csharp
cmd.Spawn().Insert(new DespawnOnExit<GameState>(GameState.Menu));
```

It goes with its children when the state is left, after the `OnExit` systems and
before the next state's `OnEnter` ones.

#### Computed states and sub-states

A **computed state** gives several values one name. A **sub-state** is there only while another state says so, and changes
freely meanwhile:

```csharp
enum Screen { Menu, Playing, Paused }
enum InGame { Yes }
enum Phase { Setup, Battle, End }

app.AddState(Screen.Menu);
app.AddComputedState<InGame, Screen>(screen => screen is Screen.Playing or Screen.Paused ? InGame.Yes : null);
app.AddSubState<Phase, InGame>(inGame => inGame == InGame.Yes ? Phase.Setup : null);

app.AddSystem(SpawnWorld).OnEnter(InGame.Yes).Build();         // not again after a pause
app.AddSystem(Fight).InStage(Stage.Update).RunIfState(Phase.Battle).Build();
```

- With null the state is not there: `app.HasState<InGame>()` and `State<InGame>.Exists` are false, `RunIfState` does not hold, `Current` throws.
- Up to three states to go by, as in `AddComputedState<T, A, B>((a, b) => ...)`. One that is itself not there comes as null. Add them
  first; it throws otherwise. Let the function go by its arguments alone: when it is called is not promised.
- `NextState<Phase>` changes a sub-state. Set in the frame in which it begins, it replaces the first value; while it is not there, it does nothing.
  A computed state cannot be set.
- All change together, after the frame; with `app.SetState` at once. With such states in the app, everything is left before anything is entered:
  `OnExit` from the sub-state up to what it depends on, `OnEnter` the other way. Without any, each state is left and entered in turn.
- A source that changes while the result stays the same is no transition. Bevy runs `OnExit` and `OnEnter` again for one with a single source.

### `RunIf`
Gate a system on any system-parameter-driven condition. Multiple conditions
must all hold for the system to run.

```csharp
app.AddSystem(DoWork)
   .InStage(Stage.Update)
   .RunIf((Res<Counter> c) => c.Value.Value % 2 == 0)
   .RunIf((Query<Data<Position, Velocity>> q) => q.Count() > 0)
   .Build();
```

### Composite system parameters

Group related params into a single parameter object. Inherit
`CompositeSystemParam` and register inner params in the constructor — the
base class forwards `Initialize` / `Fetch` / access merging automatically.

```csharp
public sealed class PhysicsParams : CompositeSystemParam
{
    public readonly Query<Data<Position, Velocity>> Moving;
    public readonly Res<TimeResource>               Time;
    public readonly Commands                        Commands;

    public PhysicsParams()
    {
        Moving   = Add(new Query<Data<Position, Velocity>>());
        Time     = Add(new Res<TimeResource>());
        Commands = Add(new Commands());
    }
}

app.AddSystem((PhysicsParams p) =>
{
    foreach (var (pos, vel) in p.Moving)
        pos.Ref.X += vel.Ref.X * p.Time.Value.Delta;
})
.InStage(Stage.Update).Build();
```

Implement `ISystemParam` directly (`Initialize(App)`, `Fetch(App)`,
`GetAccess()`) only if you need behavior the composite base can't express.
Pass each of the three on to every inner param: `Commands` apply only if they got their
`Initialize`, and `GetAccess` keeps two systems that conflict from running at once.

See the widgets in `src/TinyEcs.Bevy.UI/Widgets/` for full examples.

## Time

| Resource       | What it is | In Bevy |
|----------------|------------|---------|
| `Time`         | The time of the game; in a fixed stage that of the step. What most systems read. | `Time` |
| `Time.Real`    | The time of the host, which no pause and no speed changes. | `Time<Real>` |
| `Time.Virtual` | Pauses the game and sets its speed. | `Time<Virtual>` |
| `Time.Fixed`   | The length of a fixed step, and how far the frame is into the next one. | `Time<Fixed>` |

`TimePlugin` adds them; `SdlWindowPlugin` and `UiPlugin` add it for you.

`Frame` is the time since the last frame in seconds, `Total` the time since the start in milliseconds. `Delta` is
`Frame` as a `TimeSpan`, for timers. The library reads no clock itself: the window writes `Time` each frame. Without
`SdlWindowPlugin` your program does, before `app.Update()` or in a system up to `Stage.First`:

```csharp
time.Value.Frame = seconds;
time.Value.Total = (float)stopwatch.Elapsed.TotalMilliseconds;
```

Do not write `Total += ...`: after some hours a frame is too short to change a `float` of that size, and the clock stands. Take it from a clock, or keep the sum in
a `double`.

Until the end of `Stage.First`, and between two frames, `Time` is what was written there, also while the game is paused.

### Pause and speed

```csharp
app.AddSystem((Res<KeyboardInput> keys, ResMut<Time.Virtual> game) =>
{
    if (keys.Value.IsPressedOnce(KeyCode.P))
        game.Value.Toggle();             // or Pause(), Unpause()
    if (keys.Value.IsPressedOnce(KeyCode.Space))
        game.Value.RelativeSpeed = 0.5f; // slow motion
})
.InStage(Stage.Update).Build();
```

- It counts from the next frame on (set in `Stage.First`, from this one). While the game is paused `Time.Frame` is 0 and `Time.Total` stands: what moves by
  `Time` stops, but its systems run. To skip them, `.RunIf((Res<Time.Virtual> game) => !game.Value.IsPaused)`.
- The UI reads `Time.Real`: its carets, double clicks and hover times go on in a pause menu. So should a menu of yours.
- `game.Value.MaxDelta`, 250 ms, is the most that one frame adds to `Time.Virtual`, so that the game does not jump after
  a hitch. It bounds the fixed steps. `Time` itself is not cut, other than in Bevy: a system that must not see a long
  frame reads `Time.Virtual`, which has a `Frame` too.

### Fixed steps

Physics, and all that must not depend on the frame rate, goes into `Stage.FixedUpdate`. It runs 64 times for each second
of the game: several times in a slow frame, and not at all in many fast ones.

```csharp
app.AddSystem((Query<Data<Body>> bodies, Res<Time> time) =>
{
    foreach (var (_, body) in bodies)
    {
        body.Ref.Last = body.Ref.Position;
        body.Ref.Velocity.Y -= 9.81f * time.Value.Frame;            // 1/64 in every step
        body.Ref.Position += body.Ref.Velocity * time.Value.Frame;
    }
})
.InStage(Stage.FixedUpdate).Build();

// Between two steps the picture would stand: draw between the last two positions.
app.AddSystem((Query<Data<Transform, Read<Body>>> bodies, Res<Time.Fixed> steps) =>
{
    foreach (var (transform, body) in bodies)
        transform.Ref.Translation = Vector3.Lerp(body.Ref.Value.Last, body.Ref.Value.Position, steps.Value.OverstepFraction);
})
.InStage(Stage.Update).Build();
```

- One step runs `FixedFirst`, `FixedPreUpdate`, `FixedUpdate`, `FixedPostUpdate` and `FixedLast`. All steps of a frame run
  just before `Stage.Update`, after your own stages between `PreUpdate` and `Update`. Ordering, sets, conditions, threads
  and commands are those of any stage: what a stage of a step spawns is there in the next one.
- `app.AddResource(Time.Fixed.FromHz(30))` sets the rate; `Timestep` of the resource changes it later.
- **A pressed key is news for one frame**, which may have no step, or three. Send an event from `Stage.PreUpdate`, and
  read it in the step: what a fixed system reads waits until a step has run, also through a pause, and is read once.
  Read it in the system: a reader in its `RunIf` is known only once it has been asked, and may miss events before that.

  ```csharp
  app.AddSystem((Res<KeyboardInput> keys, EventWriter<Jump> jumps) =>
  {
      if (keys.Value.IsPressedOnce(KeyCode.Space))
          jumps.Send(new Jump());
  })
  .InStage(Stage.PreUpdate).Build();
  ```
- `Changed<T>` and `Added<T>` report each change once, to the first step after it, however many frames that takes.
- `World.FrameCount` counts frames, not steps. States change at the end of the frame, not between two steps.
- Steps that take longer than the time they cover make the game slower, not the frame endless: at most 16 steps
  run in one, with the defaults and without a higher speed.

### Timers

```csharp
struct Bomb { public Time.Timer Fuse; }

commands.Spawn().Insert(new Bomb { Fuse = Time.Timer.FromSeconds(3, TimerMode.Once) });

app.AddSystem((Commands commands, Query<Data<Bomb>> bombs, Res<Time> time) =>
{
    foreach (var (entity, bomb) in bombs)
    {
        if (bomb.Ref.Fuse.Tick(time.Value.Delta).JustFinished)
            commands.Entity(entity.Ref).Despawn();
    }
})
.InStage(Stage.Update).Build();
```

- A timer goes on only when it is ticked, by the time it is given. `Elapsed`, `Remaining` and `Fraction` say how far it is.
- A `TimerMode.Repeating` one begins anew each time. In a long frame it can finish several times: `TimesFinishedThisTick`.
- `Pause`, `Unpause` and `Reset` do what they say; a paused one stays paused through a `Reset`.
- It is a struct: tick it through a `ref`, as `bomb.Ref.Fuse` is, or the `Value` of a `ResMut` or a `Local`. A copy goes on
  alone, and `Res` gives a copy.
- `Time.Stopwatch` only adds up: `Tick`, `Elapsed`, `Pause`, `Unpause`, `Reset`.
- Both are inside `Time`, as .NET has a `Timer` and a `Stopwatch` too. `using Timer = TinyEcs.Bevy.Time.Timer;` makes it short.

To run a system once in a while, a condition is enough:

```csharp
app.AddSystem(SpawnWave).InStage(Stage.Update).RunIf(app.OnTimer(TimeSpan.FromSeconds(10))).Build();
app.AddSystem(Save).InStage(Stage.Last).RunIf(app.OnRealTimer(TimeSpan.FromMinutes(5))).Build();
```

`OnTimer` goes by `Time`, so it stops while the game is paused, and in a fixed stage it goes by the steps. `OnRealTimer` goes by
`Time.Real`. Each call makes one timer, for one system or one set: several systems on the same beat belong in a set, and
several sets in a parent set, all in one stage, as a set is asked once per stage and each time ticks the timer. For
several stages, tick a `Time.Timer` in a resource in the first one. Conditions are asked in order until one does not hold, so put the timer first if it is to
go on regardless of the others.

## Curves

They need no plugin and no renderer.

```csharp
// From one value to another: float, Vector2, Vector3, Vector4, a colour, and Quaternion the shorter way.
var opening = new EasingCurve<Vector3>(closed, open, EaseFunction.CubicInOut);
door.Ref.Translation = opening.Sample(timer.Fraction);

// Along points, from 0 to the number of segments.
var road = CubicCurve.CatmullRom<Vector3>([a, b, c, d], cyclic: true);
var place = road.Position(distance % road.Segments.Length);
var direction = Vector3.Normalize(road.Velocity(distance % road.Segments.Length));

// As in CSS.
var ease = CubicSegment.BezierEasing(new(0.25f, 0.1f), new(0.25f, 1));
var y = ease.Ease(0.5f);
```

- `EaseFunction` has those of Bevy: `In`, `Out` and `InOut` of `Quadratic`, `Cubic`, `Quartic`, `Quintic`, `Sine`, `Circular`, `Exponential`, `Elastic`,
  `Back`, `Bounce`; `SmoothStep` and `SmootherStep`; `Linear`, `Steps(4, JumpAt.End)`, `Elastic(omega)`. `Sample` limits the time to 0..1.
- `CubicCurve` makes `CatmullRom`, `CardinalSpline` and `Hermite` (through the points), `BSpline` (near them, smoother), `Bezier` (four points for each segment)
  and `Linear`. A curve has `Position`, `Velocity` and `Acceleration`.
- A segment takes the time 1 however long it is, so the speed along the way changes from one to the next.

Not as in Bevy: `ElasticIn`, `ElasticOut` and `ElasticInOut` begin at 0 and end at 1 exactly, where Bevy's formulas miss by up to 1/2000.

Not there: NURBS and Bevy's `Curve` trait with its combinators. Animations have curves of their own, which [take both](animation.md#easings-and-splines).
A struct of up to four `float`s and nothing else, as a colour, can be the value of all of these when it has the interface `IAnimatable`. That they are `float`s is not checked.

## Bounding shapes and casts

Boxes and round shapes for a quick answer to what may touch, in a game with a renderer or without. They need no plugin.

```csharp
var player = new Aabb2d(position, halfSize);              // or FromMinMax, FromPointCloud
var blast = new BoundingCircle(center, 3);
if (blast.Intersects(player)) { /* ... */ }

// What a ray hits, and how far away.
float? distance = new RayCast2d(gun, forward, 100).AabbIntersectionAt(player);

// The same for something that has a size itself: how far a ball can go.
var ball = new BoundingCircle(Vector2.Zero, 0.5f);
float? free = velocity == Vector2.Zero ? null       // a cast needs a direction
    : new BoundingCircleCast(ball, position, velocity, velocity.Length() * dt).CircleCollisionAt(blast);
```

| 2D | 3D |
|---|---|
| `Aabb2d`, `BoundingCircle` | `Aabb3d`, `BoundingSphere` |
| `RayCast2d` | `RayCast3d` |
| `AabbCast2d`, `BoundingCircleCast` | `AabbCast3d`, `BoundingSphereCast` |

- They have `Intersects`, `Contains`, `Merge`, `Grow`, `Shrink`, `ScaleAroundCenter`, `ClosestPoint`, `TranslatedBy`, `RotatedBy` and `TransformedBy`. To touch
  is to intersect. None changes itself: a method returns a new one.
- A cast gives the distance along the ray, 0 when it starts inside, and null for no hit. The direction may have any length but 0.
- Turned, an `Aabb2d` or `Aabb3d` is the box around the turned box, so it grows with each turn: turn the first one each time.
- From the renderer: `new RayCast3d(ray.Origin, ray.Direction, 100)` for a `Ray3d` of a camera. The `Aabb` of a mesh is in the space of its
  entity: `new Aabb3d(aabb.Center, aabb.HalfExtents).TransformedBy(...)`, scaled before. For hits of the triangles see `MeshRayCast` in [render.md](render.md).

It is no physics: nothing keeps things apart. The shapes to draw or to ask (Bevy's primitives) have no `aabb_2d` here.
Not as in Bevy: `BoundingSphere.ClosestPoint` is right wherever the center is; Bevy 0.20 gives the right point only for a sphere at the origin.

## Component bundles

Group related components for ergonomic spawning. Implement `IBundle`:

```csharp
struct PlayerBundle : IBundle
{
    public Position Position;
    public Health   Health;
    public Sprite   Sprite;

    public readonly void Insert(EntityCommands e)
    {
        e.Insert(Position);
        e.Insert(Health);
        e.Insert(Sprite);
    }
}

app.AddSystem((Commands cmd, Query<Data<Player>> players) =>
{
    // Spawn a new entity with the full bundle.
    cmd.SpawnBundle(new PlayerBundle { /* ... */ });

    // Re-equip every existing player from a different bundle.
    foreach (var (entity, _) in players)
        cmd.Entity(entity.Ref).InsertBundle(new RespawnBundle { /* ... */ });
})
.InStage(Stage.Update).Build();
```

## Observers

Global observers are registered on `App` and fire for any entity.

```csharp
app.AddObserver<OnSpawn>(t =>
    Console.WriteLine($"#{t.EntityId} spawned"));

app.AddObserver<OnAdd<Health>>(t =>
    Console.WriteLine($"first-time health = {t.Component.Value}"));

app.AddObserver<OnInsert<Health>>(t =>
    Console.WriteLine($"health now {t.Component.Value}"));

app.AddObserver<OnRemove<Health>>(t =>
    Console.WriteLine($"health removed: {t.Component.Value}"));

app.AddObserver<OnDespawn>(t =>
    Console.WriteLine($"#{t.EntityId} gone"));
```

Observers can take system parameters:
```csharp
app.AddObserver<OnDespawn, Res<EntityTracker>, ResMut<Stats>>((t, tracker, stats) =>
{
    tracker.Value.LogDespawn(t.EntityId);
    stats.Value.EntityCount--;
});
```

The last argument of `AddObserver` and `Observe` is an optional condition, asked at
every trigger. `app.When` makes one from system parameters:
```csharp
var playing = app.When((Res<Paused> p) => !p.Value.On);
app.AddObserver<On<Hit>, ResMut<Stats>>((t, stats) => stats.Value.Hits++, playing);
```

Entity-tied observers attach during spawn or to an existing entity. They go with
it when it is despawned, after they were told: `OnDespawn` first, then `OnRemove<T>`
of each component. The base form takes the trigger only; extra system parameters
can follow.

```csharp
app.AddSystem((Commands cmd) =>
{
    // Attach an observer to a brand-new entity.
    cmd.Spawn()
        .Observe<OnInsert<Health>>(t => Console.WriteLine(t.Component.Value))
        .Insert(new Health { Value = 100 });

    // Attach an observer that itself takes system parameters.
    cmd.Spawn()
        .Observe<OnInsert<Health>, Commands>((t, inner) =>
            inner.Spawn().Insert(new Particle()))
        .Insert(new Health { Value = 99 });
})
.InStage(Stage.Startup).Build();
```

Custom events via `commands.EmitTrigger`:
```csharp
struct CustomEvent { public string Message; }

app.AddObserver<On<CustomEvent>>(t =>
    Console.WriteLine(t.Event.Message));

app.AddSystem((Commands cmd) =>
    cmd.EmitTrigger(new CustomEvent { Message = "Hello" }))
.InStage(Stage.Update).Build();
```

Available trigger types:
- `OnSpawn`, `OnDespawn`
- `OnAdd<T>`, `OnInsert<T>`, `OnRemove<T>`
- `OnReplace<T>` — carries the OLD value when it is overwritten, removed or lost with
  its entity, before the matching `OnInsert<T>` / `OnRemove<T>`. With `OnInsert<T>` it
  keeps an index by value right. An in-place `.Ref` write does not fire it.
- `On<TEvent>`

All triggers implement `IEntityTrigger` with reflection-free `EntityId`
access.

### Trigger propagation

`On<TEvent>` implements `IPropagatingTrigger`. When fired with
`propagate: true`, after the target entity's observers run, the trigger
bubbles up to the entity's `Parent`, then *its* parent, all the way to the
root. The observers tied to these entities run; `EntityId` is the target in all
of them. Any of them can call `trigger.Propagate(false)` to stop the bubble.

A global observer runs once, for the target only, before the walk up. If it calls
`Propagate(false)`, only the target's own observers still run. Bevy differs: it runs
global observers again for each entity on the way up.

```csharp
app.AddSystem((Commands commands, Query<Data<TinyEcs.Children>> withKids) =>
{
    foreach (var (entity, _) in withKids)
    {
        // Entity-targeted emit with bubbling enabled: the observers tied to
        // each ancestor (.Observe<On<DamageEvent>>) are invoked in turn.
        commands.Entity(entity.Ref)
            .EmitTrigger(new DamageEvent { Amount = 5 }, propagate: true);
    }
})
.InStage(Stage.Update).Build();

app.AddObserver<On<DamageEvent>, Query<Empty, With<Shielded>>>((trigger, shielded) =>
{
    Console.WriteLine($"#{trigger.EntityId} took {trigger.Event.Amount}");
    // Global: runs once, for the target. A shielded one keeps it from its parents.
    if (shielded.Contains(trigger.EntityId))
        trigger.Propagate(false);
});
```

`Commands.EmitTrigger(evt)` (no `propagate` argument) always emits both
globally and — if the event implements `IEntityTrigger` with `EntityId != 0` —
on the entity with `propagate: true`. Those are two emits: a global observer runs
for both, first with `EntityId` 0, then with the entity. The `EntityCommands.EmitTrigger`
overload defaults `propagate` to `false`, so you opt in.

## Plugins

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

## Loading files — `AssetServer`

An `AssetServer` loads files in the background, as Bevy's does. `Load` gives a handle at once. The file is
read and decoded on another thread, and the asset is there in a later frame:

```csharp
app.AddPlugin(new AssetPlugin { FilePath = "Content" });   // a folder beside the program; "assets" without this

app.AddSystem((Commands commands, Res<AssetServer> server) =>
{
    Handle<Image> tree = server.Value.Load<Image>("tree.png");
    commands.Spawn().Insert(new Sprite { Image = tree });
})
.InStage(Stage.Startup).Build();
```

Until then the sprite draws nothing, without an error. So do meshes, materials, skies and the UI; text takes no
space, and a sound starts from its beginning once it is there.

| | files | from |
|---|---|---|
| `Image` | `.png` `.jpg` `.jpeg` `.bmp` `.tga` `.hdr` | the renderer |
| `Shader` | `.wgsl` | the renderer |
| `Font` | `.ttf` `.otf` | the renderer |
| `AudioSource` | `.wav` `.mp3` `.ogg` `.oga` `.opus` `.flac` | the audio plugin |
| `Gltf` | `.gltf` `.glb` | `GltfPlugin`, which you add |
| `DynamicWorld` | `.scn` `.json` | `WorldSerializationPlugin`, which you add: see [scene.md](scene.md) |

- Ask for `Res<AssetServer>`: several systems may load at the same time. Outside of systems it is `app.GetResource<AssetServer>()`.
- The same path gives the same handle, and the file is read once. Write a path as the file is called, also in upper and lower case. `GetPath(handle)` gives it back.
- A path that leaves the folder is not loaded, whether with `..` or as a full path. Links in the folder are followed.
- Handles are not counted: `server.Value.Unload(tree)` frees the image, also while it is loading. What shows it draws nothing then. `Load` reads it anew, and gives another handle.

A second argument changes the asset before it is there, on the thread that has read it. It may also return another one:

```csharp
var brick = server.Value.Load<Image>("brick.png", image =>
{
    image.AddressMode = ImageAddressMode.Repeat;
    image.Mipmaps = true;
});
var sky = server.Value.Load<Image>("meadow.hdr", image => image.PanoramaToCube());
```

Only that of the first `Load` counts for a path. For a `Gltf` it runs on the thread of the app, where the model is put together.

### How far it is

```csharp
var state = server.Value.GetLoadState(tree);   // NotLoaded, Loading, Loaded or Failed
var why = server.Value.GetLoadError(tree);     // an exception when it has failed

app.AddSystem((EventReader<AssetLoadedEvent<Image>> loaded, EventReader<AssetLoadFailedEvent<Image>> failed) =>
{
    foreach (var file in loaded)
        Console.WriteLine($"{file.Path} is there");
    foreach (var file in failed)
        Console.WriteLine($"{file.Path}: {file.Error.Message}");
})
.InStage(Stage.Update).Build();
```

`Load` does not throw for a file that is missing or damaged. That goes to `App.ReportError` once, beside the event and the state. The file stays
failed: `Reload` tries it again. `Load` throws only for a type that has no loader at all.

For a loading screen, give an `AssetGroup` to each `Load`:

```csharp
app.AddState(Screen.Loading);
app.AddResource(new AssetGroup());

app.AddSystem((Res<AssetServer> server, ResMut<AssetGroup> level) =>
{
    server.Value.Load<Image>("tree.png", level.Value);
    server.Value.Load<AudioSource>("music.ogg", level.Value);
})
.OnEnter(Screen.Loading).Build();

app.AddSystem((Res<AssetGroup> level, ResMut<NextState<Screen>> next) =>
{
    Console.WriteLine($"{level.Value.Loaded} of {level.Value.Count}, {level.Value.Failed} failed");
    if (level.Value.IsDone)            // each is there, or has failed
        next.Value.Set(Screen.Playing);
})
.InStage(Stage.Update).RunIfState(Screen.Loading).Build();
```

### Files that change

While you make a game, let it follow the files on the disk:

```csharp
app.AddPlugin(new AssetPlugin { FilePath = "Content", WatchForChanges = true });   // off without it, as in Bevy
```

Once a file has not changed for 0.3 seconds it is read again, on the threads of the server. What was made of it takes the place of the old under the same handle, so all that has the handle shows
the new one. `server.Value.Reload("tree.png")` does the same by hand, without watching.

- A file that is damaged now leaves the old one, and is reported. One that is locked, as somebody writes it, is tried again for some 3 seconds. One that had failed comes under the handle that it had.
- Its state stays `Loaded`. There is no other `AssetLoadedEvent`, but an [`AssetEvent`](#events-of-assets).
- The function given to the first `Load` runs again. What the game itself has changed in the asset with `GetMut` is lost.

| | what follows |
|---|---|
| `Image` | all that shows it, also with another size: sprites, tile maps, materials, the UI, a sky and the light from it. A `TextureAtlasLayout` is yours to change. |
| `Shader` | the materials that use it, and those whose shaders import it. One that does not compile is reported, and what uses it is not drawn until it is right. |
| `Font` | `Text2d` and the UI, laid out anew |
| `AudioSource` | what begins to play from then on. A sound that plays goes on with the old one. |
| `DynamicWorld` | each `DynamicWorldRoot` replaces what it has spawned. What `WriteToWorld` has spawned stays. |
| `Gltf` | meshes, materials, pictures and animations. For its nodes see [models](render.md#models). It follows the `.bin` files and pictures that it names, too. |

- It is for the time in which you make the game: leave it off in what you give to others. The folder has to be there, and links in it are followed when loading, but not watched.
- When so many files change at once that the system cannot tell of all, that is reported: call `Reload` for those that you miss.

### Parts of a file

A `.gltf` or `.glb` file has many assets in it. Each has a label, and can be loaded by itself:

```csharp
Handle<Mesh> crown = server.Value.Load<Mesh>("tree.glb#Mesh0/Primitive0");
Handle<StandardMaterial> bark = server.Value.Load<StandardMaterial>(GltfAssetLabel.Material(0).FromAsset("tree.glb"));   // "tree.glb#Material0"
```

| label | what it is |
|---|---|
| `Scene0` | `GltfScene`, for a `GltfSceneRoot` |
| `Mesh0/Primitive0` | `Mesh` |
| `Material0`, `DefaultMaterial` | `StandardMaterial` |
| `Texture0` | `Image`, when a material of the file shows it |
| `Animation0` | `AnimationClip` |

- The file is read once, for all its parts and for `Load<Gltf>("tree.glb")`, and all that is in it comes with it. `Unload` of that `Gltf` frees all of them.
- When several primitives of a file are the same mesh, or textures the same picture, their labels are one asset with one handle. If they are not the same any more when the file is read again, one label keeps the handle, and the others get new ones:
  what had the handle from another label shows the wrong one until you `Load` that label again. This does not happen to a label that was asked for before the file was there.
- A file whose name has a `#` goes first: `Load<Image>("a.glb#b.png")` is that file when it exists.
- `GetPath` of a material of a model gives such a path, so a [scene](scene.md) can be saved with it.
- A label that is not in the file fails, and the message says which there are.
- Nodes, meshes and skins, which are assets in Bevy, are lists of the `Gltf` here. `Material0` is what Bevy calls `Material0/std`.

### Folders

```csharp
Handle<LoadedFolder> level = server.Value.LoadFolder("levels/first", group);

if (server.Value.IsLoadedWithDependencies(level) && folders.Value.TryGet(level, out var folder))   // Res<Assets<LoadedFolder>> folders
    foreach (var file in folder.Handles)                 // in the order of their paths
        if (file.TryTyped<Image>(out var image))
            pictures.Add(image);
```

- It has all files in it and in the folders below. Each is loaded as the type that got the last loader for its extension; files without one are left out, and hidden ones.
- `IsLoadedWithDependencies` says that all that the loader of a file has asked the server for is there, and what those have asked for: of a folder its files, of a `DynamicWorld` the files that it names. When one of them
  fails it stays false. The group counts the folder and each file, and is done then too.
- With `WatchForChanges` the folder gets files that come and loses those that go. A file that is gone stays loaded until you `Unload` it.

### Events of assets

```csharp
app.AddSystem((EventReader<AssetEvent<Image>> events) =>
{
    foreach (var e in events)
        if (e.Kind == AssetEventKind.Modified && e.Handle == tree)
            Console.WriteLine("The tree looks different now");
})
.InStage(Stage.Update).Build();
```

`Added`, `Modified` and `Removed` tell of every asset in the `Assets<T>` of the app, whether a file brought it or your code: `GetMut` is `Modified`, each time. `LoadedWithDependencies` tells of files alone,
and again after each time they are read. As any event they are read from the next stage on. The first system that reads the events of a type gets `Added` for all that is there already, which Bevy does not do;
one that is added to the app later than that does not.
Bevy's `Unused` is not there, as handles are not counted. While nothing reads the events of a type they are not made.

### A loader of your own

It gets the full path, runs on any thread, and throws when it cannot read the file:

```csharp
app.RegisterAssetLoader<Level>(path => new Level(File.ReadAllLines(path)), "level");
// later: server.Value.Load<Level>("first.level"), and Res<Assets<Level>> has it
```

- It may call `Load` of the server for files that its own names. The group of the level does not wait for those: give them the group too.
- A loader for an extension that has one takes its place, as for a font with a gap between its lines: `app.RegisterAssetLoader(path => Font.FromFile(path, lineGap: 2), "ttf")`, after the plugin that
  brings the other.
- When an asset brings others of several types, return a function instead: it runs alone on the thread of the app and may add to every `Assets<T>`. A second function takes them away for `Unload`.
- Better give those labels. Then they can be loaded one by one, keep their handles when the file is read again, and go with it by themselves:

```csharp
app.RegisterLabeledAssetLoader<Level>(context =>
{
    var lines = File.ReadAllLines(context.Path);
    return () =>                                                       // alone, on the thread of the app
    {
        for (var i = 0; i < lines.Length; i++)
            context.AddLabeledAsset($"Line{i}", new Line(lines[i]));   // Load<Line>("first.level#Line0")
        return new Level(lines);
    };
}, unload: null, "level");
app.AddResource(new Assets<Line>());
```

- `context.AddLoaderDependency(path)`, before a second file is read, lets the asset follow that one too.

### When it happens

- What was read is put into `Assets<T>` in `Stage.PreUpdate`, by one system that runs alone. `Stage.Update` of the same frame sees the assets and the events.
- Up to 4 threads read, a quarter of the cores at most. They end when nothing is left to read. A game that ends waits for none of them.
- With `ThreadingMode.Single` there is no thread. The files are read in `Stage.PreUpdate`, in the order of the `Load` calls, and are all there after it: that is what tests want.
  Only files above `MaxPerFrame`, and those that a loader asks for, come later. `ThreadingMode.Auto` does the same on a computer with one core.
- The handles do not depend on the threads, as long as nothing is unloaded and no loader asks for other files.
- All that is ready comes in one frame, as in Bevy, and goes to the GPU in it. Fifty images of 2048x2048 at once took 0.2 to 0.35 seconds of that frame. With `new AssetPlugin { MaxPerFrame = 1 }`
  one file comes in each frame, and none took longer than 5 milliseconds. A model counts as one file, with all its pictures.
- A frame in which nothing arrives allocates nothing, also when it asks for the same path again without a second argument.

**Not there:** processed assets and `.meta` files, files from the web or from archives, and handles that are counted.

## Diagnostics

Values that are measured again and again: how long frames take, how many entities there are, and your own.

```csharp
app.AddPlugin(new FrameTimeDiagnosticsPlugin());      // fps, frame_time, frame_count
app.AddPlugin(new EntityCountDiagnosticsPlugin());    // entity_count
app.AddPlugin(new LogDiagnosticsPlugin());            // writes all to the console, once a second

app.RegisterDiagnostic(new Diagnostic("game/path_finding") { Suffix = "ms" });
app.AddSystem((ResMut<DiagnosticsStore> diagnostics) =>
{
    var start = Stopwatch.GetTimestamp();
    FindPaths();
    diagnostics.Value.AddMeasurement("game/path_finding", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
}).InStage(Stage.Update).Build();

app.AddSystem((Res<DiagnosticsStore> diagnostics) =>
    Show(diagnostics.Value.Get(FrameTimeDiagnosticsPlugin.Fps)?.Smoothed)).InStage(Stage.Last).Build();
```

```text
frame_time  :    6.941000ms (avg 6.944127ms)
fps         :  144.071000   (avg 144.006000)
frame_count : 1874.000000
entity_count:  212.000000   (avg 210.350000)
```

- A `Diagnostic` has its last `Value`, the `Average` of the last 120 (`MaxHistoryLength`), `Smoothed`, which is calm enough to show, and the values themselves by index.
- A value for a path that nobody registered, or whose diagnostic has `IsEnabled = false`, is ignored.
- Frame times go by the clock of the host (`Time.Real`), also while the game is paused. The host has to write `Time`, see [Time](#time).
- `LogDiagnosticsPlugin` has `WaitDuration`, `Filter` and `WriteLine`. The first two can be changed later: `ResMut<LogDiagnosticsState>`.
- How long each system of a stage and each [on demand](#systems-on-demand) takes: run with the environment variable `TINYECS_PROFILE=1` (`SystemProfiler`).

Not as in Bevy: paths are strings, there is no `Diagnostics` parameter, and nothing about the processor and the memory of the machine.

## Troubleshooting

| Symptom                                  | Fix                                                  |
|------------------------------------------|------------------------------------------------------|
| `System must be assigned to a stage`     | Call `.InStage(...)` (or `.OnEnter/.OnExit`) before `.Build()`. |
| `Circular dependency detected`           | Check `.After/.Before` chains for cycles.            |
| `No system with label X found`           | Add the labeled system before its dependents.        |
| Components don't update                  | Use `pos.Ref.X = ...`, not `pos.Value`.              |
| `The systems of FixedUpdate need a clock` | Add `TimePlugin`.                                    |
| A fixed system never runs                | `Time.Frame` is 0 when nobody writes it, or the game is paused. |
| Commands don't appear to apply           | They're deferred; effects land after the system (or batch). |
