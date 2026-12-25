namespace TinyEcs.Bevy.Scene.Tests;

public class InstanceTests : SceneHarness
{
	private const string House = """
		{
			"resources": { "Weather": { "Rain": 1 } },
			"entities": [
				{ "id": 1, "components": { "Health": { "Value": 1 }, "Transform": { "Translation": { "X": 1, "Y": 0, "Z": 0 } } } },
				{ "id": 2, "parent": 1, "components": { "Health": { "Value": 2 }, "Saved": {} } }
			]
		}
		""";

	private static ulong SpawnRoot(App app, string path)
	{
		var root = app.GetWorld().Entity().ID;
		app.GetWorld().Set(root, new DynamicWorldRoot { World = app.GetResource<AssetServer>().Load<DynamicWorld>(path) });
		return root;
	}

	private static List<int> HealthOf(App app)
	{
		List<int> all = [];
		foreach (var (_, health) in app.GetWorld().Query<Data<Health>>())
			all.Add(health.Ref.Value);
		all.Sort();
		return all;
	}

	[Theory]
	[InlineData(ThreadingMode.Single, "house.scn")]
	[InlineData(ThreadingMode.Multi, "sub/house.scn.json")]
	public void ARootSpawnsItsFile(ThreadingMode mode, string path)
	{
		// With the mark that some editors write.
		WriteFile(path, "\uFEFF" + House);
		var app = NewApp(mode);
		app.AddPlugin(new TransformPlugin());
		var seen = 0;
		app.AddObserver<OnInsert<WorldInstance>>(inserted =>
		{
			seen++;
			Assert.Equal(1, app.GetWorld().Get<Health>(inserted.Component.Entities[1]).Value);
		});
		// It is placed in the frame in which it is there.
		app.AddSystem((Query<Data<Health, GlobalTransform>> all) =>
		{
			foreach (var (_, at) in all)
				Assert.Equal(new Vector3(6, 0, 0), at.Ref.Translation);
		}).InStage(Stage.Last).Build();
		var root = SpawnRoot(app, path);
		app.GetWorld().Set(root, Transform.FromXYZ(5, 0, 0));
		UpdateUntil(app, () => seen > 0);
		for (var i = 0; i < 3; i++)
			app.Update();

		var world = app.GetWorld();
		var entities = world.Get<WorldInstance>(root).Entities;
		Assert.Equal((1, 2), (seen, entities.Count));
		Assert.Equal(root, world.GetParent(entities[1]));
		Assert.Equal(entities[1], world.GetParent(entities[2]));
		Assert.Equal(1, app.GetResource<Weather>().Rain);
		Assert.Equal([1, 2], HealthOf(app));

		world.Delete(root);
		app.Update();
		Assert.Empty(HealthOf(app));
		Assert.Empty(Errors);
	}

