namespace TinyEcs;

public sealed partial class World
{
	private readonly Dictionary<Type, object> _typedRelationshipMappers = new();

	internal TypedRelationshipMapper<TKind> GetTypedRelationshipMapper<TKind>(
		CleanupPolicy policy = CleanupPolicy.UnlinkDescendants)
		where TKind : struct
	{
		var type = typeof(TKind);
		if (!_typedRelationshipMappers.TryGetValue(type, out var mapper))
		{
			mapper = new TypedRelationshipMapper<TKind>(this, policy);
			_typedRelationshipMappers[type] = mapper;
		}
		return (TypedRelationshipMapper<TKind>)mapper;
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
