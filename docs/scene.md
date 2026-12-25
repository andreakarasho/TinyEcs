# Scenes

Entities and resources as text, and back: savegames, levels, prefabs. Names follow `bevy_world_serialization` of Bevy 0.20, which was `DynamicScene` in older versions;
[where it differs](#differences-from-bevy) is listed below. The BSN scenes of Bevy 0.20 (`bsn!`) are something else, and not here.

`TinyEcs.Bevy.Scene` needs .NET 10.0 or 11.0 and references `TinyEcs.Bevy` only. There is no reflection: NativeAOT works, with contexts that `System.Text.Json` generates.

## Quick start

A game registers its own components under a name, with a `JsonSerializerContext`, and the engine's with one call. Then it takes entities out of the world and writes them down:

```csharp
using System.Text.Json.Serialization;
using TinyEcs.Bevy.Scene;

struct Health { public int Value; }
struct Saved;                                    // the game gives it to all that belongs in a savegame
class Score { public int Points; }

[JsonSerializable(typeof(Health))]
[JsonSerializable(typeof(Saved))]
[JsonSerializable(typeof(Score))]
partial class GameJson : JsonSerializerContext;

app.AddPlugin(new WorldSerializationPlugin());
app.RegisterPbrTypes();                          // the engine's: see below
app.RegisterType("game.Health", GameJson.Default.Health);
app.RegisterType("game.Saved", GameJson.Default.Saved);
app.RegisterResourceType("game.Score", GameJson.Default.Score);

app.AddSystem((Query<Empty, With<Saved>> all, Res<TypeRegistry> types) =>
{
    var builder = new DynamicWorldBuilder(types.Value).ExtractResources();
    foreach (var (entities, _) in all)
    {
        foreach (var entity in entities)
            builder.ExtractEntity(entity.ID);
    }
    var scene = builder.Build();
    foreach (var warning in scene.Warnings)
        Console.WriteLine(warning);
    // First beside it: a crash while writing leaves the old one.
    File.WriteAllText(path + ".new", scene.Serialize());
    File.Move(path + ".new", path, overwrite: true);
})
.InStage(Stage.Update).SingleThreaded().RunIf(_ => wantsToSave).Build();

app.AddSystem((Query<Empty, With<Saved>> old, Res<TypeRegistry> types, Commands commands) =>
{
    DynamicWorld scene;
    try
    {
        scene = DynamicWorld.Deserialize(File.ReadAllText(path), types.Value);
    }
    catch (InvalidDataException e)
    {
        Console.WriteLine($"The savegame is damaged. {e.Message}");
        return;                                  // nothing has changed
    }
    foreach (var (entities, _) in old)
    {
        foreach (var entity in entities)
            commands.Entity(entity.ID).Despawn();
    }
    scene.WriteToWorld(commands);
})
.InStage(Stage.Update).RunIf(_ => wantsToLoad).Build();
```

- Do not save in the stage `WorldSerializationPlugin.SpawnScene`: when a root replaces its instance in that frame, both the old and the new one are there until the stage ends.
- `SingleThreaded()` is needed where a scene is built: the builder reads components that no parameter names, and another system might write them meanwhile.
- **What is not registered is left out, without a word**, as in Bevy. After you add a component to the game, think of it here.
- 10,000 entities with 5 components each are 4.6 MB. The first time after the start of a program they took about 0.5 s each to save and to read, and 0.4 s to spawn. Later it was 0.15 s and 0.1 s, once the
  code was compiled for speed.

## Levels and prefabs

An `AssetServer` loads files that end in `.scn` or `.json`. An entity with a `DynamicWorldRoot` gets what is in the file as its children, as soon as it is there:

```csharp
app.AddSystem((Commands commands, Res<AssetServer> server) =>
{
    var house = server.Value.Load<DynamicWorld>("house.scn");
    commands.Spawn().Insert(new DynamicWorldRoot { World = house }).Insert(Transform.FromXYZ(-5, 0, 0));
    commands.Spawn().Insert(new DynamicWorldRoot { World = house }).Insert(Transform.FromXYZ(5, 0, 0))
        .Observe<OnInsert<WorldInstance>>(ready =>
            Console.WriteLine($"The second house is there, with {ready.Component.Entities.Count} entities"));
})
.InStage(Stage.Startup).Build();
```

- It happens in the stage `WorldSerializationPlugin.SpawnScene`, between `Update` and `PostUpdate`: so it is placed and drawn in the same frame.
- The root gets a `WorldInstance`: `Entities` has the new entities by their ids in the file.
- Another handle in the component replaces what was spawned, as soon as its file is there. Inserting the component again, also with the same handle, spawns it anew. Despawning the root despawns all of it. When only the component is removed, the entities stay.
- When its file is [read again](bevy.md#files-that-change), each root spawns it anew: what the game had changed in those entities is lost.
- The resources of the file take the place of those of the game, each time it is spawned. A prefab has none.
- A file may have a `DynamicWorldRoot` too, and so other files in it. One inside of itself is reported and not spawned, and so is one that is in 16 others, one in the other.
  Only what files name counts there: the game may put any root below any other.
- From code, `scene.WriteToWorld(commands)` spawns it without a root, and gives the new entities.

## The file

```json
{
	"resources": {
		"game.Score": {"Points":100}
	},
	"entities": [
		{
			"id": 1,
			"components": {
				"Transform": {"Translation":{"X":0,"Y":1,"Z":0}},
				"Visibility": "Visible"
			}
		},
		{
			"id": 2,
			"parent": 1,
			"components": {
				"PointLight": {"Intensity":500000,"Color":{"R":1,"G":0.8,"B":0.6}},
				"game.Health": {"Value":10}
			}
		}
	]
}
```

- Ids count only in the file, from 1. The order does not matter, but for the children of one parent: it is theirs.
- A field that is missing is as `new PointLight()` has it. For a component of yours without such a constructor, 0. So a new field does not break old savegames.
- A name that is not known is an error, of a component and of a field. For a field that you have removed, put `[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]` on the component: then old files are still read, and typing errors are not found.
- `"WorldInstance": {"Entities":[2,3]}` beside a `DynamicWorldRoot` is there when [the entities of an instance were saved](#saving-less): they are replaced when the root spawns something. Beside a `GltfSceneRoot` it is `"GltfSceneInstance"`.
- Do not change the name of a type once there are files. The C# type may be renamed.

### What is written of a component

Public fields and properties that can be set from outside, or that are a parameter of the constructor with `[JsonConstructor]`. Infinity and NaN too. Options and converters of your context count, such as
`[JsonSourceGenerationOptions(UseStringEnumConverter = true)]` for enums as words.

A type with private fields only would come back empty, so building the scene throws and says so. Give it a converter. `Time.Timer` and `Time.Stopwatch` have one:

```csharp
app.RegisterConverter(GameJson.Default.Int32, (Money money) => money.Cents, Money.FromCents);   // with [JsonSerializable(typeof(int))]
```

Lost are `public readonly` fields, properties without a public setter, and private fields beside public ones. As there is no reflection, a type cannot be asked for them. So `Build` reads the first 16 values
of each type back, and a public member that has not come back is in `Warnings`, once for a type: `The entity 5, game.Health: its Seed does not come back`.

- **It does not find** private fields, members of a struct or class inside of the component, such as a `public readonly` field there, and what has its default value in those 16.
- It is wrong about a property that gives something else each time, as one that asks for the time, and about one of a type like `Memory<T>`. `[JsonIgnore]` on the member says that nothing is to be said.
- So the `from` of a converter, and setters, run while saving too. If one throws there, that is a warning and the scene is made, but it cannot be read again. Only for a component whose entities are mapped does
  `Build` throw, as it has to be read for that.

### Entities in components

A `ulong` does not say that it is an entity, so say it when you register the component. In the file it is an id of the file, and later the new entity:

```csharp
struct Turret { public ulong Target; }

app.RegisterType("game.Turret", GameJson.Default.Turret, (turret, map) =>
{
    turret.Target = map(turret.Target);
    return turret;
});
```

Without it the number is kept as it is, and names any entity later. One that is not in the scene is saved as 0, which is none, with a warning. In a file it is an error.
`Parent` and `Children` need nothing. The other relationships, `AddChild<TKind>`, are not saved.

### Assets

A handle is written as the path that the `AssetServer` has loaded it from, and loaded again: `"Sprite": {"Image":"textures/tree.png"}`. For assets of your own call `app.RegisterAssetType<Level>()`.

One that was made in code, as a mesh or a material, has no path. It is saved as none, with a warning. So save what it was made for, and make it again when that is there.

A glTF model needs nothing of this below a [`GltfSceneRoot`](render.md#models), when you call `app.RegisterGltfTypes()`: `"GltfSceneRoot": {"Scene":"tree.glb#Scene0"}`. Its nodes are left out, as the file brings them again, and what the game has changed in them is lost.
For one that you spawn with `Spawn` it is this way:

```csharp
struct Model { public Handle<Gltf> File; }
struct HasModel;                                 // not registered

app.RegisterAssetType<Gltf>();
app.RegisterType("game.Model", GameJson.Default.Model);

app.AddSystem((Query<Data<Read<Model>>, Without<HasModel>> models, Res<Assets<Gltf>> files, Commands commands) =>
{
    foreach (var (entity, model) in models)
    {
        if (files.Value.TryGet(model.Ref.Value.File, out var file))
            commands.Entity(entity.Ref).Insert(new HasModel()).AddChild(file.Spawn(commands));
    }
})
.InStage(Stage.Update).Build();
```

What the second argument of `Load` does to an asset is not in the file: load it before with that argument, as only the first `Load` of a path counts.

## Which components the engine has

| Call | Registers | in |
|---|---|---|
| none | `Transform`, `DynamicWorldRoot` | `TinyEcs.Bevy.Scene` |
| `app.RegisterRenderTypes()` | `Sprite`, `Anchor`, `Mesh2d`, `MeshMaterial2d<ColorMaterial>`, `Text2d`, `Text2dSpan`, `TextBounds`, `TilemapChunk`, `TilemapChunkTileData`, `Camera`, `Camera2d`, `Camera3d`, `Projection`, `Exposure`, `Tonemapping`, `Msaa`, `Hdr`, `Bloom`, `Fxaa`, `Smaa`, `ContrastAdaptiveSharpening`, `ColorGrading`, `DebandDither`, `AutoExposure`, `ChromaticAberration`, `Vignette`, `LensDistortion`, `RenderLayers`, `Visibility`, `NoFrustumCulling`, `VisibilityRange`, `Pickable`, `SpritePickingCamera`, `FreeCamera`, `PanCamera`, `Wireframe2d`, `NoWireframe2d`, `Wireframe2dColor`; the resource `ClearColor` | `TinyEcs.Bevy.Render` |
| `app.RegisterPbrTypes()` | those above, `PointLight`, `SpotLight`, `DirectionalLight`, `RectLight`, `AmbientLight`, `CascadeShadowConfig`, `NotShadowCaster`, `NotShadowReceiver`, `ShadowFilteringMethod`, `ShadowLodOrigin`, `OcclusionCulling`, `Mesh3d`, `MeshMaterial3d<StandardMaterial>`, `MeshPickingCamera`, `Wireframe`, `NoWireframe`, `WireframeColor`, `Skybox`, `GeneratedEnvironmentMapLight`, `EnvironmentMapLight`, `LightProbe`, `ParallaxCorrection`, `IrradianceVolume`, `DistanceFog`, `VolumetricFog`, `VolumetricLight`, `FogVolume`, `Atmosphere`, `AtmosphereSettings`, `AtmosphereEnvironmentMapLight`, `SunDisk`, `ScreenSpaceAmbientOcclusion`, `ScreenSpaceReflections`, `OrderIndependentTransparencySettings`, `TemporalAntiAliasing`, `MotionBlur`, `DepthOfField`, `ClusterConfig`, `Lightmap`, `ForwardDecal`, `ClusteredDecal`, `ScreenSpaceTransmission`; the resource `GlobalAmbientLight` | `TinyEcs.Bevy.Pbr` |
| `app.RegisterGltfTypes()` | those of `RegisterPbrTypes`, `GltfSceneRoot` | `TinyEcs.Bevy.Gltf` |
| `app.RegisterAudioTypes()` | `AudioPlayer`, `PlaybackSettings`, `SpatialListener`; the resources `GlobalVolume`, `DefaultSpatialScale` | `TinyEcs.Bevy.Audio` |

Some of their types are not written as they look in C#, because they are made by methods. This is what to write by hand. What is missing is as it is here:

| Type | In a file |
|---|---|
| `ClearColorConfig` | `{"Kind":"Default","Color":{"R":1,"G":1,"B":1,"A":1}}`; the kinds are `Default`, `None`, `Custom`, and only `Custom` has a colour |
| `ScalingMode` | `{"Kind":"WindowSize"}`; or `Fixed`, `AutoMin`, `AutoMax`, `FixedVertical`, `FixedHorizontal`, which need a `"Size":{"X":16,"Y":9}`: of the last two only `Y`, or only `X` counts |
| `SpriteAlphaMode` | `{"Mode":"Blend","Threshold":0.5}`; or `Opaque`, `Mask`, and only `Mask` has a threshold |
| `AlphaMode2d` | `{"Mode":"Opaque"}`; `{"Mode":"Mask","Threshold":0.5}`; `{"Mode":"Blend"}` |
| `TileData` | `{"TilesetIndex":3}`, with `"Color"`, `"Orientation":"Rotate90"` and `"Visible":false` where they are not as usual; `{}` is an empty place |
| `SpriteImageMode` | `{"Mode":"Auto"}`; `{"Mode":"Scale","Scaling":"FillCenter"}`; `{"Mode":"Sliced","Slicer":{"MaxCornerScale":1}}`; `{"Mode":"Tiled","TileX":true,"TileY":true,"StretchValue":1}` |
| `SliceScaleMode` | a number: 0 stretches, any other is the `stretchValue` of `Tile` |
| `FogFalloff` | `{"Kind":"Linear","A":{"X":0,"Y":100}}`, start and end. Others need an `A`: `Exponential` and `ExponentialSquared` the density, three times the same, `Atmospheric` the extinction, and `B` for the inscattering |
| `ScreenSpaceAmbientOcclusionQualityLevel` | `{"Slices":3,"Samples":3}` |
| `ClusterConfig` | `{"Kind":"FixedZ","Total":4096,"Z":24}`; `{"Kind":"XYZ","X":1,"Y":1,"Z":24}`; `{"Kind":"None"}`; the first two with a `"ZConfig":{"FirstSliceDepth":5,"FarZMode":null}`, where a number is a constant depth |
| `Volume` | `{"Value":0,"IsDecibels":false}`: a factor of 0, which is silent |
| `Time.Timer` | `{"Duration":"00:00:03","Mode":"Once","Elapsed":"00:00:00","IsPaused":false,"IsFinished":false}`, with 0 for a duration that is missing |
| `Time.Stopwatch` | `{"Elapsed":"00:00:00","IsPaused":false}` |

The methods are calls, and not done by the plugins, because a NativeAOT program carries what is called: scenes with all of these make one about 6 MB larger. Only the plugins `WorldSerializationPlugin` and those you use anyway are needed.
What the engine computes, as `GlobalTransform`, is not saved: it comes back by itself.

A `Window` is not registered, as it belongs to the computer and not to the level. A camera whose window is not in the scene draws to the primary one when it comes back, with a warning at the save.

Not there: the UI, windows, animation players, skeletons and faces, `FreeCameraState`, `DespawnOnExit<T>`, the resources `DirectionalLightShadowMap`, `PointLightShadowMap`, `WireframeConfig` and `Wireframe2dConfig`, and the names of `world.Entity("name")`, as those are unique in a world. For a name of your own, register a component with a `string`.

## Saving less

```csharp
var scene = new DynamicWorldBuilder(types.Value)
    .DenyComponent<Visibility>()
    .ExtractEntities(hero, sword)
    .DenyAllResources().AllowResource<Score>()
    .ExtractResources()
    .Build();
```

A filter counts for what is extracted after it. An entity is taken without its children: extract those too, and they are below it again. One whose parent is not taken is at the top.

When an entity with a `DynamicWorldRoot` is taken, what that has spawned is left out, as the file brings it again. What the game has changed in it is lost then: with
`.DenyComponent<DynamicWorldRoot>()` the entities are saved instead, as they are.

- They are also saved when the file does not bring them again: when the handle in the component is another one by now or none, or one that was made in code or unloaded. If the root spawns something later, that
  takes their place, as it would have without saving. This is so too when the game was saved while another file was loading.
- In an instance inside of an instance, the outer file brings all of it again, also when the game has changed, unloaded or removed the inner root since. What another file has spawned there in its place is saved, also when the root was moved elsewhere.
  If the game unloads the inner file in the very frame in which it is spawned, that instance is saved once more, with a warning.
- An entity that the game has put below one of an instance loses its parent, with a warning: that comes from the file, and nothing in the savegame can name it. Its `Transform` is one of the world then.
  Put it below the root, which is saved.
- All of this is so for the nodes of a `GltfSceneRoot` too. A root of either kind that the game has put on an entity of an instance is lost, as any change to that, but what the root has spawned is saved, with the warning.

## Files you do not trust

A savegame comes from anywhere. `Deserialize` and the `AssetServer` read all of it before anything is spawned, and throw or report an `InvalidDataException` that says where the damage is:
`entities[3] has the component 'Helth', which is not registered`, or `The entity 4, game.Health: The JSON value could not be converted to System.Int32. Path: $.Value`.
Nothing is half spawned: `WriteToWorld` makes every value before the first component is there.

- A file has 64 MiB at most (`MaxFileSize` of the plugin), and a component is 64 levels deep at most. `Serialize` and `Build` throw for what is more, so what they write can be read.
- Only registered types are made, never one that the file names by itself.
- There is no limit on how many entities come of it: a hundred roots of a file with a hundred roots of another are ten thousand of those. The files that a savegame can name are those of the game.
- Paths of assets stay in the folder of the assets. The files are loaded as soon as the scene is read, also when it turns out to be damaged further on.
- Numbers are what the type can hold, and not what makes sense: a health of -5 is read. Look at them in an observer, or throw in the setter of a property, which makes it an error like the others.

## Differences from Bevy

1. *JSON* instead of RON, and names that you choose instead of the paths of types.
2. *`DynamicWorldBuilder`* takes the `TypeRegistry`, which knows its app. There is no `extract` of a whole second world, and no `remove_empty_entities`, `allow_all`, `deny_all`,
   `with_component_filter` or `with_resource_filter`. `WorldFilter` is not there either: call the methods again.
3. *No `WorldInstanceSpawner`*: `WriteToWorld` spawns without a root, and an entity with a `DynamicWorldRoot` is an instance.
4. *`WorldInstanceReady`* is `OnInsert<WorldInstance>`.
5. *`DynamicWorldRoot`* brings a `Transform` as there, but no `Visibility`: without one its children are visible.
6. *Fields that are missing* have their defaults. In Bevy that is an error for most types.
7. *An instance is not saved twice*, with its root and by itself, as long as its file brings it again.
8. *A scene that changes on disk* is not spawned anew.
