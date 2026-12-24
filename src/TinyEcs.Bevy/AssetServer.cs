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
	private readonly List<AssetServer.Request> _requests = [];

	/// <summary>How many files there are.</summary>
	public int Count => CountOf(LoadState.Loading) + Loaded + Failed;

	/// <summary>How many of them are there.</summary>
	public int Loaded => CountOf(LoadState.Loaded);

	/// <summary>How many of them will not come.</summary>
	public int Failed => CountOf(LoadState.Failed);

	/// <summary>Whether none is on its way: each is there or has failed. True for a group without files.</summary>
	public bool IsDone => CountOf(LoadState.Loading) == 0;

	internal void Add(AssetServer.Request request)
	{
		lock (_requests)
		{
			_requests.RemoveAll(static old => old.State == LoadState.NotLoaded);
			if (!_requests.Contains(request))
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

	/// <inheritdoc/>
	/// <exception cref="InvalidOperationException">A file was loaded already, from the default folder.</exception>
	public readonly void Build(App app)
	{
		if (MaxPerFrame is { } most)
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most, nameof(MaxPerFrame));
		var server = AssetServer.Of(app);
		server.SetFolder(FilePath ?? AssetServer.DefaultFolder);
		server.MaxPerFrame = MaxPerFrame ?? int.MaxValue;
	}
}

/// <summary>Adds loaders to the <see cref="AssetServer"/>.</summary>
public static class AssetLoaderExtensions
{
	/// <summary>
	/// Lets <see cref="AssetServer.Load{T}(string, AssetGroup)"/> load files into <see cref="Assets{T}"/>, which this adds when it is not there.
	/// </summary>
	/// <param name="app">The app.</param>
	/// <param name="load">Makes the asset of a file, whose full path it gets. It runs on any thread, several at once, and throws when it cannot.</param>
	/// <param name="extensions">Of the files, without a dot. One that has a loader for this type gets this one.</param>
	public static App RegisterAssetLoader<T>(this App app, Func<string, T> load, params ReadOnlySpan<string> extensions) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(load);
		AssetServer.Of(app).Register<T>(new((path, then) =>
		{
			var asset = load(path);
			asset = then is null ? asset : then(asset);
			return () => asset;
		}, null), extensions);
		return app;
	}

	/// <summary>The same for a type that brings assets of other types with it.</summary>
	/// <param name="app">The app.</param>
	/// <param name="load">
	/// As in the other method, but it returns what makes the asset at last. That runs alone on the thread of the app, so it may add to every <see cref="Assets{T}"/>.
	/// </param>
	/// <param name="unload">Removes what was added, before the asset itself is removed by <see cref="AssetServer.Unload"/>. It runs alone on the thread of the app too.</param>
	/// <param name="extensions">Of the files, without a dot. One that has a loader for this type gets this one.</param>
	public static App RegisterAssetLoader<T>(this App app, Func<string, Func<T>> load, Action<T> unload, params ReadOnlySpan<string> extensions) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(load);
		ArgumentNullException.ThrowIfNull(unload);
		AssetServer.Of(app).Register<T>(new((path, then) =>
		{
			var finish = load(path);
			return then is null ? finish : () =>
			{
				var asset = finish();
				try
				{
					return then(asset);
				}
				catch
				{
					unload(asset);
					throw;
				}
			};
		}, unload), extensions);
		return app;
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
public sealed class AssetServer
{
	internal const string DefaultFolder = "assets";
	private static readonly int MaxReaders = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

	/// <summary>A file that was asked for.</summary>
	internal abstract class Request(string path)
	{
		public readonly string Path = path;
		public volatile LoadState State = LoadState.Loading;
		public Exception? Error;

		/// <summary>On any thread.</summary>
		public abstract void Read();
		/// <summary>On the thread of the app.</summary>
		public abstract void Arrive(AssetServer server);
		/// <summary>On the thread of the app: removes the asset of one that was unloaded.</summary>
		public abstract void Remove(AssetServer server);
	}

	/// <param name="Load">Gets the full path, and what changes the asset; gives what makes it on the thread of the app.</param>
	/// <param name="Unload">Removes what came with it.</param>
	internal sealed record Loader<T>(Func<string, Func<T, T>?, Func<T>> Load, Action<T>? Unload);

	private sealed class Request<T>(string path, string fullPath, Assets<T> assets, Loader<T>? loader, Func<T, T>? then) : Request(path) where T : notnull
	{
		public readonly Handle<T> Handle = assets.Reserve();
		/// <summary>All that it was asked for with, and its full path.</summary>
		public readonly List<string> Names = [];
		public readonly Assets<T> Assets = assets;
		private Func<T>? _finish;

