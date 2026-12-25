using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace TinyEcs.Bevy.Scene;

/// <summary>
/// Gives back a component or a resource whose entities went through <paramref name="map"/>: <c>(turret, map) => { turret.Target = map(turret.Target); return turret; }</c>.
/// It may change what it gets, also what is behind a reference: that is a copy.
/// </summary>
/// <param name="value">What names entities.</param>
/// <param name="map">Gives the entity that stands for one; 0, which is none, stays 0.</param>
public delegate T MapEntities<T>(T value, Func<ulong, ulong> map);

/// <summary>Tells the <see cref="TypeRegistry"/> of an app what may be in a <see cref="DynamicWorld"/>. Before or after the <see cref="WorldSerializationPlugin"/>, and before the first scene.</summary>
public static class TypeRegistryExtensions
{
	/// <summary>Lets a component be saved and spawned.</summary>
	/// <param name="app">The app.</param>
	/// <param name="name">What it is called in files. Give it a prefix of the game, as "game.Health": the engine has names like "Camera".</param>
	/// <param name="json">
	/// From a <see cref="JsonSerializerContext"/> of the game: <c>GameJson.Default.Health</c>, for a context with <c>[JsonSerializable(typeof(Health))]</c>. Public fields are written too.
	/// </param>
	/// <param name="entities">Has to be there when the component names other entities.</param>
	/// <exception cref="ArgumentException">The name belongs to another component, or the component has another name.</exception>
	public static App RegisterType<T>(this App app, string name, JsonTypeInfo<T> json, MapEntities<T>? entities = null) where T : struct
	{
		var registry = TypeRegistry.Of(app);
		registry.AddComponent(new ComponentType<T>(registry, name, json, entities), app.GetWorld().IsTag<T>());
		return app;
	}

	/// <summary>Lets a resource be saved and put back.</summary>
	/// <inheritdoc cref="RegisterType{T}"/>
	public static App RegisterResourceType<T>(this App app, string name, JsonTypeInfo<T> json, MapEntities<T>? entities = null) where T : notnull
	{
		var registry = TypeRegistry.Of(app);
		registry.Resources.Add(new ResourceType<T>(registry, name, json, entities));
		return app;
	}

	/// <summary>
	/// Lets components and resources have a <see cref="Handle{T}"/> of this type. It is written as the path that the <see cref="AssetServer"/> has loaded it from, and one that it did not load as
	/// none, with a warning in <see cref="DynamicWorld.Warnings"/>.
	/// </summary>
	public static App RegisterAssetType<T>(this App app) where T : notnull
	{
		var registry = TypeRegistry.Of(app);
		return app.RegisterConverter<Handle<T>, string?>(SceneJson.Default.String, registry.PathOf, registry.Load<T>);
	}

	/// <summary>Writes a type as another one, wherever it is in a component or a resource: for one with private fields, which would be lost.</summary>
	/// <param name="app">The app.</param>
	/// <param name="json">Of what is written.</param>
	/// <param name="to">Makes what is written.</param>
	/// <param name="from">Makes the value of what was read. It throws when it cannot: what it gets may be anything.</param>
	public static App RegisterConverter<T, TData>(this App app, JsonTypeInfo<TData> json, Func<T, TData> to, Func<TData, T> from) where T : struct
	{
		var registry = TypeRegistry.Of(app);
		registry.AddConverter(new DataConverter<T, TData>(registry, json, to, from));
		return app;
	}
}

/// <summary>Resource: what may be in a <see cref="DynamicWorld"/>, and how it is written. See <see cref="TypeRegistryExtensions"/>.</summary>
public sealed class TypeRegistry
{
	internal const int DefaultMaxFileSize = 64 << 20;
	// That of System.Text.Json.
	internal const int MaxDepth = 64;

	/// <summary>Those of one kind.</summary>
	internal sealed class Table(string kind)
	{
		public readonly string Kind = kind;
		public readonly Dictionary<string, RegisteredType> ByName = [];
		public readonly Dictionary<Type, RegisteredType> ByType = [];

		public void Add(RegisteredType type)
		{
			if (ByName.TryGetValue(type.Name, out var other) && other.Type != type.Type)
				throw new ArgumentException($"The name '{type.Name}' of the {Kind} {type.Type.Name} belongs to {other.Type.Name}.");
			if (ByType.TryGetValue(type.Type, out other) && other.Name != type.Name)
				throw new ArgumentException($"The {Kind} {type.Type.Name} is called '{other.Name}' already, and not '{type.Name}'.");
			ByName[type.Name] = type;
			ByType[type.Type] = type;
		}
	}

