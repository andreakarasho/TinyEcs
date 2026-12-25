namespace TinyEcs.Bevy.Scene.Tests;

public enum Mood { Calm, Angry }

public struct Health { public int Value, Max; }
public struct Saved;
public struct Inventory { public List<string> Items; }
public struct Turret { public ulong Target; public ulong[]? Seen; }
public struct Skill { public Time.Timer Cooldown; public Time.Stopwatch Used; public Mood Mood; public Vector3? Aim; }
public struct Look { public Handle<Picture> Picture; public Handle<Picture>? Other; }
public struct Secret { private int _code; public static Secret Of(int code) => new() { _code = code }; public readonly int Code() => _code; }
public struct Wallet { public Secret Secret; }
public struct Trap { public int Step { readonly get; set => field = value < 0 ? throw new ArgumentException("A step is not below 0.") : value; } }
public struct Unknown { public int Value; }
public readonly struct Ammo
{
	public int Count { get; }
	public bool IsEmpty => Count == 0;
	[JsonConstructor] public Ammo(int count) => Count = count;
}
public struct Sealed { public int Value; public readonly int Seed; public Sealed(int seed) => Seed = seed; }
public struct Closed { public int Value; public int Level { get; private set; } public static Closed Of(int level) => new() { Level = level }; }
public struct Half { public int Value; private int _code; public static Half Of(int code) => new() { _code = code }; public override readonly string ToString() => $"{_code}"; }
public struct Holder { public List<string>? Items; public readonly List<string> Notes; public Holder(List<string> notes) => Notes = notes; }
public struct Computed { public int Value; public float Rest; public readonly bool IsLow => Value < 9; public readonly int[] Parts => [Value]; public readonly int Broken => throw new NotSupportedException(); }
public struct Quiet { public int Value; [JsonIgnore] public int Cache; [JsonIgnore] public int Level { get; private set; } public static Quiet Of(int level) => new() { Cache = level, Level = level }; }
public struct Bag { public int Value; public List<string> Items { get; } = []; public Bag() { } }
public struct Picky { public int Value; }
public struct Nest { private List<Nest>? _inner; public static Nest Of(List<Nest>? inner) => new() { _inner = inner }; public readonly List<Nest>? Get() => _inner; }
public struct NestData { public List<Nest>? Inner; }
public struct Tree { public List<Tree>? Branches; }

public sealed class Score { public int Points; public ulong Leader; }
public struct Weather { public float Rain; }
public sealed class Picture { public string Text = ""; }

[JsonSerializable(typeof(Health))]
[JsonSerializable(typeof(Saved))]
[JsonSerializable(typeof(Inventory))]
[JsonSerializable(typeof(Turret))]
[JsonSerializable(typeof(Skill))]
[JsonSerializable(typeof(Look))]
[JsonSerializable(typeof(Secret))]
[JsonSerializable(typeof(Wallet))]
[JsonSerializable(typeof(Trap))]
[JsonSerializable(typeof(Ammo))]
[JsonSerializable(typeof(Tree))]
[JsonSerializable(typeof(Sealed))]
[JsonSerializable(typeof(Closed))]
[JsonSerializable(typeof(Half))]
[JsonSerializable(typeof(Holder))]
[JsonSerializable(typeof(Computed))]
[JsonSerializable(typeof(Nest))]
[JsonSerializable(typeof(Quiet))]
[JsonSerializable(typeof(Bag))]
[JsonSerializable(typeof(Picky))]
[JsonSerializable(typeof(NestData))]
[JsonSerializable(typeof(Score))]
[JsonSerializable(typeof(Weather))]
[JsonSerializable(typeof(int))]
internal sealed partial class TestJson : JsonSerializerContext;

/// <summary>An app with a folder of files. An error that no test expects fails it.</summary>
public abstract class SceneHarness : IDisposable
{
	protected readonly string Folder = Directory.CreateTempSubdirectory("tinyecs-scenes-").FullName;
	protected readonly List<string> Errors = [];

	public virtual void Dispose() => Directory.Delete(Folder, recursive: true);

	protected void WriteFile(string name, string text)
	{
		var path = Path.Combine(Folder, name);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, text);
	}

	protected App NewApp(ThreadingMode mode = ThreadingMode.Single, int? most = null)
	{
		var app = new App(mode);
		app.SetErrorHandler((_, error) =>
		{
			lock (Errors)
				Errors.Add(error.Message);
		});
		app.AddPlugin(new AssetPlugin { FilePath = Folder });
		app.RegisterAssetLoader(path => new Picture { Text = File.ReadAllText(path) }, "pic");
		app.AddPlugin(new WorldSerializationPlugin { MaxFileSize = most });
		app.RegisterAssetType<Picture>();
		app.RegisterType("Health", TestJson.Default.Health);
		app.RegisterType("Saved", TestJson.Default.Saved);
		app.RegisterType("Inventory", TestJson.Default.Inventory);
		app.RegisterType("Turret", TestJson.Default.Turret, (turret, map) =>
		{
			turret.Target = map(turret.Target);
			for (var i = 0; i < turret.Seen?.Length; i++)
				turret.Seen[i] = map(turret.Seen[i]);
			return turret;
		});
		app.RegisterType("Skill", TestJson.Default.Skill);
		app.RegisterType("Look", TestJson.Default.Look);
		app.RegisterType("Trap", TestJson.Default.Trap);
		app.RegisterType("Ammo", TestJson.Default.Ammo);
		app.RegisterType("Tree", TestJson.Default.Tree);
		app.RegisterResourceType("Score", TestJson.Default.Score, (score, map) =>
		{
			score.Leader = map(score.Leader);
			return score;
		});
		app.RegisterResourceType("Weather", TestJson.Default.Weather);
		return app;
	}

	protected static TypeRegistry RegistryOf(App app) => app.GetResource<TypeRegistry>();
	protected static DynamicWorldBuilder Take(App app, params ReadOnlySpan<ulong> entities) => new DynamicWorldBuilder(RegistryOf(app)).ExtractEntities(entities);
	protected static DynamicWorld Read(App app, string json) => DynamicWorld.Deserialize(json, RegistryOf(app));

	/// <summary>Spawns it in the next frame.</summary>
	protected static IReadOnlyDictionary<int, ulong> Spawn(App app, DynamicWorld scene)
	{
		IReadOnlyDictionary<int, ulong>? entities = null;
		app.GetWorld();
		var isDone = false;
		app.AddSystem((Commands commands) =>
		{
			if (!isDone)
				entities = scene.WriteToWorld(commands);
			isDone = true;
		}).InStage(Stage.Update).Build();
		app.Update();
		return entities!;
	}

	/// <summary>Through text and into another app.</summary>
	protected (App App, IReadOnlyDictionary<int, ulong> Entities) Move(DynamicWorld scene)
	{
		var app = NewApp();
		return (app, Spawn(app, Read(app, scene.Serialize())));
	}

	protected static void UpdateUntil(App app, Func<bool> done)
	{
		for (var i = 0; i < 2000 && !done(); i++)
		{
			app.Update();
			Thread.Sleep(5);
		}
		Assert.True(done());
	}
}
