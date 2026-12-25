using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Scene.Tests;

/// <summary>Scenes with a <see cref="GltfSceneRoot"/>, whose nodes come with their file and are saved only when they do not.</summary>
public class ModelTests : SceneHarness
{
	public ModelTests()
	{
		WriteFile("tree.gltf", """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [ 0 ] } ], "nodes": [ { "name": "Trunk", "children": [ 1 ] }, { "name": "Crown" } ] }""");
		WriteFile("bush.gltf", """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [ 0 ] } ], "nodes": [ { "name": "Bush" } ] }""");
		WriteFile("stone.scn", """{ "entities": [ { "id": 1, "components": { "Transform": {}, "Health": { "Value": 1 } } } ] }""");
		WriteFile("wood.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 2 }, "GltfSceneRoot": { "Scene": "./tree.gltf#Scene0" } } } ] }""");
	}

	private App NewModelApp()
	{
		var app = NewApp();
		app.AddResource(new Assets<Image>()).AddResource(new Assets<Mesh>()).AddResource(new Assets<StandardMaterial>());
		app.AddPlugin(new GltfPlugin());
		return app.RegisterGltfTypes();
	}

	private static void Run(App app)
	{
		for (var i = 0; i < 5; i++)
			app.Update();
	}

	private static Handle<GltfScene> SceneOf(App app, string file) => app.GetResource<AssetServer>().Load<GltfScene>($"{file}#Scene0");
	private static DynamicWorldRoot WorldOf(App app, string file) => new() { World = app.GetResource<AssetServer>().Load<DynamicWorld>(file) };

	private static ulong Find(App app, Predicate<ulong> which)
	{
		foreach (var (entity, _) in app.GetWorld().Query<Data<Transform>>())
			if (which(entity.Ref))
				return entity.Ref;
		throw new KeyNotFoundException();
	}

	private static ulong Node(App app, string name) => Find(app, entity => app.GetWorld().Has<GltfName>(entity) && app.GetWorld().Get<GltfName>(entity).Value == name);

	/// <summary>How many entities have a place.</summary>
	private static int CountOf(App app)
	{
		var count = 0;
		foreach (var _ in app.GetWorld().Query<Data<Transform>>())
			count++;
		return count;
	}

	/// <summary>All that has a place, as a savegame takes it.</summary>
	private static DynamicWorld Save(App app)
	{
		List<ulong> all = [];
		foreach (var (entity, _) in app.GetWorld().Query<Data<Transform>>())
			all.Add(entity.Ref);
		return Take(app, [.. all]).Build();
	}

	private App LoadInto(DynamicWorld scene)
	{
		var app = NewModelApp();
		Spawn(app, Read(app, scene.Serialize()));
		Run(app);
		return app;
	}

	// The node is that of a file, which does not have the root.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WhatARootOnANodeHasSpawnedIsSavedWithAWarning(bool isModel)
	{
		var app = NewModelApp();
		var world = app.GetWorld();
		world.Entity().Set(new GltfSceneRoot { Scene = SceneOf(app, "tree.gltf") });
		Run(app);
		if (isModel)
			world.Set(Node(app, "Crown"), new GltfSceneRoot { Scene = SceneOf(app, "bush.gltf") });
		else
			world.Set(Node(app, "Crown"), WorldOf(app, "stone.scn"));
		Run(app);
		Assert.Equal(4, CountOf(app));
		for (var round = 0; round < 2; round++)
		{
			var scene = Save(app);
			if (round == 0)
				Assert.Contains("is saved without a parent", Assert.Single(scene.Warnings));
			app = LoadInto(scene);
			Assert.Equal(4, CountOf(app));
		}
		Assert.Empty(Errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void WhatAModelOnAnEntityOfAnInstanceHasSpawnedIsSavedUnlessItsFileHasIt(bool isOfTheFile)
	{
		var app = NewModelApp();
		var world = app.GetWorld();
		var root = world.Entity().Set(WorldOf(app, isOfTheFile ? "wood.scn" : "stone.scn")).ID;
		Run(app);
		if (!isOfTheFile)
			world.Set(world.Get<WorldInstance>(root).Entities[1], new GltfSceneRoot { Scene = SceneOf(app, "tree.gltf") });
		Run(app);
		Assert.Equal(4, CountOf(app));
		var scene = Save(app);
		Assert.Equal(isOfTheFile ? 0 : 1, scene.Warnings.Count);
		Assert.Equal(4, CountOf(LoadInto(scene)));
		// Another model than that of the file is the game's.
		if (isOfTheFile)
		{
			world.Get<GltfSceneRoot>(world.Get<WorldInstance>(root).Entities[1]).Scene = SceneOf(app, "bush.gltf");
			Run(app);
			Assert.Equal(3, CountOf(app));
			scene = Save(app);
			Assert.Single(scene.Warnings);
			// The file has the tree, and the savegame the bush.
			Assert.Equal(5, CountOf(LoadInto(scene)));
		}
		Assert.Empty(Errors);
	}

	public enum Now { Missing, None, Unloaded, InCode }

	[Theory]
	[InlineData(Now.Missing)]
	[InlineData(Now.None)]
	[InlineData(Now.Unloaded)]
	[InlineData(Now.InCode)]
	public void NodesThatNoFileBringsAgainAreSavedAndKnownToTheirRoot(Now now)
	{
		var app = NewModelApp();
		var world = app.GetWorld();
		var server = app.GetResource<AssetServer>();
		var root = world.Entity().ID;
		world.Set(root, new GltfSceneRoot { Scene = SceneOf(app, "tree.gltf") });
		Run(app);
		ref var scene = ref world.Get<GltfSceneRoot>(root).Scene;
		if (now == Now.Missing)
			scene = SceneOf(app, "none.gltf");
		else if (now == Now.None)
			scene = default;
		else if (now == Now.Unloaded)
			server.Unload(server.Load<Gltf.Gltf>("tree.gltf"));
		else
		{
			var loaded = SceneOf(app, "bush.gltf");
			Run(app);
			app.GetResource<Assets<GltfScene>>().TryGet(loaded, out var bush);
			scene = app.GetResource<Assets<GltfScene>>().Add(bush);
		}
		Run(app);
		var isBush = now == Now.InCode;
		Errors.Clear();
		for (var round = 0; round < 2; round++)
		{
			var saved = Save(app);
			Assert.DoesNotContain(saved.Warnings, warning => warning.Contains("without a parent"));
			app = LoadInto(saved);
			Assert.Equal(isBush ? 2 : 3, CountOf(app));
		}
		// A scene that comes later takes their place.
		Errors.Clear();
		world = app.GetWorld();
		world.Get<GltfSceneRoot>(Find(app, world.Has<GltfSceneRoot>)).Scene = SceneOf(app, isBush ? "tree.gltf" : "bush.gltf");
		Run(app);
		Assert.Equal(isBush ? 3 : 2, CountOf(app));
		Assert.Empty(Errors);
	}

	// Both kinds on one entity.
	[Fact]
	public void AnEntityMayHaveARootOfEachKind()
	{
		var app = NewModelApp();
		app.GetWorld().Entity().Set(new GltfSceneRoot { Scene = SceneOf(app, "tree.gltf") }).Set(WorldOf(app, "wood.scn"));
		Run(app);
		Assert.Equal(6, CountOf(app));
		var scene = Save(app);
		Assert.Empty(scene.Warnings);
		Assert.Equal(1, scene.Serialize().Split("\"id\"").Length - 1);
		Assert.Equal(6, CountOf(LoadInto(scene)));
		Assert.Empty(Errors);
	}
}
