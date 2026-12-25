using System.Diagnostics.CodeAnalysis;

namespace TinyEcs.Bevy;

/// <summary>How far an <see cref="AssetServer"/> is with a file.</summary>
public enum LoadState
{
	/// <summary>The server does not know the handle: it did not load it, or has unloaded it.</summary>
	NotLoaded,
	/// <summary>It is not there yet.</summary>
	Loading,
	/// <summary>It is there.</summary>
	Loaded,
	/// <summary>It will not come: see <see cref="AssetServer.GetLoadError"/>.</summary>
	Failed,
}

/// <summary>Event: a file of an <see cref="AssetServer"/> is there. Not for what is added to <see cref="Assets{T}"/> in another way.</summary>
/// <param name="Handle">What <see cref="AssetServer.Load{T}(string, AssetGroup)"/> gave for it.</param>
/// <param name="Path">What it was asked for with first.</param>
public readonly record struct AssetLoadedEvent<T>(Handle<T> Handle, string Path) where T : notnull;

/// <summary>Event: a file of an <see cref="AssetServer"/> could not be loaded. It was given to <see cref="App.ReportError"/> too.</summary>
/// <param name="Handle">What <see cref="AssetServer.Load{T}(string, AssetGroup)"/> gave for it.</param>
/// <param name="Path">What it was asked for with first.</param>
/// <param name="Error">Why.</param>
public readonly record struct AssetLoadFailedEvent<T>(Handle<T> Handle, string Path, Exception Error) where T : notnull;

/// <summary>
/// Files to wait for together, as for a loading screen: give it to each <see cref="AssetServer.Load{T}(string, AssetGroup)"/>. What is unloaded does not count any more.
/// </summary>
public sealed class AssetGroup
{
	private readonly HashSet<AssetServer.Request> _requests = [];

	/// <summary>How many files there are.</summary>
	public int Count => CountOf(LoadState.Loading) + Loaded + Failed;

	/// <summary>How many of them are there.</summary>
	public int Loaded => CountOf(LoadState.Loaded);

	/// <summary>How many of them will not come.</summary>
	public int Failed => CountOf(LoadState.Failed);

	/// <summary>Whether none is on its way: each is there or has failed. True for a group without files.</summary>
	public bool IsDone => CountOf(LoadState.Loading) == 0;

	internal void Add(params ReadOnlySpan<AssetServer.Request> requests)
	{
		lock (_requests)
		{
			_requests.RemoveWhere(static old => old.State == LoadState.NotLoaded);
			foreach (var request in requests)
				_requests.Add(request);
		}
	}

	private int CountOf(LoadState state)
	{
		var count = 0;
		lock (_requests)
		{
			foreach (var request in _requests)
				count += request.State == state ? 1 : 0;
		}
		return count;
	}
}

/// <summary>
/// Sets the <see cref="AssetServer"/>, before or after the plugins that bring loaders, but before the first file is loaded. Without this plugin it is there too, with the defaults.
/// </summary>
public struct AssetPlugin : IPlugin
{
	/// <summary>The folder of the files, from the folder of the program on unless it is a full path. "assets" when it is null.</summary>
	public string? FilePath;

	/// <summary>
	/// How many files are put in at most in one frame; null for all that are ready. Those that come in one frame go to the GPU in that frame, which takes time for large images.
	/// </summary>
	public int? MaxPerFrame;

	/// <summary>
	/// Reads a file again when it changes on the disk, as <see cref="AssetServer.Reload"/> does: for the time in which a game is made. The folder has to be there. It has the system tell of changes on
	/// threads of the pool, also in an app with <see cref="ThreadingMode.Single"/>.
	/// </summary>
	public bool WatchForChanges;

	/// <inheritdoc/>
	/// <exception cref="ArgumentException">The folder is to be watched, and is not there.</exception>
	/// <exception cref="InvalidOperationException">A file was loaded already, from the default folder.</exception>
	public readonly void Build(App app)
	{
		if (MaxPerFrame is { } most)
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most, nameof(MaxPerFrame));
		var server = AssetServer.Of(app);
		server.SetFolder(FilePath ?? AssetServer.DefaultFolder);
		server.MaxPerFrame = MaxPerFrame ?? int.MaxValue;
		if (WatchForChanges)
			server.Watch();
	}
}

