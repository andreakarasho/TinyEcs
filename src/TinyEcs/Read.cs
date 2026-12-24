namespace TinyEcs;

/// <summary>
/// In the <c>Data</c> of a query, a component that it only reads beside others that it writes, as Bevy's <c>&amp;T</c> beside <c>&amp;mut T</c>:
/// <c>Query&lt;Data&lt;Read&lt;Velocity&gt;, Position&gt;&gt;</c> writes only <c>Position</c>, so that systems which read <c>Velocity</c> too may run beside it.
/// Filters name <typeparamref name="T"/> itself. It is no component.
/// </summary>
// One field, so that a column of T is one of these too.
public readonly struct Read<T> : IReadColumn where T : struct
{
	/// <summary>The component.</summary>
	public readonly T Value;

	Type IReadColumn.Component => typeof(T);
	void IReadColumn.With(QueryBuilder builder) => builder.With<T>();
	ref byte IReadColumn.First(Column column) => ref Unsafe.As<T, byte>(ref ((Column<T>)column).GetFirstRef());
}

internal interface IReadColumn
{
	Type Component { get; }
	void With(QueryBuilder builder);
	ref byte First(Column column);
}

/// <summary>What <typeparamref name="T"/> stands for in the <c>Data</c> or <c>View</c> of a query: a component, or <see cref="Read{T}"/> of one.</summary>
public static class ColumnAccess<T> where T : struct
{
	// Once for each type: to ask default(T) at each use allocates.
	internal static readonly IReadColumn? Read = default(T) as IReadColumn;

	/// <summary>The component.</summary>
	public static Type Component => Read?.Component ?? typeof(T);
	/// <summary>The component if a query that names it in <c>Data</c> writes it, or nothing.</summary>
	public static ReadOnlySpan<Type> Written => Read is null ? new[] { typeof(T) } : default;
}
