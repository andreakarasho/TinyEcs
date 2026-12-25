namespace TinyEcs.Bevy;

public sealed partial class AssetServer
{
	/// <summary>A file that was asked for, or a part of one. All but <see cref="State"/> and <see cref="Error"/> is only for who holds the gate, or for the one step it is at.</summary>
	internal abstract class Request(string path)
	{
		public readonly string Path = path;
		public volatile LoadState State = LoadState.Loading;
		public Exception? Error;

		/// <summary>All that it was asked for with, and before them its full path.</summary>
		public readonly List<string> Names = [];
		/// <summary>The full paths of what it was read from; none for a part, and for what cannot be read.</summary>
		public List<string> Files = [];
		/// <summary>It waits for a thread or for the app, or is read.</summary>
		public bool IsOnItsWay;
		/// <summary>It was taken from those that wait, so its reader may have seen the old file.</summary>
		public bool HasBegun;
		/// <summary>It is to be read once more after that.</summary>
		public bool IsStale;
		/// <summary>It was found locked, and is to be tried again.</summary>
		public bool IsWaiting;
		/// <summary>How often it was found locked since it changed; -1 when it is not to be tried again.</summary>
		public int Tries = -1;
		/// <summary>The groups that count what this one asks for.</summary>
		public List<AssetGroup>? Groups;

		/// <summary>What its loader has asked for.</summary>
		public Request[] Dependencies = [];
		/// <summary>All of them are there, and what those have asked for.</summary>
		public bool IsComplete;
		/// <summary>The last walk that came by.</summary>
		public int Walk;

		/// <summary>The file that this is a part of.</summary>
		public Request? Owner { get; init; }
		public List<Request>? Parts;
		/// <summary>One was unloaded, and is only there when the file is read again.</summary>
		public bool LacksParts;
		/// <summary>Rises with each reading; for a part it is the one that brought it.</summary>
		public int Reading;
		/// <summary>Of a part: somebody has asked for it.</summary>
		public bool IsWanted;

		public abstract UntypedHandle Handle { get; }

		/// <summary>On any thread.</summary>
		public abstract void Read(AssetServer server);
		/// <summary>On the thread of the app.</summary>
		public abstract void Arrive(AssetServer server);
		/// <summary>On the thread of the app: removes the asset of one that was unloaded.</summary>
		public abstract void Remove(AssetServer server);
		/// <summary>Holding the gate: the server does not know it any more, nor its parts.</summary>
		public abstract void Forget(AssetServer server);
		/// <summary>Holding the gate, on the thread of the app: its file was read, or not.</summary>
		/// <returns>What to report.</returns>
		public abstract Exception? EndReading(AssetServer server, Exception? error);
		/// <summary>Of a part, holding the gate: what the last step of its file has put in goes, and the old one is there again.</summary>
		public abstract void Undo();
		/// <summary>Of a part that was forgotten: removes its asset.</summary>
		public abstract void Drop();
		/// <summary>Of a part that was forgotten: gives back its handle, which has no asset.</summary>
		public abstract void GiveBack();
		/// <summary>Holding the gate: tells when all is there.</summary>
		/// <returns>Whether nothing more is to be waited for.</returns>
		public abstract bool TryComplete(AssetServer server);
	}

	/// <param name="Load">Gets what changes the asset too; gives what makes it on the thread of the app.</param>
	/// <param name="Unload">Removes what came with it. True when it was read again.</param>
	/// <param name="HasParts">Whether its files have labels.</param>
	internal sealed record Loader<T>(Func<LoadContext, Func<T, T>?, Func<T>> Load, Action<T, bool>? Unload, bool HasParts);

	private sealed class Request<T>(string path, Assets<T> assets, Loader<T>? loader = null, Func<T, T>? then = null) : Request(path) where T : notnull
	{
		public readonly Handle<T> Id = assets.Reserve();
		public readonly Assets<T> Assets = assets;
		// The last reading.
		private Func<T>? _finish;
		private LoadContext? _context;
		private Exception? _error;
		// Of a part, while its file is put in.
		private T? _old;
		private bool _hasOld;

		public override UntypedHandle Handle => new(typeof(T), Id.Index, Id.Generation);

		public override void Read(AssetServer server)
		{
			// Without files: it cannot be read, as is known already.
			if (Files.Count == 0 || State == LoadState.NotLoaded)
				return;
			var context = new LoadContext(server, this, Files[0]);
			LoadContext.Current = context;
			try
			{
				_finish = loader!.Load(context, then);
			}
			catch (Exception e)
			{
				_error = e;
			}
			LoadContext.Current = null;
			_context = context;
		}

