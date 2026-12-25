# UI Layer (`TinyEcs.Bevy.UI`)

ECS-driven retained-mode UI built on the Bevy layer, with layout from
Taffy ([TaffySharp](https://github.com/HanJaeJoon/TaffySharp), vendored in `external/TaffySharp`) and Bevy-style
component types (`Node`, `BackgroundColor`, `Interaction`, …).

## Project requirements
- Targets: .NET 9.0 / 10.0 / 11.0
- Depends on `TinyEcs.Bevy` and the vendored TaffySharp and StbTextEdit
- Renderer-agnostic — the UI assembly only produces `RenderCommand`s; the
  caller draws them (the sample uses Raylib).

## Plugin setup

```csharp
var world = new World();
var app   = new App(world, ThreadingMode.Single); // UI systems run single-threaded
app.AddPlugin(new UiPlugin
{
    LogicalSize = new Vector2(1280, 720),
    MaxElements = 8192,
    TextMeasurer = new MyTextMeasurer(),   // optional; default falls back to a basic one
});
```

`UiPlugin` adds the stage `UiPickPreGestureStage` (after `Stage.First`: refresh `UiPickCache` for
the frame's gestures) and `UiStage` (after `Stage.PostUpdate`, before `Stage.Last`), whose steps are
system sets run in this order, with a sync point (`ApplyDeferred`) between each, so every step sees
the commands the one before it queued:

| Set (`UiPlugin.`)   | Job                                                |
|---------------------|----------------------------------------------------|
| (`MarkupPlugin.LoadSet`, `SyncSet`) | Read the markup pages, write them to their entities. |
| `PreLayoutSet`      | Feed pointer state to the layout engine, reset `Interaction`.   |
| `LayoutSet`         | Walk the entity tree, declare to the layout engine, `EndLayout`, write `ComputedNode`. |
| `PickPostLayoutSet` | Refresh `UiPickCache` against the fresh layout. |
| `PostLayoutSet`     | Resolve hover / press from the pick, fire `UiClick` / `UiOver` / etc. |
| `RenderSet`         | Publish render commands to `UiRenderCommands`.     |

A system joins a step with `.InStage(UiPlugin.UiStage).InSet(UiPlugin.PostLayoutSet)`.
`UiPlugin.ChainWithSyncPoints(app, ...)` chains further steps the same way.

Resources registered: `UiScale`, `UiSurface`, `UiPointer`, `UiRenderCommands`,
`UiLayoutContext`, `UiTextureRegistry`, `UiFontRegistry`, `UiPickCache`,
`UiGestureGate`.

## The relayout gate

The tree only needs re-solving when a layout INPUT
changed, so `LayoutSet` is gated. The signal is **change ticks**: one
`Changed<T>` query per layout component (`Node`, `BackgroundColor`,
`BorderColor`, `BorderRadius`, `UiImage`, `Text`, `TextFont`, `TextColor`,
`TextWrap`, `ZIndex`, `GlobalZIndex`, `BoxShadow`, `UiCustom`,
`ScrollPosition`), plus a stored-last compare for `UiSurface.LogicalSize` /
`UiScale` (resources have no ticks).

**Contract for producers**: `commands.Insert(...)` / `entity.Set(...)` bump the
tick for you. An **in-place `.Ref` write does not** — Bevy's `set_if_neq`
situation. After mutating a layout component through a query ref, mark it:

```csharp
foreach (var (e, node) in nodes)
{
    var left = Val.Px(x);
    if (node.Ref.Left == left) continue;   // never mark a no-op write:
    node.Ref.Left = left;                  // the gate would never close
    nodes.SetChanged<Node>(e.Ref);
}
```

[Animations](animation.md#any-other-component) of a layout component mark it themselves.

Structural edits ticks cannot see are covered by observers the plugin
registers: `OnRemove<Node>`, `OnRemove<T>` for every other layout component,
and `OnInsert`/`OnRemove<Parent>` (add-child and reparent); each marks its
entity. Anything else
invisible to both — a font or text-measurer registered after the text nodes
exist, retained layout-engine state poked directly — calls
`UiLayoutContext.MarkLayoutDirty()`.

**Timing.** The gate's window is `(this system's previous run, this run]`, and
the change tick advances per system run (see docs/bevy.md, "The
change-detection window"). So a gameplay system that mutates a layout component
earlier in the same frame opens the gate on **that** frame — the UI never lags a
mutation — and it opens it **once**, so a one-shot marked write costs one layout-engine
pass, not two.

A pass that resizes an element still costs a second pass, for an unrelated
reason: `ComputedNode` is layout OUTPUT, `BuildDecl` reads the PARENT's
`ComputedNode` for `Right`/`Bottom` anchoring, so the writeback marks every
element whose size changed until the feedback settles. That shows up as
`SystemProfiler.LayoutDirtyMask` bit `UiLayoutChanged.ForceBit` on the follow-up
frame, with the component's own probe bit clear.

**Per-root cache.** A relayout re-walks (ECS lookups + declaration build) only
the roots that hold a dirty entity: one with a changed layout input, one an
observer marked (removal, reparent, despawn — `UiLayoutContext.DirtyEntities`),
or one whose size the writeback changed. A dirty entity also dirties the root it
was last emitted under, so a node that moved or died leaves that root's stream.
Every other root replays the declarations it recorded last time straight into
the engine. `MarkLayoutDirty()` and a surface / `UiScale` change re-walk every root.
`SystemProfiler.LayoutReplayed` counts the replayed roots.

A pass over flex boxes, absolute elements and texts allocates nothing once it is warm, however many of
them changed. A `Display.Block` or `Display.Grid` element in which something changed does, each time: with 20 children
about 20 KB a block and 70 KB a grid. So does a surface in each frame in which its size changes, about 55 KB. These are of a debug build.

What a tree was before does not show in its layout: it is that of a new one. `A_tree_that_changed_lays_out_as_a_new_one` holds this for
random trees of all kinds. Percents and texts that wrap cost no more than other nodes.

A skipped frame leaves the retained layout tree, `LastCommands` and every
`ComputedNode` untouched, so hit-testing and pointer events stay live;
`RenderSystem.Publish` and the `ComputedNode` writeback are themselves gated on
`UiLayoutContext.LayoutGeneration`, which only advances on a real relayout.
`SystemProfiler.LayoutSkipped` / `LayoutDirtyMask` (enable with
`TINYECS_PROFILE=1`) diagnose a gate stuck open.

## Anatomy of a UI element

A node is an entity with at least:
- `Node` — layout (display, size, flex, padding, …). The layout pass treats
  any `Node`-bearing entity without a `Parent` as a UI root, so a top-level
  node needs nothing extra; child nodes get attached with `commands.AddChild`.
- Optional: `BackgroundColor`, `BorderColor`, `BorderRadius`, `Outline`,
  `BoxShadow`, `Text`/`TextFont`/`TextColor`, `UiImage`, `ZIndex` /
  `GlobalZIndex`, `Interaction`, `FocusPolicy`, `Button`.

```csharp
app.AddSystem((Commands c) =>
{
    var root = c.Spawn()
        .Insert(new Node
        {
            Display = Display.Flex,
            FlexDirection = FlexDirection.Column,
            Width = Val.Px(400), Height = Val.Px(300),
            Padding = UiRect.All(12),
            Gap = Val.Px(8),
        })
        .Insert(new BackgroundColor(Color.Rgba(20, 20, 24, 255)));

    var label = c.Spawn()
        .Insert(new Node { Width = Val.Auto, Height = Val.Auto })
        .Insert(new Text("Hello"))
        .Insert(new TextFont { FontId = 0, Size = 18 })
        .Insert(new TextColor(Color.White));

    c.AddChild(root, label);
})
.InStage(Stage.Startup).SingleThreaded().Build();
```

## `Node`

Layout container modeled after Bevy's `Node`:

```csharp
public struct Node
{
    public Display Display;            // Flex | None
    public PositionType PositionType;  // Relative | Absolute
    public Overflow Overflow;          // Visible | Clip | Scroll
    public FlexDirection FlexDirection;
    public JustifyContent JustifyContent;
    public AlignItems AlignItems;

    public Val Width, Height;
    public Val MinWidth, MinHeight, MaxWidth, MaxHeight;
    public Val Left, Top, Right, Bottom;   // only respected on Absolute
    public UiRect Padding;
    public UiRect Border;
    public Val Gap;
    public float AspectRatio;
}
```

`Node.Default` carries sane defaults (`Display.Flex`, `Auto` sizes, etc).

### `Val`

```csharp
Val.Auto                // size to content
Val.Px(16)              // pixels
Val.Percent(50)         // % of the parent inside its padding, whatever else is in it
Val.Grow                // what the parent has left
Val.Vw(50)              // % of the surface's width; Vh of its height, VMin and VMax of its smaller and larger side
```

### Percents, shrinking and texts

As in CSS and Bevy, `Percent` is a part of the whole parent, not of what its siblings and gaps leave. For that there is `Grow`.
When a row or a column is too small for its children, those with a `FlexShrink` above 0 give way. `FlexShrink` is 0 unless you set it, but
for a node with a percent along the row or column it is 1 (in Bevy it is 1 for all):

| In a row of 400 px | They get |
|---|---|
| four of 25 %, `Gap` 10 | 92.5 px each: 430 px do not fit, all four shrink |
| 100 px and 100 % | 100 and 300 px |
| 100 px and 50 % | 100 and 200 px |
| 100 px, 50 % and `Grow` | 100, 200 and 100 px |

- Rows in percent of the height of a list that scrolls shrink into it too. With `FlexShrink = 0` they keep their height, and the list scrolls.
- The `Text` of a node wraps to what the other children of the node leave, but gets no narrower than its longest word. A word longer than the whole node breaks
  within it. Chinese and Japanese break behind each letter.
- A node of `Auto` width with a `Text` does not shrink by itself: beside a button in a row that is too short the text stays in one line and goes over the edge. Give the node `FlexShrink = 1`,
  `Width = Val.Grow` or a `MaxWidth`. A column has to stretch it (`AlignItems.Stretch`), or it needs a `MaxWidth` there too. In Bevy it wraps by itself in both.
- Percents of a parent as wide as its content: the parent is measured as if they were `Auto`, then they are parts of that. 100 % is as wide as the widest, as in a menu; two of 50 % may have to wrap.
- Roots that are not `Absolute` stand beside each other in a row, the surface: two of 100 % get half of it each.

### `UiRect`

```csharp
UiRect.Zero
UiRect.All(8)
UiRect.Symmetric(horizontal: 8, vertical: 4)
UiRect.Horizontal(8)
UiRect.Vertical(4)
```

### Absolute positioning

```csharp
new Node
{
    PositionType = PositionType.Absolute,
    Right  = Val.Px(10),
    Bottom = Val.Px(15),
    Width  = Val.Px(40),
    Height = Val.Px(20),
}
```

`Left` / `Top` / `Right` / `Bottom` are only honored when
`PositionType == Absolute`. `Right` / `Bottom` anchoring needs the parent's
`ComputedNode`, so they take effect from the second frame onward.

## Visual components

| Type            | Purpose                                                     |
|-----------------|-------------------------------------------------------------|
| `BackgroundColor` | Solid fill behind the node.                               |
| `BorderColor`     | Border stroke color (width comes from `Node.Border`).     |
| `BorderRadius`    | Per-corner radius. Use `BorderRadius.All(r)` for uniform. |
| `Outline`         | A line around the node, `Offset` px outside of the border. Takes no room, follows `BorderRadius`, and the node's own clip does not cut it. `Width` 0 shows nothing. |
| `UiGradient`      | Gradients over the background, the first on top: linear, `Radial` or `Conic`. `ColorSpace` says what the colours between the stops are mixed in: `Srgba`, as in CSS, unless set, or `Oklaba`, `Oklcha`, `LinearRgba`, `Hsla`, `Hsva`. Those with a hue have a `Long` one that goes the other way round. |
| `BorderGradient`  | Gradients in the border, over the `BorderColor` or without one. The width comes from `Node.Border`. |
| `BoxShadow`       | Drop shadow (offset / blur / spread). `More` has further ones, each behind those before it. |
| `BackdropBlur`    | Blurs what is painted behind the node, inside its box.    |
| `UiImage`         | Image fill (texture id + tint).                           |
| `Text` / `TextFont` / `TextColor` | Text content + font id/size + color.      |
| `TextShadow`      | The text once more under itself, moved and in one colour (`TextShadow.Default` is Bevy's). |
| `Underline`, `Strikethrough` | Tags: a line under or through the `Text`, where its font has it, in the `TextColor` or in the colour of an `UnderlineColor` or a `StrikethroughColor`. It is in the shadow, too. |
| `TextBackgroundColor` | A colour behind each line of the `Text`, as wide as that line. |
| `ViewportNode`, `MaterialNode<T>` | What a camera shows, or a shader of your own: [render.md](render.md#the-ui). |

`TextWrap` says where text breaks: `Words` (the default), `Newlines` (at newlines only, CSS `pre`: a
line too long for its box sticks out of it) or `None`.

### `ZIndex` and `GlobalZIndex`

- `ZIndex { Value }` — local layer. Higher wins over siblings.
- `GlobalZIndex { Value }` — overrides `ZIndex` and is treated as global.

**Caveat:** the layout engine only z-sorts floating elements, so z-index is currently
respected on `PositionType.Absolute` nodes. Non-absolute siblings stack in
tree declaration order.

### `UiTransform`

Moves, turns and scales a node with its children, after the layout: the node keeps its room, and nothing around it moves.

```csharp
commands.Entity(card).Insert(new UiTransform { Rotation = 0.1f, Scale = new(1.2f) });   // radians, clockwise
commands.Entity(panel).Insert(UiTransform.FromXY(Val.Percent(-100), Val.Px(0)));        // out to the left

app.AddSystem((Query<Data<UiTransform>, With<Spins>> spinners, Res<Time> time) =>
{
    foreach (var (entity, transform) in spinners)
    {
        transform.Ref.Rotation += time.Value.Delta;
        spinners.SetChanged<UiTransform>(entity.Ref);
    }
})
.InStage(Stage.Update).Build();
```

As in Bevy it scales, then turns, both around the middle of the node, and then moves by `Translation`, whose percent are of the node's own
size. `new UiTransform()` changes nothing; `default(UiTransform)` has scale 0, and shows nothing.

- **Painting, clips and the pointer** all go by it: a turned scroll box cuts what is in it along its turned edges, and clicks, the wheel,
  sliders, scrollbars, text fields and fingers work where the node is shown. A `Popover` goes to where its anchor is shown, and a screen reader hears of the upright box around it.
- `UiRenderPlugin` keeps what is only moved on whole pixels. What is turned or scaled has smooth edges, and letters that are made in their
  own size: scaled up a lot they are soft, as in Bevy. Use the size of the font, or `UiScale`, for large text.
- **For your own code**: `ComputedNode` and `UiLayoutContext.TryGetElementBoundingBox` give the box of the layout. `ComputedNode.Transform` is
  what moves it, null without any; `ComputedNode.Contains` and `UiLayoutContext.ToElement` take a point of the surface.
  `UiLayoutContext.TryGetElementBounds` gives the upright box around what is shown.
- Another renderer finds the same in `RenderCommand.Transform`, also of a `ScissorStart`.
- A `UiMaterial` is cut by a turned box around it only when its shader asks `ui_shape`. An `IUiPainter` gets the upright box around its node
  and does not turn. Popovers and dragged windows go by the layout.

### `Visibility`

```csharp
commands.Entity(panel).Insert(Visibility.Hidden);
```

The same component as in the world. A hidden node keeps its room, but nothing of it is painted, and no pointer, no Tab and no screen reader finds it. Nor what is in it, but for a node that
is `Visible` itself. Write it in place: no `SetChanged` is needed. `Display.None` takes the room away as well.
The `ComputedNode` of a hidden node has its box, and `int.MinValue` as its `PaintOrder`. One of which nothing can be seen,
as it is scrolled away, off the surface or outside a clip, has its box too (from the first time that it was seen), and `int.MinValue + 1`: no pointer finds it, but Tab and
screen readers do.

### `GhostNode`

An entity in the tree that the layout passes over: the nodes below it are laid out as if they were children of the node above it. It keeps together what comes and goes, without a box:

```csharp
var results = commands.Spawn().Insert(new GhostNode());   // no Node
commands.AddChild(list, results.Id);                      // its children are rows of the list
```

A `Visibility` on it counts for all of them. Under a ghost without a parent they are roots, on the surface of its `UiTargetCamera`.
In Bevy it is behind a feature that is off by default.

### `OverflowClipMargin`

A field of `Node`: where a node with an `Overflow` cuts what is in it.

```csharp
new Node { Overflow = Overflow.Clip, OverflowClipMargin = OverflowClipMargin.ContentBox.WithMargin(4) }
```

It is counted from the inside of the border (`PaddingBox`, the default), from the inside of the padding (`ContentBox`), or from the edge of the node (`BorderBox`). A border that is paint only,
as it is without `BorderInLayout`, takes no room: then the default is the edge of the node. What shows in the margin is under the pointer, too.

### `UiTargetCamera`

A root node with it is laid out in the size of what that camera shows, and painted there; its children go with it. So a UI is in a second window, in one half of a
split screen, or in an image. It needs `UiRenderPlugin`.

```csharp
var right = commands.Spawn().Insert(new Camera2d())
    .Insert(new Camera { Order = 1, Target = new() { Window = secondWindow } }).Id;
commands.Spawn()
    .Insert(new Node { Width = Val.Percent(100), Height = Val.Px(30) })   // as wide as the second window
    .Insert(new UiTargetCamera(right));
```

- **Without one** a root is painted over all of `UiRenderPlugin.Target`, whichever cameras draw there. Bevy takes a default camera and its viewport.
- **Places** are from the top left of what the camera shows: `ComputedNode.Position` with `ComputedNode.Camera`, and `RenderCommand.Camera` for a renderer of your own.
  `Vw` and `Vh` are parts of it. `UiScale` and `UiZoom` are for all. The media queries of a page go by the size of the main surface.
- **The mouse and the fingers** are on the UI of the window that they are in. Where two of them lie over each other, the camera of the higher `Order` with something at
  that place has the pointer, then the UI without a camera; until a button that went down there is up it stays. There is one hovered element, and one focus. The arrows
  move the focus only inside of one surface, Tab through all.
- **The UI of a camera that draws to an image** is under no pointer, but for the events of picking in a [`ViewportNode`](render.md#a-camera-in-a-node).
- All UI of a window is painted after its last camera, and that with a camera after that without one. In Bevy a camera of a higher order covers it. That of an image is painted after the last camera that draws to it.
- While the camera is not active, or gone, or its window has no size, the nodes are not there.
- **A host of its own** fills `UiSurface.Cameras` before the layout, and sets `UiLayoutContext.PointerCamera` and `MouseOrigin` with the pointer.

## Bundles

Convenience aggregates that insert a common set of components:

| Bundle         | Inserts                                                |
|----------------|--------------------------------------------------------|
| `NodeBundle`   | `Node`, `BackgroundColor` (if non-transparent).        |
| `TextBundle`   | `Node`, `Text`, `TextFont`, `TextColor`.               |
| `ButtonBundle` | `Node`, `Button`, `Interaction`, `FocusPolicy`, `BackgroundColor`. |
| `UiControl`    | `Interaction`, `UiNoWindowDrag`, `UiContainsByBounds`.  |
| `ImageBundle`  | `Node`, `UiImage`.                                     |

```csharp
app.AddSystem((Commands commands) =>
{
    commands.SpawnBundle(new ButtonBundle
    {
        Node = new Node { Width = Val.Px(120), Height = Val.Px(36) },
        Background = new BackgroundColor(Color.Rgba(50, 60, 80, 255)),
        Focus = FocusPolicy.BlockAll,
    });
})
.InStage(Stage.Startup).Build();
```

## Interaction

Add `Interaction` to a node to opt into hit-testing. The post-layout pass
sets it each frame:

```csharp
public enum Interaction : byte { None, Hovered, Pressed }
```

`FocusPolicy { Block }` controls whether the node consumes the pointer
(`true` — default) or lets it fall through. `Button` gets its behaviour
(`Activate`) from `ButtonPlugin` (see Widgets).

Sparse state markers, inserted / removed through `Commands` only on
transitions (filter on `With<Hovered>` / `Added<Pressed>` instead of polling):

| Marker                | Meaning                                                   |
|-----------------------|-----------------------------------------------------------|
| `Hovered`             | The `Interaction` entity under the pointer.               |
| `Pressed`             | A left press began here and the button is still held.     |
| `InteractionDisabled` | Still paints and blocks the pick, but gets no Interaction state, markers or pointer triggers. |
| `Checked`             | On state of a checkbox / radio button (the marker IS the state). |
| `Selected`            | The chosen list item / tab (the marker IS the state).     |
| `Focused`             | On the entity holding `InputFocus` (kept by `UiFocusPlugin`). |

`UiHoverTint { Normal, Hover }` + `UiHoverTintPlugin` swap a node's
`BackgroundColor` from its `Interaction` (a `Focused` node shows `Hover` too).

`UiGestureGate` arbitrates drags: the first gesture system to see a press
`TryClaim`s it (`UiGestureMode.Move / Resize / Window`), the others skip
latching until the owner `Release`s it on button-up. `UiWindowPlugin`'s drag
claims `Window`.

## Pointer events

Fired as entity-targeted triggers via `commands.Entity(id).EmitTrigger` during
`PostLayoutSet`. Observe globally or per-entity:

| Trigger          | When                                                      |
|------------------|-----------------------------------------------------------|
| `UiOver`         | Pointer entered this entity (transition from non-hover).  |
| `UiOut`          | Pointer left this entity.                                 |
| `UiPointerDown`  | Pointer pressed over this entity (press edge).            |
| `UiPointerUp`    | Pointer released — fires on the **press origin** entity.  |
| `UiClick`        | Press + release happened on the **same** entity.          |
| `UiDoubleClick`  | Second `UiClick` on same entity within `DoubleClickWindow`.|
| `UiMove`         | Pointer moved while over this entity. Carries `Delta`.    |
| `UiScroll`       | Wheel input dispatched to entity under pointer (`Delta`). |

`UiMove` skips the frame an entity first becomes hovered (that's a `UiOver`)
and only fires when the cursor actually moved. `UiScroll` reads the host-fed
`UiLayoutContext.ScrollDelta` (same input that drives scroll containers) and
dispatches it to the hovered entity; `Delta` follows Bevy's convention
(positive Y = scrolled up).

**All of these are emitted with `propagate: true`** — after the hit
entity's observers run, the trigger bubbles up the parent chain, to the
observers tied to each parent. To react to a child button's click in a container,
observe on the container: `EntityId` is still the entity that was hit. An
observer can stop the bubble by calling `trigger.Propagate(false)`.

```csharp
app.AddSystem((Commands commands) =>
{
    var modal = commands.Spawn()
        .Insert(Node.Default)
        .Observe<On<UiClick>>(trigger =>
        {
            Console.WriteLine($"#{trigger.EntityId} was clicked in the modal");
            trigger.Propagate(false);   // what the modal is in does not hear of it
        });
    commands.AddChild(modal, commands.SpawnBundle(new ButtonBundle { /* ... */ }));
})
.InStage(Stage.Startup).Build();
```

A global observer (`app.AddObserver<On<UiClick>>`) does not take part in the
bubble: it runs once, before it, with the entity that was hit. See
[Trigger propagation](bevy.md#trigger-propagation).

```csharp
app.AddSystem((Commands commands) =>
{
    commands.SpawnBundle(new ButtonBundle { /* ... */ })
        .Observe<On<UiClick>>(t => Console.WriteLine("clicked"))
        .Observe<On<UiOver>>(t  => Console.WriteLine("hover in"))
        .Observe<On<UiOut>>(t   => Console.WriteLine("hover out"));
})
.InStage(Stage.Startup).Build();
```

`RelativeCursorPosition { Normalized, InBounds }` is written to the hovered
entity each frame — useful for hover gradients, drag handles, etc.

## Hit-testing

There is ONE hit-test, `UiPick` (`Picking.cs`), shared by the Interaction /
pointer-event pipeline and by any host gesture (window drag, close, widget
lookups). `UiPick.Topmost` returns the topmost **pick surface** under the
point, ranked by `ComputedNode.PaintOrder` (render-command index: z, then tree
order). A pick surface is an element that paints — `UiCustom` (even with null
`Data`), `BackgroundColor` or `Text` — or is tagged `UiContainsByBounds`. Bare
layout nodes and image/border-only elements are NOT surfaces (tag them
`UiContainsByBounds` to make their box hit). A node whose background turns transparent, with nothing else painted,
is not hit any more: tag it `UiPickable`. Buttons, checkboxes, radio buttons, sliders, list items, tabs, menu
items and their buttons, `TextInput` and what has a `UiHoverTint` have that tag by themselves. The pick also drops elements under a
`Display.None` ancestor and clips by the boxes of `Overflow.Scroll/Clip` ancestors, not by their round corners; an
`Absolute` float escapes ancestor clips unless it carries `ClipToParent`,
matching what the renderer draws. What a `BorderRadius` cuts off a node is not hit.

A painted element blocks whatever is behind it whether or not it is
interactive. The `Interaction` target is the nearest `Interaction`
ancestor-or-self of the topmost hit (a label inside a button clicks the
button). `UiPick.MovableRoot` / `AncestorWith<T>` walk a hit to its window or
widget.

`UiGesturePick` is a composite system param bundling the queries plus
`UiPickCache` (`Topmost`, `TopmostMovable`, `TopmostWith(query)`, `Hits`,
`IsTopmostWindow`); answers for the cached pointer position are free.

With a `PickingPlugin` the same hit-test decides what of the world is under the UI, and nodes also get the
`Pointer...` events that meshes and sprites get: see [Picking](render.md#picking).

Pixel-perfect picking — set the hook on `UiLayoutContext`:
```csharp
app.GetResource<UiLayoutContext>().PixelHitTest =
    (ulong entity, object? customData, Vector2 pos, in ComputedNode box) =>
        box.Contains(pos) && MySpriteIsOpaqueAt(customData, pos, box);
```
It is called for every surface that is not `UiContainsByBounds`, with a position in the space of the box and the
element's `UiCustom.Data`, and owns the whole test (bounds included, so it may
widen the box). `false` lets the pick fall through to what is behind.

## Scrolling

Set `Node.Overflow = Overflow.Scroll` to make a container scrollable. The
layout pass writes `ScrollPosition { OffsetX, OffsetY }` on the entity each
frame. Mutate it to scroll programmatically, or call
`UiLayoutContext.SetScrollPosition(entityId, offset)`.

Feed input scroll per frame via `UiLayoutContext`:
```csharp
var ctx = app.GetResource<UiLayoutContext>();
ctx.ScrollDelta = new Vector2(0, wheelDelta);
```

`ScrollContainerData` for a given entity:
```csharp
var data = ctx.GetScrollContainerData(elementId);
```

## Pointer + surface resources

```csharp
var p = app.GetResource<UiPointer>();
p.Position = mousePos;
p.Down     = leftButtonHeld;
// `WasDown` is maintained internally — don't touch.
// Only when the layout has other units than MouseInput, here a zoomed one: layout units per unit of the mouse.
app.GetResource<UiLayoutContext>().MouseToLayout = new Vector2(1 / zoom);

var s = app.GetResource<UiSurface>();
s.LogicalSize  = new Vector2(1280, 720);   // what your code positions in
s.PhysicalSize = new Vector2(2560, 1440);  // backing framebuffer (for HiDPI)
```

### Fingers

With `UiRenderPlugin` and the fingers of a touch screen in `Touches` (with SDL
`SdlWindowPlugin { Touch = true }`, see [render.md](render.md#touch)) the UI works with a finger as
with the left button of a mouse: it taps, moves windows and sliders, drags scrollbars, puts the caret
into a text and selects in it. Elements get the same events. What is different:

- **Dragging scrolls.** A finger that moves more than 8 px in a box that has something to scroll that
  way scrolls it, with what is in it under the finger. The press is given up: there is no
  `UiClick`. So a text field gets the focus by the tap, not already by the press. A slider and the text that is being edited keep the drag, and so does a gesture that
  holds the `UiGestureGate`: claim it at the press if you drag something of your own in a scroll box.
  A window whose list is dragged stays where it is. It does not go on by itself after the finger is lifted.
- **One finger at a time.** The first one that is put down on an element is the pointer until it is
  lifted, and others do nothing. One that is put down where no element is only closes popups and ends the
  editing of a text: with a thumb on the world, the other hand can use the buttons. For all fingers at once
  there are the `PointerPress`, `PointerDrag` ... of [picking](render.md#picking).
- **Nothing hovers** once the finger is lifted: an element gets its `UiOut`, until the mouse is used again.
- The game sees no mouse. A game that reads `Touches` skips each finger that went down on an element:
  `Res<UiFinger>` says it with `IsOnUi(touch.Id)`, for all fingers, and still in the frame in which one is lifted.

A gesture of your own that reads the raw mouse takes the system parameter `UiMouse` instead of
`Res<MouseInput>`: its `Value` is the mouse, or what the finger does as one. A host without
`UiRenderPlugin` adds `UiFingerPlugin`, and says which `Window` is that of the UI. Bevy has no scrolling
by a finger.

## `UiScale`

Global multiplier applied to every pixel-typed `Val` before layout, plus to
padding, border widths, gaps, corner radii, shadow offsets, text font size,
and the logical surface size handed to the layout engine. `Val.Percent` and `Val.Auto`
are unaffected. Defaults to `1`.

```csharp
app.GetResource<UiScale>().Value = 2f;   // crisp HiDPI at 200%
```

Because the resource scales the **layout output** (everything the layout engine computes
ends up in scaled pixels), your pointer feed must live in the same space —
multiply incoming mouse coordinates by the scale before writing to
`UiPointer.Position`, or, equivalently, feed your renderer in scaled pixels
and let the OS layer hand you scaled pointer coords already.

The gestures on the raw mouse (scrollbars, wheel routing, window drag, resize and
close, text selection) read `MouseInput.Position`, which must be in that space
too. A host whose game needs the mouse in another one (window pixels, for a
camera) leaves it there and sets `UiLayoutContext.MouseToLayout`, the factor from
one to the other, when it feeds the pointer; it is `(1, 1)` by default:

```csharp
ctx.MouseToLayout = new Vector2(uiScale.Value);
pointer.Position  = mouse.Position * ctx.MouseToLayout;
ctx.IsMouseOutside = !mouse.IsInside;   // nothing is under the mouse then, and hover ends
```

A host with several windows also sets `InputFocus.IsKeyboardElsewhere` while another of them than the UI's has the keyboard: the UI then gets no keys and no characters, and the focused
entity stays focused. A press in another window blurs a text field, as one on the bare canvas does.

`UiRenderPlugin` does this, for `UiScale` and `UiZoom`. A host that feeds the mouse itself does it
in `InputPlugin.FeedStage`; if it feeds in `Stage.First`, set `UiScale` before that, not after it.

What a component declares is in px before the scale: `Node` values, a resize grip,
a scrollbar's width, a wheel step. The gestures convert. What the layout reports is
in its own space: `ComputedNode`, `ScrollPosition`, `UiPointer` and the positions
of pointer events. Divide those by `UiScale` before you write them to a `Node`,
for example to open a menu at the mouse.

## Entity lifecycle

Nodes can be despawned at any time — including while they are hovered or
pressed — without crashing the UI pipeline:

- `ElementToEntity` and `ScrollElementToEntity` are rebuilt every `LayoutSet`,
  so stale entries can't linger.
- `LastSyncedScroll` is purged of dead entity ids at the end of the same
  stage, so id recycling can't resurrect a stale offset.
- A click only fires when press and release resolve to the same
  `Interaction` entity, so a click on an entity that vanished mid-press
  silently produces no `UiClick`.

## Rendering

`RenderSet` publishes a flat list of `RenderCommand`s to
`UiRenderCommands`. Consume from your renderer:

```csharp
app.AddSystem((Res<UiRenderCommands> cmds, Res<UiTextureRegistry> tex,
               Res<UiFontRegistry> fonts) =>
{
    foreach (var cmd in cmds.Value.Span)
    {
        switch (cmd.CommandType)
        {
            case RenderCommandType.Rectangle:    /* draw rect    */ break;
            case RenderCommandType.Border:       /* draw border  */ break;
            case RenderCommandType.Text:         /* draw text    */ break;
            case RenderCommandType.Image:        /* draw image   */ break;
            case RenderCommandType.ScissorStart: /* push clip    */ break;
            case RenderCommandType.ScissorEnd:   /* pop clip     */ break;
        }
    }
})
.InStage(Stage.Last).SingleThreaded().Build();
```

Register textures / fonts:
```csharp
var texId  = app.GetResource<UiTextureRegistry>().Register(myTexture);
app.GetResource<UiFontRegistry>().Register(fontId: 1, myFont);
```

### Painted by `UiRenderPlugin`

`TinyEcs.Bevy.UI.Render` is such a renderer, on the device of `TinyEcs.Bevy.Render`: see [render.md](render.md#the-ui). It has
two things for images.

`UiImage.ImageData` is a `Handle<Image>`, or a `UiImageDraw` to say how the image lies in the
element. Other objects are skipped.

| `UiImageDraw` | |
|---|---|
| `Image` | The `Handle<Image>`. |
| `Fit` | An `ImageFit`: size (`Contain`, `Cover` or lengths), position, rotation, slices. Stretched unless set. |
| `Repeat`, `OneRow`, `OneColumn` | Tiles the element with the image, or a single row or column of it. |
| `Opacity` | Multiplies the image's alpha; 1 unless set. |

A renderer of your own gets the rectangle of the image in its box from `ImageFit.Placed`, what sticks
out included.

Images of markup pages are loaded from files, relative to the page, by the hooks the plugin sets when
`MarkupHooks.Image` and `ClearImage` are null. A hook of your own that reads files too gets
the path from `MarkupDocuments.ImageFile(request)`, which resolves the page's folder, the theme
and `theme:/` addresses. It does not keep the path inside a folder: check it for pages you do not trust.
The files are decoded in the call, so a large one makes a frame late.

## `ComputedNode`

Written to every visible node after `LayoutSet`:

```csharp
public struct ComputedNode
{
    public Vector2 Size;
    public Vector2 Position;
    public uint    ElementId;
    public int     PaintOrder;
    public Matrix3x2? Transform;   // of a UiTransform, else null
    public ulong   Camera;         // of a UiTargetCamera, else 0
}
```

Useful for follow-up layout decisions, drag-and-drop math, animation, etc.

## Widgets (`TinyEcs.Bevy.UI.Widgets`)

Headless widgets in the spirit of Bevy's `bevy_ui_widgets`: behaviour on marker
components plus semantic events; the look (colours, sprites, fonts) is the
host's. `UiWidgetsPlugin` adds them all (each plugin can also be added alone);
they pull in `UiFocusPlugin`.

**Events.**
- `Activate { Entity }` — bubbling: the widget was activated (click release over
  it or a descendant, or Enter / Space while it holds focus).
- `ValueChange<T> { Source, Value, IsFinal }` — bubbling, emitted on `Source`:
  the user asked for `Value`. `IsFinal` is false for the intermediate values of
  a gesture (a slider drag) and true for the one it settles on.

**Controlled by default.** A widget only REPORTS a change; the app writes the
state back (the marker / component, or a command event). Tag the widget
`SelfUpdate` to let it apply its own `ValueChange` (Bevy's
`checkbox_self_update` & co). State lives in markers: `Checked` (checkbox, radio
button), `Selected` (list item, tab).

| Widget | Components | Emits | Keys (when it or a descendant is focused) | Commands |
|---|---|---|---|---|
| `ButtonPlugin` | `Button` | `Activate` | Enter, Space | — |
| `CheckboxPlugin` | `Checkbox`, `Checked`, `CheckboxLabel { Target }` (clickable caption) | `ValueChange<bool>` | Enter, Space | `SetChecked(bool)`, `ToggleChecked` |
| `RadioPlugin` | `RadioGroup` (ancestor), `RadioButton`, `Checked` | `ValueChange<ulong>` (the button) on the group | arrows, Home/End on the group; Enter/Space on a button | `SetChecked` |
| `SliderPlugin` | `Slider { ThumbLength, Orientation, TrackClick }`, `SliderValue`, `SliderRange { Start, End }`, `SliderStep`, child `SliderThumb` | `ValueChange<float>` (IsFinal on release) | arrows ±step, Home/End | `SetSliderValue { Value, Mode = Absolute/Relative/Steps }` |
| `ListBoxPlugin` | `ListBox`, `ListItem`, `Selected` | `ValueChange<ulong>` (the item) on the list | Up/Down, Home/End, PageUp/PageDown | `SetSelected` |
| `TabsPlugin` | `TabList`, `Tab`, `Selected` | `ValueChange<ulong>` (the tab) on the list | arrows (wrap), Home/End | `SetSelected` |
| `PopoverPlugin` | `Popover { Anchor, Side, Align, Gap, NoFlip, Within }` | — | — | — |
| `MenuPlugin` | `MenuButton`, `MenuPopup { Owner }`, `MenuItem`, `MenuKeepOpen` | `MenuOpen` on the button; `Activate` per item | Down/Enter/Space opens; Up/Down/Home/End walk items; Escape closes | `MenuClose` |

`InteractionDisabled` widgets (or a disabled group / list) ignore input. A click
resolves to the NEAREST widget up the tree from the hit, so captions and icons
inside a widget need no handlers of their own.

**Slider.** The thumb is positioned (Absolute, in PostUpdate) from
`SliderValue` within `SliderRange`; it gets `ClipToParent`, so a slider inside a
scroll box clips with its row. `TrackClick.Snap` (default) centres the thumb
under the press and drags from there; `Drag` drags from the current value;
`Step` moves one step towards the press. Missing `SliderValue` / `SliderRange`
are inserted as 0 and 0..1.

**Popover.** Placed in `PreLayoutSet` from last frame's boxes: on `Side` of
the anchor, `Gap` away, aligned `Start / Center / End`; flipped to the opposite
side when that overflows less, then clamped inside the surface (or `Within`'s
box). A fresh popover lands from its declared `Px` size and settles once it has
its own box. Absolute offsets are made relative to its parent's box.

**Menu.** `MenuButton` (a `Button`) toggles: it closes its open `MenuPopup` or
emits `MenuOpen`, which the app answers by spawning the popup (`MenuPopup
{ Owner = button }`, usually with a `Popover { Anchor = button }`). A
`MenuPopup` is a `UiPopup` — an outside press or any right press despawns it;
a press on its owner / popover anchor is left to the button's toggle. Each
`MenuItem` (a `Button`) emits `Activate`, then closes the popup — after every
`Activate` observer ran — unless the item or popup carries `MenuKeepOpen`.
Focus: a menu opened from a FOCUSED button takes focus (arrows, Escape) and
hands it back to the owner when it closes; one opened by the mouse leaves focus
alone, so a host that shares the keyboard (arrows = walk) keeps it.

**ListBox.** When an item gains `Selected`, the nearest `Overflow.Scroll`
ancestor scrolls just enough to show it (from the layout engine's boxes, which exist for
culled elements too).

```csharp
// Controlled checkbox: the app owns the state.
commands.Spawn().Insert(node).Insert(new Interaction()).Insert(new Checkbox())
    .Observe((On<ValueChange<bool>> t, Commands c) =>
    {
        settings.Music = t.Event.Value;
        c.Entity(t.Event.Source).EmitTrigger(new SetChecked(t.Event.Value));
    });

// Dropdown: a MenuButton + a MenuPopup anchored under it.
button.Insert(new MenuButton()).Observe((On<MenuOpen> t, Commands c) =>
{
    var menu = c.Spawn()
        .Insert(new Node { PositionType = PositionType.Absolute, Width = Val.Px(150), Height = Val.Px(90) })
        .Insert(new MenuPopup { Owner = t.EntityId })
        .Insert(new Popover { Anchor = t.EntityId, Side = PopoverSide.Bottom });
    foreach (var choice in choices)
        menu.AddChild(c.Spawn().Insert(rowNode).Insert(new Interaction()).Insert(new MenuItem())
            .Observe((On<Activate> _) => Pick(choice)).Id);
});
```

### Pick and control helpers

- `UiPickable` — a node that paints nothing but must be a pick surface at its
  own paint position (an invisible hit / drag area): the plugin inserts an empty
  `UiCustom` (renderers skip null-data custom commands; a host `PixelHitTest`
  sees null data and should answer by bounds). Controls and what has a `UiHoverTint` get it by themselves.
- `UiControl` bundle — the usual in-window control: `Interaction`,
  `UiNoWindowDrag` and `UiContainsByBounds`.
- `UiHoverTint` also shows `Hover` on a `Focused` entity (keyboard navigation).

### `UiScrollbarPlugin`

A vertical bar for any `Overflow.Scroll` + `ScrollPosition` container: tag it
`UiScrollbar { Width, Style }`. The bar is an OVERLAY, not entities — geometry
derived post-layout from the layout engine's scroll data into `ScrollbarOverlays`
(`ByElementId` for the renderer, `Bars` for the gesture). The container reserves
the lane as right padding so flow children never run under it.

- Gesture (PreUpdate, raw `MouseInput` times `UiLayoutContext.MouseToLayout`):
  thumb drag, track click pages one viewport, skinned arrows step
  `ScrollbarGeometry.ArrowStep`. A press claims the
  `UiGestureGate` (so the window under it doesn't drag) and holds
  `UiPointer.Down` low for the whole gesture (so no row under the lane clicks).
  A window stacked over the lane takes the press.
- `UiScrollbarLane { Gap, ExtendTop, ExtendBottom, ThumbArt }` puts the lane
  OUTSIDE the container (no padding reserved); `ThumbArt != 0` is a thumb-only
  flag.
- Painting is the host's: on each `ScissorEnd` command, look up
  `ScrollbarOverlays.ByElementId[cmd.Id]` and draw track/thumb (and arrows for
  `UiScrollbarStyle.Skinned`). The skinned style's arrow / thumb heights come
  from `UiScrollbarSkin` hooks the host sets; unset = flat geometry.

See `samples/TinyEcsGame` (`UiDemoPlugin` + `RaylibUiPlugin.DrawScrollbar`).

### `UiWheelRoutingPlugin`

Stage.First: the wheel over a scroll container scrolls the topmost one (by
window z, then the smaller box) through its `ScrollPosition`, and is consumed
(`MouseInput.ConsumeWheel`, the layout engine's `ScrollDelta` zeroed) whenever the cursor is
over painted UI, so world consumers reading `WheelConsumed` stay put. A painted
node that is really the world (a full-screen viewport) is tagged
`UiWheelPassThrough`. A host gesture that needs the notch first orders itself
`.Before(UiWheelRoutingPlugin.Label)`; a host capturing the wheel consumes it
before the router runs.

## Keyboard focus (`UiFocusPlugin`)

bevy_input_focus-style. One resource, `InputFocus { Entity }` (`Get` / `Set` /
`Clear`; 0 = none), names the entity that receives the keyboard. Anything may
write it; the plugin reacts:

| Piece | Behaviour |
|---|---|
| `Focusable` | a left press on the entity focuses it |
| `AutoFocus` | takes focus as soon as it is inserted (an `OnAdd` observer), then removed |
| `FocusGained` / `FocusLost` | entity triggers, fired in PostUpdate when `InputFocus` changes hands; the `Focused` marker moves with them |
| `FocusedKey { Key, Shift, Ctrl, Alt }` | bubbling trigger per key press edge, on the focused entity |
| `FocusedChar { Value }` | bubbling trigger per composed `CharInput` |
| `TabIndex(n)` + `TabGroup { Order, Modal }` | Tab / Shift+Tab walk the visible `TabIndex >= 0` entities: groups by `Order`, then index; a `Modal` group traps Tab inside it. Ungrouped stops share an implicit group 0 |
| `UiFocusPassthrough` | focused, but nothing is consumed for it (a chat line that shares keys with the game) |

**Key capture.** The dispatcher runs in `Stage.First`
(`UiFocusPlugin.DispatchLabel`): order the host's input feed before it and the
game's key readers (hotkeys, movement) after it. When the focused entity edits
text (`EditableText`), it consumes on `KeyboardInput` the keys that type or move
the caret — printable keys, Space, Backspace/Delete, Left/Right/Home/End, plus
Enter/Tab/Up/Down/PageUp/PageDown for a multiline field — so filtered reads
(`IsPressed*`) elsewhere never see them. Enter / Tab / Escape / function keys
stay visible to the host in a single-line field (submit, next field, close).
The editor reads the `*Raw` edges.

**Widget keys.** `UiKeyCapture { Keys }` (`UiKeys` flags: `Activate` = Enter /
Space, `Vertical`, `Horizontal`, `HomeEnd`, `Paging`, `Escape`) names the keys a
widget handles itself. The dispatcher unions the capture of the focused entity
and its ancestors (a `FocusedKey` bubbles, so a menu item's Up/Down is its
menu's) and consumes those keys in the same Stage.First pass — so a focused
button's Enter or a list's arrows never also reach a hotkey or movement reader
ordered after `DispatchLabel`. The widget plugins insert it on their roles
(`Button`: Activate, `ListBox`: Vertical + HomeEnd + Paging, …) unless one is
already there. The `FocusedKey` handlers themselves are observers (they run at
the end of the stage); the consume is what keeps later readers off the key.

`KeyboardInput` carries the consume model: `Consume(key)` / `IsConsumed`, the
filtered `IsPressed` / `IsPressedOnce` / `IsReleased`, the unfiltered
`IsPressedRaw` / `IsPressedOnceRaw` / `IsReleasedRaw`, and `ConsumeText()` /
`TextConsumed` — a handler that claimed this frame's key (a hotkey bound to a
letter) drops the frame's typed text. All marks clear in `Update`. A host whose
own input adapter owns a `KeyboardInput` registers THAT instance before adding
the plugin (`InputPlugin` never overwrites one), so consumes are shared both ways.

`InputFocusVisible { Value }`, a resource, says whether to draw a frame around the focused
element: true once Tab or a direction moved the focus, false again when an element is pressed.
The library draws none.

### Arrows and gamepads (`DirectionalNavigationPlugin`)

Moves the focus to what lies in a direction, with the arrow keys, the d-pad and the left stick.
No other plugin adds it: a game that uses arrows and the pad for itself does not want it all the
time.

```csharp
app.AddPlugin(new UiFocusPlugin());
app.AddPlugin(new DirectionalNavigationPlugin());

commands.Spawn().InsertBundle(new UiNodeBundle(node)).InsertBundle(new UiControl())
    .Insert(new Button()).Insert(new TabIndex(0)).Insert(new AutoFocus());   // the first of the menu
```

- It goes to every element with a `TabIndex` of 0 or more, or with `AutoDirectionalNavigation`,
  which Bevy asks of all. Not to hidden and disabled ones, nor out of an open `UiModal` or a modal
  `TabGroup`. What it finds is scrolled into view.
- **While nothing has the focus nothing moves**, and the game gets the keys. While an element has
  it, the arrows are consumed, unless it has `UiFocusPassthrough`; then this plugin does nothing.
- Held down it goes on after 400 ms, every 100 ms, also while the game is paused.
- A widget keeps the arrows it uses (`UiKeyCapture`): of a list, a slider, tabs. Tab leaves it. As a
  pad has no Tab, it moves a slider along its axis, a list or a menu up and down, and a `RadioGroup` or
  `TabList` that has the focus itself along its `FlexDirection`, and leaves them in the other directions.
- A focus that nobody sees is none: while the element is hidden or behind an open `UiModal`, this
  plugin does nothing, and the game gets the arrows. What a widget does with its own keys stays as it is without the plugin.
- The south button (A) sends a `UiClick`. The east one (B) closes an open menu that has the focus.
  Otherwise "back" is up to the game, which reads `Gamepad` as always; the pad has no "consume", so a
  game that also jumps with A asks `InputFocus` first.

The nearest element is found as in Bevy, by the gap between the two and how straight it lies.
`AutoNavigationConfig` has Bevy's three settings (`MinAlignmentFactor`, `MaxSearchDistance`,
`PreferAligned`). Where that is not what you want, say the way yourself; it goes first, unless what it
leads to is gone, hidden or disabled:

```csharp
map.Value.AddLoopingEdges([play, options, quit], CompassOctant.South);   // ResMut<DirectionalNavigationMap>
map.Value.BlockEdge(quit, CompassOctant.East);
```

To move it with other keys, take the system parameter `AutoDirectionalNavigator` and call
`Navigate(CompassOctant.NorthEast)`: it knows eight directions.

What differs from Bevy: there the keys and buttons are in an example only; here they are in the plugin.
Bevy does not skip what is disabled, and among elements that are equally near it takes any; here it is the one
whose middle is nearer. A d-pad that is held along a row stops at a slider that lies the same way, and changes it.

## Text editing (`UiTextEditPlugin`)

One stb_textedit editor, `ActiveTextEdit`, serves whichever field holds
`InputFocus`. It adds `UiFocusPlugin`.

| Component | Meaning |
|---|---|
| `TextInput` | the entity is a text input (I-beam, "a field is focused") |
| `EditableText { Multiline }` | the shared editor edits it; `Multiline` = code-editor mode on a plain `Text` (hard newline rows only — pair with `TextWrap.None`) |
| `MaskedText { Value, MaskChar }` | password: the real value; `Text` mirrors the mask |
| `ReadOnlyText` | select + copy only, edits revert |
| `MultilineText { WrapWidth, Value, Style }` | wrapped field drawn by the HOST (value not in `Text`); the editor stamps `SelStart/SelEnd/CaretOn/CaretX/Y/H` every frame for the host to paint in-content. `WrapWidth` and the caret are in the pixels of the styles, as `TextFont.Size` is: a host multiplies them by `UiScale`. A `TextColor` on the same entity colours it, with `UiRenderPlugin` only: a host of your own has to read it |
| `TextSpans` | per-range colours of a `Text`, resolved per glyph by the renderer |
| `TextCaret { Target }` | blinking "_" glyph for bespoke fields without `EditableText` |
| `UiNoBlur` / `UiKeepFocusOnClickAway` | a press here does not blur the focused self-editable field / the field is not blurred by presses elsewhere |

Triggers: `TextEditChanged { Value }` (write-back changed the value) and
`TextEditSubmit { Value }` (Enter in a single-line field), both bubbling.

A system may set the text of the focused field. What the user types in the same frame wins over
a text set in `Stage.PreUpdate`, or in `Stage.Update` before `UiTextEditPlugin.WriteBackLabel`:
set it `.After` that label if it must not be lost.

Features: click / drag / double (word) / triple (line) select, arrows, Home/End,
Ctrl word moves, Ctrl+A/C/X/V, Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z, Ctrl+Backspace/
Delete by word, typematic repeat on `Res<Time.Real>` (`KeyRepeat`), multiline Enter /
Tab-indent / Shift+Tab-outdent / column-preserving Up/Down, completion offers
(`TextCompletion { Entity, Prefix, Items }`: Up/Down walk, Tab inserts), and
horizontal caret-follow in a clipping frame. Backspace arrives as the `'\b'`
`CharInput`. An emoji, two UTF-16 units and two `CharInput`s, is one character: the
caret steps over it and it is typed, deleted and undone whole. A typed half without
the other is dropped. What a `TextLimit` or a `ReadOnlyText` refuses is no undo step; a text
the program sets drops the steps. What is made of several code points (a family joined by ZWJ,
a flag, a letter with a combining accent) is several characters.

**Two field shapes.**
- `UiTextField.Spawn(commands, measurer, frame, options)` builds a field on a
  frame entity the caller owns: content row + glyph + selection highlight +
  caret bar (absolute nodes the editor positions), click-to-focus on every
  part, `FlowRow` for scroll bodies, `ClipWidth` for boxes with a button inside.
  `PrepareGlyph` runs before the value lands (a host render component, a
  visibility guard for secrets); `Decorate` tags every sub-entity.
- A SELF-EDITABLE node: one entity with `Text + TextInput + EditableText`. A
  press focuses it (and a press elsewhere blurs it); the caret / selection
  geometry is computed into `SelfEditOverlay` from the layout engine's laid-out boxes, and
  the host paints it inline at the field's own render commands
  (`SelPaintId` under the glyphs, `CaretPaintId` over them).
  `SelfEditCaretScroll` keeps a multiline caret inside its scroll container.

A wrapped `UiTextField` keeps its caret in view too: give the frame `Overflow.Scroll` and a
`ScrollPosition` and it is scrolled when the caret moves (the wheel scrolls it freely in
between); in a frame with `Overflow.Clip` the text moves up, as a single line moves left.
The scroll containers around it follow the caret as well, a page that a form is in. Only what the
user does and gaining the focus scrolls: a text the program sets does not, except that a
self-editable node still scrolls the nearest container to its end.

**Metrics.** `ITextEditMeasurer : ITextMeasurer` adds `MeasureWidth`,
`LineHeight`, `CaretMetrics` (the ink band: Top / Height / Cell) and
`WrapRows(text, font, size, wrapWidth, style, rows)`. Implement its overload with
`letterSpacing` too if wrapped fields have a `TextSpacing`. If the
`UiPlugin.TextMeasurer` implements it, carets match the glyphs exactly;
otherwise `TextEditMeasurer.For` derives them from `MeasureText`. A `TextSpacing` on the
entity with the `Text` counts for the caret, the selection and clicks as it does for the
letters: a caret between two letters is in the middle of the space between them, and
there is none behind the last letter, which `MeasureText` has to leave out. A
`MultilineText` is drawn without it.

**Clipboard.** `UiClipboard` resource; the host sets `Backend`
(`IClipboardBackend { Get, Set }`) to reach the OS clipboard. Without one (or
after a refused write, `OsRefusedWrite`) copies stay in-app.

## Windows

`UiWindowPlugin` owns the window gestures. Every one resolves its press through
`UiPick` over the raw `MouseInput` (UI-layout space, or brought there by
`UiLayoutContext.MouseToLayout`; register the host's backend-fed instance before
adding the plugin), so a press on ANY painted child of a window — pixel-perfect
with `PixelHitTest` — counts; windows need no `Interaction`.

| Gesture | Stage | Behaviour |
|---------|-------|-----------|
| Drag (`DragLabel`) | Update | Left press over a `UiMovable` root's subtree brings the root to front (`BringToFront`, z bump that never demotes a declared floor) and latches a move; `Node.Left/Top` follow in whole px (before `UiScale`). `ForcedWindowDrag.Owner` hands a just-spawned window to the held cursor. |
| Right-click close | PreUpdate | Press + release over the same window emits `UiCloseRequested` on it (drag-off cancels). The right button is consumed while parked over a window. |
| Popup dismissal | PreUpdate | A left press outside a `UiPopup` subtree, or any right press, despawns it. |

Opt-outs: `UiMovableNoDrag` (root: focus, no move), `UiNoWindowDrag` (an
in-window control found by bounds), `UiDragYield` (the topmost hit owns its own
press, e.g. a draggable item), `UiNoRightClickClose` (root keeps its own
right-click gesture; the press edge is left unconsumed).

**Closing.** `UiCloseRequested` is an entity event (not propagated). The
plugin's default observer despawns the root unless it carries `UiManualClose`;
other observers run too, so a host routes a close (notify a server, tear down
through its own path) by observing the event, and tags windows it closes itself
`UiManualClose`. Emit it yourself for a programmatic close.

**Host knobs.** `UiWindowModifiers` (written by the host each frame):
`DragRequiresModifier` / `DragModifierHeld`, `DragSuppressed` (a drag payload
rides the cursor — feed it `.Before(UiWindowPlugin.DragLabel)`),
`AnchorDetachHeld`, `CloseAnchoredRequiresModifier` /
`CloseAnchoredModifierHeld` / `CloseAnchoredGroup`. `ActiveWindowDrag`
publishes the dragged root and its exact per-frame delta (and `JustReleased`)
for late consumers.

Companions:
- `UiAnchorPlugin` — `UiAnchorable { Kind }` windows dropped onto a same-kind
  neighbour snap flush to its nearest edge and share a `UiAnchorMember` group;
  a grouped window drags its group (or detaches with `AnchorDetachHeld`); a
  translucent ghost previews the snap.
- `UiResizablePlugin` — `UiResizable { Min/Max, Grip, GripInset, WholePixels }`
  resizes the root from a bottom-right grip square.
- `UiPositionCachePlugin` — `UiPositionKey { Key }` roots record their position
  every frame and get it back when a window with the same key is inserted.
- `UiSurfaceBoundsPlugin` — clamps windows back inside a shrinking surface.
- `UiNodeOps` — compare-before-write `Node` helpers (`SetDisplay`, `SetXY`,
  `SetSize`, `HideChildren`, `ShowChildren`, `Hidden`) that mark
  `SetChanged<Node>` only on a real change.

## Accessibility (`UiAccessibilityPlugin`)

What a screen reader needs to know of the UI, as Bevy has it from AccessKit. **There is no backend yet that speaks to a screen
reader**: this is the part before one, and for tools and tests that look for an element by its name.

```csharp
app.AddPlugin(new UiAccessibilityPlugin());
app.GetResource<AccessibilityRequested>().Value = true;   // a backend does this when somebody listens

commands.Spawn().Insert(new Node()).Insert(new Button()).Insert(new UiImage { ImageData = cog })
    .Insert(new AccessibleLabel("Settings"));                                       // a picture says nothing by itself
commands.Spawn().Insert(new Node()).Insert(new Text("Level 3")).Insert(new Label());   // read on its own
commands.Spawn().Insert(new Node()).Insert(new AccessibleLabel("Health"))
    .Insert(new AccessibilityNode { Role = AccessibilityRole.ProgressIndicator, Value = "70%" });
```

`AccessibilityTree.Elements` lists what there is after each layout, each element before those in it: entity, parent, role, label, value,
states, box, and the numbers of a slider. `Version` goes on when something of it changed, `Focus` is the element with the keyboard.
Nothing of it is made while `AccessibilityRequested` is false, and a frame without a change allocates nothing.

- **What is in it** without your help: the widgets, `Button`, text fields, dialogs (`UiModal`), and what has one of the three components
  above. Else a `Node` is left out, and what is in it belongs to the next one above. So is all under `Display.None`.
- **Behind a dialog**: what is behind an open `UiModal` is listed like the rest; the dialog has the state `Modal`, by which a reader knows. An `ActionRequest` for what is
  hidden or behind it does nothing.
- **Its name** is its `AccessibleLabel`, else the text of its `CheckboxLabel`, else, for what is pressed, the texts in it. A page takes
  `aria-label`, then `<label>`, `alt` of an `<img>`, `title` and `placeholder`.
- **Password fields** have no value.
- **What a screen reader asks for** comes as an event: `ActionRequest { Target, Action, Value }`. `Click` is a `UiClick`, `Focus` sets the
  `InputFocus`, and `Increment`, `Decrement` and `SetValue` are a `ValueChange<float>` of a slider, as from its keys.
- **Unlike in Bevy** the tree is one resource and not a component of AccessKit on each entity; pictures without a name are left out;
  `AccessibleLabel` needs no `AccessibilityNode`.

## Compared with Bevy 0.20

What `bevy_ui` has under another name or in another shape:

| Bevy | Here |
|---|---|
| `UiGlobalTransform` | `ComputedNode.Transform`. |
| `BackgroundGradient`, `ConicGradient` | `UiGradient`, a `Gradient` with `Conic`. Angles are degrees, stops parts of the whole; colours mix in sRGB unless `ColorSpace` says otherwise (Bevy's default is `Oklaba`), and premultiplied, as in CSS. |
| `BoxShadow` with a list | `BoxShadow`, with the others in `More`. Of Bevy's the last is on top, here the first, as in CSS. |
| `BorderColor` with four sides | `BorderColor`, and `BorderSideColors` where they differ. |
| `BorderRadius` in `Node` | A component, in px, round only. |
| `ImageNode`, `NodeImageMode` | `UiImage` with a `UiImageDraw`. |
| `TextLayout`, `LineHeight`, `LetterSpacing` | `TextWrap`, `TextJustify`, `TextSpacing`. |
| `OverrideClip`, `FixedNode` | An absolute node is not clipped, unless it has `ClipToParent`; one without a parent is a root. |
| `IgnoreScroll` | `Node.Sticky` is the nearest: it scrolls along until it reaches the edge given by `Left` or `Top`, and only as far as its parent goes. One at the very start of the content never moves, as with `IgnoreScroll`; elsewhere there is no way to ignore the scroll but an absolute element, which has no room in the flow. |

Not there:

- `IsDefaultUiCamera`: what names no camera is painted to `UiRenderPlugin.Target`.
- `Okhsla` for gradients, elliptic corners, `OuterColor`.
- `Em` and `Rem` (markup pages have both), and `Percent` or `Vw` in corners, shadows, outlines and grid tracks.
- One axis that is clipped alone: a clip cuts both. In markup pages: `overflow-clip-margin`, and more than the first `box-shadow`.
- A line or a background for a part of a text, or for a text field that wraps: they are for a whole `Text`. A `Text2d` has none, as it is painted by other code. Images in a text.
- Widgets in the UI of a camera that a `ViewportNode` shows: that UI gets the events of picking alone.

## Upgrading: renamed names

The layout names no longer say which library solves the layout. There are no `[Obsolete]` aliases.

| Old name | New name |
|---|---|
| `UiClayContext` | `UiLayoutContext` |
| `UiClayContext.ScrollClayToEntity` | `UiLayoutContext.ScrollElementToEntity` |
| `GetScrollContainerData(clayId:)` | `GetScrollContainerData(elementId:)` |
| `ComputedNode.ClayId` | `ComputedNode.ElementId` |
| `ScrollbarOverlays.ByClayId`, `HorizontalByClayId` | `ByElementId`, `HorizontalByElementId` |
| `SelfEditGeometry.TextClayId`, `NodeClayId` | `TextElementId`, `NodeElementId` |

## Upgrading: percents and texts

Percents were parts of what gaps and siblings with a size left, and a text in a row wrapped to the whole row. Now both are as in CSS and Bevy
(see "Percents, shrinking and texts"). What looks different, and how to get the old look:

| Was | Is | For the old look |
|---|---|---|
| 50 % beside a side bar: half of the rest | half of the whole parent | half of the rest: put the percent in a box with `Width = Val.Grow` |
| two of 30 % with a gap of 40 px in 400 px: 108 px, 30 % of what the gap leaves | 120 px, 30 % of the parent | a smaller percent or a `Width` in px: a `Grow` box around both does not help |
| two of 50 % with an `AspectRatio` of 1 and that gap: 180 x 180 | 180 x 200: they shrink, and Taffy keeps the height of before | percents that fit, here 45 % |
| rows of 50 % in a list that scrolls: 50 % each, the list scrolls | they shrink into the list | `FlexShrink = 0` |
| a node's own text beside its button: as wide as the row, the button over the edge | wraps, the button is inside | a `Width` in px for the text |
| a wrapped text in a row: as wide as its widest line, so `JustifyContent.Center` puts it in the middle | as wide as what it wraps to | `TextJustify` for the lines |
| 20 % of a row as wide as its content: nothing | 20 % of that row | `Val.Px(0)` |
| 100 % of a parent with no size: could keep a size from before, or that of the surface | the size of the content | give the parent a size |
| a root of 100 % beside another: the second off the surface | half each | `PositionType.Absolute` for one that lies over the other |

100 % beside a side bar, percents that add up to 100 % with gaps, and a page that fills a window with a size stay as they were.

## Sample

`samples/TinyEcsGame/UiDemoPlugin.cs` exercises the entire surface: layout, scroll + overlay
scrollbar, ZIndex layering, sliders, checkboxes, a popover menu, hover styling, and pointer event
observers. TinyEcsGame draws it with Raylib, `samples/TinyEcsRender` with `UiRenderPlugin`.
