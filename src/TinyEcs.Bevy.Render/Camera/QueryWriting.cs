namespace TinyEcs.Bevy.Render;

/// <summary>A query over <c>Data</c> that writes only <typeparamref name="TWritten"/>, and says so: its other columns count as read, as those of a <c>View</c> do.</summary>
internal sealed class QueryWriting<TWritten, TData, TFilter> : ISystemParam
	where TData : struct, IData<TData>, IQueryComponentAccess, allows ref struct
	where TFilter : struct, IFilter<TFilter>, IQueryFilterAccess, allows ref struct
{
	// Not its base class: loops over a derived one were slower, by 2 ms a frame with 100,000 sprites.
	public readonly Query<TData, TFilter> Query = new();
	private readonly SystemParamAccess _access = new() { WriteResources = { typeof(TWritten) } };

	public QueryWriting() => _access.ReadResources.UnionWith(Query.GetAccess().ReadResources);

	public void Initialize(App app) => Query.Initialize(app);
	public void Fetch(App app) => Query.Fetch(app);
	public SystemParamAccess GetAccess() => _access;
}