		public override void Arrive(AssetServer server)
		{
			if (Owner is not null)
			{
				ArriveLate(server);
				return;
			}
			// What cannot be read has its error from the beginning. Any other is that of an earlier reading.
			var (finish, error, context) = (_finish, _error ?? (Files.Count == 0 ? Error : null), _context);
			(_finish, _error, _context) = (null, null, null);
			lock (server._gate)
			{
				IsOnItsWay = false;
				if (State == LoadState.NotLoaded)
					return;
				if (context is not null)
					Files = context.Files;
				if (IsStale)
				{
					IsStale = false;
					server.Enqueue(this);
					if (error is not null)
						return;
				}
				if (server.TryLater(this, error))
					return;
				Reading++;
			}

			var asset = default(T);
			if (error is null)
			{
				context!.CanAddAssets = true;
				LoadContext.Current = context;
				try
				{
					asset = finish!();
				}
				catch (Exception e)
				{
					error = e;
				}
				LoadContext.Current = null;
				context.CanAddAssets = false;
				context.Added.Clear();
			}

			bool isWanted, isNew;
			var old = default(T);
			List<Exception> reports = [];
			lock (server._gate)
			{
				// Unloaded by what has just run, or by another thread meanwhile.
				isWanted = State != LoadState.NotLoaded;
				// The next reading tells how it is.
				if (isWanted && error is not null && (IsOnItsWay || server.TryLater(this, error)))
				{
					foreach (var part in Parts ?? [])
						part.Undo();
					context?.UndoLabels();
					return;
				}
				isNew = State == LoadState.Loading;
				if (isWanted)
				{
					if (error is null)
					{
						if (!isNew)
							Assets.TryGet(Id, out old);
						(Dependencies, IsComplete, LacksParts, Error) = ([.. context!.Dependencies], false, false, null);
						foreach (var group in Groups ?? [])
							group.Add(Dependencies);
						Assets.Put(Id, asset!);
						if (Assets.IsHeard)
							server._incomplete.Add(this);
					}
					else if (isNew)
						Error = error;
					if (isNew)
						State = error is null ? LoadState.Loaded : LoadState.Failed;
					foreach (var part in Parts ?? [])
						if (part.EndReading(server, error) is { } report)
							reports.Add(report);
					if (error is not null)
						context?.UndoLabels();
				}
			}
			if (!isWanted)
			{
				if (error is null)
					RemoveOthers(server, asset!, false);
				RemoveParts();
				return;
			}
			if (error is null)
			{
				if (isNew)
					server._app.SendEvent(new AssetLoadedEvent<T>(Id, Path));
				else
					RemoveOthers(server, old!, true);
			}
			else
			{
				server._app.SendEvent(new AssetLoadFailedEvent<T>(Id, Path, error));
				reports.Insert(0, new InvalidOperationException($"{Path} could not be loaded: {error.Message}", error));
			}
			foreach (var report in reports)
				server._app.ReportError(nameof(AssetServer), report);
		}

		/// <summary>Of a part that was asked for when its file was there already, or had failed.</summary>
		private void ArriveLate(AssetServer server)
		{
			Exception? report;
			lock (server._gate)
			{
				IsOnItsWay = false;
				// The file was read again, or will be: it tells the part.
				if (State != LoadState.Loading || Owner!.IsOnItsWay || Owner.IsWaiting)
					return;
				report = EndReading(server, Owner.State == LoadState.Failed ? Owner.Error : null);
			}
			if (report is not null)
				server._app.ReportError(nameof(AssetServer), report);
		}

		/// <summary>Of a part: gives it its asset, for now.</summary>
		public void Fill(T asset)
		{
			_hasOld = State == LoadState.Loaded && Assets.TryGet(Id, out _old!);
			Assets.Put(Id, asset);
			(Reading, Error, State) = (Owner!.Reading, null, LoadState.Loaded);
		}

		public override void Undo()
		{
			if (State != LoadState.Loaded || Reading != Owner!.Reading)
				return;
			if (_hasOld)
				Assets.Put(Id, _old!);
			else
			{
				Assets.TakeBack(Id);
				State = LoadState.Loading;
			}
			(_hasOld, _old) = (false, default);
		}

