namespace TinyEcs;

public sealed partial class World
{
	private readonly Dictionary<Type, object> _typedRelationshipMappers = new();

	/// <summary>
	/// Null when nothing has used the kind yet. For what only reads: systems that run in parallel do it, so it must not make one.
	/// </summary>
	internal TypedRelationshipMapper<TKind>? FindTypedRelationshipMapper<TKind>() where TKind : struct
		=> _typedRelationshipMappers.TryGetValue(typeof(TKind), out var mapper) ? (TypedRelationshipMapper<TKind>)mapper : null;

	internal TypedRelationshipMapper<TKind> GetTypedRelationshipMapper<TKind>(
		CleanupPolicy policy = CleanupPolicy.UnlinkDescendants)
		where TKind : struct
	{
		var mapper = FindTypedRelationshipMapper<TKind>();
		if (mapper == null)
		{
			mapper = new TypedRelationshipMapper<TKind>(this, policy);
			_typedRelationshipMappers[typeof(TKind)] = mapper;
		}
		return mapper;
	}

	/// <summary>
	/// What deleting a parent does to its <typeparamref name="TKind"/> children (unlinked by default).
	/// Call it before the first <c>AddChild&lt;TKind&gt;</c>.
	/// </summary>
	public void SetCleanupPolicy<TKind>(CleanupPolicy policy) where TKind : struct
	{
		if (GetTypedRelationshipMapper<TKind>(policy).Policy != policy)
			throw new InvalidOperationException($"The {typeof(TKind)} relationship is already in use with another cleanup policy.");
	}
}
