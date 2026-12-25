# Animation

Models that walk, run and go from one to the other smoothly, and any other entity that moves by curves: a sprite, a door, a camera, the [light of a lamp or a box of the UI](#any-other-component).
Names and defaults follow Bevy 0.20; [where it differs](#differences-from-bevy) is listed below. `samples/TinyEcsRender3d` has a figure that walks, waves and smiles while it does, blinks, breathes and leaves footprints, made in code, and plays the animations of a glTF file.

## Project requirements

| Project | Holds | Targets |
|---|---|---|
| `TinyEcs.Bevy.Animation` | Clips, graphs and players, which move `Transform`s, the [weights of faces](#faces) and [any other component](#any-other-component); no renderer | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Pbr` | `SkinnedMesh` and `MeshMorphWeights`: draws a mesh that joints bend, and one that shows expressions | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Gltf` | Reads both from glTF files | .NET 10.0 / 11.0 |

The first one works without the other two, also on a server without a GPU. Checked as [the renderer](render.md#project-requirements) is. NativeAOT works.

## Quick start

Reference `TinyEcs.Bevy.Gltf`, and what [a window](render.md#quick-start) needs.

```csharp
using System.Numerics;
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Input;   // for the key further below
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;
using TinyEcs.Bevy.Render.Wgpu;
using TinyEcs.Bevy.Sdl;
using TinyEcs.Bevy.Windowing;

var app = new App();
app.AddPlugin(new SdlWindowPlugin { Title = "Fox", Size = new Vector2(1280, 720) });
app.AddPlugin(new WgpuPlugin());
app.AddPlugin(new PbrPlugin());
app.AddPlugin(new AnimationPlugin());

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

while (!app.GetResource<WindowEvents>().CloseRequested)
    app.Update();

app.GetResource<RenderApp>().Dispose();
app.GetResource<SdlWindow>().Dispose();

struct Fox;
```

`PbrPlugin` comes after the window and `WgpuPlugin`.

`fox.Animation("Walk")` names an animation of the file, and `fox.Animation(0)` the first one; `fox.Animations` lists them. The camera and the light are up to you, as for [any model](render.md#models).

The player goes on by `Time.Frame` in `Stage.PostUpdate`. `SdlWindowPlugin` sets that time; without it your program does, in seconds.

## Fading

Change to another animation through the `AnimationTransitions`: it starts the new one from its beginning, and the old one loses its weight in the time that you give.

```csharp
app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf> fox) =>
{
    foreach (var (player, transitions) in foxes)
        transitions.Ref.Play(ref player.Ref, fox.Value.Animation("Run"), TimeSpan.FromSeconds(0.25)).Repeat();
})
.InStage(Stage.Update).RunIf((Res<KeyboardInput> keys) => keys.Value.IsPressedOnce(KeyCode.R)).Build();
```

- **Call it once**, when something changes, and not in each frame: each call starts anew.
- A duration of 0 switches at once, and also ends older fades that still run.
- It only knows what it started itself. What was started with `player.Play` plays on beside it: start the first animation through the transitions too, as above.
- What fades out is stopped at the end of the fade, or at once when it is paused.

This goes back to walking when all that plays has ended, as a jump does, which is played once. What repeats never ends, so a run that you start in the middle of the jump goes on:

```csharp
app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf> fox) =>
{
    foreach (var (player, transitions) in foxes)
        if (player.Ref.AllFinished)
            transitions.Ref.Play(ref player.Ref, fox.Value.Animation("Walk"), TimeSpan.FromSeconds(0.2)).Repeat();
})
.InStage(Stage.Update).Build();
```

`AllFinished` is true too when nothing plays. It is never true while something that repeats plays beside the jump, as breathing or an arm that waves: ask the jump itself then. It still plays, and still finishes, while it fades out. So ask too for all that may take its place, here the walk and the run. Otherwise the walk starts anew in each frame of the fade, or takes the place of a run that you started in the middle of the jump:

```csharp
app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf> fox) =>
{
    var (walk, run, jump) = (fox.Value.Animation("Walk"), fox.Value.Animation("Run"), fox.Value.Animation("Jump"));
    foreach (var (player, transitions) in foxes)
        if (player.Ref.Animation(jump)?.IsFinished == true && !player.Ref.IsPlaying(walk) && !player.Ref.IsPlaying(run))
            transitions.Ref.Play(ref player.Ref, walk, TimeSpan.FromSeconds(0.2)).Repeat();
})
.InStage(Stage.Update).Build();
```

## The player

| `AnimationPlayer` | |
|---|---|
| `Play(node)` | Plays it beside what plays already. One that plays goes on |
| `Start(node)` | The same, but from its beginning |
| `Stop(node)`, `StopAll()` | Ends it. What nothing else moves stays where it is |
| `PauseAll()`, `ResumeAll()` | All that play now |
| `Animation(node)` | What plays, to change it; null when it does not |
| `IsPlaying(node)`, `AllFinished` | One that is paused or finished still plays, until it is stopped |

`Play` and `Start` return the `ActiveAnimation`, and so does `Play` of the transitions. Its methods can be chained:

- `Repeat()`, or `SetRepeat(RepeatAnimation.Count(3))`. Without it an animation is played once, and holds its last pose until you stop it.
- `SetSpeed(2)` is twice as fast. Below 0 it runs backwards: go to its end first, with `SeekTo`.
- `SetWeight(0.3f)`, for [several at once](#several-at-once). The transitions set it for what they play.
- `SeekTo(seconds)`, `Pause()`, `Resume()`, and `Replay()`, which goes to time 0. What is finished stays so when you seek. `Repeat()` makes it go on; `Replay` and `Start` play it again from time 0, and keep speed, weight, repetition and pause. When it runs backwards, go to its end after them, as in `Replay().SeekTo(2)` for a clip of 2 seconds: one that is played once is over at once otherwise.
- `SeekTime`, `Completions`, `IsFinished`, `IsPaused`, `Speed` and `Weight` tell how it stands. `Completions` stops at the number of times that it was to be played.

**A player is a small value, and each entity has a state of its own.** Give the same value to a hundred foxes that you spawn together, and each goes its own way from the first frame on. The first of them keeps the state behind the value, though:
for one that is spawned later, make a new `AnimationPlayer`, or it begins where the first one is by then. The same goes for `AnimationTransitions`. To change a fox later, ask its component, as the systems above do.

- **From the next stage on** you can change one of them alone: each gets its own state at the end of the stage that spawns it. What you spawn outside of the stages, as before the first `app.Update()` or in an `OnEnter` system, shares the state until the first stage of the next frame is over.
- **Ask for `Data<AnimationPlayer>` to change one**, also when you only call `Pause()` or `SeekTo` on what `Animation(node)` returns, and for `Data<AnimationTransitions>` to fade. `View` is for looking only. The compiler does not stop you, as the state is behind a reference, but two systems with a `View`
  may run at the same time, and `app.FindAmbiguities()` says nothing of them.

## Several at once

Animations that play together are mixed by weight:

```csharp
player.Play(fox.Animation("Walk")).Repeat().SetWeight(0.7f);
player.Play(fox.Animation("Limp")).Repeat().SetWeight(0.3f);
```

Weights are relative: 7 and 3 are the same as 0.7 and 0.3. They count for each property of each entity by itself, so what only one of the animations moves, moves by that one whole. What none moves, or none with a weight above 0, is left alone.

An `AnimationGraph` says what is mixed with what. That of a glTF file has all its animations side by side. In one of your own, clips lie below blends, which are mixed as if they were one clip:

```csharp
var graph = new AnimationGraph();
var moving = graph.AddBlend(1, graph.Root);
var walk = graph.AddClip(fox.Clip("Walk"), 1, moving);
var run = graph.AddClip(fox.Clip("Run"), 1, moving);
var look = graph.AddClip(fox.Clip("Limp"), 3, graph.Root);   // three times as strong as walk and run together

AnimationPlayer player = new();
foreach (var node in new[] { walk, run, look })
    player.Play(node).Repeat();
fox.Spawn(commands).Insert(player).Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) });
```

The weight of a clip is that of its node times that of its `ActiveAnimation`. You play clips, not blends. `fox.Clip("Walk")` is the clip of an animation of the file, for a graph of your own.

## A part of the body

A node of the graph can leave parts of the body to others: put the ids of the body into groups, and name in the mask of the node those that it leaves alone. This knight walks, and waves with its right arm:

```csharp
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
```

- `Targets` gives the ids of the nodes of the file, all of them or a part. A name that is not there throws.
- Groups are 0 to 63. A target may be in several, and is left out when one of them is in the mask. A mask counts for all that is below the node too, and `graph.Root` may have one.
- `SetMask` takes the place of the mask that was there, and without groups there is none. It counts from the next frame on, for all that play this graph: the characters of a file share the one of the file. For masks of its own a character needs a graph of its own.
- What a node leaves alone it does not move: the others share the weight there, as if it did not play. What nobody moves stays where it is.

**With a mask on both, as above, the arm changes in one frame** when you start or stop the wave: what only one animation moves, it moves whole, whatever its weight. To fade the arm in and out, give the mask to the wave only, so that both move the arm, and let the wave take over by its weight:

```csharp
app.AddSystem((Query<Data<AnimationPlayer, Waving>> knights, Res<Gltf> knight, Res<Time> time) =>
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
```

`Waving` is a component of yours, `struct Waving { public bool IsOn; public float Share; }`. Beside others that have a weight of 1 together, as those of `AnimationTransitions` always have in the graph of a file, a weight of `w` is a share of `w / (1 + w)`. So for a share of `f` it is `f / (1 - f)`, with `f` up to 0.99: at 1
the weight would be infinite, which counts as no part. Start the wave with `player.Play`: the transitions would fade out the walk.

## On top of others

An additive blend takes its first child as it is, and adds the others to it: breathing goes on whatever the body does.

```csharp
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
```

What is added is the difference to a reference, times the weight. The reference is the first key of each curve of the clip, so an ordinary animation can be added as it is, and adds nothing at its beginning. A turn is added in the space of the parent. Weights are not relative here: with 0.5 it is half as deep,
above 1 it exaggerates.

- **A clip that holds one pose adds nothing**, as each key is the same as the first. `RelativeTo` makes a new clip that is the difference to another one, or to a time of it, `RelativeTo(stand, 0.5f)`: here leaning is what `Lean` has more than `Stand`. What the other does not move has its own first key as reference. The new clip is
  yours: `Unload` of the model does not remove it. It has the `Duration` and the [events](#events) that the old one had by then.
- **The first child is the one that was added to the graph first.** Its weight only says whether it has a part at all, above 0 or not. Where it moves nothing, as it has no curve there, is masked, or does not play, the reference takes its place: what is added alone, with a weight of 1, looks as if it was played alone.
- **A blend can be added too.** The differences of its children are mixed by weight. In an additive blend that is itself added all children are differences, also the first, and are summed. When the turns of such a sum come to more than 180 degrees and the weight of that blend is not 1, the joint snaps: a part of a turn is taken the short way round.
- Masks work the same in it: what a node leaves alone gets nothing added.

## Events

A clip can trigger events of yours when it passes a time, such as a foot that touches the floor. Add them once, after loading, and not for each character, as all share the clip:

```csharp
app.AddSystem((Commands commands, GltfLoader gltf, ResMut<Assets<AnimationClip>> clips) =>
{
    var knight = gltf.Load("Content/knight.glb");

    var walk = clips.Value.GetMut(knight.Clip("Walk"));
    walk.AddEvent(0.1f, new Footstep { IsLeft = true });
    walk.AddEvent(0.6f, new Footstep());

    AnimationPlayer player = new();
    player.Play(knight.Animation("Walk")).Repeat();
    knight.Spawn(commands).Insert(player).Insert(Transform.FromXYZ(7, 0, 0));
})
.InStage(Stage.Startup).Build();
```

Observers of `On<Footstep>` get them, with the entity of the player:

```csharp
app.AddObserver<On<Footstep>, Commands, Query<View<GlobalTransform>>>((step, commands, places) =>
{
    var (_, place) = places.Get(step.EntityId);
    var side = step.Event.IsLeft ? 0.1f : -0.1f;
    commands.Spawn().Insert(new Dust()).Insert(new Transform { Translation = Vector3.Transform(new(side, 0, 0), place.Ref.Value) });
});

struct Footstep { public bool IsLeft; }
struct Dust;
```

The event may be any struct. `Dust` is a component of yours, here with nothing to see yet. For one character alone there is `Observe<On<Footstep>>` of its entity. An event does not go up to the parents.

When it matters which part of the figure it was, give the event a target. Observers get the entity that the clip moves as that:

```csharp
walk.AddEventToTarget(knight.Targets("LeftFoot")[0], 0.1f, new Footstep { IsLeft = true });
```

It comes for each entity with that `AnimationTargetId` and an `AnimatedBy` that names the player, and for none that a [mask](#a-part-of-the-body) of the node leaves alone. Such an entity needs no `Transform`.

- **They run in `Stage.PostUpdate` after `TransformSystems.Propagate`**, beside no other system and on the thread that calls `app.Update()`, and see the `GlobalTransform`s of the pose of this frame. What they spawn, insert or despawn is there at the end of the stage. So a new entity is first drawn in the next frame, and a character that is despawned still gets the
  other events of this frame.
- **Each event comes once in a frame at most for each node that plays its clip**, also when the frame is longer than the clip: a pause of the program is not followed by a volley of steps. Two nodes of one clip both trigger it, and of a walk that is mixed with a run each triggers its own steps.
- In the order in which the animation passes them, also backwards; those of the same time in the order in which they were added. What lies at the end comes when it gets there, and what lies at 0 when it begins and each time it goes round.
- What ended has given what lies at its end. When it goes on from there by `Repeat()`, forwards or backwards, that does not come again; after `SeekTo`, `Replay` and `Start` it does.
- Nothing comes from what is paused, finished or stopped, for times that `SeekTo` jumps over, or without a part, when its weight or that of a blend above is 0. What fades out triggers until the fade is over, and what is masked triggers too, but for events with a target.
- An event after the end makes the clip longer, which holds its last pose until then. A `Duration` that you set shorter silences what comes after it.

## Clips made in code

A clip has curves for targets, each named by an `AnimationTargetId`. An entity takes the curves of its id from the player that its `AnimatedBy` names. That may be the entity itself, as for this sprite, which goes up and down, and tilts on its way down:

```csharp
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
```

- These curves move the `Translation`, `Rotation` or `Scale` of a `Transform`, or the [weights of a face](#faces). Those of [any other component](#any-other-component) come below. A curve overwrites what was there. A `Transform` is relative to the parent. Put the coin below a parent to place it.
- The times are seconds, not below 0, and grow. `Interpolation.Linear` is the default, and turns the short way round. `Step` holds each value until the next. `CubicSpline` takes three values for each key, as in glTF: in-tangent, value, out-tangent. What is no curve throws an
  `ArgumentException` that says where.
- Before its first key a curve has its first value, after its last key the last.
- `Duration` is the last key of all curves, or the last [event](#events) when that is later. Set it for a pause before it repeats.
- Of several parts, as the turret and the barrel of a tank, each has an id and the `AnimatedBy` of the tank. `AnimationTargetId.FromNames("Turret", "Barrel")` is made of the names on the way from the player to the entity, and is the same in every program. So a clip fits every skeleton that has the same names on the way, once its entities have their ids: those of a glTF model get them when an animation of the model moves them, one of its own or [from another file](#animations-from-another-file).

A system that adds something to an animation, such as a head that looks at something, comes after it:

```csharp
app.AddSystem((Query<Data<Transform, GltfName>> nodes) =>
{
    foreach (var (_, transform, name) in nodes)
        if (name.Ref.Value == "Head")
            transform.Ref.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f);
})
.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(TransformSystems.Propagate).Build();
```

That is for what an animation moves in each frame, as it then begins with the pose of the animation. Of anything else the turns would add up.

## Any other component

A curve can move any field of any component: the light of a lamp, the colour of a sprite, the width of a box of the UI, a number of your own. An `AnimatedField` names it, and the app gets an `AnimatedComponentPlugin` for each type of component:

```csharp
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
```

All that is said above holds for these too: [weights](#several-at-once), fades, [masks](#a-part-of-the-body) and [what is added](#on-top-of-others). Each field is mixed by itself. The entity needs no `Transform`.

- **What a field can be:** `float`, `Vector2`, `Vector3`, `Vector4`, `Quaternion`, and a struct of up to four `float`s and nothing else that says so with the interface `IAnimatable`, as both `Color`s do. Only `float`s count, which is not checked: whole numbers in it would be taken for them. *Silent.* It may lie in a struct of the component: `(ref Node node) => ref node.Width.Value`. Colours are mixed as they are stored, in sRGB.
- **For anything else** give a function that reads it as one of these and one that writes it:

  ```csharp
  static readonly AnimatedField<TextFont, float> FontSize = new(font => font.Size, (ref TextFont font, float size) => font.Size = (ushort)size);
  static readonly AnimatedField<Sprite, float> Frame = new(sprite => sprite.Atlas?.Index ?? 0, (ref Sprite sprite, float index) =>
  {
      if (sprite.Atlas is { } atlas)
          sprite.Atlas = atlas with { Index = (int)index };
  });
  ```

  They run on several threads at once, so they touch nothing but the component. Make such a field **once** and use it in all clips: two that were written twice are two properties, which are not mixed. What was made of `ref` may be made anew each time.
  They have to do for each entity with the component and the target id, also one without an atlas. When one throws, the rest of that entity is left out in this frame, all others are moved, and the first exception is reported as that of a system.
  For what is on or off use `Interpolation.Step` and write `value > 0.5f`.
- **`Changed<T>` sees it**, in the same frame, and only when the value is another one than before. So a box of the UI is [laid out anew](ui.md#the-relayout-gate) while it moves, and not while an animation holds its last pose. This is not so for a `Transform` and for `MorphWeights`.
- Without the plugin nothing moves, which is reported once. An entity that does not have the component is left alone. *Silent.*
- Do not move a field and a part of it, or the `Translation` of a `Transform` by both kinds of curve: which one is written last is not said, and the two writes are a change for `Changed<T>` in every frame, also when the animation stands still.

### What is in an asset

A clip moves components, so it cannot move the colour of a material, in Bevy neither. Let it move a component of yours, and write from that into the asset:

```csharp
app.AddPlugin(new AnimatedComponentPlugin<Heat>());

app.AddSystem((Query<View<Heat, MeshMaterial3d<StandardMaterial>>, Changed<Heat>> irons, ResMut<Assets<StandardMaterial>> materials) =>
{
    foreach (var (_, heat, material) in irons)
        materials.Value.GetMut(material.Ref.Material).Emissive = new Vector3(1, 0.2f, 0) * heat.Ref.Value;
})
.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Build();

struct Heat { public float Value; }
```

All that share the material glow with it: give what glows by itself a material of its own. `Changed` saves the work, and the way to the GPU, for what stands still.

## Easings and splines

`Eased` lets a curve go from each key to the next as an [`EaseFunction`](bevy.md#curves) says, for all kinds of curves. With two keys it is an `EasingCurve`. A `CubicCurve` gives the keys of a curve with `ToKeys`, here for a camera that takes four seconds for its way:

```csharp
var road = CubicCurve.CatmullRom<Vector3>([new(0, 1, 9), new(5, 2, 5), new(9, 1, 0)]);
float[] times = [0, 1, 4];   // when it is at each point
clip.AddCurve(id, AnimationCurve.Translation(times, road.ToKeys(times), Interpolation.CubicSpline));
clip.AddCurve(id, AnimationCurve.Rotation([0, 4], [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1.5f)]).Eased(EaseFunction.CubicInOut));
```

## Meshes with joints

A glTF model brings its skins: there is nothing to do. In code, a `Mesh` has `Joints` and `JointWeights`, up to four for each vertex, and the entity beside its `Mesh3d` a `SkinnedMesh` that says which entities the joints are. This strip bends in the middle:

```csharp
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
```

- `InverseBindposes` has one matrix for each joint: from the mesh to that joint, as it was when the mesh was made around it. The weights of a vertex are made to add up to 1.
- **The joints alone say where the mesh is.** The `Transform` of its own entity does not move it, as in Bevy and glTF: move the joints, or what is above them.
- While a joint is gone the mesh is not drawn, which is not reported: a character may be despawned in any order. Arrays that do not fit each other or the mesh are reported, once, and it is not drawn.
- Entities whose `SkinnedMesh` has the very same two arrays share the work, as the parts of one character with several materials. Set other arrays to change something, and do not write into them.
- Without a `SkinnedMesh`, or as a `Mesh2d`, such a mesh is drawn unbent.
- Its `Aabb` is computed in each frame around where the joints take it, in the space of its own entity. When that is flat, with a scale of 0, there is no such box: it has no end on any side then, and the mesh is never culled.

Shadows, culling and all effects of a camera follow the bent mesh, and many characters of one model are still one draw.

### A shader of your own

A [material of your own](render.md#a-3d-material-of-your-own) without a vertex shader needs nothing. With one, it matters whether it calls `mesh3d_vertex`, which is what bends the mesh. This one makes a character fatter, bent or not:

```wgsl
#import tinyecs::mesh3d

@vertex fn vertex(in: VertexInput) -> VertexOutput {
    var moved = in;
    moved.position += in.normal * 0.05;
    return mesh3d_vertex(moved);
}
```

| A vertex shader that | does with a mesh that joints bend |
|---|---|
| calls `mesh3d_vertex(in)` | the right thing: changes of `position`, `normal` and `tangent` before the call are bent with it, those of the `world_position` afterwards stay. Changes of `x_axis`, `y_axis`, `z_axis` and `origin` before the call do nothing: the joints take their place |
| computes the place itself, from `x_axis` to `origin` | draws it unbent, at its entity. It is still culled by the box around the bent one, so it can vanish at the edge of the view |
| reads `previous_x_axis` to `previous_origin` | is drawn, but is not in the [prepass](render.md#the-prepass), which is reported: these inputs are not there for a bent mesh |

The define `SKINNED` is there for a bent mesh, so `#ifdef SKINNED` tells the two apart. All of this holds for a mesh with a [face](#faces) too, also for one without joints: `mesh3d_vertex` takes the vertex as your shader gives it, moves the face, and then bends it.

## Faces

Bones cannot smile well. For that a mesh has *morph targets*: each says how far every vertex goes for one expression, as a smile or a closed eye, and a weight says how much of it is shown. A glTF model brings them, and its animations move the weights as they move the bones:

```csharp
app.AddSystem((Commands commands, GltfLoader gltf) =>
{
    var knight = gltf.Load("Content/knight.glb");
    AnimationPlayer player = new();
    player.Play(knight.Animation("Talk")).Repeat();
    knight.Spawn(commands).Insert(player);
    commands.InsertResource(knight);
})
.InStage(Stage.Startup).Build();
```

So there is nothing to do for what is in the file. `Spawn` gives the node of the mesh its `MorphWeights`, which begin as the file says, and what is drawn below it a `MeshMorphWeights` that names the node. This makes the knight blink every four seconds, whatever it says:

```csharp
app.AddSystem((Query<Data<MorphWeights, Read<GltfName>>> faces, Res<Gltf> knight, Res<Time> time) =>
{
    var blink = knight.Value.MorphTarget("Head", "blink");   // the number of the expression, by the names of the node and of the target
    foreach (var (_, weights, name) in faces)
        if (name.Ref.Value.Value == "Head")
            weights.Ref[blink] = time.Value.Total % 4000 < 150 ? 1 : 0;   // milliseconds
})
.InStage(Stage.PostUpdate).After(AnimationSystems.Animate).Before(VisibilitySystems.CalculateBounds).Build();
```

- **0 is the resting face, 1 the whole expression.** Below 0 and above 1 it is exaggerated, and what is not finite counts as 0. Expressions that are on together are added up.
- **After `Animate`**, as an animation overwrites the weights that it moves in each frame, all that its curve has. So write yours in each frame too. A face that no animation moves keeps what you wrote once.
- **Before `CalculateBounds`**, as the box for culling follows the weights. What you write later is drawn in the same frame, but with the box of the weights before.
- `knight.Meshes[0].MorphTargetNames` lists the names, when the file has any. `MorphTarget` throws for a name that is not there, and lists those that are.
- **Ask for `Data<MorphWeights>` to change them**, and for `View` only to look, as for [the player](#the-player). A value that you give to many entities becomes weights of its own for each at the end of the stage, as there. One that you copy in place, through `.Ref`, does so in the next `Stage.PostUpdate`, before `Animate`.
  Make a new value for what is spawned later, and for another `App`.

**In a mix** the weights behave as a `Translation` does, each by itself, and all that is said above of [weights](#several-at-once), [masks](#a-part-of-the-body) and [what is added](#on-top-of-others) holds. Two things follow:

- *What only one animation moves, it moves whole*, and nothing takes it back. A smile that only the wave has comes at once, not with the fade, and stays when the wave is over. So give the walk a curve too, with weights of 0.
- *A mask leaves out a node, so a whole face.* For a blink on top of speech add its animation, or write the weight, as above.

When two curves have different numbers of weights, those that the shorter one lacks count as 0.

### Made in code

A `Mesh` has `MorphTargets`, with the differences to the mesh, one for each of its vertices. This ball is squashed once in a second:

```csharp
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
```

Leave out what does not move: `Positions`, `Normals` and `Tangents` may each be null. For a face that no clip moves, the `Mesh3d`, its material, `MorphWeights` and `MeshMorphWeights` are enough. For one of several meshes put the weights on one entity, and name it in the `Reference` of each `MeshMorphWeights`.
When a clip moves them and that entity has no `Mesh3d`, which brings a `Transform`, insert a `Transform` too: an animation moves only what has one.

| When | the mesh is drawn |
|---|---|
| there are fewer weights than targets, or more | with 0 for those that are missing; what is too much is ignored |
| the entity of the `Reference` is gone, or has no weights | at rest |
| there is no `MeshMorphWeights`, or it is a `Mesh2d` | at rest |
| there is a `MeshMorphWeights`, but neither targets nor a `SkinnedMesh` | not at all, which is reported once |
| the GPU has no room for its targets | at rest, which is reported once. It is tried again when that mesh changes, not when another one is removed |

Shadows, the prepass and all effects of a camera follow the face, and so does its `Aabb`. It is made of what each target moves at most, times its weight: never too small, but with many expressions on it can be larger than the face.

## glTF files

What `Spawn` returns has an `AnimationPlayer` that plays nothing yet, and the `AnimationGraphHandle` of the file. `Insert` puts your own in their place.

- **Outside of systems** give `Gltf.FromFile` the clips and the graphs too, its last two parameters, and the same to `Unload`. Without them the animations are left out, and `Warnings` says so. A `GltfLoader` finds them by itself, once there is an `AnimationPlugin`.
- A file with a damaged animation or skin throws, as with anything else that is damaged, also when its animations are left out.
- A node without a name is animated as well: its name for the clips is "node 7", after its place in the file. Of sisters with the same name all but the first get their place appended, "Arm 7".
- A mesh whose skin has joints outside of the spawned scene is drawn unbent, which is a warning.
- `Targets()` gives the ids of its nodes, which clips and [masks](#a-part-of-the-body) know them by.
- **Faces:** a mesh may have parts with morph targets and parts without, as a head and its collar: the latter stay at rest. Two parts with different numbers of targets throw, and so do weights that are not as many as the targets. Names in `extras.targetNames` that do not fit are ignored, and weights of a mesh without targets,
  be it those that the file begins with or an animation of them, are left out, all with a warning. A mesh without normals gets those of flat triangles, at rest and moved.
- Not read, with a warning: what morph targets do to colours and UVs, and more than four joints for a vertex (`JOINTS_1`).

### Animations from another file

The character may be in one file and its animations in others, as those of Mixamo are. Load them into the character before you spawn it:

```csharp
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
```

They are in `knight.Animations` and in the graph of the knight then, beside its own, and `Unload` removes them too. Nothing else of those files is added, so they may have a mesh in them. Outside of systems it is `knight.AddAnimations(path, clips, graphs, "Walk")`. Both change the `Gltf`: a system that has it as a resource asks for `ResMut<Gltf>`, not for `Res<Gltf>`.

- **The names have to be the same** from the top of the file on: "Hips" below an "Armature" in one file and at the top of the other do not fit. `Warnings` says how many of the nodes that the animations move the character does not have, and names the first. It also names the first animation that moves another number of [weights](#faces) than the mesh of the node has morph targets. Nodes without a name, all but the first of sisters with
  one name, and what is below them are known by [places in the file](#gltf-files), and fit only when those are the same.
- **Load first, then spawn.** `Spawn` gives an `AnimationTargetId` and an `AnimatedBy` to the nodes that one of the animations moves by then. What was spawned before does not get those of the new ones.
- **Give the name when there is one animation.** Mixamo calls each one "mixamo.com": without a name of yours several files have animations of the same name, and `Animation(name)` and `Clip(name)` give the first of them. For a file with several animations a name throws.
- A file without animations throws an `InvalidDataException`, and `LoadAnimations` without an `AnimationPlugin` an `InvalidOperationException`. When it throws, nothing was added.
- The proportions are not fitted: bones get the length that they have in the file of the animation, where that moves their `Translation`.

## It does not move

1. *Is there an `AnimationPlugin`?* A `GltfLoader` without one leaves the animations out, which is in `Warnings`.
2. *Does something play?* `Spawn` alone starts nothing.
3. *Is the player beside the graph?* The nodes are those of the `AnimationGraphHandle` on the same entity. *Silent.*
4. *Does time go on?* `Time.Frame` is 0 when nobody sets it. *Silent.*
5. *Do the names fit?* The `AnimationTargetId` of the entity has to be that of the clip, and its `AnimatedBy` has to name the player. For the animations of [another file](#animations-from-another-file) `Gltf.Warnings` says whether they do, and what was spawned before they were loaded has no ids for them. Otherwise *silent.*
6. *Does it start anew in each frame?* `Start`, and `Play` of the transitions, go to the beginning.
7. *Does it stop?* An animation is played once, and then holds its last pose, unless you say `Repeat()`.
8. *Do you move it yourself?* What a system of yours writes into the same `Transform` before `AnimationSystems.Animate` is overwritten.
9. *Is it left out by a [mask](#a-part-of-the-body)?* Of the node, or of one above it. *Silent.*
10. *Is it added, and holds one pose?* That is no difference to itself: see [`RelativeTo`](#on-top-of-others). *Silent.*
11. *Is it a [face](#faces)?* Without a `MeshMorphWeights` beside the `Mesh3d` the `MorphWeights` move nothing. The entity with the weights needs a `Transform`, the `AnimationTargetId` and the `AnimatedBy`, not each of the meshes that show them. *Silent.* A mesh for whose targets the GPU has no room stays at rest, which is reported.
12. *Is it [another component](#any-other-component)?* A missing `AnimatedComponentPlugin` is reported. When only one of two mixed animations counts, they have two fields made of functions that were written twice. *Silent.*

When an [event](#events) does not come: is the observer one of `On<T>`, does its animation have a weight above 0, and is it not after the `Duration`? *Silent.*

## What it costs

1,000 characters of 24 joints that all walk take 1 to 1.7 ms of the CPU in a frame: [the table](render.md#many-things) says how that was measured. What saves some of it, measured on the same machine when they took 1.7 ms:

| | Saves of the 1.7 ms | |
|---|---|---|
| `PauseAll()`, or an animation that is over | nothing | It holds its pose, which is mixed and written in every frame all the same |
| `StopAll()`, or no player | 0.4 to 0.5 ms | Nothing is mixed or written. The joints stay as they are, so it looks like a pause |
| Hiding | 0.1 to 0.2 ms, and what the GPU does for it | Only the matrices of its joints are not computed. The player goes on, and the `Transform`s of the joints and the box around them are computed |
| Despawning | all | |

What the same characters cost more when they do more than walk, measured when the walk alone took 1.1 to 1.3 ms:

| | Costs more |
|---|---|
| A second animation for the 5 joints of an arm, with [masks](#a-part-of-the-body) on both | 0.04 ms |
| The same with a mask on the second only, as for a fade | 0.08 ms |
| Breathing [on top](#on-top-of-others), which moves 3 joints | 0.27 ms |
| An animation of all 24 joints on top | 0.4 ms |
| A [face](#faces) of 52 expressions that the walk moves too, about five of them on at a time | 0.2 to 0.25 ms |

- A character outside of the view costs the CPU as much as one in it, but it is not drawn. For a crowd far away stop the players, and despawn whom nobody will miss.
- The GPU bends each vertex anew in each pass: once for the picture, once for each shadow map that sees it, and once for the prepass.
- Of a face it adds up the expressions that are on, not all that there are: 100 heads of 5,000 vertices with 5 of 52 on took it 0.02 to 0.07 ms more than the same heads at rest, with one shadow of the sun. What the expressions take of its memory is [here](render.md#meshes).
- 24,000 entities with one animated `float` of [another component](#any-other-component), of 1,000 players, took 0.4 ms, and with three fields each 0.85 ms (medians of 2,000 frames, on a machine that did other things too). An app without an `AnimatedComponentPlugin` pays nothing for them.
- An animation of what the UI lays out costs a layout in each frame in which it moves: see [the relayout gate](ui.md#the-relayout-gate).
- Nothing is allocated in a frame without an event. An event with one observer takes about 120 bytes, as any trigger does.

## Differences from Bevy

1. *`SkinnedMesh.InverseBindposes`* is an array, not an asset: it needs no unloading.
2. *Joints.* A skin may have 65,536 of them, not 256.
3. *Mirrored.* Whether a bent mesh is inside out is told by its first joint, not by its entity: the joints are what is drawn.
4. *The box for culling* always follows the joints. Bevy asks for `DynamicSkinnedMeshBounds`.
5. *A glTF file has its graph ready*, as `Gltf.AnimationGraph`, with a node for each animation. In Bevy each program builds it.
6. *The player* is on the entity that `Spawn` returns. In Bevy it is on nodes below it.
7. *Nodes without names, and sisters of one name*, are animated. Bevy leaves out the first and mixes up the second.
8. *A fade of 0* ends older fades too.
9. *A player that was given to several entities* gives each a state of its own.
10. *Animations of other files* come with one call, `LoadAnimations`, into the graph of the model. In Bevy each program loads the clips and builds the graph.
11. *What is added* is the difference to a reference, the first key of the clip or what `RelativeTo` names. Bevy takes the values of the clip as differences, so that an ordinary one twists the figure. One that is made of differences, and begins with none, gives the same in both.
12. *Where the first child of an additive blend moves nothing*, the reference takes its place. Bevy sets the bare difference.
13. *The weight of that first child* only says whether it has a part. Bevy scales its pose, so that with 0.5 a figure sinks halfway into the ground.
14. *Masks* are set with one method, `SetMask`. Bevy has several, and makes nodes with a mask.
15. *Events without a part.* An animation with a weight of 0, its own or of a blend above, triggers nothing. In Bevy it does.
16. *Events at the end* come once when an animation ends there and goes on. Bevy triggers them twice.
17. *Which components clips move* has to be said, with an `AnimatedComponentPlugin` for each: the scheduler asks what a system writes. In Bevy it is found when the clip is played. There an `AnimatedField` is made by a macro, `animated_field!`.
18. *`Changed<Transform>`* does not see what an animation moves: it writes in place, as a write through `.Ref` does. Compare with the last value if you need it. That of [any other component](#any-other-component) does, and only when the value is another one: in Bevy each frame of an animation is a change.
19. *`MorphWeights`* lie in `TinyEcs.Bevy`, beside `Transform`, so that animations need no renderer. There may be more than 256 of them. Each entity has its own, as with the player.
20. *`MeshMorphWeights`* without a `Reference` shows the weights of its own entity. In Bevy it can hold weights itself; here they are always in a `MorphWeights`.
21. *`Mesh.MorphTargets`* is a list of targets, each with a name and arrays of its own that may be null. In Bevy all differences are one flat list, and the names lie apart. `ComputeMorphNormals`, and `Gltf.MorphTarget`, which finds an expression by its name, are not in Bevy.
22. *The box for culling follows the face.* Bevy leaves that of the resting mesh, so that what a target moves out of it vanishes at the edge of the screen.
23. *What the GPU gets.* 24 bytes for each vertex and target instead of 48, with normals and tangents as half floats, and only the expressions that are on, not all.

## What is not there yet

Masks for single expressions, morph targets that change colours or UVs, lips that follow a sound, layers that cover what is below them by a share (a [weight](#a-part-of-the-body) does that), functions of your own as curves, inverse kinematics, root motion, fitting an animation to another skeleton, graphs from files, and joints and faces of a `Mesh2d`.