		public override Exception? EndReading(AssetServer server, Exception? error)
		{
			var isMissing = false;
			if (error is not null)
				Undo();
			else if (State == LoadState.Loaded && Reading == Owner!.Reading)
			{
				if (IsWanted && !_hasOld)
					server._app.SendEvent(new AssetLoadedEvent<T>(Id, Path));
				if (Assets.IsHeard)
					Assets.Send(AssetEventKind.LoadedWithDependencies, Id);
				(_hasOld, _old) = (false, default);
			}
			if (State != LoadState.Loading)
				return null;
			if (error is null)
			{
				isMissing = true;
				error = new KeyNotFoundException($"The file has no {typeof(T).Name} with this label. {Known()}");
			}
			(Error, State) = (error, LoadState.Failed);
			if (!IsWanted)
				return null;
			server._app.SendEvent(new AssetLoadFailedEvent<T>(Id, Path, error!));
			// When the file has failed, that is reported.
			return isMissing ? new InvalidOperationException($"{Path} could not be loaded: {error!.Message}", error) : null;
		}

		private string Known()
		{
			const int Most = 10;
			var labels = Owner!.Parts!.Where(static part => part is Request<T> { State: LoadState.Loaded }).SelectMany(static part => part.Names)
				.Where(name => name.StartsWith(Owner.Names[0], StringComparison.Ordinal)).Select(name => name[(Owner.Names[0].Length + 1)..]).Take(Most + 1).ToArray();
			return labels.Length == 0 ? "It has none of this type." : $"It has: {string.Join(", ", labels.Take(Most))}{(labels.Length > Most ? " and more" : "")}.";
		}

		public override void Remove(AssetServer server)
		{
			try
			{
				if (loader is not null && Assets.TryGet(Id, out var asset))
					RemoveOthers(server, asset, false);
			}
			finally
			{
				Assets.Remove(Id);
				RemoveParts();
			}
		}

		/// <summary>Removes the assets that came with this one.</summary>
		private void RemoveOthers(AssetServer server, T asset, bool isReplaced)
		{
			try
			{
				loader!.Unload?.Invoke(asset, isReplaced);
			}
			catch (Exception e)
			{
				server._app.ReportError(nameof(AssetServer), e);
			}
		}

		private void RemoveParts()
		{
			foreach (var part in Parts ?? [])
				part.Drop();
			Parts = null;
		}

		public override void Drop() => Assets.Remove(Id);

		public override void GiveBack() => Assets.Release(Id);

		public override void Forget(AssetServer server)
		{
			var store = server.StoreOf<T>();
			store.ByHandle.Remove(Id);
			foreach (var name in Names)
				store.ByName.Remove(name);
			State = LoadState.NotLoaded;
			if (Owner is { Parts: { } sisters })
			{
				sisters.Remove(this);
				Owner.LacksParts = true;
			}
			var parts = Parts;
			Parts = null;
			// Those that have an asset are removed with this one.
			Parts = parts?.FindAll(part =>
			{
				var isThere = part.State == LoadState.Loaded;
				part.Forget(server);
				if (!isThere)
					part.GiveBack();
				return isThere;
			});
		}

		public override bool TryComplete(AssetServer server)
		{
			if (State == LoadState.NotLoaded)
				return true;
			if (server.StateWithDependencies(this) != LoadState.Loaded)
				return false;
			Assets.Send(AssetEventKind.LoadedWithDependencies, Id);
			return true;
		}
	}

	private abstract class Store
	{
		/// <summary>Loads a file whose loader gives its parts labels; null when this type has none for it.</summary>
		public abstract Request? TryLoadWithParts(AssetServer server, string path);
		public abstract Request Load(AssetServer server, string path);
		/// <summary>Reads again what was made of a file.</summary>
		public abstract bool Reload(AssetServer server, string fullPath, int tries);
	}

	/// <summary>What is known of one type.</summary>
	private sealed class Store<T> : Store where T : notnull
	{
		public readonly Dictionary<string, Loader<T>> Loaders = new(StringComparer.OrdinalIgnoreCase);
		public readonly Dictionary<string, Request<T>> ByName = [];
		public readonly Dictionary<Handle<T>, Request<T>> ByHandle = [];

		public override Request? TryLoadWithParts(AssetServer server, string path)
			=> Loaders.TryGetValue(ExtensionOf(path), out var loader) && loader.HasParts ? server.LoadFile(this, path, null) : null;

		public override Request Load(AssetServer server, string path) => server.LoadFile(this, path, null);

		public override bool Reload(AssetServer server, string fullPath, int tries)
		{
			var any = false;
			foreach (var request in ByHandle.Values)
			{
				if (!request.Files.Contains(fullPath, s_paths))
					continue;
				any = true;
				server.Reload(request, tries);
			}
			return any;
		}
	}
}