	internal readonly Table Components = new("component"), Resources = new("resource");
	internal int MaxFileSize = DefaultMaxFileSize;
	/// <summary>By their components.</summary>
	internal readonly Dictionary<Type, RootKind> Roots = [];

	// What a handle or an entity that cannot be written is reported to, while a thread writes.
	[ThreadStatic] internal static Action<string>? Warn;

	private readonly App _app;
	private readonly HashSet<Type> _tags = [];
	/// <summary>Members that cannot be set: they are computed, or lost.</summary>
	private readonly Dictionary<Type, List<JsonPropertyInfo>> _unset = [];
	/// <summary>By the type that they convert. The lock for the options too: loaders read on threads of their own.</summary>
	private readonly Dictionary<Type, JsonConverter> _converters = [];
	/// <summary>Those of each context, with what is added here.</summary>
	private readonly Dictionary<JsonSerializerOptions, JsonSerializerOptions> _options = [];

	private TypeRegistry(App app) => _app = app;

	internal static TypeRegistry Of(App app)
	{
		if (app.HasResource<TypeRegistry>())
			return app.GetResource<TypeRegistry>();
		app.AddResource(new TypeRegistry(app));
		app.RegisterConverter(SceneJson.Default.StopwatchData, StopwatchData.Of, StopwatchData.ToStopwatch);
		app.RegisterConverter(SceneJson.Default.TimerData, TimerData.Of, TimerData.ToTimer);
		app.RegisterType("Transform", SceneJson.Default.Transform);
		app.RegisterAssetType<DynamicWorld>();
		app.RegisterType("DynamicWorldRoot", SceneJson.Default.DynamicWorldRoot);
		app.RegisterType("WorldInstance", SceneJson.Default.RootState, (state, map) =>
		{
			state.Entities = [.. (state.Entities ?? []).Select(map)];
			return state;
		});
		var (world, registry) = (app.GetWorld(), app.GetResource<TypeRegistry>());
		registry.AddRoot<DynamicWorldRoot, RootState>(nameof(DynamicWorldRoot.World), entity => world.Get<RootState>(entity) is { Entities: { } entities } state
			? new(entities, state.Path, world.Has<DynamicWorldRoot>(entity) && world.Get<DynamicWorldRoot>(entity).World == state.World && registry.PathOf(state.World) is not null, state.Roots)
			: null, entities => new() { Entities = entities });
		return registry;
	}

	internal App App => _app;

	internal void AddComponent(RegisteredType type, bool isTag)
	{
		Components.Add(type);
		if (isTag)
			lock (_converters)
				_tags.Add(type.Type);
	}

	/// <summary>Both components are registered already.</summary>
	/// <inheritdoc cref="RootKind"/>
	internal void AddRoot<TRoot, TState>(string member, Func<ulong, Instance?> instanceOf, Func<ulong[], TState> stateWith) where TRoot : struct where TState : struct
	{
		var (world, state) = (_app.GetWorld(), (ComponentType<TState>)Components.ByType[typeof(TState)]);
		Roots[typeof(TRoot)] = new(member, typeof(TState), entity => world.Exists(entity) && world.Has<TState>(entity) ? instanceOf(entity) : null, entities => state.Of(stateWith(entities)));
	}

	internal void AddConverter<T>(JsonConverter<T> converter)
	{
		lock (_converters)
		{
			_converters[typeof(T)] = converter;
			_options.Clear();
		}
	}

	/// <summary>The same with what is added here.</summary>
	internal JsonTypeInfo<T> Resolve<T>(JsonTypeInfo<T> json)
	{
		JsonSerializerOptions? options;
		lock (_converters)
		{
			if (!_options.TryGetValue(json.Options, out options))
			{
				options = new(json.Options)
				{
					IncludeFields = true,
					UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
					NumberHandling = json.Options.NumberHandling | JsonNumberHandling.AllowNamedFloatingPointLiterals,
					Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
					MaxDepth = MaxDepth,
					TypeInfoResolver = json.Options.TypeInfoResolver?.WithAddedModifier(Check),
				};
				foreach (var converter in _converters.Values)
					options.Converters.Add(converter);
				_options.Add(json.Options, options);
			}
		}
		return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
	}

