namespace TinyEcs.Bevy.Scene.Tests;

public class DynamicWorldTests : SceneHarness
{
	private static ulong Entity(App app) => app.GetWorld().Entity().ID;

	[Fact]
	public void ComponentsComeBackInAnotherWorld()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var one = Entity(app);
		world.Set(one, new Health { Value = 3, Max = 10 });
		world.Set(one, new Saved());
		world.Set(one, new Ammo(7));
		world.Set(one, new Inventory { Items = ["sword", "é \"quoted\""] });
		world.Set(one, new Unknown { Value = 1 });
		world.Set(one, new Transform { Translation = new(1.1f, float.PositiveInfinity, -3), Rotation = Quaternion.CreateFromYawPitchRoll(1, 2, 3) });

		var scene = Take(app, one).Build();
		Assert.Empty(scene.Warnings);
		var (other, entities) = Move(scene);
		var (there, copy) = (other.GetWorld(), Assert.Single(entities).Value);
		Assert.Equal((3, 10), (there.Get<Health>(copy).Value, there.Get<Health>(copy).Max));
		Assert.True(there.Has<Saved>(copy));
		Assert.Equal(7, there.Get<Ammo>(copy).Count);
		Assert.Equal(["sword", "é \"quoted\""], there.Get<Inventory>(copy).Items);
		Assert.False(there.Has<Unknown>(copy));
		Assert.Equal(world.Get<Transform>(one), there.Get<Transform>(copy));
		Assert.Empty(Errors);
	}

	[Fact]
	public void TheTextIsAsTheDocsSay()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var (parent, child) = (Entity(app), Entity(app));
		world.Set(parent, new Health { Value = 1, Max = 2 });
		world.Set(child, new Ammo(4));
		world.Set(child, new Saved());
		world.AddChild(parent, child);
		app.AddResource(new Weather { Rain = 0.5f });
		var text = Take(app, child, parent).ExtractResources().Build().Serialize();
		Assert.Equal("""
			{
				"resources": {
					"Weather": {"Rain":0.5}
				},
				"entities": [
					{
						"id": 1,
						"components": {
							"Health": {"Value":1,"Max":2}
						}
					},
					{
						"id": 2,
						"parent": 1,
						"components": {
							"Ammo": {"Count":4},
							"Saved": {}
						}
					}
				]
			}
			""".ReplaceLineEndings("\n"), text);
		Assert.Equal(text, Read(app, text).Serialize());
	}

	[Fact]
	public void TheHierarchyKeepsItsOrder()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var all = Enumerable.Range(0, 6).Select(_ => Entity(app)).ToArray();
		for (var i = 0; i < all.Length; i++)
			world.Set(all[i], new Health { Value = i });
		// 0 has 3, 1 and 5; 1 has 4 and 2. The parent of 0 is not taken.
		world.AddChild(Entity(app), all[0]);
		foreach (var (parent, child) in new[] { (0, 3), (0, 1), (0, 5), (1, 4), (1, 2) })
			world.AddChild(all[parent], all[child]);

		var (other, _) = Move(Take(app, all).Build());
		Assert.Equal("0(3 1(4 2) 5)", TreeOf(other.GetWorld()));
	}

	private static string TreeOf(World world)
	{
		foreach (var (entity, _) in world.Query<Data<Health>>())
		{
			if (world.GetParent(entity.Ref) == 0)
				return Of(entity.Ref);
		}
		return "";

		string Of(ulong entity)
		{
			var name = $"{world.Get<Health>(entity).Value}";
			if (!world.Has<Children>(entity))
				return name;
			List<string> children = [];
			foreach (var child in world.Get<Children>(entity))
				children.Add(Of(child));
			return $"{name}({string.Join(' ', children)})";
		}
	}

	[Fact]
	public void EntitiesInComponentsAreThoseOfTheNewWorld()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var (turret, enemy, stranger) = (Entity(app), Entity(app), Entity(app));
		world.Set(turret, new Turret { Target = enemy, Seen = [turret, stranger, 0, enemy] });
		app.AddResource(new Score { Points = 5, Leader = enemy });

		var scene = Take(app, turret, enemy).ExtractResources().Build();
		Assert.Contains($"it names the entity {stranger}", Assert.Single(scene.Warnings));
		// Those of the game are as they were.
		Assert.Equal([turret, stranger, 0, enemy], world.Get<Turret>(turret).Seen!);
		Assert.Equal(enemy, app.GetResource<Score>().Leader);

		var other = NewApp();
		for (var i = 0; i < 50; i++)
			Entity(other);
		var entities = Spawn(other, Read(other, scene.Serialize()));
		var copy = other.GetWorld().Get<Turret>(entities[1]);
		Assert.Equal(entities[2], copy.Target);
		Assert.Equal([entities[1], 0, 0, entities[2]], copy.Seen!);
		Assert.Equal((5, entities[2]), (other.GetResource<Score>().Points, other.GetResource<Score>().Leader));
	}

	// Each instance has lists of its own, and what the game does to them later is not in the scene.
	[Fact]
	public void NothingIsSharedWithTheGameOrBetweenInstances()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var one = Entity(app);
		world.Set(one, new Inventory { Items = ["a"] });
		var scene = Take(app, one).Build();
		world.Get<Inventory>(one).Items.Add("b");
		var first = Spawn(app, scene)[1];
		world.Get<Inventory>(first).Items.Add("c");
		var second = Spawn(app, scene)[1];
		Assert.NotEqual(first, second);
		Assert.Equal(["a"], world.Get<Inventory>(second).Items);
	}

	[Fact]
	public void FilterSaysWhatIsTaken()
	{
		var app = NewApp();
		var world = app.GetWorld();
		var (one, two, three) = (Entity(app), Entity(app), Entity(app));
		foreach (var entity in new[] { one, two, three })
		{
			world.Set(entity, new Health());
			world.Set(entity, new Ammo(1));
			world.Set(entity, new Saved());
		}
		app.AddResource(new Weather());
		app.AddResource(new Score());
		var text = new DynamicWorldBuilder(RegistryOf(app))
			.DenyComponent<Health>().ExtractEntity(one)
			.DenyAllComponents().AllowComponent<Health>().ExtractEntities(two, one)
			.AllowAllComponents().ExtractEntity(three)
			.DenyAllResources().AllowResource<Weather>().ExtractResources()
			.Build().Serialize();
		using var json = JsonDocument.Parse(text);
		string[] Names(JsonElement of) => [.. of.EnumerateObject().Select(property => property.Name)];
		Assert.Equal(["Weather"], Names(json.RootElement.GetProperty("resources")));
		Assert.Equal([["Ammo", "Saved"], ["Health"], ["Ammo", "Health", "Saved"]],
			json.RootElement.GetProperty("entities").EnumerateArray().Select(entity => Names(entity.GetProperty("components"))));
	}

	[Fact]
	public void AnEntityThatIsGoneIsNotTaken()
	{
		var app = NewApp();
		var one = Entity(app);
		app.GetWorld().Delete(one);
		Assert.Throws<ArgumentException>(() => Take(app, one));
	}

	[Fact]
	public void HandlesAreThePathsOfTheirFiles()
	{
		WriteFile("pictures/tree.pic", "a tree");
		var app = NewApp();
		var server = app.GetResource<AssetServer>();
		var one = Entity(app);
		app.GetWorld().Set(one, new Look { Picture = server.Load<Picture>("pictures/tree.pic"), Other = app.GetResource<Assets<Picture>>().Add(new Picture()) });
		var scene = Take(app, one).Build();
		Assert.Contains("its handle of a Picture is saved as none", Assert.Single(scene.Warnings));

		var (other, entities) = Move(scene);
		other.Update();
		var look = other.GetWorld().Get<Look>(entities[1]);
		Assert.True(other.GetResource<Assets<Picture>>().TryGet(look.Picture, out var picture));
		Assert.Equal("a tree", picture.Text);
		Assert.True(look.Other is null || look.Other == default(Handle<Picture>));
	}

	// Of a file that was unloaded, a new instance has the new handle.
	[Fact]
	public void SpawningLoadsWhatWasUnloaded()
	{
		WriteFile("a.pic", "a");
		var app = NewApp();
		var scene = Read(app, """{ "entities": [ { "id": 1, "components": { "Look": { "Picture": "a.pic" } } } ] }""");
		app.Update();
		var pictures = app.GetResource<Assets<Picture>>();
		Assert.Equal(1, pictures.Count);
		app.GetResource<AssetServer>().Unload(app.GetResource<AssetServer>().Load<Picture>("a.pic"));
		var entity = Spawn(app, scene)[1];
		app.Update();
		Assert.True(pictures.TryGet(app.GetWorld().Get<Look>(entity).Picture, out _));
	}

	[Fact]
	public void TimersGoOnWhereTheyWere()
	{
		var app = NewApp();
		var one = Entity(app);
		var skill = new Skill { Cooldown = Time.Timer.FromSeconds(3, TimerMode.Repeating), Mood = Mood.Angry, Aim = new(1, 2, 3) };
		skill.Cooldown.Tick(TimeSpan.FromSeconds(4));
		skill.Used.Tick(TimeSpan.FromSeconds(9));
		skill.Used.Pause();
		app.GetWorld().Set(one, skill);
		var (other, entities) = Move(Take(app, one).Build());
		ref var copy = ref other.GetWorld().Get<Skill>(entities[1]);
		Assert.Equal((TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimerMode.Repeating, false), (copy.Cooldown.Duration, copy.Cooldown.Elapsed, copy.Cooldown.Mode, copy.Cooldown.JustFinished));
		Assert.Equal((TimeSpan.FromSeconds(9), true), (copy.Used.Elapsed, copy.Used.IsPaused));
		Assert.Equal((Mood.Angry, new Vector3(1, 2, 3)), (copy.Mood, copy.Aim));
		Assert.True(copy.Cooldown.Tick(TimeSpan.FromSeconds(2)).JustFinished);
	}

	[Fact]
	public void ATimerThatHasFinishedStaysSo()
	{
		var timer = Time.Timer.FromSeconds(1, TimerMode.Once);
		timer.Tick(TimeSpan.FromSeconds(5));
		var copy = TimerData.ToTimer(TimerData.Of(timer));
		Assert.Equal((true, false, timer.Elapsed), (copy.IsFinished, copy.JustFinished, copy.Elapsed));
		Assert.False(copy.Tick(TimeSpan.FromSeconds(1)).JustFinished);

		timer.Duration = TimeSpan.FromSeconds(9);
		copy = TimerData.ToTimer(TimerData.Of(timer));
		Assert.Equal((true, timer.Duration), (copy.IsFinished, copy.Duration));
		timer = new Time.Timer(TimeSpan.Zero, TimerMode.Once);
		Assert.Equal(timer, TimerData.ToTimer(TimerData.Of(timer)));
	}

	[Fact]
	public void PrivateFieldsNeedAConverter()
	{
		var app = NewApp();
		var one = Entity(app);
		app.GetWorld().Set(one, new Wallet { Secret = Secret.Of(1234) });
		app.RegisterType("Wallet", TestJson.Default.Wallet);
		var error = Assert.Throws<InvalidOperationException>(() => Take(app, one).Build());
		Assert.Contains($"The entity {one}, Wallet: Nothing of Secret would be written", error.Message);

		app.RegisterConverter(TestJson.Default.Int32, (Secret secret) => secret.Code(), Secret.Of);
		var text = Take(app, one).Build().Serialize();
		Assert.Contains("""{"Secret":1234}""", text);
		Assert.Equal(1234, app.GetWorld().Get<Wallet>(Spawn(app, Read(app, text))[1]).Secret.Code());
	}

	[Fact]
	public void AHandleOfAnUnknownTypeIsAnError()
	{
		var app = new App(ThreadingMode.Single);
		app.RegisterType("Look", TestJson.Default.Look);
		var one = Entity(app);
		app.GetWorld().Set(one, new Look());
		Assert.Contains("a handle of Picture: call RegisterAssetType", Assert.Throws<InvalidOperationException>(() => Take(app, one).Build()).Message);
	}

	[Fact]
	public void ANameBelongsToOneType()
	{
		var app = NewApp();
		app.RegisterType("Health", TestJson.Default.Health);
		Assert.Throws<ArgumentException>(() => app.RegisterType("Health", TestJson.Default.Secret));
		Assert.Throws<ArgumentException>(() => app.RegisterType("Life", TestJson.Default.Health));
	}

	[Fact]
	public void WhatIsTooDeepIsNotWritten()
	{
		var app = NewApp();
		var one = Entity(app);
		static Tree Deep(int levels) => levels == 0 ? new() : new() { Branches = [Deep(levels - 1)] };
		app.GetWorld().Set(one, Deep(31));
		Read(app, Take(app, one).Build().Serialize());
		app.GetWorld().Set(one, Deep(40));
		Assert.Contains("Tree: ", Assert.Throws<InvalidOperationException>(() => Take(app, one).Build()).Message);
	}

	[Fact]
	public void RequiredComponentsAreAddedAndObserversSeeAll()
	{
		var app = NewApp();
		app.RequireComponent<Health, Ammo>(() => new Ammo(9));
		app.RequireComponent<Health, Saved>();
		var seen = "";
		app.AddObserver<OnAdd<Health>>(added => seen = $"{added.Component.Value} {app.GetWorld().Has<Transform>(added.EntityId)} {app.GetWorld().GetParent(added.EntityId) != 0}");
		var entities = Spawn(app, Read(app, """
			{ "entities": [
				{ "id": 7, "parent": 2, "components": { "Health": { "Value": 5 }, "Ammo": { "Count": 1 }, "Transform": {} } },
				{ "id": 2 }
			] }
			"""));
		Assert.Equal("5 True True", seen);
		var world = app.GetWorld();
		Assert.Equal(1, world.Get<Ammo>(entities[7]).Count);
		Assert.True(world.Has<Saved>(entities[7]));
		// What is not in the file is as `new Transform()` has it.
		Assert.Equal(new Transform(), world.Get<Transform>(entities[7]));
		Assert.Equal(entities[2], world.GetParent(entities[7]));
	}

	private static string With(string component) => $$"""{ "entities": [ { "id": 1 }, { "id": 4, "components": { {{component}} } } ] }""";

	[Theory]
	[InlineData("", "The JSON is damaged")]
	[InlineData("{", "The JSON is damaged")]
	[InlineData("[]", "The file is no object")]
	[InlineData("null", "The file is no object")]
	[InlineData("{ \"enemies\": [] }", "The file has 'enemies'")]
	[InlineData("{ \"a\\ud800\": [] }", "The JSON is damaged")]
	[InlineData("{ \"entities\": [], \"entities\": [] }", "The JSON is damaged")]
	[InlineData("{ \"entities\": {} }", "entities is no array")]
	[InlineData("{ \"entities\": [ 5 ] }", "entities[0] is no object")]
	[InlineData("{ \"entities\": [ {} ] }", "entities[0] has no id")]
	[InlineData("{ \"entities\": [ { \"id\": 0 } ] }", "entities[0].id is no whole number")]
	[InlineData("{ \"entities\": [ { \"id\": 1.5 } ] }", "entities[0].id is no whole number")]
	[InlineData("{ \"entities\": [ { \"id\": 99999999999 } ] }", "entities[0].id is no whole number")]
	[InlineData("{ \"entities\": [ { \"id\": \"1\" } ] }", "entities[0].id is no whole number")]
	[InlineData("{ \"entities\": [ { \"id\": 1 }, { \"id\": 1 } ] }", "Two entities have the id 1")]
	[InlineData("{ \"entities\": [ { \"id\": 1, \"name\": 1 } ] }", "entities[0] has 'name'")]
	[InlineData("{ \"entities\": [ { \"id\": 1, \"parent\": 2 } ] }", "The entity 1 has the parent 2, which is not in the file")]
	[InlineData("{ \"entities\": [ { \"id\": 1, \"parent\": 1 } ] }", "The entity 1 is below itself")]
	[InlineData("{ \"entities\": [ { \"id\": 3, \"parent\": 1 }, { \"id\": 1, \"parent\": 2 }, { \"id\": 2, \"parent\": 1 } ] }", "is below itself")]
	[InlineData("{ \"entities\": [ { \"id\": 1, \"components\": [] } ] }", "entities[0] is no object")]
	[InlineData("{ \"resources\": { \"Health\": {} } }", "resources has the resource 'Health', which is not registered")]
	[InlineData("{ \"resources\": { \"Score\": null } }", "resources, Score: ")]
	[InlineData("{ \"resources\": { \"Score\": { \"Leader\": 3 } } }", "resources, Score: It names the entity 3")]
	public void ADamagedFileSaysWhereItIs(string json, string message)
	{
		var error = Assert.Throws<InvalidDataException>(() => Read(NewApp(), json));
		Assert.Contains(message, error.Message);
	}

	[Theory]
	[InlineData("\"Helth\": {}", "entities[1] has the component 'Helth', which is not registered")]
	[InlineData("\"Health\": {}, \"Health\": {}", "The JSON is damaged")]
	[InlineData("\"Health\": null", "The entity 4, Health: ")]
	[InlineData("\"Health\": 5", "The entity 4, Health: ")]
	[InlineData("\"Health\": { \"Value\": \"many\" }", "$.Value")]
	[InlineData("\"Health\": { \"Valu\": 1 }", "'Valu'")]
	[InlineData("\"Ammo\": { \"IsEmpty\": true }", "'IsEmpty'")]
	[InlineData("\"Trap\": { \"Step\": -1 }", "The entity 4, Trap: A step is not below 0.")]
	[InlineData("\"Skill\": { \"Cooldown\": { \"Duration\": \"-00:00:01\" } }", "The entity 4, Skill: ")]
	[InlineData("\"Turret\": { \"Target\": 2 }", "The entity 4, Turret: It names the entity 2")]
	[InlineData("\"Turret\": { \"Target\": 4294967297 }", "It names the entity 4294967297")]
	[InlineData("\"Look\": { \"Picture\": 5 }", "The entity 4, Look: ")]
	[InlineData("\"Look\": { \"Picture\": \"\\ud800\" }", "The entity 4, Look: ")]
	public void ADamagedComponentSaysWhereItIs(string component, string message)
	{
		var app = NewApp();
		var before = app.GetWorld().EntityCount;
		var error = Assert.Throws<InvalidDataException>(() => Read(app, With(component)));
		Assert.Contains(message, error.Message);
		Assert.Equal(before, app.GetWorld().EntityCount);
	}

	[Fact]
	public void SizeAndDepthHaveLimits()
	{
		var app = NewApp(most: 100);
		Read(app, "{}".PadRight(100));
		Assert.Contains("more than 100", Assert.Throws<InvalidDataException>(() => Read(app, "{}".PadRight(101))).Message);
		Assert.Contains("more than 100", Assert.Throws<InvalidDataException>(() => Read(app, $$"""{"{{new string('é', 60)}}":1}""")).Message);
		Assert.Throws<ArgumentOutOfRangeException>(() => NewApp(most: 0));

		var deep = string.Concat(Enumerable.Repeat("{\"Branches\":[", 5000)) + string.Concat(Enumerable.Repeat("]}", 5000));
		Assert.Contains("The JSON is damaged", Assert.Throws<InvalidDataException>(() => Read(NewApp(), With($"\"Tree\": {deep}"))).Message);
	}

	// A chain and a crowd: neither overflows the stack nor takes long.
	[Fact]
	public void ManyEntities()
	{
		const int Count = 50_000;
		var app = NewApp();
		var chain = $"{{ \"entities\": [ {string.Join(",", Enumerable.Range(1, Count).Select(id => id < Count ? $"{{\"id\":{id},\"parent\":{id + 1}}}" : $"{{\"id\":{id}}}"))} ] }}";
		var entities = Spawn(app, Read(app, chain));
		Assert.Equal(entities[Count], app.GetWorld().GetParent(entities[Count - 1]));
		Assert.Equal(Count, JsonDocument.Parse(Take(app, [.. entities.Values]).Build().Serialize()).RootElement.GetProperty("entities").GetArrayLength());

		var crowd = $"{{ \"entities\": [ {string.Join(",", Enumerable.Range(1, Count).Select(id => id > 1 ? $"{{\"id\":{id},\"parent\":1}}" : $"{{\"id\":{id}}}"))} ] }}";
		var scene = Read(app, crowd);
		Assert.Equal(scene.Serialize(), Take(app, [.. Spawn(app, scene).Values]).Build().Serialize());
	}

	// A converter that changes its mind after the check: all is read before the first entity is made.
	[Fact]
	public void NothingIsHalfSpawned()
	{
		var app = NewApp();
		var isBroken = false;
		app.RegisterConverter(TestJson.Default.Int32, (Secret secret) => secret.Code(), code => isBroken ? throw new FormatException("broken") : Secret.Of(code));
		app.RegisterType("Wallet", TestJson.Default.Wallet);
		var scene = Read(app, """{ "resources": { "Weather": {} }, "entities": [ { "id": 1, "components": { "Health": {} } }, { "id": 2, "components": { "Wallet": { "Secret": 1 } } } ] }""");
		app.Update();
		isBroken = true;
		var before = app.GetWorld().EntityCount;
		Exception? thrown = null;
		app.AddSystem((Commands commands) => { thrown ??= Record.Exception(() => scene.WriteToWorld(commands)); }).InStage(Stage.Update).Build();
		app.Update();
		Assert.Contains("The entity 2, Wallet: broken", Assert.IsType<InvalidDataException>(thrown).Message);
		Assert.Equal(before, app.GetWorld().EntityCount);
		Assert.False(app.HasResource<Weather>());
	}

	// The same for what maps the entities, which runs when their new ids are known.
	[Fact]
	public void NothingIsLeftWhenAnEntityCannotBeMapped()
	{
		var app = NewApp();
		var isBroken = false;
		app.RegisterType("Turret", TestJson.Default.Turret, (turret, map) => isBroken ? throw new FormatException("broken") : turret);
		var scene = Read(app, """{ "resources": { "Weather": {} }, "entities": [ { "id": 1, "components": { "Health": {} } }, { "id": 2, "components": { "Turret": {} } } ] }""");
		app.Update();
		isBroken = true;
		var inserted = 0;
		app.AddObserver<OnInsert<Health>>(_ => inserted++);
		var before = app.GetWorld().EntityCount;
		Exception? thrown = null;
		app.AddSystem((Commands commands) => { thrown ??= Record.Exception(() => scene.WriteToWorld(commands)); }).InStage(Stage.Update).Build();
		app.Update();
		Assert.Contains("The entity 2, Turret: broken", Assert.IsType<InvalidDataException>(thrown).Message);
		Assert.Equal((before, 0), (app.GetWorld().EntityCount, inserted));
		Assert.False(app.HasResource<Weather>());
	}

	// Or a savegame that cannot be read takes the place of the last good one.
	[Fact]
	public void WhatIsTooLargeToBeReadIsNotWritten()
	{
		var app = NewApp(most: 200);
		var one = Entity(app);
		app.GetWorld().Set(one, new Inventory { Items = ["a"] });
		Read(app, Take(app, one).Build().Serialize());
		app.GetWorld().Set(one, new Inventory { Items = [new string('é', 100)] });
		var scene = Take(app, one).Build();
		Assert.Contains("and more than 200 are not read", Assert.Throws<InvalidDataException>(scene.Serialize).Message);
	}

	// 64 levels are written and read; and those behind a converter count too.
	[Fact]
	public void WhatIsAsDeepAsItMayBeIsRead()
	{
		var app = NewApp();
		app.RegisterConverter(TestJson.Default.NestData, (Nest nest) => new NestData { Inner = nest.Get() }, data => Nest.Of(data.Inner));
		app.RegisterType("Nest", TestJson.Default.Nest);
		var one = Entity(app);
		static Tree Deep(int levels) => new() { Branches = levels == 0 ? [] : [Deep(levels - 1)] };
		app.GetWorld().Set(one, Deep(31));
		Read(app, Take(app, one).Build().Serialize());

		app.GetWorld().Unset<Tree>(one);
		var refused = 0;
		for (var levels = 1; levels < 200; levels++)
		{
			var nest = Nest.Of(null);
			for (var i = 0; i < levels; i++)
				nest = Nest.Of([nest]);
			app.GetWorld().Set(one, nest);
			string text;
			try
			{
				text = Take(app, one).Build().Serialize();
			}
			catch (InvalidOperationException)
			{
				refused++;
				continue;
			}
			Read(app, text);
		}
		Assert.NotEqual(0, refused);
	}

	// It is found while saving, and the game is told; but the rest is worth more than nothing.
	[Fact]
	public void WhatCannotBeReadBackDoesNotStopTheSave()
	{
		var app = NewApp();
		app.RegisterConverter(TestJson.Default.Int32, (Picky picky) => picky.Value, value => value < 0 ? throw new FormatException("below 0") : new Picky { Value = value });
		app.RegisterType("Picky", TestJson.Default.Picky);
		var one = Entity(app);
		app.GetWorld().Set(one, new Picky { Value = -1 });
		app.GetWorld().Set(one, new Health { Value = 3 });
		var scene = Take(app, one).Build();
		Assert.Equal($"The entity {one}, Picky: it cannot be read back, nor can what is saved with it: below 0", Assert.Single(scene.Warnings));
		Assert.Contains("\"Picky\": -1", scene.Serialize());
	}

	// Each only once, however many entities have it.
	[Theory]
	[InlineData(typeof(Sealed), "its Seed does not come back: a member needs a public setter or a parameter of the constructor")]
	[InlineData(typeof(Closed), "its Level does not come back")]
	[InlineData(typeof(Bag), "its Items does not come back")]
	// Nothing without reflection finds a private field, so nothing is said.
	[InlineData(typeof(Half), null)]
	[InlineData(typeof(Quiet), null)]
	[InlineData(typeof(Holder), "its Notes does not come back")]
	[InlineData(typeof(Computed), null)]
	[InlineData(typeof(Skill), null)]
	public void WhatIsLostIsReportedOnce(Type type, string? warning)
	{
		var app = NewApp();
		app.RegisterType("Sealed", TestJson.Default.Sealed).RegisterType("Closed", TestJson.Default.Closed).RegisterType("Half", TestJson.Default.Half)
			.RegisterType("Holder", TestJson.Default.Holder).RegisterType("Computed", TestJson.Default.Computed)
			.RegisterType("Quiet", TestJson.Default.Quiet).RegisterType("Bag", TestJson.Default.Bag);
		var (world, all) = (app.GetWorld(), new[] { Entity(app), Entity(app), Entity(app) });
		foreach (var one in all)
		{
			if (type == typeof(Sealed))
				world.Set(one, new Sealed(3) { Value = 1 });
			else if (type == typeof(Closed))
				world.Set(one, Closed.Of(3));
			else if (type == typeof(Half))
				world.Set(one, Half.Of(3));
			else if (type == typeof(Quiet))
				world.Set(one, Quiet.Of(3));
			else if (type == typeof(Bag))
			{
				var bag = new Bag();
				bag.Items.Add("a");
				world.Set(one, bag);
			}
			else if (type == typeof(Holder))
				world.Set(one, new Holder(["a"]) { Items = ["b"] });
			else if (type == typeof(Computed))
				world.Set(one, new Computed { Value = 5, Rest = float.NaN });
			else
			{
				var skill = new Skill { Cooldown = Time.Timer.FromSeconds(1, TimerMode.Repeating) };
				skill.Cooldown.Tick(TimeSpan.FromSeconds(1));
				world.Set(one, skill);
			}
		}
		// The first has nothing to lose.
		if (type == typeof(Bag))
			world.Set(all[0], new Bag());
		var warnings = Take(app, all).Build().Warnings;
		if (warning is null)
			Assert.Empty(warnings);
		else
			Assert.Contains($"{type.Name}: {warning}", Assert.Single(warnings));
	}
}
