using TinyEcs.Bevy.Gltf;
using TinyEcs.Bevy.Pbr;
using TinyEcs.Bevy.Render;

namespace TinyEcs.Bevy.Scene.Tests;

/// <summary>The examples of docs/scene.md. Change them there too.</summary>
public class DocExamples : SceneHarness
{
	internal struct Health { public int Value; }
	internal struct Saved;
	internal class Score { public int Points; }
	internal struct Turret { public ulong Target; }
	internal struct Model { public Handle<Gltf.Gltf> File; }
	private struct HasModel;
	internal struct Money { private int _cents; public readonly int Cents => _cents; public static Money FromCents(int cents) => new() { _cents = cents }; }
	internal struct Purse { public Money Money; }

	private App NewGame()
	{
		var app = new App(ThreadingMode.Single);
		app.SetErrorHandler((_, error) => Errors.Add(error.Message));
		app.AddPlugin(new AssetPlugin { FilePath = Folder });
		app.AddPlugin(new WorldSerializationPlugin());
		app.RegisterPbrTypes();
		app.RegisterType("game.Health", GameJson.Default.Health);
		app.RegisterType("game.Saved", GameJson.Default.Saved);
		app.RegisterResourceType("game.Score", GameJson.Default.Score);
		return app;
	}

	private static List<int> HealthOf(App app)
	{
		List<int> all = [];
		foreach (var (_, health) in app.GetWorld().Query<Data<Health>>())
			all.Add(health.Ref.Value);
		return all;
	}

