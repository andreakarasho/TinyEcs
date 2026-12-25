namespace TinyEcs.Bevy;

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
		AssetServer.Of(app).Register<T>(new((context, then) =>
		{
			var asset = load(context.Path);
			asset = then is null ? asset : then(asset);
			return () => asset;
		}, null, false), extensions);
		return app;
	}

	/// <summary>The same for a type that brings assets of other types with it. When the file is read again those are other ones: see <see cref="RegisterLabeledAssetLoader"/>.</summary>
	/// <param name="app">The app.</param>
	/// <param name="load">
	/// As in the other method, but it returns what makes the asset at last. That runs alone on the thread of the app, so it may add to every <see cref="Assets{T}"/>.
	/// </param>
	/// <param name="unload">
	/// Removes what was added, before the asset itself is removed by <see cref="AssetServer.Unload"/>, or after another one took its place. It runs alone on the thread of the app too.
	/// </param>
	/// <param name="extensions">Of the files, without a dot. One that has a loader for this type gets this one.</param>
	public static App RegisterAssetLoader<T>(this App app, Func<string, Func<T>> load, Action<T> unload, params ReadOnlySpan<string> extensions) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(load);
		ArgumentNullException.ThrowIfNull(unload);
		return Register(app, context => load(context.Path), (asset, _) => unload(asset), false, extensions);
	}

	/// <summary>
	/// The same for a type whose files have parts that are assets too, with a label each: <c>server.Load&lt;Mesh&gt;("tree.glb#Mesh0/Primitive0")</c>. A part keeps its handle when the file is read again.
	/// </summary>
	/// <param name="app">The app.</param>
	/// <param name="load">
	/// Reads the file, on any thread, and returns what makes the asset at last. That runs alone on the thread of the app, and gives the parts to <see cref="LoadContext.AddLabeledAsset"/>.
	/// </param>
	/// <param name="unload">
	/// Removes what is not a labeled part, on the thread of the app; null when there is nothing else. It gets true when the parts stay, as the file was read again: then it must not remove those.
	/// </param>
	/// <param name="extensions">Of the files, without a dot. One that has a loader for this type gets this one.</param>
	public static App RegisterLabeledAssetLoader<T>(this App app, Func<LoadContext, Func<T>> load, Action<T, bool>? unload, params ReadOnlySpan<string> extensions) where T : notnull
	{
		ArgumentNullException.ThrowIfNull(load);
		return Register(app, load, unload, true, extensions);
	}

	private static App Register<T>(App app, Func<LoadContext, Func<T>> load, Action<T, bool>? unload, bool hasParts, ReadOnlySpan<string> extensions) where T : notnull
	{
		AssetServer.Of(app).Register<T>(new((context, then) =>
		{
			var finish = load(context);
			return then is null ? finish : () =>
			{
				var asset = finish();
				try
				{
					return then(asset);
				}
				catch
				{
					// The server takes the parts back itself.
					unload?.Invoke(asset, true);
					throw;
				}
			};
		}, unload, hasParts), extensions);
		return app;
	}
}

/// <summary>What a loader of <see cref="AssetLoaderExtensions.RegisterLabeledAssetLoader"/> knows of the file that it reads.</summary>
public sealed class LoadContext
{
	/// <summary>That of the loader that runs on this thread.</summary>
	[ThreadStatic] internal static LoadContext? Current;

	internal readonly AssetServer Server;
	internal readonly AssetServer.Request File;
	/// <summary>The full paths of what was read.</summary>
	internal readonly List<string> Files;
	/// <summary>What the loader has asked the server for.</summary>
	internal readonly HashSet<AssetServer.Request> Dependencies = [];
	/// <summary>Those of the parts that were added, by their types.</summary>
	internal readonly HashSet<(Type, string)> Labels = [];
	/// <summary>The parts that were added, by what they are.</summary>
	internal readonly Dictionary<object, AssetServer.Request> Added = new(ReferenceEqualityComparer.Instance);
	/// <summary>What gives labels back to the parts that had them, for when the last step fails.</summary>
	internal readonly Stack<Action> Moved = [];
	/// <summary>Whether <see cref="AddLabeledAsset"/> may be called now: in what the loader has returned, and in the function that <see cref="AssetServer.Load{T}(string, Action{T}, AssetGroup)"/> got.</summary>
	public bool CanAddAssets { get; internal set; }

	internal LoadContext(AssetServer server, AssetServer.Request file, string path) => (Server, File, Path, Files) = (server, file, path, [path]);

	/// <summary>Holding the gate, after the parts are as they were.</summary>
	internal void UndoLabels()
	{
		while (Moved.TryPop(out var undo))
			undo();
	}

	/// <summary>The full path of the file.</summary>
	public string Path { get; }

	/// <summary>Says that the asset is made of another file too: when that one changes, this one is loaded again. Say it before reading: also a damaged file may be mended.</summary>
	/// <param name="path">The full path.</param>
	public void AddLoaderDependency(string path) => Files.Add(System.IO.Path.GetFullPath(path));

	/// <summary>
	/// Adds a part of the file to its <see cref="Assets{T}"/>, where <see cref="AssetServer.Load{T}(string, AssetGroup)"/> finds it by the path of the file, '#' and the label. It goes when the file is
	/// unloaded. When the file is read again, a part with the same label takes the place of the old one, and one that is not added any more stays as it was.
	/// </summary>
	/// <param name="label">Such as "Mesh0". Only one part of a type has it.</param>
	/// <param name="asset">The part. The same object under two labels is one asset with two names, unless both were asked for before.</param>
	/// <returns>
	/// Its handle, which is the same each time the file is read. When one asset with two names is two in the new file, the one that is added first keeps the handle, and the other gets a new one.
	/// </returns>
	/// <exception cref="InvalidOperationException">It was not called by what the loader has returned, or the app has no <see cref="Assets{T}"/> of this type.</exception>
	public Handle<T> AddLabeledAsset<T>(string label, T asset) where T : notnull
	{
		ArgumentException.ThrowIfNullOrEmpty(label);
		if (label.Contains('#'))
			throw new ArgumentException($"'{label}' has a '#'.", nameof(label));
		if (!CanAddAssets)
			throw new InvalidOperationException("A part is added by the function that the loader returns.");
		return Server.AddPart(this, label, asset);
	}
}

/// <summary>Asset: all files of a folder, from <see cref="AssetServer.LoadFolder"/>.</summary>
/// <param name="Handles">Of the files, in the order of their paths. Those are still loading when the folder is there: see <see cref="AssetServer.IsLoadedWithDependencies"/>.</param>
public sealed record LoadedFolder(IReadOnlyList<UntypedHandle> Handles);