	/// <summary>Leaves out what could not be read back, and finds a type of which nothing would be left.</summary>
	private void Check(JsonTypeInfo info)
	{
		// The type in a Nullable has its own.
		if (info.Kind != JsonTypeInfoKind.Object || Nullable.GetUnderlyingType(info.Type) is not null)
			return;
		if (info.Type.IsGenericType && info.Type.GetGenericTypeDefinition() == typeof(Handle<>))
			throw new InvalidOperationException($"It has a handle of {info.Type.GetGenericArguments()[0].Name}: call {nameof(TypeRegistryExtensions.RegisterAssetType)} for that.");
		List<JsonPropertyInfo> unset = [];
		for (var i = info.Properties.Count - 1; i >= 0; i--)
		{
			if (info.Properties[i] is { Set: null, AssociatedParameter: null } member)
			{
				info.Properties.RemoveAt(i);
				// Not one with [JsonIgnore].
				if (member.Get is not null)
					unset.Add(member);
			}
		}
		lock (_converters)
			_unset[info.Type] = unset;
		if (info.Properties.Count > 0)
			return;
		bool isTag;
		lock (_converters)
			isTag = _tags.Contains(info.Type);
		if (!isTag)
			throw new InvalidOperationException($"Nothing of {info.Type.Name} would be written, as it has no public fields: call {nameof(TypeRegistryExtensions.RegisterConverter)} for it, or the method that registers the types of its library.");
	}

	/// <summary>
	/// A public member that a copy, read from the JSON of a value, has lost; null when there is none. Only what can be seen without reflection and without crying wolf: not private fields, and not what
	/// is in the members.
	/// </summary>
	internal string? FindLoss<T>(T value, T copy) where T : notnull
	{
		List<JsonPropertyInfo>? unset;
		lock (_converters)
			_unset.TryGetValue(typeof(T), out unset);
		foreach (var member in unset ?? [])
		{
			try
			{
				if (IsLost(member.Get!(value), member.Get(copy)))
					return $"its {member.Name} does not come back: a member needs a public setter or a parameter of the constructor";
			}
			catch (Exception)
			{
				// A property that throws.
			}
		}
		return null;
	}

	private static bool IsLost(object? before, object? after) => before switch
	{
		null => false,
		ValueType or string => !before.Equals(after),
		// Two lists are never equal, and one that is computed may be another each time.
		IEnumerable items => HasAny(items) && !(after is IEnumerable others && HasAny(others)),
		_ => after is null,
	};

	private static bool HasAny(IEnumerable items)
	{
		foreach (var _ in items)
			return true;
		return false;
	}

	internal string? PathOf<T>(Handle<T> handle) where T : notnull
	{
		if (handle == default)
			return null;
		var path = _app.HasResource<AssetServer>() ? _app.GetResource<AssetServer>().GetPath(handle) : null;
		if (path is null)
			Warn?.Invoke($"its handle of a {typeof(T).Name} is saved as none, as no {nameof(AssetServer)} has loaded that from a file");
		return path;
	}

	internal Handle<T> Load<T>(string? path) where T : notnull
	{
		if (path is null)
			return default;
		if (!_app.HasResource<AssetServer>())
			throw new InvalidOperationException($"There is no {nameof(AssetServer)} to load '{path}'.");
		return _app.GetResource<AssetServer>().Load<T>(path);
	}
}

/// <summary>A component that spawns what is in a file below its entity, and again when it is loaded: a <see cref="DynamicWorldRoot"/>, or that of another library.</summary>
/// <param name="Member">That with the handle.</param>
/// <param name="State">A component beside it that has the entities that were saved with it, as no file brings them.</param>
/// <param name="InstanceOf">What it has spawned for an entity that is there; null when it has not.</param>
/// <param name="StateWith">The other component, with these entities.</param>
internal sealed record RootKind(string Member, Type State, Func<ulong, Instance?> InstanceOf, Func<ulong[], SceneValue> StateWith);

/// <summary>What a root has spawned.</summary>
/// <param name="Entities">All of it. Some may be gone since.</param>
/// <param name="Path">The file that it came from; null when it had none, or came with a savegame.</param>
/// <param name="ComesBack">The root still names that file, which the server knows.</param>
/// <param name="Roots">The roots that the file has put on some of them, with what each names there.</param>
internal sealed record Instance(ulong[] Entities, string? Path, bool ComesBack, Dictionary<(ulong Entity, Type Root), string>? Roots = null);