	[Fact]
	public void QuickStart()
	{
		var path = Path.Combine(Folder, "save.scn");
		var app = NewGame();
		var (wantsToSave, wantsToLoad) = (true, false);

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
				Errors.Add(warning);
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
				Errors.Add($"The savegame is damaged. {e.Message}");
				return;
			}
			foreach (var (entities, _) in old)
			{
				foreach (var entity in entities)
					commands.Entity(entity.ID).Despawn();
			}
			scene.WriteToWorld(commands);
		})
		.InStage(Stage.Update).RunIf(_ => wantsToLoad).Build();

		var world = app.GetWorld();
		app.AddResource(new Score { Points = 100 });
		var hero = world.Entity().ID;
		world.Set(hero, new Health { Value = 10 });
		world.Set(hero, new Saved());
		app.Update();

		app.GetResource<Score>().Points = 0;
		world.Get<Health>(hero).Value = 1;
		(wantsToSave, wantsToLoad) = (false, true);
		app.Update();
		Assert.Equal([10], HealthOf(app));
		Assert.False(world.Exists(hero));
		Assert.Equal(100, app.GetResource<Score>().Points);
		Assert.Empty(Errors);

		File.WriteAllText(path, "{");
		app.Update();
		Assert.Equal([10], HealthOf(app));
		Assert.StartsWith("The savegame is damaged. The JSON is damaged", Assert.Single(Errors));
	}

	// The file of "The file", as a house.
	[Fact]
	public void LevelsAndPrefabs()
	{
		WriteFile("house.scn", """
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
			""");
		var app = NewGame();
		List<string> lines = [];
		app.AddSystem((Commands commands, Res<AssetServer> server) =>
		{
			var house = server.Value.Load<DynamicWorld>("house.scn");
			commands.Spawn().Insert(new DynamicWorldRoot { World = house }).Insert(Transform.FromXYZ(-5, 0, 0));
			commands.Spawn().Insert(new DynamicWorldRoot { World = house }).Insert(Transform.FromXYZ(5, 0, 0))
				.Observe<OnInsert<WorldInstance>>(ready =>
					lines.Add($"The second house is there, with {ready.Component.Entities.Count} entities"));
		})
		.InStage(Stage.Startup).Build();
		app.Update();
		app.Update();
		Assert.Equal(["The second house is there, with 2 entities"], lines);
		Assert.Equal([10, 10], HealthOf(app));
		Assert.Equal(100, app.GetResource<Score>().Points);
		foreach (var (_, light) in app.GetWorld().Query<Data<PointLight>>())
			Assert.Equal(new PointLight { Intensity = 500000, Color = Color.Srgb(1, 0.8f, 0.6f) }, light.Ref);
		Assert.Empty(Errors);
	}

	[Fact]
	public void ConvertersAndEntities()
	{
		var app = NewGame();
		app.RegisterConverter(GameJson.Default.Int32, (Money money) => money.Cents, Money.FromCents);
		app.RegisterType("game.Purse", GameJson.Default.Purse);
		app.RegisterType("game.Turret", GameJson.Default.Turret, (turret, map) =>
		{
			turret.Target = map(turret.Target);
			return turret;
		});
		var world = app.GetWorld();
		var one = world.Entity().ID;
		world.Set(one, new Turret { Target = one });
		world.Set(one, new Purse { Money = Money.FromCents(250) });
		var copy = Spawn(app, Read(app, Take(app, one).Build().Serialize()))[1];
		Assert.Equal((copy, 250), (world.Get<Turret>(copy).Target, world.Get<Purse>(copy).Money.Cents));
	}

	[Fact]
	public void Models()
	{
		WriteFile("tree.gltf", """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [ 0 ] } ], "nodes": [ { "name": "Trunk" } ] }""");
		var app = NewGame();
		// In a game the PbrPlugin adds these.
		app.AddResource(new Assets<Image>()).AddResource(new Assets<Mesh>()).AddResource(new Assets<StandardMaterial>());
		app.AddPlugin(new GltfPlugin());

		app.RegisterAssetType<Gltf.Gltf>();
		app.RegisterType("game.Model", GameJson.Default.Model);

		app.AddSystem((Query<Data<Read<Model>>, Without<HasModel>> models, Res<Assets<Gltf.Gltf>> files, Commands commands) =>
		{
			foreach (var (entity, model) in models)
			{
				if (files.Value.TryGet(model.Ref.Value.File, out var file))
					commands.Entity(entity.Ref).Insert(new HasModel()).AddChild(file.Spawn(commands));
			}
		})
		.InStage(Stage.Update).Build();

		var one = Spawn(app, Read(app, """{ "entities": [ { "id": 1, "components": { "game.Model": { "File": "tree.gltf" } } } ] }"""))[1];
		for (var i = 0; i < 3; i++)
			app.Update();
		var world = app.GetWorld();
		var names = 0;
		foreach (var (node, name) in world.Query<Data<GltfName>>())
		{
			names++;
			Assert.Equal("Trunk", name.Ref.Value);
			Assert.Equal(one, world.GetParent(world.GetParent(node.Ref)));
		}
		Assert.Equal(1, names);
		var scene = Take(app, one).Build();
		Assert.Contains("""{"File":"tree.gltf"}""", scene.Serialize());
		Assert.Empty(scene.Warnings);
		Assert.Empty(Errors);
	}

	private App NewGameWithModels()
	{
		var app = NewGame();
		app.AddResource(new Assets<Image>()).AddResource(new Assets<Mesh>()).AddResource(new Assets<StandardMaterial>());
		app.AddPlugin(new GltfPlugin());
		app.RegisterGltfTypes();
		return app;
	}

	private static List<string> NamesOf(App app)
	{
		List<string> all = [];
		foreach (var (node, name) in app.GetWorld().Query<Data<GltfName>>())
			all.Add($"{name.Ref.Value} below {app.GetWorld().GetParent(node.Ref) != 0}");
		return all;
	}

	private static ulong[] All(App app)
	{
		List<ulong> all = [];
		foreach (var (entity, _) in app.GetWorld().Query<Data<Transform>>())
			all.Add(entity.Ref);
		return [.. all];
	}

	private static int CountOf(DynamicWorld scene) => scene.Serialize().Split("\"id\"").Length - 1;

	// Everything is taken, as a savegame does: the nodes come with the file, and are not there twice.
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AModelIsSavedWithItsRoot(bool isInInstance)
	{
		WriteFile("tree.gltf", """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [ 0 ] } ], "nodes": [ { "name": "Trunk", "children": [ 1 ] }, { "name": "Crown" } ] }""");
		WriteFile("wood.scn", """{ "entities": [ { "id": 1, "components": { "GltfSceneRoot": { "Scene": "tree.gltf#Scene0" } } } ] }""");
		var app = NewGameWithModels();
		var world = app.GetWorld();
		var root = world.Entity().ID;
		var server = app.GetResource<AssetServer>();
		if (isInInstance)
			world.Set(root, new DynamicWorldRoot { World = server.Load<DynamicWorld>("wood.scn") });
		else
			world.Set(root, new GltfSceneRoot { Scene = server.Load<GltfScene>(GltfAssetLabel.Scene(0).FromAsset("tree.gltf")) });
		for (var i = 0; i < 4; i++)
			app.Update();
		Assert.Equal(["Crown below True", "Trunk below True"], NamesOf(app).Order());

		var scene = Take(app, All(app)).Build();
		Assert.Empty(scene.Warnings);
		Assert.Equal(1, CountOf(scene));
		Assert.Contains(isInInstance ? "wood.scn" : """{"Scene":"tree.gltf#Scene0"}""", scene.Serialize());
		var other = NewGameWithModels();
		Spawn(other, Read(other, scene.Serialize()));
		for (var i = 0; i < 4; i++)
			other.Update();
		Assert.Equal(["Crown below True", "Trunk below True"], NamesOf(other).Order());

		if (isInInstance)
			return;
		// Without its component they are all that there is of it.
		world.Unset<GltfSceneRoot>(root);
		Assert.Equal(3, CountOf(Take(app, All(app)).Build()));
		Assert.Empty(Errors);
	}

	[Fact]
	public void SavingLess()
	{
		var app = NewGame();
		app.AddResource(new Score()).AddResource(new ClearColor());
		var world = app.GetWorld();
		var (hero, sword) = (world.Entity().ID, world.Entity().ID);
		world.Set(hero, Visibility.Hidden);
		world.AddChild(hero, sword);
		var scene = new DynamicWorldBuilder(app.GetResource<TypeRegistry>())
			.DenyComponent<Visibility>()
			.ExtractEntities(hero, sword)
			.DenyAllResources().AllowResource<Score>()
			.ExtractResources()
			.Build();
		var text = scene.Serialize();
		Assert.DoesNotContain("Visibility", text);
		Assert.DoesNotContain("ClearColor", text);
		Assert.Contains("game.Score", text);
		Assert.Contains("\"parent\": 1", text);
	}
}

[JsonSerializable(typeof(DocExamples.Health))]
[JsonSerializable(typeof(DocExamples.Saved))]
[JsonSerializable(typeof(DocExamples.Score))]
[JsonSerializable(typeof(DocExamples.Turret))]
[JsonSerializable(typeof(DocExamples.Model))]
[JsonSerializable(typeof(DocExamples.Purse))]
[JsonSerializable(typeof(int))]
internal partial class GameJson : JsonSerializerContext;
