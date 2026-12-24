# Animation

Models that walk, run and go from one to the other smoothly, and any other entity that moves by curves: a sprite, a door, a lamp, a camera.
Names and defaults follow Bevy 0.20; [where it differs](#differences-from-bevy) is listed below. `samples/TinyEcsRender3d` has a figure that walks and waves, made in code, and plays the animations of a glTF file.

## Project requirements

| Project | Holds | Targets |
|---|---|---|
| `TinyEcs.Bevy.Animation` | Clips, graphs and players, which move `Transform`s; no renderer | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Pbr` | `SkinnedMesh`: draws a mesh that joints bend | .NET 10.0 / 11.0 |
| `TinyEcs.Bevy.Gltf` | Reads both from glTF files | .NET 10.0 / 11.0 |

The first one works without the other two, also on a server without a GPU. Checked as [the renderer](render.md#project-requirements) is. NativeAOT works.

## Quick start

Reference `TinyEcs.Bevy.Gltf`, and what [a window](render.md#quick-start) needs.

```csharp
using TinyEcs.Bevy;
using TinyEcs.Bevy.Animation;
using TinyEcs.Bevy.Gltf;

struct Fox;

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
```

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

This goes back to walking when a jump, which is played once, has ended. The jump is still there while it fades out, hence the second condition:

```csharp
app.AddSystem((Query<Data<AnimationPlayer, AnimationTransitions>, With<Fox>> foxes, Res<Gltf> fox) =>
{
    var (walk, jump) = (fox.Value.Animation("Walk"), fox.Value.Animation("Jump"));
    foreach (var (player, transitions) in foxes)
        if (player.Ref.Animation(jump) is { IsFinished: true } && !player.Ref.IsPlaying(walk))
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
- `SeekTo(seconds)`, `Pause()`, `Resume()`, and `Replay()`, which goes to time 0. What is finished stays so when you seek: only `Replay` and `Start` make it play again. Both keep speed, weight, repetition and pause.
- `SeekTime`, `Completions`, `IsFinished`, `IsPaused`, `Speed` and `Weight` tell how it stands. `Completions` stops at the number of times that it was to be played.

**A player is a small value, and each entity has a state of its own.** Give the same value to a hundred foxes that you spawn together, and each goes its own way from the first frame on. The first of them keeps the state behind the value, though:
for one that is spawned later, make a new `AnimationPlayer`, or it begins where the first one is by then. The same goes for `AnimationTransitions`. To change a fox later, ask its component, as the systems above do.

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
var walk = graph.AddClip(fox.Animations[0].Clip, 1, moving);
var run = graph.AddClip(fox.Animations[1].Clip, 1, moving);
var look = graph.AddClip(fox.Animations[2].Clip, 3, graph.Root);   // three times as strong as walk and run together

AnimationPlayer player = new();
foreach (var node in new[] { walk, run, look })
    player.Play(node).Repeat();
fox.Spawn(commands).Insert(player).Insert(new AnimationGraphHandle { Graph = graphs.Value.Add(graph) });
```

The weight of a clip is that of its node times that of its `ActiveAnimation`. You play clips, not blends.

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

- A curve moves the `Translation`, `Rotation` or `Scale` of a `Transform`, so relative to the parent, and overwrites what was there. Put the coin below a parent to place it.
- The times are seconds, not below 0, and grow. `Interpolation.Linear` is the default, and turns the short way round. `Step` holds each value until the next. `CubicSpline` takes three values for each key, as in glTF: in-tangent, value, out-tangent. What is no curve throws an
  `ArgumentException` that says where.
- Before its first key a curve has its first value, after its last key the last.
- `Duration` is the last key of all curves. Set it for a pause before it repeats.
- Of several parts, as the turret and the barrel of a tank, each has an id and the `AnimatedBy` of the tank. `AnimationTargetId.FromNames("Turret", "Barrel")` is made of the names on the way from the player to the entity, and is the same in every program. So a clip fits every skeleton with the same names.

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

The define `SKINNED` is there for a bent mesh, so `#ifdef SKINNED` tells the two apart.

## glTF files

What `Spawn` returns has an `AnimationPlayer` that plays nothing yet, and the `AnimationGraphHandle` of the file. `Insert` puts your own in their place.

- **Outside of systems** give `Gltf.FromFile` the clips and the graphs too, its last two parameters, and the same to `Unload`. Without them the animations are left out, and `Warnings` says so. A `GltfLoader` finds them by itself, once there is an `AnimationPlugin`.
- A file with a damaged animation or skin throws, as with anything else that is damaged, also when its animations are left out.
- A node without a name is animated as well: its name for the clips is "node 7", after its place in the file. Of sisters with the same name all but the first get their place appended, "Arm 7".
- A mesh whose skin has joints outside of the spawned scene is drawn unbent, which is a warning.
- Not read, with a warning: morph targets, and more than four joints for a vertex (`JOINTS_1`).

## It does not move

1. *Is there an `AnimationPlugin`?* A `GltfLoader` without one leaves the animations out, which is in `Warnings`.
2. *Does something play?* `Spawn` alone starts nothing.
3. *Is the player beside the graph?* The nodes are those of the `AnimationGraphHandle` on the same entity. *Silent.*
4. *Does time go on?* `Time.Frame` is 0 when nobody sets it. *Silent.*
5. *Do the names fit?* In code the `AnimationTargetId` of the entity has to be that of the clip, and its `AnimatedBy` has to name the player. *Silent.*
6. *Does it start anew in each frame?* `Start`, and `Play` of the transitions, go to the beginning.
7. *Does it jump back?* An animation is played once unless you say `Repeat()`; a system of yours that writes the same `Transform` in `Stage.Update` is overwritten.

## What it costs

1,000 characters of 24 joints that all walk take about 1.3 ms of the CPU in a frame with Vulkan, and 1 ms with DirectX 12: [the table](render.md#many-things) says how that was measured.

- **A crowd that stands costs nearly as much as one that walks.** What is saved is the players; where the joints are is computed and sent in every frame, for each skin that is not hidden, also for one outside of the view. Hide what is far away.
- The GPU bends each vertex anew in each pass: once for the picture, once for each shadow map that sees it, and once for the prepass.
- Nothing is allocated in a frame.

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

## What is not there yet

Morph targets, animations of a part of the body only (masks), adding one animation on top of another, events at a time of an animation, curves for anything but a `Transform`, inverse kinematics, root motion, fitting an animation to another skeleton, graphs from files, and joints of a `Mesh2d`.