/// <summary>
/// Resource: loads files into <see cref="Assets{T}"/> in the background. <see cref="Load{T}(string, AssetGroup)"/> gives the handle at once, and the asset is there in a later frame, from
/// <see cref="Stage.Update"/> on. Every method may be called by several systems at once: ask for <c>Res&lt;AssetServer&gt;</c>.
/// </summary>
/// <remarks>
/// Threads of its own read and decode, up to a quarter of the cores and 4 at most. An app with <see cref="ThreadingMode.Single"/> has none: there the files are read in
/// <see cref="Stage.PreUpdate"/>, in the order they were asked for, and are all there after it, but for those above <see cref="AssetPlugin.MaxPerFrame"/> and those that a loader asks for.
/// </remarks>
public sealed partial class AssetServer
{
	internal const string DefaultFolder = "assets";
	private static readonly int MaxReaders = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

	/// <summary>How long a file must not have changed before it is read again, in milliseconds: programs write in several steps.</summary>
	internal const int Quiet = 300;
	/// <summary>How often a changed file that is locked is tried again.</summary>
	private const int MaxTries = 10;
	/// <summary>A file system without upper and lower case tells of a change by the name of now.</summary>
	private static readonly StringComparer s_paths = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

	private readonly App _app;
	/// <summary>Held for all that follows, and for the lists of each store. Never while a loader runs or an error is reported.</summary>
	private readonly Lock _gate = new();
	private readonly Dictionary<Type, Store> _stores = [];
	/// <summary>The type that got the last loader for an extension.</summary>
	private readonly Dictionary<string, Store> _byExtension = new(StringComparer.OrdinalIgnoreCase);
	private readonly Queue<Request> _waiting = new(), _ready = new(), _unloaded = new();
	/// <summary>Those that were put in, and whose dependencies are not there yet. Only while somebody reads the events.</summary>
	private readonly HashSet<Request> _incomplete = [];
	private readonly Predicate<Request> _tryComplete;
	private int _walks;
	private FileSystemWatcher? _watcher;
	/// <summary>The files and folders that have changed on the disk, with the time and <see cref="Request.Tries"/>. It is its own lock.</summary>
	private readonly Dictionary<string, (long At, int Tries)> _touched = [];
	private volatile Exception? _missed;
	private int _readers;
	private string _folder = "";
	/// <summary>The path of the first file.</summary>
	private string? _first;

	internal int MaxPerFrame = int.MaxValue;

	/// <summary>How many files were read by a thread and wait for a frame.</summary>
	internal int Ready
	{
		get
		{
			lock (_gate)
				return _ready.Count;
		}
	}

	private AssetServer(App app)
	{
		_app = app;
		_tryComplete = request => request.TryComplete(this);
		SetFolder(DefaultFolder);
	}

	/// <summary>The one of an app, which is made when it has none.</summary>
	internal static AssetServer Of(App app)
	{
		if (app.HasResource<AssetServer>())
			return app.GetResource<AssetServer>();
		var server = new AssetServer(app);
		app.AddResource(server);
		if (!app.HasResource<Assets<LoadedFolder>>())
			app.AddResource(new Assets<LoadedFolder>());
		// Alone: it changes the assets of all types. It names the server, as a system without parameters is one that may touch all, for FindAmbiguities.
		app.AddSystem((ResMut<AssetServer> server) => server.Value.Update()).InStage(Stage.PreUpdate).SingleThreaded().Build();
		return server;
	}

