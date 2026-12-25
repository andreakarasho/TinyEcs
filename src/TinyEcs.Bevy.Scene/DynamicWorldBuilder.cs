using System.Runtime.InteropServices;

namespace TinyEcs.Bevy.Scene;

/// <summary>
/// Makes a <see cref="DynamicWorld"/> of entities and resources of an app, with those of their components that are registered (see <see cref="TypeRegistryExtensions"/>); others are left out.
/// Use it in a system that is <c>SingleThreaded()</c>, as it reads components that no parameter names, or between two updates.
/// </summary>
public sealed class DynamicWorldBuilder
{
	private sealed class Filter
	{
		private readonly HashSet<Type> _others = [];
		private bool _allows = true;

		public bool Allows(Type type) => _allows != _others.Contains(type);

		public void Set(Type type, bool allows)
		{
			if (allows == _allows)
				_others.Remove(type);
			else
				_others.Add(type);
		}

		public void SetAll(bool allows)
		{
			_allows = allows;
			_others.Clear();
		}
	}

	private readonly TypeRegistry _registry;
	private readonly World _world;
	private readonly Filter _components = new(), _resources = new();
	private readonly Dictionary<ulong, List<SceneValue>> _entities = [];
	/// <summary>All that were taken, in that order.</summary>
	private readonly List<ulong> _order = [];
	private readonly Dictionary<RegisteredType, SceneValue> _taken = [];
	/// <summary>Those that a file brings again, whether they were taken or not.</summary>
	private readonly HashSet<ulong> _leftOut = [];
	/// <summary>Roots whose instance is saved.</summary>
	private readonly HashSet<ulong> _kept = [];

	/// <summary>A builder that has nothing yet, and allows everything.</summary>
	/// <param name="registry">Of the app.</param>
	public DynamicWorldBuilder(TypeRegistry registry)
	{
		ArgumentNullException.ThrowIfNull(registry);
		(_registry, _world) = (registry, registry.App.GetWorld());
	}

	/// <summary>Takes these components from now on.</summary>
	public DynamicWorldBuilder AllowComponent<T>() where T : struct => With(_components, typeof(T), true);
	/// <summary>Leaves these components out from now on.</summary>
	public DynamicWorldBuilder DenyComponent<T>() where T : struct => With(_components, typeof(T), false);
	/// <summary>Takes all components from now on, as at the beginning.</summary>
	public DynamicWorldBuilder AllowAllComponents() => WithAll(_components, true);
	/// <summary>Takes only those components from now on that are allowed after this.</summary>
	public DynamicWorldBuilder DenyAllComponents() => WithAll(_components, false);
	/// <summary>Takes this resource from now on.</summary>
	public DynamicWorldBuilder AllowResource<T>() where T : notnull => With(_resources, typeof(T), true);
	/// <summary>Leaves this resource out from now on.</summary>
	public DynamicWorldBuilder DenyResource<T>() where T : notnull => With(_resources, typeof(T), false);
	/// <summary>Takes all resources from now on, as at the beginning.</summary>
	public DynamicWorldBuilder AllowAllResources() => WithAll(_resources, true);
	/// <summary>Takes only those resources from now on that are allowed after this.</summary>
	public DynamicWorldBuilder DenyAllResources() => WithAll(_resources, false);

	private DynamicWorldBuilder With(Filter filter, Type type, bool allows)
	{
		filter.Set(type, allows);
		return this;
	}

	private DynamicWorldBuilder WithAll(Filter filter, bool allows)
	{
		filter.SetAll(allows);
		return this;
	}

	/// <summary>
	/// Takes an entity, without its children: those are taken one by one too, and keep their place below it. Its parent is kept when that is taken as well. A second time does nothing.
	/// </summary>
	/// <exception cref="ArgumentException">There is no such entity.</exception>
	public DynamicWorldBuilder ExtractEntity(ulong entity)
	{
		if (!_world.Exists(entity))
			throw new ArgumentException($"There is no entity {entity}.", nameof(entity));
		if (_entities.ContainsKey(entity))
			return this;
		List<SceneValue> values = [];
		foreach (var component in _world.GetType(entity))
		{
			// That of a root is up to Build.
			if (_world.ComponentType(component.ID) is { } type && type != typeof(RootState) && _registry.Components.ByType.TryGetValue(type, out var registered) && _components.Allows(type))
				values.Add(registered.Take(_registry.App, entity)!);
		}
		_entities.Add(entity, values);
		_order.Add(entity);
		return this;
	}

	/// <summary>The same for several.</summary>
	/// <inheritdoc cref="ExtractEntity"/>
	public DynamicWorldBuilder ExtractEntities(params ReadOnlySpan<ulong> entities)
	{
		foreach (var entity in entities)
			ExtractEntity(entity);
		return this;
	}

	/// <summary>Takes the resources that are registered, allowed and there.</summary>
	public DynamicWorldBuilder ExtractResources()
	{
		foreach (var (type, registered) in _registry.Resources.ByType)
		{
			if (_resources.Allows(type) && registered.Take(_registry.App, 0) is { } value)
				_taken.TryAdd(registered, value);
		}
		return this;
	}