	[Theory]
	[InlineData(ThreadingMode.Single)]
	[InlineData(ThreadingMode.Multi)]
	public void RootsSpawnTheirFileAnewWhenItWasReadAgain(ThreadingMode mode)
	{
		WriteFile("house.scn", House);
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 7 }, "DynamicWorldRoot": { "World": "house.scn" } } } ] }""");
		var app = NewApp(mode);
		var server = app.GetResource<AssetServer>();
		var (house, town) = (SpawnRoot(app, "house.scn"), SpawnRoot(app, "town.scn"));
		var files = server.Load<DynamicWorld>("town.scn");
		UpdateUntil(app, () => HealthOf(app).Count == 5);
		// What a file names it needs.
		Assert.True(server.IsLoadedWithDependencies(files));
		var own = app.GetWorld().Entity().Set(new Health { Value = 100 }).ID;
		app.GetWorld().AddChild(house, own);

		WriteFile("house.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 3 } } } ] }""");
		Assert.True(server.Reload("house.scn"));
		UpdateUntil(app, () => HealthOf(app).Count == 4);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Equal([3, 3, 7, 100], HealthOf(app));
		Assert.Equal(house, app.GetWorld().GetParent(app.GetWorld().Get<WorldInstance>(house).Entities[1]));
		Assert.Empty(Errors);

		// A damaged one changes nothing.
		var before = app.GetWorld().Get<WorldInstance>(house).Entities[1];
		WriteFile("house.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Valu": 4 } } } ] }""");
		server.Reload("house.scn");
		UpdateUntil(app, () => Errors.Count > 0);
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Single(Errors);
		Assert.Equal([3, 3, 7, 100], HealthOf(app));
		Assert.Equal(before, app.GetWorld().Get<WorldInstance>(house).Entities[1]);
	}

	// The outer one replaces the entity that the inner one is below, in the frame in which that spawns too.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ARootBelowAnotherLeavesNothingWhenBothFilesAreReadAgain(bool innerFirst)
	{
		const string One = """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 1 } } } ] }""";
		WriteFile("a.scn", One);
		WriteFile("b.scn", One);
		var app = NewApp();
		var (world, server) = (app.GetWorld(), app.GetResource<AssetServer>());
		var first = SpawnRoot(app, innerFirst ? "b.scn" : "a.scn");
		var second = SpawnRoot(app, innerFirst ? "a.scn" : "b.scn");
		var (outer, inner) = innerFirst ? (second, first) : (first, second);
		// With the same components: then the query finds them in this order.
		world.AddChild(world.Entity().ID, first);
		app.Update();
		app.Update();
		world.AddChild(world.Get<WorldInstance>(outer).Entities[1], inner);
		if (outer == second)
			world.AddChild(world.Entity().ID, outer);
		server.Reload("a.scn");
		server.Reload("b.scn");
		app.Update();
		app.Update();
		Assert.False(world.Exists(inner));
		Assert.Equal([1], HealthOf(app));
		Assert.Empty(Errors);
	}

	[Fact]
	public void ARootWithoutATransformGetsOne()
	{
		var app = NewApp();
		var root = SpawnRoot(app, "none.scn");
		app.Update();
		Assert.Equal(new Transform(), app.GetWorld().Get<Transform>(root));
	}

	[Fact]
	public void AnotherHandleReplacesTheInstance()
	{
		WriteFile("a.scn", House);
		WriteFile("b.scn", """{ "entities": [ { "id": 9, "components": { "Health": { "Value": 9 } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "a.scn");
		app.Update();
		app.GetWorld().Get<DynamicWorldRoot>(root).World = app.GetResource<AssetServer>().Load<DynamicWorld>("b.scn");
		app.Update();
		Assert.Equal([9], HealthOf(app));
		app.GetWorld().Unset<DynamicWorldRoot>(root);
		app.Update();
		Assert.Equal([9], HealthOf(app));
		Assert.Empty(Errors);
	}

	[Fact]
	public void ADamagedFileSpawnsNothingAndIsReportedOnce()
	{
		WriteFile("a.scn", House.Replace("\"Saved\"", "\"Safed\""));
		var app = NewApp();
		var root = SpawnRoot(app, "a.scn");
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Contains("a.scn could not be loaded: entities[1] has the component 'Safed'", Assert.Single(Errors));
		Assert.False(app.GetWorld().Has<WorldInstance>(root));
		Assert.Empty(HealthOf(app));
		Assert.False(app.HasResource<Weather>());
	}

	[Fact]
	public void AFileThatIsTooLargeIsNotRead()
	{
		WriteFile("a.scn", House);
		var app = NewApp(most: 50);
		SpawnRoot(app, "a.scn");
		app.Update();
		Assert.Contains("more than 50 are not read", Assert.Single(Errors));
	}

	[Fact]
	public void AFileInsideOfItselfEnds()
	{
		static string With(string path) => $$"""{ "entities": [ { "id": 1, "components": { "Health": {}, "DynamicWorldRoot": { "World": "{{path}}" } } } ] }""";
		WriteFile("a.scn", With("b.scn"));
		WriteFile("b.scn", With("a.scn"));
		var app = NewApp();
		SpawnRoot(app, "a.scn");
		for (var i = 0; i < 10; i++)
			app.Update();
		Assert.Equal(2, HealthOf(app).Count);
		Assert.Contains("a.scn could not be spawned: It is not spawned inside of itself.", Assert.Single(Errors));
	}

	// The root brings them again, those of an instance in it as well.
	[Fact]
	public void WhatAnInstanceSpawnedIsNotSavedTwice()
	{
		WriteFile("house.scn", House);
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 3 }, "DynamicWorldRoot": { "World": "house.scn" } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "town.scn");
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Equal([1, 2, 3], HealthOf(app));

		List<ulong> all = [root];
		foreach (var (entity, _) in app.GetWorld().Query<Data<Health>>())
			all.Add(entity.Ref);
		var saved = Take(app, [.. all]).Build();
		var (other, entities) = Move(saved);
		Assert.Single(entities);
		for (var i = 0; i < 3; i++)
			other.Update();
		Assert.Equal([1, 2, 3], HealthOf(other));

		// Without the root they are entities like others.
		var whole = new DynamicWorldBuilder(RegistryOf(app)).DenyComponent<DynamicWorldRoot>().ExtractEntities([.. all]).Build();
		(other, entities) = Move(whole);
		Assert.Equal(4, entities.Count);
		other.Update();
		Assert.Equal([1, 2, 3], HealthOf(other));
	}

	[Fact]
	public void AWarmFrameAllocatesNothing()
	{
		WriteFile("a.scn", House);
		var app = NewApp();
		SpawnRoot(app, "a.scn");
		for (var i = 0; i < 50; i++)
			app.Update();
		var least = long.MaxValue;
		for (var round = 0; round < 5 && least > 0; round++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 0; i < 100; i++)
				app.Update();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}
		Assert.Equal(0, least);
	}

	[Fact]
	public void NothingIsAmbiguous()
	{
		var app = NewApp();
		app.Update();
		Assert.Empty(app.FindAmbiguities());
	}

	/// <summary>Saves the root and all with a health, and gives the health of all that is there after it was loaded in another app.</summary>
	private List<int> SaveAndLoad(App app, ulong root, out DynamicWorld scene)
	{
		List<ulong> all = [root];
		foreach (var (entity, _) in app.GetWorld().Query<Data<Health>>())
			all.Add(entity.Ref);
		scene = Take(app, [.. all]).Build();
		var other = Move(scene).App;
		for (var i = 0; i < 4; i++)
			other.Update();
		return HealthOf(other);
	}

	private (App App, ulong Root) NewHouse()
	{
		WriteFile("a.scn", House);
		WriteFile("b.scn", """{ "entities": [ { "id": 9, "components": { "Health": { "Value": 9 } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "a.scn");
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
		return (app, root);
	}

	[Fact]
	public void AnInstanceWhoseRootHasNoHandleIsSaved()
	{
		var (app, root) = NewHouse();
		app.GetWorld().Get<DynamicWorldRoot>(root).World = default;
		app.Update();
		Assert.Equal([1, 2], SaveAndLoad(app, root, out _));
	}

	[Fact]
	public void AnInstanceWhoseRootHasAMissingFileIsSaved()
	{
		var (app, root) = NewHouse();
		app.GetWorld().Get<DynamicWorldRoot>(root).World = app.GetResource<AssetServer>().Load<DynamicWorld>("none.scn");
		app.Update();
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
		Assert.Equal([1, 2], SaveAndLoad(app, root, out _));
	}

	[Fact]
	public void AnInstanceWhoseFileWasUnloadedIsSaved()
	{
		var (app, root) = NewHouse();
		app.GetResource<AssetServer>().Unload(app.GetWorld().Get<DynamicWorldRoot>(root).World);
		app.Update();
		Assert.Equal([1, 2], SaveAndLoad(app, root, out var scene));
		Assert.Contains("is saved as none", Assert.Single(scene.Warnings));
	}

	[Fact]
	public void AnInstanceOfWhatWasMadeInCodeIsSaved()
	{
		var app = NewApp();
		var root = app.GetWorld().Entity().ID;
		app.GetWorld().Set(root, new DynamicWorldRoot { World = app.GetResource<Assets<DynamicWorld>>().Add(Read(app, House)) });
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
		Assert.Equal([1, 2], SaveAndLoad(app, root, out var scene));
		Assert.Contains("is saved as none", Assert.Single(scene.Warnings));
	}

	// Saved while the other file is on its way: that takes the place of the old instance after loading, as it would have here, and only if it can be read.
	[Theory]
	[InlineData("b.scn", new[] { 9 })]
	[InlineData("none.scn", new[] { 1, 2 })]
	public void AnInstanceThatIsAboutToBeReplacedIsSavedAsThat(string path, int[] after)
	{
		var (app, root) = NewHouse();
		app.GetWorld().Get<DynamicWorldRoot>(root).World = app.GetResource<AssetServer>().Load<DynamicWorld>(path);
		Assert.Equal(LoadState.Loading, app.GetResource<AssetServer>().GetLoadState(app.GetWorld().Get<DynamicWorldRoot>(root).World));
		Assert.Equal(after, SaveAndLoad(app, root, out _));
	}

	public enum Change { Unloads, Removes, Clears, NamesAMissingFile }

	// What the file of the town brings again is not saved, whatever the game has done to the root in it: or there would be one house more with each round.
	[Theory]
	[InlineData(Change.Unloads)]
	[InlineData(Change.Removes)]
	[InlineData(Change.Clears)]
	[InlineData(Change.NamesAMissingFile)]
	public void AnInstanceInAnInstanceIsNotDoubledBySaving(Change change)
	{
		// Written in another way, but the same file.
		WriteFile("houses/house.scn", House);
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 3 }, "DynamicWorldRoot": { "World": "./houses/../houses/house.scn" } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "town.scn");
		for (var round = 0; round < 4; round++)
		{
			for (var i = 0; i < 4; i++)
				app.Update();
			Assert.Equal([1, 2, 3], HealthOf(app));
			var (world, server) = (app.GetWorld(), app.GetResource<AssetServer>());
			var inner = world.Get<WorldInstance>(root).Entities[1];
			ref var handle = ref world.Get<DynamicWorldRoot>(inner).World;
			var house = handle;
			if (change == Change.Unloads)
				Assert.True(server.Unload(house));
			else if (change == Change.Removes)
				world.Unset<DynamicWorldRoot>(inner);
			else
				handle = change == Change.Clears ? default : server.Load<DynamicWorld>("none.scn");
			app.Update();
			Assert.Equal([1, 2, 3], HealthOf(app));

			var scene = Take(app, EveryOne(app, root)).Build();
			Assert.Empty(scene.Warnings);
			// Saving does not load it again.
			if (change == Change.Unloads)
				Assert.Equal(LoadState.NotLoaded, server.GetLoadState(house));
			(app, var entities) = Move(scene);
			root = Assert.Single(entities).Value;
		}
	}

	private static ulong[] EveryOne(App app, ulong root)
	{
		List<ulong> all = [root];
		foreach (var (entity, _) in app.GetWorld().Query<Data<Health>>())
			all.Add(entity.Ref);
		return [.. all];
	}

	// Added by the game, or in the place of the one of the file: it is saved, once, and stays one.
	[Theory]
	[InlineData(false, new[] { 1, 2, 3, 9 })]
	[InlineData(true, new[] { 1, 2, 3, 9 })]
	public void AHouseThatTheGameHasPutInATownStaysOne(bool replaces, int[] after)
	{
		WriteFile("house.scn", House);
		WriteFile("b.scn", """{ "entities": [ { "id": 9, "components": { "Health": { "Value": 9 } } } ] }""");
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 3 }, "DynamicWorldRoot": { "World": "house.scn" } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "town.scn");
		app.Update();
		app.Update();
		var world = app.GetWorld();
		var place = replaces ? world.Get<WorldInstance>(root).Entities[1] : world.Entity().ID;
		world.Set(place, new DynamicWorldRoot { World = app.GetResource<AssetServer>().Load<DynamicWorld>("b.scn") });
		if (!replaces)
			world.AddChild(world.Get<WorldInstance>(root).Entities[1], place);
		app.Update();
		Assert.Equal(replaces ? [3, 9] : [1, 2, 3, 9], HealthOf(app));
		var all = replaces ? EveryOne(app, root) : [.. EveryOne(app, root), place];
		for (var round = 0; round < 4; round++)
		{
			var (next, entities) = Move(Take(app, all).Build());
			app = next;
			for (var i = 0; i < 4; i++)
				app.Update();
			Assert.Equal(after, HealthOf(app));
			// Those of the file, and of them all that is in it by now.
			all = [.. entities.Values, .. EveryOne(app, entities[1])];
		}
	}

	// The file of the town brings a place of its own again, with its house. What the moved one has spawned is in no file that is named.
	[Theory]
	[InlineData(false, new[] { 1, 2, 3, 9 })]
	[InlineData(true, new[] { 9 })]
	public void WhatARootThatWasMovedOutOfItsInstanceHasSpawnedIsSaved(bool isTownGone, int[] after)
	{
		WriteFile("house.scn", House);
		WriteFile("b.scn", """{ "entities": [ { "id": 9, "components": { "Health": { "Value": 9 } } } ] }""");
		WriteFile("town.scn", """{ "entities": [ { "id": 2, "components": { "Health": { "Value": 3 } } }, { "id": 1, "parent": 2, "components": { "DynamicWorldRoot": { "World": "house.scn" } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "town.scn");
		app.Update();
		app.Update();
		var world = app.GetWorld();
		var place = world.Get<WorldInstance>(root).Entities[1];
		world.RemoveChild(place);
		world.Get<DynamicWorldRoot>(place).World = app.GetResource<AssetServer>().Load<DynamicWorld>("b.scn");
		app.Update();
		Assert.Equal([3, 9], HealthOf(app));
		if (isTownGone)
		{
			world.Delete(root);
			// Some of these get the ids of the town again.
			for (var i = 0; i < 20; i++)
				SpawnRoot(app, "none.scn");
			app.Update();
			root = place;
		}
		var scene = Take(app, [place, .. EveryOne(app, root)]).Build();
		Assert.Equal(isTownGone ? 0 : 1, scene.Warnings.Count);
		app = Move(scene).App;
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Equal(after, HealthOf(app));
	}

	// The city names the town and not the other way round, so this ends, wherever the game puts it.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ACityBelowATownHasItsTown(bool isMovedLater)
	{
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 3 } } } ] }""");
		WriteFile("city.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 10 }, "DynamicWorldRoot": { "World": "town.scn" } } } ] }""");
		var app = NewApp();
		var (town, city) = (SpawnRoot(app, "town.scn"), SpawnRoot(app, "city.scn"));
		for (var i = 0; i < 6; i++)
		{
			if (i == (isMovedLater ? 3 : 0))
				app.GetWorld().AddChild(town, city);
			app.Update();
		}
		Assert.Equal([3, 3, 10], HealthOf(app));
		for (var round = 0; round < 3; round++)
		{
			var scene = Take(app, [town, city, .. EveryOne(app, town)]).Build();
			Assert.Empty(scene.Warnings);
			(app, var entities) = Move(scene);
			(town, city) = (entities[1], entities[2]);
			for (var i = 0; i < 4; i++)
				app.Update();
			Assert.Equal([3, 3, 10], HealthOf(app));
			Assert.Equal(town, app.GetWorld().GetParent(city));
		}
		Assert.Empty(Errors);
	}

	// The game may give a root of a file the file that this one is of. That is its own doing, and ends.
	[Fact]
	public void AFileThatTheGameHasPutInItselfIsSpawned()
	{
		var (app, root) = NewHouse();
		var world = app.GetWorld();
		world.Set(world.Get<WorldInstance>(root).Entities[1], world.Get<DynamicWorldRoot>(root));
		for (var i = 0; i < 5; i++)
			app.Update();
		Assert.Equal([1, 1, 2, 2], HealthOf(app));
		Assert.Empty(Errors);
	}

	[Theory]
	[InlineData("a.scn", 1)]
	[InlineData("b.scn", 2)]
	public void AFileThatNamesItselfEndsAlsoWhenTheGameMovesTheRoots(string inner, int count)
	{
		static string With(string path) => $$"""{ "entities": [ { "id": 1, "components": { "Health": {}, "DynamicWorldRoot": { "World": "{{path}}" }, "WorldInstance": { "Entities": [] } } } ] }""";
		WriteFile("a.scn", With(inner));
		WriteFile("b.scn", With("a.scn"));
		var app = NewApp();
		app.AddObserver<OnInsert<WorldInstance>>(ready => app.GetWorld().RemoveChild(ready.Component.Entities[1]));
		SpawnRoot(app, "a.scn");
		for (var i = 0; i < 30; i++)
			app.Update();
		Assert.Equal(count, HealthOf(app).Count);
		Assert.Contains("a.scn could not be spawned: It is not spawned inside of itself.", Assert.Single(Errors));
	}

	// Both have something to spawn in the same frame, and the inner one goes with it.
	// Whichever comes first: that depends on their archetypes, so the inner one may be made to look like the outer one.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ARootThatIsReplacedSpawnsNothingMore(bool isInnerLast)
	{
		WriteFile("house.scn", House);
		WriteFile("b.scn", """{ "entities": [ { "id": 9, "components": { "Health": { "Value": 9 } } } ] }""");
		WriteFile("town.scn", """{ "entities": [ { "id": 1, "components": { "DynamicWorldRoot": { "World": "b.scn" } } } ] }""");
		var app = NewApp();
		var root = SpawnRoot(app, "town.scn");
		var world = app.GetWorld();
		var server = app.GetResource<AssetServer>();
		var (house, other) = (server.Load<DynamicWorld>("house.scn"), server.Load<DynamicWorld>("b.scn"));
		app.Update();
		app.Update();
		var inner = world.Get<WorldInstance>(root).Entities[1];
		if (isInnerLast)
			world.RemoveChild(inner);
		world.Get<DynamicWorldRoot>(inner).World = house;
		world.Get<DynamicWorldRoot>(root).World = other;
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Equal([9], HealthOf(app));
		Assert.Empty(Errors);
	}

	[Fact]
	public void ARootThatWasThereBeforeThePluginSpawns()
	{
		WriteFile("a.scn", House);
		var app = new App(ThreadingMode.Single);
		app.AddPlugin(new AssetPlugin { FilePath = Folder });
		app.RegisterType("Health", TestJson.Default.Health).RegisterType("Saved", TestJson.Default.Saved).RegisterResourceType("Weather", TestJson.Default.Weather);
		app.RegisterAssetLoader(path => DynamicWorld.FromFile(path, RegistryOf(app)), "scn");
		var root = SpawnRoot(app, "a.scn");
		app.Update();
		app.AddPlugin(new WorldSerializationPlugin());
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
	}

	// The file of the house knows nothing of the shed, so it does not bring it back.
	[Fact]
	public void AnInstanceThatTheGameHasPutInAnotherIsSaved()
	{
		var (app, root) = NewHouse();
		app.GetWorld().Set(app.GetWorld().Get<WorldInstance>(root).Entities[1], new DynamicWorldRoot { World = app.GetResource<AssetServer>().Load<DynamicWorld>("b.scn") });
		app.Update();
		Assert.Equal([1, 2, 9], HealthOf(app));
		Assert.Equal([1, 2, 9], SaveAndLoad(app, root, out var scene));
		Assert.Contains("is saved without a parent", Assert.Single(scene.Warnings));
		// The same with one more in it, which its file brings: that is in the savegame by its root alone.
		WriteFile("c.scn", """{ "entities": [ { "id": 1, "components": { "Health": { "Value": 10 }, "DynamicWorldRoot": { "World": "b.scn" } } } ] }""");
		app.GetWorld().Set(app.GetWorld().Get<WorldInstance>(root).Entities[1], new DynamicWorldRoot { World = app.GetResource<AssetServer>().Load<DynamicWorld>("c.scn") });
		app.Update();
		app.Update();
		Assert.Equal([1, 2, 9, 10], HealthOf(app));
		Assert.Equal([1, 2, 9, 10], SaveAndLoad(app, root, out scene));
	}

	// A file may name any of its entities there, the root itself too.
	[Fact]
	public void ARootThatReplacesItselfLeavesNothing()
	{
		WriteFile("a.scn", House);
		var app = NewApp();
		app.GetResource<AssetServer>().Load<DynamicWorld>("a.scn");
		app.Update();
		Spawn(app, Read(app, """{ "entities": [ { "id": 1, "components": { "DynamicWorldRoot": { "World": "a.scn" }, "WorldInstance": { "Entities": [ 1, 1, 0 ] } } } ] }"""));
		for (var i = 0; i < 3; i++)
			app.Update();
		Assert.Empty(HealthOf(app));
		Assert.Empty(Errors);
		Spawn(app, Read(app, """{ "entities": [ { "id": 1, "components": { "DynamicWorldRoot": { "World": "a.scn" }, "WorldInstance": { "Entities": null } } } ] }"""));
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
	}

	// Its Transform was in the space of the house.
	[Fact]
	public void WhatTheGameHasPutInAnInstanceIsSavedWithAWarning()
	{
		var (app, root) = NewHouse();
		var world = app.GetWorld();
		var (chair, lamp) = (world.Entity().ID, world.Entity().ID);
		world.Set(chair, new Health { Value = 7 });
		world.Set(lamp, new Health { Value = 8 });
		world.AddChild(world.Get<WorldInstance>(root).Entities[2], chair);
		world.AddChild(root, lamp);
		Assert.Equal([1, 2, 7, 8], SaveAndLoad(app, root, out var scene));
		Assert.Equal($"The entity {chair} is saved without a parent, as that belongs to an instance and comes with its file: its Transform is one of the world now. Put it below the root.",
			Assert.Single(scene.Warnings));
		// It does not matter whether the parent was asked for.
		Assert.Equal(scene.Warnings, Take(app, root, chair).Build().Warnings);
	}

	// As in Bevy.
	[Fact]
	public void InsertingTheSameHandleSpawnsItAnew()
	{
		var (app, root) = NewHouse();
		var world = app.GetWorld();
		var before = world.Get<WorldInstance>(root).Entities[1];
		world.Get<Health>(before).Value = 50;
		app.Update();
		Assert.Equal([2, 50], HealthOf(app));
		world.Set(root, world.Get<DynamicWorldRoot>(root));
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
		Assert.False(world.Exists(before));
		Assert.NotEqual(before, world.Get<WorldInstance>(root).Entities[1]);
	}

	[Fact]
	public void WithoutItsWorldInstanceARootDoesNotSpawnTwice()
	{
		var (app, root) = NewHouse();
		var world = app.GetWorld();
		world.Unset<WorldInstance>(root);
		app.Update();
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
		Assert.Equal([1, 2], SaveAndLoad(app, root, out _));
		world.Set(root, world.Get<DynamicWorldRoot>(root));
		app.Update();
		Assert.Equal([1, 2], HealthOf(app));
	}

	// The system ran before that of the plugin, and its commands have not when that looks for roots.
	[Fact]
	public void ARootThatIsDespawnedInTheSameStageLeavesNothing()
	{
		WriteFile("a.scn", House);
		var app = new App(ThreadingMode.Single);
		var root = 0ul;
		app.AddStage(WorldSerializationPlugin.SpawnScene).After(Stage.Update).Before(Stage.PostUpdate);
		app.AddSystem((Commands commands) =>
		{
			if (root != 0)
				commands.Entity(root).Despawn();
		}).InStage(WorldSerializationPlugin.SpawnScene).Build();
		app.SetErrorHandler((_, error) => Errors.Add(error.Message));
		app.AddPlugin(new AssetPlugin { FilePath = Folder });
		app.AddPlugin(new WorldSerializationPlugin());
		app.RegisterType("Health", TestJson.Default.Health).RegisterType("Saved", TestJson.Default.Saved).RegisterResourceType("Weather", TestJson.Default.Weather);
		root = SpawnRoot(app, "a.scn");
		app.Update();
		app.Update();
		Assert.False(app.GetWorld().Exists(root));
		Assert.Empty(HealthOf(app));
		Assert.Empty(Errors);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AFileThatNamesItselfEnds(bool isWithoutRoot)
	{
		WriteFile("a.scn", """{ "entities": [ { "id": 1, "components": { "Health": {}, "DynamicWorldRoot": { "World": "a.scn" } } } ] }""");
		var app = NewApp();
		if (isWithoutRoot)
			Spawn(app, Read(app, File.ReadAllText(Path.Combine(Folder, "a.scn"))));
		else
			SpawnRoot(app, "a.scn");
		for (var i = 0; i < 30; i++)
			app.Update();
		Assert.Equal(isWithoutRoot ? 2 : 1, HealthOf(app).Count);
		Assert.Contains("a.scn could not be spawned: It is not spawned inside of itself.", Assert.Single(Errors));
	}

	[Fact]
	public void FilesInFilesHaveALimit()
	{
		for (var i = 0; i < 30; i++)
			WriteFile($"{i}.scn", i == 29 ? "{}" : $$"""{ "entities": [ { "id": 1, "components": { "Health": {}, "DynamicWorldRoot": { "World": "{{i + 1}}.scn" } } } ] }""");
		var app = NewApp();
		SpawnRoot(app, "0.scn");
		for (var i = 0; i < 40; i++)
			app.Update();
		Assert.Equal(16, HealthOf(app).Count);
		Assert.Contains("16.scn could not be spawned: It is in 16 others, one in the other, and more are not spawned.", Assert.Single(Errors));
	}
}