		public override void Read()
		{
			if (Error is not null || State != LoadState.Loading)
				return;
			try
			{
				_finish = loader!.Load(fullPath, then);
			}
			catch (Exception e)
			{
				Error = e;
			}
		}

		public override void Arrive(AssetServer server)
		{
			var finish = _finish;
			_finish = null;
			if (State != LoadState.Loading)
				return;
			var asset = default(T);
			try
			{
				if (Error is null)
					asset = finish!();
			}
			catch (Exception e)
			{
				Error = e;
			}
			bool isWanted;
			lock (server._gate)
			{
				// Unloaded by what has just run, or by another thread meanwhile.
				isWanted = State == LoadState.Loading;
				if (isWanted)
				{
					if (Error is null)
						Assets.Insert(Handle, asset!);
					State = Error is null ? LoadState.Loaded : LoadState.Failed;
				}
			}
			if (!isWanted)
			{
				if (Error is null)
					RemoveOthers(server, asset!);
				return;
			}
			if (Error is null)
			{
				server._app.SendEvent(new AssetLoadedEvent<T>(Handle, Path));
				return;
			}
			server._app.SendEvent(new AssetLoadFailedEvent<T>(Handle, Path, Error));
			server._app.ReportError(nameof(AssetServer), new InvalidOperationException($"{Path} could not be loaded: {Error.Message}", Error));
		}

		public override void Remove(AssetServer server)
		{
			try
			{
				if (Assets.TryGet(Handle, out var asset))
					RemoveOthers(server, asset);
			}
			finally
			{
				Assets.Remove(Handle);
			}
		}

		/// <summary>Removes the assets that came with this one.</summary>
		private void RemoveOthers(AssetServer server, T asset)
		{
			try
			{
				loader!.Unload?.Invoke(asset);
			}
			catch (Exception e)
			{
				server._app.ReportError(nameof(AssetServer), e);
			}
		}
	}

	/// <summary>What is known of one type.</summary>
	private sealed class Store<T> where T : notnull
	{
		public readonly Dictionary<string, Loader<T>> Loaders = new(StringComparer.OrdinalIgnoreCase);
		public readonly Dictionary<string, Request<T>> ByName = [];
		public readonly Dictionary<Handle<T>, Request<T>> ByHandle = [];
	}