	/// <summary>
	/// Writes down what was taken, so call it in the same system. What a <see cref="DynamicWorldRoot"/> has spawned is left out when that is in it and names the
	/// file that brings it again: deny that component to have the entities instead.
	/// </summary>
	/// <exception cref="InvalidOperationException">A component or resource cannot be written. The message says which and why.</exception>
	public DynamicWorld Build()
	{
		LeaveOutInstances();
		var order = InOrder();
		var numbers = new Dictionary<ulong, int>(order.Count);
		foreach (var entity in order)
			numbers.Add(entity, numbers.Count + 1);

		List<string> warnings = [];
		Dictionary<RegisteredType, int> looks = [];
		DynamicWorld.Entry[] Write(IEnumerable<SceneValue> values, string place) => [.. values.OrderBy(value => value.Type.Name, StringComparer.Ordinal).Select(value =>
		{
			var where = $"{place}, {value.Type.Name}: ";
			// Once for a type. A few of each are enough: the first may have nothing to lose.
			ref var look = ref CollectionsMarshal.GetValueRefOrAddDefault(looks, value.Type, out _);
			try
			{
				if (look++ < 16 && value.FindLoss() is { } loss)
				{
					look = 16;
					warnings.Add(where + loss);
				}
				TypeRegistry.Warn = warning => warnings.Add(where + warning);
				return new DynamicWorld.Entry(value.Type, value.ToJson(id =>
				{
					if (id != 0 && !numbers.ContainsKey(id))
						TypeRegistry.Warn($"it names the entity {id}, which is not taken along");
					return (ulong)numbers.GetValueOrDefault(id);
				}));
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"{where}{e.Message}", e);
			}
			finally
			{
				TypeRegistry.Warn = null;
			}
		})];

		var resources = Write(_taken.Values, "resources");
		var entities = new DynamicWorld.Entity[order.Count];
		for (var i = 0; i < entities.Length; i++)
		{
			var (entity, parent) = (order[i], _world.GetParent(order[i]));
			IEnumerable<SceneValue> values = _entities[entity];
			if (_kept.Contains(entity) && _world.Get<RootState>(entity).Entities!.Where(_entities.ContainsKey).ToArray() is { Length: > 0 } instance)
				values = values.Append(((ComponentType<RootState>)_registry.Components.ByType[typeof(RootState)]).Of(new() { Entities = instance }));
			if (_leftOut.Contains(parent))
				warnings.Add($"The entity {entity} is saved without a parent, as that belongs to an instance and comes with its file: its Transform is one of the world now. Put it below the root.");
			entities[i] = new(i + 1, numbers.GetValueOrDefault(parent), Write(values, $"The entity {entity}"));
		}
		return new(_registry, resources, entities, warnings);
	}

	private void LeaveOutInstances()
	{
		_kept.Clear();
		var worlds = _registry.App.HasResource<Assets<DynamicWorld>>() ? _registry.App.GetResource<Assets<DynamicWorld>>() : null;
		// The outer ones first: they say what becomes of those in them.
		var open = new PriorityQueue<ulong, int>();
		HashSet<ulong> comeBack = [];
		foreach (var (entity, values) in _entities)
		{
			if (values.Exists(value => value.Type.Type == typeof(DynamicWorldRoot)))
				open.Enqueue(entity, DepthOf(entity));
		}
		while (open.TryDequeue(out var root, out _))
		{
			// The file brings the entity, but not this root.
			if (_leftOut.Contains(root) && !comeBack.Contains(root))
				continue;
			if (!_world.Exists(root) || !_world.Has<RootState>(root) || _world.Get<RootState>(root) is not { Entities: { } instance } state)
				continue;
			// Another handle than that which it came from, or one without a file, does not bring it back.
			if (_world.Get<DynamicWorldRoot>(root).World != state.World || _registry.PathOf(state.World) is null || worlds is null || !worlds.TryGet(state.World, out var world))
			{
				_kept.Add(root);
				continue;
			}
			for (var i = 0; i < instance.Length; i++)
			{
				var entity = instance[i];
				_leftOut.Add(entity);
				_entities.Remove(entity);
				// It may have spawned another one, which comes back if it was the file that said so and not the game.
				if (_world.Exists(entity) && _world.Has<DynamicWorldRoot>(entity) && world.RootAt(i) == _world.Get<DynamicWorldRoot>(entity).World)
				{
					comeBack.Add(entity);
					open.Enqueue(entity, DepthOf(entity));
				}
			}
		}

		int DepthOf(ulong entity)
		{
			var depth = 0;
			while ((entity = _world.GetParent(entity)) != 0)
				depth++;
			return depth;
		}
	}

	/// <summary>Each parent before its children, and those in their order.</summary>
	private List<ulong> InOrder()
	{
		List<ulong> order = new(_entities.Count), open = [];
		foreach (var entity in _order)
		{
			if (!_entities.ContainsKey(entity) || _entities.ContainsKey(_world.GetParent(entity)))
				continue;
			open.Add(entity);
			while (open.Count > 0)
			{
				var next = open[^1];
				open.RemoveAt(open.Count - 1);
				order.Add(next);
				if (!_world.Has<Children>(next))
					continue;
				var first = open.Count;
				foreach (var child in _world.Get<Children>(next))
				{
					if (_entities.ContainsKey(child))
						open.Add(child);
				}
				// The first child is taken next.
				open.Reverse(first, open.Count - first);
			}
		}
		return order.Count == _entities.Count ? order : throw new InvalidOperationException("An entity is below itself.");
	}
}