	internal void SetFolder(string folder)
	{
		if (_first is not null)
			throw new InvalidOperationException($"'{_first}' was loaded before the {nameof(AssetPlugin)} was added, from another folder: add the plugin first.");
		_watcher?.Dispose();
		_watcher = null;
		_folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder, AppContext.BaseDirectory));
	}

	internal void Register<T>(Loader<T> loader, ReadOnlySpan<string> extensions) where T : notnull
	{
		if (extensions.IsEmpty)
			throw new ArgumentException("A loader needs the extension of its files.", nameof(extensions));
		if (!_app.HasResource<Assets<T>>())
			_app.AddResource(new Assets<T>());
		lock (_gate)
		{
			var store = StoreOf<T>();
			foreach (var extension in extensions)
			{
				store.Loaders[extension.TrimStart('.')] = loader;
				_byExtension[extension.TrimStart('.')] = store;
			}
		}
	}

	/// <summary>
	/// Loads a file in the background. The handle names nothing until it is there: what has it draws nothing, or waits. The same path gives the same handle, and is read once.
	/// </summary>
	/// <param name="path">
	/// From the folder of the <see cref="AssetPlugin"/> on. A file outside of it is not loaded; links in it are followed. "tree.glb#Mesh0/Primitive0" is a part of a file whose loader gives it such
	/// labels: that file is loaded, once for all its parts.
	/// </param>
	/// <param name="group">Counts this file from now on.</param>
	/// <remarks>
	/// It does not throw for a file that is missing or damaged: see <see cref="GetLoadState"/> and <see cref="AssetLoadFailedEvent{T}"/>. Such a file stays failed; <see cref="Reload"/> tries it again.
	/// </remarks>
	/// <exception cref="InvalidOperationException">No plugin has brought a loader for this type.</exception>
	public Handle<T> Load<T>(string path, AssetGroup? group = null) where T : notnull => Load(path, (Func<T, T>?)null, group);

	/// <inheritdoc cref="Load{T}(string, AssetGroup)"/>
	/// <param name="path">From the folder of the <see cref="AssetPlugin"/> on.</param>
	/// <param name="then">
	/// Changes the asset before it is there, on the thread that has read it, or on that of the app for one that brings assets of other types, as a glTF model. Only the first one counts for a path.
	/// </param>
	/// <param name="group">Counts this file from now on.</param>
	public Handle<T> Load<T>(string path, Action<T> then, AssetGroup? group = null) where T : class
	{
		ArgumentNullException.ThrowIfNull(then);
		return Load<T>(path, asset =>
		{
			then(asset);
			return asset;
		}, group);
	}

	/// <inheritdoc cref="Load{T}(string, AssetGroup)"/>
	/// <param name="path">From the folder of the <see cref="AssetPlugin"/> on.</param>
	/// <param name="then">Makes another asset of what was read, on the same thread. Only the first one counts for a path.</param>
	/// <param name="group">Counts this file from now on.</param>
	/// <exception cref="ArgumentException"><paramref name="then"/> is given for a part of a file.</exception>
	public Handle<T> Load<T>(string path, Func<T, T>? then, AssetGroup? group = null) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(path);
		lock (_gate)
		{
			var store = StoreOf<T>();
			if (!store.ByName.TryGetValue(path, out var request))
				request = LoadPart(store, path, then) ?? LoadFile(store, path, then);
			group?.Add(request);
			if (LoadContext.Current is { } loading && loading.Server == this)
				loading.Dependencies.Add(request);
			return request.Id;
		}
	}

	/// <summary>
	/// Loads all files of a folder and of those in it, in the background: each as the type whose loader for such files was registered last. Files without a loader, and hidden ones, are left out.
	/// </summary>
	/// <param name="path">From the folder of the <see cref="AssetPlugin"/> on; "" for that one. A folder outside of it is not loaded.</param>
	/// <param name="group">Counts the folder and its files from now on.</param>
	/// <returns>
	/// The same for the same folder. Keep it: when it is loaded, <see cref="LoadedFolder.Handles"/> are those of the files, which are there when <see cref="IsLoadedWithDependencies"/> says so.
	/// </returns>
	public Handle<LoadedFolder> LoadFolder(string path, AssetGroup? group = null)
	{
		ArgumentNullException.ThrowIfNull(path);
		lock (_gate)
		{
			var store = StoreOf<LoadedFolder>();
			if (!store.ByName.TryGetValue(path, out var request))
				request = LoadFile(store, path, null, new((context, _) =>
				{
					var folder = new LoadedFolder(LoadFilesOf(context.Path));
					return () => folder;
				}, null, false));
			if (group is not null)
			{
				request.Groups ??= [];
				if (!request.Groups.Contains(group))
					request.Groups.Add(group);
				group.Add([request, .. request.Dependencies]);
			}
			if (LoadContext.Current is { } loading && loading.Server == this)
				loading.Dependencies.Add(request);
			return request.Id;
		}
	}

	private List<UntypedHandle> LoadFilesOf(string folder)
	{
		// Not without an end: a link in a folder may lead back to it.
		var files = Directory.GetFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 32, IgnoreInaccessible = true });
		var paths = Array.ConvertAll(files, PathInFolder);
		Array.Sort(paths, StringComparer.Ordinal);
		List<UntypedHandle> handles = [];
		foreach (var path in paths)
		{
			lock (_gate)
			{
				if (!_byExtension.TryGetValue(ExtensionOf(path), out var store))
					continue;
				var request = store.Load(this, path);
				LoadContext.Current!.Dependencies.Add(request);
				handles.Add(request.Handle);
			}
		}
		return handles;
	}

	/// <summary>
	/// Reads a file again. What was made of it takes the place of the old under the same handle, which has the old one until then, and keeps it when the file is damaged now: that is reported. A file that
	/// had failed is tried again. With <see cref="AssetPlugin.WatchForChanges"/> this happens by itself.
	/// </summary>
	/// <param name="path">As for <see cref="Load{T}(string, AssetGroup)"/>. For a part it is the whole file, for a folder which files it has.</param>
	/// <returns>False when nothing was loaded from it.</returns>
	public bool Reload(string path)
	{
		ArgumentNullException.ThrowIfNull(path);
		if (Find(path, out var fullPath) is not null)
			return false;
		if (ReloadFile(fullPath, -1))
			return true;
		return path.LastIndexOf('#') is > 0 and var end && Reload(path[..end]);
	}

	/// <summary>
	/// Whether a handle is <see cref="LoadState.Loaded"/>, and all that its loader has asked the server for, and what those have asked for: the files of a <see cref="LoadedFolder"/>, what a scene names. It
	/// stays false when one of them fails: an <see cref="AssetGroup"/> tells of that.
	/// </summary>
	public bool IsLoadedWithDependencies<T>(Handle<T> handle) where T : notnull
	{
		lock (_gate)
			return TryGetRequest(handle, out var request) && StateWithDependencies(request) == LoadState.Loaded;
	}

	/// <summary>How far a handle is.</summary>
	public LoadState GetLoadState<T>(Handle<T> handle) where T : notnull => TryGetRequest(handle, out var request) ? request.State : LoadState.NotLoaded;

	/// <summary>Whether a handle is <see cref="LoadState.Loaded"/>.</summary>
	public bool IsLoaded<T>(Handle<T> handle) where T : notnull => GetLoadState(handle) == LoadState.Loaded;

	/// <summary>Why a handle is <see cref="LoadState.Failed"/>; null when it is not.</summary>
	public Exception? GetLoadError<T>(Handle<T> handle) where T : notnull => TryGetRequest(handle, out var request) && request.State == LoadState.Failed ? request.Error : null;

	/// <summary>The path to load a handle with again, from the folder of the <see cref="AssetPlugin"/> on and with '/'; null when the server does not know the handle.</summary>
	public string? GetPath<T>(Handle<T> handle) where T : notnull
	{
		if (!TryGetRequest(handle, out var request))
			return null;
		// The first name is the full path, but for one outside of the folder: that is as it was asked for.
		var path = request.Names[0];
		return path.StartsWith(_folder, StringComparison.Ordinal) ? PathInFolder(path) : request.Path;
	}

	private string PathInFolder(string fullPath) => Path.GetRelativePath(_folder, fullPath).Replace(Path.DirectorySeparatorChar, '/');

	/// <summary>
	/// Frees what was loaded, as handles are not counted: the server forgets the handle now, and the asset is removed in <see cref="Stage.PreUpdate"/>. While the file is loading, nothing will
	/// come of it. Another <see cref="Load{T}(string, AssetGroup)"/> reads it anew, and gives another handle. The parts of a file go with it.
	/// </summary>
	/// <returns>False when the server does not know the handle.</returns>
	public bool Unload<T>(Handle<T> handle) where T : notnull
	{
		lock (_gate)
		{
			if (!TryGetRequest(handle, out var request))
				return false;
			var isThere = request.State == LoadState.Loaded;
			request.Forget(this);
			if (isThere)
				_unloaded.Enqueue(request);
			else
				request.GiveBack();
			return true;
		}
	}

	private bool HasThreads => _app._executor.Threads > 1;

	/// <summary>Of an asset that was removed, or will never be there.</summary>
	private void Forget<T>(Handle<T> handle) where T : notnull
	{
		lock (_gate)
		{
			if (!TryGetRequest(handle, out var request))
				return;
			request.Forget(this);
			// Its asset is gone, but not those of its parts.
			if (request.Parts is { Count: > 0 })
				_unloaded.Enqueue(request);
		}
	}

	private static string ExtensionOf(string path) => Path.GetExtension(path).TrimStart('.');

	/// <summary>Holding the gate, as all below but where it says so.</summary>
	private Store<T> StoreOf<T>() where T : notnull
	{
		if (!_stores.TryGetValue(typeof(T), out var store))
			_stores.Add(typeof(T), store = new Store<T>());
		return (Store<T>)store;
	}

	private Request<T> LoadFile<T>(Store<T> store, string path, Func<T, T>? then, Loader<T>? loader = null) where T : notnull
	{
		if (store.ByName.TryGetValue(path, out var request))
			return request;
		if (loader is null && store.Loaders.Count == 0)
			throw new InvalidOperationException($"There is no loader for {typeof(T).Name}: add the plugin that brings it, or call {nameof(AssetLoaderExtensions.RegisterAssetLoader)}.");
		_first ??= path;
		var error = Find(path, out var fullPath);
		if (error is null && loader is null && fullPath == _folder)
			error = OutOfFolder();
		if (!store.ByName.TryGetValue(fullPath, out request))
		{
			var extension = ExtensionOf(fullPath);
			if (loader is null && !store.Loaders.TryGetValue(extension, out loader))
				error ??= new NotSupportedException($"No loader for {typeof(T).Name} reads '.{extension}', only: {string.Join(", ", store.Loaders.Keys)}.");
			request = new(path, AssetsOf<T>(), loader, then) { Error = error, Tries = _watcher is null ? -1 : 0 };
			if (error is null)
				request.Files.Add(fullPath);
			Add(store, request, fullPath);
			Enqueue(request);
		}
		// Asked for again in each frame, this way it costs nothing.
		if (store.ByName.TryAdd(path, request))
			request.Names.Add(path);
		return request;
	}

	/// <returns>Null when the path is not one of a part.</returns>
	private Request<T>? LoadPart<T>(Store<T> store, string path, Func<T, T>? then) where T : notnull
	{
		var end = path.LastIndexOf('#');
		if (end <= 0 || (Find(path, out var whole) is null && File.Exists(whole)))
			return null;
		Request? file = null;
		foreach (var other in _stores.Values)
			if ((file = other.TryLoadWithParts(this, path[..end])) is not null)
				break;
		if (file is null)
			return null;
		if (then is not null)
			throw new ArgumentException($"'{path}' is a part of a file, which is not changed while it is loaded.", nameof(then));
		var name = file.Names[0] + path[end..];
		if (!store.ByName.TryGetValue(name, out var request))
		{
			request = AddPart(store, file, path, name);
			if (file is { IsOnItsWay: false, IsWaiting: false, State: LoadState.Loaded, LacksParts: true })
				Reload(file, -1);
			else if (!file.IsOnItsWay)
				Enqueue(request);
		}
		request.IsWanted = true;
		if (store.ByName.TryAdd(path, request))
			request.Names.Add(path);
		return request;
	}

	private Request<T> AddPart<T>(Store<T> store, Request file, string path, string name) where T : notnull
	{
		var part = new Request<T>(path, AssetsOf<T>()) { Owner = file };
		(file.Parts ??= []).Add(part);
		Add(store, part, name);
		return part;
	}

	/// <summary>On the thread of the app, which does not hold the gate: for <see cref="LoadContext.AddLabeledAsset"/>.</summary>
	internal Handle<T> AddPart<T>(LoadContext context, string label, T asset) where T : notnull
	{
		var file = context.File;
		var name = $"{file.Names[0]}#{label}";
		if (!context.Labels.Add((typeof(T), label)))
			throw new ArgumentException($"There are two parts with the label '{label}'.", nameof(label));
		lock (_gate)
		{
			var store = StoreOf<T>();
			// When the file was unloaded meanwhile the parts are only kept to be removed.
			var part = file.State == LoadState.NotLoaded ? null : store.ByName.GetValueOrDefault(name);
			var one = !typeof(T).IsValueType && context.Added.TryGetValue(asset, out var same) ? same as Request<T> : null;
			// Two labels were one asset, and still are.
			if (part is not null && part == one)
				return part.Id;
			// Or they are not any more, and the other one has it.
			if (part is null || part.Reading == file.Reading)
			{
				var isSplit = part is not null;
				if (part is { } other)
				{
					// All paths to this one.
					var names = other.Names.ToArray();
					TakeLabel(other);
					context.Moved.Push(() =>
					{
						// With what it was asked for with since.
						string[] all = [.. names.Union(other.Names)];
						other.Names.Clear();
						other.Names.AddRange(all);
						foreach (var name in names)
							store.ByName[name] = other;
					});
				}
				if (one is not null)
				{
					if (file.State != LoadState.NotLoaded)
					{
						store.ByName.Add(name, one);
						one.Names.Add(name);
						context.Moved.Push(() => TakeLabel(one));
					}
					return one.Id;
				}
				part = AddPart(store, file, $"{file.Path}#{label}", name);
				if (isSplit)
				{
					var (added, lacksParts) = (part, file.LacksParts);
					context.Moved.Push(() =>
					{
						added.Forget(this);
						added.GiveBack();
						file.LacksParts = lacksParts;
					});
				}
				if (file.State == LoadState.NotLoaded)
				{
					store.ByName.Remove(name);
					store.ByHandle.Remove(part.Id);
				}
			}
			part.Fill(asset);
			if (!typeof(T).IsValueType)
				context.Added.TryAdd(asset, part);
			return part.Id;

			void TakeLabel(Request<T> from) => from.Names.RemoveAll(other => other.AsSpan(other.LastIndexOf('#') + 1).SequenceEqual(label) && store.ByName.Remove(other));
		}
	}

	private Assets<T> AssetsOf<T>() where T : notnull
	{
		var assets = _app.GetResource<Assets<T>>();
		assets.Removed ??= Forget;
		return assets;
	}

	private static void Add<T>(Store<T> store, Request<T> request, string name) where T : notnull
	{
		request.Names.Add(name);
		store.ByName.Add(name, request);
		store.ByHandle.Add(request.Id, request);
	}

	private void Enqueue(Request request)
	{
		(request.IsOnItsWay, request.HasBegun, request.IsWaiting) = (true, false, false);
		_waiting.Enqueue(request);
		if (_readers < MaxReaders && HasThreads)
		{
			new Thread(ReadAll) { IsBackground = true, Name = "tinyecs-assets" }.Start();
			_readers++;
		}
	}

	private void Reload(Request request, int tries)
	{
		request.Tries = tries;
		if (request.IsOnItsWay)
		{
			request.IsStale |= request.HasBegun;
			return;
		}
		if (request.State == LoadState.Failed)
		{
			(request.Error, request.State) = (null, LoadState.Loading);
			foreach (var part in request.Parts ?? [])
				part.State = part.State == LoadState.Failed ? LoadState.Loading : part.State;
		}
		Enqueue(request);
	}

	/// <summary>Not holding the gate.</summary>
	private bool ReloadFile(string fullPath, int tries)
	{
		var any = false;
		lock (_gate)
			foreach (var store in _stores.Values)
				any |= store.Reload(this, fullPath, tries);
		return any;
	}

	/// <summary>Of a request and all that it needs: failed as soon as one is.</summary>
	private LoadState StateWithDependencies(Request request)
	{
		_walks++;
		var state = Visit(request);
		request.IsComplete = state == LoadState.Loaded;
		return state;

		LoadState Visit(Request request)
		{
			// Files may name each other in a circle.
			if (request.IsComplete || request.Walk == _walks)
				return LoadState.Loaded;
			request.Walk = _walks;
			if (request.State != LoadState.Loaded)
				return request.State == LoadState.Loading ? LoadState.Loading : LoadState.Failed;
			var state = LoadState.Loaded;
			foreach (var dependency in request.Dependencies)
			{
				var other = Visit(dependency);
				if (other == LoadState.Failed)
					return other;
				state = other == LoadState.Loading ? other : state;
			}
			return state;
		}
	}

	private bool TryGetRequest<T>(Handle<T> handle, [MaybeNullWhen(false)] out Request<T> request) where T : notnull
	{
		lock (_gate)
		{
			request = null;
			return _stores.TryGetValue(typeof(T), out var store) && ((Store<T>)store).ByHandle.TryGetValue(handle, out request);
		}
	}

	/// <returns>Why it cannot be loaded; null when it can.</returns>
	private Exception? Find(string path, out string fullPath)
	{
		try
		{
			fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, _folder));
			if (fullPath == _folder || fullPath.StartsWith(Path.EndsInDirectorySeparator(_folder) ? _folder : _folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
				return null;
			fullPath = path;
			return OutOfFolder();
		}
		catch (ArgumentException e)
		{
			fullPath = path;
			return e;
		}
	}

	private UnauthorizedAccessException OutOfFolder() => new($"It is not in the folder of the assets, {_folder}.");

	/// <summary>Whether files that change are read again: see <see cref="AssetPlugin.WatchForChanges"/>.</summary>
	public bool WatchingForChanges => _watcher is not null;

	internal void Watch()
	{
		_watcher = new(_folder)
		{
			IncludeSubdirectories = true,
			NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.DirectoryName,
			InternalBufferSize = 64 * 1024,
		};
		_watcher.Changed += (_, change) => Touch(change.FullPath);
		_watcher.Created += (_, change) => Appear(change.FullPath);
		_watcher.Renamed += (_, change) => Appear(change.FullPath);
		_watcher.Deleted += (_, change) => TouchFoldersOf(change.FullPath);
		_watcher.Error += (_, error) => _missed = error.GetException();
		_watcher.EnableRaisingEvents = true;
	}

	/// <summary>A file or a folder has a name that it had not. Of what is in a folder that was moved nothing else tells.</summary>
	private void Appear(string fullPath)
	{
		Touch(fullPath);
		TouchFoldersOf(fullPath);
		try
		{
			if (Directory.Exists(fullPath))
				foreach (var file in Directory.EnumerateFiles(fullPath, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 32 }))
					Touch(file);
		}
		// On a thread of the watcher, where an exception would end the program.
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// Gone again.
		}
	}

	/// <summary>For who has loaded the folder.</summary>
	private void TouchFoldersOf(string fullPath)
	{
		while (fullPath.Length > _folder.Length && Path.GetDirectoryName(fullPath) is { } folder)
			Touch(fullPath = folder);
	}

	/// <summary>On any thread: this has changed on the disk now.</summary>
	internal void Touch(string fullPath)
	{
		lock (_touched)
			_touched[fullPath] = (Environment.TickCount64, 0);
	}

	/// <summary>Whether a new or changed file that could not be opened is tried again later: who writes it may still have it.</summary>
	private bool TryLater(Request request, Exception? error)
	{
		if (error is not IOException || request.Tries is < 0 or >= MaxTries)
			return false;
		// One that never was there: the system tells when it comes.
		for (var inner = request.State == LoadState.Loading ? error : null; inner is not null; inner = inner.InnerException)
			if (inner is FileNotFoundException or DirectoryNotFoundException)
				return false;
		request.IsWaiting = true;
		lock (_touched)
			_touched.TryAdd(request.Files[0], (Environment.TickCount64, request.Tries + 1));
		return true;
	}

	/// <summary>Reads again what has changed on the disk, and has not since <see cref="Quiet"/>.</summary>
	internal void ReloadTouched(long now)
	{
		List<(string Path, int Tries)>? quiet = null;
		lock (_touched)
		{
			foreach (var (path, (at, tries)) in _touched)
			{
				if (now - at < Quiet)
					continue;
				(quiet ??= []).Add((path, tries));
				_touched.Remove(path);
			}
		}
		if (quiet is not null)
		{
			// No reader begins in between: what is made of two of them is read once.
			lock (_gate)
				foreach (var (path, tries) in quiet)
					ReloadFile(path, tries);
		}
		if (_missed is { } missed)
		{
			_missed = null;
			_app.ReportError(nameof(AssetServer), new IOException($"Some files in {_folder} may have changed unseen, and are not read again: {missed.Message}", missed));
		}
	}

	// It ends when nothing waits, so that no thread keeps an app that was dropped.
	private void ReadAll()
	{
		while (true)
		{
			Request? request;
			lock (_gate)
			{
				if (!_waiting.TryDequeue(out request))
				{
					_readers--;
					return;
				}
				request.HasBegun = true;
			}
			request.Read(this);
			lock (_gate)
				_ready.Enqueue(request);
		}
	}

	private void Update()
	{
		while (TryTake(_unloaded, out var request))
			request.Remove(this);
		ReloadTouched(Environment.TickCount64);

		// Not those that come meanwhile: an error handler may ask for the next file.
		var from = HasThreads ? _ready : _waiting;
		int count;
		lock (_gate)
			count = Math.Min(from.Count, MaxPerFrame);
		while (count-- > 0 && TryTake(from, out var request))
		{
			if (from == _waiting)
			{
				lock (_gate)
					request.HasBegun = true;
				request.Read(this);
			}
			request.Arrive(this);
		}
		if (_incomplete.Count > 0)
			lock (_gate)
				_incomplete.RemoveWhere(_tryComplete);
	}

	private bool TryTake(Queue<Request> from, [MaybeNullWhen(false)] out Request request)
	{
		lock (_gate)
			return from.TryDequeue(out request);
	}
}