	private readonly App _app;
	/// <summary>Held for all that follows, and for the lists of each store. Never while a loader runs or an error is reported.</summary>
	private readonly Lock _gate = new();
	private readonly Dictionary<Type, object> _stores = [];
	private readonly Queue<Request> _waiting = new(), _ready = new(), _unloaded = new();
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
		SetFolder(DefaultFolder);
	}

	/// <summary>The one of an app, which is made when it has none.</summary>
	internal static AssetServer Of(App app)
	{
		if (app.HasResource<AssetServer>())
			return app.GetResource<AssetServer>();
		var server = new AssetServer(app);
		app.AddResource(server);
		// Alone: it changes the assets of all types. It names the server, as a system without parameters is one that may touch all, for FindAmbiguities.
		app.AddSystem((ResMut<AssetServer> server) => server.Value.Update()).InStage(Stage.PreUpdate).SingleThreaded().Build();
		return server;
	}

	internal void SetFolder(string folder)
	{
		if (_first is not null)
			throw new InvalidOperationException($"'{_first}' was loaded before the {nameof(AssetPlugin)} was added, from another folder: add the plugin first.");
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
			if (!TryGetStore<T>(out var store))
				_stores.Add(typeof(T), store = new());
			foreach (var extension in extensions)
				store.Loaders[extension.TrimStart('.')] = loader;
		}
	}

	/// <summary>
	/// Loads a file in the background. The handle names nothing until it is there: what has it draws nothing, or waits. The same path gives the same handle, and is read once.
	/// </summary>
	/// <param name="path">
	/// From the folder of the <see cref="AssetPlugin"/> on. A file outside of it is not loaded; links in it are followed.
	/// </param>
	/// <param name="group">Counts this file from now on.</param>
	/// <remarks>
	/// It does not throw for a file that is missing or damaged: see <see cref="GetLoadState"/> and <see cref="AssetLoadFailedEvent{T}"/>. Such a file stays failed; to try it again, <see cref="Unload"/> it first.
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
	public Handle<T> Load<T>(string path, Func<T, T>? then, AssetGroup? group = null) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(path);
		lock (_gate)
		{
			if (!TryGetStore<T>(out var store))
				throw new InvalidOperationException($"There is no loader for {typeof(T).Name}: add the plugin that brings it, or call {nameof(AssetLoaderExtensions.RegisterAssetLoader)}.");
			if (!store.ByName.TryGetValue(path, out var request))
			{
				_first ??= path;
				var error = Find(path, out var fullPath);
				if (!store.ByName.TryGetValue(fullPath, out request))
				{
					var extension = Path.GetExtension(fullPath).TrimStart('.');
					if (!store.Loaders.TryGetValue(extension, out var loader))
						error ??= new NotSupportedException($"No loader for {typeof(T).Name} reads '.{extension}', only: {string.Join(", ", store.Loaders.Keys)}.");
					var assets = _app.GetResource<Assets<T>>();
					assets.Removed ??= Forget;
					request = new(path, fullPath, assets, loader, then) { Error = error };
					request.Names.Add(fullPath);
					store.ByName.Add(fullPath, request);
					store.ByHandle.Add(request.Handle, request);
					_waiting.Enqueue(request);
					if (_readers < MaxReaders && HasThreads)
					{
						new Thread(ReadAll) { IsBackground = true, Name = "tinyecs-assets" }.Start();
						_readers++;
					}
				}
				// Asked for again in each frame, this way it costs nothing.
				if (store.ByName.TryAdd(path, request))
					request.Names.Add(path);
			}
			group?.Add(request);
			return request.Handle;
		}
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
		return path.StartsWith(_folder, StringComparison.Ordinal) ? Path.GetRelativePath(_folder, path).Replace(Path.DirectorySeparatorChar, '/') : request.Path;
	}

	/// <summary>
	/// Frees what was loaded, as handles are not counted: the server forgets the handle now, and the asset is removed in <see cref="Stage.PreUpdate"/>. While the file is loading, nothing will
	/// come of it. Another <see cref="Load{T}(string, AssetGroup)"/> reads it anew, and gives another handle.
	/// </summary>
	/// <returns>False when the server does not know the handle.</returns>
	public bool Unload<T>(Handle<T> handle) where T : notnull
	{
		lock (_gate)
		{
			if (!TryGetRequest(handle, out var request))
				return false;
			if (request.State == LoadState.Loaded)
				_unloaded.Enqueue(request);
			else
				request.Assets.Release(handle);
			Forget(handle);
			return true;
		}
	}

	private bool HasThreads => _app._executor.Threads > 1;

	/// <summary>Of an asset that was removed, or will never be there.</summary>
	private void Forget<T>(Handle<T> handle) where T : notnull
	{
		lock (_gate)
		{
			if (!TryGetStore<T>(out var store) || !store.ByHandle.Remove(handle, out var request))
				return;
			request.State = LoadState.NotLoaded;
			foreach (var name in request.Names)
				store.ByName.Remove(name);
		}
	}

	private bool TryGetStore<T>([MaybeNullWhen(false)] out Store<T> store) where T : notnull
	{
		store = _stores.TryGetValue(typeof(T), out var found) ? (Store<T>)found : null;
		return store is not null;
	}

	private bool TryGetRequest<T>(Handle<T> handle, [MaybeNullWhen(false)] out Request<T> request) where T : notnull
	{
		lock (_gate)
		{
			request = null;
			return TryGetStore<T>(out var store) && store.ByHandle.TryGetValue(handle, out request);
		}
	}

	/// <returns>Why it cannot be loaded; null when it can.</returns>
	private Exception? Find(string path, out string fullPath)
	{
		try
		{
			fullPath = Path.GetFullPath(path, _folder);
			if (fullPath.StartsWith(Path.EndsInDirectorySeparator(_folder) ? _folder : _folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
				return null;
			fullPath = path;
			return new UnauthorizedAccessException($"It is not in the folder of the assets, {_folder}.");
		}
		catch (ArgumentException e)
		{
			fullPath = path;
			return e;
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
			}
			request.Read();
			lock (_gate)
				_ready.Enqueue(request);
		}
	}

	private void Update()
	{
		while (TryTake(_unloaded, out var request))
			request.Remove(this);

		// Not those that come meanwhile: an error handler may ask for the next file.
		var from = HasThreads ? _ready : _waiting;
		int count;
		lock (_gate)
			count = Math.Min(from.Count, MaxPerFrame);
		while (count-- > 0 && TryTake(from, out var request))
		{
			if (from == _waiting)
				request.Read();
			request.Arrive(this);
		}
	}

	private bool TryTake(Queue<Request> from, [MaybeNullWhen(false)] out Request request)
	{
		lock (_gate)
			return from.TryDequeue(out request);
	}
}