/// <summary>Writes a <typeparamref name="T"/> as a <typeparamref name="TData"/>.</summary>
internal sealed class DataConverter<T, TData>(TypeRegistry registry, JsonTypeInfo<TData> json, Func<T, TData> to, Func<TData, T> from) : JsonConverter<T> where T : struct
{
	public override bool HandleNull => true;
	public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => from(JsonSerializer.Deserialize(ref reader, registry.Resolve(json))!);
	public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, to(value), registry.Resolve(json));
}

/// <summary>A type that may be in a <see cref="DynamicWorld"/>.</summary>
internal abstract class RegisteredType(string name, Type type)
{
	public readonly string Name = name;
	public readonly Type Type = type;

	/// <summary>That of an entity, which has it, or the resource; null when there is none.</summary>
	public abstract SceneValue? Take(App app, ulong entity);
	public abstract SceneValue Read(JsonElement json);
}

/// <summary>A component or a resource, on its way between a world and a <see cref="DynamicWorld"/>.</summary>
internal abstract class SceneValue(RegisteredType type)
{
	public readonly RegisteredType Type = type;

	public abstract JsonElement ToJson(Func<ulong, ulong> map);
	/// <inheritdoc cref="TypeRegistry.FindLoss"/>
	public abstract string? FindLoss();
	/// <summary>For the exceptions of <paramref name="map"/>. It may be read only once more after this: what is behind it may have changed.</summary>
	public abstract void Map(Func<ulong, ulong> map);
	public abstract void Insert(Commands commands, ulong entity);
}

internal abstract class RegisteredType<T> : RegisteredType where T : notnull
{
	private readonly TypeRegistry _registry;
	private readonly JsonTypeInfo<T> _json;
	private readonly MapEntities<T>? _entities;

	protected RegisteredType(TypeRegistry registry, string name, JsonTypeInfo<T> json, MapEntities<T>? entities) : base(name, typeof(T))
	{
		ArgumentException.ThrowIfNullOrEmpty(name);
		ArgumentNullException.ThrowIfNull(json);
		(_registry, _json, _entities) = (registry, json, entities);
	}

	protected abstract void Insert(Commands commands, ulong entity, T value);

	public override SceneValue Read(JsonElement json) => new Value(this, Parse(json));

	/// <summary>One that is in no world.</summary>
	public SceneValue Of(T value) => new Value(this, value);

	public T Parse(JsonElement json) => json.Deserialize(_registry.Resolve(_json)) ?? throw new JsonException("It is null.");

	protected sealed class Value(RegisteredType<T> type, T value) : SceneValue(type)
	{
		private T _value = value;

		public override JsonElement ToJson(Func<ulong, ulong> map)
		{
			var info = type._registry.Resolve(type._json);
			var json = JsonSerializer.SerializeToElement(_value, info);
			// Of a copy: what is behind a reference is that of the game.
			return type._entities is { } entities ? JsonSerializer.SerializeToElement(entities(type.Parse(json), map), info) : json;
		}

		public override string? FindLoss()
		{
			var json = JsonSerializer.SerializeToElement(_value, type._registry.Resolve(type._json));
			try
			{
				return type._registry.FindLoss(_value, type.Parse(json));
			}
			catch (Exception e)
			{
				return $"it cannot be read back, nor can what is saved with it: {e.Message}";
			}
		}

		public override void Map(Func<ulong, ulong> map)
		{
			if (type._entities is { } entities)
				_value = entities(_value, map);
		}

		public override void Insert(Commands commands, ulong entity) => type.Insert(commands, entity, _value);
	}
}

internal sealed class ComponentType<T>(TypeRegistry registry, string name, JsonTypeInfo<T> json, MapEntities<T>? entities) : RegisteredType<T>(registry, name, json, entities) where T : struct
{
	public override SceneValue Take(App app, ulong entity)
	{
		var world = app.GetWorld();
		return new Value(this, world.IsTag<T>() ? default : world.Get<T>(entity));
	}

	protected override void Insert(Commands commands, ulong entity, T value) => commands.Entity(entity).Insert(value);
}

internal sealed class ResourceType<T>(TypeRegistry registry, string name, JsonTypeInfo<T> json, MapEntities<T>? entities) : RegisteredType<T>(registry, name, json, entities) where T : notnull
{
	public override SceneValue? Take(App app, ulong entity) => app.HasResource<T>() ? new Value(this, app.GetResource<T>()) : null;
	protected override void Insert(Commands commands, ulong entity, T value) => commands.InsertResource(value);
}
