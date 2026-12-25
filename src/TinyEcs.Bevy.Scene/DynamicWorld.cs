using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TinyEcs.Bevy.Scene;

/// <summary>
/// Entities with their components, and resources, taken out of a world: a savegame, a level, a prefab. A <see cref="DynamicWorldBuilder"/> makes one of what is in the world, and
/// <see cref="Deserialize"/> or an <see cref="AssetServer"/> of a file. It does not change, and may be spawned many times: each time everything in it is made anew.
/// </summary>
public sealed class DynamicWorld
{
	internal readonly record struct Entry(RegisteredType Type, JsonElement Json);

	/// <param name="Id">In the file, from 1.</param>
	/// <param name="Parent">0 when it has none.</param>
	/// <param name="Components">Each type once.</param>
	internal readonly record struct Entity(int Id, int Parent, Entry[] Components);

	private readonly TypeRegistry _registry;
	private readonly Entry[] _resources;
	/// <summary>Those of one parent are in the order of its children.</summary>
	private readonly Entity[] _entities;

	internal DynamicWorld(TypeRegistry registry, Entry[] resources, Entity[] entities, IReadOnlyList<string> warnings)
		=> (_registry, _resources, _entities, Warnings) = (registry, resources, entities, warnings);

	/// <summary>What the <see cref="DynamicWorldBuilder"/> could not take along as it is: assets that no file has, entities that are named but not in it or that lose their parent, and members that are not written. Empty for what was read from a file.</summary>
	public IReadOnlyList<string> Warnings { get; }

