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
}