	/// <summary>Writes it as JSON, for <see cref="Deserialize"/> and for a file that ends in ".scn" or ".json".</summary>
	/// <exception cref="InvalidDataException">It is larger than what is read again.</exception>
	public string Serialize()
	{
		var buffer = new ArrayBufferWriter<byte>();
		using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true, IndentCharacter = '\t', IndentSize = 1, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
		{
			writer.WriteStartObject();
			Write(writer, "resources", _resources);
			writer.WriteStartArray("entities");
			foreach (var entity in _entities)
			{
				writer.WriteStartObject();
				writer.WriteNumber("id", entity.Id);
				if (entity.Parent != 0)
					writer.WriteNumber("parent", entity.Parent);
				Write(writer, "components", entity.Components);
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
			writer.WriteEndObject();
		}
		CheckSize(buffer.WrittenCount, _registry);
		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	private static void Write(Utf8JsonWriter writer, string name, Entry[] entries)
	{
		writer.WriteStartObject(name);
		foreach (var (type, json) in entries)
		{
			writer.WritePropertyName(type.Name);
			writer.WriteRawValue(JsonMarshal.GetRawUtf8Value(json), skipInputValidation: true);
		}
		writer.WriteEndObject();
	}

	/// <summary>Reads what <see cref="Serialize"/> has written, or a hand. All of it is checked, and the files that it names begin to load.</summary>
	/// <param name="json">The text.</param>
	/// <param name="registry">Of the app that it will be spawned in.</param>
	/// <exception cref="InvalidDataException">It is damaged, too large or too deep, or has a component or resource that is not registered. The message says where.</exception>
	public static DynamicWorld Deserialize(string json, TypeRegistry registry)
	{
		ArgumentNullException.ThrowIfNull(json);
		ArgumentNullException.ThrowIfNull(registry);
		// So a text that is too large is not copied first.
		CheckSize(json.Length, registry);
		return Read(Encoding.UTF8.GetBytes(json), registry);
	}

	internal static DynamicWorld FromFile(string path, TypeRegistry registry)
	{
		using var file = File.OpenRead(path);
		CheckSize(file.Length, registry);
		var bytes = new byte[file.Length];
		file.ReadExactly(bytes);
		return Read(bytes, registry);
	}

	private static void CheckSize(long size, TypeRegistry registry)
	{
		if (size > registry.MaxFileSize)
			throw new InvalidDataException($"It has {size} bytes, and more than {registry.MaxFileSize} are not read: see {nameof(WorldSerializationPlugin)}.{nameof(WorldSerializationPlugin.MaxFileSize)}.");
	}

	private static DynamicWorld Read(ReadOnlyMemory<byte> utf8, TypeRegistry registry)
	{
		CheckSize(utf8.Length, registry);
		if (utf8.Span.StartsWith(Encoding.UTF8.Preamble))
			utf8 = utf8[Encoding.UTF8.Preamble.Length..];
		JsonElement root;
		try
		{
			// Not disposed: the elements stay, and the memory is that of this array. What is around a component is 5 deep.
			root = JsonDocument.Parse(utf8, new() { MaxDepth = TypeRegistry.MaxDepth + 5, AllowDuplicateProperties = false }).RootElement;
		}
		// The second is for a name that is no text.
		catch (Exception e) when (e is JsonException or InvalidOperationException)
		{
			throw new InvalidDataException($"The JSON is damaged: {e.Message}", e);
		}

		Entry[] resources = [];
		List<Entity> entities = [];
		foreach (var property in Of(root, JsonValueKind.Object, "The file").EnumerateObject())
		{
			switch (property.Name)
			{
				case "resources":
					resources = ReadEntries(property.Value, registry.Resources, "resources");
					break;
				case "entities":
					foreach (var item in Of(property.Value, JsonValueKind.Array, "entities").EnumerateArray())
						entities.Add(ReadEntity(item, registry, $"entities[{entities.Count}]"));
					break;
				default:
					throw new InvalidDataException($"The file has '{property.Name}', and only 'resources' and 'entities' are known.");
			}
		}

		var world = new DynamicWorld(registry, resources, [.. entities], []);
		world.CheckParents();
		world.CheckValues();
		world.CleanRoots();
		return world;
	}

	/// <summary>The files that a <see cref="DynamicWorldRoot"/> in it names, by the entities that were spawned; null when there is none.</summary>
	internal Dictionary<ulong, string>? RootsIn(IReadOnlyDictionary<int, ulong> spawned)
	{
		Dictionary<ulong, string>? roots = null;
		foreach (var entity in _entities)
		{
			foreach (var (type, json) in entity.Components)
			{
				if (type.Type == typeof(DynamicWorldRoot) && json.TryGetProperty(nameof(DynamicWorldRoot.World), out var path) && path.GetString() is { } file)
					(roots ??= []).Add(spawned[entity.Id], file);
			}
		}
		return roots;
	}

	/// <summary>Writes each path of a <see cref="DynamicWorldRoot"/> as <see cref="AssetServer.GetPath"/> does, so that those of the same file are equal.</summary>
	private void CleanRoots()
	{
		foreach (var entity in _entities)
		{
			foreach (ref var entry in entity.Components.AsSpan())
			{
				if (entry.Type is ComponentType<DynamicWorldRoot> root)
					entry = entry with { Json = root.Of(root.Parse(entry.Json)).ToJson(id => id) };
			}
		}
	}

	private static JsonElement Of(JsonElement json, JsonValueKind kind, string place)
		=> json.ValueKind == kind ? json : throw new InvalidDataException($"{place} is no {(kind == JsonValueKind.Array ? "array" : "object")}.");

	private static Entity ReadEntity(JsonElement json, TypeRegistry registry, string place)
	{
		var (id, parent) = (0, 0);
		Entry[] components = [];
		foreach (var property in Of(json, JsonValueKind.Object, place).EnumerateObject())
		{
			switch (property.Name)
			{
				case "id":
					id = ReadId(property.Value, $"{place}.id");
					break;
				case "parent":
					parent = ReadId(property.Value, $"{place}.parent");
					break;
				case "components":
					components = ReadEntries(property.Value, registry.Components, place);
					break;
				default:
					throw new InvalidDataException($"{place} has '{property.Name}', and only 'id', 'parent' and 'components' are known.");
			}
		}
		return id > 0 ? new(id, parent, components) : throw new InvalidDataException($"{place} has no id.");
	}

	private static int ReadId(JsonElement json, string place)
		=> json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out var id) && id > 0 ? id : throw new InvalidDataException($"{place} is no whole number from 1 to {int.MaxValue}.");

	private static Entry[] ReadEntries(JsonElement json, TypeRegistry.Table types, string place)
	{
		List<Entry> entries = [];
		foreach (var property in Of(json, JsonValueKind.Object, place).EnumerateObject())
		{
			if (!types.ByName.TryGetValue(property.Name, out var type))
				throw new InvalidDataException($"{place} has the {types.Kind} '{property.Name}', which is not registered.");
			entries.Add(new(type, property.Value));
		}
		return [.. entries];
	}

	private void CheckParents()
	{
		Dictionary<int, int> parents = [];
		foreach (var entity in _entities)
		{
			if (!parents.TryAdd(entity.Id, entity.Parent))
				throw new InvalidDataException($"Two entities have the id {entity.Id}.");
		}
		// Those that lead to a root. Each entity is walked over once.
		HashSet<int> good = [0];
		List<int> way = [];
		foreach (var entity in _entities)
		{
			way.Clear();
			for (var id = entity.Id; !good.Contains(id); way.Add(id), id = parents[id])
			{
				if (!parents.ContainsKey(id))
					throw new InvalidDataException($"The entity {way[^1]} has the parent {id}, which is not in the file.");
				if (way.Count > parents.Count)
					throw new InvalidDataException($"The entity {entity.Id} is below itself.");
			}
			good.UnionWith(way);
		}
	}

	private void CheckValues()
	{
		var ids = _entities.Select(entity => entity.Id).ToHashSet();
		var values = ReadValues(out var resources);
		ulong Check(ulong id) => id == 0 || id <= int.MaxValue && ids.Contains((int)id) ? id : throw new InvalidDataException($"It names the entity {id}, which is not in the file.");
		MapValues(resources, values, Check);
	}

	private void MapValues(SceneValue[] resources, SceneValue[][] values, Func<ulong, ulong> map)
	{
		foreach (var value in resources)
			Within("resources", value.Type, value, value => { value.Map(map); return 0; });
		for (var i = 0; i < _entities.Length; i++)
		{
			foreach (var value in values[i])
				Within($"The entity {_entities[i].Id}", value.Type, value, value => { value.Map(map); return 0; });
		}
	}

	private SceneValue[][] ReadValues(out SceneValue[] resources)
	{
		resources = [.. _resources.Select(entry => Within("resources", entry.Type, entry, entry => entry.Type.Read(entry.Json)))];
		var values = new SceneValue[_entities.Length][];
		for (var i = 0; i < values.Length; i++)
		{
			var (id, _, components) = _entities[i];
			values[i] = [.. components.Select(entry => Within($"The entity {id}", entry.Type, entry, entry => entry.Type.Read(entry.Json)))];
		}
		return values;
	}

	// A converter or a constructor of the game may throw anything for what it cannot use.
	private static TResult Within<T, TResult>(string place, RegisteredType type, T value, Func<T, TResult> work)
	{
		try
		{
			return work(value);
		}
		catch (Exception e)
		{
			throw new InvalidDataException($"{place}, {type.Name}: {e.Message}", e);
		}
	}

	/// <summary>
	/// Spawns the entities, and puts the resources in the place of those that are there. The components are there with the next flush of commands, all of them at once. When it
	/// throws, nothing of it is left.
	/// </summary>
	/// <param name="commands">Of the system.</param>
	/// <returns>The new entities, by their ids in the file.</returns>
	/// <exception cref="InvalidDataException">A value that could be read before cannot be read now, as when a converter of the game depends on something else.</exception>
	public IReadOnlyDictionary<int, ulong> WriteToWorld(Commands commands) => WriteToWorld(commands, 0);

	/// <param name="commands">Of the system.</param>
	/// <param name="root">The parent of those that have none; 0 for none.</param>
	internal IReadOnlyDictionary<int, ulong> WriteToWorld(Commands commands, ulong root)
	{
		ArgumentNullException.ThrowIfNull(commands);
		var values = ReadValues(out var resources);

		// The ids first, as any component may name any entity.
		var entities = new Dictionary<int, ulong>(_entities.Length);
		foreach (var entity in _entities)
			entities.Add(entity.Id, commands.Spawn().Id);
		ulong Map(ulong id) => id == 0 ? 0 : entities[(int)id];
		try
		{
			MapValues(resources, values, Map);
		}
		catch (InvalidDataException)
		{
			foreach (var id in entities.Values)
				commands.Entity(id).Despawn();
			throw;
		}

		for (var i = 0; i < _entities.Length; i++)
		{
			foreach (var value in values[i])
				value.Insert(commands, entities[_entities[i].Id]);
		}
		foreach (var (id, parent, _) in _entities)
		{
			if (parent != 0 || root != 0)
				commands.AddChild(parent != 0 ? entities[parent] : root, entities[id]);
		}
		foreach (var value in resources)
			value.Insert(commands, 0);
		return entities;
	}
}
